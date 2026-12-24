using System.Collections.Generic;
using Godot;

namespace Ms2Godot;

/// <summary>
/// What a field collision shape says about its entity, the values the shape's metas held when every shape was a
/// CollisionShape3D node: <see cref="Ground"/> the entity's MapAttribute ("" when it has none, null for a shape with no entity,
/// FieldBuilder.GroundMeta), <see cref="Kind"/> the entity's own PropCollisionGroup where it differs from its body's
/// (a GeneratePhysX box, FieldBuilder.KindMeta; <see cref="NoKind"/> otherwise), <see cref="FallReturn"/> the fall-return cube's
/// entity index (FieldBuilder.FallReturnMeta, -1), <see cref="Breakable"/> the breakable's id (FieldBuilder.BreakableMeta) and
/// <see cref="Cell"/> the cell key of the entity's Position property (FUN_1408a13d0, what PCBase::vfunc_68 keeps of the hit
/// report's entity as m_unk_af4, pcbase.cpp:1800-1801; <see cref="NoCell"/> for a shape with no entity) and
/// <see cref="CoupleBlocked"/> whether the entity refuses couple emotion placement (statecoupleemotion.cpp:1298-1309).
/// <see cref="Unseen"/>: the shape has nothing drawn where it stands, a GeneratePhysX box of an entity with no NifAsset (a
/// trigger mesh's invisible wall) or a PhysXWhitebox; a climb takes no hold on it (Movement.ClimbProbe.WallInFront).
/// <see cref="Cube"/>: the entity is a cube GetCubeByEntity finds with its field70 set (an MS2CubeProp of the map, a placed cube whose
/// item is one), so <see cref="Ms2.Ui.CubeCellMap.PositionOf"/> of <see cref="Cell"/> is its position.
/// </summary>
public readonly record struct ShapeTag(string Ground, int Kind = ShapeTag.NoKind, int FallReturn = -1, string Breakable = null, int Cell = ShapeTag.NoCell, bool CoupleBlocked = false, bool Unseen = false, bool Cube = false)
{
    public const int NoKind = int.MinValue;
    /// <summary>PCBase m_unk_af4's first value (pcbase.cpp:789), never a key FUN_1408a13d0 makes (it packs three bytes).</summary>
    public const int NoCell = 0x7fffffff;

    /// <summary>FUN_1408a13d0 of an entity's Position (field units; the client's efd::Point3 is float).</summary>
    public static int CellOf(double x, double y, double z) => Ms2.Ui.CubeCell.Key(new System.Numerics.Vector3((float)x, (float)y, (float)z));
}

/// <summary>
/// One static body of the field's colliders, made straight on the physics server: no StaticBody3D and no CollisionShape3D
/// per shape. The body's object id is this object's, so a hit's collider (IntersectRay's collider_id, a motion test's
/// GetColliderId, InstanceFromId) is this object, and a hit's shape index is the order the shapes were added in, which
/// <see cref="Tag"/> reads. <see cref="Group"/> is what the body's FieldBuilder.GroupMeta held (0: none). Made and freed by
/// its <see cref="FieldBodies"/>.
/// </summary>
public sealed partial class FieldBody : GodotObject
{
    readonly List<ShapeTag> tags = new();
    uint layer;
    // the body's slot in its FieldBodies list, for an O(1) Remove (-1: not listed)
    internal int Slot = -1;

    public Rid Rid { get; private set; }
    public int Group { get; set; }

    internal FieldBody() { }

    internal FieldBody(uint layer, uint mask, int group)
    {
        Rid = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(Rid, PhysicsServer3D.BodyMode.Static);
        PhysicsServer3D.BodySetCollisionLayer(Rid, layer);
        PhysicsServer3D.BodySetCollisionMask(Rid, mask);
        PhysicsServer3D.BodyAttachObjectInstanceId(Rid, GetInstanceId());
        this.layer = layer;
        Group = group;
    }

    /// <summary>The body's collision layer (bit n = group n; 0: nothing meets it), as StaticBody3D.CollisionLayer.</summary>
    public uint CollisionLayer
    {
        get => layer;
        set { layer = value; PhysicsServer3D.BodySetCollisionLayer(Rid, value); }
    }

    public int ShapeCount => tags.Count;

    /// <summary>The tag of shape <paramref name="shape"/> (a hit's shape index); an index the body does not have has no entity.</summary>
    public ShapeTag Tag(int shape) => (uint)shape < (uint)tags.Count ? tags[shape] : new ShapeTag(null);

    internal void Add(Shape3D shape, Transform3D xform, in ShapeTag tag)
    {
        PhysicsServer3D.BodyAddShape(Rid, shape.GetRid(), xform);
        tags.Add(tag);
    }

