using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;

namespace Ms2Godot.World;

/// <summary>
/// Field props whose NIF animates itself: NiTransformController on its nodes (flags, signs, wheels, the merchant cart, the portal
/// marks). FieldBuilder draws every other prop as a static MultiMesh; these are taken over (FieldBuilder.DrawsInstance) and built
/// per entity as a Skeleton3D (the NIF's nodes), skinned and rigid meshes with the field material, and an AnimationPlayer that
/// loops the controllers from the time the field is shown, as Gamebryo's time controllers run from the scene's update time.
/// </summary>
public sealed class FieldProps
{
    readonly ModelBuilder builder;
    readonly Dictionary<string, (ModelData md, KfAnimation anim)> byLlid = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What was built of each model mesh (<see cref="Mesh"/>), few per mesh: one for each tint and hold it stands with. A
    /// dictionary keyed by all of it makes the runtime compile the dictionary for that key while the field is built.</summary>
    readonly Dictionary<ModelMesh, List<BuiltMesh>> meshes = new(ReferenceEqualityComparer.Instance);
    sealed class BuiltMesh
    {
        public Color Color;
        public Hold Hold;
        public int Part;
        public ArrayMesh Mesh;
    }
    /// <summary>Where a mesh's material controllers are held: nowhere (running), at the load (a static entity), at time 0 (stopped).</summary>
    enum Hold { None, Load, Start }
    readonly Dictionary<KfAnimation, Godot.Animation> anims = new(ReferenceEqualityComparer.Instance);
    public readonly List<FieldEntity> Entities = new();
    /// <summary>The entities that receive no sun shadow (FieldBuilder.NotReceivingElsewhere).</summary>
    public readonly HashSet<FieldEntity> NotReceiving = new();
    /// <summary>The field lights that do not reach an entity, by entity (FieldBuilder.LightOffElsewhere); absent: all reach it.</summary>
    public readonly Dictionary<FieldEntity, uint> LightOff = new();
    /// <summary>The entities whose lamp the path tracer carries as a traced light (FieldBuilder.TracedEntities).</summary>
    public readonly HashSet<FieldEntity> Traced = new(ReferenceEqualityComparer.Instance);
    /// <summary>The traced lamps' lit parts by kind (FieldBuilder.TracedParts): drawn for a <see cref="Traced"/> entity, their
    /// emission is left off the paths' bounces, as in FieldBuilder.BuildFieldMesh. A skinned part is in it as the model's own
    /// mesh too, which this draws (LampPartKeys).</summary>
    public IReadOnlyDictionary<ModelMesh, int> TracedParts = new Dictionary<ModelMesh, int>();
    static readonly StringName LightOffParam = "ms2_light_off";
    static readonly StringName ReceiveParam = "ms2_receive";
    static readonly NodePath ModelPath = "Model";
    static readonly NodePath PlayerPath = "Model/AnimationPlayer";
    static readonly StringName Ctrl = "ctrl";
    public int Built, Animated, Frozen;
    float freezeAt;
    readonly Dictionary<FieldEntity, Node3D> nodes = new();
    readonly Dictionary<FieldEntity, bool> shown = new();
    readonly HashSet<FieldEntity> away = new();
    readonly HashSet<FieldEntity> clipped = new();
    // the trigger meshes a record stopped (SetStopped), and the running materials of their glow twins
    readonly HashSet<FieldEntity> stopped = new();
    readonly Dictionary<MeshInstance3D, Material> glowRunning = new();
    /// <summary>The players of the running (not frozen) nodes, and when each hidden one was hidden (<see cref="Clock"/>).</summary>
    readonly Dictionary<FieldEntity, AnimationPlayer> players = new();

    /// <summary>Stops the running players while their props cannot be seen (null: they always run).</summary>
    public OffscreenAnimation Gate;
    readonly Dictionary<FieldEntity, double> hiddenAt = new();
    readonly Dictionary<FieldEntity, List<PropMesh>> meshesOf = new();

    /// <summary>One mesh of a built prop: its node, its model mesh, and the skeleton it hangs under (whose bones are the
    /// model's, in <see cref="ModelData.Bones"/> order).</summary>
    public readonly record struct PropMesh(MeshInstance3D Node, ModelMesh Mesh, Skeleton3D Skel);

