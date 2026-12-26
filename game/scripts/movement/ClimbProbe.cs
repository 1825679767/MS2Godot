using Godot;

namespace Ms2Godot.Movement;

/// <summary>
/// StateClimb's wall tests (state.cpp:1254-1390, 1497-1593) and PC::FUN_14165b500(1)'s wall ahead (pc.cpp:3839-3880) on
/// Godot rays, shared by the own player's climb and another player's. Points and directions are Godot world space; the
/// cube tests read the field's cubes (no cubes: no climbable wall).
/// </summary>
readonly struct ClimbProbe
{
    /// <summary>
    /// StateClimb::FUN_1417bc010: the PhysX collision groups the climb rays test, 0x201 = groups 0 and 9 (cubes and
    /// props). Group 8 (water) is not among them, so a fluid cube is no climbing wall.
    /// </summary>
    public const uint ClimbGroups = 0x201;

    /// <summary>The same on a Mushking Royale field of the global client (IsSurvivalField in its StateClimb::FUN_1417bc010): group 9
    /// alone, so a prop of group 0 is neither a wall to climb nor in the way of one.</summary>
    public const uint SurvivalClimbGroups = 0x200;

    /// <summary>StateClimb::FUN_1417bc010's groups; <paramref name="survival"/>: the field is a global session's survival one.</summary>
    public static uint GroupsOn(bool survival) => survival ? SurvivalClimbGroups : ClimbGroups;

    /// <summary>StateClimb::FUN_1417bda60's top-of-wall rays set m_groups = 1: group 0 only, so a cube (group 9) or water
    /// (group 8) above the hands is no more wall there.</summary>
    public const uint TopGroups = 1;

    /// <summary>CPhysXHelper::GetGroundDistance casts on 0x389: groups 0, 3, 7, 8 and 9 (water included).</summary>
    public const uint GroundGroups = 0x389;

    /// <summary>PC::FUN_14165b500(1) tries two directions (<see cref="WallAhead"/>).</summary>
    public const int WallAheadTries = 2;

    static readonly Vector3 PlusY = FieldBuilder.ToGodotPoint(new Ms2.Formats.Model.Vec3(0, 1, 0));
    static readonly Vector3[] WallDirsY = { PlusY, Vector3.Right }, WallDirsX = { Vector3.Right, PlusY };
    static readonly (int Dx, int Dy)[] TopSidesX = { (0, 1), (0, -1) }, TopSidesY = { (-1, 0), (1, 0) };

    readonly RayQuery q;
    readonly PhysicsDirectSpaceState3D space;
    readonly Rid self;
    readonly CubeGrid cubes;
    readonly uint climbGroups;

    public ClimbProbe(RayQuery q, PhysicsDirectSpaceState3D space, Rid self, CubeGrid cubes, bool survival = false)
    {
        climbGroups = GroupsOn(survival);
        this.q = q;
        this.space = space;
        this.self = self;
        this.cubes = cubes;
    }

    /// <summary>The nearest hit of a ray on a collider whose PropCollisionGroup bit is in <paramref name="groups"/>
    /// (a collider without one is group 0); the client's CastRay passes the groups to raycastAllShapes. A direction that
    /// normalizes to zero casts nothing (CastRay returns false for it, physxhelper.cpp:207-209).</summary>
    public (Vector3 pos, Vector3 normal)? Ray(Vector3 from, Vector3 dir, float len, uint groups, bool seenOnly = false)
    {
        var d = dir.Normalized();
        if (d == Vector3.Zero || space == null) return null;
        return q.Nearest(space, from, from + d * len, self, groups, seenOnly, cubes) is { } hit ? (hit.Position, hit.Normal) : null;
    }

    /// <summary>StateClimb::FUN_1417bd6c0's ray (state.cpp:1305-1316), 50 up or down from <paramref name="from"/> (Godot space): the
    /// moving block it hits, by its speed along the game's z and the distance; null for anything else and for the shape of the hit
    /// report (<paramref name="hitOwner"/>, <paramref name="hitSub"/>).</summary>
    public static (float VelocityZ, float Dist)? MarkerRay(RayQuery q, CollisionObject3D body, Vector3 from, bool up, bool survival,
        Ms2.Ui.BreakableObjects platforms, ulong hitOwner, int hitSub)
    {
        if (platforms == null || !body.IsInsideTree()) return null;
        var to = from + (up ? Vector3.Up : Vector3.Down) * 50f;
        if (q.Nearest(body.GetWorld3D().DirectSpaceState, from, to, body.GetRid(), GroupsOn(survival)) is not { } h) return null;
        var collider = GodotObject.InstanceFromId(h.ColliderId);
        if (!ColliderTags.Owner(collider, h.Shape, out ulong id, out int sub) || (id == hitOwner && sub == hitSub)) return null;
        return platforms.Find(ColliderTags.Of(collider, h.Shape).Breakable) is { } marker ? ((float)marker.Velocity.Z, from.DistanceTo(h.Position)) : null;
    }

    /// <summary>
    /// PC::FUN_14165b500(1)'s try <paramref name="i"/> (pc.cpp:3839-3880): a ray 90 above the feet along +Y then +X (MS2
    /// axes; +X first when the yaw is under 135) up to 58; its normal's reverse is cast again, and a cube there gives the
    /// feet 28 off the wall. PC::FUN_14165c090's wall ahead at +54 along the current facing must hit too. The feet and the
    /// wall's normal, or null; the room for the body (the capsule overlap) is the caller's test.
    /// </summary>
    public (Vector3 Target, Vector3 Normal)? WallAhead(Vector3 feet, Vector3 forward, float yawDeg, int i)
    {
        if (cubes == null) return null;
        var d = (Mathf.PosMod(yawDeg, 360f) < 135f ? WallDirsX : WallDirsY)[i];
        var origin = feet + new Vector3(0, MoveConfig.ClimbHigh, 0);
        if (Ray(origin, d, MoveConfig.ClimbSnapReach, climbGroups) is not var (_, n1)) return null;
        if (Ray(origin, -n1, MoveConfig.ClimbSnapReach, climbGroups) is not var (p2, n2)) return null;
        if (cubes.CubeAt(p2 - n2) == null) return null;
        var target = p2 + n2 * MoveConfig.ClimbSnapGap - new Vector3(0, MoveConfig.ClimbHigh, 0);
        if (Ray(target + new Vector3(0, MoveConfig.ClimbLow, 0), forward, MoveConfig.ClimbRay, climbGroups) == null) return null;
        return (target, n2);
    }

    /// <summary>
    /// StateClimb::IsWallInFront: a wall within 50 ahead of the hands (feet + 90). A shape with nothing drawn
    /// (<see cref="ShapeTag.Unseen"/>) is no wall here, where the client's ray meets any shape of groups 0 and 9
    /// (state.cpp:1216; CastRay, physxhelper.cpp:187-232): its climb goes on up an invisible box standing on a cube column
    /// as long as the box goes (an arena fence of Pyratalos, riyukuro/MS2Godot#230), ours stops with the hands past the
    /// column's top. The top-of-wall rays (<see cref="TopClear"/>) still meet such a box, so the climb does not go over
    /// into it either. A drawn cube flush behind such a box is a wall (<see cref="RayQuery.Nearest"/>'s drawn cubes), and an
    /// invisible cube (an MS2CubeProp with no NifAsset, its own box unseen) is none.
    /// </summary>
    public bool WallInFront(Vector3 feet, Vector3 forward) =>
        Ray(feet + new Vector3(0, MoveConfig.ClimbHigh, 0), forward, MoveConfig.ClimbRay, climbGroups, seenOnly: true) != null;

    /// <summary>StateClimb::FUN_1417bd030 (MoveLeft / MoveRight's test): a cube within 50 ahead, 30 to that
    /// <paramref name="side"/> and 54 up.</summary>
    public bool SideCube(Vector3 feet, Vector3 forward, Vector3 side)
    {
        if (cubes == null) return false;
        var from = feet + side * MoveConfig.ClimbSide + new Vector3(0, MoveConfig.ClimbLow, 0);
        return Ray(from, forward, MoveConfig.ClimbRay, climbGroups) is var (p, n) && cubes.CubeAt(p - n) != null;
    }

    /// <summary>HasClimbableWallAhead: a cube with no cube on it, whose top the hands (feet + 90) reach, and
    /// FUN_1417bd420: no cube up and to the side within 100 of the hands.</summary>
    public bool HasClimbableWallAhead(Vector3 feet, Vector3 forward)
    {
        if (cubes == null) return false;
        if (Ray(feet + new Vector3(0, MoveConfig.ClimbLow, 0), forward, MoveConfig.ClimbRay, climbGroups) is not var (p, n)) return false;
        if (cubes.CubeAt(p - n) is not { } wall) return false;
        if (cubes.Neighbour(wall, 0, 0, 1) != null) return false;
        var top = cubes.Position(wall);
        if (feet.Y + MoveConfig.ClimbHigh < top.Z + MoveConfig.CubeSize) return false;
        var f = CubeGrid.Ms2(forward);
        var offs = f.X > 0.999f ? TopSidesX : TopSidesY;
        var my = CubeGrid.Ms2(feet);
        foreach (var (dx, dy) in offs)
        {
            if (cubes.Neighbour(wall, dx, dy, 1) is not { } edge) continue;
            var e = cubes.Position(edge);
            if (dy != 0) e.X = my.X; else e.Y = my.Y;
            if (new Vector2(e.X - my.X, e.Y - my.Y).Length() < 100f) return false;
        }
        return true;
    }

    /// <summary>StateClimb::FUN_1417bda60's top rays: at +99, and 5 to either side along MS2 x, no group-0 wall ahead.</summary>
    public bool TopClear(Vector3 feet, Vector3 forward)
    {
        var o = feet + new Vector3(0, MoveConfig.ClimbTopRay, 0);
        return Ray(o, forward, MoveConfig.ClimbRay, TopGroups) == null && Ray(o + Vector3.Right * 5f, forward, MoveConfig.ClimbRay, TopGroups) == null
            && Ray(o + Vector3.Left * 5f, forward, MoveConfig.ClimbRay, TopGroups) == null;
    }

    /// <summary>StateClimb::FUN_1417bd310 (state.cpp:1254-1266): the normal of a wall within 50 ahead at +54, or null.</summary>
    public Vector3? WallNormal(Vector3 feet, Vector3 forward) =>
        Ray(feet + new Vector3(0, MoveConfig.ClimbLow, 0), forward, MoveConfig.ClimbRay, climbGroups) is var (_, n) ? n : null;

    /// <summary>GetGroundDistance(feet, 5): ground within 5 under the feet.</summary>
    public bool GroundWithin5(Vector3 feet) => Ray(feet, Vector3.Down, 5f, GroundGroups) != null;

    /// <summary>StateClimb::ClimbOverTop (state.cpp:1571-1593): the height of the ground GetGroundDistance finds from 1 + 2
    /// above the hands and 52 ahead (150 down at most), less the 2 margin; the probe's own height without ground. Its
    /// forward ray record (0x201, 77) only gives that point; it is never cast.</summary>
    public float OverTopY(Vector3 feet, Vector3 forward)
    {
        var probe = feet + new Vector3(0, MoveConfig.ClimbHigh + 1f + 2f, 0) + forward * 52f;
        float dist = 0;
        if (Ray(probe, Vector3.Down, 150f, GroundGroups) is var (hp, _)) dist = probe.Y - hp.Y - 2f;
        return probe.Y - dist;
    }
}
