namespace VoiceWake;

internal static class MeetingWorkflowSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        // The reminder ledger lives one level above its library, so give the
        // whole test an isolated parent directory, including first startup.
        var temp = Directory.CreateTempSubdirectory("SpeakDive-Meetings-");
        try
        {
            Notes(Path.Combine(temp.FullName, "library"), check);
            Reminders(Path.Combine(temp.FullName, "alerts"), check);
        }
        finally { temp.Delete(true); }
    }

    private static void Notes(string dir, Action<bool, string> check)
    {
        var library = new ClipLibrary(dir);
        var voice = new ClipConversation(library);
        long tick = 0;
        LibraryCommand? Say(string text) => voice.Handle(text, ++tick)?.Command;
        check(Say("帮我打开会议笔记") == LibraryCommand.Meeting && Say("开始会议转写") == LibraryCommand.Meeting &&
            Say("记录这次会议") == LibraryCommand.Meeting, "meeting capture commands");
        check(Say("会前准备") == LibraryCommand.Prepare && Say("准备一下下一场会议") == LibraryCommand.Prepare,
            "preview the upcoming meeting");
        check(Say("提取屏幕上的行动项") == LibraryCommand.ScreenReview && Say("整理一下这段会议纪要") == LibraryCommand.ScreenReview &&
            Say("截图收藏") == LibraryCommand.Screen, "screen review and screen save stay separate");
        foreach (var other in new[] { "不要记录这次会议", "会议纪要怎么写", "他说打开会议笔记", "谁来准备下一场会议", "提取屏幕上的验证码" })
            check(Say(other) is not (LibraryCommand.Meeting or LibraryCommand.Prepare or LibraryCommand.ScreenReview), "ignore " + other);
        check(!voice.Pending && !library.EarlyMeetings && library.Read().Length == 0 && !Directory.Exists(dir),
            "voice navigation and reading defaults do not create files");

        const string transcript = "内部讨论只留在原文。\n小林负责整理资料，李明负责校对附件。";
        var source = library.Save(ClipLibrary.Draft(transcript, "文件", "原始记录.txt", "星桥组会纪要") with { Group = "工作", Tags = ["会议"] });
        var now = DateTimeOffset.Now;
        var picks = MeetingNotes.Analyze(source.Text, now).Actions;
        var first = picks[0] with { Due = now.AddDays(1) };
        var second = picks[1];
        var manual = new MeetingPoint("预订场地", "");
        check(picks.Length == 2 && library.Read().Length == 1 && library.IsCurrent(source), "review does not commit tasks");

        void Reject(string reason, Clip original, params MeetingPoint[] selection)
        {
            var before = library.ReadFresh().Select(c => (c.Id, c.Updated)).ToArray();
            bool rejected = false;
            try { library.AddActions(original, selection); }
            catch (InvalidOperationException) { rejected = true; }
            check(rejected && library.ReadFresh().Select(c => (c.Id, c.Updated)).SequenceEqual(before) &&
                !Directory.EnumerateFiles(dir, "*.tmp").Any(), "reject whole batch " + reason);
        }
        Reject("empty selection", source);
        Reject("same quote selected twice", source, first, first with { Title = "另一条标题" });
        Reject("expired reminder", source, first, second with { Due = now.AddHours(-1) });
        Reject("missing evidence", source, first, second with { Quote = "没有这句" });
        Reject("invalid owner", source, first, second with { Owner = "名字\n第二行" });
        Reject("altered in-memory source", source with { Text = transcript + "内容变化" }, first);

        var saved = library.AddActions(source, [first, second, manual]);
        var reopened = new ClipLibrary(dir);
        var all = reopened.ReadFresh();
        var task = all.Single(c => c.Id == saved[0].Id);
        check(all.Length == 4 && reopened.SkippedCount == 0 && reopened.IsCurrent(source) &&
            task.Group == "待办" && task.Title == first.Title && task.Due == first.Due && task.Text.Contains("小林") &&
            task.Link?.SourceId == source.Id && task.Link.Excerpt(source) == first.Quote, "roundtrip task and exact evidence");
        check(saved.All(c => !c.Text.Contains("内部讨论") && !c.Origin.Contains(source.Origin)) &&
            reopened.ReadScheduled(now).Single().Id == task.Id, "only selected details and scheduled tasks");
        check(saved[2].Link is { Length: 0 } link && link.Excerpt(source) == "" && saved[2].Due == null,
            "manual item needs no invented quote or time");
        Reject("persisted quote already linked", source, first with { Title = "改名后再次添加", Due = null });
        Reject("duplicate manual task", source, manual);
        Reject("nested task", task, new MeetingPoint("后续", ""));
        var unrelated = library.Save(ClipLibrary.Draft("其他组的内容", "速记", title: "其他组会纪要") with { Tags = ["会议"] });
        Reject("duplicate across notes", unrelated, manual);

        library.Save(saved[1] with { Done = true });
        var tagged = library.Save(ClipLibrary.Draft("本期版本差异", "速记") with { Tags = ["星桥项目"] });
        library.Save(ClipLibrary.Draft("无关的项目预算", "速记"));
        var meeting = library.Save(ClipLibrary.Draft("星桥组会", "速记") with { Due = now.AddHours(1), Tags = ["会议", "星桥项目", "项目"] });
        foreach (string name in new[] { "准备组会演示", "预订会议室", "取消组会", "开会后整理纪要", "交快递" })
            library.Save(ClipLibrary.Draft(name, "速记") with { Due = now.AddMinutes(10) });
        var later = library.Save(ClipLibrary.Draft("项目评审会", "速记") with { Due = now.AddHours(2) });
        var read = reopened.Read();
        check(MeetingPlan.Next(read, now)?.Id == meeting.Id && MeetingPlan.Next(read, now.AddMinutes(61))?.Id == later.Id &&
            MeetingPlan.Next(read, now.AddDays(2)) == null, "next actual meeting only");
        var related = MeetingPlan.Related(meeting, read);
        check(related.Select(c => c.Id).Take(3).SequenceEqual([meeting.Id, task.Id, saved[2].Id]) &&
            related.Length == 5 && related.Any(c => c.Id == source.Id) && related.Any(c => c.Id == tagged.Id),
            "match title and project tag, show only unfinished linked tasks");

        var updated = library.Save(source with { Text = source.Text.Replace("整理资料", "整理报告") });
        Reject("superseded note", source, new MeetingPoint("补充记录", ""));
        check(!reopened.IsCurrent(source) && task.Link?.Excerpt(updated) == "" && task.Link?.Excerpt(unrelated) == "",
            "do not highlight a wrong or same-length replacement");
        library.Delete(updated);
        check(reopened.ReadFresh().Any(c => c.Id == task.Id) && !MeetingPlan.Related(meeting, reopened.Read()).Any(c => c.Id == task.Id),
            "source deletion preserves task without presenting unrelated evidence");
    }

    private static void Reminders(string dir, Action<bool, string> check)
    {
        var library = new ClipLibrary(dir);
        var due = new DateTimeOffset(new DateTime(2027, 1, 4, 13, 0, 0));
        var early = due.AddMinutes(-15);
        var meeting = library.Save(ClipLibrary.Draft("星桥评审会", "速记") with { Due = due, Repeat = new ClipRepeat("daily") });
        var alarm = new ClipReminders(dir);
        check(!library.EarlyMeetings && alarm.CountDue(early) == 0 && alarm.Ahead == null, "no previews by default");
        library.EarlyMeetings = true;
        check(new ClipLibrary(dir).EarlyMeetings && alarm.CountDue(early.AddSeconds(-1)) == 0 && alarm.Ahead == null,
            "persist local opt-in and respect the preview window");
        check(alarm.CountDue(early) == 0 && alarm.Ahead?.Id == meeting.Id && alarm.FirstAlertId == null,
            "preview at 15 minutes does not count as due");
        alarm.MarkAhead();
        alarm = new ClipReminders(dir);
        check(alarm.CountDue(early.AddMinutes(1)) == 0 && alarm.Ahead == null, "preview stays dismissed after restart");
        check(alarm.CountDue(due) == 1 && alarm.FirstAlertId == meeting.Id && alarm.Ahead == null, "meeting still alerts on time");
        alarm.Dismiss(due, false);
        alarm = new ClipReminders(dir);
        check(alarm.CountDue(early.AddDays(1)) == 0 && alarm.Ahead?.Due == due.AddDays(1),
            "a recurring meeting gets a new preview for the next occurrence");
        library.EarlyMeetings = false;
        check(!new ClipLibrary(dir).EarlyMeetings && alarm.CountDue(early.AddDays(1)) == 0 && alarm.Ahead == null &&
            alarm.CountDue(due.AddDays(1)) == 1, "disabling previews leaves normal reminders in place");
    }
}
