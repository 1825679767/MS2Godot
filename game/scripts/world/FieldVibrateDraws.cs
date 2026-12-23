using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The drawn side of the field's vibrate objects (CEntityVibrator, entityvibrator.cpp): what the session's
/// <see cref="FieldVibrates"/> does to an entity, done to its instances and its own collider body (FieldBuilder.VibrateMeshDraws,
/// VibrateFadeDraws and VibrateColliders).
/// <list type="bullet">
/// <item>CollisionSet: CPhysXHelper::SetEntityCollisionGroup(entity, 5) on a break and a drop (:345, :581), (entity, 0) on the
/// return (:287, :485); the player's moves meet group 0 and not group 5 (MoveConfig.PcGroups).</item>
/// <item>Faded: WorldService::FadeEntity, a fade of the entity's drawn instances (<see cref="TriggerFade"/>).</item>
/// <item>VisibleSet: IsVisible (0xa0b6b179), the instances shown or hidden at once.</item>
/// <item>Moved: the entity's Position set to the rest position plus the vibrator's offset: each shown instance moved by it, and
/// a running fade's copy of it (<see cref="TriggerFade.Place"/>) while the instance stays hidden under the copy.</item>
/// <item>EffectPlayed: CEffectService::InsertEffect of the entity's XmlFilePath at the entity, object kind 7 (background,
/// entityvibrator.cpp:190), and of the cast motion's effect for the entity's materialTag (m_mapTagEffects, :192-215); an empty
/// name plays nothing.</item>
/// Nothing runs per frame: the session's vibrators call in from the world tick, and the fader runs only while a fade does.
/// The collider body stays at the rest position, as the client's does: the vibrator sets only the entity's Position while it
/// shakes or drops, and MS2PropService::OnPropertyUpdate (ms2propservice.cpp:163-245) moves a prop's static actors only for
/// a Rotation change, never one in group 5 (a broken or dropping object's); a Position change only keeps the new place for
/// the next time the prop is added (PropService::PropData::UpdateProp, NiPhysXProp::SetXform).
/// A fade draws the entity where it stands: the fade-out after a break's brokenTick (Update, entityvibrator.cpp:247-252)
/// starts where the flight left the entity (ReleaseActor, :430-440, only frees the body: the entity keeps the last Position and
/// Rotation FUN_1411cd0c0 set) and SetNodeAlpha fades that
/// scene node in place, so the fade's copies take the entity's pose at the fade's start and any pose it gets
/// during the fade; a switch at once (Stop) puts the instances at their rest transforms, and a posed entity's are put back
/// at its pose. A HideVibrate puts the running vibrator back at rest before StartFall (FUN_141bc92e0,
/// worldservice_1.cpp:5067), and the return's fade-in is at once, before its drop.
/// <item>DebrisMade, DebrisRead, DebrisReleased: a break's flying box (MakePhysxActor, entityvibrator.cpp:332-425), a rigid
/// body in the field's physics space, and its pose read back; the entity's turn is applied to its instances about its rest
/// position. The body's material is the scene default (PhysX material 0: no friction, no restitution) against the map shapes'
/// material 1 (friction 0.3, restitution 0.5; every map nif's NiPhysXShapeDesc uses it), which PhysX averages to friction 0.15
/// and restitution 0.25; Godot takes the lower friction and the sum of the bounces, and the field's bodies have friction 1 and
/// bounce 0, so the body carries 0.15 and 0.25; the 0.25 is set only while a point of the body may close on a contact at the
/// client's bounce threshold (PhysXScene.MayBounce, NX_BOUNCE_THRESHOLD -10 m/s, ms2.cpp:1077), and 0 below it, where PhysX
/// does not bounce (GodotPhysics3D bounces every contact, so a resting box would hop on the floor and never sleep). The scene's
/// solver and sleep values are the client's PhysX ones in cm (game/project.godot, PhysXScene). It meets every group (FieldVibrates.DebrisMask, the scene's default filter):
/// the other debris, the npc push boxes, the field and group 5 bodies (a NIF prop's own actors, which the box starts in) and
/// the pc and npc capsules, which push it and are not pushed (a CharacterBody3D and an npc's StaticBody3D are not moved by
/// a rigid body); the player's moves do not meet it (group 10, MoveConfig.PcGroups). Its gravity is the scene's.</item>
/// <item>ActorRemoved, ActorMade: RemovePhysXActor and FUN_1410c5570 for a GeneratePhysX entity, whose own body holds only its
/// generated box (FieldBuilder): the body leaves the world on a break and comes back in group 9 (GeneratedBoxGroup) before
/// the return's group 0. An entity without GeneratePhysX has no CMIS actor: nothing happens.</item>
/// </list>
/// No collider moves with a flight, the client's included: MS2PropService::OnPropertyUpdate (ms2propservice.cpp:163-245)
/// moves actors only on a Rotation (0x68c7c29d) change and skips a static actor with a shape in group 5 or a zero groups
/// mask. A broken object without DisableCollision (m_a8 clear) is in group 5 from the break (:345) to the return; one with
/// it keeps its group, but its NIF actors were made with a zero mask (FUN_141bbd640, worldservice_1.cpp:10478-10488; ours
/// has no body for it, FieldBuilder) and its GeneratePhysX actor was removed at the break (cubemapinformationservice_3.cpp:1354)
/// and is made again only after the return's last SetRotation. A Position change goes to the pending props
/// (PropService.cpp:1121), taken only while the simulation is off.
/// STILL-OPEN: a vibrate packet's model name (modes 0 and 1 its bone field, mode 2 its model) sets the entity's NifAsset
/// (FUN_1411cddc0, entityvibrator.cpp:605-630; FUN_141bc9560, worldservice_1.cpp:5100-5130); the session keeps it
/// (FieldVibrates.Entry.Asset, ModelSet) and the instances here keep drawing the field's model. No sniffed vibrate packet
/// (320,391, KMS and GMS2) and neither server sends a model name.
/// </summary>
public sealed class FieldVibrateDraws
{
    // with each entity's rest turn inverted (its Rotation never changes while the field stands), so a turned pose costs no
    // matrix per move
    readonly Dictionary<FieldEntity, (int Id, TriggerFade.Target Target, Basis RestInverse)> targets = new();
    readonly Dictionary<FieldEntity, FieldBuilder.TriggerCollider> colliders;
    readonly FieldVibrates model;
    IRegionSkillEffects effects;
    readonly Dictionary<FieldVibrates.Entry, DebrisBody> debris = new();
    readonly Dictionary<Vector3, Rid> debrisShapes = new();   // one box shape per half-extents, shared by the bodies and kept to Detach

