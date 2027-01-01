namespace VoiceWake;

/// <summary>No real clipboard, network, memory or tray access. Exercise both the native
/// controls and the round trip to a throwaway local library.</summary>
internal static class LibraryUiSelfTest
{
    private static IEnumerable<Control> Children(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in Children(child)) yield return nested;
        }
    }

    internal static void Run()
    {
        static void Check(bool result, string step)
        {
            if (!result) throw new InvalidOperationException("随手记界面自检失败：" + step);
        }

        var root = Directory.CreateTempSubdirectory("SpeakDive-ClipUi-");
        try
        {
            var store = new ClipLibrary(root.FullName);
            bool memory = false;
            Clip? promote = null;
            Clip[] scope = [];
            string prompt = "";
            using var window = new LibraryForm(store, () => memory = true, (items, q) => { scope = items; prompt = q; })
            { Opacity = 0, ShowInTaskbar = false, Promote = clip => promote = clip };
            int captures = 0;
            window.CaptureRequested += () => captures++;
            window.Show();
            Application.DoEvents();
            var list = Children(window).OfType<LibraryList>().Single();
            Button Action(string text) => Children(window).OfType<Button>().Single(x => x.Text == text || x.AccessibleName == text);
            Check(list.Current == null && !Action("问收藏").Enabled && !window.Busy, "空收藏");
            Action("截图").PerformClick();
            Check(captures == 1 && store.Read().Length == 0 && window.FormBorderStyle == FormBorderStyle.None, "截图入口只请求截取");
            var key = typeof(LibraryForm).GetMethod("ProcessCmdKey",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var shortcut = Keys.Control | Keys.Shift | Keys.S;
            Check(key?.Invoke(window, [new Message(), shortcut]) is true && captures == 2, "截图快捷键");
            var trip = store.Save(ClipLibrary.Draft("我把车停在车位 B36。", "语音") with { Tags = ["车库"] });
            var task = store.Save(ClipLibrary.Draft("提醒我明天下午三点参加项目会议。", "速记"));
            window.RefreshLibrary();
            Check(list.Items.Count == 2, "从磁盘刷新");
            Action("出行").PerformClick();
            Check(list.Items.Count == 1 && list.Current?.Id == trip.Id, "智能合集");
            Action("置顶").PerformClick();
            Action("已置顶").PerformClick();
            Check(list.Current?.Pinned == true && store.Read().First().Id == trip.Id, "置顶");
            Action("问收藏").PerformClick();
            Check(scope.Length == 1 && scope[0].Id == trip.Id, "合集提问范围");
            Action("加入个人记忆").PerformClick();
            Action("个人记忆").PerformClick();
            Check(promote?.Id == trip.Id && memory, "个人记忆需要独立操作");
            Action("待办").PerformClick();
            Check(list.Current?.Id == task.Id, "待办筛选");
            Action("标为完成").PerformClick();
            Check(list.Items.Count == 0 && store.Read().Single(x => x.Id == task.Id).Done, "完成并持久化");
            Action("已完成").PerformClick();
            Check(list.Current?.Id == task.Id && Action("标为未完成").Visible, "已完成列表");
            Action("标为未完成").PerformClick();
            Check(list.Items.Count == 0 && !store.Read().Single(x => x.Id == task.Id).Done, "撤销完成");
            Action("全部收藏").PerformClick();
            var search = Children(window).OfType<TextBox>().Single(c => c.AccessibleName == "搜索收藏");
            Action("查找标签 车库").PerformClick();
            Check(list.Items.Count == 1 && list.Current?.Id == trip.Id && search.Text == "#车库", "标签精确筛选");
            Action("清空搜索").PerformClick();
            search.Text = "项目会议";
            Action("问收藏").PerformClick();
            Check(prompt == search.Text && scope.Length == 1 && scope[0].Id == task.Id, "仅向搜索结果提问");
            Action("问这条").PerformClick();
            Check(prompt == "" && scope.Length == 1 && scope[0].Id == task.Id, "仅向单条提问");
            Action("清空搜索").PerformClick();
            Check(list.Items.Count == 2, "清空搜索");

            using (var editor = new LibraryEditor(store, ClipImport.FromText("测试草稿")) { Opacity = 0 })
            {
                editor.Show();
                Application.DoEvents();
                var due = Children(editor).OfType<LibraryAction>().Single(c => c.AccessibleName == "到期时间");
                Check(editor.FormBorderStyle == FormBorderStyle.None && due.Text == "到期时间", "无截止时间不主动添加到期提醒");
                var group = Children(editor).OfType<LibraryAction>().Single(c => c.AccessibleName == "合集");
                group.PerformClick();
                Children(editor).OfType<LibraryAction>().Single(c => c.Text == "出行").PerformClick();
                Check(group.Text == "出行", "更改合集");
                due.PerformClick();
                var schedule = Children(editor).OfType<LibrarySchedule>().Single();
                var date = Children(schedule).OfType<TextBox>().Single(c => c.AccessibleName == "日期");
                var time = Children(schedule).OfType<TextBox>().Single(c => c.AccessibleName == "时间");
                date.Text = "2032-02-30";
                Check(schedule.Visible && !schedule.Apply(), "拒绝无效到期时间");
                date.Text = "2032-02-29";
                time.Text = "19:30";
                Check(schedule.Apply() && !schedule.Visible && due.Text.EndsWith("19:30"), "应用手动日期与时间");
                due.PerformClick();
                Children(schedule).OfType<Button>().Single(c => c.Text == "移除").PerformClick();
                Check(due.Text == "到期时间" && !schedule.Visible, "移除到期时间");
                editor.Close();
            }
            Check(store.Read().Length == 2, "未经确认不写入");
            using (var editor = new LibraryEditor(store, ClipLibrary.Draft("", "速记")) { Opacity = 0 })
            {
                editor.Show();
                Application.DoEvents();
                var fields = Children(editor).OfType<TextBox>();
                fields.Single(x => x.AccessibleName == "标题").Text = "组会安排";
                fields.Single(x => x.AccessibleName == "正文").Text = "明天上午九点参加组会";
                fields.Single(x => x.AccessibleName == "标签").Text = "周会，内部";
                Check(editor.SaveDraft() && editor.Saved is { Title: "组会安排", Group: "待办", Due: not null } saved
                    && saved.Tags.SequenceEqual(["周会", "内部"]), "保留手动修改和自动推荐");
            }
            Check(store.Read().Length == 3, "保存草稿");
            using (var editor = new LibraryEditor(store, store.Read().Single(x => x.Id == trip.Id)) { Opacity = 0 })
            {
                editor.Show();
                Application.DoEvents();
                Children(editor).OfType<TextBox>().Single(x => x.AccessibleName == "标签").Clear();
                Check(editor.SaveDraft() && editor.Saved is { Pinned: true, Due: null, Tags.Length: 0 } changed
                    && changed.Id == trip.Id && changed.Source == trip.Source, "修改保留来源、置顶和原编号，可清空标签");
            }
            var today = DateTime.Today;
            DateTimeOffset At(int days) => new(today.AddDays(days).AddHours(11));
            var missed = store.Save(ClipLibrary.Draft("归还图书", "速记") with { Due = At(-1) });
            var routine = store.Save(ClipLibrary.Draft("午间散步", "语音") with { Due = At(0), Repeat = new("daily") });
            store.Save(ClipLibrary.Draft("已处理的邮件", "速记") with { Due = At(0), Done = true });
            store.Save(ClipLibrary.Draft("未定时间", "速记") with { Group = "待办" });
            window.RefreshLibrary();
            Action("今天").PerformClick();
            Action("问收藏").PerformClick();
            Check(scope.Select(c => c.Id).SequenceEqual([missed.Id, routine.Id]) && list.AccessibleName == "日程列表",
                "今天只显示逾期和今日待办，按到期时间排序");
            list.SelectedIndex = 1;
            Action("完成本次").PerformClick();
            var next = store.Read().Single(c => c.Id == routine.Id);
            Check(next.Due == At(1) && !next.Done && list.Items.Count == 1 && Action("撤销").Visible, "只完成本次");
            Action("撤销").PerformClick();
            Check(list.Current?.Id == routine.Id && list.Current.Due == At(0) && !Action("撤销").Visible, "撤销恢复原日期");
            Action("查看明天").PerformClick();
            var tomorrow = Enumerable.Range(0, list.Items.Count).Single(i =>
                list.Items[i]!.ToString()!.Contains("午间散步", StringComparison.Ordinal));
            list.SelectedIndex = tomorrow;
            Check(list.Current?.Due == At(1), "明天预览下一期");
            Action("置顶").PerformClick();
            Check(store.Read().Single(c => c.Id == routine.Id) is { Pinned: true } pinned && pinned.Due == At(0),
                "置顶预览不改变提醒日期");
            Action("查看当前").PerformClick();
            Check(list.Current?.Id == routine.Id && list.Current.Due == At(0), "不能通过预览跳过今天");
            Action("今天").PerformClick();
            Action("查看明天").PerformClick();
            Action("回到今天").PerformClick();
            Check(list.Current?.Id == missed.Id, "回到今天");
            Action("标为完成").PerformClick();
            list.Focus();
            Check(key?.Invoke(window, [new Message(), Keys.Control | Keys.Z]) is true && list.Current?.Id == missed.Id, "快捷键撤销完成");
            Action("标为完成").PerformClick();
            var edited = store.Read().Single(c => c.Id == missed.Id);
            store.Save(edited with { Title = "用户随后更改的标题" });
            Action("撤销").PerformClick();
            Check(store.Read().Single(c => c.Id == missed.Id) is { Title: "用户随后更改的标题", Done: true }, "撤销不能覆盖外部修改");
            window.Close();
            Console.WriteLine("Agenda UI: order, preview, completion, undo and concurrent edit passed.");
        }
        finally { root.Delete(true); }
    }
}
