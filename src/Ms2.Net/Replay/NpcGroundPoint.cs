using System.Numerics;

namespace Ms2.Net.Replay;

/// <summary>
/// PCBase::FUN_141678710 (m_pos9ac) of an npc: the ground point under it. CNpc::vfunc_32 (@0x141090cd0,
/// unit_14108e1e0_npcactorandvibrate.cpp:832-839) runs PCBase::vfunc_93 (pcbase.cpp:2458-2476) each update while its shadow
/// is shown; an npc has no physics body, so it takes CPhysXHelper::RayCastFixedDirection from its position straight down
/// with no length limit (fLen 0 is FLT_MAX, physxhelper.cpp:199-201): the hit point, zero when nothing is under it.
/// A magic on a cube path aims at it (CMagic::UpdateTargetPosition, magicdata.cpp:1468-1480).
/// The point is read again only when the npc has moved; a miss is not kept (the field's ground may come later).
/// A hidden shadow leaves the client's point at its last value; here it follows the npc, so a point is never stale.
/// </summary>
public struct NpcGroundPoint
{
    /// <summary>How far down the ray looks: the whole field (the client's ray has no end).</summary>
    public const float Reach = 100000f;

    Vector3 at, ground;
    bool known;

    /// <summary>The ground point under <paramref name="pos"/> (client space, z up) as <paramref name="probe"/> finds it,
    /// zero without ground under it or without a probe.</summary>
    public Vector3 Under(Vector3 pos, INpcGroundProbe probe)
    {
        if (known && pos == at) return ground;
        known = false;
        if (probe == null || !probe.Down(pos.X, pos.Y, pos.Z, pos.Z - Reach, out float z)) return Vector3.Zero;
        at = pos; ground = new Vector3(pos.X, pos.Y, z); known = true;
        return ground;
    }
}