    /// <summary>A flying debris body: its direct state (taken at the make), the reach from its centre to a corner (units), what
    /// its gravity adds before the next read (units/s, <see cref="PhysXScene.GravityGain"/>) and whether its bounce is on now.</summary>
    struct DebrisBody
    {
        public Rid Body;
        public PhysicsDirectBodyState3D State;
        public float Reach, Gain;
        public bool Bouncy;
    }
    readonly HashSet<FieldEntity> removed = new();   // the CMIS actor map (f48) without the entity: its box was taken out

    /// <summary>The field's scene gravity (units/s^2, Field's SetGravity), which the debris bodies fall by; null: the field has
    /// no PhysX scene (no MS2PhysXScene entity).</summary>
    public float? Gravity = FieldVibrates.DefaultSceneGravity;

    /// <summary>The collision layer of a debris body: shape group 10 (entityvibrator.cpp:418).</summary>
    public const uint DebrisLayer = 1u << 10;

    /// <summary>The node that runs the fades, in the tree with the field.</summary>
    public readonly TriggerFade Fader = new() { Name = "VibrateFade" };

    public int Count => targets.Count;

    public FieldVibrateDraws(FieldVibrates model, IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> meshDraws,
                             IReadOnlyDictionary<FieldEntity, List<FieldBuilder.FadeDraw>> fadeDraws,
                             Dictionary<FieldEntity, FieldBuilder.TriggerCollider> colliders)
    {
        this.model = model;
        this.colliders = colliders;
        int id = 0;
        foreach (var (e, draws) in meshDraws)
        {
            if (draws.Count == 0) continue;
            var t = new TriggerFade.Target();
            foreach (var (mm, i) in draws) t.All.Add((mm, i, InstanceRows.Transform(mm, i)));
            if (fadeDraws.TryGetValue(e, out var drawn)) t.Draws.AddRange(drawn);
            targets[e] = (id++, t, RestInverse(e));
        }
        if (model == null) return;
        model.CollisionSet = OnCollision;
        model.Faded = OnFaded;
        model.VisibleSet = OnVisible;
        model.Moved = OnMoved;
        model.EffectPlayed = OnEffect;
        model.DebrisMade = OnDebrisMade;
        model.DebrisRead = OnDebrisRead;
        model.DebrisReleased = OnDebrisReleased;
        model.ActorRemoved = OnActorRemoved;
        model.ActorMade = OnActorMade;
        model.SceneGravity = () => Gravity;
    }

