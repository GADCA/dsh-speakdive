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
            ask._preview.Text.Contains(doc.Text) && !Directory.Exists(inbox), "local preview");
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
    }
}
