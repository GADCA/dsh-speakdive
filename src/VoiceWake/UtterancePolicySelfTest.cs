namespace VoiceWake;

// Pure timing checks. Transcripts are synthetic and never reach a model or a tool.
internal static class UtterancePolicySelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var vad = new VadSettings { SilenceMs = 1300, EarlySilenceMs = 480 };
        int End(string text, double duration = 0, bool continuous = false, bool duplex = true) =>
            UtterancePolicy.EndpointMs(vad, continuous, duplex, text, duration);

        foreach (var fragment in new[]
        {
            "然后", "可以查一下那个……", "还有，", "第一、", "如果", "呃", "就是", "我想让你", "那个，我想问一下。",
            "请先把这份报告", "能不能帮我把这个", "我有三个要求", "第一点是", "第二个问题", "还有，第三项。",
            "要带苹果、香蕉、", "需要以下几点：", "如果明天下雨的话", "嗯，因为我昨天忘了", "虽然这个文件能打开。",
            "一方面工作比较忙", "我先说下，所以", "然后？", "然后呢，我想说的是。", "如果明天下雨？",
            "你看啊，我现在觉得这个功能还有一个问题。", "还有一个问题啊？", "然后呢，另外一个就是。", "如果说。",
            "你看啊，我就是想问一下。", "帮我查一下天气，然后呢？", "请你先帮我把那个文件。", "帮我查一下？", "帮我打开。"
        })
            check(End(fragment) is >= 3000 and <= 5000, "hold the unfinished clause " + fragment);

        foreach (var complete in new[]
        {
            "现在几点", "现在几点了", "请问今天星期几", "这件事怎么办", "还需要多久", "你知道为什么吗",
            "如果明天下雨怎么办", "如果下雨，怎么办？", "第三个问题解决了吗", "请把这份报告发给我。", "帮我选这个。",
            "然后呢", "等一下！", "取消。", "停", "继续", "结束聊天", "打开计算器。", "切到记事本", "你在吗？"
        })
            check(End(complete) == 480, "quick answer for clear short turn " + complete);
        foreach (var statement in new[]
        {
            "好", "你知道吗，", "我选第一个", "这个问题怎么样解决", "如果明天下雨，我们打车。", "如果下雨就打车。",
            "因为下雨所以取消。", "我刚才说了这句话。", "我今天和同学吃了饭！", "请给我三个建议。"
        })
            check(End(statement) == 1300, "sentence punctuation alone is not a command " + statement);

        foreach (var pause in new[] { "等我想想", "让我想想。", "等我想一下", "我还在说", "让我想一下？", "你先别回答，我还没说完。",
            "我说到哪里了，让我再捋一下", "等我几秒钟。" })
            check(End(pause) == 10000, "honor thinking time " + pause);
        check(End("帮我想一下。") != 10000 && End("帮我想一下，今天吃什么？") == 480, "no hold for a request to the assistant");

        foreach (var mode in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            var (continuous, duplex) = mode;
            int Wait(string text, double duration) => End(text, duration, continuous, duplex);
            check(Wait("我想让你。", 1200) >= 3000 && Wait("然后", 2500) >= 3000, "allow hesitation in " + mode);
            check(Wait("现在几点", 1200) == (continuous && !duplex ? vad.FastEyeEarlySilenceMs : 480), "mode-specific quick response " + mode);
            check(Wait("我今天见了一个老朋友。", 3100) == (continuous && !duplex ? vad.FastEyeSilenceMs : 1300), "mode-specific normal response " + mode);
            check(Wait("你明白吗？", 9600) == 2200 && Wait("我明白。", 30000) == 2700 &&
                Wait(new string('长', 82) + "？", 1600) == 2700, "long speech overrides auto punctuation " + mode);
            check(Wait("", 18000) == 2200 && Wait("", 40000) == 2700, "stale or missing ASR during long input " + mode);
        }

        foreach (var list in new[] { "我有三个要求。", "我有三个要求，第一，查天气。", "我有三个问题，第一点，北京下雨吗？第二，上海呢？",
            "我有两点，一是字体太大。", "我有3个建议。1、换图标。2、缩小字号。", "我想说两个问题，第一个我还没想好。",
            "我接下来要讲三件事，第一件已经做完了。", "我有十条建议，第九条是减小字号。",
            "我有三个要求。第一。", "我有三个要求。第一，找到第三篇论文。", "我有两个要求，第一，修改到 2.5 倍。" })
            check(End(list) == 4500, "wait for the remaining list " + list);
        foreach (var list in new[] { "我有两个要求，第一查天气，第二报时间。", "我有两点，一是字体太大，二是颜色太深。",
            "我有三个要求，第一，查天气。第二，报时间。最后一点，给我建议。", "我有2个建议。1、换图标。2、缩小字号。",
            "我有十条建议，第十条是减小字号。" })
            check(End(list) < 3000, "list is complete " + list);

        foreach (var cue in new[] { "就这些", "你先回答吧", "我说完了", "开始执行吧" })
        {
            string withContent = "我有三个要求，第一，查天气。" + cue + "。";
            check(UtterancePolicy.ExplicitFinish(withContent) && End(withContent, 26000) == 480, "explicit close " + cue);
            check(UtterancePolicy.Command(withContent, false) == withContent, "timing hint leaves text untouched " + cue);
            check(!UtterancePolicy.ExplicitFinish(cue) && !UtterancePolicy.ExplicitFinish("不要" + cue) &&
                !UtterancePolicy.ExplicitFinish("帮我解释「" + cue + "」"), "no standalone or quoted close " + cue);
        }

        check(UtterancePolicy.ExplicitFinish("以上就是我的要求我说完了") &&
            !UtterancePolicy.ExplicitFinish("给我多一点时间等我说完了"), "recognize a joined ending but not a request to wait");
        vad.SilenceMs = 900;
        check(End("我刚才说了这句话。") == 900 && End("早上好") == 480, "custom shorter speech pause");
        vad.EarlySilenceMs = 0;
        vad.SilenceMs = 4000;
        check(End("等我想想") == 10000 && End("在吗？") == 4000 && End("现在几点") == 4000 &&
            End("今天有雨。就这些。", 45000) == 4000 && End("如果。") == 4000, "honor long pauses and disabled early endpoint");
        vad.FastEyeEarlySilenceMs = 0;
        vad.FastEyeSilenceMs = 5000;
        check(End("打开日历", 950, true, false) == 5000 && End("我有两条要求。", 16000, true, false) == 5000,
            "continuous mode honors longer custom pauses");
    }
}
