using Godot;

namespace Ms2Godot;

/// <summary>
/// One ray query and one exclude list, reused by a caller that casts every frame: a new RefCounted query and Array per
/// cast is finalizable garbage (the way BlobShadow already reuses its own). Every field a caller varies is set on each
/// <see cref="Set"/>; the rest stay at the defaults a fresh query has, so a cast gives the result a new one would.
/// </summary>
sealed class RayQuery
{
    readonly PhysicsRayQueryParameters3D query = new();
    /// <summary>The exclude list; add to it and assign <see cref="Query"/>.Exclude again (the property takes a copy).</summary>
    public readonly Godot.Collections.Array<Rid> Ex = new();
    public PhysicsRayQueryParameters3D Query => query;

    /// <summary>
    /// A stand-in for CPhysXHelper::CastRay (physxhelper.cpp:187-232): scene raycastAllShapes, which has no cull option.
    /// A triangle mesh is double-sided for rays only with NX_MESH_DOUBLE_SIDED (Nxp.h:247), and NiPhysXMeshDesc copies
    /// its Mesh Flags into the triangle mesh desc's meshFlags (ToTriMeshDesc, NiPhysXMeshDesc.cpp:359). Every
    /// NiPhysXMeshDesc in the game data has Mesh Flags 0 (a survey of the fields' NIFs, not something the code fixes), so a
    /// ray passes through a mesh triangle from behind. The field's mesh shapes are one-sided in the PhysX winding.
    /// The groups mask is the caller's (RayCastFromPoint's nMask), as Godot collision layer bits: bit n = group n
    /// (MoveConfig.NpcLayer). Without one the cast tests every layer.
    /// </summary>
    public static RayQuery CastRay(uint groups = uint.MaxValue)
    {
        var r = new RayQuery();
        r.query.HitBackFaces = false;
        r.query.CollisionMask = groups;
        return r;
    }

    public PhysicsRayQueryParameters3D Set(Vector3 from, Vector3 to, Rid exclude)
    {
        query.From = from; query.To = to;
        Ex.Clear(); Ex.Add(exclude);
        query.Exclude = Ex;
        return query;
    }

    /// <summary>
    /// The nearest hit of a ray from <paramref name="from"/> to <paramref name="to"/> on a collider whose PropCollisionGroup
    /// bit is in <paramref name="groups"/> (a collider without one is group 0): a hit of another group is excluded and the
    /// ray cast again, up to 16 times. The hit's collider is its instance id; the "collider" key would make an object
    /// Variant (a finalizable disposer, 116 B a ray), so the group comes from <see cref="ColliderGroups"/> and a caller
    /// that needs the object takes it from the id.
    /// With <paramref name="seenOnly"/> a hit on a <see cref="ShapeTag.Unseen"/> shape is passed too: the ray goes on from
    /// <see cref="PastUnseen"/> beyond the hit, inside the shape (a box, convex), which a ray does not hit from inside; the
    /// shape's body may hold seen shapes as well, so it is not excluded. A drawn cube of <paramref name="drawn"/> that holds
    /// the point it would go on from stands flush with (or within <see cref="PastUnseen"/> of) the unseen face, a whitebox
    /// wrapping a cube column: the ray going on from inside the cube would not meet it, so the hit counts as the cube's.
    /// </summary>
    public Hit? Nearest(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, Rid self, uint groups, bool seenOnly = false,
        Movement.CubeGrid drawn = null)
    {
        var q = Set(from, to, self);
        for (int i = 0; i < 16; i++)
        {
            if (!Cast(space, q, out var hit, out var rid)) return null;
            if ((groups & (1u << ColliderGroups.Of(hit.ColliderId))) == 0)
            {
                Ex.Add(rid);
                q.Exclude = Ex;
                continue;
            }
            if (!seenOnly || !ColliderTags.Unseen(hit.ColliderId, hit.Shape)) return hit;
            var past = hit.Position + (to - from).Normalized() * PastUnseen;
            if (drawn != null && drawn.DrawnAt(past)) return hit;
            q.From = past;
        }
        return null;
    }

    /// <summary>How far past an unseen shape's face <see cref="Nearest"/> starts again.</summary>
    const float PastUnseen = 0.5f;

    public readonly record struct Hit(Vector3 Position, Vector3 Normal, ulong ColliderId, int Shape);

#if GODOT4_8_OR_GREATER
    // the non-allocating query (Godot 4.8): one result object for every caller, main thread only;
    // Cast and CastPosition copy its fields out before they return, so no caller sees another's result
    static readonly PhysicsIntersectRayResult3D result = new();
#endif