    /// <summary>The time in seconds a hidden node's controllers keep running by (a check sets its own).</summary>
    public Func<double> Clock { get; set; } = Seconds;
    static double Seconds() => Time.GetTicksUsec() / 1e6;

    public FieldProps(ModelBuilder builder) { this.builder = builder; }

    /// <summary>FieldBuilder hook: true when this model animates itself, so the entity is drawn here instead of in a MultiMesh.</summary>
    public bool TakesModel(string llid, ModelData md, KfAnimation anim)
    {
        // only animations that move a node the model has (or a rigid mesh)
        if (!SelfAnimation.MovesModel(anim, md)) return false;
        byLlid[llid] = (md, anim);
        return true;
    }

    // SupportBipedLoop: every controller of the entity's scene loops, whatever cycle its file gives it
    static KfAnimation AnimOf(FieldEntity e, KfAnimation anim) => anim.Looping != null && e.LoopsControllers ? anim.Looping : anim;

    /// <summary>Builds the taken-over entities under a Z-up parent (the field's World node convention).</summary>
    public Node3D Build()
    {
        var root = BeginBuild();
        foreach (var _ in BuildEntitySteps(root)) { }
        return root;
    }

    /// <summary>Creates the AnimatedProps parent node and prepares state for time-sliced <see cref="BuildEntitySteps"/>.</summary>
    public Node3D BeginBuild()
    {
        var root = new Node3D { Name = "AnimatedProps", Transform = FieldBuilder.ZupToYup };
        builtRoot = root;
        builtAt = Clock();
        foreach (var (player, node, md, anim) in gateWaiting)
            if (Gate != null && GodotObject.IsInstanceValid(node)) Gate.Add(player, node.GetNode<Node3D>(ModelPath), Gate.ReachOf(md, anim));
        gateWaiting.Clear();
        freezeAt = ModelBuilder.FreezeTimeNow();
        return root;
    }

    /// <summary>Time-sliced step iterator over <see cref="Entities"/>, yielding once per built prop so staged field loads
    /// can honor their per-frame budget.</summary>
    public IEnumerable<int> BuildEntitySteps(Node3D root)
    {
        foreach (var e in Entities)
        {
            var llid = e.Get("NifAsset");
            if (llid == null || !byLlid.TryGetValue(llid, out var m)) continue;
            m.anim = AnimOf(e, m.anim);
            // the entity's tint (EntityTint), or alpha 0: the NIF material's own ambient and diffuse (FieldBuilder.InstanceColor)
            var col = FieldBuilder.ColorOf(e);
            bool frozen = FieldBuilder.IsStatic(e);
            var list = new List<PropMesh>();
            var node = BuildOne(m.md, m.anim, col, e.Name ?? e.ModelName, e.CastsShadow && FieldShadows.MapObjects, !NotReceiving.Contains(e), frozen,
                                LightOff.TryGetValue(e, out var off) ? off : 0, Traced.Contains(e), list);
            meshesOf[e] = list;
            node.Transform = ModelBuilder.ToGodot(e.Transform);
            nodes[e] = node;
            if (!Drawn(e)) { Show(node, false); hiddenAt[e] = Clock(); }
            root.AddChild(node);
            Built++;
            var player = node.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            if (player.HasAnimation("ctrl"))
            {
                player.Play("ctrl");
                // a static entity is updated once when it is added (FieldBuilder.IsStatic): its nodes hold that pose. The
                // update is at the game time (EntityEnterWorld -> AddToUpdateOnce, scenegraphservice.cpp:849-850, 1495), long
                // past a clamped clip's stop, where an APP_TIME controller holds its last key (ComputeScaledTime,
                // NiTimeController.cpp:110-142; an APP_INIT one starts there): the footprint sets' grown glow planes
                // (eff_light_footprint, GitHub issue #134)
                if (frozen)
                {
                    double at = player.GetAnimation(Ctrl).LoopMode == Godot.Animation.LoopModeEnum.None && !m.anim.AppInit ? player.CurrentAnimationLength
                                                                                                         : player.CurrentAnimationPosition;
                    player.Seek(at, true); player.Pause(); Frozen++;
                }
                else { Animated++; players[e] = player; Gate?.Add(player, node.GetNode<Node3D>(ModelPath), Gate.ReachOf(m.md, m.anim)); }
            }
            if (stopped.Contains(e)) Animate(e, false);   // its record came before this build step
            yield return Built;
        }
    }

