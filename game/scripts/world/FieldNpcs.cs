using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot.World;

/// <summary>
/// Characters of a field that need no server:
/// - Actor entities (model MS2Actor, Actor mixin): placed by the client itself as part of the field's entity set. KfmAsset names
///   the npc model (an Npc pack kfm) and InitialSequence the sequence it plays (Idle_A, Sit_Chair_Idle_A, ...), looped.
/// - Npc spawn points (SpawnPointNPC mixin): the client does not place these; the server spawns the npcs (FieldAddNpc) at field
///   creation when IsSpawnOnFieldCreate is set. The offline sandbox stands in for that: one npc per spawn point, the npc id from
///   the NpcList property (or the flat model name, NNNNNNNN_), its model from the npc table, idle from its normal action list.
/// </summary>
public sealed class FieldNpcs
{
    public const string NpcArchive = "Resource/Model/Npc";
    const string EffectArchive = "Resource/Model/Effect";
    static readonly NodePath ModelPath = "Model";
    static readonly StringName IdleName = "idle";
    static readonly NodePath SeqEffectsPath = "ActorSeqEffects";

    /// <summary>
    /// The client raises a server npc's packet z by 4 before placing it: CSceneStateGame::OnFieldAddNpc (@0x141718cf0,
    /// kPos.z += 4.0f) and CNpc::ApplySyncBlock (@0x1410918e0, ptPos.z + 4.0f), then vfunc_19 sets the entity and its
    /// controller's feet there (PCBase::vfunc_19). Pets get the same in OnFieldAddPet (@0x141719a60). The stand-in spawns
    /// below are the server's npcs, so they stand at the spawn point's z + 4; field actors are client-side and do not.
    /// </summary>
    public const float PacketLift = 4f;

    /// <summary>The ground cast of <see cref="SpawnNpcs"/>: from this far above the spawn point (half a cube, which covers the
    /// stairs' +15) down to this far below it (Tria's deepest case, guard_crossbow_05, is 151 below its point); and how far
    /// under the ground the official server puts an npc.</summary>
    public const float GroundProbeUp = 75f, GroundProbeDown = 1500f, GroundBelow = 1f;

    internal sealed class ActorModel
    {
        public ModelData Md;
        public KfmFile Kfm;
        public string Folder;
        public string Archive;
        public string Nif;
        /// <summary>What its sequences' animations are kept under (<see cref="Anim"/>): its folder, shared by the models in it, or the
        /// kfm itself when its model root leaves some nodes out of the sequences (<see cref="KfAnimation.On"/>).</summary>
        public string ClipKey;
        public EffectScene Particles;
        public bool HasSeqUv;
        public Dictionary<ModelMesh, ArrayMesh> Meshes;
        public Dictionary<ModelMesh, Material> GlowMaterials;
    }

