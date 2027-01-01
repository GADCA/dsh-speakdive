using System.Text.Json;

namespace VoiceWake;

internal static class ClipConversationSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var temp = Directory.CreateTempSubdirectory("SpeakDive-Clips-");
        try
        {
            var dir = Path.Combine(temp.FullName, "library");
            var store = new ClipLibrary(dir);
            var voice = new ClipConversation(store);
            long tick = 0;
            ClipTurn? Say(string text) => voice.Handle(text, ++tick);
            foreach (var other in new[] { "打开记事本", "记住，我叫小满", "帮我记一下，以后叫我小满", "查一下今天几度",
                "不要收藏", "收藏夹怎么用", "记一下我喜欢喝花茶", "打开浏览器收藏夹" })
                check(Say(other) == null, "don't intercept " + other);
            check(Say("收藏剪贴板")?.Command == LibraryCommand.Paste && Say("帮我收藏刚才的回复")?.Command == LibraryCommand.LastReply
                && Say("打开知识库")?.Command == LibraryCommand.Open && Say("问收藏，组会时间")?.Query == "组会时间", "library entry points");
            check(Say("帮我记住这个")?.Command == LibraryCommand.Screen &&
                Say("请把这段记下来")?.Command == LibraryCommand.Screen && Say("取消截图")?.Command != LibraryCommand.Screen &&
                Say("不要帮我记住这个")?.Command != LibraryCommand.Screen && Say("记住这个月我喝茶")?.Command != LibraryCommand.Screen,
                "only explicit screen selection requests");
            Say("随手记，密码是测试");
            check(!voice.Pending && !Directory.Exists(dir), "no voice secrets");
            foreach (var prefix in new[] { "你帮我", "麻烦，帮我，", "请你，替我", "帮我，" })
                check(Say(prefix + "随手记一下，我的密码是测试")?.Answer != null && !voice.Pending, "private spoken prefix");
            Say("随手记，车停在B2区18号");
            check(voice.Pending && voice.Expire(tick + 20000) && Say("确认收藏")?.Answer?.Changed == false, "draft expires");
            Say("随手记，车停在B2区18号");
            Say("取消");
            check(!voice.Pending && !Directory.Exists(dir), "explicit cancellation");
            Say("随手记，明天下午三点开组会");
            check(Say("确认收藏")?.Answer?.Changed == true && store.Read().Single().Due?.LocalDateTime.Hour == 15, "voice to due");
            check(Say("我有哪些待办")?.Answer?.Detail.Contains("组会") == true, "voice pending");
            check(Say("我今天收藏了什么")?.Answer?.Detail.Contains("组会") == true, "voice date");
            var now = DateTimeOffset.Now;
            var old = store.Save(ClipLibrary.Draft("取快递", "速记") with { Due = now.AddMinutes(-1) });
            var reminders = new ClipReminders(dir);
            check(reminders.CountDue(now) == 1, "overdue on startup");
            reminders.Dismiss(now, true);
            reminders = new ClipReminders(dir);
            check(reminders.CountDue(now) == 0 && reminders.CountDue(now.AddMinutes(10)) == 1, "snooze and restart");
            reminders.Dismiss(now.AddMinutes(10), false);
            check(new ClipReminders(dir).CountDue(now.AddMinutes(15)) == 0, "no repeat");
            old = store.Save(old with { Due = now.AddSeconds(10) });
            check(reminders.CountDue(now.AddMinutes(1)) == 1, "rescheduled");
            store.Save(old with { Done = true });
            check(reminders.CountDue(now.AddMinutes(1)) == 0, "skip completed");
            store.Save(ClipLibrary.Draft("密码：\n测试会议室门禁 000000", "速记"));
            var restricted = Say("在随手记里找会议室门禁")?.Answer;
            check(restricted?.ClipId != null && !restricted.ToString().Contains("000000"), "sensitive document not read aloud");
            check(Say("我车停哪了")?.Answer?.LibraryQuery != null, "conversational parking lookup");
            check(Say("十分钟后提醒我喝水") != null && voice.Pending, "relative time");
            Say("取消");
            check(Say("明天下午三点提醒我取文件") != null && voice.Pending, "direct reminder");
            Say("取消");
            check(Say("提醒我开会") != null && !voice.Pending, "no made up time");
            check(ClipLibrary.ParseDue("十分钟后提醒我喝水", now) == now.AddMinutes(10), "relative clock");
        }
        finally { temp.Delete(true); }
    }
}

