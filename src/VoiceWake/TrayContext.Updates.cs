namespace VoiceWake;

internal sealed partial class TrayContext
{
    private readonly UpdateService _updates = new(AppPaths.Root);
    private readonly ToolStripMenuItem _updatesItem = new("检查更新");
    private readonly System.Windows.Forms.Timer _autoCheck = new() { Interval = 20000 };
    private readonly CancellationTokenSource _shutdown = new();
    private bool? _updateSucceeded;
    private readonly EventWaitHandle _showUpdates = new(false, EventResetMode.AutoReset, Program.UpdateEvent);
    private RegisteredWaitHandle? _updateListener;
    private bool _checking;
    private string? _available;
    private static string NoUpdateFlag => Path.Combine(AppPaths.DataDir, "automatic-updates.off");

    private void InitializeUpdates(string[] args)
    {
        _updatesItem.Click += (_, _) => Ui(OpenUpdates);
        _updateListener = ThreadPool.RegisterWaitForSingleObject(_showUpdates, (_, _) => Ui(OpenUpdates),
            null, Timeout.Infinite, false);
        if (args.Contains("--updates")) Ui(OpenUpdates);
        _tray.BalloonTipClicked += (_, _) => { Ui(OpenUpdates); };
        _autoCheck.Tick += async (_, _) =>
        {
            _autoCheck.Interval = (int)TimeSpan.FromHours(12).TotalMilliseconds;
            if (_checking || _preferences?.UpdateBusy == true || File.Exists(NoUpdateFlag)) return;
            _checking = true;
            try
            {
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                timer.CancelAfter(TimeSpan.FromSeconds(50));
                var plan = await _updates.CheckAsync(timer.Token);
                if (!_exiting && _preferences?.UpdateBusy != true && !File.Exists(NoUpdateFlag) && plan != null && plan.Version != _available)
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
        {
            _updateSucceeded = false;
            _tray.ShowBalloonTip(7000, "更新未完成", "已尝试恢复旧版本。请重新检查更新或查看更新日志。", ToolTipIcon.Warning);
            Ui(OpenUpdates);
        }
        else if (args.Contains("--updated") || args.Contains("--show-ready"))
        {
            if (args.Length == 4 && args[0] == "--updated")
            {
                _updateSucceeded = true;
                Ui(() =>
                {
                    UpdateInstaller.ConfirmStartup(args[3]);
                    OpenUpdates();
                });
                _ = Task.Delay(10000).ContinueWith(_ =>
                    UpdateInstaller.Discard(AppPaths.Root, Path.Combine(AppPaths.Root, "dist", args[3])));
            }
            bool bridge = args.Contains("--bridge-changed");
            if (bridge) _tray.ShowBalloonTip(7000, "语音桥文件已更新",
                "如果 DSH 未自动重载，请在插件页重新启用语音唤醒桥。", ToolTipIcon.Info);
            Task.Delay(1600).ContinueWith(_ => Ui(() =>
            {
                if (RestartBlocker() != null) return;
                _overlay.ShowNotice("dsh-speakdive " + _updates.CurrentVersion,
                    _bridge.Status(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).NeedsReload ? "请在 DSH 中重载语音唤醒桥" :
                    args.Contains("--updated") ? "更新成功 · 已运行新版本" :
                    _engine.UserPaused ? "已更新 · 监听已暂停" :
                    _engine.State == EngineState.Error ? "请检查麦克风和语音模型" :
                    _bridge.IsOnline(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) ? $"说「{_settings.WakeWord}」开始" : "请在 DSH 中重载语音桥", 5200);
            }));
        }
    }

    private void MarkUpdate(string? version)
    {
        _available = version;
        _menu.SetAvailableVersion(version);
    }

    private void SetAutomaticChecks(bool enabled)
    {
        if (enabled) File.Delete(NoUpdateFlag);
        else File.WriteAllText(NoUpdateFlag, "");
        _autoCheck.Enabled = enabled;
    }

    private string? RestartBlocker()
    {
        if (_exiting) return "助手正在退出。";
        if (_meetingPad != null) return "请先结束转写并关闭会议笔记。";
        if (ScreenClipBusy) return "请先完成或取消屏幕收藏。";
        if (_libraryWindow is { Busy: true } or { Enabled: false } || _preferences is { Enabled: false })
            return "请先完成资料编辑、导入或问答，再点击重启并安装。";
        if (_previewing) return "请等悬浮窗预览结束，再点击重启并安装。";
        if (_continuous) return "请先从托盘停止连续对话，再点击重启并安装。";
        if (_desk.Active || _desk.Proposal != null || _dialogue.Active != null || PendingNote)
            return "请先结束边聊边办或完成当前对话，再点击重启并安装。";
        if (_assistantWorking || _desk.Searching || _replySpeaking || _followUpPending ||
            _engine.State is EngineState.Woken or EngineState.Recognizing or EngineState.Starting)
            return "请等语音任务结束或从托盘停止当前任务，再点击重启并安装。";
        return null;
    }

    private void OpenUpdates() => ShowPreferences(updates: true);

    private UpdatePage CreateUpdatePage() =>
        new(_updates, !File.Exists(NoUpdateFlag), SetAutomaticChecks, MarkUpdate, RestartBlocker,
            (stage, digest) =>
            {
                if (RestartBlocker() is string reason) throw new InvalidOperationException(reason);
                UpdateInstaller.Handoff(stage, digest, _engine.UserPaused);
                ExitApp();
            }, _updateSucceeded);

    private void ShutdownUpdates()
    {
        _autoCheck.Dispose();
        _updateListener?.Unregister(null);
        _showUpdates.Dispose();
        _shutdown.Cancel();
        _shutdown.Dispose();
    }
}
