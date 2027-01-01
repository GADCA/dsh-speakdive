using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed record MemoryAnswer(string Title, string Caption, string Speech, string Detail = "",
    bool OpenPage = false, bool Changed = false, string? LibraryQuery = null, string? ClipId = null);

// Keep voice requests local. A confirmation is bound to the exact snapshot, target,
// operation, and utterance. No generated text or tool call passes through this parser.
internal sealed partial class MemoryConversation(Func<MemoryBook> open, Func<string, MemoryAnswer?>? lookupClips = null)
{
    private sealed record Change(MemorySnapshot Snapshot, string? Id, string Section, string? Body,
        string Confirmation, long Deadline);
    private Change? _change;
    private sealed record Selection(MemorySnapshot Snapshot, MemoryEntry Item, long Until);
    private Selection? _recent;
    internal bool Pending => _change != null;
    internal void Clear() { _change = null; _recent = null; }
    internal bool Expire(long now)
    {
        if (_recent != null && now >= _recent.Until) _recent = null;
        if (_change == null || now < _change.Deadline) return false;
        Clear();
        return true;
    }

    internal const string Prefix = @"^(?:(?:麻烦你|请你|请|麻烦|你)" + Separator + @")?(?:(?:帮我|替我|给我)" + Separator + ")?";
    private const string Book = @"(?:长期记忆|记忆库|小本本|记忆)";
    private const string Separator = @"[\s，,：:。]*";
    private static readonly Regex Remember = new(Prefix +
        @"(?:记住|记一下|记下来|记个事(?:情)?|记一个(?:东西|事情|事)|记下|以后记得|别忘了|存入记忆库|保存到记忆库|(?:帮我|替我|给我)记(?=[，,:：\s]))" + Separator + "(.*)$");
    private static readonly Regex Recall = new(Prefix +
        @"(?:还记不记得|记不记得|还记得|记得|记住了|能想起|记忆库里(?:有没有|的)|查(?:一)?(?:下|查)?" + Book + @"(?:里|中)?(?:关于)?)" + Separator + "(.*)$");
    private static readonly Regex ChangeText = new(Prefix +
        @"(?:(?:把|将)" + Book + @"[里中]?的?|(?:修改|更新)" + Book + @"[里中]?的?[，,:：\s]*)" +
        @"(.+?)(?:改成|更新为|改为|换成)" + Separator + "(.*)$");
    private static readonly Regex Forget = new(Prefix +
        @"(?:忘掉|忘了|忘记|(?:删除|删掉|移除)" + Book + @"[里中]?的?|(?:删除|删掉|移除)(?=.+的记忆$))" + Separator + "(.*)$");
    private static readonly Regex Direct = new(
        @"^(?:我(?:的)?(?:生日|昵称|名字|姓名|称呼|口味|(?:饮食|咖啡)?偏好|喜好|职业|家乡|母校|专业|常用的?(?:编辑器|软件|语言))(?:是|叫|有|在)?(?:什么(?:时候)?|哪些|哪里|哪天|几月几[日号]|几号|啥|哪一个|哪个)|" +
        @"我叫(?:什么|啥)(?:名字)?|我(?:最|平时|一般)?(?:爱|喜欢|不吃|不爱|不喜欢|习惯|常用)(?:吃|喝|用|看|听)?(?:什么|啥|哪些)(?:饮料|茶|咖啡|食物|编辑器|软件|音乐|颜色)?|你(?:应该|该|要)?怎么称呼我)[呢啊呀吗]?$");
    private static readonly Regex Sensitive = new(@"密码|验证码|口令|私钥|密钥|身份证|银行卡|信用卡|护照|api[\s_-]*key|access[\s_-]*token|password|sk-[a-z0-9]{12}", RegexOptions.IgnoreCase);
    internal static bool IsSensitive(string text) => Sensitive.IsMatch(text) || Sensitive.IsMatch(FollowUp.NormalizeStopText(text));
    private static readonly Regex CustomRequest = new(
        @"^(?:请|麻烦)?(?:你)?(?:帮我|给我)?(?:根据|按照?|结合|参考|基于|用)(?:一下)?(?:我的?(?:个人|饮食|平时的?)?(?:偏好|口味|喜好|习惯|记忆库?|小本本|长期记忆|记住的内容)|你(?:对我|记住)的(?:了解|记忆|偏好)|记忆库|小本本)");

