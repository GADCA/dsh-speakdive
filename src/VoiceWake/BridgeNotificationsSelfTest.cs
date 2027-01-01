using System.Collections.Concurrent;
using System.Text.Json;

namespace VoiceWake;

internal static class BridgeNotificationsSelfTest
{
    internal static void Run(string root, Action<bool, string> check)
    {
        // Hold UI callbacks until explicitly released to simulate a busy message pump.
        var jobs = new ConcurrentQueue<Action>();
        int polls = 0;
        var client = new BridgeClient(Path.Combine(root, "notices"));
        var folder = client.Folder;
        string output = Path.Combine(folder, "dialogue", "out");
        BridgeClient.Event? result = null;
        using var watch = new BridgeNotifications(folder, jobs.Enqueue, () =>
        {
            polls++;
            result = client.Poll(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        });
        check(!Directory.Exists(folder), "wait for the plugin to create its mailboxes");
        Directory.CreateDirectory(output);
        watch.Maintain(Environment.TickCount64 + 5100);

        int revision = 0;
        void Publish(string dir, string name, object? payload = null)
        {
            string file = Path.Combine(dir, name);
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(payload ?? new { }));
            // Distinct snapshots even on volumes with coarse modification times.
            File.SetLastWriteTimeUtc(file + ".tmp", DateTime.UnixEpoch.AddSeconds(2 * ++revision));
            File.Move(file + ".tmp", file, true);
        }
        Action Next(string label)
        {
            check(SpinWait.SpinUntil(() => !jobs.IsEmpty, 3000) && jobs.Count == 1,
                "coalesced bridge wake for " + label);
            return jobs.TryDequeue(out var run) ? run : throw new InvalidOperationException(label);
        }

        Publish(folder, "heartbeat.json", new { version = 2, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), instanceId = "test" });
        Publish(folder, "other.json");
        Publish(output, "ignored.json");
        File.WriteAllText(Path.Combine(folder, "reply.json.tmp"), "{}");
        check(!SpinWait.SpinUntil(() => !jobs.IsEmpty, 80), "heartbeat and unpublished files stay idle");
        var a = client.Submit("first", false, 0, 0);
        Publish(folder, "last-delivery.json");
        Publish(folder, "progress.json");
        Publish(folder, "reply.json", new { file = a, id = "a", text = "first" });
        var batch = Next("task");
        check(polls == 0, "file callbacks never poll from worker threads");
        client.Cancel();
        var b = client.Submit("second", false, 0, 0);
        batch();
        check(result == null && client.Active == b, "a queued notification cannot revive a cancelled command");
        Publish(folder, "reply.json", new { file = b, id = "b", text = "second" });
        Next("new reply")();
        check(result?.file == b && client.Active == null, "wake reads the current validated reply");
        Publish(output, "cmd-stream.json");
        Next("first sentence")();
        Publish(output, "cmd-stream.json");
        Next("next sentence")();
        Publish(folder, "reply.json");
        var late = Next("final answer");
        watch.Dispose();
        late();
        check(polls == 4, "ignore queued bridge notification after shutdown");
    }
}
