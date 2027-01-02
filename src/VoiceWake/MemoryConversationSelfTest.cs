using System.Text.Json;

namespace VoiceWake;

internal static class MemoryConversationSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var fixture = Directory.CreateTempSubdirectory("SpeakDive-MemoryCommands-");
        try
        {
            int opens = 0;
            string directory = Path.Combine(fixture.FullName, "book");
            var book = new MemoryBook(directory);
            var conversation = new MemoryConversation(() => { opens++; return book; });
            long now = 1000;
            MemoryAnswer Ask(string text) => conversation.Handle(text, ++now)
                ?? throw new InvalidOperationException("Unhandled memory request " + text);
            foreach (var other in new[] { "打开记事本", "记忆力怎么提高", "你知道记忆宫殿吗", "帮我记录会议纪要", "给我写个日记",
                "我喜欢喝茶", "帮我把文件改成蓝色", "我忘记关灯了", "新任务，记住文件位置", "今天几号", "根据我的口味推荐一道菜" })
                check(conversation.Handle(other, ++now) == null, "not a memory command " + other);
            check(opens == 0 && !Directory.Exists(directory), "no speculative notebook read");
            check(Ask("打开记忆库").OpenPage && opens == 0, "open settings without reading note");
            foreach (var no in new[] { "别记住这个", "不要记住我的生日", "你记住了吗", "记住一下我的密码是测试", "请记住，我的验证码是测试",
                "记住，确认执行", "记住，确认删除", "清空记忆库", "忘掉我的所有记忆", "记住" })
            {
                Ask(no);
                check(!conversation.Pending && !Directory.Exists(directory), "refuse " + no);
            }
            var proposal = Ask("请记住，以后叫我小满。");
            check(conversation.Pending && proposal.Caption.Contains("确认记住") && !proposal.Speech.Contains("确认记住")
                && !Directory.Exists(directory), "review before saving");
            check(!Ask("确认执行").Changed && !conversation.Pending && !Directory.Exists(directory), "task confirmation cannot save");
            Ask("记住，以后叫我小满");
            check(!Ask("取消").Changed && !Ask("确认记住").Changed && !Directory.Exists(directory), "cancel clears permission");
            Ask("帮我记一下，以后叫我小满");
            now += 20000;
            check(!Ask("确认记住").Changed, "late confirmation cannot save");
            Ask("请记住，以后叫我小满。");
            check(Ask("确认记住。").Changed && !Ask("确认记住").Changed, "only once");
            check(book.Read().Entries.Single() is { Section: "人物", Body: "以后叫我小满" }, "verbatim note");
            check(Ask("记住，以后叫我小满！").Title.Contains("已经") && !conversation.Pending, "duplicate skipped");
            check(Ask("记住，以后叫我小北").Caption.Contains("确认修改"), "conflict is an edit");
            check(!Ask("确认记住").Changed && book.Read().Entries.Single().Body == "以后叫我小满", "wrong verb clears edit");
            conversation = new MemoryConversation(() => new MemoryBook(directory));
            check(Ask("你还记得我的昵称吗？").Title == "以后叫我小满", "restart and recall");
            check(Ask("把记忆里的昵称改成小夏").Detail.Contains("小满") && Ask("确认修改").Changed, "rename after comparing old and new");
            check(Ask("我的昵称是什么？").Title == "我的昵称是小夏" && book.Read().Entries.Length == 1, "rename did not duplicate");
            Ask("请帮我记住，我喜欢喝乌龙茶。");
            check(Ask("确认记住").Changed && Ask("我喜欢喝什么？").Title == "我喜欢喝乌龙茶", "drink retrieval");
            Ask("把刚才那条改成我喜欢喝花茶");
            check(Ask("确认修改").Changed && Ask("我喜欢喝什么").Title == "我喜欢喝花茶", "revise last fact");
            Ask("忘掉这条");
            check(Ask("确认删除").Changed && Ask("我喜欢喝什么").Title.Contains("没有找到"), "forget last and recall missing");
            Ask("记住，我的生日是十月一日");
            check(Ask("确认记住").Changed && Ask("我的生日是几月几日").Title.Contains("十月"), "date query");
            Ask("记住，小林的生日是九月一日");
            Ask("确认记住");
            check(Ask("请查记忆库中小林的生日").Title.Contains("九月"), "named lookup");
            check(Ask("忘掉生日").Title.Contains("多条") && !conversation.Pending, "ambiguous deletion refused");
            check(Ask("你记得我什么").Title.Contains("3 条") && !conversation.Pending, "summary only");
            Ask("忘掉我的生日");
            var before = book.Read();
            book.Save(before, null, "其他", "另一处写入的内容");
            check(!Ask("确认删除").Changed && book.Read().Entries.Length == 4, "concurrent edit invalidates deletion");
            Ask("忘掉我的生日");
            check(Ask("确认删除").Changed && Ask("我的生日是什么时候").Title.Contains("没有找到"), "other birthdays do not answer self");
            Ask("你记得我的昵称吗");
            now += 31000;
            check(!Ask("忘掉刚才那条").Changed && !conversation.Pending, "selection expired");
            Ask("记一下，测试内容");
            conversation.Handle("今天天气怎么样", ++now);
            check(!Ask("确认记住").Changed, "topic change invalidates proposal");
            Ask("帮我记，我最喜欢喝茶");
            check(Ask("确认记住").Changed && Ask("记住，我最喜欢喝酸奶").Caption.Contains("确认修改"), "favorite prompts an update");
            check(Ask("确认修改").Changed && !book.Read().Entries.Any(e => e.Body == "我最喜欢喝茶"), "old favorite removed");
            Ask("记住，我喜欢吃香菜");
            Ask("确认记住");
            check(Ask("记住，我不喜欢吃香菜").Caption.Contains("确认修改") && Ask("确认修改").Changed,
                "reversed preference prompts correction");
            check(Ask("记住，我喜欢吃面").Caption.Contains("确认记住"), "different preferences are independent");
            Ask("取消");
            check(MemoryConversation.WantsContext("按我的偏好推荐两本书") &&
                !MemoryConversation.WantsContext("根据我的要求做个表格") && !MemoryConversation.WantsContext("我喜欢吃什么") &&
                !MemoryConversation.WantsContext("根据我的口味推荐但不要参考记忆库"), "narrow personalisation");

            book = new MemoryBook(Path.Combine(fixture.FullName, "review"));
            conversation = new MemoryConversation(() => book);
            MemoryAnswer Offer(string fact) => conversation.Handle(fact, ++now) ?? conversation.Suggest(fact, now)
                ?? throw new InvalidOperationException("Expected a suggestion for " + fact);
            foreach (var phrase in new[] { "我不用了", "我喜欢喝茶吗", "我喜欢你帮我叫外卖", "以后叫我起床",
                "以后叫我早上七点起床", "我喜欢吃面但是不吃辣", "我喜欢喝茶，帮我点杯茶", "我喜欢喝茶还是咖啡",
                "我现在喜欢听什么", "我朋友喜欢徒步", "我习惯十一点睡，明天提醒我", "我喜欢最近的新电影" })
                check(conversation.Suggest(phrase, ++now) == null && !conversation.Pending, "skip incidental words " + phrase);
            foreach (var phrase in new[] { "记住我的密 码是测试", "记住我的身份证是测试", "记住我的银行卡是测试", "我常用密码是测试" })
                check(!Offer(phrase).Speech.Contains("测试") && !conversation.Pending, "sensitive memory suppressed");
            check(Offer("我喜欢喝咖啡").Caption.Contains("确认记住") && book.Read().Entries.Length == 0, "suggest without writing");
            check(Ask("确认记住").Changed && !Offer("我平时喜欢喝咖啡").Changed && !conversation.Pending, "skip normalized duplicate");
            var reversed = Offer("我现在不喝咖啡了");
            check(reversed.Caption.Contains("确认修改") && reversed.Title.Contains("我喜欢喝咖啡") &&
                reversed.Title.Contains("不喝咖啡") && Ask("确认修改").Changed && book.Read().Entries.Length == 1, "compare opposite preference");
            check(Ask("我喜欢喝什么").Title.Contains("没有找到"), "negative preference is not a positive answer");
            check(Offer("我喜欢喝咖啡").Caption.Contains("确认修改") && Ask("确认修改").Changed, "new revision bypasses cooldown");
            Offer("我常用微信");
            check(Ask("确认记住").Changed && Offer("我现在不用微信了").Caption.Contains("确认修改"), "app conflict");
            Ask("取消");
            check(!Offer("我现在不用微信了").Changed && !conversation.Pending && book.Read().Entries.Any(e => e.Body == "我常用微信"),
                "a declined suggestion is not repeated");
            Offer("我习惯早睡");
            now += 20000;
            check(conversation.Expire(now) && !Ask("确认记住").Changed, "expired suggestion cannot be accepted");
            Offer("我的专业是数学");
            book.Save(book.Read(), null, "其他", "文件已变化");
            check(!Ask("确认记住").Changed, "parallel change invalidates suggestion");
            var today = MemoryLifetime.Today;
            bool HasUntil(string content, DateOnly end) => book.Read().Entries.Any(e =>
                MemoryLifetime.Content(e.Body) == content && MemoryLifetime.Until(e.Body) == end);
            Ask("记住我的昵称是小夏只记到今天");
            check(Ask("确认记住").Changed && HasUntil("我的昵称是小夏", today), "unpunctuated expiry");
            Ask("把刚才那条改成我的昵称是小秋");
            check(Ask("确认修改").Changed && HasUntil("我的昵称是小秋", today), "revise preserves expiry");
            Ask("把记忆里的昵称改成小寒");
            check(Ask("确认修改").Changed && HasUntil("我的昵称是小寒", today) && Ask("我的昵称是什么").Title == "我的昵称是小寒",
                "named edit preserves inclusive expiry");
            Ask("把记忆里的昵称改成小雨，有效到明天");
            check(Ask("确认修改").Changed && HasUntil("我的昵称是小雨", today.AddDays(1)), "extend a temporary fact");
            book.Save(book.Read(), null, "人物", MemoryLifetime.StampBody("我的昵称是旧名", today.AddDays(-1)));
            check(Ask("我的昵称是什么").Title == "我的昵称是小雨" && !Ask("你还记得旧名吗").Title.Contains("旧名") &&
                book.Read().Entries.Any(e => MemoryLifetime.Expired(e.Body)), "expired entries retained without recall");
            Ask("记住我的职业是音乐老师");
            check(Ask("确认记住").Changed && Ask("记住我的职业是美术老师，只记到本月底").Title.Contains("长期") &&
                !conversation.Pending, "temporary fact cannot replace permanent record");
            check(Ask("记住我的座位在第二排有效到周五").Title.Contains("有效期") && !conversation.Pending, "unknown expiry cannot become permanent");
        }
        finally { fixture.Delete(true); }
    }
}

