using System.Drawing.Imaging;

namespace VoiceWake;

/// <summary>Preview paths never construct TrayContext, touch DSH, start WASAPI or play audio.</summary>
internal static class CapsulePreview
{
    public static void Export(string folder, bool animation)
    {
        Directory.CreateDirectory(folder);
        using var renderer = new CapsuleRenderer();
        using var canvas = new Bitmap(720, 222, PixelFormat.Format32bppPArgb);
        using var preview = new Bitmap(canvas.Width, canvas.Height);
        var listen = new CapsuleContent(CapsuleState.Listen, "帮我打开浏览器，查一下天气", "正在听");
        var work = new CapsuleContent(CapsuleState.Work, "正在查看天气预报", "第 2 步 · 正在查资料");
        var reply = new CapsuleContent(CapsuleState.Reply, "下午有雨，出门记得带伞。", "正在播报 · 点击查看全文");
        float[] levels = { .15f, .48f, .92f, .36f, .52f, .78f, .32f, .1f };
        void Frame(string name, CapsuleContent content, float t, float energy, bool settle = true)
        {
            renderer.SetContent(content);
            if (settle) renderer.CurrentWidth = renderer.DesiredWidth;
            else renderer.CurrentWidth += (renderer.DesiredWidth - renderer.CurrentWidth) * .58f;
            renderer.Paint(canvas, t, energy, levels, false);
            using (var g = Graphics.FromImage(preview))
            {
                g.Clear(Color.FromArgb(246, 249, 253));
                g.DrawImageUnscaled(canvas, 0, 0);
            }
            preview.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
        }
        Frame("capsule-work", work, 1.8f, 0);
        Frame("capsule-reply", reply, 4.1f, 0);
        Frame("capsule-listen", listen, 0, .65f);
        if (!animation) return;
        for (int i = 0; i < 144; ++i)
        {
            float t = i / 24f;
            for (int j = 0; j < levels.Length; j++)
                levels[j] = .08f + .82f * MathF.Abs(MathF.Sin((t - j * .05f) * 12) * MathF.Cos((t - j * .05f) * 3));
            Frame($"frame-{i:D3}", i < 48 ? listen : i < 96 ? work : reply, t * 1.35f, i < 48 ? levels[^1] : 0, false);
        }
    }

    public static void Show()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var sampleClock = System.Diagnostics.Stopwatch.StartNew();
        using var overlay = new OverlayForm(new AppSettings())
        {
            // Only the standalone demo has a synthetic meter. The tray uses VoiceEngine.InputLevel.
            LevelSource = () =>
            {
                float t = (float)sampleClock.Elapsed.TotalSeconds;
                return .08f + .82f * MathF.Abs(MathF.Sin(t * 12) * MathF.Cos(t * 3));
            },
        };
        using var timer = new System.Windows.Forms.Timer { Interval = 2100 };
        overlay.StopRequested += () => Application.ExitThread();
        overlay.ReadRequested += () => Application.ExitThread();
        overlay.ShowListening("");
        overlay.ShowPartial("帮我打开浏览器，查一下天气");
        int step = 0;
        timer.Tick += (_, _) =>
        {
            switch (++step)
            {
                case 1: overlay.ShowWorking(2, "正在查资料", "正在查看天气预报"); break;
                case 2: overlay.ShowReply("下午有雨，出门记得带伞。", false); break;
                case 3: overlay.ShowNotice("预览结束", "未开启麦克风或操作电脑", 1500); break;
                default: Application.ExitThread(); break;
            }
        };
        timer.Start();
        Application.Run();
        if (overlay.PresentationFailed) Environment.ExitCode = 1;
    }
}
