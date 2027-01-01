using System.Diagnostics;
using System.Net.Http;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

/// <summary>The tray and notifications lead to this same page. Opening it is read-only.</summary>
internal sealed class UpdatePage : Panel
{
    private readonly UpdateService _service;
    private readonly Func<string?> _blocked;
    private readonly Action<string, string> _handoff;
    private readonly Action<string?> _onCheck;
    private readonly Label _title = Caption("准备检查更新", 12, true);
    private readonly Label _detail = Caption("连接 GitHub 正式版…", 9);
    private readonly Label _last = Caption("", 9);
    private readonly Label _bridgeInfo = Caption("", 8.7f);
    private readonly Label _bridgeState = Caption("", 9, true);
    private readonly System.Windows.Forms.Timer _bridgeTimer = new() { Interval = 2500 };
    private readonly Label _icon = new() { TextAlign = ContentAlignment.MiddleCenter, Font = new("Segoe Fluent Icons", 19) };
    private readonly Button _action = new SettingsButton("检查更新", true);
    private readonly LinkLabel _refresh = new() { Text = "重新检查", AutoSize = true, Visible = false,
        Location = new Point(398, 20), LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = Blue };
    private readonly ProgressBar _progress = new() { Maximum = 1000, AccessibleName = "下载进度" };
    private readonly CancellationTokenSource _lifetime = new();
    private UpdatePlan? _plan;
    private string? _stage, _digest;
    private bool _busy, _sent;
    private int _attempt;

    internal SettingSwitch AutoCheck { get; }
    internal string CurrentVersion => _service.CurrentVersion;
    internal Func<bool> HasUnsavedSettings { get; set; } = () => false;
    internal bool Checking => _busy;
    internal event Action? ActivityChanged;
    private readonly bool? _updateSucceeded;