    internal static bool WantsContext(string text)
    {
        string key = FollowUp.NormalizeStopText(text);
        return CustomRequest.IsMatch(key) && !IsSensitive(text) &&
            Regex.IsMatch(key, "推荐|建议|怎么|如何|什么|哪|适合|选|安排|设计|规划|帮我想") &&
            !Regex.IsMatch(key, "不要|不用|别用|别参考|忽略|列出|全部|所有|发给|发送");
    }

    private static MemoryAnswer Notice(string text, string hint = "设置 · 记忆库") => new(text, hint, text);
    private static MemoryAnswer Choose() => Notice("有多条相关记忆，请到记忆库选择。", "未做更改 · 可说「打开记忆库」");
    private static MemoryAnswer Miss() => Notice("没有找到相关记忆。", "可以说「记住」并告诉我具体内容");
    private static MemoryAnswer Unsafe() => Notice("这类私密信息不适合语音记忆。", "请不要在记忆库保存密码或密钥");

    private static string Category(string fact) =>
        Regex.IsMatch(fact, "喜欢|讨厌|偏好|口味|习惯|不吃|不喝|过敏|常用|不用|爱喝|爱吃|爱看|爱听|偏爱") ? "偏好与习惯" :
        Regex.IsMatch(fact, "生日|名字|昵称|称呼|叫我|我叫|妈妈|爸爸|朋友|同事|家人|老师|同学") ? "人物" : "其他";

    // Only replace known single-valued fields automatically, and always show both versions.
    private static string? Field(string body)
    {
        if (Regex.IsMatch(body, "[，,；;。].")) return null;
        if (Regex.IsMatch(body, @"^(?:以后)?(?:请)?(?:叫我|称呼我|我的?昵称(?:是|叫)|我的?称呼是)")) return "昵称";
        if (Regex.IsMatch(body, @"^我(?:叫|的?(?:名字|姓名)(?:是|叫))")) return "姓名";
        if (Regex.IsMatch(body, @"^我的?生日(?:是|在|为|[：:])")) return "生日";
        if (Regex.Match(body, @"^我最(?:喜欢|爱)(吃|喝|听|看)(?!的)") is { Success: true } favorite)
            return "最爱" + favorite.Groups[1].Value;
        // Reversing an explicit like for the same object should prompt
        // a correction. Distinct likes can coexist.
        if (Regex.Match(body.TrimEnd('。'), @"^我不?(?:喜欢|爱)([吃喝看听][^，,。；;]{1,20})$") is { Success: true } taste)
            return "喜好/" + taste.Groups[1].Value;
        return null;
    }

    private static bool Same(string a, string b) =>
        string.Equals(a.Trim().TrimEnd('。', '！', '!', '.'), b.Trim().TrimEnd('。', '！', '!', '.'), StringComparison.OrdinalIgnoreCase);

    private MemoryAnswer Propose(MemorySnapshot snapshot, MemoryEntry? prior, string? body, long now)
    {
        if (body != null)
        {
            if (IsSensitive(body)) return Unsafe();
            body = MemoryLifetime.FromSpeech(body);
            if (MemoryLifetime.Until(body) == null)
            {
                if (Regex.IsMatch(body, "只记到|只记[一二三四五六七八九十两0-9]+天|有效期?到|保留到|〔到期"))
                    return Notice("没听清有效期，请在记忆库里设置。");
                if (prior != null) body = MemoryLifetime.StampBody(body, MemoryLifetime.Until(prior.Body));
            }
            else if (prior != null && MemoryLifetime.Until(prior.Body) == null)
                return Notice("这会覆盖长期记忆。请在记忆库里核对有效期。");
            if (body.Length > 240 || !body.Any(char.IsLetterOrDigit) || body.Contains('\n') || body.Contains('\r') ||
                Regex.IsMatch(FollowUp.NormalizeStopText(body), "确认(?:执行|记住|删除|修改|排队|提交)"))
                return Notice("请在记忆库里手动填写这条内容。");
            if (snapshot.Entries.Any(e => Same(e.Body, body))) return Notice("这条已经记过了。", "没有重复保存");
        }
        if (prior != null && IsSensitive(prior.Body)) return Unsafe();
        string action = body == null ? "删除" : prior != null ? "修改" : "记住";
        string section = prior?.Section ?? Category(body!);
        string title = body == null ? "删除「" + prior!.Body + "」" : prior == null ? body : "改为「" + body + "」";
        string detail = prior != null && body != null ? $"原来　{prior.Body}\n改为　{body}" : title;
        string caption = $"说「确认{action}」或「取消」";
        // Never say a confirmation back into an open microphone.
        _change = new(snapshot, prior?.Id, section, body, "确认" + action, now + 20000);
        string spoken = prior?.Body.Length > 50 || body?.Length > 50 || prior?.Body.Contains("确认") == true
            ? "请核对屏幕上的内容，再决定是否" + action + "。"
            : body == null ? $"要删除这条记忆吗？{prior!.Body}。" :
              prior != null ? $"把「{prior.Body}」改成「{body}」，对吗？" : $"要我记住「{body}」吗？";
        return new(title, caption, spoken, detail + "\n\n20 秒内" + caption);
    }

