using System.Drawing.Drawing2D;

namespace VoiceWake;

/// <summary>Native tray commands with a compact layout, shared by the main menu and its submenu.</summary>
internal sealed class TrayMenu : ContextMenuStrip
{
    internal readonly ToolStripMenuItem Start = new("开始说话");
    internal readonly ToolStripMenuItem Stop = new("停止当前任务") { Available = false };
    internal readonly ToolStripMenuItem Pause = new("暂停监听");
    internal readonly ToolStripMenuItem Continuous = new("连续对话") { CheckOnClick = true };
    internal readonly ToolStripMenuItem Duplex = new("边聊边办");
    internal readonly ToolStripMenuItem Tasks = new("后台任务");
    internal readonly ToolStripMenuItem Library = new("随手记");
    internal readonly ToolStripMenuItem Today = new("今日安排");
    internal readonly ToolStripMenuItem Meeting = new("会议笔记");
    internal readonly ToolStripMenuItem Early = new("会前 15 分钟提醒") { CheckOnClick = true };
    internal readonly ToolStripMenuItem Read = new("查看最近回复") { Enabled = false };
    internal readonly ToolStripMenuItem Preferences = new("设置");
    internal readonly ToolStripMenuItem Memories = new("记忆库");
    internal readonly ToolStripMenuItem Preview = new("预览悬浮窗");
    internal readonly ToolStripMenuItem Autostart = new("开机自启") { CheckOnClick = true };
    internal readonly ToolStripMenuItem Share = new("共享麦克风") { CheckOnClick = true };
    internal readonly ToolStripMenuItem DataFolder = new("数据目录");
    internal readonly ToolStripMenuItem Logs = new("查看日志");
    internal readonly ToolStripMenuItem Quit = new("退出");

    private readonly ToolStripMenuItem _header = new("正在启动") { Enabled = false };
    private readonly ToolStripMenuItem _more = new("更多");
    private readonly ToolStripMenuItem _updates;
    private readonly ContextMenuStrip _secondary = new();
    private readonly string _version;
    private string? _available;
    private readonly Dictionary<ToolStripItem, string> _glyphs;
    private readonly Font _label = new("Microsoft YaHei UI", 9f);
    private readonly Font _title = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    private readonly Font _small = new("Microsoft YaHei UI", 8f);
    private readonly Font _icons = new("Segoe Fluent Icons", 10f);
    private bool? _online;
    private bool _needsReload;

    internal TrayMenu(ToolStripMenuItem updates, string currentVersion)
    {
        _updates = updates;
        _version = currentVersion;
        SetAvailableVersion(null);
        _glyphs = new()
        {
            [Start] = "\uE720", [Stop] = "\uE71A", [Pause] = "\uE769", [Continuous] = "\uE8EE",
            [Duplex] = "\uE8F2", [Tasks] = "\uE9D5", [Memories] = "\uE82D", [Library] = "\uE70B", [Today] = "\uE787",
            [Read] = "\uE8BD", [Preferences] = "\uE713", [updates] = "\uE895", [_more] = "\uE712",
            [Preview] = "\uE7F4", [Autostart] = "\uE7E8", [Share] = "\uE72D",
            [Meeting] = "\uE720", [Early] = "\uEA8F",
            [DataFolder] = "\uE8B7", [Logs] = "\uE8A5", [Quit] = "\uF3B1"
        };
        _more.DropDown = _secondary;
        _more.DropDownItems.AddRange([Today, Meeting, Early, Memories, new ToolStripSeparator(), Continuous, Preview, Autostart, Share, new ToolStripSeparator(), DataFolder, Logs]);
        Items.AddRange([_header, new ToolStripSeparator(), Start, Stop, Pause, Duplex, Tasks, Read,
            new ToolStripSeparator(), Library, Preferences, updates, _more, new ToolStripSeparator(), Quit]);
        Configure(this, 158);
        Configure(_secondary, 166);
        SetStatus("正在启动");
    }

    internal void SetAvailableVersion(string? version)
    {
        _available = version;
        _updates.Text = "检查更新";
        _updates.AccessibleName = version == null ? "检查更新" : $"检查更新，有新版本 {version}";
        _updates.ToolTipText = version == null ? "" : $"可更新至 v{version}";
        _updates.Invalidate();
    }

    internal void SetStatus(string? status = null, bool? online = null)
    {
        _online = online ?? _online;
        if (status != null) _header.Text = status;
        _header.AccessibleName = $"{_header.Text}，{Connection}，当前版本 {_version}";
        _header.Invalidate();
    }

    internal void SetConnection(BridgeClient.Connection connection)
    {
        _needsReload = connection.NeedsReload;
        SetStatus(online: connection.Online);
    }

    private string Connection => _needsReload ? "语音桥待重载" : _online switch
    {
        true => "语音桥已连接", false => "语音桥未连接", _ => "正在检查连接"
    };

