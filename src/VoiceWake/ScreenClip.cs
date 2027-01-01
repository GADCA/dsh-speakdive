using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VoiceWake;

/// <summary>Selection is live, with no backing screenshot. Only a completed left drag is eligible for OCR.</summary>
internal static class ScreenClip
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    internal static Task<Clip?> CaptureAsync(CancellationToken ct) => CaptureAsync(ct, null);

    internal static async Task<Clip?> CaptureAsync(CancellationToken ct, Action? captured)
    {
        ct.ThrowIfCancellationRequested();
        var screens = Screen.AllScreens.Select(s => s.Bounds).ToArray();
        Rectangle? area;
        using (var picker = new ScreenClipPicker(screens))
            area = await picker.SelectAsync(ct);
        if (area == null) return null;

        // The forms have all been destroyed. Wait for the compositor to retire the dimmer and hint.
        ct.ThrowIfCancellationRequested();
        if (DwmFlush() < 0 || !screens.SequenceEqual(Screen.AllScreens.Select(s => s.Bounds)))
            throw new InvalidOperationException("显示区域已变化，请重新框选。");
        return await ExtractAsync(area, screens,
            (g, source, target) => g.CopyFromScreen(source.Location, target, source.Size, CopyPixelOperation.SourceCopy),
            (pixels, token) =>
            {
                captured?.Invoke(); // A progress window must never become part of the selected image.
                return ClipImport.FromImageAsync(pixels, token);
            }, ct);
    }

    internal static Rectangle Between(Point a, Point b) => Rectangle.FromLTRB(
        Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);

    internal static string? Problem(Rectangle area) =>
        area.Width < 8 || area.Height < 8 ? "选区太小，请拖动选择文字区域" :
        area.Width > 10000 || area.Height > 10000 || (long)area.Width * area.Height > 20000000
            ? "选区太大，请缩小范围" : null;

    // Keep the only operation that reads pixels injectable. Tests supply painted rectangles, never a desktop DC.
    internal static async Task<Clip?> ExtractAsync(Rectangle? selection, Rectangle[] screens,
        Action<Graphics, Rectangle, Point> read, Func<Bitmap, CancellationToken, Task<Clip>> recognize,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (selection is not { } area) return null;
        if (Problem(area) is { } error) throw new InvalidOperationException(error);
        var parts = screens.Select(bounds => Rectangle.Intersect(area, bounds))
            .Where(r => r.Width > 0 && r.Height > 0).Distinct().ToArray();
        if (parts.Length == 0) return null;
        Task<Clip> pending;
        try
        {
            using var pixels = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
            using (var graphics = Graphics.FromImage(pixels))
            {
                graphics.Clear(Color.White); // Blank space between non-aligned displays contains no pixels.
                foreach (var part in parts)
                {
                    ct.ThrowIfCancellationRequested();
                    read(graphics, part, new(part.Left - area.Left, part.Top - area.Top));
                }
            }
            ct.ThrowIfCancellationRequested();
            // ClipImport takes a copy synchronously, so the original can be released before OCR completes.
            pending = recognize(pixels, ct);
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException or ExternalException)
        { throw new InvalidOperationException("无法读取选区。请检查内容是否受保护，或换个区域重试。"); }
        var draft = await pending.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return draft with { Source = "图片", Origin = "屏幕选区" };
    }
}

/// <summary>PerMonitorV2 supplies physical coordinates for both PointToScreen and Screen.Bounds.</summary>
internal sealed class ScreenClipPicker : IDisposable
{
    private readonly TaskCompletionSource<Rectangle?> _selected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Shade[] _shades;
    private Shade? _drag;
    private Point _anchor;
    private Rectangle? _area;

    internal ScreenClipPicker(Rectangle[] screens) => _shades = screens.Select(r => new Shade(this, r)).ToArray();

