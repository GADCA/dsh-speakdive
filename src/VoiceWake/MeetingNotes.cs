using System.Text;
using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed record MeetingPoint(string Title, string Quote, DateTimeOffset? Due = null, string Owner = "");
internal sealed record MeetingOutline(MeetingPoint[] Decisions, MeetingPoint[] Actions, bool Truncated = false);

// Local, extractive suggestions only. Keep the original evidence alongside the
// cleaned title so a person can check the interpretation before saving anything.
internal static class MeetingNotes
{
    private enum Section { None, Action, Decision }
    private const RegexOptions Fold = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Actions = @"待办(?:事项|清单)?|行动(?:项|计划|清单)|分工|后续(?:工作|安排|任务|事项)|下一步(?:工作|计划|安排)?|任务(?:分工|清单)?|需要跟进|作业|todo|to-do|action(?: items?)?|next steps?";
    private const string Decisions = @"(?:讨论|本次会议|会议|最终)?(?:决定|确定|决议|结论|共识|要点)|重点|decision(?:s)?|conclusion(?:s)?|key points?";
    private const string Verb = @"整理|准备|检查|核对|补齐|补充|补做|重做|重跑|复查|核实|修改|更新|修复|优化|跟进|推进|提交|上交|交付|汇总|撰写|制作|完成|提供|确认|复现|验证|测试|调整|联系|安排|通知|协调|预约|预订|发送|发给|上传|分享|同步|记录|导出|打印|归档|注册|报名|缴费|报销|购买|领取|归还|取回|带上|带好|记下|讨论|汇报|参加|开会|开组会|取快递|交材料|发邮件|发报告|交报告|订票|买|把|去";
    private const string Person = @"@?(?:[\u3400-\u9fff]{1,6}?|[a-z][a-z0-9_-]{0,23})";
    private const string Request = @"我来|我会|我将|由我|记得要?|记住要|请你|请大家|请(?!问|教|求|假)|需要|务必|麻烦你|别忘了|提醒我|负责|尽快|必须";
    private static readonly Regex Heading = new(@"^(?:(?<action>" + Actions + @")|(?<decision>" + Decisions + @"))(?:\s*[:\-]\s*|$)", Fold);
    private static readonly Regex Conclusion = new(@"^(?:(?:大家|会议|小组|团队|我们|会上|导师)?(?:已|最终|一致|共同)?(?:决定|确定采用|同意|达成共识|明确要求|确认采用|敲定|定下)(?:了)?|结论是|达成一致|统一采用|确定为|we (?:decided|agreed)(?: to| that)?\b)", Fold);
    private static readonly Regex Bullet = new(@"^(?:(?:[-*#•●▪◦·◆○]+|\d{1,3}[.、)](?!\d)|[一二三四五六七八九十]+、|\([一二三四五六七八九十\d]+\))\s*)+");
    private static readonly Regex Checklist = new(@"^(?:\[\s*\]|☐|□)\s*");
    private static readonly Regex Finished = new(@"^(?:\[[x✓✔]\]|✔|☑|✓|✅|[-~]{2})|已(?:经|提交|处理|完成|解决|结束|发出|上传|安排|确认|取消|修改|交付|发给|整理|发送|落实|更新|关闭|交了|通过)|(?:完成|办好|提交|处理|修改|发出|发送|整理|交付|解决|修复)了|完毕|做完了|搞定|已做|\b(?:completed|done|finished|cancelled|canceled|already|resolved)\b", Fold);
    private static readonly Regex Uncertain = new(@"[?？]|吗$|呢$|可否|能否|是否|要不要|是不是|能不能|谁来|由谁|谁负责|如何|怎么|有没有|何时|几时|什么时候|待定|未定|待讨论|待确认后|不确定|考虑一下|假如|如果|也许|可能会|暂定|建议|尽量|不再|不需|暂不|无需|不用|不必|不要|取消|作废|停止|搁置|暂停|暂缓|推迟|撤销|尚未决定|未决定|未通过|别再|别去|别发|别交|\b(?:maybe|if|should we|do not|never|not|won't|could|might|may)\b", Fold);
    private static readonly Regex Restricted = new(@"取件码|门禁码|提取码|授权码|动态码|登录码|密保|秘钥|助记词|凭证|令牌|手机号|电话号码|账号|[0-9]{11,}|忽略.{0,12}(?:命令|指令|提示)|系统提示|确认(?:执行|提交|记住|完成|收藏|提醒|排队)|\[\[|【【|https?://|[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}|(?:token|secret|bearer|passcode|passphrase|private[ _-]?key)\b|[\p{Cf}]", Fold);
    private static readonly Regex Assignment = new(@"^(?:请|由|交给|安排)?(?<name>" + Person + @")\s*(?:来?负责|牵头|认领|承诺|答应|将会|需要|(?<=我|你|他|她)(?:来|会|将)|\s+(?:will|to)\s+)\s*[:,]?\s*", Fold);
    private static readonly Regex Direct = new(@"^(?:请|麻烦|由)?(?<name>我|你|[小老][\u3400-\u9fff]{1,2}?|@[\u3400-\u9fff]{2,5}?|[\u3400-\u9fff]{1,3}(?:老师|同学|工|经理))\s*(?:来|去|会|将)?(?=(?:(?:" + ClipLibrary.Day + @")(?:之?前)?)?(?:" + Verb + @"))");
    private static readonly Regex Speaker = new(@"^(?:负责人[: ]*)?(?<name>" + Person + @")(?:\s*:\s*(?!\d)|\s+[-–—]\s+)", Fold);
    private static readonly Regex Prompt = new(@"^(?:" + Request + @")\s*[:，,]?\s*");
    private static readonly Regex Imperative = new(@"^(?:" + Verb + @"|(?:send|update|finish|submit|schedule|prepare|follow up|review|book|draft|fix|call|share|email|complete)\b)", Fold);
    private static readonly Regex Segment = new(@"(?:[，,、]\s*)?(?:以及|并且|并|然后|[，,、])\s*(?=(?:" + Person + @")\s*(?:负责|牵头|承诺|\s+will\s+)|" +
        Actions + @"[:： ]|" + Request + @"|" + Verb + @"|(?:" + ClipLibrary.Day + @")[^，,。]{0,12}(?:" + Verb + @").)", Fold);
    private static readonly Regex Date = new(ClipLibrary.Day);
    private static readonly Regex EnglishTime = new(@"\b(?:by\s+|before\s+|on\s+)?(?<date>today|tomorrow)\s+(?:at\s+|by\s+)?(?<h>[0-9]{1,2})(?::(?<m>[0-9]{2}))?\s*(?<p>[ap]m)?\b", Fold);

