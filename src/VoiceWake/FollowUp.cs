using System.Text;
using System.Text.RegularExpressions;

namespace VoiceWake;

/// <summary>
/// 自动续听（follow-up）的文本策略：
///  - 正常对话默认续听；模型判断用户明确结束对话时用隐藏的 [[END_CONVERSATION]] 中止符，
///    bridge 解析后写 reply.endConversation，TrayContext 据此跳过自动续听；
///  - 续听标记永远不进入 reply 展示文本 / TTS（插件端先剥离，这里再兜底剥离 FOLLOW_UP）；
///  - 连续对话保留「不用了 / 算了 / 停止」这类停止词的本地快速结束。
/// </summary>
internal static class FollowUp
{
    public const string Marker = "[[FOLLOW_UP]]";

    // 与 dsh-voice-bridge/index.js 的 FOLLOW_UP_RE 保持一致（多写几种等价标记，容错模型的小偏差）。
    private static readonly Regex MarkerRe = new(
        @"\[\[\s*(?:FOLLOW[\s_\-]?UP|FOLLOWUP|ASK[\s_\-]?USER|CONTINUE[\s_\-]?LISTEN|继续(?:聆听|对话|追问))\s*\]\]|【【\s*(?:继续(?:聆听|对话|追问)|FOLLOW[\s_\-]?UP)\s*】】",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>剥离所有续听标记；Flagged 表示至少出现过一个。</summary>
    public static (string Text, bool Flagged) StripMarker(string? raw)
    {
        var text = (raw ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var flagged = false;
        text = MarkerRe.Replace(text, _ => { flagged = true; return ""; });
        text = Regex.Replace(text, @"[ \t]+\n", "\n");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        text = Regex.Replace(text, @"[ \t]{2,}", " ");
        return (text.Trim(), flagged);
    }

    // ---- 停止词识别 ---------------------------------------------------------
    // 做法：先归一化（去空白/标点/大小写），再用“停止词 token + 语气填充词 token”铺满整句。
    // 这样「不用了」「好了不用了谢谢」「算了」能命中，而「不用打开微信，打开浏览器」这种
    // 后面还带了真正指令的句子不会被误判成停止。至少要有 1 个停止词 token 才算停止。

    private static readonly Regex StopToken = new(
        "(?:"
        + "不用(?:再)?(?:继续)?(?:对话|续听|监听|听|说|讲|聊|弄|做|管|麻烦|忙|试|用|打开|开)?(?:你)?(?:了|啦|呀|啊|吧|哈|哦|呗)?"
        + "|不需要(?:再)?(?:继续)?(?:对话|续听|监听|听|说|讲|聊|弄|做|管|麻烦|忙|试|用|打开|开)?(?:了|啦|呀|啊|吧|哈|哦|呗)?"
        + "|不要了|不要(?:再)?(?:继续)?(?:对话|续听|监听|听|说|讲|聊|弄|做|管|麻烦|忙|试|用|打开|开)?(?:了|啦|呀|啊|吧|哈|哦|呗)?"
        + "|算了|算啦|没事了?|没什么事(?:了|啦)?|没啥事(?:了|啦)?"
        + "|取消(?:掉|监听|续听|对话)?(?:了|啦|吧)?|停止(?:监听|续听|对话)?(?:了|啦|吧)?|停下(?:来|一下)?|暂停(?:监听|续听|对话|一下)?(?:了|啦|吧)?|停(?:一下|下|了|吧)?|结束(?:监听|续听|对话)?(?:了|啦|吧)?|退出(?:监听|续听|对话)?(?:了|啦|吧)?|打住|免了|够了|拜拜|再见"
        + "|不聊了?|不说了?|不听了?|不想聊了?|不想说了?|不想听了?|不继续(?:对话|续听|监听)?(?:了|啦|呀|吧)?|别继续(?:对话|续听|监听)?(?:了|啦|呀|吧)?|别弄了?|别整了?|别忙了?|别做了?|别试了?"
        + "|不想继续(?:对话|续听|监听)?(?:了|啦|呀|吧)?|不要再(?:继续)?(?:对话|续听|监听|听|说|讲|聊|弄|做|管|麻烦|忙|试|用|打开|开)?(?:了|啦|呀|啊|吧|哈|哦|呗)?"
        + "|先这样(?:吧|子)?|就这样(?:吧)?|就到这里(?:吧)?|先到这(?:里)?(?:吧)?|到这里(?:吧)?|先这么着"
        + "|nothanks|stop|cancel|enough|quit|exit|bye|goodbye|nope"
        + ")",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex FillerToken = new(
        "嗯+|哦+|啊+|呃+|唉+|哎+|那|那么|还是|暂时|先|好吧|好的|行吧|行|好|可以|真的|实在|确实|就|谢谢(?:你|啦)?|多谢|谢啦|我|你|把|监听|续听|对话|了|吧|呀|啊|哈|啦|哦|呗|一下",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NormalizeRe = new(
        @"[\s\u3000，,。.!！?？、~～…：:;；\-—_()（）\[\]【】“”‘’'""]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string NormalizeStopText(string? text)
        => NormalizeRe.Replace((text ?? "").Trim().ToLowerInvariant(), "");

    /// <summary>用户这一句是不是「不用了 / 算了 / 取消」这类结束续听的短句。</summary>
    public static bool LooksLikeStopWord(string? text, IEnumerable<string>? extra = null)
    {
        var s = NormalizeStopText(text);
        if (s.Length == 0) return false;

        if (extra != null)
        {
            foreach (var w in extra)
            {
                var n = NormalizeStopText(w);
                if (n.Length > 0 && s == n) return true;
            }
        }

        var covered = new bool[s.Length];
        var stopHits = 0;
        foreach (Match m in StopToken.Matches(s))
        {
            if (m.Length <= 0) continue;
            stopHits++;
            for (int i = m.Index; i < m.Index + m.Length; i++) covered[i] = true;
        }
        if (stopHits == 0) return false;

        foreach (Match m in FillerToken.Matches(s))
        {
            for (int i = m.Index; i < m.Index + m.Length; i++) covered[i] = true;
        }
        foreach (var c in covered) if (!c) return false;
        return true;
    }
}

/// <summary>不依赖麦克风/模型的纯逻辑自检；`VoiceWake.exe --selftest-followup` 跑完写 data/followup-selftest.txt。</summary>
internal static class FollowUpSelfTest
{
    public static int Run()
    {
        var failures = new List<string>();
        int pass = 0;

        VoiceEngine.CheckInputLogic((description, ok) =>
        {
            if (ok) pass++;
            else failures.Add("voice input: " + description);
        });

        void Marker(string raw, string expectedText, bool expectedFlag)
        {
            var got = FollowUp.StripMarker(raw);
            if (got.Text == expectedText && got.Flagged == expectedFlag) pass++;
            else failures.Add($"marker: {Show(raw)} => text={Show(got.Text)} flag={got.Flagged}; expected text={Show(expectedText)} flag={expectedFlag}");
        }

        void Stop(string raw, bool expected, string label = "")
        {
            var got = FollowUp.LooksLikeStopWord(raw);
            if (got == expected) pass++;
            else failures.Add($"stop[{label}]: {Show(raw)} => {got}; expected {expected}");
        }

        // --- 标记剥离（同时保证不会泄漏到展示/TTS 文本）---
        Marker("你想喝点什么？\n[[FOLLOW_UP]]", "你想喝点什么？", true);
        Marker("先告诉我你想打开哪个浏览器。 [[FOLLOW_UP]]  ", "先告诉我你想打开哪个浏览器。", true);
        Marker("要我现在打开吗？\n\n[[follow_up]]\n", "要我现在打开吗？", true);
        Marker("[[FOLLOW_UP]]\n你选哪一个？", "你选哪一个？", true);
        Marker("A 还是 B？【【继续聆听】】", "A 还是 B？", true);
        Marker("[[FOLLOWUP]]\n还要别的吗？", "还要别的吗？", true);
        Marker("已经打开了，你看一下。", "已经打开了，你看一下。", false);
        Marker("数组 [[1,2]] 是合法 JSON。", "数组 [[1,2]] 是合法 JSON。", false);
        Marker("[[FOLLOW_UP]]", "", true);
        Marker("带 [[FOLLOW_UP]] 的文本", "带 的文本", true);

        // --- 停止词：应该结束 ---
        foreach (var s in new[]
                 {
                     "不用了", "不用了。", "不用", "算了", "算了吧", "好的，不用了", "那算了",
                     "不用麻烦了", "不用麻烦你了，谢谢", "不用继续了", "不用再继续了", "不用再听了",
                     "不用了，谢谢", "不用了谢谢", "不需要了", "不要了", "没事了", "没什么事了",
                     "取消了", "停止", "停下", "先停一下", "结束吧", "不继续了", "别继续了",
                     "不想继续了", "先这样吧", "就这样", "就到这里", "先到这吧", "拜拜", "打住了", "够了",
                     "不用继续对话了，暂停吧。", "停止监听", "取消续听", "不要再说了", "先暂停", "可以停止了",
                     "别继续对话了", "先暂停一下", "把监听停了吧。",
                     "好的，停止吧", "好的停止吧。", "好，停吧", "可以停了",
                 })
            Stop(s, true, "yes");

        // --- 停止词：不能误伤正常指令 / 肯定回答 ---
        foreach (var s in new[]
                 {
                     "好", "好的", "可以", "对", "嗯", "行", "继续", "继续打开浏览器", "打开微信",
                     "北京", "不用打开微信了，打开浏览器", "帮我把音量调小一点",
                     "算了，你还是帮我打开浏览器", "我想喝咖啡", "不要打开微信", "先打开微信",
                     "可以了", "好了", "行了", "停一下然后继续打开浏览器", "继续对话", "暂停一下然后继续",
                 })
            Stop(s, false, "no");

        // --- 配置里的额外停止词（只做完全匹配）---
        if (!FollowUp.LooksLikeStopWord("到此为止", new[] { "到此为止" })) failures.Add("extra stop word not matched");
        else pass++;

        // --- 额外不变量：任何输入，StripMarker 的结果都不含 FOLLOW_UP ---
        foreach (var raw in new[] { "你想喝点什么？\n[[FOLLOW_UP]]", "A [[FOLLOW_UP]] B", "[[follow_up]]" })
        {
            if (FollowUp.StripMarker(raw).Text.Contains("FOLLOW", StringComparison.OrdinalIgnoreCase))
                failures.Add("marker leaked: " + Show(raw));
            else pass++;
        }

        var sb = new StringBuilder();
        sb.AppendLine(failures.Count == 0 ? "PASS" : "FAIL");
        sb.AppendLine($"cases: {pass} passed, {failures.Count} failed");
        foreach (var f in failures) sb.AppendLine("FAIL: " + f);
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(Path.Combine(AppPaths.DataDir, "followup-selftest.txt"), sb.ToString(), new UTF8Encoding(false));
        }
        catch { /* logged below */ }
        Log.Info($"follow-up selftest: {pass} passed, {failures.Count} failed");
        foreach (var f in failures) Log.Error("follow-up selftest FAIL: " + f);
        return failures.Count == 0 ? 0 : 1;
    }

    private static string Show(string? s) => "\"" + (s ?? "<null>").Replace("\n", "\\n") + "\"";
}
