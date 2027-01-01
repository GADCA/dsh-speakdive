using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace VoiceWake;

/// <summary>
/// Query-projected sparse vectors. Only count the dimensions present in this question,
/// and compute document frequencies over the filtered scope, never other collections.
/// Each result uses a dense cluster of actual occurrences as its supporting passage.
/// </summary>
internal sealed class ClipSearch
{
    // A concept is one vector dimension, regardless of how many aliases a note repeats.
    // Keep confusable things (e.g. picking up lunch vs. picking up a parcel) separate.
    private static readonly string[][] Concepts =
    [
        ["停车", "停车位", "车位", "车库", "地库", "车停", "车子停", "车放", "车子放", "车搁", "车子搁", "泊车", "停放", "找车", "取车", "停的车"],
        ["组会", "课题组会议", "课题组开会", "组里开会", "小组会议", "小组开会", "组里碰头", "组里讨论"],
        ["会议", "开会", "组会", "周会", "例会", "碰头会", "讨论会", "参会", "开个会"],
        ["老师", "导师", "教授", "指导教师", "指导老师", "博导"],
        ["论文", "小论文", "文献", "期刊", "paper", "arxiv", "学术文章", "稿子", "文章", "初稿", "稿件", "投稿"],
        ["修改", "怎么改", "改什么", "改哪里", "要改", "改哪些", "让改", "改动", "修订", "修改意见", "返修", "反馈", "批注", "建议", "意见", "补充", "重写", "修正", "调整", "改稿"],
        ["灵感", "点子", "创意", "想法", "构思"],
        ["地址", "住址", "收货地址", "寄到", "寄往"],
        ["旅行", "旅游", "行程", "度假"],
        ["航班", "机票", "飞机", "登机", "乘机", "起飞"],
        ["高铁", "动车", "火车票", "车次", "列车", "乘火车"],
        ["住宿", "酒店", "宾馆", "旅馆", "民宿", "入住", "住哪", "住的地方"],
        ["美食", "饭店", "餐馆", "餐厅", "吃饭的地方"],
        ["出租车", "打车", "叫车", "网约车", "滴滴", "的士", "打的", "出租汽车", "出租费", "打了个车"],
        ["出差", "差旅", "因公出行", "公务出行", "外地开会", "外地办事", "外地参会", "公出"],
        ["报销", "报账", "报帐", "报掉", "走账", "走财务", "垫付", "报回来", "找财务", "费用申请", "核销", "报费用", "怎么报", "才能报"],
        ["发票", "开票", "票据", "电子票", "收据", "报销凭证", "开发票", "开张票"],
        ["外卖", "点餐", "取餐", "餐食", "餐柜", "餐品", "送餐", "美团", "饿了么", "送来的饭", "点的饭", "骑手", "点的午饭", "点的午餐", "点的吃的"],
        ["快递", "包裹", "快件", "取件", "取货", "丰巢", "菜鸟", "驿站", "快递柜", "提货", "自提"],
        ["看病", "挂号", "门诊", "医生", "复诊", "就诊", "大夫", "诊所", "医院"],
        ["无人机", "四旋翼", "多旋翼", "飞行器", "uav", "drone"],
        ["避障", "绕开障碍物", "躲避障碍物", "避开障碍物", "防撞", "避免碰撞"],
        ["扰动", "抗扰", "风扰", "抗风", "风吹", "侧风", "大风", "风大", "有风", "刮风", "风里", "阵风"],
        ["稳定", "稳住", "平稳", "保持平衡", "保持稳定", "稳下来", "飞稳", "稳稳"],
        ["采样周期", "采样间隔", "采样率", "采样频率", "采一次", "采样时间"]
    ];

