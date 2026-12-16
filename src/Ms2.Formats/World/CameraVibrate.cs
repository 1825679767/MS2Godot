using System.Numerics;

namespace Ms2.Formats.World;

/// <summary>
/// The camera shake a vibrate part (type 0xc, CVibrateEffect, vibrateeffectparam.cpp) adds: CVibrateCameraEffect
/// (camera.cpp:688-737), without the engine. Each frame the camera manager moves the camera mode's eye by
/// <see cref="Update"/>; all points are client space.
/// </summary>
public sealed class CameraVibrate
{
    /// <summary>The direction before the first pick: g_143a08cf8, UNIT_Z.</summary>
    static readonly Vector3 StartDir = Vector3.UnitZ;

    public const double EaseInMax = 0.06, EaseOutMax = 0.18;
    public const double EaseInFrac = 0.18, EaseOutFrac = 0.32;
    /// <summary>Soft frequency ceiling (Hz) for <see cref="UpdateSmooth"/>: shakes up to <see cref="SmoothFreqKneeHz"/>
    /// keep their exact data rate; higher authored rates (some parts exceed 100 Hz) roll off monotonically below
    /// <see cref="SmoothFreqMaxHz"/> so 60 fps playback stays smooth without Nyquist aliasing.</summary>
    public const float SmoothFreqKneeHz = 6.5f, SmoothFreqMaxHz = 10.0f;

    public readonly double Start, End, FadeStart;
    public readonly float Frequency, Amplitude, MinScale;
    public readonly bool Vertical;
    Vector3 dir = StartDir;
    bool negative = true;   // m_bNegative starts at 1
    uint smoothSeed;        // lazily drawn once per shake for UpdateSmooth (0 = unseeded)

    /// <summary>The constructor @0x140ae9450 (camera.cpp:688-694).</summary>
    public CameraVibrate(double start, double end, float frequency, float amplitude, float minScale, double fadeStart,
        bool vertical = true)
    {
        Start = start; End = end; FadeStart = fadeStart;
        Frequency = frequency; Amplitude = amplitude; MinScale = minScale;
        Vertical = vertical;
    }

    /// <summary>
    /// CVibrateEffect::vfunc_3 @0x141b72bd0 (vibrateeffectparam.cpp:154-172): the shake of a vibrate part made at game time
    /// <paramref name="now"/> (CEffect::vfunc_3, effectservice.cpp:358-370: the start is the request's time plus the part's
    /// start delay): from the start for the part's duration at its frequency and amplitude, damping its min scale, fading
    /// from the start plus its damping time, vertical.
    /// </summary>
    public static CameraVibrate For(EffectPart part, double now)
    {
        double start = now + part.StartDelay;
        return new CameraVibrate(start, start + part.Duration, part.VibrateFrequency, part.VibrateAmplitude,
            part.VibrateDamping, start + part.VibrateDampingTime, true);
    }

    /// <summary>The direction of the last pick (unit, or UNIT_Z before the first).</summary>
    public Vector3 Direction => dir;

    /// <summary>
    /// vfunc_1 @0x140ae9550 (camera.cpp:703-737) at game time <paramref name="time"/>: true before the start (the eye is not
    /// moved) and inside [start, end), false from the end on (the manager then drops it).
    /// - fade = 1, or 1 - (time - fadeStart) / (end - fadeStart) from the fade start on; scale = (fade * (1 - minScale) +
    ///   minScale) * amplitude; wave = sinf(phase * frequency * 2 * 3.1415927) * scale, phase = (time - start) / (end - start).
    /// - When not vertical, or when the wave's sign is not the last pick's, the direction is picked again: x and z (and y
    ///   when vertical) each rand01 * (+-1), the sign GetRandomRange(2, 0) as (n - 0.5) * 2 and rand01 FUN_140768090
    ///   ([0, 1)), in that order (x sign, z sign, x, z, then y sign, y), then unitized (a length below 1e-6 gives zero).
    /// - The eye moves by direction * wave.
    /// <paramref name="random"/> gives the client's draws: <see cref="Random.Next(int)"/> (2) for a sign and
    /// <see cref="Random.NextSingle"/> for rand01.
    /// </summary>
    public bool Update(double time, ref Vector3 eye, Random random) => Update(time, ref eye, random, 1f);

