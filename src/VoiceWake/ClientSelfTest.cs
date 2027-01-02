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
            Check(edit.OverlayScalePercent == 82, "existing installations start compact");
            Check(!edit.DuplexOnWake && edit.DuplexIdleSeconds == 60, "existing installations wait for an explicit chat");
            Check(edit.DuplexStreamSpeech && !edit.DuplexNoiseGuard, "streaming and guard defaults");
            Check(!edit.PreferLocalVoice, "keep the existing voice by default");
            edit.PreferLocalVoice = true;
            edit.DuplexStreamSpeech = false;
            edit.DuplexNoiseGuard = true;
            edit.DuplexOnWake = true;
            edit.DuplexIdleSeconds = 45;
            edit.OverlayScalePercent = 90;
            edit.Vad.SilenceMs = 1400;
            edit.ReduceMotion = false;
            edit.TtsRate = "-10%";
            settings.SavePreferences(edit);
            using (var saved = JsonDocument.Parse(File.ReadAllBytes(local)))
            {
                var root = saved.RootElement;
                Check(settings.PreferLocalVoice && AppSettings.Load().PreferLocalVoice, "remember local voice preference");
                Check(root.GetProperty("untouched").GetInt32() == 42 && root.GetProperty("vad").GetProperty("private").GetBoolean(),
                    "preserve user-defined fields");
                Check(!root.TryGetProperty("reduceMotion", out _) && settings.Vad.SilenceMs == 1400 &&
                      AppSettings.Load().TtsRate == "-10%", "store overrides only and apply immediately");
                Check(settings.OverlayScalePercent == 90 && AppSettings.Load().OverlayScalePercent == 90,
                    "resize immediately and persist the chosen scale");
                Check(settings.DuplexOnWake && AppSettings.Load() is { DuplexOnWake: true, DuplexIdleSeconds: 45 },
                    "persist opted-in chat and timeout");
                Check(settings.DuplexNoiseGuard && !settings.DuplexStreamSpeech &&
                    AppSettings.Load() is { DuplexNoiseGuard: true, DuplexStreamSpeech: false }, "save new speech preferences");
            }
            edit.OverlayScalePercent = 100;
            settings.SavePreferences(edit);
            Check(AppSettings.Load().OverlayScalePercent == 100, "original overlay size remains available");
            edit.OverlayScalePercent = 0;
            settings.SavePreferences(edit);
            Check(settings.OverlayScalePercent == 82 && !File.ReadAllText(local).Contains("overlayScalePercent"),
                "invalid overlay scale reverts to compact without a local override");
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
            Check(client.Status(now).NeedsReload && !client.Status(now + 20000).NeedsReload, "legacy runtime versus offline");
            Post("heartbeat", new { at = now, version = 2, instanceId = "first", bridgeVersion = "untrusted label", duplex = 1 });
            Check(client.Status(now) is { Release: null, NeedsReload: true }, "ignore invalid bridge display text");
            Post("heartbeat", new { at = now, version = 2, instanceId = "first", bridgeVersion = "1.7.0", duplex = 1 });
            Check(client.Status(now).NeedsReload, "detect pre-upgrade module");
            Post("heartbeat", new { at = now, version = 2, instanceId = "first", bridgeVersion = "1.8.0", duplex = 1 });
            Check(client.Status(now) is { NeedsReload: true, WindowActions: false }, "legacy bridge cannot authorize local changes");
            Post("heartbeat", new { at = now, version = 2, instanceId = "first", bridgeVersion = "1.10.0", duplex = 1, windowActions = 1 });
            Check(client.Status(now) is { Release: "1.10.0", NeedsReload: false, Duplex: true, WindowActions: true }, "live bridge capabilities");
            string a = client.Submit("打开编辑器", false, 1, 2);
            Guid Epoch(string file) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(dir.FullName, "inbox", file)))
                .GetProperty("windowEpoch").GetGuid();
            using (var record = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir.FullName, "inbox", a))))
                Check(!record.RootElement.GetProperty("ttsEnabled").GetBoolean() && record.RootElement.GetProperty("preview").GetInt32() == 1,
                    "text-only setting and explicit preview");
            Check(client.Cancel() && File.Exists(Path.Combine(client.Folder, "cancel", a)), "independent cancellation marker");
            client.ResetWindowContext();
            string b = client.Submit("接着查天气", true, 3, 4);
            Check(Epoch(a) != Epoch(b), "window action invalidates a previous launch");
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
            Check(Epoch(b) == Epoch(c), "window epoch is stable across ordinary turns");
            Post("progress", new { file = c, state = "done" });
            client.Poll(now + 9100);
            Check(client.Poll(now + 13000)?.state == "error" && client.Active == null, "no reply after done");
            string d = client.Submit("检查连接", true, 0, 0);
            Check(client.Poll(now + 15000)?.state == "error" && File.Exists(Path.Combine(client.Folder, "cancel", d)), "timeout cancels work");
            string e = client.Submit("重启时的任务", false, 0, 0);
            Post("last-delivery", new { file = e, status = "delivered" });
            Post("heartbeat", new { at = now, version = 2, instanceId = "second" });
            Check(client.Poll(now + 7200)?.state == "error" && client.Active == null, "host restart releases work");

            float attack = CapsuleRenderer.SmoothEnergy(0, 1, .05f);
            float release = CapsuleRenderer.SmoothEnergy(1, 0, .05f);
            Check(attack is > 0 and < .5f, "one short syllable cannot flash the glass at full brightness");
            Check(release < 1 && 1 - release < attack, "the light fades more slowly than it rises");
            Check(Math.Abs(CapsuleRenderer.SmoothEnergy(attack, 1, .05f)
                - CapsuleRenderer.SmoothEnergy(0, 1, .1f)) < 1e-5f, "consistent light response across frame rates");
            foreach (int dpi in new[] { 96, 120, 144, 192 })
                foreach (int percent in new[] { 82, 90, 100 })
                    CheckCapsule(dpi, percent, Check);
            Check(CapsuleRenderer.CanvasSize(192, 100, new Size(640, 360)).Width == 640,
                "fit a narrow monitor at large display scaling");
            ConversationDeskSelfTest.Run(Check);
            DesktopWindowsSelfTest.Run(Check);
            WindowCommandsSelfTest.Run(Check);
            BridgeSpeechSelfTest.Run(Check);
            WeatherServiceSelfTest.Run(Check);
            WeatherConversationSelfTest.Run(Check);
            CapsuleCaptionSelfTest.Run(Check);
            ReplyAudioSelfTest.Run(Check);
            SpeechStreamSelfTest.Run(Check).GetAwaiter().GetResult();
            MemoryBookSelfTest.Run(Check);
            MemoryConversationSelfTest.Run(Check);
            ClipLibrarySelfTest.Run(Check);
            ClipImportSelfTest.Run(Check);
            ClipConversationSelfTest.Run(Check);
            ClipAgendaSelfTest.Run(Check);
            MeetingNotesSelfTest.Run(Check);
            MeetingWorkflowSelfTest.Run(Check);
            MeetingTranscriptionSelfTest.Run(Check);
            ScreenClipSelfTest.Run(Check);
            BridgeNotificationsSelfTest.Run(dir.FullName, Check);
            Check(DialogueClientSelfTest.Run() == 0, "independent dialogue mailbox");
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

    private static void CheckCapsule(int dpi, int percent, Action<bool, string> check)
    {
        const float mid = 71, radius = 37, center = CapsuleRenderer.Width / 2f;
        var size = CapsuleRenderer.CanvasSize(dpi, percent, new Size(1920, 1080));
        int w = size.Width, h = size.Height;
        float scale = CapsuleRenderer.ScaleFor(w);
        check(MathF.Abs(w - CapsuleRenderer.Width * dpi / 96f * percent / 100) <= .5f &&
              MathF.Abs(h - CapsuleRenderer.Height * scale) <= .5f, $"physical size at {dpi} DPI and {percent}%");
        var content = new CapsuleContent(CapsuleState.Listen, new string('字', 180) + "天气", "正在听");
        float[] levels = [.1f, .8f, .2f, .5f, .8f, .5f, .2f, .7f];
        using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);

        // Fresh renderers give every sample the same initial history. Read the premultiplied
        // pixels directly so a one-bit change in a nearly transparent pixel stays one bit.
        (int[] Pixels, float HalfWidth) Frame(float time, float energy, bool reducedMotion = false, bool checkTargets = false)
        {
            using var renderer = new CapsuleRenderer();
            renderer.SetContent(content);
            renderer.CurrentWidth = renderer.DesiredWidth;
            if (checkTargets)
            {
                float x = center + renderer.CurrentWidth / 2 - 31;
                var stop = CapsuleRenderer.ToLogical(Point.Round(new PointF(x * scale, mid * scale)), w);
                check(renderer.StopArea.Contains(stop) && renderer.OnBody(stop) &&
                      renderer.OnBody(new PointF(center, mid)) && !renderer.OnBody(PointF.Empty),
                    $"stop, body and transparent margins at {dpi} DPI and {percent}%");
                var task = CapsuleRenderer.ToLogical(Point.Round(new PointF(center * scale, 15 * scale)), w);
                var orb = CapsuleRenderer.ToLogical(Point.Round(new PointF((center - renderer.CurrentWidth / 2 + radius) * scale, mid * scale)), w);
                check(CapsuleRenderer.TaskArea.Contains(task) && !renderer.OnBody(task) && renderer.OrbArea.Contains(orb)
                    && !CapsuleRenderer.TaskArea.Contains(orb) && !renderer.StopArea.Contains(orb),
                    $"task, barge-in and stop targets stay distinct at {dpi} DPI and {percent}%");
            }
            renderer.Paint(bitmap, time, energy, levels, false, reducedMotion: reducedMotion);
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

        var (start, half) = Frame(0, .15f, checkTargets: true);
        var later = Frame(1.5f, .15f).Pixels;
        var loud = Frame(0, .95f).Pixels;
        check(start.AsSpan().SequenceEqual(Frame(0, .15f).Pixels), $"reproducible frame at {scale}");
        int orb = (int)(mid * scale) * w + (int)((center - half + radius) * scale);
        check((start[orb] >>> 24) == 255 && start[orb] != later[orb], $"opaque animated orb at {scale}");

        static int Delta(int a, int b)
        {
            if (a == b) return 0;
            int max = 0;
            for (int shift = 0; shift < 32; shift += 8)
                max = Math.Max(max, Math.Abs(((a >> shift) & 255) - ((b >> shift) & 255)));
            return max;
        }

        int area = 0, moving = 0, reacting = 0, peakAlpha = 0, farDelta = 0;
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

                // Probe the glass 1–6 DIP inside the two long edges. Stay clear of
                // the orb so its own motion cannot make a static rim pass.
                if (Math.Abs(u) < half - 72 && Math.Abs(v) is >= radius - 6 and <= radius - 1)
                {
                    area++;
                    if (Delta(start[i], later[i]) >= 2) moving++;
                    if (Delta(start[i], loud[i]) >= 2) reacting++;
                }

                // Include both end caps in the exterior checks. A soft shadow may
                // extend beyond 12 DIP, but no traveling line should reach it.
                float dx = Math.Max(0, Math.Abs(u) - half + radius);
                float r2 = dx * dx + v * v;
                if (r2 < (radius + 5) * (radius + 5)) continue;
                peakAlpha = Math.Max(peakAlpha, Math.Max(start[i] >>> 24, Math.Max(later[i] >>> 24, loud[i] >>> 24)));
                if (r2 >= (radius + 12) * (radius + 12))
                    farDelta = Math.Max(farDelta, Math.Max(Delta(start[i], later[i]), Delta(start[i], loud[i])));
            }
        }
        check(peakAlpha <= 90, $"soft exterior at {scale}: peak alpha {peakAlpha}/255");
        check(farDelta <= 2, $"steady distant shadow at {scale}: max channel difference {farDelta}/255");
        check(moving > area / 10, $"animated glass edge at {scale}: {moving}/{area}");
        check(reacting > area / 50, $"sound-reactive glass edge at {scale}: {reacting}/{area}");
        check(textStable, $"steady text plane at {scale}");
        check(Frame(0, 0, true).Pixels.AsSpan().SequenceEqual(Frame(1.5f, .95f, true).Pixels),
            $"reduced motion freezes the glass and orb at {scale}");
    }
}
