using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2Godot.Movement;

namespace Ms2Godot.World;

/// <summary>The field's sound, which the sound trigger objects play their music and ambient sounds through (CSoundEventMgr).</summary>
public interface ITriggerSounds
{
    /// <summary>CSoundEventMgr::PlayMusic(cue, 0, 0x80, 0); cue 0 goes back to the previous cue.</summary>
    bool PlayTriggerMusic(int cue);
    /// <summary>CSoundEventMgr::FUN_14177ce30(entity, on): the entity's ambient sound on or off.</summary>
    void SetTriggerAmbient(FieldEntity e, bool on);
}

/// <summary>
/// The field's trigger objects as CTriggerService holds them: every entity with the MS2TriggerObject mixin, keyed by its
/// TriggerObjectID (property 0x6c37a861; CTriggerService::FUN_141861620, triggerservice.cpp:324), with the kind
/// TriggerObject::Create gives it. The Trigger packet's object events (<see cref="TriggerObjects"/>) are applied here;
/// the server sends the field entry's states with type 2 (the map's trigger scripts' first states, e.g. a SetMesh that
/// hides a field's lava blocks) and later changes with type 3.
/// A mesh event (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:643) shows or hides the entity
/// (WorldService::FadeEntity); hidden, its drawn and shadow instances get a zero basis, as FieldFade hides a faded copy.
/// The same event moves the entity's colliders (FUN_140b60e40, unit_140b602f0_gamerankingitemtail.cpp:109-121, called
/// at triggeractioncli.cpp:679 whatever the fade gave): an entity with PhysX props (CPhysXHelper::HasPhysicsProps,
/// physxhelper.cpp:281: a GeneratePhysX box or NIF PhysX meshes) goes to its PropCollisionGroup (0xada5c5d2) when shown and
/// to group 5 when hidden (CPhysXHelper::SetEntityCollisionGroup @0x141689ec0, physxhelper.cpp:368: the cube actor, else
/// every actor of its props). A PC moves with groups 0x399 (pc.cpp:804-805) and its ground rays use 0x389, neither with
/// bit 5, so a hidden mesh no longer stops the player. An entity without PhysX props keeps its floor (FUN_140b60e40 returns
/// first). FieldBuilder gives a trigger mesh with colliders a body of its own (<see cref="FieldBuilder.TriggerCollider"/>);
/// the switch sets that body's layer, on the packet only.
/// A rope / ladder event (TriggerObjectRope::vfunc_2 @0x140de7670, triggeractioncli.cpp:738-763) fades the entity in the
/// same way (FadeEntity, :744), sets its Climbable flag (0x4df0c0de, :745) to the event's second bool, and switches its
/// colliders by the show bool (FUN_140b60e40, :746). The flag is what PC::FUN_141659b80 (pc.cpp:3209), StateLadder::UpdateClimb
/// (stateladder.cpp:374) and StateRope::FUN_1417e1e60 (statemanager.cpp:1440) read: the field's <see cref="Climbables"/>
/// entry of the entity, bound with <see cref="Bind(Climbables)"/>. A hidden rope with the flag set stays climbable, as in the client.
/// SetEntityCollisionGroup then runs WorldService::FUN_141bc8e00 (worldservice_1.cpp:4995-5009): each PC's
/// controller gets ReportSceneChanged; NxController keeps no touched-shape state across moves for it to drop.
/// An actor event (TriggerObjectActor::vfunc_2 @0x140de74b0, triggeractioncli.cpp:716-727) sets the entity's IsVisible
/// flag (0xa0b6b179, FUN_140b60e10 at :720) to the event's bool and plays the named sequence on it (Unk_AnimSvc::PlayAnimation,
/// :723), which an unknown name leaves as it was; bound with <see cref="Bind(IEnumerable{IActor})"/>.
/// A cube event (TriggerObjectCube::vfunc_2 @0x140de7cd0, triggeractioncli.cpp:818-822) sets the entity's IsVisible flag
/// (FUN_140b60e10, :821) to the event's bool and nothing else: the cube's draws show or hide at once (the engine's scene graph
/// culls a Renderable entity whose IsVisible is cleared) and its colliders stay where they are.
/// A sound event plays the BGM object's music or turns the AMB object's ambient sound on or off (<see cref="ApplySound"/>),
/// through the field's sound, bound with <see cref="Bind(ITriggerSounds)"/>.
/// A camera event queues the object's camera step (<see cref="QueueCameraStep"/>), and a type 5 packet a list of them
/// (<see cref="QueueCameraSteps"/>); the steps drive the field's camera manager, bound with <see cref="Bind(TriggerCamera)"/>.
/// An effect event starts or removes the entity's effect through the field's effect service (<see cref="ApplyEffect"/>),
/// bound with <see cref="Bind(IRegionSkillEffects)"/>; the effects go with the field, as the object's dtor removes its handle.
/// A mesh event whose fade started (:702-704) and each actor event (:724-726) call UIMinimapDialog::SetTriggerVisible:
/// <see cref="MinimapVisible"/>, answered by the minimap's trigger marks (AddTrigger @0x141a3e4e0, uiminimapentity.cpp:2818-2843:
/// <see cref="Ms2.Formats.World.MinimapIcons.TriggerMarks"/>).
/// The fade (FadeEntity, Fade tenths of a second) runs in <see cref="TriggerFade"/>; a mesh without drawn instances to
/// fade switches at once. The collision switch does not wait for it. A mesh or rope / ladder event whose fade starts plays
/// the entity's show or hide effect (<see cref="InsertShowHideEffect"/>).
/// STILL-OPEN: the model swap a shown mesh with a model
/// name gets (triggeractioncli.cpp:643-705: the urn "urn:gamebryo-scenegraph:" + the name, property 0x770e5fc6 and skin
/// scale 0x2d7cad2d); both servers send an empty name, so no live packet reaches it; whether the server's npc ground drops a hidden mesh
/// (NpcGroundSpace keeps it; the client casts no npc ground: OnFieldAddNpc @0x141718cf0, scenestategame.cpp:3533-3584,
/// and CNpc::ApplySyncBlock, npcactorandvibrate.cpp:913,965, place an npc at the packet's position + 4 z, so the
/// server decides); the actor sequence's blend (PlayAnimation's 1.0f and false go to the client's own
/// NiActorManager::SetTargetAnimation, whose body is not in the recomp); the sound Effect kind (<see cref="ApplySound"/>); the camera parts listed at <see cref="TriggerCamera"/>; a hidden
/// mesh that BGTransparencyMgr fades back in (FieldFade restores its transform).
/// </summary>
public sealed class FieldTriggers
{
    readonly Dictionary<int, TriggerObjectKind> kinds = new();
    readonly Dictionary<int, TriggerFade.Target> meshes = new();
    readonly Dictionary<int, FieldBuilder.TriggerCollider> colliders = new();
    readonly Dictionary<int, FieldEntity> entities = new();
    readonly Dictionary<int, Climbables.Climb> climbs = new();
    readonly Dictionary<int, int> effectHandles = new();
    readonly Dictionary<int, IActor> actors = new();
    IRegionSkillEffects effects;
    readonly Dictionary<int, int> soundHandles = new();
    ITriggerSounds sounds;
    TriggerCamera camera;
    PackSet cameraPacks;        // the data the camera objects' action camera files are read from
    Ms2.Formats.Nif.NifSpec cameraSpec;
    readonly LinkedList<(int Id, bool Start)> cameraSteps = new();   // m_listCamera

