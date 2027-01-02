using System.Globalization;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>One local draft across all pages. The running assistant changes only after a successful save.</summary>
internal sealed class SettingsForm : Form
{
    private static readonly Size PreferredClient = new(716, 466);
    private readonly AppSettings _settings;
    private readonly Panel _navigation = new() { Dock = DockStyle.Left, Width = 172, BackColor = Side };
    private readonly Panel _content = new() { Dock = DockStyle.Fill, TabIndex = 1 };
    private readonly SettingsSearch _search = new();
    private readonly LinkLabel _version = new();
    private readonly Label _status = Caption("", 8.7f);
    private readonly SettingSwitch _followUp, _copy, _reduce, _followScreen, _cue, _mute, _speech, _localVoice;
    private readonly SettingNumber _wait, _initialWait, _limit, _silence, _early, _threshold, _rate;
    private readonly VoicePicker _voice;
    private readonly SettingSwitch _duplex, _streamSpeech, _noiseGuard;
    private readonly SettingSwitch _windowActions;
    private readonly WindowShortcutsPanel _shortcuts;
    private readonly SettingNumber _idle;
    private readonly ScalePicker _scale;
    private readonly UpdatePage _updates;
    private readonly RadioButton _updatesTab;
    private readonly RadioButton _memoryTab;
    private readonly MemoryPage _memory;
    private readonly Button _save = new SettingsButton("保存", true) { Bounds = new(442, 10, 76, 32) };
    private readonly Button _close = new SettingsButton("关闭", false) { Bounds = new(354, 10, 80, 32) };
    private readonly List<Control> _editors = new();
    private object[] _saved = [];
    private bool _dirty, _savedJustNow;
    private readonly float _startupThreshold;
    private decimal _originalRate;
    private int _pageCount;
    private RadioButton _tab = null!;

    internal event Action? Saved;
    internal event Action? LibraryRequested;
    internal bool UpdateBusy => _updates.Checking;

    public SettingsForm(AppSettings settings, UpdatePage updates, float? startupThreshold = null)
    {
        _settings = settings;
        _startupThreshold = startupThreshold ?? settings.Kws.Threshold;
        _updates = updates;
        SuspendLayout();
        Text = "设置 · SpeakDive";
        Font = new Font("Microsoft YaHei UI", 9f);
        ForeColor = Ink;
        BackColor = Surface;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = PreferredClient;
        Controls.AddRange([_content, _navigation]);
        BuildSidebar();
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 58, TabIndex = 2 };
        _status.Location = new Point(24, 17);
        _close.Click += (_, _) => Close();
        _save.Click += (_, _) => SaveSettings();
        footer.Controls.AddRange([_status, _close, _save]);
        _content.Controls.Add(footer);
        CancelButton = _close;

        var general = Page("对话与输入", "\uE8F2", out _);
        var follow = Group(general, "连续对话", 0);
        _followUp = SwitchRow(follow, 0, "自动续听", "关闭后，只有助手主动追问时才会继续听。", settings.FollowUpAlways);
        _wait = Number(follow, 1, "续听等待时间", "这段时间内没说话，助手就会回到待唤醒状态。", settings.FollowUpWaitMs / 1000m, .5m, 60, .5m, 1, "秒");
        var input = Group(general, "输入与提示", 1);
        _copy = SwitchRow(input, 0, "自动复制指令", "将识别结果复制到剪贴板，替换原有内容。", settings.CopyTranscript);
        _cue = SwitchRow(input, 1, "唤醒提示音", "听到唤醒词时播放一声短提示音。", settings.PlayCueSound);

