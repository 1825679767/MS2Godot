namespace Ms2.Ui;

/// <summary>
/// The timing of the camera fade of the props in front of the player (BGTransparencyMgr, the game's world/FieldFade), the
/// original's and the quick one the [camera] quick_prop_fade option picks.
/// <para>The original (bgtransparencymgr.cpp, BGTransparencyMgr's tick @0x140a0d000) tests its two rays every 300 ms, fades a
/// hit prop out to its floor over 300 ms and back in over 300 ms, both from the timer's start: a prop that turns back while
/// fading in is not taken again until its fade-in ends (Apply skips it), and a fade-in begun before the fade-out reached its
/// floor first drops to the floor (the fade-in's ratio starts at 0 and is clamped up to the floor).</para>
/// <para>The quick fade tests every 80 ms while the feet, the eye or the camera's facing moved since the last test, and at the
/// latest every 300 ms as the original; it fades out over 150 ms and in over 250 ms, and a turn either way goes on from the
/// alpha shown now (<see cref="StartOut"/>, <see cref="StartIn"/>). It changes only how soon a prop between the camera and
/// the player turns see-through and back, never what the player can reach or hit. A still camera tests no more often than
/// the original.</para>
/// Nothing here allocates; the fade calls it every frame.
/// </summary>
public static class PropFadeTiming
{
    /// <summary>The original's test period and fade length (the timers of bgtransparencymgr.cpp, 300 ms each).</summary>
    public const double TestMs = 300, FadeMs = 300;
    /// <summary>The quick fade's test period while something moved, and its fade-out and fade-in lengths.</summary>
    public const double QuickTestMs = 80, QuickOutMs = 150, QuickInMs = 250;
    /// <summary>A move of the feet or the eye longer than this (units) since the last test lets the quick test run early.</summary>
    public const float MoveUnits = 2f;
    /// <summary>A turn of the camera's facing past this cosine (about half a degree) does the same.</summary>
    public const float TurnCos = 0.99996f;
    /// <summary>The original's upper ray, from the feet up (FieldFade.RayHigh).</summary>
    public const float RayHigh = 100f;
    /// <summary>The quick fade's upper ray on a mount: this share of the mount's collision height, when that is higher.</summary>
    public const float MountRayShare = 0.75f;

    /// <summary>Whether the test runs at <paramref name="now"/> (ms) after the last one at <paramref name="last"/>:
    /// the original's every 300 ms; the quick one's also 80 ms after the last when <paramref name="moved"/>.</summary>
    public static bool TestDue(bool quick, double now, double last, bool moved) =>
        now - last >= TestMs || quick && moved && now - last >= QuickTestMs;

    /// <summary>Whether the view moved since the last test: the squared moves of the feet and of the eye, and the dot of the
    /// camera's facing now with its facing then (both unit vectors).</summary>
    public static bool Moved(float feetMovedSq, float eyeMovedSq, float facingDot) =>
        feetMovedSq > MoveUnits * MoveUnits || eyeMovedSq > MoveUnits * MoveUnits || facingDot < TurnCos;

    /// <summary>The fade-out's length (ms).</summary>
    public static double OutMs(bool quick) => quick ? QuickOutMs : FadeMs;
    /// <summary>The fade-in's length (ms).</summary>
    public static double InMs(bool quick) => quick ? QuickInMs : FadeMs;

    /// <summary>The timer's ratio <paramref name="elapsed"/> ms into a fade of <paramref name="length"/> ms (Timer::GetRatio).</summary>
    public static float Ratio(double elapsed, double length) => (float)Math.Min(elapsed / length, 1.0);

    /// <summary>UpdateFadeOut's alpha: 1 - ratio, kept within [floor, 1].</summary>
    public static float OutAlpha(float ratio, float floor) => Math.Clamp(1f - ratio, floor, 1f);
    /// <summary>Whether a fade-out whose timer has run out still shows more than its floor, so one last step sets the floor
    /// (the original leaves what the last running frame set, <see cref="OutAlpha"/> one frame before the end; a hitch can also
    /// pass the quick fade's whole timer).</summary>
    public static bool EndOut(float shown, float floor) => shown > floor;
    /// <summary>Whether anything of a prop at this alpha is seen: below half a step of an 8-bit colour it draws nothing (the
    /// props whose floor is 0 or 0.0001).</summary>
    public static bool Drawn(float alpha) => alpha >= 0.5f / 255f;
    /// <summary>UpdateFadeIn's alpha: the ratio, kept within [floor, 1].</summary>
    public static float InAlpha(float ratio, float floor) => Math.Clamp(ratio, floor, 1f);

    /// <summary>The start that makes a fade-out of <paramref name="outMs"/> show <paramref name="alpha"/> at <paramref name="now"/>
    /// (the quick fade's turn from fading in to fading out goes on from the alpha shown).</summary>
    public static double StartOut(double now, float alpha, double outMs) => now - (1.0 - Math.Clamp(alpha, 0f, 1f)) * outMs;
    /// <summary>The start that makes a fade-in of <paramref name="inMs"/> show <paramref name="alpha"/> at <paramref name="now"/>.</summary>
    public static double StartIn(double now, float alpha, double inMs) => now - Math.Clamp(alpha, 0f, 1f) * inMs;

    /// <summary>The upper ray's height over the feet: the original's 100; the quick fade's on a mount of collision height
    /// <paramref name="mountHeight"/> (0: none) is 3/4 of it when that is higher.</summary>
    public static float UpperRay(bool quick, float mountHeight) =>
        quick ? Math.Max(RayHigh, mountHeight * MountRayShare) : RayHigh;
}