    /// <summary>UITalkManager::SendNpcTalkMode0 (triggeractioncli.cpp:946-947): ends an open NPC talk when mode 4 starts.</summary>
    public Action EndNpcTalk;

    /// <summary>A drawn trigger actor: its entity, whether it is drawn (IsVisible) and the sequence it plays.</summary>
    public interface IActor
    {
        FieldEntity Entity { get; }
        bool Visible { get; set; }
        /// <summary>Plays the sequence of that name; false (nothing changes) when the actor has none. With
        /// <paramref name="snap"/> the sequence starts at once from its first frame, with no transition or chain.</summary>
        bool PlayAnimation(string sequence, bool snap);
    }

    /// <summary>
    /// Set while the field applies the trigger states that came before it was built (the field entry load). The client's
    /// load and its events both go through PlayAnimation (triggeractioncli.cpp:716-723), which only sets the target
    /// (NiActorManager::SetTargetAnimation); an actor that has not updated yet has no current sequence (m_eCurID invalid),
    /// and NiActorManager::Update then activates the target directly, with no transition and no chain. So a restored
    /// actor lands on its state's sequence; a state that changes while the field is live plays the chain.
    /// </summary>
    public bool Restoring;

    /// <summary>
    /// UIMinimapDialog::SetTriggerVisible's call (triggeractioncli.cpp:702-704 for a mesh, :724-726 for an actor): the object's id,
    /// the event's show bool and whether the event also set the entity's IsVisible (an actor's). The minimap mark answers it.
    /// </summary>
    public event Action<int, bool, bool> MinimapVisible;

    readonly HashSet<int> touched = new();   // the meshes, ropes and sounds an event reached since the load (ResetToLoad)
    readonly Dictionary<int, bool> actorShown = new();
    readonly Dictionary<int, bool> cubeShown = new();

    /// <summary>A trigger cube event: the cube's entity and its new IsVisible (FUN_140b60e10, triggeractioncli.cpp:820-821),
    /// which the field passes to the cube map's pick (CubeCellMap.SetVisible).</summary>
    public event Action<FieldEntity, bool> CubeVisible;

    /// <summary>Each trigger cube's last IsVisible from a packet with its entity, for a cube map built after the packet.</summary>
    public IEnumerable<(FieldEntity Entity, bool Shown)> CubesShown()
    {
        foreach (var (id, shown) in cubeShown)
            if (entities.TryGetValue(id, out var e)) yield return (e, shown);
    }

    /// <summary>The last actor event's show bool for the object (FUN_140b60e10 sets the entity's IsVisible, triggeractioncli.cpp:720);
    /// null when no actor event came. The minimap's AddTrigger reads IsVisible when it builds the mark (uiminimapentity.cpp:2818-2843),
    /// so an actor event that came before the minimap was made still shows in its mark.</summary>
    public bool? ActorShown(int id) => actorShown.TryGetValue(id, out bool v) ? v : null;

    /// <summary>The node that runs the fades, in the tree with the field (null when built without fade draws).</summary>
    public readonly TriggerFade Fader;

    /// <summary>The group FUN_140b60e40 puts a hidden trigger mesh's colliders in.</summary>
    public const int HiddenGroup = 5;

    public FieldTriggers(IEnumerable<FieldEntity> entities, IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> meshDraws,
                         IReadOnlyDictionary<FieldEntity, FieldBuilder.TriggerCollider> meshColliders = null,
                         IReadOnlyDictionary<FieldEntity, List<FieldBuilder.FadeDraw>> fadeDraws = null)
    {
        if (fadeDraws != null) Fader = new TriggerFade();
        foreach (var e in entities)
        {
            if (e.HasMixin("MS2TriggerBox")) boxes[(int)e.Number("TriggerObjectID")] = e.Position;
            if (TriggerObjects.KindOf(e.HasMixin) is not { } kind) continue;
            int id = (int)e.Number("TriggerObjectID");
            kinds[id] = kind;     // CAtlMap::SetAt: a later entity with the same id replaces the earlier
            this.entities[id] = e;
            bool fades = kind is TriggerObjectKind.Mesh or TriggerObjectKind.Rope;
            if ((fades || kind == TriggerObjectKind.Cube) && meshDraws.TryGetValue(e, out var draws) && draws.Count > 0)
            {
                var t = meshes[id] = new TriggerFade.Target();
                foreach (var (mm, i) in draws) t.All.Add((mm, i, InstanceRows.Transform(mm, i)));
                if (fadeDraws != null && fadeDraws.TryGetValue(e, out var drawn)) t.Draws.AddRange(drawn);
                // FieldBuilder builds the object whatever its load IsVisible (0xa0b6b179); one loaded hidden starts hidden,
                // until an event shows it (the field entry's states or a later change)
                if (!e.Bool("IsVisible", true)) TriggerFade.Switch(t, false);
            }
            else meshes.Remove(id);
            // one loaded hidden keeps its collision as the client's does: the load gives a PhysX prop its CollisionGroup
            // whatever IsVisible (WorldService::OnPhysXProp @0x141bc0530, worldservice_1.cpp:3708-3757), and only a trigger
            // event moves it to group 5 (FUN_140b60e40, from TriggerObjectMesh/Rope::vfunc_2, triggeractioncli.cpp:679,746)
            if (fades && meshColliders != null && meshColliders.TryGetValue(e, out var tc)) colliders[id] = tc;
            else colliders.Remove(id);
        }
    }

