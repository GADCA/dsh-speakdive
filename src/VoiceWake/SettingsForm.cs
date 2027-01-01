using System.Drawing.Drawing2D;
using System.Globalization;

namespace VoiceWake;

/// <summary>Local VoiceWake settings. The running assistant keeps its current settings until Save succeeds.</summary>
internal sealed class SettingsForm : Form
{
    private static readonly Color Ink = Color.FromArgb(24, 41, 67);
    private static readonly Color Muted = Color.FromArgb(83, 101, 126);
    private static readonly Color Blue = Color.FromArgb(21, 97, 204);
    private static readonly Color Line = Color.FromArgb(231, 236, 243);
    private static readonly Color Side = Color.FromArgb(245, 248, 253);
    private static readonly Color Selection = Color.FromArgb(224, 237, 255);

    private readonly AppSettings _settings;
    private readonly Panel _navigation = new() { Dock = DockStyle.Left, Width = 158, BackColor = Side };
    private readonly Panel _content = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new() { Text = "偏好设置仅保存在本机", ForeColor = Muted, AutoSize = true };
    private readonly CheckBox _followUp, _copy, _reduce, _followScreen, _cue, _mute, _speech;
    private readonly NumericUpDown _wait, _initialWait, _silence, _early, _threshold, _rate;
    private readonly ComboBox _voice, _scale;
    private int SelectedScale => _scale.SelectedIndex switch { 2 => 100, 1 => 90, _ => AppSettings.CompactScale };
    private readonly UpdatePage _updates;
    private readonly RadioButton _updatesTab;
    private readonly Button _save, _close;
    private bool _dirty;
    private readonly decimal _originalRate;
    private readonly RadioButton _recognitionTab;
    private int _pageCount;

    internal event Action<bool>? Saved;
    internal bool UpdateBusy => _updates.Checking;

