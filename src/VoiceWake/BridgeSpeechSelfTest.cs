using System.Text.Json;
using NAudio.Wave;

namespace VoiceWake;

// File protocol only. Synthetic WAVs in a fresh directory, no physical device,
// running DSH session, provider, or user data.
internal static class BridgeSpeechSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        var data = Directory.CreateTempSubdirectory("SpeakDive-BridgeSpeech-");
        try { Task.Run(() => Exercise(data.FullName, check)).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult(); }
        finally { data.Delete(recursive: true); }
    }

    private static async Task Exercise(string data, Action<bool, string> check)
    {
        var bridge = Directory.CreateDirectory(Path.Combine(data, "voice-bridge")).FullName;
        string FileFor(string sub, string name) => Path.Combine(bridge, "speech", sub, name);
        string inbox = Path.Combine(bridge, "speech", "inbox");
        static void Post(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        void Beat(int speech = 1, string instanceId = "test") =>
            Post(Path.Combine(bridge, "heartbeat.json"), new
            {
                instanceId, version = 2, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), duplex = 1, speech
            });

        Task<ReplyAudio?> Speak(string text, CancellationToken ct = default, int ms = 1450) =>
            BridgeSpeech.RequestAsync(data, text, ct, ms);
        string Command(string expected)
        {
            var path = Directory.GetFiles(inbox, "cmd-*.json").Single();
            var record = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(path));
            check(record.GetProperty("text").GetString() == expected && record.GetProperty("ttsEnabled").GetBoolean() &&
                record.GetProperty("instanceId").GetString() == "test" &&
                Guid.TryParseExact(record.GetProperty("conversationId").GetString(), "N", out _) &&
                !record.TryGetProperty("useMemory", out _) && !record.TryGetProperty("streamSpeech", out _),
                "speech mailbox: synthesis-only envelope");
            File.Delete(path);
            return Path.GetFileName(path);
        }
        string Complete(string file, string text, byte level = 7, bool foreign = false)
        {
            var id = "dialogue-" + Guid.NewGuid().ToString("D");
            string audioPath = foreign ? Path.Combine(data, id + ".wav") : FileFor("tts", id + ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(audioPath)!);
            using (var writer = new WaveFileWriter(audioPath, new WaveFormat(22050, 16, 1)))
            {
                var pcm = new byte[8820];
                for (int i = 1; i < pcm.Length; i += 4) pcm[i] = level;
                writer.Write(pcm);
            }
            Post(FileFor("out", file), new { file, text, id, state = "done", instanceId = "test", audioPath });
            return audioPath;
        }

        check(await Speak("离线。") == null, "speech mailbox: missing bridge");
        Beat(0);
        check(await Speak("旧版本。") == null && !Directory.Exists(inbox), "speech mailbox: capability required");
        Beat();
        check(await Speak(new string('甲', 601)) == null && !Directory.Exists(inbox),
            "speech mailbox: reject oversized requests before publishing");
        try { await Speak("已停止。", new CancellationToken(true)); check(false, "speech mailbox: pre-cancelled request"); }
        catch (OperationCanceledException) { check(!Directory.Exists(inbox), "speech mailbox: no publish after cancellation"); }
        var first = Speak("今天晴。");
        var a = Command("今天晴。");
        var second = Speak("明天下雨。");
        var b = Command("明天下雨。");
        Post(FileFor("out", a), new { file = a, state = "working", instanceId = "test" });
        string secondWav = Complete(b, "明天下雨。", 9);
        check((await second)?.Pcm[1] == 9 && a != b && !first.IsCompleted && !File.Exists(secondWav),
            "speech mailbox: second request can finish first");
        string firstWav = Complete(a, "今天晴。");
        check((await first)?.Pcm[1] == 7 && !File.Exists(firstWav) && !File.Exists(FileFor("out", a)),
            "speech mailbox: matching PCM survives private file cleanup");

        var broken = Speak("无声。");
        var silent = Complete(Command("无声。"), "无声。", 0);
        check(await broken == null && !File.Exists(silent), "speech mailbox: discard silent wave");
        var mismatch = Speak("第一句。");
        var other = Complete(Command("第一句。"), "另一句。");
        check(await mismatch == null && File.Exists(other), "speech mailbox: no borrow or deletion on mismatched text");
        var outside = Speak("外部文件。");
        var unrelated = Complete(Command("外部文件。"), "外部文件。", foreign: true);
        check(await outside == null && File.Exists(unrelated), "speech mailbox: no access outside speech/tts");
        var failed = Speak("不可用。");
        string error = Command("不可用。");
        Post(FileFor("out", error), new { file = error, state = "error", instanceId = "test", error = "暂不可用" });
        check(await failed == null, "speech mailbox: provider error falls back");

        var stalled = Speak("超时。", ms: 120);
        var pending = Path.GetFileName(Directory.GetFiles(inbox, "cmd-*.json").Single());
        check(await stalled == null && File.Exists(FileFor("cancel", pending)) && !File.Exists(Path.Combine(inbox, pending)),
            "speech mailbox: deadline retires unread request");
        using var stop = new CancellationTokenSource();
        var run = Speak("打断。", stop.Token);
        var interrupted = Command("打断。");
        stop.Cancel();
        try { await run; check(false, "speech mailbox: cancellation must reach caller"); }
        catch (OperationCanceledException)
        {
            check(File.Exists(FileFor("cancel", interrupted)), "speech mailbox: cancel only current request");
        }
        var restarted = Speak("重载。");
        var old = Command("重载。");
        Beat(instanceId: "replacement");
        check(await restarted == null && File.Exists(FileFor("cancel", old)), "speech mailbox: reject replaced bridge");
        check(!Directory.Exists(Path.Combine(bridge, "dialogue")) && !Directory.Exists(Path.Combine(data, "inbox")) &&
            !File.Exists(Path.Combine(data, "history.jsonl")), "speech mailbox: never sent a chat, action or history entry");
    }
}
