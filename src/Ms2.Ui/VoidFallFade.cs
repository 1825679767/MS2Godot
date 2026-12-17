using System;

namespace Ms2.Ui;

/// <summary>
/// The void fall fade option's screen dip (off = the client): a body falling with no ground above the world box's floor
/// (the box the client's fall return reads, MyPC::FUN_141524a80's feet below the floor, mypc.cpp:2286-2370) darkens over
/// the last <see cref="OutSeconds"/> before it crosses that floor, stays dark until the return warp
/// (CSceneStateGame::OnUserMoveByPortal) has moved it, then clears over <see cref="InSeconds"/>. A return the server does
/// not send (no valid point) clears after <see cref="HoldSeconds"/>; a fall that stops above the floor (ground, a glide,
/// a ladder) clears at once over the same fade-in. Only the picture changes: the fall, the crossing, the warp and every
/// timing stay the client's. The crossing time comes from the fall so far (the feet's measured speed and the field's
/// gravity), so the dip takes the same time at any frame rate. No allocation.
/// </summary>
public sealed class VoidFallFade
{
    /// <summary>How long before the crossing the picture starts to darken (it is black at the crossing).</summary>
    public const float OutSeconds = 0.3f;
    /// <summary>How long the picture takes to clear after the warp.</summary>
    public const float InSeconds = 0.25f;
    /// <summary>How long the picture stays dark after the crossing when no warp comes.</summary>
    public const float HoldSeconds = 2f;

    float prevZ = float.NaN, held;
    int warps;
    bool crossed, gaveUp;

    /// <summary>The dip's opacity: 0 clear, 1 black.</summary>
    public float Alpha { get; private set; }

    /// <summary>The dip is on screen (or still has to clear).</summary>
    public bool Active => Alpha > 0f;

    /// <summary>Clears the dip at once (the option turned off, a field change).</summary>
    public void Reset()
    {
        Alpha = 0f;
        prevZ = float.NaN;
        held = 0f;
        crossed = gaveUp = false;
    }

    /// <summary>One frame.</summary>
    /// <param name="dt">the frame's seconds.</param>
    /// <param name="feetZ">the feet's height (field units, z up).</param>
    /// <param name="floorZ">the world box's floor (the fall return's line).</param>
    /// <param name="overVoid">the body falls (not on the ground, not held by a ladder, rope or wall) and no ground lies
    /// above the box's floor below it.</param>
    /// <param name="gravity">the field's gravity, units/s^2 (positive down).</param>
    /// <param name="warpCount">a count the body raises at every return warp.</param>
    public float Update(float dt, float feetZ, float floorZ, bool overVoid, float gravity, int warpCount)
    {
        bool warped = warpCount != warps;
        warps = warpCount;
        if (warped)
        {
            // the warp moved the body: its new place is not a fall (the speed starts again from the next frame) and the
            // warp frame never darkens; a dip already on screen stays for this frame and clears from the next
            prevZ = float.NaN;
            if (crossed || Alpha > 0f) { crossed = gaveUp = false; held = 0f; }
            return Alpha;
        }
        float speedDown = float.IsNaN(prevZ) || dt <= 0f ? 0f : (prevZ - feetZ) / dt;
        prevZ = feetZ;
        bool below = overVoid && feetZ < floorZ;
        if (!below) gaveUp = false;
        if (crossed)
        {
            held += dt;
            if (held < HoldSeconds) return Alpha = 1f;
            crossed = false;
            gaveUp = true;   // no warp came: clear, and stay clear while the body falls on below the floor
        }
        else if (below && !gaveUp)
        {
            crossed = true;
            held = 0f;
            return Alpha = 1f;
        }
        float target = overVoid && !gaveUp
            ? 1f - MathF.Min(1f, TimeToFloor(feetZ - floorZ, speedDown, gravity) / OutSeconds) : 0f;
        // the dip darkens as the crossing nears and clears at InSeconds' pace, never faster
        Alpha = target >= Alpha ? target : MathF.Max(target, Alpha - MathF.Max(dt, 0f) / InSeconds);
        return Alpha;
    }

    /// <summary>The time a body <paramref name="height"/> above the floor, falling at <paramref name="speedDown"/>
    /// (negative: rising) under <paramref name="gravity"/>, takes to reach it: g/2 t^2 + v t - h = 0.</summary>
    public static float TimeToFloor(float height, float speedDown, float gravity)
    {
        if (height <= 0f) return 0f;
        if (gravity <= 0f) return speedDown > 0f ? height / speedDown : float.PositiveInfinity;
        return (-speedDown + MathF.Sqrt(speedDown * speedDown + 2f * gravity * height)) / gravity;
    }
}
