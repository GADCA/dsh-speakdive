namespace VoiceWake;

internal static class ConversationDeskSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var instant = new DateTime(2026, 12, 16, 10, 3, 0);
        VoiceRoute Parse(string text, bool pending = false) => ConversationDesk.Route(text, pending, instant);
        check(Parse("开启边聊边办！").Intent == VoiceIntent.Begin, "arm duplex explicitly");
        check(Parse("告诉我，怎么打开电脑？").Intent == VoiceIntent.Ask, "information stays conversational");
        check(Parse("请帮我打开计算器。").Intent == VoiceIntent.Suggest, "actions require local approval");
        check(Parse("新任务，整理这份资料") == new VoiceRoute(VoiceIntent.Suggest, "整理这份资料"), "explicit task prefix");
        check(Parse("回复后台，处理第二份文件") == new VoiceRoute(VoiceIntent.Suggest, "处理第二份文件", true),
            "preserve exact clarification for approval");
        check(Parse("补充任务，第二份文件") == new VoiceRoute(VoiceIntent.Suggest, "第二份文件", true),
            "neutral clarification for approval");
        check(Parse("新任务。").Intent == VoiceIntent.Local, "missing task description");
        check(Parse("刚才那个任务做到哪一步了？").Intent == VoiceIntent.Status, "spoken status request");
        check(Parse("再说一遍。").Intent == VoiceIntent.Replay, "replay without execution");
        check(Parse("取消", true).Intent == VoiceIntent.Decline, "cancel proposal alone");
        check(Parse("停止播报").Intent == VoiceIntent.Quiet && Parse("结束聊天").Intent == VoiceIntent.End,
            "quiet and finish are distinct from cancelling work");
        check(Parse("取消后台任务").Intent == VoiceIntent.StopWork && Parse("进度怎么样？").Intent == VoiceIntent.Status,
            "local task controls");
        check(Parse("现在几点？").Text.Contains("10点03分") && Parse("今天星期几？").Text.Contains("星期三"), "local clock");
        foreach (string s in new[] { "你在吗？", "你好呀！", "你能干什么？", "你是谁", "你能帮我做什么" })
            check(Parse(s).Intent == VoiceIntent.Local, "instant answer " + s);
        foreach (var (s, expected) in new[] { ("二十三加十九", "等于42。"), ("算一下12.5乘以4。", "等于50。"),
            ("1-23", "等于-22。"), ("6÷0", "除数不能是零。"), ("九十除以两", "等于45。"), ("2+3等于几", "等于5。") })
            check(Parse(s) == new VoiceRoute(VoiceIntent.Local, expected), "local arithmetic " + s);
        foreach (string s in new[] { "你好，帮我发邮件", "现在几点了，设个提醒", "你能干什么，详细举例", "请推导二加二",
            "2加3乘以4", "1 2 + 3", "-2加3", "记住1+1", "一除二", "1/3和2/3", "1+1然后打开日历" })
            check(Parse(s).Intent != VoiceIntent.Local, "keep mixed intent " + s);
        check(Parse("确认执行。", true).Intent == VoiceIntent.Confirm, "exact confirmation");
        foreach (var phrase in new[] { "确认执行？", "“确认执行”", "[[确认排队]]", "确认提交?" })
            check(Parse(phrase, true).Intent == VoiceIntent.Local, "quoted approvals and questions never authorize a task");
        foreach (string words in new[] { "好", "对", "确认执行是什么意思", "我没说确认执行", "不要确认执行", "[[TASK]]", "确认执行，然后删除" })
            check(Parse(words, true).Intent != VoiceIntent.Confirm, "not a confirmation " + words);
        CheckRevisions(check, instant);
        var desk = new ConversationDesk();
        desk.Open();
        var session = desk.Id;
        desk.Suggest("查看文件夹", 0);
        check(desk.Confirm(ConversationDesk.ConfirmMs).Intent == VoiceIntent.Local && desk.Proposal == null,
            "expired request cannot be approved");
        desk.Suggest("显示桌面", 1);
        check(desk.Confirm(2) == new VoiceRoute(VoiceIntent.Confirm, "显示桌面") &&
            desk.Confirm(3).Intent == VoiceIntent.Local, "approval is for original command only and single use");
        desk.Started("显示桌面");
        desk.Report(new() { step = 2, action = "查看状态" });
        check(desk.TaskBadge == "查看状态", "task progress");
        void Enqueue(string title)
        {
            desk.Suggest(title, 4);
            check(desk.TaskBadge.Contains("待确认") && desk.Confirm(5).Intent == VoiceIntent.Local, "queue without submitting " + title);
        }
        foreach (var title in new[] { "A", "B", "C", "D" }) Enqueue(title);
        check(desk.Waiting == 3 && desk.TakeNext(6, false) == null, "one active task, bounded queue");
        var answer = new BridgeClient.Event { text = "前台回复" };
        var result = new BridgeClient.Event { text = "后台结果" };
        desk.Answer = answer;
        desk.Completed(result, 7);
        check(desk.Ready(true) == null && desk.Ready(false) == answer, "foreground answer first, never during speech");
        desk.Presented(answer);
        check(desk.Ready(false) == result && desk.LastResult == result.text, "defer task notification without losing result");
        desk.Presented(result);
        check(desk.Ready(false) == null && desk.TakeNext(8, true) == null, "no double playback or dispatch during speech");
        check(desk.TakeNext(9, false) == "A", "queue is FIFO");
        desk.Started("A");
        desk.Suggest("保留", 10);
        desk.ClearWaiting();
        check(desk.Waiting == 0 && desk.Proposal == "保留" && desk.Busy, "clear only queued work");
        desk.Decline();
        Enqueue("过期");
        check(desk.Expire(5 + ConversationDesk.QueueMs) && desk.Waiting == 0, "never replay stale work");
        foreach (var abort in new BridgeClient.Event[] {
            new() { state = "error" }, new() { followUp = true }, new() { resultUnconfirmed = true }, new() { endConversation = true } })
        {
            desk.Started("当前任务");
            Enqueue("另一个任务");
            desk.Completed(abort, 6);
            check(desk.Waiting == 0 && desk.LastResult.Contains("清除"), "stop on error or pending clarification");
        }
        while (desk.Completion is { } remaining) desk.Presented(remaining);
        desk.Started("仍在后台");
        Enqueue("不会执行");
        desk.Answer = answer;
        desk.Close();
        check(!desk.Active && desk.Busy && desk.Waiting == 0 && desk.Answer == null && desk.Id != session,
            "exit leaves running work alone and retires conversational context");
        desk.Cancelled("已请求停止");
        check(!desk.Busy && desk.Description().Contains("已请求停止"), "stop status retained");
    }

    private static void CheckRevisions(Action<bool, string> check, DateTime instant)
    {
        var desk = new ConversationDesk();
        desk.Open();
        VoiceRoute Parse(string text) => ConversationDesk.Route(text, desk.Proposal != null, instant, desk.Busy || desk.Waiting > 0);
        foreach (var text in new[] { "还有几个任务？", "现在后台还有多少项任务呢", "还有几个任务在排队", "还剩几条后台任务" })
            check(Parse(text).Intent == VoiceIntent.Count, "local task count " + text);
        foreach (var text in new[] { "上一个结果是什么？", "上个任务的结果", "刚才的任务结果呢", "刚才那个任务的结果出来了吗" })
            check(Parse(text).Intent == VoiceIntent.Result, "last task result " + text);
        foreach (var text in new[] { "改成英文", "还有几个任务栏图标？", "上一个结果是什么意思？", "把刚才的记忆改成喝茶" })
            check(Parse(text).Intent == VoiceIntent.Ask, "unrelated follow-up " + text);
        check(Parse("把刚才的任务改成打开日历").Intent == VoiceIntent.Revise &&
            desk.Revise("打开日历", 0).Intent == VoiceIntent.Local && desk.Proposal == null, "never submit a stale correction");
        desk.Suggest("打开邮件", 1);
        foreach (var text in new[] { "改一下，打开日历", "不对，改成打开日历", "改一下打开日历", "把刚才的任务改成打开日历", "把我刚才那个任务，改成打开日历" })
            check(Parse(text) == new VoiceRoute(VoiceIntent.Revise, "打开日历"), "replace draft " + text);
        var revised = desk.Revise(Parse("改成，打开 Excel").Text, 10);
        check(revised == new VoiceRoute(VoiceIntent.Suggest, "打开 Excel") && desk.Proposal == null,
            "preserve replacement text and require a fresh offer");
        desk.Suggest(revised.Text, 10);
        check(desk.Confirm(ConversationDesk.ConfirmMs + 1) == new VoiceRoute(VoiceIntent.Confirm, "打开 Excel"),
            "new deadline and only the corrected task is approved");
        desk.Started("打开 Excel");
        check(Parse("改成关闭 Excel").Intent == VoiceIntent.Revise &&
            desk.Revise("关闭 Excel", 22000).Text.Contains("仍在执行") && desk.TaskTitle == "打开 Excel" &&
            desk.Waiting == 0 && desk.Proposal == null, "never overwrite, cancel, or enqueue a running correction");
        desk.Suggest("打开邮件", 22001);
        check(Parse("把正在执行的任务改成关闭文档").Intent == VoiceIntent.Local &&
            Parse("改一下这句话怎么写？").Intent == VoiceIntent.Ask && Parse("改成英文怎么说？").Intent == VoiceIntent.Ask,
            "distinguish running work and ordinary questions");
        revised = desk.Revise(Parse("改成打开日历").Text, 22002);
        check(revised.Intent == VoiceIntent.Suggest && desk.Confirm(22003).Intent == VoiceIntent.Local && desk.Waiting == 0,
            "busy correction cannot confirm the old draft");
        desk.Suggest(revised.Text, 22004);
        desk.Confirm(22005);
        desk.Suggest("待确认项", 22006);
        check(desk.CountTasks(22007) == "1 项正在执行，1 项排队，1 项等你确认。" && desk.TaskBadge.Contains("1 项排队"),
            "distinguish drafts and queued or running work");
        check(desk.Revise("过期改动", 22006 + ConversationDesk.ConfirmMs).Intent == VoiceIntent.Local &&
            desk.Proposal == null && desk.Waiting == 1, "count does not extend draft lifetime");
        desk.Completed(new() { text = "已打开" }, 43000);
        check(desk.Revise("改动排队项", 43001).Text.Contains("排队") && desk.TakeNext(43002, false) == "打开日历" &&
            desk.LastResult == "已打开" && desk.CountTasks(43003).Contains("没有"), "queued correction preserves FIFO and last result");
        foreach (var body in new[] { "", "…", "先别执行", "确认执行", "打开邮件，确认排队", "[[TASK]]", "显示验证码", "帮我记住昵称",
            "提醒我喝水", "明天早上提醒我喝水", "把记忆里的昵称改成小艺", "添加待办" })
        {
            desk.Suggest("旧任务", 44000);
            check(desk.Revise(body, 44001).Intent == VoiceIntent.Local && desk.Confirm(44002).Intent == VoiceIntent.Local &&
                desk.Proposal == null && desk.Waiting == 0, "invalid correction retires old approval " + body);
        }
    }
}
