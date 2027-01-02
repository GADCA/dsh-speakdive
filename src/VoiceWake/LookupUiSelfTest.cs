using System.Text.Json;

namespace VoiceWake;

internal sealed partial class TrayContext
{
    private void CheckLookupUi(string instanceId)
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Lookup UI: " + name);
        }
        void Write(string path, object data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(data));
        }
        void Poll()
        {
            _announceAfter = _replyHold = 0;
            PollConversation();
        }
        void Speak(string message)
        {
            OnFinalText(message, handsFree: true);
            Poll();
            Check(_desk.Active && _desk.Proposal == null && _dialogue.Active == null &&
                !_lastReply.Contains("后台") && !_desk.TaskBadge.Contains("后台"), message);
        }

        var jobs = new List<(WeatherRequest Query, CancellationToken Token, TaskCompletionSource<string> Result)>();
        _forecast = (city, day, token) =>
        {
            var promise = new TaskCompletionSource<string>();
            jobs.Add((new(city, day), token, promise));
            return promise.Task;
        };
        Write(Path.Combine(_bridge.Folder, "heartbeat.json"), new
        {
            version = 2, duplex = 1, instanceId, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            bridgeVersion = BridgeClient.RequiredVersion, lookups = 2, speech = 1
        });
        StartChat();
        Speak("新任务，查一下天气");
        Check(_lastReply.Contains("城市") && _bridge.Active == null, "weather is safe even with a task prefix");
        Speak("好好的，你先去给我查一下今天的天气怎么样吧。");
        Check(_lastReply.Contains("城市") && jobs.Count == 0 && _bridge.Active == null, "city clarification");
        Speak("北京");
        Speak("查一下北京今天的天气");
        Speak("再查一下上海的天气");
        Check(jobs.Count == 2 && jobs[0].Query == new WeatherRequest("北京", 0) &&
            jobs[1].Query == new WeatherRequest("上海", 0) && _bridge.Active == null, "duplicate & parallel weather");
        Speak("那明天呢");
        Check(jobs.Count == 2, "limit in-flight requests");
        Speak("现在几点了");
        Check(_lastReply.StartsWith("现在是") && _desk.Searching, "chat during lookup");

        _engine.SimulateInputState(EngineState.Woken);
        jobs[0].Result.SetResult("北京今天晴，最高十度。");
        jobs[1].Result.SetResult("上海今天多云，最高十二度。");
        Poll();
        Check(_lastReply.StartsWith("现在是") && !_desk.Searching && _desk.Completion != null, "wait for microphone");
        _engine.SimulateInputState(EngineState.Showing);
        Poll();
        Check(_lastReply.StartsWith("北京今天晴") && _lastReply.Contains(WeatherService.Attribution) &&
            _lastAudio?.speechText == "北京今天晴，最高十度。", "automatic first result, credits not spoken");
        Poll();
        Check(_lastReply.StartsWith("上海今天多云") && _desk.Completion == null, "automatic second result");
        Speak("查一下杭州天气");
        Speak("那明天呢");
        Check(jobs.Count == 4 && jobs[3].Query == new WeatherRequest("杭州", 1), "follow-up date");
        Speak("取消杭州的天气查询");
        Check(jobs[2].Token.IsCancellationRequested && jobs[3].Token.IsCancellationRequested && !_desk.Searching,
            "cancel only the requested city");
        jobs[2].Result.SetResult("旧答案");
        jobs[3].Result.SetResult("旧答案");
        Poll();
        Check(!_lastReply.Contains("旧答案") && _desk.Completion == null, "discard cancelled results");

        OnFinalText("新任务，整理文件");
        Check(_desk.Proposal == "整理文件" && _bridge.Active == null, "desktop still requires approval");
        OnFinalText("确认执行");
        var file = _bridge.Active ?? throw new InvalidOperationException("missing mock desktop task");
        Speak("帮我查一下光合作用的原理");
        Speak("查一下广州的天气");
        Check(_bridge.Active == file && _desk.Busy && _lookups.Count == 2 && jobs.Count == 5, "parallel work");
        string lookup = _lookups[0].Client!.Active!;
        Speak("取消广州的天气查询");
        Check(_lookups.Count == 1 && jobs[4].Token.IsCancellationRequested && _bridge.Active == file, "targeted stop");
        OnFinalText("为什么天空是蓝色的");
        string chat = _dialogue.Active ?? throw new InvalidOperationException("missing foreground question");
        Write(Path.Combine(_bridge.Folder, "lookup1", "out", lookup),
            new { file = lookup, instanceId, state = "done", id = "definition", text = "植物利用光能合成有机物。" });
        Poll();
        Check(_desk.Busy && !_desk.Searching && _desk.Completion?.text == "植物利用光能合成有机物。", "lookup did not finish desktop work");
        Write(Path.Combine(_bridge.Folder, "reply.json"), new { file, id = "document", text = "文件整理好了。" });
        Write(Path.Combine(_bridge.Folder, "dialogue", "out", chat),
            new { file = chat, instanceId, state = "done", id = "sky", text = "蓝光更容易被散射。" });
        Poll();
        Check(_lastReply == "蓝光更容易被散射。" && !_desk.Busy, "conversation takes priority");
        Poll();
        Check(_lastReply == "植物利用光能合成有机物。", "first query");
        Poll();
        Check(_lastReply == "文件整理好了。" && _desk.Completion == null, "desktop report delivered once");
        Speak("查一下苏州的天气");
        _engine.SimulateInputState(EngineState.Woken);
        jobs.Last().Result.SetResult("不应再播报");
        Poll();
        Check(_desk.PendingLookup, "reply returned during cancellation");
        _engine.SimulateInputState(EngineState.Showing);
        Speak("取消苏州的天气查询");
        Check(!_desk.PendingLookup && !_lastReply.Contains("不应再播报"), "cancel delayed announcement");
        Speak("查一下深圳的天气");
        EndChat(false);
        Check(jobs.Last().Token.IsCancellationRequested && !_desk.Searching && !_desk.Active, "end retires queries");
        Console.WriteLine("Lookup UI: spoken city, parallel weather and chat, task approval, result order and cancellation passed.");
    }
}
