using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace VoiceWake;

/// <summary>
/// v15 — "aurora capsule" floating window.
///
/// Older versions painted coloured vector ribbons over a dark body with GDI+ alpha blending.
/// Source-over can only ever *darken*: two translucent ribbons average out to mud, which is
/// exactly why it read as "几条灯带在转" rather than as glowing light.
///
/// v14 split the frame into two passes:
///
///   1) A per-pixel LIGHT FIELD accumulated in linear light and tone-mapped back to sRGB.
///      The rim hot-line, aurora ribbons running around the capsule contour,
///      large soft interior clouds and the glass orb simply *add* photons, so overlapping
///      ribbons saturate to a white-hot core instead of greying out.
///   2) A crisp GDI+ vector pass on top (mic, text, waveform bars, sparkle, menu button).
///
/// v15 keeps that architecture and fixes the four things that kept it from matching the
/// reference artwork:
///
///   * Premultiply bug. The field used to write Lin2Srgb(c) * alpha for pixels outside the
///     capsule, i.e. it darkened the glow *twice* (displayed ≈ sRGB²). Over black the light
///     field is now written exactly as Lin2Srgb(c) with alpha = Lin2Srgb(max c), which is
///     still legal premultiplied ARGB (C ≤ A) but no longer eats the bloom.
///   * Interior light is gated. The two inner ribbons used to wrap the whole contour, filling
///     the capsule with pale fog. They are now multiplied by a 2-D focus window so the volume
///     light only appears in the right-hand third, hugging the contour, like the reference.
///   * The rim profile is split into a tight hot line + a 2 px coloured skin + a four-term
///     chromatic bloom reaching ~24 logical px, instead of one wide white wash.
///   * The canvas grew to 416×132 so the bloom has room before the window clips it.
///
/// Both passes are rendered at 2x supersampling, box-downsampled together, premultiplied, and
/// pushed through UpdateLayeredWindow from a top-down 32bpp DIB section.
/// </summary>
public sealed class OverlayForm : Form
{
    private enum Mode { Listening, Thinking, Final, Notice, Reply, Working }

    // ------------------------------------------------------------------ geometry

    // Canvas is deliberately much larger than the pill now: the 26 px-sigma bloom needs room to
    // fade completely naturally before UpdateLayeredWindow could clip it. Margins are 60/60/64/64
    // logical px around the 336x64 pill; the window grows invisibly, the pill keeps its centre.
    private const float LogicalW = 456f;
    private const float LogicalH = 192f;
    private const float UiScale = 0.85f;               // 2026-12-17: compact capsule + ball
    private const float PillX = 60f, PillY = 64f, PillW = 336f, PillH = 64f;

    private const float PR = PillH * 0.5f;            // 32  — capsule corner radius
    private const float CCX = PillX + PillW * 0.5f;   // 228 — capsule centre x
    private const float CCY = PillY + PillH * 0.5f;   // 96  — capsule centre y
    private const float CHX = PillW * 0.5f - PR;      // 136 — straight-section half length
    private const float PX0 = CCX - CHX;              // 72
    private const float PX1 = CCX + CHX;              // 344
    private const float STRAIGHT = PX1 - PX0;         // 272
    private const float TAU = MathF.PI * 2f;
    private const float HALF_PI = MathF.PI * 0.5f;
    private const float PERIM = 2f * STRAIGHT + TAU * PR;   // 745.06

    private const float OrbR = 22.5f;
    private const float OrbX = PillX + 41f;           // 81 — measured off the reference
    private const float OrbY = CCY;

    // Collapsed "working" form: the capsule squeezes into a glowing ball at the centre.
    private const float BallR = 29.5f;
    private const float BallX = CCX;
    private const float BallY = CCY;

    private const int SS = 2;                         // supersampling factor

    // ------------------------------------------------------------------ light budget
    //
    // Every number here is a *linear-light* amplitude, not an sRGB byte. They were tuned
    // against data/reference-pill.png: a near-uniform #3b3e56 body, a 1-2 px hot rim line,
    // a ~2 px coloured skin just behind it, and a chromatic bloom that is still visible
    // ~20 logical px out. Change one thing at a time — the terms add, so they interact.

    private const float HotSig = 0.45f;               // σ of the hot rim line, logical px
    private const float HotAmp = 0.90f;
    private const float SkinOutAmp = 0.05f, SkinOutSig = 2.60f;   // just outside the rim
    private const float SkinInAmp = 0.05f, SkinInSig = 2.00f;     // just inside the rim
    private const float RimWhite = 0.30f;             // how much white is mixed into the line

    // Reference measurement: just inside the rim the body is lifted by ~0.10 linear over
    // roughly σ ≈ 5 px (at 2 px in the lift is 0.10/0.05/0.29 linear in the violet zone, and
    // ~0 at 14 px in). Without this term the interior meets the rim on a hard step and the
    // capsule reads as a flat slab with a line drawn round it.
    private const float InnerHaloAmp = 0.10f, InnerHaloSig = 6.5f;

    // Four-term Gaussian bloom outside the capsule: [amplitude, σ in logical px].
    // Short terms give halation right at the line, long terms carry the colour outwards.
    // The reference glow is *tight*: at 8 px out it is ~10% of the way from background, and
    // it is gone by ~12 px. An earlier pass used σ up to 24 px, which the layered window
    // rendered as a pale 25 px veil rather than as light.
    private const float Bl1A = 0.055f, Bl1S = 2.5f;
    private const float Bl2A = 0.030f, Bl2S = 5.8f;
    private const float Bl3A = 0.022f, Bl3S = 11.5f;
    private const float Bl4A = 0.011f, Bl4S = 22.0f;

    // The long bloom term is still bright at CullDist, so cutting there would leave a
    // visible ring on a dark desktop. Everything fades to exactly zero over the last
    // FadeBand px instead. (v14 hid this because the premultiply bug crushed the tail first.)
    private const float CullDist = 32f;               // beyond this the pixel is transparent
    private const float FadeBand = 12f;               // px over which the field fades out

    // 2-D focus window for the *inner* ribbons (the volume light inside the capsule).
    // The reference carries its interior aurora along the bottom right, under the menu button,
    // so the window sits on the right third and low — not down the middle as it first did.
    private const float GateX0 = 0.45f, GateX1 = 1.00f;   // fraction of PillW, from PillX
    private const float GateY0 = 2f, GateY1 = 34f;        // px relative to CCY
    private const float GateYFloor = 0.45f;

    // ------------------------------------------------------------------ palette

    // Hue walk sampled off data/reference-pill.png along the contour (u = 0 at the top-left of
    // the straight section, clockwise): cyan at the left cap, violet → orchid → periwinkle down
    // the upper left, pale mint/lime across the top right corner, magenta on the right cap,
    // purple → violet-blue → a light blue band along the bottom, cyan back up the left.
    private static readonly float[] PalPos =
    {
        0.000f, 0.055f, 0.105f, 0.150f, 0.195f, 0.240f, 0.285f, 0.330f, 0.370f, 0.405f,
        0.435f, 0.470f, 0.520f, 0.575f, 0.635f, 0.700f, 0.780f, 0.860f, 0.920f, 0.970f, 1.000f
    };

    private static readonly Color[] PalCol =
    {
        C( 88, 182, 253),   // cyan (left end of the top)
        C(108, 124, 244),   // indigo
        C(150, 124, 246),   // violet
        C(200, 146, 246),   // orchid
        C(206, 180, 246),   // pink-lavender
        C(196, 208, 248),   // pale periwinkle
        C(206, 232, 250),   // pale cyan
        C(222, 248, 236),   // pale mint
        C(243, 253, 214),   // pale lime (top-right corner)
        C(252, 250, 248),   // white
        C(250, 196, 252),   // pink
        C(238, 134, 252),   // magenta (right cap)
        C(170,  96, 214),   // purple
        C(104,  86, 190),   // violet-blue
        C(140, 170, 240),   // light blue band
        C(104, 124, 196),   // blue
        C( 86, 120, 214),   // azure
        C( 92, 132, 232),   // blue
        C(140, 196, 254),   // cyan (bottom left)
        C(188, 242, 254),   // pale cyan
        C( 88, 182, 253),
    };

    private static Color C(int r, int g, int b) => Color.FromArgb(255, r, g, b);

    // Saturated cyan → blue → violet → magenta cycle for the collapsed working ball.
    private static readonly float[] BallPalPos = { 0f, 0.14f, 0.28f, 0.42f, 0.56f, 0.70f, 0.84f, 0.93f, 1f };
    private static readonly Color[] BallPalCol =
    {
        C( 28, 222, 255),   // cyan
        C( 44, 168, 255),   // sky blue
        C( 82, 112, 255),   // indigo
        C(132,  86, 255),   // violet
        C(190,  96, 255),   // orchid
        C(255, 104, 222),   // pink
        C(255, 128, 190),   // rose
        C(104, 232, 232),   // aqua
        C( 28, 222, 255),
    };

    // ------------------------------------------------------------------ state

    private System.Threading.Timer? _animDriver;
    private int _tickQueued;
    private float _opacity;
    private float _target;
    private float _phase;
    private float _neon;         // 0 = listening (no outer aurora), 1 = thinking / final
    private float _orbRing = 1f; // 1 = listening (silk band inside the orb), 0 = thinking
    private Mode _mode = Mode.Listening;
    private string _title = "正在聆听";
    private string _subtitle = "你好小yi";
    private int _workStep;
    private string _workStage = "正在思考…";
    private string _workDetail = "";
    private float _workMorph;            // 0 = expanded working capsule, 1 = collapsed ball
    private bool _workHover;
    private bool _workHoverForced;       // --preview helper
    private long _lastTickTicks;
    private double _replyScrollTime;
    private bool _replyRevealActive;
    private Bitmap? _vecPrev;             // previous frame's vector layer for reply → listening crossfade
    private float _listenFade;
    private bool _listenFadeActive;
    private const float ListenFadeSec = 0.55f;

    private Bitmap? _vec;        // GDI+ crisp layer (2x, premultiplied)
    public static string? DumpDir;   // when set (--dump), each shown state is saved as PNG here
    private string? _dumpLabel;
    private byte[]? _vecPx;
    private byte[]? _fldPx;      // light field (2x, premultiplied sRGB BGRA)
    private byte[]? _outPx;      // final downsampled frame
    private readonly float[] _blobs = new float[8 * 7];
    private int _nBlobs;
    private int _w2, _h2;
    private float _pxPerLogical;