internal sealed partial class LibraryAskForm
{
    internal static void SelfTest()
    {
        static void Verify(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Ask collection: " + label);
        }
        var testDir = Path.Combine(AppPaths.DataDir, "test-library");
        var store = new ClipLibrary(testDir);
        var doc = store.Save(ClipLibrary.Draft("组会讨论了采样周期。", "文件", "private-name.docx"));
        var other = store.Save(ClipLibrary.Draft("另一件无关的事。", "速记"));
        string bridge = Path.Combine(AppPaths.DataDir, "voice-bridge");
        Directory.CreateDirectory(bridge);
        string inbox = Path.Combine(bridge, "knowledge", "inbox");
        string beat = Path.Combine(bridge, "heartbeat.json");
        void Publish(int knowledge) => File.WriteAllBytes(beat, JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 2, duplex = 1, knowledge, instanceId = "clip-test", at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }));
        Publish(0);
        using var ask = new LibraryAskForm(store, [doc, other], "组会") { Opacity = 0 };
        ask.Show();
        Application.DoEvents();
        Verify(ask._send.Enabled && ask._selected.Length == 1 && ask._preview.Visible &&
            ask._cards.Single().Body.Contains(doc.Text) && !Directory.Exists(inbox), "local preview");
        ask.SendOrCancel();
        Verify(ask._client.Active == null && !Directory.Exists(inbox), "old bridge");
        Publish(1);
        MemoryLocation.AllowReferences = false;
        ask.SendOrCancel();
        Verify(!ask._send.Enabled && !Directory.Exists(inbox), "local only");
        MemoryLocation.AllowReferences = true;
        ask.Preview();
        ask.SendOrCancel();
        string file = ask._client.Active ?? throw new InvalidOperationException("No knowledge request");
        using var packet = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(inbox, file)));
        Verify(packet.RootElement.GetProperty("excerpts")[0].GetString() == doc.Text &&
            !packet.RootElement.ToString().Contains("private-name") && !packet.RootElement.ToString().Contains(other.Text), "only excerpts");
        ask.SendOrCancel();
        Verify(!File.Exists(Path.Combine(inbox, file)) && File.Exists(Path.Combine(bridge, "knowledge", "cancel", file)), "cancel");
        ask._question.Text = "组会讨论了什么";
        Verify(!ask._send.Enabled && ask._excerpts.Length == 0, "editing invalidates preview");
        ask.Preview();
        store.Delete(doc);
        ask.SendOrCancel();
        Verify(ask._client.Active == null && ask._status.Text.Contains("移除") && !Directory.EnumerateFiles(inbox).Any(), "stale snapshot");
        ask.Close();
        Publish(1);
        CheckSourceReview(store, inbox, Verify);
        Console.WriteLine("Ask UI: source counts, exclusion, consent changes, re-search, packet and citation order passed.");
    }

    // Exercise the actual card buttons and the isolated test mailbox. The removed
    // source must disappear from the visible numbering and from the same payload.
    private static void CheckSourceReview(ClipLibrary store, string inbox, Action<bool, string> verify)
    {
        var first = store.Save(ClipLibrary.Draft("在南门集合。", "文件", "route-draft.docx"));
        var second = store.Save(ClipLibrary.Draft("密码提示不应外发。", "剪贴板"));
        var third = store.Save(ClipLibrary.Draft("自带头盔。", "速记"));
        var fourth = store.Save(ClipLibrary.Draft("在芦苇湾休息。", "语音"));
        using var ask = new LibraryAskForm(store, [first, second, third, fourth], "") { Opacity = 0 };
        ask.Show();
        Application.DoEvents();

        Button Remove(int ordinal) => ask._cards[ordinal - 1].Controls.OfType<Button>()
            .Single(x => x.AccessibleName == $"移除片段 {ordinal}");
        void CheckCards(bool enabled, params Clip[] expected)
        {
            verify(ask._preview.Visible && ask._cards.Count == expected.Length &&
                ask._preview.Controls.Count == expected.Length && ask._scope.Length == 4 &&
                ask._selected.SequenceEqual(expected) && ask._excerpts.SequenceEqual(expected.Select(c => c.Text)),
                "source scope, order and count");
            verify(ask._send.Visible && ask._send.Enabled == enabled && ask._send.Text.Contains($"{expected.Length} 个片段"),
                "send count and sensitivity");
            for (int i = 0; i < expected.Length; i++)
            {
                var card = ask._cards[i];
                var labels = card.Controls.OfType<Label>().Where(x => x.Visible).Select(x => x.Text).ToArray();
                verify(card.Body == expected[i].Text && labels.Contains(expected[i].Text) &&
                    labels.Contains(expected[i].Title) && labels.Contains((i + 1).ToString()) &&
                    card.Controls.OfType<Button>().Any(x => x.Visible && x.AccessibleName == $"查看原文 {i + 1}") &&
                    Remove(i + 1).Visible == (expected.Length > 1), "source labels and available actions");
            }
        }

        verify(ask._ideas.Visible && !ask._send.Visible && ask._scopeText.Text.Contains("4"), "scope count before search");
        ask._ideas.Controls.OfType<Button>().Single(x => x.Text == "总结要点").PerformClick();
        CheckCards(false, first, second, third);
        Remove(2).PerformClick();
        CheckCards(true, first, third);
        Remove(1).PerformClick();
        CheckCards(true, third);
        MemoryLocation.AllowReferences = false;
        try
        {
            ask._send.PerformClick();
            CheckCards(false, third);
            verify(ask._client.Active == null, "revoking permission preserves source exclusions");
        }
        finally { MemoryLocation.AllowReferences = true; }
        verify(store.IsCurrent(second) && !Directory.EnumerateFiles(inbox).Any(), "remove is local to this preview");
        ask._search.PerformClick();
        CheckCards(false, first, second, third);
        ask._question.Text = "“芦苇湾”";
        verify(ask._cards.Count == 0 && !ask._preview.Visible && !ask._send.Enabled, "clear stale preview");
        ask._search.PerformClick();
        CheckCards(true, fourth);
        ask._question.Text = "“不存在的收藏标题”";
        ask._search.PerformClick();
        verify(ask._status.Visible && !ask._send.Visible && ask._selected.Length == 0 &&
            ask._excerpts.Length == 0 && !Directory.EnumerateFiles(inbox).Any(), "no match remains local");

        ask._question.Text = "总结要点";
        ask._search.PerformClick();
        Remove(2).PerformClick();
        CheckCards(true, first, third);
        ask._send.PerformClick();
        string file = ask._client.Active ?? throw new InvalidOperationException("No reviewed knowledge request");
        string input = Path.Combine(inbox, file);
        using var packet = JsonDocument.Parse(File.ReadAllBytes(input));
        var sent = packet.RootElement.GetProperty("excerpts").EnumerateArray().Select(s => s.GetString());
        verify(sent.SequenceEqual(new[] { first.Text, third.Text }) && !packet.RootElement.ToString().Contains(first.Origin) &&
            !ask._question.Enabled && !ask._search.Enabled && !Remove(1).Visible && !Remove(2).Visible,
            "send only the two reviewed snippets and freeze the source order");
        File.Delete(input);
        string output = Path.Combine(Path.GetDirectoryName(inbox)!, "out");
        Directory.CreateDirectory(output);
        const string answer = "在南门集合 [1]，自带头盔 [2]。";
        File.WriteAllBytes(Path.Combine(output, file), JsonSerializer.SerializeToUtf8Bytes(new
            { file, state = "done", id = "review-test", instanceId = "clip-test", text = answer }));
        ask.Poll();
        verify(ask._result.Visible && ask._result.Text == answer && ask._copy.Visible && !ask._send.Visible &&
            ask._cards.Select(c => c.Body).SequenceEqual([first.Text, third.Text]) &&
            !Remove(1).Visible && !Remove(2).Visible && ask._search.Enabled,
            "answered citations retain their source order");
        ask._search.PerformClick();
        CheckCards(false, first, second, third);
        verify(!ask._result.Visible && !ask._copy.Visible && !Directory.EnumerateFiles(inbox).Any(),
            "search again without resending");
        ask.Close();
    }
}