    Node3D builtRoot;
    double builtAt;

    /// <summary>
    /// An entity the field spawns after its load (the own plot boundary marks, world/PlotBoundaryMarkDraws) whose model
    /// <see cref="TakesModel"/> took (<paramref name="llid"/>, the key FieldBuilder.ScenegraphModel resolved it under): built
    /// as <see cref="Build"/> builds a placed one, under the same root, its controllers looping from the time since that build
    /// as the placed props' do (an APP_TIME controller takes the scene's time whole, NiTimeController.cpp:110-142). Null
    /// before the build or without the model; the caller frees the node, which leaves <see cref="Gate"/> with it.
    /// </summary>
    public Node3D BuildSpawned(string llid, FieldEntity e)
    {
        if (e == null || llid == null || builtRoot == null || !GodotObject.IsInstanceValid(builtRoot) || !byLlid.TryGetValue(llid, out var m)) return null;
        m.anim = AnimOf(e, m.anim);
        var list = new List<PropMesh>();
        var node = BuildOne(m.md, m.anim, FieldBuilder.ColorOf(e), e.Name ?? e.ModelName, e.CastsShadow && FieldShadows.MapObjects, true, false, 0, false,
                            list);
        meshesOf[e] = list;
        node.Transform = ModelBuilder.ToGodot(e.Transform);
        builtRoot.AddChild(node);
        var player = node.GetNode<AnimationPlayer>(PlayerPath);
        if (player.HasAnimation(Ctrl))
        {
            player.Play(Ctrl);
            double len = player.CurrentAnimationLength;
            if (len > 0) player.Seek(Math.Max(0, Clock() - builtAt) % len, true);
            Gate?.Add(player, node.GetNode<Node3D>(ModelPath), Gate.ReachOf(m.md, m.anim));
        }
        return node;
    }

    /// <summary>
    /// A placed cube (world/FieldCubes) whose model <see cref="TakesModel"/> took (<paramref name="key"/>, the key
    /// FieldBuilder.PlacedModel resolved it under): CreateCube makes the cube's entity as any scene entity
    /// (EntityWorldManager::FUN_1411ce7c0, entityworldmanager.cpp:253), so its NIF's controllers run as a placed prop's do
    /// (the Garden Party fence's swaying parts, GitHub issue #174). Built as <see cref="BuildSpawned"/> builds a spawned entity,
    /// under <paramref name="parent"/> (the cubes' Z-up root), its controllers from the time since the props' build, and kept as
    /// a placed prop's node and meshes (<see cref="NodeOf"/>, <see cref="MeshesOf"/>: world/FieldFade picks them) until
    /// <see cref="Forget"/>. A static entity (FieldBuilder.IsStatic) holds the pose <see cref="Build"/> gives one. Null without
    /// the model.
    /// </summary>
    public Node3D BuildPlaced(string key, FieldEntity e, Node3D parent, bool traced)
    {
        if (e == null || key == null || parent == null || !byLlid.TryGetValue(key, out var m)) return null;
        m.anim = AnimOf(e, m.anim);
        var list = new List<PropMesh>();
        bool frozen = FieldBuilder.IsStatic(e);
        var node = BuildOne(m.md, m.anim, FieldBuilder.ColorOf(e), e.Name ?? e.ModelName, e.CastsShadow && FieldShadows.MapObjects, true, frozen, 0, traced, list);
        node.Transform = ModelBuilder.ToGodot(e.Transform);
        parent.AddChild(node);
        nodes[e] = node;
        meshesOf[e] = list;
        var player = node.GetNode<AnimationPlayer>(PlayerPath);
        if (player.HasAnimation(Ctrl))
        {
            player.Play(Ctrl);
            if (frozen)
            {
                double at = player.GetAnimation(Ctrl).LoopMode == Godot.Animation.LoopModeEnum.None && !m.anim.AppInit ? player.CurrentAnimationLength
                                                                                                     : player.CurrentAnimationPosition;
                player.Seek(at, true); player.Pause();
            }
            else
            {
                double len = player.CurrentAnimationLength;
                if (len > 0) player.Seek(Math.Max(0, Clock() - builtAt) % len, true);
                players[e] = player;
                // the field's own cubes are placed before the props' build, which sets the gate: they join it there
                if (Gate != null) Gate.Add(player, node.GetNode<Node3D>(ModelPath), Gate.ReachOf(m.md, m.anim));
                else gateWaiting.Add((player, node, m.md, m.anim));
            }
        }
        return node;
    }