    /// <summary>The debris bodies flying now.</summary>
    public int Flying => debris.Count;

    /// <summary>The effects go through the field's effect service (as the trigger objects' do).</summary>
    public void Bind(IRegionSkillEffects service) => effects = service;

    /// <summary>The field leaves: the session's vibrators stop calling in.</summary>
    public void Detach()
    {
        foreach (var b in debris.Values) PhysicsServer3D.FreeRid(b.Body);
        debris.Clear();
        foreach (var shape in debrisShapes.Values) PhysicsServer3D.FreeRid(shape);
        debrisShapes.Clear();
        if (model == null || model.Moved != OnMoved) return;
        model.CollisionSet = null; model.Faded = null; model.VisibleSet = null; model.Moved = null; model.EffectPlayed = null;
        model.DebrisMade = null; model.DebrisRead = null; model.DebrisReleased = null; model.SceneGravity = null;
        model.ActorRemoved = null; model.ActorMade = null;
        removed.Clear();
    }

    /// <summary>The vibrate objects as the field's load left them, before the same entities are attached again (a channel
    /// change that keeps the map, <see cref="Field.ResetForChannel"/>): at rest, shown, in their load collision group. The
    /// model's own clear lets go of the flying debris.</summary>
    public void ResetToLoad()
    {
        foreach (var (id, t, _) in targets.Values) Fader.Stop(id, t, true);
        if (colliders != null)
            foreach (var (e, c) in colliders)
                if (c.Body != null && (removed.Contains(e) || c.Body.Group != c.Group)) c.SetGroup(c.Group);
        removed.Clear();
    }

    /// <summary>Whether the entity is drawn (null: no drawn instances).</summary>
    public bool? Shown(FieldEntity e) => e != null && targets.TryGetValue(e, out var t) ? t.Target.Shown : null;

    /// <summary>The collision group the entity's own body is in (null: it has none).</summary>
    public int? Group(FieldEntity e) =>
        e != null && colliders != null && colliders.TryGetValue(e, out var c) && c.Body != null ? c.Body.Group : null;

    void OnCollision(FieldVibrates.Entry entry, bool on)
    {
        if (colliders != null && colliders.TryGetValue(entry.Entity, out var c)) c.SetGroup(on ? 0 : 5);
    }

    /// <summary>RemovePhysXActor (cubemapinformationservice_3.cpp:1354): only a GeneratePhysX entity has a CMIS actor.</summary>
    void OnActorRemoved(FieldVibrates.Entry entry)
    {
        if (colliders == null || !entry.Entity.Bool("GeneratePhysX") || !colliders.TryGetValue(entry.Entity, out var c)) return;
        if (!removed.Add(entry.Entity)) return;
        c.SetOn(false);
    }

    /// <summary>FUN_1410c5570 (cubemapinformationservice_3.cpp:1702): GeneratePhysX makes the box again in group 9, nothing
    /// when the entity's actor is still there (:4308).</summary>
    void OnActorMade(FieldVibrates.Entry entry)
    {
        if (!removed.Remove(entry.Entity) || !colliders.TryGetValue(entry.Entity, out var c)) return;
        c.SetGroup(FieldBuilder.GeneratedBoxGroup);
    }

    void OnFaded(FieldVibrates.Entry entry, bool show, float seconds)
    {
        if (!targets.TryGetValue(entry.Entity, out var t)) return;
        if (seconds <= 0) Fader.Stop(t.Id, t.Target, show);
        else Fader.FadeEntity(t.Id, t.Target, show, seconds);
        if (Posed(entry)) OnMoved(entry);   // the copies and instances start at the rest transforms: the entity's pose again
    }

