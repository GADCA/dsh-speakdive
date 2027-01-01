using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace VoiceWake;

internal enum CapsuleState { Listen, Transcribe, Submit, Work, Reply, Notice }

internal readonly record struct CapsuleContent(CapsuleState State, string Title, string Caption, bool PinnedReply = false,
    string? TaskStatus = null, int Page = 0, int Pages = 0)
{
    public bool HasStop => State != CapsuleState.Notice;
    public bool IsListening => State == CapsuleState.Listen;
    public bool UseSquare => State is CapsuleState.Work or CapsuleState.Submit or CapsuleState.Reply;
}

/// <summary>Draws the same premultiplied frame for the native overlay and the offline preview.</summary>
internal sealed class CapsuleRenderer : IDisposable
{
    public const int Width = 480, Height = 148;
    private const float Mid = Height / 2f - 3, Radius = 37, Center = Width / 2f;
    private readonly Font _title = new("Microsoft YaHei UI", 17, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _caption = new("Microsoft YaHei UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly StringFormat _format = new(StringFormat.GenericTypographic)
    {
        FormatFlags = StringFormatFlags.NoWrap,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter,
    };
    private readonly Bitmap _measure = new(1, 1);
    private readonly LightOrb _orb = new();
    private readonly CapsuleGlow _glow = new();
    private CapsuleContent _content;
    private string _line = "";
    private string _sub = "";
    private string _count = "";
    private float _countWidth, _lineWidth, _subWidth;
    public float DesiredWidth { get; private set; } = 300;
    public float CurrentWidth { get; set; } = 300;

    // Render at the selected physical resolution. Painting and hit testing both
    // use the rounded width, including on displays with fractional scaling.
    public static Size CanvasSize(int dpi, int percent, Size available)
    {
        float scale = Math.Max(1, dpi / 96f) * percent / 100f;
        float fit = Math.Min(available.Width / (float)Width, available.Height / (float)Height);
        int width = Math.Max(1, (int)MathF.Round(Width * Math.Min(scale, fit)));
        return new Size(width, Math.Max(1, (int)MathF.Round(width * (Height / (float)Width))));
    }

    public static float ScaleFor(int canvasWidth) => canvasWidth / (float)Width;
    public static PointF ToLogical(Point pixel, int canvasWidth)
    {
        float scale = ScaleFor(canvasWidth);
        return new PointF(pixel.X / scale, pixel.Y / scale);
    }

    // Meter bars respond immediately. A short attack and longer release keep
    // individual syllables from flashing the glass or jolting the orb.
    public static float SmoothEnergy(float previous, float level, float seconds) =>
        previous + (level - previous) * (1 - MathF.Exp(-seconds * (level > previous ? 10f : 4f)));

    public static float MotionRate(CapsuleState state, float level) => state switch
    {
        CapsuleState.Listen => .79f + level * .35f,
        CapsuleState.Work or CapsuleState.Submit => 1.04f,
        CapsuleState.Reply => .76f,
        CapsuleState.Notice => .62f,
        _ => .87f
    };
    public RectangleF StopArea => new(Center + CurrentWidth / 2 - 52, Mid - 21, 42, 42);
    public RectangleF OrbArea => new(Center - CurrentWidth / 2 + 10, Mid - 23, 46, 46);
    public static RectangleF TaskArea => new(Center - 126, 2, 252, 26);
    public bool OnBody(PointF point)
    {
        float dx = Math.Max(0, Math.Abs(point.X - Center) - CurrentWidth / 2 + Radius);
        return dx * dx + (point.Y - Mid) * (point.Y - Mid) < Radius * Radius;
    }

    internal CapsuleCaptions.Page[] CaptionPages(string text)
    {
        using var g = Graphics.FromImage(_measure);
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        return CapsuleCaptions.Wrap(text, s => g.MeasureString(s, _title, 10000, _format).Width <= Width - 66 - 140);
    }

    public void SetContent(CapsuleContent content)
    {
        _content = content;
        using var g = Graphics.FromImage(_measure);
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        float Measure(string s, Font f) => g.MeasureString(s, f, 10000, _format).Width;
        float inset = content.HasStop ? 132 : 96;
        float subInset = content.IsListening ? 43 : 0;
        _lineWidth = Measure(content.Title, _title);
        _subWidth = Measure(content.Caption, _caption);
        float space = Math.Max(_lineWidth, _subWidth + subInset);
        DesiredWidth = content.Pages > 1 ? Width - 66 :
            Math.Clamp(MathF.Ceiling(space) + inset + 6, content.IsListening ? 310 : 274, Width - 66);
        _count = content.Pages > 1 ? $"{content.Page} / {content.Pages}" : "";
        _countWidth = _count == "" ? 0 : Measure(_count, _caption) + 4;
        float maxText = DesiredWidth - inset;
        _line = content.Title;
        _sub = content.Caption;
        // Retain the newest words while dictating. Split on grapheme boundaries, including emoji.
        if (content.IsListening && !content.PinnedReply && Measure(_line, _title) > maxText)
        {
            var indices = StringInfo.ParseCombiningCharacters(_line);
            int lo = 0, hi = indices.Length - 1;
            while (lo < hi)
            {
                int n = (lo + hi) / 2;
                if (Measure("…" + _line[indices[n]..], _title) > maxText) lo = n + 1;
                else hi = n;
            }
            _line = "…" + _line[indices[lo]..];
        }
    }

    public void Paint(Bitmap target, float time, float energy, ReadOnlySpan<float> levels, bool hot, float reveal = 1,
        bool reducedMotion = false)
    {
        if (reducedMotion) time = energy = 0;
        float scale = ScaleFor(target.Width);
        float left = Center - CurrentWidth / 2, top = Mid - Radius;
        var bounds = new RectangleF(left, top, CurrentWidth, Radius * 2);
        float intensity = _content.State switch
        {
            CapsuleState.Notice => .53f, CapsuleState.Reply => .81f, CapsuleState.Work => .93f, _ => 1f
        };
        _glow.Paint(target, bounds, scale, time, Math.Clamp(energy, 0, 1), reducedMotion ? .4f : intensity);
        using var g = Graphics.FromImage(target);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.ScaleTransform(scale, scale);
        if (!string.IsNullOrEmpty(_content.TaskStatus)) DrawTask(g, _content.TaskStatus);
        float r = 21.7f + 0.52f * MathF.Sin(time * 1.9f) + energy * 1.55f;
        _orb.Draw(g, left + 37, Mid - .85f * MathF.Sin(time * 1.6f), r, time, scale);

        float x = left + 72;
        float space = CurrentWidth - (_content.HasStop ? 130 : 94);
        float y = Mid + (1 - reveal) * 3;
        using var ink = new SolidBrush(Color.FromArgb((int)(255 * reveal), 20, 43, 77));
        using var muted = new SolidBrush(Color.FromArgb((int)(255 * reveal), 65, 94, 131));
        if (_content.Pages > 0)
        {
            // A page can arrive while the capsule is expanding from a shorter
            // state. Fit this one frame without adding an ellipsis or clipping.
            var state = g.Save();
            g.TranslateTransform(x, y - 23);
            g.ScaleTransform(Math.Min(1, space / Math.Max(1, _lineWidth + 3)), 1);
            g.DrawString(_line, _title, ink, new RectangleF(0, 0, _lineWidth + 12, 26), _format);
            g.Restore(state);
        }
        else g.DrawString(_line, _title, ink, new RectangleF(x, y - 23, space, 26), _format);
        if (_content.IsListening)
        {
            DrawLevels(g, levels, x, y + 13, reveal);
            x += 43;
            space -= 43;
        }
        if (_countWidth > 0 && space > _countWidth + 48)
        {
            float right = x + space - 5;
            g.DrawString(_count, _caption, muted, new RectangleF(right - _countWidth, y + 3, _countWidth + 7, 20), _format);
            float bar = space > 272 && space - _countWidth - _subWidth >= 64 ? 36 : 0;
            if (bar != 0)
            {
                float leftEdge = right - _countWidth - 10 - bar;
                using var track = new Pen(Color.FromArgb((int)(255 * reveal), 215, 228, 247), 2.6f)
                    { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(track, leftEdge, y + 13, leftEdge + bar, y + 13);
                track.Color = Color.FromArgb((int)(255 * reveal), 55, 128, 245);
                g.DrawLine(track, leftEdge, y + 13, leftEdge + bar * _content.Page / _content.Pages, y + 13);
            }
            space -= _countWidth + (bar == 0 ? 13 : 22) + bar;
        }
        g.DrawString(_sub, _caption, muted, new RectangleF(x, y + 3, space, 20), _format);
        if (_content.HasStop) DrawButton(g, hot);
    }

    private void DrawTask(Graphics g, string status)
    {
        var r = TaskArea;
        using var path = Rounded(r, r.Height / 2);
        using var fill = new SolidBrush(Color.FromArgb(246, 241, 247, 255));
        using var border = new Pen(Color.FromArgb(176, 173, 203, 241), 1);
        using var ink = new SolidBrush(Color.FromArgb(37, 68, 110));
        using var accent = new SolidBrush(Color.FromArgb(39, 103, 219));
        g.FillPath(fill, path);
        g.DrawPath(border, path);
        g.FillEllipse(accent, r.Left + 12, r.Top + 10, 6, 6);
        g.DrawString(status, _caption, ink, new RectangleF(r.Left + 25, r.Top, r.Width - 50, r.Height), _format);
        using var arrow = new Pen(ink, 1.4f);
        g.DrawLines(arrow, new PointF[] { new(r.Right - 17, 11), new(r.Right - 13, 15), new(r.Right - 17, 19) });
    }

    private static void DrawLevels(Graphics g, ReadOnlySpan<float> levels, float x, float cy, float opacity)
    {
        using var pen = new Pen(Color.FromArgb((int)(255 * opacity), 36, 124, 228), 2.45f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < levels.Length; ++i)
        {
            float r = .35f + Math.Clamp(levels[i], 0, 1) * 6;
            g.DrawLine(pen, x + 2 + 4.3f * i, cy - r, x + 2 + 4.3f * i, cy + r);
        }
    }

    private void DrawButton(Graphics g, bool hot)
    {
        float x = StopArea.X + 21, y = Mid;
        using var backdrop = new SolidBrush(hot ? Color.FromArgb(213, 232, 255) : Color.FromArgb(234, 242, 251));
        var tint = hot ? Color.FromArgb(15, 87, 191) : Color.FromArgb(42, 68, 102);
        if (_content.UseSquare || hot) g.FillEllipse(backdrop, x - 17, y - 17, 34, 34);
        if (_content.UseSquare)
        {
            using var b = new SolidBrush(tint);
            using var p = Rounded(new RectangleF(x - 5.5f, y - 5.5f, 11, 11), 2.25f);
            g.FillPath(b, p);
        }
        else
        {
            using var p = new Pen(tint, 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(p, x - 4, y - 4, x + 4, y + 4);
            g.DrawLine(p, x + 4, y - 4, x - 4, y + 4);
        }
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _measure.Dispose();
        _orb.Dispose();
        _title.Dispose();
        _caption.Dispose();
        _format.Dispose();
    }
}

/// <summary>A lit sphere. Rotating light bands use the surface normal, not a flat texture.</summary>
internal sealed class LightOrb : IDisposable
{
    private Bitmap? _surface;
    private int[] _pixels = Array.Empty<int>();

    public void Draw(Graphics g, float x, float y, float r, float t, float scale)
    {
        int n = Math.Clamp((int)(52 * scale * 1.55f), 80, 180);
        if (_surface == null || _surface.Width != n)
        {
            _surface?.Dispose();
            _surface = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
            _pixels = new int[n * n];
        }
        float angle = -.63f + .48f * MathF.Sin(1.28f * t);
        float co = MathF.Cos(angle), si = MathF.Sin(angle);
        float cos = MathF.Cos(t * 1.63f), sin = MathF.Sin(t * 1.63f);
        float alt = .16f * MathF.Sin(t * 1.13f);
        float step = 2.34f / n;
        for (int row = 0; row < n; row++)
        {
            float v = (row + .5f) * step - 1.17f;
            for (int col = 0; col < n; col++)
            {
                float u = (col + .5f) * step - 1.17f;
                float d2 = u * u + v * v;
                int idx = n * row + col;
                if (d2 >= 1.02f) { _pixels[idx] = 0; continue; }
                float z = MathF.Sqrt(MathF.Max(0, 1 - d2));
                float a = u * co + v * si, b = v * co - u * si;
                float wave = b - alt - (.34f + .17f * cos) * z + .22f * a * a + .19f * a * sin;
                float edge = 1 - z;
                float sky = Math.Clamp(.36f - .43f * v - .28f * u + .19f * z, 0f, 1f);
                float white = .87f * Falloff(70 * wave * wave) + .20f * Falloff(7 * wave * wave);
                float silk = b + .46f * z + .3f * a * cos - .09f * sin;
                float glint = .66f * Falloff(68 * silk * silk) * (.57f - .36f * a);
                float highlight = .87f * Falloff(16 * ((u + .37f) * (u + .37f) + (v + .62f) * (v + .62f)));
                float blue = .5f + .5f * (a * sin + z * cos);
                float light = Math.Clamp(white * .79f + glint + highlight + .5f * edge * edge, 0, 1);
                float red = 5 + 20 * sky + 11 * blue;
                float green = 38 + 142 * sky + 26 * blue;
                float azure = 187 + 62 * sky + 25 * blue;
                int alpha = (int)(255 * Math.Clamp((1 - d2) / (2 * step) + .5f, 0, 1));
                int Channel(float c) => (int)(Math.Min(255, c + (255 - c) * light) * (alpha / 255f));
                _pixels[idx] = alpha << 24 | Channel(red) << 16 | Channel(green) << 8 | Channel(azure);
            }
        }
        var data = _surface.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(_pixels, 0, data.Scan0, _pixels.Length); }
        finally { _surface.UnlockBits(data); }

        for (int i = 7; i >= 1; --i)
        {
            float rr = r + i * 1.38f;
            using var bloom = new SolidBrush(Color.FromArgb(2 + (7 - i) * 2, 51, 159, 255));
            g.FillEllipse(bloom, x - rr, y - rr + 1, 2 * rr, 2 * rr);
        }
        float size = r * 2.34f;
        g.DrawImage(_surface, new RectangleF(x - size / 2, y - size / 2, size, size));
        // Fine orbit in front of the sphere, with its plane precessing around the light source.
        var state = g.Save();
        g.TranslateTransform(x, y);
        g.RotateTransform(angle * 180 / MathF.PI);
        float h = 5.1f + 2.6f * sin;
        using var halo = new Pen(Color.FromArgb(90, 74, 186, 255), 2.7f);
        using var rim = new Pen(Color.FromArgb(232, 255, 255, 255), 1.2f);
        g.DrawArc(halo, -r - 3, -h, 2 * r + 6, h * 2, -14, 201);
        g.DrawArc(rim, -r - 3, -h, 2 * r + 6, h * 2, -14, 201);
        g.Restore(state);
    }

    private static float Falloff(float n)
    {
        float k = 1 / (1 + n * .5f);
        return k * k;
    }

    public void Dispose() => _surface?.Dispose();
}
