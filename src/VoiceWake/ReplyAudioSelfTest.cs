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
