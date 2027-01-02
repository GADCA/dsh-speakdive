using System.Runtime.InteropServices;
using System.Text;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>A single, selectable activity view. Closing it never cancels work.</summary>
internal sealed class TasksForm : ModernWindow
{
    private readonly ConversationDesk _desk;
    private readonly LibraryAction _copy = new("复制", "\uE8C8", ActionStyle.Plain) { AccessibleName = "复制全部" };
    private readonly LibraryAction _speak = new("朗读最新结果", "\uE767", ActionStyle.Tint);
    private readonly LibraryAction _cancel = new("停止操作");
    private readonly LibraryAction _clear = new("清空队列");
    private readonly LibraryAction _confirm = new("确认执行", "\uE73E", ActionStyle.Primary);
    private readonly LibraryAction _stopLookups = new("停止查询");
    private readonly Panel _footer = new() { Dock = DockStyle.Bottom, Height = 61, TabIndex = 2 };
    private readonly Panel _body = new() { Dock = DockStyle.Fill };
    private readonly Label _empty = Caption("还没有活动记录", 11f);
    private readonly LinkLabel _sources = new()
    {
        Text = "天气数据   Open-Meteo · GeoNames  /  CC BY 4.0（已改写）  ›",
        AccessibleName = "查看天气数据来源和许可", LinkBehavior = LinkBehavior.HoverUnderline,
        AutoSize = false, Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleLeft,
        LinkColor = Muted, ActiveLinkColor = Blue, Visible = false
    };
    private readonly RichTextBox _details = new()
    {
        ReadOnly = true, DetectUrls = false, HideSelection = false,
        BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical,
        BackColor = Surface, ForeColor = Ink, AccessibleName = "最近活动与结果",
        Font = new Font("Microsoft YaHei UI", 10.5f)
    };
    private readonly ActivityRail _rail;
    private readonly Font _topic = new("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
    private readonly Font _stage = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    private readonly System.Windows.Forms.Timer _feedback = new() { Interval = 1800 };
    private Entry[] _entries = [];
    private string _snapshot = "";
    private long? _proposal, _pressedProposal;
    private readonly bool _canStopLookups, _canSpeak;
    internal Func<bool>? SpeechEnabled { get; init; }
    private bool _rendered;

    private readonly record struct Entry(string Status, string Title, string Result, string Glyph, bool Weather = false);
    internal string CopyText => _entries.Any(e => e.Weather)
        ? _snapshot + "\n\n" + WeatherService.Attribution : _snapshot;

    internal TasksForm(ConversationDesk desk, Action confirm, Action cancel, Action clear, Action? stopLookups = null,
        Action? speakResult = null)
        : base(true, 62, radius: 18)
    {
        _desk = desk;
        _canStopLookups = stopLookups != null;
        _canSpeak = speakResult != null;
        SuspendLayout();
        Text = "最近活动 · SpeakDive";
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(536, !desk.Busy && desk.Waiting == 0 && !desk.Searching &&
            desk.Proposal == null && desk.Recent.Count() <= 1 && desk.LastResult.Length < 128 ? 248 : 368);
        MinimumSize = new Size(450, 248);
        Padding = new Padding(22, 76, 17, 14);

        var title = Caption("最近活动", 13f, true);
        title.AutoSize = false;
        title.TextAlign = ContentAlignment.MiddleLeft;
        title.Bounds = new(21, 0, 94, 62);
        var divider = new Panel { Bounds = new(22, 61, 492, 1), BackColor = Line,
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
        _speak.Bounds = new(206, 14, 124, 34);
        _speak.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _speak.Click += (_, _) => { if (_desk.HasResults) speakResult?.Invoke(); };
        _copy.Bounds = new(332, 14, 78, 34);
        _copy.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _copy.Click += (_, _) =>
        {
            _feedback.Stop();
            try { Clipboard.SetText(CopyText.ReplaceLineEndings()); _copy.Text = "已复制"; }
            catch (ExternalException) { _copy.Text = "请重试"; }
            _feedback.Start();
        };
        _feedback.Tick += (_, _) => { _feedback.Stop(); _copy.Text = "复制"; };

        _rail = new ActivityRail(_details) { Dock = DockStyle.Left, Width = 38 };
        var view = new LibraryViewport(_details) { Dock = DockStyle.Fill };
        _body.Controls.AddRange([view, _rail]);
        _empty.AutoSize = false;
        _empty.Dock = DockStyle.Fill;
        _empty.TextAlign = ContentAlignment.MiddleCenter;
        _sources.LinkClicked += (_, _) =>
        {
            using var source = new ReplyForm(WeatherService.Attribution.Replace(" · ", "\n\n"), "天气数据来源");
            source.ShowDialog(this);
        };

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new(0, 12, 0, 0), WrapContents = false
        };
        foreach (var button in new[] { _cancel, _clear, _stopLookups })
        {
            button.Size = new(button == _stopLookups ? 98 : 86, 36);
            button.Margin = new Padding(0, 0, 7, 0);
            actions.Controls.Add(button);
        }
        _cancel.Click += (_, _) => { if (_desk.Busy) cancel(); RefreshTasks(); };
        _clear.Click += (_, _) => { if (_desk.Waiting > 0) clear(); RefreshTasks(); };
        _stopLookups.Click += (_, _) => { if (_desk.Lookups.Any()) stopLookups?.Invoke(); RefreshTasks(); };
        _confirm.Width = 108;
        _confirm.Dock = DockStyle.Right;
        _confirm.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) _pressedProposal = _proposal; };
        _confirm.MouseUp += (_, _) => _pressedProposal = null;
        _confirm.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space) _pressedProposal ??= _proposal; };
        _confirm.KeyUp += (_, _) => _pressedProposal = null;
        _confirm.Click += (_, _) =>
        {
            bool same = _pressedProposal == null || _pressedProposal == _proposal;
            _pressedProposal = null;
            if (same && _desk.Proposal != null && _proposal == _desk.ProposalId) confirm();
            RefreshTasks();
        };
        var right = new Panel { Dock = DockStyle.Right, Width = 113, Padding = new Padding(0, 12, 5, 0) };
        right.Controls.Add(_confirm);
        _footer.Padding = new Padding(0, 12, 0, 0);
        _footer.Controls.AddRange([actions, right, new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Line }]);
        Controls.AddRange([_body, _empty, _sources, _footer, title, divider, _copy, _speak]);
        ResumeLayout(true);
        Shown += (_, _) => RefreshTasks();
        RefreshTasks();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private IEnumerable<Entry> Entries()
    {
        if (_desk.Proposal is { } request) yield return new("待确认", request, "", "\uE8FB");
        if (_desk.TaskTitle is { } title) yield return new("处理中", title, _desk.Progress, "\uE7F4");
        foreach (string query in _desk.Lookups) yield return new("查询中", query, "", "\uE721");
        foreach (string waiting in _desk.WaitingTitles) yield return new("等待中", waiting, "", "\uE823");
        // Reference the original credits once, even when comparing several cities.
        const string citation = "\n\n" + WeatherService.Attribution;
        foreach (var item in _desk.Recent)
        {
            string result = item.Result.ReplaceLineEndings("\n");
            bool weather = result.EndsWith(citation, StringComparison.Ordinal);
            yield return new("", item.Title, weather ? result[..^citation.Length] : result, "\uE8F2", weather);
        }
    }

    internal void RefreshTasks()
    {
        if (IsDisposed || Disposing) return;
        long? previous = _proposal;
        _proposal = _desk.Proposal == null ? null : _desk.ProposalId;
        bool stop = _canStopLookups && _desk.Lookups.Any();
        var entries = Entries().ToArray();
        _speak.Visible = _canSpeak && (SpeechEnabled?.Invoke() ?? true) && _desk.HasResults && !_proposal.HasValue;
        if (_rendered && previous == _proposal && entries.SequenceEqual(_entries)) return;

        _sources.Visible = entries.Any(e => e.Weather);
        _confirm.Visible = _confirm.Enabled = _proposal.HasValue;
        _cancel.Visible = _cancel.Enabled = _desk.Busy;
        _cancel.Text = _desk.Waiting > 0 ? "停止并清空" : "停止操作";
        _clear.Visible = _clear.Enabled = _desk.Waiting > 0;
        _stopLookups.Visible = _stopLookups.Enabled = stop;
        _stopLookups.Text = _desk.Lookups.Skip(1).Any() ? "停止全部查询" : "停止查询";
        _footer.Visible = _proposal.HasValue || _desk.Busy || _desk.Waiting > 0 || stop;
        _empty.Visible = entries.Length == 0;
        _body.Visible = _copy.Visible = entries.Length > 0;
        if (!_details.IsHandleCreated) return;
        _entries = entries;
        UpdateDetails(previous != _proposal && _proposal.HasValue);
        _rendered = true;
    }

    // Use structured boundaries, never strings parsed from the user's reply.
    // Keep one selectable document and preserve the reader's place while work runs.
    private void UpdateDetails(bool review)
    {
        var text = new StringBuilder();
        var marks = new List<(int Index, string Glyph, bool Active)>();
        var spans = new List<(int Start, int Length, Font Font, Color Color)>();
        void Append(string value, Font font, Color color)
        {
            value = value.ReplaceLineEndings("\n");
            spans.Add((text.Length, value.Length, font, color));
            text.Append(value);
        }
        foreach (var entry in _entries)
        {
            if (text.Length > 0) text.Append("\n\n");
            marks.Add((text.Length, entry.Glyph, entry.Status.Length > 0));
            if (entry.Status.Length > 0) Append(entry.Status + "   ", _stage, Blue);
            Append(entry.Title, _topic, Ink);
            if (entry.Result.Length > 0)
            {
                text.Append('\n');
                Append(entry.Result, _details.Font, entry.Status.Length > 0 ? Muted : Ink);
            }
        }
        var next = text.ToString();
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
            foreach (var span in spans)
            {
                _details.Select(span.Start, span.Length);
                _details.SelectionFont = span.Font;
                _details.SelectionColor = span.Color;
            }
            _details.Select(review ? 0 : Map(cursor), review ? 0 : length);
            int target = first == 0 || review ? 0 : _details.GetLineFromCharIndex(Map(top));
            int current = (int)SendMessage(handle, FirstVisibleLine, 0, 0);
            SendMessage(handle, LineScroll, 0, target - current);
            _snapshot = next;
            _rail.SetMarks(marks);
        }
        finally
        {
            if (freeze) { SendMessage(handle, SetRedraw, 1, 0); _details.Invalidate(); }
        }
    }

    // Text metrics come from RichEdit so glyphs follow wrapping, zoom and scroll.
    private sealed class ActivityRail : Control
    {
        private readonly RichTextBox _text;
        private List<(int Index, string Glyph, bool Active)> _marks = [];

        internal ActivityRail(RichTextBox text)
        {
            _text = text;
            DoubleBuffered = true;
            TabStop = false;
            text.VScroll += (_, _) => Invalidate();
            text.Resize += (_, _) => Invalidate();
            text.KeyUp += (_, _) => Invalidate();
            text.MouseWheel += (_, _) => Invalidate();
        }

        internal void SetMarks(List<(int Index, string Glyph, bool Active)> marks)
        {
            _marks = marks;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!_text.IsHandleCreated) return;
            var g = e.Graphics;
            g.Clear(Surface);
            int D(int px) => LogicalToDeviceUnits(px);
            int x = D(13), previous = 0;
            using var line = new Pen(Line, D(1));
            foreach (var mark in _marks)
            {
                int y = _text.GetPositionFromCharIndex(mark.Index).Y;
                if (previous != 0 && y > previous) g.DrawLine(line, x, previous, x, y - D(4));
                var rect = new Rectangle(0, y, D(26), D(26));
                Box(g, rect, D(10), HC ? Surface : mark.Active ? Color.FromArgb(228, 239, 255) : Side);
                Symbol(g, mark.Glyph, 10.5f, rect, mark.Active ? Blue : Muted);
                previous = y + D(32);
            }
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _feedback.Dispose();
            _topic.Dispose();
            _stage.Dispose();
        }
        base.Dispose(disposing);
    }
}