    private MemoryAnswer Confirm(string key, long now)
    {
        var pending = _change;
        Clear();
        if (pending == null || now >= pending.Deadline) return Notice("没有待确认的记忆。");
        if (pending.Confirmation != key) return Notice("确认口令不符，已取消。");
        var book = open();
        if (pending.Body == null) book.Delete(pending.Snapshot, pending.Id!);
        else
        {
            var result = book.Save(pending.Snapshot, pending.Id, pending.Section, pending.Body);
            if (result.Entries.FirstOrDefault(e => e.Body == pending.Body) is { } item)
                _recent = new(result, item, now + 30000);
        }
        return Notice(pending.Body == null ? "已删除这条记忆。" : pending.Id == null ? "记住了。" : "已更新这条记忆。") with { Changed = true };
    }

    private static MemoryEntry[] Find(MemorySnapshot snapshot, string query)
    {
        if (!query.Any(char.IsLetterOrDigit)) return [];
        var current = snapshot with { Entries = snapshot.Entries.Where(x => !MemoryLifetime.Expired(x.Body)).ToArray() };
        var exact = current.Entries.Where(x => Same(MemoryLifetime.Content(x.Body), query)).ToArray();
        return exact.Length > 0 ? exact : MemoryBook.Search(current, query);
    }

    private MemoryAnswer List(MemorySnapshot snapshot, string query, long now = 0, bool includeClips = false)
    {
        bool all = query.Length == 0;
        if (!all && IsSensitive(query)) return Unsafe();
        var visibleFacts = snapshot with { Entries = snapshot.Entries.Where(e => !MemoryLifetime.Expired(e.Body))
            .Select(e => e with { Body = MemoryLifetime.Content(e.Body) }).ToArray() };
        MemoryEntry[] hits = all ? visibleFacts.Entries : Find(visibleFacts, query);
        if (hits.Length == 0)
        {
            if (all) return Notice("记忆库还是空的。", "试试说「记住，我喜欢喝茶」");
            return (includeClips ? lookupClips?.Invoke(query) : null) ?? Miss();
        }
        if (all)
        {
            var counts = hits.GroupBy(e => e.Section).Take(12).Select(g => $"{g.Key}　{g.Count()} 条");
            return new($"记忆库里有 {hits.Length} 条记忆。", "说「打开记忆库」查看全部",
                $"我记下了 {hits.Length} 条。你可以打开记忆库查看。", string.Join("\n", counts));
        }
        var visible = hits.Where(x => !IsSensitive(x.Body)).Take(6).ToArray();
        if (visible.Length == 0) return Unsafe();
        var top = visible[0];
        if (hits.Length == 1) _recent = new(snapshot, snapshot.Entries.First(e => e.Id == top.Id), now + 30000);
        var detail = string.Join("\n\n", visible.Select(e => $"[{e.Section}]  {e.Body}"));
        string caption = hits.Length == 1 ? "来自记忆库 · 点此查看" : $"找到 {hits.Length} 条 · 点此查看";
        string speech = hits.Length > 1 || top.Body.Length > 96 ? $"找到了 {hits.Length} 条相关记忆，请看屏幕。" : top.Body;
        return new(top.Body, caption, speech, detail);
    }

