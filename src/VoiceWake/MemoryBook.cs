using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed record MemoryEntry(string Id, string Section, string Body);
internal sealed record MemorySnapshot(string Revision, MemoryEntry[] Entries);

/// <summary>One local Markdown file. IDs are positions within a specific revision, never persisted.</summary>
internal sealed class MemoryBook(string directory)
{
    internal static readonly string[] Sections = ["人物", "偏好与习惯", "其他"];
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int MaxBytes = 1024 * 1024;
    private const string Changed = "记忆库已有改动，请刷新后再试。";
    private const string Invalid = "记忆文件为空或格式异常。请检查 MEMORY.md 的内容和 UTF-8 编码。";
    private const string Template = "# 语音助手长期记忆\n\n## 人物\n\n## 偏好与习惯\n\n## 其他\n";
    private readonly string _file = Path.Combine(directory, "MEMORY.md");

    // Keep exact spans instead of rebuilding a user's notes from the visible list.
    private sealed record Line(MemoryEntry Entry, int Start, int End, int BodyStart);
    private sealed record Document(MemorySnapshot Snapshot, string Text, List<Line> Lines,
        Dictionary<string, int> InsertAfter, string Eol, bool HasHeading);

    private static Document Parse(string text, string revision)
    {
        var lines = new List<Line>();
        var sections = new Dictionary<string, int>();
        string section = "其他", fence = "";
        bool comment = false, hasHeading = false;
        int start = text.StartsWith('\uFEFF') ? 1 : 0; // retain any UTF-8 BOM
        while (start < text.Length)
        {
            int offset = start;
            int next = text.IndexOfAny(['\r', '\n'], offset);
            int end = next < 0 ? text.Length : next;
            start = next < 0 ? end : next + 1;
            if (next >= 0 && text[next] == '\r' && start < text.Length && text[start] == '\n') ++start;
            string raw = text[offset..end];
            string row = raw.TrimStart(' ').TrimEnd();
            bool indented = raw.StartsWith("    ") || row.StartsWith('\t');
            if (fence.Length > 0)
            {
                if (!indented && row.Length >= fence.Length && row.All(c => c == fence[0])) fence = "";
                continue;
            }
            if (comment || row.Contains("<!--"))
            {
                comment = row.LastIndexOf("-->", StringComparison.Ordinal) <= row.LastIndexOf("<!--", StringComparison.Ordinal);
                continue;
            }
            if (row.Length == 0 || indented) continue;
            var marker = Regex.Match(row, @"^(\x60{3,}|~{3,})");
            if (marker.Success) { fence = marker.Value; continue; }
            if (row[0] == '#')
            {
                hasHeading = true;
                section = row.TrimStart('#').Trim();
                if (section.Length == 0) section = "其他";
                sections[section] = start;
                continue;
            }
            if (row.Length < 3 || row[0] is not ('-' or '*' or '+') || !char.IsWhiteSpace(row[1])) continue;
            var body = row[1..].TrimStart();
            var entry = new MemoryEntry(revision + "/" + offset, section, body);
            lines.Add(new(entry, offset, start, offset + raw.IndexOf(row, StringComparison.Ordinal) + row.Length - body.Length));
            sections[section] = start;
        }
        if (comment || fence.Length != 0 || sections.Count == 0 || text.Contains('\0'))
            throw new InvalidOperationException(Invalid);
        var eol = Regex.Match(text, @"\r\n?|\n");
        return new(new(revision, lines.Select(l => l.Entry).ToArray()), text, lines, sections,
            eol.Success ? eol.Value : "\n", hasHeading);
    }

