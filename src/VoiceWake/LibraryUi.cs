using System.Runtime.InteropServices;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Compact controls shared by the library and its editor. Keep everything native
// (including the list box and text selection) for scaling and keyboard support.
internal static class LibraryUi
{
    internal static Color Canvas => HC ? Side : Color.FromArgb(246, 248, 251);
    internal static Color SoftBlue => HC ? Selected : Color.FromArgb(234, 242, 255);
    internal static Color Hairline => HC ? Line : Color.FromArgb(233, 237, 243);
    internal static Color Subtle => HC ? Ink : Color.FromArgb(90, 100, 117);
    internal static Color Faint => HC ? Muted : Color.FromArgb(111, 122, 140);
    internal static Color Late => HC ? ErrorColor : Color.FromArgb(171, 82, 35);

    internal static string Glyph(string source) => source switch
    {
        "语音" => "\uE720", "剪贴板" => "\uE77F", "图片" => "\uE91B", "文件" => "\uE8A5",
        "链接" => "\uE71B", _ => "\uE70F"
    };

    internal static Color Accent(string group) => HC ? Ink : group switch
    {
        "灵感" => Color.FromArgb(136, 91, 196), "工作" => Color.FromArgb(54, 108, 198),
        "学习" => Color.FromArgb(36, 135, 133), "生活" => Color.FromArgb(176, 106, 76),
        "出行" => Color.FromArgb(60, 135, 87), "待办" => Color.FromArgb(193, 121, 33), _ => Muted
    };

    internal static string When(DateTimeOffset value)
    {
        var date = value.LocalDateTime;
        return (DateTime.Today - date.Date).Days switch
        {
            0 => date.ToString("HH:mm"), 1 => "昨天",
            _ => date.ToString(date.Year == DateTime.Now.Year ? "M 月 d 日" : "yyyy/M/d")
        };
    }

    internal static string DueDate(DateTimeOffset value)
    {
        var date = value.LocalDateTime;
        var day = (date.Date - DateTime.Today).Days switch
        {
            0 => "今天", 1 => "明天", _ => date.ToString(date.Year == DateTime.Now.Year ? "M 月 d 日" : "yyyy/M/d")
        };
        return day + " " + date.ToString("HH:mm");
    }

    internal static string ShortDue(DateTimeOffset due) => due.LocalDateTime.Date == DateTime.Today.AddDays(-1)
        ? $"昨天 {due.LocalDateTime:HH:mm}" : due.LocalDateTime.ToString("M/d HH:mm");
}

internal sealed class LibraryTab : Button
{
    internal readonly string Key;
    private readonly string _icon;
    private bool _hover;
    internal bool Current { get; private set; }
    private string? _count;

    internal LibraryTab(string key, string icon)
    {
        Key = key;
        Text = key;
        _icon = icon;
        DoubleBuffered = true;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
    }

    internal void UpdateTab(string key, int count)
    {
        Current = key == Key;
        _count = count < 0 ? null : count.ToString();
        AccessibleName = _count == null ? Key : $"{Key}，{_count} 条";
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int D(int v) => LogicalToDeviceUnits(v);
        g.Clear(LibraryUi.Canvas);
        var fg = Current ? HC ? SystemColors.HighlightText : Blue : _hover ? Ink : LibraryUi.Subtle;
        Box(g, ClientRectangle, D(10), Current ? HC ? Selected : Color.FromArgb(228, 237, 252) : _hover ? Surface : LibraryUi.Canvas,
            Focused && ShowFocusCues ? Blue : null);
        if (_icon.Length > 0) Symbol(g, _icon, 10.5f, new(D(9), 0, D(20), Height), fg);
        else
        {
            using var brush = new SolidBrush(Current && HC ? fg : LibraryUi.Accent(Key));
            var mode = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(brush, D(15), (Height - D(8)) / 2, D(8), D(8));
            g.SmoothingMode = mode;
        }
        var label = new Rectangle(D(37), 0, Width - D(43), Height);
        TextRenderer.DrawText(g, Text, Font, label, fg, LeftText);
        var count = new Rectangle(Width - D(48), 0, D(37), Height);
        if (_count != null)
            TextRenderer.DrawText(g, _count == "0" && !Current ? "" : _count, Font, count, Current ? fg : LibraryUi.Faint, LeftText | TextFormatFlags.Right);
        else Symbol(g, "\uE76C", 8, count, Muted);
    }
}

