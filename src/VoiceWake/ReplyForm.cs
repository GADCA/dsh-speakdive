namespace VoiceWake;

/// <summary>Read-only reply, updated until its stream finishes. No history is stored.</summary>
internal sealed class ReplyForm : ModernWindow
{
    private readonly System.Windows.Forms.Timer _feedback = new() { Interval = 2000 };
    private readonly LibraryAction _listen = new("重播", "\uE768", ActionStyle.Tint) { Visible = false };
    private readonly Label _status = SettingsUi.Caption("");
    private readonly RichTextBox _message;
    private string _text = "";
    internal event Action? PlaybackRequested;

    internal ReplyForm(string reply, string title = "最近回复") : base(true, 62, radius: 18)
    {
        SuspendLayout();
        Text = title + " · SpeakDive";
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);
        ForeColor = SettingsUi.Ink;
        BackColor = SettingsUi.Surface;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(550, 336);
        MinimumSize = new Size(462, 244);
        Padding = new Padding(24, 64, 24, 16);

        var heading = new Label
        {
            Text = title, Bounds = new(22, 0, 396, 62), TextAlign = ContentAlignment.MiddleLeft,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, AutoEllipsis = true,
            Font = new Font(Font.FontFamily, 13f, FontStyle.Bold)
        };
        _status.AutoSize = false;
        _status.AutoEllipsis = true;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.AccessibleRole = AccessibleRole.StatusBar;
        _status.Dock = DockStyle.Fill;
        _status.Visible = false;
        _status.Padding = new Padding(0, 12, 0, 0);
        _text = reply.ReplaceLineEndings();
        _message = new RichTextBox
        {
            Text = _text, ReadOnly = true, DetectUrls = false,
            Font = new Font(Font.FontFamily, 11f), BackColor = BackColor, ForeColor = ForeColor,
            ScrollBars = RichTextBoxScrollBars.Vertical, BorderStyle = BorderStyle.None,
            AccessibleName = title == "最近回复" ? "完整回复" : title, TabIndex = 0
        };
        Shown += (_, _) => _message.Select(0, 0);

        var viewport = new LibraryViewport(_message) { Dock = DockStyle.Fill };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 54, TabIndex = 1 };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, Width = 232, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Padding = new Padding(0, 15, 0, 0)
        };
        var copy = new LibraryAction("复制全文", "\uE8C8")
        {
            Size = new Size(110, 38), Margin = Padding.Empty
        };
        copy.Click += (_, _) =>
        {
            _feedback.Stop();
            try { Clipboard.SetText(_text); copy.Text = "已复制"; }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Text = "请重试"; }
            _feedback.Start();
        };
        _feedback.Tick += (_, _) =>
        {
            _feedback.Stop();
            copy.Text = "复制全文";
        };
        _listen.Size = new Size(112, 38);
        _listen.Margin = new Padding(0, 0, 9, 0);
        _listen.Click += (_, _) => PlaybackRequested?.Invoke();
        buttons.Controls.AddRange([copy, _listen]);
        footer.Controls.Add(_status);
        footer.Controls.Add(buttons);
        footer.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = SettingsUi.Line });
        Controls.AddRange([viewport, heading, footer]);
        ResumeLayout(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    internal void UpdateMessage(string reply)
    {
        string content = reply.ReplaceLineEndings();
        if (content == _text) return;
        int start = _message.SelectionStart, length = _message.SelectionLength;
        if (content.StartsWith(_text, StringComparison.Ordinal)) _message.AppendText(content[_text.Length..]);
        else _message.Text = content;
        _text = content;
        _message.Select(Math.Min(start, _message.TextLength), length);
    }

    internal void SetPlayback(bool available, bool playing, string status)
    {
        _listen.Text = playing ? "停止播报" : "重新播报";
        _listen.Glyph = playing ? "\uE71A" : "\uE768";
        _listen.AccessibleName = _listen.Text;
        _listen.Visible = available;
        _status.Text = status;
        _status.Visible = status.Length > 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _feedback.Dispose();
        base.Dispose(disposing);
    }
}