        var duplex = Page("边聊边办", "\uE9D5", out _);
        var mode = Group(duplex, "实时对话", 0);
        _duplex = SwitchRow(mode, 0, "唤醒后自动进入", "免唤醒接着说，播报时可插话。也可从托盘单次开启。", settings.DuplexOnWake);
        _idle = Number(mode, 1, "空闲后退出", "超时后需再次唤醒，已开始的操作会继续。", settings.DuplexIdleSeconds, 10, 300, 5, 0, "秒");
        var flow = Group(duplex, "说话与聆听", 1);
        _streamSpeech = SwitchRow(flow, 0, "分句播报", "第一句准备好就开始说。关闭后，等完整回答生成再播报。", settings.DuplexStreamSpeech);
        _noiseGuard = SwitchRow(flow, 1, "减少误打断", "过滤较弱的声音和单独的语气词。轻声说话时可能漏听。", settings.DuplexNoiseGuard);
        var examples = new LinkLabel
        {
            Text = "使用示例", LinkColor = Blue, ActiveLinkColor = Ink,
            LinkBehavior = LinkBehavior.HoverUnderline, AutoSize = true, Location = new Point(460, 26)
        };
        examples.LinkClicked += (_, _) =>
        {
            using var help = new ReplyForm(
                "唤醒后说「开启边聊边办」，就能接着说话。周围人的声音也可能被听到。\n\n" +
                "「杭州明天天气怎么样？」\n「再查一下北京的天气。」\n可以同时查两个地方。等结果时接着聊，查好后会告诉你。\n\n" +
                "「切到微信。」\n操作电脑前先核对内容，在 20 秒内说「确认执行」或「取消」。说错了可以接着说「不对，改成切到记事本」。\n\n" +
                "直接开口或点小球插话。说「暂停播报」后可说「继续播报」，也可以说「再说一遍」。\n\n" +
                "问「做到哪了」或从托盘打开「最近活动」查看进度和结果。说「结束聊天」退出免唤醒，已开始的操作会继续。",
                "边聊边办 · 使用示例");
            help.ShowDialog(this);
        };
        duplex.Controls.Add(examples);
        _search.Add("边聊边办", "全双工 插话 打断 并行 后台任务 任务进度 最近活动 天气 确认执行", _tab, _duplex);
        _search.Add("分句朗读", "边说边想 流式 首句 延迟", _tab, _streamSpeech);
        _search.Add("抗干扰", "旁人 噪音 杂音 自言自语", _tab, _noiseGuard);

        var display = Page("悬浮窗", "\uE7F4", out _);
        var sample = new CapsuleSample { Bounds = new Rectangle(26, 65, ContentWidth, 107) };
        display.Controls.Add(sample);
        var overlay = new SettingsGroup { Bounds = new Rectangle(26, 192, ContentWidth, RowHeight * 3) };
        display.Controls.Add(overlay);
        _scale = new ScalePicker(settings.OverlayScalePercent);
        AddRow(overlay, 0, "胶囊大小", "上方为实际大小，保存后应用到桌面。", _scale, aliases: "尺寸 缩放 小巧 标准 宽松");
        _followScreen = SwitchRow(overlay, 1, "跟随当前窗口", "关闭后，悬浮窗固定显示在主屏幕。", settings.FollowActiveScreen);
        _reduce = SwitchRow(overlay, 2, "减少动效", "固定小球和反光，保留说话时的音量变化。", settings.ReduceMotion);
        void UpdateSample() => sample.Configure(_scale.Percent, _reduce.Checked);
        _scale.SelectionChanged += (_, _) => UpdateSample();
        _reduce.CheckedChanged += (_, _) => UpdateSample();
        UpdateSample();

        var sound = Page("声音与播报", "\uE767", out _);
        var playback = new SettingsGroup { Bounds = new(26, 61, ContentWidth, RowHeight * 3) };
        var backup = new SettingsGroup { Bounds = new(26, 267, ContentWidth, RowHeight * 2) };
        sound.Controls.AddRange([playback, backup]);
        _mute = SwitchRow(playback, 0, "聆听时静音", "收音和识别时静音系统声音，结束后自动恢复。", settings.MuteOtherSpeakersWhileListening);
        _speech = SwitchRow(playback, 1, "朗读回复", "关闭后只在悬浮窗中显示文字。", settings.TtsEnabled);
        _localVoice = SwitchRow(playback, 2, "优先本机播报", "默认使用自然音色。开启后优先使用 Windows 声音。", settings.PreferLocalVoice);
        _search.Add("快速播报", "本地 语音 立即 延迟 速度", _tab, _localVoice);
        _voice = new VoicePicker(settings.TtsVoice);
        AddRow(backup, 0, "Edge 备用音色", "首选语音不可用时尝试联网合成。", _voice, aliases: "男声 女声 晓晓 云希 晓伊 云健 自然");
        int.TryParse(settings.TtsRate?.TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rate);
        _rate = Number(backup, 1, "Edge 备用语速", "0% 为原速，负值放慢，正值加快。", rate, -50, 100, 5, 0, "%");
        _originalRate = _rate.Value;
        _speech.CheckedChanged += (_, _) =>
        {
            if (!_speech.Checked) _rate.CancelInvalidInput();
            _voice.Enabled = _rate.Enabled = _streamSpeech.Enabled = _localVoice.Enabled = _speech.Checked;
        };
        _voice.Enabled = _rate.Enabled = _streamSpeech.Enabled = _localVoice.Enabled = _speech.Checked;