    internal UpdatePage(UpdateService service, bool automatic, Action<bool> toggle, Action<string?> onCheck,
        Func<string?> blocked, Action<string, string> handoff, bool? updateSucceeded = null)
    {
        _service = service;
        _onCheck = onCheck;
        _blocked = blocked;
        _handoff = handoff;
        _updateSucceeded = updateSucceeded;
        Bounds = new Rectangle(26, 60, ContentWidth, 338);
        var card = new SettingsGroup { Bounds = new Rectangle(0, 0, ContentWidth, 172) };
        _icon.Bounds = new Rectangle(12, 9, 38, 40);
        _title.Location = new Point(51, 16);
        _detail.AutoSize = false;
        _detail.AutoEllipsis = true;
        _detail.SetBounds(16, 54, ContentWidth - 32, 52);
        _progress.SetBounds(18, 108, ContentWidth - 36, 5);
        _action.SetBounds(ContentWidth - 141, 124, 124, 32);
        _action.Click += async (_, _) => await RunAsync();
        var local = Caption("当前版本  " + CurrentVersion, 9.5f);
        local.ForeColor = Ink;
        local.Location = new Point(16, 130);
        _refresh.LinkClicked += (_, _) =>
        {
            if (_busy || _stage != null) return;
            _plan = null;
            CheckOnOpen();
        };
        card.Controls.AddRange([_icon, _title, _detail, _progress, local, _action, _refresh]);

        var options = new SettingsGroup { Bounds = new Rectangle(0, 182, ContentWidth, 153) };
        AutoCheck = Toggle(automatic);
        Row(options, 0, "自动检查更新", "启动后及每 12 小时检查一次。此开关立即生效。", AutoCheck);
        AutoCheck.Click += (_, _) =>
        {
            try { toggle(AutoCheck.Checked); }
            catch
            {
                AutoCheck.Checked = !AutoCheck.Checked;
                MessageBox.Show(this, "无法保存设置，请检查数据目录权限。", "软件更新");
            }
        };
        var separator = new Panel { Bounds = new(16, RowHeight, ContentWidth - 32, 1), BackColor = Line };
        var bridge = Caption("DSH 语音桥", 9.7f);
        bridge.ForeColor = Ink;
        bridge.Location = new Point(14, 72);
        _bridgeInfo.Location = new Point(14, 94);
        _bridgeState.AutoSize = false;
        _bridgeState.TextAlign = ContentAlignment.MiddleRight;
        _bridgeState.SetBounds(ContentWidth - 170, 70, 154, 22);
        var divider = new Panel { Bounds = new(16, 121, ContentWidth - 32, 1), BackColor = Line };
        _last.Location = new Point(14, 128);
        _last.Text = updateSucceeded switch
        {
            true => "已更新至 " + CurrentVersion,
            false => "上次安装未完成，仍在使用 " + CurrentVersion,
            null => "尚未检查"
        };
        var notes = new LinkLabel
        {
            Text = "版本记录  ↗", AutoSize = true, Location = new Point(398, 128),
            LinkColor = Blue, LinkBehavior = LinkBehavior.HoverUnderline
        };
        notes.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://github.com/GADCA/dsh-speakdive/releases") { UseShellExecute = true }); }
            catch { MessageBox.Show(this, "无法打开系统浏览器，请检查默认浏览器设置。", "版本记录"); }
        };
        options.Controls.AddRange([separator, bridge, _bridgeState, _bridgeInfo, divider, _last, notes]);
        Controls.AddRange([card, options]);
        _bridgeTimer.Tick += (_, _) => RefreshBridge();
        VisibleChanged += (_, _) =>
        {
            if (IsDisposed || Disposing) return;
            _bridgeTimer.Enabled = Visible;
            if (Visible) RefreshBridge();
        };
    }

    internal void RefreshBridge()
    {
        var status = BridgeClient.ReadStatus(Path.Combine(AppPaths.DataDir, "voice-bridge"),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _bridgeState.ForeColor = HC ? Ink : status.NeedsReload ? Color.FromArgb(159, 87, 16) :
            status.Online ? Color.FromArgb(11, 130, 101) : Muted;
        _bridgeState.Text = !status.Online ? "未连接" : status.NeedsReload ? "待重载" : $"已连接   {status.Release}";
        _bridgeInfo.Text = !status.Online ? "启动 DSH，并确认已启用「语音唤醒桥」。" :
            status.NeedsReload ? $"请在 DSH 重新启用「语音唤醒桥」，加载 {BridgeClient.RequiredVersion} 或更新版。" :
            status.Duplex ? "快速问答、电脑操作和边聊边办均已连接。" : "普通任务已连接，边聊边办暂不可用。";
    }

    // Repeated clicks from outside the page must never act as consent to install.
    internal async void CheckOnOpen()
    {
        if (!_busy && _plan == null && !IsDisposed) await RunAsync();
    }

    private void Status(string icon, string title, string detail, Color? color = null)
    {
        _icon.Text = icon;
        _icon.ForeColor = color ?? Blue;
        _title.Text = title;
        _detail.Text = detail;
    }

    private static string SizeText(long bytes) => bytes >= 1048576
        ? $"{bytes / 1048576d:0.##} MB" : $"{Math.Ceiling(bytes / 1024d)} KB";

    private async Task RunAsync()
    {
        if (_busy || IsDisposed) return;
        _busy = true;
        ActivityChanged?.Invoke();
        _refresh.Visible = false;
        _action.Enabled = false;
        _progress.Visible = true;
        _progress.Style = ProgressBarStyle.Marquee;
        int attempt = ++_attempt;
        var token = _lifetime.Token;
        bool checking = _plan == null;
        try
        {
            if (checking)
            {
                _action.Text = "检查中…";
                Status("\uE895", "正在检查更新", "正在连接 GitHub，核对最新正式版。");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(50));
                _plan = await _service.CheckAsync(timeout.Token);
                token.ThrowIfCancellationRequested();
                _onCheck(_plan?.Version);
                _last.Text = $"上次检查   {DateTime.Now:MM-dd HH:mm}" +
                    (_updateSucceeded == false ? "    ·    上次安装未完成" : "");
                if (_plan == null && _updateSucceeded == true)
                    Status("\uE73E", "更新成功", $"已安装 {CurrentVersion}，当前为最新正式版。", Color.FromArgb(24, 130, 97));
                else if (_plan == null)
                    Status("\uE73E", "已是最新版本", "已与 GitHub 最新正式版核对。", Color.FromArgb(11, 130, 101));
                else
                    Status("\uE896", $"可用更新  {_plan.Version}",
                        $"需要更新 {_plan.ChangedFiles} 个文件，增量下载约 {SizeText(_plan.DownloadBytes)}。\n" +
                        (_plan.BridgeChanged ? "包含语音桥文件。保留模型、个人设置和历史记录。" : "保留模型、个人设置和历史记录。"));
                _action.Text = _plan == null ? "重新检查" : "更新并重启";
                return;
            }
            if (_stage == null)
            {
                _action.Text = "正在下载";
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = 0;
                Status("\uE896", "正在准备更新", "正在核对本地文件…");
                var plan = _plan!;
                bool Downloading() => !IsDisposed && !token.IsCancellationRequested && _stage == null && _busy && _attempt == attempt;
                var progress = new Progress<string>(s => { if (Downloading()) _detail.Text = s; });
                var bytes = new Progress<long>(n =>
                {
                    if (!Downloading()) return;
                    _progress.Value = (int)Math.Clamp(n * 1000 / Math.Max(plan.DownloadBytes, 1), 0, 1000);
                    _title.Text = $"下载 {plan.Version}    {_progress.Value / 10}%";
                });
                _stage = await _service.StageAsync(plan, progress, token, bytes);
                token.ThrowIfCancellationRequested();
                _action.Text = "正在验证";
                _progress.Value = 1000;
                Status("\uE72E", "正在验证新版", "文件已下载，正在运行客户端自检。");
                _digest = await Task.Run(() => UpdateInstaller.Prepare(_stage), token);
                token.ThrowIfCancellationRequested();
            }
            string? reason = HasUnsavedSettings() ? "请先保存修改的设置，然后再点击重启并安装。" : _blocked();
            if (reason != null)
            {
                Status("\uE823", "已下载，等待重启", reason);
                _action.Text = "重启并安装";
                return;
            }
            _action.Text = "正在重启";
            Status("\uE777", "正在重启助手", "安装完成后，托盘会显示新版本。");
            Refresh();
            _sent = true;
            try { _handoff(_stage, _digest!); }
            catch { _sent = false; throw; }
        }
        catch (Exception e)
        {
            if (token.IsCancellationRequested) return;
            Log.Warn("update " + (checking ? "check" : "install") + ": " + e.GetType().Name);
            string message = e switch
            {
                OperationCanceledException => "连接 GitHub 超时，请检查网络后重试。",
                HttpRequestException => "连接 GitHub 失败，请检查网络后重试。当前版本仍可使用。",
                InvalidDataException or InvalidOperationException => e.Message,
                UnauthorizedAccessException => "无法写入安装目录，请检查目录权限后重试。",
                IOException when e.Message.StartsWith("新版") => e.Message,
                _ => "请检查磁盘空间、文件占用及安装目录权限后重试。"
            };
            Status("\uE7BA", checking ? "暂时无法检查更新" : "本次更新未安装", message, Color.FromArgb(182, 83, 23));
            _action.Text = "重新检查";
            _plan = null;
            DiscardStage();
        }
        finally
        {
            _busy = false;
            if (!token.IsCancellationRequested && !IsDisposed)
            {
                _progress.Visible = false;
                _action.Enabled = true;
                _refresh.Visible = _plan != null && _stage == null;
                ActivityChanged?.Invoke();
            }
            else DiscardStage();
        }
    }

    private void DiscardStage()
    {
        if (_stage == null || _sent) return;
        UpdateInstaller.Discard(AppPaths.Root, _stage);
        _stage = _digest = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_lifetime.IsCancellationRequested)
        {
            _bridgeTimer.Dispose();
            _lifetime.Cancel();
            if (!_busy) DiscardStage();
            _lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
