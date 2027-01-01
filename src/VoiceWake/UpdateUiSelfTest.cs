using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace VoiceWake;

/// <summary>Offline settings navigation and update tests, including tray startup with SW_HIDE.</summary>
internal static class UpdateUiSelfTest
{
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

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
            TrayContext.RunConversationUiSelfTest(root);
            MemoryUiSelfTest.Run();
            LibraryUiSelfTest.Run();
            LibraryRepeatUiSelfTest.Run();
            MeetingReviewUiSelfTest.Run();
            MeetingPad.SelfTest();
            LibraryAskForm.SelfTest();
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
            RadioButton Tab(string title) => Descendants(form).OfType<RadioButton>().Single(t => t.Text == title);
            Control Editor(string name) => Descendants(form).FirstOrDefault(c => c.AccessibleName == name)
                ?? throw new InvalidOperationException($"Missing editor: {name}");
            void Visit(string title, string editor)
            {
                Tab(title).Checked = true;
                Application.DoEvents();
                if (!Tab(title).Checked || !Editor(editor).Visible || page.Visible)
                    throw new InvalidOperationException($"Settings page unavailable: {title}");
            }
            var save = Descendants(form).OfType<Button>().Single(b => b.Text == "保存");
            var follow = (CheckBox)Editor("自动续听");
            bool original = follow.Checked;
            void VerifyDraft(bool dirty)
            {
                if ((follow.Checked != original) != dirty || page.HasUnsavedSettings() != dirty
                    || (save.Visible && save.Enabled) != dirty)
                {
                    var active = Descendants(form).OfType<RadioButton>().FirstOrDefault(t => t.Checked);
                    throw new InvalidOperationException($"Incorrect draft or Save state on {active?.Text}, expected dirty={dirty}");
                }
            }

