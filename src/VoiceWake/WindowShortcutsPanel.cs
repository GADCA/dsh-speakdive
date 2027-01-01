using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>Local draft only. A name never supplies a command, path or window identifier.</summary>
internal sealed class WindowShortcutsPanel : Panel
{
    private const int Limit = 3;
    private readonly Label _hint = Caption("", 8.7f);
    private readonly Label _countLabel = Caption("", 8.7f);
    private readonly SettingsGroup _empty = new() { Bounds = new(0, 63, ContentWidth, 157) };
    private readonly SettingsGroup _table = new() { Bounds = new(0, 63, ContentWidth, 182) };
    private readonly Entry[] _rows = new Entry[Limit];
    private readonly WindowShortcut _example = new("写作",
        WindowCommands.Apps.FirstOrDefault(a => a == "记事本") ?? WindowCommands.Apps[0], WindowCommands.Actions[0]);
    private int _count, _invalid;
    private bool _loading, _available;

    internal Button AddButton { get; } = new LibraryAction("添加口令", "\uE710", ActionStyle.Tint)
        { Bounds = new(388, 0, 104, 32), AccessibleName = "添加口令" };
    internal string? Error { get; private set; }
    internal WindowShortcut[] Draft => _rows.Take(_count).Select(row => row.Value).ToArray();
    internal event EventHandler? ValueChanged;

    internal WindowShortcutsPanel(WindowShortcut[] shortcuts)
    {
        var title = Caption("快捷口令", 9.7f, true);
        title.Location = new(0, 6);
        _countLabel.Location = new(70, 8);
        _hint.Location = new(0, 35);
        Controls.AddRange([title, _countLabel, _hint, AddButton, _empty, _table]);
        AddButton.Click += (_, _) => Add(_example with { Name = "" });

        var sample = Caption($"「快捷口令，{_example.Name}」   →   {_example.Action}{_example.App}", 10, true);
        sample.AutoSize = false;
        sample.Bounds = new(12, 30, ContentWidth - 24, 32);
        sample.TextAlign = ContentAlignment.MiddleCenter;
        var use = new SettingsButton("使用此示例", false) { Bounds = new(190, 83, 112, 34), AccessibleName = "使用口令示例" };
        use.Click += (_, _) => Add(_example);
        _empty.Controls.AddRange([sample, use]);

        foreach (var (label, x) in new[] { ("口令名称", 14), ("操作", 181), ("应用", 284) })
        {
            var heading = Caption(label, 8.7f);
            heading.Location = new(x, 11);
            _table.Controls.Add(heading);
        }
        for (int i = 0; i < Limit; i++)
        {
            int index = i;
            var row = _rows[i] = new Entry(i) { Bounds = new(14, 36 + i * 49, 464, 34) };
            row.NameBox.TextChanged += (_, _) => Changed();
            row.Action.TextChanged += (_, _) => Changed();
            row.App.TextChanged += (_, _) => Changed();
            row.Remove.Click += (_, _) => Remove(index);
            _table.Controls.Add(row);
        }
        LoadRows(WindowCommands.Validate(shortcuts));
    }

    // Turning off window control retains the editable local shortcuts.
    internal void ShowAvailability(bool enabled)
    {
        _available = enabled;
        _hint.Text = !enabled ? "窗口直达已关闭。口令会保留，重新开启后可用。"
            : _count == 0 ? "给常用的窗口操作起个短名字。最多可添加 3 个口令。"
            : $"保存后，说「快捷口令，{(WindowCommands.ValidName(_rows[0].NameBox.Text) ? _rows[0].NameBox.Text : "写作")}」即可使用。";
    }

    internal void FocusError()
    {
        if (_invalid < 0) return;
        var field = _rows[_invalid].NameBox;
        field.Focus();
        field.SelectAll();
    }

    private void Add(WindowShortcut value)
    {
        if (_count >= Limit) return;
        if (Error != null) { FocusError(); return; }
        LoadRows([.. Draft, value]);
        _rows[_count - 1].NameBox.Focus();
    }