    // the placed cubes' players built before the gate was set (BuildPlaced), added to it by Build
    readonly List<(AnimationPlayer player, Node3D node, ModelData md, KfAnimation anim)> gateWaiting = new();

    /// <summary>A placed cube's entity leaves (world/FieldCubes removes it and frees its node): its node, meshes, player,
    /// gate registration and shown state are dropped immediately.</summary>
    public void Forget(FieldEntity e)
    {
        if (e == null) return;
        if (nodes.Remove(e, out var node) && gateWaiting.Count > 0)
            for (int i = gateWaiting.Count - 1; i >= 0; i--)
                if (ReferenceEquals(gateWaiting[i].node, node)) gateWaiting.RemoveAt(i);
        meshesOf.Remove(e);
        if (players.Remove(e, out var player)) Gate?.Remove(player);
        shown.Remove(e);
        away.Remove(e);
        clipped.Remove(e);
        hiddenAt.Remove(e);
        stopped.Remove(e);
    }

    /// <summary>
    /// A mesh record starts or stops the entity's own animations (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:643-686):
    /// its controllers go to time 0, then run from there or stand there. A stopped entity's player is paused and out of
    /// <see cref="Gate"/>, so it costs nothing per frame, and its meshes draw with their material controllers held at 0. Kept
    /// until <see cref="BuildEntitySteps"/> makes the node when that comes later.
    /// </summary>
    public void SetStopped(FieldEntity e, bool stop)
    {
        if (e == null) return;
        bool was = !stopped.Add(e);
        if (!stop) stopped.Remove(e);
        if (stop && was) return;
        Animate(e, !stop);
    }

    void Animate(FieldEntity e, bool run)
    {
        if (NodeOf(e) is not { } node || e.Get("NifAsset") is not { } llid || !byLlid.TryGetValue(llid, out var m)) return;
        m.anim = AnimOf(e, m.anim);
        if (players.TryGetValue(e, out var player) && GodotObject.IsInstanceValid(player))
        {
            Gate?.Remove(player);
            player.ProcessMode = Node.ProcessModeEnum.Inherit;   // the gate may have stopped it
            player.Play(Ctrl);
            player.Seek(0, true);
            if (!run) player.Pause();
            else Gate?.Add(player, node.GetNode<Node3D>(ModelPath), Gate.ReachOf(m.md, m.anim));
            if (hiddenAt.ContainsKey(e)) hiddenAt[e] = Clock();
        }
        var col = FieldBuilder.ColorOf(e);
        bool traced = Traced.Contains(e);
        var list = MeshesOf(e);
        for (int mi = 0; mi < list.Count; mi++)
        {
            var pm = list[mi];
            if (!pm.Mesh.HasOwnControllers || !GodotObject.IsInstanceValid(pm.Node)) continue;
            pm.Node.Mesh = Mesh(m.md, mi, col, run ? Hold.None : Hold.Start, traced && TracedParts.TryGetValue(pm.Mesh, out int part) ? part : 0);
            if (ModelBuilder.GlowTwinOf(pm.Node) is not { } glow) continue;
            if (run) { if (glowRunning.Remove(glow, out var own)) glow.MaterialOverride = own; }
            else if (!glowRunning.ContainsKey(glow) && glow.MaterialOverride is ShaderMaterial now)
            {
                glowRunning[glow] = now;
                glow.MaterialOverride = ModelBuilder.StoppedCopy(now, pm.Mesh);
            }
        }
    }

