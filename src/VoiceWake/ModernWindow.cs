using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Native client area with a draggable header. Coordinates in the constructor
// are logical pixels, including on a monitor change.
internal class ModernWindow : Form
{
    private readonly int _header, _radius;
    private readonly bool _resize;
    private readonly List<Button> _captions = [];
    private Rectangle? _restore;
    private Size _roundedSize;

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr w, IntPtr l);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int x, int y, int right, int bottom, int dx, int dy);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    protected ModernWindow(bool resizable = false, int headerHeight = 60, bool captions = true, int radius = 16)
    {
        _header = headerHeight;
        _radius = radius;
        _resize = resizable;
        BackColor = Surface;
        ForeColor = Ink;
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = MinimizeBox = resizable;
        ShowIcon = false;
        if (!captions) return;
        if (_resize)
        {
            AddCaption("最小化", 0, () => WindowState = FormWindowState.Minimized);
            AddCaption("最大化", 1, ToggleSize);
        }
        AddCaption("关闭", 2, Close);
    }

    private void AddCaption(string name, int kind, Action click)
    {
        var button = new CaptionButton(kind) { AccessibleName = name, TabStop = false };
        button.Click += (_, _) => click();
        _captions.Add(button);
        Controls.Add(button);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ClassStyle |= 0x20000; // CS_DROPSHADOW
            if (_resize) p.Style |= 0x00020000 | 0x00010000; // taskbar minimize and maximize
            return p;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        LayoutChrome();
        BindDrag(this);
    }

    private void BindDrag(Control parent)
    {
        parent.MouseDown += Drag;
        foreach (Control c in parent.Controls)
        {
            if (c is not (Label or PictureBox or Panel) || c is LinkLabel || c.Cursor == Cursors.Hand) continue;
            if (c.PointToScreen(Point.Empty).Y - PointToScreen(Point.Empty).Y < LogicalToDeviceUnits(_header))
                BindDrag(c);
        }
    }

    private void Drag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || sender is not Control c || c.Cursor == Cursors.Hand) return;
        Point p = PointToClient(c.PointToScreen(e.Location));
        int edge = HitEdge(p);
        if (edge == 0 && (p.Y > LogicalToDeviceUnits(_header) || c is Panel && c.Controls.OfType<TextBoxBase>().Any())) return;
        if (e.Clicks == 2 && _resize) { ToggleSize(); return; }
        if (_restore.HasValue) return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1, edge != 0 ? edge : 2, IntPtr.Zero);
    }

    private void ToggleSize()
    {
        if (_restore is { } normal) { _restore = null; Bounds = normal; }
        else
        {
            _restore = Bounds;
            Bounds = Screen.FromControl(this).WorkingArea;
        }
        _captions[1].AccessibleName = _restore == null ? "最大化" : "还原";
        _captions[1].Invalidate();
        LayoutChrome();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutChrome(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _roundedSize = Size.Empty;
        LayoutChrome();
    }

    private void LayoutChrome()
    {
        if (!IsHandleCreated || IsDisposed || WindowState == FormWindowState.Minimized || ClientSize.IsEmpty) return;
        int D(int n) => LogicalToDeviceUnits(n);
        if (_roundedSize != ClientSize)
        {
            _roundedSize = ClientSize;
            if (_restore != null || _radius <= 0 || HC) Region = null;
            else
            {
                int d = D(_radius * 2);
                var shape = CreateRoundRectRgn(0, 0, Width + 1, Height + 1, d, d);
                if (shape != IntPtr.Zero)
                {
                    try { Region = Region.FromHrgn(shape); }
                    finally { DeleteObject(shape); }
                }
            }
        }
        for (int i = 0; i < _captions.Count; i++)
        {
            var c = _captions[i];
            c.SetBounds(ClientSize.Width - D(11 + (_captions.Count - i) * 36),
                Math.Max(D(5), (D(_header) - D(32)) / 2), D(32), D(32));
            c.BringToFront();
        }
    }

    private int HitEdge(Point pt)
    {
        if (!_resize || _restore.HasValue || WindowState != FormWindowState.Normal) return 0;
        int d = LogicalToDeviceUnits(6);
        bool left = pt.X < d, right = pt.X >= Width - d;
        if (pt.Y < d) return left ? 13 : right ? 14 : 12;
        if (pt.Y >= Height - d) return left ? 16 : right ? 17 : 15;
        return left ? 10 : right ? 11 : 0;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x112 && _resize && ((m.WParam.ToInt64() & 0xfff0) == 0xf030))
        { ToggleSize(); return; }
        base.WndProc(ref m);
        if (m.Msg == 0x84 && (int)m.Result == 1)
        {
            int hit = HitEdge(PointToClient(new Point(unchecked((int)m.LParam.ToInt64()))));
            if (hit != 0) m.Result = hit;
        }
    }

    private sealed class CaptionButton(int kind) : Button
    {
        private bool _hover;
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Surface);
            if (_hover) Box(g, ClientRectangle, LogicalToDeviceUnits(10),
                kind == 2 && !HC ? Color.FromArgb(255, 235, 237) : Hover);
            g.TranslateTransform(Width / 2f, Height / 2f);
            g.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(_hover && kind == 2 ? ErrorColor : Muted, 1.35f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (kind == 0) g.DrawLine(pen, -5, 0, 5, 0);
            else if (kind == 1 && Parent is ModernWindow { _restore: not null })
            {
                g.DrawRectangle(pen, -5, -3, 8, 8);
                g.DrawLines(pen, new Point[] { new(-3,-5), new(5,-5), new(5,3) });
            }
            else if (kind == 1) g.DrawRectangle(pen, -4.5f, -4.5f, 9, 9);
            else { g.DrawLine(pen, -4.5f, -4.5f, 4.5f, 4.5f); g.DrawLine(pen, -4.5f, 4.5f, 4.5f, -4.5f); }
        }
    }
}
