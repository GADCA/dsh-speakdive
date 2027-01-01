using System.Text;

namespace VoiceWake;

internal static class MemoryBookSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var fixture = Directory.CreateTempSubdirectory("VoiceWake-Notebook-");
        string dir = Path.Combine(fixture.FullName, "memory");
        string file = Path.Combine(dir, "MEMORY.md");
        var book = new MemoryBook(dir);
        void Reject(Action action, string test)
        {
            var before = File.ReadAllBytes(file);
            try { action(); }
            catch (InvalidOperationException e)
            {
                check(!e.Message.Contains(dir) && before.SequenceEqual(File.ReadAllBytes(file)), test);
                return;
            }
            throw new InvalidOperationException(test);
        }
        try
        {
            var empty = book.Read();
            check(empty.Entries.Length == 0 && !Directory.Exists(dir), "reading absent memory has no side effects");
            var first = book.Save(empty, null, "人物", "以后叫我小满");
            check(first.Entries.Length == 1 && new MemoryBook(dir).Read().Entries.SequenceEqual(first.Entries), "memory persists");
            Reject(() => book.Save(empty, null, "其他", "过时的内容"), "do not overwrite first concurrent write");
            Reject(() => book.Save(first, null, "其他", " 以后叫我小满。 "), "reject duplicate in other section");
            foreach (string bad in new[] { "", "换行\n- 新内容", "a\u2028b", "<!--", new string('字', 241) })
                Reject(() => book.Save(first, null, "其他", bad), "reject malformed memory");
            Reject(() => book.Save(first, null, "伪造\n## 新分类", "无效分类"), "reject unknown section");
            Reject(() => book.Delete(first, "missing"), "reject unknown memory");

            const string legacy = "# 我的笔记\r\n<!--\r\n- 隐藏的批注\r\n-->\r\n~~~txt\r\n- 样例\r\n~~~\r\n" +
                "    - 缩进示例\r\n## 旅行\r\n* 去海边  \r\n保留说明\r\n## 人物\r\n+ 朋友的生日是三月一日";
            File.WriteAllText(file, legacy, new UTF8Encoding(true));
            Reject(() => book.Delete(first, first.Entries[0].Id), "external edit invalidates stale delete");
            var old = book.Read();
            check(old.Entries.Length == 2 && old.Entries[0].Section == "旅行", "comments and code excluded");
            var edited = book.Save(old, old.Entries[0].Id, "旅行", "去山里");
            check(File.ReadAllBytes(file).AsSpan().StartsWith(Encoding.UTF8.Preamble) &&
                File.ReadAllText(file) == legacy.Replace("去海边", "去山里"), "preserve BOM, line endings and unknown notes");
            var moved = book.Save(edited, edited.Entries[0].Id, "偏好与习惯", "去山里");
            check(moved.Entries[1] is { Section: "偏好与习惯", Body: "去山里" }, "move to missing section");
            var back = book.Save(moved, moved.Entries[1].Id, "旅行", "新计划");
            check(back.Entries[0].Section == "旅行" && back.Entries.Length == 2, "move back to custom section");
            var removed = book.Delete(back, back.Entries[0].Id);
            check(removed.Entries.Length == 1 && File.ReadAllText(file).Contains("保留说明"), "delete exact item");
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject(() => book.Save(removed, null, "其他", "锁定"), "locked file retained");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            try { Reject(() => book.Delete(removed, removed.Entries[0].Id), "read-only memory retained"); }
            finally { File.SetAttributes(file, FileAttributes.Normal); }
            check(Directory.GetFiles(dir).Length == 1, "failed replace leaves no lock or scratch file");
            foreach (var bad in new byte[][] { [], [0xff, 0xff], "not markdown"u8.ToArray(),
                         "## 标题\n<!--"u8.ToArray(), "## 标题\0"u8.ToArray() })
            {
                File.WriteAllBytes(file, bad);
                Reject(() => book.Read(), "bad memory is not treated as empty");
                Reject(() => book.Save(removed, null, "其他", "拒绝覆盖"), "bad memory retained");
            }
            File.WriteAllText(file, "- 旧格式");
            var bare = book.Read();
            check(book.Delete(bare, bare.Entries.Single().Id).Entries.Length == 0, "delete last ungrouped bullet");
            File.WriteAllText(file, """
                ## 人物
                - 小林的生日是三月一日
                - 朋友的微信昵称是小雨
                - 妈妈的生日是八月二日
                - 以后叫我小满
                - 用户生日是七月十一日
                ## 偏好与习惯
                - 我最喜欢喝乌龙茶
                - 我喜欢蓝色
                - 我不能吃花生
                - 我常用的编辑器是 VS Code
                - 我的咖啡不加糖
                - 我朋友最喜欢喝柠檬水
                - 小林最喜欢喝可乐
                - 我不喝牛奶
                - 我老家在无锡
                """);
            var sample = book.Read();
            void One(string query, string body)
            {
                var hits = MemoryBook.Search(sample, query);
                check(hits.Length == 1 && hits[0].Body.Contains(body), "focused memory query " + query);
            }
            One("我的生日", "七月");
            One("我生日在几月几号", "七月");
            One("我叫什么名字", "小满");
            One("我的昵称", "小满");
            One("你应该怎么称呼我", "小满");
            check(MemoryBook.Search(sample, "我的姓名").Length == 0, "do not infer a legal name from a nickname");
            One("小林的生日", "三月");
            One("母亲的生日是什么时候", "八月");
            One("我妈生日是几月几日", "八月");
            One("我朋友的微信昵称", "小雨");
            One("我常用什么编辑器", "Code");
            One("我不吃什么", "花生");
            One("我不吃什么食物", "花生");
            One("我的家乡在哪里", "无锡");
            One("我的咖啡偏好", "不加糖");
            One("我喜欢什么颜色", "蓝色");
            One("vs code", "Code");
            One("茶", "乌龙茶");
            check(MemoryBook.Search(sample, "我的口味").Length == 2, "food preferences");
            check(MemoryBook.Search(sample, "我的饮食偏好").Length == 2, "include negative food preferences");
            One("我喜欢喝什么", "乌龙茶");
            One("我爱喝什么饮料", "乌龙茶");
            One("小林喜欢喝什么", "可乐");
            check(MemoryBook.Search(sample, "我最喜欢的球队").Length == 0, "no match for generic likes");
            check(MemoryBook.Search(sample, "小张的生日").Length == 0, "no match on common birthday");
            check(MemoryBook.Search(sample, "  ").Length == sample.Entries.Length, "list visible items");
            check(MemoryBook.Search(sample, "*").Length == 0, "wildcard is not an implicit list request");
            check(MemoryBook.Search(sample, "\ud800").Length == 0, "unpaired surrogate in search field");
            sample = book.Save(sample, null, "人物", "我叫李林");
            One("我叫什么名字", "李林");
            One("我叫啥", "李林");
            One("我的姓名是什么", "李林");
            One("我的昵称", "小满");
        }
        finally { fixture.Delete(true); }
    }
}
