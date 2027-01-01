using System.Drawing.Drawing2D;
using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed partial class TrayContext
{
    private CancellationTokenSource? _screenClip;
    private bool _quitAfterSelection;
    private bool ScreenClipBusy => _screenClip != null;
    private void CancelScreenClip() => _screenClip?.Cancel();

    private async void StartScreenClip(bool review = false)
    {
        if (_exiting || ScreenClipBusy) return;
        if (_previewing || _preferences is { UpdateBusy: true } or { Enabled: false } ||
            _libraryWindow is { Busy: true } or { Enabled: false } ||
            Application.OpenForms.Cast<Form>().Any(f => f.Visible && (f.Modal || !f.Enabled)))
        {
            _overlay.ShowNotice("请先完成当前操作", "结束编辑、导入或预览后再框选");
            return;
        }

        using var cancel = new CancellationTokenSource();
        _screenClip = cancel;
        var hidden = new List<Form>();
        var active = Form.ActiveForm;
        bool capsule = _overlay.Visible;
        ScreenClipProgress? progress = null;
        Clip? draft = null;
        string? error = null;
        try
        {
            _overlay.ScreenClipHidden = true;
            _overlay.Hide();
            // Hide only this application's visible windows. Preserve their contents, including edited settings.
            foreach (var form in Application.OpenForms.Cast<Form>().Where(f => f.Visible && f.TopLevel &&
                f.WindowState != FormWindowState.Minimized).ToArray())
            {
                hidden.Add(form);
                form.Hide();
            }
            draft = await ScreenClip.CaptureAsync(cancel.Token, () =>
            {
                progress = new ScreenClipProgress(CancelScreenClip);
                progress.Show();
                Program.EnsureVisible(progress);
            });
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (InvalidOperationException ex) { error = ex.Message; }
        catch (Exception ex)
        {
            Log.Warn("screen selection: " + ex.GetType().Name);
            error = "暂时无法识别选区，请重新框选。";
        }
        finally
        {
            progress?.Dispose();
            _screenClip = null;
            _overlay.ScreenClipHidden = false;
            if (!_exiting)
            {
                // Restore the previously focused window last. A timer may have closed a hidden notification.
                foreach (var form in hidden.OrderBy(f => f == active))
                {
                    if (form.IsDisposed || form.Disposing || form.Visible) continue;
                    try { form.Show(); }
                    catch (Exception e) { Log.Warn("restore after selection: " + e.GetType().Name); }
                }
                if (capsule && !_overlay.IsDisposed && !_overlay.Offscreen) _overlay.Show();
            }
        }
        if (_quitAfterSelection) { _quitAfterSelection = false; ExitApp(); return; }
        if (_exiting || cancel.IsCancellationRequested) return;
        if (error != null) _overlay.ShowNotice(error, "屏幕选区 · 未保存");
        else if (draft != null) ReviewScreenClip(draft, review);
    }
}

internal sealed class ScreenClipProgress : ModernWindow
{
    private readonly System.Windows.Forms.Timer _pulse = new() { Interval = 32 };
    private readonly Action _cancel;
    private readonly LibraryAction _stop;
    private readonly Rectangle _work;
    private bool _stopping;

    internal ScreenClipProgress(Action cancel) : base(headerHeight: 82, captions: false, radius: 15)
    {
        _cancel = cancel;
        _work = Screen.FromPoint(Cursor.Position).WorkingArea;
        SuspendLayout();
        Text = "随手记 · 正在识别选区";
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(_work.Left + _work.Width / 2, _work.Top + _work.Height / 2);
        ClientSize = new(342, 82);
        TopMost = true;
        ShowInTaskbar = false;
        var title = Caption("正在识别选区文字", 10.5f, true);
        title.Location = new(65, 17);
        var caption = Caption("仅在本机处理，不保留原图", 8.8f);
        caption.Location = new(66, 43);
        _stop = new LibraryAction("取消") { Bounds = new(252, 22, 72, 38) };
        _stop.Click += (_, _) => Stop();
        Controls.AddRange([title, caption, _stop]);
        CancelButton = _stop;
        ResumeLayout(true);
        _pulse.Tick += (_, _) => Invalidate(new Rectangle(0, 0, LogicalToDeviceUnits(60), ClientSize.Height));
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Location = new(_work.Left + (_work.Width - Width) / 2, _work.Bottom - Height - LogicalToDeviceUnits(46));
        if (SystemInformation.IsMenuAnimationEnabled && !HC) _pulse.Start();
    }

    private void Stop()
    {
        if (_stopping) return;
        _stopping = true;
        _stop.Enabled = false;
        _stop.Text = "取消中";
        _cancel();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        Stop();
        base.OnFormClosing(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int D(int n) => LogicalToDeviceUnits(n);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var baseRing = new Pen(HC ? Muted : Color.FromArgb(225, 235, 252), D(3));
        using var arc = new Pen(Blue, D(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var bounds = new Rectangle(D(22), D(27), D(28), D(28));
        g.DrawEllipse(baseRing, bounds);
        g.DrawArc(arc, bounds, _pulse.Enabled ? Environment.TickCount64 % 1200 * .3f : -90, 103);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _pulse.Dispose();
        base.Dispose(disposing);
    }
}
