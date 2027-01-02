using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace VoiceWake;

/// <summary>Only fixed public city-centre coordinates leave the client. Never transmit the
/// transcript or infer a location from the computer, IP address or user profile.</summary>
internal sealed class WeatherService
{
    internal const string Attribution = "天气数据 https://open-meteo.com/ · 地名 https://www.geonames.org/ · 已取整并改写为口语 · CC BY 4.0 https://creativecommons.org/licenses/by/4.0/";
    private static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 65536 };
    private sealed record City(string Name, string Latitude, string Longitude);
    private sealed record Forecast(DateTimeOffset Fetched, JsonElement Data);
    private static readonly Dictionary<string, City> Places = BuildCities();
    private readonly ConcurrentDictionary<City, Forecast> _recent = new();
    private readonly ConcurrentDictionary<City, SemaphoreSlim> _fetching = new();
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;

    internal WeatherService() : this(Shared, TimeProvider.System) { }
    internal WeatherService(HttpClient http, TimeProvider clock) => (_http, _clock) = (http, clock);
    internal static bool IsKnownCity(string city) => city != null && Places.ContainsKey(city.Trim());
    internal static bool HasForecast(string answer) => answer.Contains('度') && !answer.Contains("没查到");

    internal async Task<string> QueryAsync(string city, int dayOffset, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (dayOffset is < -1 or > 2) return "我能查现在和今后三天的天气。";
        var name = city?.Trim() ?? "";
        if (name is "朝阳" or "朝阳区") return "你说的是辽宁朝阳市，还是北京朝阳区？";
        if (!Places.TryGetValue(name, out var place)) return "没认出这个城市，请再说一次城市名。";

        // One request per city, including simultaneous "今天和明天". Different cities
        // run independently. A cancelled owner releases its waiter to retry.
        var gate = _fetching.GetOrAdd(place, static _ => new SemaphoreSlim(1, 1));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        bool entered = false;
        try
        {
            await gate.WaitAsync(deadline.Token).ConfigureAwait(false);
            entered = true;
            // Bundle current and the next two days, so "那明天呢" has no second network wait.
            var now = _clock.GetUtcNow();
            if (_recent.TryGetValue(place, out var saved) && (now - saved.Fetched).TotalMinutes is >= 0 and < 5 &&
                Describe(place, saved.Data, dayOffset, now) is { } answer) return answer;

            string url = "https://api.open-meteo.com/v1/forecast?latitude=" + place.Latitude +
                "&longitude=" + place.Longitude + "&timezone=auto&forecast_days=3&wind_speed_unit=ms" +
                "&current=temperature_2m,weather_code,wind_speed_10m" +
                "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,wind_speed_10m_max";
            using var response = await _http.GetAsync(url, deadline.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var data = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false));
            deadline.Token.ThrowIfCancellationRequested();
            now = _clock.GetUtcNow();
            if (Describe(place, data, dayOffset, now) is not { } result)
                return $"{place.Name}这次的天气数据不完整，稍后再试试吧。";
            _recent[place] = new(now, data);
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return $"查{place.Name}天气时连接超时了，稍后再试试吧。";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException)
        {
            ct.ThrowIfCancellationRequested();
            return $"暂时没查到{place.Name}的天气，稍后再试试吧。";
        }
        finally { if (entered) gate.Release(); }
    }

    private static string? Describe(City place, JsonElement data, int day, DateTimeOffset utc)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("utc_offset_seconds", out var offset) ||
            offset.ValueKind != JsonValueKind.Number || !offset.TryGetInt32(out var seconds) || Math.Abs((long)seconds) > 50400 ||
            !data.TryGetProperty(day < 0 ? "current" : "daily", out var fields) || fields.ValueKind != JsonValueKind.Object)
            return null;
        var local = utc.UtcDateTime.AddSeconds(seconds);
        JsonElement Read(string key)
        {
            if (!fields.TryGetProperty(key, out var item)) return default;
            if (day < 0) return item;
            return item.ValueKind == JsonValueKind.Array && day < item.GetArrayLength() ? item[day] : default;
        }
        int? Number(string key, double min, double max)
        {
            var item = Read(key);
            return item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out double n) && n >= min && n <= max
                ? (int)Math.Round(n, MidpointRounding.AwayFromZero) : null;
        }
        var time = Read("time");
        if (time.ValueKind != JsonValueKind.String) return null;
        var stamp = time.GetString();
        var rawCode = Read("weather_code");
        if (rawCode.ValueKind != JsonValueKind.Number || !rawCode.TryGetInt32(out var code)) return null;
        string? sky = code switch
        {
            0 => "晴天", 1 => "大致晴朗", 2 => "多云", 3 => "阴天", 45 or 48 => "有雾",
            51 or 53 or 55 => "有毛毛雨", 56 or 57 or 66 or 67 => "有冻雨",
            61 => "有小雨", 63 => "有中雨", 65 => "有大雨", 71 => "有小雪", 73 => "有中雪",
            75 => "有大雪", 77 => "有雪粒", 80 or 81 => "有阵雨", 82 => "有强阵雨", 85 or 86 => "有阵雪",
            95 or 97 => "有雷雨", 96 or 99 => "有雷雨和冰雹", _ => null
        };
        if (sky == null) return null;
        static string Degrees(int n) => (n < 0 ? "零下" + (-n) : n.ToString()) + "度";
        if (day < 0)
        {
            if (!DateTime.TryParseExact(stamp, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ||
                (local - at).TotalMinutes is < -15 or > 60 || Number("temperature_2m", -100, 65) is not int temp) return null;
            var wind = Number("wind_speed_10m", 0, 130);
            return $"{place.Name}现在{sky}，{Degrees(temp)}" + (wind is > 0 ? $"，风速每秒{wind}米。" : "。");
        }

        if (stamp != local.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ||
            Number("temperature_2m_min", -100, 65) is not int low ||
            Number("temperature_2m_max", -100, 65) is not int high || low > high) return null;
        string when = day switch { 0 => "今天", 1 => "明天", _ => "后天" };
        string text = $"{place.Name}{when}{sky}，气温{Degrees(low)}到{Degrees(high)}";
        var rain = Number("precipitation_probability_max", 0, 100);
        var speed = Number("wind_speed_10m_max", 0, 130);
        text += speed switch { null => "。", < 5 => "，风不大。", _ => $"，最大风速每秒{speed}米。" };
        if (rain > 0) text += $"降水概率最高{rain}%。";
        if (code is >= 51 and <= 67 or >= 80 and <= 82 or >= 95 || rain >= 50 && code is not (>= 71 and <= 86))
            text += "出门记得带伞。";
        else if (high <= 8) text += "出门穿暖一点。";
        else if (high - low >= 12) text += "早晚温差大，带件外套吧。";
        return text;
    }

    private static Dictionary<string, City> BuildCities()
    {
        var cities = new Dictionary<string, City>(StringComparer.Ordinal);
        foreach (var line in Centers.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var items = line.Split(' ');
            string region = items[0];
            string suffix = region switch
            {
                "内蒙古" or "西藏" => "自治区", "宁夏" => "回族自治区", "新疆" => "维吾尔自治区",
                "广西" => "壮族自治区", _ => "省"
            };
            foreach (string item in items.Skip(1))
            {
                var cells = item.Split(',');
                string name = cells[0];
                var city = new City(name, cells[1], cells[2]);
                void Add(string alias)
                {
                    cities.Add(alias, city);
                    if (!alias.EndsWith('市')) cities.Add(alias + "市", city);
                }
                Add(name);
                if (region != name) Add(region + name);
                if (IsProvince(region)) Add(region + suffix + name);
            }
        }
        cities.Remove("朝阳");
        foreach (var alias in new[] { "北京朝阳", "北京朝阳区", "北京市朝阳区" }) cities.Add(alias, cities["北京"]);
        cities.Add("香港特别行政区", cities["香港"]);
        cities.Add("澳门特别行政区", cities["澳门"]);
        cities.Add("华盛顿特区", cities["华盛顿"]);
        cities.Add("美国华盛顿特区", cities["华盛顿"]);
        cities.Add("呼市", cities["呼和浩特"]);
        cities.Add("三藩市", cities["旧金山"]);
        cities.Add("胡志明", cities["胡志明市"]);
        return cities;
    }

    private static bool IsProvince(string region) =>
        " 安徽 浙江 江西 江苏 吉林 青海 福建 黑龙江 河南 河北 湖南 湖北 新疆 西藏 甘肃 广西 贵州 辽宁 内蒙古 宁夏 山西 山东 陕西 云南 广东 海南 四川 台湾 "
            .Contains(" " + region + " ", StringComparison.Ordinal);

    // GeoNames cities15000 (https://download.geonames.org/export/dump/) and GeoNames via
    // https://open-meteo.com/en/docs/geocoding-api for 格尔木, 漠河, 三沙 and 陵水.
    // Chinese aliases selected, centres rounded to 0.01°. CC BY 4.0 https://creativecommons.org/licenses/by/4.0/
    private const string Centers = """
        安徽 合肥,31.86,117.28 芜湖,31.35,118.43 蚌埠,32.94,117.36 淮南,32.63,117.00 马鞍山,31.69,118.51 淮北,33.97,116.79
        安徽 铜陵,30.95,117.78 安庆,30.51,117.05 黄山,29.71,118.31 滁州,32.32,118.30 阜阳,32.90,115.82 宿州,33.64,116.98
        安徽 六安,31.74,116.52 亳州,33.88,115.77 池州,30.66,117.48 宣城,30.95,118.76
        浙江 杭州,30.29,120.16 宁波,29.88,121.55 温州,28.00,120.67 嘉兴,30.75,120.75 湖州,30.87,120.09 绍兴,30.00,120.58
        浙江 金华,29.11,119.64 衢州,28.96,118.87 舟山,29.99,122.20 台州,28.66,121.43 丽水,28.46,119.91 义乌,29.32,120.08
        江西 南昌,28.68,115.85 景德镇,29.29,117.21 萍乡,27.62,113.85 九江,29.70,116.00 新余,27.80,114.93 鹰潭,28.23,117.00
        江西 赣州,25.85,114.93 吉安,27.12,114.98 宜春,27.83,114.40 抚州,27.96,116.33 上饶,28.45,117.94
        江苏 南京,32.06,118.78 无锡,31.57,120.29 徐州,34.20,117.28 常州,31.77,119.95 苏州,31.30,120.60 南通,32.03,120.87
        江苏 连云港,34.60,119.22 淮安,33.59,119.02 盐城,33.36,120.16 扬州,32.40,119.44 镇江,32.21,119.46 泰州,32.49,119.91
        江苏 宿迁,33.95,118.30 昆山,31.38,120.95
        吉林 长春,43.88,125.32 吉林,43.85,126.56 四平,43.16,124.38 辽源,42.89,125.14 通化,41.72,125.93 白山,41.94,126.42
        吉林 松原,45.13,124.83 白城,45.62,122.83 延吉,42.89,129.50
        青海 西宁,36.63,101.76 海东,36.48,102.42 格尔木,36.41,94.90
        福建 福州,26.06,119.31 厦门,24.48,118.08 莆田,25.44,119.01 三明,26.25,117.62 泉州,24.91,118.59 漳州,24.51,117.66
        福建 南平,26.64,118.17 龙岩,25.07,117.02 宁德,26.66,119.52
        黑龙江 哈尔滨,45.75,126.65 齐齐哈尔,47.34,123.96 鸡西,45.29,130.96 鹤岗,47.35,130.29 双鸭山,46.68,131.13 大庆,46.58,125.00
        黑龙江 伊春,47.72,128.88 佳木斯,46.80,130.31 七台河,45.77,131.00 牡丹江,44.55,129.63 黑河,50.24,127.49 绥化,46.65,126.97 漠河,52.97,122.53
        河南 郑州,34.76,113.65 开封,34.80,114.31 洛阳,34.67,112.44 平顶山,33.73,113.32 安阳,36.10,114.38 鹤壁,35.73,114.29
        河南 新乡,35.19,113.80 焦作,35.24,113.24 濮阳,35.76,115.04 许昌,34.03,113.86 漯河,33.57,114.03 三门峡,34.78,111.19
        河南 南阳,33.01,112.55 商丘,34.41,115.66 信阳,32.12,114.07 周口,33.61,114.65 驻马店,32.98,114.03 济源,35.09,112.59
        河北 石家庄,38.04,114.48 唐山,39.64,118.18 秦皇岛,39.94,119.59 邯郸,36.61,114.49 邢台,37.06,114.49 保定,38.87,115.46
        河北 张家口,40.78,114.87 承德,40.95,117.96 沧州,38.31,116.85 廊坊,39.52,116.71 衡水,37.74,115.68
        湖南 长沙,28.20,112.97 株洲,27.83,113.15 湘潭,27.85,112.90 衡阳,26.89,112.62 邵阳,27.24,111.46 岳阳,29.37,113.09
        湖南 常德,29.03,111.70 张家界,29.13,110.48 益阳,28.57,112.35 郴州,25.80,113.03 永州,26.42,111.61 怀化,27.56,110.00
        湖南 娄底,27.73,111.99 吉首,28.32,109.73
        湖北 武汉,30.58,114.27 黄石,30.25,115.05 十堰,32.65,110.78 宜昌,30.71,111.28 襄阳,32.04,112.14 鄂州,30.40,114.89
        湖北 荆门,31.03,112.20 孝感,30.93,113.92 荆州,30.35,112.19 黄冈,30.45,114.87 咸宁,29.84,114.32 随州,31.71,113.36
        湖北 恩施,30.30,109.48 仙桃,30.37,113.44 潜江,30.42,112.89 天门,30.65,113.10
        新疆 乌鲁木齐,43.80,87.60 克拉玛依,45.58,84.89 吐鲁番,42.95,89.18 哈密,42.83,93.51 库尔勒,41.76,86.15 伊宁,43.92,81.32
        新疆 阿克苏,41.18,80.28 喀什,39.47,75.99 和田,37.11,79.93 石河子,44.30,86.04
        西藏 拉萨,29.65,91.10 日喀则,29.25,88.88 昌都,31.13,97.18 林芝,29.65,94.36 山南,29.24,91.77 那曲,31.48,92.06
        甘肃 兰州,36.06,103.84 嘉峪关,39.81,98.29 金昌,38.50,102.19 白银,36.55,104.17 天水,34.58,105.74 武威,37.93,102.63
        甘肃 张掖,38.93,100.45 平凉,35.54,106.69 酒泉,39.74,98.52 庆阳,35.71,107.64 定西,35.57,104.62 陇南,33.40,104.92
        甘肃 敦煌,40.17,94.68
        广西 南宁,22.82,108.32 柳州,24.32,109.41 桂林,25.28,110.30 梧州,23.48,111.29 北海,21.48,109.12 防城港,21.77,108.36
        广西 钦州,21.98,108.65 贵港,23.12,109.59 玉林,22.63,110.15 百色,23.89,106.63 贺州,24.40,111.57 河池,24.69,108.08
        广西 来宾,23.75,109.22 崇左,22.38,107.37
        贵州 贵阳,26.58,106.72 六盘水,26.59,104.83 遵义,27.69,106.91 安顺,26.25,105.93 毕节,27.30,105.29 铜仁,27.72,109.19
        贵州 凯里,26.59,107.98 都匀,26.27,107.52 兴义,25.10,104.91
        辽宁 沈阳,41.79,123.43 大连,38.91,121.60 鞍山,41.12,122.99 抚顺,41.89,123.94 本溪,41.29,123.77 丹东,40.13,124.39
        辽宁 锦州,41.11,121.14 营口,40.66,122.23 阜新,42.02,121.66 辽阳,41.27,123.17 盘锦,41.12,122.07 铁岭,42.29,123.84
        辽宁 朝阳,41.57,120.46 葫芦岛,40.75,120.84
        内蒙古 呼和浩特,40.81,111.65 包头,40.65,109.84 乌海,39.68,106.82 赤峰,42.27,118.96 通辽,43.61,122.27 鄂尔多斯,39.61,109.78
        内蒙古 呼伦贝尔,49.21,119.76 巴彦淖尔,40.74,107.39 乌兰察布,40.99,113.13
        宁夏 银川,38.47,106.27 石嘴山,38.98,106.39 吴忠,37.99,106.20 固原,36.01,106.28 中卫,37.51,105.19
        北京 北京,39.91,116.40
        上海 上海,31.22,121.46
        山西 太原,37.87,112.56 大同,40.09,113.29 阳泉,37.86,113.56 长治,36.18,113.11 晋城,35.50,112.83 朔州,39.32,112.42
        山西 晋中,37.68,112.75 运城,35.02,110.99 忻州,38.41,112.73 临汾,36.09,111.52 吕梁,37.52,111.14
        山东 济南,36.67,117.00 青岛,36.06,120.38 淄博,36.79,118.06 枣庄,34.86,117.55 东营,37.46,118.49 烟台,37.48,121.44
        山东 潍坊,36.71,119.10 济宁,35.41,116.58 泰安,36.19,117.12 威海,37.51,122.11 日照,35.41,119.53 临沂,35.06,118.34
        山东 德州,37.45,116.37 聊城,36.45,116.00 滨州,37.37,118.02 菏泽,35.24,115.47
        陕西 西安,34.26,108.93 铜川,34.90,108.95 宝鸡,34.37,107.24 咸阳,34.34,108.70 渭南,34.50,109.51 延安,36.60,109.49
        陕西 汉中,33.08,107.02 榆林,38.29,109.74 安康,32.68,109.02 商洛,33.87,109.93
        天津 天津,39.14,117.18
        云南 昆明,25.04,102.72 曲靖,25.48,103.78 玉溪,24.36,102.54 保山,25.12,99.16 昭通,27.32,103.72 丽江,26.87,100.22
        云南 普洱,22.79,100.97 临沧,23.88,100.09 大理,25.58,100.21 景洪,22.01,100.80 香格里拉,27.83,99.71
        广东 广州,23.12,113.25 韶关,24.80,113.58 深圳,22.55,114.07 珠海,22.28,113.57 汕头,23.35,116.68 佛山,23.03,113.13
        广东 江门,22.58,113.08 湛江,21.23,110.39 茂名,21.67,110.91 肇庆,23.05,112.46 惠州,23.11,114.42 梅州,24.29,116.12
        广东 汕尾,22.78,115.35 河源,23.73,114.68 阳江,21.86,111.96 清远,23.70,113.03 东莞,23.02,113.75 中山,22.52,113.38
        广东 潮州,23.65,116.62 揭阳,23.54,116.37 云浮,22.93,112.04
        海南 海口,20.03,110.35 三亚,18.25,109.51 儋州,19.52,109.58 琼海,19.24,110.46 文昌,19.55,110.80 万宁,18.80,110.38
        海南 东方,19.10,108.67 三沙,16.84,112.34 陵水,18.51,110.03
        四川 成都,30.67,104.07 自贡,29.34,104.78 攀枝花,26.59,101.71 泸州,28.89,105.43 德阳,31.13,104.38 绵阳,31.47,104.68
        四川 广元,32.44,105.82 遂宁,30.51,105.57 内江,29.58,105.06 乐山,29.56,103.76 南充,30.80,106.08 眉山,30.04,103.84
        四川 宜宾,28.76,104.64 广安,30.47,106.64 达州,31.21,107.46 雅安,29.99,103.00 巴中,31.87,106.74 资阳,30.12,104.65
        四川 西昌,27.90,102.26
        重庆 重庆,29.56,106.56
        香港 香港,22.28,114.17
        澳门 澳门,22.20,113.55
        台湾 台北,25.05,121.53 高雄,22.62,120.31 台中,24.15,120.68 台南,22.99,120.21 新北,25.06,121.46
        日本 东京,35.69,139.69 大阪,34.69,135.50 京都,35.02,135.75 札幌,43.07,141.35 横滨,35.43,139.65 名古屋,35.18,136.91
        日本 福冈,33.60,130.42 奈良,34.69,135.80
        韩国 首尔,37.57,126.98 釜山,35.10,129.03
        新加坡 新加坡,1.29,103.85
        泰国 曼谷,13.75,100.50 清迈,18.79,98.98
        马来西亚 吉隆坡,3.14,101.69
        印度尼西亚 雅加达,-6.21,106.85
        越南 河内,21.02,105.84 胡志明市,10.82,106.63
        菲律宾 马尼拉,14.60,120.98
        印度 新德里,28.62,77.21 孟买,19.07,72.88 班加罗尔,12.97,77.59
        阿联酋 迪拜,25.08,55.31 阿布扎比,24.45,54.40
        沙特阿拉伯 利雅得,24.69,46.72
        土耳其 伊斯坦布尔,41.01,28.95 安卡拉,39.92,32.85
        英国 伦敦,51.51,-0.13 曼彻斯特,53.48,-2.24 爱丁堡,55.95,-3.20 剑桥,52.20,0.12 牛津,51.75,-1.26 利物浦,53.41,-2.98
        英国 伯明翰,52.48,-1.90 格拉斯哥,55.87,-4.26
        爱尔兰 都柏林,53.33,-6.25
        法国 巴黎,48.85,2.35 里昂,45.75,4.85 马赛,43.30,5.38 尼斯,43.70,7.27
        德国 柏林,52.52,13.41 慕尼黑,48.14,11.58 法兰克福,50.12,8.68 汉堡,53.55,9.99 科隆,50.93,6.95
        瑞士 苏黎世,47.37,8.55 日内瓦,46.20,6.15 伯尔尼,46.95,7.45
        意大利 罗马,41.89,12.51 威尼斯,45.44,12.33 米兰,45.46,9.19 佛罗伦萨,43.78,11.25
        西班牙 马德里,40.42,-3.70 巴塞罗那,41.39,2.16
        葡萄牙 里斯本,38.73,-9.15
        荷兰 阿姆斯特丹,52.37,4.89 鹿特丹,51.92,4.48
        比利时 布鲁塞尔,50.85,4.35
        奥地利 维也纳,48.21,16.37
        丹麦 哥本哈根,55.68,12.57
        芬兰 赫尔辛基,60.17,24.94
        瑞典 斯德哥尔摩,59.33,18.07
        挪威 奥斯陆,59.91,10.75
        波兰 华沙,52.23,21.01
        希腊 雅典,37.98,23.73
        俄罗斯 莫斯科,55.75,37.62 圣彼得堡,59.94,30.31
        美国 纽约,40.71,-74.01 旧金山,37.77,-122.42 洛杉矶,34.05,-118.24 芝加哥,41.85,-87.65 西雅图,47.61,-122.33 华盛顿,38.90,-77.04
        美国 波士顿,42.36,-71.06 拉斯维加斯,36.17,-115.14 迈阿密,25.77,-80.19 休斯顿,29.76,-95.36 圣地亚哥,32.72,-117.16 费城,39.95,-75.16
        美国 达拉斯,32.78,-96.81 亚特兰大,33.75,-84.39 奥斯汀,30.27,-97.74 圣何塞,37.34,-121.89 奥兰多,28.54,-81.38 檀香山,21.31,-157.86
        加拿大 多伦多,43.65,-79.38 温哥华,49.25,-123.12 渥太华,45.41,-75.70 蒙特利尔,45.51,-73.59 卡尔加里,51.05,-114.09
        澳大利亚 悉尼,-33.87,151.21 墨尔本,-37.81,144.96 堪培拉,-35.28,149.13 布里斯班,-27.47,153.03 珀斯,-31.95,115.86 阿德莱德,-34.93,138.60
        新西兰 奥克兰,-36.85,174.76 惠灵顿,-41.29,174.78
        墨西哥 墨西哥城,19.43,-99.13
        巴西 圣保罗,-23.55,-46.64 里约热内卢,-22.91,-43.18
        阿根廷 布宜诺斯艾利斯,-34.61,-58.38
        埃及 开罗,30.06,31.25
        南非 约翰内斯堡,-26.20,28.04 开普敦,-33.93,18.42
        """;
}
