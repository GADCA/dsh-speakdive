using System.Text;
using System.Text.RegularExpressions;

namespace VoiceWake;

// Day is a DayOfWeek for weekly schedules, or 1..31 / -1 (last) for monthly ones.
// Keep the original monthly day even after a shorter month clamps the occurrence.
internal sealed record ClipRepeat(string Kind, int Day = 0);

internal static class ClipSchedule
{
    private const string Days = "日一二三四五六";

    internal static string Label(ClipRepeat? rule) => rule switch
    {
        { Kind: "daily", Day: 0 } => "每天",
        { Kind: "weekdays", Day: 0 } => "工作日",
        { Kind: "weekly", Day: >= 0 and <= 6 } => "每周" + Days[rule.Day],
        { Kind: "monthly", Day: -1 } => "每月底",
        { Kind: "monthly", Day: >= 1 and <= 31 } => $"每月{rule.Day}日",
        _ => ""
    };

    internal static ClipRepeat ForDate(string kind, DateTimeOffset due) => kind switch
    {
        "daily" or "weekdays" => new(kind),
        "weekly" => new(kind, (int)due.DayOfWeek),
        "monthly" => new(kind, due.Day),
        _ => throw new InvalidOperationException("不支持该重复方式。")
    };

    private static bool Matches(ClipRepeat rule, DateTime day) => rule.Kind switch
    {
        "daily" => true,
        "weekdays" => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        "weekly" => (int)day.DayOfWeek == rule.Day,
        "monthly" => day.Day == Math.Min(rule.Day == -1 ? 31 : rule.Day, DateTime.DaysInMonth(day.Year, day.Month)),
        _ => false
    };

    internal static bool Fits(ClipRepeat rule, DateTimeOffset due) =>
        Label(rule) != "" && Matches(rule, due.DateTime);

    // Keep the time on the reminder clock, even if the app is later opened
    // in a different time zone. A one-off reminder still represents an instant.
    private static DateTimeOffset First(ClipRepeat rule, DateTimeOffset due)
    {
        var wall = due.DateTime;
        var offset = TimeZoneInfo.Local.GetUtcOffset(wall);
        if (offset == due.Offset && !TimeZoneInfo.Local.IsInvalidTime(wall)) return due;
        if (wall.Ticks - offset.Ticks < 0 || wall.Ticks - offset.Ticks > DateTime.MaxValue.Ticks) return due;
        return Find(rule, due.TimeOfDay, new DateTimeOffset(wall, offset), 1) ?? due;
    }

    // Search from the requested day, not from the first occurrence. The work stays
    // bounded even if a computer was offline for years. Invalid DST wall times skip
    // that occurrence, and fall-back days have just one alert at the standard offset.
    private static DateTimeOffset? Find(ClipRepeat rule, TimeSpan clock, DateTimeOffset limit, int direction)
    {
        var wall = limit.ToLocalTime().Date.Add(clock);
        for (int i = 0; i < 64; i++)
        {
            if (Matches(rule, wall) && !TimeZoneInfo.Local.IsInvalidTime(wall))
            {
                var offset = TimeZoneInfo.Local.GetUtcOffset(wall);
                long utc = wall.Ticks - offset.Ticks;
                if (utc >= 0 && utc <= DateTime.MaxValue.Ticks &&
                    (direction == 1 ? utc >= limit.UtcTicks : utc <= limit.UtcTicks))
                    return new DateTimeOffset(wall, offset);
            }
            if (direction == 1 ? wall.Date == DateTime.MaxValue.Date : wall.Date == DateTime.MinValue.Date) break;
            wall = wall.AddDays(direction);
        }
        return null;
    }

    internal static Clip Current(Clip clip, DateTimeOffset now)
    {
        if (clip.Done || clip.Repeat == null || clip.Due is not { } due) return clip;
        var first = First(clip.Repeat, due);
        if (first < now && Find(clip.Repeat, first.TimeOfDay, now, -1) is { } last && last > first)
            return clip with { Due = last };
        return first.EqualsExact(due) ? clip : clip with { Due = first };
    }

    internal static Clip OnOrAfter(Clip clip, DateTimeOffset from)
    {
        if (clip.Done || clip.Repeat == null || clip.Due is not { } due) return clip;
        var first = First(clip.Repeat, due);
        if (first < from && Find(clip.Repeat, first.TimeOfDay, from, 1) is { } next)
            return clip with { Due = next };
        return first.EqualsExact(due) ? clip : clip with { Due = first };
    }

    private static DateTimeOffset? After(ClipRepeat rule, TimeSpan clock, DateTimeOffset time) =>
        time.UtcTicks == DateTimeOffset.MaxValue.UtcTicks ? null : Find(rule, clock, time.ToUniversalTime().AddTicks(1), 1);