            if (!Tab("对话与输入").Checked || !follow.Visible || release.Requests != 0)
                throw new InvalidOperationException("Opening preferences must show conversation settings without checking updates");
            VerifyDraft(false);
            var search = Descendants(form).OfType<SettingsSearch>().Single();
            var query = (TextBox)Editor("搜索设置");
            var results = (ListBox)Editor("匹配的设置");
            query.Text = "检查更新";
            if (release.Requests != 0 || !results.Visible || results.Items.Count == 0)
                throw new InvalidOperationException("Search must not initiate an update check");
            query.Text = "停顿";
            if (results.Items.Count != 2) throw new InvalidOperationException("Missing pause settings");
            search.Choose();
            if (search.HasQuery || !Tab("唤醒与识别").Checked || !Editor("唤醒阈值").Visible)
                throw new InvalidOperationException("Search result did not navigate");
            var threshold = (SettingNumber)Editor("唤醒阈值");
            var digits = Descendants(threshold).OfType<TextBox>().Single();
            decimal baseline = threshold.Value;
            digits.Text = (baseline + .01m).ToString();
            if (!save.Enabled || threshold.Value != baseline + .01m)
                throw new InvalidOperationException("Typed value didn't update the draft");
            threshold.Value = baseline;
            VerifyDraft(false);
            digits.Text = "25";
            save.PerformClick();
            if (!threshold.InvalidInput || !save.Enabled || AppSettings.Load().Kws.Threshold != (float)baseline)
                throw new InvalidOperationException("An out-of-range threshold must not be silently clamped and saved");
            threshold.CancelInvalidInput();
            VerifyDraft(false);
            var early = (SettingNumber)Editor("句末停顿（毫秒）");
            decimal originalEarly = early.Value;
            early.Value = 1500;
            Visit("悬浮窗", "减少动效");
            save.PerformClick();
            if (!early.Conflict || !early.Visible || !save.Enabled) throw new InvalidOperationException("Missing pause conflict");
            early.Value = originalEarly;
            VerifyDraft(false);
            var bounds = form.Bounds;
            form.FitToScreen(new Rectangle(bounds.Location, new Size(bounds.Width, bounds.Height - form.LogicalToDeviceUnits(64))));
            if (form.Height >= bounds.Height || !form.ClientRectangle.Contains(form.PointToClient(save.PointToScreen(new Point(0, save.Height)))))
                throw new InvalidOperationException("Save is not reachable on a short screen");
            form.FitToScreen(Screen.FromControl(form).WorkingArea);
            Visit("对话与输入", "自动续听");
            follow.Checked = !original;
            VerifyDraft(true);
            Visit("边聊边办", "唤醒后自动进入");
            if (((CheckBox)Editor("唤醒后自动进入")).Checked)
                throw new InvalidOperationException("Hands-free mode must be opt-in");
            var streaming = (CheckBox)Editor("分句播报");
            var guard = (CheckBox)Editor("减少误打断");
            if (!streaming.Checked || guard.Checked || !guard.Visible ||
                !Descendants(form).OfType<LinkLabel>().Any(link => link.Visible && link.Text == "使用示例"))
                throw new InvalidOperationException("Incorrect streaming or interference defaults");
            Visit("悬浮窗", "减少动效");
            Visit("声音与播报", "朗读回复");
            var speech = (CheckBox)Editor("朗读回复");
            var localVoice = (CheckBox)Editor("优先本机播报");
            if (!localVoice.Visible || localVoice.Checked) throw new InvalidOperationException("Local voice must be opt-in");
            var voice = Editor("Edge 备用音色");
            bool initialSpeech = speech.Checked;
            foreach (bool enabled in new[] { !initialSpeech, initialSpeech })
            {
                speech.Checked = enabled;
                if (!voice.Visible || voice.Enabled != enabled || streaming.Enabled != enabled || localVoice.Enabled != enabled)
                    throw new InvalidOperationException("Voice selection must follow speech playback");
            }
            Visit("唤醒与识别", "唤醒阈值");
            Visit("记忆库", "搜索记忆");
            var suggestions = (SettingSwitch)Editor("主动记忆建议");
            suggestions.PerformToggle();
            if (suggestions.Checked || MemoryLocation.AllowSuggestions) throw new InvalidOperationException("Suggestions still on");
            suggestions.PerformToggle();
            if (!suggestions.Checked || !MemoryLocation.AllowSuggestions) throw new InvalidOperationException("Suggestions stayed off");
            var allow = (SettingSwitch)Editor("允许模型参考");
            allow.PerformToggle();
            if (allow.Checked || MemoryLocation.AllowReferences) throw new InvalidOperationException("Privacy switch was not applied");
            allow.PerformToggle();
            if (!allow.Checked || !MemoryLocation.AllowReferences) throw new InvalidOperationException("Privacy switch stayed disabled");
            VerifyDraft(true);
            if (release.Requests != 0) throw new InvalidOperationException("Switching settings pages triggered an update check");
            form.WindowState = FormWindowState.Minimized;
            item.PerformClick();
            VerifyVisible();
            if (!Tab("软件更新").Checked || !page.Visible || available != release.Version || !item.AccessibleName!.Contains(release.Version))
                throw new InvalidOperationException("Failed to reach the update page");
            var bridgeDir = Directory.CreateDirectory(Path.Combine(AppPaths.DataDir, "voice-bridge")).FullName;
            void CheckBridge(string? version, string expected, int age = 0)
            {
                File.WriteAllText(Path.Combine(bridgeDir, "heartbeat.json"), JsonSerializer.Serialize(new
                {
                    version = 2, bridgeVersion = version, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - age,
                    instanceId = "ui-test", duplex = 1
                }));
                page.RefreshBridge();
                if (!Descendants(page).OfType<Label>().Any(l => l.Visible && l.Text == expected))
                    throw new InvalidOperationException("Bridge runtime state missing");
            }
            CheckBridge(null, "待重载");
            CheckBridge("1.8.0", "已连接   1.8.0");
            CheckBridge("1.8.0", "未连接", 22000);
            item.PerformClick();
            if (release.Requests != 1) throw new InvalidOperationException("Second click must not install");
            query.Text = "检查更新";
            search.Choose();
            if (release.Requests != 1 || !page.Visible || Descendants(page).OfType<Button>().Any(b => b.Focused))
                throw new InvalidOperationException("Searching for updates must not activate the installer");
            VerifyDraft(true);
            Visit("对话与输入", "自动续听");
            VerifyDraft(true);
            follow.Checked = original;
            VerifyDraft(false);
            var wait = (SettingNumber)Editor("续听等待时间（秒）");
            decimal initialWait = wait.Value;
            wait.Value += .5m;
            save.PerformClick();
            if (!form.Visible || page.HasUnsavedSettings() || save.Enabled ||
                AppSettings.Load().FollowUpWaitMs != (int)(wait.Value * 1000))
                throw new InvalidOperationException("Saving must update the local draft baseline and keep the form open");
            wait.Value = initialWait;
            if (!save.Enabled) throw new InvalidOperationException("Restoring a default must count as a new edit");
            save.PerformClick();
            VerifyDraft(false);
            Visit("边聊边办", "分句播报");
            guard.Checked = true;
            streaming.Checked = false;
            save.PerformClick();
            if (AppSettings.Load() is not { DuplexNoiseGuard: true, DuplexStreamSpeech: false })
                throw new InvalidOperationException("Duplex controls failed to persist");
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
            Console.WriteLine("Settings UI: navigation, draft preservation, revert and voice dependency passed.");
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
