using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed class VoicePicker : SettingsButton
{
    private readonly ContextMenuStrip _choices = new();
    internal string VoiceId { get; private set; } = "";
    internal event EventHandler? SelectionChanged;

    internal VoicePicker(string current) : base("", false)
    {
        Size = new Size(140, 32);
        AccessibleRole = AccessibleRole.ButtonDropDown;
        void Add(string label, string id)
        {
            var option = new ToolStripMenuItem(label) { Checked = current == id };
            if (option.Checked) { VoiceId = id; Text = label; }
            option.Click += (_, _) =>
            {
                if (VoiceId == id) return;
                foreach (ToolStripMenuItem item in _choices.Items) item.Checked = item == option;
                VoiceId = id;
                Text = label;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            };
            _choices.Items.Add(option);
        }
        Add("晓晓 · 女声", "zh-CN-XiaoxiaoNeural");
        Add("云希 · 男声", "zh-CN-YunxiNeural");
        Add("晓伊 · 女声", "zh-CN-XiaoyiNeural");
        Add("云健 · 男声", "zh-CN-YunjianNeural");
        if (VoiceId.Length == 0) Add(current, current);
        Click += (_, _) =>
        {
            _choices.MinimumSize = new Size(Width, 0);
            _choices.Show(this, 0, Height);
        };
    }

    protected override void DrawCaption(Graphics g, Color color)
    {
        int side = LogicalToDeviceUnits(30);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(side / 2, 0, Width - side * 3 / 2, Height), color, LeftText);
        Symbol(g, "\uE70D", 8, new Rectangle(Width - side, 0, side, Height), color);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _choices.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>A group of native radio buttons keeps selection and keyboard navigation in sync.</summary>
internal sealed class ScalePicker : Panel
{
    internal int Percent { get; private set; }
    internal event EventHandler? SelectionChanged;

    internal ScalePicker(int current)
    {
        DoubleBuffered = true;
        Size = new Size(182, 32);
        int index = 0;
        foreach (var value in new[] { AppSettings.CompactScale, 90, 100 })
        {
            var choice = new Segment
            {
                Text = value + "%", Checked = value == current, Cursor = Cursors.Hand,
                Appearance = Appearance.Button, Bounds = new Rectangle(4 + index++ * 58, 3, 58, 26),
                BackColor = Hover, AccessibleName = "胶囊大小 " + value + "%"
            };
            choice.CheckedChanged += (_, _) =>
            {
                if (!choice.Checked) return;
                Percent = value;
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            };
            Controls.Add(choice);
        }
        Percent = current;
    }

    protected override void OnPaint(PaintEventArgs e) =>
        Box(e.Graphics, ClientRectangle, LogicalToDeviceUnits(9), Hover);

    private sealed class Segment : RadioButton
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Checked || Focused && ShowFocusCues)
                Box(g, ClientRectangle, LogicalToDeviceUnits(6), Surface, Focused && ShowFocusCues ? Blue : Edge);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Checked ? Ink : Muted, CenterText);
        }
    }
}

/// <summary>The real renderer with synthetic levels only. Pause frames while the page is hidden.</summary>
internal sealed class CapsuleSample : Control
{
    private readonly CapsuleRenderer _renderer = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };
    private Bitmap? _canvas;
    private readonly float[] _levels = [.2f, .5f, .95f, .3f, .6f, .75f, .3f, .1f];
    private int _scale;
    private bool _reduce;

    internal CapsuleSample()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "悬浮窗大小预览";
        _renderer.SetContent(new(CapsuleState.Listen, "帮我打开浏览器，查一下天气", "正在听"));
        _renderer.CurrentWidth = _renderer.DesiredWidth;
        _timer.Tick += (_, _) => Invalidate();
        VisibleChanged += (_, _) => RefreshTimer();
    }

    internal void Configure(int scale, bool reduce)
    {
        _scale = scale;
        _reduce = reduce;
        RefreshTimer();
        Invalidate();
    }

    private void RefreshTimer() =>
        _timer.Enabled = Visible && IsHandleCreated && !_reduce && FindForm()?.WindowState != FormWindowState.Minimized;

    protected override void OnPaint(PaintEventArgs e)
    {
        RefreshTimer();
        Box(e.Graphics, ClientRectangle, LogicalToDeviceUnits(12), Side);
        var size = CapsuleRenderer.CanvasSize(DeviceDpi, _scale, new Size(Width, Width));
        if (_canvas?.Size != size)
        {
            _canvas?.Dispose();
            _canvas = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        }
        float t = _reduce ? 0 : (Environment.TickCount64 % 300000) / 1000f;
        for (int i = 0; i < _levels.Length; i++) _levels[i] = CapsulePreview.SampleLevel(t - i * .04f);
        _renderer.Paint(_canvas, t, .45f, _levels, false, reducedMotion: _reduce);
        e.Graphics.DrawImageUnscaled(_canvas, (Width - size.Width) / 2, (Height - size.Height) / 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _canvas?.Dispose();
            _renderer.Dispose();
        }
        base.Dispose(disposing);
    }
}
