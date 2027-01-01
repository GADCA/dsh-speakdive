namespace VoiceWake;

// No capture device, model, clipboard, network or UI. All PCM is synthetic.
internal static class MeetingTranscriptionSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        Task.Run(() => TestAsync(check)).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
    }

    internal static float[] Tone(int ms, int rate = 16000)
    {
        float[] pcm = new float[rate * ms / 1000];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = .08f * MathF.Sin(2 * MathF.PI * 270 * i / rate);
        return pcm;
    }

    private static async Task TestAsync(Action<bool, string> check)
    {
        List<string> lines = [], errors = [];
        List<float[]> packets = [];
        var session = new MeetingTranscription(48000, (pcm, rate) =>
        {
            if (pcm.Length > 0) packets.Add(pcm);
            return Task.FromResult(packets.Count == 1 ? " 第一行 " : "。");
        }, lines.Add, errors.Add);
        void Feed(float[] pcm)
        {
            for (int i = 0; i < pcm.Length; i += 767)
                session.Push(pcm.AsSpan(i, Math.Min(767, pcm.Length - i)), 48000);
        }
        Feed(new float[48000]);
        Feed(Tone(40, 48000));    // tap
        Feed(new float[48000]);
        Feed(Tone(500, 48000));
        Feed(new float[14400]);   // hesitation
        Feed(Tone(500, 48000));
        Feed(new float[48000]);
        Feed(Tone(500, 48000));   // finish during speech
        session.Finish();
        await session.Completion;
        check(packets.Count == 2 && packets[0].Length == 48000 * 17 / 10 && packets[1].Length == 33600,
            "会议 · 不规则 48 kHz 音频保留句中停顿，忽略静音与短促杂音，结束时收齐末句");
        check(lines.SequenceEqual(["第一行"]) && packets.All(p => p.All(x => x == 0)) && errors.Count == 0,
            "会议 · 清理已用音频，不显示空白或纯标点");

        packets.Clear();
        Task<string> Decode(float[] pcm, int rate)
        {
            if (pcm.Length > 0) packets.Add(pcm);
            return Task.FromResult("记录");
        }
        session = new MeetingTranscription(16000, Decode, lines.Add, errors.Add);
        session.Push(Tone(8100), 16000);
        session.Push(new float[3840], 16000);
        session.Push(Tone(32000), 16000);
        session.Finish();
        await session.Completion;
        check(packets.Select(p => p.Length).SequenceEqual([132800, 240000, 240000, 32000]) && errors.Count == 0,
            "会议 · 优先在长句短暂停顿处分段，连续发言按 15 秒上限分段");

        packets.Clear();
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session = new MeetingTranscription(16000, async (pcm, rate) =>
        {
            await stalled.Task;
            return await Decode(pcm, rate);
        }, lines.Add, errors.Add);
        for (int i = 0; i < 5; i++)
        {
            session.Push(Tone(500), 16000);
            session.Push(new float[16000], 16000);
        }
        bool stopped = !session.Push(Tone(500), 16000);
        stalled.SetResult();
        await session.Completion;
        check(stopped && packets.Count == 4 && errors.Count == 1 && errors[0].Contains("速度"),
            "会议 · 识别过慢时队列有界并提示，已入队语句按序处理");

        errors.Clear();
        session = new MeetingTranscription(16000, Decode, lines.Add, errors.Add);
        session.Push(Tone(500), 16000);
        session.Push(Tone(500, 48000), 48000);
        await session.Completion;
        check(packets.Count == 5 && errors.Count == 1 && errors[0].Contains("输入"),
            "会议 · 采样率变化时只收尾已有语音并报告中断");

        lines.Clear();
        errors.Clear();
        var arrived = new TaskCompletionSource<float[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session = new MeetingTranscription(16000, async (pcm, rate) =>
        {
            if (pcm.Length == 0) return "";
            arrived.SetResult(pcm);
            await release.Task;
            return "迟到的转写";
        }, lines.Add, errors.Add);
        session.Push(Tone(500), 16000);
        session.Push(new float[16000], 16000);
        var inFlight = await arrived.Task;
        session.Abandon();
        release.SetResult();
        await session.Completion;
        check(inFlight.All(x => x == 0) && lines.Count == 0 && errors.Count == 0,
            "会议 · 应用退出时销毁在途音频并丢弃迟到的识别结果");

        await VoiceEngine.TestMeetingRoutingAsync(check);
    }
}

