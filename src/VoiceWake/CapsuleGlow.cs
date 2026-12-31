using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace VoiceWake;

/// <summary>
/// White glass with a moving reflection confined to its bevel. Project the
/// capsule onto an arc-length coordinate once per resize, then shade the rim.
/// The drop shadow and the area behind text are independent of the animation.
/// </summary>
internal sealed class CapsuleGlow
{
    private readonly record struct Sample(int Pixel, int Section, float Glass, float Tint,
        float Outline, float Bevel, float Lip, float Halo, float Shadow);
    private readonly record struct Light(float Blue, float Cyan, float Reflection);

    private int[] _pixels = [];
    private Sample[] _map = [];
    private Light[] _strip = [];
    private int _count, _sections;
    private Size _size;
    private float _width;
    private float _lastTime, _lastVoice, _lastPower;
    private const float ShadowExtent = 26, HaloExtent = 12, BevelExtent = 8;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Unit(float x) => Math.Clamp(x, 0, 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sq(float x) => x * x;

    // A smooth optical falloff, with a little more light in the tail than a Gaussian.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Glow(float x) => 1 / Sq(1 + x * x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Color32(float r, float g, float b, float a) => Pack(r * a, g * a, b * a, a);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Pack(float r, float g, float b, float a) =>
        ((int)(a * 255 + .5f) << 24) | ((int)(Unit(r) * 255 + .5f) << 16)
        | ((int)(Unit(g) * 255 + .5f) << 8) | (int)(Unit(b) * 255 + .5f);

    private void Map(Size size, RectangleF box, float scale)
    {
        int w = size.Width, h = size.Height;
        if (_size != size)
        {
            _pixels = new int[w * h];
            // Only the bevel and its immediate halo need to be repainted.
            _map = new Sample[w * h * 28 / 100];
        }
        else Array.Clear(_pixels);
        _width = box.Width;
        _size = size;
        float radius = box.Height * .5f, half = box.Width * .5f - radius;
        float cx = box.Left + box.Width * .5f, cy = box.Top + radius;
        float perimeter = 4 * half + MathF.Tau * radius;
        _sections = (int)MathF.Ceiling(perimeter * 1.5f);
        if (_strip.Length < _sections) _strip = new Light[_sections + 512];
        float aa = .5f / scale;
        _count = 0;
        for (int y = 0; y < h; ++y)
        {
            float v = (y + .5f) / scale - cy;
            float elevation = Math.Clamp(v / radius, -1, 1);
            float tint = .014f + .068f * Sq(Unit(elevation + .06f)) + .024f * Sq(Unit(-elevation));
            int body = Color32(1 - tint, 1 - tint * .44f, 1, 1);
            for (int x = 0; x < w; ++x)
            {
                float u = (x + .5f) / scale - cx;
                float dx = MathF.Max(0, MathF.Abs(u) - half);
                float d = MathF.Sqrt(dx * dx + v * v) - radius;
                if (d >= ShadowExtent) continue;
                int index = y * w + x;
                if (d <= -BevelExtent) { _pixels[index] = body; continue; }

                // The soft neutral shadow falls below the glass. Its outer part is static.
                float shadow = (.064f + .046f * elevation) * Glow((d - 1.7f) / 12.7f)
                    * Unit((ShadowExtent - d) / 8);
                if (d >= HaloExtent)
                {
                    _pixels[index] = Color32(.08f, .16f, .29f, shadow);
                    continue;
                }
                // Zero at the top-left tangent, clockwise through the two semicircles.
                float arc = dx == 0 ? (v < 0 ? half + u : 3 * half + MathF.PI * radius - u)
                    : u > 0 ? 2 * half + radius * (MathF.PI / 2 + MathF.Atan2(v, dx))
                    : perimeter - radius * (MathF.PI / 2 + MathF.Atan2(v, dx));
                int section = Math.Min(_sections - 1, (int)(arc * _sections / perimeter));
                float glass = Unit(.5f - d * scale);
                float outline = Glow((d + .24f) / (.43f + aa));
                float bevel = Unit(1 + d / BevelExtent) * Glow((d + 3.1f) / 3.4f);
                float lip = Glow((d + 1.32f) / (.54f + aa));
                float halo = Glow(MathF.Max(0, d) / 6.5f) * Unit((HaloExtent - d) / 5);
                if (_count == _map.Length) Array.Resize(ref _map, _map.Length + w * 4);
                _map[_count++] = new Sample(index, section, glass, tint, outline, bevel, lip, halo, shadow);
            }
        }
    }

    private void Animate(float time, float energy, float power)
    {
        // One broad light slides along the bevel, with a softer reflection opposite.
        // Voice only changes the strength of the light, never the shape of the glass.
        float strength = power * (.77f + .46f * energy + .06f * MathF.Sin(time * 1.7f));
        for (int i = 0; i < _sections; ++i)
        {
            float a = i * (MathF.Tau / _sections) - .67f * time - .58f;
            float main = Glow(3.22f * MathF.Sin(a * .5f));
            float bounce = Glow(2.55f * MathF.Cos(a * .5f));
            float blue = strength * (.095f + .94f * main + .64f * bounce);
            float cyan = .5f + .5f * MathF.Sin(3 * a + .55f);
            float reflection = Glow(5 * MathF.Sin(a - .17f));
            _strip[i] = new Light(blue, cyan, reflection);
        }
    }

    internal void Paint(Bitmap canvas, RectangleF box, float scale, float t, float voice, float power)
    {
        bool moved = _size != canvas.Size || _width != box.Width;
        if (moved) Map(canvas.Size, box, scale);
        if (moved || t != _lastTime || voice != _lastVoice || power != _lastPower)
        {
            Shade(t, voice, power);
            (_lastTime, _lastVoice, _lastPower) = (t, voice, power);
        }
        var data = canvas.LockBits(new Rectangle(Point.Empty, _size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(_pixels, 0, data.Scan0, _pixels.Length); }
        finally { canvas.UnlockBits(data); }
    }

    private void Shade(float t, float voice, float power)
    {
        Animate(t, voice, power);
        for (int i = 0; i < _count; i++)
        {
            ref readonly Sample pos = ref _map[i];
            ref readonly Light light = ref _strip[pos.Section];

            // A narrow white lip separates the cool outer contour from the
            // translucent blue reflected into the glass. The center stays white.
            float glass = pos.Glass;
            float lip = Unit(.95f * pos.Lip + light.Reflection * (.66f * pos.Bevel + pos.Outline));
            float blue = (.20f + .49f * light.Blue) * pos.Outline + (.065f + .96f * light.Blue) * pos.Bevel;
            float red = 1 - (pos.Tint + blue) * (1 - lip);
            float green = 1 - (.44f * pos.Tint + (.62f - .37f * light.Cyan) * blue) * (1 - lip);
            if (glass == 1)
            {
                _pixels[pos.Pixel] = Color32(red, green, 1, 1);
                continue;
            }

            // Composite glass over halo over shadow in premultiplied space.
            float halo = (.066f + .305f * light.Blue) * pos.Halo;
            float shade = pos.Shadow * (1 - halo);
            float outer = 1 - glass;
            float alpha = glass + outer * (halo + shade);
            float r = red * glass + outer * (.17f * halo + .08f * shade);
            float g = green * glass + outer * ((.47f + .24f * light.Cyan) * halo + .16f * shade);
            float b = glass + outer * (halo + .29f * shade);
            _pixels[pos.Pixel] = Pack(r, g, b, alpha);
        }
    }
}