    readonly Dictionary<int, Vec3> boxes = new();

    // the attached effects of trigger objects without a fade target (an actor, a mesh without draws), by object id
    readonly Dictionary<int, List<Node3D>> attachedOther = new();

    /// <summary>
    /// The mesh, rope / ladder and cube objects whose model animates itself are drawn by <paramref name="props"/>
    /// (FieldBuilder.DrawnElsewhere), not in a MultiMesh: each becomes a fade target on its prop (TriggerFade.Target.Props),
    /// so a mesh or rope event fades the prop's meshes and shows or hides its node, and a cube event switches it, as
    /// FadeEntity and IsVisible act on the entity's scene graph whatever draws it (TriggerObjectMesh::vfunc_2,
    /// triggeractioncli.cpp:643-651; TriggerObjectCube::vfunc_2, :818-822). FieldBuilder builds them whatever their load
    /// IsVisible; one loaded hidden starts hidden here. The footprint sets an event shows (bg/common/eff_light_footprint.nif,
    /// a kf-animated model; its alpha: ModelData.ReadAlphaHold) were never built nor switched before.
    /// </summary>
    public void UseProps(FieldProps props, IEnumerable<FieldEntity> drawnByProps)
    {
        foreach (var e in drawnByProps)
        {
            if (TriggerObjects.KindOf(e.HasMixin) is not (TriggerObjectKind.Mesh or TriggerObjectKind.Rope or TriggerObjectKind.Cube)) continue;
            int id = (int)e.Number("TriggerObjectID");
            if (!entities.TryGetValue(id, out var owner) || owner != e) continue;
            var t = meshes[id] = new TriggerFade.Target { Props = props, PropEntity = e };
            if (!e.Bool("IsVisible", true)) TriggerFade.Switch(t, false);
        }
    }


    /// <summary>
    /// The trigger objects' attached effects (world/FieldEffects.BuildAttached): children of the entity's scene root, so they
    /// show and hide with it. A mesh, rope or cube with draws takes them into its fade target (TriggerFade.Switch); an actor
    /// or a mesh without draws switches them on its event. Each is set to the object's state now.
    /// </summary>
    public void BindAttached(IReadOnlyDictionary<FieldEntity, List<Node3D>> attached)
    {
        foreach (var (id, e) in entities)
        {
            if (!attached.TryGetValue(e, out var list)) continue;
            if (meshes.TryGetValue(id, out var t))
            {
                t.Attached.AddRange(list);
                foreach (var fx in list) FieldEffects.Show(fx, t.Shown);
            }
            else attachedOther[id] = list;
        }
    }

    /// <summary>
    /// The trigger meshes that are copies of a switched instancing's shared particle systems
    /// (world/FieldEffects.BuildInstancedParticles): each joins its fade target and is set to the object's state now. A
    /// trigger object without draws stays in its instancing (none in the data: the switched copies are trigger meshes).
    /// </summary>
    public void BindInstancedParticles(IReadOnlyDictionary<FieldEntity, (FieldInstancedParticles batch, int copy)> copies)
    {
        foreach (var (id, e) in entities)
        {
            if (!copies.TryGetValue(e, out var c) || !meshes.TryGetValue(id, out var t)) continue;
            t.Batch = c.batch; t.Copy = c.copy;
            c.batch.Set(c.copy, t.Shown);
        }
    }

    /// <summary>
    /// The trigger meshes' own particle systems (world/FieldEffects.BuildParticles): part of the entity's scene graph, so they
    /// show, hide and fade with it and stop with its controllers, as its attached effects. One without a drawn mesh gets a
    /// target of its own.
    /// </summary>
    public void BindParticles(IReadOnlyDictionary<FieldEntity, Node3D> particles)
    {
        foreach (var (id, e) in entities)
        {
            if (kinds[id] != TriggerObjectKind.Mesh || !particles.TryGetValue(e, out var fx)) continue;
            if (!meshes.TryGetValue(id, out var t))
            {
                t = meshes[id] = new TriggerFade.Target { Shown = e.Bool("IsVisible", true) };
                if (attachedOther.Remove(id, out var others)) t.Attached.AddRange(others);
            }
            t.Attached.Add(fx);
            t.ShowEffects(t.Shown);
        }
    }

    /// <summary>What the server's mesh records say with their second byte (the session's, kept over its fields).</summary>
    public TriggerMeshFlags MeshFlags = new();
    /// <summary>The draws of the stopped trigger meshes (null: a field built without them).</summary>
    public TriggerMeshAnimation Still;
    // the last mesh record's flag of each animated mesh, for the record that shows what the byte means
    readonly Dictionary<int, byte> meshFlag = new();

    /// <summary>Whether a record stopped the mesh object's own animations (null: no such drawn mesh).</summary>
    public bool? MeshStopped(int id) => meshes.TryGetValue(id, out var t) ? t.Stopped : null;

    // reads the mesh records' flags before any is applied: one of them may show that this server sends the animation flag, and
    // then the records that came before it count too
    void HearMeshFlags(List<TriggerObjectEvent> events)
    {
        bool shown = false;
        foreach (var ev in events)
        {
            if (ev.Kind != TriggerObjectKind.Mesh || !ev.Known || !entities.TryGetValue(ev.Id, out var e)) continue;
            shown |= MeshFlags.Heard(e.Bool("MinimapInVisible"), ev.Flag);
        }
        if (!shown) return;
        foreach (var (id, flag) in meshFlag) if (flag == 0 && meshes.TryGetValue(id, out var t)) Animate(id, t, false, t.Shown);
    }

