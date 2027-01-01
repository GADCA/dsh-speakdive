using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed record Clip(string Id, string Title, string Text, string Group, string Source, string Origin,
    DateTimeOffset Created, DateTimeOffset Updated, string[] Tags, bool Pinned = false, bool Done = false,
    DateTimeOffset? Due = null);

/// <summary>One independent UTF-8 document per item. No side effects when searching
/// or opening an empty library. The source label is display data, never a path to open.</summary>
internal sealed class ClipLibrary(string directory)
{
    internal static readonly string[] Groups = ["灵感", "工作", "学习", "生活", "出行", "待办", "其他"];
    internal static readonly string[] Sources = ["语音", "速记", "剪贴板", "图片", "文件", "链接"];
    internal int SkippedCount { get; private set; }

    // Per reader only. A reminder poller retains just timestamps for unrelated notes.
    // Writes, conflict checks and the final consent check never rely on this cache.
    private sealed record Entry(DateTime Modified, long Size, Clip? Item);
    private readonly object _readLock = new();
    private Dictionary<string, Entry> _cache = [];

    private const int MaxLength = 64000;
    private const string Changed = "这条收藏已被更改或移除，请刷新后再试。";
    private const string Invalid = "收藏文件异常，请检查后再试。";
    private const string Locked = "无法访问收藏目录。请检查本机权限，或稍后再试。";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private static T Safely<T>(Func<T> work)
    {
        try { return work(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { throw new InvalidOperationException(Locked); }
    }

    private static bool SingleLine(string value) => !value.Any(char.IsControl) && value.IndexOfAny(['\u2028', '\u2029']) < 0;
    private static Clip Validate(Clip item)
    {
        if (string.IsNullOrWhiteSpace(item.Text) || item.Text.Length > MaxLength || item.Text.Contains('\0'))
            throw new InvalidOperationException("正文限 1 至 64000 个字符。");
        if (string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 100 || !SingleLine(item.Title))
            throw new InvalidOperationException("标题限一行，最多 100 个字符。");
        if (!Groups.Contains(item.Group) || !Sources.Contains(item.Source) || item.Origin == null ||
            item.Origin.Length > 2048 || !SingleLine(item.Origin))
            throw new InvalidOperationException("请检查收藏分类和来源。");
        if (item.Tags == null || item.Tags.Length > 12 ||
            item.Tags.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > 24 || !SingleLine(t)))
            throw new InvalidOperationException("最多 12 个标签，每个标签限 1 至 24 个字符。");
        try
        {
            Utf8.GetByteCount(item.Title);
            Utf8.GetByteCount(item.Text);
            Utf8.GetByteCount(item.Origin);
            foreach (var tag in item.Tags) Utf8.GetByteCount(tag);
        }
        catch (EncoderFallbackException) { throw new InvalidOperationException("内容中有不完整的字符，请检查后再试。"); }
        return item;
    }

    private static bool ValidId(string? id) => Guid.TryParseExact(id, "N", out var guid) &&
        guid != Guid.Empty && id == guid.ToString("N");

    private string PathFor(string id)
    {
        if (!ValidId(id)) throw new InvalidOperationException(Changed);
        return Path.Combine(directory, $"clip-{id}.json");
    }

    private static void NoLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("收藏目录或文件指向了其他位置。");
    }

    private Clip Load(string id)
    {
        string path = PathFor(id);
        NoLink(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length is 0 or > 512 * 1024) throw new InvalidOperationException(Invalid);
        try
        {
            var item = JsonSerializer.Deserialize<Clip>(file);
            if (item == null || item.Id != id || item.Created == default || item.Updated < item.Created)
                throw new InvalidOperationException(Invalid);
            return Validate(item);
        }
        catch (JsonException) { throw new InvalidOperationException(Invalid); }
    }