    /// <summary>
    /// Shows or hides the entity's node (world/FieldInteractDraws: an interact mesh's own model or its reactable twin, by its
    /// NifAsset). Kept until <see cref="Build"/> makes the node when that comes later. A hidden node is not processed either
    /// (its player does not advance), and shown again its controllers are advanced by the time it was hidden, so they are
    /// where the scene's time puts them: the client's swap sets NifAsset (CInteractMeshObject::FUN_1413ff690,
    /// interactobject.cpp:909-916) and the scene graph service attaches a fresh clone of the asset, whose controllers have
    /// never been updated (NiTimeController::CopyMembers, NiTimeController.cpp:483-485). Their first update is then at the
    /// game time clock (ms2scenegraphservice.cpp:304-306): an APP_TIME controller takes that time whole and an APP_INIT one
    /// starts at 0 (ComputeScaledTime, NiTimeController.cpp:110-142). Every interact mesh model drawn here is APP_TIME on
    /// both data sets. One <see cref="AnimationPlayer.Advance"/> per swap, nothing per frame while hidden.
    /// </summary>
    public void SetShown(FieldEntity e, bool show)
    {
        if (e == null) return;
        bool was = Drawn(e);
        shown[e] = show;
        Apply(e, was);
    }

    /// <summary>
    /// A map weapon cube drawn here is away (picked up, world/FieldCubes.ShowMap) or back: its node is hidden while away, as
    /// the static path folds its MultiMesh rows. Kept apart from <see cref="SetShown"/>, so a trigger's hide and the cube's
    /// away compose (drawn = shown and not away). The client's away turns the cube's instance off
    /// (CubeMapInformationService FUN_1410caf20 to FUN_1410c9db0, cubemapinformationservice_3.cpp:3135-3160, :3639-3676).
    /// </summary>
    public void SetAway(FieldEntity e, bool isAway)
    {
        if (e == null) return;
        bool was = Drawn(e);
        if (isAway ? !away.Add(e) : !away.Remove(e)) return;
        Apply(e, was);
    }

    /// <summary>A prop out of its range from the camera (world/FieldClip) or back in it: hidden beside <see cref="SetShown"/> and
    /// <see cref="SetAway"/>, and advanced by the time it was hidden.</summary>
    public void SetClipped(FieldEntity e, bool isClipped)
    {
        if (e == null) return;
        bool was = Drawn(e);
        if (isClipped ? !clipped.Add(e) : !clipped.Remove(e)) return;
        Apply(e, was);
    }

    // shows or hides the built node for its drawn state; shown again, its player advances by the time it was hidden
    void Apply(FieldEntity e, bool was)
    {
        if (!nodes.TryGetValue(e, out var node) || !GodotObject.IsInstanceValid(node)) return;
        bool now = Drawn(e);
        Show(node, now);
        if (now == was) return;
        if (!now) hiddenAt[e] = Clock();
        else if (hiddenAt.Remove(e, out double at) && !stopped.Contains(e) && players.TryGetValue(e, out var player) && GodotObject.IsInstanceValid(player))
            player.Advance(Math.Max(0, Clock() - at));
    }

    /// <summary>Whether the entity's node is shown (as set, or as built: shown).</summary>
    public bool Shown(FieldEntity e) => e == null || !shown.TryGetValue(e, out bool s) || s;
    /// <summary>Whether the entity's node is drawn: <see cref="Shown"/>, not away (<see cref="SetAway"/>) and
    /// not out of its range (<see cref="SetClipped"/>).</summary>
    public bool Drawn(FieldEntity e) => Shown(e) && (e == null || !away.Contains(e) && !clipped.Contains(e));

    /// <summary>Updates shadow casting on all built animated/spawned/placed props when the shadow level changes live.</summary>
    public void ApplyShadowLevel(bool mapObjects)
    {
        foreach (var (e, list) in meshesOf)
        {
            bool entityCasts = mapObjects && e.CastsShadow;
            for (int i = 0; i < list.Count; i++)
            {
                var pm = list[i];
                if (pm.Node == null || !GodotObject.IsInstanceValid(pm.Node)) continue;
                bool casts = entityCasts && !pm.Mesh.NoShadow && !pm.Mesh.Shimmer;
                pm.Node.CastShadow = casts ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            }
        }
    }

