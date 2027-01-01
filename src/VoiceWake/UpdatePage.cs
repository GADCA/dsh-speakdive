using System.Diagnostics;
using System.Net.Http;

namespace VoiceWake;

/// <summary>The tray and notifications lead to this same page. Opening it is read-only.</summary>
internal sealed class UpdatePage : Panel
{
    private readonly UpdateService _service;
    private readonly Func<string?> _blocked;
    private readonly Action<string, string> _handoff;
    private readonly Action<string?> _onCheck;
    private readonly Label _title = SettingsForm.Caption("准备检查更新", 12, true);
    private readonly Label _detail = SettingsForm.Caption("连接 GitHub 正式版…", 9);
    private readonly Label _last = SettingsForm.Caption("", 9);
    private readonly Label _icon = new() { TextAlign = ContentAlignment.MiddleCenter, Font = new("Segoe Fluent Icons", 19) };
    private readonly Button _action = SettingsForm.MakeButton("检查更新", 0, true);
    private readonly LinkLabel _refresh = new() { Text = "重新检查", AutoSize = true, Visible = false,
        Location = new Point(399, 20), LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = Color.FromArgb(21, 97, 204) };
    private readonly ProgressBar _progress = new() { Maximum = 1000, AccessibleName = "下载进度" };
    private readonly CancellationTokenSource _lifetime = new();
    private UpdatePlan? _plan;
    private string? _stage, _digest;
    private bool _busy, _sent;
    private int _attempt;

    private static readonly Color Blue = Color.FromArgb(21, 97, 204);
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
        Bounds = new Rectangle(24, 65, 480, 318);
        var card = new Panel { Bounds = new Rectangle(0, 0, 480, 164), BackColor = Color.FromArgb(241, 247, 255) };
        SettingsForm.RoundCorners(card, 11);
        _icon.Bounds = new Rectangle(10, 11, 48, 42);
        _title.Location = new Point(59, 17);
        _detail.AutoSize = false;
        _detail.SetBounds(60, 50, 407, 52);
        _progress.SetBounds(63, 99, 394, 5);
        _action.SetBounds(319, 114, 140, 35);
        _action.Cursor = Cursors.Hand;
        _action.Click += async (_, _) => await RunAsync();
        var local = SettingsForm.Caption("当前版本  " + CurrentVersion, 9.5f, true);
        local.Location = new Point(60, 122);
        _refresh.LinkClicked += (_, _) =>
        {
            if (_busy || _stage != null) return;
            _plan = null;
            CheckOnOpen();
        };
        card.Controls.AddRange([_icon, _title, _detail, _progress, local, _action, _refresh]);

        var heading = SettingsForm.Caption("自动检查更新", 10, true);
        heading.Location = new Point(0, 182);
        var help = SettingsForm.Caption("启动后及每 12 小时检查一次。开关立即生效。", 9);
        help.Location = new Point(0, 209);
        var check = new SettingsForm.Switch
        {
            Bounds = new Rectangle(432, 191, 48, 28), Checked = automatic,
            AccessibleName = "自动检查更新", Cursor = Cursors.Hand
        };
        check.Click += (_, _) =>
        {
            try { toggle(check.Checked); }
            catch
            {
                check.Checked = !check.Checked;
                MessageBox.Show(this, "无法保存设置，请检查数据目录权限。", "软件更新");
            }
        };
        var line = new Panel { Bounds = new Rectangle(0, 247, 480, 1), BackColor = Color.FromArgb(231, 236, 243) };
        _last.Location = new Point(0, 266);
        _last.Text = updateSucceeded switch
        {
            true => "已更新至 " + CurrentVersion,
            false => "上次安装未完成，仍在使用 " + CurrentVersion,
            null => "尚未检查"
        };
        var notes = new LinkLabel
        {
            Text = "版本记录  ↗", AutoSize = true, Location = new Point(398, 266),
            LinkColor = Blue, LinkBehavior = LinkBehavior.HoverUnderline
        };
        notes.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://github.com/GADCA/dsh-speakdive/releases") { UseShellExecute = true }); }
            catch { MessageBox.Show(this, "无法打开系统浏览器，请检查默认浏览器设置。", "版本记录"); }
        };
        Controls.AddRange([card, heading, help, check, line, _last, notes]);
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
                Status("\uE895", "正在检查更新", "正在连接 GitHub，核对正式版本。");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(50));
                _plan = await _service.CheckAsync(timeout.Token);
                token.ThrowIfCancellationRequested();
                _onCheck(_plan?.Version);
                _last.Text = $"上次检查   {DateTime.Now:MM-dd HH:mm}" +
                    (_updateSucceeded == false ? "    ·    上次安装未完成" : "");
                if (_plan == null && _updateSucceeded == true)
                    Status("\uE73E", "更新成功", $"已安装 {CurrentVersion}，当前为最新正式版。", Color.FromArgb(11, 130, 101));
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
            _lifetime.Cancel();
            if (!_busy) DiscardStage();
            _lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
