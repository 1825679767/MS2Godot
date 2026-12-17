namespace Ms2.Formats.World;

/// <summary>
/// Pure rules of CSceneStateGame::OnAddUser's spawn ground snap (scenestategame.cpp:11138, 11174-11181) and
/// CPhysXHelper::CheckCapsuleOverlap (@0x14168a770, physxhelper.cpp:529-556):
/// - Raise the packet point by <see cref="Lift"/> (25 units).
/// - RayCastFixedDirection straight down on <see cref="DownRayGroups"/> (0x389: groups 0, 3, 7, 8, 9; physxhelper.cpp:454).
/// - If hit, raise the hit by <see cref="Lift"/> (25 units) and test CheckCapsuleOverlap on
///   <see cref="CheckCapsuleOverlapGroups"/> (0x289: groups 0, 3, 7, 9; water group 8 excluded; physxhelper.cpp:554)
///   with the PC capsule (radius 25, height 105, foot offset 52.5). Snap when clear; otherwise keep the raised packet point.
/// </summary>
public static class SpawnGroundSnap
{
    public const float Lift = 25f;
    public const float CapsuleRadius = 25f;
    public const float CapsuleHeight = 105f;
    public const float CapsuleFootOffset = 52.5f;
    public const uint DownRayGroups = 0x389;
    public const uint CheckCapsuleOverlapGroups = 0x289;

    /// <summary>
    /// Two-stage downward ray parameters for porting CPhysXHelper::RayCastFixedDirection with unlimited length
    /// (physxhelper.cpp:451-470 -> CastRay, physxhelper.cpp:187-234, NxScene::raycastAllShapes with fMaxDist = FLT_MAX).
    /// GodotPhysics3D's Geometry3D::segment_intersects_triangle (via GodotFaceShape3D::intersect_segment) requires
    /// t &gt; CMP_EPSILON (1e-5 of segment length), and GodotConcavePolygonShape3D::_cull_segment requires d &gt; 0, so a single
    /// 1,000,000-unit ray misses ConcavePolygonShape3D faces within [0, 10] units of the origin (including coplanar faces
    /// at t = 0, which PhysX hits). Casting a near ray of <see cref="NearRayLength"/> lifted by <see cref="SurfaceRayEps"/>
    /// first (rejecting hits above origin + <see cref="CoplanarTol"/>) and falling back with <see cref="NearRayOverlap"/>
    /// closes both the coplanar and near blind zones.
    /// </summary>
    public const float NearRayLength = 200f;
    public const float NearRayOverlap = 50f;
    public const float SurfaceRayEps = 0.05f;
    public const float CoplanarTol = 0.005f;

    /// <summary>kPos.z += 25.0f (scenestategame.cpp:11138).</summary>
    public static float RaisedZ(float packetZ) => packetZ + Lift;

    /// <summary>True when a downward ray hit lies at (coplanar, t = 0) or below the ray origin.</summary>
    public static bool IsAtOrBelowOrigin(float originZ, float hitZ) => hitZ <= originZ + CoplanarTol;

    /// <summary>Final spawn Z: <c>groundHitZ + 25</c> when the down ray hit and the capsule at that point does not overlap
    /// <see cref="CheckCapsuleOverlapGroups"/>, else <c>packetZ + 25</c> (scenestategame.cpp:11174-11181).</summary>
    public static float ResolveZ(float packetZ, float? groundHitZ, bool capsuleOverlapsAtSnap)
    {
        float raised = packetZ + Lift;
        if (groundHitZ is not { } hit) return raised;
        return capsuleOverlapsAtSnap ? raised : hit + Lift;
    }
}
