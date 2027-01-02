using NAudio.Wave;

namespace VoiceWake;

// These fixtures never open a real device, query volume, start Python, use
// installed voices, or transmit text. All source audio is synthetic.
internal static class ReplyAudioSelfTest
{
    private sealed class Player(bool hold = false, bool cut = false) : IWavePlayer, IWavePosition
    {
        private IWaveProvider _reader = null!;
        internal int Bytes;
        public WaveFormat OutputWaveFormat => _reader.WaveFormat;
        public float Volume { get; set; }
        public PlaybackState PlaybackState { get; private set; }
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public void Init(IWaveProvider source) => _reader = source;
        public long GetPosition() => Bytes / 2;
        public void Play()
        {
            PlaybackState = PlaybackState.Playing;
            var buffer = new byte[1024];
            int read;
            while ((read = _reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                Bytes += read;
                if (cut) break;
            }
            if (!hold) Stop();
        }
        public void Stop()
        {
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs());
        }
        public void Pause() { }
        public void Dispose() { }
    }

    internal static void Run(Action<bool, string> check)
    {
        var dir = Directory.CreateTempSubdirectory("SpeakDive-Speech-");
        try
        {
            Task.Run(() => Exercise(dir.FullName, check)).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        finally { dir.Delete(true); }
    }

    private static async Task Exercise(string root, Action<bool, string> check)
    {
        static byte[] Tone()
        {
            var pcm = new byte[8820];
            for (int i = 0; i < pcm.Length; i += 2) pcm[i + 1] = (byte)(i % 24);
            return pcm;
        }
        string Write(string name, byte[] pcm)
        {
            var file = Path.Combine(root, name + ".wav");
            using var writer = new WaveFileWriter(file, new WaveFormat(22050, 16, 1));
            writer.Write(pcm);
            return file;
        }
        var valid = Write("voice", Tone());
        var continuous = new string('甲', 69) + "👨‍👩‍👧‍👦" + new string('乙', 152);
        var phrases = ReplySpeaker.SplitSentences(continuous);
        check(phrases.Count >= 3 && string.Concat(phrases) == continuous && phrases[0].EndsWith("👨‍👩‍👧‍👦", StringComparison.Ordinal),
            "speech: unpunctuated reply split intact at text element boundaries");
        var silent = Write("silence", new byte[8820]);
        var broken = Write("truncated", Tone());
        using (var file = File.OpenWrite(broken)) file.SetLength(file.Length - 512);
        check(ReplyAudio.TryReadWave(valid) is { Pcm.Length: 8820 } && ReplyAudio.TryReadWave(broken) == null &&
            ReplyAudio.TryReadWave(silent) == null, "speech: reject truncated and silent bridge audio");

        List<string> rendered = [], started = [];
        List<double> progress = [];
        int attempts = 0;
        var speaker = new ReplySpeaker("", "", "", root, "")
        {
            LocalVoice = text => { rendered.Add(text); return Tone(); },
            OutputFactory = alternate =>
            {
                attempts++;
                return alternate ? new Player() : throw new IOException("offline");
            },
            AudioStarted = text => started.Add(text!),
            AudioProgress = (_, value) => progress.Add(value)
        };
        await speaker.PlayAudioFileAsync(valid, "完整回复");
        check(rendered.Count == 0 && attempts == 2 && started.SequenceEqual(["完整回复"]) &&
            progress.SequenceEqual([0.0, 1.0]), "speech: retry unavailable device before the first frame and report playback once");
        await speaker.PlayAudioFileAsync(silent, "静音回退。");
        check(rendered.SequenceEqual(["静音回退。"]) && started[^1] == "静音回退。", "speech: silent WAV replaced by offline rendering");

        var stream = new SpeechStream();
        stream.Publish([new() { text = "甲", audioPath = valid }, new() { text = "乙", audioPath = broken },
            new() { text = "丙", audioPath = Path.Combine(root, "missing.wav") }], true);
        await speaker.SpeakStreamAsync(stream, default);
        check(stream.Delivered == 3 && started.TakeLast(3).SequenceEqual(["甲", "乙", "丙"]) &&
            rendered.SequenceEqual(["静音回退。", "乙", "丙"]), "speech: recover only missing sentences in order");

        ReplyAudio Audio() => ReplyAudio.Validate(Tone(), new WaveFormat(22050, 16, 1));
        var providers = new List<string>();
        ReplySpeaker Fixture(bool local = false, bool online = true, bool failLocal = false) =>
            new("", "", "", root, "", preferLocalVoice: local, allowOnlineFallback: online)
            {
                NaturalVoice = (text, _) =>
                {
                    providers.Add("bridge:" + text);
                    return Task.FromResult<ReplyAudio?>(Audio());
                },
                EdgeVoice = (text, _) =>
                {
                    providers.Add("edge:" + text);
                    return Task.FromResult(Audio());
                },
                LocalVoice = text =>
                {
                    providers.Add("windows:" + text);
                    return failLocal ? throw new IOException("unavailable") : Tone();
                },
                OutputFactory = _ => new Player()
            };
        var natural = Fixture();
        await natural.PlayAudioFileAsync(valid, "桥接正常");
        await natural.PlayAudioFileAsync(silent, "天气晴朗。");
        await natural.SpeakAsync("请问哪个城市？");
        check(providers.SequenceEqual(["bridge:天气晴朗。", "bridge:请问哪个城市？"]),
            "speech: valid recording reused, damaged and unrendered replies use the same natural voice");
        providers.Clear();
        await Fixture(local: true).SpeakAsync("优先本地。");
        await Fixture(local: true, failLocal: true).SpeakAsync("本地故障。");
        check(providers.SequenceEqual(["windows:优先本地。", "windows:本地故障。", "edge:本地故障。"]),
            "speech: device preference skips bridge synthesis, still permits the ordinary Edge fallback");
        providers.Clear();
        await natural.SpeakMemoryAsync("私密笔记。", default);
        await Fixture(online: false).SpeakAsync("参考记忆。");
        try { await Fixture(online: false, failLocal: true).SpeakAsync("仅限本机。"); check(false, "speech: failed local output hidden"); }
        catch (SpeechOutputException ex) { check(ex.UserMessage.Contains("本机"), "speech: device failure disclosed"); }
        check(providers.SequenceEqual(["windows:私密笔记。", "windows:参考记忆。", "windows:仅限本机。"]),
            "speech: no provider or online cache touched for private speech or protected fallback");

        providers.Clear();
        natural.NaturalVoice = (text, _) =>
        {
            providers.Add("bridge:" + text);
            return Task.FromResult<ReplyAudio?>(null);
        };
        await natural.SpeakAsync("第一句话。第二句话。");
        await natural.SpeakAsync("下一回合。");
        check(providers.SequenceEqual(["bridge:第一句话。", "edge:第一句话。", "edge:第二句话。", "bridge:下一回合。", "edge:下一回合。"]),
            "speech: use neural backup for the rest of this reply, retry primary on next reply");
        providers.Clear();
        var stalled = new TaskCompletionSource<ReplyAudio>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new ReplySpeaker("", "", "", root, "")
        {
            NaturalTimeout = TimeSpan.FromMilliseconds(35),
            EdgeTimeout = TimeSpan.FromMilliseconds(35),
            NaturalVoice = async (_, _) => { providers.Add("bridge"); return await stalled.Task; },
            EdgeVoice = (_, _) => { providers.Add("edge"); return stalled.Task; },
            LocalVoice = _ => { providers.Add("windows"); return Tone(); },
            OutputFactory = _ => new Player()
        };
        await slow.SpeakAsync("第一句话。第二句话。第三句话。").WaitAsync(TimeSpan.FromSeconds(2));
        stalled.SetResult(Audio());
        check(providers.SequenceEqual(["bridge", "edge", "windows", "windows", "windows"]),
            "speech: timeouts are bounded even for non-cooperative services and occur only once per reply");
        providers.Clear();
        using var interrupt = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        natural.NaturalVoice = async (_, token) =>
        {
            providers.Add("bridge");
            ready.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return null;
        };
        var interrupted = natural.SpeakAsync("插话打断。", interrupt.Token);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(1));
        interrupt.Cancel();
        try { await interrupted; check(false, "speech: interruption lost during bridge synthesis"); }
        catch (OperationCanceledException)
        {
            check(providers.SequenceEqual(["bridge"]), "speech: no substitute playback after cancellation");
        }

        var held = new Player(hold: true);
        using var cancel = new CancellationTokenSource();
        double last = 0;
        int calls = 0;
        var pending = new ReplySpeaker("", "", "", root, "")
        {
            LocalVoice = _ => Tone(),
            OutputFactory = _ => { calls++; return held; },
            AudioProgress = (_, step) => { if (step > 0) { last = step; cancel.Cancel(); } }
        };
        try { await pending.SpeakMemoryAsync("仅在本机。", cancel.Token); check(false, "speech cancellation lost"); }
        catch (OperationCanceledException)
        {
            check(Math.Abs(last - .5) < .01 && held.PlaybackState == PlaybackState.Stopped && calls == 1,
                "speech: hardware position, stop, no retry after interruption");
        }
        calls = 0;
        var failed = new ReplySpeaker("", "", "", root, "")
        {
            LocalVoice = _ => throw new InvalidOperationException("offline"),
            OutputFactory = _ => { calls++; return new Player(cut: true); }
        };
        try { await failed.PlayAudioFileAsync(valid, "部分播放"); check(false, "partial output accepted"); }
        catch (SpeechOutputException ex)
        {
            check(calls == 1 && ex.UserMessage.Contains("中断"), "speech: no replay after partial failure");
        }
        try { await failed.SpeakMemoryAsync("本地测试。", default); check(false, "private output failure hidden"); }
        catch (SpeechOutputException ex)
        {
            check(calls == 1 && ex.UserMessage.Contains("本机") && !Directory.EnumerateFiles(root, "*.txt").Any(),
                "speech: missing private voice cannot leak to fallback");
        }
        try { await failed.SpeakAsync("普通测试。"); check(false, "public output failure hidden"); }
        catch (SpeechOutputException ex)
        {
            check(calls == 1 && ex.UserMessage.Contains("语音合成失败"), "speech: no helper raises actionable error");
        }
    }
}