    readonly PackSet packs;
    readonly AssetIndex assets;
    readonly ModelBuilder builder;
    readonly Dictionary<string, string> kfmByName = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ActorModel> models = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string, string), Godot.Animation> anims = new();
    // per model, the reach under each animation it plays (OffscreenAnimation.Reach), worked out as the animation is first
    // made or taken for it: the kf itself (all its channels' keys) is not kept once the animation is built from it, except
    // for sequences that carry particle or texture-transform evaluators (seqKfs)
    readonly Dictionary<ModelData, Dictionary<Godot.Animation, float>> reachOf = new();
    readonly Dictionary<Godot.Animation, (string Entry, string SeqName)> kfEntryOf = new();
    readonly Dictionary<Godot.Animation, KfAnimation> seqKfs = new();
    int actorSeed;

    /// <summary>Stops the placed bodies' players while they cannot be seen (null: they always run).</summary>
    public OffscreenAnimation Gate;

    /// <summary>The model's reach under the animation's sequence (<see cref="OffscreenAnimation.Reach"/>).</summary>
    float ReachOf(ModelData md, Godot.Animation a)
    {
        if (Gate == null) return 0;
        if (a != null && reachOf.TryGetValue(md, out var bySeq) && bySeq.TryGetValue(a, out float r)) return r;
        return Gate.ReachOf(md, null);
    }

    void KeepReach(ModelData md, Godot.Animation a, float reach)
    {
        if (!reachOf.TryGetValue(md, out var bySeq)) reachOf[md] = bySeq = new Dictionary<Godot.Animation, float>();
        bySeq[a] = reach;
    }

    public int Actors, Npcs, Missing, Masked;
    /// <summary>The actors that stand still in one frame (<see cref="Hold"/>).</summary>
    public int Held;
    /// <summary>The kf reads for a model that plays an animation another model's kf made (<see cref="Anim"/>).</summary>
    public int KfRereads;

    /// <summary>A server stand-in npc: its row, node and where its head is.</summary>
    public sealed class Placed
    {
        public NpcRow Row;
        public Node3D Root;
        Node3D body, model;
        /// <summary>The npc's visual; a live npc's is replaced when its model changes (NpcLayer), which drops <see cref="Model"/>.</summary>
        public Node3D Body
        {
            get => body;
            set { body = value; model = null; }
        }
        /// <summary>The body's "Model" node (the built model's root), null without one. Looked up once per body: the name tag,
        /// HP bar and emoticon ask for it every frame, and a lookup by path was about 1 us of engine call each time.</summary>
        public Node3D Model
        {
            get
            {
                if (model != null && GodotObject.IsInstanceValid(model)) return model;
                if (body == null) return model = null;
                ModelLookups++;
                return model = body.GetNodeOrNull<Node3D>(ModelPath);
            }
        }
        /// <summary>The lookups <see cref="Model"/> has made (checks).</summary>
        public static int ModelLookups;
        public float Height;          // top of the model above the root, game units
        public bool Mob;              // a region spawn monster (not talkable)
        public int ObjectId;          // a live npc's FieldAddNpc object id (the talk's npc id on the wire); 0 offline
        public long MaidUid;          // FieldAddNpc's maid uid (CNpc m_nE48, the key CNpc::GetMaid looks up); 0 for no maid
        public Vector3 Position => Root.GlobalPosition;
    }
    public readonly List<Placed> Spawned = new();

    public FieldNpcs(PackSet packs, AssetIndex assets, ModelBuilder builder)
    {
        this.packs = packs; this.assets = assets; this.builder = builder;
        BlobShadow.Load(packs);
        if (!builder.TextureArchives.Contains(NpcArchive)) builder.TextureArchives = builder.TextureArchives.Append(NpcArchive).ToArray();
    }

    ActorModel Model(string archive, string kfmEntry)
    {
        if (kfmEntry == null) return null;
        string key = archive + "/" + kfmEntry;
        if (models.TryGetValue(key, out var m)) return m;
        m = null;
        try
        {
            string folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
            var kfm = KfmFile.Load(packs, archive, kfmEntry);
            string nif = KfmFile.Resolve(kfmEntry, kfm.Nif);
            if (packs.Exists(archive, nif))
            {
                if (Array.IndexOf(builder.TextureArchives, archive) < 0)
                    builder.TextureArchives = [.. builder.TextureArchives, archive];
                var md = builder.LoadModel(archive, nif);
                EffectScene ps = null;
                var raw = packs.Read(archive, nif);
                if (raw.AsSpan().IndexOf("NiPS"u8) >= 0)
                {
                    var psNif = NifFile.Load(builder.Spec, raw);
                    GlowWeights.Apply(psNif, packs, archive, nif);
                    ps = EffectScene.LoadParticlesOnly(psNif, started: false);
                    if (ps != null && Array.IndexOf(builder.TextureArchives, EffectArchive) < 0)
                        builder.TextureArchives = [.. builder.TextureArchives, EffectArchive];
                }
                bool hasSeqUv = false;
                for (int i = 0; i < md.Meshes.Count; i++)
                    if (md.Meshes[i].HasSeqUv) { hasSeqUv = true; break; }
                m = new ActorModel { Md = md, Kfm = kfm, Folder = folder, Archive = archive, Nif = nif, ClipKey = md.SequenceRootLimits(kfm.Root) ? key : archive + "/" + folder, Particles = ps, HasSeqUv = hasSeqUv, Meshes = new(), GlowMaterials = new() };
            }
        }
        catch (Exception ex) { GD.PushWarning($"actor model {kfmEntry}: {ex.Message}"); }
        models[key] = m;
        return m;
    }

    static bool HasSeqEffects(KfAnimation kf) =>
        kf.ParticleEmits.Count > 0 || kf.ParticleForceActives.Count > 0 || kf.ParticleEmitterFloats.Count > 0 || kf.TextureTransforms.Count > 0;

    internal KfAnimation SeqKfOf(Godot.Animation a) => a != null && seqKfs.TryGetValue(a, out var kf) ? kf : null;

    /// <summary>The kfm's sequence of that name as an animation, or null; it runs by its kf's cycle type (<see cref="ClipCache"/>).
    /// <paramref name="byCycle"/> (a trigger actor's): the name is matched exactly, as ReactorLayer finds a reactor's.</summary>
    Godot.Animation Anim(ActorModel m, string seqName, bool byCycle = false)
    {
        var seq = byCycle ? m.Kfm.Sequences.FirstOrDefault(s => s.Name == seqName) : m.Kfm.ByName(seqName);
        if (seq == null) return null;
        var slot = (m.ClipKey, seq.Name);
        bool had = anims.TryGetValue(slot, out var a);
        // a kfm of the same folder (another model) plays it too: its reach is its own, under the kf the animation was made
        // from, read again (once per model). Measured on every field's actors, KMS2 and GMS2 data, each trigger actor
        // playing each of its sequences: no field has a reread in play (TriggerActor.PlayAnimation), 4 per data set at the
        // spawn, under the loading cover. A reread is a first build's kf parse without its animation build (a first build
        // in play: median about 1 ms, at most about 30 ms)
        if (had && (a == null || Gate == null || (reachOf.TryGetValue(m.Md, out var bySeq) && bySeq.ContainsKey(a)))) return a;
        if (had)
        {
            float reach;
            var (kfe, kfn) = kfEntryOf[a];
            try { reach = OffscreenAnimation.Reach(m.Md, KfAnimation.Read(builder.Spec, packs.Read(m.Archive, kfe), kfn).On(m.Md, m.Kfm.Root)); }
            catch (Exception ex) { GD.PushWarning($"kf {kfe}: {ex.Message}"); reach = Gate.ReachOf(m.Md, null); }
            KeepReach(m.Md, a, reach);
            KfRereads++;
            return a;
        }
        string entry = $"{m.Folder}/{Path.GetFileName(seq.KfPath.Replace('\\', '/')).ToLowerInvariant()}";
        try
        {
            if (packs.Exists(m.Archive, entry))
            {
                var kf = KfAnimation.Read(builder.Spec, packs.Read(m.Archive, entry), seq.Name).On(m.Md, m.Kfm.Root);
                a = ClipCache.Build(kf, m.Md);
                kfEntryOf[a] = (entry, seq.Name);
                if (HasSeqEffects(kf)) seqKfs[a] = kf;
                if (Gate != null) KeepReach(m.Md, a, OffscreenAnimation.Reach(m.Md, kf));
            }
        }
        catch (Exception ex) { GD.PushWarning($"kf {entry}: {ex.Message}"); }
        return anims[slot] = a;
    }

    Node3D Place(Node3D parent, ActorModel m, string name, FieldEntity e, float scale, IEnumerable<string> sequences, float? yawDeg = null, float shadowRadius = 0, float lift = 0, string shadowKind = null)
    {
        var body = builder.Build(m.Md, name.ValidateNodeName(), m.Meshes, m.GlowMaterials);
        var root = new Node3D { Name = body.Name };
        body.Name = "Body";
        root.AddChild(body);
        root.Position = FieldBuilder.ToGodotPoint(e.Position) + new Vector3(0, lift, 0);
        // the model faces MS2 -Y; the entity's Z rotation turns it (as the player spawn: yaw about Godot +Y)
        body.Rotation = new Vector3(0, Mathf.DegToRad(yawDeg ?? (float)e.RotationDeg.Z), 0);
        body.Scale = new Vector3(scale, scale, scale);
        // the npc's CObjectShadow (FieldShadows.NpcKind), sized by the model's shadowScale and lifted 1
        if (shadowKind != null) FieldShadows.Character(root, body, shadowKind, shadowRadius, 1f);
        parent.AddChild(root);
        // the npc keeps animating while off screen (observed, not cited): no per-npc off-screen pause was found in the client.
        // The update gate found is COptimizer::IsUpdateEnabled (optimizer.cpp:639), a global switch (both m_nUpdateOn flags)
        // read by the ground-effect and magic code, not a visibility test. The Gate stops the player while nothing it moves can
        // be seen and advances it by the missed time when it can, so every drawn frame shows the pose continuous playback gives.
        var player = body.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        ActorSeqEffects seqFx = null;
        if (m.Particles != null || m.HasSeqUv)
        {
            seqFx = new ActorSeqEffects();
            body.AddChild(seqFx);
            seqFx.Init(root, body, m.Md, player, m.Particles, builder, actorSeed++);
        }
        Godot.Animation playing = null;
        foreach (var s in sequences)
        {
            var a = Anim(m, s);
            if (a == null) continue;
            player.GetAnimationLibrary("").AddAnimation(IdleName, a);
            seqFx?.Register(IdleName, SeqKfOf(a));
            player.Play(IdleName);
            seqFx?.NotifyPlay(IdleName, forceRestart: false);
            playing = a;
            break;
        }
        Gate?.Add(player, body.GetNode<Node3D>(ModelPath), ReachOf(m.Md, playing));
        if (FreeControllers.PlayOn(body, packs, builder.Spec, m.Archive, m.Folder, m.Nif, m.Kfm, m.Md) is { } free)
            Gate?.Add(free, body.GetNode<Node3D>(ModelPath), FreeControllers.ReachOf(m.Md));
        return root;
    }

    /// <summary>
    /// An actor placed to stand still (<see cref="FieldEntity.PausesActor"/>; the figures frozen in the ice caves, the lab's
    /// patients): the world start (WorldService::FUN_141bcda90, worldservice_1.cpp:6712-6752) moves its InitialSequence to
    /// PauseTime, updates the scene once and pauses its actor manager, then plays PauseEffect on its root. A name the kfm has no
    /// sequence of leaves it running, without the effect. Its player leaves the <see cref="Gate"/>, which would run it again.
    /// </summary>
    bool Hold(Node3D root, ActorModel m, FieldEntity e)
    {
        if (!e.PausesActor || Anim(m, e.Get("InitialSequence"), byCycle: true) is not { } a) return false;
        var body = root.GetNode<Node3D>("Body");
        var player = body.GetNode<AnimationPlayer>("Model/AnimationPlayer");
        if (string.IsNullOrEmpty(player.AssignedAnimation)) return false;
        Gate?.Remove(player);
        double at = KfCycle.TimeAt(e.PauseTime, a.Length, a.LoopMode switch
        {
            Godot.Animation.LoopModeEnum.Linear => KfCycle.Run.Loop,
            Godot.Animation.LoopModeEnum.Pingpong => KfCycle.Run.BackAndForth,
            _ => KfCycle.Run.Clamp,
        });
        at = Math.Min(at, Math.Max(0, a.Length - 1e-4));   // the very end of a clip played as a loop would show its first frame
        player.Seek(at, true);
        player.Pause();
        body.GetNodeOrNull<ActorSeqEffects>(SeqEffectsPath)?.Hold(at);
        Wear(e.PauseEffect, root);
        Held++;
        return true;
    }

    /// <summary>
    /// The PauseEffect on the actor until the field goes (the client keeps its id, m_648, and removes it as the field is
    /// left, worldservice_1.cpp:10041; here it is a child of the actor). The data has one, BG/Common/Eff_Ice.xml: the ice
    /// texture and the ice blue rim light on the actor's meshes, both looping. Another kind of part would need a place on
    /// the actor; the data has none (FieldObjectSettingsTests), and one is reported.
    /// </summary>
    void Wear(string xml, Node3D actor)
    {
        if (xml == null) return;
        if (EffectTable.For(packs).Get(xml) is not { } parts) { GD.PushWarning($"actor effect {xml}: no such file"); return; }
        foreach (var part in parts)
        {
            Node3D fx = part.TypeId switch
            {
                EffectSkipTable.TypeTextureOverride => Net.TextureOverrideEffect.Make(part, actor, builder),
                EffectSkipTable.TypeChaosLight => Net.ChaosLightEffect.Make(part, actor),
                _ => null,
            };
            if (fx != null) actor.AddChild(fx);
            else GD.PushWarning($"actor effect {xml}: a {part.Type} part is not made");
        }
    }

    /// <summary>
    /// A trigger actor (an Actor entity with the MS2TriggerObject mixin, TriggerObjectActor): its kfm may be a map model
    /// (02000241's quest doors: Resource/Model/Map/.../co_quest_door_a01_ani.kfm). It is drawn even when its IsVisible
    /// property (0xa0b6b179) is unset, hidden, as the Trigger packet's actor events set that flag and play a sequence
    /// (<see cref="FieldTriggers"/>). Its sequences loop as their kf's cycle type says.
    /// </summary>
    public sealed class TriggerActor : FieldTriggers.IActor
    {
        readonly FieldNpcs owner;
        readonly ActorModel model;
        readonly AnimationPlayer player;
        readonly ActorSeqEffects seqFx;
        public FieldEntity Entity { get; }
        public readonly Node3D Root;
        /// <summary>The model it draws (its scene root's name and transform, its bones).</summary>
        public ModelData Model => model.Md;
        /// <summary>The actor's sequence-driven particle and UV-transform driver, or null when the model has neither.</summary>
        public ActorSeqEffects SeqEffects => seqFx;

        /// <summary>The sequence it plays (m_currentSequenceID's name), null before the first.</summary>
        public string Sequence { get; private set; }
        /// <summary>The length in seconds of the sequence <see cref="PlayAnimation(string, bool)"/> last started (its
        /// EndOfSequence time), 0 before the first.</summary>
        public double SequenceLength { get; private set; }

        /// <summary>The active sequence's time (s) in its cycle (the sequence's m_fOffset-shifted local time that
        /// StateUseFurniture::vfunc_3 reads, stateusefurnituredata.cpp:216-222); false with no sequence playing.</summary>
        public bool SequenceTime(out double seconds)
        {
            seconds = 0;
            if (player == null || !GodotObject.IsInstanceValid(player) || Sequence == null || !player.IsPlaying()) return false;
            seconds = player.CurrentAnimationPosition;
            return true;
        }

        /// <summary>The actor stands still in one frame of its first sequence (<see cref="FieldNpcs.Hold"/>), for good: the
        /// client never takes the pause off a placed actor (SetPaused(false) is called for game objects only), and a paused
        /// actor manager's Update returns before it looks at its target (NiActorManager.cpp:452-461).</summary>
        public bool Held { get; internal set; }

        readonly Node3D body;   // Place's "Body": the entity's z rotation turns it
        float yaw = float.NaN;  // the turn Pose last gave the body (radians)

        internal TriggerActor(FieldNpcs owner, ActorModel model, FieldEntity e, Node3D root)
        {
            this.owner = owner; this.model = model; Entity = e; Root = root;
            player = root.GetNodeOrNull<AnimationPlayer>("Body/Model/AnimationPlayer");
            body = root.GetNodeOrNull<Node3D>("Body");
            seqFx = body?.GetNodeOrNull<ActorSeqEffects>(SeqEffectsPath);
        }

        public bool Visible
        {
            get => Root != null && GodotObject.IsInstanceValid(Root) && Root.Visible;
            set { if (Root != null && GodotObject.IsInstanceValid(Root)) Root.Visible = value; }
        }

        /// <summary>The rate its sequences play at (the speed AnimSvc PlayAnimation passes, e.g. StatePlayInstrument::FUN_140de0780's
        /// PC speed, stateplayinstrumentdata.cpp:669); 1 when it has no animation player.</summary>
        public float Speed
        {
            get => player == null ? 1f : (float)player.SpeedScale;
            set { if (player != null && player.SpeedScale != value) player.SpeedScale = value; }
        }

        /// <summary>
        /// Puts the actor at its entity's Position and z Rotation now, as <see cref="Place"/> did at the load: the scene graph
        /// node follows the entity's Position and Rotation properties (ecr SceneGraphService::OnPropertyUpdate,
        /// scenegraphservice.cpp:782-797), which a moving breakable sets each frame (CBreakableObject::SetPosition /
        /// SetRotation @0x140adf770 / @0x140adf830, breakableobject.cpp:538-559). No allocation; the body's turn (Place's
        /// yaw about Godot +Y) is set only when it changed.
        /// </summary>
        public void Pose(Vec3 position, double yawDeg)
        {
            Root.Position = FieldBuilder.ToGodotPoint(position);
            float y = Mathf.DegToRad((float)yawDeg);
            if (body == null || y == yaw) return;
            yaw = y;
            body.Rotation = new Vector3(0, y, 0);
        }

        /// <summary>
        /// Unk_AnimSvc::PlayAnimation (animationmanager.cpp:389-405): an unknown sequence name changes nothing (false);
        /// a known one becomes the current sequence and the target animation. The client asks with bForce false
        /// (triggeractioncli.cpp:723), and Gamebryo's NiActorManager::SetTargetAnimation does not restart the sequence that
        /// is already the target, so the same name again leaves it where it is (a finished "Opened" stays open).
        /// </summary>
        public bool PlayAnimation(string sequence) => PlayAnimation(sequence, false);

        /// <summary>As <see cref="PlayAnimation(string)"/>; with <paramref name="force"/> (bForce true, a breakable's idle,
        /// breakableobject.cpp:302) the sequence already the target starts again from its first frame.
        /// <para>A kfm chain transition from the sequence it is on to the target plays the chain's sequences first, as
        /// NiActorManager::Update does (NiActorManager.cpp:626-664): the chain's ids are queued before the target and the head
        /// plays now; an item of MAX_DURATION (NiKFMTool.cpp:28) runs to its "end" text key, which is its last frame for every
        /// chain item of the map models and npc models (583 chain transitions, 167 kfms, restore data: 629 of 632 items
        /// MAX_DURATION, all clamped, end key = length; the 3 with a set duration are npc moves this actor does not play).
        /// So the queued sequence starts when the one before it ends (Interaction_bridge_A01: off to on through _start, the
        /// raise; on to off through _end). A new target cancels a chain still running (SetTargetAnimation's m_bChainActive
        /// reset, NiActorManager.inl:79-86): the play clears the queue. A forced target (Reset first, m_eCurID invalid)
        /// takes no transition; so does a trigger state the field restores on entry (FieldTriggers.Restoring: the actor has no
        /// current sequence yet, so NiActorManager::Update activates the target directly). <see cref="Sequence"/> is the
        /// target from the call on (m_eTargetID).</para>
        /// <para>A <see cref="Held"/> actor takes the new target and keeps its pose, as the client's does. The scripts of both
        /// data sets only hide such actors, or show them with a sequence that then does not play.</para></summary>
        public bool PlayAnimation(string sequence, bool force)
        {
            if (sequence != null && sequence == Sequence && !force) return true;
            var a = player == null || !GodotObject.IsInstanceValid(player) || string.IsNullOrEmpty(sequence) ? null : owner.Anim(model, sequence, byCycle: true);
            if (a == null) return false;
            if (Held) { Sequence = sequence; SequenceLength = a.Length; return true; }
            // a stopped (unseen) player first takes the time it missed, then changes sequence from there
            owner.Gate?.Settle(player);
            owner.Gate?.Widen(player, owner.ReachOf(model.Md, a), a);
            var lib = player.GetAnimationLibrary("");
            var chain = force ? null : ChainTo(sequence);
            var name = Add(lib, sequence, a);
            seqFx?.Register(name, owner.SeqKfOf(a));
            StringName played;
            int chainPending = 0;
            if (chain == null) { player.Play(name); played = name; }
            else
            {
                StringName head = null;
                foreach (var (id, _) in chain)
                {
                    var seq = model.Kfm.ById(id);
                    var c = seq == null ? null : owner.Anim(model, seq.Name, byCycle: true);
                    if (c == null) continue;
                    owner.Gate?.Widen(player, owner.ReachOf(model.Md, c), c);
                    var cn = Add(lib, seq.Name, c);
                    seqFx?.Register(cn, owner.SeqKfOf(c));
                    if (head == null) { head = cn; player.Play(cn); }
                    else { player.Queue(cn); chainPending++; }
                }
                if (head == null) { player.Play(name); played = name; }
                else { player.Queue(name); chainPending++; played = head; }
            }
            if (force) player.Seek(0, true);
            else owner.Gate?.Played(player);
            seqFx?.NotifyPlay(played, forceRestart: force, chainPending: chainPending);
            Sequence = sequence;
            SequenceLength = a.Length;
            return true;
        }

        static StringName Add(AnimationLibrary lib, string sequence, Godot.Animation a)
        {
            var name = new StringName(sequence.ValidateNodeName());
            if (!lib.HasAnimation(name)) lib.AddAnimation(name, a);
            return name;
        }

        /// <summary>The chain of the kfm's transition from the sequence the player is on (m_eCurID: a chain item while a chain
        /// runs) to <paramref name="target"/>, or null when that transition is not a chain.</summary>
        IReadOnlyList<(int Id, float Duration)> ChainTo(string target)
        {
            var cur = player.AssignedAnimation;   // a clamped sequence that ended stays assigned (its pose holds)
            if (string.IsNullOrEmpty(cur) || !player.HasAnimation(cur)
                || !owner.kfEntryOf.TryGetValue(player.GetAnimation(cur), out var from)) return null;
            int src = -1, dest = -1;
            foreach (var s in model.Kfm.Sequences)
            {
                if (s.Name == from.SeqName) src = s.Id;
                if (s.Name == target) dest = s.Id;
            }
            if (src < 0 || dest < 0 || src == dest) return null;
            var t = model.Kfm.GetTransition(src, dest);
            return t.Type == KfmFile.TransitionType.Chain && t.Chain.Count > 0 ? t.Chain : null;
        }
    }

    /// <summary>The trigger actors <see cref="PlaceActors"/> drew.</summary>
    public readonly List<TriggerActor> TriggerActors = new();

    /// <summary>The interact actors (MS2InteractActor) <see cref="PlaceActors"/> drew, by entity. Their kfm is mostly a map
    /// model (Resource/Model/Map: 3144 of the 3314 that register on KMS2_DEV, 138 an npc model); they are drawn like a trigger actor, whatever their IsVisible,
    /// as an interact object's state sets that flag and plays its sequences (CInteractMeshObject::vfunc_3,
    /// world/FieldInteractDraws).</summary>
    public readonly Dictionary<FieldEntity, TriggerActor> InteractActors = new();

    /// <summary>The breakable actors (MS2Breakable with the Actor mixin, CBreakableObject's m_bHasAnim) <see cref="PlaceActors"/>
    /// drew, by entity, from any archive: the field load's SetState(2) shows each and plays its idle (breakableobject.cpp:
    /// 264, 293-304); their later states come from world/FieldBreakables.</summary>
    public readonly Dictionary<FieldEntity, TriggerActor> BreakableActors = new();

    /// <summary>The reaction props (an actor with the MS2Reaction mixin and reactionEnter set: the doors, curtains and dionaeas) the
    /// enter pass runs over (<see cref="Ms2.Ui.ReactionDoors"/>), by entity, drawn from any archive; a trigger actor among them
    /// is also in <see cref="TriggerActors"/>.</summary>
    public readonly Dictionary<FieldEntity, TriggerActor> ReactionActors = new();

    /// <summary>An asset catalog id's prefix (<see cref="AssetIndex.RelPath"/>).</summary>
    public const string LlidPrefix = "urn:llid:";

    /// <summary>The field's actor entities (client placed).</summary>
    public void PlaceActors(Node3D parent, FieldMap map)
    {
        foreach (var _ in PlaceActorsSteps(parent, map)) { }
    }

    /// <summary>Time-sliced step iterator for <see cref="PlaceActors"/>, yielding once per placed actor.</summary>
    public IEnumerable<int> PlaceActorsSteps(Node3D parent, FieldMap map)
    {
        foreach (var e in map.Entities)
        {
            if (e.ModelName != "MS2Actor" && !e.HasMixin("Actor")) continue;
            bool trigger = Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) == Ms2.Net.Packets.TriggerObjectKind.Actor;
            bool interact = !trigger && e.HasMixin("MS2InteractActor");
            bool breakable = !trigger && !interact && e.HasMixin("MS2Breakable");
            bool reaction = !interact && !breakable && Ms2.Ui.ReactionDoors.Read(e) != null;
            bool visible = e.Bool("IsVisible", true) || breakable;
            if (!visible && !trigger && !interact) continue;
            var (archive, entry) = assets.Resolve(e.Get("KfmAsset"));
            var m = archive == NpcArchive || ((trigger || interact || breakable || reaction) && archive != null) ? Model(archive, entry) : null;
            if (m == null) { Missing++; continue; }
            var seq = e.Get("InitialSequence");
            if (trigger || interact || breakable || reaction)
            {
                var root = Place(parent, m, e.Name ?? "Actor", e, (float)e.Scale, Array.Empty<string>());
                var t = new TriggerActor(this, m, e, root) { Visible = visible };
                t.PlayAnimation(seq);
                t.Held = Hold(root, m, e);
                if (reaction) ReactionActors[e] = t;
                if (trigger) TriggerActors.Add(t);
                else if (interact) InteractActors[e] = t;
                else if (breakable) BreakableActors[e] = t;
            }
            else Hold(Place(parent, m, e.Name ?? "Actor", e, (float)e.Scale, new[] { seq, "Idle_A" }.Where(s => !string.IsNullOrEmpty(s))), m, e);
            Actors++;
            yield return Actors;
        }
    }

    /// <summary>
    /// The actor of an interact object the server adds (InteractObject mode 9, SSG_INTERACT_ADD, scenestategame.cpp:6350-6366):
    /// an MS2InteractActor entity whose KfmAsset is "urn:gamebryo-animation:" + the add's animation file, the kfm of that name
    /// (<see cref="Mount.FindModel"/>: the field chests' interaction_chestA_01 and _02 are map models), at the entity's position,
    /// z rotation and scale. It plays the entity's InitialSequence and is drawn whatever its IsVisible, as a placed interact
    /// actor is (<see cref="PlaceActors"/>); the caller keeps it (world/FieldInteractDraws). A "urn:llid:" name (an actor
    /// preset's KfmAsset: the preset function cubes, world/FieldCubes.Animated) is the asset catalog's, resolved as
    /// <see cref="PlaceActors"/> resolves a placed actor's. Null, counted in <see cref="Missing"/>, when the packs have no
    /// such kfm.
    /// </summary>
    public TriggerActor PlaceSpawned(Node3D parent, FieldEntity e, string kfmName)
    {
        if (parent == null || e == null || string.IsNullOrEmpty(kfmName)) return null;
        var (archive, entry) = kfmName.StartsWith(LlidPrefix, StringComparison.OrdinalIgnoreCase)
            ? assets.Resolve(kfmName)
            : Mount.FindModel(packs, kfmName.ToLowerInvariant() + ".kfm");
        // the kfm's own pack has its textures (an instrument's, Effect: FindTexturePath, filesystem.cpp:708-747), on a
        // builder that has not looked there yet
        if (archive != null && Array.IndexOf(builder.TextureArchives, archive) < 0) builder.TextureArchives = [.. builder.TextureArchives, archive];
        var m = archive == null ? null : Model(archive, entry);
        if (m == null) { Missing++; return null; }
        var root = Place(parent, m, e.Name ?? "Actor", e, (float)e.Scale, Array.Empty<string>());
        var t = new TriggerActor(this, m, e, root);
        t.PlayAnimation(e.Get("InitialSequence"));
        return t;
    }

    /// <summary>Server stand-in: the npcs of the spawn points that spawn on field creation.</summary>
    /// <remarks>
    /// The client places a FieldAddNpc at the packet's z + PacketLift, with no snap of its own (OnFieldAddNpc @0x141718cf0;
    /// GameObject::vfunc_19 stores the point, no sweep or fall for npcs), so the packet's z is the server's choice. The
    /// official server sends an npc at the ground under its spawn point, 1 unit down, not at the spawn point's z; this was
    /// checked against the official server's packets for Tria (02000001). Most spawn points sit on their block top, so
    /// they go 1 down. The stair spear guards 11000451_spear_03_Left/Right have their point 15 below the stair surface
    /// and go to 1 under it, so the ground is used upward too. 11000452_guard_crossbow_05 has its point at 4200, the top of
    /// the block one cube east, and goes to 1 under its own 4050 floor. The stand-in casts down on the server's ground
    /// (NpcGroundSpace) from GroundProbeUp above the point and uses the first hit - 1, which gives all three cases. With
    /// no hit within GroundProbeDown the point's own z is used. Entities with DisableCollision set count as ground: the
    /// official server stands npcs on such a floor, which the client's world leaves out (see FieldBuilder.BuildSteps).
    /// Fluids do not count.
    /// STILL-OPEN: what ground source the official server uses (only its result is known), why a few points stand on a
    /// surface other than the first one (a box the point starts inside, a vibrate prop passed through), and whether
    /// region spawn monsters get the same.
    /// </remarks>
    public void SpawnNpcs(Node3D parent, FieldMap map, NpcTable table, int fieldId = 0, QuestMaskTable masks = null)
    {
        foreach (var _ in SpawnNpcsSteps(parent, map, table, fieldId, masks)) { }
    }

    /// <summary>Time-sliced step iterator for <see cref="SpawnNpcs"/>, yielding once per spawned npc.</summary>
    public IEnumerable<int> SpawnNpcsSteps(Node3D parent, FieldMap map, NpcTable table, int fieldId = 0, QuestMaskTable masks = null)
    {
        if (kfmByName.Count == 0)
            foreach (var x in packs.List(NpcArchive))
                if (x.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfmByName.TryAdd(Path.GetFileNameWithoutExtension(x), x);
        var world = parent.GetWorld3D();
        foreach (var e in map.Entities)
        {
            if (!e.HasMixin("SpawnPointNPC") || !e.Bool("IsSpawnOnFieldCreate", true) || !e.Bool("IsVisible", true)) continue;
            foreach (int id in NpcIds(e))
            {
                var row = table.Find(id);
                // CQuestMaskTable::CheckNpc: a masked npc shows only within its quest stretch; a new character has no quests
                if (masks != null && !masks.CheckNpc(fieldId, id, QuestMaskTable.NoQuests)) { Masked++; break; }
                var m = row?.Kfm != null && kfmByName.TryGetValue(row.Kfm, out var ke) ? Model(NpcArchive, ke) : null;
                if (m == null) { Missing++; continue; }
                var idles = row.IdleActions.Where(a => a.StartsWith("Idle", StringComparison.OrdinalIgnoreCase)).Append("Idle_A");
                var root = Place(parent, m, $"Npc_{id}", e, row.Scale, idles, null, row.ShadowScale, GroundOffset(world, e) + PacketLift, FieldShadows.NpcKind(row));
                var body = root.GetNode<Node3D>("Body");
                Spawned.Add(new Placed { Row = row, Root = root, Body = body, Height = ModelTop(body) });
                Npcs++;
                yield return Npcs;
                break;      // one body per point (NpcCount is how many the server keeps alive there)
            }
        }
    }

    /// <summary>The server's z change for a spawn point: the first ground under it (NpcGroundSpace) - GroundBelow, or 0
    /// when the cast hits nothing.</summary>
    static float GroundOffset(World3D world, FieldEntity e)
    {
        var at = FieldBuilder.ToGodotPoint(e.Position);
        return NpcGroundSpace.Hit(world, at + Vector3.Up * GroundProbeUp, at + Vector3.Down * GroundProbeDown) is Vector3 ground
            ? ground.Y - GroundBelow - at.Y : 0;
    }

    public int Mobs;

    /// <summary>
    /// Server stand-in: monsters of the field's region spawns (MS2RegionSpawn entities). The field's mapspawntag row for the
    /// entity's SpawnPointID names tags; the npcs those tags pick (npcregionspawndata, FindSpawnResult) are drawn by weight, one
    /// per point, idle in place. Facing is the entity's Z rotation only when UseRotAsSpawnDir is set, else 0. Fields with no rows (towns) get none.
    /// </summary>
    public void SpawnMobs(Node3D parent, FieldMap map, NpcTable table, RegionSpawnTable spawns, int fieldId)
    {
        foreach (var _ in SpawnMobsSteps(parent, map, table, spawns, fieldId)) { }
    }

    /// <summary>Time-sliced step iterator for <see cref="SpawnMobs"/>, yielding once per spawned mob.</summary>
    public IEnumerable<int> SpawnMobsSteps(Node3D parent, FieldMap map, NpcTable table, RegionSpawnTable spawns, int fieldId)
    {
        if (fieldId == 0 || !spawns.HasRegions(fieldId)) yield break;
        if (kfmByName.Count == 0)
            foreach (var x in packs.List(NpcArchive))
                if (x.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) kfmByName.TryAdd(Path.GetFileNameWithoutExtension(x), x);
        foreach (var e in map.Entities)
        {
            if (!e.HasMixin("MS2RegionSpawnBase") || !int.TryParse(e.Get("SpawnPointID"), out int spawnId)) continue;
            var region = spawns.Find(fieldId, spawnId);
            if (region == null || region.Population <= 0) continue;
            var cands = spawns.Candidates(region).Where(c => table.Find(c.NpcId)?.Kfm != null).ToList();
            if (cands.Count == 0) continue;
            // the server draws by weight at runtime; the stand-in draws once per point, repeatably
            var rng = new Random(fieldId * 100003 + spawnId);
            int pick = rng.Next(cands.Sum(c => Math.Max(1, c.Weight)));
            int id = cands[^1].NpcId;
            foreach (var c in cands) { pick -= Math.Max(1, c.Weight); if (pick < 0) { id = c.NpcId; break; } }
            var row = table.Find(id);
            var m = kfmByName.TryGetValue(row.Kfm, out var ke) ? Model(NpcArchive, ke) : null;
            if (m == null) { Missing++; GD.Print($"mob {id} ({row.Kfm}): no model"); continue; }
            var idles = row.IdleActions.Where(a => a.StartsWith("Idle", StringComparison.OrdinalIgnoreCase)).Append("Idle_A");
            float yaw = e.Bool("UseRotAsSpawnDir") ? (float)e.RotationDeg.Z : 0;
            var root = Place(parent, m, $"Mob_{id}_{spawnId}", e, row.Scale, idles, yaw, row.ShadowScale, PacketLift, FieldShadows.NpcKind(row));
            var body = root.GetNode<Node3D>("Body");
            Spawned.Add(new Placed { Row = row, Root = root, Body = body, Height = ModelTop(body), Mob = true });
            Mobs++;
            yield return Mobs;
        }
    }


    /// <summary>Highest point of the model's meshes (bind pose) above the root.</summary>
    static float ModelTop(Node3D body)
    {
        float top = 0;
        foreach (var mi in body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
        {
            if (mi.Mesh == null) continue;
            var a = mi.Mesh.GetAabb();
            var xf = RelativeTo(mi, body.GetParent<Node3D>());
            for (int i = 0; i < 8; i++) top = Math.Max(top, (xf * a.GetEndpoint(i)).Y);
        }
        return top;
    }

    static Transform3D RelativeTo(Node3D n, Node3D ancestor)
    {
        var xf = Transform3D.Identity;
        for (Node p = n; p != null && p != ancestor; p = p.GetParent())
            if (p is Node3D q) xf = q.Transform * xf;
        return xf;
    }

    /// <summary>NpcList keys (npc id -> count); without an override, the flat model name carries the id (11000169_).</summary>
    public static IEnumerable<int> NpcIds(FieldEntity e)
    {
        if (e.Raw.Sets.TryGetValue("NpcList", out var sets))
            foreach (var (index, _) in sets)
                if (int.TryParse(index, out int id) && id > 0) yield return id;
        var mn = e.ModelName.TrimEnd('_');
        if (int.TryParse(mn, out int fromModel)) yield return fromModel;
    }
}