    private IEnumerable<Clip> Scan(Dictionary<string, Entry>? next = null, bool fresh = true, bool scheduled = false)
    {
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("clip-*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(file.Name)[5..];
            Clip? item;
            try
            {
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException(Invalid);
                DateTime modified = file.LastWriteTimeUtc;
                long size = file.Length;
                if (!fresh && _cache.TryGetValue(id, out var old) && old.Modified == modified &&
                    old.Size == size && (scheduled || old.Item != null))
                {
                    item = old.Item;
                }
                else item = Load(id);
                if (scheduled && item is not { Done: false, Due: not null }) item = null;
                if (next != null) next[id] = new(modified, size, item);
            }
            catch (FileNotFoundException) { continue; } // removed during enumeration
            catch (InvalidOperationException) { if (next != null) SkippedCount++; continue; }
            if (item != null) yield return next == null ? item : item with { Tags = [.. item.Tags] };
        }
    }

    internal Clip[] Read() => ReadCore(false, false);
    internal Clip[] ReadFresh() => ReadCore(true, false);
    internal Clip[] ReadScheduled() => ReadCore(false, true);

    private Clip[] ReadCore(bool fresh, bool scheduled) => Safely(() =>
    {
        lock (_readLock)
        {
            SkippedCount = 0;
            try { NoLink(directory); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                _cache.Clear();
                return Array.Empty<Clip>();
            }
            var next = new Dictionary<string, Entry>(_cache.Count);
            var clips = Scan(next, fresh, scheduled);
            var items = scheduled ? clips.OrderBy(c => c.Due).ToArray() :
                clips.OrderByDescending(c => c.Pinned).ThenByDescending(c => c.Updated).ThenBy(c => c.Id).ToArray();
            _cache = next;
            return items;
        }
    });

