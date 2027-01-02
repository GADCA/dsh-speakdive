namespace VoiceWake;

/// <summary>Run under --selftest-ui with sample activities. No audio, clipboard access or desktop actions.</summary>
internal static class TasksUiSelfTest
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
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Activity UI: " + label);
        }
        var desk = new ConversationDesk();
        desk.Open();
        int confirmations = 0, spoken = 0;
        using var form = new TasksForm(desk,
            () => { confirmations++; desk.Decline(); },
            () => desk.Cancelled("已停止"), desk.ClearWaiting, desk.LookupTitles.Clear, () => spoken++)
        { Opacity = 0, ShowInTaskbar = false };
        form.Show();
        Application.DoEvents();
        var buttons = Children(form).OfType<LibraryAction>().ToArray();
        var detail = Children(form).OfType<RichTextBox>().Single();
        LibraryAction Action(string name) => buttons.Single(b => b.Text.StartsWith(name, StringComparison.Ordinal));
        void Refresh() { form.RefreshTasks(); Application.DoEvents(); }
        Check(!detail.Visible && buttons.All(b => !b.Visible), "empty state");
        desk.AnswerLookup("杭州天气", new() { text = "多云，傍晚可能有阵雨。", SourceNote = WeatherService.Attribution });
        Refresh();
        Check(detail.Visible && detail.ReadOnly && !detail.DetectUrls && !detail.Text.Contains("https://") &&
            !desk.LastResult.Contains("https://") && form.CopyText.Contains(WeatherService.Attribution) &&
            Children(form).OfType<LinkLabel>().Any(c => c.Visible) &&
            Action("复制").Visible && !Action("确认执行").Visible && !Action("停止查询").Visible,
            "copyable results without idle controls");
        Action("朗读最新结果").PerformClick();
        Check(spoken == 1 && !desk.Busy && desk.Proposal == null, "read latest without resubmitting the original request");
        detail.Select(detail.Text.IndexOf("多云", StringComparison.Ordinal), 2);
        desk.LookupTitles.AddRange(["上海天气", "北京天气"]);
        Refresh();
        Check(detail.SelectedText == "多云" && detail.Text.Contains("上海天气") &&
            detail.Text.Contains("北京天气") && !detail.Text.Contains("后台") &&
            Action("停止全部查询").Visible && !Action("确认执行").Visible,
            "parallel searches preserve selection and do not ask for permission");

        desk.Started("整理文档");
        desk.Suggest("打开日历", 1);
        desk.Confirm(2);
        desk.Suggest("切到记事本", 3);
        form.Size = form.MinimumSize;
        Refresh();
        var confirm = Action("确认执行");
        Check(confirm.Visible && !Action("朗读最新结果").Visible && detail.Text.StartsWith("待确认", StringComparison.Ordinal) &&
            Action("停止并清空").Visible && Action("清空队列").Visible, "can review new activity");
        var bounds = buttons.Where(b => b.Visible).Select(b => form.RectangleToClient(b.RectangleToScreen(b.ClientRectangle))).ToArray();
        Check(bounds.All(b => form.ClientRectangle.Contains(b)) &&
            bounds.SelectMany((r, i) => bounds.Skip(i + 1).Select(s => r.IntersectsWith(s))).All(overlap => !overlap),
            "controls fit at minimum size");

        desk.Suggest("切到记事本", 4);
        confirm.PerformClick();
        Check(confirmations == 0, "old approval with identical text rejected");
        Action("停止全部查询").PerformClick();
        Check(!desk.Searching && desk.Busy && desk.Waiting == 1, "stopping searches keeps desktop work");
        confirm.PerformClick();
        Check(confirmations == 1 && desk.Proposal == null && !confirm.Visible, "fresh consent only once");
        Action("清空队列").PerformClick();
        Check(desk.Busy && desk.Waiting == 0, "clear queue only");
        Action("停止操作").PerformClick();
        Check(!desk.Busy && !Action("停止操作").Visible, "stop active work");
        desk.LookupTitles.Add("明天天气");
        Refresh();
        form.Close();
        Check(desk.Searching, "closing never stops a lookup");
        Console.WriteLine("Activity UI: parallel lookups, selection, consent, queue controls and compact layout passed.");
    }
}