    // ------------------------------------------------------------------ static tables

    private const int TAB_MAX = 4096;              // exp(-t) over t ∈ [0, 16], step 1/256
    private static readonly float[] ExpTab = new float[TAB_MAX + 1];
    private const int LIN_MAX = 1024;
    private static readonly float[] Lin2SrgbTab = new float[LIN_MAX + 1];
    private static readonly float[] Srgb2LinTab = new float[LIN_MAX + 1];

    static OverlayForm()
    {
        for (int i = 0; i <= TAB_MAX; i++) ExpTab[i] = MathF.Exp(-i / 256f);
        for (int i = 0; i <= LIN_MAX; i++)
        {
            float v = i / (float)LIN_MAX;
            Lin2SrgbTab[i] = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;
            Srgb2LinTab[i] = v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        }
    }

    /// <summary>exp(-t), clamped to the table domain.</summary>
    private static float E(float t)
    {
        if (!(t < 16f)) return 0f;
        int i = (int)(t * 256f);
        return i < 0 ? 1f : ExpTab[i];
    }

    private static float Lin2Srgb(float v)
    {
        if (v <= 0f) return 0f;
        if (v >= 1f) return 1f;
        return Lin2SrgbTab[(int)(v * LIN_MAX + 0.5f)];
    }

    private static float Srgb2LinB(int b) => Srgb2LinTab[(int)(b * (LIN_MAX / 255f) + 0.5f)];

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float Smooth(float t)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return 1f;
        return t * t * (3f - 2f * t);
    }

    // ------------------------------------------------------------------ per-frame lookup tables

    private const int LN = 512;
    private const int RIB = 7;

    private readonly float[] _palR = new float[LN + 1];
    private readonly float[] _palG = new float[LN + 1];
    private readonly float[] _palB = new float[LN + 1];
    private readonly float[] _rimA = new float[LN + 1];
    private readonly float[] _rimR = new float[LN + 1];
    private readonly float[] _rimG = new float[LN + 1];
    private readonly float[] _rimB = new float[LN + 1];

    private readonly float[][] _ribOff = new float[RIB][];
    private readonly float[][] _ribWid = new float[RIB][];
    private readonly float[][] _ribR = new float[RIB][];
    private readonly float[][] _ribG = new float[RIB][];
    private readonly float[][] _ribB = new float[RIB][];

    // ribbon definitions (logical px)
    //                 outer haze  outer wave  edge glow  inner crest  white crest  inner wave  inner thin
    private static readonly float[] ROff = { 6.5f, 3.2f, 1.2f, 0.9f, -2.2f, -12.0f, -6.5f };
    private static readonly float[] RAmp = { 2.0f, 2.2f, 2.4f, 2.0f, 1.5f, 4.5f, 3.0f };
    private static readonly float[] RK = { 2f, 2f, 3f, 4f, 6f, 2f, 3f };
    private static readonly float[] RSpeed = { 0.55f, 0.85f, 0.70f, 1.10f, 1.55f, 0.45f, 0.65f };
    private static readonly float[] RPhase = { 0.4f, 2.2f, 4.1f, 1.3f, 3.2f, 5.0f, 2.6f };
    private static readonly float[] RW = { 5.0f, 3.2f, 2.0f, 1.4f, 0.85f, 5.5f, 2.0f };
    private static readonly float[] RDW = { 2.4f, 2.0f, 1.4f, 1.0f, 0.70f, 3.0f, 1.4f };
    private static readonly float[] RM = { 2f, 3f, 4f, 5f, 7f, 3f, 4f };
    private static readonly float[] RSpeedW = { 0.40f, 0.70f, 0.90f, 1.20f, 1.70f, 0.55f, 0.80f };
    private static readonly float[] RPhaseW = { 1.1f, 0.3f, 2.4f, 4.0f, 2.8f, 1.9f, 3.3f };
    private static readonly float[] RInten = { 0.06f, 0.09f, 0.12f, 0.12f, 0.22f, 0.40f, 0.30f };
    private static readonly float[] RWhite = { 0.00f, 0.02f, 0.05f, 0.08f, 0.35f, 0.34f, 0.20f };
    private static readonly float[] RColOff = { 0.00f, 0.03f, 0.06f, 0.10f, -0.04f, 0.18f, 0.10f };

    // The two "inner" ribbons are the volume light *inside* the capsule. They used to wrap the
    // entire contour (top and bottom), which turned the body into pale fog; now they only show
    // through the focus window, which is why the light sits in the right-hand third.
    private static readonly bool[] RInner = { false, false, false, false, false, true, true };

    // ------------------------------------------------------------------ ctor / window plumbing

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(8, 9, 14);
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        for (int i = 0; i < RIB; i++)
        {
            _ribOff[i] = new float[LN + 2];
            _ribWid[i] = new float[LN + 2];
            _ribR[i] = new float[LN + 2];
            _ribG[i] = new float[LN + 2];
            _ribB[i] = new float[LN + 2];
        }
        timeBeginPeriod(1);          // 1 ms timer resolution: WinForms Timer can then hit ~60 fps
        _animDriver = new System.Threading.Timer(_ => QueueTick(), null, 4, 8);
    }

    private void QueueTick()
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (Interlocked.Exchange(ref _tickQueued, 1) != 0) return;
            BeginInvoke(new Action(() =>
            {
                try { Tick(); }
                finally { Interlocked.Exchange(ref _tickQueued, 0); }
            }));
        }
        catch (InvalidOperationException) { Interlocked.Exchange(ref _tickQueued, 0); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _animDriver?.Dispose(); } catch { }
            _vecPrev?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            cp.ExStyle |= 0x00080000; // WS_EX_LAYERED
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplySize();
    }

    private void ApplySize()
    {
        float scale = Math.Max(1f, DeviceDpi / 96f) * UiScale;
        int w = (int)(LogicalW * scale);
        int h = (int)(LogicalH * scale);
        if (Width != w || Height != h)
        {
            Size = new Size(w, h);
            var wa = Screen.PrimaryScreen!.WorkingArea;
            // v14 was 104 tall with an 18 px lift; now it is 142 tall with none. Both put the
            // pill's bottom edge 38 logical px above the working-area bottom:
            //   104 - (20+64) + 18 = 38   and   142 - (40+64) + 0 = 38
            Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Bottom - h);
        }
    }

    // ------------------------------------------------------------------ public API (unchanged)

    public void ShowListening(string wakeWord)
    {
        EndListenFade();
        _mode = Mode.Listening;
        _title = "正在聆听";
        _subtitle = string.IsNullOrEmpty(wakeWord) ? "你好小yi" : wakeWord;
        _phase = 0;
        ShowNow();
    }

    /// <summary>自动续听：同一套聆听窗（不响铃、不用唤醒词），提示用户直接接着说。</summary>
    public void ShowFollowUp()
    {
        bool fromReply = _mode == Mode.Reply && Visible && _vec != null;
        if (fromReply)
        {
            var vec = _vec!;
            // Snapshot the last reply vector layer, then cross-fade its text / divider into the
            // follow-up listening content while the light field itself glides from reply colours
            // to listening colours via the existing smoothed _neon / _orbRing values.
            if (_vecPrev == null || _vecPrev.Width != vec.Width || _vecPrev.Height != vec.Height)
            {
                _vecPrev?.Dispose();
                _vecPrev = new Bitmap(vec.Width, vec.Height, PixelFormat.Format32bppPArgb);
            }
            using (var gg = Graphics.FromImage(_vecPrev))
            {
                gg.CompositingMode = CompositingMode.SourceCopy;
                gg.DrawImageUnscaled(vec, 0, 0);
            }
            _listenFade = 0f;
            _listenFadeActive = true;
        }
        else
        {
            _listenFadeActive = false;
            _listenFade = 1f;
            _vecPrev?.Dispose();
            _vecPrev = null;
        }

        _mode = Mode.Listening;
        _title = "继续聆听";
        _subtitle = "";             // follow-up only shows the title, no extra line
        // Do NOT reset _phase here: the aurora field should keep moving while the content
        // cross-fades; resetting it would make the background jump at the hand-off.
        ShowNow();
    }

    public void ShowThinking()
    {
        _mode = Mode.Thinking;
        _title = "识别中 · 思考中";
        if (string.IsNullOrWhiteSpace(_subtitle) || _subtitle == "你好小yi") _subtitle = "正在理解你的指令…";
        ShowNow();
    }

    public void ShowPartial(string text)
    {
        if (!Visible || string.IsNullOrEmpty(text)) return;
        _subtitle = text;
        Render();
    }

    public void ShowFinal(string text)
    {
        _mode = Mode.Final;
        _title = text;
        _subtitle = "已识别";
        ShowNow();
    }

    public void ShowNotice(string message)
    {
        _mode = Mode.Notice;
        _title = message;
        _subtitle = "你好小yi";
        ShowNow();
    }

    /// <summary>语音助手干完活后的回复：胶囊再出来一次，全文显示回复并提供音频（TTS）。</summary>
    public void ShowReply(string text)
    {
        bool fromBall = _mode == Mode.Working && _workMorph > 0.02f;
        _mode = Mode.Reply;
        _title = text;
        _subtitle = "";              // reply: only show the actual message, no label line
        _replyScrollTime = 0;
        _replyRevealActive = fromBall;
        _workHover = false;
        ShowNow();
    }

    /// <summary>
    /// The assistant is working: the capsule collapses into the ball at its left slot, then the
    /// ball glides to the centre. Hovering only opens a small progress bubble above the ball;
    /// it never changes the ball/capsule geometry.
    /// </summary>
    public void ShowWorking(int step, string stage, string detail)
    {
        bool entering = _mode != Mode.Working;
        _mode = Mode.Working;
        _workStep = Math.Max(0, step);
        _workStage = string.IsNullOrWhiteSpace(stage) ? "正在思考…" : stage.Trim();
        _workDetail = string.IsNullOrWhiteSpace(detail) ? "正在处理…" : detail.Trim();
        _title = (_workStep > 0 ? $"第 {_workStep} 步 · " : "") + _workStage;
        _subtitle = _workDetail;
        if (entering)
        {
            _workMorph = 0f;      // start as the capsule, then collapse into the ball
            _workHover = false;
            _phase = 0f;
        }
        ShowNow();
    }

    /// <summary>Preview/testing hook: behave as if the cursor were over the working ball.</summary>
    public void SetWorkingHoverPreview(bool on) => _workHoverForced = on;

    public void FadeOut() => _target = 0f;

    /// <summary>Render one frame and write the premultiplied BGRA buffer as raw .bgra + .txt meta.</summary>
    public void Dump(string label)
    {
        Render();
        if (DumpDir == null || _outPx == null) return;
        Directory.CreateDirectory(DumpDir);
        string path = Path.Combine(DumpDir, label + ".bgra");
        File.WriteAllBytes(path, _outPx);
        File.WriteAllText(Path.Combine(DumpDir, label + ".txt"), $"{Width} {Height}");
    }

    private void ShowNow()
    {
        if (_listenFadeActive && _mode != Mode.Listening) EndListenFade();
        ApplySize();
        if (!Visible) Show();
        _target = 1f;
        Render();
    }

    private void EndListenFade()
    {
        _listenFadeActive = false;
        _listenFade = 1f;
        _vecPrev?.Dispose();
        _vecPrev = null;
    }

    private void Tick()
    {
        long tickTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        double dtMs = _lastTickTicks == 0
            ? 16.0
            : (tickTicks - _lastTickTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _lastTickTicks = tickTicks;
        float k = (float)Math.Clamp(dtMs / 33.3333, 0.0, 4.0);
        if (_mode == Mode.Reply && !_replyRevealActive) _replyScrollTime += dtMs / 1000.0;
        if (_listenFadeActive)
        {
            _listenFade += (float)(dtMs / 1000.0) / ListenFadeSec;
            if (_listenFade >= 1f) EndListenFade();
        }

        bool flowing = _mode == Mode.Thinking || _mode == Mode.Final || _mode == Mode.Reply || _mode == Mode.Working;
        bool listening = _mode == Mode.Listening;
        _phase += (flowing ? 0.13f : (listening ? 0.05f : 0.03f)) * k;

        _neon += ((flowing ? 1f : 0f) - _neon) * Math.Clamp(0.10f * k, 0f, 1f);
        _orbRing += ((listening ? 1f : 0f) - _orbRing) * Math.Clamp(0.12f * k, 0f, 1f);

        if (_mode == Mode.Working && Visible) UpdateWorkHover(dtMs);
        else if (_mode == Mode.Reply && _replyRevealActive)
        {
            // Reverse of the working collapse: the ball slides back to its left slot, then
            // the reply capsule opens out of it. ~0.8 s; never snaps straight to the reply.
            _workMorph = MathF.Max(0f, _workMorph - (float)(dtMs / 1000.0) * 1.25f);
            if (_workMorph <= 0f)
            {
                _replyRevealActive = false;
                _replyScrollTime = 0;
            }
        }

        if (Math.Abs(_opacity - _target) > 0.005f)
        {
            _opacity += (_target - _opacity) * Math.Clamp(0.30f * k, 0f, 1f);
            if (_opacity < 0.02f && _target == 0f) _opacity = 0f;
        }
        if (Visible)
        {
            if (_opacity <= 0f && _target == 0f) { Hide(); return; }
            Render();
        }
    }

    private void UpdateWorkHover(double dtMs)
    {
        bool over = _workHoverForced;
        if (!over)
        {
            var p = PointToClient(Cursor.Position);
            float sc = Math.Max(1f, DeviceDpi / 96f) * UiScale;
            float lx = p.X / sc, ly = p.Y / sc;
            float prog = Math.Clamp(_workMorph, 0f, 1f);
            float travel = Smooth(Math.Clamp((prog - 0.55f) / 0.45f, 0f, 1f));
            float ballCx = Lerp(OrbX, BallX, travel);
            float ballR = Lerp(OrbR, BallR, travel);
            float dx = lx - ballCx, dy = ly - CCY;
            bool overBall = dx * dx + dy * dy <= (ballR + 9f) * (ballR + 9f);
            over = overBall;
        }
        _workHover = over;
        // Hover never changes the shape any more (it only opens the small progress bubble).
        // One fixed, time-based collapse: 0 → 1 in ~0.8 s regardless of timer frequency.
        if (_workMorph < 1f)
            _workMorph = MathF.Min(1f, _workMorph + (float)(dtMs / 1000.0) * 1.25f);
    }

    // ------------------------------------------------------------------ layered-window plumbing

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int CX, CY; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO { public BITMAPINFOHEADER bmiHeader; public uint bmiColors; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage,
        out IntPtr ppvBits, IntPtr hSection, uint offset);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint uPeriod);

    // ------------------------------------------------------------------ frame

    private void Render()
    {
        if (!IsHandleCreated || !Visible) return;

        float scale = Math.Max(1f, DeviceDpi / 96f) * UiScale;
        _pxPerLogical = scale * SS;
        int w2 = (int)MathF.Round(LogicalW * _pxPerLogical);
        int h2 = (int)MathF.Round(LogicalH * _pxPerLogical);
        EnsureBuffers(w2, h2);

        BuildTables();
        if (_mode == Mode.Working || _replyRevealActive) RenderWorkField();
        else RenderField();
        RenderVectorLayer();
        Composite();
        Blit();
    }

    private void EnsureBuffers(int w2, int h2)
    {
        if (_w2 == w2 && _h2 == h2 && _fldPx != null) return;
        _w2 = w2;
        _h2 = h2;
        _vec?.Dispose();
        _vecPrev?.Dispose();
        _vecPrev = null;
        _listenFadeActive = false;
        _listenFade = 1f;
        _vec = new Bitmap(w2, h2, PixelFormat.Format32bppPArgb);
        _vecPx = new byte[w2 * h2 * 4];
        _fldPx = new byte[w2 * h2 * 4];
        _outPx = new byte[Width * Height * 4];
    }

    // ------------------------------------------------------------------ lookup tables

    private void BuildTables()
    {
        float drift = 0.012f * MathF.Sin(_phase * 0.21f);

        for (int i = 0; i <= LN; i++)
        {
            float u = i / (float)LN;
            PaletteRaw(u + drift, out float r, out float g, out float b);
            _palR[i] = r; _palG[i] = g; _palB[i] = b;

            _rimR[i] = r + (1f - r) * RimWhite;
            _rimG[i] = g + (1f - g) * RimWhite;
            _rimB[i] = b + (1f - b) * RimWhite;

            _rimA[i] = 0.72f + 0.28f * (0.5f + 0.5f * MathF.Sin(TAU * 2f * u - _phase * 0.55f + 1.7f));
        }

        for (int k = 0; k < RIB; k++)
        {
            int shift = (int)(RColOff[k] * LN);
            // The inner ribbons are volume light inside the capsule, so they carry less white:
            // a white-tinted inner wave reads as fog, a pure-hue one reads as coloured light.
            float white = RInner[k] ? RWhite[k] * 0.55f : RWhite[k];
            for (int i = 0; i <= LN; i++)
            {
                float u = i / (float)LN;
                _ribOff[k][i] = ROff[k] + RAmp[k] * MathF.Sin(TAU * RK[k] * u - RSpeed[k] * _phase + RPhase[k]);
                float q = 0.5f + 0.5f * MathF.Sin(TAU * RM[k] * u - RSpeedW[k] * _phase + RPhaseW[k]);
                _ribWid[k][i] = RW[k] + RDW[k] * q;

                int ci = ((i + shift) % LN + LN) % LN;
                _ribR[k][i] = _palR[ci] + (1f - _palR[ci]) * white;
                _ribG[k][i] = _palG[ci] + (1f - _palG[ci]) * white;
                _ribB[k][i] = _palB[ci] + (1f - _palB[ci]) * white;
            }
            // duplicate sample 0 at the wrap index so the interpolation never runs off the end
            _ribOff[k][LN + 1] = _ribOff[k][0];
            _ribWid[k][LN + 1] = _ribWid[k][0];
            _ribR[k][LN + 1] = _ribR[k][0];
            _ribG[k][LN + 1] = _ribG[k][0];
            _ribB[k][LN + 1] = _ribB[k][0];
        }
    }

    /// <summary>Linear-light colour on the perimeter palette at position u (wraps).</summary>
    private static void PaletteRaw(float u, out float r, out float g, out float b)
    {
        u -= MathF.Floor(u);
        for (int i = 0; i < PalPos.Length - 1; i++)
        {
            if (u >= PalPos[i] && u <= PalPos[i + 1])
            {
                float f = (u - PalPos[i]) / (PalPos[i + 1] - PalPos[i]);
                var a = PalCol[i];
                var c = PalCol[i + 1];
                float ar = Srgb2LinB(a.R), ag = Srgb2LinB(a.G), ab = Srgb2LinB(a.B);
                float cr = Srgb2LinB(c.R), cg = Srgb2LinB(c.G), cb = Srgb2LinB(c.B);
                r = ar + (cr - ar) * f;
                g = ag + (cg - ag) * f;
                b = ab + (cb - ab) * f;
                return;
            }
        }
        r = Srgb2LinB(PalCol[0].R);
        g = Srgb2LinB(PalCol[0].G);
        b = Srgb2LinB(PalCol[0].B);
    }

    private static void BallPaletteRaw(float u, out float r, out float g, out float b)
    {
        u -= MathF.Floor(u);
        for (int i = 0; i < BallPalPos.Length - 1; i++)
        {
            if (u >= BallPalPos[i] && u <= BallPalPos[i + 1])
            {
                float f = (u - BallPalPos[i]) / (BallPalPos[i + 1] - BallPalPos[i]);
                var a = BallPalCol[i];
                var c = BallPalCol[i + 1];
                float ar = Srgb2LinB(a.R), ag = Srgb2LinB(a.G), ab = Srgb2LinB(a.B);
                float cr = Srgb2LinB(c.R), cg = Srgb2LinB(c.G), cb = Srgb2LinB(c.B);
                r = ar + (cr - ar) * f;
                g = ag + (cg - ag) * f;
                b = ab + (cb - ab) * f;
                return;
            }
        }
        r = Srgb2LinB(BallPalCol[0].R);
        g = Srgb2LinB(BallPalCol[0].G);
        b = Srgb2LinB(BallPalCol[0].B);
    }

    // ------------------------------------------------------------------ light field

    private void RenderField()
    {
        int w2 = _w2, h2 = _h2;
        byte[] dst = _fldPx!;
        float inv = 1f / _pxPerLogical;
        bool working = _mode == Mode.Working;
        float wt = working ? Math.Clamp(_workMorph, 0f, 1f) : 0f;

        float neon = _neon;
        float orbK = _orbRing;
        float flowK = 0.80f + 0.20f * neon;
        float cloudK = 0.72f + 0.28f * neon;
        float innerK = 0.85f + 0.15f * neon;

        BuildClouds(cloudK);

        // Light "frosted aurora glass": a pale ice-blue → pale lilac body instead of the old
        // dark navy slab. All the light/shadow layering below stays additive on this base.
        float btr = Srgb2LinB(229), btg = Srgb2LinB(238), btb = Srgb2LinB(255);
        float bbr = Srgb2LinB(244), bbg = Srgb2LinB(235), bbb = Srgb2LinB(255);

        float oTR = Srgb2LinB(120), oTG = Srgb2LinB(228), oTB = Srgb2LinB(252);
        float oMR = Srgb2LinB( 48), oMG = Srgb2LinB(108), oMB = Srgb2LinB(242);
        float oBR = Srgb2LinB(176), oBG = Srgb2LinB(144), oBB = Srgb2LinB(250);

        float gx0 = PillX + PillW * GateX0, gxInv = 1f / (PillW * (GateX1 - GateX0));
        float gy0 = CCY + GateY0, gyInv = 1f / (GateY1 - GateY0);
        float hotK = 1f / (HotSig * HotSig);
        float soK = 1f / (SkinOutSig * SkinOutSig);
        float siK = 1f / (SkinInSig * SkinInSig);
        float ihK = 1f / (InnerHaloSig * InnerHaloSig);
        const float b1k = 1f / (Bl1S * Bl1S), b2k = 1f / (Bl2S * Bl2S);
        const float b3k = 1f / (Bl3S * Bl3S), b4k = 1f / (Bl4S * Bl4S);
        float fadeOut0 = CullDist - FadeBand;
        float fadeInv = 1f / FadeBand;

        Parallel.For(0, h2, y =>
        {
            float ly = (y + 0.5f) * inv;
            float dy = MathF.Abs(ly - CCY);

            float ty = Smooth((ly - PillY) / PillH);
            float baseR = Lerp(btr, bbr, ty);
            float baseG = Lerp(btg, bbg, ty);
            float baseB = Lerp(btb, bbb, ty);
            float gyf = GateYFloor + (1f - GateYFloor) * Smooth((ly - gy0) * gyInv);

            int rowBase = y * w2 * 4;

            for (int x = 0; x < w2; x++)
            {
                float lx = (x + 0.5f) * inv;
                int o = rowBase + x * 4;

                float qx = MathF.Abs(lx - CCX) - CHX;
                if (qx < 0f) qx = 0f;
                float dCap = MathF.Sqrt(qx * qx + dy * dy) - PR;
                float bdx = lx - BallX, bdy = ly - BallY;
                float dBall = MathF.Sqrt(bdx * bdx + bdy * bdy) - BallR;
                float d = working ? Lerp(dCap, dBall, wt) : dCap;

                if (d > CullDist)
                {
                    dst[o] = 0; dst[o + 1] = 0; dst[o + 2] = 0; dst[o + 3] = 0;
                    continue;
                }

                // ---------------- perimeter parameter u ----------------
                float qpx = lx < PX0 ? PX0 : (lx > PX1 ? PX1 : lx);
                float vx = lx - qpx, vy = ly - CCY;
                float vl = MathF.Sqrt(vx * vx + vy * vy);
                float nx, ny;
                if (vl < 1e-4f) { nx = 0f; ny = ly >= CCY ? 1f : -1f; }
                else { nx = vx / vl; ny = vy / vl; }
                float sx = qpx + nx * PR;
                float sy = CCY + ny * PR;

                float dist;
                if (sy <= CCY)
                {
                    if (sx < PX0)
                    {
                        float a = MathF.Atan2(sy - CCY, sx - PX0);
                        if (a < 0f) a += TAU;
                        dist = 2f * STRAIGHT + MathF.PI * PR + (a - HALF_PI) * PR;
                    }
                    else
                    {
                        dist = sx - PX0;
                    }
                }
                else
                {
                    if (sx > PX1)
                    {
                        float a = MathF.Atan2(sy - CCY, sx - PX1);
                        dist = STRAIGHT + (a + HALF_PI) * PR;
                    }
                    else
                    {
                        dist = STRAIGHT + MathF.PI * PR + (PX1 - sx);
                    }
                }

                float u = dist / PERIM;
                u -= MathF.Floor(u);
                if (working && wt > 0f)
                {
                    float ub = (MathF.Atan2(bdy, bdx) + HALF_PI) / TAU;
                    ub -= MathF.Floor(ub);
                    u += (ub - u) * wt;
                    u -= MathF.Floor(u);
                }
                int ui = (int)(u * LN);
                if (ui < 0) ui = 0; else if (ui > LN - 1) ui = LN - 1;

                float lr = 0f, lg = 0f, lb = 0f;

                // ---------------- rim: hot line / coloured skin / chromatic bloom ----------------
                float ad = d < 0f ? -d : d;
                float ra = _rimA[ui] * flowK;

                // 1) the line itself: ~1 px FWHM, near-white, this is what reads as "edge"
                float hot = E(ad * ad * hotK) * HotAmp * ra;
                lr += _rimR[ui] * hot;
                lg += _rimG[ui] * hot;
                lb += _rimB[ui] * hot;

                // 2) a thin coloured skin either side — narrow on purpose, so the hot line is not
                //    swallowed by a wide white halo the way it was in v14
                if (d > 0f)
                {
                    float s = E(d * d * soK) * SkinOutAmp * ra;
                    lr += _palR[ui] * s; lg += _palG[ui] * s; lb += _palB[ui] * s;
                }
                else
                {
                    // Thin coloured skin plus the wide inner halo: the reference lights the body
                    // about 5 px in from the rim, which is what gives the tube its thickness.
                    float s = E(d * d * siK) * SkinInAmp * ra
                            + E(d * d * ihK) * InnerHaloAmp * ra;
                    lr += _palR[ui] * s; lg += _palG[ui] * s; lb += _palB[ui] * s;
                }

                // 3) four-term bloom outside: short terms for halation, long terms carry colour
                //    ~20 px out. Same hue as the rim at this u, so it stays saturated instead of
                //    averaging to grey where ribbons overlap.
                if (d > 0f)
                {
                    float q = d * d;
                    // The halo is deliberately wider than the bright rim. Its width breathes
                    // slowly along the contour so the bright band never fills the whole halo.
                    float wmod = 0.78f + 0.32f * MathF.Sin(TAU * 2f * u + _phase * 0.42f + 0.6f)
                                + 0.12f * MathF.Sin(TAU * 5f * u - _phase * 0.31f + 1.7f);
                    wmod = Math.Clamp(wmod, 0.48f, 1.35f);
                    float wm2 = wmod * wmod;
                    float bl = (E(q * b1k / wm2) * Bl1A + E(q * b2k / wm2) * Bl2A
                              + E(q * b3k / wm2) * Bl3A + E(q * b4k / wm2) * Bl4A)
                             * (0.78f + 0.22f * wmod);
                    lr += _palR[ui] * bl;
                    lg += _palG[ui] * bl;
                    lb += _palB[ui] * bl;
                }

                // ---------------- aurora ribbons ----------------
                // Outer ribbons (the ones that run outside the rim) only appear in thinking /
                // final — that was an explicit product decision. The *inner* ones are the volume
                // light inside the capsule and belong to the artwork in every state; gating them
                // on `neon` left the listening frame with a dead, flat interior.
                {
                    float fu = u * LN - ui;
                    // Focus window for the inner ribbons only: the volume light must sit in the
                    // right-hand third and low, hugging the contour, not wrap the whole capsule.
                    float gate = Smooth((lx - gx0) * gxInv) * gyf;
                    if (working) gate = Lerp(gate, 1f, wt);
                    for (int k = 0; k < RIB; k++)
                    {
                        float kI = RInner[k] ? innerK : neon;
                        if (kI <= 0.004f) continue;
                        float o0 = _ribOff[k][ui], w0 = _ribWid[k][ui];
                        float off = o0 + (_ribOff[k][ui + 1] - o0) * fu;
                        float wid = w0 + (_ribWid[k][ui + 1] - w0) * fu;
                        float q = (d - off) / wid;
                        float q2 = q * q;
                        if (q2 > 12f) continue;
                        float I = ExpTab[(int)(q2 * 256f)] * RInten[k] * kI;
                        if (RInner[k]) I *= gate;
                        lr += _ribR[k][ui] * I;
                        lg += _ribG[k][ui] * I;
                        lb += _ribB[k][ui] * I;
                    }
                }

                // ---------------- interior volume light ----------------
                if (d < 1f)
                {
                    // Slight inner darkening near the rim: it lifts the hot line off the body and
                    // gives the tube a hint of thickness, instead of a flat fill meeting a line.
                    float bdk = 0.82f + 0.18f * Smooth(-d * (1f / 9f));
                    float mask = Smooth((-d - 1.5f) * (1f / 12f));
                    if (mask > 0f)
                    {
                        float den = mask * cloudK;
                        for (int i = 0; i < _nBlobs; i++)
                        {
                            int bi = i * 7;
                            float cdx = lx - _blobs[bi];
                            float cdy = ly - _blobs[bi + 1];
                            float r = _blobs[bi + 2];
                            float qq = (cdx * cdx + cdy * cdy) / (r * r);
                            if (qq > 15f) continue;
                            float I = ExpTab[(int)(qq * 256f)] * _blobs[bi + 3] * den;
                            lr += _blobs[bi + 4] * I;
                            lg += _blobs[bi + 5] * I;
                            lb += _blobs[bi + 6] * I;
                        }
                    }

                    lr += baseR * bdk; lg += baseG * bdk; lb += baseB * bdk;
                }

                // Old glass microphone orb replaced by the shared aurora thinking ball.
                AddAuroraBall(lx, ly, OrbX, CCY, OrbR, ref lr, ref lg, ref lb);

                // ---------------- working ball: flowing interior light ----------------
                if (working && wt > 0.004f)
                {
                    float br = MathF.Sqrt(bdx * bdx + bdy * bdy);
                    if (br < BallR + 1f)
                    {
                        float rn = Math.Clamp(br / BallR, 0f, 1f);
                        float ang = MathF.Atan2(bdy, bdx);
                        float ua = ang / TAU;
                        float edge = Smooth(Math.Clamp((1f - rn) * 2.8f, 0f, 1f));
                        float t = _phase;

                        // Soft aurora wash in the background of the ball.
                        float sw = 0.5f + 0.5f * MathF.Sin(3f * ang + 7.5f * rn - t * 1.1f + 1.3f * MathF.Sin(rn * 4f - t * 0.4f));
                        float wash = MathF.Pow(sw, 2.5f) * 0.30f * edge * wt;
                        BallPaletteRaw(ua + 0.10f * MathF.Sin(rn * 5f - t * 0.5f) + 0.22f, out float wr, out float wg, out float wb);
                        lr += wr * wash; lg += wg * wash; lb += wb * wash;

                        // Ribbon 1: main orbiting current.
                        float a1 = ang + t * 0.085f;
                        float rad1 = 0.56f + 0.20f * MathF.Sin(2f * a1 + 0.4f) + 0.05f * MathF.Sin(4f * a1 - t * 0.33f);
                        float wd1 = 0.075f + 0.030f * MathF.Sin(3f * a1 + 1.1f);
                        float q1 = (rn - rad1) / wd1;
                        float bd1 = E(q1 * q1);
                        float hl1 = E(q1 * q1 * 0.22f);
                        float amt1 = (bd1 * 0.95f + hl1 * 0.28f) * (0.55f + 0.45f * (0.5f + 0.5f * MathF.Sin(2f * a1 + 0.7f))) * edge * wt;
                        BallPaletteRaw(ua + 0.06f * MathF.Sin(3f * a1) + 0.18f, out float r1c, out float g1c, out float b1c);
                        lr += r1c * amt1 * 1.10f; lg += g1c * amt1 * 1.10f; lb += b1c * amt1 * 1.15f;
                        float wh1 = MathF.Pow(bd1, 3f) * 0.28f * edge * wt;
                        lr += wh1; lg += wh1; lb += wh1;

                        // Ribbon 2: counter-rotating outer band.
                        float a2 = -ang + t * 0.060f;
                        float rad2 = 0.76f + 0.12f * MathF.Sin(3f * a2 + 1.8f) + 0.04f * MathF.Sin(5f * a2 + t * 0.30f);
                        float wd2 = 0.060f + 0.022f * MathF.Sin(2f * a2 + 0.3f);
                        float q2 = (rn - rad2) / wd2;
                        float bd2 = E(q2 * q2);
                        float hl2 = E(q2 * q2 * 0.22f);
                        float amt2 = (bd2 * 0.85f + hl2 * 0.22f) * (0.55f + 0.45f * (0.5f + 0.5f * MathF.Sin(3f * a2 + 2.1f))) * edge * wt;
                        BallPaletteRaw(-ua + 0.34f + 0.05f * MathF.Sin(4f * a2), out float r2c, out float g2c, out float b2c);
                        lr += r2c * amt2 * 1.05f; lg += g2c * amt2 * 1.05f; lb += b2c * amt2 * 1.10f;
                        float wh2 = MathF.Pow(bd2, 3f) * 0.24f * edge * wt;
                        lr += wh2; lg += wh2; lb += wh2;

                        // Ribbon 3: thin bright inner thread.
                        float a3 = ang - t * 0.130f;
                        float rad3 = 0.30f + 0.10f * MathF.Sin(3f * a3 + 0.9f) + 0.04f * MathF.Sin(5f * a3 + t * 0.41f);
                        float wd3 = 0.040f + 0.015f * MathF.Sin(3f * a3 + 0.7f);
                        float q3 = (rn - rad3) / wd3;
                        float bd3 = E(q3 * q3);
                        float amt3 = bd3 * (0.55f + 0.45f * (0.5f + 0.5f * MathF.Sin(2f * a3 + 1.2f))) * edge * wt;
                        BallPaletteRaw(ua + 0.53f + 0.04f * MathF.Sin(2f * a3), out float r3c, out float g3c, out float b3c);
                        lr += r3c * amt3 * 0.95f; lg += g3c * amt3 * 0.95f; lb += b3c * amt3 * 1.00f;

                        // Drifting hot-spot + glass highlight.
                        float hxc = MathF.Cos(_phase * 0.65f) * BallR * 0.34f;
                        float hyc = MathF.Sin(_phase * 0.65f) * BallR * 0.27f;
                        float hdx = bdx - hxc, hdy = bdy - hyc;
                        float core = E((hdx * hdx + hdy * hdy) * (1f / (BallR * BallR * 0.075f)));
                        lr += core * 0.18f * wt; lg += core * 0.26f * wt; lb += core * 0.38f * wt;

                        float spx2 = bdx + BallR * 0.30f;
                        float spy2 = bdy + BallR * 0.40f;
                        float spec2 = E((spx2 * spx2 / 1.7f + spy2 * spy2 / 0.6f) * (1f / (BallR * BallR * 0.022f)));
                        lr += spec2 * 0.26f * wt; lg += spec2 * 0.30f * wt; lb += spec2 * 0.36f * wt;
                    }
                }

                // ---------------- tone-map + premultiply ----------------
                // Fade the whole field to zero before the cull boundary so the outermost bloom
                // tail does not end on a hard circle.
                if (d > fadeOut0)
                {
                    float fd = 1f - Smooth((d - fadeOut0) * fadeInv);
                    lr *= fd; lg *= fd; lb *= fd;
                }

                // Over black the layered window shows exactly C, so C has to carry the whole
                // sRGB-encoded light. v14 also multiplied C by alpha, which squares the displayed
                // value — that is what made the bloom read small and grey. C ≤ A still holds
                // because Lin2Srgb is monotonic and alpha already tracks max(r,g,b).
                float alpha;
                if (d < 0f)
                {
                    alpha = 1f;
                }
                else
                {
                    float m = lr > lg ? lr : lg;
                    if (lb > m) m = lb;
                    alpha = Lin2Srgb(m);
                }

                float a8 = alpha * 255f + 0.5f;
                dst[o] = (byte)(Lin2Srgb(lb) * 255f + 0.5f);
                dst[o + 1] = (byte)(Lin2Srgb(lg) * 255f + 0.5f);
                dst[o + 2] = (byte)(Lin2Srgb(lr) * 255f + 0.5f);
                dst[o + 3] = (byte)a8;
            }
        });
    }

    // ------------------------------------------------------------------ working state (v19)
    //
    // Working mode has its own, deliberately simple visual family:
    //   * expanded: a plain dark capsule (same place as the listening capsule) with the glowing
    //     thinking ball sitting on its left, where the microphone orb used to be;
    //   * collapse: stage A — the capsule retracts into that left ball; stage B — the ball
    //     glides from the left slot to the screen centre and grows slightly;
    //   * hover: the same path in reverse.
    //
    // The old perimeter aurora is NOT used here (the user asked to keep it, but not for working
    // capsules). It remains intact in RenderField() and in git history (commit 361e8a6).
    private void RenderWorkField()
    {
        int w2 = _w2, h2 = _h2;
        byte[] dst = _fldPx!;
        float inv = 1f / _pxPerLogical;

        float p = Math.Clamp(_workMorph, 0f, 1f);
        float a = Smooth(Math.Clamp(p / 0.55f, 0f, 1f));             // stage A: capsule → left ball
        float b = Smooth(Math.Clamp((p - 0.55f) / 0.45f, 0f, 1f));   // stage B: ball glides to centre
        bool capOn = b <= 0.0001f;
        float capLeft = Lerp(PX0, OrbX, a);       // equals the real capsule at a=0, the ball at a=1
        float capRight = Lerp(PX1, OrbX, a);
        float capRad = Lerp(PR, OrbR, a);
        float capMid = (capLeft + capRight) * 0.5f;
        float capHalf = (capRight - capLeft) * 0.5f;
        float capK = 1f - a;
        float ballCx = Lerp(OrbX, BallX, b);
        float ballR = Lerp(OrbR, BallR, b);

        float hotK = 1f / (HotSig * HotSig);
        float siK = 1f / (SkinInSig * SkinInSig);
        float ihK = 1f / (InnerHaloSig * InnerHaloSig);
        const float b1k = 1f / (Bl1S * Bl1S), b2k = 1f / (Bl2S * Bl2S);
        const float b3k = 1f / (Bl3S * Bl3S), b4k = 1f / (Bl4S * Bl4S);

        // Understated, static rim colours (no flowing aurora on the working capsule).
        float rimLr = Srgb2LinB(118), rimLg = Srgb2LinB(196), rimLb = Srgb2LinB(255);
        float rimRr = Srgb2LinB(180), rimRg = Srgb2LinB(160), rimRb = Srgb2LinB(255);

        Parallel.For(0, h2, y =>
        {
            float ly = (y + 0.5f) * inv;
            float dy = ly - CCY;
            int rowBase = y * w2 * 4;

            for (int x = 0; x < w2; x++)
            {
                float lx = (x + 0.5f) * inv;
                int o = rowBase + x * 4;
                float lr = 0f, lg = 0f, lb = 0f;

                float wdx = lx - ballCx, wdy = ly - CCY;
                float rho = MathF.Sqrt(wdx * wdx + wdy * wdy);
                float db = rho - ballR;
                float dc = 1e9f;
                if (capOn)
                {
                    float cqx = MathF.Abs(lx - capMid) - capHalf;
                    if (cqx < 0f) cqx = 0f;
                    dc = MathF.Sqrt(cqx * cqx + dy * dy) - capRad;
                }

                if ((!capOn || dc > CullDist) && db > CullDist)
                {
                    dst[o] = 0; dst[o + 1] = 0; dst[o + 2] = 0; dst[o + 3] = 0;
                    continue;
                }

                // ---------------- simple working capsule ----------------
                if (capOn)
                {
                    if (dc < 0f)
                    {
                        float ty = Smooth((ly - PillY) / PillH);
                        float baseR = Lerp(Srgb2LinB(229), Srgb2LinB(244), ty);
                        float baseG = Lerp(Srgb2LinB(238), Srgb2LinB(235), ty);
                        float baseB = Srgb2LinB(255);
                        float bdk = 0.82f + 0.18f * Smooth(Math.Clamp(-dc * (1f / 9f), 0f, 1f));
                        lr += baseR * bdk; lg += baseG * bdk; lb += baseB * bdk;
                    }

                    if (capK > 0.003f && dc < CullDist)
                    {
                        float adc = MathF.Abs(dc);
                        float w = Math.Clamp((lx - (capLeft - capRad)) /
                                             MathF.Max(1f, (capRight + capRad) - (capLeft - capRad)), 0f, 1f);
                        float ww = Smooth(w);
                        float rimR = Lerp(rimLr, rimRr, ww);
                        float rimG = Lerp(rimLg, rimRg, ww);
                        float rimB = Lerp(rimLb, rimRb, ww);

                        // A thin static rim: no travelling highlights and no perimeter ribbons.
                        float hot = E(adc * adc * hotK) * HotAmp * 0.80f * capK;
                        lr += rimR * hot; lg += rimG * hot; lb += rimB * hot;
                        if (dc > 0f)
                        {
                            float q = dc * dc;
                            float bl = (E(q * b1k) * Bl1A + E(q * b2k) * Bl2A
                                      + E(q * b3k) * Bl3A + E(q * b4k) * Bl4A) * 0.70f * capK;
                            lr += rimR * bl; lg += rimG * bl; lb += rimB * bl;
                        }
                        else
                        {
                            float si = (E(dc * dc * siK) * SkinInAmp + E(dc * dc * ihK) * InnerHaloAmp) * 0.65f * capK;
                            lr += rimR * si; lg += rimG * si; lb += rimB * si;
                        }
                    }
                }

                // Shared aurora thinking ball: sits at the left slot while expanded, then glides
                // to the centre. Its interior uses Cartesian flow fields only (no polar origin).
                AddAuroraBall(lx, ly, ballCx, CCY, ballR, ref lr, ref lg, ref lb);

                bool inside = (capOn && dc < 0f) || db < 0f;
                float alpha;
                if (inside)
                {
                    alpha = 1f;
                }
                else
                {
                    float m = lr > lg ? lr : lg;
                    if (lb > m) m = lb;
                    alpha = Lin2Srgb(m);
                }

                dst[o] = (byte)(Lin2Srgb(lb) * 255f + 0.5f);
                dst[o + 1] = (byte)(Lin2Srgb(lg) * 255f + 0.5f);
                dst[o + 2] = (byte)(Lin2Srgb(lr) * 255f + 0.5f);
                dst[o + 3] = (byte)(alpha * 255f + 0.5f);
            }
        });
    }

    /// <summary>One soft, gently waving band across the orb interior.</summary>
    private static float OrbBand(float x, float y, float angle, float offset, float width, float freq, float wobble, float amp)
    {
        float ca = MathF.Cos(angle), sa = MathF.Sin(angle);
        float n = x * sa - y * ca;
        float t = x * ca + y * sa;
        float w = wobble * MathF.Sin(t * freq + angle * 2.1f);
        float q = (n - offset - w) / width;
        return E(q * q) * amp;
    }

    // ------------------------------------------------------------------ shared aurora thinking ball
    //
    // Used by every capsule state (replaces the old microphone orb) and by Working mode.
    // Its interior is built from Cartesian, domain-warped flow fields — NO polar angle around
    // the centre, so there is no convergence point / pinwheel at the middle. The body is a
    // brighter "liquid aurora" gradient instead of the old dark navy fill.
    private void AddAuroraBall(float lx, float ly, float cx, float cy, float rad,
        ref float lr, ref float lg, ref float lb)
    {
        float dx = lx - cx, dy = ly - cy;
        float rho = MathF.Sqrt(dx * dx + dy * dy);
        float d = rho - rad;
        if (d > CullDist) return;

        float br = 0f, bg = 0f, bb = 0f;
        float nx = dx / rad, ny = dy / rad;
        float rn = Math.Clamp(rho / rad, 0f, 1f);
        float t = _phase;

        if (d < 0f)
        {
            // Thick, layered aurora curtain: a bright cyan → blue-violet → magenta liquid body,
            // shaded by broad flowing light/dark veils then lifted by soft colour pools and a
            // few thick highlights. Everything is built from Cartesian fields — no polar angle.
            float vy = Math.Clamp(ny * 0.5f + 0.5f, 0f, 1f);
            float cR = Lerp(Srgb2LinB(50), Srgb2LinB(88), vy);
            float cG = Lerp(Srgb2LinB(180), Srgb2LinB(64), vy);
            float cB = Lerp(Srgb2LinB(255), Srgb2LinB(230), vy);
            float wxh = MathF.Pow(Math.Clamp(nx * 0.5f + 0.5f, 0f, 1f), 1.1f) * 0.70f;
            cR = Lerp(cR, Srgb2LinB(220), wxh);
            cG = Lerp(cG, Srgb2LinB(85), wxh);
            cB = Lerp(cB, Srgb2LinB(240), wxh);
            float bright = 0.70f + 0.25f * (1f - rn * 0.60f);

            float wx = nx * 1.8f + 0.55f * MathF.Sin(ny * 2.7f + t * 0.55f);
            float wy = ny * 1.8f + 0.55f * MathF.Sin(nx * 2.2f - t * 0.45f + 0.8f);
            float q1 = wx * 1.25f + wy * 0.70f + t * 0.32f;
            float q2 = wy * 1.45f - wx * 0.40f - t * 0.25f + 1.2f;
            float s1 = MathF.Sin(q1), s2 = MathF.Sin(q2);
            float band1 = MathF.Pow(Math.Clamp((s1 + 0.1f) / 0.8f + 0.5f, 0f, 1f), 1.6f);
            float band2 = MathF.Pow(Math.Clamp(s2 / 0.8f + 0.5f, 0f, 1f), 1.8f);
            float shade = 0.38f + 0.62f * (0.6f * band1 + 0.4f * band2);
            float baseK = bright * shade * 1.2f;
            br += cR * baseK; bg += cG * baseK; bb += cB * baseK;

            // Soft drifting colour pools (mesh-gradient-like) give the sphere depth.
            float bx1 = -0.28f + 0.10f * MathF.Sin(t * 0.40f);
            float by1 = -0.30f + 0.08f * MathF.Cos(t * 0.33f);
            float dx1 = nx - bx1, dy1 = ny - by1;
            float pool1 = E((dx1 * dx1 + dy1 * dy1) / (0.55f * 0.55f)) * 0.30f;
            br += pool1 * Srgb2LinB(60); bg += pool1 * Srgb2LinB(230); bb += pool1 * Srgb2LinB(255);

            float bx2 = 0.32f + 0.08f * MathF.Cos(t * 0.37f + 1f);
            float by2 = 0.30f + 0.08f * MathF.Sin(t * 0.30f + 2f);
            float dx2 = nx - bx2, dy2 = ny - by2;
            float pool2 = E((dx2 * dx2 + dy2 * dy2) / (0.50f * 0.50f)) * 0.28f;
            br += pool2 * Srgb2LinB(255); bg += pool2 * Srgb2LinB(90); bb += pool2 * Srgb2LinB(235);

            // Thick soft highlights riding the two veil fields (accent only — not thin wires).
            float h1 = E((s1 - 0.35f) * (s1 - 0.35f) / (0.45f * 0.45f)) * 0.22f;
            float h2 = E((s2 + 0.20f) * (s2 + 0.20f) / (0.40f * 0.40f)) * 0.16f;
            br += h1 * Srgb2LinB(220) + h2 * Srgb2LinB(255);
            bg += h1 * Srgb2LinB(250) + h2 * Srgb2LinB(190);
            bb += h1 * Srgb2LinB(255) + h2 * Srgb2LinB(250);
        }

        // Rim + wider, breathing halo. The bright part stays a thin line; the soft outer halo
        // has a larger radius and its width changes slowly around the contour.
        float ub = (MathF.Atan2(dy, dx) + HALF_PI) / TAU;
        ub -= MathF.Floor(ub);
        int ui = (int)(ub * LN);
        if (ui < 0) ui = 0; else if (ui > LN - 1) ui = LN - 1;

        float hotK = 1f / (HotSig * HotSig);
        float siK = 1f / (SkinInSig * SkinInSig);
        float ihK = 1f / (InnerHaloSig * InnerHaloSig);
        const float b1k = 1f / (Bl1S * Bl1S), b2k = 1f / (Bl2S * Bl2S);
        const float b3k = 1f / (Bl3S * Bl3S), b4k = 1f / (Bl4S * Bl4S);
        float fadeOut0 = CullDist - FadeBand;
        float fadeInv = 1f / FadeBand;

        float ad = MathF.Abs(d);
        float ra = _rimA[ui];
        // Softer, coloured edge for the orb: the glowing halo should dominate, not a hard white
        // outline separating the ball from its own light.
        float hot = E(ad * ad * hotK) * HotAmp * ra * 0.52f;
        br += _palR[ui] * hot; bg += _palG[ui] * hot; bb += _palB[ui] * hot;

        if (d > 0f)
        {
            float q = d * d;
            float wmod = 0.78f + 0.32f * MathF.Sin(TAU * 2f * ub + t * 0.42f + 0.6f)
                        + 0.12f * MathF.Sin(TAU * 5f * ub - t * 0.31f + 1.7f);
            wmod = Math.Clamp(wmod, 0.48f, 1.35f);
            float wm2 = wmod * wmod;
            float bl = E(q * b1k / wm2) * Bl1A + E(q * b2k / wm2) * Bl2A
                     + E(q * b3k / wm2) * Bl3A + E(q * b4k / wm2) * Bl4A;
            bl *= (0.78f + 0.22f * wmod) * 1.25f;
            br += _palR[ui] * bl; bg += _palG[ui] * bl; bb += _palB[ui] * bl;
        }
        else
        {
            float si = E(d * d * siK) * SkinInAmp + E(d * d * ihK) * InnerHaloAmp;
            br += _palR[ui] * si; bg += _palG[ui] * si; bb += _palB[ui] * si;
        }

        if (d > fadeOut0)
        {
            float fd = 1f - Smooth((d - fadeOut0) * fadeInv);
            br *= fd; bg *= fd; bb *= fd;
        }

        // The orb is an opaque, complete little world of its own. On the light capsule base an
        // additive blend would wash it out to white, so replace the capsule under its disc.
        if (d < 0f) { lr = br; lg = bg; lb = bb; }
        else { lr += br; lg += bg; lb += bb; }
    }

    private void BuildClouds(float k)
    {
        float ph = _phase;
        int n = 0;

        void Add(float x, float y, float r, float a, float cr, float cg, float cb)
        {
            int i = n * 7;
            _blobs[i] = x;
            _blobs[i + 1] = y;
            _blobs[i + 2] = r;
            _blobs[i + 3] = a * k;
            _blobs[i + 4] = cr;
            _blobs[i + 5] = cg;
            _blobs[i + 6] = cb;
            n++;
        }

        // Kept small and pushed to the right: these are the "colour that fills the cap", not a
        // general body wash. v14 used r = 26…40 px at 2x the amplitude, which flooded the whole
        // capsule and washed the #3b3e56 body out to pale lilac.
        Add(PillX + PillW * 0.80f + 8f * MathF.Sin(ph * 0.31f),
            CCY + 14f + 5f * MathF.Sin(ph * 0.23f + 1.1f),
            26f, 0.10f, 0.55f, 0.22f, 1.00f);       // violet mass, bottom right
        Add(PillX + PillW * 0.94f,
            CCY + 4f + 4f * MathF.Sin(ph * 0.27f + 2.4f),
            18f, 0.12f, 1.00f, 0.35f, 0.85f);       // magenta near the right cap
        Add(PillX + PillW * 0.86f,
            PillY + 7f,
            16f, 0.06f, 0.25f, 1.00f, 0.62f);       // mint at the top right
        Add(PillX + PillW * 0.58f + 8f * MathF.Sin(ph * 0.17f + 3.3f),
            CCY + 22f,
            24f, 0.05f, 0.20f, 0.62f, 1.00f);       // cyan wash along the bottom
        Add(PillX + 34f,
            CCY + 2f,
            20f, 0.04f, 0.30f, 0.46f, 1.00f);       // blue ambience around the orb
        Add(PillX + PillW * 0.22f,
            PillY + 6f,
            16f, 0.02f, 0.95f, 0.40f, 0.92f);       // faint pink top left

        _nBlobs = n;
    }

    // ------------------------------------------------------------------ crisp vector layer

    private void RenderVectorLayer()
    {
        using var g = Graphics.FromImage(_vec!);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        float s = _pxPerLogical;

        if (_mode == Mode.Working)
        {
            DrawTexts(g, s);           // fades out as the capsule collapses into the ball
            if (_workHover && _workMorph > 0.65f) DrawWorkTip(g, s);
            return;
        }

        if (_replyRevealActive && _mode == Mode.Reply)
        {
            float a = 1f - Smooth(Math.Clamp(_workMorph / 0.5f, 0f, 1f));
            if (a > 0.01f) { DrawDivider(g, s, a); DrawReplyText(g, s, a); }
            return;
        }

        DrawDivider(g, s);
        DrawTexts(g, s);
        if (_mode == Mode.Listening || _mode == Mode.Thinking) DrawRightWidgets(g, s);
        g.Dispose();                  // release GDI+ before the LockBits alpha scale
        ApplyListenFade();
    }

    /// <summary>
    /// Reply → follow-up listening hand-off: the snapshot of the reply layer dissolves out, then
    /// the new listening title / waveform emerges. The capsule and field never disappear — the
    /// field's own _neon/_orbRing smoothing does the glow change.
    /// </summary>
    private void ApplyListenFade()
    {
        if (!_listenFadeActive || _vec == null || _vecPrev == null) return;
        // Two restrained phases instead of an overlapping ghost of both titles: reply text
        // gently dissolves (first 42%), then the listening title + waveform emerge (rest).
        float u = Math.Clamp(_listenFade, 0f, 1f);
        float oldA, newA;
        if (u < 0.42f) { oldA = 1f - Smooth(u / 0.42f); newA = 0f; }
        else { oldA = 0f; newA = Smooth((u - 0.42f) / 0.58f); }
        if (newA < 0.999f) MultiplyVectorAlpha(newA);
        if (oldA > 0.001f)
        {
            using var gg = Graphics.FromImage(_vec);
            gg.CompositingMode = CompositingMode.SourceOver;
            using var ia = new ImageAttributes();
            var cm = new ColorMatrix
            {
                Matrix00 = oldA, Matrix11 = oldA, Matrix22 = oldA, Matrix33 = oldA
            };
            ia.SetColorMatrix(cm);
            gg.DrawImage(_vecPrev, new Rectangle(0, 0, _vec.Width, _vec.Height),
                0, 0, _vec.Width, _vec.Height, GraphicsUnit.Pixel, ia);
        }
    }

    private void MultiplyVectorAlpha(float a)
    {
        if (_vec == null || _vecPx == null) return;
        var data = _vec.LockBits(new Rectangle(0, 0, _vec.Width, _vec.Height),
            ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            int n = data.Stride * _vec.Height;
            Marshal.Copy(data.Scan0, _vecPx, 0, n);
            for (int i = 0; i < n; i++) _vecPx[i] = (byte)(_vecPx[i] * a + 0.5f);
            Marshal.Copy(_vecPx, 0, data.Scan0, n);
        }
        finally { _vec.UnlockBits(data); }
    }

    private void DrawDivider(Graphics g, float s, float alpha = 1f)
    {
        float x = (PillX + 77f) * s;
        using var pen = new Pen(Color.FromArgb((int)(80 * alpha), 79, 100, 163), 1.15f * s);
        g.DrawLine(pen, x, (PillY + 20f) * s, x, (PillY + 49f) * s);
    }

    private void DrawTexts(Graphics g, float s)
    {
        if (_mode == Mode.Reply)
        {
            DrawReplyText(g, s);
            return;
        }

        bool working = _mode == Mode.Working;
        bool wide = _mode == Mode.Final || _mode == Mode.Notice || _mode == Mode.Reply || working;
        float textLeft = (PillX + 88f) * s;
        float textRight = wide ? (PillX + PillW - 16f) * s : (PillX + 206f) * s;
        float avail = textRight - textLeft;
        if (avail < 10f * s) return;

        float alphaK = working ? 1f - Smooth(Math.Clamp(_workMorph / 0.5f, 0f, 1f)) : 1f;
        if (alphaK < 0.02f) return;
        bool hasSub = !string.IsNullOrEmpty(_subtitle);

        float titlePx = ((_mode == Mode.Final || _mode == Mode.Reply) ? 15.5f : (working ? 16f : 17.5f)) * s;
        float titleTop = hasSub ? (PillY + 9f) * s : (PillY + (PillH - 23f) * 0.5f) * s;
        using (var titleFont = FitFont(g, _title, "Microsoft YaHei UI", FontStyle.Bold, titlePx, avail, 10.5f * s))
        using (var tb = new SolidBrush(Color.FromArgb((int)(255 * alphaK), 55, 70, 102)))
        using (var fmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center
        })
        {
            g.DrawString(_title, titleFont, tb, new RectangleF(textLeft, titleTop, avail, 23f * s), fmt);
        }

        if (hasSub)
        {
            using (var subFont = working
                       ? FitFont(g, _subtitle, "Microsoft YaHei UI", FontStyle.Regular, 10f * s, avail, 8.2f * s)
                       : new Font("Microsoft YaHei UI", 10f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var sb = new SolidBrush(Color.FromArgb((int)(255 * alphaK), 84, 100, 130)))
            using (var fmt = new StringFormat(StringFormatFlags.NoWrap)
            {
                Trimming = StringTrimming.EllipsisCharacter,
                LineAlignment = StringAlignment.Center
            })
            {
                g.DrawString(_subtitle, subFont, sb, new RectangleF(textLeft, (PillY + 34f) * s, avail, 16f * s), fmt);
            }
        }
    }

    /// <summary>
    /// Reply text: larger than the other states. If it overflows the text slot it becomes a
    /// slow horizontal ticker (hold, scroll to the end while the TTS is reading, then stay).
    /// </summary>
    private void DrawReplyText(Graphics g, float s, float alphaK = 1f)
    {
        float textLeft = (PillX + 88f) * s;
        float avail = (PillW - 88f - 16f) * s;
        float px = 19.5f * s;
        using var font = new Font("Microsoft YaHei UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
        using var tb = new SolidBrush(Color.FromArgb((int)(255 * alphaK), 55, 70, 102));
        using var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        fmt.Trimming = StringTrimming.None;
        fmt.LineAlignment = StringAlignment.Center;

        float textH = 30f * s;
        float top = (PillY + (PillH - 30f) * 0.5f) * s;
        float width = g.MeasureString(_title, font, new SizeF(100000f, 1000f), fmt).Width;
        float maxOff = width - avail;
        if (maxOff <= 0.5f)
        {
            g.DrawString(_title, font, tb, new RectangleF(textLeft, top, avail, textH), fmt);
            return;
        }

        // Not a single line: first try a calm static two-line reply (the preferred layout).
        // Try progressively smaller type so moderately long answers still avoid a ticker.
        var wrap = (StringFormat)StringFormat.GenericTypographic.Clone();
        wrap.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;     // wrap allowed
        wrap.Trimming = StringTrimming.None;
        wrap.LineAlignment = StringAlignment.Center;
        foreach (float logicalPx in new[] { 19.5f, 17.5f, 16.0f })
        {
            using var twoFont = new Font("Microsoft YaHei UI", logicalPx * s, FontStyle.Bold, GraphicsUnit.Pixel);
            float lineH = twoFont.GetHeight(g);
            var layout = g.MeasureString(_title, twoFont, new SizeF(avail, 10000f), wrap);
            int lines = Math.Max(1, (int)MathF.Round(layout.Height / lineH));
            if (lines <= 2)
            {
                float blockH = lineH * 2f;
                g.DrawString(_title, twoFont, tb,
                    new RectangleF(textLeft, CCY * s - blockH * 0.5f, avail, blockH + 1f), wrap);
                return;
            }
        }

        // Only when it cannot fit two lines at all: the slow single-line ticker, now with
        // soft alpha fades at both ends instead of a hard clipping line.
        float t = (float)_replyScrollTime;
        const float hold = 0.7f;
        float dur = Math.Clamp(_title.Length * 0.20f, 2.0f, 18.0f);
        float u = Math.Clamp((t - hold) / dur, 0f, 1f);
        float offset = maxOff * u;

        var state = g.Save();
        g.SetClip(new RectangleF(textLeft, (PillY + 2f) * s, avail, (PillH - 4f) * s));
        var drawRect = new RectangleF(textLeft - offset, top, width + 20f * s, textH);
        if (offset <= 0.5f)
        {
            g.DrawString(_title, font, tb, drawRect, fmt);
        }
        else
        {
            float fade = Math.Min(26f * s, avail * 0.20f);
            Color ink = Color.FromArgb((int)(255 * alphaK), 55, 70, 102);
            Color clear = Color.FromArgb(0, 55, 70, 102);
            using var gb = new LinearGradientBrush(
                new RectangleF(textLeft, top, avail, textH), clear, clear, 0f);
            gb.InterpolationColors = new ColorBlend(4)
            {
                Colors = new[] { clear, ink, ink, clear },
                Positions = new[] { 0f, fade / avail, 1f - fade / avail, 1f }
            };
            g.DrawString(_title, font, gb, drawRect, fmt);
        }
        g.Restore(state);
    }

    private static Font FitFont(Graphics g, string text, string family, FontStyle style, float px, float maxWidth, float minPx)
    {
        float size = px;
        using var fmt = new StringFormat(StringFormatFlags.NoWrap);
        while (size > minPx)
        {
            var f = new Font(family, size, style, GraphicsUnit.Pixel);
            float w = g.MeasureString(text, f, new SizeF(maxWidth + 400, 1000), fmt).Width;
            if (w <= maxWidth - 2) return f;
            f.Dispose();
            size -= 0.5f;
        }
        return new Font(family, minPx, style, GraphicsUnit.Pixel);
    }

    /// <summary>
    /// Tiny hover bubble above the working ball. It never changes the ball/capsule geometry —
    /// it only shows the latest step underneath the cursor.
    /// </summary>
    private void DrawWorkTip(Graphics g, float s)
    {
        const float boxW = 312f, boxH = 37f;
        float boxX = CCX - boxW * 0.5f, boxY = PillY - boxH - 10f;
        using (var path = RoundedRect(new RectangleF(boxX * s, boxY * s, boxW * s, boxH * s), 12f * s))
        using (var bg = new SolidBrush(Color.FromArgb(245, 248, 250, 255)))
        using (var pen = new Pen(Color.FromArgb(150, 144, 167, 225), 1.0f * s))
        {
            g.FillPath(bg, path);
            g.DrawPath(pen, path);
        }

        float tx = boxX + 14f, tw = boxW - 28f;
        using (var titleFont = FitFont(g, _title, "Microsoft YaHei UI", FontStyle.Bold, 11.5f * s, tw * s, 8.5f * s))
        using (var tb = new SolidBrush(Color.FromArgb(255, 55, 70, 102)))
        using (var fmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center
        })
        {
            g.DrawString(_title, titleFont, tb, new RectangleF(tx * s, (boxY + 3f) * s, tw * s, 15f * s), fmt);
        }

        using (var subFont = FitFont(g, _subtitle, "Microsoft YaHei UI", FontStyle.Regular, 8.8f * s, tw * s, 7.4f * s))
        using (var sb = new SolidBrush(Color.FromArgb(255, 84, 100, 130)))
        using (var fmt = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center
        })
        {
            g.DrawString(_subtitle, subFont, sb, new RectangleF(tx * s, (boxY + 18.5f) * s, tw * s, 14f * s), fmt);
        }
    }

    private void DrawMic(Graphics g, float s)
    {
        float R = OrbR * s;
        float cx = OrbX * s, cy = OrbY * s;

        using (var halo = new GraphicsPath())
        {
            halo.AddEllipse(cx - 0.44f * R, cy - 0.54f * R, 0.88f * R, 1.00f * R);
            using var hb = new PathGradientBrush(halo)
            {
                CenterColor = Color.FromArgb(80, 255, 255, 255),
                SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) }
            };
            g.FillPath(hb, halo);
        }

        float cw = 0.30f * R, chh = 0.52f * R;
        using (var wb = new SolidBrush(Color.White))
        using (var cp = RoundedRect(new RectangleF(cx - cw / 2f, cy - 0.48f * R, cw, chh), cw / 2f))
            g.FillPath(wb, cp);

        using var pen = new Pen(Color.White, MathF.Max(1.7f, 0.118f * R))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawArc(pen, cx - 0.34f * R, cy - 0.25f * R, 0.68f * R, 0.60f * R, 0, 180);
        g.DrawLine(pen, cx, cy + 0.34f * R, cx, cy + 0.54f * R);
        g.DrawLine(pen, cx - 0.19f * R, cy + 0.54f * R, cx + 0.19f * R, cy + 0.54f * R);
    }

    private void DrawRightWidgets(Graphics g, float s)
    {
        float cy = CCY * s;
        bool listening = _mode == Mode.Listening;

        // ---------------- waveform ----------------
        // Reference: 12 bars spanning logical x 231…288, ~3.6 px wide with a 5.2 px pitch.
        const int bars = 12;
        float bw = 2.9f * s, gap = 2.9f * s;
        float total = bars * bw + (bars - 1) * gap;
        // Centred in the remaining right-hand area. The old sparkle + three-dot ornaments were
        // decorative only (no click handlers); removed.
        float x0 = (PillX + 263f) * s - total / 2f;

        float[] env = { 0.10f, 0.34f, 0.62f, 0.90f, 1.00f, 0.86f, 0.94f, 0.62f, 0.40f, 0.24f, 0.12f, 0.06f };

        for (int i = 0; i < bars; i++)
        {
            float t = i / (float)(bars - 1);
            float amp = env[i];
            if (listening) amp *= 0.62f + 0.38f * MathF.Abs(MathF.Sin(_phase * 2.6f + i * 0.55f));

            float h = (2.6f + 25f * amp) * s;
            Color col;
            if (t < 0.34f) col = Mix(Color.FromArgb(30, 177, 233), Color.FromArgb(74, 108, 238), t / 0.34f);
            else if (t < 0.62f) col = Mix(Color.FromArgb(74, 108, 238), Color.FromArgb(158, 87, 234), (t - 0.34f) / 0.28f);
            else col = Mix(Color.FromArgb(158, 87, 234), Color.FromArgb(236, 87, 196), (t - 0.62f) / 0.38f);

            float bx = x0 + i * (bw + gap);
            using (var gb = new SolidBrush(Color.FromArgb(64, col)))
            using (var gr = RoundedRect(new RectangleF(bx - 1.6f * s, cy - h / 2f - 1.6f * s, bw + 3.2f * s, h + 3.2f * s), (bw + 3.2f * s) / 2f))
                g.FillPath(gb, gr);
            using (var b = new SolidBrush(col))
            using (var rp = RoundedRect(new RectangleF(bx, cy - h / 2f, bw, h), bw / 2f))
                g.FillPath(b, rp);
        }

    }

    private static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t),
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.01f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ------------------------------------------------------------------ composite + present

    private void Composite()
    {
        int w2 = _w2, h2 = _h2;
        var data = _vec!.LockBits(new Rectangle(0, 0, w2, h2), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            if (data.Stride != w2 * 4)
                throw new InvalidOperationException("unexpected vector-layer stride");
            Marshal.Copy(data.Scan0, _vecPx!, 0, w2 * h2 * 4);
        }
        finally
        {
            _vec.UnlockBits(data);
        }

        byte[] fld = _fldPx!;
        byte[] vec = _vecPx!;
        byte[] outp = _outPx!;
        int ow = Width, oh = Height;

        Parallel.For(0, oh, oy =>
        {
            int rowTop = (oy * SS) * w2 * 4;
            int rowBot = rowTop + w2 * 4;
            int obase = oy * ow * 4;

            for (int ox = 0; ox < ow; ox++)
            {
                int c = ox * SS * 4;
                int s0 = rowTop + c;
                int s1 = s0 + 4;
                int s2 = rowBot + c;
                int s3 = s2 + 4;

                int sb = 0, sg = 0, sr = 0, sa = 0;
                sb = Aver(vec, fld, s0, 0) + Aver(vec, fld, s1, 0) + Aver(vec, fld, s2, 0) + Aver(vec, fld, s3, 0);
                sg = Aver(vec, fld, s0, 1) + Aver(vec, fld, s1, 1) + Aver(vec, fld, s2, 1) + Aver(vec, fld, s3, 1);
                sr = Aver(vec, fld, s0, 2) + Aver(vec, fld, s1, 2) + Aver(vec, fld, s2, 2) + Aver(vec, fld, s3, 2);
                sa = Aver(vec, fld, s0, 3) + Aver(vec, fld, s1, 3) + Aver(vec, fld, s2, 3) + Aver(vec, fld, s3, 3);

                int o = obase + ox * 4;
                outp[o] = (byte)(sb >> 2);
                outp[o + 1] = (byte)(sg >> 2);
                outp[o + 2] = (byte)(sr >> 2);
                outp[o + 3] = (byte)(sa >> 2);
            }
        });
    }

    /// <summary>Composites the crisp layer over the field for one channel (both premultiplied).</summary>
    private static int Aver(byte[] vec, byte[] fld, int i, int ch)
    {
        int v = vec[i + ch];
        float inv = 1f - vec[i + 3] * (1f / 255f);
        return v + (int)(fld[i + ch] * inv);
    }

    private void Blit()
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBmp = IntPtr.Zero;
        IntPtr old = IntPtr.Zero;
        try
        {
            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
            bmi.bmiHeader.biWidth = Width;
            bmi.bmiHeader.biHeight = -Height;      // top-down
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = 0;       // BI_RGB

            hBmp = CreateDIBSection(memDc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (hBmp == IntPtr.Zero) return;

            Marshal.Copy(_outPx!, 0, bits, _outPx!.Length);
            old = SelectObject(memDc, hBmp);

            var ptDst = new POINT { X = Left, Y = Top };
            var size = new SIZE { CX = Width, CY = Height };
            var ptSrc = new POINT();
            var blend = new BLENDFUNCTION
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Clamp((int)(_opacity * 255f), 0, 255),
                AlphaFormat = 1
            };
            UpdateLayeredWindow(Handle, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, 2);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memDc, old);
            if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
