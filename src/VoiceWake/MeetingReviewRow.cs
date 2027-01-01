using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed class MeetingReviewRow : Panel
{
    private readonly Tick _tick = new();
    private readonly Label _label = Caption("", 10.6f), _meta = Caption("", 9.2f);
    private readonly LibraryAction _edit = new("", "\uE70F", ActionStyle.Plain),
        _quote = new("", "\uE8A7", ActionStyle.Plain);
    private readonly ToolTip _tips = new();
    private bool _past, _divider;

    internal MeetingPoint Point { get; private set; }
    internal bool Exists { get; private set; }
    internal bool Decision { get; }
    internal bool Chosen
    {
        get => !Decision && !Exists && _tick.Checked;
        set { if (!Decision && !Exists) _tick.Checked = value; }
    }
    internal event Action? Changed;

    internal MeetingReviewRow(MeetingPoint point, bool decision, bool exists, Action<string> read, Action<MeetingReviewRow> edit)
    {
        DoubleBuffered = true;
        Point = point;
        Decision = decision;
        _label.AutoSize = _meta.AutoSize = false;
        _label.AutoEllipsis = _meta.AutoEllipsis = true;
        _label.TextAlign = _meta.TextAlign = ContentAlignment.MiddleLeft;
        _quote.Click += (_, _) => read(Point.Quote);
        _edit.Click += (_, _) => edit(this);
        _tick.CheckedChanged += (_, _) => { Invalidate(); Changed?.Invoke(); };
        _label.Click += (_, _) =>
        {
            if (Decision || Exists) read(Point.Quote);
            else Chosen = !Chosen;
        };
        _meta.Click += (_, _) => { if (!Exists) edit(this); };
        _tips.SetToolTip(_edit, "编辑待办和提醒时间");
        _tips.SetToolTip(_quote, "定位到原文");
        Controls.AddRange([_tick, _label, _meta, _edit, _quote]);
        SetPoint(point, exists);
    }

    internal void SetPoint(MeetingPoint point, bool exists)
    {
        Point = point;
        Exists = exists;
        _tick.Visible = !Decision;
        _tick.Enabled = !exists;
        _tick.AccessibleName = "选择待办 " + point.Title;
        _edit.Visible = !Decision && !exists;
        _edit.AccessibleName = "编辑 " + point.Title;
        _quote.Visible = point.Quote.Length > 0;
        _quote.AccessibleName = "查看原文 " + point.Title;
        _label.Text = point.Title;
        _label.ForeColor = exists ? LibraryUi.Subtle : Ink;
        _label.Cursor = Cursors.Hand;
        _meta.Cursor = exists ? Cursors.Default : Cursors.Hand;
        _past = !exists && point.Due <= DateTimeOffset.Now;
        if (exists) _tick.Checked = true;
        DisplayDetails();
    }

    internal bool RefreshTime()
    {
        bool expired = !Exists && Point.Due <= DateTimeOffset.Now;
        if (_past == expired) return false;
        _past = expired;
        DisplayDetails();
        return true;
    }

    private void DisplayDetails()
    {
        string due = Exists ? "已添加" : Point.Due is { } at
            ? (_past ? "已过期   " : "") + LibraryUi.DueDate(at) : "";
        _meta.Text = string.Join("    ·    ", new[] { Point.Owner, due }.Where(t => t != ""));
        _meta.ForeColor = _past ? ErrorColor : LibraryUi.Subtle;
        _tips.SetToolTip(_meta, _past ? "请调整或移除已过的时间" : _meta.Text);
        _tips.SetToolTip(_label, Point.Title);
        if (Width > 0) LayoutRow();
        Invalidate();
    }

    internal int Arrange(int width, int top, bool divider = false)
    {
        if (_divider != divider) { _divider = divider; Invalidate(); }
        SetBounds(0, top, width, LogicalToDeviceUnits(Decision ? 41 : 65));
        LayoutRow();
        return Height;
    }

    private void LayoutRow()
    {
        int D(int n) => LogicalToDeviceUnits(n);
        int start = D(Decision ? 27 : 37);
        _quote.SetBounds(Width - D(35), (Height - D(32)) / 2, D(32), D(32));
        _edit.SetBounds(Width - D(Point.Quote == "" ? 35 : 71), _quote.Top, D(32), D(32));
        int w = Math.Max(D(15), Width - start - D(Decision || Exists || Point.Quote == "" ? 42 : 76));
        _tick.SetBounds(0, (Height - D(34)) / 2, D(32), D(34));
        _meta.Visible = !Decision && _meta.Text != "";
        bool twoLines = !Decision && _meta.Text != "";
        _label.SetBounds(start, twoLines ? D(8) : 1, w, twoLines ? D(25) : Height - 2);
        _meta.SetBounds(start, D(33), w, D(23));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Decision)
        {
            int d = LogicalToDeviceUnits(6);
            using var dot = new SolidBrush(Blue);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillEllipse(dot, LogicalToDeviceUnits(9), (Height - d) / 2, d, d);
        }
        else if (_divider)
        {
            using var pen = new Pen(LibraryUi.Hairline);
            e.Graphics.DrawLine(pen, _label.Left, Height - 1, Width, Height - 1);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tips.Dispose();
        base.Dispose(disposing);
    }

    private sealed class Tick : CheckBox
    {
        internal Tick()
        {
            AutoSize = false;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (HC) { base.OnPaint(e); return; }
            var g = e.Graphics;
            g.Clear(Surface);
            int d = LogicalToDeviceUnits(19);
            var rect = new Rectangle((Width - d) / 2, (Height - d) / 2, d, d);
            Box(g, rect, LogicalToDeviceUnits(6), Checked ? Enabled ? Blue : Side : Surface,
                !Checked ? Color.FromArgb(179, 191, 209) : null);
            if (Checked) Symbol(g, "\uE73E", 9.4f, rect, Enabled ? Surface : Muted);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}
