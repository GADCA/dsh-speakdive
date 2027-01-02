using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VoiceWake;

/// <summary>Non-activating desktop surface. The task strip and voice controls have independent targets.</summary>
internal sealed class OverlayForm : Form
{
    private readonly AppSettings _settings;
    private readonly CapsuleRenderer _renderer = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly float[] _levels = new float[8];
    private CapsuleContent _content;
    private long _tick, _changed, _hideAt, _lastSample;
    private float _opacity, _phase, _level, _energy;
    private bool _hiding, _hot, _reduce;
    private Rectangle _workArea;
    private Bitmap? _canvas;
    private IntPtr _dc, _dib, _previous;
    private int _scalePercent;
    private bool _followScreen;
    private float ScaleFactor => CapsuleRenderer.ScaleFor(Width);
    private string _transcript = "";
    private CapsuleCaptions? _captions;
    private string _captionLabel = "";
    private string? _captionStatus;
    private const string Preparing = "正在准备语音";
    private bool _speechStarted;
    private int? _captionMemories;
    internal int ReadingHoldMs => _captions?.ReadMs ?? 3500;
    private bool CanRead => _content.State == CapsuleState.Reply || _content.PinnedReply;
    public Func<float>? LevelSource { get; set; }
    public event Action? StopRequested;
    public event Action? ReadRequested;
    public event Action? TalkRequested;
    public event Action? TaskRequested;
    public bool Duplex { get; set; }
    internal bool Offscreen { get; init; }
    internal bool ScreenClipHidden { get; set; }
    private string? _task;
    public bool Continuous { get; set; }
    internal bool PresentationFailed { get; private set; }
    public bool HasAction => Visible && !_hiding && _content.HasStop;

