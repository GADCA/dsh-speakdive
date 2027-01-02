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

    private static void CheckRecordingLimits(DirectoryInfo folder)
    {
        Environment.SetEnvironmentVariable("VOICEWAKE_ROOT", folder.FullName);
        AppPaths.FindRoot();
        string config = Path.Combine(folder.CreateSubdirectory("config").FullName, "settings.json");
        string local = Path.Combine(folder.CreateSubdirectory("data").FullName, "settings.local.json");
        const string shipped = """{"vad":{"maxUtteranceMs":20000,"fastEyeMaxUtteranceMs":45000,"silenceMs":1100}}""";
        File.WriteAllText(config, shipped);
        void Verify(int ordinary, int continuous, int pause = 1300)
        {
            var vad = AppSettings.Load().Vad;
            if (vad.LimitMs(false) != ordinary || vad.LimitMs(true) != continuous || vad.SilenceMs != pause)
                throw new InvalidOperationException("Unexpected recording limits after loading preferences");
        }
        Verify(120000, 120000);
        if (File.Exists(local) || File.ReadAllText(config) != shipped)
            throw new InvalidOperationException("Loading the legacy defaults modified the installation");
        File.WriteAllText(local, shipped);
        Verify(20000, 45000, 1100);
        File.WriteAllText(local, """{"vad":{"maxUtteranceMs":75000}}""");
        Verify(75000, 120000);
        File.WriteAllText(config, """{"vad":{"maxUtteranceMs":90000,"fastEyeMaxUtteranceMs":65000,"silenceMs":950}}""");
        Verify(75000, 65000, 950);
        File.WriteAllText(local, "{}");
        Verify(90000, 65000, 950);
        File.WriteAllText(local, """{"vad":{"maxUtteranceMs":-1,"fastEyeMaxUtteranceMs":2147483647}}""");
        Verify(15000, 300000, 950);
        Console.WriteLine("Recording settings: legacy defaults, local overrides, mode-specific values and bounds passed.");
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
            CheckRecordingLimits(root.CreateSubdirectory("limits"));
            Environment.SetEnvironmentVariable("VOICEWAKE_ROOT", root.FullName);
            AppPaths.FindRoot();
            TrayContext.RunConversationUiSelfTest(root);
            MemoryUiSelfTest.Run();
            TasksUiSelfTest.Run();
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
            var preferences = new AppSettings();
            using var form = new SettingsForm(preferences, page) { Opacity = 0, ShowInTaskbar = false };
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
            void VerifySidebar()
            {
                var sidebar = (Panel)search.Parent!;
                var tabs = sidebar.Controls.OfType<SettingsTab>().OrderBy(t => t.Top).ToArray();
                var version = sidebar.Controls.OfType<LinkLabel>().Single();
                if (tabs.Length != 8 || tabs[5].Text != "电脑操作" || tabs[6].Text != "记忆库" ||
                    search.Bottom > tabs[0].Top || tabs[^1].Bottom > version.Top ||
                    tabs.Zip(tabs.Skip(1)).Any(p => p.First.Bottom > p.Second.Top) ||
                    !sidebar.AutoScroll && version.Bottom > sidebar.ClientSize.Height)
                    throw new InvalidOperationException("Settings navigation overlaps or clips content");
            }
            VerifySidebar();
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
            query.Text = "截断";
            if (results.Items.Count != 1) throw new InvalidOperationException("Missing recording limit search result");
            search.Choose();
            var limit = (SettingNumber)Editor("单次收音上限（秒）");
            if (!limit.Visible || !limit.ContainsFocus || limit.Value != 120)
                throw new InvalidOperationException("Recording limit search did not reach the 120 s setting");
            var seconds = Descendants(limit).OfType<TextBox>().Single();
            foreach (string invalid in new[] { "14", "301" })
            {
                seconds.Text = invalid;
                save.PerformClick();
                if (!limit.InvalidInput || !limit.Visible || AppSettings.Load().Vad.LimitMs(false) != 120000)
                    throw new InvalidOperationException("An invalid recording limit was accepted");
                limit.CancelInvalidInput();
            }
            foreach (int duration in new[] { 15, 300, 120 })
            {
                seconds.Text = duration.ToString();
                save.PerformClick();
                foreach (var vad in new[] { preferences.Vad, AppSettings.Load().Vad })
                    if (vad.LimitMs(false) != duration * 1000 || vad.LimitMs(true) != duration * 1000)
                        throw new InvalidOperationException("Failed to update recording limits in both modes");
            }
            VerifyDraft(false);
            var pause = (SettingNumber)Editor("说话停顿（毫秒）");
            var early = (SettingNumber)Editor("句末停顿（毫秒）");
            if (pause.Value != 1300 || early.Value != 700)
                throw new InvalidOperationException("Expected separate normal and quick pause defaults");
            pause.Value = 900;
            early.Value = 0;
            save.PerformClick();
            if (AppSettings.Load().Vad is not { SilenceMs: 900, EarlySilenceMs: 0 })
                throw new InvalidOperationException("A short custom pause or disabled quick pause was lost");
            pause.Value = 1300;
            early.Value = 700;
            save.PerformClick();
            VerifyDraft(false);
            decimal originalEarly = early.Value;
            early.Value = 1500;
            Visit("悬浮窗", "减少动效");
            save.PerformClick();
            if (!early.Conflict || !early.Visible || !save.Enabled) throw new InvalidOperationException("Missing pause conflict");
            early.Value = originalEarly;
            VerifyDraft(false);
            var bounds = form.Bounds;
            form.FitToScreen(new Rectangle(bounds.Location, new Size(bounds.Width, bounds.Height - form.LogicalToDeviceUnits(64))));
            VerifySidebar();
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
            CheckBridge("1.10.0", "已连接   1.10.0");
            CheckBridge("1.10.0", "未连接", 22000);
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
            query.Text = "快捷口令";
            search.Choose();
            var direct = (SettingSwitch)Editor("窗口直达");
            var add = (Button)Editor("添加口令");
            var first = (TextBox)Editor("口令名称 1");
            if (!Tab("电脑操作").Checked || !direct.Checked || !add.Visible || first.Visible)
                throw new InvalidOperationException("Shortcut search or defaults failed");
            ((Button)Editor("使用口令示例")).PerformClick();
            if (!first.Visible || first.Text != "写作" || !save.Enabled || !page.HasUnsavedSettings() ||
                preferences.WindowShortcuts.Length != 0 || AppSettings.Load().WindowShortcuts.Length != 0)
                throw new InvalidOperationException("Sample shortcut bypassed the local draft");
            ((Button)Editor("移除口令 1")).PerformClick();
            VerifyDraft(false);
            add.PerformClick();
            foreach (string invalid in new[] { "", "写", "写作1", "一二三四五六七八九十百" })
            {
                first.Text = invalid;
                Visit("对话与输入", "自动续听");
                save.PerformClick();
                if (!first.Visible || !save.Enabled || AppSettings.Load().WindowShortcuts.Length != 0)
                    throw new InvalidOperationException("Invalid shortcut did not block saving or return to editor");
            }
            first.Text = "写作";
            void ChooseOption(string field, string[] allowed, string value)
            {
                var picker = (Button)Editor(field);
                var items = picker.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().ToArray();
                if (!items.Select(i => i.Text).SequenceEqual(allowed))
                    throw new InvalidOperationException("Shortcut picker differs from the allowlist");
                items.Single(i => i.Text == value).PerformClick();
                if (picker.Text != value) throw new InvalidOperationException("Shortcut picker ignored selection");
            }
            ChooseOption("口令应用 1", WindowCommands.Apps, "Word");
            ChooseOption("口令操作 1", WindowCommands.Actions, "最大化");
            add.PerformClick();
            var second = (TextBox)Editor("口令名称 2");
            second.Text = first.Text;
            save.PerformClick();
            if (!save.Enabled || AppSettings.Load().WindowShortcuts.Length != 0)
                throw new InvalidOperationException("Duplicate shortcut was silently accepted or discarded");
            second.Text = "随手写";
            add.PerformClick();
            ((TextBox)Editor("口令名称 3")).Text = "做笔记";
            if (add.Enabled || !Editor("移除口令 3").Visible) throw new InvalidOperationException("Shortcut limit broken");
            ((Button)Editor("移除口令 2")).PerformClick();
            if (second.Text != "做笔记" || !add.Enabled) throw new InvalidOperationException("Wrong shortcut removed");
            direct.PerformToggle();
            Visit("对话与输入", "自动续听");
            save.PerformClick();
            var persisted = AppSettings.Load();
            if (persisted.WindowActionsEnabled || preferences.WindowActionsEnabled || save.Enabled ||
                persisted.WindowShortcuts is not [{ Name: "写作", App: "Word", Action: "最大化" }, { Name: "做笔记" }] ||
                !preferences.WindowShortcuts.SequenceEqual(persisted.WindowShortcuts))
                throw new InvalidOperationException("Saving while disabled lost shortcuts or skipped live preferences");
            Visit("电脑操作", "窗口直达");
            first.Text = "看文档";
            if (!save.Enabled) throw new InvalidOperationException("Typing did not mark the shortcut draft as edited");
            first.Text = "写作";
            VerifyDraft(false);
            direct.PerformToggle();
            save.PerformClick();
            if (AppSettings.Load() is not { WindowActionsEnabled: true, WindowShortcuts.Length: 2 })
                throw new InvalidOperationException("Enabling window shortcuts discarded entries");
            Console.WriteLine("Window shortcuts UI: search, local edits, validation, allowlists, save and re-enable passed.");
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