internal sealed partial class TrayContext
{
    private void CheckNotebook(string folder, string instanceId)
    {
        static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("Memory tray: " + label);
        }
        var dir = MemoryLocation.DirectoryFor(_settings);
        var beat = Path.Combine(_bridge.Folder, "heartbeat.json");
        void Heartbeat(string memoryDir) => File.WriteAllBytes(beat, JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 2, duplex = 1, memory = 1, memoryDir, instanceId, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }));
        var inbox = Path.Combine(AppPaths.DataDir, "inbox");
        int count = Directory.GetFiles(inbox).Length;
        void Local(string request)
        {
            OnFinalText(request);
            PollConversation();
            Check(_dialogue.Active == null && _bridge.Active == null && Directory.GetFiles(inbox).Length == count,
                "local request escaped to a model or to desktop");
        }
        Heartbeat(Path.Combine(AppPaths.Root, "untrusted"));
        Local("记住，我喜欢喝茶");
        Check(_lastReply.Contains("目录") && !PendingNote && !Directory.Exists(dir), "heartbeat redirected a write");
        Heartbeat(dir);
        Local("请记住，我喜欢吃清淡的菜");
        Check(PendingNote && !Directory.Exists(dir), "unconfirmed write");
        Local("确认记住");
        Check(!PendingNote && File.Exists(Path.Combine(dir, "MEMORY.md")), "ordinary mode did not save");
        StartChat();
        Local("新任务，整理下载文件夹");
        Check(_desk.Proposal != null, "missing pending desktop task");
        Local("我喜欢吃什么");
        Check(_desk.Proposal == null && _lastReply.Contains("清淡") && _overlay.AccessibleName!.Contains("来自记忆库"), "missing local answer");
        Local("确认执行");
        Check(_bridge.Active == null, "stale desktop confirmation");
        MemoryLocation.AllowReferences = false;
        Local("按我的口味推荐一道菜");
        Check(_lastReply.Contains("已关闭"), "personalization disabled");
        Local("我喜欢吃什么");
        Check(_lastReply.Contains("清淡"), "local search with references disabled");
        MemoryLocation.AllowReferences = true;
        OnFinalText("按我的口味推荐一道菜");
        string file = _dialogue.Active ?? throw new InvalidOperationException("Missing personalized request");
        using var packet = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "inbox", file)));
        Check(packet.RootElement.GetProperty("useMemory").GetBoolean() && !packet.RootElement.ToString().Contains("清淡"), "payload includes notes");
        File.WriteAllBytes(Path.Combine(folder, "out", file), JsonSerializer.SerializeToUtf8Bytes(new
        {
            instanceId, file, state = "done", text = "试试清炒时蔬。", id = "example", memoryCount = 1
        }));
        PollConversation();
        Check(_overlay.AccessibleName!.Contains("参考了 1 条记忆"), "missing source count");
        OnFinalText("为什么有四季");
        file = _dialogue.Active!;
        using var plain = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "inbox", file)));
        Check(!plain.RootElement.TryGetProperty("useMemory", out _), "ordinary question requested personalization");
        Local("忘掉清淡");
        Check(PendingNote, "delete preview");
        EndChat(false);
        Local("确认删除");
        Check(MemoryLocation.Open(_settings).Read().Entries.Length == 1, "confirmation survived exit");
        Local("随手记，车停在B2区18号");
        Check(PendingNote && Library.Read().Length == 0, "unconfirmed collection");
        Local("确认执行");
        Local("确认收藏");
        Check(!PendingNote && Library.Read().Length == 0, "task confirmation crossed over");
        Local("帮我记一下，车停在B2区18号");
        Local("确认收藏");
        Check(Library.Read().Length == 1 && !PendingNote, "save voice clip");
        Local("我的车停在哪里");
        Check(_lastReply.Contains("B2") && _lastLookup != null, "parking lookup");
        Local("你还记得停车位吗");
        Check(_lastReply.Contains("B2") && _lastLookup != null, "personal recall can find a clip");
        Local("你帮我，随手记一下，我的密码是测试");
        Check(!PendingNote && _lastReply.Contains("不适合"), "spoken private command escaped");
        Local("记住，我喜欢骑车");
        Local("随手记，明天下午三点开组会");
        Local("确认记住");
        Local("确认收藏");
        Check(Library.Read().Length == 1 && MemoryLocation.Open(_settings).Read().Entries.Length == 1,
            "a pending confirmation survived a different command");
        Local("我喜欢喝乌龙茶");
        Check(PendingNote && MemoryLocation.Open(_settings).Read().Entries.Length == 1, "suggestion wrote without consent");
        Local("确认记住");
        Local("我不喜欢喝乌龙茶");
        Check(PendingNote && _lastReply.Contains("我喜欢喝乌龙茶") && _lastReply.Contains("我不喜欢喝乌龙茶"), "missing conflict comparison");
        Local("取消");
        MemoryLocation.AllowSuggestions = false;
        try { Check(!HandleMemory("我的专业是地理") && !PendingNote, "suggestions still active"); }
        finally { MemoryLocation.AllowSuggestions = true; }
        Local("提醒我开组会");
        Check(PendingNote && _lastReply.Contains("什么时候"), "ask locally for time");
        Local("每周五下午三点");
        Check(PendingNote && _lastReply.Contains("确认提醒"), "recurring reminder confirmation");
        Local("确认提醒");
        Check(!PendingNote && Library.Read().Single(c => c.Repeat != null).Title == "开组会", "recurring reminder not saved");
        Local("下一个提醒是什么");
        Check(_lastReply.Contains("开组会") && _lastLookup != null, "next local reminder");
        Local("把第一项标为完成");
        Check(PendingNote && _lastReply.Contains("确认完成"), "speech action bound to brief");
        Local("确认完成");
        Check(!PendingNote && _lastReply.Contains("下次") && Library.Read().Length == 2, "advance series without duplication");
        Local("半小时后再提醒我");
        Check(_lastReply.Contains("没有弹出") && Library.Read().Length == 2, "no phantom snooze");
        using (var notice = _reminder = new ReminderForm(2) { Opacity = 0 })
        {
            notice.Show();
            Local("十分钟后再提醒我");
            Check(notice.Visible && !notice.Postpone, "multiple alerts require explicit scope");
            Local("全部半小时后再提醒我");
            Check(!notice.Visible && notice.Postpone && notice.DelayMinutes == 30, "snooze active reminders without writing tasks");
            _reminder = null;
        }
        Console.WriteLine("Memory tray: local CRUD, suggestion review, task separation, disclosure and opt-in passed.");
    }
}
