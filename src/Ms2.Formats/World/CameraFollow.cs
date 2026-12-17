using System;

namespace Ms2.Formats.World;

/// <summary>
/// The smooth follow camera option (camera_smooth_follow, off by default): a deviation from the client. The client's follow
/// camera (CTargetCameraMode::vfunc_39, targetcameramode.cpp:800-860) closes t = dt * gap * loose of the eye's gap each frame,
/// so the share grows with the gap: past 60 / 0.08 = 750 units it is over 1 and the camera jumps in one frame, a small gap
/// creeps on through a 3 s blend, and the loose starts 40 times lower after a field load or a cutscene and takes 2.6 s to
/// come up (CameraCurrentLoose 0.002 toward CameraFinalLoose 0.08 at CameraUpdateLoose 0.03 a second).
///
/// <para>With the option on the shown camera closes the same share of its gap each second at any gap
/// (<see cref="Share"/>: 1 - e^(-<see cref="Rate"/> * speed scale * dt)), so a 900 unit dash is followed as smoothly as a step,
/// the camera settles within <see cref="SettleUnits"/> in under 0.4 s from 400 units, and the camera option's speed step
/// scales the rate as it scales the client's loose. Only a gap past <see cref="SnapUnits"/> (a teleport) is taken at once.
/// The share is exponential in seconds, so the path is the same at any frame rate.</para>
/// </summary>
public static class CameraFollow
{
    /// <summary>The share of the gap closed a second, as the rate of an exponential, at the speed step 100.</summary>
    public const float Rate = 18f;
    /// <summary>A gap past this is a teleport: the shown camera takes the placed one at once.</summary>
    public const float SnapUnits = 2500f;
    /// <summary>A gap within this after a frame's step ends the follow: the shown camera is the placed one.</summary>
    public const float SettleUnits = 0.5f;
    /// <summary>The lowest speed scale taken, so a speed step of 0 still follows.</summary>
    public const float MinScale = 0.05f;

    /// <summary>The share of the gap to close over <paramref name="dt"/> seconds at the camera option's speed scale
    /// (<see cref="Options.CameraOptions.LooseScale"/>).</summary>
    public static float Share(float scale, float dt)
        => dt <= 0 ? 0 : 1f - MathF.Exp(-Rate * MathF.Max(scale, MinScale) * dt);

    /// <summary>The gap left after a frame that starts at <paramref name="gap"/> (0 once within <see cref="SettleUnits"/>,
    /// or for a teleport past <see cref="SnapUnits"/>).</summary>
    public static float Left(float gap, float scale, float dt)
    {
        if (MathF.Abs(gap) > SnapUnits) return 0;
        float left = gap * (1f - Share(scale, dt));
        return MathF.Abs(left) <= SettleUnits ? 0 : left;
    }
}
