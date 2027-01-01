using System.Text.Json;

namespace VoiceWake;

/// <summary>Offline tests, isolated from the real inbox, microphone, host and audio devices.</summary>
internal static class DialogueClientSelfTest
{
    internal static int Run()
    {
        var root = Directory.CreateTempSubdirectory("VoiceWake-Dialogue-");
        int passed = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            passed++;
        }

        try
        {
            var client = new DialogueClient(root.FullName);
            var bridge = root.CreateSubdirectory("voice-bridge").FullName;
            var folder = Path.Combine(bridge, "dialogue");
            string heartbeat = Path.Combine(bridge, "heartbeat.json");
            string PathFor(string subdir, string file) => Path.Combine(folder, subdir, file);
            void Post(string path, object data) => File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(data));
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            void Online(string instance, long at) => Post(heartbeat, new { instanceId = instance, at, version = 2, duplex = 1 });
            string Ask(bool tts = true) => client.Submit("讲个笑话", tts, 123, 456, "chat-1");
            bool Rejected()
            {
                try { Ask(); return false; }
                catch (InvalidOperationException) { return true; }
            }

            Check(!client.IsAvailable(now) && Rejected(), "offline");
            Post(heartbeat, new { version = 2, instanceId = "one", at = now });
            Check(!client.IsAvailable(now) && Rejected(), "legacy bridge is not a chat provider");
            Online("", now);
            Check(!client.IsAvailable(now), "empty instance");
            Online("one", now);
            Check(client.IsAvailable(now) && !client.IsAvailable(now + 18000) &&
                !client.IsAvailable(now - 6000), "heartbeat freshness");
            Check(!Directory.Exists(folder) && !Directory.Exists(Path.Combine(root.FullName, "inbox")), "fail closed");

            string a = Ask();
            Check(Rejected() && client.Active == a, "one current foreground request");
            using (var command = JsonDocument.Parse(File.ReadAllBytes(PathFor("inbox", a))))
            {
                var rec = command.RootElement;
                Check(rec.GetProperty("text").GetString() == "讲个笑话" && rec.GetProperty("ttsEnabled").GetBoolean() &&
                    rec.GetProperty("conversationId").GetString() == "chat-1" && rec.GetProperty("instanceId").GetString() == "one" &&
                    rec.GetProperty("speechEndAt").GetInt64() == 123 && rec.GetProperty("utteranceDoneAt").GetInt64() == 456,
                    "conversation envelope");
            }
            Directory.CreateDirectory(Path.Combine(folder, "out"));
            string output = PathFor("out", a);
            File.WriteAllText(output, "{");
            Check(client.Poll(now) == null && client.Active == a, "ignore unreadable snapshot");
            Post(output, new { file = a, instanceId = "other", state = "error" });
            Check(client.Poll(now) == null && File.Exists(output), "reject foreign instance");
            Post(output, new { file = "other", instanceId = "one", state = "done", id = "wrong", text = "迟到" });
            Check(client.Poll(now) == null && File.Exists(output), "reject foreign request");
            Post(output, new { file = a, instanceId = "one", state = "working", id = "ignore", stage = "正在回答", action = "好" });
            Check(client.Poll(now) is { state: "working", id: null, action: "好" } && client.Poll(now) == null,
                "deduplicate intermediate text");
            Post(output, new { file = a, instanceId = "one", state = "working", action = "好的" });
            Check(client.Poll(now + 7000)?.action == "好的", "progress past initial deadline");
            Check(client.Cancel() && client.Cancel() && File.Exists(PathFor("cancel", a)) && !File.Exists(output),
                "foreground cancellation and cleanup");
            string b = Ask();
            Post(output, new { file = a, instanceId = "one", state = "done", id = "late", text = "晚到" });
            Check(a != b && client.Poll(now) == null && client.Active == b, "late response cannot steal next turn");
            string id = "dialogue-" + Guid.NewGuid().ToString("D");
            string wav = PathFor("tts", id + ".wav");
            void Reply(string file, string audioPath) => Post(PathFor("out", file),
                new { file, instanceId = "one", state = "done", id, text = "好", speechText = "好呀", audioPath, followUp = true });
            Reply(b, wav);
            var reply = client.Poll(now);
            Check(reply is { state: "done", text: "好", speechText: "好呀", followUp: true } && reply.audioPath == wav,
                "matched terminal reply");
            Check(client.Active == null && client.Poll(now) == null && !File.Exists(PathFor("out", b)) && File.Exists(output),
                "consume once, leave unrelated replies alone");
            Reply(Ask(false), wav);
            Check(client.Poll(now) is { state: "done", audioPath: null }, "respect silent playback preference");
            Reply(Ask(), Path.Combine(bridge, "tts", id + ".wav"));
            Check(client.Poll(now) is { state: "done", audioPath: null }, "do not play background session audio");
            string suggestion = Ask();
            Post(PathFor("out", suggestion), new { file = suggestion, instanceId = "one", state = "done",
                id, text = "这需要交给后台执行。", taskSuggested = true });
            Check(client.Poll(now) is { taskSuggested: true } && !Directory.Exists(Path.Combine(root.FullName, "inbox")),
                "a suggestion never grants consent to execute");

