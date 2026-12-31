using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

namespace VoiceWake;

internal enum CapsuleState { Listen, Transcribe, Submit, Work, Reply, Notice }

internal readonly record struct CapsuleContent(CapsuleState State, string Title, string Caption, bool PinnedReply = false)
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
    private readonly Font _caption = new("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly StringFormat _format = new(StringFormat.GenericTypographic)
    {
        FormatFlags = StringFormatFlags.NoWrap,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter,
    };
    private readonly Bitmap _measure = new(1, 1);
    private readonly LightOrb _orb = new();
    private Bitmap? _shell;
    private int[] _shadow = Array.Empty<int>();
    private float _shellWidth;
    private CapsuleContent _content;
    private string _line = "";
    private string _sub = "";
    public float DesiredWidth { get; private set; } = 300;
    public float CurrentWidth { get; set; } = 300;
    public RectangleF StopArea => new(Center + CurrentWidth / 2 - 52, Mid - 21, 42, 42);
    public bool OnBody(PointF point)
    {
        float dx = Math.Max(0, Math.Abs(point.X - Center) - CurrentWidth / 2 + Radius);
        return dx * dx + (point.Y - Mid) * (point.Y - Mid) < Radius * Radius;
    }

    public void SetContent(CapsuleContent content)
    {
        _content = content;
        using var g = Graphics.FromImage(_measure);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float Measure(string s, Font f) => g.MeasureString(s, f, 10000, _format).Width;
        float inset = content.HasStop ? 132 : 96;
        float subInset = content.IsListening ? 43 : 0;
        float space = Math.Max(Measure(content.Title, _title), Measure(content.Caption, _caption) + subInset);
        DesiredWidth = Math.Clamp(MathF.Ceiling(space) + inset + 6, content.IsListening ? 310 : 274, Width - 66);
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

    public void Paint(Bitmap target, float time, float energy, ReadOnlySpan<float> levels, bool hot, float reveal = 1)
    {
        float scale = target.Width / (float)Width;
        using var g = Graphics.FromImage(target);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float left = Center - CurrentWidth / 2, top = Mid - Radius;
        var bounds = new RectangleF(left, top, CurrentWidth, Radius * 2);

        // The translucent rim and ambient shadow are cached at the monitor's native resolution.
        if (_shell == null || _shell.Size != target.Size || _shellWidth != CurrentWidth)
        {
            if (_shell == null || _shell.Size != target.Size)
            {
                _shell?.Dispose();
                _shell = new Bitmap(target.Width, target.Height, PixelFormat.Format32bppPArgb);
            }
            DrawShadow(_shell, bounds, scale);
            using var glass = Graphics.FromImage(_shell);
            glass.ScaleTransform(scale, scale);
            glass.SmoothingMode = SmoothingMode.AntiAlias;
            DrawGlass(glass, bounds);
            _shellWidth = CurrentWidth;
        }
        g.DrawImageUnscaled(_shell, 0, 0);
        g.ScaleTransform(scale, scale);
        DrawGlint(g, bounds, time);
        float r = 21.7f + 0.52f * MathF.Sin(time * 1.9f) + energy * 1.55f;
        _orb.Draw(g, left + 37, Mid - .85f * MathF.Sin(time * 1.6f), r, time, scale);

        float x = left + 72;
        float space = CurrentWidth - (_content.HasStop ? 130 : 94);
        float y = Mid + (1 - reveal) * 3;
        using var ink = new SolidBrush(Color.FromArgb((int)(255 * reveal), 20, 43, 77));
        using var muted = new SolidBrush(Color.FromArgb((int)(255 * reveal), 65, 94, 131));
        g.DrawString(_line, _title, ink, new RectangleF(x, y - 23, space, 26), _format);
        if (_content.IsListening)
        {
            DrawLevels(g, levels, x, y + 13, reveal);
            x += 43;
            space -= 43;
        }
        g.DrawString(_sub, _caption, muted, new RectangleF(x, y + 3, space, 20), _format);
        if (_content.HasStop) DrawButton(g, hot);
    }

    private void DrawShadow(Bitmap surface, RectangleF box, float scale)
    {
        // Sample continuous distance to the capsule. Unlike stretched gradient brushes this
        // has no seams on the end caps, even on a black desktop at fractional DPI.
        int w = surface.Width, h = surface.Height;
        if (_shadow.Length != w * h) _shadow = new int[w * h];
        float half = box.Width / 2 - Radius;
        for (int y = 0; y < h; y++)
        {
            float v = (y + .5f) / scale - Mid;
            for (int x = 0; x < w; x++)
            {
                float u = (x + .5f) / scale - Center;
                float dx = Math.Max(0, Math.Abs(u) - half);
                float d = MathF.Sqrt(dx * dx + v * v) - Radius;
                int i = y * w + x;
                if (d < -1 || d >= 31) { _shadow[i] = 0; continue; }
                float elevation = Math.Clamp(v / Radius, -1, 1);
                float shadow = (.105f + elevation * .073f) * MathF.Exp(-d * d / 272f);
                float halo = (.145f + .07f * Math.Clamp(-u / half, -1f, 1f)) * MathF.Exp(-d * d / 88f);
                float contact = .105f * MathF.Exp(-d * d / 7f);
                float blue = halo + contact;
                float fade = Math.Clamp((31 - d) * .15f, 0, 1);
                int Pack(float a) => (int)MathF.Round(a * fade);
                _shadow[i] = Pack(255 * (blue + shadow)) << 24
                           | Pack(43 * blue + 22 * shadow) << 16
                           | Pack(164 * blue + 57 * shadow) << 8
                           | Pack(255 * blue + 119 * shadow);
            }
        }
        var data = surface.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(_shadow, 0, data.Scan0, _shadow.Length); }
        finally { surface.UnlockBits(data); }
    }

    private static void DrawGlass(Graphics g, RectangleF box)
    {
        using var outline = Rounded(box, Radius);
        using var glass = new LinearGradientBrush(box, Color.White, Color.FromArgb(237, 246, 255), 87f)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(228, 245, 255), Color.White, Color.FromArgb(249, 252, 255), Color.FromArgb(223, 239, 255) },
                Positions = new[] { 0f, .22f, .67f, 1f }
            }
        };
        g.FillPath(glass, outline);
        using var edge = new Pen(Color.FromArgb(150, 106, 176, 244), 1.15f);
        g.DrawPath(edge, outline);
        box.Inflate(-1.25f, -1.25f);
        using var inner = Rounded(box, Radius - 1.25f);
        using var white = new Pen(Color.FromArgb(220, 255, 255, 255), 1.6f);
        g.DrawPath(white, inner);
    }

    private static void DrawGlint(Graphics g, RectangleF box, float time)
    {
        // A narrow reflection slides along the boundary. The text plane stays still.
        using var path = Rounded(box, Radius);
        float center = .5f + .32f * MathF.Sin(.87f * time);
        using var light = new LinearGradientBrush(RectangleF.Inflate(box, 4, 4), Color.White, Color.White, 6f)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.Transparent, Color.Transparent, Color.FromArgb(195, 90, 193, 255),
                    Color.White, Color.FromArgb(180, 124, 210, 255), Color.Transparent, Color.Transparent },
                Positions = new[] { 0f, center - .17f, center - .07f, center, center + .07f, center + .17f, 1f }
            }
        };
        using var shine = new Pen(light, 2.25f);
        g.DrawPath(shine, path);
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
        _shell?.Dispose();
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
