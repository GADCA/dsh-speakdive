using System.Runtime.InteropServices;

namespace VoiceWake;

/// <summary>A modeless view of the current desk. Closing it never cancels work.</summary>
internal sealed class TasksForm : Form
{
    private readonly ConversationDesk _desk;
    private readonly Label _status = SettingsUi.Caption("");
    private readonly SettingsButton _copy = new("复制全文", false);
    private readonly SettingsButton _cancel = new("停止任务并清除排队", false);
    private readonly SettingsButton _clear = new("清除排队", false);
    private readonly SettingsButton _confirm = new("确认执行", true);
    private readonly RichTextBox _details = new()
    {
        ReadOnly = true, DetectUrls = false, HideSelection = false,
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical,
        BackColor = SettingsUi.Surface, ForeColor = SettingsUi.Ink, AccessibleName = "后台任务与最近结果",
        Font = new Font("Microsoft YaHei UI", 10f)
    };
    private readonly Font _section = new("Microsoft YaHei UI", 10f, FontStyle.Bold);
    private readonly System.Windows.Forms.Timer _feedback = new() { Interval = 1800 };
    private string _snapshot = "";
    private string? _proposal;
    private long? _pressedProposal;

    internal TasksForm(ConversationDesk desk, Action confirm, Action cancel, Action clear)
    {
        _desk = desk;
        SuspendLayout();
        Text = "后台任务 · SpeakDive";
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);
        ForeColor = SettingsUi.Ink;
        BackColor = SettingsUi.Surface;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(570, 418);
        Padding = new Padding(24, 18, 24, 16);

        var header = new Panel { Dock = DockStyle.Top, Height = 68, TabIndex = 1 };
        var title = SettingsUi.Caption("后台任务", 14f, true);
        title.Location = new Point(0, 0);
        _status.AutoSize = false;
        _status.AutoEllipsis = true;
        _status.Dock = DockStyle.Bottom;
        _status.Height = 34;
        var tools = new Panel { Dock = DockStyle.Right, Width = 90 };
        _copy.Bounds = new Rectangle(0, 7, 90, 32);
        _copy.Click += (_, _) =>
        {
            _feedback.Stop();
            try { Clipboard.SetText(_snapshot.ReplaceLineEndings()); _copy.Text = "已复制"; }
            catch (ExternalException) { _copy.Text = "请重试"; }
            _feedback.Start();
        };
        _feedback.Tick += (_, _) => { _feedback.Stop(); _copy.Text = "复制全文"; };
        tools.Controls.Add(_copy);
        header.Controls.AddRange([title, _status, tools]);

        var body = new SettingsGroup { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 12, 14) };
        body.Controls.Add(_details);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(0, 18, 0, 0), TabIndex = 2 };
        var close = new SettingsButton("关闭", false) { Dock = DockStyle.Right, Width = 72 };
        close.Click += (_, _) => Close();
        CancelButton = close;
        _cancel.Width = 146;
        _cancel.Dock = _clear.Dock = DockStyle.Left;
        _clear.Width = 86;
        _confirm.Width = 92;
        _confirm.Dock = DockStyle.Right;
        _cancel.Click += (_, _) => { if (_desk.Busy) cancel(); RefreshTasks(); };
        _clear.Click += (_, _) => { if (_desk.Waiting > 0) clear(); RefreshTasks(); };
        _confirm.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) _pressedProposal = _desk.ProposalId; };
        _confirm.MouseUp += (_, _) => _pressedProposal = null;
        _confirm.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space) _pressedProposal ??= _desk.ProposalId; };
        _confirm.KeyUp += (_, _) => _pressedProposal = null;
        _confirm.Click += (_, _) =>
        {
            bool same = _pressedProposal == null || _pressedProposal == _desk.ProposalId;
            _pressedProposal = null;
            if (same && _proposal != null && _proposal == _desk.Proposal) confirm();
            RefreshTasks();
        };
        footer.Controls.AddRange([_clear, new Panel { Dock = DockStyle.Left, Width = 8 }, _cancel,
            _confirm, new Panel { Dock = DockStyle.Right, Width = 8 }, close]);
        Controls.AddRange([body, header, footer]);
        ResumeLayout(true);
        Shown += (_, _) => RefreshTasks();
        RefreshTasks();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        MinimumSize = SizeFromClientSize(LogicalToDeviceUnits(new Size(500, 270)));
    }

    internal void RefreshTasks()
    {
        if (IsDisposed || Disposing) return;
        _proposal = _desk.Proposal;
        _confirm.Enabled = _proposal != null;
        _cancel.Enabled = _desk.Busy;
        _clear.Enabled = _desk.Waiting > 0;
        _status.Text = (_desk.Busy ? "正在执行" : "当前空闲")
            + (_desk.Waiting > 0 ? $"  ·  {_desk.Waiting} 项排队" : "")
            + (_proposal != null ? "  ·  待确认  " + _proposal.ReplaceLineEndings(" ") : "");
        if (!_details.IsHandleCreated) return;
        string next = _desk.Description().ReplaceLineEndings("\n");
        if (next == _snapshot) return;
        UpdateDetails(next);
    }

    // A progress line or new result can push a long reply down the page. Map
    // selection and first visible character into the unchanged suffix before
    // restoring the scroll position. Never focus or activate on a desk update.
    private void UpdateDetails(string next)
    {
        const int SetRedraw = 0x000B, LineScroll = 0x00B6, FirstVisibleLine = 0x00CE;
        var handle = _details.Handle;
        int first = (int)SendMessage(handle, FirstVisibleLine, 0, 0);
        int top = _details.GetFirstCharIndexFromLine(first);
        int cursor = _details.SelectionStart;
        int length = _details.SelectionLength;
        int common = 0;
        while (common < Math.Min(_snapshot.Length, next.Length) &&
               _snapshot[^(common + 1)] == next[^(common + 1)]) common++;
        int Map(int index) => index >= _snapshot.Length - common && index > 0
            ? next.Length - (_snapshot.Length - index) : Math.Clamp(index, 0, next.Length);
        bool freeze = _details.Visible;
        if (freeze) SendMessage(handle, SetRedraw, 0, 0);
        try
        {
            _details.Text = next;
            _details.SelectAll();
            _details.SelectionFont = _details.Font;
            foreach (var heading in new[] { "等待确认", "正在执行", "等待执行", "最近的任务" })
            {
                int start = 0;
                if (!next.StartsWith(heading + "\n", StringComparison.Ordinal))
                {
                    int separator = next.IndexOf("\n\n" + heading + "\n", StringComparison.Ordinal);
                    if (separator < 0) continue;
                    start = separator + 2;
                }
                _details.Select(start, heading.Length);
                _details.SelectionFont = _section;
            }
            _details.Select(Map(cursor), length);
            int target = first == 0 ? 0 : _details.GetLineFromCharIndex(Map(top));
            int current = (int)SendMessage(handle, FirstVisibleLine, 0, 0);
            SendMessage(handle, LineScroll, 0, target - current);
            _snapshot = next;
        }
        finally
        {
            if (freeze) { SendMessage(handle, SetRedraw, 1, 0); _details.Invalidate(); }
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _feedback.Dispose(); _section.Dispose(); }
        base.Dispose(disposing);
    }
}