        var recognition = Page("唤醒与识别", "\uE720", out _);
        var wake = new SettingsGroup { Bounds = new(26, 61, ContentWidth, RowHeight * 2) };
        var pauses = new SettingsGroup { Bounds = new(26, 205, ContentWidth, RowHeight * 3) };
        recognition.Controls.AddRange([wake, pauses]);
        _initialWait = Number(wake, 0, "首次等待时间", "唤醒后，留给你开始说话的时间。", settings.Vad.NoSpeechTimeoutMs / 1000m, .5m, 60, .5m, 1, "秒");
        _threshold = Number(wake, 1, "唤醒阈值", "越低越灵敏，也越容易误唤醒。重启助手后生效。", (decimal)settings.Kws.Threshold, .01m, 1, .01m, 2, "");
        _limit = Number(pauses, 0, "单次收音上限", "从开口计时，调整后对所有对话模式生效。", settings.Vad.LimitMs(false) / 1000m,
            VadSettings.MinLimitSeconds, VadSettings.MaxLimitSeconds, 15, 0, "秒", "说话时间 时长 长句 长语音 截断 录音 限制 最长");
        _silence = Number(pauses, 1, "说话停顿", "说长句或列举多项内容时，会自动多等一会儿。", settings.Vad.SilenceMs, 200, 5000, 50, 0, "毫秒");
        _early = Number(pauses, 2, "句末停顿", "简短问题说完后可以更快回答。设为 0 关闭。", settings.Vad.EarlySilenceMs, 0, 5000, 50, 0, "毫秒");

        var desktop = Page("电脑操作", "\uE8A7", out _);
        var windows = new SettingsGroup { Bounds = new(26, 61, ContentWidth, RowHeight) };
        _windowActions = SwitchRow(windows, 0, "窗口直达", "说「切到微信」或「最小化当前窗口」。边聊边办时需确认。", settings.WindowActionsEnabled);
        _shortcuts = new WindowShortcutsPanel(settings.WindowShortcuts) { Bounds = new(26, 143, ContentWidth, 254) };
        _shortcuts.ValueChanged += Edited;
        _windowActions.CheckedChanged += (_, _) => _shortcuts.ShowAvailability(_windowActions.Checked);
        _shortcuts.ShowAvailability(_windowActions.Checked);
        desktop.Controls.AddRange([windows, _shortcuts]);
        _search.Add("快捷口令", "自定义 指令 语音捷径 写作 最大化 还原 " + string.Join(" ", WindowCommands.Apps), _tab, _shortcuts.AddButton);

