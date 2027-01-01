using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed partial class ClipConversation
{
    // Ordinals refer to the spoken list, not to a newly sorted set of files.
    // Never retain the full body of a document for this short-lived selection.
    private sealed record Occurrence(string Id, DateTimeOffset Updated, DateTimeOffset Due, string Title);
    private sealed record Brief(Occurrence[] Rows, long Until);
    private sealed record FinishRequest(Occurrence Item);
    private Brief? _brief;
    private FinishRequest? _completion;
    private sealed record Untimed(string Day, string Subject);
    private Untimed? _untimed;
    private const string NextQuery = "未完成待办";
    private static readonly Regex DayQuestion = new(Prefix +
        @"(?:说说|说一下|告诉我|看看|查一下|读一下|播报一下|播报|读一读|读读)?(?:我|我的)?(?<day>今天|今日|明天|明日)(?:我|我的|的)?" +
        @"(?:(?:还|都)?(?:有|都还有)?(?:什么|哪些|几个|多少|啥)(?:没完成的|要做的|没做完的)?(?:事(?:情)?|安排|计划|行程|日程|任务|提醒|待办(?:事项)?)" +
        @"|(?:还)?(?:要|需要)(?:做|忙|办)(?:点)?(?:什么|啥|哪些事)|(?:的)?(?:安排|日程|行程|提醒|待办(?:事项)?)(?:是什么|有哪些|有几个|还有哪些|还有什么|有多少)?)" +
        @"(?:要做|没做完|没完成|要办)?[吗呢啊呀]?$");

    private static readonly Regex NextQuestion = new(Prefix +
        @"(?:我|我的)?(?:接下来|下一[项个条次]|最近的一个)(?:的|我)?(?:还)?(?:有|是)?(?:什么|哪些|啥)?(?:待办|提醒|安排|日程|行程)(?:是什么|是啥|是几点|在什么时候|是什么时候|几点)?[呢吗啊]?$");
    private const string Ordinal = @"(?:第(?<index>[一二两三四五六七八九十0-9]+)(?:项|条|个)(?:待办|提醒|安排)?|这(?:一)?(?:项|条|个)(?:待办|提醒|安排)?)";
    private static readonly Regex CompletePosition = new(Prefix + @"(?:(?:把|将)?" + Ordinal +
        @"(?:标记?为(?:已)?完成|记为(?:已)?完成|完成了|已完成|做完了|办完了)|(?:完成|勾掉|勾选)" + Ordinal + @")[吧了]?$");

    private const string RepeatDay = @"每天|每日|每一天|(?:每个?)?工作日|每个?(?:周|星期|礼拜)[一二三四五六日天1-7]|每个?月(?:底|末|最后一天|[0-9一二两三四五六七八九十]{1,3}[号日])";
    private const string DayName = RepeatDay + "|" + ClipLibrary.Day;
    private const string PartOfDay = ClipLibrary.Period;
    private const string PartialTime = @"(?:(?:" + DayName + @")(?:" + PartOfDay + @")?|(?:" + PartOfDay + @"))";
    private static readonly Regex IncompleteReminder = new(
        @"^(?<day>" + PartialTime + @")?[，, ]*提醒我(?<what>.+)$");

    private ClipTurn? AskForTime(ref string body, long tick)
    {
        var request = IncompleteReminder.Match(body);
        if (!request.Success) return null;
        string subject = request.Groups["what"].Value.TrimStart('，', ',', '：', ':', ' ');
        string day = request.Groups["day"].Value;
        if (day == "" && Regex.Match(subject, "^" + PartialTime) is { Success: true } initial)
        {
            day = initial.Value;
            subject = subject[initial.Length..].TrimStart('，', ',', ' ');
        }
        if (subject.Length == 0) return Notice("请说出要提醒的事情。");
        if (ClipLibrary.Clock.Match(subject) is { Success: true } at)
        {
            // A clock mentioned inside the task must not discard a day the speaker
            // specified earlier. Only move an unambiguous clock next to that day.
            if (at.Index > 0 || at.Groups["day"].Success)
                return Notice("请把日期和时间放在一起说，例如明天下午三点提醒我交材料。");
            var what = subject[at.Length..].TrimStart('，', ',', ' ', '：', ':');
            if (what.Length == 0) return Notice("请说出要提醒的事情。");
            if (day.Length > 0) body = day + at.Value + "提醒我" + what;
            return null;
        }
        if (subject.Length > 100 || ClipSchedule.HasRepeatCue(subject) ||
            Regex.IsMatch(subject, @"提醒我|(?:分钟|小时)后|直到|连续|为期|取消|不要|别再|下个?月|下星期|下周|周末|[0-9一二三四五六七八九十]+[月日号年]|[?？]")) return null;
        _untimed = new(day, subject);
        _deadline = tick + 20000;
        string question = day == "" ? "什么时候提醒你？" : $"{day}几点提醒你？";
        return new(new(subject, question, question, subject + "\n" + question));
    }

    private static string? TimeResponse(Untimed pending, string raw)
    {
        string answer = Regex.Replace(raw.Trim().TrimEnd('。', '！', '!', '吧'), @"\s+", "");
        if (answer.Length is < 2 or > 36) return null;
        answer = Regex.Replace(answer, @"^(?:就在|就定在|定在|设在|设为|改成|就|在)", "");
        bool relative = Regex.IsMatch(answer, @"^[0-9零一二两三四五六七八九十]{1,3}(?:分钟|个?小时)(?:之|以)?后$");
        if (!relative)
        {
            var clock = ClipLibrary.Clock.Match(answer);
            if (!clock.Success || clock.Index + clock.Length != answer.Length) return null;
            if (clock.Index > 0 && !Regex.IsMatch(answer[..clock.Index], @"^(?:" + RepeatDay + @")$") &&
                !ClipSchedule.TryParse(answer, DateTimeOffset.Now, out _, out _)) return null;
            if (clock.Index == 0 && !clock.Groups["day"].Success)
            {
                string day = pending.Day;
                if (clock.Groups["period"].Success) day = Regex.Replace(day, @"(?:" + PartOfDay + @")$", "");
                answer = day + answer;
            }
        }
        // Changes of frequency need a fresh command. No follow-up can silently
        // turn a repeated request into a single alert, or confirm a write.
        if (ClipSchedule.HasRepeatCue(pending.Day) && !ClipSchedule.HasRepeatCue(answer))
        {
            var clock = ClipLibrary.Clock.Match(answer);
            var specified = clock.Groups["day"].Value;
            if (!relative && specified.Length > 0 && pending.Day.StartsWith("每" + specified, StringComparison.Ordinal))
                answer = "每" + answer;
            else throw new InvalidOperationException("时间和原来的重复规则不一致，请重新说完整的提醒。");
        }
        return answer + "提醒我" + pending.Subject;
    }

    private static string ReminderSubject(string body)
    {
        int marker = body.IndexOf("提醒我", StringComparison.Ordinal);
        if (marker < 0) return "";
        string value = body[(marker + 3)..].TrimStart('，', ',', ' ', '：', ':');
        if (marker == 0)
        {
            var clock = ClipLibrary.Clock.Match(value);
            if (!clock.Success) return "";
            value = value[(clock.Index + clock.Length)..].TrimStart('，', ',', ' ', '：', ':');
        }
        return value;
    }

    private ClipTurn? Agenda(string key, Brief? previous, long tick)
    {
        var now = DateTimeOffset.Now;
        if (Regex.Match(key, Prefix + @"(?:打开|进入|查看)(?:我|我的)?(今天|今日|明天|明日)(?:的)?(?:安排|日程|行程|提醒|待办(?:事项)?)$")
            is { Success: true } open)
            return new(Command: LibraryCommand.Open, Query: open.Groups[1].Value.StartsWith("明") ? ClipAgenda.TomorrowView : ClipAgenda.TodayView);
        if (CompletePosition.Match(key) is { Success: true } finish)
        {
            if (previous == null || tick >= previous.Until)
                return Notice("请先问我今天有哪些待办。");
            string index = finish.Groups["index"].Value;
            int position = index switch
            {
                "1" or "一" => 1, "2" or "二" or "两" => 2, "3" or "三" => 3,
                "" when previous.Rows.Length == 1 => 1, _ => 0
            };
            if (position == 0 || position > previous.Rows.Length)
                return Notice("请按刚才播报的序号选择一项。");
            var selected = previous.Rows[position - 1];
            if (selected.Title == "") return Notice("请在随手记中核对并完成这项待办。");
            var item = Resolve(selected, now);
            _completion = new(selected);
            _deadline = tick + 20000;
            string stamp = LibraryUi.DueDate(selected.Due);
            string label = item.Repeat == null ? "标为完成" : "完成本次";
            string caption = "说「确认完成」或「取消」";
            return new(new($"{label} · {selected.Title}", caption, $"要把{stamp}的「{selected.Title}」标为完成吗？",
                $"{label}　{stamp}　{selected.Title}\n\n20 秒内{caption}"));
        }

        var day = DayQuestion.Match(key);
        bool next = !day.Success && NextQuestion.IsMatch(key);
        if (!day.Success && !next) return null;
        bool tomorrow = day.Groups["day"].Value.StartsWith("明");
        string labelDay = next ? "接下来" : tomorrow ? "明天" : "今天";
        string query = next ? NextQuery : tomorrow ? ClipAgenda.TomorrowView : ClipAgenda.TodayView;
        var tasks = library.ReadScheduled(now);
        var rows = next ? ClipAgenda.Upcoming(tasks, now).Take(1).ToArray() :
            tomorrow ? ClipAgenda.Tomorrow(tasks, now) : ClipAgenda.Today(tasks, now);
        if (rows.Length == 0)
        {
            string empty = library.SkippedCount > 0 ? "有资料无法读取，请打开随手记核对。" : labelDay + "没有定时待办。";
            return new(new(empty, "随手记 · 点击查看", empty, LibraryQuery: query));
        }
        var numbered = rows.Take(3).Select(c => new Occurrence(c.Id, c.Updated, c.Due!.Value, SafeTitle(c))).ToArray();
        _brief = new(numbered, tick + 45000);
        string Line(Occurrence row)
        {
            var time = row.Due.LocalDateTime;
            string stamp = next || time.Date < now.LocalDateTime.Date ? LibraryUi.DueDate(row.Due) : time.ToString("HH:mm");
            return $"{stamp}　{(row.Title == "" ? "请在随手记中查看" : row.Title)}";
        }
        int overdue = rows.Count(c => c.Due < now);
        string tail = overdue > 0 ? $"，其中 {overdue} 项已逾期" : "";
        string summary = next ? "下一项" : $"{labelDay}共 {rows.Length} 项{tail}";
        string speech = summary + "。" + string.Join("。", numbered.Select((row, i) =>
            (numbered.Length > 1 ? $"第{i + 1}项，" : "") + Line(row))) + "。";
        if (rows.Length > numbered.Length) speech += "其余请在随手记查看。";
        string first = Line(numbered[0]);
        string captionText = $"{summary} · 点击查看";
        string detail = summary + "\n\n" + string.Join("\n", numbered.Select((row, i) => $"{i + 1}. {Line(row)}"));
        return new(new(first, captionText, speech, detail, LibraryQuery: query, ClipId: numbered[0].Id));
    }

    private static string SafeTitle(Clip item)
    {
        if (item.Source is not ("语音" or "速记") || item.Origin != "" || item.Title.Length > 36 ||
            MemoryConversation.IsSensitive(item.Text) || MemoryConversation.IsSensitive(item.Title) ||
            Guard.IsMatch(FollowUp.NormalizeStopText(item.Title)) ||
            Regex.IsMatch(item.Title, @"https?://|@|\d{6,}|取件码|门禁|[【\[\p{Cf}]")) return "";
        return item.Title;
    }

    private Clip Resolve(Occurrence selected, DateTimeOffset now)
    {
        var row = library.ReadFresh().FirstOrDefault(c => c.Id == selected.Id);
        if (row == null || row.Updated != selected.Updated || row.Done || row.Due == null ||
            row.Due > selected.Due || SafeTitle(row) != selected.Title)
            throw new InvalidOperationException("这项待办已经变了，请重新查询。");
        if (row.Due == selected.Due) return row;
        // A projected future occurrence may have a preceding, still-open
        // occurrence. Do not consume both by advancing the series.
        if (selected.Due.LocalDateTime.Date > now.LocalDateTime.Date || row.Repeat == null ||
            ClipSchedule.OnOrAfter(row, new DateTimeOffset(now.LocalDateTime.Date)).Due != selected.Due)
            throw new InvalidOperationException("这条循环还有更早的待办，请先在随手记中核对。");
        return row with { Due = selected.Due };
    }

    private ClipTurn CommitCompletion(FinishRequest? request, long tick)
    {
        if (request == null || tick >= _deadline) return Notice("没有待确认的完成操作。");
        var now = DateTimeOffset.Now;
        var item = Resolve(request.Item, now);
        var saved = library.Save(ClipSchedule.Complete(item, now));
        var done = saved.Repeat == null ? "已完成 · " + request.Item.Title :
            "本次已完成 · 下次 " + LibraryUi.DueDate(saved.Due!.Value);
        return new(new(done, "随手记 · 点击查看", done, Changed: true,
            LibraryQuery: saved.Done ? "已完成待办" : NextQuery, ClipId: saved.Id));
    }
}
