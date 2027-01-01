namespace VoiceWake;

internal static class Program
{
    internal const string UpdateEvent = @"Local\VoiceWake_ShowUpdates";
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    // WinForms Visible can be true while STARTUPINFO.wShowWindow has suppressed
    // the first native ShowWindow call. Preserve non-activation for the overlay.
    internal static void EnsureVisible(Form form, bool activate = true) =>
        ShowWindow(form.Handle, activate ? 5 : 4); // SW_SHOW / SW_SHOWNOACTIVATE
    public static string? SimulateText;

    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Contains("--apply-update")) { Environment.ExitCode = UpdateInstaller.Apply(args); return; }
        if (args.Contains("--selftest-ui")) { Environment.ExitCode = UpdateUiSelfTest.Run(); return; }
        if (args.Contains("--selftest-update"))
        {
            Environment.ExitCode = UpdateSelfTest.Run();
            if (Environment.ExitCode == 0) Environment.ExitCode = UpdateInstaller.Test();
            return;
        }
        if (args.Contains("--check-update") || args.Contains("--verify-update-manifest"))
        {
            try
            {
                AppPaths.FindRoot();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                var service = new UpdateService(AppPaths.Root);
                string version = args[0] == "--verify-update-manifest"
                    ? UpdateService.ValidateManifest(File.ReadAllBytes(args[1]))
                    : UpdateService.CheckManifestAsync(timeout.Token).GetAwaiter().GetResult();
                Console.WriteLine($"Installed {service.CurrentVersion}, release {version}, update available: {UpdateService.IsNewerVersion(version, service.CurrentVersion)}");
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); Environment.ExitCode = 1; }
            return;
        }
        int dump = Array.FindIndex(args, a => a is "--render-preview" or "--dump");
        if (dump >= 0)
        {
            if (dump + 1 >= args.Length) { Environment.ExitCode = 2; return; }
            CapsulePreview.Export(args[dump + 1], args.Contains("--frames"), args.Contains("--dark"));
            return;
        }
        if (args.Contains("--preview")) { CapsulePreview.Show(); return; }
        if (args.Contains("--selftest-client"))
        {
            Environment.ExitCode = ClientSelfTest.Run();
            return;
        }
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
            if (args.Contains("--updates"))
            {
                if (EventWaitHandle.TryOpenExisting(UpdateEvent, out var open))
                {
                    using (open) open.Set();
                }
                else Environment.ExitCode = 2;
            }
            return; // already running
        }

        int si = Array.IndexOf(args, "--simulate");
        if (si >= 0 && si + 1 < args.Length) SimulateText = args[si + 1];
        AppPaths.FindRoot();
        Directory.CreateDirectory(AppPaths.DataDir);
        Directory.CreateDirectory(AppPaths.LogDir);
        Log.Info("=== VoiceWake starting ===");

        // 自检用：只播放一次唤醒提示音（生成 data\wake-chime.wav 并异步播放）然后退出。
        if (Array.IndexOf(args, "--chime") >= 0)
        {
            WakeChime.Play(Path.Combine(AppPaths.DataDir, "wake-chime.wav"));
            Log.Info("[selftest] chime played");
            Thread.Sleep(1200);
            return;
        }

        try
        {
            Application.Run(new TrayContext(args));
        }
        catch (Exception ex)
        {
            Log.Error("fatal: " + ex);
            if (args.Contains("--updated")) { Environment.ExitCode = 1; return; }
            MessageBox.Show(ex.ToString(), "VoiceWake 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