    /// <summary>The entity's meshes once built, else none (world/FieldFade picks and fades them).</summary>
    public IReadOnlyList<PropMesh> MeshesOf(FieldEntity e) => e != null && meshesOf.TryGetValue(e, out var l) ? l : Array.Empty<PropMesh>();

    /// <summary>The entity's node once built, else null.</summary>
    public Node3D NodeOf(FieldEntity e) => e != null && nodes.TryGetValue(e, out var n) && GodotObject.IsInstanceValid(n) ? n : null;

    static void Show(Node3D node, bool show)
    {
        node.Visible = show;
        node.ProcessMode = show ? Node.ProcessModeEnum.Inherit : Node.ProcessModeEnum.Disabled;
    }

    /// <param name="casts">The entity casts the sun's shadow: FieldEntity.CastsShadow at the map-object shadow level. The client
    /// sends these entities through the same SceneGraphAdded path as every placed entity (FUN_141567000 then FUN_141bbd490,
    /// worldservice_1.cpp:3637-3638), whose SetShadowCaster also skips "NoShadow"-tagged subtrees (ModelMesh.NoShadow).</param>
    /// <param name="receives">The entity takes the sun's shadow (ShadowReceivers); else every mesh's ms2_receive is 0, as in
    /// FieldBuilder.</param>
    /// <param name="lightOff">The field lights that do not reach the entity (FieldLightSet.Unlit), as each mesh's ms2_light_off.</param>
    /// <param name="traced">The path tracer carries the entity's lamp (<see cref="Traced"/>).</param>
    /// <param name="built">Each mesh made, in model order.</param>
    Node3D BuildOne(ModelData md, KfAnimation kf, Color col, string name, bool casts, bool receives, bool frozen, uint lightOff, bool traced, List<PropMesh> built)
    {
        var root = new Node3D { Name = name.ValidateNodeName() };
        var model = new Node3D { Name = "Model", Transform = ModelBuilder.ToGodot(md.RootLocal) };
        root.AddChild(model);
        var skel = new Skeleton3D { Name = ModelBuilder.SkeletonName };
        model.AddChild(skel);
        ModelBuilder.AddBones(skel, md);
        ModelBuilder.SetRests(skel, md);
        var meshPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int mi = 0; mi < md.Meshes.Count; mi++)
        {
            var m = md.Meshes[mi];
            var inst = new MeshInstance3D { Name = $"m{mi}", Mesh = Mesh(md, mi, col, frozen ? Hold.Load : Hold.None, traced && TracedParts.TryGetValue(md.Meshes[mi], out int part) ? part : 0) };
            if (!casts || m.NoShadow || m.Shimmer) inst.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            // a shimmer mesh (its field_lit SHIMMER form) draws only on the shimmer layer, as the scene's offset, never as colour
            if (m.Shimmer) { inst.Layers = Field.ShimmerLayer; ShimmerPass.Watch(inst, inst.GetAabb()); }
            else inst.Layers |= Field.KeyLit(m);
            if (!receives) inst.SetInstanceShaderParameter(ReceiveParam, 0f);
            if (lightOff != 0) inst.SetInstanceShaderParameter(LightOffParam, (float)lightOff);
            var skin = m.Skinned ? ModelBuilder.SkinOf(md, m) : null;
            if (m.Skinned)
            {
                skel.AddChild(inst);
                inst.Skin = skin;
                inst.Skeleton = "..";
            }
            else if (m.ParentBone >= 0)
            {
                var att = new BoneAttachment3D { Name = $"a{mi}", BoneName = md.Bones[m.ParentBone].SkeletonName };
                skel.AddChild(att);
                inst.Transform = ModelBuilder.ToGodot(m.Local);
                att.AddChild(inst);
                meshPaths.TryAdd(m.Name ?? "", $"{ModelBuilder.SkeletonName}/a{mi}/m{mi}");
            }
            else
            {
                inst.Transform = ModelBuilder.ToGodot(m.Local);
                skel.AddChild(inst);
                meshPaths.TryAdd(m.Name ?? "", $"{ModelBuilder.SkeletonName}/m{mi}");
            }
            builder.AddGlowTwin(inst, m, m.Skinned ? skin : null, frozen ? freezeAt : -1f);
            built.Add(new PropMesh(inst, m, skel));
        }
        var player = new AnimationPlayer { Name = "AnimationPlayer" };
        model.AddChild(player);
        player.RootNode = "..";
        var lib = new AnimationLibrary();
        var a = Anim(md, kf, meshPaths);
        if (a != null) lib.AddAnimation("ctrl", a);
        player.AddAnimationLibrary("", lib);
        return root;
    }

    Godot.Animation Anim(ModelData md, KfAnimation kf, Dictionary<string, string> meshPaths)
    {
        if (anims.TryGetValue(kf, out var a)) return a;
        a = ClipCache.Build(kf, md);
        // controllers on rigid meshes: node tracks on the mesh instance (its transform relative to the parent node)
        int nfr = Math.Max(2, (int)Math.Round(kf.Duration * 30) + 1);
        foreach (var (target, ch) in kf.Channels)
        {
            if (md.BoneIndex(target) >= 0 || !meshPaths.TryGetValue(target, out var path)) continue;
            var np = new NodePath(path);
            if (ch.T != null) { int tr = a.AddTrack(Godot.Animation.TrackType.Position3D); a.TrackSetPath(tr, np); for (int f = 0; f < nfr; f++) { double t = kf.Duration * f / (nfr - 1); var v = ch.T(t); a.PositionTrackInsertKey(tr, t, new Vector3((float)v.X, (float)v.Y, (float)v.Z)); } }
            if (ch.R != null)
            {
                int tr = a.AddTrack(Godot.Animation.TrackType.Rotation3D); a.TrackSetPath(tr, np);
                Quaternion? prev = null;
                for (int f = 0; f < nfr; f++)
                {
                    double t = kf.Duration * f / (nfr - 1); var r = ch.R(t);
                    var q = new Quaternion((float)r.X, (float)r.Y, (float)r.Z, (float)r.W).Normalized();
                    if (prev is Quaternion p && p.Dot(q) < 0) q = -q;
                    prev = q;
                    a.RotationTrackInsertKey(tr, t, q);
                }
            }
            if (ch.S != null) { int tr = a.AddTrack(Godot.Animation.TrackType.Scale3D); a.TrackSetPath(tr, np); for (int f = 0; f < nfr; f++) { double t = kf.Duration * f / (nfr - 1); float s = (float)ch.S(t); a.ScaleTrackInsertKey(tr, t, new Vector3(s, s, s)); } }
        }
        if (a.GetTrackCount() == 0) a = null;
        return anims[kf] = a;
    }

    /// <summary>The field mesh with the entity's material colour as the vertex COLOR (field_lit reads the material from COLOR);
    /// <paramref name="part"/> a traced lamp's lit part kind (<see cref="TracedParts"/>), else 0.</summary>
    ArrayMesh Mesh(ModelData md, int mi, Color col, Hold hold, int part)
    {
        var m = md.Meshes[mi];
        if (hold == Hold.Load && !m.AnimatesMaterial) hold = Hold.None;
        if (!meshes.TryGetValue(m, out var built)) meshes[m] = built = new();
        foreach (var b in built)
            if (b.Hold == hold && b.Part == part && b.Color == col) return b.Mesh;
        var mesh = builder.BuildMesh(m, skin: m.Skinned, instanceColor: true, fieldColor: col);
        if (hold == Hold.Load) ModelBuilder.Freeze(mesh, freezeAt);
        else if (hold == Hold.Start) ModelBuilder.SetStopped(mesh.SurfaceGetMaterial(0) as ShaderMaterial, m, true);
        if (part != 0)
            for (var sm = mesh.SurfaceGetMaterial(0) as ShaderMaterial; sm != null; sm = sm.NextPass as ShaderMaterial)
                sm.SetShaderParameter(ShaderParam.RtLampPart, part);
        built.Add(new BuiltMesh { Color = col, Hold = hold, Part = part, Mesh = mesh });
        return mesh;
    }
}
