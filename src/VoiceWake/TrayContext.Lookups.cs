using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed partial class TrayContext
{
    private sealed class Lookup(string title, int slot)
    {
        internal readonly string Title = title;
        internal readonly int Slot = slot;
        internal readonly CancellationTokenSource Stop = new();
        internal WeatherRequest? Weather;
        internal Task<string>? Forecast;
        internal DialogueClient? Client;
    }

    private readonly WeatherConversation _weather = new();
    private readonly List<Lookup> _lookups = new(2);
    private Func<string, int, CancellationToken, Task<string>> _forecast = new WeatherService().QueryAsync;

    // Only standalone, timeless explanations go to the two text-only workers.
    // They have no tools, no memory and no path to desktop submission.
    private static readonly Regex ReferenceQuery = new(
        @"^(?:好的?|嗯|那|再|也|你|先|请|麻烦|帮我|替我|给我|去|顺便)*(?:查一下|查一查|查询|查查|查下|查|搜一下|搜索)(?:一下)?(?<topic>什么是.{1,36}|.{1,36}(?:是什么|是什么意思|的意思|的定义|的原理|的区别|有什么区别|怎么读|怎么拼|怎么翻译|的英文|的历史|是谁发明的|的用途|有哪些作用|为什么会.{1,12}))[呢啊吧呀]?$");
    private static readonly Regex ExcludedQuery = new(
        @"今天|当前|现在|近日|最近|今年|实时|最新|明天|昨天|新闻|行情|价格|天气|股价|汇率|几点|我的|屏幕|这台|电脑上|文件|图片|消息|账号|地址|号码|记忆|收藏|密码|并且|然后|顺便再|发给|启动|打开|关闭|删除|执行|保存|下载|提醒|联网|上网|网页|https?|[\\/:：\[\]【】]");

    private bool HandleLookup(string text)
    {
        string key = FollowUp.NormalizeStopText(text);
        if (key.Length is 0 or > 100) return false;
        if (key is "取消查询" or "停止查询" or "不用查了" or "别查了" or "不查了" or "取消天气查询" or "停止查天气" ||
            (_desk.Searching || _desk.PendingLookup) && (key is "取消" or "算了") && _desk.Proposal == null)
        {
            bool weatherOnly = key.Contains("天气");
            int stopped = StopLookups(x => !weatherOnly || x.Weather != null) + _desk.DismissLookups(weatherOnly);
            _weather.Reset();
            LookupReply(stopped > 0 ? "好，不查了。" : "好。");
            return true;
        }
        if (Regex.Match(key, @"^(?:取消|停止|别查)(.+?)的?天气(?:查询)?$") is { Success: true } cancel)
        {
            string city = cancel.Groups[1].Value.TrimEnd('市');
            int stopped = StopLookups(x => x.Weather is { } w && w.City.TrimEnd('市') == city) +
                _desk.DismissLookups(weatherOnly: true, city);
            _weather.Reset();
            LookupReply(stopped > 0 ? $"好，不查{city}了。" : "没有找到这项查询。");
            return true;
        }

        var weather = _weather.Handle(text, Environment.TickCount64);
        if (weather != null)
        {
            if (weather.Reply != null) { LookupReply(weather.Reply, weather.Ask); return true; }
            var fresh = weather.Queries.Where(w => !_lookups.Any(l => l.Weather == w)).ToArray();
            if (fresh.Length == 0) { LookupReply("正在查，马上告诉你。"); return true; }
            if (fresh.Length + _lookups.Count > 2) { _weather.Reset(); LookupReply("等这次查完，你再问我吧。"); return true; }
            foreach (var request in fresh)
            {
                var job = BeginLookup(request.Title);
                job.Weather = request;
                job.Forecast = FetchForecast(request, job.Stop.Token);
            }
            return true;
        }
        if (MemoryConversation.IsSensitive(text) || ExcludedQuery.IsMatch(text) ||
            ReferenceQuery.Match(key) is not { Success: true } match) return false;
        string topic = match.Groups["topic"].Value;
        if (_lookups.Count >= 2) { LookupReply("我正在查两件事，稍等一下再问我吧。"); return true; }
        if (_lookups.Any(l => l.Title == topic)) { LookupReply("正在查，马上告诉你。"); return true; }
        var worker = BeginLookup(topic);
        try
        {
            worker.Client = new DialogueClient(AppPaths.DataDir, lane: "lookup" + worker.Slot);
            worker.Client.Submit(topic, _settings.TtsEnabled, _engine.LastSpeechEndUtcMs,
                _engine.LastUtteranceFinishedUtcMs, Guid.NewGuid().ToString("N"), preferLocalVoice: _settings.PreferLocalVoice);
        }
        catch (Exception ex)
        {
            Log.Warn("reference lookup: " + ex.GetType().Name);
            StopLookups(x => ReferenceEquals(x, worker));
            LookupReply("查询暂时连不上，请检查语音桥是否已更新。");
        }
        return true;
    }

    private async Task<string> FetchForecast(WeatherRequest request, CancellationToken token)
    {
        try { return await _forecast(request.City, request.Day, token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return ""; }
        catch (Exception ex)
        {
            Log.Warn("forecast: " + ex.GetType().Name);
            return $"{request.City}的天气暂时没查到，请稍后再试。";
        }
    }

    private void LookupReply(string text, bool ask = false)
    {
        _desk.Decline();
        _desk.Answer = new() { text = text, followUp = ask };
        _poll.Interval = 80;
        TaskChanged();
        PollBridge();
    }

    private Lookup BeginLookup(string title)
    {
        // There is no request to either the OS or the tool-capable voice session.
        _desk.Decline();
        _paused = null;
        var item = new Lookup(title, _lookups.Any(l => l.Slot == 1) ? 2 : 1);
        _lookups.Add(item);
        _desk.LookupTitles.Add(title);
        _poll.Interval = 80;
        TaskChanged();
        _overlay.ShowConversation(_lookups.Count == 1 ? "正在查" + title : "正在查 " + _lookups.Count + " 项",
            _desk.Active ? "你可以接着说" : "查到后告诉你", true);
        return item;
    }

    private void PollLookups(long now)
    {
        for (int i = 0; i < _lookups.Count;)
        {
            var item = _lookups[i];
            BridgeClient.Event? reply;
            if (item.Forecast is { IsCompletedSuccessfully: true } done)
            {
                string text = done.Result;
                reply = new() { text = text, speechText = text, SourceNote = WeatherService.HasForecast(text) ? WeatherService.Attribution : null };
            }
            else
            {
                reply = item.Client?.Poll(now);
                if (reply == null || reply.state == "working") { i++; continue; }
                if (reply.taskSuggested || reply.state == "error")
                    reply = new() { text = reply.error ?? "这条需要查实时资料，我还没有核实。" };
            }
            reply.IsLookup = true;
            reply.ForecastCity = item.Weather?.City;
            _desk.AnswerLookup(item.Title, reply);
            RemoveLookup(item);
            _lastActivity = Environment.TickCount64;
            TaskChanged();
        }
    }

    private void RemoveLookup(Lookup item)
    {
        _lookups.Remove(item);
        _desk.LookupTitles.Remove(item.Title);
        item.Stop.Dispose();
    }

    private int StopLookups(Func<Lookup, bool>? filter = null)
    {
        int count = 0;
        foreach (var item in _lookups.ToArray())
        {
            if (filter != null && !filter(item)) continue;
            item.Client?.Cancel();
            item.Stop.Cancel();
            RemoveLookup(item);
            count++;
        }
        if (filter == null)
        {
            _desk.DismissLookups();
            _weather.Reset();
        }
        if (!_exiting) TaskChanged();
        return count;
    }

    private void ReplayActivity()
    {
        if (!_settings.TtsEnabled || _meetingPad != null || _desk.Proposal != null || PendingNote ||
            _dialogue.Active != null || _engine.UserPaused || ScreenClipBusy || _previewing ||
            _inputBusy && !_engine.TryLeaveIdleFollowUp()) return;
        ApplyListeningMute(EngineState.Showing, false);
        InterruptVoice();
        ReadResult(latest: true);
        PollBridge();
    }
}