    /// <summary>One intersect_ray: the hit and the hit body's rid, or false. Main thread only.</summary>
    public static bool Cast(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D q, out Hit hit, out Rid rid)
    {
#if GODOT4_8_OR_GREATER
        if (!space.IntersectRayInto(q, result)) { hit = default; rid = default; return false; }
        hit = new Hit(result.Position, result.Normal, result.ColliderId, result.ColliderShape);
        rid = result.ColliderRid;
#else
        using var d = space.IntersectRay(q);
        if (d.Count == 0) { hit = default; rid = default; return false; }
        hit = new Hit((Vector3)d[PhysicsKeys.Position], (Vector3)d[PhysicsKeys.Normal], (ulong)d[PhysicsKeys.ColliderId], (int)d[PhysicsKeys.Shape]);
        rid = (Rid)d[PhysicsKeys.Rid];
#endif
        return true;
    }

    /// <summary>One intersect_ray: the hit point, or null. Main thread only.</summary>
    public static Vector3? CastPosition(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D q)
    {
#if GODOT4_8_OR_GREATER
        return space.IntersectRayInto(q, result) ? result.Position : null;
#else
        using var d = space.IntersectRay(q);
        return d.Count == 0 ? null : (Vector3)d[PhysicsKeys.Position];
#endif
    }

    /// <summary>
    /// <see cref="Nearest"/> straight down from <paramref name="from"/> for <paramref name="len"/> (0 = unlimited,
    /// <see cref="Movement.MoveConfig.UnlimitedRay"/>), without the engine's near-origin blind zone: the stand-in for
    /// CPhysXHelper::CastRay's down casts (physxhelper.cpp:187-234, NxScene::raycastAllShapes; m_maxDist 0 reads as FLT_MAX at
    /// :200-201), which hit a triangle at any distance from the origin, a face through the origin too. Allocates nothing.
    /// See <see cref="CastDownSplit"/>.
    /// </summary>
    public Hit? NearestDown(PhysicsDirectSpaceState3D space, Vector3 from, float len, Rid self, uint groups)
    {
        var c = new NearestCast(this, space, self, groups);
        return CastDownSplit(ref c, from, len > 0f ? len : Movement.MoveConfig.UnlimitedRay, out var hit) ? hit : null;
    }

    /// <summary>One straight cast of a <see cref="CastDownSplit"/> stage: the nearest hit on the segment, or false.</summary>
    public interface ISegmentCast
    {
        bool Cast(Vector3 from, Vector3 to, out Hit hit);
    }

    readonly struct NearestCast : ISegmentCast
    {
        readonly RayQuery q;
        readonly PhysicsDirectSpaceState3D space;
        readonly Rid self;
        readonly uint groups;

        public NearestCast(RayQuery q, PhysicsDirectSpaceState3D space, Rid self, uint groups)
        {
            this.q = q; this.space = space; this.self = self; this.groups = groups;
        }

        public bool Cast(Vector3 from, Vector3 to, out Hit hit)
        {
            if (q.Nearest(space, from, to, self, groups) is { } h) { hit = h; return true; }
            hit = default;
            return false;
        }
    }

    /// <summary>
    /// A down cast of <paramref name="len"/> from <paramref name="from"/> in stages, so it hits what CPhysXHelper::CastRay
    /// hits (raycastAllShapes from t = 0). GodotPhysics3D takes a triangle hit only at t &gt; CMP_EPSILON (1e-5 of the
    /// segment: Geometry3D::segment_intersects_triangle via GodotFaceShape3D::intersect_segment) and d &gt; 0
    /// (GodotConcavePolygonShape3D::_cull_segment), so one ray of 1,000,000 passes through every mesh face within 10 of its
    /// origin (1 on a ray of 100,000), a face through the origin too; a box has no such zone. The stages
    /// (<see cref="Ms2.Formats.World.SpawnGroundSnap"/>'s constants): a near ray of up to 200 from 0.05 above the origin
    /// (zone 0.002), whose hit counts when it is not above the origin (a face in the lift is cast again from the origin
    /// itself); then the rest from 150 below the origin (its zone of up to 10 lies inside the near ray's 200). Nothing
    /// allocates for a struct <typeparamref name="T"/>.
    /// </summary>
    public static bool CastDownSplit<T>(ref T caster, Vector3 from, float len, out Hit hit) where T : struct, ISegmentCast
    {
        float near = System.MathF.Min(len, Ms2.Formats.World.SpawnGroundSnap.NearRayLength);
        var nearTo = from + Vector3.Down * near;
        if (caster.Cast(from + Vector3.Up * Ms2.Formats.World.SpawnGroundSnap.SurfaceRayEps, nearTo, out hit))
        {
            if (Ms2.Formats.World.SpawnGroundSnap.IsAtOrBelowOrigin(from.Y, hit.Position.Y)) return true;
            if (caster.Cast(from, nearTo, out hit)) return true;
        }
        if (len <= near) { hit = default; return false; }
        return caster.Cast(from + Vector3.Down * (near - Ms2.Formats.World.SpawnGroundSnap.NearRayOverlap), from + Vector3.Down * len, out hit);
    }

