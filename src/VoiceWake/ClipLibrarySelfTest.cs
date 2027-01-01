namespace VoiceWake;

internal static class ClipLibrarySelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (InvalidOperationException) { return true; }
        }

        var fixture = Directory.CreateTempSubdirectory("SpeakDive-Clips-");
        try
        {
            string path = Path.Combine(fixture.FullName, "library");
            var store = new ClipLibrary(path);
            var second = new ClipLibrary(path);
            check(store.Read().Length == 0 && !Directory.Exists(path), "空收藏库不创建数据");
            check(Rejected(() => store.Save(ClipLibrary.Draft(" ", "速记"))), "空白收藏不可保存");
            check(Rejected(() => store.Save(ClipLibrary.Draft(new string('字', 64001), "速记"))), "拒绝超长正文");
            check(Rejected(() => store.Save(ClipLibrary.Draft("标题", "速记") with { Title = "跨\n行" })), "拒绝跨行标题");
            check(Rejected(() => store.Save(ClipLibrary.Draft("内容", "链接") with { Origin = "跨\n行" })), "拒绝跨行来源");
            var draft = ClipLibrary.Draft("论文精读。\n阅读实验部分 #控制", "文件", "文献.md");
            check(draft.Id == "" && draft.Title == "论文精读" && draft.Group == "学习" &&
                draft.Tags.Contains("论文") && draft.Tags.Contains("控制"), "自动标题分类和标签");
            var paper = store.Save(draft);
            check(second.Read().Single().Text == draft.Text && paper.Id.Length == 32, "重开收藏库后正文完整");
            check(Rejected(() => second.Save(ClipLibrary.Draft(" 论文精读。 阅读实验部分  #控制 ", "剪贴板"))), "跨来源重复收藏去重");
            var parking = store.Save(ClipLibrary.Draft("今天到商场。我的车停在负二层 B36。晚上取车。", "语音"));
            check(parking.Group == "出行" && store.Read().Length == 2, "识别停车主题");
            var revised = second.Save(paper with { Title = "学习计划", Pinned = true, Origin = "改名", Source = "链接", Tags = ["实验","实验"] });
            check(revised.Updated > paper.Updated && revised.Created == paper.Created && revised.Tags.Length == 1 &&
                revised.Source == "文件" && revised.Origin == "文献.md" && store.Read()[0].Id == paper.Id, "编辑保留来源、建立时间，置顶和标签去重");
            check(Rejected(() => store.Save(paper)) && Rejected(() => store.Delete(paper)), "拒绝并发覆盖和过期删除");
            check(store.IsCurrent(revised) && !store.IsCurrent(paper) && !store.IsCurrent(revised with { Text = "篡改正文" }) &&
                !store.IsCurrent(revised with { Title = "篡改标题" }), "提问前按单条原件复核标题、正文和版本");
            check(Rejected(() => store.Delete(paper with { Id = "../invalid" })), "拒绝非法收藏路径");
            check(Rejected(() => store.Save(revised with { Text = parking.Text })), "编辑时也防止重复");
            File.WriteAllText(Path.Combine(path, $"clip-{Guid.NewGuid():N}.json"), "{");
            File.WriteAllText(Path.Combine(path, "unrelated.json"), "other");
            check(store.Read().Length == 2 && store.SkippedCount == 1, "隔离损坏条目，忽略无关文件");
            store.Delete(revised);
            check(!second.IsCurrent(revised) && Rejected(() => second.Save(revised)) && store.Read().Single().Id == parking.Id, "删除后不可由旧副本复活");
            check(!Directory.EnumerateFiles(path, "*.tmp").Any() && File.ReadAllText(Path.Combine(path, "unrelated.json")) == "other", "写入无临时文件残留");
            var large = store.Save(ClipLibrary.Draft(new string('字', 64000), "文件"));
            check(second.Read().Single(c => c.Id == large.Id).Text.Length == 64000, "最大长度中文收藏可重读");
            var poller = new ClipLibrary(path);
            check(poller.ReadScheduled().Length == 0 && poller.Read().Length == 2, "提醒轮询不影响完整读取");
            var eventA = store.Save(ClipLibrary.Draft("下午交材料", "速记") with { Due = DateTimeOffset.Now.AddHours(1) });
            check(poller.ReadScheduled().Single().Id == eventA.Id, "轮询可见新待办");
            var eventB = second.Save(eventA with { Text = "下午交报告" });
            check(poller.ReadScheduled().Single().Text == eventB.Text, "轮询可见另一实例的等长修改");
            var completedEvent = store.Save(eventB with { Done = true });
            check(poller.ReadScheduled().Length == 0 && poller.ReadFresh().Length == 3, "已完成待办退出提醒集合");
            store.Delete(completedEvent);
            var detached = poller.Read().Single(c => c.Id == parking.Id);
            detached.Tags[0] = "改动";
            check(poller.Read().Length == 2 && poller.Read().Single(c => c.Id == parking.Id).Tags[0] == "停车", "删除可见，返回标签与缓存隔离");
            string parkingPath = Path.Combine(path, $"clip-{parking.Id}.json");
            var originalTime = File.GetLastWriteTimeUtc(parkingPath);
            var replacement = parking with { Text = parking.Text.Replace("B36", "B37"), Updated = parking.Updated.AddMinutes(1) };
            File.WriteAllBytes(parkingPath, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(replacement));
            File.SetLastWriteTimeUtc(parkingPath, originalTime);
            check(Rejected(() => poller.Save(parking)) && poller.ReadFresh().Single(c => c.Id == parking.Id).Text == replacement.Text,
                "时间戳与大小相同的外部改写，仍重新读盘校验冲突和原文");

            var now = new DateTimeOffset(new DateTime(2026, 12, 30, 10, 0, 0));
            var tomorrow = now.Date.AddDays(1);
            check(ClipLibrary.ParseDue("明天下午三点提醒我交论文", now)?.LocalDateTime == tomorrow.AddHours(15), "中文日期时间");
            check(ClipLibrary.ParseDue("明天提醒我下午三点交论文", now)?.LocalDateTime == tomorrow.AddHours(15) &&
                ClipLibrary.ParseDue("昨天下午三点交了论文", now) == null, "提醒夹在日期与时间之间，不把昨天错算成今天");
            check(ClipLibrary.ParseDue("明晚七点半吃饭", now)?.LocalDateTime == tomorrow.AddHours(19.5), "中文半小时");
            check(ClipLibrary.ParseDue("下周二上午十点一刻开会", now)?.LocalDateTime == new DateTime(2027, 1, 5, 10, 15, 0), "跨年下周日期");
            check(ClipLibrary.ParseDue("2027-01-02 16:50 到期", now)?.LocalDateTime == new DateTime(2027, 1, 2, 16, 50, 0), "明确日期与时间");
            check(ClipLibrary.ParseDue("明天开会", now) == null && ClipLibrary.ParseDue("明天25:99", now) == null &&
                ClipLibrary.ParseDue("2月30日10点", now) == null, "不猜测缺失或不合法的时间");
            check(ClipLibrary.Draft("明天下午三点开会", "文件").Due == null, "文档内时间不自动产生待办");
            var meeting = ClipLibrary.Draft("明天下午三点开组会", "语音");
            check(meeting.Due?.Hour == 15 && meeting.Group == "待办", "快速记录带时间的待办");
            var next = meeting with { Created = now.AddDays(-8), Due = now.AddDays(1).AddHours(5) };
            var previous = meeting with { Created = now.AddDays(-2), Due = now.AddDays(-1) };
            var later = meeting with { Created = now, Due = now.AddDays(3) };
            var completed = meeting with { Created = now, Due = now.AddHours(1), Done = true };
            var yesterday = paper with { Created = now.AddDays(-1) };
            parking = parking with { Created = now };
            var minutes = ClipLibrary.Draft("组会纪要。今天组会讨论了飞行实验的方案。下周汇报。", "文件") with { Created = now };
            Clip[] items = [later, previous, completed, next, parking, yesterday, minutes];
            Clip[] Find(string q) => ClipLibrary.Search(items, q, now);
            check(Find("昨天收藏的论文").Single() == yesterday && Find("昨天收藏的文献").Single() == yesterday, "日期、动作与论文同义词");
            check(Find("我昨天收藏了什么").Single() == yesterday && Find("我今天记了什么").Length == 4, "按口语时间查找收藏");
            check(Find("上周记的待办").Single() == next && Find("明天的待办").Single() == next, "区分创建日期和截止日期");
            check(Find("我的停车位置在哪").Single() == parking && Find("下次组会是什么时候").First() == next, "自然语言找车与最近将来的组会");
            check(Find("组会时间").First() == next && Find("明天15:00的组会").Single() == next &&
                Find("明天下午三点的组会").Single() == next && Find("明天上午的组会").Length == 0, "口语与数字时刻筛选会议");
            check(Find("昨天上午收藏的论文").Single() == yesterday && Find("昨天下午收藏的论文").Length == 0,
                "使用收藏时段筛选资料");
            check(Find("我的车停在哪里").Single() == parking && Find("我的车停哪了").Single() == parking, "口语停车问题");
            check(Find("组会讨论了什么").First() == minutes &&
                ClipLibrary.Excerpt(minutes, "组会讨论了什么") == "今天组会讨论了飞行实验的方案。", "会议讨论优先返回纪要和相关原文");
            check(Find("语音记录的已完成待办").Single() == completed && Find("文件 论文").Single() == yesterday, "来源、状态和主题联合筛选");
            check(Find("我还有哪些待办未完成").Length == 3 && Find("明天我有几个待办").Single() == next, "口语查询未完成待办");
            check(Find("不存在的主题").Length == 0 && Find("昨天收藏的停车").Length == 0, "不相关收藏不返回");
            check(ClipLibrary.Excerpt(parking, "我的停车位置在哪") == "我的车停在负二层 B36。", "摘录匹配的原句");
            var middle = ClipLibrary.Draft(new string('文', 4000) + "组会地点 B301" + new string('字', 4000), "文件");
            var quote = ClipLibrary.Excerpt(middle, "下次组会是什么时候", 60);
            check(quote.Length <= 60 && quote.Contains("组会地点 B301") && middle.Text.Contains(quote), "长文截取命中段，不生成内容");
        }
        finally { fixture.Delete(true); }
    }
}