        var memoryHost = Page("记忆库", "\uE82D", out _memoryTab);
        _memory = new MemoryPage(() => MemoryLocation.Open(_settings));
        var suggestions = Toggle(false);
        suggestions.Location = new Point(329, 20);
        suggestions.AccessibleName = "主动记忆建议";
        suggestions.AccessibleDescription = "识别长期偏好后询问，确认前不写入记忆。";
        var suggestLabel = Caption("主动建议", 9.4f);
        suggestLabel.Location = new Point(263, 23);
        suggestLabel.Cursor = Cursors.Hand;
        suggestLabel.Click += (_, _) => suggestions.PerformToggle();
        suggestions.Click += (_, _) =>
        {
            try { MemoryLocation.AllowSuggestions = suggestions.Checked; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { MessageBox.Show(this, "无法保存主动建议选项。请检查本机数据目录权限。", "记忆库"); }
            suggestions.Checked = MemoryLocation.AllowSuggestions;
        };
        _search.Add("主动记忆建议", "主动建议 自动记住 偏好 提示 冲突 有效期", _memoryTab, suggestions);
        var references = Toggle(false);
        references.Location = new Point(480, 20);
        references.AccessibleName = "允许模型参考";
        references.AccessibleDescription = "关闭后停止模型参考记忆和随手记问答，仍可在本机查看和修改。";
        var label = Caption("允许模型参考", 9.2f);
        label.Location = new Point(389, 23);
        label.Cursor = Cursors.Hand;
        label.Click += (_, _) => references.PerformToggle();
        var how = new LibraryAction("", "\uE897", ActionStyle.Plain)
        {
            AccessibleName = "语音用法", Bounds = new(94, 16, 32, 32)
        };
        how.Click += (_, _) =>
        {
            using var guide = new ReplyForm(
                "「帮我记住这个」\n框选屏幕上的文字，核对后手动保存。按 Esc 取消。\n\n" +
                "「打开会议笔记」\n可以输入、粘贴或在所有人同意后开启本机转写。保存后可核对结论、勾选待办。\n\n" +
                "「整理屏幕上的待办」\n框选一段文字，校对保存后进入整理页。\n\n" +
                "「打开会前准备」\n查看下一场会议的相关笔记和待办。可在托盘「更多」开启会前 15 分钟提醒。\n\n" +
                "「我平时喜欢喝红茶」\n开启「主动建议」后，会询问是否记住偏好。明确说「记住」始终可用。个人记忆以明文保存在本机。\n\n" +
                "「记住，我住在东区，有效到本月底」\n过期后不再用于回答，原文保留在记忆库中。\n\n" +
                "「随手记，车停在 B2 区 18 号」\n核对后说「确认收藏」。下次问「我的车停在哪里」。\n\n" +
                "「每周五下午三点提醒我开组会」\n核对后说「确认提醒」。也支持每天、工作日和每月。工作日按周一至周五计算。\n\n" +
                "「今天有哪些安排」\n听完可以说「把第二项标为完成」，核对后说「确认完成」。也可以问明天或下一项。\n\n" +
                "「半小时后再提醒我」\n提醒弹出时可推迟 10 分钟、半小时或一小时。\n\n" +
                "「收藏剪贴板」或「收藏刚才的回答」\n先打开预览，手动保存。也可以说「打开知识库」「我昨天收藏了什么」「问收藏，组会有哪些安排」。\n\n" +
                "「记住，我喜欢喝乌龙茶」\n核对内容后，20 秒内说「确认记住」或「取消」。\n\n" +
                "「我喜欢喝什么」\n在本机查找。也可以问「你还记得我的昵称吗」。\n\n" +
                "「把刚才那条改成我喜欢喝花茶」\n查到一条记忆后，30 秒内可更正。核对后说「确认修改」。\n\n" +
                "「忘掉花茶」\n核对要删除的内容，再说「确认删除」。\n\n" +
                "「按我的偏好推荐一种饮料」\n在边聊边办中，打开「允许模型参考」后，语音桥可把最多三条相关偏好发给模型。关闭可停止新版语音桥后续的记忆查询。已发出的内容不会撤回。",
                "记忆库 · 语音用法");
            guide.ShowDialog(this);
        };
        var library = new LibraryAction("随手记", "\uE70B", ActionStyle.Tint)
        {
            AccessibleName = "打开随手记", Bounds = new(134, 15, 97, 34)
        };
        library.Click += (_, _) => LibraryRequested?.Invoke();
        memoryHost.Controls.AddRange([_memory, label, references, how, library, suggestLabel, suggestions]);
        _search.Add("随手记", "知识库 收藏 资料 导入 文件 问答 截图 速记 提醒 待办 今日安排 今天 日程 循环 重复 会议笔记 转写 会议纪要 整理笔记 会前准备", _memoryTab, library);
        references.Click += (_, _) =>
        {
            try { MemoryLocation.AllowReferences = references.Checked; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, "无法保存这个选项，请检查本机数据目录权限。", "记忆库", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            references.Checked = MemoryLocation.AllowReferences;
            _memory.DescribeSharing(references.Checked);
        };
        _search.Add("允许模型参考", "记忆库 隐私 本机 个性化", _memoryTab, references);
        _search.Add("记忆库", "记住 忘记 搜索记忆 偏好 长期记忆 添加 修改 删除 小本本 语音用法", _memoryTab, _memory.SearchBox);
        _memoryTab.CheckedChanged += (_, _) =>
        {
            if (_memoryTab.Checked)
            {
                suggestions.Checked = MemoryLocation.AllowSuggestions;
                references.Checked = MemoryLocation.AllowReferences;
                _memory.DescribeSharing(references.Checked);
                _memory.RefreshBook();
            }
            RefreshFooter();
        };

        var updateHost = Page("软件更新", "\uE895", out _updatesTab);
        updateHost.Controls.Add(_updates);
        // Repeating Enter in search must never trigger the install action.
        _search.Add("检查更新", "下载 安装 版本 升级 GitHub 重启", _updatesTab, _updatesTab);
        _search.Add("自动检查更新", "自动更新 定时", _updatesTab, _updates.AutoCheck);
        _search.Add("DSH 语音桥", "版本 插件 重载 连接", _updatesTab, _updatesTab);
        _content.Controls.Add(_search.Results);
        _updatesTab.CheckedChanged += (_, _) =>
        {
            RefreshFooter();
            if (_updatesTab.Checked) _updates.CheckOnOpen();
        };
        _updates.HasUnsavedSettings = () => _dirty;
        _updates.ActivityChanged += RefreshFooter;
        _saved = Values().ToArray();
        RefreshFooter();
        ResumeLayout(true);
        DpiChanged += (_, _) => BeginInvoke(() =>
        {
            if (!IsDisposed) FitToScreen(Screen.FromControl(this).WorkingArea);
        });
        ResizeEnd += (_, _) => FitToScreen(Screen.FromControl(this).WorkingArea);
    }

    private void BuildSidebar()
    {
        var brand = Caption("SpeakDive", 11, true);
        brand.Location = new Point(46, 19);
        var logo = new PictureBox { Bounds = new Rectangle(15, 16, 27, 27), SizeMode = PictureBoxSizeMode.Zoom };
        var icon = new Bitmap(88, 88);
        using (var orb = new LightOrb())
        using (var g = Graphics.FromImage(icon))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            orb.Draw(g, 44, 44, 35, .06f, 2);
        }
        logo.Image = icon;
        logo.Disposed += (_, _) => icon.Dispose();
        var prefs = Caption("偏好设置", 8.5f);
        prefs.Location = new Point(18, 101);
        var app = Caption("应用", 8.5f);
        app.Location = new Point(18, 297);
        _version.Text = "当前版本  " + _updates.CurrentVersion;
        _version.AutoSize = true;
        _version.LinkBehavior = LinkBehavior.HoverUnderline;
        _version.Font = new Font(Font.FontFamily, 8.7f);
        _version.LinkColor = Muted;
        _version.ActiveLinkColor = Blue;
        _version.Location = new Point(18, 426);
        _version.TabIndex = 9;
        _version.LinkClicked += (_, _) => OpenUpdates();
        _navigation.Controls.AddRange([logo, brand, _search, prefs, app, _version]);
    }

