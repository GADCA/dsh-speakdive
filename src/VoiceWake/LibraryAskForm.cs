using System.Text.RegularExpressions;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

// Typing, searching, reading and filtering are local. Only the send button
// submits the visible set, revalidated against its original on-disk revisions.
internal sealed partial class LibraryAskForm : ModernWindow
{
    private readonly ClipLibrary _library;
    private readonly Clip[] _scope;
    private Clip[] _selected = [];
    private string[] _excerpts = [];
    private readonly DialogueClient _client = new(AppPaths.DataDir, knowledge: true);
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 120 };
    private readonly TextBox _question = new()
    {
        AccessibleName = "向收藏提问", PlaceholderText = "想从收藏里找什么？", MaxLength = 240,
        BorderStyle = BorderStyle.None, ForeColor = Ink, BackColor = Surface, Font = new("Microsoft YaHei UI", 11.4f)
    };
    private readonly Panel _input = new() { BackColor = Surface, TabIndex = 0 };
    private readonly LibraryAction _search = new("查找", "\uE721", ActionStyle.Tint) { TabIndex = 1 };
    private readonly LibraryAction _send = new("", "\uE724", ActionStyle.Primary) { TabIndex = 2 };
    private readonly LibraryAction _copy = new("复制回答", "\uE8C8", ActionStyle.Light);
    private readonly Label _status = Caption("", 9.7f);
    private readonly Label _scopeText = Caption("", 9.7f);
    private readonly Panel _preview = new() { AutoScroll = true, AccessibleName = "待发送的原文" };
    private readonly FlowLayoutPanel _ideas = new() { WrapContents = false };
    private readonly RichTextBox _result = new()
    {
        AccessibleName = "回答与引文", ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None,
        ForeColor = Ink, BackColor = Surface, ScrollBars = RichTextBoxScrollBars.Vertical, Font = new("Microsoft YaHei UI", 11.2f)
    };
    private readonly List<SourceCard> _cards = [];
    private bool _ready, _answered, _layout;
    private bool Busy => _client.Active != null;

    internal LibraryAskForm(ClipLibrary library, Clip[] scope, string query) : base(false, 70, radius: 20)
    {
        _library = library;
        _scope = scope;
        SuspendLayout();
        Text = "问收藏 · SpeakDive";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new("Microsoft YaHei UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new(612, 208);
        var icon = new LibraryMark(false) { Bounds = new(24, 17, 38, 38) };
        var title = Caption("问收藏", 14f, true);
        title.Location = new(71, 21);
        _scopeText.AutoSize = false;
        _scopeText.AutoEllipsis = true;
        _scopeText.TextAlign = ContentAlignment.MiddleLeft;
        _scopeText.Text = scope.Length == 1 ? scope[0].Title : $"{scope.Length} 条收藏";
        _input.Controls.AddRange([_question, _search]);
        _input.Paint += (_, e) => Box(e.Graphics, _input.ClientRectangle, D(16), Surface, _question.Focused ? Blue : Edge);
        _question.GotFocus += (_, _) => _input.Invalidate();
        _question.LostFocus += (_, _) => _input.Invalidate();
        Controls.AddRange([icon, title, _scopeText, _input, _preview, _result, _status, _send, _copy, _ideas]);
        AcceptButton = _search;
        _question.Text = query.Length <= 240 ? query : "";
        _question.TextChanged += (_, _) => ResetPreview();
        _search.Click += (_, _) => Preview();
        _send.Click += (_, _) => SendOrCancel();
        _copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_result.Text); _copy.Text = "已复制"; }
            catch (System.Runtime.InteropServices.ExternalException) { Status("剪贴板正在使用中。"); }
        };
        _timer.Tick += (_, _) => Poll();
        AddIdea("总结要点", "\uE8FD");
        if (scope.Length > 1)
        {
            AddIdea("最近七天", "\uE823");
            AddIdea("未完成待办", "\uE73A");
        }
        else if (scope.Length == 1) AddIdea("有哪些注意事项？", "\uE946");
        ResumeLayout(true);
        ResetPreview();
        if (_question.TextLength > 0) Preview();
        Load += (_, _) => { _ready = true; Arrange(); };
        Shown += (_, _) => { _question.Focus(); _question.Select(_question.TextLength, 0); };
        DpiChanged += (_, _) => Arrange();
    }

    private int D(int i) => LogicalToDeviceUnits(i);
    private void AddIdea(string text, string glyph)
    {
        var idea = new LibraryAction(text, glyph) { Margin = new(0, 0, 9, 0), Size = new(64 + text.Length * 14, 36) };
        idea.Click += (_, _) => { _question.Text = text; Preview(); };
        _ideas.Controls.Add(idea);
    }

    private void Arrange()
    {
        if (!_ready || _layout || IsDisposed) return;
        _layout = true;
        try
        {
            var area = Screen.FromControl(this).WorkingArea;
            int width = Math.Min(D(612), area.Width - D(24)), pad = D(24), inner = width - pad * 2;
            _scopeText.SetBounds(D(151), D(17), width - D(217), D(38));
            _input.SetBounds(pad, D(75), inner, D(56));
            _search.SetBounds(inner - D(98), D(8), D(90), D(40));
            _question.SetBounds(D(18), (_input.Height - _question.Height) / 2, inner - D(128), _question.Height);
            _ideas.SetBounds(pad, D(149), inner, D(42));
            int y = D(149), limit = Math.Max(D(205), Math.Min(D(450), area.Height - D(253)));
            if (_answered)
            {
                int want = TextRenderer.MeasureText(_result.Text, _result.Font, new(inner - D(28), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl).Height;
                int height = Math.Clamp(want + D(18), D(78), Math.Max(D(78), limit - D(110)));
                _result.SetBounds(pad, y + D(3), inner, height);
                y += height + D(10);
                limit -= height + D(10);
            }
            if (_cards.Count > 0)
            {
                _preview.SuspendLayout();
                _preview.AutoScrollPosition = Point.Empty;
                int total = 0;
                foreach (var card in _cards)
                {
                    card.Arrange(inner - D(20), total, _answered);
                    total += card.Height + D(4);
                }
                int height = Math.Min(total, limit);
                _preview.SetBounds(pad, y, inner, height);
                _preview.ResumeLayout(true);
                y += height + D(12);
            }
            else if (_scope.Length != 0 && _status.Text.Length == 0) y += D(43);
            bool action = _cards.Count > 0;
            _send.Visible = action && !_answered;
            _copy.Visible = _answered;
            _ideas.Visible = !action && _scope.Length > 0 && _status.Text.Length == 0;
            _result.Visible = _answered;
            _preview.Visible = action;
            _status.Visible = _status.Text.Length != 0;
            int actionWidth = D(_answered ? 124 : 204);
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.AutoSize = false;
            _status.Bounds = new(pad, y, inner - (action ? actionWidth + D(8) : 0), D(44));
            (_answered ? _copy : _send).SetBounds(width - pad - actionWidth, y, actionWidth, D(42));
            int h = y + (action || _status.Text.Length > 0 ? D(42) : 0) + D(20);
            if (ClientSize != new Size(width, h)) ClientSize = new(width, h);
            if (Visible) Location = new(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
                Math.Clamp(Top, area.Top + D(6), Math.Max(area.Top + D(6), area.Bottom - Height - D(10))));
        }
        finally { _layout = false; }
    }

    private void ResetPreview()
    {
        _selected = [];
        _excerpts = [];
        _send.Enabled = false;
        _answered = false;
        _copy.Text = "复制回答";
        _result.Clear();
        RenderSources();
        Status(_scope.Length == 0 ? "先收藏一条资料，再来提问。" : "");
    }

    private void Status(string text, bool error = false)
    {
        _status.Text = text;
        _status.ForeColor = error ? ErrorColor : Muted;
        Arrange();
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
        if (Busy) return;
        var question = _question.Text.Trim();
        if (_scope.Length == 0) return;
        if (question.Length == 0) { _question.Focus(); return; }
        _answered = false;
        string terms = Regex.Replace(question, @"(?:请|帮我|为我)?(?:总结|提炼|归纳|整理|概括)(?:一下)?(?:这几条|这些资料|这条|这些|这篇)?(?:的)?(?:主要内容|内容|要点|重点|摘要)?[。？?]?", "");
        var hits = _scope.Length == 1 || string.IsNullOrWhiteSpace(terms) ? _scope : ClipLibrary.Search(_scope, terms);
        if (hits.Length == 0)
        {
            ResetPreview();
            Status("没有找到相关原文，试试换个说法。");
            return;
        }
        _selected = hits.Take(3).ToArray();
        _excerpts = _selected.Select(c => Slice(c, terms)).ToArray();
        Review();
    }

    private void RenderSources()
    {
        _preview.SuspendLayout();
        foreach (var old in _cards) old.Dispose();
        _cards.Clear();
        for (int i = 0; i < _selected.Length; i++)
        {
            int index = i;
            var card = new SourceCard(i + 1, _selected[i], _excerpts[i], !_answered && !Busy && _selected.Length > 1);
            card.Open += () =>
            {
                using var full = new LibraryReader(_selected[index], _excerpts[index]);
                full.ShowDialog(this);
            };
            card.Remove += () =>
            {
                if (Busy || _answered) return;
                _selected = _selected.Where((_, n) => n != index).ToArray();
                _excerpts = _excerpts.Where((_, n) => n != index).ToArray();
                Review();
            };
            _cards.Add(card);
            _preview.Controls.Add(card);
        }
        _preview.ResumeLayout(true);
    }

    private void Review()
    {
        RenderSources();
        _send.Enabled = false;
        _send.Glyph = "\uE724";
        _send.Text = $"发送 {_selected.Length} 个片段给模型";
        if (!MemoryLocation.AllowReferences) Status("请先在记忆库开启「允许模型参考」。");
        else if (MemoryConversation.IsSensitive(_question.Text) ||
            _selected.Any(c => MemoryConversation.IsSensitive(c.Text) || MemoryConversation.IsSensitive(c.Title)))
            Status("可能含有密码或密钥，请移除敏感内容。", true);
        else { _send.Enabled = true; Status(""); }
    }

    private void SendOrCancel()
    {
        if (Busy) { Stop(); Review(); Status("已停止等待，已发送的资料无法撤回。"); return; }
        if (_selected.Length == 0 || !_send.Enabled) return;
        try
        {
            if (!MemoryLocation.AllowReferences) { Review(); return; }
            if (_selected.Any(c => !_library.IsCurrent(c)))
            {
                ResetPreview();
                Status("资料已修改或移除，未发送。请刷新收藏。", true);
                return;
            }
            _client.Submit(_question.Text.Trim(), false, 0, 0, Guid.NewGuid().ToString("N"), excerpts: _excerpts);
            _search.Enabled = _question.Enabled = false;
            _send.Text = "停止回答";
            _send.Glyph = "\uE71A";
            RenderSources();
            Status("正在阅读片段…");
            _timer.Start();
        }
        catch (InvalidOperationException e) { Status(e.Message, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Status("暂时无法发送，请检查资料目录权限。", true); }
    }

    private void Poll()
    {
        if (!MemoryLocation.AllowReferences) { Stop(); Review(); return; }
        var reply = _client.Poll(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (reply == null || reply.state == "working") return;
        Stop();
        if (reply.state != "done") { Review(); Status(reply.error ?? "暂时无法回答。", true); return; }
        _answered = true;
        _send.Enabled = false;
        _result.Text = reply.text ?? "";
        _result.Select(0, 0);
        _result.ScrollToCaret();
        RenderSources();
        Status("");
        _question.Focus();
    }

    private void Stop()
    {
        _timer.Stop();
        _client.Cancel();
        _search.Enabled = _question.Enabled = true;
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
