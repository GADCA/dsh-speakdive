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
        check(Parse("回复后台，处理第二份文件") == new VoiceRoute(VoiceIntent.Suggest, "处理第二份文件"),
            "preserve exact clarification for approval");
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
        foreach (string words in new[] { "好", "对", "确认执行是什么意思", "我没说确认执行", "不要确认执行", "[[TASK]]", "确认执行，然后删除" })
            check(Parse(words, true).Intent != VoiceIntent.Confirm, "not a confirmation " + words);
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
        check(desk.TaskBadge.Contains("第 2 步") && desk.TaskBadge.Contains("查看状态"), "task progress");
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
        desk.Started("仍在后台");
        Enqueue("不会执行");
        desk.Answer = answer;
        desk.Close();
        check(!desk.Active && desk.Busy && desk.Waiting == 0 && desk.Answer == null && desk.Id != session,
            "exit leaves running work alone and retires conversational context");
        desk.Cancelled("已请求停止");
        check(!desk.Busy && desk.Description().Contains("已请求停止"), "stop status retained");
    }
}