    private static readonly Regex ConceptPattern = new(string.Join('|', Concepts.SelectMany(c => c)
        .Distinct().OrderByDescending(w => w.Length).Select(Regex.Escape)), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex Discussion = new(@"(?:讨论|讲|说|聊|提到|谈)(?:了|过)?(?:些?什么|哪些|啥)|拍板|敲定|怎么定");
    private static readonly string[] Decisions = ["讨论", "决定", "议题", "议程", "结论", "提到", "汇报", "交流", "聊了", "讲了", "敲定", "拍板", "确定"];
    private static readonly Regex Teacher = new(
        @"([赵钱孙李周吴郑王冯陈蒋沈韩杨朱秦许何吕张曹林马胡徐高刘黄罗唐郭梁宋谢潘邓肖熊龚袁丁田苏叶])(?:老师|导师|教授)");
    private static readonly Regex Context = new(
        @"[这那](?:件事|笔钱|份材料|篇资料|个问题|段话)|(?:准备|提交|提供|带)(?:哪些|什么)(?:材料|资料|东西)|" +
        @"(?:放|送|摆)?[在到]?哪(?:一?个)?(?:位置|门口|柜子|柜|架子|楼层|地方|区)|(?:上次|刚才|原来)?(?:看过|提起|谈到|讲过|聊过|说的)");
    private static readonly Regex Noise = new(
        "帮我|请问|给我|找一下|查一下|搜一下|看一下|告诉我|搜索|查找|看看|找找|找出|查询|我想看|我之前|我曾经|我的|我记|我存|" +
        "是什么时候|什么时候|几点钟?|在?哪[个一]?[层区楼]|第?几层|在?哪[儿里]|在哪|哪(?=了)|是什么|(?:还|都)?有(?:哪些|什么|几个)|些?什么|哪些|多少|怎么样|还记得|关于|相关|" +
        "[上下]一?[次回]|上一条|最近|最新|刚刚|之前|收藏|记录|记下|保存|收集|添加|导入|粘贴|复制|记过|记(?=的|了)|存(?=的|了)|" +
        "全部|所有|内容|条目|待办事项|待办|未完成|已完成|没完成|没做完|置顶|来自|刚才|先前|前面|当时|当初|记得|到底|有关|有关的|方面|" +
        "那[个份条篇次张些天会]|这[个份条篇次张些]|一[个份条篇次张些]|说过|提过|最后|怎么|哪里|位置|地方|放在|放到|停在|想问|想知道|需要|有没有|能不能|麻烦|来着|" +
        "送来|送到|小哥|东西|应该|" +
        "从|我|了|的|吗|呢|啊|嘛|呀|啥|请|给|说|要|让|问|该|过|得|到|里|找|查|和|跟|与|是|有|在|去|把|哪|还");

    private enum Kind { Phrase, Concept, Identifier, Bigram, Trigram, Boost }
    private sealed record Feature(Kind Kind, string[] Words, double Weight);
    private readonly Feature[] _features;
    private readonly string _query;
    private readonly Regex? _clock;
    internal bool Empty => _features.Length == 0;

    internal ClipSearch(string query, string words, string[] phrases, Regex? clock)
    {
        _query = query;
        _clock = clock;
        List<Feature> features = [];
        foreach (string phrase in phrases) features.Add(new(Kind.Phrase, [phrase], 5));
        bool discussion = Discussion.IsMatch(words);
        words = Discussion.Replace(words, " ");
        words = Regex.Replace(words, "(?<=会)的?(?:时间|地点|安排)(?=$|[是在哪？?])", " ");
        words = Regex.Replace(words, "停车的位置|停车位置|车子?是?(?:停|放|搁)|停的车|(?<!停)车子?(?=在哪)", "停车");
        if (words.Contains("停车")) words = words.Replace("地下", " ");
        if (Regex.IsMatch(words, "论文|稿子|文章|初稿|稿件")) words = words.Replace("老板", "导师");
        words = Teacher.Replace(words, match =>
        {
            string name = match.Groups[1].Value;
            features.Add(new(Kind.Concept, [name + "老师", name + "导师", name + "教授"], 3.5));
            return " ";
        });
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        words = ConceptPattern.Replace(words, match =>
        {
            string[] set = Concepts.First(group => group.Contains(match.Value, StringComparer.OrdinalIgnoreCase));
            if (seen.Add(set[0])) features.Add(new(Kind.Concept, set, 2.2));
            return " ";
        });
        if (features.Count > 0) words = Context.Replace(words, " ");
        words = Noise.Replace(words, " ");
        if (discussion) features.Add(new(features.Count == 0 ? Kind.Concept : Kind.Boost, Decisions, 1.6));

        foreach (Match token in Regex.Matches(words, @"[a-zA-Z0-9]+(?:[._-][a-zA-Z0-9]+)*|[\u3400-\u9fff]+"))
        {
            string term = token.Value;
            if (char.IsAscii(term[0]))
            {
                if (seen.Add(term)) features.Add(new(Kind.Identifier, [term], 2.4));
                continue;
            }
            if (term.Length == 1 && words.Trim() == term && features.Count == 0)
                features.Add(new(Kind.Phrase, [term], 1));
            for (int size = 2; size <= 3; size++)
            for (int start = 0; start + size <= term.Length; start++)
            {
                string gram = term.Substring(start, size);
                if (seen.Add(gram)) features.Add(size == 2 ? new(Kind.Bigram, [gram], 1) : new(Kind.Trigram, [gram], .7));
            }
        }
        _features = features.ToArray();
    }

    private readonly record struct Occurrence(int Start, int End, int Index);
    private readonly record struct Passage(int Start, int End);
    private sealed record Projection(Clip Item, byte[] Counts, bool[] Local, Passage Passage);
    private sealed record Evidence(WeakReference<string> Query, Passage Span);
    private static readonly ConditionalWeakTable<Clip, Evidence> EvidenceByItem = new();

    private static int IndexOf(ReadOnlySpan<char> text, string word, bool wholeId)
    {
        var comparison = StringComparison.Ordinal;
        foreach (char ch in word)
            if (char.IsAsciiLetter(ch)) { comparison = StringComparison.OrdinalIgnoreCase; break; }
        int start = 0;
        while (start < text.Length)
        {
            int index = text[start..].IndexOf(word, comparison);
            if (index < 0) return -1;
            index += start;
            int end = index + word.Length;
            if (!wholeId || (index == 0 || !char.IsAsciiLetterOrDigit(text[index - 1])) &&
                (end == text.Length || !char.IsAsciiLetterOrDigit(text[end]))) return index;
            start = index + 1;
        }
        return -1;
    }

    private Projection? Project(Clip item, bool enforce, int[]? frequencies = null)
    {
        string meta = item.Group + " " + string.Join(" ", item.Tags) + " " + item.Origin;
        List<Occurrence> events = [];
        byte[] counts = new byte[_features.Length];
        bool[] local = new bool[_features.Length];
        int grams = 0, matched = 0;
        bool accepted = true;
        for (int i = 0; i < _features.Length; i++)
        {
            var f = _features[i];
            int count = 0;
            foreach (string word in f.Words)
            {
                bool identifier = char.IsAsciiLetterOrDigit(word[0]) && char.IsAsciiLetterOrDigit(word[^1]);
                bool inTitle = IndexOf(item.Title, word, identifier) >= 0;
                if (inTitle || f.Kind != Kind.Phrase && IndexOf(meta, word, identifier) >= 0) count = Math.Max(count, 1);
                int from = 0;
                for (int hits = 0; hits < 32; hits++)
                {
                    int at = IndexOf(item.Text.AsSpan(from), word, identifier);
                    if (at < 0) break;
                    at += from;
                    from = at + word.Length;
                    events.Add(new(at, from, i));
                    count++;
                }
            }
            if (count > 0)
            {
                counts[i] = (byte)Math.Min(4, count);
                if (frequencies != null) frequencies[i]++;
            }
            else if (f.Kind is Kind.Concept or Kind.Phrase or Kind.Identifier) accepted = false;
            if (f.Kind == Kind.Bigram) { grams++; if (count != 0) matched++; }
        }
        if (enforce && (!accepted || matched < grams * .56)) return null;
        // A nearby clock may be in the next sentence. Prefer that cluster to a
        // matching section heading, without making a timestamp a required word.
        if (_clock != null && events.Count > 0)
            foreach (var time in _clock.EnumerateMatches(item.Text))
                events.Add(new(time.Index, time.Index + time.Length, _features.Length));
        Passage best = Locate(events, local);
        return new(item, counts, local, best);
    }

    // Score nearby distinct clues once, not repeated keywords. Break ties in favour of
    // the tightest span, so headings and unrelated surrounding sentences drop out.
    private Passage Locate(List<Occurrence> events, bool[] local)
    {
        events.Sort((a, b) => a.Start.CompareTo(b.Start));
        double Weight(int i) => i < _features.Length ? _features[i].Weight : .6;
        var used = new int[_features.Length + 1];
        int left = 0;
        double score = 0, bestScore = 0;
        Passage best = default;
        foreach (var hit in events)
        {
            if (used[hit.Index]++ == 0) score += Weight(hit.Index);
            while (events[left].Start < hit.Start &&
                (hit.End - events[left].Start > 160 || used[events[left].Index] > 1))
            {
                int index = events[left++].Index;
                if (--used[index] == 0) score -= Weight(index);
            }
            var span = new Passage(events[left].Start, hit.End);
            if (score > bestScore + .001 || (Math.Abs(score - bestScore) < .001 && span.End - span.Start < best.End - best.Start))
            {
                best = span;
                bestScore = score;
            }
        }
        foreach (var hit in events)
            if (hit.Index < local.Length && hit.Start >= best.Start && hit.End <= best.End) local[hit.Index] = true;
        return best;
    }

    internal IEnumerable<(Clip Item, double Score)> Rank(IEnumerable<Clip> scope)
    {
        if (Empty)
        {
            foreach (var item in scope) yield return (item, 0);
            yield break;
        }
        var frequency = new int[_features.Length];
        List<Projection> candidates = [];
        int n = 0;
        foreach (var item in scope)
        {
            n++;
            if (Project(item, true, frequency) is { } vector) candidates.Add(vector);
        }

        // Cosine in query space with log term frequency, smoothed IDF, and a
        // proximity bonus for dimensions in the same excerpt. Pure cosine would
        // assign every one-term match 1, so retain the magnitude of local evidence.
        double[] weights = new double[_features.Length];
        double norm = 0;
        for (int i = 0; i < _features.Length; i++)
        {
            double idf = 1 + Math.Log((n + 1d) / (frequency[i] + 1));
            if (frequency[i] == 0) continue;
            weights[i] = _features[i].Weight * idf * idf;
            norm += weights[i];
        }
        var query = new WeakReference<string>(_query);
        foreach (var c in candidates)
        {
            double dot = 0, length = 0;
            for (int i = 0; i < _features.Length; i++)
            {
                if (c.Counts[i] == 0) continue;
                double tf = 1 + .14 * Math.Log(c.Counts[i]) + (c.Local[i] ? .45 : 0);
                dot += tf * weights[i];
                length += tf * tf * weights[i];
            }
            if (length == 0) continue;
            double score = .55 * dot / Math.Sqrt(length * norm) + .45 * dot / norm;
            if (score < .58) continue;
            EvidenceByItem.AddOrUpdate(c.Item, new(query, c.Passage));
            yield return (c.Item, score);
        }
    }

    internal string Excerpt(Clip item, int max)
    {
        if (max <= 0) return "";
        var text = item.Text.AsSpan();
        var span = Empty ? default : EvidenceByItem.TryGetValue(item, out var found) &&
            found.Query.TryGetTarget(out string? q) && q == _query ? found.Span : Project(item, false)!.Passage;
        int start = 0, end = text.Length;
        if (span.End > span.Start)
        {
            const string boundaries = "。！？；\r\n";
            start = text[..span.Start].LastIndexOfAny(boundaries) + 1;
            int after = text[(span.End - 1)..].IndexOfAny(boundaries);
            if (after >= 0) end = span.End + after;
            if (end - start > max)
                start = Math.Clamp(span.Start - Math.Max(0, max - span.End + span.Start) / 3, start, end - max);
        }
        if (start > 0 && start < end && char.IsLowSurrogate(text[start])) start++;
        int count = Math.Min(max, end - start);
        if (count > 0 && char.IsHighSurrogate(text[start + count - 1])) count--;
        return text.Slice(start, count).Trim().ToString();
    }
}
