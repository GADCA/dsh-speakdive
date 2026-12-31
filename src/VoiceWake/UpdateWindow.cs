namespace VoiceWake;

/// <summary>A check is read-only. Only an explicit click can download and switch releases.</summary>
internal sealed class UpdateWindow : Form
{
    private readonly UpdateService _service;
    private readonly Action<string?> _onCheck;
    private readonly Func<bool> _canRestart;
    private readonly Action<string, string> _handoff;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Label _title = new() { Text = "正在检查更新", AutoEllipsis = true };
    private readonly Label _detail = new() { Text = "正在连接 GitHub…", AutoEllipsis = true };
    private readonly Button _action = new() { Text = "检查更新", Enabled = false };
    private readonly Button _close = new() { Text = "关闭", DialogResult = DialogResult.Cancel };
    private readonly ProgressBar _bar = new() { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 32 };
    private UpdatePlan? _plan;
    private string? _stage;
    private string? _digest;
    private bool _busy, _sent;
    private static readonly Color Blue = Color.FromArgb(21, 97, 204);
    private static readonly Color Muted = Color.FromArgb(76, 98, 128);

    internal UpdateWindow(UpdateService service, bool automatic, Action<bool> toggle, Action<string?> onCheck,
        Func<bool> canRestart, Action<string, string> handoff)
    {
        _service = service;
        _onCheck = onCheck;
        _canRestart = canRestart;
        _handoff = handoff;
        Text = "软件更新 · dsh-speakdive";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        ForeColor = Color.FromArgb(20, 42, 73);
        BackColor = Color.White;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(465, 289);
        var version = new Label { Text = "dsh-speakdive    /    当前版本 " + service.CurrentVersion, ForeColor = Blue };
        version.SetBounds(26, 21, 412, 25);
        _title.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        _title.SetBounds(24, 52, 415, 36);
        _detail.ForeColor = Muted;
        _detail.SetBounds(26, 98, 414, 64);
        _bar.SetBounds(27, 160, 409, 5);
        var check = new CheckBox { Text = "启动后及每 12 小时自动检查更新", Checked = automatic, AutoSize = true };
        check.Location = new Point(24, 182);
        check.Click += (_, _) =>
        {
            try { toggle(check.Checked); }
            catch { check.Checked = !check.Checked; MessageBox.Show(this, "无法保存设置，请检查数据目录权限。", Text); }
        };
        var footer = new Panel { BackColor = Color.FromArgb(245, 248, 253), Dock = DockStyle.Bottom, Height = 68 };
        _action.SetBounds(285, 15, 153, 37);
        _close.SetBounds(178, 15, 96, 37);
        foreach (var button in new[] { _action, _close })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Cursor = Cursors.Hand;
        }
        _action.BackColor = Blue;
        _action.ForeColor = Color.White;
        _close.BackColor = Color.White;
        _close.Click += (_, _) => Close();
        _action.Click += async (_, _) => await RunAsync();
        CancelButton = _close;
        footer.Controls.AddRange(new Control[] { _close, _action });
        Controls.AddRange(new Control[] { version, _title, _detail, _bar, check, footer });
        Shown += async (_, _) => await RunAsync();
    }

    private static string DownloadSize(long bytes) => bytes >= 1048576 ? $"{bytes / 1048576d:0.##} MB" : $"{Math.Max(1, Math.Ceiling(bytes / 1024d)):0} KB";

    private async Task RunAsync()
    {
        if (_busy) return;
        _busy = true;
        _action.Enabled = false;
        _close.Text = "取消";
        _bar.Visible = true;
        var token = _lifetime.Token;
        bool installing = _plan != null;
        try
        {
            if (_plan == null)
            {
                _title.Text = "正在检查更新";
                _detail.Text = "正在连接 GitHub…";
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(50));
                _plan = await _service.CheckAsync(timeout.Token);
                if (token.IsCancellationRequested) return;
                _onCheck(_plan?.Version);
                _title.Text = _plan == null ? "当前已是最新版本" : $"发现新版 {_plan.Version}";
                _detail.Text = _plan == null
                    ? "已核对 GitHub 的正式发布版。下次有新版本时，托盘会提醒你。"
                    : $"有 {_plan.ChangedFiles} 个文件需要更新，下载约 {DownloadSize(_plan.DownloadBytes)}。\n保留模型、设置和历史记录。" +
                       (_plan.BridgeChanged ? "语音桥更新后可能需要重载 DSH 插件。" : "");
                _action.Text = _plan == null ? "重新检查" : "更新并重启";
                return;
            }
            if (_stage == null)
            {
                _title.Text = "正在准备更新";
                var progress = new Progress<string>(s => { if (!IsDisposed && _stage == null && _busy) _detail.Text = s; });
                _stage = await _service.StageAsync(_plan, progress, token);
                token.ThrowIfCancellationRequested();
                _detail.Text = "正在验证程序能否启动…";
                _digest = await Task.Run(() => UpdateInstaller.Prepare(_stage), token);
                token.ThrowIfCancellationRequested();
            }
            if (!_canRestart())
            {
                _title.Text = "已下载，等待重启";
                _detail.Text = "请结束当前语音任务并关闭设置窗口，再点击重启。";
                _action.Text = "重启并安装";
                return;
            }
            _sent = true;
            try { _handoff(_stage, _digest!); }
            catch { _sent = false; throw; }
        }
        catch (Exception e)
        {
            if (token.IsCancellationRequested) return;
            Log.Warn("update: " + e.GetType().Name);
            _title.Text = installing ? "本次更新未安装" : "暂时无法检查更新";
            _detail.Text = e switch
            {
                OperationCanceledException or System.Net.Http.HttpRequestException => "连接 GitHub 失败，请检查网络后重试。当前版本可以继续使用。",
                InvalidDataException or InvalidOperationException => e.Message,
                _ => "请检查磁盘空间、文件占用和安装目录权限后重试。"
            };
            _action.Text = "重新检查";
            _plan = null;
            DiscardStage();
        }
        finally
        {
            _busy = false;
            if (!token.IsCancellationRequested)
            {
                _bar.Visible = false;
                _action.Enabled = true;
                _close.Text = "关闭";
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

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _lifetime.Cancel();
        if (!_busy) DiscardStage();
        base.OnFormClosed(e);
    }
}
