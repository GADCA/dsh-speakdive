using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed partial class LibraryAskForm
{
    // The entire excerpt is visible before sending. A source can be removed
    // independently and the labels are then renumbered to match the payload.
    private sealed class SourceCard : Panel
    {
        internal event Action? Open, Remove;
        private readonly Label _index;
        private readonly Label _name;
        private readonly Label _excerpt;
        private readonly LibraryAction _remove = new("", "\uE711", ActionStyle.Plain);
        private readonly LibraryAction _open = new("", "\uE8A7", ActionStyle.Plain);
        private readonly bool _canRemove;
        private readonly ToolTip _tip = new();
        internal string Body => _excerpt.Text;

        internal SourceCard(int ordinal, Clip clip, string text, bool removable)
        {
            DoubleBuffered = true;
            _canRemove = removable;
            BackColor = Surface;
            _index = Caption(ordinal.ToString(), 9.2f, true);
            _index.AutoSize = false;
            _index.ForeColor = Blue;
            _index.TextAlign = ContentAlignment.MiddleCenter;
            _index.BackColor = HC ? Side : Color.FromArgb(234, 242, 255);
            _name = Caption(clip.Title, 10.4f, true);
            _name.AutoEllipsis = true;
            _name.AutoSize = false;
            _name.TextAlign = ContentAlignment.MiddleLeft;
            _excerpt = Caption(text, 10.3f);
            _excerpt.ForeColor = HC ? Ink : Color.FromArgb(72, 81, 100);
            _excerpt.AutoSize = false;
            _open.AccessibleName = $"查看原文 {ordinal}";
            _remove.AccessibleName = $"移除片段 {ordinal}";
            foreach (var link in new Control[] { _index, _name, _open })
            {
                link.Cursor = Cursors.Hand;
                link.Click += (_, _) => Open?.Invoke();
                _tip.SetToolTip(link, $"查看原文  ·  {clip.Source}  ·  {clip.Created.LocalDateTime:yyyy/M/d}");
            }
            _tip.SetToolTip(_remove, "本次不发送");
            _remove.Click += (_, _) => Remove?.Invoke();
            Controls.AddRange([_index, _name, _open, _remove, _excerpt]);
        }

        internal void Arrange(int width, int top, bool compact)
        {
            int D(int px) => LogicalToDeviceUnits(px);
            int header = D(43);
            _remove.Visible = _canRemove;
            _remove.SetBounds(width - D(30), D(7), D(30), D(30));
            _open.SetBounds(width - D(_canRemove ? 64 : 30), D(7), D(30), D(30));
            _index.SetBounds(D(2), D(10), D(24), D(24));
            _name.SetBounds(D(34), D(3), _open.Left - D(36), header - D(6));
            int textW = width - D(39);
            int h = compact ? 0 : TextRenderer.MeasureText(_excerpt.Text, _excerpt.Font, new(textW - D(8), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height + D(8);
            _excerpt.Visible = !compact;
            _excerpt.SetBounds(D(34), header + D(1), textW, h);
            SetBounds(0, top, width, header + h + D(4));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var edge = new Pen(Line);
            e.Graphics.DrawLine(edge, 0, Height - 1, Width, Height - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }
    }
}

// Read a full source without launching its file, link or any external app.
internal sealed class LibraryReader : ModernWindow
{
    internal LibraryReader(Clip item, string excerpt) : base(false, 62)
    {
        SuspendLayout();
        Text = "收藏原文";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new(596, 420);
        var title = Caption(item.Title, 12.5f, true);
        title.AutoSize = false;
        title.AutoEllipsis = true;
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.Bounds = new(24, 11, 506, 40);
        var text = new RichTextBox
        {
            ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical,
            Font = new("Microsoft YaHei UI", 11), BackColor = Surface, ForeColor = Ink, AccessibleName = "完整原文",
            Bounds = new(26, 66, 544, 329), Text = item.Text, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom
        };
        Controls.AddRange([title, text]);
        Shown += (_, _) =>
        {
            string needle = excerpt.ReplaceLineEndings("\n");
            int index = text.Text.IndexOf(needle, StringComparison.Ordinal);
            if (index < 0) return;
            text.Select(index, 0);
            text.ScrollToCaret();
            text.Select(index, needle.Length);
            text.SelectionBackColor = HC ? Side : Color.FromArgb(232, 242, 255);
            text.Select(index, 0);
            text.ScrollToCaret();
        };
        ResumeLayout(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        Close();
        return true;
    }
}
