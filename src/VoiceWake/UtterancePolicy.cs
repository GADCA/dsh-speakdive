using System.Text.RegularExpressions;

namespace VoiceWake;

/// <summary>Pure input rules shared by the live engine and --selftest-followup.</summary>
internal static class UtterancePolicy
{
    // Only a KWS-triggered capture includes the pre-wake audio. Never search for a
    // nickname inside a command: e.g. “不要打开小米商城” must retain the negation.
    private const string Separators = @"[\s，,。.、!！?？…]";
    private static readonly Regex WakePrefix = new(
        "^" + Separators + "*(?:[嗯呃啊哎]" + Separators + "*)*" +
        @"(?<greeting>[你您]?\s*好" + Separators + "*)?" +
        @"(?:(?<name>小yi|小易|小意|小义|小忆|小奕|\u5c0f\u827a)|小毕|小碧|小币|小秘|小米|小蜜|小咪|小幂|小一|小依|小伊|小姨|小医)" +
        "(?:同学)?(?<separator>" + Separators + "+)?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OnlyGreeting = new(
        @"^[你您]好[\s，,。.、!！?？…]*$", RegexOptions.Compiled);
    private static readonly Regex HasWords = new(@"[\p{L}\p{N}]", RegexOptions.Compiled);

    public static string Command(string? text, bool includesWake, string wakeWord = "你好小yi")
    {
        var command = text?.Trim() ?? "";
        if (includesWake)
        {
            if (string.Equals(wakeWord, "你好小yi", StringComparison.OrdinalIgnoreCase))
            {
                var match = WakePrefix.Match(command);
                // Only unambiguous names following a greeting can run directly into
                // the request (“你好小易截图”). Keep “小姨的电话” and “小米手机” intact.
                if (match.Success)
                {
                    bool greeted = match.Groups["greeting"].Success;
                    bool name = match.Groups["name"].Success;
                    bool boundary = match.Length == command.Length || match.Groups["separator"].Success;
                    if (greeted && name || (greeted || name) && boundary)
                        command = command[match.Length..];
                }
                else if (OnlyGreeting.IsMatch(command)) return "";
            }
            else if (!string.IsNullOrWhiteSpace(wakeWord)
                     && command.StartsWith(wakeWord, StringComparison.OrdinalIgnoreCase))
            {
                command = command[wakeWord.Length..].TrimStart(' ', '，', ',', '。', '.', '、', '!', '！', '?', '？');
            }
        }
        return HasWords.IsMatch(command) ? command : "";
    }

    /// <summary>A continuous follow-up has no start deadline. The utterance limit only
    /// applies once speech begins, even if the initial wait is longer than that limit.</summary>
    public static bool WaitExpired(double waitMs, bool followUp, bool continuous, int followUpWaitMs, VadSettings vad)
    {
        if (followUp && continuous) return false;
        int timeout = followUp ? followUpWaitMs : continuous ? vad.FastEyeNoSpeechTimeoutMs : vad.NoSpeechTimeoutMs;
        return waitMs >= timeout;
    }

    // Local hints on the newest complete ASR snapshot. A recognizer may add a period
    // after a hesitation, or omit a question mark from a perfectly clear question.
    private const RegexOptions Rules = RegexOptions.CultureInvariant | RegexOptions.Compiled;
    private static readonly Regex Unfinished = new(
        @"(?:然后|还有|如果|假如|要是|就是|比如说?|但是|不过|因为|所以|因此|而且|并且|或者|以及|另外|接下来|的话|" +
        @"(?:让我|等我|我再?|容我)(?:想一?想|想一下|想想看|捋一下)|呃+|嗯+|" +
        @"我想(?:请你|让你|问下|问一下|说的是)?|(?:请你|帮我|麻烦你|我需要你|你能不能|你先|你可以)(?:先|把|将|给我)?|" +
        @"(?:把|将)(?:这个|那个|这份|那份|这些|那些|.{0,10}(?:文档|文件|报告|表格|资料|图片|内容|邮件))|" +
        @"(?:分别|主要|具体|还有一点|我的问题|我的意思)是(?:说)?|(?:以下|下面|还有|我有)(?:几|[一二两三四五六七八九十0-9]{1,3})个?(?:要求|问题|方面|步骤|建议|点|事情))$", Rules);
    private static readonly Regex ListLead = new(
        @"^(?:首先|其次|再次|最后|第[一二三四五六七八九十0-9]{1,3}(?:个|点|步|项|条)?(?:问题|要求|方面|建议)?(?:是|就是)?|[一二三四五六七八九十]是|这个|那个|我想问|我觉得|我准备|我打算)$", Rules);
    private static readonly Regex OpenClause = new(
        @"^(?:如果|要是|假如|因为|由于|虽然|尽管|既然|除非|只要|一方面)", Rules);
    private static readonly Regex Consequent = new(
        @"(?:就|所以|因此|于是|那么|导致|但是|可是|还是|不过|也要|否则|另一方面)", Rules);
    private static readonly Regex QuestionEnd = new(
        @"(?:吗|呢|什么|怎么样|怎么做|怎么办|怎么回事|哪里|在哪儿|几号|几月|几点(?:钟|了)?|星期几|周几|多少|多久|多长时间|多少钱|好不好|行不行|可不可以|对不对|是不是|有没有|能不能)$", Rules);

    private static int DuplexEndpoint(string text, int normal, int early)
    {
        int quick = early > 0 ? Math.Min(normal, early) : normal;
        text = text.TrimEnd();
        if (text.Length == 0) return normal;
        char end = text[^1];
        if (end is '？' or '?') return quick;

        string sentence = text.TrimEnd(' ', '，', ',', '。', '.', '、', '…', '：', ':', '；', ';', '！', '!');
        if (sentence.Length == 0) return normal;
        int split = sentence.LastIndexOfAny(['，', ',', '。', '；', ';', '、', '：', ':']);
        string clause = sentence[(split + 1)..].TrimStart();
        int wait = Math.Max(normal, 3000);
        if (end is '、' or '：' or ':' or '…' || text.EndsWith("...", StringComparison.Ordinal) ||
            Unfinished.IsMatch(clause) || ListLead.IsMatch(clause)) return wait;
        if (end is '，' or ',' or '；' or ';') return OpenClause.IsMatch(clause) ? wait : normal;
        if (QuestionEnd.IsMatch(clause)) return quick;
        // Examine only the final clause. A condition in “如果下雨，我们打车”
        // should not extend the pause after the user's actual request.
        if (OpenClause.IsMatch(clause) && !Consequent.IsMatch(clause)) return wait;
        return end is '。' or '！' or '!' ? quick : normal;
    }

    internal static int EndpointMs(VadSettings vad, bool continuous, bool duplex, string latestPartial)
    {
        bool extended = continuous && !duplex;
        int normal = extended ? vad.FastEyeSilenceMs : vad.SilenceMs;
        int early = extended ? vad.FastEyeEarlySilenceMs : vad.EarlySilenceMs;
        if (latestPartial.Length == 0) return normal;
        if (duplex) return DuplexEndpoint(latestPartial, normal, early);
        return early > 0 && latestPartial[^1] is '。' or '！' or '？' or '!' or '?' or '…'
            ? Math.Min(normal, early) : normal;
    }

    public static float InputLevel(double rms)
    {
        // -54 .. -12 dBFS: make soft speech visible without animating digital silence.
        if (!double.IsFinite(rms) || rms <= 0) return 0;
        return (float)Math.Clamp((20 * Math.Log10(rms) + 54) / 42, 0, 1);
    }
}
