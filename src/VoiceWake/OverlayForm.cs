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
        UpdateContent(new(CapsuleState.Listen, lastReply, "可以接着说 · 点击查看全文", PinnedReply: true));
    }

    private string ListeningLabel => Duplex ? "边聊边办 · 正在听" : Continuous ? "连续聆听" : "正在听";

    private void StartListening(bool followUp)
    {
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
        var title = string.IsNullOrWhiteSpace(action) ? stage : action;
        string hint = step > 0 ? $"第 {step} 步 · {stage.TrimEnd('…', '.')}" : $"再叫「{_settings.WakeWord}」可提问";
        if (title == stage && step > 0) hint = $"第 {step} 步 · 再叫「{_settings.WakeWord}」可提问";
        UpdateContent(new(CapsuleState.Work, title.TrimEnd('…'), hint));
    }

    private static string? SourceLabel(int? memories) => memories switch
    {
        > 0 => $"参考了 {memories} 条记忆",
        0 => "未找到相关记忆",
        _ => null
    };

    public void ShowReply(string text, bool spoken = true, int? memories = null)
        => UpdateContent(new(CapsuleState.Reply, text, Duplex
            ? (SourceLabel(memories) ?? (spoken ? "正在播报" : "可以接着说")) + (spoken ? " · 点小球插话" : " · 点击查看全文")
            : spoken ? "正在播报 · 点击查看全文" : "点击查看全文"));

    public void ShowConversation(string title, string detail, bool thinking = false) =>
        UpdateContent(new(thinking ? CapsuleState.Work : CapsuleState.Listen, title, detail));

    public void ShowSentence(string text, int number, int? memories = null) =>
        UpdateContent(new(CapsuleState.Reply, text, (SourceLabel(memories) ?? $"第 {number} 句") + " · 点小球插话"));

    internal void ShowNote(MemoryAnswer note) =>
        UpdateContent(new(CapsuleState.Reply, note.Title, note.Caption));

    public void SetTask(string? text)
    {
        if (_task == text) return;
        _task = text;
        if (HasAction) UpdateContent(_content);
    }

    public void ShowPreviewReply() =>
        UpdateContent(new(CapsuleState.Reply, "下午有雨，出门记得带伞。", "效果预览 · 点击结束"));

    public void FadeOut() { _hiding = true; _hideAt = 0; }

    private void UpdateContent(CapsuleContent next, int duration = 0)
    {
        next = next with { TaskStatus = next.HasStop ? _task : null };
        bool appearing = !Visible || _hiding;
        _hideAt = duration > 0 ? _clock.ElapsedMilliseconds + duration : 0;
        if (!appearing && _content == next) return;
        _reduce = _settings.ReduceMotion || !SystemInformation.IsMenuAnimationEnabled || SystemInformation.HighContrast;
        _hiding = false;
        _hot = false;
        if (appearing || next.State != _content.State) _changed = _clock.ElapsedMilliseconds;
        _content = next;
        AccessibleName = next.Title + "，" + next.Caption + (_task == null ? "" : "，" + _task);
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