internal sealed class LibraryList : ListBox
{
    private readonly Font _heading = new("Microsoft YaHei UI", 10.8f, FontStyle.Bold);
    private readonly Font _small = new("Microsoft YaHei UI", 9.1f);
    private readonly Font _time = new("Microsoft YaHei UI", 9.6f, FontStyle.Bold);
    private bool _timeline;
    private int _hover = -1;
    private sealed class Item(Clip clip, Func<Clip, string> excerpt)
    {
        internal Clip Clip { get; } = clip;
        private string? _snippet;
        internal string Snippet => _snippet ??= excerpt(Clip).ReplaceLineEndings(" ");
        public override string ToString() => Clip.Due is { } due && !Clip.Done
            ? $"{Clip.Title}，{LibraryUi.DueDate(due)} {ClipSchedule.Label(Clip.Repeat)}"
            : $"{Clip.Title}，{Clip.Source}，{Clip.Group}";
    }

    internal Clip? Current => (SelectedItem as Item)?.Clip;

    internal LibraryList()
    {
        AccessibleName = "收藏列表";
        AccessibleDescription = "方向键选择，按回车编辑";
        ScrollAlwaysVisible = true;
        IntegralHeight = false;
        BorderStyle = BorderStyle.None;
        DrawMode = DrawMode.OwnerDrawFixed;
        BackColor = Surface;
        Cursor = Cursors.Hand;
        HandleCreated += (_, _) => ScaleRows();
        DpiChangedAfterParent += (_, _) => ScaleRows();
    }

    private void ScaleRows() => ItemHeight = LogicalToDeviceUnits(_timeline ? 76 : 98);

