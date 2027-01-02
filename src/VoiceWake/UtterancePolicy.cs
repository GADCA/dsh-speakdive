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

    // Timing hints only. ASR punctuation alone is weak evidence of completion.
    // No hint changes the transcript, dispatches a tool, or approves a command.
    private const RegexOptions Rules = RegexOptions.CultureInvariant | RegexOptions.Compiled;
    private static readonly char[] EndMarks = [' ', '\r', '\n', '\t', '，', ',', '。', '.', '、', '…', '：', ':', '；', ';', '！', '!', '？', '?'];
    private static readonly char[] ClauseBreaks = ['，', ',', '。', '；', ';', '、', '：', ':', '！', '!', '？', '?', '…', '\n'];
    private static readonly Regex FinishCue = new(
        @"(?:^|[\s，,。.!！?？；;…、])(?:好的?|好了|行了)?(?:就这些(?:了|吧)?|你先回答吧|我说完了|开始执行吧)$", Rules);
    private static readonly Regex EmbeddedFinish = new(
        @"(?:等|等到|当|让|听|如果|要是|假如|直到|以为|认为|表示|代表|说明|不是|问|说)我说完了$", Rules);
    private static readonly Regex HoldCue = new(
        @"(?:(?:等我|让我|容我|^我)(?:再|先)?(?:想一?想|想一下|想想看|捋一下|理一下|考虑一下|想一会儿?)|" +
        @"(?:稍微)?等我(?:一下|一会儿?|几秒钟?)|我还(?:在说|没(?:有)?说完)|先别(?:回答|打断我|接话))" +
        @"[啊呀呢吧哈]?$", Rules);
    private static readonly Regex Unfinished = new(
        @"(?:然后|还有|如果|假如|要是|就是|比如|但是|不过|因为|所以|因此|而且|并且|或者|以及|另外|接下来|的话|" +
        @"(?:然后|如果|假如|要是|就是|或者|比如|我是|我想|还有|我的意思是|主要是)说|" +
        @"(?:还有|另外|我有|有)(?:这么)?(?:一|另)?个(?:小|很奇怪的)?(?:要求|问题|事情|想法|建议|点)|" +
        @"(?:另外|还有)(?:一|另)?(?:个|点)(?:是|就是)?|呃|嗯|你看|我(?:就是|还|其实)?想(?:请你|让你|问下|问一下|说的是)?|" +
        @"(?:请你|帮我|麻烦你|我需要你|你能不能|你先|你可以)(?:先|把|将|给我)?|" +
        @"(?:帮我|替我|给我|麻烦你)先?(?:查一下|查一查|打开|找一下|整理一下)|" +
        @"(?:把|将)(?:这个|那个|这份|那份|这些|那些|.{0,10}(?:文档|文件|报告|表格|资料|图片|内容|邮件))|" +
        @"(?:分别|主要|具体|还有一点|我的问题|我的意思|我想问的|有个问题|事情|情况)是(?:说|这样(?:的)?)?|" +
        @"(?:以下|下面|还有|我有)(?:几|[一二两三四五六七八九十0-9]{1,3})个?(?:要求|问题|方面|步骤|建议|点|事情))[啊呀呢吧嘛]?$", Rules);
    private static readonly Regex ListLead = new(
        @"^(?:首先|其次|再次|最后|第[一二三四五六七八九十0-9]{1,3}(?:个|点|步|项|条)?(?:问题|要求|方面|建议)?(?:是|就是)?|[一二三四五六七八九十]是|这个|那个|我想问|我觉得|我准备|我打算)[啊呢]?$", Rules);
    private static readonly Regex OpenClause = new(
        @"^(?:如果|要是|假如|因为|由于|虽然|尽管|既然|除非|只要|一方面)", Rules);
    private static readonly Regex Consequent = new(
        @"(?:就|所以|因此|于是|那么|导致|但是|可是|还是|不过|也要|否则|另一方面)", Rules);
    private static readonly Regex QuestionEnd = new(
        @"(?:吗|呢|什么|怎么样|怎么做|怎么办|怎么回事|哪里|在哪儿|几号|几月|几点(?:钟|了)?|星期几|周几|多少|多久|多长时间|多少钱|好不好|行不行|可不可以|对不对|是不是|有没有|能不能|几度|谁)$", Rules);
    private static readonly Regex ShortCommand = new(
        @"^(?:(?:请你?|帮我|麻烦你|给我|你先|请帮我)?(?:打开|切到|启动|关闭|停止|取消|重播|查询|查一下|搜一下|播放|帮我|把|选).{1,14}|" +
        @"取消|等一下|暂停|停止|停|继续|结束聊天|确认执行|确认排队|确认提交|不用了|再见|你好|早上好|再说一遍|截图)$", Rules);

    private const string Index = @"(?:10|[1-9一二两三四五六七八九十])";
    private static readonly Regex ListIntro = new(
        @"(?:我(?:现在|接下来|还)?(?:有|(?:要|想)?(?:说|提|讲|问))|一共(?:有)?|以下|下面|主要有|分为)(?:这么|以下)?(?<total>" +
        Index + @")(?:个|件|条|项)?(?:要求|问题|方面|步骤|建议|点|事情|事|想法)", Rules);
    private static readonly Regex Item = new(
        @"第(?<n>" + Index + @")(?![0-9十百千年月日周次篇页张章行列])|(?:^|[\s，,。；;、：:？！])(?<n>" + Index +
        @")(?:是|[、）)]|[.．](?![0-9]))|(?<last>最后一(?:点|条|个|项))", Rules);

    private static int Ordinal(string value) => value switch
    {
        "两" => 2, "10" => 10, _ => char.IsAsciiDigit(value[0]) ? value[0] - '0' : "零一二三四五六七八九十".IndexOf(value[0])
    };

    // Count only an announced list, never a request such as “请给我三个建议”.
    private static bool MoreItems(string sentence)
    {
        var intro = ListIntro.Match(sentence);
        if (!intro.Success) return false;
        int total = Ordinal(intro.Groups["total"].Value);
        if (total < 2) return false;
        int start = intro.Index + intro.Length;
        for (var item = Item.Match(sentence, start); item.Success; item = item.NextMatch())
            if (item.Groups["last"].Success || Ordinal(item.Groups["n"].Value) >= total) return false;
        return true;
    }

    internal static bool ExplicitFinish(string text)
    {
        text = text.TrimEnd(EndMarks);
        var cue = FinishCue.Match(text);
        if (cue.Success) return cue.Index > 0 && HasWords.IsMatch(text.AsSpan(0, cue.Index));
        // ASR sometimes joins a declaration directly to “我说完了”.
        // Avoid “请等我说完了…” and keep action-like cues boundary-delimited.
        const string done = "我说完了";
        return text.Length >= done.Length + 6 && text.EndsWith(done, StringComparison.Ordinal) &&
            !EmbeddedFinish.IsMatch(text) && HasWords.IsMatch(text.AsSpan(0, text.Length - done.Length));
    }

    internal static int EndpointMs(VadSettings vad, bool continuous, bool duplex, string latestPartial, double speechMs = 0)
    {
        bool extended = continuous && !duplex;
        int normal = extended ? vad.FastEyeSilenceMs : vad.SilenceMs;
        int early = extended ? vad.FastEyeEarlySilenceMs : vad.EarlySilenceMs;
        int quick = early > 0 ? Math.Min(normal, early) : normal;
        string text = latestPartial.TrimEnd();
        string sentence = text.TrimEnd(EndMarks);
        // Exclude trailing silence from duration, so waiting cannot itself move the goalposts.
        bool longTurn = speechMs >= 8000 || sentence.Length >= 32;
        int pause = speechMs >= 20000 || sentence.Length >= 80 ? Math.Max(normal, 2700) :
            longTurn ? Math.Max(normal, 2200) : normal;
        if (sentence.Length == 0) return pause;
        if (ExplicitFinish(text)) return quick;

        string clause = sentence[(sentence.LastIndexOfAny(ClauseBreaks) + 1)..].TrimStart();
        if (HoldCue.IsMatch(clause)) return Math.Max(normal, 10000);
        if (MoreItems(sentence)) return Math.Max(normal, 4500);
        char end = text[^1];
        bool question = QuestionEnd.IsMatch(clause);
        if (end is '、' or '：' or ':' or '…' || text.EndsWith("...", StringComparison.Ordinal) ||
            (sentence != "然后呢" && Unfinished.IsMatch(clause)) || ListLead.IsMatch(clause) ||
            (OpenClause.IsMatch(clause) && !Consequent.IsMatch(clause) && !question))
            return Math.Max(normal, 3600);
        if (end is '，' or ',' or '；' or ';' || longTurn) return pause;
        if (question || end is '？' or '?' || ShortCommand.IsMatch(sentence)) return quick;
        return pause;
    }

    public static float InputLevel(double rms)
    {
        // -54 .. -12 dBFS: make soft speech visible without animating digital silence.
        if (!double.IsFinite(rms) || rms <= 0) return 0;
        return (float)Math.Clamp((20 * Math.Log10(rms) + 54) / 42, 0, 1);
    }
}