    void OnVisible(FieldVibrates.Entry entry, bool visible)
    {
        if (!targets.TryGetValue(entry.Entity, out var t)) return;
        Fader.Stop(t.Id, t.Target, visible);
        if (Posed(entry)) OnMoved(entry);
    }

    static bool Posed(FieldVibrates.Entry entry) => entry.Turn != null || entry.Offset != System.Numerics.Vector3.Zero;

    void OnMoved(FieldVibrates.Entry entry)
    {
        // every fade the vibrator starts keeps Shown (fade-outs, and the return's untimed fade-in); a timed fade-in would leave
        // Shown false while it runs and would need the Fader.Fading check here to re-pose its copy
        if (!targets.TryGetValue(entry.Entity, out var t) || !t.Target.Shown) return;
        var m = Motion(entry, t.RestInverse);
        foreach (var (mm, i, xf) in t.Target.All) Fader.Place(t.Id, t.Target, mm, i, m * xf);
    }

    /// <summary>
    /// What the entity's pose puts on each of its drawn instances' rest transforms: the offset, and the turn about the entity's
    /// rest position. The drawn instances sit under the field's World node (FieldBuilder's ZupToYup), so their transforms are
    /// in the field frame (x, y, z up): the offset, the turn and its pivot are put on them as the field gives them, unconverted.
    /// </summary>
    public static Transform3D Motion(FieldVibrates.Entry entry) => Motion(entry, RestInverse(entry.Entity));

    static Transform3D Motion(FieldVibrates.Entry entry, Basis restInverse)
    {
        var o = entry.Offset;
        var off = new Vector3(o.X, o.Y, o.Z);
        if (entry.Turn is not System.Numerics.Quaternion q) return new Transform3D(Basis.Identity, off);
        var turn = Turn(q, restInverse);
        var at = entry.Position;   // the rest position, read at the attach
        var pivot = new Vector3((float)at.X, (float)at.Y, (float)at.Z);
        return new Transform3D(turn, pivot + off - turn * pivot);
    }

    /// <summary>Where a running fade draws its copy of one of the entity's instances (null: no fade copies it).</summary>
    public Transform3D? FadeCopyAt(FieldEntity e, MultiMesh mm, int index) =>
        e != null && targets.TryGetValue(e, out var t) ? Fader.CopyAt(t.Id, mm, index) : null;

    /// <summary>The rotation, in the field frame, that takes the entity from its rest Rotation (R = Rx * Ry * Rz) to the turn
    /// <paramref name="q"/> (field frame).</summary>
    public static Basis Turn(FieldEntity e, System.Numerics.Quaternion q) => Turn(q, RestInverse(e));

    static Basis Turn(System.Numerics.Quaternion q, Basis restInverse) =>
        new Basis(new Quaternion(q.X, q.Y, q.Z, q.W).Normalized()) * restInverse;

    /// <summary>The inverse of the entity's rest Rotation (R = Rx * Ry * Rz) in the field frame (the Transform read builds
    /// its matrix: once per entity at the attach).</summary>
    static Basis RestInverse(FieldEntity e)
    {
        var r = e.Transform.R;
        var rest = new Basis(new Vector3((float)r[0], (float)r[3], (float)r[6]), new Vector3((float)r[1], (float)r[4], (float)r[7]),
                             new Vector3((float)r[2], (float)r[5], (float)r[8]));
        return rest.Inverse();
    }

