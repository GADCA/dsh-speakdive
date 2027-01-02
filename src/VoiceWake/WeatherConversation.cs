using System.Text.RegularExpressions;

namespace VoiceWake;

internal readonly record struct WeatherRequest(string City, int Day)
{
    internal string Title => City + (Day switch { 1 => "明天", 2 => "后天", -1 => "现在", _ => "今天" }) + "的天气";
}

internal sealed record WeatherTurn(WeatherRequest[] Queries, string? Reply = null, bool Ask = false);

// No location inference or persisted profile. Only a fully matched request can
// initiate a lookup; the provider receives a catalog entry, never the transcript.
internal sealed partial class WeatherConversation
{
    private string[] _cities = [];
    private int[] _days = [];
    private long _until;
    private bool _asking;

    internal void Reset() { _cities = []; _days = []; _until = 0; _asking = false; }

    [GeneratedRegex(@"^(?:好好的|好的|好吧|好好|好|嗯|行了|那就|那(?!曲)|然后|顺便|再|还有|同时|也|可以|能不能|麻烦|请问|请|你|先|去|" +
        @"帮我|替我|给我|帮忙|我想知道|我想问一下|我想了解|我想|我要|告诉我|我说的是|就是|查的是|我现在在|现在我在|我在|我这边是|我这里是|我的位置是|位置是|地点是|换成|改成|" +
        @"查询一下|查询|查一查|查一下|查查|查下|查|看一下|看一看|看看|看下|看|搜一下|搜搜|搜索|搜|播报一下|播报|说说|联网|上网|在|是)+")]
    private static partial Regex Lead();

    [GeneratedRegex(@"(?:的|是什么|什么)?天气(?:预报|情况)?|(?:最高|最低)?(?:气温|温度)|多少度|几度|" +
        @"会不会下[雨雪]|(?:要|会)?下[雨雪][吗么]|下不下[雨雪]|有没有[雨雪]|有[雨雪][吗么]|冷不冷|热不热|" +
        @"(?:出门)?(?:需不需要|要不要|需要|用不用|要)带伞[吗么]?|适合穿什么")]
    private static partial Regex Topic();

    [GeneratedRegex(@"(?:怎么样|如何|好不好|是什么样的|是什么|咋样|是多少|多少|大概|大约|有多高|情况|预报|来着|一下|[的啊吧呢呀嘛吗么呗哦啦了])+$")]
    private static partial Regex Tail();

    [GeneratedRegex(@"今天|今日|明天|明日|后天|现在|此刻|当前")]
    private static partial Regex Days();

    [GeneratedRegex(@"^(?:我这里|本地|当地|这儿|这里|我这边|我所在城市|我所在的城市|我这|外面|附近|这边|我这儿|我们这边)$")]
    private static partial Regex Here();

    [GeneratedRegex(@"^(?:别|不要|不用|取消|算了|停止|先不|不查)|改文件|点击|提醒|收藏|发送|发给|打开|删除|设置|记住|关掉|关闭|然后|顺便|" +
        @"为什么|怎么查|预报准|预报是|什么意思|是什么原理|翻译|解释|造句|下载|启动|安装|切到|切换|截图|播放|回复后台")]
    private static partial Regex OtherIntent();

    internal WeatherTurn? Handle(string raw, long now)
    {
        if (now >= _until) Reset();
        var turn = raw.Length is > 0 and <= 90 ? Parse(raw, now) : null;
        // A new topic drops the outstanding city prompt. A later city name alone
        // must not submit a lookup on behalf of an unrelated conversation.
        if (turn == null) Reset();
        return turn;
    }

