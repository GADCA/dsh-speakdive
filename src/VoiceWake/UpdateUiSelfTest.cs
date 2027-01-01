using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VoiceWake;

/// <summary>Regression test for tray apps launched with STARTF_USESHOWWINDOW / SW_HIDE.</summary>
internal static class UpdateUiSelfTest
{
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    private sealed class Releases : HttpMessageHandler
    {
        internal int Requests;
        internal bool Offline;
        internal string Version = "1.3.3";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            if (Offline || !request.RequestUri!.AbsolutePath.EndsWith("/speakdive-update.json"))
                throw new HttpRequestException();
            var fd = new[] { "VoiceWake.exe", "VoiceWake.dll", "VoiceWake.runtimeconfig.json",
                "VoiceWake.deps.json", "voicewake.protocol.json" };
            object[] Files(IEnumerable<string> names) => names.Select(name => new
            {
                path = "dist/VoiceWake/" + name, size = 123, sha256 = new string('a', 64),
                asset = name.Replace('.', '-') + ".zip", assetSize = 1024, assetSha256 = new string('b', 64)
            }).ToArray();
            var manifest = new { schema = 1, protocol = 2, version = Version,
                variants = new { fd = Files(fd), sc = Files(fd.Append("coreclr.dll")) } };
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                { Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(manifest)) });
        }
    }

    internal static int Run()
    {
        var root = Directory.CreateTempSubdirectory("SpeakDive-UI-");
        var previousRoot = Environment.GetEnvironmentVariable("VOICEWAKE_ROOT");
        try
        {
            Environment.SetEnvironmentVariable("VOICEWAKE_ROOT", root.FullName);
            AppPaths.FindRoot();
            var release = new Releases();
            using var http = new HttpClient(release);
            var service = new UpdateService(root.FullName, http, "1.3.0");
            var item = new ToolStripMenuItem("检查更新");
            using var menu = new TrayMenu(item, service.CurrentVersion);
            string? available = null;
            var page = new UpdatePage(service, true, _ => { }, v => menu.SetAvailableVersion(available = v),
                () => null, (_, _) => throw new InvalidOperationException("Unexpected installation"));
            using var form = new SettingsForm(new AppSettings(), page) { Opacity = 0, ShowInTaskbar = false };
            item.Click += (_, _) => form.Present(true);
            void VerifyVisible()
            {
                Application.DoEvents();
                if (!IsWindowVisible(form.Handle) || !form.Visible || form.WindowState == FormWindowState.Minimized)
                    throw new InvalidOperationException("Settings are hidden");
            }
            form.Present(false);
            VerifyVisible();
            if (release.Requests != 0) throw new InvalidOperationException("Settings triggered a download");
            form.WindowState = FormWindowState.Minimized;
            item.PerformClick();
            VerifyVisible();
            if (!page.Visible || available != release.Version || !item.AccessibleName!.Contains(release.Version))
                throw new InvalidOperationException("Failed to reach the update page");
            item.PerformClick();
            if (release.Requests != 1) throw new InvalidOperationException("Second click must not install");
            form.Close();

            release.Offline = true;
            var retry = new UpdatePage(service, false, _ => { }, v => available = v, () => null, (_, _) => { });
            using var next = new SettingsForm(new AppSettings(), retry) { Opacity = 0, ShowInTaskbar = false };
            next.Present(true);
            Application.DoEvents();
            if (!retry.Visible || retry.Checking || release.Requests != 2) throw new InvalidOperationException("Cannot retry");
            release.Offline = false;
            release.Version = service.CurrentVersion;
            next.OpenUpdates();
            Application.DoEvents();
            if (available != null || release.Requests != 3) throw new InvalidOperationException("Stale version");
            next.Close();
            Console.WriteLine("Update UI: visible, restored, single check, retry and no implicit install passed.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            Environment.SetEnvironmentVariable("VOICEWAKE_ROOT", previousRoot);
            root.Delete(true);
        }
    }
}
