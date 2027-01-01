namespace VoiceWake;

/// <summary>Read-only snapshot of the last reply. No additional conversation history is stored.</summary>
internal sealed class ReplyForm : Form
{
    private readonly System.Windows.Forms.Timer _feedback = new() { Interval = 2000 };

    internal ReplyForm(string reply, string title = "最近回复")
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
        ClientSize = new Size(540, 320);
        MinimumSize = new Size(350, 240);
        Padding = new Padding(24, 18, 24, 16);

        var heading = new Label
        {
            Text = title, Dock = DockStyle.Top, Height = 44,
            Font = new Font(Font.FontFamily, 14f, FontStyle.Bold)
        };
        string text = reply.ReplaceLineEndings();
        var message = new RichTextBox
        {
            Text = text, ReadOnly = true, DetectUrls = false, Dock = DockStyle.Fill,
            Font = new Font(Font.FontFamily, 11f), BackColor = BackColor, ForeColor = ForeColor,
            ScrollBars = RichTextBoxScrollBars.Vertical, BorderStyle = BorderStyle.None,
            AccessibleName = title == "最近回复" ? "完整回复" : title, TabIndex = 0
        };
        Shown += (_, _) => message.Select(0, 0);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 48, TabIndex = 1 };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 32, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        var close = new SettingsButton("关闭", false) { Size = new Size(80, 32), Margin = Padding.Empty };
        close.Click += (_, _) => Close();
        CancelButton = close;
        var copy = new SettingsButton("复制全文", true)
        {
            Size = new Size(94, 32), Margin = new Padding(8, 0, 0, 0)
        };
        copy.Click += (_, _) =>
        {
            _feedback.Stop();
            try { Clipboard.SetText(text); copy.Text = "已复制"; }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Text = "请重试"; }
            _feedback.Start();
        };
        _feedback.Tick += (_, _) =>
        {
            _feedback.Stop();
            copy.Text = "复制全文";
        };
        buttons.Controls.AddRange([copy, close]);
        footer.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = SettingsUi.Line });
        footer.Controls.Add(buttons);
        Controls.AddRange([message, heading, footer]);
        ResumeLayout(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _feedback.Dispose();
        base.Dispose(disposing);
    }
}