    private void Remove(int index)
    {
        LoadRows(Draft.Where((_, i) => i != index).ToArray());
        if (_count == 0) AddButton.Focus();
        else _rows[Math.Min(index, _count - 1)].NameBox.Focus();
    }

    private void LoadRows(WindowShortcut[] values)
    {
        _loading = true;
        _count = values.Length;
        for (int i = 0; i < Limit; i++)
        {
            _rows[i].Visible = i < _count;
            _rows[i].Value = i < _count ? values[i] : _example with { Name = "" };
        }
        _empty.Visible = _count == 0;
        if (_count > 0) _table.Height = _rows[_count - 1].Bottom + _rows[0].Left;
        _table.Visible = _count > 0;
        _countLabel.Text = $"{_count} / {Limit}";
        AddButton.Enabled = _count < Limit;
        _loading = false;
        Changed();
    }

    private void Changed()
    {
        if (_loading) return;
        _invalid = -1;
        Error = null;
        var names = new HashSet<string>();
        for (int i = 0; i < _count; i++)
        {
            string name = _rows[i].NameBox.Text;
            if (!WindowCommands.ValidName(name)) Error = "口令名称需为 2 到 10 个汉字";
            else if (!names.Add(name)) Error = "口令名称重复，请换一个名字";
            else continue;
            _invalid = i;
            break;
        }
        for (int i = 0; i < _count; i++)
        {
            _rows[i].Invalid = i == _invalid;
            _rows[i].Invalidate();
        }
        ShowAvailability(_available);
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Entry : Panel
    {
        internal readonly TextBox NameBox = new() { BorderStyle = BorderStyle.None,
            PlaceholderText = "2 到 10 个汉字", BackColor = Surface, ForeColor = Ink, Bounds = new(10, 8, 136, 18) };
        internal readonly Button Action = new Choice(WindowCommands.Actions) { Bounds = new(167, 0, 92, 34) };
        internal readonly Button App = new Choice(WindowCommands.Apps) { Bounds = new(270, 0, 152, 34) };
        internal readonly Button Remove = new LibraryAction("", "\uE74D", ActionStyle.Plain) { Bounds = new(430, 0, 34, 34) };
        internal bool Invalid;
        internal WindowShortcut Value
        {
            get => new(NameBox.Text, App.Text, Action.Text);
            set { NameBox.Text = value.Name; App.Text = value.App; Action.Text = value.Action; }
        }

        internal Entry(int index)
        {
            DoubleBuffered = true;
            NameBox.AccessibleName = $"口令名称 {index + 1}";
            Action.AccessibleName = $"口令操作 {index + 1}";
            App.AccessibleName = $"口令应用 {index + 1}";
            Remove.AccessibleName = $"移除口令 {index + 1}";
            Controls.AddRange([NameBox, Action, App, Remove]);
            NameBox.GotFocus += (_, _) => Invalidate();
            NameBox.LostFocus += (_, _) => Invalidate();
            Click += (_, _) => NameBox.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Box(e.Graphics, new(0, 0, LogicalToDeviceUnits(156), Height), LogicalToDeviceUnits(8), Surface,
                Invalid ? ErrorColor : NameBox.Focused ? Blue : Edge);
        }
    }

    private sealed class Choice : SettingsButton
    {
        internal Choice(string[] choices) : base("", false)
        {
            AccessibleRole = AccessibleRole.ButtonDropDown;
            var menu = ContextMenuStrip = new ContextMenuStrip();
            foreach (string item in choices)
                menu.Items.Add(item, null, (_, _) => Text = item);
            menu.Opening += (_, _) =>
            {
                menu.MinimumSize = new(Width, 0);
                foreach (ToolStripMenuItem option in menu.Items) option.Checked = option.Text == Text;
            };
            Click += (_, _) => menu.Show(this, 0, Height);
            Disposed += (_, _) => menu.Dispose();
        }

        protected override void DrawCaption(Graphics g, Color color)
        {
            int pad = LogicalToDeviceUnits(10);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(pad, 0, Width - 4 * pad, Height), color, LeftText);
            Symbol(g, "\uE70D", 8, new(Width - 3 * pad, 0, 3 * pad, Height), color);
        }
    }
}