            string c = Ask();
            Post(PathFor("out", c), new { file = c, instanceId = "one", state = "error", error = "暂不可用" });
            Check(client.Poll(now) is { state: "error", error: "暂不可用" } && client.Active == null, "bridge error");
            string d = Ask();
            Check(client.Poll(now + 10000)?.state == "error" && File.Exists(PathFor("cancel", d)), "initial timeout");
            string e = Ask();
            Post(PathFor("out", e), new { file = e, instanceId = "one", state = "working" });
            client.Poll(now);
            Online("one", now + 50000);
            Check(client.Poll(now + 50000)?.state == "error" && client.Active == null, "stuck stream with fresh heartbeat");
            Online("one", now);
            Ask();
            Check(client.Poll(now + 20000)?.state == "error" && client.Active == null, "offline releases turn");
            Reply(Ask(), wav);
            Online("two", now);
            Check(client.Poll(now)?.state == "error" && client.Active == null, "new instance wins over stale reply");
            string f = Ask();
            Directory.CreateDirectory(PathFor("cancel", f));
            Check(!client.Cancel() && client.Active == null, "cancel write failure still retires the turn");
            Check(!Directory.Exists(Path.Combine(root.FullName, "inbox")) && !Directory.Exists(Path.Combine(bridge, "cancel")) &&
                !File.Exists(Path.Combine(root.FullName, "history.jsonl")) && !File.Exists(Path.Combine(root.FullName, "last-command.txt")),
                "no background mailbox or command history writes");

            Online("one", now);
            var background = new BridgeClient(root.FullName);
            string work = background.Submit("整理文件", false, 0, 0);
            Post(Path.Combine(bridge, "progress.json"), new { file = work, state = "working", step = 2 });
            string interrupted = Ask();
            Check(client.Cancel() && background.Active == work && background.Poll(now)?.step == 2 &&
                !File.Exists(Path.Combine(bridge, "cancel", work)), "foreground interruption leaves background active");
            string chat = Ask();
            Reply(interrupted, wav);
            Post(Path.Combine(bridge, "reply.json"), new { file = work, id = "final", text = "整理完毕" });
            Check(client.Poll(now) == null && background.Poll(now)?.text == "整理完毕" && client.Active == chat,
                "background completion and retired answer cannot steal current chat");
            Reply(chat, wav);
            Check(client.Poll(now)?.text == "好" && background.Poll(now, true) == null &&
                File.ReadAllText(Path.Combine(root.FullName, "last-command.txt")) == "整理文件",
                "foreground completion never enters the task mailbox or history");
            Console.WriteLine($"Dialogue: {passed} checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine($"Dialogue failed after {passed}: {ex}"); return 1; }
        finally { root.Delete(recursive: true); }
    }
}
