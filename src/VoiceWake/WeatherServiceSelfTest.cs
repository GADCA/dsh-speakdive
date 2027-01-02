using System.Net;
using System.Net.Http;

namespace VoiceWake;

internal static class WeatherServiceSelfTest
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 12, 31, 17, 5, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Fake : HttpMessageHandler
    {
        internal int Calls;
        internal Uri? Last;
        internal string Body = Sample;
        internal HttpStatusCode Status = HttpStatusCode.OK;
        internal TaskCompletionSource? Hold;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Last = request.RequestUri;
            if (Hold != null) await Hold.Task.WaitAsync(ct).ConfigureAwait(false);
            return new(Status) { Content = new StringContent(Body) };
        }
    }

    private const string Sample = """
        {"utc_offset_seconds":28800,
         "current":{"time":"2027-01-01T01:00","weather_code":0,"temperature_2m":-2.5,"wind_speed_10m":3.5},
         "daily":{"time":["2027-01-01","2027-01-02","2027-01-03"],"weather_code":[1,63,71],
                  "temperature_2m_min":[-5.1,2,0],"temperature_2m_max":[3.6,8,5],
                  "wind_speed_10m_max":[2,8,null],"precipitation_probability_max":[0,80,null]}}
        """;

    internal static void Run(Action<bool, string> check)
    {
        using var fake = new Fake();
        using var http = new HttpClient(fake);
        var clock = new Clock();
        var service = new WeatherService(http, clock);
        string Ask(string city, int day = 0, CancellationToken ct = default) =>
            service.QueryAsync(city, day, ct).GetAwaiter().GetResult();
        foreach (string known in new[] { "北京", "上海市", "天津", "重庆", "广东深圳", "浙江省杭州市", "广西壮族自治区南宁",
            "吉林省吉林市", "北京市朝阳区", "辽宁朝阳市", "乌鲁木齐", "成都", "长沙市", "青岛", "长春", "厦门",
            "香港", "台北", "纽约", "美国纽约市", "日本东京", "伦敦", "巴黎" })
            check(WeatherService.IsKnownCity(known), "city alias " + known);
        foreach (string bad in new[] { "", "朝阳", "辽宁北京", "北京和上海", "查今天的天气", "这里", "北京&foo=1", "未知城市" })
            check(!WeatherService.IsKnownCity(bad) && !WeatherService.HasForecast(Ask(bad)), "no external place inference");
        check(Ask("朝阳").Contains("辽宁朝阳") && !WeatherService.HasForecast(Ask("上海", 4)) && fake.Calls == 0,
            "invalid requests do not reach network");

        string today = Ask("北京市");
        check(today.Contains("北京今天") && today.Contains("零下5度到4度") && today.Contains("穿暖"), "local day and rounding");
        check(fake.Last is { Scheme: "https", Host: "api.open-meteo.com" } && fake.Last.Query.Contains("latitude=39.91&longitude=116.40") &&
            !Uri.UnescapeDataString(fake.Last.Query).Contains("北京") && fake.Last.Query.Contains("timezone=auto"), "only city centre coordinates");
        string tomorrow = Ask("北京", 1);
        check(tomorrow.Contains("明天有中雨") && tomorrow.Contains("80%") && tomorrow.Contains("带伞") && tomorrow.Contains("每秒8米"),
            "forecast with wind and rain");
        string snow = Ask("北京", 2);
        check(snow.Contains("后天有小雪") && !snow.Contains('%') && !snow.Contains("风"), "missing optional values are omitted");
        check(Ask("北京", -1).Contains("现在晴天，零下3度") && fake.Calls == 1, "three days and current reuse one call");
        clock.Now = clock.Now.AddMinutes(6);
        Ask("北京");
        check(fake.Calls == 2, "cache lifetime");
        Ask("伦敦");
        check(fake.Last!.Query.Contains("latitude=51.51&longitude=-0.13"), "London UK rather than the Canadian namesake");
        Ask("东京");
        check(fake.Last!.Query.Contains("latitude=35.69&longitude=139.69"), "Tokyo rather than a same-name town");
        clock.Now = clock.Now.AddDays(1);
        check(!WeatherService.HasForecast(Ask("东京")) && !WeatherService.HasForecast(Ask("东京", -1)), "stale date or current observation");
        clock.Now = clock.Now.AddDays(-1);
        fake.Status = HttpStatusCode.ServiceUnavailable;
        check(!WeatherService.HasForecast(Ask("青岛")), "service failure");
        fake.Status = HttpStatusCode.OK;
        foreach (string invalid in new[] { "{}", "{", "[]", Sample.Replace("3.6", "null"), Sample.Replace("3.6", "-25"),
            Sample.Replace("1,63", "4,63"), Sample.Replace("28800", "99999") })
        {
            fake.Body = invalid;
            check(!WeatherService.HasForecast(Ask("青岛")), "no fabricated forecast on invalid response");
        }
        fake.Body = Sample;
        fake.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = fake.Calls;
        var first = service.QueryAsync("杭州", 0, default);
        var second = service.QueryAsync("浙江省杭州市", 1, default);
        using var stop = new CancellationTokenSource();
        var other = service.QueryAsync("青岛", 0, stop.Token);
        check(!first.IsCompleted && !second.IsCompleted && !other.IsCompleted && fake.Calls - current == 2,
            "independent cities in flight, one call per city");
        stop.Cancel();
        try { other.GetAwaiter().GetResult(); check(false, "cancelled weather returned"); }
        catch (OperationCanceledException) { check(!first.IsCompleted, "only requested lookup cancelled"); }
        fake.Hold.SetResult();
        check(first.GetAwaiter().GetResult().Contains("杭州今天") && second.GetAwaiter().GetResult().Contains("杭州明天") &&
            fake.Calls - current == 2, "both forecasts available from one response");
        check(Ask("青岛").Contains("青岛今天"), "cancellation releases the city");
    }
}
