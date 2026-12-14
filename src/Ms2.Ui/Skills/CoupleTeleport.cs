namespace Ms2.Ui.Skills;

/// <summary>
/// StateCoupleEmotion::vfunc_24 (@0x140b811d0, statecoupleemotion.cpp:560-618), which only MyPC::FUN_141528e50 calls, at the
/// end of the own warp (mypc.cpp:2789-2790) on the PC's current state: the feet dropped onto the ground under them, the
/// body turned to the path's owner node and the teleport effect put at the feet.
/// </summary>
public static class CoupleTeleport
{
    /// <summary>The GetGroundDistance length (:571).</summary>
    public const float GroundReach = 50f;

    /// <summary>
    /// The feet height after the drop (:566-579): with ground within <see cref="GroundReach"/> under the feet
    /// (CPhysXHelper::GetGroundDistance, the distance down to the hit), z less the distance plus 1; without it the partner's
    /// height when the partner is in the field (FindPCById), else z unchanged.
    /// </summary>
    public static float DropZ(float z, float? groundDistance, float? partnerZ) =>
        groundDistance is { } d ? z - (d - 1f) : partnerZ ?? z;
}
