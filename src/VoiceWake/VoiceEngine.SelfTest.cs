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
    }
}