    public OverlayForm(AppSettings settings)
    {
        _settings = settings;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        _timer.Tick += (_, _) => Advance();
        DpiChanged += (_, _) => BeginInvoke(new Action(Place));
        Text = "dsh-speakdive";
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00080000; // NOACTIVATE | TOOLWINDOW | LAYERED
            return cp;
        }
    }

    private PointF Logical(Point p) => CapsuleRenderer.ToLogical(p, Width);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84 && IsHandleCreated) // WM_NCHITTEST: pass the transparent margin through
        {
            var pointer = Logical(PointToClient(Cursor.Position));
            if (!HasAction || (!_renderer.StopArea.Contains(pointer)
                && !(_content.TaskStatus != null && CapsuleRenderer.TaskArea.Contains(pointer))
                && !(Duplex && _renderer.OrbArea.Contains(pointer))
                && !(CanRead && _renderer.OnBody(pointer))))
            {
                m.Result = (IntPtr)(-1);
                return;
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = Cursors.Hand;
        _hot = _renderer.StopArea.Contains(Logical(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hot = false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (HasAction && CanRead && e.Delta != 0 && _renderer.OnBody(Logical(e.Location)) &&
            _captions?.Step(-e.Delta, _clock.ElapsedMilliseconds) == true)
        {
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
            PresentCaption(_content.PinnedReply);
            return;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (!HasAction || e.Button != MouseButtons.Left) return;
        if (_renderer.StopArea.Contains(Logical(e.Location))) StopRequested?.Invoke();
        else if (_content.TaskStatus != null && CapsuleRenderer.TaskArea.Contains(Logical(e.Location))) TaskRequested?.Invoke();
        else if (Duplex && _renderer.OrbArea.Contains(Logical(e.Location))) TalkRequested?.Invoke();
        else if (CanRead) ReadRequested?.Invoke();
    }

    public void ShowListening(string wakeWord) => StartListening(false);
    public void ShowFollowUp(string? lastReply = null)
    {
        if (string.IsNullOrEmpty(lastReply)) { StartListening(true); return; }
        _transcript = "";
        Array.Clear(_levels);
        _level = 0;
        if (_captions?.FullText != lastReply)
        {
            _captions = new(_renderer, lastReply, false, _clock.ElapsedMilliseconds);
            _captionStatus = null;
        }
        _captionLabel = _captionStatus ?? "可以接着说 · 点击查看全文";
        PresentCaption(pinned: true);
    }

    internal void ContinueReading()
    {
        if (_hiding || !_content.PinnedReply || _captions == null) return;
        _captionLabel = _captionStatus ?? "点击查看全文";
        PresentCaption();
    }

    private string _listeningHint = "";
    private string ListeningLabel => _listeningHint.Length > 0 ? _listeningHint : Continuous && !Duplex ? "连续聆听" : "正在听";

    internal void ShowListeningHint(string hint)
    {
        if (_content.State != CapsuleState.Listen || _hiding || _content.PinnedReply) return;
        _listeningHint = hint;
        UpdateContent(_content with { Caption = ListeningLabel });
    }

    private void StartListening(bool followUp)
    {
        _listeningHint = "";
        _transcript = "";
        Array.Clear(_levels);
        _level = 0;
        UpdateContent(new(CapsuleState.Listen, followUp ? "可以接着说" : "我在听", Continuous || Duplex
            ? ListeningLabel : followUp ? $"免唤醒 · 等待 {_settings.FollowUpWaitMs / 1000f:0.#} 秒" : "请说出你的指令"));
    }

    public void ShowPartial(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || _content.State != CapsuleState.Listen || _hiding) return;
        _transcript = text;
        UpdateContent(new(CapsuleState.Listen, text, ListeningLabel));
    }

    public void ShowThinking() => UpdateContent(new(CapsuleState.Transcribe,
        _transcript.Length == 0 ? "正在识别语音" : _transcript, "收音结束 · 核对文字"));
    public void ShowFinal(string text) => UpdateContent(new(CapsuleState.Submit, text, "已识别 · 等待接收"));
    public void ShowNotice(string message, string caption = "dsh-speakdive", int ms = 3600)
        => UpdateContent(new(CapsuleState.Notice, message, caption), ms);
    public void ShowWorking(int step, string stage, string action)
    {
        stage = stage.Trim().TrimEnd('…', '.');
        if (stage is "" or "正在思考") stage = "正在处理";
        string title = action.Trim().TrimEnd('…', '.');
        if (title is "" or "正在思考") title = stage;
        string hint = title == stage ? $"再叫「{_settings.WakeWord}」可提问" : stage;
        UpdateContent(new(CapsuleState.Work, title, hint));
    }

    private static string? SourceLabel(int? memories) => memories switch
    {
        > 0 => $"参考了 {memories} 条记忆",
        0 => "未找到相关记忆",
        _ => null
    };

    private string ReplyLabel(bool spoken)
    {
        string? source = SourceLabel(_captionMemories);
        if (Duplex) return (source ?? (spoken ? "正在播报" : "可以接着说")) +
            (spoken ? " · 点小球插话" : " · 点击查看全文");
        return spoken ? "正在播报 · 点击查看全文" : "点击查看全文";
    }

    public void ShowReply(string text, bool spoken = true, int? memories = null, string? status = null)
    {
        _captions = new(_renderer, text, spoken || status == Preparing, _clock.ElapsedMilliseconds);
        _captionMemories = memories;
        _captionStatus = status == Preparing ? null : status;
        _speechStarted = spoken && status == null;
        _captionLabel = status ?? ReplyLabel(spoken);
        PresentCaption();
    }

    public void ShowConversation(string title, string detail, bool thinking = false) =>
        UpdateContent(new(thinking ? CapsuleState.Work : CapsuleState.Listen, title, detail));

    public void ShowSentence(string text, int number, int? memories = null)
    {
        long now = _clock.ElapsedMilliseconds;
        if (_captions == null || number <= 1 || _captions.Finished) _captions = new(_renderer, text, true, now);
        _captions.BeginSentence(text, number, now);
        _captionMemories = memories;
        _captionStatus = null;
        _speechStarted = true;
        _captionLabel = ReplyLabel(true);
        PresentCaption();
    }

    internal void SetSpeechProgress(string text, double fraction)
    {
        if (_hiding || _content.State != CapsuleState.Reply || _captions is not { Finished: false } captions ||
            !double.IsFinite(fraction)) return;
        int old = captions.Position;
        captions.Progress(text, fraction, _clock.ElapsedMilliseconds);
        if (_speechStarted && old == captions.Position && _content.Title == captions.Line && _content.Pages == captions.Count) return;
        _speechStarted = true;
        _captionStatus = null;
        _captionLabel = ReplyLabel(true);
        PresentCaption();
    }

    internal void FinishCaptions(string? status = null, string? fullText = null)
    {
        if (_hiding || _content.State != CapsuleState.Reply || _captions == null) return;
        _captions.Finish(fullText, _clock.ElapsedMilliseconds, stopped: status != null);
        _captionStatus = status;
        _captionLabel = status ?? ReplyLabel(false);
        PresentCaption();
    }

    private void PresentCaption(bool pinned = false)
    {
        if (_captions is not { } track) return;
        UpdateContent(new(pinned ? CapsuleState.Listen : CapsuleState.Reply, track.Line, _captionLabel,
            PinnedReply: pinned, Page: track.Position + 1, Pages: track.Count));
    }

    internal void ShowNote(MemoryAnswer note) =>
        UpdateContent(new(CapsuleState.Reply, note.Title, note.Caption));

    public void SetTask(string? text)
    {
        if (_task == text) return;
        _task = text;
        if (HasAction) UpdateContent(_content);
    }

    public void ShowPreviewReply() =>
        ShowReply("下午会有一场阵雨，出门记得带把伞。傍晚雨停后，适合出去散步。", false, status: "效果预览 · 点击结束");

    public void FadeOut() { _hiding = true; _hideAt = 0; }

    private void UpdateContent(CapsuleContent next, int duration = 0)
    {
        if (next.Pages == 0) _captions = null;
        next = next with { TaskStatus = next.HasStop && _task != next.Title ? _task : null };
        bool appearing = !Visible || _hiding;
        _hideAt = duration > 0 ? _clock.ElapsedMilliseconds + duration : 0;
        if (!appearing && _content == next) return;
        _reduce = _settings.ReduceMotion || !SystemInformation.IsMenuAnimationEnabled || SystemInformation.HighContrast;
        _hiding = false;
        _hot = false;
        if (appearing || next.State != _content.State) _changed = _clock.ElapsedMilliseconds;
        _content = next;
        string sentence = _captions is { Finished: false, Sentence: > 0 } active ? $"，第 {active.Sentence} 句" : "";
        AccessibleName = next.Title + "，" + next.Caption + sentence + (next.TaskStatus == null ? "" : "，" + next.TaskStatus);
        if (Offscreen || ScreenClipHidden) return;
        _renderer.SetContent(next);
        if (appearing)
        {
            _energy = 0;
            Place();
            if (!Visible)
            {
                Show();
                Program.EnsureVisible(this, activate: false);
            }
            _renderer.CurrentWidth = _renderer.DesiredWidth;
            _tick = _clock.ElapsedMilliseconds;
        }
        _timer.Interval = _reduce ? 80 : 16;
        _timer.Start();
        Advance();
    }

    private void Place()
    {
        if (IsDisposed || Disposing) return;
        var hwnd = GetForegroundWindow();
        _scalePercent = _settings.OverlayScalePercent;
        _followScreen = _settings.FollowActiveScreen;
        var monitor = _followScreen && hwnd != IntPtr.Zero ? Screen.FromHandle(hwnd) : Screen.PrimaryScreen!;
        _workArea = monitor.WorkingArea;
        var size = CapsuleRenderer.CanvasSize(DeviceDpi, _scalePercent, _workArea.Size);
        var origin = new Point(_workArea.Left + (_workArea.Width - size.Width) / 2, _workArea.Bottom - size.Height);
        Bounds = new Rectangle(origin, size);
    }

    private void Advance()
    {
        long now = _clock.ElapsedMilliseconds;
        if (!_hiding && _captions?.Tick(now) == true)
        {
            PresentCaption(_content.PinnedReply);
            return;
        }
        float dt = Math.Clamp((now - _tick) / 1000f, 0, .1f);
        _tick = now;
        if (_hideAt > 0 && now >= _hideAt) FadeOut();
        _opacity = _reduce ? (_hiding ? 0 : 1) : Math.Clamp(_opacity + dt * (_hiding ? -6.5f : 7.5f), 0, 1);
        if (_hiding && _opacity <= 0)
        {
            Hide();
            _timer.Stop();
            return;
        }
        if (_scalePercent != _settings.OverlayScalePercent || _followScreen != _settings.FollowActiveScreen) Place();
        float input = _content.IsListening ? Math.Clamp(LevelSource?.Invoke() ?? 0, 0, 1) : 0;
        _level += (input - _level) * (1 - MathF.Exp(-dt * (input > _level ? 34 : 11)));
        _energy = CapsuleRenderer.SmoothEnergy(_energy, _level, dt);
        if (now - _lastSample >= 48)
        {
            Array.Copy(_levels, 1, _levels, 0, _levels.Length - 1);
            _levels[^1] = _level;
            _lastSample = now;
        }

        float delta = _renderer.DesiredWidth - _renderer.CurrentWidth;
        _renderer.CurrentWidth = _reduce || Math.Abs(delta) < .7f
            ? _renderer.DesiredWidth : _renderer.CurrentWidth + delta * (1 - MathF.Exp(-dt * 19));
        if (!_reduce)
            _phase += dt * CapsuleRenderer.MotionRate(_content.State, _energy);
        EnsureCanvas();
        float reveal = _reduce ? 1 : Math.Clamp((now - _changed) / 140f, .15f, 1);
        _renderer.Paint(_canvas!, _phase, _energy, _levels, _hot, reveal, _reduce);
        var pos = new POINT { X = Left, Y = _workArea.Bottom - Height + (int)((1 - _opacity) * 5 * ScaleFactor) };
        var size = new SIZE { CX = Width, CY = Height };
        var origin = new POINT();
        var blend = new BLENDFUNCTION { SourceConstantAlpha = (byte)(_opacity * 255), AlphaFormat = 1 };
        if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, _dc, ref origin, 0, ref blend, 2)
            && !PresentationFailed)
        {
            int error = Marshal.GetLastWin32Error();
            PresentationFailed = true;
            if (AppPaths.Root.Length > 0) Log.Warn($"overlay: UpdateLayeredWindow error {error}");
        }
    }

    private void EnsureCanvas()
    {
        if (_canvas?.Size == Size) return;
        ReleaseCanvas();
        _dc = CreateCompatibleDC(IntPtr.Zero);
        var bmi = new BITMAPINFO();
        bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
        bmi.bmiHeader.biWidth = Width;
        bmi.bmiHeader.biHeight = -Height;
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        _dib = CreateDIBSection(_dc, ref bmi, 0, out var data, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        _previous = SelectObject(_dc, _dib);
        _canvas = new Bitmap(Width, Height, Width * 4, PixelFormat.Format32bppPArgb, data);
    }

    private void ReleaseCanvas()
    {
        _canvas?.Dispose();
        _canvas = null;
        if (_previous != IntPtr.Zero) SelectObject(_dc, _previous);
        if (_dib != IntPtr.Zero) DeleteObject(_dib);
        if (_dc != IntPtr.Zero) DeleteDC(_dc);
        _dc = _dib = _previous = IntPtr.Zero;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _renderer.Dispose();
            ReleaseCanvas();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int CX, CY; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage,
        out IntPtr ppvBits, IntPtr hSection, uint offset);
}
