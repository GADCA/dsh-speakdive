using System.Text;
using System.Runtime.InteropServices;

namespace VoiceWake;

/// <summary>
/// v18 — soft two-note "aurora" wake chime, replacing the harsh Windows Asterisk beep.
/// A small 44.1kHz/16-bit PCM WAV is synthesized once into data\wake-chime.wav (three decaying
/// bell partials: A5 → E6 plus an airy A6 shimmer) and played asynchronously via winmm PlaySound.
/// No extra package needed; any failure falls back to the old system sound.
/// </summary>
internal static class WakeChime
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_FILENAME = 0x00020000;

    [DllImport("winmm.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);

    public static void Play(string wavPath)
    {
        try { EnsureWav(wavPath); } catch { }
        if (File.Exists(wavPath))
        {
            try
            {
                if (PlaySound(wavPath, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT)) return;
            }
            catch { }
        }
        try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
    }

    public static void EnsureWav(string path)
    {
        if (File.Exists(path) && new FileInfo(path).Length > 100) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        const int sr = 44100;
        const double dur = 0.85;
        int n = (int)(sr * dur);
        var samples = new double[n];
        AddNote(samples, sr, 0.00, 880.00, 0.22);    // A5 — 当
        AddNote(samples, sr, 0.13, 1318.51, 0.19);   // E6 — 叮（上行纯五度，像"极光"提示音）
        AddNote(samples, sr, 0.26, 1760.00, 0.08);   // A6 — 一点通透的泛音

        int dataLen = n * 2;
        using var bw = new BinaryWriter(File.Create(path), Encoding.ASCII);
        bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write(36 + dataLen); bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(sr); bw.Write(sr * 2);
        bw.Write((short)2); bw.Write((short)16);
        bw.Write(Encoding.ASCII.GetBytes("data")); bw.Write(dataLen);
        for (int i = 0; i < n; i++)
        {
            double v = Math.Tanh(samples[i] * 1.1);
            bw.Write((short)Math.Clamp((int)(v * 32000), -32000, 32000));
        }
    }

    private static void AddNote(double[] buf, int sr, double start, double freq, double amp)
    {
        int i0 = (int)(start * sr);
        double w = 2 * Math.PI * freq / sr;
        for (int i = i0; i < buf.Length; i++)
        {
            int k = i - i0;
            double t = k / (double)sr;
            double attack = Math.Min(1.0, t / 0.006);              // 6ms 起音，避免爆音
            double env = attack * Math.Exp(-t * 7.0);
            double s = Math.Sin(w * k)
                       + 0.32 * Math.Exp(-t * 14.0) * Math.Sin(2 * w * k)
                       + 0.14 * Math.Exp(-t * 22.0) * Math.Sin(3 * w * k);
            buf[i] += amp * env * s;
        }
    }
}
