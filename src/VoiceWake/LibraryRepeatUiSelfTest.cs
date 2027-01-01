using System.Globalization;

namespace VoiceWake;

internal static class LibraryRepeatUiSelfTest
{
    internal static void Run()
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("重复提醒界面自检失败：" + name);
        }
        static LibraryAction Due(LibraryEditor editor) =>
            editor.Controls.OfType<LibraryAction>().Single(c => c.AccessibleName == "到期时间");
        static LibrarySchedule Panel(LibraryEditor editor) => editor.Controls.OfType<LibrarySchedule>().Single();
        static void Click(LibrarySchedule panel, string name) =>
            panel.Controls.OfType<LibraryAction>().Single(c => c.Text == name).PerformClick();
        static TextBox Field(LibrarySchedule panel, string name) =>
            panel.Controls.OfType<TextBox>().Single(c => c.AccessibleName == name);

        var folder = Directory.CreateTempSubdirectory("SpeakDive-RepeatUi-");
        try
        {
            var store = new ClipLibrary(folder.FullName);
            using (var editor = new LibraryEditor(store, ClipLibrary.Draft("", "速记")) { Opacity = 0 })
            {
                editor.Show();
                var body = editor.Controls.OfType<LibraryViewport>().Single().Controls.OfType<TextBox>().Single();
                body.Text = "每周三下午三点提醒我开组会";
                var panel = Panel(editor);
                Check(!editor.SaveDraft() && panel.Visible && Due(editor).Text.Contains("每周三") &&
                    store.Read().Length == 0, "快速保存前核对自动识别的重复规则");
                Check(!editor.SaveDraft() && panel.Visible && store.Read().Length == 0, "再次保存不能跳过确认");
                Click(panel, "取消");
                Check(!panel.Visible && !editor.SaveDraft() && panel.Visible && store.Read().Length == 0, "取消不等于确认");
                Click(panel, "确认");
                Check(!panel.Visible && editor.SaveDraft() &&
                    editor.Saved is { Repeat: { Kind: "weekly", Day: 3 }, Due: { Hour: 15 } }, "保存每周三");
            }

            using (var editor = new LibraryEditor(store, store.Read().Single()) { Opacity = 0 })
            {
                editor.Show();
                Due(editor).PerformClick();
                var panel = Panel(editor);
                Click(panel, "工作日");
                var sat = DateTime.Today.AddDays(7 - (int)DateTime.Today.DayOfWeek + 6);
                Field(panel, "日期").Text = sat.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                Check(!panel.Apply(), "周末不能作为工作日首期");
                Click(panel, "下周一");
                Check(panel.Apply() && Due(editor).Text.Contains("工作日"), "工作日生效");
                Due(editor).PerformClick();
                Click(Panel(editor), "不重复");
                Check(panel.Apply() && editor.SaveDraft() && editor.Saved is { Repeat: null, Due: not null },
                    "关闭重复保留到期时间");
            }

            using (var editor = new LibraryEditor(store, ClipLibrary.Draft("每天九点提醒我浇花", "速记")) { Opacity = 0 })
            {
                editor.Show();
                Due(editor).PerformClick();
                var panel = Panel(editor);
                Field(panel, "日期").Text = "2000-01-01";
                Check(!panel.Apply(), "过去的日期不能创建提醒");
                Click(panel, "移除");
                Check(editor.SaveDraft() && editor.Saved is { Repeat: null, Due: null }, "移除后不重新识别");
            }

            int year = DateTime.Today.Year + 1;
            var feb = new DateTimeOffset(new DateTime(year, 2, DateTime.DaysInMonth(year, 2), 10, 0, 0));
            var item = store.Save(ClipLibrary.Draft("月底核对发票", "速记") with { Due = feb, Repeat = new("monthly", 31) });
            using (var editor = new LibraryEditor(store, item) { Opacity = 0 })
            {
                editor.Show();
                Due(editor).PerformClick();
                var panel = Panel(editor);
                Field(panel, "时间").Text = "16:45";
                Check(panel.Apply() && editor.SaveDraft() && editor.Saved is { Repeat: { Day: 31 }, Due: { Hour: 16 } },
                    "在短月修改时刻保留每月31日");
            }
            Console.WriteLine("Repeat UI: review, cancellation, weekdays, removal and month-end edits passed.");
        }
        finally { folder.Delete(true); }
    }
}
