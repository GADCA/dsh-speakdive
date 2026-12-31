using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VoiceWake;

internal static class ClientSelfTest
{
    public static int Run()
    {
        var dir = Directory.CreateTempSubdirectory("VoiceWake-Client-");
        string? originalRoot = Environment.GetEnvironmentVariable("VOICEWAKE_ROOT");
        int passed = 0;
        void Check(bool ok, string test)
        {
            if (!ok) throw new InvalidOperationException(test);
            passed++;
        }
        try
        {
            Environment.SetEnvironmentVariable("VOICEWAKE_ROOT", dir.FullName);
            AppPaths.FindRoot();
            Directory.CreateDirectory(AppPaths.LogDir);
            Directory.CreateDirectory(AppPaths.DataDir);
            var defaults = Path.Combine(dir.CreateSubdirectory("config").FullName, "settings.json");
            var local = Path.Combine(AppPaths.DataDir, "settings.local.json");
            File.WriteAllText(defaults, """{"followUpWaitMs":4700,"vad":{"silenceMs":950}}""");
            File.WriteAllText(local, """{"untouched":42,"vad":{"private":true},"reduceMotion":true}""");
            var settings = AppSettings.Load();
            var edit = AppSettings.Load();
            Check(edit.ReduceMotion && edit.Vad.SilenceMs == 950 && !edit.CopyTranscript, "merge local preferences");
            edit.Vad.SilenceMs = 1400;
            edit.ReduceMotion = false;
            edit.TtsRate = "-10%";
            settings.SavePreferences(edit);
            using (var saved = JsonDocument.Parse(File.ReadAllBytes(local)))
            {
                var root = saved.RootElement;
                Check(root.GetProperty("untouched").GetInt32() == 42 && root.GetProperty("vad").GetProperty("private").GetBoolean(),
                    "preserve user-defined fields");
                Check(!root.TryGetProperty("reduceMotion", out _) && settings.Vad.SilenceMs == 1400 &&
                      AppSettings.Load().TtsRate == "-10%", "store overrides only and apply immediately");
            }
            edit.FollowUpWaitMs = 6200;
            using (File.Open(local, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool failed = false;
                try { settings.SavePreferences(edit); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed = true; }
                Check(failed && settings.FollowUpWaitMs == 4700, "failed save leaves runtime unchanged");
            }
            Check(!Directory.EnumerateFiles(AppPaths.DataDir, "*.tmp").Any(), "settings temp cleanup");
            File.WriteAllText(local, "{");
            Check(AppSettings.Load().Vad.SilenceMs == 950 && File.ReadAllText(local) == "{", "recover without rewriting malformed preferences");
            var client = new BridgeClient(dir.FullName);
            Directory.CreateDirectory(client.Folder);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            void Post(string target, object obj)
                => File.WriteAllText(Path.Combine(client.Folder, target + ".json"), JsonSerializer.Serialize(obj));
            Post("heartbeat", new { at = now, version = 1 });
            bool rejected = false;
            try { client.Submit("旧版", false, 0, 0); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected && !Directory.Exists(Path.Combine(dir.FullName, "inbox")), "never dispatch to legacy bridge");
            Post("heartbeat", new { at = now, version = 2, instanceId = "first" });
            Check(client.IsOnline(now) && !client.IsOnline(now + 20000), "heartbeat TTL");
            string a = client.Submit("打开编辑器", false, 1, 2);
            using (var record = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir.FullName, "inbox", a))))
                Check(!record.RootElement.GetProperty("ttsEnabled").GetBoolean(), "text-only setting");
            Check(client.Cancel() && File.Exists(Path.Combine(client.Folder, "cancel", a)), "independent cancellation marker");
            string b = client.Submit("接着查天气", true, 3, 4);
            Post("reply", new { file = a, id = "a", text = "迟到的回复" });
            Post("last-delivery", new { file = b, status = "accepted" });
            Check(client.Poll(now + 6500) == null && client.Active == b, "early acceptance and late reply");
            Post("progress", new { file = a, state = "error", error = "old error" });
            Check(client.Poll(now + 7000) == null, "ignore unrelated progress");
            Post("progress", new { file = b, state = "working", step = 2, action = "查天气" });
            Check(client.Poll(now + 8000)?.step == 2, "current progress");
            Post("progress", new { file = b, state = "done" });
            Post("reply", new { file = b, id = "b", text = "https://example.org", endConversation = true });
            var result = client.Poll(now + 8500);
            if (result?.id == null) result = client.Poll(now + 8600);
            Check(result?.endConversation == true && client.Active == null, "reply closes work");
            Check(TrayContext.DisplayReply(result!.text!) == "点击查看完整内容", "URL-only reply");
            Check(TrayContext.DisplayReply("已写入。", true).Contains("待核实"), "unverified model response stays out of the capsule");
            Check(TrayContext.DisplayReply("\x60\x60\x60json\n{}\n\x60\x60\x60") == "点击查看完整内容", "code-only reply");
            Check(client.Poll(now + 9000, true) == null, "deduplicate");
            string c = client.Submit("下一句", true, 0, 0);
            Post("progress", new { file = c, state = "done" });
            client.Poll(now + 9100);
            Check(client.Poll(now + 13000)?.state == "error" && client.Active == null, "no reply after done");
            string d = client.Submit("检查连接", true, 0, 0);
            Check(client.Poll(now + 15000)?.state == "error" && File.Exists(Path.Combine(client.Folder, "cancel", d)), "timeout cancels work");
            string e = client.Submit("重启时的任务", false, 0, 0);
            Post("last-delivery", new { file = e, status = "delivered" });
            Post("heartbeat", new { at = now, version = 2, instanceId = "second" });
            Check(client.Poll(now + 7200)?.state == "error" && client.Active == null, "host restart releases work");
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                CheckCapsule(scale, Check);
            Console.WriteLine($"client: {passed} passed");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine($"client failed after {passed}: {e}"); return 1; }
        finally
        {
            Environment.SetEnvironmentVariable("VOICEWAKE_ROOT", originalRoot);
            dir.Delete(recursive: true);
        }
    }

    private static void CheckCapsule(float scale, Action<bool, string> check)
    {
        const float mid = 71, radius = 37, center = CapsuleRenderer.Width / 2f;
        int w = (int)(scale * CapsuleRenderer.Width), h = (int)(scale * CapsuleRenderer.Height);
        var content = new CapsuleContent(CapsuleState.Listen, new string('字', 180) + "天气", "正在听");
        float[] levels = [.1f, .8f, .2f, .5f, .8f, .5f, .2f, .7f];
        using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);

        // Fresh renderers give every sample the same initial history. Read the premultiplied
        // pixels directly so a one-bit change in a nearly transparent pixel stays one bit.
        (int[] Pixels, float HalfWidth) Frame(float time, float energy)
        {
            using var renderer = new CapsuleRenderer();
            renderer.SetContent(content);
            renderer.CurrentWidth = renderer.DesiredWidth;
            renderer.Paint(bitmap, time, energy, levels, false);
            var pixels = new int[w * h];
            var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, bitmap.PixelFormat);
            try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
            finally { bitmap.UnlockBits(data); }
            int edge = 0;
            for (int x = 0; x < w; x++) edge |= pixels[x] | pixels[(h - 1) * w + x];
            for (int y = 0; y < h; y++) edge |= pixels[y * w] | pixels[y * w + w - 1];
            check(edge == 0, $"transparent frame edges at {scale}, t={time}, energy={energy}");
            return (pixels, renderer.CurrentWidth / 2);
        }

        var (start, half) = Frame(0, .15f);
        var later = Frame(1.5f, .15f).Pixels;
        var loud = Frame(0, .95f).Pixels;
        check(start.AsSpan().SequenceEqual(Frame(0, .15f).Pixels), $"reproducible frame at {scale}");
        int orb = (int)(mid * scale) * w + (int)((center - half + radius) * scale);
        check((start[orb] >>> 24) == 255 && start[orb] != later[orb], $"opaque animated orb at {scale}");

        static bool Changed(int a, int b)
        {
            for (int shift = 0; shift < 32; shift += 8)
                if (Math.Abs(((a >> shift) & 255) - ((b >> shift) & 255)) >= 2) return true;
            return false;
        }

        int area = 0, moving = 0, reacting = 0;
        bool textStable = true;
        for (int y = 0; y < h; y++)
        {
            float v = (y + .5f) / scale - mid;
            for (int x = 0; x < w; x++)
            {
                float u = (x + .5f) / scale - center;
                int i = y * w + x;
                // Keep both lines still, excluding the orb, microphone bars and stop button.
                if (Math.Abs(v) < 22 && u > -half + (v < 3 ? 72 : 115) && u < half - 60)
                    textStable &= start[i] == later[i] && start[i] == loud[i];

                // A 4–24 logical px band outside the capsule excludes the animated rim
                // and the transparent fade-out. Scale the required coverage with the area.
                float dx = Math.Max(0, Math.Abs(u) - half + radius);
                float r2 = dx * dx + v * v;
                if (r2 < (radius + 4) * (radius + 4) || r2 > (radius + 24) * (radius + 24)) continue;
                area++;
                if (Changed(start[i], later[i])) moving++;
                if (Changed(start[i], loud[i])) reacting++;
            }
        }
        check(moving > area / 10, $"animated outer glow at {scale}: {moving}/{area}");
        check(reacting > area / 50, $"sound-reactive outer glow at {scale}: {reacting}/{area}");
        check(textStable, $"steady text plane at {scale}");
    }
}