    /// <summary>Takes shape <paramref name="shape"/> out of every query or puts it back (PhysicsServer3D.BodySetShapeDisabled);
    /// its index and tag stay, so the other shapes' indices do not move.</summary>
    public void SetShapeDisabled(int shape, bool disabled)
    {
        if (Rid.IsValid && (uint)shape < (uint)tags.Count) PhysicsServer3D.BodySetShapeDisabled(Rid, shape, disabled);
    }

    /// <summary>Moves shape <paramref name="shape"/> to <paramref name="xform"/> (relative to the FieldBodies node).</summary>
    public void SetShapeTransform(int shape, Transform3D xform)
    {
        if (Rid.IsValid && (uint)shape < (uint)tags.Count) PhysicsServer3D.BodySetShapeTransform(Rid, shape, xform);
    }

    internal void Release()
    {
        if (!Rid.IsValid) return;
        PhysicsBodies.Free(Rid);
        Rid = default;
        FieldBodies.Live--;
    }
}

/// <summary>
/// The field's static collider bodies (<see cref="FieldBody"/>), held under the field's Colliders node: the bodies are made
/// with the field build, enter the world's physics space with this node (at its global transform; a shape's transform is
/// relative to it, as a CollisionShape3D's was to a body at the Colliders origin) and leave it with the node. As a
/// StaticBody3D's default disable mode (Remove), the bodies are out of the space while the node is disabled (the field
/// loads with its process mode Disabled) and enter it when the node is enabled again. The transform is taken on enter:
/// the node is not moved after that. Freeing the node frees every body and its object. The shapes are held here while
/// the bodies use them.
/// </summary>
public sealed partial class FieldBodies : Node3D
{
    readonly List<FieldBody> bodies = new();
    readonly HashSet<Shape3D> shapes = new();

    /// <summary>The bodies made and not freed yet, over every field (0 after the last field is freed).</summary>
    public static int Live { get; internal set; }

    public int Count => bodies.Count;

    /// <summary>A new body on <paramref name="layer"/> and <paramref name="mask"/> with the group <paramref name="group"/>.</summary>
    public FieldBody Create(uint layer, uint mask, int group)
    {
        var b = new FieldBody(layer, mask, group);
        Live++;
        b.Slot = bodies.Count;
        bodies.Add(b);
        if (IsInsideTree() && Enabled()) Place(b);
        return b;
    }

    /// <summary>Adds <paramref name="shape"/> at <paramref name="xform"/> (relative to this node) to <paramref name="body"/>.</summary>
    public void Add(FieldBody body, Shape3D shape, Transform3D xform, in ShapeTag tag)
    {
        shapes.Add(shape);
        body.Add(shape, xform, tag);
    }

    /// <summary>
    /// Frees <paramref name="body"/> (one this node made) and its object in O(1): the last body takes its slot, so the other
    /// bodies and their shape indices stay as they were. For the bodies made at run time (world/FieldCubes: a placed cube);
    /// the build's own chunks are never removed. Its shapes stay held here (shared, read only).
    /// </summary>
    public void Remove(FieldBody body)
    {
        int at = body?.Slot ?? -1;
        if (at < 0 || at >= bodies.Count || bodies[at] != body) return;
        int last = bodies.Count - 1;
        if (at != last) { bodies[at] = bodies[last]; bodies[at].Slot = at; }
        bodies.RemoveAt(last);
        body.Slot = -1;
        body.Release();
        body.Free();
    }

    void Place(FieldBody b)
    {
        PhysicsServer3D.BodySetState(b.Rid, PhysicsServer3D.BodyState.Transform, GlobalTransform);
        PhysicsServer3D.BodySetSpace(b.Rid, GetWorld3D().Space);
    }

    void Unplace()
    {
        foreach (var b in bodies) PhysicsServer3D.BodySetSpace(b.Rid, default);
    }

    /// <summary>Node::_is_enabled: the process owner (this node or the nearest ancestor not on Inherit) is not Disabled.</summary>
    bool Enabled()
    {
        for (Node n = this; n != null; n = n.GetParent())
        {
            var mode = n.ProcessMode;
            if (mode == ProcessModeEnum.Disabled) return false;
            if (mode != ProcessModeEnum.Inherit) return true;
        }
        return true;
    }

    public override void _EnterTree()
    {
        if (!Enabled()) return;
        foreach (var b in bodies) Place(b);
    }

    public override void _ExitTree() => Unplace();

