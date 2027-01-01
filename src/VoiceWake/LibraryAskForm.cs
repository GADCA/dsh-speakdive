using System.Text.RegularExpressions;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Browsing, typing, searching and viewing the full original never submit a
// request. The one button below is the boundary between local and model use.
internal sealed partial class LibraryAskForm : Form
{
    private readonly ClipLibrary _library;
    private readonly Clip[] _scope;
    private Clip[] _selected = [];
    private string[] _excerpts = [];
    private readonly DialogueClient _client = new(AppPaths.DataDir, knowledge: true);
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 120 };
    private readonly TextBox _question = new()
    {
        AccessibleName = "向收藏提问", PlaceholderText = "例如，组会讨论了什么？", MaxLength = 240,
        BorderStyle = BorderStyle.None, Bounds = new(12, 10, 447, 22), BackColor = Surface, ForeColor = Ink
    };
    private readonly LibraryButton _search = new("查找原文", "\uE721", accent: true) { Bounds = new(510, 65, 112, 39) };
    private readonly LibraryButton _send = new("发送片段并提问", "\uE724", solid: true) { Bounds = new(464, 446, 158, 37) };
    private readonly Label _status = Caption("", 8.6f);
    private readonly Label _count = Caption("", 9.4f, true);
    private readonly RichTextBox _preview = TextArea("将发送的片段", 161, 140, Side);
    private readonly RichTextBox _result = TextArea("回答与引文", 353, 76, Surface);
    private readonly LinkLabel[] _links = new LinkLabel[3];
    private static RichTextBox TextArea(string name, int top, int height, Color bg) => new()
    {
        AccessibleName = name, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false,
        BackColor = bg, ForeColor = Ink, Bounds = new(36, top, 574, height), Font = new("Microsoft YaHei UI", 9.6f),
        ScrollBars = RichTextBoxScrollBars.Vertical, TabStop = true
    };

    internal LibraryAskForm(ClipLibrary library, Clip[] scope, string query)
    {
        _library = library;
        _scope = scope;
        SuspendLayout();
        Text = "问收藏 · SpeakDive";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScroll = true;
        Font = new("Microsoft YaHei UI", 9.4f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowIcon = ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        BackColor = Surface;
        ClientSize = new(646, 504);
        var title = Caption("问收藏", 14f, true);
        title.Location = new(21, 18);
        var context = Caption(scope.Length == 1 ? "仅当前收藏" : $"当前范围 · {scope.Length} 条");
        context.Location = new(109, 26);
        var input = new SettingsGroup { Bounds = new(24, 65, 474, 39), TabIndex = 0 };
        input.Controls.Add(_question);
        _search.TabIndex = 1;
        _count.Location = new(22, 121);
        _status.Bounds = new(22, 442, 435, 48);
        _status.AutoSize = false;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        var paper = new Panel { Bounds = new(24, 150, 598, 162), BackColor = Side };
        _preview.Location = new(12, 11);
        paper.Controls.Add(_preview);
        var answer = Caption("回答与引文", 9.4f, true);
        answer.Location = new(22, 324);
        Controls.AddRange([title, context, input, _search, _count, paper, answer, _result, _status, _send]);
        for (int i = 0; i < _links.Length; i++)
        {
            int index = i;
            var link = _links[i] = new LinkLabel
            {
                Text = $"原文 [{i + 1}]", Visible = false, LinkColor = Blue, ActiveLinkColor = Ink,
                LinkBehavior = LinkBehavior.HoverUnderline, AutoSize = true, Location = new(415 + 72 * i, 121)
            };
            link.LinkClicked += (_, _) =>
            {
                var clip = _selected[index];
                using var full = new ReplyForm(clip.Text, clip.Title);
                full.ShowDialog(this);
            };
            Controls.Add(link);
        }
        AcceptButton = _search;
        _question.Text = query.Length <= 240 ? query : "";
        _question.TextChanged += (_, _) => ResetPreview();
        _search.Click += (_, _) => Preview();
        _send.Click += (_, _) => SendOrCancel();
        _timer.Tick += (_, _) => Poll();
        ResumeLayout(true);
        ResetPreview();
        if (_question.TextLength > 0 || scope.Length == 1) Preview();
        Shown += (_, _) => { _question.Focus(); _question.SelectAll(); };
    }

    private void ResetPreview()
    {
        _selected = [];
        _excerpts = [];
        foreach (var link in _links) link.Visible = false;
        _send.Enabled = false;
        _count.Text = "原文片段";
        _preview.ForeColor = Muted;
        _preview.Text = _scope.Length == 0 ? "还没有收藏。先在随手记中保存一条资料。" :
            "输入问题，按回车在本机查找。也可以输入「总结要点」。";
        _result.ForeColor = Muted;
        _result.Text = "核对片段后再向模型提问。回答下方会列出可回查的引文。";
        Status("查找原文只在本机进行。");
    }

    private void Status(string text, bool error = false)
    {
        _status.Text = text;
        _status.ForeColor = error ? ErrorColor : Muted;
    }

    private static string Slice(Clip clip, string question)
    {
        const int limit = 680;
        string text = clip.Text.Trim();
        if (text.Length <= limit) return text;
        string center = ClipLibrary.Excerpt(clip, question, 320);
        int at = text.IndexOf(center, StringComparison.Ordinal);
        int start = Math.Clamp(at - 160, 0, text.Length - limit);
        int end = start + limit;
        if (char.IsLowSurrogate(text[start])) start++;
        if (char.IsHighSurrogate(text[end - 1])) end--;
        return text[start..end].Trim();
    }

    private void Preview()
    {
        ResetPreview();
        var question = _question.Text.Trim();
        if (_scope.Length == 0 || question.Length == 0 && _scope.Length != 1) return;
        string terms = Regex.Replace(question, @"(?:请|帮我|为我)?(?:总结|提炼|归纳|整理|概括)(?:一下)?(?:这几条|这些资料|这条|这些|这篇)?(?:的)?(?:主要内容|内容|要点|重点|摘要)?[。？?]?", "");
        var hits = _scope.Length == 1 || string.IsNullOrWhiteSpace(terms) ? _scope : ClipLibrary.Search(_scope, terms);
        if (hits.Length == 0)
        {
            _preview.Text = "当前范围没有匹配的原文。试试更短的关键词，或选中一条收藏再提问。";
            return;
        }
        _selected = hits.Take(3).ToArray();
        _excerpts = _selected.Select(c => Slice(c, terms)).ToArray();
        _preview.Clear();
        for (int i = 0; i < _selected.Length; i++)
        {
            var c = _selected[i];
            _links[i].Visible = true;
            _preview.SelectionColor = Muted;
            _preview.AppendText($"[{i + 1}]  {c.Title}   ·   {c.Source}   ·   {c.Created.LocalDateTime:yyyy/M/d}\n");
            _preview.SelectionColor = Ink;
            _preview.AppendText(_excerpts[i] + (i == _selected.Length - 1 ? "" : "\n\n"));
        }
        _preview.Select(0, 0);
        _preview.ScrollToCaret();
        _count.Text = $"原文片段   {_selected.Length} / {hits.Length}    ·    {_excerpts.Sum(s => s.Length)} 字";
        if (question.Length == 0) Status("请输入问题，按回车重新定位片段。");
        else if (!MemoryLocation.AllowReferences) Status("已关闭模型参考。可在「设置 → 记忆库」开启后重新查找。");
        else if (MemoryConversation.Sensitive.IsMatch(question) ||
            _selected.Any(c => MemoryConversation.Sensitive.IsMatch(c.Text) || MemoryConversation.Sensitive.IsMatch(c.Title)))
            Status("可能含有密码或密钥。请先移除敏感内容。", true);
        else
        {
            _send.Enabled = true;
            Status("点击发送会将问题和以上正文片段交给 DSH 模型。\n请先核对内容，已发送的资料无法撤回。");
        }
    }

    private void SendOrCancel()
    {
        if (_client.Active != null) { Stop("已停止等待，已发送的资料无法撤回。"); return; }
        if (_selected.Length == 0 || !_send.Enabled) return;
        try
        {
            if (!MemoryLocation.AllowReferences) { Preview(); return; }
            if (_selected.Any(c => !_library.IsCurrent(c)))
            {
                ResetPreview();
                Status("资料已修改或移除，未发送。请关闭窗口，刷新收藏后再试。", true);
                return;
            }
            _client.Submit(_question.Text.Trim(), false, 0, 0, Guid.NewGuid().ToString("N"), excerpts: _excerpts);
            _search.Enabled = _question.Enabled = false;
            _send.Text = "停止回答";
            _result.Text = "正在根据片段查找答案…";
            Status("已发送本次选中的片段，日常对话和后台任务可继续。");
            _timer.Start();
        }
        catch (InvalidOperationException e) { Status(e.Message, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Status("暂时无法发送，请检查本机资料目录权限。", true); }
    }

    private void Poll()
    {
        if (!MemoryLocation.AllowReferences) { Stop("模型参考已关闭。"); return; }
        var reply = _client.Poll(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (reply == null || reply.state == "working") return;
        Stop(reply.state == "done" ? "可点击原文编号回看上下文，核对模型结论。" : "未获得回答，可检查连接后重试。");
        _result.ForeColor = reply.state == "done" ? Ink : ErrorColor;
        _result.Text = reply.text ?? reply.error ?? "未收到完整回答。";
    }

    private void Stop(string message)
    {
        _timer.Stop();
        _client.Cancel();
        _send.Text = "发送片段并提问";
        _search.Enabled = _question.Enabled = true;
        _result.Text = "";
        Status(message);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); _client.Cancel(); }
        base.Dispose(disposing);
    }
}
