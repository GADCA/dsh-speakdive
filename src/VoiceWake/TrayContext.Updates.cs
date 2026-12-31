namespace VoiceWake;

internal sealed partial class TrayContext
{
    private readonly UpdateService _updates = new(AppPaths.Root);
    private readonly ToolStripMenuItem _updatesItem = new("检查更新…");
    private readonly System.Windows.Forms.Timer _autoCheck = new() { Interval = 20000 };
    private readonly CancellationTokenSource _shutdown = new();
    private UpdateWindow? _updateWindow;
    private bool _checking;
    private string? _available;
    private static string NoUpdateFlag => Path.Combine(AppPaths.DataDir, "automatic-updates.off");

    private void InitializeUpdates(string[] args)
    {
        _updatesItem.Click += (_, _) => OpenUpdates();
        _tray.BalloonTipClicked += (_, _) => { if (_available != null) OpenUpdates(); };
        _autoCheck.Tick += async (_, _) =>
        {
            _autoCheck.Interval = (int)TimeSpan.FromHours(12).TotalMilliseconds;
            if (_checking || _updateWindow != null || File.Exists(NoUpdateFlag)) return;
            _checking = true;
            try
            {
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                timer.CancelAfter(TimeSpan.FromSeconds(50));
                var plan = await _updates.CheckAsync(timer.Token);
                if (!_exiting && _updateWindow == null && !File.Exists(NoUpdateFlag) && plan != null && plan.Version != _available)
                {
                    MarkUpdate(plan.Version);
                    _tray.ShowBalloonTip(5000, "发现新版 dsh-speakdive " + plan.Version,
                        "点击查看增量下载大小，确认后再安装。", ToolTipIcon.Info);
                }
            }
            catch (Exception ex) { if (!_exiting) Log.Warn("automatic update check: " + ex.GetType().Name); }
            finally { _checking = false; }
        };
        if (!File.Exists(NoUpdateFlag)) _autoCheck.Start();
        if (args.Contains("--update-failed"))
            _tray.ShowBalloonTip(7000, "更新未完成", "已尝试恢复旧版本。请重新检查更新或查看更新日志。", ToolTipIcon.Warning);
        else if (args.Contains("--updated") || args.Contains("--show-ready"))
        {
            if (args.Length == 4 && args[0] == "--updated")
                _ = Task.Delay(10000).ContinueWith(_ =>
                    UpdateInstaller.Discard(AppPaths.Root, Path.Combine(AppPaths.Root, "dist", args[3])));
            bool bridge = args.Contains("--bridge-changed");
            if (bridge) _tray.ShowBalloonTip(7000, "语音桥文件已更新",
                "如果 DSH 未自动重载，请在插件页重新启用语音唤醒桥。", ToolTipIcon.Info);
            Task.Delay(1600).ContinueWith(_ => Ui(() =>
            {
                if (!CanRestart()) return;
                _overlay.ShowNotice("dsh-speakdive " + _updates.CurrentVersion,
                    _engine.UserPaused ? "已更新 · 监听已暂停" :
                    _engine.State == EngineState.Error ? "请检查麦克风和语音模型" :
                    _bridge.IsOnline(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) ? $"说「{_settings.WakeWord}」开始" : "请在 DSH 中重载语音桥", 5200);
            }));
        }
    }

    private void MarkUpdate(string? version)
    {
        _available = version;
        _updatesItem.Text = version == null ? "检查更新…" : "检查更新…   v" + version;
    }

    private void SetAutomaticChecks(bool enabled)
    {
        if (enabled) File.Delete(NoUpdateFlag);
        else File.WriteAllText(NoUpdateFlag, "");
        _autoCheck.Enabled = enabled;
    }

    private bool CanRestart() => !_exiting && !_previewing && !_assistantWorking && !_replySpeaking &&
        !_followUpPending && !_continuous && _preferences == null &&
        _engine.State is not (EngineState.Woken or EngineState.Recognizing or EngineState.Starting);

    private void OpenUpdates()
    {
        if (_updateWindow != null) { _updateWindow.Activate(); return; }
        if (_preferences != null) { _preferences.Activate(); return; }
        _updateWindow = new UpdateWindow(_updates, !File.Exists(NoUpdateFlag), SetAutomaticChecks, MarkUpdate, CanRestart,
            (stage, digest) =>
            {
                if (!CanRestart()) throw new InvalidOperationException("请在语音任务结束并关闭设置后再安装。");
                UpdateInstaller.Handoff(stage, digest, _engine.UserPaused);
                ExitApp();
            });
        _updateWindow.FormClosed += (_, _) => _updateWindow = null;
        _updateWindow.Show();
    }

    private void ShutdownUpdates()
    {
        _autoCheck.Dispose();
        _shutdown.Cancel();
        _shutdown.Dispose();
        _updateWindow?.Close();
    }
}
