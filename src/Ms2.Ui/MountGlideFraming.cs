using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// The [camera] mount_glide_camera option (not in the original, off by default): the follow camera frames a tall mount and
/// a glide. On a mount taller than <see cref="MountFrom"/> it stands up to <see cref="MountScaleMax"/> farther back and
/// looks at a point up to <see cref="MaxRaise"/> higher (the rider sits on top, the original frames the feet's height);
/// while gliding it stands <see cref="GlideScale"/> times farther back, <see cref="GlideDropDeg"/> degrees steeper. The
/// change eases in and out by an exponential approach of <see cref="Tau"/> seconds (95% in about 0.35 s), the same at any
/// frame rate. The framed ground distance never passes the farthest zoom the player can reach by hand, and the zoom's own
/// distance, the player's facing and the server's camera record are the original's: it changes only where the camera
/// looks from, never what the player can reach or hit. Nothing here allocates.
/// </summary>
public sealed class MountGlideFraming
{
    /// <summary>A mount's collision height (RideData.Height) above which it is framed: the default 100 and the small ones stay.</summary>
    public const float MountFrom = 105f;
    /// <summary>The look point's raise: this share of the height past <see cref="MountFrom"/>, at most <see cref="MaxRaise"/>.</summary>
    public const float RaiseShare = 0.35f, MaxRaise = 100f;
    /// <summary>The distance's growth on a mount: up to this share, reached <see cref="MountSpan"/> units past MountFrom.</summary>
    public const float MountScaleMax = 0.15f, MountSpan = 150f;
    /// <summary>The distance's scale while gliding.</summary>
    public const float GlideScale = 1.15f;
    /// <summary>The degrees the view steepens while gliding (the angle from the up axis gets smaller), and the least angle.</summary>
    public const float GlideDropDeg = 6f, MinPitch = 0.15f;
    /// <summary>The exponential approach's time constant (seconds).</summary>
    public const float Tau = 0.117f;

    /// <summary>The shown scale of the distance, raise of the look point and steepening (radians).</summary>
    public float Scale { get; private set; } = 1f;
    public float Raise { get; private set; }
    public float Drop { get; private set; }

    /// <summary>Nothing framed: the original's camera.</summary>
    public bool Idle => Scale == 1f && Raise == 0f && Drop == 0f;

    /// <summary>The framing aimed at for a mount of <paramref name="mountHeight"/> (0: none) or a glide.</summary>
    public static void Aim(float mountHeight, bool gliding, out float scale, out float raise, out float drop)
    {
        float past = MathF.Max(mountHeight - MountFrom, 0f);
        scale = 1f + MountScaleMax * MathF.Min(past / MountSpan, 1f);
        raise = MathF.Min(past * RaiseShare, MaxRaise);
        drop = 0f;
        if (gliding)
        {
            scale = MathF.Max(scale, GlideScale);
            drop = GlideDropDeg * MathF.PI / 180f;
        }
    }

    /// <summary>One frame of <paramref name="dt"/> seconds toward the aimed framing (snapped when within a hair).</summary>
    public void Step(float mountHeight, bool gliding, float dt)
    {
        Aim(mountHeight, gliding, out float s, out float r, out float d);
        float k = dt > 0f ? 1f - MathF.Exp(-dt / Tau) : 0f;
        Scale = Approach(Scale, s, k, 1e-4f);
        Raise = Approach(Raise, r, k, 1e-2f);
        Drop = Approach(Drop, d, k, 1e-5f);
    }

    /// <summary>At once to the aimed framing (a warp, death or revival: no ease from the old place).</summary>
    public void Snap(float mountHeight, bool gliding)
    {
        Aim(mountHeight, gliding, out float s, out float r, out float d);
        Scale = s; Raise = r; Drop = d;
    }

    /// <summary>Back to the original's framing at once (option off, the follow camera not shown).</summary>
    public void Reset() { Scale = 1f; Raise = 0f; Drop = 0f; }

    static float Approach(float now, float aim, float k, float snap)
    {
        float next = now + (aim - now) * k;
        return MathF.Abs(aim - next) <= snap ? aim : next;
    }

    /// <summary>The framed camera from the follow camera's look point and eye offset (Godot axes, y up): the ground distance
    /// scaled but kept within max(its own, <paramref name="farthest"/>), the eye's angle from the up axis made
    /// <see cref="Drop"/> smaller, the look point raised.</summary>
    public void Apply(Vector3 look, Vector3 offset, float farthest, out Vector3 framedLook, out Vector3 framedEye)
    {
        framedLook = look + new Vector3(0f, Raise, 0f);
        float ground = MathF.Sqrt(offset.X * offset.X + offset.Z * offset.Z);
        if (ground < 1e-3f) { framedEye = framedLook + offset; return; }
        float to = MathF.Min(ground * Scale, MathF.Max(ground, farthest));
        float y = offset.Y * (to / ground);
        if (Drop > 0f)
        {   // the eye's angle from the up axis over the look point, Drop smaller (never under MinPitch, never flatter)
            float angle = MathF.Atan2(ground, offset.Y);
            float steep = MathF.Max(angle - Drop, MathF.Min(angle, MinPitch));
            y = to * MathF.Cos(steep) / MathF.Sin(steep);
        }
        float f = to / ground;
        framedEye = framedLook + new Vector3(offset.X * f, y, offset.Z * f);
    }
}
