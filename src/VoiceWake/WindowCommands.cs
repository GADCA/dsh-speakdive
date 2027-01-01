using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed record WindowShortcut(string Name, string App, string Action);
internal readonly record struct WindowCommand(WindowVerb Verb, string App, string? Shortcut = null)
{
    internal string Description => WindowCommands.ActionName(Verb) + App;
}

/// <summary>Closed vocabulary. Neither a transcript nor a saved shortcut can supply a process,
/// window title, key sequence, path or executable. Unknown requests stay on their original route.</summary>
internal static partial class WindowCommands
{
    internal const string Current = "当前窗口";
    internal const string Previous = "刚才那个窗口";
    private const string All = "全部窗口";
    private sealed record AppInfo(string Name, string[] Processes, params string[] Aliases);
    private static readonly AppInfo[] Catalog =
    [
        new("微信", ["Weixin", "WeChat"]),
        new("企业微信", ["WXWork"]),
        new("QQ", ["QQ"]),
        new("钉钉", ["DingTalk"]),
        new("飞书", ["Feishu", "Lark"]),
        new("Edge", ["msedge"], "Edge浏览器", "微软浏览器"),
        new("Chrome", ["chrome"], "Chrome浏览器", "谷歌浏览器", "谷歌"),
        new("Firefox", ["firefox"], "火狐", "火狐浏览器"),
        new("浏览器", ["msedge", "chrome", "firefox"]),
        new("记事本", ["notepad"]),
        new("计算器", ["CalculatorApp", "Calculator"]),
        new("文件资源管理器", ["explorer"], "资源管理器", "文件管理器"),
        new("任务管理器", ["taskmgr"]),
        new("VS Code", ["Code"], "VisualStudioCode"),
        new("WPS", ["wps", "et", "wpp"], "WPS文档"),
        new("Word", ["winword"], "Word文档"),
        new("Excel", ["EXCEL"], "Excel表格"),
        new("PowerPoint", ["POWERPNT"], "PPT"),
        new("Acrobat", ["Acrobat", "AcroRd32"]),
        new("DeepSeek Harness", ["DeepSeek Harness"], "DSH")
    ];
    internal static string[] Apps { get; } = Catalog.Select(x => x.Name).ToArray();
    private static readonly Dictionary<string, WindowVerb> Verbs = new()
    {
        ["切换到"] = WindowVerb.Activate, ["最大化"] = WindowVerb.Maximize,
        ["最小化"] = WindowVerb.Minimize, ["还原"] = WindowVerb.Restore,
        ["切到"] = WindowVerb.Activate, ["切回"] = WindowVerb.Activate, ["回到"] = WindowVerb.Activate,
        ["切回到"] = WindowVerb.Activate, ["恢复"] = WindowVerb.Restore
    };
    internal static string[] Actions { get; } = ["切换到", "最大化", "最小化", "还原"];
    internal static string ActionName(WindowVerb verb) => verb == WindowVerb.Inspect ? "" : Actions.First(x => Verbs[x] == verb);
    internal static bool ValidName(string name) => name is { Length: >= 2 and <= 10 } && name.All(c => c is >= '\u4e00' and <= '\u9fff');

    internal static WindowShortcut[] Validate(WindowShortcut[]? values) =>
        (values ?? []).Where(v => v != null && ValidName(v.Name) && Apps.Contains(v.App) && Actions.Contains(v.Action))
            .GroupBy(v => v.Name).Where(g => g.Count() == 1).Select(g => g.First()).Take(3).ToArray();

    [GeneratedRegex(@"的?窗口$")]
    private static partial Regex WindowSuffix();
    [GeneratedRegex(@"^(?:麻烦你?|请你?)?(?:帮我|给我|替我)?")]
    private static partial Regex PolitePrefix();
    [GeneratedRegex(@"^(?:我?(?:现在|当前|目前)?(?:在用|用的是|正在用|在用的|打开的是)(?:什么|哪个)(?:应用|程序|软件|窗口)|(?:现在|当前|前台)(?:的?窗口)?是(?:什么|哪个)(?:应用|软件|窗口|程序)|(?:现在|当前|前台)的?窗口是(?:什么|哪个))$")]
    private static partial Regex ForegroundQuestion();
    [GeneratedRegex(@"^我?(?:现在|当前|目前)?(?:都)?(?:开着|打开了|开了)(?:哪些|什么)(?:应用|窗口|软件|程序)$")]
    private static partial Regex ListQuestion();
    [GeneratedRegex(@"^(?:现在|当前|目前)?(?:(?:有几个|有多少个?)(.+?)窗口|(.+?)(?:现在)?(?:开着吗|打开了吗|开了吗|在运行吗|有几个窗口|有多少个窗口))$")]
    private static partial Regex CountQuestion();
    [GeneratedRegex(@"(?:一下)?(?:吧|啊|呀)?$")]
    private static partial Regex PoliteSuffix();
    [GeneratedRegex(@"^(?:(?<verb>切换到|切到|切回到?|回到|最大化|最小化|还原|恢复)(?:一下)?(?<target>.+)|(?:把|将)?(?<target>.+?)(?<verb>最大化|最小化|还原|恢复))$")]
    private static partial Regex ActionPhrase();

