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
    /// </summary>
    public Hit? Nearest(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, Rid self, uint groups)
    {
        var q = Set(from, to, self);
        for (int i = 0; i < 16; i++)
        {
            if (!Cast(space, q, out var hit, out var rid)) return null;
            if ((groups & (1u << ColliderGroups.Of(hit.ColliderId))) != 0) return hit;
            Ex.Add(rid);
            q.Exclude = Ex;
        }
        return null;
    }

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
    /// Unlimited-length downward stand-in for CPhysXHelper::RayCastFixedDirection (physxhelper.cpp:451-470 -> CastRay,
    /// physxhelper.cpp:187-234, NxScene::raycastAllShapes with fMaxDist = FLT_MAX).
    /// Closes the GodotPhysics3D triangle-ray blind zone (Geometry3D::segment_intersects_triangle via
    /// GodotFaceShape3D::intersect_segment requires t &gt; CMP_EPSILON = 1e-5 of segment length, 10 units on a 1,000,000-unit
    /// ray, and GodotConcavePolygonShape3D::_cull_segment requires d &gt; 0, rejecting coplanar t = 0 hits) by casting a
    /// lifted near ray first and falling back to the far ray with overlap.
    /// Main thread only.
    /// </summary>
    public static Hit? CastDownUnlimited(PhysicsDirectSpaceState3D space, Vector3 from, uint groups)
    {
        using var q = new PhysicsRayQueryParameters3D { CollisionMask = groups, HitBackFaces = false };
        q.From = from + Vector3.Up * Ms2.Formats.World.SpawnGroundSnap.SurfaceRayEps;
        q.To = from + Vector3.Down * Ms2.Formats.World.SpawnGroundSnap.NearRayLength;
        if (Cast(space, q, out var hit, out _))
        {
            if (Ms2.Formats.World.SpawnGroundSnap.IsAtOrBelowOrigin(from.Y, hit.Position.Y))
                return hit;
            q.From = from;
            if (Cast(space, q, out hit, out _))
                return hit;
        }
        q.From = from + Vector3.Down * (Ms2.Formats.World.SpawnGroundSnap.NearRayLength - Ms2.Formats.World.SpawnGroundSnap.NearRayOverlap);
        q.To = from + Vector3.Down * Movement.MoveConfig.UnlimitedRay;
        return Cast(space, q, out hit, out _) ? hit : null;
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

    public static void Clear() => byId.Clear();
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
