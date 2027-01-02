namespace VoiceWake;

public sealed partial class VoiceEngine
{
    internal static void CheckLongSpeech(Action<string, bool> check)
    {
        // Always test the actual streaming split/join code, without loading a
        // model, speaking, opening a capture device or waiting for wall time.
        const int rate = 16000;
        var audio = Enumerable.Repeat(.08f, rate * 38).ToArray();
        Array.Clear(audio, rate * 10, rate / 2);
        Array.Clear(audio, rate * 21, rate / 3);
        Array.Clear(audio, rate * 33, rate / 2);
        var lengths = new List<int>();
        var sentences = new Queue<string>(["你好小易，先看第一张。", "检查第二张。", "检查第二张。", "不要发送。"]);
        string Decode(float[] data, int sr)
        {
            lengths.Add(data.Length);
            return sentences.Dequeue();
        }
        var result = new UtteranceSegments().Decode(audio, rate, Decode);
        check("split at real breath without dropping intentional repeats", !result.Missing && lengths.Count == 4 &&
            lengths.All(n => n <= rate * UtteranceSegments.WindowSeconds) && lengths.Sum() == audio.Length &&
            result.Consumed + lengths[^1] == audio.Length &&
            UtterancePolicy.Command(result.Text, true) == "先看第一张。检查第二张。检查第二张。不要发送。");
        check("partial prefix excludes the unstable final words", result.Stable.Prefix.EndsWith("检查第二张。"));
        var revised = result.Stable.Decode(audio[result.Consumed..], rate, (_, _) => "请先保存。");
        check("redecoding tail replaces only its own partial", revised.Text.EndsWith("检查第二张。请先保存。") &&
            !revised.Text.Contains("不要发送"));
        int count = 0;
        var forced = new UtteranceSegments().Decode(Enumerable.Repeat(.04f, rate * 22).ToArray(), rate,
            (_, _) => count++ == 0 ? "先看蓝色雨伞。" : "蓝色，雨伞放在门口。");
        check("forced boundary retains overlap and removes a matching suffix", forced.Stable.HasOverlap &&
            forced.Text == "先看蓝色雨伞放在门口。");
        check("never remove a single repeated character", new UtteranceSegments("要看", true).Join("看天气") == "要看看天气");
        check("failed chunk never publishes a standalone instruction", new UtteranceSegments().Decode(audio, rate,
            (_, _) => "").Missing && result.Stable.Decode(audio[result.Consumed..], rate, (_, _) => "").Missing);

        using var engine = OfflineEngine(new AppSettings());
        engine._asrReady = true;
        var turns = new List<string>();
        var drafts = new List<string>();
        var labels = new List<string>();
        engine.FinalText += turns.Add;
        engine.DraftReady += (draft, _) => drafts.Add(draft);
        engine.ListeningHint += labels.Add;
        engine._ring.Add(.1f);
        engine.StartInput(includesWake: true, followUp: false);
        var quiet = new float[rate / 10];
        for (int i = 0; i < 300; ++i) engine.Process(quiet, rate);
        check("preserve keyword but never feed an initial silent segment", engine._utt[0] == .1f &&
            engine._utt.Count <= rate * 7 / 2 && engine._speechStartedAt == default);
        engine.CancelListening();
        engine.SetDuplexMode(true);
        engine.BeginManualListening();
        long generation = engine.ListeningGeneration;
        var wave = Enumerable.Repeat(.09f, 320).ToArray();
        double floor = engine._noiseFloor;
        for (int i = 0; i < 1200; i++) engine.Process(wave, rate);
        check("ongoing speech cannot train the noise floor", engine._noiseFloor == floor);
        var now = DateTime.UtcNow;
        engine._speechStartedAt = now.AddSeconds(-24);
        engine._lastSpeechAt = engine._lastPartialTextAt = now.AddMilliseconds(-1100);
        engine._lastPartialText = "这里是我的第一个想法。";
        engine.TickInput(now);
        check("24s turn survives legacy cap and a normal breath", engine.State == EngineState.Woken &&
            labels.LastOrDefault() == "可以接着说" && turns.Count == 0);
        engine.Process(Enumerable.Repeat(.012f, 320).ToArray(), rate);
        check("soft continuation restores meter", engine._lastVoiceSample == engine._utt.Count && labels[^1] == "");
        engine._lastPartialTextAt = engine._lastSpeechAt;
        engine._speechStartedAt = engine._lastSpeechAt.AddSeconds(-113);
        engine.TickInput(engine._lastSpeechAt);
        check("countdown near configured limit", labels.LastOrDefault() == "还可说 7 秒");

        // Hold native recognition behind a gate, resume capture, then allow
        // the retired decode to finish. No later attempt may publish its text.
        engine._asrLock.Wait();
        int prior = engine._utt.Count;
        try
        {
            engine.FinishUtterance(false);
            check("final pass in progress", engine.State == EngineState.Recognizing);
            engine.Process(wave, rate);
            check("speech during final ASR remains in the original turn", engine.State == EngineState.Woken &&
                engine.ListeningGeneration == generation && engine._utt.Count == prior + wave.Length && turns.Count == 0);
        }
        finally { engine._asrLock.Release(); }
        engine._state = EngineState.Recognizing;
        engine._lastSpeechAt = now.AddMilliseconds(-2800);
        engine._speechStartedAt = now.AddSeconds(-24);
        engine.CompleteDecode(generation, new(default, 0, "让我想一下。"), false, now);
        check("a late ASR hesitation reopens the same turn", engine.State == EngineState.Woken && turns.Count == 0);
        engine._state = EngineState.Recognizing;
        engine.CompleteDecode(generation, new(default, 0, "先介绍一下原理。我说完了。"), false, now);
        check("complete long turn submitted once", turns.SequenceEqual(["先介绍一下原理。我说完了。"]) && drafts.Count == 0);

        foreach (var failure in new[] { "limit", "missing", "oversize" })
        {
            engine.BeginManualListening();
            engine._state = EngineState.Recognizing;
            string draft = failure == "oversize" ? new string('长', 4097) : "删除文件";
            long current = engine.ListeningGeneration;
            engine.CompleteDecode(current, new(default, 0, draft, failure == "missing"), failure == "limit", now);
            check("preserve local draft on " + failure, drafts[^1] == draft && turns.Count == 1 &&
                engine.ListeningGeneration != current && engine._utt.Count == 0);
            for (int n = 0; n < 120; ++n) engine.Process(wave, rate);
            check("no trailing fragment becomes a new command", engine._draftQuietRemaining == rate * 3 / 2 &&
                engine.State == EngineState.Showing && engine._ring.Count == 0);
            engine.Process(new float[rate * 3 / 2], rate);
            check("a fresh pause re-arms hands-free input", engine._draftQuietRemaining == 0);
        }
        engine.BeginManualListening();
        engine._segments = new("过期文字", true);
        engine.CancelListening();
        check("cancellation forgets committed audio and text", engine._utt.Count == 0 && engine._segments == default);
    }
}