    // CastDownUnlimited's query, main thread only: its mask is set per call
    static RayQuery unlimited;

    /// <summary>
    /// Unlimited-length downward stand-in for CPhysXHelper::RayCastFixedDirection (physxhelper.cpp:451-470 -> CastRay,
    /// physxhelper.cpp:187-234, NxScene::raycastAllShapes with fMaxDist = FLT_MAX) for a caller with no query of its own:
    /// <see cref="NearestDown"/> on one shared query, nothing excluded. Main thread only.
    /// </summary>
    public static Hit? CastDownUnlimited(PhysicsDirectSpaceState3D space, Vector3 from, uint groups)
    {
        unlimited ??= CastRay();
        unlimited.query.CollisionMask = groups;
        return unlimited.NearestDown(space, from, 0f, default, groups);
    }
}

/// <summary>
/// A collider's PropCollisionGroup by its instance id, read once: an instance id is not reused in a session and the group
/// is set when the collider is built. Cleared when a field leaves the tree (Field._ExitTree), so it holds one field's
/// colliders at a time.
/// </summary>
static class ColliderGroups
{
    static readonly System.Collections.Generic.Dictionary<ulong, int> byId = new();

    public static int Of(ulong colliderId)
    {
        if (byId.TryGetValue(colliderId, out int g)) return g;
        g = ColliderTags.Group(GodotObject.InstanceFromId(colliderId));
        byId[colliderId] = g;
        return g;
    }

    /// <summary>A collider whose group changes at runtime (FieldBuilder.TriggerCollider.SetGroup, the Trigger packet's show/hide) updates its entry.</summary>
    public static void Set(ulong colliderId, int group) => byId[colliderId] = group;

    /// <summary>Empties the groups and the field bodies <see cref="ColliderTags.Unseen"/> keeps.</summary>
    public static void Clear()
    {
        byId.Clear();
        ColliderTags.ClearBodies();
    }
}

/// <summary>
/// The same cast as <see cref="RayQuery.CastRay"/> (one-sided on mesh triangles, the caller's groups mask, bodies only, one
/// excluded body) through a RayCast3D node cast on demand: the hit comes back as values, where IntersectRay returns a new
/// tracked Dictionary per cast. For a caller that casts many rays a frame on the main thread; the node is an internal child
/// of <c>owner</c>, made at the first cast.
/// </summary>
sealed class NodeRay
{
    readonly uint groups;
    RayCast3D ray;
    Rid excluded;

    public NodeRay(uint groups) => this.groups = groups;

    /// <summary>Whether a ray from <paramref name="from"/> to <paramref name="to"/> hits, and where.</summary>
    public bool Cast(Node3D owner, Vector3 from, Vector3 to, Rid exclude, out Vector3 at)
    {
        if (ray == null || !GodotObject.IsInstanceValid(ray))
        {
            // top level: Position is the global origin and the basis stays identity, so the target is to - from
            ray = new RayCast3D { Enabled = false, TopLevel = true, ExcludeParent = false, HitBackFaces = false, HitFromInside = false,
                CollideWithAreas = false, CollideWithBodies = true, CollisionMask = groups };
            owner.AddChild(ray, false, Node.InternalMode.Back);
            excluded = default;
        }
        if (exclude != excluded)
        {
            if (excluded.IsValid) ray.RemoveExceptionRid(excluded);
            if (exclude.IsValid) ray.AddExceptionRid(exclude);
            excluded = exclude;
        }
        ray.Position = from;
        ray.TargetPosition = to - from;
        ray.ForceRaycastUpdate();
        if (!ray.IsColliding()) { at = default; return false; }
        at = ray.GetCollisionPoint();
        return true;
    }
}
