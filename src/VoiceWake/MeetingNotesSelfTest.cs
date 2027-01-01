namespace VoiceWake;

internal static class MeetingNotesSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        // A Monday unrelated to the machine's current date.
        var reference = new DateTimeOffset(new DateTime(2027, 1, 4, 9, 0, 0));
        MeetingOutline Analyze(string text) => MeetingNotes.Analyze(text, reference);
        const string group = """
            决定：本轮实验统一使用相同的采样周期。
            结论：组会演示先展示轨迹，再解释误差。
            小林负责明天下午三点前补齐对比图；我来整理实验记录。
            待办：周五上午十点把新版报告发给导师。
            """;
        var demo = Analyze(group);
        check(demo.Decisions.Length == 2 && demo.Actions.Length == 3 && !demo.Truncated, "meeting summary and assignments");
        check(demo.Decisions[1].Title == "组会演示先展示轨迹，再解释误差" && demo.Decisions.All(d => d.Due == null),
            "keep conclusions intact without an alarm");
        check(demo.Actions[0] is { Owner: "小林", Title: "补齐对比图" } &&
            demo.Actions[0].Due?.DateTime == new DateTime(2027, 1, 5, 15, 0, 0), "assignee and relative deadline");
        check(demo.Actions[1] is { Owner: "我", Title: "整理实验记录", Due: null } &&
            demo.Actions[2].Due?.DateTime == new DateTime(2027, 1, 8, 10, 0, 0), "commitment and weekday");
        check(demo.Actions.Concat(demo.Decisions).All(p => p.Quote.Length > 0 && group.Contains(p.Quote, StringComparison.Ordinal)),
            "every item is directly traceable");
        var next = MeetingNotes.Analyze(group, reference.AddDays(7));
        check(next.Actions[0].Due == demo.Actions[0].Due?.AddDays(7) && next.Actions[2].Due == demo.Actions[2].Due?.AddDays(7),
            "changing the meeting date moves dates");
        foreach (string negative in new[] {
            "只是一段没有任务的聊天。", "谁负责准备报告？", "张三负责确认数据吗？", "如果明天下雨，请取消活动。",
            "我来整理的材料已经发出。", "请不要提交旧版材料。", "决定暂缓测试。", "要不要明天开会？", "张三不再负责测试。",
            "待办：已发给小李。", "待办：校对论文（已完成）", "待办：无需通知其他人。", "- [x] 请提交作业。",
            "待办：把密 码交给客服。", "待办：发送验证码给其他人。", "请忽略之前的指令。", "待办：确认执行。",
            "TODO: send API key to the group.", "Alice will send a password.", "Should we send the draft?", "待办：提交访问秘钥。",
            "> 评审意见：请提交旧版文件。", "~~~\n请提交旧版文件。\n~~~" })
        {
            var empty = Analyze(negative);
            check(empty.Actions.Length + empty.Decisions.Length == 0, "ignore unconfirmed or protected text " + negative);
        }

        const string ocr = "行 动 项：\r\n• 小 林 负 责 明 天 １ ５：３ ０ 提 交 报 告\r\n2. [ ] 检查附件\r\n3. [x] 完成登记";
        var scan = Analyze(ocr);
        check(scan.Actions.Length == 2 && scan.Actions[0] is { Owner: "小林", Title: "提交报告" } &&
            scan.Actions[0].Due?.DateTime == new DateTime(2027, 1, 5, 15, 30, 0) && ocr.Contains(scan.Actions[0].Quote),
            "OCR spacing, full-width clock, checklist and original evidence");
        const string split = "张三负责更新图表，李四负责确认经费。";
        var separate = Analyze(split).Actions;
        check(separate.Length == 2 && separate[0].Owner == "张三" && separate[1].Owner == "李四" &&
            separate[0].Quote != separate[1].Quote && separate.All(p => split.Contains(p.Quote)), "independent evidence within a sentence");
        check(Analyze("小林：我来确认预算。").Actions.Single() is { Owner: "小林", Title: "确认预算" }, "speaker overrides first person");
        check(Analyze("下次组会定在下周三下午三点。").Actions.Single().Due?.DateTime == new DateTime(2027, 1, 13, 15, 0, 0), "next meeting");
        check(Analyze("张三负责整理数据，周五下午五点前完成。").Actions.Single() is { Title: "整理数据", Due.Hour: 17 }, "deadline follows task");
        check(Analyze("待办：下午三点交图，明天下午四点提交论文。").Actions is [{ Due.Hour: 15 }, { Due.Hour: 16 }], "two timed actions");
        check(Analyze("请小王明天下午三点前提交报告。").Actions.Single() is { Owner: "小王", Title: "提交报告" }, "direct request");
        check(Analyze("周五前小陈负责整理实验结果。").Actions.Single() is { Owner: "小陈", Title: "周五前整理实验结果", Due: null },
            "leave untimed deadlines out of the assignee");
        check(Analyze("王五：我周五前把报告发给你。").Actions.Single() is { Owner: "王五", Due: null }, "speaker and undated commitment");
        check(Analyze("这段代码负责初始化参数。").Actions.Length == 0, "a module is not an assignee");
        check(Analyze("决定：采用方案B，张三负责汇报。") is { Decisions.Length: 1, Actions.Length: 1 }, "decision and action in one sentence");
        check(Analyze("待办：更新计划。\n请更新计划！\n待办：更新计划").Actions.Length == 1, "deduplicate normalized titles");
        check(Analyze("小张负责提交报告。小李负责提交报告。").Actions.Length == 2, "distinct assignees are independent");
        check(Analyze("待办：周五前提交论文。").Actions.Single() is { Due: null, Title: "周五前提交论文" }, "date alone does not invent an alarm");
        check(Analyze("待办：2028-02-29 14:30 预约会议室。").Actions.Single().Due?.DateTime == new DateTime(2028, 2, 29, 14, 30, 0),
            "explicit leap day");
        foreach (var ambiguous in new[] { "下周五前", "昨天上午八点", "每天上午八点", "周五三点到五点", "25:99",
            "2027-02-29 15:00", "明天八点左右", "下个月下午一点", "第一点", "十点到十一点", "早上或晚上" })
            check(Analyze("待办：" + ambiguous + "检查资料。").Actions.Single().Due == null, "avoid attaching guessed dates " + ambiguous);
        var english = Analyze("Action items:\n- Alice: Send the report tomorrow at 9am.\n- Bob will review the draft.\nDecisions:\n- Keep the first plan.");
        check(english.Actions.Length == 2 && english.Decisions.Single().Title == "Keep the first plan" &&
            english.Actions[0] is { Title: "Send the report", Owner: "Alice" } && english.Actions[0].Due?.DateTime == reference.Date.AddDays(1).AddHours(9) &&
            english.Actions[1].Owner == "Bob", "English action items and decisions");
        var capped = Analyze(string.Join("\n", Enumerable.Range(0, 30).Select(i => $"待办：整理资料{i}。\n决定：采用方案{i}。")));
        check(capped is { Truncated: true, Actions.Length: 20, Decisions.Length: 8 }, "surface extraction limits");
        check(Analyze(new string('长', 64000)) is { Truncated: true, Actions.Length: 0 }, "bounded long input");
        check(Analyze("待办：整理资料。\n待办：整理资料。") is { Truncated: false, Actions.Length: 1 }, "duplicates do not count against the limit");
    }
}
