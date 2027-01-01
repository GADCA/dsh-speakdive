namespace VoiceWake;

internal static class ClipAgendaSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var temp = Directory.CreateTempSubdirectory("SpeakDive-Agenda-");
        try
        {
            var dir = Path.Combine(temp.FullName, "library");
            var store = new ClipLibrary(dir);
            var voice = new ClipConversation(store);
            long tick = 0;
            ClipTurn? Say(string text) => voice.Handle(text, ++tick);
            MemoryAnswer Reply(string text) => Say(text)?.Answer ?? throw new InvalidOperationException("Unhandled local request " + text);
            foreach (var other in new[] { "今天天气怎么样", "明天有什么电影", "接下来我想问你", "每天喝水有什么好处", "帮我安排今天的行程",
                "不用提醒我", "不要把第二项标记为完成", "把第二项标为完成的英文怎么说", "明天有什么安排比较好", "新任务，完成第一项" })
                check(Say(other) == null, "ordinary speech " + other);
            check(Say("打开今日安排")?.Query == ClipAgenda.TodayView && Say("查看明天的待办")?.Query == ClipAgenda.TomorrowView,
                "direct timeline navigation");
            foreach (string q in new[] { "今天还有什么事", "今天我有哪些待办", "帮我读一下今天的安排", "明天有什么安排", "下一项提醒是什么" })
                check(Reply(q).Title.Contains("没有定时待办") && !voice.Pending, "empty brief " + q);
            check(!Directory.Exists(dir), "no storage side effect on query");
            check(Reply("提醒我交材料").Speech.Contains("什么时候") && voice.NeedsTime && !voice.Pending,
                "ask for missing schedule without creating a draft");
            check(Reply("明天下午三点").Title.Contains("交材料") && voice.Pending && !voice.NeedsTime &&
                !Directory.Exists(dir), "fill only the clock then request consent");
            Reply("取消提醒");
            Reply("每周五提醒我开组会");
            check(Reply("上午九点半").Title.Contains("每周五 09:30") && voice.Pending, "retain day and cadence");
            Reply("取消");
            Reply("提醒我每天下午交报告");
            check(Reply("三点").Title.StartsWith("每天 15:00") && voice.Pending, "keep afternoon on second turn");
            Reply("取消");
            Reply("提醒我2098年1月15号交材料");
            check(Reply("下午三点").Title.Contains(new DateTime(2098, 1, 15).ToString("yyyy/M/d") + " 15:00") && voice.Pending, "keep explicit date on second turn");
            Reply("取消");
            Reply("每周五提醒我开组会");
            check(Reply("十分钟后").Title.Contains("不一致") && !voice.Pending, "frequency conflict handled locally");
            Reply("每周五提醒我开组会");
            check(Reply("周五上午九点").Title.Contains("每周五 09:00") && voice.Pending, "repeat day confirmation");
            Reply("取消");
            foreach (string ambiguous in new[] { "明天八点不要提醒我开会", "明天上午九点别再提醒我了", "明天下午提醒我参加三点的组会",
                "明天提醒我交报告，晚上八点", "提醒我明天八点" })
                check(!Reply(ambiguous).Changed && !voice.Pending && !voice.NeedsTime, "ambiguous or negative reminder " + ambiguous);
            Reply("提醒我喝水");
            check(Reply("十分钟后").Caption.Contains("确认提醒") && voice.Pending, "relative time as second turn");
            Reply("取消");
            Reply("提醒我出门");
            check(Say("明天下午三点的天气怎么样") == null && !voice.NeedsTime, "new subject leaves no pending schedule");
            Reply("提醒我交材料");
            check(voice.Expire(tick + 20000) && Say("明天下午三点") == null && !voice.Pending, "missing time follow-up expires");
            foreach (var invalid in new[] { "每周五提醒我开组会", "每周三25点提醒我交报告", "每月32号九点提醒我还书",
                "每天早上九点和下午六点提醒我签到", "每天早上八点提醒我", "每隔2天晚上八点提醒我喝水", "每天九点提醒我确认完成" })
            {
                Reply(invalid);
                check(!voice.Pending, "unsupported schedule " + invalid);
            }
            Reply("每个工作日九点半提醒我收邮件");
            check(voice.Pending && !Reply("确认执行").Changed && !Reply("确认提醒").Changed && !Directory.Exists(dir),
                "desktop confirmation does not create a recurrence");
            Reply("随手记，附近有家书店");
            check(!Reply("确认提醒").Changed && !voice.Pending, "reminder cannot confirm plain note");
            var proposal = Reply("每天早上八点提醒我喝水");
            check(proposal.Title.Contains("每天 08:00") && proposal.Detail.Contains("首次提醒") &&
                !proposal.Speech.Contains("确认提醒") && !Directory.Exists(dir), "preview frequency and first date");
            check(Reply("确认提醒").Changed && store.Read().Single() is { Repeat.Kind: "daily", Title: "喝水" }, "confirmed repeat");
            var original = store.Read().Single();
            Reply("接下来有什么安排");
            check(Reply("这项完成了").Caption.Contains("确认完成") && voice.Pending && !Reply("取消").Changed &&
                store.Read().Single().Updated == original.Updated, "cancel completion");
            Reply("下一个提醒是什么");
            Reply("完成第一项");
            tick += 20000;
            check(!Reply("确认完成").Changed && !voice.Pending, "completion confirmation timeout");
            Reply("下一项待办");
            Reply("把第一项标为完成");
            check(Reply("确认完成").Changed && !Reply("确认完成").Changed && store.Read().Single() is { Done: false } later &&
                later.Due!.Value.LocalDateTime.Date == original.Due!.Value.LocalDateTime.Date.AddDays(1), "advance exactly one occurrence");
            store.Delete(store.Read().Single());

            var today = DateTime.Today;
            Clip Task(string title, int days, int hours, string source = "速记") =>
                store.Save(ClipLibrary.Draft(title, source) with { Due = new DateTimeOffset(today.AddDays(days).AddHours(hours)), Group = "待办" });
            var a = Task("到前台取件", -2, 15);
            var b = Task("开组会", 0, 10);
            var c = Task("校对摘要", 0, 13);
            Task("明天提交文件", 1, 14);
            Task("不应出声的文件摘要", 0, 18, "文件");
            store.Save(ClipLibrary.Draft("无日期的清单", "速记") with { Group = "待办" });
            store.Save(ClipLibrary.Draft("做完的事", "速记") with { Done = true, Due = a.Due });
            var agenda = Reply("我今天还有哪些待办");
            check(agenda.ClipId == a.Id && agenda.LibraryQuery == ClipAgenda.TodayView && agenda.Speech.Contains("逾期") &&
                agenda.Speech.Contains("第2项") && agenda.Speech.Contains("开组会") && !agenda.Speech.Contains("文件摘要"), "ordered, limited brief");
            check(!Reply("把第四项标为完成").Changed && !voice.Pending, "unspoken ordinal not accepted");
            Reply("今天有哪些安排");
            Reply("第二项已完成");
            store.Save(b with { Title = "组会换时间了" });
            check(!Reply("确认完成").Changed && !store.Read().Single(x => x.Id == b.Id).Done, "stale completion cancelled");
            Reply("今天有什么安排");
            tick += 45001;
            Reply("完成第一项");
            check(!voice.Pending, "selection expired");
            Reply("今天有什么安排");
            Say("今天天气怎么样");
            Reply("完成第一项");
            check(!voice.Pending, "topic change clears ordinals");
            Reply("今天还有什么事");
            var prompt = Reply("把第二项标记为已完成");
            check(prompt.Detail.Contains("组会换时间了") && !prompt.Speech.Contains("确认完成"), "review before changing");
            Task("新插入的更早待办", -3, 13);
            check(Reply("确认完成").Changed && store.Read().Single(x => x.Id == b.Id).Done &&
                !store.Read().Single(x => x.Id == a.Id).Done, "ordinal is bound to id not to current order");
            check(Reply("明天有什么安排").Speech.Contains("明天提交文件"), "tomorrow projection");
            Task("我的银行卡信息", -5, 11);
            Task("隐私测试图", -4, 11, "图片");
            var restricted = Reply("今天待办");
            check(!restricted.ToString().Contains("银行卡") && !restricted.ToString().Contains("隐私测试图"),
                "protected notes and imported content excluded from voice and preview");
            check(!Reply("完成第一项").Changed && !voice.Pending, "do not complete a hidden title by voice");

            var planned = new DateTimeOffset(new DateTime(2028, 4, 12, 9, 0, 0));
            var series = ClipLibrary.Draft("每日简报", "速记") with { Due = planned, Repeat = new("daily") };
            var morning = planned.AddDays(1).AddHours(-1);
            check(ClipAgenda.Today([series], morning).Single().Due == planned.AddDays(1) &&
                ClipAgenda.Tomorrow([series], morning).Single().Due == planned.AddDays(2) &&
                ClipAgenda.Upcoming([series], morning).Single().Due == planned.AddDays(1) && series.Due == planned, "day-specific repeat");
            var folder = Path.Combine(temp.FullName, "alerts");
            var recurring = new ClipLibrary(folder).Save(series);
            var alarm = new ClipReminders(folder);
            check(alarm.CountDue(planned.AddSeconds(-1)) == 0 && alarm.CountDue(planned) == 1 &&
                alarm.FirstAlertId == recurring.Id, "first matching alert selected");
            alarm.Dismiss(planned, true, 30);
            alarm = new(folder);
            check(alarm.CountDue(planned.AddMinutes(29)) == 0 && alarm.CountDue(planned.AddMinutes(30)) == 1, "voice snooze persists");
            alarm.Dismiss(planned.AddMinutes(30), false);
            check(alarm.CountDue(planned.AddDays(1).AddMinutes(-1)) == 0 && alarm.CountDue(planned.AddDays(1)) == 1,
                "no manual completion required for next reminder");
            alarm.Dismiss(planned.AddDays(1), false);
            check(new ClipReminders(folder).CountDue(planned.AddDays(730)) == 1, "missed years collapse to one alert");
        }
        finally { temp.Delete(true); }
    }
}
