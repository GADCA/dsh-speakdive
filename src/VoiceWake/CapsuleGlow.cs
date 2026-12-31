using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace VoiceWake;

/// <summary>
/// A strip of light wrapped around the capsule. Each pixel samples the closest point
/// on the perimeter and its signed distance from the glass. Only the cross-sections
/// of the strip animate; the mapping stays valid until the window changes size.
/// </summary>
internal sealed class CapsuleGlow
{
    private readonly record struct Sample(int Pixel, int Section, float Distance, float Fade,
        float Shade, float BaseLight, float Glass, float Lip, float Tint);
    private readonly record struct Section(float Tide, float Sweep, float Fold, float Filament,
        float Cyan, float Beam, float Crest, float Focus, float Orbit, float Flare, float Feather);

    private int[] _pixels = [];
    private Sample[] _map = [];
    private Section[] _strip = [];
    private int _count, _sections;
    private Size _size;
    private float _width, _aa;
    private float _lastTime, _lastVoice, _lastPower;
    private const float Outer = 31f, Inner = 8f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Unit(float x) => Math.Clamp(x, 0, 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Sq(float x) => x * x;

    // A smooth optical falloff, with a little more light in the tail than a Gaussian.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Glow(float x) => 1 / Sq(1 + x * x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Color32(float r, float g, float b, float a)
    {
        float alpha = Unit(a) * 255;
        return ((int)(alpha + .5f) << 24) | ((int)(alpha * Unit(r) + .5f) << 16)
             | ((int)(alpha * Unit(g) + .5f) << 8) | (int)(alpha * Unit(b) + .5f);
    }

    private void Map(Size size, RectangleF box, float scale)
    {
        int w = size.Width, h = size.Height;
        if (_size != size)
        {
            _pixels = new int[w * h];
            // At the widest supported capsule, the 39-DIP band fills ~54% of the canvas.
            _map = new Sample[w * h * 56 / 100];
        }
        else Array.Clear(_pixels);
        _width = box.Width;
        _size = size;
        float radius = box.Height * .5f, half = box.Width * .5f - radius;
        float cx = box.Left + box.Width * .5f, cy = box.Top + radius;
        float perimeter = 4 * half + MathF.Tau * radius;
        _sections = (int)MathF.Ceiling(perimeter * 3.5f);
        if (_strip.Length < _sections) _strip = new Section[_sections + 512];
        _aa = .55f / scale;
        _count = 0;
        for (int y = 0; y < h; ++y)
        {
            float v = (y + .5f) / scale - cy;
            float elevation = Math.Clamp(v / radius, -1, 1);
            float tint = .022f + .102f * MathF.Pow(Unit((elevation + .04f) * 1.02f), 2)
                              + .079f * Sq(Unit((-elevation - .43f) * 1.8f));
            int body = Color32(1 - tint, 1 - tint * .44f, 1, 1);
            for (int x = 0; x < w; ++x)
            {
                float u = (x + .5f) / scale - cx;
                float dx = MathF.Max(0, MathF.Abs(u) - half);
                float d = MathF.Sqrt(dx * dx + v * v) - radius;
                if (d >= Outer) continue;
                int index = y * w + x;
                if (d <= -Inner) { _pixels[index] = body; continue; }
                // Zero at the top-left tangent, clockwise through the two semicircles.
                float arc = dx == 0 ? (v < 0 ? half + u : 3 * half + MathF.PI * radius - u)
                    : u > 0 ? 2 * half + radius * (MathF.PI / 2 + MathF.Atan2(v, dx))
                    : perimeter - radius * (MathF.PI / 2 + MathF.Atan2(v, dx));
                int section = Math.Min(_sections - 1, (int)(arc * _sections / perimeter));
                float fade = Unit((Outer - d) / 11f);
                float shade = (.088f + .062f * elevation) * Glow((d - 2) * .054f);
                float baseLight = Glow(d * .16f);
                float glass = Unit(.5f - d * scale);
                float lip = Glow((d + 1.4f) / .96f);
                if (_count == _map.Length) Array.Resize(ref _map, _map.Length + w * 8);
                _map[_count++] = new Sample(index, section, d, fade * fade * (3 - 2 * fade),
                    shade, baseLight, glass, lip, tint);
            }
        }
    }

    private void Animate(float t, float voice)
    {
        // Integer spatial frequencies meet at the seam. Two moving folds alternately
        // dive behind the glass, leaving a thinner white filament on their lit faces.
        for (int i = 0; i < _sections; ++i)
        {
            float p = i * (MathF.Tau / _sections);
            float orbit = p + .37f - .98f * t;
            float swell = MathF.Sin(2 * p - 1.86f * t + .54f * MathF.Sin(3 * p + .83f * t));
            float cross = MathF.Sin(3 * p + 1.29f * t - 1.7f + .45f * MathF.Sin(2 * p - t));
            float current = MathF.Sin(5 * p - 2.04f * t + .24f * MathF.Sin(7 * p + t));
            float vein = MathF.Sin(7 * p + 1.39f * t + .6f * current);
            float tide = .5f + .5f * swell;
            float sweep = -5 + (16.8f + 5f * voice) * tide + 3.5f * current + 2.2f * cross;
            float fold = 1 + (9 + 3f * voice) * cross + 3.6f * vein + 2.7f * tide;
            float filament = .7f * sweep + .3f * fold + 2.6f * vein + 1.6f * current;
            float cyan = Unit(.43f + .4f * MathF.Sin(3 * p - 1.64f * t + .8f) + .21f * cross);
            float beam = .5f + .5f * MathF.Cos(2 * orbit - .6f * current);
            float crest = .5f + .5f * MathF.Sin(4 * p - 2.6f * t + .95f * cross);
            float focus = Glow(10 * MathF.Sin(orbit));
            // A smaller, faster caustic travels along each crest. It becomes visible
            // only when the moving crest is outside the capsule.
            float head = MathF.Sin(p * 1.5f - t * 1.98f - .74f);
            float flare = Glow(head * 7) + 1.1f * Glow(head * 44);
            float feather = sweep - (2.4f + 2f * MathF.Sin(4 * p + 1.11f * t)) * (.6f + .4f * tide);
            _strip[i] = new Section(tide, sweep, fold, filament, cyan, beam, crest, focus,
                Glow(44 * MathF.Sin(orbit)), flare, feather);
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
        Animate(t, voice);
        float gain = power * (.88f + .28f * voice);
        for (int i = 0; i < _count; i++)
        {
            ref readonly Sample pos = ref _map[i];
            ref readonly Section s = ref _strip[pos.Section];
            float d = pos.Distance;
            float edge = .35f + .54f * s.Beam + .28f * s.Focus;
            float rim = Glow(d / (.64f + _aa));
            float caustic = s.Focus * Glow(d / 3.4f);
            float white = 0, blue = 0, aqua = 0;
            if (d > -1)
            {
                float a = d - s.Sweep, b = d - s.Fold, c = d - s.Filament;
                float haze = Glow(d / (10 + 10 * s.Tide + voice * 3));
                // Light is concentrated on the far edge of each sheet. The low-frequency
                // bloom and tight specular cores have separate widths and trajectories.
                float primary = Glow(a * (a > 0 ? .4f : .22f));
                float secondary = Glow(b * (b > 0 ? .58f : .27f));
                float thread = Glow(c / (.44f + _aa));
                float fine = Glow((d - s.Feather) / (.33f + _aa));
                float flare = s.Flare * Glow(a * .28f);
                blue = (.17f + .27f * s.Tide) * haze + .28f * pos.BaseLight
                    + .41f * primary + .22f * secondary;
                aqua = .46f * s.Cyan * primary + .23f * secondary + .19f * thread + .15f * fine + .46f * flare;
                white = (.16f + .57f * s.Crest + .8f * s.Flare) * Glow(a / (.52f + _aa))
                    + (.13f + .41f * s.Beam) * Glow(b / (.33f + _aa))
                    + .44f * thread * (.24f + .76f * s.Tide) + .3f * fine * s.Tide + .31f * flare;
            }
            float color = Unit(s.Cyan * .65f + aqua + caustic);
            float bodyR = 0, bodyG = 0;
            if (pos.Glass > 0)
            {
                float refraction = (.022f + .11f * s.Tide + .14f * s.Beam) * Sq(Unit(1 + d / Inner)) * gain;
                float lip = Unit(pos.Lip * .97f + s.Focus * pos.BaseLight);
                float ink = (.12f + .48f * s.Crest) * rim;
                bodyR = 1 - (pos.Tint + refraction + ink) * (1 - lip);
                bodyG = 1 - (pos.Tint * .44f + refraction * (.6f - .38f * color) + ink * .48f) * (1 - lip);
                if (pos.Glass == 1)
                {
                    _pixels[pos.Pixel] = Color32(bodyR, bodyG, 1, 1);
                    continue;
                }
            }
            white = Unit(white + rim * (.12f + .72f * Sq(s.Beam)) + .8f * caustic + .7f * s.Orbit * Glow(d / 1.8f));
            float r = .098f + .085f * color, g = .305f + .57f * color;
            float light = Unit((blue + aqua * .36f + rim * edge + white * .56f) * gain);
            float alpha = light + pos.Shade * (1 - light);
            float mix = light / MathF.Max(.0001f, alpha);
            r = .055f + (r + (1 - r) * white - .055f) * mix;
            g = .15f + (g + (1 - g) * white - .15f) * mix;
            float bChannel = .37f + .63f * mix;
            if (pos.Glass > 0)
            {
                r += (bodyR - r) * pos.Glass;
                g += (bodyG - g) * pos.Glass;
                bChannel += (1 - bChannel) * pos.Glass;
                alpha += (1 - alpha) * pos.Glass;
            }
            _pixels[pos.Pixel] = Color32(r, g, bChannel, alpha * pos.Fade);
        }
    }
}