    internal void LoadItems(Clip[] items, string query, string? id, bool timeline = false)
    {
        _hover = -1;
        BeginUpdate();
        try
        {
            _timeline = timeline;
            ScaleRows();
            AccessibleName = timeline ? "日程列表" : "收藏列表";
            Items.Clear();
            var excerpt = ClipLibrary.ExcerptFor(query, 88);
            foreach (var entry in items) Items.Add(new Item(entry, excerpt));
            if (items.Length > 0) SelectedIndex = Math.Max(0, Array.FindIndex(items, e => e.Id == id));
        }
        finally { EndUpdate(); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = IndexFromPoint(e.Location);
        if (_hover == index) return;
        _hover = index;
        Cursor = index < 0 ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        int D(int v) => LogicalToDeviceUnits(v);
        var row = (Item)Items[e.Index];
        var item = row.Clip;
        var g = e.Graphics;
        var r = e.Bounds;
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        Color ink = selected && HC ? SystemColors.HighlightText : Ink;
        Color muted = selected && HC ? ink : LibraryUi.Subtle;
        using var brush = new SolidBrush(Surface);
        g.FillRectangle(brush, r);
        var fill = selected ? LibraryUi.SoftBlue : _hover == e.Index ? LibraryUi.Canvas : Surface;
        if (_timeline && item.Due is { } due)
        {
            DrawTimeSlot(e, item, due, fill, selected, ink, muted);
            return;
        }
        Box(g, Rectangle.Inflate(r, -1, -D(3)), D(12), fill, selected && Focused && ShowFocusCues ? Blue : null);
        int x = D(13), w = r.Width - x * 2;
        int titleX = x;
        if (item.Pinned || item.Done)
        {
            Symbol(g, item.Done ? "\uE73E" : "\uE718", 9f, new(x, r.Top + D(12), D(15), D(21)), selected && HC ? ink : Blue);
            titleX += D(19);
        }
        TextRenderer.DrawText(g, item.Title, _heading, new Rectangle(titleX, r.Top + D(12), r.Right - titleX - x, D(21)), ink, LeftText);
        TextRenderer.DrawText(g, row.Snippet, Font, new Rectangle(x, r.Top + D(37), w, D(19)), muted, LeftText);
        if (!item.Done && item.Due is { } scheduled)
        {
            Color color = selected && HC ? ink : scheduled < DateTimeOffset.Now ? LibraryUi.Late : Blue;
            Symbol(g, item.Repeat == null ? "\uE823" : "\uE8EE", 9.4f, new(x, r.Top + D(63), D(14), D(19)), color);
            string repeat = item.Repeat == null ? "" : $"  ·  {ClipSchedule.Label(item.Repeat)}";
            TextRenderer.DrawText(g, LibraryUi.DueDate(scheduled) + repeat, _small,
                new Rectangle(x + D(19), r.Top + D(63), w - D(19), D(19)), color, LeftText);
            return;
        }
        Symbol(g, LibraryUi.Glyph(item.Source), 9.4f, new(x, r.Top + D(63), D(14), D(19)), muted);
        TextRenderer.DrawText(g, item.Source + "  ·  " + item.Group, _small,
            new Rectangle(x + D(19), r.Top + D(63), w - D(97), D(19)), muted, LeftText);
        TextRenderer.DrawText(g, LibraryUi.When(item.Created), _small,
            new Rectangle(r.Right - x - D(78), r.Top + D(63), D(78), D(19)), muted, LeftText | TextFormatFlags.Right);
    }

    private void DrawTimeSlot(DrawItemEventArgs e, Clip item, DateTimeOffset due, Color fill, bool selected, Color ink, Color muted)
    {
        int D(int n) => LogicalToDeviceUnits(n);
        var g = e.Graphics;
        var r = e.Bounds;
        bool late = due < DateTimeOffset.Now;
        Color accent = late ? LibraryUi.Late : Blue;
        Color timeColor = selected && HC ? ink : accent;
        int center = D(13), mid = r.Top + D(22);
        using var rail = new Pen(HC ? Muted : Color.FromArgb(222, 231, 245), D(1));
        if (e.Index > 0) g.DrawLine(rail, center, r.Top, center, mid - D(6));
        if (e.Index + 1 < Items.Count) g.DrawLine(rail, center, mid + D(6), center, r.Bottom);
        Box(g, new(center - D(5), mid - D(5), D(10), D(10)), D(5), selected ? accent : Surface, accent);
        int left = D(26), x = D(38), end = r.Right - D(12);
        Box(g, new(left, r.Top + D(3), r.Width - left - 1, r.Height - D(6)), D(12), fill,
            selected && Focused && ShowFocusCues ? Blue : null);
        string clock = due.LocalDateTime.Date < DateTime.Today ? LibraryUi.ShortDue(due) : due.LocalDateTime.ToString("HH:mm");
        string label = late ? $"{clock}  逾期" : clock;
        var bounds = new Rectangle(x, r.Top + D(11), end - x, D(22));
        TextRenderer.DrawText(g, label, _time, bounds, timeColor, LeftText);
        if (item.Repeat != null)
        {
            string repeat = ClipSchedule.Label(item.Repeat);
            int labelW = TextRenderer.MeasureText(g, label, _time, bounds.Size, LeftText).Width;
            int ruleW = TextRenderer.MeasureText(g, repeat, _small, bounds.Size, LeftText).Width;
            int iconX = end - D(20);
            if (iconX - ruleW > x + labelW + D(7))
            {
                TextRenderer.DrawText(g, repeat, _small, bounds, muted, LeftText | TextFormatFlags.Right);
                iconX -= ruleW;
            }
            Symbol(g, "\uE8EE", 9.5f, new(iconX, bounds.Y, D(14), bounds.Height), muted);
        }
        TextRenderer.DrawText(g, item.Title, _heading, new Rectangle(x, r.Top + D(36), end - x, D(23)), ink, LeftText);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _heading.Dispose(); _small.Dispose(); _time.Dispose(); }
        base.Dispose(disposing);
    }
}


