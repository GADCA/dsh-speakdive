using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>Only an explicit choice navigates. Typing an update query must never contact GitHub.</summary>
internal sealed class SettingsSearch : Panel
{
    private sealed record Entry(string Label, string Keywords, RadioButton Tab, Control Target)
    {
        public override string ToString() => $"{Label} · {Tab.Text}";
    }

    private readonly List<Entry> _items = new();
    private readonly TextBox _input = new() { AccessibleName = "搜索设置",
        BorderStyle = BorderStyle.None, BackColor = Surface, ForeColor = Ink, Width = 1 };
    private readonly Font _shortcut = new("Segoe UI", 8.5f);
    private readonly Button _clear = new() { AccessibleName = "清除搜索", Text = "\uE711",
        Font = new Font("Segoe Fluent Icons", 8), Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat,
        Bounds = new Rectangle(122, 4, 24, 24), Visible = false, BackColor = Surface, ForeColor = Muted };
    private readonly ListBox _list = new() { AccessibleName = "匹配的设置", BorderStyle = BorderStyle.None,
        BackColor = Surface, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, Dock = DockStyle.Fill };
    private readonly Label _empty = Caption("没有找到匹配项，请尝试其他关键词。");
    internal Panel Results { get; } = new() { Dock = DockStyle.Fill, Visible = false };
    internal bool HasQuery => _input.TextLength > 0;

    internal SettingsSearch()
    {
        DoubleBuffered = true;
        Bounds = new Rectangle(11, 60, 150, 32);
        _clear.FlatAppearance.BorderSize = 0;
        _clear.Click += (_, _) => { Clear(); BeginSearch(); };
        _input.Location = new Point(30, 7);
        _input.TextChanged += (_, _) => Filter();
        _input.GotFocus += (_, _) => LayoutEntry();
        _input.LostFocus += (_, _) => LayoutEntry();
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Down or Keys.Up)) return;
            e.SuppressKeyPress = true;
            if (_list.Items.Count == 0) return;
            if (e.KeyCode == Keys.Enter) Choose();
            else _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, _list.Items.Count - 1);
        };
        Click += (_, _) => BeginSearch();
        Controls.AddRange([_input, _clear]);

        var title = Caption("搜索结果", 15, true);
        title.Location = new Point(24, 19);
        var header = new Panel { Dock = DockStyle.Top, Height = 68 };
        header.Controls.Add(title);
        _empty.Location = new Point(24, 10);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(26, 0, 26, 10) };
        body.Controls.AddRange([_list, _empty]);
        Results.Controls.AddRange([body, header]);
        _list.HandleCreated += (_, _) => SetItemHeight();
        _list.DpiChangedAfterParent += (_, _) => SetItemHeight();
        _list.DrawItem += DrawResult;
        _list.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left && _list.IndexFromPoint(e.Location) >= 0) Choose(); };
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Choose(); } };
    }

    internal void Add(string label, string keywords, RadioButton tab, Control target) =>
        _items.Add(new(label, keywords, tab, target));

    internal void Clear() => _input.Clear();
    internal void BeginSearch() { _input.Focus(); _input.SelectAll(); }

    private void SetItemHeight() => _list.ItemHeight = _list.LogicalToDeviceUnits(44);

    private void LayoutEntry()
    {
        _clear.Left = Width - LogicalToDeviceUnits(28);
        _input.Width = _input.Focused || HasQuery ? Math.Max(1, Width - LogicalToDeviceUnits(61)) : 1;
        Invalidate();
    }

    internal void FitSidebar(bool compact)
    {
        Width = LogicalToDeviceUnits(compact ? 132 : 150);
        LayoutEntry();
    }

    private void Filter()
    {
        string query = _input.Text.Trim();
        _clear.Visible = HasQuery;
        LayoutEntry();
        _list.BeginUpdate();
        _list.Items.Clear();
        if (query.Length > 0)
        {
            foreach (var item in _items)
                if ($"{item} {item.Keywords}".Contains(query, StringComparison.CurrentCultureIgnoreCase))
                    _list.Items.Add(item);
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _list.EndUpdate();
        _empty.Visible = _list.Items.Count == 0;
        _list.Visible = _list.Items.Count > 0;
        Results.Visible = query.Length > 0;
        if (Results.Visible) Results.BringToFront();
    }

    internal void Choose()
    {
        if (_list.SelectedItem is not Entry item) return;
        Navigate(item.Target);
    }

    internal void Navigate(Control target)
    {
        var tab = _items.First(e => e.Target == target).Tab;
        Clear();
        tab.Checked = true;
        if (!target.Enabled) tab.Focus();
        else if (target is SettingNumber number) number.SelectValue();
        else if (target is ScalePicker scale) scale.Controls.OfType<RadioButton>().First(c => c.Checked).Focus();
        else if (!target.Focus()) tab.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int D(int v) => LogicalToDeviceUnits(v);
        var g = e.Graphics;
        Box(g, ClientRectangle, D(8), Surface, _input.Focused ? Blue : Edge);
        Symbol(g, "\uE721", 9.5f, new Rectangle(D(5), 0, D(20), Height), Muted);
        if (!HasQuery && !_input.Focused)
        {
            TextRenderer.DrawText(g, "搜索设置", Font, new Rectangle(D(31), 0, D(64), Height), Muted, LeftText);
            if (Width >= D(150))
                TextRenderer.DrawText(g, "Ctrl+F", _shortcut, new Rectangle(D(95), 0, D(44), Height), Muted,
                    LeftText | TextFormatFlags.Right);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _shortcut.Dispose();
        base.Dispose(disposing);
    }

    private void DrawResult(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _list.Items[e.Index] is not Entry item) return;
        int D(int v) => LogicalToDeviceUnits(v);
        var r = e.Bounds;
        var selected = (e.State & DrawItemState.Selected) != 0;
        e.Graphics.FillRectangle(SystemBrushes.Window, r);
        if (selected) Box(e.Graphics, Rectangle.Inflate(r, 0, -D(2)), D(8), Hover, _list.Focused ? Blue : null);
        r.Inflate(-D(12), 0);
        Symbol(e.Graphics, "\uE76C", 8, new Rectangle(r.Right - D(16), r.Top, D(16), r.Height), Muted);
        r.Width -= D(26);
        TextRenderer.DrawText(e.Graphics, item.Label, Font, r, Ink, LeftText);
        TextRenderer.DrawText(e.Graphics, item.Tab.Text, Font, r, Muted, LeftText | TextFormatFlags.Right);
    }
}
