using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NAudio.Wave;

namespace VoiceWake;

/// <summary>
/// Prefer verified bridge audio, then the configured neural voice. Only render
/// missing sentences. Device-only speech never uses a network helper or cache.
/// </summary>
internal sealed class ReplySpeaker
{
    private readonly string _voice;
    private readonly string _rate;
    private readonly string _helper;
    private readonly string _cacheDir;
    private readonly DuplexReference? _reference;
    private readonly VoiceEngine? _engine;
    private readonly bool _preferLocalVoice, _allowOnlineFallback;
    private sealed record PythonRuntime(string Requested, string Verified);
    private static volatile PythonRuntime? _lastRuntime;
    private string _python;
    private bool _probed;
    internal Action<string?>? AudioStarted { get; set; }
    internal Action<string, double>? AudioProgress { get; set; }
    internal Func<string, byte[]> LocalVoice { get; init; } = MemorySpeech.Render;
    internal Func<string, CancellationToken, Task<ReplyAudio?>>? NaturalVoice { get; set; }
    internal Func<string, CancellationToken, Task<ReplyAudio>>? EdgeVoice { get; init; }
    internal TimeSpan NaturalTimeout { get; init; } = TimeSpan.FromMilliseconds(1550);
    internal TimeSpan EdgeTimeout { get; init; } = TimeSpan.FromMilliseconds(2500);
    internal Func<bool, IWavePlayer>? OutputFactory { get; init; }

    public ReplySpeaker(string voice, string rate, string helper, string cacheDir, string python, VoiceEngine? duplex = null,
        bool preferLocalVoice = false, bool allowOnlineFallback = true)
    {
        _voice = string.IsNullOrWhiteSpace(voice) ? "zh-CN-XiaoxiaoNeural" : voice;
        _rate = string.IsNullOrWhiteSpace(rate) ? "+0%" : rate;
        _helper = helper;
        _cacheDir = cacheDir;
        _python = python;
        _preferLocalVoice = preferLocalVoice;
        _allowOnlineFallback = allowOnlineFallback;
        // Bind this player to its own reply. A cancelled player's final buffer must
        // never become the playback reference for a subsequent reply.
        _engine = duplex;
        _reference = duplex?.PlaybackReference;
    }

    public string Voice => _voice;
    public string Python => _python;