    /// <summary>
    /// The end of TriggerObjectMesh::vfunc_2 (triggeractioncli.cpp:643-686), at every mesh record: every controller of the
    /// entity's scene graph goes to time 0 and is updated once, then all start (<paramref name="run"/>) or stop. Only a
    /// dynamic entity shows it (<see cref="FieldBuilder.IsAnimatedTrigger"/>).
    /// </summary>
    /// <param name="show">the record's show bool: a hidden mesh's draws move when it is shown</param>
    void Animate(int id, TriggerFade.Target t, bool run, bool show)
    {
        if (!entities.TryGetValue(id, out var e) || !FieldBuilder.IsAnimatedTrigger(e)) return;
        bool restart = run || !t.Stopped;
        t.Stopped = !run;
        t.Props?.SetStopped(e, !run);
        if (restart)
            foreach (var fx in t.Attached)
                if (fx is Net.EffectInstance ei && GodotObject.IsInstanceValid(ei))
                {
                    float alpha = ei.ExternalAlpha;
                    ei.Restart(0f);
                    ei.ExternalAlpha = alpha;
                }
        bool fading = Fader != null && Fader.Fading(id);
        t.ShowEffects(t.Shown || fading);
        if (show) Still?.Move(t, !run, t.Shown && !fading);
        Fader?.SetStopped(id, t);
    }

    void ShowAttached(int id, bool show)
    {
        if (attachedOther.TryGetValue(id, out var list)) foreach (var fx in list) FieldEffects.Show(fx, show);
    }

    /// <summary>The centre of the field's trigger box of that id (the server's box conditions; scripted runs stand in it).</summary>
    public Vec3? BoxCenter(int id) => boxes.TryGetValue(id, out var c) ? c : null;
    /// <summary>The ids of the field's trigger boxes, lowest first (a scripted run visits them to start a room's waves).</summary>
    public System.Collections.Generic.IReadOnlyList<int> BoxIds => boxes.Keys.OrderBy(k => k).ToArray();

    /// <summary>CTriggerService::ObjectContains (@0x141863100, triggerservice.cpp:784-792): the trigger object of that id
    /// (m_mapObjects) holds the point, which only a trigger box does (TriggerObject::Contains, triggeractioncli.cpp:400-427:
    /// <see cref="Ms2.Ui.LocalCameraSetup.BoxContains"/>). MS2 axes.</summary>
    public bool Contains(int id, System.Numerics.Vector3 p) => Contains(id, p, 0f);