    public SettingsForm(AppSettings settings, UpdatePage updates)
    {
        _settings = settings;
        _updates = updates;
        SuspendLayout();
        Text = "设置 · SpeakDive";
        Font = new Font("Microsoft YaHei UI", 9f);
        ForeColor = Ink;
        BackColor = Color.White;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(688, 458);
        Controls.Add(_content);
        Controls.Add(_navigation);

        var brand = Caption("SpeakDive", 12f, true);
        brand.Location = new Point(50, 24);
        var logo = new PictureBox { Bounds = new Rectangle(17, 21, 29, 29) };
        using (var orb = new LightOrb())
        {
            var icon = new Bitmap(88, 88);
            using (var g = Graphics.FromImage(icon))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                orb.Draw(g, 44, 44, 35, .06f, 2);
            }
            logo.Image = icon;
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.Disposed += (_, _) => icon.Dispose();
        }
        var version = Caption("当前版本  " + updates.CurrentVersion, 8.7f);
        version.Location = new Point(17, 417);
        version.Cursor = Cursors.Hand;
        version.Click += (_, _) => OpenUpdates();
        _navigation.Controls.AddRange([logo, brand, version]);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 62 };
        footer.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Line });
        _status.Location = new Point(24, 22);
        footer.Controls.Add(_status);
        _close = MakeButton("关闭", 314, false);
        _close.Click += (_, _) => Close();
        _save = MakeButton("保存", 414, true);
        _save.Click += (_, _) => SaveSettings();
        footer.Controls.AddRange([_close, _save]);
        _content.Controls.Add(footer);
        AcceptButton = _save;
        CancelButton = _close;

        var general = Page("对话与输入", "\uE8F2", out _);
        _followUp = Toggle(general, "自动续听", "回复后可以直接接着说。关闭后仅在助手请求时续听。", settings.FollowUpAlways);
        _wait = Number(general, "续听等待时间", "超过这段时间没有说话，就回到待唤醒状态。", settings.FollowUpWaitMs / 1000m, 0.5m, 60, 0.5m, 1, "秒");
        _copy = Toggle(general, "自动复制指令", "把识别结果写入剪贴板，会覆盖原有内容。", settings.CopyTranscript);
        _cue = Toggle(general, "唤醒提示音", "听到唤醒词时播放一次短提示音。", settings.PlayCueSound);

        var display = Page("悬浮窗", "\uE7F4", out _);
        _scale = new ComboBox { Width = 129, DropDownStyle = ComboBoxStyle.DropDownList };
        _scale.Items.AddRange(["小巧    82%", "标准    90%", "宽松  100%"]);
        _scale.SelectedIndex = settings.OverlayScalePercent switch { 100 => 2, 90 => 1, _ => 0 };
        Row(display, "胶囊大小", "在下方预览大小，保存后应用到桌面。", _scale);
        _followScreen = Toggle(display, "跟随当前窗口", "使用多台显示器时，关闭此项可固定在主屏。", settings.FollowActiveScreen);
        _reduce = Toggle(display, "减少动效", "固定小球和边缘反光，保留实时音量条。", settings.ReduceMotion);
        var sample = new PictureBox { Bounds = new Rectangle(24, 262, 480, 120), BackColor = Side,
            SizeMode = PictureBoxSizeMode.CenterImage, AccessibleName = "悬浮窗大小预览" };
        RoundCorners(sample, 10);
        display.Controls.Add(sample);
        void RenderSample()
        {
            if (!sample.Visible || sample.Width < 1) return;
            var size = CapsuleRenderer.CanvasSize(DeviceDpi, SelectedScale, new Size(sample.Width, sample.Width));
            var canvas = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var renderer = new CapsuleRenderer();
            renderer.SetContent(new(CapsuleState.Listen, "帮我打开浏览器，查一下天气", "正在听"));
            renderer.CurrentWidth = renderer.DesiredWidth;
            renderer.Paint(canvas, 0, .55f, [.2f, .5f, .95f, .3f, .6f, .75f, .3f, .1f], false, reducedMotion: _reduce.Checked);
            var previous = sample.Image;
            sample.Image = canvas;
            previous?.Dispose();
        }
        sample.VisibleChanged += (_, _) => RenderSample();
        sample.SizeChanged += (_, _) => RenderSample();
        sample.Disposed += (_, _) => sample.Image?.Dispose();
        _scale.SelectedIndexChanged += (_, _) => RenderSample();
        _reduce.CheckedChanged += (_, _) => RenderSample();

        var sound = Page("声音与播报", "\uE767", out _);
        _mute = Toggle(sound, "聆听时静音", "收音和识别期间静音系统播放设备，结束后恢复。", settings.MuteOtherSpeakersWhileListening);
        _speech = Toggle(sound, "朗读回复", "关闭后只在悬浮窗显示文字。", settings.TtsEnabled);
        _voice = new ComboBox { Width = 154, DropDownWidth = 244, DropDownStyle = ComboBoxStyle.DropDownList };
        _voice.Items.AddRange([
            new Voice("晓晓 · 女声", "zh-CN-XiaoxiaoNeural"),
            new Voice("云希 · 男声", "zh-CN-YunxiNeural"),
            new Voice("晓伊 · 女声", "zh-CN-XiaoyiNeural"),
            new Voice("云健 · 男声", "zh-CN-YunjianNeural")
        ]);
        var current = _voice.Items.Cast<Voice>().FirstOrDefault(v => v.Id == settings.TtsVoice);
        if (current == null) _voice.Items.Add(current = new Voice(settings.TtsVoice, settings.TtsVoice));
        _voice.SelectedItem = current;
        Row(sound, "Edge 备用音色", "仅在使用 Edge 语音时生效。", _voice);
        int.TryParse(settings.TtsRate?.TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rate);
        _rate = Number(sound, "Edge 备用语速", "0% 为原速，负值放慢，正值加快。", rate, -50, 100, 5, 0, "%");
        _originalRate = _rate.Value;
        _speech.CheckedChanged += (_, _) => _voice.Enabled = _rate.Enabled = _speech.Checked;
        _voice.Enabled = _rate.Enabled = _speech.Checked;

        var recognition = Page("唤醒与识别", "\uE720", out _recognitionTab);
        _initialWait = Number(recognition, "首次等待时间", "说出唤醒词后，留给你开始说话的时间。", settings.Vad.NoSpeechTimeoutMs / 1000m, 0.5m, 60, 0.5m, 1, "秒");
        _silence = Number(recognition, "说话停顿", "普通模式下，停顿多久算说完一句话。", settings.Vad.SilenceMs, 200, 5000, 50, 0, "毫秒");
        _early = Number(recognition, "句末停顿", "识别出完整句子后提前结束收音。设为 0 可关闭。", settings.Vad.EarlySilenceMs, 0, 5000, 50, 0, "毫秒");
        _threshold = Number(recognition, "唤醒阈值", "数值越低越灵敏，也越容易误唤醒。重启后生效。", (decimal)settings.Kws.Threshold, 0.01m, 1, 0.01m, 2, "");
        var updateHost = Page("软件更新", "\uE895", out _updatesTab);
        updateHost.Controls.Add(_updates);
        _updatesTab.CheckedChanged += (_, _) =>
        {
            RefreshFooter();
            if (_updatesTab.Checked) _updates.CheckOnOpen();
        };
        _updates.HasUnsavedSettings = () => _dirty;
        _updates.ActivityChanged += RefreshFooter;
        void Edited(object? sender, EventArgs e) { _dirty = true; RefreshFooter(); }
        foreach (var c in new[] { _followUp, _copy, _reduce, _followScreen, _cue, _mute, _speech }) c.CheckedChanged += Edited;
        foreach (var n in new[] { _wait, _initialWait, _silence, _early, _threshold, _rate }) n.ValueChanged += Edited;
        _voice.SelectedIndexChanged += Edited;
        _scale.SelectedIndexChanged += Edited;
        RefreshFooter();
        ResumeLayout(true);
    }

    // A tray-only startup may use SW_HIDE. Explicitly restore even if WinForms
    // remembers the window as visible. Keep it on the monitor used for the click.
    internal void Present(bool updates)
    {
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (!work.Contains(Bounds))
            Location = new Point(work.Left + Math.Max(0, (work.Width - Width) / 2),
                work.Top + Math.Max(0, (work.Height - Height) / 2));
        Program.EnsureVisible(this);
        TopMost = true;
        BringToFront();
        Activate();
        TopMost = false;
        if (updates) OpenUpdates();
    }

    internal void OpenUpdates()
    {
        if (!_updatesTab.Checked) _updatesTab.Checked = true;
        else _updates.CheckOnOpen();
    }

    private void RefreshFooter()
    {
        bool onlyUpdates = _updatesTab.Checked && !_dirty;
        _save.Visible = !onlyUpdates;
        _close.Left = onlyUpdates ? _save.Left : _save.Left - _save.Width - (int)(10 * DeviceDpi / 96f);
        _close.Text = _updates.Checking && onlyUpdates ? "取消" : _dirty ? "取消" : "关闭";
        AcceptButton = onlyUpdates ? null : _save;
        _status.Text = _dirty ? ((float)_threshold.Value != _settings.Kws.Threshold
            ? "唤醒阈值将在重启助手后生效" : "有尚未保存的设置")
            : onlyUpdates ? (_updates.Checking ? "关闭窗口将取消本次操作" : "仅在确认后下载并安装") : "偏好设置仅保存在本机";
    }

    internal static void RoundCorners(Control control, int radius)
    {
        void Round()
        {
            if (SystemInformation.HighContrast) return;
            int w = control.Width, h = control.Height;
            int d = Math.Min(control.LogicalToDeviceUnits(radius * 2), Math.Min(w, h));
            if (d <= 0) return;
            using var path = new GraphicsPath();
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(w - d, 0, d, d, 270, 90);
            path.AddArc(w - d, h - d, d, d, 0, 90);
            path.AddArc(0, h - d, d, d, 90, 90);
            path.CloseFigure();
            control.Region = new Region(path);
        }
        control.SizeChanged += (_, _) => Round();
        Round();
    }

    internal static Label Caption(string text, float size, bool bold = false) => new()
    {
        Text = text, AutoSize = true, UseMnemonic = false,
        Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = bold ? Ink : Muted
    };

    internal static Button MakeButton(string text, int x, bool primary)
    {
        var button = new Button
        {
            Text = text, Location = new Point(x, 15), Size = new Size(90, 36), FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Blue : Color.White, ForeColor = primary ? Color.White : Ink
        };
        button.FlatAppearance.BorderColor = primary ? Blue : Color.FromArgb(188, 201, 219);
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(16, 81, 173) : Side;
        button.Cursor = Cursors.Hand;
        if (primary) RoundCorners(button, 6);
        return button;
    }

    private Panel Page(string title, string glyph, out RadioButton tab)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Visible = false };
        var heading = Caption(title, 15f, true);
        heading.Location = new Point(22, 18);
        page.Controls.Add(heading);
        _content.Controls.Add(page);
        page.BringToFront();
        var item = new NavigationTab(glyph)
        {
            Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, Text = title, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(38, 0, 0, 0), Location = new Point(10, 74 + _pageCount * 45),
            Size = new Size(138, 38), Font = new Font(Font.FontFamily, 10f), ForeColor = Muted
        };
        item.FlatAppearance.BorderSize = 0;
        item.FlatAppearance.CheckedBackColor = Selection;
        item.FlatAppearance.MouseOverBackColor = Selection;
        item.Cursor = Cursors.Hand;
        RoundCorners(item, 7);
        item.CheckedChanged += (_, _) =>
        {
            item.ForeColor = item.Checked ? Blue : Muted;
            page.Visible = item.Checked;
        };
        _navigation.Controls.Add(item);
        tab = item;
        item.Checked = _pageCount++ == 0;
        return page;
    }

    private static void Row(Panel page, string title, string hint, Control editor, string unit = "")
    {
        int top = 64 + (page.Controls.Count - 1) * 65;
        var row = new Panel { Location = new Point(24, top), Size = new Size(480, 65) };
        if (top > 64) row.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Line });
        var name = Caption(title, 10f, true);
        name.Location = new Point(0, 11);
        var help = Caption(hint, 9f);
        help.Location = new Point(0, 37);
        editor.AccessibleName = unit.Length == 0 ? title : $"{title}（{unit}）";
        editor.AccessibleDescription = hint;
        // Native text editors already report their DPI-scaled preferred height before the
        // form scales. Place them in logical coordinates to avoid scaling the offset twice.
        editor.Location = new Point(row.Width - editor.Width - (unit.Length > 0 ? 40 : 0), editor is CheckBox ? 20 : 22);
        if (unit.Length > 0)
        {
            var suffix = Caption(unit, 9f);
            suffix.Location = new Point(editor.Right + 6, 25);
            row.Controls.Add(suffix);
        }
        if (editor is CheckBox toggle)
        {
            name.Cursor = Cursors.Hand;
            name.Click += (_, _) => toggle.Checked = !toggle.Checked;
        }
        row.Controls.AddRange([name, help, editor]);
        page.Controls.Add(row);
    }

    private static CheckBox Toggle(Panel page, string title, string hint, bool value)
    {
        var control = new Switch { Checked = value, Size = new Size(48, 28), Cursor = Cursors.Hand };
        Row(page, title, hint, control);
        return control;
    }

    private static NumericUpDown Number(Panel page, string title, string hint, decimal value,
        decimal min, decimal max, decimal step, int digits, string unit)
    {
        var field = new NumericUpDown
        {
            Width = unit.Length == 0 ? 132 : 92, TextAlign = HorizontalAlignment.Center,
            Minimum = Math.Min(min, value), Maximum = Math.Max(max, value),
            DecimalPlaces = digits, Increment = step, Value = value, Font = new Font("Segoe UI", 10f)
        };
        Row(page, title, hint, field, unit);
        return field;
    }

    private void SaveSettings()
    {
        if (_early.Value > _silence.Value)
        {
            _recognitionTab.Checked = true;
            _early.Focus();
            MessageBox.Show(this, "句末停顿应小于或等于说话停顿。设为 0 可关闭提前判停。", "检查停顿时间",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var edited = new AppSettings
        {
            FollowUpAlways = _followUp.Checked, FollowUpWaitMs = (int)(_wait.Value * 1000),
            OverlayScalePercent = SelectedScale, FollowActiveScreen = _followScreen.Checked, ReduceMotion = _reduce.Checked, CopyTranscript = _copy.Checked,
            PlayCueSound = _cue.Checked, MuteOtherSpeakersWhileListening = _mute.Checked, TtsEnabled = _speech.Checked,
            TtsVoice = ((Voice)_voice.SelectedItem!).Id,
            TtsRate = _rate.Value == _originalRate ? _settings.TtsRate : _rate.Value.ToString("+0;-0;+0", CultureInfo.InvariantCulture) + "%",
            Vad = new VadSettings
            {
                NoSpeechTimeoutMs = (int)(_initialWait.Value * 1000), SilenceMs = (int)_silence.Value,
                EarlySilenceMs = (int)_early.Value
            },
            Kws = new KwsSettings { Threshold = (float)_threshold.Value }
        };
        try
        {
            bool restart = edited.Kws.Threshold != _settings.Kws.Threshold;
            _settings.SavePreferences(edited);
            _dirty = false;
            Saved?.Invoke(restart);
            if (_updatesTab.Checked) RefreshFooter();
            else Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "未能保存本机设置，原有设置仍然有效。\n\n" + ex.Message, "保存失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private sealed class NavigationTab(string glyph) : RadioButton
    {
        private readonly Font _icon = new("Segoe Fluent Icons", 11f);
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var area = new Rectangle(0, 0, Height, Height);
            TextRenderer.DrawText(e.Graphics, glyph, _icon, area, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) _icon.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed record Voice(string Label, string Id)
    {
        public override string ToString() => Label;
    }

    // Keep native CheckBox keyboard handling, focus and accessibility semantics.
    internal sealed class Switch : CheckBox
    {
        internal Switch() => DoubleBuffered = true;

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            var g = e.Graphics;
            // The native checkbox can be opaque. Clear pixels outside the track
            // when the same surface is reused after a tab or DPI change.
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float inset = Height * 0.12f, d = Height - inset * 2, right = Width - inset - d;
            using var track = new GraphicsPath();
            track.AddArc(inset, inset, d, d, 90, 180);
            track.AddArc(right, inset, d, d, 270, 180);
            track.CloseFigure();
            using var brush = new SolidBrush(Checked ? Blue : Color.FromArgb(146, 161, 180));
            g.FillPath(brush, track);
            var gap = d * 0.14f;
            g.FillEllipse(Brushes.White, (Checked ? right : inset) + gap, inset + gap, d - 2 * gap, d - 2 * gap);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}