    private void Configure(ContextMenuStrip menu, int width)
    {
        menu.Font = _label;
        menu.ShowImageMargin = false;
        menu.Renderer = new MenuRenderer(this);
        int dpi = 0;
        void LayoutItems()
        {
            if (dpi == menu.DeviceDpi) return;
            dpi = menu.DeviceDpi;
            int w = menu.LogicalToDeviceUnits(width);
            menu.SuspendLayout();
            menu.MinimumSize = new Size(w, 0);
            menu.MaximumSize = new Size(w, 0);
            foreach (ToolStripItem item in menu.Items)
            {
                item.AutoSize = false;
                int height = item == _header ? 41 : item is ToolStripSeparator ? 5 : 22;
                item.Size = new Size(w, menu.LogicalToDeviceUnits(height));
            }
            menu.ResumeLayout(true);
        }
        LayoutItems();
        menu.DpiChangedAfterParent += (_, _) => LayoutItems();
        menu.Opening += (_, _) => LayoutItems();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _secondary.Dispose();
        _label.Dispose();
        _title.Dispose();
        _small.Dispose();
        _icons.Dispose();
    }

    private sealed class MenuRenderer(TrayMenu root) : ToolStripRenderer
    {
        private static readonly bool HC = SystemInformation.HighContrast;
        private static readonly Color Ink = HC ? SystemColors.MenuText : SettingsUi.Ink;
        private static readonly Color Muted = HC ? SystemColors.MenuText : SettingsUi.Muted;
        private static readonly Color Blue = HC ? SystemColors.MenuText : SettingsUi.Blue;
        private static readonly Color Line = HC ? SystemColors.WindowFrame : SettingsUi.Line;
        private static readonly Color Tint = HC ? SystemColors.Menu : Color.FromArgb(241, 241, 242);
        private const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        private const TextFormatFlags Center = Left | TextFormatFlags.HorizontalCenter;

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) =>
            e.Graphics.Clear(HC ? SystemColors.Menu : SettingsUi.Surface);

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(HC ? Line : Color.FromArgb(221, 223, 227));
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int inset = e.ToolStrip!.LogicalToDeviceUnits(10);
            using var pen = new Pen(Line);
            e.Graphics.DrawLine(pen, inset, e.Item.Height / 2, e.Item.Width - inset, e.Item.Height / 2);
        }

        // Draw these inside the command row so the native keyboard behavior and
        // accessible names are retained without an extra check or image column.
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var item = (ToolStripMenuItem)e.Item;
            var g = e.Graphics;
            int D(int value) => e.ToolStrip!.LogicalToDeviceUnits(value);
            int w = item.Width, h = item.Height;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (item == root._header)
            {
                using var dot = new SolidBrush(HC ? Ink : root._online == true && !root._needsReload ? Color.FromArgb(20, 160, 121) : Color.DarkOrange);
                g.FillEllipse(dot, D(12), D(27), D(5), D(5));
                TextRenderer.DrawText(g, item.Text, root._title, new Rectangle(D(11), D(2), w - D(18), D(19)), Ink, Left);
                TextRenderer.DrawText(g, root.Connection, root._small, new Rectangle(D(22), D(20), D(66), D(18)), Muted, Left);
                var slot = new Rectangle(D(91), D(20), w - D(102), D(18));
                string current = "当前 " + root._version;
                if (TextRenderer.MeasureText(g, current, root._small, Size.Empty, TextFormatFlags.NoPadding).Width > slot.Width)
                    current = "v" + root._version;
                TextRenderer.DrawText(g, current, root._small, slot, Muted, Left | TextFormatFlags.Right);
                return;
            }

            bool hover = item.Enabled && (item.Selected || item.Pressed);
            if (hover) Pill(g, new Rectangle(D(5), 0, w - D(10), h), D(5), HC ? SystemColors.Highlight : Tint);
            var text = !item.Enabled ? SystemColors.GrayText : hover && HC ? SystemColors.HighlightText : Ink;
            var icon = !item.Enabled || hover ? text : item.Checked || item == root.Start ? Blue : Muted;
            string symbol = item == root.Pause && item.Text == "恢复监听" ? "\uE768" : root._glyphs[item];
            TextRenderer.DrawText(g, symbol, root._icons, new Rectangle(D(9), 0, D(20), h), icon, Center);

            string label = item.Text ?? "";
            int right = w - D(11);
            if (item == root._updates && root._available != null)
            {
                string version = "新 " + root._available;
                int length = TextRenderer.MeasureText(g, version, root._small, Size.Empty, TextFormatFlags.NoPadding).Width + D(12);
                if (length > w - D(100)) { version = "新版本"; length = D(48); }
                var bounds = new Rectangle(right - length, (h - D(17)) / 2, length, D(17));
                Pill(g, bounds, bounds.Height / 2,
                    HC ? (hover ? SystemColors.Highlight : Tint) : Color.FromArgb(233, 241, 255));
                TextRenderer.DrawText(g, version, root._small, bounds, hover ? text : Blue, Center);
                right = bounds.Left - D(4);
            }
            else if (item.Checked || item == root._more)
            {
                var bounds = new Rectangle(w - D(28), 0, D(19), h);
                TextRenderer.DrawText(g, item.Checked ? "\uE73E" : "\uE76C", root._icons, bounds,
                    item.Checked && !hover ? Blue : icon, Center);
                right = bounds.Left;
            }
            TextRenderer.DrawText(g, label, root._label, new Rectangle(D(34), 0, right - D(34), h), text, Left);
        }

        private static void Pill(Graphics g, Rectangle rect, int radius, Color color)
        {
            using var shape = new GraphicsPath();
            int d = 2 * radius;
            shape.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            shape.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            shape.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            shape.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            shape.CloseFigure();
            using var brush = new SolidBrush(color);
            g.FillPath(brush, shape);
        }
    }
}