    private static string? AppName(string name)
    {
        if (name is "当前窗口" or "这个窗口" or "当前的窗口" or "前台窗口" or "现在的窗口" or "活动窗口") return Current;
        if (name is "它" or "刚才那个窗口" or "刚才的窗口") return Previous;
        name = WindowSuffix().Replace(name, "");
        return Catalog.FirstOrDefault(x => x.Name.Replace(" ", "").Equals(name, StringComparison.OrdinalIgnoreCase)
            || x.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase))?.Name;
    }

    internal static WindowCommand? Parse(string raw, WindowShortcut[] shortcuts)
    {
        string text = raw.Trim();
        if (text.Length == 0) return null;
        if (text.Length > 80) return text.StartsWith("快捷口令", StringComparison.Ordinal) ? new(WindowVerb.Inspect, "") : null;
        string words = text.Replace(" ", "").Replace("　", "").TrimEnd('。', '.', '!', '！');
        words = PolitePrefix().Replace(words, "");
        bool question = words.EndsWith('？') || words.EndsWith('?');
        if (words.StartsWith("快捷口令", StringComparison.Ordinal))
        {
            string name = words[4..].TrimStart('，', ',', '：', ':');
            var item = shortcuts.FirstOrDefault(s => s.Name == name);
            return item != null && ValidName(name) && Apps.Contains(item.App) && Actions.Contains(item.Action)
                ? new(Verbs[item.Action], item.App, name) : new(WindowVerb.Inspect, "");
        }
        words = words.TrimEnd('？', '?');
        if (ForegroundQuestion().IsMatch(words))
            return new(WindowVerb.Inspect, Current);
        if (ListQuestion().IsMatch(words))
            return new(WindowVerb.Inspect, All);
        var query = CountQuestion().Match(words);
        if (query.Success && AppName(query.Groups[1].Value + query.Groups[2].Value) is { } app && app != Previous)
            return new(WindowVerb.Inspect, app);
        if (question) return null;
        words = PoliteSuffix().Replace(words, "");
        var match = ActionPhrase().Match(words);
        if (!match.Success || AppName(match.Groups["target"].Value) is not { } target) return null;
        var verb = Verbs[match.Groups["verb"].Value];
        if (verb == WindowVerb.Activate && target is Current or Previous) return null;
        return new(verb, target);
    }

    private static string? Label(WindowTarget window) =>
        Catalog.FirstOrDefault(x => x.Processes.Contains(window.ProcessName, StringComparer.OrdinalIgnoreCase))?.Name;

    // Queries name known apps only. Do not echo arbitrary executable names or personal window titles.
    internal static string Resolve(WindowCommand command, WindowTarget[] snapshot, out WindowTarget? selected)
    {
        selected = null;
        if (command.App == "") return "没找到这个快捷口令，请在设置的电脑操作里查看。";
        if (command.App == All)
        {
            var names = snapshot.Select(Label).OfType<string>().Distinct().ToArray();
            if (names.Length == 0) return "没识别到常用应用的窗口。";
            return "识别到" + string.Join("、", names.Take(6)) + (names.Length > 6 ? $"等 {names.Length} 个应用。" : "。");
        }
        var app = Catalog.FirstOrDefault(c => c.Name == command.App);
        var matches = snapshot.Where(w => command.App == Current ? w.Foreground :
            app?.Processes.Contains(w.ProcessName, StringComparer.OrdinalIgnoreCase) == true).ToArray();
        if (matches.Length == 0) return command.App == Current ? "没识别到可用的前台窗口。" : $"没找到{command.App}的可用窗口。";
        if (command.Verb == WindowVerb.Inspect)
        {
            if (command.App == Current)
                return Label(matches[0]) is { } title ? $"当前是{title}。" : "没认出当前应用。";
            return $"{command.App}有 {matches.Length} 个窗口" +
                (matches.Length != 1 ? "。" : matches[0].Foreground ? "，正在前台。" : matches[0].Minimized ? "，已最小化。" : "。");
        }
        if (matches.Length != 1) return $"找到 {matches.Length} 个{command.App}窗口，请先选中要操作的那一个。";
        selected = matches[0];
        return "";
    }

    internal static string Report(WindowCommand command, WindowOutcome outcome) => outcome switch
    {
        WindowOutcome.Changed => $"已{command.Description}。",
        WindowOutcome.Already => command.Verb == WindowVerb.Activate ? $"{command.App}已经在前台了。" : $"{command.App}已经是这个状态了。",
        WindowOutcome.Unavailable => "窗口已变化或不支持这个操作，没有执行。",
        _ => "暂时没能确认窗口状态，请看一下屏幕。"
    };
}