    internal async Task<Rectangle?> SelectAsync(CancellationToken ct)
    {
        using var registration = ct.Register(() => _selected.TrySetCanceled(ct));
        ct.ThrowIfCancellationRequested();
        if (_shades.Length == 0) return null;
        foreach (var shade in _shades) shade.Open();
        (_shades.FirstOrDefault(s => s.Desktop.Contains(Cursor.Position)) ?? _shades[0]).Activate();
        return await _selected.Task;
    }

    private void Cancel() => _selected.TrySetResult(null);

    private void Begin(Shade shade, Point at)
    {
        if (_drag != null || _selected.Task.IsCompleted) return;
        _anchor = at;
        if (!shade.Desktop.Contains(_anchor)) return;
        _drag = shade;
        shade.Capture = true;
        if (!shade.Capture) { Cancel(); return; }
        Update(_anchor);
    }

    private void Update(Point cursor)
    {
        var next = ScreenClip.Between(_anchor, cursor);
        if (next == _area) return;
        _area = next;
        foreach (var shade in _shades) shade.Display(next, cursor, null);
    }

    private void Finish(Point end)
    {
        if (_drag == null || _selected.Task.IsCompleted) return;
        var area = ScreenClip.Between(_anchor, end);
        _drag = null;
        if (ScreenClip.Problem(area) is { } message)
        {
            _area = null;
            foreach (var shade in _shades) shade.Display(null, end, message);
            return;
        }
        if (_shades.Any(s => s.Desktop.Contains(end))) _selected.TrySetResult(area);
        else Cancel();
    }

    public void Dispose()
    {
        Cancel();
        _drag = null;
        foreach (var shade in _shades) shade.Dispose();
    }

    // The dimmer receives all mouse events. A separate click-through window keeps the frame and type crisp.
    private sealed class Shade : Form
    {
        private readonly ScreenClipPicker _picker;
        internal Rectangle Desktop { get; }
        private readonly ScreenClipFrame _frame;
        private Rectangle _cutout;
        protected override bool ShowWithoutActivation => true;

        internal Shade(ScreenClipPicker picker, Rectangle desktop)
        {
            _picker = picker;
            Desktop = desktop;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Cursor = Cursors.Cross;
            BackColor = Color.FromArgb(8, 24, 49);
            Opacity = .33;
            Text = "框选要收藏的文字，按 Esc 取消";
            Bounds = desktop;
            _frame = new ScreenClipFrame(desktop);
        }

        internal void Open()
        {
            Show();
            Bounds = Desktop;
            _frame.Show(this);
            _frame.Bounds = Desktop;
            Display(null, default, null);
        }

        internal void Display(Rectangle? area, Point cursor, string? message)
        {
            var cutout = area.HasValue ? Rectangle.Intersect(area.Value, Desktop) : Rectangle.Empty;
            if (_cutout != cutout)
            {
                _cutout = cutout;
                if (cutout.Width <= 0 || cutout.Height <= 0) Region = null;
                else
                {
                    cutout.Offset(-Desktop.Left, -Desktop.Top);
                    var dimmed = new Region(ClientRectangle);
                    dimmed.Exclude(cutout);
                    Region = dimmed;
                }
            }
            _frame.Display(area, cursor, message);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) _picker.Cancel();
            else if (e.Button == MouseButtons.Left) _picker.Begin(this, PointToScreen(e.Location));
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_picker._drag == this) _picker.Update(PointToScreen(e.Location));
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            // Use the release event, never a later cursor position sampled after the drag.
            if (e.Button == MouseButtons.Left && _picker._drag == this) _picker.Finish(PointToScreen(e.Location));
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && _picker._drag == this) _picker.Cancel();
            base.OnMouseCaptureChanged(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { _picker.Cancel(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            // Changing displays or switching apps invalidates the user's selection.
            if (m.Msg == 0x007E || m.Msg == 0x001C && m.WParam == 0) _picker.Cancel();
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _picker.Cancel();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _frame?.Dispose();
            base.Dispose(disposing);
        }
    }
}