    /// <summary>
    /// vfunc_1 @0x140ae9550 (camera.cpp:703-737) with port extension <paramref name="strength"/> (0 = no offset, 1 = original
    /// amplitude, up to 1.5 = 150%). At <paramref name="strength"/> &lt;= 0 the eye is left untouched while the shake still
    /// expires at <see cref="End"/>.
    /// </summary>
    public bool Update(double time, ref Vector3 eye, Random random, float strength)
    {
        if (time < Start) return true;
        if (time >= End) return false;
        if (strength <= 0f) return true;
        float fade = 1f;
        if (time >= FadeStart) fade = 1f - (float)((time - FadeStart) / (End - FadeStart));
        float scale = (fade * (1f - MinScale) + MinScale) * Amplitude * strength;
        float phase = (float)((time - Start) / (End - Start));
        float wave = MathF.Sin(phase * Frequency * 2f * 3.1415927f) * scale;
        if (!Vertical || negative != wave < 0f)
        {
            float sx = (random.Next(2) - 0.5f) * 2f;
            float sz = (random.Next(2) - 0.5f) * 2f;
            dir.X = random.NextSingle() * sx;
            dir.Z = random.NextSingle() * sz;
            if (Vertical)
            {
                float sy = (random.Next(2) - 0.5f) * 2f;
                dir.Y = random.NextSingle() * sy;
            }
            float l = dir.Length();
            dir = l > 1e-6f ? dir / l : Vector3.Zero;
            negative = wave < 0f;
        }
        eye += dir * wave;
        return true;
    }

    /// <summary>Smoothstep ease-in / ease-out envelope in [0, 1] over [<see cref="Start"/>, <see cref="End"/>).
    /// EaseInFrac + EaseOutFrac = 0.50 &lt; 1 guarantees every shake reaches 1.0 across its middle plateau, preserving peak
    /// amplitude while eliminating sudden start/stop snaps (even when damping = 1).</summary>
    public float Envelope(double time)
    {
        double dur = End - Start;
        if (dur <= 0.0 || time <= Start || time >= End) return 0f;
        double easeIn = Math.Min(EaseInMax, dur * EaseInFrac);
        double easeOut = Math.Min(EaseOutMax, dur * EaseOutFrac);
        float a = easeIn > 0.0 ? SmoothStep((float)((time - Start) / easeIn)) : 1f;
        float b = easeOut > 0.0 ? SmoothStep((float)((End - time) / easeOut)) : 1f;
        return a * b;
    }

    /// <summary>Effective oscillation rate (Hz) used by <see cref="UpdateSmooth"/>: exact data rate (<see cref="Frequency"/> /
    /// duration) up to <see cref="SmoothFreqKneeHz"/>, monotonically compressed toward <see cref="SmoothFreqMaxHz"/> above.</summary>
    public float EffectiveFrequencyHz()
    {
        double dur = End - Start;
        if (dur <= 0.0 || Frequency <= 0f) return 0f;
        float hz = (float)(Frequency / dur);
        if (hz <= SmoothFreqKneeHz) return hz;
        return SmoothFreqKneeHz + (SmoothFreqMaxHz - SmoothFreqKneeHz) * MathF.Tanh((hz - SmoothFreqKneeHz) / SmoothFreqMaxHz);
    }

    /// <summary>
    /// Port extension (GitHub issue #175): smoother alternative to CVibrateCameraEffect::vfunc_1 (camera.cpp:696-727).
    /// Keeps exact duration [<see cref="Start"/>, <see cref="End"/>), data damping/fade, peak amplitude (scaled by
    /// <paramref name="strength"/>), vertical/horizontal plane, and monotonic data frequency, while replacing the sudden
    /// start/stop with <see cref="Envelope"/> and replacing per-frame/per-flip random jumps with a C2 quintic-interpolated
    /// unit direction wandering smoothly across cycles. Zero per-frame allocation, frame-rate independent.
    /// </summary>
    public bool UpdateSmooth(double time, ref Vector3 eye, Random random, float strength = 1f)
    {
        if (time < Start) return true;
        if (time >= End) return false;
        if (strength <= 0f) return true;
        float env = Envelope(time);
        if (env <= 0f) return true;
        float fade = 1f;
        if (time >= FadeStart) fade = 1f - (float)((time - FadeStart) / (End - FadeStart));
        float scale = (fade * (1f - MinScale) + MinScale) * Amplitude * strength * env;
        if (scale == 0f) return true;
        if (smoothSeed == 0) smoothSeed = ((uint)random.Next() << 1) | 1u;
        float cycles = (float)((time - Start) * EffectiveFrequencyHz());
        dir = SmoothDirection(smoothSeed, cycles * 0.5f, Vertical);
        float wave = MathF.Sin(cycles * (2f * MathF.PI)) * scale;
        eye += dir * wave;
        return true;
    }

    static float SmoothStep(float x)
    {
        if (x <= 0f) return 0f;
        if (x >= 1f) return 1f;
        return x * x * (3f - 2f * x);
    }

    static float Quintic(float x)
    {
        if (x <= 0f) return 0f;
        if (x >= 1f) return 1f;
        return x * x * x * (x * (x * 6f - 15f) + 10f);
    }

    static uint Mix(uint x)
    {
        x = (x ^ (x >> 16)) * 0x7feb352du;
        x = (x ^ (x >> 15)) * 0x846ca68bu;
        return x ^ (x >> 16);
    }

