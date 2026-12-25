using System;
using Godot;

namespace Ms2Godot.World;

/// <summary>
/// The server's position test for a return after a fall (kms2525 FieldManager.ValidPosition, FieldManager.cs:373-398), for a
/// field without a server. The server asks its navmesh for a polygon in the box of half extents 200, 400, 200 around the
/// point; the field's own collision answers the same question without a navmesh: a floor lies in that box on which an npc of
/// the server's navmesh settings can stand (no steeper than 47 degrees, 140 free above it: NavConfig). The client itself has
/// no such test. Asked once per fall.
/// </summary>
public static class FieldFloor
{
    const float Half = 200, HalfHeight = 400, Step = 50, Headroom = 140;
    const uint DownGroups = 0x389;   // RayCastFixedDirection's default groups (physxhelper.cpp @0x14168a310)
    static readonly float SlopeCos = MathF.Cos(47 * MathF.PI / 180);
    static RayQuery ray;

    /// <summary>Whether a floor to stand on lies near <paramref name="at"/> (Godot axes, field scale). Main thread only.</summary>
    public static bool Near(PhysicsDirectSpaceState3D space, Vector3 at)
    {
        if (!at.IsFinite()) return false;
        ray ??= RayQuery.CastRay(DownGroups);
        // the columns from the middle outwards: the point a return goes to stands over a floor nearly always
        for (float r = 0; r <= Half; r += Step)
            for (float x = -r; x <= r; x += Step)
                for (float z = -r; z <= r; z += MathF.Abs(x) == r || r == 0 ? Step : 2 * r)
                    if (Stands(space, at + new Vector3(x, 0, z))) return true;
        return false;
    }

    static bool Stands(PhysicsDirectSpaceState3D space, Vector3 column)
    {
        var from = column + Vector3.Up * HalfHeight;
        var to = column + Vector3.Down * HalfHeight;
        for (int i = 0; i < 16 && from.Y > to.Y; i++)
        {
            if (ray.Nearest(space, from, to, default, DownGroups) is not { } hit) return false;
            if (hit.Normal.Y > SlopeCos && ray.Nearest(space, hit.Position + Vector3.Up, hit.Position + Vector3.Up * Headroom, default, DownGroups) == null)
                return true;
            from = hit.Position + Vector3.Down;
        }
        return false;
    }
}