    private Panel Page(string title, string glyph, out RadioButton tab)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Visible = false };
        var heading = Caption(title, 15, true);
        heading.Location = new Point(24, 18);
        page.Controls.Add(heading);
        _content.Controls.Add(page);
        page.BringToFront();
        var item = new SettingsTab(glyph)
        {
            Text = title, Appearance = Appearance.Button, BackColor = Side, TabIndex = _pageCount + 1,
            Bounds = new(10, _pageCount >= 5 ? 320 + (_pageCount - 5) * 33 : 122 + _pageCount * 33, 152, 31),
            Font = new Font(Font.FontFamily, 9.5f), Cursor = Cursors.Hand
        };
        item.CheckedChanged += (_, _) =>
        {
            if (item.Checked) _search.Clear();
            page.Visible = item.Checked && !_search.Results.Visible;
        };
        _search.Results.VisibleChanged += (_, _) =>
        {
            if (item.Checked && !page.IsDisposed) page.Visible = !_search.Results.Visible;
        };
        item.Click += (_, _) => _search.Clear();
        _navigation.Controls.Add(item);
        _tab = tab = item;
        item.Checked = _pageCount++ == 0;
        return page;
    }

    private static Panel Group(Panel page, string title, int index)
    {
        int top = 61 + 173 * index;
        var section = Caption(title, 9, true);
        section.Location = new Point(25, top);
        var group = new SettingsGroup { Bounds = new(26, top + 24, ContentWidth, 2 * RowHeight) };
        page.Controls.AddRange([section, group]);
        return group;
    }

    private SettingSwitch SwitchRow(Panel group, int index, string title, string hint, bool value)
    {
        var field = Toggle(value);
        AddRow(group, index, title, hint, field);
        return field;
    }

    private SettingNumber Number(Panel group, int index, string title, string hint, decimal value,
        decimal min, decimal max, decimal step, int digits, string unit, string aliases = "")
    {
        var field = new SettingNumber(value, min, max, step, digits, unit);
        AddRow(group, index, title, hint, field, unit, aliases);
        return field;
    }

    private void AddRow(Panel group, int index, string title, string hint, Control editor, string unit = "", string aliases = "")
    {
        Row(group, index, title, hint, editor, unit);
        _search.Add(title, hint + " " + aliases, _tab, editor);
        _editors.Add(editor);
        switch (editor)
        {
            case SettingNumber n: n.ValueChanged += Edited; break;
            case SettingSwitch s: s.CheckedChanged += Edited; break;
            case ScalePicker p: p.SelectionChanged += Edited; break;
            case VoicePicker v: v.SelectionChanged += Edited; break;
        }
    }

    private IEnumerable<object> Values() => _editors.Select<Control, object>(e => e switch
    {
        SettingNumber n => n.Value,
        SettingSwitch s => s.Checked,
        ScalePicker p => p.Percent,
        VoicePicker v => v.VoiceId,
        _ => throw new InvalidOperationException("Unknown settings editor")
    }).Concat(_shortcuts.Draft);

    private SettingNumber? InvalidNumber => _editors.OfType<SettingNumber>().FirstOrDefault(n => n.InvalidInput);

    private void Edited(object? sender, EventArgs e)
    {
        _dirty = InvalidNumber != null || !Values().SequenceEqual(_saved);
        _savedJustNow = false;
        RefreshFooter();
    }

    // Keep the command bar on screen even on small displays with large text scaling.
    internal void FitToScreen(Rectangle work)
    {
        var ideal = SizeFromClientSize(LogicalToDeviceUnits(PreferredClient));
        var available = new Size(Math.Min(work.Width, ideal.Width), Math.Min(work.Height, ideal.Height));
        if (Size != available) Size = available;
        int D(int logical) => LogicalToDeviceUnits(logical);
        _navigation.AutoScrollPosition = Point.Empty;
        _navigation.AutoScroll = false;
        _version.Top = Math.Max(_updatesTab.Bottom + D(8), ClientSize.Height - D(40));
        bool shortSidebar = ClientSize.Height < _version.Bottom + D(8);
        foreach (var tab in _navigation.Controls.OfType<SettingsTab>()) tab.Width = D(shortSidebar ? 132 : 152);
        _search.FitSidebar(shortSidebar);
        _navigation.AutoScroll = shortSidebar;
        if (!work.Contains(Bounds))
            Location = new Point(work.Left + Math.Max(0, (work.Width - Width) / 2),
                work.Top + Math.Max(0, (work.Height - Height) / 2));
    }

    // A tray-only startup may use SW_HIDE. Explicitly restore even if WinForms
    // remembers the window as visible. Keep it on the monitor used for the click.
    internal void Present(bool updates)
    {
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        FitToScreen(work);
        Program.EnsureVisible(this);
        TopMost = true;
        BringToFront();
        Activate();
        TopMost = false;
        if (updates) OpenUpdates();
    }

    internal void OpenUpdates()
    {
        _search.Clear();
        if (!_updatesTab.Checked) _updatesTab.Checked = true;
        else _updates.CheckOnOpen();
    }

    internal void OpenMemory()
    {
        _search.Clear();
        if (_memoryTab.Checked) _memory.RefreshBook();
        else _memoryTab.Checked = true;
    }

    internal void RefreshMemory()
    {
        if (_memoryTab.Checked) _memory.RefreshBook();
    }

    internal void AddFromClip(Clip item)
    {
        OpenMemory();
        _memory.AddFromClip(item);
    }

    private void RefreshFooter()
    {
        bool onlyUpdates = _updatesTab.Checked && !_dirty;
        bool compact = onlyUpdates || _memoryTab.Checked && !_dirty;
        _save.Visible = !compact;
        _save.Enabled = _dirty;
        _close.Left = compact ? _save.Left : _save.Left - _close.Width - LogicalToDeviceUnits(8);
        _close.Text = _dirty ? "取消" : _updates.Checking && onlyUpdates ? "取消操作" : "关闭";
        _early.Conflict = _early.Value > _silence.Value;
        var invalid = InvalidNumber;
        _status.ForeColor = invalid != null || _early.Conflict || _shortcuts.Error != null ? ErrorColor : _dirty ? Ink : Muted;
        if (invalid != null)
            _status.Text = invalid.RangeMessage;
        else if (_early.Conflict)
            _status.Text = "句末停顿不能超过说话停顿";
        else if (_shortcuts.Error is { } message)
            _status.Text = message;
        else if (_dirty)
            _status.Text = (float)_threshold.Value != _startupThreshold
                ? "保存并重启助手后，唤醒阈值生效" : "有未保存的更改    Ctrl+S 保存";
        else if (onlyUpdates)
            _status.Text = _updates.Checking ? "关闭窗口将取消本次操作" : "仅在确认后下载并安装";
        else if (_memoryTab.Checked)
            _status.Text = "记忆以明文保存在本机";
        else if (_settings.Kws.Threshold != _startupThreshold)
            _status.Text = "已保存，重启助手后应用唤醒阈值";
        else
            _status.Text = _savedJustNow ? "已保存到本机" : "偏好设置仅保存在本机";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.F))
        {
            if (_memoryTab.Checked && !_search.HasQuery) { _memory.SearchBox.Focus(); _memory.SearchBox.SelectAll(); }
            else _search.BeginSearch();
            return true;
        }
        if (keyData == (Keys.Control | Keys.S)) { SaveSettings(); return true; }
        if (keyData == Keys.Escape && _search.HasQuery) { _search.Clear(); return true; }
        if (keyData == Keys.Escape && InvalidNumber is { ContainsFocus: true } invalid)
        {
            invalid.CancelInvalidInput();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_dirty && e.CloseReason == CloseReason.UserClosing &&
            MessageBox.Show(this, "关闭后将丢弃尚未保存的更改。确定关闭吗？", "放弃更改",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            e.Cancel = true;
        base.OnFormClosing(e);
    }

    private void SaveSettings()
    {
        if (!_dirty) return;
        _search.Clear();
        _save.Focus(); // Commit the text of an active number field before validation.
        if (InvalidNumber != null || _early.Conflict)
        {
            _search.Navigate(InvalidNumber ?? _early);
            return;
        }
        if (_shortcuts.Error != null)
        {
            _search.Navigate(_windowActions);
            _shortcuts.FocusError();
            return;
        }
        // Old configurations may deliberately use different continuous and normal limits.
        // Keep both raw values until this particular control changes.
        int limitMs = (int)(_limit.Value * 1000);
        bool changeLimit = limitMs != _settings.Vad.LimitMs(false);
        var edited = new AppSettings
        {
            FollowUpAlways = _followUp.Checked, FollowUpWaitMs = (int)(_wait.Value * 1000),
            DuplexOnWake = _duplex.Checked, DuplexIdleSeconds = (int)_idle.Value,
            DuplexStreamSpeech = _streamSpeech.Checked, DuplexNoiseGuard = _noiseGuard.Checked,
            WindowActionsEnabled = _windowActions.Checked, WindowShortcuts = _shortcuts.Draft,
            OverlayScalePercent = _scale.Percent, FollowActiveScreen = _followScreen.Checked, ReduceMotion = _reduce.Checked, CopyTranscript = _copy.Checked,
            PlayCueSound = _cue.Checked, MuteOtherSpeakersWhileListening = _mute.Checked, TtsEnabled = _speech.Checked,
            TtsVoice = _voice.VoiceId, PreferLocalVoice = _localVoice.Checked,
            TtsRate = _rate.Value == _originalRate ? _settings.TtsRate : _rate.Value.ToString("+0;-0;+0", CultureInfo.InvariantCulture) + "%",
            Vad = new VadSettings
            {
                NoSpeechTimeoutMs = (int)(_initialWait.Value * 1000), SilenceMs = (int)_silence.Value,
                EarlySilenceMs = (int)_early.Value,
                MaxUtteranceMs = changeLimit ? limitMs : _settings.Vad.MaxUtteranceMs,
                FastEyeMaxUtteranceMs = changeLimit ? limitMs : _settings.Vad.FastEyeMaxUtteranceMs
            },
            Kws = new KwsSettings { Threshold = (float)_threshold.Value }
        };
        try
        {
            _settings.SavePreferences(edited);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "未能保存本机设置，原有设置仍然有效。\n\n" + ex.Message, "保存失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        _originalRate = _rate.Value;
        _saved = Values().ToArray();
        _dirty = false;
        _savedJustNow = true;
        RefreshFooter();
        Saved?.Invoke();
    }
}
