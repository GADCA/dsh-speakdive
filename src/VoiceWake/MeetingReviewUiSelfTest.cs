namespace VoiceWake;

// Synthetic notes only. Exercise the copy payload without touching the clipboard.
internal static class MeetingReviewUiSelfTest
{
    internal static void Run()
    {
        static void Check(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException("整理笔记界面自检失败：" + step);
        }
        static Panel Sheet(Form form) => form.Controls.OfType<Panel>().Single(c => c.AutoScroll);
        static LibraryAction Apply(Form form) => form.Controls.OfType<LibraryAction>().Single(c => c.Style == ActionStyle.Primary);
        static TextBox Field(Form form, string name) => form.Controls.OfType<Panel>()
            .SelectMany(p => p.Controls.OfType<TextBox>()).Single(c => c.AccessibleName == name);

        var note = ClipLibrary.Draft("决定：本轮实验统一使用相同的采样周期。\n结论：组会演示先展示轨迹，再解释误差。\n" +
            "小林负责明天下午三点前补齐对比图；我来整理实验记录。\n待办：周五上午十点把新版报告发给导师。", "速记", "", "组会纪要与下周计划");
        var attempts = new List<MeetingPoint[]>();
        string? Commit(MeetingPoint[] points)
        {
            attempts.Add(points);
            return attempts.Count == 1 ? "暂时无法保存" : null;
        }

        using (var form = new MeetingReviewForm(note, p => p.Title.Contains("导师"), Commit) { Opacity = 0 })
        {
            form.Show();
            var rows = Sheet(form).Controls.OfType<MeetingReviewRow>().ToArray();
            var action = rows.Single(r => r.Point.Owner == "小林");
            var existing = rows.Single(r => r.Exists);
            Check(rows.Count(r => r.Decision) == 2 && rows.Length == 5 && rows.All(r => !r.Chosen) &&
                !Apply(form).Enabled && !form.Minutes().Contains("待办"), "结论可单独复制，待办默认不选");
            Check(!existing.Controls.OfType<CheckBox>().Single().Enabled, "已添加的待办不可重复勾选");
            action.Chosen = true;
            var minutes = form.Minutes();
            Check(Apply(form).Enabled && minutes.Contains("小林") && minutes.Contains("补齐对比图") &&
                !minutes.Contains("导师") && !minutes.Contains("整理实验记录"), "只包含已选项");
            Apply(form).PerformClick();
            Check(attempts.Count == 1 && form.Visible && action.Chosen && Apply(form).Enabled, "保存失败保留选择");
            Apply(form).PerformClick();
            Check(attempts.Count == 2 && attempts.All(a => a.Length == 1 && a[0] == action.Point) && !form.Visible,
                "重试只提交已勾选的事项");
        }

        var old = note with { Created = DateTimeOffset.Now.AddDays(-10) };
        using (var form = new MeetingReviewForm(old, _ => false, Commit) { Opacity = 0 })
        {
            form.Show();
            var late = Sheet(form).Controls.OfType<MeetingReviewRow>().Single(r => r.Point.Owner == "小林");
            late.Chosen = true;
            Apply(form).PerformClick();
            Check(late.Point.Due < DateTimeOffset.Now && !Apply(form).Enabled && attempts.Count == 2,
                "按原记录日期推算，过期项阻止提交");
            using var edit = new MeetingReviewEdit(late.Point, old.Created) { Opacity = 0 };
            edit.Show();
            Field(edit, "待办内容").Text = "更新对比图";
            Apply(edit).PerformClick();
            Check(edit.Visible && edit.Result == null, "不能忽略过期时间");
            edit.Controls.OfType<LibraryAction>().Single(b => b.Text == "移除时间").PerformClick();
            Apply(edit).PerformClick();
            Check(edit.Result is { Title: "更新对比图", Due: null } && edit.Result.Quote == late.Point.Quote,
                "修改标题和移除时间保留原文");
            late.SetPoint(edit.Result!, false);
            late.Chosen = false;
            late.Chosen = true;
            Check(Apply(form).Enabled && form.Minutes().Contains("更新对比图"), "核实时采用手工改动");
        }

        using (var edit = new MeetingReviewEdit(new MeetingPoint("", ""), note.Created) { Opacity = 0 })
        {
            edit.Show();
            Field(edit, "待办内容").Text = "核对实验数据";
            edit.Controls.OfType<LibraryAction>().Single(b => b.Text == "明天").PerformClick();
            Apply(edit).PerformClick();
            Check(edit.Result == null, "不自动猜测未填写的时间");
            Field(edit, "时间").Text = "14:25";
            Apply(edit).PerformClick();
            Check(edit.Result is { Quote: "", Due: { Hour: 14, Minute: 25 } whenDue } &&
                whenDue.Date == DateTime.Today.AddDays(1), "手动添加待办");
        }

        using (var calendar = new MeetingReviewEdit(null, note.Created) { Opacity = 0 })
        {
            calendar.Show();
            Field(calendar, "日期").Text = "2027-02-29";
            Apply(calendar).PerformClick();
            Check(calendar.Visible, "拒绝无效参考日");
            Field(calendar, "日期").Text = "2028-02-29";
            Apply(calendar).PerformClick();
            Check(calendar.Reference.Date == new DateTime(2028, 2, 29), "接受有效参考日");
        }

        var many = string.Join("\n", Enumerable.Range(1, 28).Select(i => $"待办：核对第{i}批实验数据。"));
        using (var form = new MeetingReviewForm(note with { Text = many }, _ => false, Commit) { Opacity = 0 })
        {
            form.Show();
            var sheet = Sheet(form);
            var last = sheet.Controls.OfType<MeetingReviewRow>().Last();
            sheet.ScrollControlIntoView(last);
            Check(sheet.AutoScrollPosition.Y < 0 && last.Bottom <= sheet.ClientSize.Height &&
                !sheet.HorizontalScroll.Visible && Apply(form).Top > sheet.Bottom, "长列表可完整滚动，操作栏保持可见");
        }
        Console.WriteLine("Meeting review UI passed.");
    }
}
