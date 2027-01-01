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
        TestRetrieval(check);
        TestSchedules(check);
    }

    private static void TestSchedules(Action<bool, string> check)
    {
        static DateTimeOffset At(int y, int m, int d, int h = 0, int minute = 0) =>
            new(new DateTime(y, m, d, h, minute, 0));
        var now = At(2027, 1, 1, 10); // Friday
        void Expect(string text, string label, DateTimeOffset at)
        {
            check(ClipSchedule.HasRepeatCue(text) &&
                  ClipSchedule.TryParse(text, now, out var first, out var rule) && rule != null &&
                  first == at && first > now && ClipSchedule.Label(rule) == label &&
                  ClipSchedule.Fits(rule, first) && ClipLibrary.ParseDue(text, now) == first,
                "循环时间 " + text);
        }
        Expect("每天早上八点提醒我喝水", "每天", At(2027, 1, 2, 8));
        Expect("每晚七点一刻提醒我散步", "每天", At(2027, 1, 1, 19, 15));
        Expect("每天 晚上 12 点半提醒我休息", "每天", At(2027, 1, 2, 0, 30));
        Expect("提醒我每天10:00交班", "每天", At(2027, 1, 2, 10));
        Expect("每个工作日九点半提醒我看邮件", "工作日", At(2027, 1, 4, 9, 30));
        Expect("周一至周五下午三点提醒我发周报", "工作日", At(2027, 1, 1, 15));
        Expect("每周一到周五早上八点提醒我看日程", "工作日", At(2027, 1, 4, 8));
        Expect("每周五下午三点提醒我开组会", "每周五", At(2027, 1, 1, 15));
        Expect("每周五上午九点提醒我写周报", "每周五", At(2027, 1, 8, 9));
        Expect("提醒我每周三9点开会", "每周三", At(2027, 1, 6, 9));
        Expect("每个星期天10:30提醒我打电话", "每周日", At(2027, 1, 3, 10, 30));
        Expect("每月31号晚上8点提醒我对账", "每月31日", At(2027, 1, 31, 20));
        Expect("每月一号上午九点提醒我结账", "每月1日", At(2027, 2, 1, 9));
        Expect("每月最后一天下午六点提醒我备份", "每月底", At(2027, 1, 31, 18));
        Expect("每月底 １８：３０提醒我整理", "每月底", At(2027, 1, 31, 18, 30));
        foreach (string text in new[] { "每月32号下午三点提醒我", "每月0日9点提醒我", "每日八点七十分提醒我",
            "每周五早上提醒我看邮件", "每周三25:10提醒我休息", "每年1月2日三点提醒我", "隔天晚上八点提醒我锻炼",
            "每个小时9点提醒我", "每个季度第一天八点提醒我", "每周一和周三9点提醒我", "每天上午八点和晚上九点提醒我", "每周末八点提醒我",
            "每天八点提醒我喝水，直到月底", "每天8点提醒我喝水，连续三天", "每天9点提醒我喝水，周末除外",
            "每周五晚上十二点提醒我", "每周一上午十点半以后提醒我", "请不要每天九点提醒我" })
        {
            check(ClipSchedule.HasRepeatCue(text) && !ClipSchedule.TryParse(text, now, out _, out var rule) &&
                rule == null && ClipLibrary.ParseDue(text, now) == null &&
                ClipLibrary.Draft(text, "语音") is { Repeat: null, Due: null }, "不把不支持的循环降级为一次 " + text);
        }
        const string body = "每周三上午九点提醒我开组会";
        var template = ClipLibrary.Draft(body, "语音");
        check(template is { Group: "待办", Repeat: { Kind: "weekly", Day: 3 }, Due: not null } &&
              ClipLibrary.Draft(body, "速记").Repeat == template.Repeat, "显式提醒建议循环");
        foreach (var source in new[] { "文件", "剪贴板", "图片", "链接" })
            check(ClipLibrary.Draft(body, source) is { Due: null, Repeat: null }, source + "内文不自动产生重复提醒");

        var single = template with { Due = now, Repeat = null };
        check(ClipSchedule.Current(single, now.AddDays(1)) == single && ClipSchedule.Complete(single, now).Done &&
              ClipSchedule.Label(null) == "", "一次性待办兼容");
        var daily = single with { Due = At(2026, 12, 25, 12), Repeat = new("daily") };
        var midday = At(2027, 1, 1, 12);
        check(ClipSchedule.Current(daily, now).Due == At(2026, 12, 31, 12) &&
              ClipSchedule.Current(daily, midday).Due == midday &&
              ClipSchedule.OnOrAfter(daily, midday).Due == midday, "最近一期和下一期含准点");
        check(ClipSchedule.OnOrAfter(daily, now).Due == midday &&
              ClipSchedule.Complete(daily, midday).Due == At(2027, 1, 2, 12), "过期跳到最近的未来一期");
        var future = daily with { Due = At(2027, 2, 5, 12) };
        var foreign = future with { Due = new DateTimeOffset(future.Due!.Value.DateTime, TimeSpan.FromHours(-4)) };
        check(ClipSchedule.Current(foreign, now).Due!.Value.EqualsExact(future.Due.Value) &&
              ClipSchedule.OnOrAfter(foreign, now).Due!.Value.EqualsExact(future.Due.Value), "切换时区仍按当地约定时刻");
        check(ClipSchedule.Current(future, now) == future && ClipSchedule.OnOrAfter(future, now) == future &&
              ClipSchedule.Complete(future, now).Due == At(2027, 2, 6, 12), "首次到期前不倒排，提前完成只推进所选那一期");
        var work = daily with { Repeat = new("weekdays") };
        check(ClipSchedule.Complete(work, midday).Due == At(2027, 1, 4, 12) &&
              ClipSchedule.Current(work, At(2027, 1, 3, 20)).Due == midday, "工作日跳过周末");
        var weekly = template with { Due = At(2026, 12, 23, 9) };
        check(ClipSchedule.Complete(weekly, now).Due == At(2027, 1, 6, 9) &&
              ClipSchedule.Current(weekly, now).Due == At(2026, 12, 30, 9), "跨周保持星期和时刻");
        var jan = At(2028, 1, 31, 12);
        var monthly = daily with { Due = jan, Repeat = ClipSchedule.ForDate("monthly", jan) };
        var feb = ClipSchedule.Complete(monthly, jan);
        check(ClipSchedule.Next(monthly.Repeat!, jan) == feb.Due &&
              ClipSchedule.Next(new("daily"), DateTimeOffset.MaxValue) == null, "下一次预览与实际日期一致，超出日期范围不溢出");
        check(feb.Due == At(2028, 2, 29, 12) && ClipSchedule.Complete(feb, feb.Due!.Value).Due == At(2028, 3, 31, 12) &&
            ClipSchedule.Current(monthly, At(2029, 3, 10)).Due == At(2029, 2, 28, 12), "月末夹紧后恢复原日期，跨闰年");
        check(ClipSchedule.Complete(monthly with { Repeat = new("monthly", -1) }, At(2028, 3, 31, 15)).Due ==
            At(2028, 4, 30, 12), "月底锚点");
        check(ClipLibrary.Search([daily], "今天的待办", now).Single().Due == midday &&
              ClipLibrary.Search([daily], "明天的待办", now).Single().Due == At(2027, 1, 2, 12) &&
              ClipLibrary.Search([weekly], "下次组会是什么时候", now).Single().Due == At(2027, 1, 6, 9),
            "未完成循环也能查今天、明天和下次");
        check(ClipLibrary.Search([daily], "0001年1月1日到期", now).Length == 0, "搜索最小日期不溢出");

        var fixture = Directory.CreateTempSubdirectory("SpeakDive-Schedule-");
        try
        {
            var book = new ClipLibrary(fixture.FullName);
            var reader = new ClipLibrary(fixture.FullName);
            var stored = book.Save(daily);
            var file = Path.Combine(fixture.FullName, "clip-" + stored.Id + ".json");
            var bytes = File.ReadAllBytes(file);
            var first = reader.ReadScheduled(midday).Single();
            check(first.Due == midday && reader.ReadScheduled(At(2027, 1, 4, 12)).Single().Due == At(2027, 1, 4, 12) &&
                  reader.ReadScheduled(now).Single().Due == At(2026, 12, 31, 12) && File.ReadAllBytes(file).SequenceEqual(bytes),
                "跨过多期仍只轮询最近一次，不改文件或污染缓存");
            check(reader.IsCurrent(first) && first.Updated == stored.Updated && first.Id == stored.Id, "投影保留并发版本");
            var updated = reader.Save(ClipSchedule.Complete(first, midday));
            check(updated is { Done: false, Repeat.Kind: "daily" } && !book.IsCurrent(first) &&
                  book.ReadScheduled(midday).Single().Due == At(2027, 1, 2, 12), "完成本次后原条目明天再提醒");
            bool Reject(Clip item)
            {
                try { book.Save(item); return false; }
                catch (InvalidOperationException) { return true; }
            }
            check(Reject(daily with { Due = At(2027, 9, 1, 12) }), "已存在同一循环时避免重复添加");
            check(Reject(first) && Reject(updated with { Due = null }) && Reject(updated with { Done = true }) &&
                  Reject(updated with { Repeat = new("weekdays") }) && Reject(updated with { Repeat = new("weekly", 7) }) &&
                  Reject(updated with { Repeat = new("monthly", 32) }), "拒绝旧版本及损坏规则");
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(updated with { Repeat = new("unsupported") }));
            check(reader.ReadFresh().Length == 0 && reader.SkippedCount == 1, "损坏规则整条隔离");
            var old = System.Text.Json.Nodes.JsonNode.Parse(bytes)!.AsObject();
            old.Remove("Repeat");
            File.WriteAllText(file, old.ToJsonString());
            check(reader.ReadFresh().Single() is { Repeat: null } legacy && legacy.Due == stored.Due, "旧版收藏保留一次性日期");
        }
        finally { fixture.Delete(true); }
    }

    private static void TestRetrieval(Action<bool, string> check)
    {
        var now = new DateTimeOffset(new DateTime(2026, 12, 30, 22, 30, 0));
        Clip Note(string id, string source, int ago, string text) => ClipLibrary.Draft(text, source) with
        {
            Id = id, Created = now.AddDays(-ago), Updated = now.AddDays(-ago)
        };
        Clip[] library =
        [
            Note("taxi", "文件", 6, "办公室开门时间另行通知。差旅期间网约车电子票需附行程单，在财务系统核销。"),
            Note("hotel", "文件", 6, "出差住宿费报销只接受宾馆盖章的发票。"),
            Note("ride", "速记", 0, "打车去机场，找网约车上车点。"),
            Note("meal", "图片", 1, "餐品已由骑手放入南门右边的取餐柜。"),
            Note("parcel", "语音", 1, "包裹在南门左边的菜鸟驿站。"),
            Note("park", "语音", 2, "地下车库最靠近电梯的车位是 B36。"),
            Note("article", "剪贴板", 3, "周末清单。导师在初稿上批注，先交代实验假设，再补充消融实验。"),
            Note("submission", "文件", 0, "老师和我的论文已提交期刊编辑。"),
            Note("speech", "速记", 0, "老师给毕业演讲提了修改意见。"),
            Note("air", "链接", 3, "文献讨论如何在阵风扰动下保持四旋翼姿态稳定。"),
            Note("avoid", "链接", 0, "无人机论文中重点研究了避障。"),
            Note("cam", "图片", 1, "操作步骤分三步。惯性传感器先静置，再执行校准。"),
            Note("flow", "图片", 0, "设备校准步骤见供应商手册。"),
            Note("literal", "图片", 1, "宣传语是“明天的语音会议”，标题原样保留。"),
            Note("serial", "文件", 6, "设备编号 QX-3002，通道已修改。"),
            Note("exact", "文件", 6, "设备编号 QX-300，出厂前已校准。"),
            Note("flight", "图片", 1, "航班在二号楼登机。"),
            Note("station", "链接", 400, "动车 G821 从北站发车。")
        ];
        Clip[] Search(string q) => ClipLibrary.Search(library, q, now);
        void Top(string q, string expected)
        {
            var hits = Search(q);
            check(hits.FirstOrDefault()?.Id == expected, "口语检索 " + q);
        }
        Top("上周我出差叫车花的钱要怎么报", "taxi");
        Top("上礼拜我存的打的报销凭证", "taxi");
        Top("外地参会住酒店开发票走财务", "hotel");
        Top("我的车子放哪儿了", "park");
        Top("近三天语音里车停在哪里", "park");
        Top("我点的午饭放哪了", "meal");
        Top("昨天送来的快递去哪儿拿", "parcel");
        Top("上次老师给论文提的修改意见是什么", "article");
        Top("之前导师说我的稿子应该怎么改", "article");
        Top("上周末收藏的那篇无人机遇到大风怎么飞稳的论文", "air");
        Top("那篇研究飞行器怎么躲避障碍物的文章", "avoid");
        Top("昨天从截图里保存的传感器校准步骤", "cam");
        Top("昨晚照片里的机票", "flight");
        Top("去年收藏的高铁车次", "station");
        Top("2026-12-24 文件 qx-300", "exact");
        Top("昨天的图片 “明天的语音会议”", "literal");
        foreach (string q in new[] { "语音 昨天 机票", "今天收藏的差旅发票", "出差发票抬头", "外卖怎么报销",
            "老师让改论文里的发动机设计", "有没有火星地质的无人机论文", "2026年2月30日的文献", "设备 QX-30",
            "过去两天停车", "上周末的出租车", "「航空公司」", "「老师的论文」", "\"网约车\" 酒店", "最近新开的博物馆" })
            check(Search(q).Length == 0, "无关或不满足筛选条件时不返回 " + q);

        string query = "之前出差打车怎么报销";
        var taxi = Search(query).First();
        check(ClipLibrary.Excerpt(taxi, query) == "差旅期间网约车电子票需附行程单，在财务系统核销。", "返回语义匹配原句");
        var spread = Note("spread", "文件", 0, "出差。" + new string('甲', 200) + "打车。" + new string('乙', 200) + "报销。");
        check(ClipLibrary.Search([spread, taxi], query, now).First() == taxi, "优先命中同一段内共现的线索");
        Clip[] people =
        [
            Note("li", "语音", 20, "李教授指出稿件需要修订。"),
            Note("wang", "文件", 1, "王老师对论文给了修改意见。")
        ];
        check(ClipLibrary.Search(people, "李老师对论文的建议", now).Single().Id == "li" &&
            ClipLibrary.Search(people, "陈老师对论文的建议", now).Length == 0, "保留被询问人的姓氏");
        check(Search("今年12月29日收藏的照片").Length == 4 && Search("去年12月的高铁").Length == 0 &&
            Search("2025年11月的车次").Single().Id == "station", "按指定月份与年份精确限定");
        check(Search("设备「QX-30」").Length == 0 && Search("昨天外卖什么时候到").Length == 0 &&
            Search("随便什么").Length == 0, "不以编号前缀、无时间依据或无关短语作答");
        Clip[] parked = [Note("old", "速记", 8, "地下停车场的车位，停好车后去车库。"), Note("new", "速记", 1, "车停在 D25。")];
        check(ClipLibrary.Search(parked, "最近停车", now).First().Id == "new", "明确要求最近记录时优先最新位置");
        var agenda = Note("agenda", "文件", 0, "说明见附件。课题组开会。时间改为下午三点半。");
        var far = Note("far", "文件", 0, "组会说明。" + new string('甲', 300) + "晚饭在晚上七点。");
        const string question = "下次组会是什么时候";
        check(ClipLibrary.Search([agenda, far], question, now).Single() == agenda &&
            ClipLibrary.Excerpt(agenda, question) == "课题组开会。时间改为下午三点半。", "时刻与问题线索需要在同一片段");
    }
}
