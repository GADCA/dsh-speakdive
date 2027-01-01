using System.Text.RegularExpressions;

namespace VoiceWake;

internal enum LibraryCommand { None, Open, New, Paste, LastReply, Ask, Screen }
internal sealed record ClipTurn(MemoryAnswer? Answer = null, LibraryCommand Command = LibraryCommand.None, string Query = "");

// Only an explicit instruction from the user creates a draft. Quoted material,
// desktop task output and model text never enter this parser as instructions.
internal sealed class ClipConversation(ClipLibrary library)
{
    private Clip? _draft;
    private long _deadline;
    internal bool Pending => _draft != null;
    internal void Clear() => _draft = null;
    internal bool Expire(long tick)
    {
        if (!Pending || tick < _deadline) return false;
        Clear();
        return true;
    }

    private const string Prefix = MemoryConversation.Prefix;
    private const string Name = @"(?:随手记|知识库|收藏夹|收藏)";
    private const string Separator = @"[\s，,。:：]*";
    private static readonly Regex Find = new(Prefix + @"(?:(?:在|从)(?:我的?)?" + Name +
        @"[里中]?(?:搜一下|找一下|查一下|搜索|查找|搜|查|找|看)|(?:搜一下|查一下|找一下|搜索|查找|查看|查询|看看|查|搜|找)(?:我的?)?" +
        Name + @"[里中]?的?|" + Name + @"[里中](?:有|关于|的)?)" + Separator + "(.*)$");
    private static readonly Regex Add = new(Prefix + @"(随手记(?:一下|一笔)?|记一笔|记个笔记|做个速记|加入知识库|存到知识库|添加待办|新建待办|记一下|记下来|记下|收藏一下|收藏(?=[，,:：\s]))" + Separator + "(.*)$");
    private static readonly Regex Ask = new(Prefix + @"(?:问问?|向)(?:我的?)?" + Name + Separator + "(.*)$");
    private static readonly Regex Remind = new(Prefix + @"((?:提醒我|(?:今天|今晚|明[日天早晚]|后天|大后天|周|下周|星期|上午|下午|早上|晚上|[0-9一二两三四五六七八九十])[^。！？?]{0,20}提醒我).+)$");
    private static readonly Regex Personal = new(@"^(?:以后叫我|称呼我|我的?(?:昵称|生日|名字|姓名|口味|职业|喜好|习惯|偏好|专业|家乡)|我(?:最|平时|一般)?(?:叫|不?喜欢|不?爱|常用|偏好|习惯|过敏|不吃|不喝))");
    private static readonly Regex Guard = new(@"确认(?:收藏|执行|修改|删除|排队|记住|提交)|\[\[|【【");

    private static ClipTurn Notice(string s) => new(new(s, "随手记 · 仅本机", s));

