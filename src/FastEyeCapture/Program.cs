using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FastEyeCapture;

internal static class Program
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);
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

    private static int Main(string[] args)
    {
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
        try
        {
            File.WriteAllText(outFile + ".meta",
                "{\"screenWidth\":" + bounds.Width + ",\"screenHeight\":" + bounds.Height +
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
