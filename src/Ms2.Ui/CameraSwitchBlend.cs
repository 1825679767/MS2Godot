namespace Ms2.Ui;

/// <summary>
/// The softened camera switches the [camera] options pick (none are in the original):
/// <list type="bullet">
/// <item>smooth_camera_switch (on by default): an auto local camera (Operate 1 by its Scope, Operate 3 by its trigger box,
/// <see cref="LocalCameraSetup.FindAuto"/>) is left only <see cref="LocalExitMargin"/> units past where it starts, so a
/// player on the edge no longer flips it on and off at each small step (the original tests the same edge both ways,
/// localtargetcameramode.cpp:159-200); and the boss camera's look point and distance blend over
/// <see cref="BossBand"/> units either side of detachDistance (<see cref="BossWeight"/>) instead of the original's jump from
/// the boss to the player at that distance (bosstargetcamera.cpp:380-390).</item>
/// <item>smooth_camera_cuts (off by default): a trigger or local camera ending into the follow camera, where the original
/// puts the follow camera at once (targetcameramode.cpp:136-171, the follow mode's m_f0 = 0), moves the shown camera there
/// over <see cref="CutSeconds"/> (<see cref="CutWeight"/>).</item>
/// </list>
/// They change only where the camera looks from, never what the player can reach or hit. Nothing here allocates.
/// </summary>
public static class CameraSwitchBlend
{
    /// <summary>The units an auto local camera's Scope or box grows by for the leave test.</summary>
    public const float LocalExitMargin = 40f;
    /// <summary>The units either side of the boss camera's detachDistance its blend runs over.</summary>
    public const float BossBand = 150f;
    /// <summary>The seconds of the shown camera's move after a cut back to the follow camera.</summary>
    public const float CutSeconds = 0.3f;

    /// <summary>The boss's share of the boss camera's look point and distance at <paramref name="gap"/> (the raised points'
    /// distance plus distanceOffset): 1 up to detachDistance - <see cref="BossBand"/>, 0 from detachDistance + BossBand,
    /// linear between (the original: 1 up to detachDistance, else 0).</summary>
    public static float BossWeight(float gap, float detachDistance) =>
        Math.Clamp((detachDistance + BossBand - gap) / (2f * BossBand), 0f, 1f);

    /// <summary>The share of the way from the camera before a cut to the follow camera <paramref name="elapsed"/> seconds
    /// after it: smoothstep over <see cref="CutSeconds"/>, 1 from then on.</summary>
    public static float CutWeight(float elapsed)
    {
        float x = Math.Clamp(elapsed / CutSeconds, 0f, 1f);
        return x * x * (3f - 2f * x);
    }
}
