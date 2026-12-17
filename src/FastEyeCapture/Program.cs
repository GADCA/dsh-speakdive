using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace FastEyeCapture;

internal static class Program
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr hWnd, bool altTab);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    private static void ClickAt(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(30);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); // left down
        Thread.Sleep(20);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); // left up
    }

    private static string Arg(string[] args, string name, string fallback)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    private static int ArgInt(string[] args, string name, int fallback)
    {
        return int.TryParse(Arg(args, name, ""), out int n) ? n : fallback;
    }

    private sealed record WinInfo(IntPtr Handle, string Title, string Process, string NormTitle, string NormProcess, bool Minimized);

    private static string NormWindowText(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c);
        return sb.ToString();
    }

    private static int LongestCommonSubstring(string a, string b)
    {
        int best = 0;
        var prev = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            var cur = new int[b.Length + 1];
            for (int j = 1; j <= b.Length; j++)
            {
                if (a[i - 1] == b[j - 1]) { cur[j] = prev[j - 1] + 1; if (cur[j] > best) best = cur[j]; }
            }
            prev = cur;
        }
        return best;
    }

    private static List<WinInfo> ListWindows()
    {
        var list = new List<WinInfo>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            int len = GetWindowTextLength(hWnd);
            if (len == 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            var title = sb.ToString().Trim();
            if (title.Length == 0) return true;
            GetWindowThreadProcessId(hWnd, out int pid);
            string proc = "";
            try { using var p = Process.GetProcessById(pid); proc = p.ProcessName; } catch { }
            if (proc.Equals("FastEyeCapture", StringComparison.OrdinalIgnoreCase)) return true;
            list.Add(new WinInfo(hWnd, title, proc, NormWindowText(title), NormWindowText(proc), IsIconic(hWnd)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static double WindowScore(string query, WinInfo w)
    {
        string q = NormWindowText(query);
        if (q.Length == 0) return 0;
        double best = 0;
        foreach (var c in new[] { w.NormTitle, w.NormProcess })
        {
            if (c.Length == 0) continue;
            if (c == q) best = Math.Max(best, 1.0);
            else if (c.Contains(q) || q.Contains(c))
                best = Math.Max(best, 0.75 + 0.2 * Math.Min(q.Length, c.Length) / (double)Math.Max(q.Length, c.Length));
            else
            {
                int l = LongestCommonSubstring(q, c);
                if (l >= 4) best = Math.Max(best, 0.45 + 0.35 * l / q.Length);
            }
        }
        return best;
    }

    private static int WindowCommand(string action, string query)
    {
        if (action.Equals("minimize-foreground", StringComparison.OrdinalIgnoreCase))
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) { Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = "no foreground window" })); return 1; }
            var sb = new StringBuilder(512);
            GetWindowText(fg, sb, sb.Capacity);
            GetWindowThreadProcessId(fg, out int fgPid);
            string proc = "";
            try { using var p = Process.GetProcessById(fgPid); proc = p.ProcessName; } catch { }
            string title = sb.ToString();
            ShowWindow(fg, 6);
            Console.WriteLine(JsonSerializer.Serialize(new { ok = true, action, title, processName = proc, minimizedAfter = IsIconic(fg) }));
            return 0;
        }
        var windows = ListWindows();
        var ranked = windows.Select(w => (w, score: WindowScore(query, w))).OrderByDescending(x => x.score).ThenBy(x => x.w.Minimized).ToList();
        var top = ranked.FirstOrDefault();
        if (top.w == null || top.score < 0.45)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = false, error = "window not found", action, query,
                candidates = ranked.Take(4).Select(x => new { title = x.w.Title, processName = x.w.Process, score = Math.Round(x.score, 3) }).ToArray(),
            }));
            return 1;
        }
        var win = top.w;
        if (action.Equals("find", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = true, action, query, title = win.Title, processName = win.Process,
                score = Math.Round(top.score, 3), minimized = win.Minimized,
            }));
            return 0;
        }
        int cmd = action.ToLowerInvariant() switch { "minimize" => 6, "maximize" => 3, "activate" => 9, "restore" => 9, _ => -1 };
        if (cmd < 0)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = "unknown window action", action }));
            return 1;
        }
        if (action.Equals("activate", StringComparison.OrdinalIgnoreCase) || action.Equals("restore", StringComparison.OrdinalIgnoreCase))
        {
            ShowWindow(win.Handle, 9); // SW_RESTORE if minimized
            if (action.Equals("activate", StringComparison.OrdinalIgnoreCase))
            {
                SetForegroundWindow(win.Handle);
                SwitchToThisWindow(win.Handle, true);
            }
        }
        else ShowWindow(win.Handle, cmd);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            ok = true, action, query, handle = win.Handle.ToInt64(), title = win.Title, processName = win.Process,
            score = Math.Round(top.score, 3), minimizedBefore = win.Minimized, minimizedAfter = IsIconic(win.Handle),
        }));
        return 0;
    }

    private static int ImageDiff(string a, string b)
    {
        try
        {
            using var ia = new Bitmap(a);
            using var ib = new Bitmap(b);
            if (ia.Width != ib.Width || ia.Height != ib.Height)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = "dimension mismatch" }));
                return 1;
            }
            int step = 4, total = 0, diff = 0;
            for (int y = 0; y < ia.Height; y += step)
            for (int x = 0; x < ia.Width; x += step)
            {
                var p = ia.GetPixel(x, y);
                var q = ib.GetPixel(x, y);
                int d = Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B);
                if (d > 45) diff++;
                total++;
            }
            double pct = total > 0 ? 100.0 * diff / total : 0;
            Console.WriteLine(JsonSerializer.Serialize(new { ok = true, changedPct = Math.Round(pct, 2), sampled = total }));
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = e.Message }));
            return 1;
        }
    }

    private static int Main(string[] args)
    {
        int di = Array.IndexOf(args, "--image-diff");
        if (di >= 0 && di + 2 < args.Length) return ImageDiff(args[di + 1], args[di + 2]);
        int wai = Array.IndexOf(args, "--window-action");
        if (wai >= 0 && wai + 1 < args.Length) return WindowCommand(args[wai + 1], Arg(args, "--query", ""));
        if (Array.IndexOf(args, "--window-list") >= 0)
        {
            Console.WriteLine(JsonSerializer.Serialize(ListWindows().Select(w => new { title = w.Title, processName = w.Process, minimized = w.Minimized })));
            return 0;
        }

        int ci = Array.IndexOf(args, "--click");
        if (ci >= 0 && ci + 2 < args.Length && int.TryParse(args[ci + 1], out int clickX) && int.TryParse(args[ci + 2], out int clickY))
        {
            ClickAt(clickX, clickY);
            Console.WriteLine($"fast-eye click sent x={clickX} y={clickY}");
            return 0;
        }

        string outFile = Arg(args, "--out", Path.Combine(AppContext.BaseDirectory, "fast-eye-latest.jpg"));
        int interval = Math.Max(20, ArgInt(args, "--interval", 100));
        int duration = Math.Max(500, ArgInt(args, "--duration", 12000));
        int width = Math.Max(160, ArgInt(args, "--width", 1280));
        int height = Math.Max(90, ArgInt(args, "--height", 720));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        bool allScreens = Array.IndexOf(args, "--all-screens") >= 0;
        if (allScreens)
        {
            var screens = Screen.AllScreens;
            if (screens.Length > 0)
            {
                int minX = screens.Min(s => s.Bounds.Left);
                int minY = screens.Min(s => s.Bounds.Top);
                int maxX = screens.Max(s => s.Bounds.Right);
                int maxY = screens.Max(s => s.Bounds.Bottom);
                bounds = new Rectangle(minX, minY, maxX - minX, maxY - minY);
            }
        }
        try
        {
            File.WriteAllText(outFile + ".meta",
                "{\"screenX\":" + bounds.X + ",\"screenY\":" + bounds.Y +
                ",\"screenWidth\":" + bounds.Width + ",\"screenHeight\":" + bounds.Height +
                ",\"frameWidth\":" + width + ",\"frameHeight\":" + height + "}");
        }
        catch { }
        using var full = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(full);
        using var small = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var gs = Graphics.FromImage(small);
        gs.InterpolationMode = InterpolationMode.Bilinear;
        gs.PixelOffsetMode = PixelOffsetMode.HighSpeed;
        gs.CompositingQuality = CompositingQuality.HighSpeed;
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
        string tmp = outFile + ".tmp";
        var total = Stopwatch.StartNew();
        long end = Environment.TickCount64 + duration;
        int frames = 0, tries = 0;
        double sumMs = 0;
        while (Environment.TickCount64 < end)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
                gs.DrawImage(full, 0, 0, width, height);
                using var ms = new MemoryStream();
                small.Save(ms, codec, ep);
                File.WriteAllBytes(tmp, ms.ToArray());
                File.Move(tmp, outFile, true);
                frames++;
            }
            catch
            {
                // lock screen / secure desktop / transient capture failure: just keep trying
            }
            sw.Stop();
            sumMs += sw.Elapsed.TotalMilliseconds;
            tries++;
            int sleep = interval - (int)sw.ElapsedMilliseconds;
            if (sleep > 0) Thread.Sleep(sleep);
        }
        Console.WriteLine($"fast-eye-capture done frames={frames} tries={tries} meanMs={(tries > 0 ? sumMs / tries : 0):F1} totalMs={total.ElapsedMilliseconds} screen={bounds.Width}x{bounds.Height}");
        return frames > 0 ? 0 : 1;
    }
}