    /// <summary><see cref="Contains(int, System.Numerics.Vector3)"/> with the box's half sides grown by <paramref name="margin"/>
    /// units: the leave test of an auto local camera under the [camera] smooth_camera_switch option (0: the original's box).</summary>
    public bool Contains(int id, System.Numerics.Vector3 p, float margin)
    {
        if (!entities.TryGetValue(id, out var e) || !e.HasMixin("MS2TriggerBox")) return false;
        static System.Numerics.Vector3 V(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
        return Ms2.Ui.LocalCameraSetup.BoxContains(V(e.Position), V(e.Vector("ShapeDimensions")), (float)e.RotationDeg.Z, p, margin);
    }

    /// <summary>Binds the rope / ladder objects to the field's climbables: the entry of each object's entity.</summary>
    public void Bind(Climbables field)
    {
        climbs.Clear();
        foreach (var c in field.All)
            if (c.Entity != null && TriggerObjects.KindOf(c.Entity.HasMixin) == TriggerObjectKind.Rope
                && entities.TryGetValue((int)c.Entity.Number("TriggerObjectID"), out var e) && e == c.Entity)
                climbs[(int)e.Number("TriggerObjectID")] = c;
    }

    /// <summary>Binds the field's effect service (CEffectService), which the effect objects start and remove their effects with.</summary>
    public void Bind(IRegionSkillEffects service) => effects = service;

    /// <summary>Binds the field's sound (CSoundEventMgr), which the sound objects play their music and ambient sounds through.</summary>
    public void Bind(ITriggerSounds service) => sounds = service;

    /// <summary>Binds the field's camera manager (CameraMgr), which the camera objects' steps drive; its pending mode runs
    /// the next step.</summary>
    public void Bind(TriggerCamera c, PackSet packs = null, Ms2.Formats.Nif.NifSpec spec = null)
    {
        camera = c;
        cameraPacks = packs;
        cameraSpec = spec;
        c.RunNextCameraStep = RunNextCameraStep;
    }

    /// <summary>The camera steps still queued: object id and whether it starts (vfunc_3) or ends (vfunc_4).</summary>
    public IReadOnlyCollection<(int Id, bool Start)> CameraSteps => cameraSteps;

    /// <summary>The music cue the BGM sound object last played (m_nHandle; 0: none).</summary>
    public int SoundHandle(int id) => soundHandles.TryGetValue(id, out int h) ? h : 0;

    /// <summary>Binds the drawn trigger actors: each to the actor object of its entity.</summary>
    public void Bind(IEnumerable<IActor> drawn)
    {
        actors.Clear();
        foreach (var a in drawn)
            if (a.Entity != null && entities.TryGetValue((int)a.Entity.Number("TriggerObjectID"), out var e) && e == a.Entity
                && kinds[(int)e.Number("TriggerObjectID")] == TriggerObjectKind.Actor)
                actors[(int)e.Number("TriggerObjectID")] = a;
    }

    /// <summary>The drawn actor of the actor object with this id, or null.</summary>
    public IActor Actor(int id) => actors.TryGetValue(id, out var a) ? a : null;

    /// <summary>The handle of the effect the effect object last started (m_nHandle; 0: none).</summary>
    public int EffectHandle(int id) => effectHandles.TryGetValue(id, out int h) ? h : 0;

    /// <summary>The kind of the object with this id, or null when the field holds none.</summary>
    public TriggerObjectKind? KindOf(int id) => kinds.TryGetValue(id, out var k) ? k : null;

    /// <summary>The ids of the trigger objects of <paramref name="kind"/> the field holds, lowest first (a live harness step names one).</summary>
    public IEnumerable<int> IdsOf(TriggerObjectKind kind) => kinds.Where(p => p.Value == kind).Select(p => p.Key).OrderBy(i => i);

    /// <summary>The camera effect state (depth of field, effect flag, remembered setting) of the bound trigger camera; null before one is bound.</summary>
    public Ms2.Ui.CameraEffectState CameraEffects => camera?.Effects;

    /// <summary>The number of trigger objects the field holds (CTriggerService::m_mapObjects' count).</summary>
    public int Count => kinds.Count;

    /// <summary>The field's name (its xblock), for the log lines.</summary>
    public string FieldName { get; init; } = "";

    /// <summary>Whether the mesh object is shown (null: no such drawn mesh); a fading one changes when its fade ends.</summary>
    public bool? MeshShown(int id) => meshes.TryGetValue(id, out var t) ? t.Shown : null;

    /// <summary>Reads one Trigger packet body and applies its object events; the count applied.</summary>
    public int Apply(ByteReader r, ProtocolProfile profile = null)
    {
        int n = 0;
        var events = TriggerObjects.Read(r, KindOf, out byte type);
        type = TriggerObjects.ClientType(type, profile);   // GMS2 numbers its types from 6 one lower than the client's switch
        if (type == TriggerObjects.Load) GD.Print($"trigger load: {events.Count} event(s) on {FieldName}, which holds {kinds.Count} trigger object(s)");
        if (type == TriggerObjects.CameraFadeOff)
        {
            // CTriggerService::OnCameraFadeOff (@0x141861f30, triggerservice.cpp:485): FUN_141863460(0), the reset at once
            ResetCamera(0f);
            return 1;
        }
        if (type == TriggerObjects.CameraObjects)
        {
            // CTriggerService::OnCameraObjects, triggerservice.cpp:439-448
            cameraSteps.Clear();
            var (ids, end) = TriggerObjects.ReadCameraObjects(r);
            QueueCameraSteps(ids, end);
            return ids.Count;
        }
        HearMeshFlags(events);
        foreach (var ev in events)
        {
            // the client's line (FUN_141863a90, triggerservice.cpp:951-958) and, for the reader of the log, the packet's type,
            // its event count and the field's table
            if (!ev.Known) { GD.PushWarning($"Trigger Object Sync Error. ObjectID:{ev.Id} (type {type}, {events.Count} event(s); {FieldName} holds {kinds.Count} trigger object(s))"); continue; }
            if (ev.Kind == TriggerObjectKind.Camera)
            {
                // TriggerObjectCamera::vfunc_2 (@0x140de7d80, triggeractioncli.cpp:848-856): an off event of a type 2
                // packet is skipped; otherwise the queue is cleared and the object's step queued
                bool on = ev.Flag != 0;
                if (!on && ev.SkipFx) continue;
                ClearCameraSteps();
                QueueCameraStep(ev.Id, on);
                n++;
                continue;
            }
            if (ev.Kind == TriggerObjectKind.Effect) { if (ApplyEffect(ev)) n++; continue; }
            if (ev.Kind == TriggerObjectKind.Sound) { if (ApplySound(ev)) n++; continue; }
            if (ev.Kind == TriggerObjectKind.Actor)
            {
                actorShown[ev.Id] = ev.Show;
                MinimapVisible?.Invoke(ev.Id, ev.Show, true);      // FindMinimapDialog(0x4e29)->SetTriggerVisible(m_nId, bOn), :724-726
                ShowAttached(ev.Id, ev.Show);   // the attached nifs, under the entity's root
                if (!actors.TryGetValue(ev.Id, out var a)) continue;
                a.Visible = ev.Show;            // FUN_140b60e10(entity, bOn), triggeractioncli.cpp:720
                a.PlayAnimation(ev.Text, Restoring);   // PlayAnimation(id, strAnim, 1.0f, false), :721-723
                n++;
                continue;
            }
            if (ev.Kind == TriggerObjectKind.Cube)
            {
                // FUN_140b60e10(entity, b): IsVisible, triggeractioncli.cpp:820-821; no fade and no collider switch. The
                // entity's IsVisible is also the flag the weapon pick reads, drawn mesh or not
                cubeShown[ev.Id] = ev.Show;
                if (entities.TryGetValue(ev.Id, out var cubeEntity)) CubeVisible?.Invoke(cubeEntity, ev.Show);
                if (!meshes.TryGetValue(ev.Id, out var cube)) continue;
                TriggerFade.Switch(cube, ev.Show);
                n++;
                continue;
            }
            if (ev.Kind is not (TriggerObjectKind.Mesh or TriggerObjectKind.Rope)) continue;
            bool drawn = meshes.TryGetValue(ev.Id, out var t);
            touched.Add(ev.Id);
            // WorldService::FadeEntity(id, bShow, nFade * 0.1f), triggeractioncli.cpp:650-651 (rope: :743-744)
            // it is true when the entity's show state starts to change (FUN_141bd8860 / FUN_141bd8ae0)
            bool faded = false;
            if (drawn && Fader != null && (t.Draws.Count > 0 || t.Props != null)) faded = Fader.FadeEntity(ev.Id, t, ev.Show, ev.Fade * 0.1f);
            else if (drawn) { faded = t.Shown != ev.Show; TriggerFade.Switch(t, ev.Show); }
            else ShowAttached(ev.Id, ev.Show);
            // NiTimeController::StartAnimations / StopAnimations over the entity's scene graph, :680-686, when the byte is that flag
            if (drawn && ev.Kind == TriggerObjectKind.Mesh)
            {
                if (MeshFlags.Animates) Animate(ev.Id, t, ev.Flag != 0, ev.Show);
                else if (entities.TryGetValue(ev.Id, out var me) && FieldBuilder.IsAnimatedTrigger(me))
                {
                    meshFlag[ev.Id] = ev.Flag;
                    if (t.Stopped) Animate(ev.Id, t, true, ev.Show);   // stopped by a server before this one (the field stayed)
                }
            }
            // SetCachedBoolProperty(entity, 0x4df0c0de, bFlag), triggeractioncli.cpp:745
            bool climbable = false;
            if (ev.Kind == TriggerObjectKind.Rope && climbs.TryGetValue(ev.Id, out var c)) { c.Usable = ev.Flag2; climbable = true; }
            // FUN_140b60e40(entity, bShow), triggeractioncli.cpp:679 (rope: :746): after the fade and model swap
            bool collides = colliders.TryGetValue(ev.Id, out var tc);
            if (collides) tc.SetGroup(ev.Show ? tc.Group : HiddenGroup);
            if (faded && !ev.SkipFx)
            {
                InsertShowHideEffect(ev);
                if (ev.Kind == TriggerObjectKind.Mesh) MinimapVisible?.Invoke(ev.Id, ev.Show, false);      // :702-704
            }
            if (drawn || collides || climbable) n++;
        }
        return n;
    }

    /// <summary>
    /// The effect a mesh or rope / ladder event plays once its fade starts, unless the event is a type 2 one
    /// (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:687-701; TriggerObjectRope::vfunc_2, :747-761): the entity's
    /// showEffectXml (0x6dd85c78) or hideEffectXml (0x6454a3bb), picked by the mesh's show bool or the rope's second
    /// bool, inserted once (CEffectService::InsertEffect, not kept) on the entity's scene node, here at its placement
    /// (<see cref="FieldEntity.Transform"/>). An empty name plays nothing.
    /// </summary>
    void InsertShowHideEffect(TriggerObjectEvent ev)
    {
        if (effects == null || !entities.TryGetValue(ev.Id, out var e)) return;
        bool show = ev.Kind == TriggerObjectKind.Rope ? ev.Flag2 : ev.Show;
        string fx = e.Get(show ? "showEffectXml" : "hideEffectXml") ?? "";
        if (fx.Length != 0) effects.Insert(fx, e.Transform, false, 0);
    }

    /// <summary>
    /// TriggerObjectEffect::vfunc_2 (@0x140de7a00, triggeractioncli.cpp:785-808): removes the effect the object started
    /// before (CEffectService::FUN_1411a6060, :790-791), then, when on, starts the entity's XmlFilePath (0xdd2ac78a,
    /// GetEffectName) through FUN_1411a49c0 at <see cref="EffectAt"/> and keeps its handle (:792-807). An off event leaves
    /// the old handle, whose next removal finds nothing. The u8 and i32 the reader takes are not used.
    /// Not applied (false) when the field has no effect service bound.
    /// </summary>
    bool ApplyEffect(TriggerObjectEvent ev)
    {
        if (effects == null || !entities.TryGetValue(ev.Id, out var e)) return false;
        if (effectHandles.TryGetValue(ev.Id, out int h) && h != 0) effects.FadeOut(h, 0);
        if (ev.Show) effectHandles[ev.Id] = effects.Spawn(e.Get("XmlFilePath") ?? "", EffectAt(e), false, 0);
        return true;
    }

    /// <summary>
    /// TriggerObjectSound::vfunc_2 (@0x140de68f0, triggeractioncli.cpp:555-613), by the kind vfunc_1 read from the entity's
    /// SoundType (0xf83bad53, :541-552: "BGM" 1, "AMB" 2, "Effect" 3, else 0), on when the event's byte is not 0:
    /// BGM on plays atoi(soundEventID) (0xed530c5f) when it is above 0 and keeps it as the handle (:562-573); BGM off with a
    /// handle plays cue 0, back to the previous music, and clears it (:575-581; the soundEndXml it reads is not used);
    /// AMB turns the entity's ambient sound on or off when its soundEventID is not empty (:583-589).
    /// Not ported, unreachable: the Effect kind (:590-611, soundStartXml / soundEndXml through CEffectService with no target
    /// object). A census of every field's sound objects (KMS and GMS2 data) found none of that kind, and the only entity with a
    /// soundEndXml is a BGM-kind one, whose off event never reads it.
    /// Not applied (false) when the field has no sound bound or the object's kind does nothing.
    /// </summary>
    bool ApplySound(TriggerObjectEvent ev)
    {
        if (sounds == null || !entities.TryGetValue(ev.Id, out var e)) return false;
        bool on = ev.Flag != 0;
        string kind = e.Get("SoundType") ?? "";
        string id = e.Get("soundEventID") ?? "";
        if (kind == "BGM")
        {
            if (on)
            {
                int cue = id.Length == 0 ? 0 : Atoi(id);
                if (cue <= 0) return true;
                sounds.PlayTriggerMusic(cue);
                soundHandles[ev.Id] = cue;
            }
            else if (SoundHandle(ev.Id) != 0)
            {
                sounds.PlayTriggerMusic(0);
                soundHandles[ev.Id] = 0;
            }
            return true;
        }
        if (kind == "AMB")
        {
            touched.Add(ev.Id);
            if (id.Length != 0) sounds.SetTriggerAmbient(e, on);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Puts every trigger object an event reached back to what the field load gave it, at once and with no effect: the field
    /// stays in the scene for another server's copy of the same map (a kept channel change), whose own states come after this
    /// as they do after a load. The original loads the field again there. Objects no event reached are not touched, so nothing
    /// that stands as loaded restarts or flickers.
    /// </summary>
    public void ResetToLoad()
    {
        ResetCamera(0f);
        foreach (int id in touched)
        {
            if (!entities.TryGetValue(id, out var e)) continue;
            if (kinds[id] == TriggerObjectKind.Sound) { sounds?.SetTriggerAmbient(e, false); continue; }   // no trigger sound plays at the load
            bool shown = e.Bool("IsVisible", true);
            if (meshes.TryGetValue(id, out var t))
            {
                bool changed = t.Shown != shown || Fader?.Fading(id) == true;
                if (Fader != null) Fader.Stop(id, t, shown); else TriggerFade.Switch(t, shown);
                if (changed && kinds[id] == TriggerObjectKind.Mesh) MinimapVisible?.Invoke(id, shown, false);
            }
            else ShowAttached(id, shown);
            if (colliders.TryGetValue(id, out var tc)) tc.SetGroup(tc.Group);
            if (climbs.TryGetValue(id, out var c)) c.Usable = e.Bool("Climbable");
        }
        touched.Clear();
        meshFlag.Clear();   // a stopped mesh stands until the new channel's record: started here it would move for a moment
        foreach (int id in actorShown.Keys)
        {
            if (!entities.TryGetValue(id, out var e)) continue;
            bool shown = e.Bool("IsVisible", true);
            MinimapVisible?.Invoke(id, shown, true);
            ShowAttached(id, shown);
            if (!actors.TryGetValue(id, out var a)) continue;
            a.Visible = shown;
            a.PlayAnimation(e.Get("InitialSequence"), true);
        }
        actorShown.Clear();
        foreach (int id in cubeShown.Keys)
        {
            if (!entities.TryGetValue(id, out var e)) continue;
            bool shown = e.Bool("IsVisible", true);
            CubeVisible?.Invoke(e, shown);
            if (meshes.TryGetValue(id, out var cube)) TriggerFade.Switch(cube, shown);
        }
        cubeShown.Clear();
        foreach (int h in effectHandles.Values) if (h != 0) effects?.FadeOut(h, 0);
        effectHandles.Clear();
        bool music = false;
        foreach (int h in soundHandles.Values) music |= h != 0;
        if (music) sounds?.PlayTriggerMusic(0);
        soundHandles.Clear();
    }

    /// <summary>CTriggerService::FindObjectsByModel (triggerservice.cpp:914) with the camera object's model (0x65338ec3,
    /// triggeractioncli.cpp:469): the field's camera trigger objects in id order (the service's CRBMap).</summary>
    public List<int> CameraObjectIds()
    {
        var ids = new List<int>();
        foreach (var (id, kind) in kinds) if (kind == TriggerObjectKind.Camera) ids.Add(id);
        ids.Sort();
        return ids;
    }

    /// <summary>CTriggerService::ClearCameraSteps (@0x1418631c0, triggerservice.cpp:801-804).</summary>
    public void ClearCameraSteps() => cameraSteps.Clear();

    /// <summary>CTriggerService::QueueCameraStep (@0x1418631f0, triggerservice.cpp:807-815): the step goes to the tail and,
    /// unless a fly-by runs, the next step runs at once.</summary>
    public void QueueCameraStep(int id, bool start)
    {
        cameraSteps.AddLast((id, start));
        if (camera?.ModeType != TriggerCamera.FlyBy) RunNextCameraStep();
    }

    /// <summary>CTriggerService::RunNextCameraStep (@0x141863260, triggerservice.cpp:819-831): takes the head step and runs
    /// its object's start (vfunc_3) or end (vfunc_4); an id the field does not hold does nothing. Only the camera object
    /// overrides the two (TriggerObject's base ones do nothing).</summary>
    public void RunNextCameraStep()
    {
        if (cameraSteps.Count == 0) return;
        var (id, start) = cameraSteps.First.Value;
        cameraSteps.RemoveFirst();
        if (camera == null || !entities.TryGetValue(id, out var e) || kinds[id] != TriggerObjectKind.Camera) return;
        if (start) CameraStart(e);
        else CameraEnd(e);
    }

    /// <summary>CTriggerService::QueueCameraSteps (@0x141863340, triggerservice.cpp:834-855): the queue is cleared; the
    /// single id 0 puts the camera back to the follow mode at once; else each id's start is queued, and with
    /// <paramref name="end"/> the last id's end after them.</summary>
    public void QueueCameraSteps(IReadOnlyList<int> ids, bool end)
    {
        cameraSteps.Clear();
        if (ids.Count == 0) return;
        if (ids.Count == 1 && ids[0] == 0)
        {
            camera?.SetMode(TriggerCamera.Target, false);
            return;
        }
        foreach (int id in ids) QueueCameraStep(id, true);
        if (end) QueueCameraStep(ids[^1], false);
    }

    /// <summary>The camera object's setting (triggeractioncli.cpp:862-872), from Unk_CameraSetting's defaults (fov 0,
    /// near 250, far 18000, zero position and rotation, not orthographic; cameramode.h:56-64) where the entity has none.</summary>
    public static CameraSetting CameraSettingOf(FieldEntity e)
    {
        var p = e.Vector("Position");
        var q = e.Vector("Rotation");
        return new CameraSetting
        {
            Fov = (float)e.Number("FOV", 0),
            DofNear = (float)e.Number("DOFNear", 250),
            DofFar = (float)e.Number("DOFFar", 18000),
            Position = new Vector3((float)p.X, (float)p.Y, (float)p.Z),
            Rotation = new Vector3((float)q.X, (float)q.Y, (float)q.Z),
            Ortho = e.Bool("IsOrthographic"),
        };
    }

    /// <summary>
    /// TriggerObjectCamera::vfunc_3 (@0x140de7e00, triggeractioncli.cpp:858-953), the step's start. The depth of field is
    /// asked for with the object's near and far (FUN_140af0b70(1, ..), kept when it is already on), the camera effects stop
    /// (FUN_140af1a90), the effects flag takes EnableCameraEffect (FUN_140af7be0, true when unset) and, with
    /// FixedLocationAfterEffect, the setting is remembered. An XmlFilePath makes the step mode 5 (the action camera) with the
    /// camera file's data; no path, mode 4 (the lock mode). With a StartInterpolationTime the camera flies from the current
    /// setting to the object's, eased by StartInterpolator (MakeFlyBy, then SetFlyBy with that kind); without one m_setting
    /// takes the object's setting, each rotation axis above 180 less 360. The effect state's end interpolation time takes
    /// EndInterpolationTime. Then the mode is set (SetMode(mode, 0)).
    /// Only the lock mode without a fly-by starts at once and runs the next step; the action camera's next step comes when its
    /// pending mode is set (<see cref="TriggerCamera"/>).
    /// STILL-OPEN: the camera path scene of a mode 5 file that is in the data (CActionCameraData::Get, its nif camera's
    /// position and rotation when there is no fly-by, FUN_140aefb20's animation and the data's InterpolationTime taking the
    /// end interpolation; no object of the data names a file the pack holds) and SendNpcTalkMode0.
    /// </summary>
    void CameraStart(FieldEntity e)
    {
        var set = CameraSettingOf(e);
        int kind = (int)(uint)e.Number("StartInterpolator", 1);
        float speed = (float)e.Number("StartInterpolationTime", 0);
        float dur = (float)e.Number("EndInterpolationTime", 0);
        string path = e.Get("XmlFilePath") ?? "";
        camera.Effects.Dof(true, set.DofNear, set.DofFar);
        camera.StopEffects();
        camera.Shakes.EnableCameraEffect = e.Bool("EnableCameraEffect", true);
        if (e.Bool("FixedLocationAfterEffect")) camera.RememberSetting(set);
        int mode = path.Length == 0 ? TriggerCamera.Lock : TriggerCamera.Action;
        var actionData = mode == TriggerCamera.Action && cameraPacks != null ? ActionCameraData.Get(cameraPacks, path) : null;
        var actionPath = actionData != null && cameraSpec != null ? ActionCameraPath.Load(cameraPacks, actionData, cameraSpec) : null;
        if (speed != 0f)
        {
            var fb = camera.MakeFlyBy(speed, set);
            fb.Kind = kind;
            camera.SetFlyBy(fb, kind, 1f);
        }
        else
        {
            if (set.Rotation.X > 180f) set.Rotation.X -= 360f;
            if (set.Rotation.Y > 180f) set.Rotation.Y -= 360f;
            if (set.Rotation.Z > 180f) set.Rotation.Z -= 360f;
            if (actionPath != null && actionPath.HasCamera)
            {
                // triggeractioncli.cpp:916-937: when speed == 0 and the mode-5 NIF has a NiCamera, initialize setting from t = 0
                var (p0, r0, _) = actionPath.Sample(0f);
                set.Position = new Vector3(p0.X, p0.Y, p0.Z);
                set.Rotation = new Vector3(r0.X, r0.Y, r0.Z);
            }
            camera.SetSetting(set);
        }
        camera.Effects.EndInterpolation = dur;
        if (mode == TriggerCamera.Action && actionPath != null)
        {
            // triggeractioncli.cpp:939-945 & camera.cpp:2386-2438: only a loaded camera NIF sets StayLocked / EndInterpolation
            camera.SetActionPath(actionPath);
            if (actionData.InterpolationTime < 0f) camera.Effects.EndInterpolation = dur;
        }
        if (mode == TriggerCamera.Lock) EndNpcTalk?.Invoke();   // triggeractioncli.cpp:946-947: SendNpcTalkMode0
        camera.SetMode(mode, false);
        if (mode == TriggerCamera.Lock && Mathf.IsZeroApprox(speed)) RunNextCameraStep();
    }

    /// <summary>
    /// TriggerObjectCamera::vfunc_4 (@0x140de86b0, triggeractioncli.cpp:955-998), the step's end: the effects flag is true
    /// again and the remembered setting is dropped (FUN_140af7be0(1), FUN_140aed1c0). Unless the follow mode is current, with
    /// an EndInterpolationTime (the camera file's InterpolationTime when it has one, not -1) the camera flies from the
    /// current setting (not orthographic) to the follow mode's fov, near, far and rotation, eased by EndInterpolator, ending
    /// at the follow mode's position (SetMode(2, 1)); without one the follow mode starts at once. Then the depth of field is
    /// handed back (FUN_140af0b70(0, ..)).
    /// </summary>
    void CameraEnd(FieldEntity e)
    {
        camera.Shakes.EnableCameraEffect = true;
        camera.Effects.Forget();
        if (camera.ModeType == TriggerCamera.Target) return;
        float dur = (float)e.Number("EndInterpolationTime", 0);
        var data = cameraPacks == null ? null : Ms2.Formats.World.ActionCameraData.Get(cameraPacks, e.Get("XmlFilePath") ?? "");
        if (data != null && data.InterpolationTime != -1f) dur = data.InterpolationTime;
        FlyToFollow(dur, (int)(uint)e.Number("EndInterpolator", 1));
        var now = camera.Current;
        camera.Effects.Dof(false, now.DofNear, now.DofFar);
    }

    /// <summary>
    /// CTriggerService::FUN_141863460 (@0x141863460, triggerservice.cpp:859-881), the camera reset (OnCameraInterpolation,
    /// :508-512): the camera step queue is cleared, the remembered setting is forgotten (CameraMgr::FUN_140aed1c0, m_248 = 0),
    /// and the camera goes back to the follow mode, flying (kind 1) for <paramref name="seconds"/> when it is not 0, from
    /// whatever mode is current. A trigger's camera paths sent without their end (returnView 0) leave the lock mode on until
    /// this comes.
    /// </summary>
    public void ResetCamera(float seconds)
    {
        cameraSteps.Clear();
        if (camera == null) return;
        camera.ForgetSetting();   // CameraMgr::FUN_140aed1c0 (@0x140aed1c0, triggerservice.cpp:879)
        FlyToFollow(seconds, 1);
    }

    /// <summary>The follow mode, flown to for <paramref name="dur"/> seconds by <paramref name="kind"/> when dur is not 0:
    /// from the current setting (not orthographic) to the follow mode's fov, near, far and rotation, ending at the follow
    /// mode's position (SetMode(2, 1)); else at once (SetMode(2, 0)).</summary>
    void FlyToFollow(float dur, int kind)
    {
        if (dur != 0f)
        {
            var from = camera.Current;
            from.Ortho = false;
            var t = camera.TargetSetting;
            var to = from;
            to.Fov = t.Fov;
            to.DofNear = t.DofNear;
            to.DofFar = t.DofFar;
            to.Rotation = t.Rotation;
            camera.SetFlyBy(new CameraFlyBy { Duration = dur, Kind = kind, From = from, To = to }, kind, 1f);
            camera.SetMode(TriggerCamera.Target, true);
        }
        else
        {
            camera.SetFlyBy(null, 0, 0);
            camera.SetMode(TriggerCamera.Target, false);
        }
    }

    /// <summary>The CRT's atoi: leading white space, an optional sign, then decimal digits up to the first other character.</summary>
    public static int Atoi(string s)
    {
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || (s[i] >= '\t' && s[i] <= '\r'))) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) neg = s[i++] == '-';
        long v = 0;
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++) v = Math.Min(v * 10 + (s[i] - '0'), (long)int.MaxValue + 1);
        v = neg ? -v : v;
        return (int)Math.Clamp(v, int.MinValue, int.MaxValue);
    }

    /// <summary>
    /// The transform an effect object starts its effect at (triggeractioncli.cpp:794-801): GetPosition, GetScale (1 when
    /// unset) and NiMatrix3::MakeZRotation of GetAngle(entity).z. The client passes the Rotation property's z, which is in
    /// degrees, to MakeZRotation unconverted (0x140de7b1d-0x140de7b2b load it straight into the call), so it is taken as
    /// radians here too. MakeZRotation(t) is Gamebryo's clockwise matrix: rows (cos t, sin t, 0), (-sin t, cos t, 0), (0, 0, 1).
    /// </summary>
    public static Xform EffectAt(FieldEntity e)
    {
        float t = (float)e.RotationDeg.Z;
        double c = MathF.Cos(t), s = MathF.Sin(t);
        return new Xform(e.Position, new[] { c, s, 0, -s, c, 0, 0, 0, 1 }, (float)e.Number("Scale", 1));
    }
}
