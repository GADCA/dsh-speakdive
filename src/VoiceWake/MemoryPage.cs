using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>The settings host opens the notebook only when the user visits this page.
/// Editing a fact is independent of the preferences draft.</summary>
internal sealed class MemoryPage : UserControl
{
    private readonly Func<MemoryBook> _openBook;
    private readonly MemorySectionPicker _filter = new("全部分类") { AccessibleName = "筛选记忆分类" };
    private readonly Button _add = new LibraryAction("添加记忆", "", ActionStyle.Primary);
    private readonly Label _count = Caption("", 8.7f);
    private readonly Label _privacy = Caption("", 8.8f);
    internal void DescribeSharing(bool enabled) => _privacy.Text = enabled ? "个人记忆" : "个人记忆  ·  仅本机";
    private readonly Label _hint = Caption("", 8.7f);
    private readonly ListBox _items = new()
    {
        AccessibleName = "记忆列表", AccessibleDescription = "按回车编辑，按 Delete 删除",
        IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
        BackColor = Surface, ForeColor = Ink, Cursor = Cursors.Hand
    };
    private readonly Label _empty = Caption("", 10, true);
    private readonly Label _detail = Caption("", 8.8f);
    private readonly Label _icon = new() { TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Muted, Font = new Font("Segoe Fluent Icons", 18) };
    private int _hoverIndex = -1;
    private MemorySnapshot? _snapshot;
    internal TextBox SearchBox { get; } = new()
    {
        AccessibleName = "搜索记忆", BorderStyle = BorderStyle.None, PlaceholderText = "搜索记忆",
        BackColor = Surface, ForeColor = Ink, MaxLength = 240
    };

    // A native list box keeps keyboard navigation, accessibility and scrolling
    // independent of how many notes are in the Markdown file.
    private sealed record RowItem(MemoryEntry Entry)
    {
        public override string ToString() => Entry.Body + "，" + Entry.Section;
    }

