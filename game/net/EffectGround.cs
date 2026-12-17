using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

/// <summary>
/// The ground an onGround effect root goes to (<see cref="EffectOnGround"/>, EffectNode::UpdateWorldData,
/// effectservice.cpp:971-983). The client snaps the root every frame, whatever its parent (the world effect root, an
/// actor's node, a bone, a weapon): an effect snaps once at its start, for the spot its view test reads (the root's
/// Update before it, nifeffectparam.cpp:740-746), and again on each step (<see cref="EffectInstance.SetOnGround"/>), so a
/// root that moves or whose ground changes follows the ground. Each field collider stands for an entity, its group the
/// entity's PropCollisionGroup.
/// The cast is one reused RayCast3D per world, an internal child of the world's viewport: IntersectRay returns a new
/// Dictionary wrapper per cast (96 B each, a root per frame), a RayCast3D's results are values. Until a world's cast is in
/// the tree (it is added deferred, so a snap inside a tree change cannot fail to add it) the snap casts through the reused
/// <see cref="RayQuery"/>, with the same mask, faces and group loop.
/// </summary>
static class EffectGround
{
    static RayQuery ray;
    static readonly List<RayCast3D> casts = new();   // one per world, usually one

    /// <summary>The place a root at the world point <paramref name="root"/> under <paramref name="host"/>'s world goes
    /// to; false (and the point as it is) when the ray hits nothing.</summary>
    public static bool Snap(Node3D host, Vector3 root, out Vector3 ground)
    {
        ground = root;
        var world = host.GetWorld3D();
        if (world == null) return false;
        var from = root + Vector3.Up * EffectOnGround.RayUp;
        Vector3 at; ulong id;
        // unlimited, in RayQuery.CastDownSplit's stages: one ray of 1,000,000 misses a mesh face 50 to 60 above the root
        if (CastIn(host, world) is { } cast)
        {
            var c = new NodeCast(cast);
            if (!RayQuery.CastDownSplit(ref c, from, MoveConfig.UnlimitedRay, out var hit)) return false;
            at = hit.Position; id = hit.ColliderId;
        }
        else
        {
            ray ??= RayQuery.CastRay(MoveConfig.DownRayGroups);
            if (ray.NearestDown(world.DirectSpaceState, from, 0f, default, MoveConfig.DownRayGroups) is not { } hit) return false;
            at = hit.Position; id = hit.ColliderId;
        }
        ground = at + Vector3.Up * EffectOnGround.Lift(ColliderGroups.Of(id));
        return true;
    }

    /// <summary><paramref name="place"/> (a root's transform under <paramref name="host"/>, its file translate
    /// <paramref name="fileAt"/> under that) moved so the root's world translate is on the ground.</summary>
    public static Transform3D OnGround(Transform3D place, Node3D host, Vector3 fileAt)
    {
        var w = host.GlobalTransform;
        var root = w * place * fileAt;
        if (!Snap(host, root, out var ground)) return place;
        place.Origin += w.Basis.Inverse() * (ground - root);
        return place;
    }

    /// <summary>The world's cast once it is in the tree; null before (the first call queues it).</summary>
    static RayCast3D CastIn(Node3D host, World3D world)
    {
        for (int i = casts.Count - 1; i >= 0; i--)
        {
            var c = casts[i];
            if (!GodotObject.IsInstanceValid(c)) { casts.RemoveAt(i); continue; }
            if (c.IsInsideTree() ? c.GetWorld3D() == world : c.HasMeta(PendingFor) && c.GetMeta(PendingFor).AsGodotObject() == world)
                return c.IsInsideTree() ? c : null;
        }
        // RayQuery.CastRay's settings: back faces not hit, bodies only, the down ray's groups; Enabled off so it casts only
        // when asked; its parent is the viewport, so its position is the world point
        var cast = new RayCast3D
        {
            Enabled = false, HitBackFaces = false, HitFromInside = false, CollideWithAreas = false, CollideWithBodies = true,
            CollisionMask = MoveConfig.DownRayGroups, ExcludeParent = false,
        };
        cast.SetMeta(PendingFor, world);
        casts.Add(cast);
        host.GetViewport().CallDeferred(Node.MethodName.AddChild, cast, false, (int)Node.InternalMode.Back);
        return null;
    }
    static readonly StringName PendingFor = "ms2_ground_world";

    /// <summary>A <see cref="RayQuery.CastDownSplit"/> stage on the world's cast (<see cref="Nearest"/>).</summary>
    readonly struct NodeCast : RayQuery.ISegmentCast
    {
        readonly RayCast3D cast;
        public NodeCast(RayCast3D cast) => this.cast = cast;

        public bool Cast(Vector3 from, Vector3 to, out RayQuery.Hit hit)
        {
            if (Nearest(cast, from, to, out var at, out ulong id)) { hit = new RayQuery.Hit(at, default, id, 0); return true; }
            hit = default;
            return false;
        }
    }

    /// <summary><see cref="RayQuery.Nearest"/> on the cast: the nearest hit on a collider whose group is in the down
    /// ray's groups, a hit of another group excluded and the ray cast again, up to 16 times.</summary>
    static bool Nearest(RayCast3D cast, Vector3 from, Vector3 to, out Vector3 at, out ulong id)
    {
        cast.Position = from;
        cast.TargetPosition = to - from;
        bool excluded = false, found = false;
        at = default; id = 0;
        for (int i = 0; i < 16; i++)
        {
            cast.ForceRaycastUpdate();
            if (!cast.IsColliding()) break;
            var rid = cast.GetColliderRid();
            id = PhysicsServer3D.BodyGetObjectInstanceId(rid);
            if ((MoveConfig.DownRayGroups & (1u << ColliderGroups.Of(id))) != 0) { at = cast.GetCollisionPoint(); found = true; break; }
            cast.AddExceptionRid(rid);
            excluded = true;
        }
        if (excluded) cast.ClearExceptions();
        return found;
    }
}
