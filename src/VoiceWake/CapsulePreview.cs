using System.Drawing.Imaging;

namespace VoiceWake;

/// <summary>Preview paths never construct TrayContext, touch DSH, start WASAPI or play audio.</summary>
internal static class CapsulePreview
{
    internal static float SampleLevel(float t) =>
        .08f + .82f * MathF.Abs(MathF.Sin(t * 12) * MathF.Cos(t * 3));

    public static void Export(string folder, bool animation, bool dark)
    {
        Directory.CreateDirectory(folder);
        using var renderer = new CapsuleRenderer();
        using var preview = new Bitmap(720, 222);
        var size = CapsuleRenderer.CanvasSize(144, AppSettings.CompactScale, preview.Size);
        using var canvas = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        var listen = new CapsuleContent(CapsuleState.Listen, "帮我打开浏览器，查一下天气", "正在听");
        var work = new CapsuleContent(CapsuleState.Work, "正在查看天气预报", "正在查资料");
        var reply = new CapsuleContent(CapsuleState.Reply, "下午有雨，出门记得带伞。", "正在播报 · 点击查看全文");
        float[] levels = { .15f, .48f, .92f, .36f, .52f, .78f, .32f, .1f };
        void Frame(string name, CapsuleContent content, float t, float energy, bool settle = true)
        {
            renderer.SetContent(content);
            if (settle) renderer.CurrentWidth = renderer.DesiredWidth;
            else renderer.CurrentWidth += (renderer.DesiredWidth - renderer.CurrentWidth) * .58f;
            renderer.Paint(canvas, t, energy, levels, false);
            void Composite(string suffix, Color desktop)
            {
                using var g = Graphics.FromImage(preview);
                g.Clear(desktop);
                g.DrawImageUnscaled(canvas, (preview.Width - canvas.Width) / 2, (preview.Height - canvas.Height) / 2);
                preview.Save(Path.Combine(folder, name + suffix + ".png"), ImageFormat.Png);
            }
            var night = Color.FromArgb(11, 19, 37);
            Composite("", !settle && dark ? night : Color.FromArgb(246, 249, 253));
            if (settle) Composite("-dark", night);
        }
        Frame("capsule-work", work, 1.8f, 0);
        Frame("capsule-reply", reply, 4.1f, 0);
        Frame("capsule-listen", listen, 0, .65f);
        Frame("capsule-duplex", new(CapsuleState.Listen, "月亮为什么有不同的形状？", "边聊边办 · 正在听",
            TaskStatus: "后台 · 第 2 步 · 正在整理资料"), .8f, .55f);
        Frame("capsule-speaking", new(CapsuleState.Reply, "月亮本身并不会发光。", "正在播报 · 点小球插话",
            TaskStatus: "后台 · 第 2 步 · 正在整理资料", Page: 1, Pages: 3), 1.2f, 0);
        Frame("capsule-memory", new(CapsuleState.Reply, "我喜欢喝不加糖的乌龙茶", "说「确认记住」或「取消」"), 1.2f, 0);
        Frame("capsule-collection", new(CapsuleState.Reply, "车停在 B2 区 18 号", "说「确认收藏」或「取消」"), 1.2f, 0);
        Frame("capsule-personal", new(CapsuleState.Reply, "试试冷泡乌龙茶吧。", "参考了 1 条记忆 · 点小球插话"), 1.2f, 0);
        if (!animation) return;
        float phase = 0, energy = 0;
        for (int i = 0; i < 144; ++i)
        {
            float t = i / 24f;
            for (int j = 0; j < levels.Length; j++)
                levels[j] = SampleLevel(t - (levels.Length - 1 - j) * .05f);
            var state = i < 48 ? listen : i < 96 ? work : reply;
            energy = CapsuleRenderer.SmoothEnergy(energy, state.IsListening ? levels[^1] : 0, 1f / 24);
            Frame($"frame-{i:D3}", state, phase, energy, false);
            phase += CapsuleRenderer.MotionRate(state.State, energy) / 24;
        }
    }

    public static void Show()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var sampleClock = System.Diagnostics.Stopwatch.StartNew();
        using var overlay = new OverlayForm(new AppSettings())
        {
            LevelSource = () => SampleLevel((float)sampleClock.Elapsed.TotalSeconds),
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
                case 2: overlay.ShowPreviewReply(); timer.Interval = overlay.ReadingHoldMs; break;
                case 3: overlay.ShowNotice("预览结束", "未开启麦克风或操作电脑", 1500); timer.Interval = 1800; break;
                default: Application.ExitThread(); break;
            }
        };
        timer.Start();
        Application.Run();
        if (overlay.PresentationFailed) Environment.ExitCode = 1;
    }
}