    internal ClipTurn? Handle(string raw, long tick)
    {
        var draft = _draft;
        Clear();
        string key = FollowUp.NormalizeStopText(raw);
        try
        {
            if (key == "确认收藏")
            {
                if (draft == null || tick >= _deadline) return Notice("没有待确认的收藏。");
                var saved = library.Save(draft);
                string done = saved.Due is { } due ? "已添加待办 · " + LibraryUi.DueDate(due) : "已收藏到「" + saved.Group + "」";
                return new(new(done, "点击查看随手记", done, saved.Text, Changed: true, LibraryQuery: "", ClipId: saved.Id));
            }
            if (draft != null && key is "取消" or "不用了" or "取消收藏" or "算了" or "不记了" or "不要记了" or
                "确认执行" or "确认排队" or "确认提交" or "确认记住" or "确认修改" or "确认删除")
                return Notice("已取消，没有收藏。");

            if (Regex.IsMatch(key, Prefix + @"(?:打开|查看|进入)(?:我的?)?" + Name + "$") || key is "随手记" or "知识库")
                return new(Command: LibraryCommand.Open);
            if (key is "新建速记" or "写速记" or "新建随手记") return new(Command: LibraryCommand.New);
            if (Regex.IsMatch(key, Prefix + @"(?:(?:把|将)?(?:这个|这段|这页|这张图|屏幕上这段|屏幕上的内容|当前屏幕)(?:记住|记下来|收藏起来|收藏|存到随手记)|(?:记住|收藏|记下|记一下)(?:这个|这段|这页|这张图|屏幕|这段文字|屏幕上这段|屏幕上的内容|当前屏幕)|截图收藏|框选收藏|屏幕收藏)(?:吧|一下)?$"))
                return new(Command: LibraryCommand.Screen);
            if (Regex.IsMatch(key, Prefix + @"(?:收藏|保存|收录)(?:一下)?剪[贴切]板(?:里?的内容|的图片|的截图)?$"))
                return new(Command: LibraryCommand.Paste);
            if (Regex.IsMatch(key, Prefix + @"(?:收藏|保存|收录)(?:一下)?(?:刚才|上一条|刚刚|最近)(?:的)?(?:回答|回复|答案)$"))
                return new(Command: LibraryCommand.LastReply);
            if (Regex.IsMatch(key, Prefix + @"(?:清空|删除|移除|删掉|清除)(?:我的?)?(?:所有|全部)?" + Name))
                return Notice("请在随手记里核对后删除。");

            string text = raw.Trim().TrimEnd('。', '！', '!', '？', '?').TrimEnd();
            if (Ask.Match(text) is { Success: true } ask)
                return new(Command: LibraryCommand.Ask, Query: ask.Groups[1].Value);
            if (Find.Match(text) is { Success: true } found)
                return Lookup(found.Groups[1].Value);
            if (Regex.IsMatch(key, @"^(?:你还记得)?我(?:的)?车(?:子)?停(?:在)?哪(?:里|儿|个车位)?[了呢吗啊]?$"))
                return Lookup("最近停车");
            if (Regex.Match(key, @"^(?:我|我的)?(今天|明天|后天|下周|这周|本周|最近)?(?:我)?(?:还)?(?:有哪些|有什么|有几个|有什么没完成的|还有哪些)(?:待办|待办事项)[呢吗]?$") is { Success: true } tasks)
                return Lookup(tasks.Groups[1].Value + "未完成待办");
            if (Regex.IsMatch(key, @"^(?:我|我的)?(?:今天|昨天|前天|上周|上个月|最近|这周|本周|本月)?(?:我)?(?:都)?(?:收藏|保存|记录|记下|记|存|导入)(?:了|过|的)(?:哪些|什么|啥)"))
                return Lookup(key.Replace("都", "").Replace("什么", "").Replace("啥", ""));
            var reminder = Remind.Match(text);
            var add = Add.Match(text);
            if (!add.Success && !reminder.Success)
            {
                if (Regex.IsMatch(key, Prefix + @"(?:随手记|(?:在|从|加入|存到|问|查|找|搜)(?:我的?)?(?:知识库|随手记|收藏夹))"))
                    return Notice("请说「打开随手记」，或「随手记」加上要收藏的内容。");
                return null;
            }
            string verb = reminder.Success ? "添加待办" : add.Groups[1].Value;
            string body = reminder.Success ? reminder.Groups[1].Value : add.Groups[2].Value.Trim();
            if (verb is "记一下" or "记下来" or "记下" && Personal.IsMatch(body)) return null;
            if (body.Length == 0) return Notice("请在随手记后说出要收藏的内容。");
            if (MemoryConversation.IsSensitive(body) || Guard.IsMatch(FollowUp.NormalizeStopText(body)) ||
                body.Contains("[[") || body.Contains("【【") || body.Length > 500 || !body.Any(char.IsLetterOrDigit))
                return Notice("这条内容不适合语音收藏。");
            var next = ClipLibrary.Draft(body, "语音");
            if (reminder.Success && (next.Due == null || next.Due <= DateTimeOffset.Now || Regex.IsMatch(body, "每[日天周月年]|每天|工作日|循环|重复")))
                return Notice("请说一个未来的具体时间，例如明天下午三点提醒我开会。");
            if (verb.EndsWith("待办")) next = next with { Group = "待办" };
            string title = next.Due is { } time ? LibraryUi.DueDate(time) + " · " + body : body;
            const string hint = "说「确认收藏」或「取消」";
            _draft = next;
            _deadline = tick + 20000;
            string speech = next.Due is { } dueAt ? $"要添加{LibraryUi.DueDate(dueAt)}的待办吗？" :
                body.Length <= 48 ? $"要收藏「{body}」吗？" : "请核对屏幕上的内容，再决定是否收藏。";
            return new(new(title, hint, speech, title + "\n\n20 秒内" + hint));
        }
        catch (InvalidOperationException ex) { return Notice(ex.Message); }
    }

    internal MemoryAnswer? Recall(string query)
    {
        var answer = Lookup(query).Answer!;
        return answer.ClipId == null ? null : answer;
    }

    private ClipTurn Lookup(string query)
    {
        var results = ClipLibrary.Search(library.Read(), query);
        if (results.Length == 0)
            return new(new("没有找到相关收藏", "点击打开随手记", "没有找到相关收藏。", LibraryQuery: query));
        var item = results[0];
        if (MemoryConversation.IsSensitive(item.Text) || MemoryConversation.IsSensitive(item.Title))
            return new(new($"找到 {results.Length} 条收藏", "点击查看随手记", "请在随手记中查看原文。",
                LibraryQuery: query, ClipId: item.Id));
        string preview = ClipLibrary.Excerpt(item, query, 95);
        if (item.Due is { } time) preview = $"{time.LocalDateTime:M 月 d 日 HH:mm} · {preview}";
        bool safe = item.Source is "语音" or "速记" && !MemoryConversation.IsSensitive(preview) &&
            !Guard.IsMatch(preview) && preview.Length <= 70;
        string spoken = safe ? preview : $"找到{results.Length}条收藏，点击可以查看原文。";
        string detail = string.Join("\n\n", results.Take(5).Select(c =>
            $"{c.Created.LocalDateTime:M 月 d 日} · {c.Source} · {c.Title}\n{ClipLibrary.Excerpt(c, query)}"));
        return new(new(preview, $"随手记 · {results.Length} 条 · 点击查看", spoken, detail, LibraryQuery: query, ClipId: item.Id));
    }
}
