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
    private readonly Panel _navigation = new() { Dock = DockStyle.Left, Width = 166, BackColor = Side };
    private readonly Panel _content = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new() { Text = "偏好设置仅保存在本机", ForeColor = Muted, AutoSize = true };
    private readonly CheckBox _followUp, _copy, _reduce, _followScreen, _cue, _mute, _speech;
    private readonly NumericUpDown _wait, _initialWait, _silence, _early, _threshold, _rate;
    private readonly ComboBox _voice;
    private readonly decimal _originalRate;
    private readonly RadioButton _recognitionTab;
    private int _pageCount;

    public bool RestartRequired { get; private set; }

    public SettingsForm(AppSettings settings)
    {
        _settings = settings;
        SuspendLayout();
        Text = "dsh-speakdive 设置";
        Font = new Font("Microsoft YaHei UI", 9f);
        ForeColor = Ink;
        BackColor = Color.White;
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        MinimizeBox = MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(726, 480);
        Controls.Add(_content);
        Controls.Add(_navigation);

        var brand = Caption("dsh-speakdive", 12f, true);
        brand.Location = new Point(18, 25);
        _navigation.Controls.Add(brand);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 66 };
        footer.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Line });
        _status.Location = new Point(28, 24);
        footer.Controls.Add(_status);
        var cancel = MakeButton("取消", 340, false);
        cancel.DialogResult = DialogResult.Cancel;
        var save = MakeButton("保存", 442, true);
        save.Click += (_, _) => SaveSettings();
        footer.Controls.AddRange([cancel, save]);
        _content.Controls.Add(footer);
        AcceptButton = save;
        CancelButton = cancel;

        var general = Page("对话与显示", out _);
        _followUp = Toggle(general, "自动续听", "回复后可以直接接着说。关闭后仅在助手请求时续听。", settings.FollowUpAlways);
        _wait = Number(general, "续听等待时间", "在这段时间内没有说话，就回到待唤醒状态。", settings.FollowUpWaitMs / 1000m, 0.5m, 60, 0.5m, 1, "秒");
        _followScreen = Toggle(general, "悬浮窗跟随当前窗口", "使用多台显示器时，关闭此项可固定在主屏。", settings.FollowActiveScreen);
        _reduce = Toggle(general, "减少动效", "减弱悬浮窗的光效和过渡动画。", settings.ReduceMotion);
        _copy = Toggle(general, "自动复制指令", "把识别结果写入剪贴板，会覆盖原有内容。", settings.CopyTranscript);

        var sound = Page("声音与播报", out _);
        _cue = Toggle(sound, "唤醒提示音", "听到唤醒词时播放一次短提示音。", settings.PlayCueSound);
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

        var recognition = Page("唤醒与识别", out _recognitionTab);
        _initialWait = Number(recognition, "首次等待时间", "说出唤醒词后，留给你开始说话的时间。", settings.Vad.NoSpeechTimeoutMs / 1000m, 0.5m, 60, 0.5m, 1, "秒");
        _silence = Number(recognition, "说话停顿", "普通模式下，停顿多久算说完一句话。", settings.Vad.SilenceMs, 200, 5000, 50, 0, "毫秒");
        _early = Number(recognition, "句末停顿", "识别出完整句子后提前结束收音。设为 0 可关闭。", settings.Vad.EarlySilenceMs, 0, 5000, 50, 0, "毫秒");
        _threshold = Number(recognition, "唤醒阈值", "数值越低越灵敏，也越容易误唤醒。重启后生效。", (decimal)settings.Kws.Threshold, 0.01m, 1, 0.01m, 2, "");
        _threshold.ValueChanged += (_, _) =>
        {
            _status.Text = (float)_threshold.Value == settings.Kws.Threshold ? "偏好设置仅保存在本机" : "唤醒阈值将在重启助手后生效";
        };
        ResumeLayout(true);
    }

    private static Label Caption(string text, float size, bool bold = false) => new()
    {
        Text = text, AutoSize = true, UseMnemonic = false,
        Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = bold ? Ink : Muted
    };

    private static Button MakeButton(string text, int x, bool primary)
    {
        var button = new Button
        {
            Text = text, Location = new Point(x, 15), Size = new Size(90, 36), FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Blue : Color.White, ForeColor = primary ? Color.White : Ink
        };
        button.FlatAppearance.BorderColor = primary ? Blue : Color.FromArgb(188, 201, 219);
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(16, 81, 173) : Side;
        return button;
    }

    private Panel Page(string title, out RadioButton tab)
    {
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Visible = false };
        var heading = Caption(title, 15f, true);
        heading.Location = new Point(26, 20);
        page.Controls.Add(heading);
        _content.Controls.Add(page);
        page.BringToFront();
        var item = new RadioButton
        {
            Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, Text = title, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 0, 0, 0), Location = new Point(12, 78 + _pageCount * 48),
            Size = new Size(142, 42), Font = new Font(Font.FontFamily, 10f), ForeColor = Muted
        };
        item.FlatAppearance.BorderSize = 0;
        item.FlatAppearance.CheckedBackColor = Selection;
        item.FlatAppearance.MouseOverBackColor = Selection;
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
        int top = 64 + (page.Controls.Count - 1) * 68;
        var row = new Panel { Location = new Point(28, top), Size = new Size(504, 68) };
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
            FollowActiveScreen = _followScreen.Checked, ReduceMotion = _reduce.Checked, CopyTranscript = _copy.Checked,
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
            RestartRequired = restart;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "未能保存本机设置，原有设置仍然有效。\n\n" + ex.Message, "保存失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private sealed record Voice(string Label, string Id)
    {
        public override string ToString() => Label;
    }

    // Keep native CheckBox keyboard handling, focus and accessibility semantics.
    private sealed class Switch : CheckBox
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            var g = e.Graphics;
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
