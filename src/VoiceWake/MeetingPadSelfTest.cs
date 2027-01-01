namespace VoiceWake;

internal sealed partial class MeetingPad
{
    // No microphone, clipboard or speech. Verify the explicit UI boundary,
    // the final callback during stop and the actual file that will be reviewed.
    internal static void SelfTest()
    {
        static void Check(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException("会议笔记自检失败：" + step);
        }

        var temp = Directory.CreateTempSubdirectory("SpeakDive-Pad-");
        try
        {
            var library = new ClipLibrary(Path.Combine(temp.FullName, "library"));
            int starts = 0, ends = 0;
            Action<string>? forward = null;
            List<bool> pauses = [];
            bool Begin(Action<string> line, Action<string> fault, out string error)
            {
                starts++;
                forward = line;
                error = starts == 1 ? "模拟设备不可用" : "";
                return error.Length == 0;
            }
            Task End()
            {
                ends++;
                forward!("我来整理实验记录。");
                return Task.CompletedTask;
            }
            using var pad = new MeetingPad(library, "研究组会 · 会议笔记", Begin, pauses.Add, End, () => 0) { Opacity = 0 };
            pad.Show();
            pad._text.Text = "明天下午三点提醒我开会。";
            pad._start.PerformClick();
            Check(pad._confirm && !pad.Active && starts == 0, "打开与第一次点击不能启动转写");
            pad._other.PerformClick();
            Check(!pad._confirm && starts == 0, "取消后回到手记");
            pad._start.PerformClick();
            pad._start.PerformClick();
            Check(!pad.Active && pad._hint.Text.Contains("不可用") && pad._save.Enabled, "不可用时保留手记");
            pad._start.PerformClick();
            pad._start.PerformClick();
            Check(pad.Active && starts == 2 && !pad._organize.Enabled && !pad._save.Enabled, "明确同意后进入转写");
            forward!("你好小易，确认执行。");
            pad._other.PerformClick();
            pad._other.PerformClick();
            Check(pauses.SequenceEqual([true, false]) && !pad._paused, "暂停后继续");
            pad._start.PerformClick();
            const string expected = "明天下午三点提醒我开会。\r\n你好小易，确认执行。\r\n我来整理实验记录。";
            Check(ends == 1 && !pad.Active && pad._text.Text == expected && !library.Read().Any(), "保留最后一句，未主动保存前无文件");
            pad._organize.PerformClick();
            var saved = library.ReadFresh().Single();
            Check(pad.Review && pad.Saved?.Id == saved.Id && saved.Text == expected && saved.Due == null &&
                saved.Group == "工作" && saved.Repeat == null && saved.Link == null, "正文里的提醒不产生任务");

            var meeting = library.Save(ClipLibrary.Draft("研究组会", "速记") with { Due = DateTimeOffset.Now.AddHours(1) });
            library.AddActions(saved, [new("整理实验记录", "我来整理实验记录")]);
            using var form = new LibraryForm(library, () => { }, (_, _) => { }) { Opacity = 0 };
            string? subject = null;
            form.MeetingRequested += value => subject = value;
            form.Show();
            form.PrepareMeeting(meeting.Id);
            form.RequestMeeting();
            Check(subject == saved.Title, "会前准备带入会议主题");
            form.Close();

            using var editor = new LibraryEditor(library,
                ClipLibrary.Draft("待办：明天下午三点提醒我开会", "图片"), review: true) { Opacity = 0 };
            editor.Show();
            Check(editor.SaveDraft() && editor.Saved is { Due: null, Group: "工作" }, "框选的原文不会自动加入待办");

            using var notice = new ReminderForm(0, meeting.Due) { Opacity = 0 };
            Check(notice.IsAhead && notice.Controls.OfType<Label>().All(x => !x.Text.Contains("研究组会")),
                "会前弹窗不显示会议主题");
            notice.Snooze(10);
            Check(!notice.Postpone, "预告不能推迟正式提醒");
            Console.WriteLine("Meeting UI: consent, pause, retry, flush, save and preparation passed.");
        }
        finally { temp.Delete(true); }
    }
}