// The native list and edit controls still own scrolling, selection and keyboard
// accessibility. Only their non-client scroll track is covered by this narrow grip.
internal sealed class LibraryViewport : Panel
{
    private readonly Control _content;
    private readonly Rail _rail;
    private readonly ClippedTrack _track = new();
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    internal LibraryViewport(Control content)
    {
        BackColor = content.BackColor;
        _content = content;
        _rail = new Rail(content);
        Controls.AddRange([_rail, content]);
        content.HandleCreated += (_, _) => _track.AssignHandle(content.Handle);
        content.HandleDestroyed += (_, _) => _track.ReleaseHandle();
        content.KeyUp += (_, _) => _rail.Invalidate();
        content.MouseWheel += (_, _) => _rail.Invalidate();
        content.MouseUp += (_, _) => _rail.Invalidate();
        content.TextChanged += (_, _) => _rail.Invalidate();
        if (content is ListBox list) list.SelectedIndexChanged += (_, _) => _rail.Invalidate();
        Resize += (_, _) => Arrange();
        DpiChangedAfterParent += (_, _) => Arrange();
        HandleCreated += (_, _) => Arrange();
    }

    private void Arrange()
    {
        int track = HC ? 0 : LogicalToDeviceUnits(9);
        int width = HC ? 0 : GetSystemMetricsForDpi(2, (uint)DeviceDpi);
        _content.SetBounds(0, 0, Width - track + width, Height);
        _rail.SetBounds(Width - track, 0, track, Height);
        _rail.Invalidate();
    }

    // Printing a child control (e.g. a window preview) bypasses its parent clip.
    // Exclude the covered native track from that paint as well.
    private sealed class ClippedTrack : NativeWindow
    {
        protected override void WndProc(ref Message m)
        {
            if (!HC && m.Msg == 0x317) m.LParam &= ~2; // WM_PRINT, PRF_NONCLIENT
            base.WndProc(ref m);
        }
    }

    private sealed class Rail : Control
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Info { internal int Size, Mask, Min, Max, Page, Position, Tracking; }
        [DllImport("user32.dll")] private static extern bool GetScrollInfo(IntPtr hwnd, int bar, ref Info info);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        private readonly Control _content;
        private int _drag = -1;
        private bool _hot;
        internal Rail(Control content)
        {
            _content = content;
            TabStop = false;
            DoubleBuffered = true;
            BackColor = content.BackColor;
            SetStyle(ControlStyles.Selectable, false);
        }
        private (int Top, int Extent, int Range) Metrics()
        {
            if (!_content.IsHandleCreated || Height <= 0) return default;
            var info = new Info { Size = Marshal.SizeOf<Info>(), Mask = 0x07 };
            if (!GetScrollInfo(_content.Handle, 1, ref info)) return default;
            int total = info.Max + 1 - info.Min, range = total - info.Page;
            if (range <= 0 || total < 2) return default;
            int extent = Math.Max(LogicalToDeviceUnits(28), Height * info.Page / total);
            return ((Height - extent) * (info.Position - info.Min) / range, extent, range);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var (top, extent, range) = Metrics();
            if (range == 0) return;
            int w = LogicalToDeviceUnits(_hot || Capture ? 6 : 4);
            Box(e.Graphics, new((Width - w) / 2, top, w, extent), w / 2,
                _hot || Capture ? Color.FromArgb(160, 171, 186) : Color.FromArgb(218, 224, 233));
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var (top, extent, range) = Metrics();
            if (e.Button != MouseButtons.Left || range == 0) return;
            _drag = e.Y < top || e.Y >= top + extent ? extent / 2 : e.Y - top;
            Capture = true;
            ScrollTo(e.Y);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && _drag >= 0) ScrollTo(e.Y);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            _drag = -1;
            Capture = false;
            base.OnMouseUp(e);
        }
        private void ScrollTo(int y)
        {
            var (_, extent, range) = Metrics();
            if (range == 0 || Height <= extent) return;
            int target = (int)Math.Round(Math.Clamp((y - _drag) / (double)(Height - extent), 0, 1) * range);
            if (_content is ListBox list) list.TopIndex = target;
            else SendMessage(_content.Handle, 0x115, (target << 16) | 4, IntPtr.Zero); // WM_VSCROLL, SB_THUMBPOSITION
            Invalidate();
        }
    }
}