public sealed partial class VoiceEngine
{
    internal static async Task TestMeetingRoutingAsync(Action<bool, string> check)
    {
        using var engine = new VoiceEngine(new AppSettings())
        {
            _state = EngineState.Listening, _keywordState = EngineState.Listening,
            _sampleRate = 16000, _ringMax = 40000, _asrReady = true
        };
        int forwarded = 0;
        engine.FinalText += _ => forwarded++;
        engine.PartialText += _ => forwarded++;
        engine.Notice += _ => forwarded++;
        engine.FastEyeStopped += () => forwarded++;
        engine.StateChanged += (s, _) => { if (s == EngineState.Woken) forwarded++; };

        List<string> lines = [], errors = [];
        var unblock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<string> Decode(float[] pcm, int rate)
        {
            if (pcm.Length == 0) return "";
            await unblock.Task;
            return pcm.Length == 8000 ? "你好小易，确认执行" : "停止";
        }
        bool Begin(Func<float[], int, Task<string>> decode)
        {
            lock (engine._gate) return engine.BeginMeetingLocked(lines.Add, errors.Add, decode, out _);
        }
        bool rejected = !Begin(Decode);
        engine._captureOnline = true;
        engine._asrReady = false;
        engine._s.Asr.Model = "";
        check(!engine.TryBeginMeeting(lines.Add, errors.Add, out string error) && !engine.MeetingActive &&
            error.Contains("模型"), "会议 · 模型缺失时拒绝启动，提供可理解的原因");
        engine._asrReady = true;
        foreach (var state in new[] { EngineState.Woken, EngineState.Recognizing, EngineState.Paused, EngineState.Yielding })
        {
            engine._state = state;
            rejected &= !Begin(Decode);
        }
        engine._state = EngineState.Showing;
        engine._duplexMode = true;
        rejected &= !Begin(Decode);
        engine._duplexMode = false;
        engine._fastEyeMode = true;
        rejected &= !Begin(Decode);
        engine._fastEyeMode = false;
        engine._assistantWorking = true;
        rejected &= !Begin(Decode);
        engine._assistantWorking = false;
        engine._ttsSpeaking = true;
        rejected &= !Begin(Decode);
        engine._ttsSpeaking = false;
        check(rejected, "会议 · 设备离线、暂停、让路、语音输入、对话、播报及任务期间拒绝开启");
        float[] voice = MeetingTranscriptionSelfTest.Tone(500);
        engine._ring.Add(.25f);
        long before = engine.ListeningGeneration;
        engine.SetMeetingWindow(true);
        engine.Process(voice, 16000);
        engine.Process(voice, 16000);
        check(!engine.MeetingActive && engine.ListeningGeneration != before && engine._ring.Count == 0 &&
            engine.InputLevel == 0 && !engine.BeginManualListening() && !engine.BeginFollowUp() &&
            !engine.SetTtsSpeaking(true), "会议 · 手写期间不转写、无唤醒预录，停用语音交互和迟到的命令");
        check(Begin(Decode) && engine.MeetingActive && !Begin(Decode) && engine._ring.Count == 0,
            "会议 · 开启时清除唤醒预录，同一时刻仅接受一次开启");
        long boundary = engine._meetingBoundary;
        engine.Process(voice, 16000, boundary - 1);
        engine.Process(voice, 16000);  // first packet straddles boundary
        engine.Process(voice, 16000);
        engine.SetMeetingPaused(true);
        engine.Process(voice, 16000);
        engine.Process(voice, 16000);
        check(engine.InputLevel == 0 && !engine.BeginManualListening() && !engine.BeginFollowUp(),
            "会议 · 暂停转写不启用唤醒、手动输入或追问");
        engine.SetMeetingPaused(false);
        engine.Process(voice, 16000);
        engine.Process(MeetingTranscriptionSelfTest.Tone(600), 16000);
        engine.SetDuplexMode(true);
        engine.SetFastEyeMode(true);
        var end = engine.EndMeetingAsync();
        var alsoEnd = engine.EndMeetingAsync();
        engine.Process(voice, 16000);
        check(!end.IsCompleted && engine.MeetingActive && !engine.SetTtsSpeaking(true) &&
            !engine.DuplexMode && !engine.FastEyeMode && !engine.BeginManualListening(),
            "会议 · 收尾阶段停止接收，不抢占播报、连续对话或桌面指令");
        unblock.SetResult();
        await Task.WhenAll(end, alsoEnd);
        engine.Process(voice, 16000);
        engine.Process(voice, 16000);
        check(!engine.MeetingActive && !engine.CanStartInput() && engine._ring.Count == 0 &&
            !engine.BeginManualListening(), "会议 · 收尾后仍在编辑时，不恢复日常唤醒");
        engine.SetMeetingWindow(false);
        engine.Process(voice, 16000, boundary);
        engine.Process(voice, 16000);
        check(lines.SequenceEqual(["你好小易，确认执行", "停止"]) && forwarded == 0 && errors.Count == 0 &&
            !engine.MeetingActive && engine.CanStartInput() && engine._ring.Count == 0,
            "会议 · 唤醒和命令词只作原文，暂停与跨界音频被丢弃，关窗后恢复正常监听");

        bool started = Begin((pcm, _) => pcm.Length == 0 ? Task.FromResult("") :
            throw new InvalidOperationException("synthetic-private-phrase"));
        engine.Process(voice, 16000);
        engine.Process(voice, 16000);
        engine.Process(new float[16000], 16000);
        if (started) await engine._meeting!.Completion;
        check(started && errors.Count == 1 && !errors[0].Contains("synthetic-private-phrase") &&
            engine.MeetingActive && !engine.BeginManualListening(),
            "会议 · 识别异常只发通用提示，等待界面确认前保持隔离");
        await engine.EndMeetingAsync();
        started = Begin(Decode);
        lock (engine._gate) engine.MarkCaptureOffline();
        await engine.EndMeetingAsync();
        check(started && errors.Count == 2 && engine.State == EngineState.Error && !engine.CanStartInput(),
            "会议 · 设备断开后保持离线，不误恢复监听");
        engine._captureOnline = true;
        engine.SetIdleState();
        started = Begin(Decode);
        engine.SetUserPaused(true);
        await engine.EndMeetingAsync();
        check(started && errors.Count == 3 && engine.State == EngineState.Paused && !engine.CanStartInput(),
            "会议 · 全局暂停优先，结束时不擅自恢复");
    }
}