    internal MemoryPage(Func<MemoryBook> openBook)
    {
        _openBook = openBook;
        SuspendLayout();
        Bounds = new(26, 58, ContentWidth, 338);
        AutoScaleMode = AutoScaleMode.Inherit;
        BackColor = Surface;
        _privacy.Location = new(-2, 0);
        var refresh = new LinkLabel
        {
            Text = "刷新", AccessibleName = "刷新记忆库", LinkBehavior = LinkBehavior.HoverUnderline,
            LinkColor = Blue, ActiveLinkColor = Ink, AutoSize = false, TextAlign = ContentAlignment.MiddleRight,
            Bounds = new(440, 0, 52, 18), TabIndex = 4
        };
        refresh.LinkClicked += (_, _) => RefreshBook();

        var input = new Panel { Bounds = new(0, 33, 258, 32), TabIndex = 0 };
        input.Paint += (_, e) =>
        {
            int D(int x) => input.LogicalToDeviceUnits(x);
            Box(e.Graphics, input.ClientRectangle, D(8), Surface, SearchBox.Focused ? Blue : Edge);
            Symbol(e.Graphics, "\uE721", 9, new(D(6), 0, D(20), input.Height), Muted);
            if (SearchBox.Width == 1)
                TextRenderer.DrawText(e.Graphics, "搜索记忆", Font,
                    new Rectangle(D(31), 0, D(160), input.Height), Muted, LeftText);
        };
        input.Click += (_, _) => SearchBox.Focus();
        SearchBox.SetBounds(31, 7, 1, 18);
        void LayoutSearch()
        {
            SearchBox.Width = SearchBox.Focused || SearchBox.TextLength > 0 ? input.LogicalToDeviceUnits(195) : 1;
            input.Invalidate();
        }
        SearchBox.GotFocus += (_, _) => LayoutSearch();
        SearchBox.LostFocus += (_, _) => LayoutSearch();
        SearchBox.DpiChangedAfterParent += (_, _) => LayoutSearch();
        SearchBox.HandleCreated += (_, _) => LayoutSearch();
        var clear = new Button
        {
            AccessibleName = "清空记忆搜索", Text = "\uE711", Font = new("Segoe Fluent Icons", 8),
            Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat, Bounds = new(229, 4, 24, 24),
            Visible = false, BackColor = Surface, ForeColor = Muted, TabIndex = 1
        };
        clear.FlatAppearance.BorderSize = 0;
        clear.Click += (_, _) => { SearchBox.Clear(); SearchBox.Focus(); };
        SearchBox.TextChanged += (_, _) => { clear.Visible = SearchBox.TextLength > 0; LayoutSearch(); Filter(); };
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Down)) return;
            e.SuppressKeyPress = true;
            if (_items.Items.Count > 0) { _items.Focus(); _items.SelectedIndex = 0; }
        };
        input.Controls.AddRange([SearchBox, clear]);
        _filter.Bounds = new(268, 33, 122, 32);
        _filter.TabIndex = 1;
        _filter.Changed += Filter;
        _add.Bounds = new(400, 33, 92, 32);
        _add.TabIndex = 2;
        _add.Enabled = false;
        _add.Click += (_, _) => Edit(null);

        var group = new SettingsGroup { Bounds = new(0, 79, ContentWidth, 216), TabIndex = 3 };
        _items.Bounds = new(5, 4, ContentWidth - 10, 208);
        _items.HandleCreated += (_, _) => SetItemHeight();
        _items.DpiChangedAfterParent += (_, _) => SetItemHeight();
        _items.DrawItem += DrawItem;
        _items.MouseMove += (_, e) =>
        {
            int index = _items.IndexFromPoint(e.Location);
            if (_hoverIndex == index) return;
            _hoverIndex = index;
            _items.Cursor = index < 0 ? Cursors.Default : Cursors.Hand;
            _items.Invalidate();
        };
        _items.MouseLeave += (_, _) => { _hoverIndex = -1; _items.Invalidate(); };
        _items.MouseClick += (_, e) =>
        {
            int i = _items.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0) Edit(((RowItem)_items.Items[i]).Entry);
        };
        _items.KeyDown += (_, e) =>
        {
            if (_items.SelectedItem is not RowItem item || e.KeyCode is not (Keys.Enter or Keys.Delete)) return;
            e.SuppressKeyPress = true;
            Edit(item.Entry, e.KeyCode == Keys.Delete);
        };
        _items.GotFocus += (_, _) =>
        {
            if (_items.Items.Count > 0 && _items.SelectedIndex < 0) _items.SelectedIndex = 0;
            _items.Invalidate();
        };
        _items.LostFocus += (_, _) => _items.Invalidate();
        _icon.Bounds = new(210, 56, 72, 36);
        _empty.AutoSize = _detail.AutoSize = false;
        _empty.TextAlign = _detail.TextAlign = ContentAlignment.MiddleCenter;
        _empty.Bounds = new(10, 98, 472, 24);
        _detail.Bounds = new(14, 124, 464, 40);
        group.Controls.AddRange([_items, _icon, _empty, _detail]);
        _count.Location = new(-2, 307);
        _hint.AutoSize = false;
        _hint.TextAlign = ContentAlignment.MiddleRight;
        _hint.Bounds = new(265, 306, 227, 20);
        Controls.AddRange([_privacy, refresh, input, _filter, _add, group, _count, _hint]);
        ResumeLayout(true);
    }

    private void SetItemHeight() => _items.ItemHeight = _items.LogicalToDeviceUnits(52);

    internal void RefreshBook()
    {
        try
        {
            SetSnapshot(_openBook().Read());
        }
        catch (Exception ex)
        {
            _snapshot = null;
            _items.Items.Clear();
            _add.Enabled = _filter.Enabled = SearchBox.Enabled = false;
            _count.Text = "";
            EmptyState("\uE946", "暂时无法读取记忆库", MessageFor(ex));
        }
    }

    private static string MessageFor(Exception ex) => ex is InvalidOperationException ? ex.Message :
        "请检查本机记忆目录的读写权限，然后刷新重试。";

    private void SetSnapshot(MemorySnapshot snapshot)
    {
        _snapshot = snapshot;
        _add.Enabled = _filter.Enabled = SearchBox.Enabled = true;
        _filter.SetOptions(["全部分类", .. Sections(snapshot)]);
        Filter();
    }

    private static string[] Sections(MemorySnapshot snapshot) => MemoryBook.Sections
        .Concat(snapshot.Entries.Select(e => e.Section)).Where(s => s.Length > 0).Distinct().ToArray();

    private void Filter()
    {
        if (_snapshot == null) return;
        string query = SearchBox.Text.Trim();
        var entries = MemoryBook.Search(_snapshot, query);
        // A literal hit should be editable even if conversational retrieval would
        // exclude it as a duplicate or a reference to a different person.
        if (query.Length > 0)
            entries = _snapshot.Entries.Where(e => e.Body.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Concat(entries).DistinctBy(entry => entry.Id).ToArray();
        _hoverIndex = -1;
        _items.BeginUpdate();
        _items.Items.Clear();
        foreach (var entry in entries)
            if (_filter.Text == "全部分类" || _filter.Text == entry.Section) _items.Items.Add(new RowItem(entry));
        _items.EndUpdate();
        int total = _snapshot.Entries.Length, found = _items.Items.Count;
        _count.Text = total == found ? $"共 {total} 条记忆" : $"找到 {found} 条，共 {total} 条记忆";
        int expired = _items.Items.Cast<RowItem>().Count(r => MemoryLifetime.Expired(r.Entry.Body));
        _hint.Text = expired == 0 ? "" : $"{expired} 条已过期";
        if (total == 0) EmptyState("\uE70B", "还没有保存的记忆", "点击「添加记忆」，或试着说「记住，我喜欢喝淡茶」。");
        else if (found == 0) EmptyState("\uE721", "没有找到相关记忆", "试试其他关键词，或切换到「全部分类」。");
        else
        {
            _icon.Visible = _empty.Visible = _detail.Visible = false;
            _items.Visible = _hint.Visible = true;
        }
    }

    private void EmptyState(string glyph, string title, string detail)
    {
        _items.Visible = _hint.Visible = false;
        _icon.Text = glyph;
        _empty.Text = title;
        _detail.Text = detail;
        _icon.Visible = _empty.Visible = _detail.Visible = true;
    }

    internal void AddFromClip(Clip clip)
    {
        string draft = string.Join(" ", clip.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Edit(null, initial: draft.Length <= 240 ? draft : clip.Title);
    }

    private void Edit(MemoryEntry? entry, bool delete = false, string? initial = null)
    {
        if (_snapshot == null) return;
        var start = _snapshot;
        string section = entry?.Section ?? (_filter.Text == "全部分类" ? "其他" : _filter.Text);
        using var editor = new MemoryEditor(entry, section, Sections(start), (kind, text) =>
        {
            try
            {
                // Recheck the configured location, but never change the revision
                // that the user saw if a voice command updated the page meanwhile.
                var book = _openBook();
                var updated = text == null ? book.Delete(start, entry!.Id) : book.Save(start, entry?.Id, kind, text);
                if (text != null)
                {
                    if (_filter.Text != kind) _filter.Text = "全部分类";
                    if (entry == null) SearchBox.Clear();
                }
                SetSnapshot(updated);
                // Bring the saved row into view even in a long notebook.
                if (text != null)
                    for (int i = 0; i < _items.Items.Count; i++)
                        if (_items.Items[i] is RowItem row && row.Entry.Body == text && row.Entry.Section == kind)
                        {
                            _items.SelectedIndex = i;
                            break;
                        }
                return null;
            }
            catch (Exception ex) { return MessageFor(ex); }
        }, initial);
        if (delete) editor.ConfirmDelete(this);
        else editor.ShowDialog(this);
    }

    private void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _items.Items.Count) return;
        var entry = ((RowItem)_items.Items[e.Index]).Entry;
        int D(int v) => _items.LogicalToDeviceUnits(v);
        Rectangle r = e.Bounds;
        var selected = _items.Focused && e.State.HasFlag(DrawItemState.Selected);
        e.Graphics.FillRectangle(SystemBrushes.Window, r);
        if (selected) Box(e.Graphics, Rectangle.Inflate(r, 0, -1), D(8), HC ? Selected : Side, Blue);
        else if (_hoverIndex == e.Index) Box(e.Graphics, Rectangle.Inflate(r, 0, -1), D(8), Side);
        else if (e.Index > 0)
        {
            using var line = new Pen(Line);
            e.Graphics.DrawLine(line, D(10), r.Top, r.Right - D(10), r.Top);
        }
        Color main = HC && selected ? SystemColors.HighlightText : Ink;
        Color sub = HC && selected ? main : Muted;
        var glyph = entry.Section switch { "人物" => "\uE77B", "偏好与习惯" => "\uE734", _ => "\uE70B" };
        var icon = new Rectangle(D(10), r.Top + D(11), D(30), D(30));
        if (!HC) Box(e.Graphics, icon, D(9), selected ? Hover : Side);
        Symbol(e.Graphics, glyph, 11, icon, main);
        var end = MemoryLifetime.Until(entry.Body);
        var expired = end != null && end < MemoryLifetime.Today;
        var section = entry.Section + (end == null ? "" : expired ? "   ·   已过期" : $"   ·   {end:yyyy/M/d} 到期");
        TextRenderer.DrawText(e.Graphics, MemoryLifetime.Content(entry.Body), _items.Font,
            new Rectangle(D(51), r.Top + D(5), r.Width - D(95), D(22)), expired ? sub : main, LeftText);
        TextRenderer.DrawText(e.Graphics, section, _count.Font,
            new Rectangle(D(51), r.Top + D(27), r.Width - D(95), D(18)), sub, LeftText);
        Symbol(e.Graphics, "\uE70F", 9.5f, new(r.Right - D(36), r.Top, D(26), r.Height), sub);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5) { RefreshBook(); return true; }
        if (keyData == Keys.Escape && SearchBox.TextLength > 0) { SearchBox.Clear(); SearchBox.Focus(); return true; }
        if (keyData == (Keys.Control | Keys.N) && _add.Enabled) { Edit(null); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

internal sealed class MemorySectionPicker : SettingsButton
{
    private readonly ContextMenuStrip _menu = new();
    internal event Action? Changed;

    internal MemorySectionPicker(string text) : base(text, false)
    {
        AccessibleRole = AccessibleRole.ButtonDropDown;
        Click += (_, _) =>
        {
            foreach (ToolStripMenuItem item in _menu.Items) item.Checked = item.Text == Text;
            _menu.MinimumSize = new(Width, 0);
            _menu.Show(this, 0, Height);
        };
    }

    internal void SetOptions(string[] options)
    {
        while (_menu.Items.Count > 0) _menu.Items[0].Dispose();
        foreach (string label in options)
        {
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) => { Text = label; Changed?.Invoke(); };
            _menu.Items.Add(item);
        }
        if (!options.Contains(Text)) Text = options[0];
    }

    protected override void DrawCaption(Graphics g, Color color)
    {
        int side = LogicalToDeviceUnits(26);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(side / 2, 0, Width - side * 3 / 2, Height), color, LeftText);
        Symbol(g, "\uE70D", 8, new(Width - side, 0, side, Height), color);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
    }
}