    internal MemoryAnswer? Handle(string raw, long now)
    {
        try { return Parse(raw, now); }
        catch (InvalidOperationException e) { Clear(); return Notice(e.Message, "未更改记忆 · 可在设置中查看"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { Clear(); return Notice("无法访问记忆库，请检查本机文件。"); }
    }

    private MemoryAnswer? Parse(string raw, long now)
    {
        string key = FollowUp.NormalizeStopText(raw);
        if (key is "确认记住" or "确认修改" or "确认删除") return Confirm(key, now);
        bool hadDraft = Pending;
        var recent = _recent;
        Clear();
        if (hadDraft && key is "取消" or "不用了" or "算了" or "取消记忆" or "不记了" or "不要记了" or "确认执行" or "确认提交" or "确认排队")
            return Notice("已取消，没有更改记忆。");
        if (key is "打开记忆库" or "查看记忆库" or "打开我的记忆库" or "帮我打开记忆库" or "打开小本本")
            return new("已打开记忆库", "", "", OpenPage: true);
        if (key is "你记得我什么" or "你还记得我什么" or "你都记得什么" or "你都记住了什么" or "你记住了什么" or
            "你还记得什么" or "记忆库里有什么" or "你记得我的哪些信息" or "你记住了哪些" or "你记得我哪些事")
            return List(open().Read(), "");
        if (Regex.IsMatch(key, @"^(?:请|帮我)?(?:清空|清除|删除|忘掉|忘记)(?:我|我的)?(?:全部|所有|所有的|全部的)?(?:记忆|记忆库|长期记忆|一切)$"))
            return Notice("请到记忆库逐条核对后删除。", "语音不能清空记忆库");
        if (Regex.IsMatch(key, @"^(?:请)?(?:别记住|不要记住|别记下|不要记下|不用记住|别保存到记忆库|不要记录|别记录|不要记了|别记了|不要乱记|别把.+记|不要把.+记)"))
            return Notice("好的，没有保存。");

        string text = raw.Trim().TrimEnd('。', '？', '?', '！', '!', '…').TrimEnd();
        var revise = Regex.Match(text, Prefix + @"(?:把|将)(?:刚才|刚刚|刚说的)?(?:那|这)条(?:记忆)?(?:改为|改成|换成)" + Separator + "(.+)$");
        if (revise.Success || Regex.IsMatch(key, Prefix + @"(?:忘掉|忘记|删除|删掉)(?:刚才|刚刚)?(?:那|这)条(?:记忆)?$"))
        {
            if (recent == null || now >= recent.Until) return Notice("请先查一下具体是哪条记忆。");
            if (open().Read().Revision != recent.Snapshot.Revision) return Notice("记忆库已有改动，请重新查询。");
            return Propose(recent.Snapshot, recent.Item, revise.Success ? revise.Groups[1].Value.Trim() : null, now);
        }
        if (ChangeText.Match(text) is { Success: true } change)
        {
            var snapshot = open().Read();
            var hits = Find(snapshot, change.Groups[1].Value.Trim());
            if (hits.Length != 1) return hits.Length == 0 ? Miss() : Choose();
            var value = change.Groups[2].Value.Trim();
            if (Field(hits[0].Body) == "昵称" && !value.Contains("叫我") && !value.Contains("昵称")) value = "我的昵称是" + value;
            if (Field(hits[0].Body) == "生日" && !value.Contains("生日")) value = "我的生日是" + value;
            return Propose(snapshot, hits[0], value, now);
        }
        if (Forget.Match(text) is { Success: true } forget)
        {
            var query = Regex.Replace(forget.Groups[1].Value.Trim(), @"^关于|的?(?:这条)?记忆$", "");
            if (query.Length < 2 || query is "全部" or "所有" or "这个" or "那个" or "这条" or "刚才" or "刚才的" or "它们" or "我的")
                return Notice("请说清要忘掉哪条记忆。");
            var snapshot = open().Read();
            var hits = Find(snapshot, query);
            if (hits.Length != 1) return hits.Length == 0 ? Miss() : Choose();
            return Propose(snapshot, hits[0], null, now);
        }
        if (Regex.IsMatch(key, @"^(?:你)?记住(?:了|吗|什么|哪些|没)")) return Notice("请说出要查询的关键词。");
        if (Remember.Match(text) is { Success: true } add)
        {
            string body = add.Groups[1].Value.Trim();
            if (body.Length == 0 || body is "这个" or "这件事" or "这句话" or "刚才那句" or "它" or "我的偏好")
                return Notice("请在「记住」后说出具体内容。");
            if (IsSensitive(body)) return Unsafe();
            var snapshot = open().Read();
            body = MemoryLifetime.FromSpeech(body);
            var same = Related(snapshot, body);
            return same.Length > 1 ? Choose() : Propose(snapshot, same.FirstOrDefault(), body, now);
        }
        if (WantsContext(text)) return null;
        if (Direct.IsMatch(key)) return List(open().Read(), key, now);
        if (Recall.Match(text) is { Success: true } recall)
        {
            var query = Regex.Replace(recall.Groups[1].Value, @"(?:了吗|吗|呢|呀|啊)$", "").Trim();
            if (query is "什么" or "什么了" or "哪些" or "我什么") return List(open().Read(), "");
            if (query.Length < 2 || query is "了没" or "了吗") return Notice("你想查哪条记忆？");
            return List(open().Read(), query, now, includeClips: Regex.IsMatch(key, Prefix + "(?:还记得|还记不记得|记不记得)"));
        }
        return null;
    }
}
