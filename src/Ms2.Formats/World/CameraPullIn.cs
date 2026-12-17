using System;

namespace Ms2.Formats.World;

/// <summary>
/// The smooth camera collision option (camera_smooth_collision, off by default): a deviation from the client. The client
/// checks nine points of the near plane each pass and, when they are blocked, zooms the camera out by 10 a pass
/// (CTargetCameraMode::vfunc_38/vfunc_3, targetcameramode.cpp:733-790; homecameramode.cpp:600-640), which moves the
/// player's own zoom and can throw the camera through a wall or a roof in one frame. With the option on, the field keeps the
/// player's zoom and draws the camera nearer instead: the arm from the look point to the shown eye shortens to the free length
/// the casts find (<see cref="Step"/>), quickly on the way in and gently on the way back out.
///
/// <para>The arm never ends past the obstacle: <c>clear</c> caps it at once, and the ease only covers the pad in front of it,
/// so a wall that comes nearer at once (a corner) is not drawn through. A shorter arm shows less of the field, never more.
/// The eases are exponential in seconds, so a frame rate does not change the path.</para>
/// </summary>
public struct CameraPullIn
{
    /// <summary>The time constant of the pull toward an obstacle, seconds.</summary>
    public const float InSeconds = 0.05f;
    /// <summary>The time constant of the return to the full arm once the way is clear, seconds.</summary>
    public const float OutSeconds = 0.25f;
    /// <summary>Within this of the full arm the return ends and the shown eye is the eased one again.</summary>
    public const float SettleUnits = 0.5f;

    float arm;
    bool held;

    /// <summary>Whether the arm is shorter than the full one now (the shown eye is pulled in or on its way back).</summary>
    public readonly bool Held => held;

    /// <summary>Drops the state: the next <see cref="Step"/> starts from the full arm (a new mode, a cut, a teleport).</summary>
    public void Reset() { held = false; arm = 0; }

    /// <summary>
    /// One frame: <paramref name="full"/> is the arm the eased camera has, <paramref name="rest"/> the length the arm should
    /// rest at in front of the nearest obstacle (at least <paramref name="full"/> when nothing is in the way) and
    /// <paramref name="clear"/> the most it may have (the obstacle itself). Returns the arm to draw.
    /// </summary>
    public float Step(float full, float rest, float clear, float dt)
    {
        float want = Math.Min(full, rest);
        float cap = Math.Min(full, Math.Max(clear, want));
        if (!held)
        {
            if (want >= full) return full;
            held = true;
            arm = full;
        }
        if (dt > 0)
        {
            float tau = want < arm ? InSeconds : OutSeconds;
            arm += (want - arm) * (1f - MathF.Exp(-dt / tau));
        }
        arm = Math.Min(arm, cap);   // a zoom in or an obstacle nearer than the arm: at once
        if (want >= full && full - arm <= SettleUnits) { held = false; return full; }
        return arm;
    }
}
