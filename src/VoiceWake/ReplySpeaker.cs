using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NAudio.Wave;

namespace VoiceWake;

/// <summary>
/// v19 — 语音助手回复的朗读：微软 Edge 神经语音 zh-CN-XiaoxiaoNeural（免费，无 Key）。
/// DSH 的 voice-wake-bridge 在 turn/end 后写 data\voice-bridge\reply.json；TrayContext 轮询到新回复后
/// 调 SpeakAsync：按句切分，第一句合成完就开始播，后面句子边播边合成（最多提前合成一句）。
/// 合成由 scripts\edge_tts_helper.py（python 包 edge-tts）完成；不引入新的 C# 依赖。
/// </summary>
internal sealed class ReplySpeaker
{
    private readonly string _voice;
    private readonly string _rate;
    private readonly string _helper;
    private readonly string _cacheDir;
    private readonly DuplexReference? _reference;
    private readonly VoiceEngine? _engine;
    private string _python;

    public ReplySpeaker(string voice, string rate, string helper, string cacheDir, string python, VoiceEngine? duplex = null)
    {
        _voice = string.IsNullOrWhiteSpace(voice) ? "zh-CN-XiaoxiaoNeural" : voice;
        _rate = string.IsNullOrWhiteSpace(rate) ? "+0%" : rate;
        _helper = helper;
        _cacheDir = cacheDir;
        _python = python;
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
        foreach (var c in cands)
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
            if (!p.WaitForExit(8000)) { try { p.Kill(); } catch { } return false; }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    /// <summary>Speak the reply (blocking until all sentences have played). Throws on synthesis failure.</summary>
    public async Task SpeakAsync(string text, CancellationToken ct = default)
    {
        var sentences = SplitSentences(text);
        if (sentences.Count == 0) return;
        // No Python probe at startup or when the bridge supplies a ready-to-play WAV.
        _python = await Task.Run(() => FindPython(_python, ct), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (_python.Length == 0) throw new InvalidOperationException("Edge 备用语音不可用");

        Task<string>? pending = SynthAsync(sentences[0], ct);
        for (int i = 0; i < sentences.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var mp3 = await pending!.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            pending = i + 1 < sentences.Count ? SynthAsync(sentences[i + 1], ct) : null;
            await PlayAsync(mp3, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Play a pre-synthesized PCM/WAV reply (used when the bridge had DeepSeek TTS ready first).</summary>
    public Task PlayAudioFileAsync(string path, CancellationToken ct = default)
        => PlayAsync(path, ct);

    private async Task<string> SynthAsync(string sentence, CancellationToken ct)
    {
        var key = ShortHash(_voice + "|" + _rate + "|" + sentence);
        var mp3 = Path.Combine(_cacheDir, key + ".mp3");
        if (File.Exists(mp3) && new FileInfo(mp3).Length > 800) return mp3;

        Directory.CreateDirectory(_cacheDir);
        var txt = Path.Combine(_cacheDir, key + ".txt");
        await File.WriteAllTextAsync(txt, sentence, new UTF8Encoding(false), ct).ConfigureAwait(false);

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
        var errTask = proc.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try { proc.Kill(true); } catch { }
            throw;
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(true); } catch { }
            throw new TimeoutException("edge-tts synthesis timed out");
        }
        var err = await errTask.ConfigureAwait(false);
        if (proc.ExitCode != 0 || !File.Exists(mp3) || new FileInfo(mp3).Length < 500)
            throw new InvalidOperationException($"edge-tts failed (exit {proc.ExitCode}): {err.Trim()}");
        try { File.Delete(txt); } catch { }
        return mp3;
    }

    private async Task PlayAsync(string mp3, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (var reader = new AudioFileReader(mp3))
        using (var output = new WaveOutEvent())
        {
            output.PlaybackStopped += (_, e) =>
            {
                if (e.Exception != null) tcs.TrySetException(e.Exception);
                else tcs.TrySetResult(true);
            };
            if (_reference != null)
            {
                output.DesiredLatency = 120;
                output.NumberOfBuffers = 3;
                output.Init(_reference.Tap(reader));
            }
            else output.Init(reader);
            var gate = new object();
            void Play()
            {
                lock (gate)
                {
                    ct.ThrowIfCancellationRequested();
                    output.Play();
                }
            }
            using (ct.Register(() =>
            {
                lock (gate) { try { output.Stop(); } catch { } }
                tcs.TrySetCanceled(ct);
            }))
            {
                if (_reference == null) Play();
                else if (!await _engine!.StartPlaybackAsync(_reference, Play, ct).ConfigureAwait(false))
                    throw new OperationCanceledException("Voice input superseded playback.", ct);
                try { await tcs.Task.ConfigureAwait(false); }
                finally { if (_reference != null) _engine!.EndPlayback(_reference); }
            }
        }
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

        // if a sentence is very long, break at commas so first audio still comes quickly
        var result = new List<string>();
        foreach (var p in merged)
        {
            if (p.Length <= 70) { result.Add(p); continue; }
            var cur = new StringBuilder();
            foreach (var piece in Regex.Split(p, "(?<=[，,、])"))
            {
                if (cur.Length + piece.Length > 70 && cur.Length > 0) { result.Add(cur.ToString()); cur.Clear(); }
                cur.Append(piece);
            }
            if (cur.Length > 0) result.Add(cur.ToString());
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
