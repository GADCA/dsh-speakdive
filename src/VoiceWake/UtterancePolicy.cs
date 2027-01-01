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

    // A conservative suffix heuristic on the newest ASR snapshot, not a semantic endpoint
    // model. Never extend a question or infer a pause from a connector mid-sentence.
    private static readonly Regex Unfinished = new(
        @"(?:然后|还有|如果|那个|就是|比如|但是|因为|让我想想|等我想想|我想一想|呃+|嗯+|(?:^|[，,。；;、\s])第[一二三四五六七八九十])[\s，,。.、…：:；;]*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static int EndpointMs(VadSettings vad, bool continuous, bool duplex, string latestPartial)
    {
        bool extended = continuous && !duplex;
        int normal = extended ? vad.FastEyeSilenceMs : vad.SilenceMs;
        int early = extended ? vad.FastEyeEarlySilenceMs : vad.EarlySilenceMs;
        if (latestPartial.Length == 0) return normal;
        if (duplex && Unfinished.IsMatch(latestPartial)) return Math.Max(normal, 3000);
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