    private WeatherTurn? Parse(string raw, long now)
    {
        string key = Regex.Replace(raw.Trim(), @"[\s，,。！？!?、]+", m => m.Value.Contains('、') ? "和" : "");
        if (_asking && key is "算了" or "不用了" or "不查了" or "取消" or "没事了")
        {
            Reset();
            return new([], "好，不查了。");
        }
        string clean = Lead().Replace(key, "");
        if (OtherIntent().IsMatch(clean) || clean is "天气是什么" or "什么是天气") return null;
        bool topic = Topic().IsMatch(clean);
        if (!topic && !_asking && _cities.Length == 0) return null;
        clean = clean.Replace("今明两天", "今天和明天").Replace("今明两日", "今天和明天");
        int[] days = Days().Matches(clean).Select(m => m.Value switch
        {
            "现在" or "此刻" or "当前" => -1, "明天" or "明日" => 1, "后天" => 2, _ => 0
        }).Distinct().ToArray();
        if (days.Length > 1) days = days.Where(d => d >= 0).ToArray();
        string rest = Days().Replace(Topic().Replace(clean, ""), "").Trim('的');
        rest = Tail().Replace(rest, "").Trim('的');
        if (days.Length > 1 && !WeatherService.IsKnownCity(rest))
        {
            rest = rest.TrimEnd('和');
            if (rest.StartsWith('和') && !WeatherService.IsKnownCity(rest)) rest = rest[1..];
        }
        bool local = Here().IsMatch(rest);
        rest = local ? "" : Regex.Replace(rest, @"(?:这边|那边|这里|那里)$", "");
        if (rest.Length == 0 && !topic && days.Length == 0) return null;
        bool continuation = key.EndsWith('呢') || key.Contains("也查") || key.Contains("再查") ||
            key.Contains("换成") || key.Contains("改成");
        if (!topic && !_asking && !continuation && days.Length == 0) return null;
        if (days.Length == 0) days = _days.Length != 0 && (_asking || continuation || rest.Length == 0 && !local) ? _days : [0];
        // "我这边" need not be the city of an earlier lookup, e.g. after checking Tokyo.
        if (local || rest.Length == 0 && _cities.Length == 0) return AskCity(days, now);
        if (rest is "朝阳" or "朝阳区") return AskCity(days, now, "你说的是辽宁朝阳市，还是北京朝阳区？");

        string[] cities = rest.Length == 0 ? _cities : SplitCities(rest);
        if (cities.Length == 0)
        {
            // Restrict clarification to short place-like phrases. Unsupported time
            // windows and explanatory questions must stay in the normal conversation.
            if (!topic || !Regex.IsMatch(rest, @"^[\u4e00-\u9fff]{1,7}[市县区镇省]$") ||
                !Regex.IsMatch(Days().Replace(clean, ""), @"^[\u4e00-\u9fff]{1,7}[市县区镇省]的?天气(?:怎么样|如何|情况|预报)?[啊吧呀呢]?$"))
                return null;
            return AskCity(days, now, "还没找到这个地方，能说一个附近的城市吗？");
        }
        if (cities.Length * days.Length > 2) return AskCity([days[0]], now, "一次可以查两项，先查哪两项？");
        _asking = false;
        _cities = cities;
        _days = days;
        _until = now + 90000;
        return new(cities.SelectMany(c => days.Select(d => new WeatherRequest(c, d))).ToArray());
    }

    private static string[] SplitCities(string text)
    {
        // Try whole city names before conjunctions. 呼和浩特 and 和田 both contain 和.
        if (WeatherService.IsKnownCity(text)) return [text];
        foreach (Match separator in Regex.Matches(text, @"还有|以及|和|跟|与"))
        {
            var first = text[..separator.Index].TrimEnd('的');
            var second = text[(separator.Index + separator.Length)..];
            if (WeatherService.IsKnownCity(first) && WeatherService.IsKnownCity(second))
                return first == second ? [first] : [first, second];
        }
        string[] pieces = Regex.Split(text, @"还有|以及|和|跟|与");
        return pieces.Length > 2 && pieces.All(WeatherService.IsKnownCity) ? pieces.Distinct().ToArray() : [];
    }

    private WeatherTurn AskCity(int[] days, long now, string question = "你想查哪个城市的天气？")
    {
        _asking = true;
        _cities = [];
        _days = days;
        _until = now + 60000;
        return new([], question, true);
    }
}
