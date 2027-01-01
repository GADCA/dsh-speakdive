using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Compact controls shared by the library and its editor. Keep everything native
// (including the list box and text selection) for scaling and keyboard support.
internal static class LibraryUi
{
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
}

internal sealed class LibraryButton : Button
{
    private readonly string _icon;
    private readonly bool _solid, _accent;
    private bool _hover;
    internal bool Active { get; set; }

    internal LibraryButton(string text, string icon, bool solid = false, bool accent = false)
    {
        _icon = icon;
        _solid = solid;
        _accent = accent;
        DoubleBuffered = true;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Text = text;
        Font = new("Microsoft YaHei UI", 9f);
        UseMnemonic = false;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int D(int v) => LogicalToDeviceUnits(v);
        bool iconOnly = Text.Length == 0;
        var fg = !Enabled ? Muted : _solid || (HC && Active) ? (HC ? SystemColors.HighlightText : Surface)
            : _accent || Active ? Blue : iconOnly ? ForeColor : Ink;
        var bg = _solid && Enabled ? HC ? Selected : _hover ? Color.FromArgb(60, 62, 67) : Ink
            : _hover && Enabled ? Hover : _accent && !HC ? Color.FromArgb(237, 244, 255)
            : Active ? Selected : Parent?.BackColor ?? Surface;
        g.Clear(Parent?.BackColor ?? Surface);
        Box(g, ClientRectangle, D(8), bg, Focused && ShowFocusCues ? Blue : !iconOnly && !_accent && !_solid ? Edge : null);
        if (iconOnly)
        {
            Symbol(g, _icon, 11.2f, ClientRectangle, fg);
            return;
        }
        int w = TextRenderer.MeasureText(g, Text, Font, ClientSize, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        int x = Math.Max(0, (Width - w - D(22)) / 2);
        Symbol(g, _icon, 10, new(x, 0, D(17), Height), fg);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + D(22), 0, Width - x - D(22), Height), fg, LeftText);
    }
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
        g.Clear(Side);
        var fg = Current && HC ? SystemColors.HighlightText : Ink;
        Box(g, ClientRectangle, D(8), Current ? HC ? Selected : Color.FromArgb(229, 235, 245) : _hover ? Hover : Side,
            Focused && ShowFocusCues ? Blue : null);
        if (_icon.Length > 0) Symbol(g, _icon, 10.5f, new(D(9), 0, D(20), Height), Current && !HC ? Blue : fg);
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
            TextRenderer.DrawText(g, _count, Font, count, Current && HC ? fg : Muted, LeftText | TextFormatFlags.Right);
        else Symbol(g, "\uE76C", 8, count, Muted);
    }
}

internal sealed class LibraryList : ListBox
{
    private readonly Font _heading = new("Microsoft YaHei UI", 10f, FontStyle.Bold);
    private readonly Font _small = new("Microsoft YaHei UI", 8.5f);
    private int _hover = -1;
    private sealed class Item(Clip clip, Func<Clip, string> excerpt)
    {
        internal Clip Clip { get; } = clip;
        private string? _snippet;
        internal string Snippet => _snippet ??= excerpt(Clip).ReplaceLineEndings(" ");
        public override string ToString() => $"{Clip.Title}，{Clip.Source}，{Clip.Group}";
    }

    internal Clip? Current => (SelectedItem as Item)?.Clip;

    internal LibraryList()
    {
        AccessibleName = "收藏列表";
        AccessibleDescription = "方向键选择，按回车编辑";
        IntegralHeight = false;
        BorderStyle = BorderStyle.None;
        DrawMode = DrawMode.OwnerDrawFixed;
        BackColor = Surface;
        Cursor = Cursors.Hand;
        HandleCreated += (_, _) => ItemHeight = LogicalToDeviceUnits(91);
        DpiChangedAfterParent += (_, _) => ItemHeight = LogicalToDeviceUnits(91);
    }

    internal void LoadItems(Clip[] items, string query, string? id)
    {
        _hover = -1;
        BeginUpdate();
        try
        {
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
        Color muted = selected && HC ? ink : Muted;
        using var brush = new SolidBrush(Surface);
        g.FillRectangle(brush, r);
        var fill = selected ? HC ? Selected : Color.FromArgb(237, 243, 253) : _hover == e.Index ? Side : Surface;
        Box(g, Rectangle.Inflate(r, -1, -D(2)), D(10), fill, selected && Focused && ShowFocusCues ? Blue : null);
        int x = D(13), w = r.Width - x * 2;
        int titleX = x;
        if (item.Pinned || item.Done)
        {
            Symbol(g, item.Done ? "\uE73E" : "\uE718", 9f, new(x, r.Top + D(10), D(15), D(21)), selected && HC ? ink : Blue);
            titleX += D(19);
        }
        TextRenderer.DrawText(g, item.Title, _heading, new Rectangle(titleX, r.Top + D(10), r.Right - titleX - x, D(21)), ink, LeftText);
        TextRenderer.DrawText(g, row.Snippet, Font, new Rectangle(x, r.Top + D(34), w, D(19)), muted, LeftText);
        Symbol(g, LibraryUi.Glyph(item.Source), 8.7f, new(x, r.Top + D(58), D(14), D(19)), muted);
        TextRenderer.DrawText(g, item.Source + "  ·  " + item.Group, _small,
            new Rectangle(x + D(19), r.Top + D(58), w - D(97), D(19)), muted, LeftText);
        TextRenderer.DrawText(g, LibraryUi.When(item.Created), _small,
            new Rectangle(r.Right - x - D(78), r.Top + D(58), D(78), D(19)), muted, LeftText | TextFormatFlags.Right);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _heading.Dispose(); _small.Dispose(); }
        base.Dispose(disposing);
    }
}