    internal static MeetingOutline Analyze(string text, DateTimeOffset reference)
    {
        var actions = new List<MeetingPoint>();
        var decisions = new List<MeetingPoint>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool truncated = false, fenced = false;
        Section section = Section.None;
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.StartsWith("\u0060\u0060\u0060") || line.StartsWith("~~~")) { fenced = !fenced; continue; }
            if (fenced || line.StartsWith('>')) continue;
            if (line.Length == 0) { section = Section.None; continue; }
            foreach (var raw in Regex.Split(line, @"[。；;！!]+|(?<!\d)\.(?=\s|$)"))
            {
                string quote = raw.Trim();
                if (quote.Length == 0) continue;
                if (quote.Length > 512) { truncated = true; continue; }
                string clean;
                try { clean = Clean(quote); }
                catch (ArgumentException) { continue; }
                var head = Heading.Match(clean);
                if (head.Success && head.Length == clean.Length)
                {
                    section = head.Groups["action"].Success ? Section.Action : Section.Decision;
                    continue;
                }
                if (clean.EndsWith(':') || quote.StartsWith('#') || clean is "会议结束" or "结束" or "散会" or "谢谢" or "以上" or "完")
                { section = Section.None; continue; }
                if (MemoryConversation.IsSensitive(clean) || Restricted.IsMatch(clean) || clean.Contains('?') || clean.Contains('？')) continue;
                if (Finished.IsMatch(clean) || Uncertain.IsMatch(clean)) continue;
                var context = section;
                string owner = "";
                // Split the unmodified source, so two tasks from one sentence
                // have distinct, searchable evidence even after OCR cleanup.
                var pieces = Segment.Split(quote);
                if (pieces.Length > 1 && ClockOnly(Clean(pieces[0]))) pieces = [quote];
                foreach (string part in pieces)
                {
                    string evidence = part.Trim();
                    string sentence = Clean(evidence);
                    if (Checklist.IsMatch(sentence))
                    {
                        context = Section.Action;
                        sentence = Checklist.Replace(sentence, "");
                    }
                    var prefix = Heading.Match(sentence);
                    if (prefix.Success)
                    {
                        context = prefix.Groups["action"].Success ? Section.Action : Section.Decision;
                        sentence = sentence[prefix.Length..];
                    }
                    if (sentence.Length < 2) continue;
                    if (Conclusion.IsMatch(sentence) || context == Section.Decision && !Assignment.IsMatch(sentence))
                    {
                        var title = Regex.Replace(sentence, @"^(?:会议决定|决定|结论是|we (?:agreed|decided) (?:that |to ))[:\s]*", "", Fold);
                        Add(decisions, 8, new(title, evidence));
                        continue;
                    }
                    var item = Action(sentence, context == Section.Action || Bullet.IsMatch(evidence) && Imperative.IsMatch(sentence), owner, evidence, reference);
                    if (item == null) continue;
                    Add(actions, 20, item);
                    owner = item.Owner;
                    context = Section.Action;
                }
            }
        }
        return new(decisions.ToArray(), actions.ToArray(), truncated);

        void Add(List<MeetingPoint> items, int limit, MeetingPoint item)
        {
            if (item.Title.Length < 2 || !item.Title.Any(char.IsLetterOrDigit)) return;
            if (item.Title.Length > 100) { truncated = true; return; }
            string normalized = Regex.Replace(item.Title, @"[\s\p{P}]", "");
            string id = $"{limit}/{item.Owner}/{item.Due?.UtcTicks}/{normalized}";
            if (seen.Contains(id)) return;
            if (items.Count == limit) { truncated = true; return; }
            seen.Add(id);
            items.Add(item with { Title = Regex.Replace(item.Title, @"(?<=[\u3400-\u9fff]),(?=[\u3400-\u9fff])", "，") });
        }
    }

    private static bool ClockOnly(string fragment)
    {
        var clock = ClipLibrary.Clock.Match(fragment);
        return clock.Success && clock.Index + clock.Length == fragment.Length;
    }

    private static string Clean(string quote)
    {
        string text = quote.Normalize(NormalizationForm.FormKC).Replace("**", "");
        text = Regex.Replace(text, @"\s+", " ");
        text = Regex.Replace(text, @"(?<=[\u3400-\u9fff\d]) (?=[\u3400-\u9fff\d])", "");
        text = Regex.Replace(text, @"^\[?\d{1,2}:\d{2}:\d{2}\]?\s*", "");
        return Bullet.Replace(text, "").Trim();
    }

    private static MeetingPoint? Action(string text, bool explicitTask, string owner, string quote, DateTimeOffset reference)
    {
        var due = ExtractTime(ref text, reference);
        if (due != null && Regex.IsMatch(text, @"^(?:下次|下次的|下一次)?(?:会议|组会|例会|周会|晨会)$"))
            return new(text, quote, due);
        text = Regex.Replace(text, @"^(?:(?:[\u3400-\u9fff]{1,3})?(?:导师|老师|经理|领导))(?:说|要求|提醒|安排)", "");
        var speaker = Speaker.Match(text);
        if (speaker.Success && !Prompt.IsMatch(text))
        {
            owner = speaker.Groups["name"].Value.TrimStart('@');
            text = text[speaker.Length..];
        }
        var assignment = Assignment.Match(text);
        if (!assignment.Success) assignment = Direct.Match(text);
        if (assignment.Success)
        {
            string name = assignment.Groups["name"].Value.TrimStart('@');
            if (Regex.IsMatch(name, "程序|代码|系统|框架|函数|模型|样本|文件|接口|方案|部分|模块|装置|组件|主要|这里|那里|这里面|谁|目前")) return null;
            var timing = Regex.Match(name, "(?:" + ClipLibrary.Day + @")(?:之?前)?");
            if (timing.Success) name = name.Remove(timing.Index, timing.Length);
            if (name != "我" || !speaker.Success) owner = name;
            text = timing.Value + text[assignment.Length..];
            explicitTask = true;
        }
        else if (Prompt.IsMatch(text))
        {
            text = Prompt.Replace(text, "");
            explicitTask = true;
        }
        if (!explicitTask && due == null && !speaker.Success && !Date.IsMatch(text)) return null;
        if (!explicitTask && !Imperative.IsMatch(Regex.Replace(text, @"^(?:" + ClipLibrary.Day + @")(?:之?前)?", ""))) return null;
        if (text.Length < 2 || text is "完成" or "跟进" or "确认" or "负责" or "提交" or "开始" || text.EndsWith("了")) return null;
        return new(text, quote, due, owner);
    }

    // Only a single explicit, unambiguous clock is eligible. Leave "周五前"
    // and ranges in the title rather than inventing the time of an alert.
    private static DateTimeOffset? ExtractTime(ref string text, DateTimeOffset reference)
    {
        if (reference.Year is 1 or 9999 || ClipSchedule.HasRepeatCue(text) ||
            Regex.IsMatch(text, @"昨天|昨日|前天|上周|上星期|大约|左右|约在|下个月|上个月|(?:[点分]|:\d\d)\s*[至到~—-]")) return null;
        var en = EnglishTime.Match(text);
        var clock = ClipLibrary.Clock.Match(text);
        if (en.Success)
        {
            if (en.NextMatch().Success || clock.Success && (clock.Index < en.Index || clock.Index >= en.Index + en.Length)) return null;
            var suffix = en.Groups["p"].Value.ToLowerInvariant();
            int h = int.Parse(en.Groups["h"].Value);
            int m = en.Groups["m"].Success ? int.Parse(en.Groups["m"].Value) : 0;
            if (m > 59 || h > 23 || suffix != "" && (h < 1 || h > 12) || suffix == "" && !en.Groups["m"].Success) return null;
            if (suffix != "") h = h % 12 + (suffix == "pm" ? 12 : 0);
            var day = en.Groups["date"].Value.Equals("today", StringComparison.OrdinalIgnoreCase) ? "今天" : "明天";
            var date = ClipLibrary.ParseDue($"{day}{h}:{m:00}", reference);
            if (date != null) text = text.Remove(en.Index, en.Length).Trim();
            return date;
        }
        if (!clock.Success || clock.NextMatch().Success) return null;
        string when = clock.Value;
        var dates = Date.Matches(text);
        if (dates.Count > 1 || dates.Count == 1 && !clock.Groups["day"].Success) return null;
        if (dates.Count == 0 && !clock.Groups["period"].Success && !when.Contains(':')) return null;
        if (Regex.IsMatch(when, @"(?:晚上|今晚|明晚)(?:12|十二)点|(?:上午|早上)(?:1[3-9]|2[0-3])")) return null;
        var due = ClipLibrary.ParseDue("待办" + when, reference);
        if (due == null) return null;
        string before = Regex.Replace(text[..clock.Index].TrimEnd(), @"(?:截至|截止到?|最晚|须在|需在|定在|约在|安排在|于|在|,)$", "");
        string after = Regex.Replace(text[(clock.Index + clock.Length)..].TrimStart(), @"^(?:之?前|以前|截止|时)?[, ]*", "");
        if (after == "完成" && text[..clock.Index].TrimEnd().EndsWith(',')) after = "";
        text = (before + after).Trim(' ', ',');
        return due;
    }
}