    public override void _Notification(int what)
    {
        if (what == NotificationDisabled) { Unplace(); return; }
        if (what == NotificationEnabled) { if (IsInsideTree()) foreach (var b in bodies) Place(b); return; }
        if (what != NotificationPredelete) return;
        foreach (var b in bodies) { b.Release(); b.Free(); }
        bodies.Clear();
        shapes.Clear();
    }
}

/// <summary>
/// The tags of a hit's shape, for a field body (<see cref="FieldBody"/>) and for a collider node (a StaticBody3D whose
/// CollisionShape3D carries the metas: the breakables', the interact boxes', the tests' own bodies) alike.
/// </summary>
public static class ColliderTags
{
    /// <summary>The shape's owner: a field body's shape is its body's object id with the shape index, a node's shape its
    /// CollisionShape3D's instance id with -1; false when the hit has no shape owner (no collider, no shape index).</summary>
    public static bool Owner(GodotObject collider, int shape, out ulong id, out int sub)
    {
        id = 0; sub = -1;
        if (shape < 0) return false;
        if (collider is FieldBody fb)
        {
            if (shape >= fb.ShapeCount) return false;
            id = fb.GetInstanceId(); sub = shape;
            return true;
        }
        if (collider is CollisionObject3D co && co.ShapeOwnerGetOwner(co.ShapeFindOwner(shape)) is Node owner)
        {
            id = owner.GetInstanceId();
            return true;
        }
        return false;
    }

    /// <summary>The shape's tag; a shape with no owner has none (null ground).</summary>
    public static ShapeTag Of(GodotObject collider, int shape)
    {
        if (collider is FieldBody fb) return fb.Tag(shape);
        if (shape < 0 || collider is not CollisionObject3D co || co.ShapeOwnerGetOwner(co.ShapeFindOwner(shape)) is not Node owner)
            return new ShapeTag(null);
        return new ShapeTag(
            owner.HasMeta(FieldBuilder.GroundMeta) ? (string)owner.GetMeta(FieldBuilder.GroundMeta) : null,
            owner.HasMeta(FieldBuilder.KindMeta) ? (int)owner.GetMeta(FieldBuilder.KindMeta) : ShapeTag.NoKind,
            owner.HasMeta(FieldBuilder.FallReturnMeta) ? (int)owner.GetMeta(FieldBuilder.FallReturnMeta) : -1,
            owner.HasMeta(FieldBuilder.BreakableMeta) ? (string)owner.GetMeta(FieldBuilder.BreakableMeta) : null,
            CoupleBlocked: owner.HasMeta(FieldBuilder.CoupleBlockedMeta) && (bool)owner.GetMeta(FieldBuilder.CoupleBlockedMeta));
    }

    /// <summary>Whether a hit's shape is <see cref="ShapeTag.Unseen"/>: only a field body's shapes can be. The body comes
    /// from <see cref="bodies"/>, so a ray does not look the instance up again.</summary>
    public static bool Unseen(ulong colliderId, int shape) =>
        shape >= 0 && Body(colliderId) is { } fb && shape < fb.ShapeCount && fb.Tag(shape).Unseen;

    /// <summary>The field body of a hit's collider id (null for any other collider), by id the way
    /// <see cref="ColliderGroups.Of"/> keeps the groups; <see cref="ColliderGroups.Clear"/> empties both. A collider that is
    /// no field body is kept too, as null, so it is not looked up again on the next ray.</summary>
    static readonly System.Collections.Generic.Dictionary<ulong, FieldBody> bodies = new();

    static FieldBody Body(ulong colliderId)
    {
        if (bodies.TryGetValue(colliderId, out var fb)) return fb;
        fb = GodotObject.InstanceFromId(colliderId) as FieldBody;
        bodies[colliderId] = fb;
        return fb;
    }

    /// <summary>Drops the field bodies <see cref="Unseen"/> keeps (<see cref="ColliderGroups.Clear"/>).</summary>
    internal static void ClearBodies() => bodies.Clear();

    /// <summary>The collider's PropCollisionGroup: a field body's <see cref="FieldBody.Group"/>, a node's GroupMeta, else 0.</summary>
    public static int Group(GodotObject collider) =>
        collider is FieldBody fb ? fb.Group
        : collider is Node n && n.HasMeta(FieldBuilder.GroupMeta) ? (int)n.GetMeta(FieldBuilder.GroupMeta) : 0;

    /// <summary>The entity's PropCollisionGroup as the hit report reads it: the shape's own when it has one (a GeneratePhysX
    /// box), else its body's.</summary>
    public static int EntityGroup(GodotObject collider, in ShapeTag tag) => tag.Kind != ShapeTag.NoKind ? tag.Kind : Group(collider);
}
