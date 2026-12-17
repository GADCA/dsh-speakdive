namespace VoiceWake;

internal static class Program
{
    public static bool Preview;
    public static string? SimulateText;

    [STAThread]
    private static void Main(string[] args)
    {
        // 纯逻辑自检：不需要单实例锁，也不启动麦克风（可以和其他实例并存）。
        if (Array.IndexOf(args, "--selftest-followup") >= 0)
        {
            AppPaths.FindRoot();
            Directory.CreateDirectory(AppPaths.DataDir);
            Directory.CreateDirectory(AppPaths.LogDir);
            Environment.ExitCode = FollowUpSelfTest.Run();
            return;
        }

        if (Array.IndexOf(args, "--selftest-speaker-mute") >= 0)
        {
            AppPaths.FindRoot();
            Directory.CreateDirectory(AppPaths.DataDir);
            Directory.CreateDirectory(AppPaths.LogDir);
            Log.Info("[selftest] speaker mute: begin");
            SpeakerMute.MuteForListening();
            Log.Info("[selftest] speaker mute: IsActive=" + SpeakerMute.IsActive);
            Thread.Sleep(500);
            SpeakerMute.RestoreAfterListening();
            Log.Info("[selftest] speaker mute: restored IsActive=" + SpeakerMute.IsActive);
            return;
        }

        using var mutex = new Mutex(true, @"Local\VoiceWake_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            return; // already running
        }

        Preview = Array.IndexOf(args, "--preview") >= 0;
        int si = Array.IndexOf(args, "--simulate");
        if (si >= 0 && si + 1 < args.Length) SimulateText = args[si + 1];
        int di = Array.IndexOf(args, "--dump");
        if (di >= 0 && di + 1 < args.Length) OverlayForm.DumpDir = args[di + 1];
        AppPaths.FindRoot();
        Directory.CreateDirectory(AppPaths.DataDir);
        Directory.CreateDirectory(AppPaths.LogDir);
        Log.Info($"=== VoiceWake starting (args: {string.Join(' ', args)}) root={AppPaths.Root} ===");

        // 自检用：只播放一次唤醒提示音（生成 data\wake-chime.wav 并异步播放）然后退出。
        if (Array.IndexOf(args, "--chime") >= 0)
        {
            WakeChime.Play(Path.Combine(AppPaths.DataDir, "wake-chime.wav"));
            Log.Info("[selftest] chime played");
            Thread.Sleep(1200);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            Application.Run(new TrayContext());
        }
        catch (Exception ex)
        {
            Log.Error("fatal: " + ex);
            MessageBox.Show(ex.ToString(), "VoiceWake 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
