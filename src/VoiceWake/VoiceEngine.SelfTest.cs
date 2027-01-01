namespace VoiceWake;

public sealed partial class VoiceEngine
{
    // Deliberately never call Start(), create a model, open WASAPI, or send a command.
    // The fake clock advances by passing explicit timestamps to the endpoint logic.
    internal static void CheckInputLogic(Action<string, bool> check)
    {
        void Command(string raw, string expected, bool includesWake = true, string wakeWord = "你好小yi")
        {
            string actual = UtterancePolicy.Command(raw, includesWake, wakeWord);
            check($"'{raw}' -> '{actual}', expected '{expected}' (wake={includesWake})", actual == expected);
        }

        Command("你好小易，截图", "截图");
        Command("你好，小易，暂停", "暂停");
        Command("你好小yi停", "停");
        Command("嗯，你好小Yi，不要打开微信", "不要打开微信");
        Command("您好，小易。", "");
        Command("你好小米。", "");
        Command("你好，小易，打开小米商城", "打开小米商城");
        Command("你好，", "");
        Command("你好小鹿，截图", "截图", wakeWord: "你好小鹿");
        Command("…。", "", false);
        foreach (var s in new[] { "不要打开小米商城", "别把小米加进去", "打开小米商城", "小米手机多少钱",
                                 "帮我搜小米手机", "把音量调小一点", "小明是谁", "别对小易说话", "不要！",
                                 "小米，华为哪个更好", "小姨的电话", "小一号的字体", "小易是谁" })
        {
            Command(s, s);
            Command(s, s, false);
        }
        Command("小易", "小易", false);
        Command("小米", "小米", false);

        // Mark ASR warm to suppress background prewarming. No model or timers exist.
        var settings = new AppSettings { FollowUpWaitMs = 8200 };
        using (var offline = new VoiceEngine(settings))
        {
            offline.SetState(EngineState.Error, "麦克风不可用");
            offline.SetUserPaused(true);
            offline.SetUserPaused(false);
            check("pause/resume cannot invent a microphone or a timer", offline.State == EngineState.Error &&
                !offline.BeginManualListening() && !offline.BeginFollowUp());
        }
        using var engine = new VoiceEngine(settings)
        {
            _state = EngineState.Listening,
            _keywordState = EngineState.Listening,
            _captureOnline = true,
            _asrReady = true,
            _ringMax = 16000 * 5 / 2,
        };
        var delivered = new List<string>();
        engine.FinalText += delivered.Add;

        check("configured follow-up starts", engine.BeginFollowUp());
        engine.TickInput(engine._wakeAt.AddMilliseconds(5200));
        check("configured wait exceeds VAD timeout", engine.FollowUpActive);
        engine.TickInput(engine._wakeAt.AddMilliseconds(8200));
        check("configured wait expires", engine.State == EngineState.Listening);
        check("short override starts", engine.BeginFollowUp(1250));
        engine.TickInput(engine._wakeAt.AddMilliseconds(1250));
        check("short override expires", engine.State == EngineState.Listening);

        engine.SetFastEyeMode(true);
        check("continuous follow-up starts", engine.BeginFollowUp());
        long generation = engine.ListeningGeneration;
        float[] silence = new float[1600];
        for (int i = 0; i < 1200; i++)
        {
            engine.Process(silence, 16000);
            engine.TickInput(engine._wakeAt.AddMilliseconds(i * 100));
            if (engine.State != EngineState.Woken) break;
        }
        check("two minutes of silence cause no decoding or timeout",
            engine.FollowUpActive && engine.State == EngineState.Woken && generation == engine.ListeningGeneration);
        check("silent buffer bounded, input meter at rest", engine._utt.Count <= 8000 && engine.InputLevel == 0);
        engine.CancelListening();
        engine.SetFastEyeMode(false);

        float[] speech = Enumerable.Repeat(0.08f, 1600).ToArray();
        check("idle engine accepts playback", engine.SetTtsSpeaking(true));
        engine.Process(speech, 16000);
        engine.SetTtsSpeaking(false);
        engine.Process(speech, 16000);
        check("immediate answer preserved without preceding playback", engine.BeginFollowUp() &&
            engine._utt.Count == speech.Length && engine._speechStartedAt != default);
        engine.Process(speech, 16000);
        check("voice meter follows input", engine.InputLevel is > 0 and <= 1);
        generation = engine.ListeningGeneration;
        int samples = engine._utt.Count;
        check("late playback cannot replace active input", !engine.SetTtsSpeaking(true) &&
            !engine._ttsSpeaking && generation == engine.ListeningGeneration && samples == engine._utt.Count);
        engine._state = EngineState.Recognizing;
        check("late playback cannot replace recognition", !engine.SetTtsSpeaking(true) &&
            engine.State == EngineState.Recognizing && generation == engine.ListeningGeneration);
        engine.CancelListening();
        check("cancel resets input", engine.State == EngineState.Listening && engine.InputLevel == 0 &&
            !engine.FollowUpActive && engine._utt.Count == 0);
        check("manual listening starts without old audio", engine.BeginManualListening() && engine._utt.Count == 0);
        check("previous partial cannot overwrite new input", !engine.IsCurrent(generation, EngineState.Woken));
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(generation, "打开微信");
        check("cancelled ASR cannot deliver during a new recognition",
            delivered.Count == 0 && engine.State == EngineState.Recognizing);
        generation = engine.ListeningGeneration;
        engine.SetUserPaused(true);
        check("paused engine rejects playback", !engine.SetTtsSpeaking(true) && !engine._ttsSpeaking);
        engine.AcceptTranscript(generation, "打开微信");
        check("pause blocks delayed results and new input", delivered.Count == 0 && engine.State == EngineState.Paused &&
            !engine.BeginManualListening() && !engine.BeginFollowUp());
        engine.SetUserPaused(false);
        engine.BeginWake(manual: false);
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "你好小易，截图");
        check("short command delivered exactly once", delivered.SequenceEqual(new[] { "截图" }));
        engine.BeginWake(manual: false);
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "你好小易。");
        check("wake-only result waits without a second keyword", engine.State == EngineState.Woken && !engine._includesWake);
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "打开小米商城");
        check("second segment retains subject", delivered.SequenceEqual(new[] { "截图", "打开小米商城" }));
        engine.StartInput(includesWake: false, followUp: true);
        check("manual replay may close empty follow-up", engine.TryLeaveIdleFollowUp() && !engine.FollowUpActive);
        engine.StartInput(includesWake: false, followUp: true);
        engine._speechStartedAt = DateTime.UtcNow;
        check("manual replay never interrupts new speech", !engine.TryLeaveIdleFollowUp() && engine.FollowUpActive);
        engine.CancelListening();

        engine._yielding = true;
        engine.SetIdleState();
        check("yielded engine rejects playback", !engine.SetTtsSpeaking(true) && !engine._ttsSpeaking);
        engine.SetYieldToOtherMicApps(false);
        check("shared mode resumes immediately", engine.BeginManualListening());
        engine.MarkCaptureOffline();
        engine.SetUserPaused(true);
        engine.SetUserPaused(false);
        check("disconnect survives pause and blocks follow-up", engine.State == EngineState.Error &&
            !engine.BeginManualListening() && !engine.BeginFollowUp() && engine.InputLevel == 0);
        engine.SetUserPaused(true);
        engine._captureOnline = true;
        engine.SetIdleState();
        check("reconnecting while paused keeps pause", engine.State == EngineState.Paused &&
            !engine.BeginManualListening());
        engine.SetUserPaused(false);
        check("reconnected device can listen again", engine.BeginManualListening());
        engine.CancelListening();
        engine.SetFastEyeMode(true);
        string? notice = null;
        engine.Notice += message => notice = message;
        engine.BeginFollowUp();
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "好的，停止吧");
        check("continuous stop stays local", notice == "已结束连续对话" && !engine.FastEyeMode && delivered.Count == 2);
        CheckDuplexLogic(check);
    }

    // Synthetic microphone and render buffers only. No driver, microphone, TTS or model.
    private static void CheckDuplexLogic(Action<string, bool> check)
    {
        var vad = new VadSettings { SilenceMs = 1100, EarlySilenceMs = 480 };
        foreach (var fragment in new[]
        {
            "然后", "可以查一下那个……", "让我想想。", "还有，", "第一、", "如果", "呃", "就是", "等我想想",
            "我想让你", "那个，我想问一下。", "请先把这份报告", "能不能帮我把这个", "我有三个要求",
            "第一点是", "第二个问题", "还有，第三项。", "要带苹果、香蕉、", "需要以下几点：", "等我想一下",
            "如果明天下雨的话", "嗯，因为我昨天忘了", "虽然这个文件能打开。", "一方面工作比较忙", "我先说下，所以"
        })
            check("duplex holds a hesitation: " + fragment, UtterancePolicy.EndpointMs(vad, false, true, fragment) == 3000);
        foreach (var complete in new[]
        {
            "现在几点", "现在几点了", "请问今天星期几", "这件事怎么办", "还需要多久", "你知道为什么吗",
            "如果明天下雨怎么办", "如果明天下雨，我们打车。", "如果下雨就打车。", "因为下雨所以取消。", "第三个问题解决了吗",
            "请把这份报告发给我。", "帮我选这个。", "然后呢", "等一下！", "取消。"
        })
            check("duplex accepts a completed phrase: " + complete, UtterancePolicy.EndpointMs(vad, false, true, complete) == 480);
        foreach (var neutral in new[] { "好", "停", "继续", "结束聊天", "我还在说", "你知道吗，", "我选第一个", "这个问题怎么样解决" })
            check("duplex keeps ordinary waiting time: " + neutral, UtterancePolicy.EndpointMs(vad, false, true, neutral) == 1100);
        check("ordinary and continuous retain their own pause rules",
            UtterancePolicy.EndpointMs(vad, false, false, "然后") == vad.SilenceMs &&
            UtterancePolicy.EndpointMs(vad, true, false, "然后") == vad.FastEyeSilenceMs &&
            UtterancePolicy.EndpointMs(vad, false, false, "现在几点") == vad.SilenceMs &&
            UtterancePolicy.EndpointMs(vad, true, false, "我想让你。") == vad.FastEyeEarlySilenceMs);
        check("a complete question respects user early silence",
            UtterancePolicy.EndpointMs(vad, false, true, "如果下雨，怎么办？") == 480 &&
            UtterancePolicy.EndpointMs(vad, false, true, "然后？") == 480);
        check("no fresh ASR does not extend the turn", UtterancePolicy.EndpointMs(vad, false, true, "") == 1100);
        vad.EarlySilenceMs = 0;
        vad.SilenceMs = 4000;
        check("duplex preserves long custom pauses and disabled early silence",
            UtterancePolicy.EndpointMs(vad, false, true, "等我想想") == 4000 &&
            UtterancePolicy.EndpointMs(vad, false, true, "在吗？") == 4000 &&
            UtterancePolicy.EndpointMs(vad, false, true, "现在几点") == 4000);
        static float[] Tone(int rate, int ms, double hz, double gain = .08, int startMs = 0) =>
            Enumerable.Range(0, rate * ms / 1000).Select(i =>
            {
                double t = i / (double)rate + startMs * .001;
                return (float)(gain * (.7 * Math.Sin(2 * Math.PI * hz * t) + .3 * Math.Sin(2 * Math.PI * (hz * 2.1 + 37) * t)));
            }).ToArray();

        using var engine = new VoiceEngine(new AppSettings())
        {
            _state = EngineState.Showing, _keywordState = EngineState.Listening,
            _captureOnline = true, _asrReady = true, _ringMax = 40000
        };
        var texts = new List<string>();
        engine.FinalText += texts.Add;
        int wakes = 0;
        engine.StateChanged += (s, _) => { if (s == EngineState.Woken) wakes++; };
        var near = Tone(16000, 160, 267);
        var quiet = new float[1600];
        static bool Triggers(float[] samples, bool guard = false, int rate = 16000) =>
            new DuplexGate().Detect(samples, rate, .0015, false, null, guard);
        var low = Tone(16000, 160, 191, .020);
        var moderate = Tone(16000, 160, 191, .036);
        var random = new Random(617);
        var burst = Enumerable.Range(0, 1600).Select(i =>
            (float)(.25 * Math.Exp(-i / 500d) * (random.NextDouble() - .5))).ToArray();
        var clicks = new float[3200];
        for (int i = 0; i < clicks.Length; i += 73) clicks[i] = .8f;
        var beep = Enumerable.Range(0, 3200).Select(i => (float)(.08 * Math.Sin(2 * Math.PI * 440 * i / 16000))).ToArray();
        check("short broadband burst does not interrupt", !Triggers(burst) && !Triggers(burst, true));
        check("pure beeps and clicks do not interrupt", !Triggers(beep) && !Triggers(clicks));
        check("guard rejects low level speech-like sound", Triggers(low) && !Triggers(low, true));
        check("guard waits an extra frame for an uncertain onset",
            !Triggers(moderate[..1280], true) && Triggers(moderate[..1920], true));
        check("a strong short syllable needs no extra delay", Triggers(near[..1280], true));
        check("guard handles ordinary mic sample rates", Triggers(Tone(44100, 160, 146), true, 44100)
            && Triggers(Tone(48000, 160, 230), true, 48000));
        engine.SetAssistantWorking(true);
        engine.Process(near, 16000);
        check("wake-free conversation requires opt-in", wakes == 0 && !engine.DuplexMode);
        engine.SetDuplexMode(true);
        for (int i = 0; i < 300; i++) engine.Process(quiet, 16000);
        check("silent duplex does not reserve microphone focus or mute playback",
            !engine.BeginFollowUp() && wakes == 0 && engine._ring.Count <= 4480 && engine.State == EngineState.Showing);
        engine.Process(near[..640], 16000);
        check("an onset briefly defers a late reply", !engine.SetTtsSpeaking(true));
        engine.Process(quiet, 16000);
        check("a click does not interrupt", wakes == 0);
        engine.Process(near, 16000);
        check("working assistant accepts a direct question with onset preserved", wakes == 1 &&
            engine.State == EngineState.Woken && !engine.FollowUpActive && engine._utt.TakeLast(near.Length).SequenceEqual(near));
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "你好小易，现在几点？");
        check("duplex wake prefix is removed", texts.SequenceEqual(new[] { "现在几点？" }));
        check("foreground playback can coexist with task", engine.SetTtsSpeaking(true, "现在是下午三点。") && engine._assistantWorking);
        int starts = 0;
        bool Start(DuplexReference reply) =>
            engine.StartPlaybackAsync(reply, () => starts++, default).GetAwaiter().GetResult();
        var output = engine.PlaybackReference!;
        check("playback locks only at output start", !engine._ttsSpeaking && Start(output) && engine._ttsSpeaking);
        engine.Process(near, 16000);
        check("no tap means wake-word or manual interruption only", wakes == 1 && !engine.DuplexBargeInReady);

        // Delayed, attenuated and inverted copy of a 24 kHz TTS reply, sampled by a 16 kHz mic.
        var pcm = System.Runtime.InteropServices.MemoryMarshal.AsBytes(Tone(24000, 360, 181).AsSpan()).ToArray();
        var source = new NAudio.Wave.BufferedWaveProvider(NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(24000, 1));
        source.AddSamples(pcm, 0, pcm.Length);
        var copy = new byte[pcm.Length];
        check("TTS tap passes original samples intact",
            output.Tap(source).Read(copy, 0, copy.Length) == pcm.Length && copy.SequenceEqual(pcm));
        var echo = Tone(16000, 160, 181, -.04, 75);
        engine.Process(echo, 16000);
        check("delayed playback echo does not wake", wakes == 1 && engine.DuplexBargeInReady);
        var mixed = near.Zip(echo, (voice, reflected) => voice + .32f * reflected).ToArray();
        engine.Process(mixed, 16000);
        check("near speech over playback interrupts without a wake phrase",
            wakes == 2 && engine.State == EngineState.Woken && !engine.FollowUpActive);
        engine.SetTtsSpeaking(false);
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "现在是下午三点");
        check("ASR echo guard cannot submit the assistant's own response", texts.Count == 1 && !engine.DuplexBargeInReady);
        engine.SetTtsSpeaking(true);
        output.Append(near, 16000, 1);
        check("old player cannot prime a later interruption", !engine.DuplexBargeInReady);
        check("manual interruption works without playback reference", engine.BeginManualListening());
        engine.SetTtsSpeaking(false);
        engine.SetDuplexMode(false);
        check("leaving duplex preserves an explicit manual input", engine.State == EngineState.Woken);
        engine.CancelListening();
        engine.SetAssistantWorking(false);
        engine.SetDuplexMode(true);
        engine.Process(near, 16000);
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "取消");
        check("idle duplex leaves stop and cancellation semantics to TrayContext",
            texts.Count == 2 && texts[^1] == "取消" && engine.DuplexMode && engine.LastInputHandsFree);
        long queued = engine.ListeningGeneration;
        engine.SetDuplexMode(false);
        check("leaving duplex retires a queued UI transcript", queued != engine.ListeningGeneration);
        engine.SetDuplexMode(true);
        engine.SetTtsSpeaking(true);
        engine.SetTtsSpeaking(false);
        engine.Process(near, 16000);
        check("display-only replies have no acoustic tail", engine.State == EngineState.Woken);
        engine._state = EngineState.Recognizing;
        long generation = engine.ListeningGeneration;
        engine.SetDuplexMode(false);
        engine.AcceptTranscript(generation, "迟到的输入");
        check("leaving duplex invalidates only automatic input", texts.Count == 2 && engine.State == EngineState.Listening);
        engine.SetAssistantWorking(true);
        engine.SetDuplexMode(true);
        engine.BeginManualListening();
        long manual = engine.ListeningGeneration;
        engine._state = EngineState.Recognizing;
        engine.CloseConversation();
        engine.AcceptTranscript(manual, "不该提交");
        check("closing retires manual ASR without cancelling desktop work",
            manual != engine.ListeningGeneration && engine.State == EngineState.Listening &&
            texts.Count == 2 && !engine.DuplexMode && engine._assistantWorking);
        engine.SetDuplexMode(true);
        engine.BeginWake(manual: false);
        long explicitWake = engine.ListeningGeneration;
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(explicitWake, "问个问题");
        check("keyword input is not a hands-free onset", !engine.LastInputHandsFree);
        engine._state = EngineState.Listening; // the UI callback may be delayed past the overlay timeout
        engine.CloseConversation();
        check("closing retires a queued explicit wake after showing expires",
            texts.Count == 3 && explicitWake != engine.ListeningGeneration && engine.State == EngineState.Listening);
        engine.SetDuplexMode(true);
        engine.SetTtsSpeaking(true);
        var preparing = engine.PlaybackReference!;
        engine.Process(near[..640], 16000);
        var pending = engine.StartPlaybackAsync(preparing, () => starts++, default);
        engine.Process(near[640..], 16000);
        check("speech while synthesizing wins at the first buffer",
            !pending.GetAwaiter().GetResult() && starts == 1 && engine.State == EngineState.Woken);
        engine.CancelListening();
        check("stale first buffer cannot restart when idle", !Start(preparing) && starts == 1);
        engine.SetTtsSpeaking(false);
        engine.SetTtsSpeaking(true);
        var retry = engine.PlaybackReference!;
        try { engine.StartPlaybackAsync(retry, () => starts++, new CancellationToken(true)).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        check("cancelled buffer never starts", !engine._ttsSpeaking && starts == 1);
        try { engine.StartPlaybackAsync(retry, () => throw new IOException(), default).GetAwaiter().GetResult(); }
        catch (IOException) { }
        check("output failure leaves duplex listening", !engine._ttsSpeaking && engine.DuplexMode);
        check("new reply may play", Start(retry));
        engine.EndPlayback(output);
        check("previous output callback cannot release a new player", engine._ttsSpeaking);
        engine.EndPlayback(retry);
        engine.Process(near, 16000);
        check("a stopped player keeps its acoustic tail", engine.State == EngineState.Listening);
        engine._playbackEndedAt = DateTime.UtcNow.AddMilliseconds(-500);
        engine.Process(near, 16000);
        check("speech between sentences suppresses the next one", engine.State == EngineState.Woken && !Start(retry));
        engine.CloseConversation();
        engine.SetAssistantWorking(false);
        engine.SetDuplexMode(true);
        engine._s.DuplexNoiseGuard = true;
        engine.Process(low, 16000);
        check("guard applies only to automatic onset", engine.State == EngineState.Listening && engine.BeginManualListening());
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "好");
        check("manual single syllable is preserved", !engine.LastInputHandsFree && texts[^1] == "好");
        engine.SetTtsSpeaking(true, "旧片段。");
        var stream = engine.PlaybackReference!;
        engine.UpdateSpokenText(stream, "第一句话。");
        check("first stream segment can play", Start(stream));
        engine.EndPlayback(stream);
        engine.UpdateSpokenText(stream, "现在开始第二句话。");
        engine.UpdateSpokenText(output, "过期播放器。");
        check("old player cannot overwrite current speech", engine._speakingText == "现在开始第二句话。" && Start(stream));
        stream.Append(Tone(24000, 360, 181), 24000, 1);
        engine.Process(echo, 16000);
        check("guard rejects reflected audio in a new segment", engine.State == EngineState.Showing);
        engine.Process(mixed[..960], 16000);
        engine.EndPlayback(stream);
        engine.UpdateSpokenText(stream, "准备播出的第三句话。");
        var nextPart = engine.StartPlaybackAsync(stream, () => starts++, default);
        engine.Process(mixed[960..], 16000);
        check("speech across a streamed sentence boundary prevents the next player", !nextPart.GetAwaiter().GetResult());
        check("guard preserves first syllable across blocks while playing",
            engine.State == EngineState.Woken && engine._utt.TakeLast(mixed.Length).SequenceEqual(mixed));
        engine.UpdateSpokenText(stream, "来晚的下一段。");
        engine.EndPlayback(stream);
        engine.SetTtsSpeaking(false);
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "现在开始第二句话");
        check("interruption compares against the actual segment", texts.Count == 4 && engine.State == EngineState.Listening);
        engine.Process(near[..1280], 16000);
        engine._state = EngineState.Recognizing;
        engine.AcceptTranscript(engine.ListeningGeneration, "停");
        check("guard leaves short automatic commands intact", engine.LastInputHandsFree && texts[^1] == "停");
        engine.SetUserPaused(true);
        engine.Process(near, 16000);
        engine.SetUserPaused(false);
        check("pause disarms wake-free detection", !engine.DuplexMode && engine.State == EngineState.Listening);
        engine.SetDuplexMode(true);
        engine.MarkCaptureOffline();
        check("mic loss disarms duplex", !engine.DuplexMode && engine.State == EngineState.Error);
    }
}
