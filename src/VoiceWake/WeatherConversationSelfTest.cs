namespace VoiceWake;

internal static class WeatherConversationSelfTest
{
    internal static void Run() => Run((passed, label) =>
    {
        if (!passed) throw new InvalidOperationException(label);
    });

    internal static void Run(Action<bool, string> check)
    {
        var chat = new WeatherConversation();
        long now = 100;
        WeatherTurn? Ask(string text) => chat.Handle(text, ++now);
        void Query(string text, string city, int day, WeatherRequest? second = null)
        {
            WeatherRequest[] expected = second is { } other ? [new(city, day), other] : [new(city, day)];
            check(Ask(text) is { Reply: null, Ask: false } turn && turn.Queries.SequenceEqual(expected),
                "weather query " + text);
        }
        void Clarify(string text) =>
            check(Ask(text) is { Ask: true, Queries.Length: 0, Reply.Length: > 0 }, "weather clarify " + text);
        void Ignore(string text) => check(Ask(text) == null, "weather ignore " + text);

        Clarify("好好的，你先去给我查一下今天的天气怎么样吧。");
        Query("我在北京", "北京", 0);
        Query("明天呢？", "北京", 1);
        Query("那上海呢", "上海", 1);
        Query("需不需要带伞", "上海", 1);
        Query("多少度", "上海", 1);
        Query("几度", "上海", 1);
        Query("那后天会不会下雨", "上海", 2);
        Query("现在的气温是多少", "上海", -1);
        Query("杭州明天天气怎么样？", "杭州", 1);
        Query("再查一下北京的天气。", "北京", 1);
        Query("北京和上海今天天气", "北京", 0, new("上海", 0));
        Query("明天呢", "北京", 1, new("上海", 1));
        Query("呼和浩特、和田的天气", "呼和浩特", 0, new("和田", 0));
        Query("那曲天气", "那曲", 0);
        Query("今天和明天和田的天气怎么样", "和田", 0, new("和田", 1));
        Query("上海今明两天天气", "上海", 0, new("上海", 1));
        Query("那北京呢", "北京", 0, new("北京", 1));
        Query("广东省深圳市今天什么天气？", "广东省深圳市", 0);
        Query("看看现在东京的天气", "东京", -1);
        Clarify("我们这边天气怎么样？");
        Query("现在我在上海", "上海", 0);
        Query("那杭州这边明天有没有雨", "杭州", 1);
        Query("我想查一下北京会下雪么", "北京", 0);
        Clarify("查一下青田县的天气");
        Query("浙江省丽水市", "浙江省丽水市", 0);
        Clarify("北京和上海和广州天气");
        Query("北京和上海", "北京", 0, new("上海", 0));
        Clarify("查查朝阳明天天气");
        Query("辽宁朝阳市", "辽宁朝阳市", 1);
        Clarify("朝阳区天气");
        Query("北京朝阳区", "北京朝阳区", 0);
        chat.Reset();
        Clarify("我这里天气怎么样");
        Query("北京", "北京", 0);
        chat.Reset();
        Clarify("明天要不要带伞");
        Query("我现在在北京市。", "北京市", 1);
        chat.Reset();
        Clarify("帮我查查天气");
        check(Ask("算了") is { Ask: false, Queries.Length: 0 }, "cancel weather city prompt");
        Ignore("北京");
        Clarify("查天气");
        now += 60_000;
        Ignore("我在北京");
        Query("北京天气", "北京", 0);
        now += 90_000;
        Ignore("明天呢");
        Clarify("明天天气");
        Ignore("帮我打开微信");
        Ignore("北京");
        Query("上海天气", "上海", 0);
        Ignore("明天几点开会");
        Ignore("后天呢");
        foreach (var text in new[]
        {
            "北京", "我在上海", "明天呢", "那上海呢", "不用查天气", "请不要查北京天气",
            "帮我打开浏览器查一下北京天气", "今天的天气然后发给朋友", "提醒我明天查天气",
            "记住北京天气", "播放天气预报", "查一下明天的会议", "水烧到多少度", "空调调到几度",
            "天气预报准吗", "天气是什么意思", "天气是什么", "你喜欢什么天气", "昨天的天气怎么样",
            "北京周末天气", "下周上海天气", "北京明天晚上天气", "未来几天天气", "查询天气的原理",
            "写一首诗描写天气", "你觉得这个天气", "北京是什么天气类型", "说明天不用查天气",
            "昨天和今天的天气", "给朋友分享天气", "翻译今天北京天气", "帮我收集明天的天气"
        }) Ignore(text);
    }
}
