namespace VoiceWake;

internal static class WindowCommandsSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var shortcut = new WindowShortcut("写作", "记事本", "切换到");
        var validated = WindowCommands.Validate([shortcut, null!, new("读书", "unknown", "最大化"),
            new("看剧", "Chrome", "关闭"), new("我", "Word", "切换到"), new("开始。", "Word", "最小化")]);
        check(validated.SequenceEqual([shortcut]), "only known apps and verbs under a short spoken name");
        check(WindowCommands.Validate([shortcut, shortcut with { App = "Word" }]).Length == 0, "no ambiguous names");
        WindowCommand? Parse(string raw) => WindowCommands.Parse(raw, validated);
        check(Parse("请帮我把微信最大化一下吧。") == new WindowCommand(WindowVerb.Maximize, "微信"), "named maximize");
        check(Parse("把这个窗口最小化") == new WindowCommand(WindowVerb.Minimize, "当前窗口"), "foreground minimize");
        check(Parse("还原一下记事本窗口") == new WindowCommand(WindowVerb.Restore, "记事本"), "restore window");
        check(Parse("切换到 VS Code") == new WindowCommand(WindowVerb.Activate, "VS Code"), "spoken spaces");
        check(Parse("切回谷歌浏览器") == new WindowCommand(WindowVerb.Activate, "Chrome"), "browser alias");
        check(Parse("快捷口令，写作！") == new WindowCommand(WindowVerb.Activate, "记事本", "写作"), "exact shortcut");
        foreach (var invalid in new[] { "切到微信再发消息", "别切换到微信", "关闭微信", "最大化记事本？",
            "请告诉我怎么切到微信", "切换到「微信」", "打开记事本", "写作", "切到微信。最大化", "切到微信\n切到QQ", "最大化任意程序" })
            check(Parse(invalid) == null, "no local action on " + invalid);
        check(Parse("快捷口令，写作然后发邮件") is { Verb: WindowVerb.Inspect, App: "" }, "no shortcut expansion");
        foreach (string app in WindowCommands.Apps)
            foreach (string verb in WindowCommands.Actions)
                check(Parse(verb + app)?.Description == verb + app, "canonical command " + verb + app);
        WindowTarget[] snapshot = [new(4, 6, "CHROME", false, false, true), new(2, 3, "msedge", true, false, false),
            new(3, 8, "private-name", false, false, false), new(8, 11, "weixin", false, true, false)];
        string Resolve(string text, out WindowTarget? target) =>
            WindowCommands.Resolve(Parse(text) ?? throw new InvalidOperationException(text), snapshot, out target);
        check(Resolve("我现在在用什么应用？", out var front) == "当前是Edge。" && front == null, "foreground query");
        check(Resolve("有几个浏览器窗口", out _).Contains("2 个"), "aggregate browsers");
        check(Resolve("微信开着吗", out _).Contains("已最小化"), "minimized query");
        check(!Resolve("现在打开了哪些应用", out _).Contains("private-name"), "unknown executable private");
        check(Resolve("切到浏览器", out var several).Contains("先选中") && several == null, "no guessing by focus");
        check(Resolve("切回微信", out var matched) == "" && matched == snapshot[3], "one valid match");
        check(Resolve("切到记事本", out var none).Contains("没找到") && none == null, "no launch fallback");
        check(Resolve("还原当前窗口", out var current) == "" && current == snapshot[1], "only foreground");
    }
}