    /// <summary>Find a python that can `import edge_tts`. Tries the configured path, PATH, then common installs.</summary>
    public static string FindPython(string configured, CancellationToken ct = default)
    {
        var cands = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured)) cands.Add(configured);
        cands.Add("python");
        cands.Add("py");
        cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Python", "Python313", "python.exe"));
        cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".dsh", "dsh-runtimes", "dsh-primary-runtime", "dependencies", "python", "python.exe"));
        foreach (var c in cands.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (c != "python" && c != "py" && !File.Exists(c)) continue;
            if (CanRun(c, ct)) return c;
        }
        return "";
    }

    private static bool CanRun(string exe, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("import edge_tts");
            using var p = Process.Start(psi);
            if (p == null) return false;
            using var stop = ct.Register(() => { try { p.Kill(true); } catch { } });
            if (!p.WaitForExit(1200)) { try { p.Kill(true); } catch { } return false; }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    public Task SpeakAsync(string text, CancellationToken ct = default) => SpeakTextAsync(text, false, ct);

    // Keep personal notes out of the network path and disk cache, even when the
    // desktop voice is missing, unresponsive or returns only silent samples.
    internal Task SpeakMemoryAsync(string text, CancellationToken ct) => SpeakTextAsync(text, true, ct);

    private Task SpeakTextAsync(string text, bool localOnly, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var sentences = SplitSentences(text);
        if (sentences.Count == 0) throw new SpeechOutputException("没有可播报的文字");
        var stream = new SpeechStream();
        stream.Publish(sentences.Select(s => new BridgeClient.SpeechPart { text = s }).ToArray(), true);
        return SpeakStreamAsync(stream, ct, localOnly);
    }

    internal Task SpeakStreamAsync(SpeechStream stream, CancellationToken ct, bool localOnly = false)
    {
        var render = new SentenceRenderer(this, localOnly);
        return Task.Run(() => stream.PlayAsync<ReplyAudio>(
            (part, token) => render.PrepareAsync(part.text!, part.audioPath, token),
            (part, audio, token) => PlayAsync(audio, part.text!, token), ct), ct);
    }

    // A full WAV contains the whole spoken reply. If the bridge returned an
    // empty, truncated or silent recording, split the backup voice by sentence.
    public Task PlayAudioFileAsync(string path, string text, CancellationToken ct = default) =>
        Task.Run(async () =>
        {
            ct.ThrowIfCancellationRequested();
            var audio = ReplyAudio.TryReadWave(path);
            if (audio == null) await SpeakAsync(text, ct).ConfigureAwait(false);
            else await PlayAsync(audio, text, ct).ConfigureAwait(false);
        }, ct);

    // The stream prepares one sentence at a time. Keep failures scoped to a
    // single reply, so a slow provider cannot stall every subsequent sentence
    // or repeatedly switch the voice partway through. Retry on the next reply.
    private sealed class SentenceRenderer(ReplySpeaker speaker, bool localOnly)
    {
        private bool _skipBridge = localOnly || !speaker._allowOnlineFallback || speaker._preferLocalVoice;
        private bool _skipEdge = localOnly || !speaker._allowOnlineFallback;
        private bool _skipLocal;

        internal async Task<ReplyAudio> PrepareAsync(string text, string? path, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!localOnly && path is { Length: > 0 } && ReplyAudio.TryReadWave(path) is { } wav) return wav;
            if (speaker._preferLocalVoice || _skipEdge)
            {
                if (await LocalAsync(text, ct).ConfigureAwait(false) is { } local) return local;
            }
            if (!_skipBridge && speaker.NaturalVoice is { } synthesize)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(speaker.NaturalTimeout);
                try
                {
                    var audio = await synthesize(text, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
                    deadline.Token.ThrowIfCancellationRequested();
                    if (audio != null) return audio;
                }
                catch (Exception ex)
                {
                    ct.ThrowIfCancellationRequested();
                    Log.Warn("tts: bridge voice unavailable (" + ex.GetType().Name + ")");
                }
                _skipBridge = true;
            }
            if (!_skipEdge)
            {
                ct.ThrowIfCancellationRequested();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(speaker.EdgeTimeout);
                try
                {
                    var synth = speaker.EdgeVoice ?? speaker.SynthAsync;
                    var audio = await synth(text, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
                    deadline.Token.ThrowIfCancellationRequested();
                    return audio;
                }
                catch (Exception ex)
                {
                    ct.ThrowIfCancellationRequested();
                    _skipEdge = true;
                    Log.Warn("tts: Edge voice unavailable (" + ex.GetType().Name + ")");
                }
            }
            if (!_skipLocal && await LocalAsync(text, ct).ConfigureAwait(false) is { } backup) return backup;
            throw new SpeechOutputException(localOnly || !speaker._allowOnlineFallback
                ? "本机中文语音不可用" : "语音合成失败，请检查语音设置");
        }

        private async Task<ReplyAudio?> LocalAsync(string text, CancellationToken ct)
        {
            if (_skipLocal) return null;
            try
            {
                var pcm = await Task.Run(() => speaker.LocalVoice(text), ct)
                    .WaitAsync(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return ReplyAudio.Validate(pcm, new WaveFormat(22050, 16, 1));
            }
            catch (Exception ex)
            {
                ct.ThrowIfCancellationRequested();
                _skipLocal = true;
                Log.Warn("tts: Windows voice unavailable (" + ex.GetType().Name + ")");
                return null;
            }
        }
    }

    private async Task PlayAsync(ReplyAudio audio, string sentence, CancellationToken token)
    {
        if (_reference != null) _engine!.UpdateSpokenText(_reference, sentence);
        try
        {
            await ReplyPlayback.PlayAsync(audio, _engine, _reference, OutputFactory,
                () => AudioStarted?.Invoke(sentence), progress => AudioProgress?.Invoke(sentence, progress), token)
                .ConfigureAwait(false);
        }
        finally { Array.Clear(audio.Pcm); }
    }

    private async Task<ReplyAudio> SynthAsync(string sentence, CancellationToken ct)
    {
        var key = ShortHash(_voice + "|" + _rate + "|" + sentence);
        var mp3 = Path.Combine(_cacheDir, key + ".mp3");
        if (File.Exists(mp3))
        {
            try { return ReplyAudio.ReadMp3(mp3); }
            catch (Exception ex)
            {
                Log.Warn("tts: rebuilding unreadable cache (" + ex.GetType().Name + ")");
            }
        }

        if (!File.Exists(_helper)) throw new FileNotFoundException();
        if (!_probed)
        {
            // The tray creates one speaker per answer. Do not spawn an extra
            // "import edge_tts" process for every short response.
            var requested = _python;
            _python = _lastRuntime is { } saved && requested == saved.Requested
                ? saved.Verified
                : await Task.Run(() => FindPython(requested, ct), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (_python.Length == 0) throw new InvalidOperationException("Edge 备用语音不可用");
            _lastRuntime = new(requested, _python);
            _probed = true;
        }
        Directory.CreateDirectory(_cacheDir);
        // A partial file left behind by an interrupted request must never be a cache hit.
        string temp = Path.Combine(_cacheDir, Guid.NewGuid().ToString("N"));
        string txt = temp + ".txt", output = temp + ".mp3";
        try
        {
            await File.WriteAllTextAsync(txt, sentence, new UTF8Encoding(false), ct).ConfigureAwait(false);
            try { await RunHelperAsync(txt, output, ct).ConfigureAwait(false); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                _lastRuntime = null;
                throw;
            }
            ct.ThrowIfCancellationRequested();
            var audio = ReplyAudio.ReadMp3(output);
            try { File.Move(output, mp3, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Log.Warn("tts: unable to cache fallback"); }
            return audio;
        }
        finally
        {
            foreach (var path in new[] { txt, output })
                try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task RunHelperAsync(string txt, string mp3, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _python,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add(_helper);
        psi.ArgumentList.Add("--voice"); psi.ArgumentList.Add(_voice);
        // argparse otherwise treats a slower rate such as -10% as another flag.
        psi.ArgumentList.Add("--rate=" + _rate);
        psi.ArgumentList.Add("--text-file"); psi.ArgumentList.Add(txt);
        psi.ArgumentList.Add("--out"); psi.ArgumentList.Add(mp3);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("could not start python for edge-tts");
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Allow Windows to close the helper's temporary files before cleanup.
            try { proc.Kill(true); proc.WaitForExit(500); } catch { }
            throw;
        }
        if (proc.ExitCode != 0 || !File.Exists(mp3) || new FileInfo(mp3).Length < 500)
            throw new InvalidOperationException($"edge-tts failed (exit {proc.ExitCode})");
    }

    /// <summary>Split a reply into TTS-friendly sentences (keeps punctuation; merges tiny fragments).</summary>
    internal static List<string> SplitSentences(string text)
    {
        text = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        var parts = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            sb.Append(ch);
            if (ch is '。' or '！' or '？' or '!' or '?' or '；' or ';' or '…')
            {
                var s = sb.ToString().Trim();
                if (s.Length > 0) parts.Add(s);
                sb.Clear();
            }
        }
        var tail = sb.ToString().Trim();
        if (tail.Length > 0) parts.Add(tail);

        // merge tiny pieces into the previous sentence so we never synthesize a bare "嗯。" alone
        var merged = new List<string>();
        foreach (var p in parts)
        {
            if (merged.Count > 0 && p.Length < 5) merged[^1] += p;
            else merged.Add(p);
        }

        // Dictated text often has no punctuation. Bound the first chunk even
        // then, without cutting through an emoji or a combining character.
        var result = new List<string>();
        foreach (var p in merged)
        {
            const int target = 70;
            if (p.Length <= target) { result.Add(p); continue; }
            var offsets = StringInfo.ParseCombiningCharacters(p);
            int start = 0;
            while (offsets.Length - start > target + 4)
            {
                int end = start + target;
                for (int i = end - 1; i > start + 20; i--)
                {
                    if (p[offsets[i]] is '，' or ',' or '、' or ' ' or '：')
                    { end = i + 1; break; }
                }
                result.Add(p[offsets[start]..offsets[end]]);
                start = end;
            }
            result.Add(p[offsets[start]..]);
        }
        return result;
    }

    private static string ShortHash(string s)
    {
        using var sha = SHA256.Create();
        var h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexString(h).Substring(0, 24).ToLowerInvariant();
    }
}
