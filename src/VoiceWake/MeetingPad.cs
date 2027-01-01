using System.Collections.Concurrent;
using System.Diagnostics;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal delegate bool BeginTranscription(Action<string> line, Action<string> fault, out string error);

// The microphone is never armed by opening the pad. The UI owns the draft.
// Callbacks put text on a queue so that final words survive an asynchronous stop.
internal sealed partial class MeetingPad : ModernWindow
{
    private readonly ClipLibrary _library;
    private readonly BeginTranscription _begin;
    private readonly Action<bool> _pause;
    private readonly Func<Task> _end;
    private readonly Func<float> _level;
    private readonly TextBox _subject = new() { BorderStyle = BorderStyle.None, PlaceholderText = "会议主题",
        AccessibleName = "会议主题", Font = new("Microsoft YaHei UI", 15f, FontStyle.Bold), ForeColor = Ink, MaxLength = 100 };
    private readonly TextBox _text = new() { BorderStyle = BorderStyle.None, Multiline = true, AcceptsReturn = true,
        AccessibleName = "会议正文", PlaceholderText = "记下要点，或粘贴已有记录…", MaxLength = 0,
        ScrollBars = ScrollBars.Vertical, Font = new("Microsoft YaHei UI", 11f), ForeColor = Ink };
    private readonly LibraryAction _start = new("开始转写", "\uE720", ActionStyle.Tint),
        _other = new("暂停"), _save = new("保存笔记"), _organize = new("保存并整理", "\uE8FD", ActionStyle.Primary);
    private readonly Label _status = Caption("", 10.4f, true), _detail = Caption("", 9.1f), _hint = Caption("", 9.3f);
    private readonly Panel _meter = new();
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 110 };
    private readonly Stopwatch _clock = new();
    private readonly string _initial;
    private string? _error;
    private bool _confirm, _paused, _stopping;
    private readonly float[] _levels = new float[11];
    internal bool Active { get; private set; }
    internal Clip? Saved { get; private set; }
    internal bool Review { get; private set; }
    internal event Action? StateChanged;
    internal string StatusText => !Active ? "会议笔记 · 指令暂停" :
        _stopping ? "正在结束转写" : _paused ? "转写已暂停" : "会议转写中";

    internal MeetingPad(ClipLibrary library, string title, BeginTranscription begin, Action<bool> pause,
        Func<Task> end, Func<float> level) : base(false, 52, radius: 19)
    {
        (_library, _begin, _pause, _end, _level) = (library, begin, pause, end, level);
        SuspendLayout();
        Text = "会议笔记 · SpeakDive";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new(628, 478);
        var heading = Caption("会议笔记", 10.6f, true);
        heading.Location = new(26, 18);
        heading.ForeColor = Blue;
        var date = Caption(DateTime.Now.ToString("M 月 d 日  ·  dddd", System.Globalization.CultureInfo.GetCultureInfo("zh-CN")), 9.4f);
        date.Location = new(112, 20);
        _initial = _subject.Text = ClipLibrary.First(title, 100);
        _subject.Bounds = new(28, 157, 572, 36);
        var viewport = new LibraryViewport(_text) { Bounds = new(28, 206, 580, 187) };
        var band = new Panel { Bounds = new(24, 57, 580, 76), BackColor = LibraryUi.Canvas };
        band.Paint += (_, e) =>
        {
            e.Graphics.Clear(Surface);
            Box(e.Graphics, band.ClientRectangle, LogicalToDeviceUnits(15), LibraryUi.Canvas);
        };
        _meter.Bounds = new(11, 13, 61, 50);
        _meter.BackColor = LibraryUi.Canvas;
        _meter.Paint += (_, e) => PaintLevel(e.Graphics);
        _status.Location = new(80, 13);
        _detail.Location = new(80, 40);
        _status.BackColor = _detail.BackColor = LibraryUi.Canvas;
        _other.Bounds = new(329, 19, 79, 38);
        _start.Bounds = new(418, 19, 145, 38);
        band.Controls.AddRange([_meter, _status, _detail, _other, _start]);
        var line = new Panel { Bounds = new(0, 409, 628, 1), BackColor = LibraryUi.Hairline };
        _hint.AutoSize = false;
        _hint.TextAlign = ContentAlignment.MiddleLeft;
        _hint.Bounds = new(26, 415, 308, 56);
        _save.Bounds = new(342, 423, 108, 40);
        _organize.Bounds = new(460, 423, 144, 40);
        Controls.AddRange([_subject, viewport, heading, date, band, line, _hint, _save, _organize]);
        _text.TextChanged += (_, _) => RefreshSave();
        _start.Click += async (_, _) =>
        {
            if (Active) await StopAsync();
            else if (_confirm) Start();
            else { _confirm = true; UpdateBand(); _other.Focus(); }
        };
        _other.Click += (_, _) =>
        {
            if (_confirm) _confirm = false;
            else if (Active && !_stopping)
            {
                _pause(_paused = !_paused);
                if (_paused) _clock.Stop(); else _clock.Start();
            }
            UpdateBand();
        };
        _tick.Tick += async (_, _) =>
        {
            Drain();
            if ((_error != null || _text.TextLength >= 63000) && !_stopping)
            {
                _error ??= "接近字数上限，转写已停止，请保存后新建笔记。";
                await StopAsync();
                return;
            }
            if (!_paused && !_stopping)
            {
                Array.Copy(_levels, 1, _levels, 0, _levels.Length - 1);
                _levels[^1] = Math.Clamp(_level(), 0, 1);
                _meter.Invalidate();
                _status.Text = StatusText + "   " + _clock.Elapsed.ToString(@"hh\:mm\:ss");
            }
        };
        _organize.Click += (_, _) => Store(true);
        _save.Click += (_, _) => Store(false);
        ResumeLayout(true);
        UpdateBand();
        Shown += (_, _) => { if (_initial == "") _subject.Focus(); else _text.Focus(); };
    }

    private void PaintLevel(Graphics g)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int D(int n) => LogicalToDeviceUnits(n);
        var ink = Active && !_paused ? Blue : LibraryUi.Faint;
        using var pen = new Pen(ink, D(3)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        for (int i = 0; i < _levels.Length; i++)
        {
            int x = _meter.Width / 2 + D(5 * (i - 5)), y = _meter.Height / 2;
            int h = D(Active && !_paused ? 2 + (int)(_levels[i] * 17) : i switch { 3 => 11, 7 => 14, 2 or 6 or 8 => 7, 4 or 5 => 4, _ => 2 });
            g.DrawLine(pen, x, y - h, x, y + h);
        }
    }

    private void UpdateBand()
    {
        _status.Text = Active ? StatusText + "   " + _clock.Elapsed.ToString(@"hh\:mm\:ss") :
            _confirm ? "所有参会人都同意转写吗？" : "本机转写";
        _detail.Text = _confirm ? "只在本机识别，不保存音频" : Active ? "语音指令已暂停" : "仅使用麦克风，不保存音频";
        _start.Text = Active ? "结束转写" : _confirm ? "已获同意，开始" : "开始转写";
        _start.Glyph = Active ? "\uE71A" : _confirm ? "" : "\uE720";
        _start.Style = _confirm ? ActionStyle.Primary : ActionStyle.Tint;
        _other.Style = ActionStyle.Plain;
        _other.Text = _confirm ? "取消" : _paused ? "继续" : "暂停";
        _other.Visible = _confirm || Active;
        _other.Enabled = !_stopping;
        _meter.Invalidate();
        RefreshSave();
        StateChanged?.Invoke();
    }

    private void RefreshSave()
    {
        bool full = _text.TextLength > 64000;
        _save.Enabled = _organize.Enabled = !Active && !full && _text.TextLength > 0;
        _start.Enabled = !_stopping && (Active || _text.TextLength < 63000);
        _hint.ForeColor = full || _error != null ? ErrorColor : Muted;
        _hint.Text = full ? "超过 64,000 字，请拆分后保存" : _error ??
            (Active ? "结束转写后即可保存" : _text.TextLength == 0 ? "笔记仅保存在本机" : $"{_text.TextLength:N0} 字  ·  尚未保存");
    }

    private void Start()
    {
        _confirm = false;
        _error = null;
        if (_begin(_lines.Enqueue, reason => Interlocked.Exchange(ref _error, reason), out var error))
        {
            Active = true;
            _clock.Start();
            _tick.Start();
        }
        else _error = error;
        UpdateBand();
    }

    private void Drain()
    {
        while (_lines.TryDequeue(out var line))
        {
            int start = _text.SelectionStart, length = _text.SelectionLength;
            bool tail = start == _text.TextLength;
            _text.AppendText((_text.TextLength == 0 ? "" : Environment.NewLine) + line);
            if (tail) _text.ScrollToCaret();
            else _text.Select(start, length);
        }
    }

    private async Task StopAsync()
    {
        if (!Active || _stopping) return;
        _stopping = true;
        _tick.Stop();
        _clock.Stop();
        UpdateBand();
        try
        {
            await _end();
            Drain();
            Active = _paused = false;
            Array.Clear(_levels);
        }
        catch (Exception ex)
        {
            Log.Warn("meeting stop: " + ex.GetType().Name);
            _error = "结束转写失败，请重试。";
        }
        finally { _stopping = false; UpdateBand(); }
    }

    private void Store(bool review)
    {
        if (Active || Saved != null) return;
        try
        {
            string title = _subject.Text.Trim();
            if (title.Length == 0) title = DateTime.Now.ToString("M 月 d 日 HH:mm") + " · 会议笔记";
            Saved = _library.Save(new Clip("", title, _text.Text, "工作", "速记", "会议笔记",
                default, default, ["会议笔记"]));
            Review = review;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (InvalidOperationException ex) { _error = ex.Message; RefreshSave(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _confirm) { _confirm = false; UpdateBand(); return true; }
        if (keyData == (Keys.Control | Keys.S)) { _save.PerformClick(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && Saved == null)
        {
            if (Active)
            {
                e.Cancel = true;
                if (!_stopping) _ = StopAsync();
            }
            else if ((_text.TextLength > 0 || _subject.Text != _initial) &&
                MessageBox.Show(this, "笔记还没有保存，确定丢弃吗？", "会议笔记",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tick.Dispose();
        base.Dispose(disposing);
    }
}