    private Document Load()
    {
        try
        {
            if ((File.GetAttributes(Path.GetDirectoryName(_file)!) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("记忆目录指向其他位置，请检查本机目录。");
            if ((File.GetAttributes(_file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("记忆文件指向其他位置，请检查本机目录。");
            using var file = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > MaxBytes) throw new InvalidOperationException("记忆文件超过 1 MB，请先整理文件。");
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return Parse(Utf8.GetString(bytes), Convert.ToHexString(SHA256.HashData(bytes)));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Parse(Template, "new");
        }
    }

    private static MemorySnapshot Safely(Func<MemorySnapshot> operation)
    {
        try { return operation(); }
        catch (Exception ex) when (ex is DecoderFallbackException or EncoderFallbackException)
        {
            throw new InvalidOperationException(Invalid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidOperationException("无法访问记忆文件，请检查权限或稍后刷新。");
        }
    }

    internal MemorySnapshot Read() => Safely(() => Load().Snapshot);

    internal MemorySnapshot Save(MemorySnapshot source, string? id, string section, string body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Any(char.IsControl) || body.IndexOfAny(['\u2028', '\u2029']) >= 0 ||
            body.Contains("<!--") || body.Trim().Length > 240)
            throw new InvalidOperationException("请输入一行 1 到 240 字的内容，不含控制符或注释。");
        return Change(source, id, section, body.Trim());
    }

    internal MemorySnapshot Delete(MemorySnapshot source, string id)
    {
        if (string.IsNullOrEmpty(id)) throw new InvalidOperationException(Changed);
        return Change(source, id, "", null);
    }

    private MemorySnapshot Change(MemorySnapshot source, string? id, string section, string? body) => Safely(() =>
    {
        var dir = Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("记忆目录指向其他位置，请检查本机目录。");
        // Serialize clients, including other processes. Never delete another writer's lock.
        using var guard = new FileStream(Path.Combine(dir.FullName, ".speakdive.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        var doc = Load();
        if (source.Revision != doc.Snapshot.Revision) throw new InvalidOperationException(Changed);
        if (source.Revision != "new" && (File.GetAttributes(_file) & FileAttributes.ReadOnly) != 0)
            throw new InvalidOperationException("记忆文件为只读，无法保存改动。");
        var line = id == null ? null : doc.Lines.FirstOrDefault(l => l.Entry.Id == id)
            ?? throw new InvalidOperationException(Changed);
        if (body != null)
        {
            if (!Sections.Contains(section) && !doc.InsertAfter.ContainsKey(section))
                throw new InvalidOperationException("请选择已有分类。");
            var key = Key(body);
            if (key.Length == 0) throw new InvalidOperationException("请输入要保存的内容。");
            if (doc.Lines.Any(l => l != line && Key(l.Entry.Body) == key))
                throw new InvalidOperationException("这条记忆已经保存过了。");
        }

        var text = doc.Text;
        if (line != null && section == line.Entry.Section && body != null)
            text = text.Remove(line.BodyStart, line.Entry.Body.Length).Insert(line.BodyStart, body);
        else
        {
            if (line != null) text = text.Remove(line.Start, line.End - line.Start);
            if (body != null)
            {
                var eol = doc.Eol;
                if (!doc.InsertAfter.TryGetValue(section, out int at))
                {
                    text += eol + "## " + section + eol;
                    at = text.Length;
                }
                else if (line != null && at >= line.End) at -= line.End - line.Start;
                var prefix = at > 0 && text[at - 1] is not ('\n' or '\r') ? eol : "";
                text = text.Insert(at, prefix + "- " + body + eol);
            }
            // A legacy notebook may contain only bullets and no headings.
            else if (doc.Lines.Count == 1 && !doc.HasHeading)
                text += doc.Eol + "## 其他" + doc.Eol;
        }
        var bytes = Utf8.GetBytes(text);
        if (bytes.Length > MaxBytes) throw new InvalidOperationException("保存后会超过 1 MB，请先整理记忆。");
        var result = Parse(text, Convert.ToHexString(SHA256.HashData(bytes))).Snapshot;
        string temp = Path.Combine(dir.FullName, $".memory-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            // Detect edits made in a text editor while the new file was prepared.
            if (Load().Snapshot.Revision != source.Revision) throw new InvalidOperationException(Changed);
            if (source.Revision == "new") File.Move(temp, _file);
            else File.Replace(temp, _file, null);
            return result;
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    });

    private static string Key(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"\s+", " ")
        .Trim().TrimEnd('。', '.', '！', '!').ToLowerInvariant();

    private static string Canonical(string key) => key
        .Replace("母亲", "妈妈").Replace("老妈", "妈妈").Replace("妈咪", "妈妈").Replace("我妈的", "妈妈的").Replace("我妈生", "妈妈生")
        .Replace("父亲", "爸爸").Replace("老爸", "爸爸").Replace("我爸的", "爸爸的").Replace("我爸生", "爸爸生")
        .Replace("妻子", "老婆").Replace("太太", "老婆").Replace("丈夫", "老公").Replace("爱人", "配偶")
        .Replace("出生日期", "生日").Replace("生辰", "生日").Replace("诞辰", "生日").Replace("哪天出生", "生日")
        .Replace("叫什么名字", "姓名").Replace("叫啥名字", "姓名").Replace("我叫什么", "我的姓名").Replace("我叫啥", "我的姓名")
        .Replace("我叫", "我的姓名").Replace("名字", "姓名")
        .Replace("怎么叫我", "我的昵称").Replace("叫我", "我的昵称").Replace("怎么称呼我", "我的昵称")
        .Replace("喊我", "我的昵称").Replace("称呼我", "我的昵称")
        .Replace("称呼", "昵称").Replace("小名", "昵称").Replace("绰号", "昵称").Replace("老家", "家乡")
        .Replace("饮料", "饮品").Replace("饮食", "口味").Replace("不喜欢吃", "不吃")
        .Replace("不能吃", "不吃").Replace("不爱吃", "不吃").Replace("忌口", "不吃")
        .Replace("不爱喝", "不喝").Replace("不喜欢喝", "不喝").Replace("不能喝", "不喝")
        .Replace("喜好", "喜欢").Replace("偏好", "喜欢").Replace("爱喝", "喜欢喝").Replace("爱吃", "喜欢吃")
        .Replace("通常喝", "喜欢喝").Replace("通常吃", "喜欢吃").Replace("常喝", "喜欢喝").Replace("常吃", "喜欢吃")
        .Replace("不爱", "不喜欢").Replace("最爱", "最喜欢").Replace("我爱", "我喜欢");

    private static readonly Regex Relative = new(
        @"朋友|同事|老师|同学|同桌|导师|客户|妈妈|爸爸|兄弟|姐妹|哥哥|弟弟|姐姐|妹妹|儿子|女儿|孩子|宝宝|老婆|老公|配偶|对象|奶奶|爷爷|外婆|外公|宠物");
    private static readonly Regex OtherPreference = new(
        @"^(?!我|不|很|比较|本人|用户|自己|最|通常|常用|平时|一般|每天|早餐|午餐|晚餐)[\p{L}]{1,8}(?:喜欢|不吃|不喝|常用|的(?:口味|饮品|咖啡|颜色))");
    private static readonly Regex SelfLabel = new(
        @"^(?:以后|请|希望|平时|记住|可以|应该|请你|助手|通常|大家|家人|都|用户|本人|我|自己|的|微信|叫|是|[:： ])*(?:昵称|姓名|生日)",
        RegexOptions.NonBacktracking);
    private static readonly Regex SplitQuery = new(
        @"(不吃|不喝|不喜欢|昵称|姓名|生日|口味|饮品|颜色|喝|吃)|" +
        @"(?:你还记得|你记得|还记得|记得|记住|请问|告诉我|帮我查一下|查一下|关于|用户|本人|自己|我的|我|你(?:应该|该|要)?|的|是|" +
        @"有哪几种|有哪些|哪些|多少|在?几月几[日号]|在?几号|在?哪天|在?哪里|哪一个|哪个|什么时候|叫?什么|啥|吗|么|呢|呀|啊|吧|" +
        @"最喜欢|喜欢|最?常用|平时|一般|通常|用的|[^\p{L}\p{N}]+)");

    private static bool Match(string word, string fact) => word switch
    {
        "喝" or "饮品" => Regex.IsMatch(fact, @"喝|饮品|咖啡|拿铁|美式|茶|牛奶|果汁|豆浆|可乐|汽水|啤酒|苏打水"),
        "口味" or "吃" or "食物" => Regex.IsMatch(fact, @"口味|吃|食物|辣|香菜|清淡|甜|咸|酸|忌口|少糖|无糖|不加糖|少冰|去冰"),
        "颜色" => Regex.IsMatch(fact, @"颜色|[红橙黄绿青蓝紫粉白黑灰棕]色"),
        "配偶" => Regex.IsMatch(fact, @"配偶|老婆|老公"),
        "不喜欢" => Regex.IsMatch(fact, @"不喜欢|讨厌"),
        _ => fact.Contains(word, StringComparison.Ordinal)
    };

    /// <summary>All informative terms must match the same fact. Never score a hit solely
    /// on generic "喜欢", a shared section, or a coincidental pair of characters.</summary>
    internal static MemoryEntry[] Search(MemorySnapshot snapshot, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return snapshot.Entries;
        if (query.Length > 512) return [];
        string literal;
        try { literal = Key(query); }
        catch (ArgumentException) { return []; } // an incomplete UTF-16 edit in the search box
        if (literal.Length == 0 || literal == "*") return [];
        var q = Canonical(literal);
        var terms = SplitQuery.Split(q).Where(s => s.Length > 0).Distinct().ToArray();
        bool personal = Regex.IsMatch(q.Replace("告诉我", "").Replace("帮我查一下", ""), "我|本人|用户|自己") && !Relative.IsMatch(q);
        bool preference = q.Contains("喜欢") && !q.Contains("不喜欢");
        bool positive = preference && !Regex.IsMatch(literal, "偏好|喜好");
        bool asksTaste = positive && terms.Any(t => t is "喝" or "吃" or "饮品" or "颜色");
        bool asksLabel = personal && terms.Length == 1 && terms[0] is "生日" or "姓名" or "昵称";
        bool asksName = asksLabel && terms[0] == "姓名";
        int Score(MemoryEntry entry)
        {
            var exact = Key(entry.Body);
            if (exact == literal) return 5;
            var fact = Canonical(exact);
            if (personal && (Relative.IsMatch(fact) || OtherPreference.IsMatch(fact))) return 0;
            if (asksLabel && !SelfLabel.IsMatch(fact)) return 0;
            if (positive && Regex.IsMatch(fact, "不喝|不吃|不喜欢|讨厌|过敏")) return 0;
            if (exact.Contains(literal)) return 4;
            if (asksName && fact.Contains("姓名")) return 4;
            if (asksName && !literal.Contains("姓名") && fact.Contains("昵称")) return 1;
            if (terms.Length == 0)
                return preference && (entry.Section == "偏好与习惯" || fact.Contains("喜欢")) ? 1 : 0;
            if (!terms.All(t => Match(t, fact))) return 0;
            if (asksTaste && fact.Contains("喜欢")) return 4;
            return terms.All(t => fact.Contains(t)) ? 3 : 2;
        }
        var hits = snapshot.Entries.Select(entry => (entry, score: Score(entry))).Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ToArray();
        // When the user saved a specific preference, a passing mention of the same topic
        // (e.g. "咖啡不加糖") should not become another answer to "我喜欢喝什么".
        int threshold = (asksTaste || asksName) && hits.FirstOrDefault().score >= 4 ? 4 : 1;
        return hits.TakeWhile(x => x.score >= threshold).Select(x => x.entry).DistinctBy(x => Key(x.Body)).ToArray();
    }
}