    private FileStream Writer()
    {
        Directory.CreateDirectory(directory);
        NoLink(directory);
        return new FileStream(Path.Combine(directory, ".clips.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    private Clip Current(Clip submitted)
    {
        Clip saved;
        try { saved = Load(submitted.Id); }
        catch (FileNotFoundException) { throw new InvalidOperationException(Changed); }
        if (saved.Updated != submitted.Updated || saved.Created != submitted.Created) throw new InvalidOperationException(Changed);
        return saved;
    }

    internal bool IsCurrent(Clip item) => Safely(() =>
    {
        try
        {
            NoLink(directory);
            var current = Current(item);
            return current.Text == item.Text && current.Title == item.Title;
        }
        catch (Exception e) when (e is InvalidOperationException or DirectoryNotFoundException or FileNotFoundException)
        { return false; }
    });

    internal Clip Save(Clip draft) => Safely(() =>
    {
        if (draft.Id == null || draft.Text == null || draft.Tags == null) throw new InvalidOperationException(Invalid);
        if (string.IsNullOrWhiteSpace(draft.Title) || string.IsNullOrWhiteSpace(draft.Group))
        {
            var auto = Draft(draft.Text, draft.Source, draft.Origin);
            draft = draft with
            {
                Title = string.IsNullOrWhiteSpace(draft.Title) ? auto.Title : draft.Title,
                Group = string.IsNullOrWhiteSpace(draft.Group) ? auto.Group : draft.Group
            };
        }
        draft = Validate(draft with
        {
            Title = draft.Title.Trim(),
            Tags = draft.Tags.Select(t => t?.Trim() ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        });
        using var guard = Writer();
        Clip? old = draft.Id == "" ? null : Current(draft);
        DateTimeOffset now = DateTimeOffset.Now;
        if (old != null && now <= old.Updated)
        {
            if (old.Updated.UtcTicks >= DateTimeOffset.MaxValue.UtcTicks) throw new InvalidOperationException(Invalid);
            now = old.Updated.ToUniversalTime().AddTicks(1);
        }
        var saved = draft with
        {
            Id = old?.Id ?? Guid.NewGuid().ToString("N"), Created = old?.Created ?? now, Updated = now,
            Source = old?.Source ?? draft.Source, Origin = old?.Origin ?? draft.Origin
        };
        if (old == null || old.Text != saved.Text || old.Due != saved.Due)
        {
            string key = DuplicateKey(saved.Text);
            if (Scan().Any(c => c.Id != saved.Id && c.Due == saved.Due && DuplicateKey(c.Text) == key))
                throw new InvalidOperationException("这条内容已经收藏过了。");
        }
        string dest = PathFor(saved.Id);
        string temp = Path.Combine(directory, $".clip-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, saved);
                output.Flush(true);
            }
            if (old == null) File.Move(temp, dest);
            else
            {
                Current(old);
                var previous = File.GetLastWriteTimeUtc(dest);
                if (File.GetLastWriteTimeUtc(temp) <= previous)
                    File.SetLastWriteTimeUtc(temp, previous.AddMilliseconds(1));
                // A same-directory rename keeps the destination visible to the
                // Windows reminder poller while the old stream is still open.
                File.Move(temp, dest, overwrite: true);
            }
            lock (_readLock) _cache.Remove(saved.Id);
            return saved;
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    });

    internal void Delete(Clip current) => Safely(() =>
    {
        using var guard = Writer();
        string path = PathFor(Current(current).Id);
        File.Delete(path);
        lock (_readLock) _cache.Remove(current.Id);
        return true;
    });

    private static string DuplicateKey(string text) => Regex.Replace(text.Trim().Normalize(NormalizationForm.FormKC), @"\s+", " ");

    private static readonly (string Group, string Tag, string Pattern)[] Topics =
    [
        ("待办", "待办", "提醒我|记得要|待办|记得去|别忘了|需要在|截止|到期|交作业|今天要|明天要"),
        ("出行", "停车", "车位|停车|停在|车停|地下车库|泊车"),
        ("工作", "会议", "开会|会议|组会|周会|例会|研讨会|碰头会"),
        ("学习", "论文", "论文|文献|期刊|投稿|审稿|arxiv|doi:|paper"),
        ("学习", "课程", "课程|听课|上课|笔记|考试|复习|作业|讲座"),
        ("学习", "阅读", "阅读|读书|书单|教材|书籍"),
        ("工作", "项目", "项目|方案|需求|开发|代码|进度|客户|评审|交付|汇报|培训|预算|合同"),
        ("出行", "交通", "车次|高铁|车票|火车|飞机|机票|航班|机场|车站|地铁|乘车"),
        ("出行", "旅行", "酒店|民宿|景点|旅行|旅游|行程|出差|路线|攻略|骑行"),
        ("生活", "地址", "地址|住址|收货|门牌|小区|楼栋"),
        ("生活", "纪念日", "生日|纪念|周年"),
        ("生活", "美食", "吃饭|喝茶|餐厅|餐馆|饭店|菜谱|咖啡|美食"),
        ("生活", "日常", "报销|缴费|快递|买菜|购物|取件|包裹|超市|运动|健身|电影"),
        ("灵感", "灵感", "点子|创意|灵感|想法|构思|设想|可以考虑")
    ];

    internal static Clip Draft(string text, string source, string origin = "", string title = "")
    {
        DateTimeOffset now = DateTimeOffset.Now;
        string sample = First(text, 2000);
        string leading = First(text, 200);
        string headline = Regex.Replace(string.IsNullOrWhiteSpace(title)
            ? Regex.Split(leading.TrimStart('#', ' ', '\t', '\r', '\n'), @"[。！？\r\n]")[0] : title, @"\s+", " ").Trim();
        if (string.IsNullOrEmpty(headline) && text.Length > 0) headline = text.Trim();
        headline = First(Regex.Replace(headline, @"\s+", " "), string.IsNullOrWhiteSpace(title) ? 36 : 100);
        string hay = (headline + " " + sample).ToLowerInvariant();
        var matches = Topics.Where(t => Regex.IsMatch(hay, t.Pattern)).ToList();
        var tags = matches.Select(t => t.Tag).Concat(Regex.Matches(sample, @"(?:^|\s)[#＃]([\p{L}\p{N}_-]{1,24})(?=\s|$|[，。])")
            .Select(m => m.Groups[1].Value)).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
        var due = source is "语音" or "速记" or "剪贴板" ? ParseDue(leading, now) : null;
        string group = due != null ? "待办" : matches.FirstOrDefault().Group ?? "其他";
        return new("", headline, text, group, source, origin, now, now, tags, Due: due);
    }

    private static string First(string text, int limit)
    {
        if (limit < 1) return "";
        if (text.Length <= limit) return text;
        return text[..(char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)];
    }

    // Explicit local clocks only. Do not invent a reminder time for “明天开会”.
    private const string Day = @"今天|今日|今晚|明天|明日|明早|明晚|后天|大后天|(?:下|本|这)?(?:周|星期)[一二三四五六日天]|(?:[0-9]{4}年)?[0-9]{1,2}月[0-9]{1,2}[日号]|[0-9]{4}[-/][0-9]{1,2}[-/][0-9]{1,2}";
    private const string Period = "凌晨|清晨|早上|上午|中午|下午|晚上|傍晚";
    private static readonly Regex Clock = new(
        @"(?<![0-9])(?:(?<day>" + Day + @")\s*(?:提醒我|记得|安排在|定在|约在|要在|的)?\s*)?(?:(?<period>" + Period + @")\s*)?" +
        @"(?<hour>[0-9]{1,2}|[零〇一二两三四五六七八九十]{1,3})(?:" +
        @"[:：](?<minute>[0-9]{1,2})(?![0-9])|[点時时](?:钟|(?<minute>半|一刻|三刻|[0-9]{1,2}|[零〇一二三四五六七八九十]{1,3})分?)?)");

    internal static DateTimeOffset? ParseDue(string text, DateTimeOffset now)
    {
        string input;
        try { input = First(text, 200).Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { return null; }
        if (Regex.Match(input, @"^(?:请|帮我|请帮我)?(?:提醒我[，,\s]*)?([0-9]{1,3}|[零一二两三四五六七八九十]{1,3})(分钟|个?小时)(?:之|以)?后") is { Success: true } relative)
        {
            int n = Number(relative.Groups[1].Value);
            if (n is < 1 or > 999 || now.Year >= 9999) return null;
            return now.AddMinutes(relative.Groups[2].Value == "分钟" ? n : n * 60).ToLocalTime();
        }
        var time = Clock.Match(input);
        if (!time.Success) return null;
        string day = time.Groups["day"].Value, period = time.Groups["period"].Value;
        if (day.Length == 0 && Regex.IsMatch(input[..time.Index], "昨天|昨日|前天|上周|上星期")) return null;
        if (day.Length == 0 && period.Length == 0 && !Regex.IsMatch(input, "提醒|待办|记得|开会|组会|截止")) return null;
        var date = day.Length == 0 ? now.Date : DayStart(day, now.Date);
        if (!date.HasValue || ReadClock(time) is not { } at) return null;
        DateTime wall = date.Value.Add(at.ToTimeSpan());
        if (TimeZoneInfo.Local.IsInvalidTime(wall)) return null;
        var offset = TimeZoneInfo.Local.GetUtcOffset(wall);
        if (wall.Ticks - offset.Ticks < 0 || wall.Ticks - offset.Ticks > DateTime.MaxValue.Ticks) return null;
        return new DateTimeOffset(wall, offset);
    }

    private static TimeOnly? ReadClock(Match time)
    {
        string day = time.Groups["day"].Value, period = time.Groups["period"].Value;
        int hour = Number(time.Groups["hour"].Value);
        int minute = time.Groups["minute"].Value switch { "" => 0, "半" => 30, "一刻" => 15, "三刻" => 45, var m => Number(m) };
        if (hour is < 0 or > 23 || minute is < 0 or > 59) return null;
        if (period.Length == 0 && day.EndsWith("晚")) period = "晚上";
        if (period is "下午" or "晚上" or "傍晚" && hour is > 0 and < 12 || period == "中午" && hour is 1 or 2) hour += 12;
        if (period == "凌晨" && hour == 12) hour = 0;
        return new TimeOnly(hour, minute);
    }

    private static bool InPeriod(int hour, string period) => period switch
    {
        "凌晨" => hour < 6,
        "清晨" or "早上" or "上午" or "明早" => hour is >= 5 and < 12,
        "中午" => hour is >= 11 and < 14,
        "下午" => hour is >= 12 and < 18,
        "傍晚" => hour is >= 17 and < 20,
        "晚上" or "今晚" or "明晚" => hour >= 18,
        _ => true
    };

    private static int Number(string number)
    {
        if (int.TryParse(number, out int n)) return n;
        string s = number.Replace('两', '二').Replace('〇', '零').TrimStart('零');
        if (s.Length == 0) return 0;
        int digit = "零一二三四五六七八九".IndexOf(s[0]);
        if (s.Length == 1 && digit >= 0) return digit;
        int ten = s.IndexOf('十');
        if (ten is not (0 or 1) || s.Length > ten + 2 || ten == 1 && digit < 1) return -1;
        int units = s.Length == ten + 1 ? 0 : "零一二三四五六七八九".IndexOf(s[^1]);
        return units < 0 ? -1 : 10 * (ten == 0 ? 1 : digit) + units;
    }

    private static DateTime Monday(DateTime date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    private static DateTime? DayStart(string day, DateTime today)
    {
        if (day is "今天" or "今日" or "今晚") return today;
        if (day is "明天" or "明日" or "明晚" or "明早") return today.AddDays(1);
        if (day == "后天") return today.AddDays(2);
        if (day == "大后天") return today.AddDays(3);
        if (day == "昨天" || day == "昨日") return today.AddDays(-1);
        if (day == "前天") return today.AddDays(-2);
        if (day.Contains("周") || day.Contains("星期"))
        {
            int offset = "一二三四五六日".IndexOf(day.Replace('天', '日')[^1]);
            var date = Monday(today).AddDays(offset);
            return day.StartsWith('下') ? date.AddDays(7) : day.StartsWith('上') ? date.AddDays(-7) :
                (day.StartsWith('周') || day.StartsWith("星期")) && date < today ? date.AddDays(7) : date;
        }
        int[] fields = Regex.Matches(day, "[0-9]+").Select(m => int.Parse(m.Value)).ToArray();
        if (fields.Length is not (2 or 3)) return null;
        try { return new DateTime(fields.Length == 3 ? fields[0] : today.Year, fields[^2], fields[^1]); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static readonly Regex Range = new(Day + @"|昨天|昨日|前天|上(?:周|星期)[一二三四五六日天]?|[下本这](?:周|星期)|[上本这]个月|[上本这]月|最近[一二三四五六七八九十0-9]+天");
    private static (DateTime From, DateTime To)? Window(string date, DateTime today)
    {
        if (date == "") return null;
        if (date.StartsWith("最近"))
        {
            int count = Number(date[2..^1]);
            return count is >= 1 and <= 365 ? (today.AddDays(1 - count), today.AddDays(1)) : null;
        }
        if (date.EndsWith('周') || date.EndsWith("星期"))
        {
            var from = Monday(today).AddDays(date.StartsWith('上') ? -7 : date.StartsWith('下') ? 7 : 0);
            return (from, from.AddDays(7));
        }
        if (date.EndsWith('月'))
        {
            var from = new DateTime(today.Year, today.Month, 1).AddMonths(date.StartsWith('上') ? -1 : 0);
            return (from, from.AddMonths(1));
        }
        var start = DayStart(date, today);
        return start.HasValue && start.Value < DateTime.MaxValue.Date ? (start.Value, start.Value.AddDays(1)) : null;
    }

    private static readonly Regex SourceName = new("剪贴板|剪切板|语音(?!识别|合成|助手|模型)|速记|截图|图片|照片|文件(?!夹)|链接|网址");
    private static string SourceFilter(string q) => SourceName.Match(q).Value switch
    {
        "剪切板" => "剪贴板", "截图" or "照片" => "图片", "网址" => "链接", var source => source
    };

    // Keep the original body and its offsets intact when matching related terms.
    private static readonly string[][] Synonyms =
    [
        ["停车", "停车位", "泊车", "车位", "车库", "车停", "车子停", "停在"],
        ["论文", "文献", "期刊", "paper", "arxiv"],
        ["会议", "开会", "组会", "周会", "例会", "碰头会"],
        ["组会", "课题组会议", "小组会议"],
        ["灵感", "点子", "创意", "想法", "构思"],
        ["住址", "地址", "收货地址"],
        ["旅行", "旅游", "行程"],
        ["航班", "机票", "飞机"],
        ["美食", "饭店", "餐馆", "餐厅"]
    ];

    private static readonly Regex Discussion = new(@"(?:讨论|讲|说|聊|提到|谈)(?:了|过)?(?:些?什么|哪些)");
    private static readonly string[] Decisions = ["讨论", "决定", "议题", "议程", "结论", "提到", "纪要", "汇报", "交流", "聊了", "讲了"];

    private static string[][] Terms(string query)
    {
        if (Range.IsMatch(query)) query = Regex.Replace(Clock.Replace(query, " "), Period, " ");
        string q = Discussion.Replace(SourceName.Replace(Range.Replace(query, " "), " "), " ");
        q = Regex.Replace(q, "(?<=会)的?(?:时间|地点|安排)(?=$|[是在哪？?])", " ");
        q = Regex.Replace(q, "停车的位置|停车位置|停车位|车子?停|停的车|(?<!停)车子?(?=在哪)", "停车");
        q = Regex.Replace(q,
            "帮我|请问|给我|找一下|查一下|搜一下|看一下|告诉我|搜索|查找|看看|找找|找出|查询|我想看|我之前|我曾经|我的|我记|我存|" +
            "是什么时候|什么时候|几点钟?|在?哪[儿里]|在哪|哪(?=了)|是什么|(?:还|都)?有(?:哪些|什么|几个)|些?什么|哪些|多少|怎么样|还记得|关于|相关|" +
            "[上下]一?次|最近|刚刚|之前|收藏|记录|记下|保存|收集|添加|导入|粘贴|复制|记过|记(?=的|了)|存(?=的|了)|" +
            "全部|所有|内容|条目|待办事项|待办|未完成|已完成|没完成|没做完|置顶|来自|从|我|了|的|吗|呢|啊", " ");
        q = Regex.Replace(q, "(论文|文献|会议|开会|组会|停车|工作|学习|灵感|出行|生活|项目|阅读|课程)", " $1 ");
        return Regex.Split(q, @"[\s\p{P}\p{S}]+").Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(16).Select(term => Synonyms.FirstOrDefault(set => set[0] == term) ?? [term]).ToArray();
    }

    private static int Score(Clip c, string[][] terms, bool discussion)
    {
        int total = discussion && Decisions.Any(c.Text.Contains) ? 8 : 0;
        if (terms.Length == 0) return total;
        string metadata = string.Join(' ', c.Tags) + " " + c.Group + " " + c.Origin;
        foreach (string[] set in terms)
        {
            int best = 0;
            foreach (string word in set)
            {
                var comparison = ComparisonFor(word);
                int weight = c.Title.Contains(word, comparison) ? 8 :
                    metadata.Contains(word, comparison) ? 6 : c.Text.Contains(word, comparison) ? 4 : 0;
                if (weight > 0) best = Math.Max(best, weight + (word == set[0] ? 2 : 0));
                if (best == 10) break;
            }
            if (best == 0) return -1;
            total += best;
        }
        return total;
    }

    private static StringComparison ComparisonFor(string word)
    {
        foreach (char ch in word)
            if (char.IsLower(ch) || char.IsUpper(ch)) return StringComparison.OrdinalIgnoreCase;
        return StringComparison.Ordinal;
    }

    internal static Clip[] Search(IEnumerable<Clip> items, string query, DateTimeOffset? now = null)
    {
        string q = First(query.Trim(), 512);
        var clock = now ?? DateTimeOffset.Now;
        string date = Range.Match(q).Value;
        var window = Window(date, clock.Date);
        if (date != "" && window == null) return [];
        string source = SourceFilter(q);
        bool history = Regex.IsMatch(q, "收藏|保存|记录|记下|记的|记了|存的|存了|导入|添加");
        bool next = Regex.IsMatch(q, "下一?次") ||
            !history && !window.HasValue && Regex.IsMatch(q, "(?:组会|例会|周会|会议|开会)的?是?(?:时间|什么时候|几点)");
        bool todo = q.Contains("待办");
        bool pinned = q.Contains("置顶");
        bool? done = Regex.IsMatch(q, "未完成|没完成|没做完") ? false : q.Contains("已完成") ? true : null;
        var specified = window.HasValue ? Clock.Match(q) : Match.Empty;
        var at = specified.Success ? ReadClock(specified) : null;
        if (specified.Success && at == null) return [];
        string period = Regex.Match(q, Period + "|明早|明晚|今晚").Value;
        bool byDue = !history && window.HasValue && (window.Value.From > clock.Date ||
            (todo || specified.Success || period != "") && window.Value.From == clock.Date || Regex.IsMatch(q, "到期|截止|要做|安排"));
        string[][] terms = Terms(byDue ? Regex.Replace(q, "到期|截止|要做|安排", " ") : q);
        bool Matches(Clip c)
        {
            if (source != "" && c.Source != source || pinned && !c.Pinned) return false;
            if ((todo || done != null) && c.Group != "待办" && c.Due == null) return false;
            if (done.HasValue && c.Done != done.Value || next && (c.Done || c.Due < clock)) return false;
            if (!window.HasValue) return true;
            if ((byDue ? c.Due : c.Created)?.LocalDateTime is not { } dateTime) return false;
            if (dateTime < window.Value.From || dateTime >= window.Value.To) return false;
            return at.HasValue ? dateTime.Hour == at.Value.Hour && dateTime.Minute == at.Value.Minute :
                InPeriod(dateTime.Hour, period);
        }

        bool discussion = Discussion.IsMatch(q);
        var ranked = items.Where(Matches).Select(c => (Item: c, Score: Score(c, terms, discussion))).Where(p => p.Score >= 0);
        bool browse = terms.Length == 0 && date == "" && !next && !q.Contains("最近");
        return ranked.OrderBy(p => next || byDue ? p.Item.Due ?? DateTimeOffset.MaxValue : DateTimeOffset.MinValue)
            .ThenByDescending(p => p.Score).ThenByDescending(p => browse && p.Item.Pinned)
            .ThenByDescending(p => browse ? p.Item.Updated : p.Item.Created).ThenBy(p => p.Item.Id)
            .Select(p => p.Item).ToArray();
    }

    internal static string Excerpt(Clip item, string query, int max = 200) => ExcerptFor(query, max)(item);

    internal static Func<Clip, string> ExcerptFor(string query, int max = 200)
    {
        string q = First(query, 512);
        string[][] terms = string.IsNullOrWhiteSpace(q) ? [] : Terms(q);
        if (Discussion.IsMatch(q)) terms = [.. terms, Decisions];
        return item => ExcerptCore(item, terms, max);
    }

    private static string ExcerptCore(Clip item, string[][] terms, int max)
    {
        if (max <= 0) return "";
        var body = item.Text.AsSpan().Trim();
        var best = body;
        int top = 0, focus = 0;
        if (terms.Length > 0)
        {
            foreach (var sentence in Regex.EnumerateMatches(body, @"[^。！？\r\n；]+[。！？；]?"))
            {
                var line = body.Slice(sentence.Index, sentence.Length);
                int score = 0, first = line.Length;
                foreach (var set in terms)
                {
                    foreach (string word in set)
                    {
                        int at = line.IndexOf(word, ComparisonFor(word));
                        if (at < 0) continue;
                        score += word == set[0] ? 3 : 2;
                        first = Math.Min(first, at);
                        break;
                    }
                }
                if (score <= top) continue;
                best = line;
                top = score;
                focus = first;
                if (score == terms.Length * 3) break;
            }
        }
        int start = Math.Clamp(focus - max / 3, 0, Math.Max(0, best.Length - max));
        if (start > 0 && char.IsLowSurrogate(best[start])) start++;
        int count = Math.Min(max, best.Length - start);
        if (count > 0 && char.IsHighSurrogate(best[start + count - 1])) count--;
        return best.Slice(start, count).Trim().ToString();
    }
}