    static float HashSigned(uint seed, int knot, uint salt) =>
        Mix(seed + unchecked((uint)knot) * 0x9E3779B9u + salt * 0x85EBCA6Bu) * (2f / 4294967295f) - 1f;

    static Vector3 SmoothDirection(uint seed, float s, bool vertical)
    {
        int k = (int)MathF.Floor(s);
        float f = Quintic(s - k);
        // Interpolate continuous spherical coordinates (azimuth, sin(elevation)) across knots with a C2 quintic blend:
        // exact unit length everywhere, no local hemisphere sign-flip discontinuity at knots, Y == 0 when !vertical.
        float az0 = HashSigned(seed, k, 1u) * (MathF.PI * 1.5f);
        float az1 = HashSigned(seed, k + 1, 1u) * (MathF.PI * 1.5f);
        float az = az0 + (az1 - az0) * f;
        if (!vertical) return new Vector3(MathF.Cos(az), 0f, MathF.Sin(az));
        float se0 = HashSigned(seed, k, 2u) * 0.85f;
        float se1 = HashSigned(seed, k + 1, 2u) * 0.85f;
        float se = se0 + (se1 - se0) * f;
        float ce = MathF.Sqrt(MathF.Max(0f, 1f - se * se));
        return new Vector3(MathF.Cos(az) * ce, se, MathF.Sin(az) * ce);
    }
}

/// <summary>
/// CameraMgr's camera effects (m_effect.m_effects, camera.cpp): <see cref="Add"/> (AddEffect @0x140af0de0) queues one when the
/// effects are on, and each frame after the mode's update <see cref="Update"/> (FUN_140af1de0 @0x140af1de0) runs only the
/// first: while it runs the mode takes the moved eye (vfunc_3), and once it ends it is dropped (the next one runs the next
/// frame). The list emptied runs the camera manager's one stop path (FUN_140af1a90, camera.cpp:1700-1702: <see cref="Emptied"/>).
/// The queue keeps its room, so a frame allocates nothing.
/// </summary>
public sealed class CameraEffects
{
    readonly List<CameraVibrate> effects = new(8);
    readonly Random random;

    public CameraEffects(Random random = null) => this.random = random ?? Random.Shared;

    /// <summary>FUN_140af1a90 (camera.cpp:1658-1684), which <see cref="Update"/> runs when it drops the last effect: the
    /// camera manager's one stop path (the running camera move ends, the effect state is reset, a remembered setting comes back).
    /// Null: nothing to stop.</summary>
    public Action Emptied;

    /// <summary>m_244 (EnableCameraEffect, 1 at construction; the trigger action FUN_140af7be0 sets it).</summary>
    public bool EnableCameraEffect = true;

    /// <summary>Port extension: shake strength scale from <see cref="Options.CameraOptions.VibrateScale"/> (0..1.5;
    /// 1 = original amplitude, 0 = same as vibrateEffect off).</summary>
    public float Strength = 1f;

    /// <summary>Port extension (GitHub issue #175): default-on smoother camera shake (<see cref="CameraVibrate.UpdateSmooth"/>)
    /// with ease-in/ease-out envelope and continuous direction; set false for the exact original client formula
    /// (CVibrateCameraEffect::vfunc_1, camera.cpp:696-727).</summary>
    public bool Smooth = true;

    /// <summary>FUN_140aed0f0 @0x140aed0f0 (camera.cpp:1288-1293): m_244 and the camera option's vibrateEffect (m_b01),
    /// plus port extension <see cref="Strength"/> &gt; 0 so 0% matches vibrateEffect off.</summary>
    public bool On(bool vibrateOption) => EnableCameraEffect && vibrateOption && Strength > 0f;

    /// <summary>The queued effects, the running one first.</summary>
    public int Count => effects.Count;
    public CameraVibrate this[int i] => effects[i];

    /// <summary>AddEffect: queued only when <see cref="On"/>.</summary>
    public void Add(CameraVibrate effect, bool vibrateOption)
    {
        if (On(vibrateOption)) effects.Add(effect);
    }

    /// <summary>FUN_140af1de0 at game time <paramref name="time"/> on the mode's eye: true when the first effect ran and moved
    /// the eye (the mode then takes it); a finished one is dropped and the eye is left, and the last one dropped runs
    /// <see cref="Emptied"/> (:1700-1702).</summary>
    public bool Update(double time, ref Vector3 eye)
    {
        if (effects.Count == 0) return false;
        var before = eye;
        bool running = Smooth
            ? effects[0].UpdateSmooth(time, ref eye, random, Strength)
            : effects[0].Update(time, ref eye, random, Strength);
        if (running) return eye != before;
        eye = before;
        effects.RemoveAt(0);
        if (effects.Count == 0) Emptied?.Invoke();
        return false;
    }

    /// <summary>FUN_140af1a90's clear (and CameraMgr::FUN_140aead90 leaving the field).</summary>
    public void Clear() => effects.Clear();
}
