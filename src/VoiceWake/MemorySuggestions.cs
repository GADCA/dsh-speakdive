using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceWake;

// The suffix is intentionally visible in Markdown. A date is inclusive in
// local time. Expired lines remain editable and are never automatically erased.
internal static class MemoryLifetime
{
    private static readonly Regex Stamp = new(@" 〔到期 ([0-9]{4}-[0-9]{2}-[0-9]{2})〕$");
    internal static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    internal static DateOnly? Until(string body) =>
        DateOnly.TryParseExact(Stamp.Match(body).Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date : null;
    internal static string Content(string body) => Until(body) != null ? Stamp.Replace(body, "") : body;
    internal static bool Expired(string body) => Until(body) is { } end && end < Today;
    internal static string StampBody(string body, DateOnly? date) => date == null ? body :
        body + " 〔到期 " + date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "〕";

    internal static string FromSpeech(string body)
    {
        var match = Regex.Match(body, @"^(.+?)[，,。 ]*(?:只)?(?:有效期?到|记到|保留到)\s*(今天|明天|后天|本周日|下周日|本月底|下月底)$");
        if (!match.Success) return body;
        var today = Today;
        int toSunday = (7 - (int)today.DayOfWeek) % 7;
        var end = match.Groups[2].Value switch
        {
            "明天" => today.AddDays(1), "后天" => today.AddDays(2),
            "本周日" => today.AddDays(toSunday), "下周日" => today.AddDays(toSunday + 7),
            "本月底" => today.AddDays(1 - today.Day).AddMonths(1).AddDays(-1),
            "下月底" => today.AddDays(1 - today.Day).AddMonths(2).AddDays(-1),
            _ => today
        };
        return StampBody(match.Groups[1].Value.Trim(), end);
    }
}

internal sealed partial class MemoryConversation
{
    // Only whole first-person statements. Never mine transcripts, answers,
    // files, questions, mixed commands, quoted speech or third-party details.
    private static readonly Regex Statement = new(
        @"^(?:以后(?:请)?(?:叫我|称呼我)|我的(?:昵称|专业|职业|母校|家乡)是|我(?:平时|一直|通常|一般|现在|以后|最)?(?:更?喜欢|更?爱|不再喜欢|不喜欢|偏爱|习惯|常用|不用|不吃|不喝|不爱))" +
        @"[\p{L}\p{N} +.#_-]{1,32}$");
    private static readonly Regex Ignore = new(
        @"[?？!！]|怎么|为什么|哪|什么|多少|好不好|请问|是不是|可不可以|可以吗|吗|呢|建议|推荐|帮我|给我|帮忙|能否|你|别人|大家|有人|同学|朋友|他|她|如果|假如|比如|例如|假设|要是|据说|今天|昨天|明天|刚才|这次|这几天|暂时|最近|现在想|不确定|可能|也许|好像|或者|但是|不要记|不想记|别记|取消|打开|关闭|执行|删除|确认|发送|下载|设置|提醒|改成|改为|密码|电话|身份证|地址|住址|病史|诊断|过敏|银行卡|宗教|政治|医院|药物|抑郁|失眠|自杀|[0-9]{6,}");
    // Cool down a repeated suggestion only for this revision. Keep no extra copy of what was said.
    private (int Key, string Revision, long Until)? _offered;
    private static readonly Regex NotPreference = new(
        @"^我(?:现在|以后)?(?:不用|不吃|不喝)(?:了|啦|啊|吧|这个|那个|再.+|继续.+|麻烦.+|管.+|做.+|说.+|去.+|等.+)$|起床|叫醒|闹钟|一会儿|分钟|小时|早上|晚上|[0-9一二三四五六七八九十两]点|只记到|保留到|有效期?到|记下来|能不能|还是|希望|记得|算了|不需要|一下|行不行|对不对|[嘛吧呀啊]$");

    private static string NormalizeFact(string text) => Regex.Replace(MemoryLifetime.Content(text).TrimEnd('。', '.', '！', '!'),
        @"^我(?:现在|平时|通常|一般|一直|以后)(?=更?喜欢|常用|不用|不喜欢|不再喜欢|习惯|不喝|不吃|不爱|爱)", "我")
        .Replace("我不再喜欢", "我不喜欢").Replace("我更喜欢", "我喜欢").Replace("以后请叫我", "以后叫我").TrimEnd('了');

    private static string? ComparisonKey(string text)
    {
        var normalized = NormalizeFact(text);
        var single = Regex.Match(normalized, @"^我的(专业|职业|母校|家乡)是");
        if (single.Success) return single.Groups[1].Value;
        var app = Regex.Match(normalized, @"^我(?:常用|不用)(.+)$");
        if (app.Success) return "使用/" + app.Groups[1].Value;
        var taste = Regex.Match(normalized, @"^我(?:最)?(?:不?(?:喜欢|爱)|偏爱|不(?=[吃喝]))(.+)$");
        return taste.Success ? "喜好/" + taste.Groups[1].Value : Field(normalized);
    }

    private static bool Opposite(string a, string b)
    {
        string x = NormalizeFact(a), y = NormalizeFact(b);
        string? key = ComparisonKey(x);
        return key != null && StringComparer.OrdinalIgnoreCase.Equals(key, ComparisonKey(y)) &&
            (!(key.StartsWith("喜好/") || key.StartsWith("使用/")) || x.StartsWith("我不") != y.StartsWith("我不"));
    }

    private static MemoryEntry[] Related(MemorySnapshot snapshot, string body)
    {
        string? field = Field(NormalizeFact(body));
        return snapshot.Entries.Where(e => !MemoryLifetime.Expired(e.Body) && (
            field != null && field == Field(NormalizeFact(e.Body)) ||
            Opposite(body, e.Body) || Same(MemoryLifetime.Content(e.Body), MemoryLifetime.Content(body)))).ToArray();
    }

    internal MemoryAnswer? Suggest(string raw, long now)
    {
        string fact = raw.Trim().TrimEnd('。', '.').Trim();
        if (fact.Length is < 4 or > 48 || !Statement.IsMatch(fact)) return null;
        if (IsSensitive(fact)) return Unsafe();
        if (Ignore.IsMatch(fact) || NotPreference.IsMatch(fact) || !char.IsLetterOrDigit(fact[^1]) ||
            Regex.IsMatch(fact, @"^以后(?:请)?(?:叫我|称呼我).{9,}$")) return null;
        try
        {
            var snapshot = open().Read();
            int key = StringComparer.OrdinalIgnoreCase.GetHashCode(fact);
            if (_offered is { } offered && offered.Key == key && offered.Revision == snapshot.Revision && now < offered.Until)
                return Notice("好的。", "未更改个人记忆");
            var active = snapshot.Entries.Where(e => !MemoryLifetime.Expired(e.Body)).ToArray();
            if (active.Any(e => Same(NormalizeFact(e.Body), NormalizeFact(fact))))
                return Notice("这条偏好已经记住了。", "来自个人记忆");
            var matches = Related(snapshot, fact);
            if (matches.Length > 1) return Choose();
            var prior = matches.SingleOrDefault();
            var draft = Propose(snapshot, prior, fact, now);
            if (!Pending) return draft;
            _offered = (key, snapshot.Revision, now + 10 * 60000);
            return draft with
            {
                Title = prior == null ? fact : $"{MemoryLifetime.Content(prior.Body)} → {fact}",
                Detail = prior == null ? fact + "\n\n" + draft.Caption : draft.Detail
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { Clear(); return Notice("暂时无法核对个人记忆。"); }
    }
}