    bool OnDebrisMade(FieldVibrates.Entry entry, FieldVibrates.Debris d)
    {
        if (!Fader.IsInsideTree()) return false;
        var space = Fader.GetViewport().FindWorld3D().Space;
        if (debris.Remove(entry, out var old)) PhysicsServer3D.FreeRid(old.Body);
        var half = new Vector3(d.HalfExtents.X, d.HalfExtents.Z, d.HalfExtents.Y);
        if (!debrisShapes.TryGetValue(half, out var shape))
        {
            shape = PhysicsServer3D.BoxShapeCreate();
            PhysicsServer3D.ShapeSetData(shape, half);
            debrisShapes[half] = shape;
        }
        var body = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Rigid);
        PhysicsServer3D.BodyAddShape(body, shape);
        PhysicsServer3D.BodySetCollisionLayer(body, DebrisLayer);
        PhysicsServer3D.BodySetCollisionMask(body, Ms2.Ui.FieldVibrates.DebrisMask);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Friction, 0.15f);
        float reach = d.HalfExtents.Length();
        float gain = PhysXScene.GravityGain(Mathf.Abs(d.Gravity), Engine.MaxPhysicsStepsPerFrame, Engine.PhysicsTicksPerSecond);
        bool bouncy = PhysXScene.MayBounce(d.Velocity.Length(), 0f, reach, gain);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.Bounce, bouncy ? Bounce : 0f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.LinearDampMode, (int)PhysicsServer3D.BodyDampMode.Replace);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.AngularDampMode, (int)PhysicsServer3D.BodyDampMode.Replace);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.LinearDamp, 0f);
        PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.AngularDamp, 0f);
        float spaceGravity = (float)PhysicsServer3D.AreaGetParam(space, PhysicsServer3D.AreaParameter.Gravity);
        if (spaceGravity > 0) PhysicsServer3D.BodySetParam(body, PhysicsServer3D.BodyParameter.GravityScale, -d.Gravity / spaceGravity);
        var c = d.Centre;
        using (var start = Variant.From(new Transform3D(new Basis(Vector3.Up, d.TurnZ), new Vector3(c.X, c.Z, -c.Y))))     // a Transform3D Variant holds native memory
            PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.Transform, start);
        PhysicsServer3D.BodySetState(body, PhysicsServer3D.BodyState.LinearVelocity, new Vector3(d.Velocity.X, d.Velocity.Z, -d.Velocity.Y));
        PhysicsServer3D.BodySetSpace(body, space);
        debris[entry] = new DebrisBody { Body = body, State = PhysicsServer3D.BodyGetDirectState(body), Reach = reach, Gain = gain,
                                         Bouncy = bouncy };
        return true;
    }

    /// <summary>The body's restitution against the map's shapes while it may bounce (PhysX's average of 0 and 0.5).</summary>
    const float Bounce = 0.25f;

    FieldVibrates.DebrisPose? OnDebrisRead(FieldVibrates.Entry entry)
    {
        if (!debris.TryGetValue(entry, out var b)) return null;
        // read every tick while it flies, through the body's direct state taken once at the make: BodyGetState's Transform3D
        // Variant is a managed disposer per call (112 B per body per frame)
        if (b.State == null || !GodotObject.IsInstanceValid(b.State)) b.State = PhysicsServer3D.BodyGetDirectState(b.Body);
        if (b.State == null) return null;
        var xf = b.State.Transform;
        var v = b.State.LinearVelocity;
        var w = b.State.AngularVelocity;
        // the bounce for the steps to the next read: on while a point may close at the threshold, gravity's gain included
        bool bouncy = PhysXScene.MayBounce(v.Length(), w.Length(), b.Reach, b.Gain);
        if (bouncy != b.Bouncy) PhysicsServer3D.BodySetParam(b.Body, PhysicsServer3D.BodyParameter.Bounce, bouncy ? Bounce : 0f);
        b.Bouncy = bouncy;
        debris[entry] = b;
        var q = xf.Basis.GetRotationQuaternion();
        return new FieldVibrates.DebrisPose(Field(xf.Origin), new System.Numerics.Quaternion(q.X, -q.Z, q.Y, q.W), Field(v), Field(w));
    }

    /// <summary>A Godot vector in the field's frame: (x, -z, y).</summary>
    static System.Numerics.Vector3 Field(Vector3 g) => new(g.X, -g.Z, g.Y);

    void OnDebrisReleased(FieldVibrates.Entry entry)
    {
        if (debris.Remove(entry, out var b)) PhysicsServer3D.FreeRid(b.Body);
    }

    void OnEffect(FieldVibrates.Entry entry, string path)
    {
        if (effects == null || string.IsNullOrEmpty(path)) return;
        effects.Insert(path, entry.Entity.Transform, false, 0, Ms2.Audio.SoundMusicEffectState.CasterBackground);
    }
}