    internal static DateTimeOffset? Next(ClipRepeat rule, DateTimeOffset due) =>
        Fits(rule, due) ? After(rule, due.TimeOfDay, due) : null;

    internal static Clip Complete(Clip clip, DateTimeOffset now)
    {
        if (clip.Repeat == null) return clip with { Done = true };
        if (clip.Due is not { } due || !Fits(clip.Repeat, due))
            throw new InvalidOperationException("请先检查提醒时间与重复规则。");
        // Completing early consumes the displayed occurrence. Completing late skips
        // every missed occurrence, preserving time of day and original recurrence.
        if (After(clip.Repeat, due.TimeOfDay, due > now ? due : now) is not { } next)
            throw new InvalidOperationException("无法计算下一次提醒时间，请调整重复设置。");
        return clip with { Done = false, Due = next };
    }

    private static readonly Regex RepeatCue = new(
        @"^(?:请|帮我|请帮我)?(?:提醒我|记得|待办)?[，,：:\s]*每|每(?:个|一|隔)?(?:天|日|周|月|年|季度|星期|礼拜|工作日|早|晚|晨|小时|分钟|隔|[0-9零一二两三四五六七八九十]+(?:天|日|周|月|年|小时|分钟))|工作日|循环|重复|隔天|隔周|(?:周|星期)一[到至](?:周|星期)?五");

    internal static bool HasRepeatCue(string text) => RepeatCue.IsMatch(text);

    private static readonly Regex Pattern = new(
        @"^(?:请|帮我|请帮我)?(?:提醒我|记得|待办)?[，,：:\s]*" +
        @"(?:(?<daily>每天|每日|每一天)|每(?<part>早上?|晚上?|晨)|(?<work>(?:每个?)?(?:工作日|(?:周|星期)一[到至](?:周|星期)?五))|" +
        @"每个?(?:周|星期|礼拜)(?<weekday>[一二三四五六七天日1-7])|" +
        @"每个?月(?:(?<last>底|末|最后一天)|(?<number>[0-9]{1,2}|[一二两三四五六七八九十]{1,3})[日号]))" +
        @"(?:的|都)?[，,\s]*(?:提醒我|记得)?[，,\s]*");

    // An end condition or exclusion must never silently become an unlimited series.
    private static readonly Regex ExtraCondition = new(
        @"^(?:[0-9零一二两三四五六七八九十:分刻秒]|后|左右|之前|之后|以前|以后|到|至|或|和|及|、)" +
        @"|截止到|截至|直到|为期|除外|例外|跳过|不包括|不含周末|只限|只提醒|仅提醒|提醒[0-9零一二两三四五六七八九十]+次" +
        @"|(?:持续|连续|连着|总共|一共)[0-9零一二两三四五六七八九十百几半]|(?:月底|月末|年末|年底|日|号|周末)(?:结束|为止)" +
        @"|(?:周末|周六|周日|节假日|假期)(?:不|别)");

    internal static bool TryParse(string text, DateTimeOffset now, out DateTimeOffset due, out ClipRepeat? rule)
    {
        due = default;
        rule = null;
        string input;
        try { input = Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"\s+", ""); }
        catch (ArgumentException) { return false; }
        var match = Pattern.Match(input);
        if (!match.Success || match.Length == input.Length) return false;
        string tail = input[match.Length..];
        if (match.Groups["part"].Success)
            tail = (match.Groups["part"].Value.StartsWith("晚") ? "晚上" : "早上") + tail;
        var clock = ClipLibrary.Clock.Match(tail);
        if (!clock.Success || clock.Index != 0 || clock.Groups["day"].Success || ClipLibrary.ReadClock(clock) is not { } at)
            return false;
        var rest = tail[clock.Length..];
        if (HasRepeatCue(rest) || ClipLibrary.Clock.IsMatch(rest) || ExtraCondition.IsMatch(rest)) return false;
        ClipRepeat parsed;
        if (match.Groups["work"].Success) parsed = new("weekdays");
        else if (match.Groups["weekday"].Success)
        {
            char day = match.Groups["weekday"].Value[0];
            parsed = new("weekly", day is '天' or '七' ? 0 : char.IsAsciiDigit(day) ? (day - '0') % 7 : Days.IndexOf(day));
        }
        else if (match.Groups["number"].Success)
        {
            int day = ClipLibrary.Number(match.Groups["number"].Value);
            if (day is < 1 or > 31) return false;
            parsed = new("monthly", day);
        }
        else if (match.Groups["last"].Success) parsed = new("monthly", -1);
        else parsed = new("daily");
        if (clock.Groups["period"].Value == "晚上" && at.Hour == 12)
        {
            if (parsed.Kind != "daily") return false; // Which side of a weekly/monthly date?
            at = new TimeOnly(0, at.Minute);
        }
        if (After(parsed, at.ToTimeSpan(), now) is not { } first)
            return false;
        due = first;
        rule = parsed;
        return true;
    }
}
