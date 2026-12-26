using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The drawn side of the field's interact objects (WorldService m_678, <see cref="LiveInteractObjects"/>): what a state change
/// does to the object's entity (CInteractMeshObject::vfunc_3, @0x1413fef20, interactobject.cpp:781-819, decided by
/// <see cref="LiveInteractObjects.MeshDraw"/>) and its state effect (CInteractObject::UpdateStateEffect, :627-634, decided by
/// <see cref="LiveInteractObjects.StateEffect"/>).
/// <list type="bullet">
/// <item>IsVisible (0xa0b6b179): an MS2InteractMesh's drawn instances (FieldBuilder.InteractMeshDraws) or an MS2InteractActor's
/// actor (FieldNpcs.InteractActors) shown or hidden at once.</item>
/// <item>The asset (FUN_1413ff690, :909-921): an MS2InteractMesh's NifAsset is set to it (<see cref="LiveInteractObjects.ApplyMeshAsset"/>);
/// where the row's reactable model differs, its instances (FieldBuilder.InteractReactableDraws, hidden from the load) draw in
/// place of the entity's own while NifAsset is asset B, under the same IsVisible. An MS2InteractActor plays the sequence (Unk_AnimSvc::PlayAnimation, 1.0f, false);
/// the same name again leaves it where it is, as the trigger actors' does. A watch tower (CInteractWatchTowerObject) applies it
/// only while the player is near (<see cref="LiveInteractObjects.WatchTowerAsset"/>) and never sets IsVisible or the box.</item>
/// <item>SetCollision (:925-931): MakeNxBoxController (:848-889) makes one static box of the row's ShapeDimension at the object's
/// position, its bottom at the position's z, turned by the rotation's z, its shapes in group 0 (layer 1 here); ReleaseActor
/// (:892-906) removes it. A second make while the box is up does nothing.</item>
/// <item>The state effect: a kept effect at the object's position + 1 z with its rotation and scale 1 (FUN_1411a49c0, object
/// kind 0), removed at once (FUN_1411a6060) before another shows or when it clears.</item>
/// </list>
/// The objects registered before the draws are bound (the field load's attach) are applied in <see cref="Bind"/>.
/// Nothing runs per frame.
/// <item>The NIF collision follows NifAsset (FieldBuilder.InteractCollider: the scene graph swap takes the entity's PhysX prop
/// out and makes asset B's).</item>
/// <item>A model that animates itself is a world/FieldProps node (<see cref="UseProps"/>): the entity's own, or its reactable
/// model's twin (FieldBuilder.ReactableElsewhere); the node is shown and hidden as the instances are.</item>
/// <item>A spawned MS2InteractActor (InteractObject mode 9: the field chests) gets its entity and actor at its first state
/// (<see cref="Spawn"/>), drawn under the field's actors (<see cref="SpawnWith"/>); its remove frees them.</item>
/// Data census: 0 of 2,649 reactable MS2InteractMesh entities across 1,927 KMS xblocks and 0 of 2,531 across 1,869 GMS2
/// xblocks carry the EffectMesh mixin required by <see cref="FieldEntity.PlaysAsEffect"/>, so no reactable interact mesh plays
/// as an effect in KMS or GMS2 data.
/// <item>A scene graph swap drops the entity's BGTransparencyMgr fade, as the client's does: the NifAsset change replaces the
/// asset (SceneGraphService::ReplaceAsset -> RemoveEntityFromAssetData -> UnsetSceneGraph @0x142005300, SceneGraphService.cpp:2134,
/// :2530), whose SceneGraphRemoved message reaches WorldService::FUN_141bc0290 @0x141bc0290 (worldservice_1.cpp:3688), which
/// calls BGTransparencyMgr::EraseEntity @0x140a0d450: the elements are deleted without a restore, and the next 300 ms test
/// fades the new model again (<see cref="SetVisible"/>, <see cref="FieldFade.Release"/>).</item>
/// <item>A spawned MS2InteractMesh (InteractObject mode 9 with "urn:gamebryo-scenegraph:" assets: the billboards the
/// InstallBillBoard items place) is drawn from its two scene graph models (<see cref="SpawnMesh"/>).</item>
/// EnableHighlight / DisableDynamicUpdate (the scene graph's update list) have no draw effect.
/// <item>The outline (<see cref="Highlight"/>): the action key's pick in range gets the entity's highlight.</item>
/// </summary>
public sealed class FieldInteractDraws
{
    readonly Dictionary<FieldEntity, (int Id, TriggerFade.Target Target)> meshes = new();
    readonly Dictionary<FieldEntity, (int Id, TriggerFade.Target Target)> reactables = new();   // asset B's instances
    FieldProps props;
    readonly HashSet<FieldEntity> outlineProps = new();                                         // no-state interact objects drawn by FieldProps
    readonly HashSet<FieldEntity> ownProps = new();                                             // own model drawn by FieldProps
    IReadOnlyDictionary<FieldEntity, FieldEntity> reactableProps = new Dictionary<FieldEntity, FieldEntity>();   // asset B's FieldProps twin
    readonly Dictionary<LiveInteractObject, StaticBody3D> boxes = new();
    readonly IReadOnlyDictionary<FieldEntity, FieldBuilder.InteractCollider> swapColliders;
    readonly Dictionary<LiveInteractObject, int> effectHandles = new();   // m_nEffect, the state effect
    readonly Dictionary<LiveInteractObject, int> particles = new();       // m_nParticle, the success effect
    readonly Node3D colliders;
    IReadOnlyDictionary<FieldEntity, FieldNpcs.TriggerActor> actors = new Dictionary<FieldEntity, FieldNpcs.TriggerActor>();
    LiveInteractObjects model;
    IRegionSkillEffects effects;
    FieldNpcs spawner;
    Node3D spawnParent;
    FieldBuilder meshBuilder;
    readonly Dictionary<LiveInteractObject, FieldNpcs.TriggerActor> spawnedActors = new();   // the mode 9 actor objects
    readonly Dictionary<LiveInteractObject, (Node3D NodeA, Node3D NodeB)> spawnedMeshes = new();   // the mode 9 mesh objects (e.g. billboards)
    readonly Dictionary<LiveInteractObject, (string Ani, Node3D Node, bool Active)> reactAniMeshes = new();   // extra mesh assets set by PlayReactAni
    readonly Dictionary<ModelMesh, (Mesh Mesh, Material Glow)> spawnedMeshCache = new();
    readonly Dictionary<LiveInteractObject, List<Node>> outlined = new();   // the highlighted objects' outline copies
    readonly Dictionary<int, List<Node>> outlinedCubes = new();             // the highlighted map weapon cubes' (cell key)
    readonly Dictionary<string, List<Node>> outlinedBanners = new(StringComparer.Ordinal);   // the highlighted ugc banners' (entity id)
    readonly Dictionary<string, List<Node>> outlinedLifts = new(StringComparer.Ordinal);     // the highlighted field lifts' (lift name)
    readonly Dictionary<int, List<Node>> outlinedPlaced = new();            // the highlighted placed function cubes' (cell key)
    readonly Dictionary<int, List<Node>> outlinedReactors = new();          // the highlighted reactors' (object id)
    readonly List<Node> playerOutline = new();                              // the local player's, in black
    readonly HashSet<MeshInstance3D> ownMarked = new();                     // the own avatar's meshes with an outline of their own (a part being edited)
    static readonly StandardMaterial3D[] flatInks = new StandardMaterial3D[3];
    static Shader outlineMaskShader, outlineMaskBakedShader;
    static readonly ShaderMaterial[] maskInks = new ShaderMaterial[3], maskInksBaked = new ShaderMaterial[3];
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshInstance3D, BakedPlayer> bakedTwinOwners = new();

    /// <summary>The outline mask (texture 10); null: no outline is drawn.</summary>
    public OutlinePass Outline { get; set; }
    /// <summary>Where the instances' outline copies go: the node the field's MultiMeshes are under (FieldBuilder.Visuals).</summary>
    public Node3D OutlineParent { get; set; }
    /// <summary>The local player's node, whose meshes the outline mask draws in black.</summary>
    public Func<Node> Player { get; set; }
    /// <summary>A map cube's instances (FieldBuilder.MapCube.Draws) by cell key; null for none.</summary>
    public Func<int, IReadOnlyList<(MultiMesh Mm, int Index, Transform3D Xf)>> CubeDraws { get; set; }
    /// <summary>A map cube's entity (FieldBuilder.MapCube.Entity) by cell key, for a cube drawn as an animated prop; null for none.</summary>
    public Func<int, FieldEntity> CubeEntity { get; set; }
    /// <summary>A ugc banner entity's drawn instances (world/FieldBannerDraws.DrawsOf) by entity id; null for none.</summary>
    public Func<string, IReadOnlyList<(MultiMesh Mm, int Index, Transform3D Xf)>> BannerDraws { get; set; }
    /// <summary>A field lift's drawn instances (world/FieldLiftables.DrawsOf) by lift name; null for none.</summary>
    public Func<string, IReadOnlyList<(MultiMesh Mm, int Index, Transform3D Xf)>> LiftDraws { get; set; }
    /// <summary>A field lift's entity when world/FieldProps draws it (world/FieldLiftables.PropEntityOf) by lift name; null for none.</summary>
    public Func<string, FieldEntity> LiftEntity { get; set; }
    /// <summary>The cell key of the placed cube a lift is bound to (LiftableObjects.Lift.CubeKey) by lift name; null for a field lift.</summary>
    public Func<string, int?> LiftCube { get; set; }
    /// <summary>A placed cube's node (world/FieldCubes.NodeAt: its copies, its props model or its actor) by cell key; null for none.</summary>
    public Func<int, Node3D> PlacedNode { get; set; }
    /// <summary>A reactor's model root (game/net/ReactorLayer.RootOf) by object id; null for none.</summary>
    public Func<int, Node3D> ReactorNode { get; set; }
    /// <summary>The drawn instances of the interact objects that have no state draws (FieldBuilder.InteractOutlineDraws: telescopes,
    /// UI objects, ranking boards, guild posters), which only the highlight outlines.</summary>
    public IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index, Transform3D Xf)>> OutlineOnlyDraws { get; set; }

    /// <summary>The outline copies drawn now (the player's included); none while nothing is highlighted.</summary>
    public int OutlineCopies
    {
        get
        {
            int n = playerOutline.Count;
            foreach (var l in outlined.Values) n += l.Count;
            foreach (var l in outlinedCubes.Values) n += l.Count;
            foreach (var l in outlinedBanners.Values) n += l.Count;
            foreach (var l in outlinedLifts.Values) n += l.Count;
            foreach (var l in outlinedPlaced.Values) n += l.Count;
            foreach (var l in outlinedReactors.Values) n += l.Count;
            return n;
        }
    }

    /// <summary>The node that shows and hides the meshes' instances, in the tree with the field.</summary>
    public readonly TriggerFade Fader = new() { Name = "InteractFade" };

    public int Meshes => meshes.Count;
    public int Reactables => reactables.Count;
    public int Boxes => boxes.Count;
    /// <summary>The spawned objects' actors drawn now.</summary>
    public int SpawnedActors => spawnedActors.Count;
    /// <summary>The spawned mesh objects (e.g. field billboards) drawn now.</summary>
    public int SpawnedMeshes => spawnedMeshes.Count;

    /// <summary>The field's BGTransparencyMgr: a swap or a hide drops the entity's fade there before its draws switch, so a
    /// fade ending later does not put back a draw the state took away.</summary>
    public FieldFade Fade { get; set; }

    /// <param name="reactableDraws">FieldBuilder.InteractReactableDraws: hidden here until an object's NifAsset is asset B.</param>
    /// <param name="interactColliders">FieldBuilder.InteractColliders: the NIF collision that follows the object's NifAsset.</param>
    public FieldInteractDraws(IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> meshDraws, Node3D colliders,
                              IReadOnlyDictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> reactableDraws = null,
                              IReadOnlyDictionary<FieldEntity, FieldBuilder.InteractCollider> interactColliders = null)
    {
        this.colliders = colliders;
        swapColliders = interactColliders ?? new Dictionary<FieldEntity, FieldBuilder.InteractCollider>();
        int id = 0;
        foreach (var (e, draws) in meshDraws)
        {
            if (draws.Count == 0) continue;
            var t = new TriggerFade.Target();
            foreach (var (mm, i) in draws) t.All.Add((mm, i, InstanceRows.Transform(mm, i)));
            meshes[e] = (id++, t);
        }
        if (reactableDraws == null) return;
        foreach (var (e, draws) in reactableDraws)
        {
            if (draws.Count == 0) continue;
            var t = new TriggerFade.Target();
            foreach (var (mm, i) in draws) t.All.Add((mm, i, InstanceRows.Transform(mm, i)));
            TriggerFade.Switch(t, false);
            reactables[e] = (id++, t);
        }
    }

    /// <summary>
    /// The interact meshes world/FieldProps draws (the models that animate themselves): an entity whose own model is one of
    /// <paramref name="drawnByProps"/>, and the twin FieldBuilder.ReactableElsewhere made for an animated reactable model,
    /// hidden here from the load. Their nodes switch as the instances do; FieldProps keeps the switch until it builds them.
    /// Call before <see cref="Bind(LiveInteractObjects, IReadOnlyDictionary{FieldEntity, FieldNpcs.TriggerActor})"/>.
    /// </summary>
    public void UseProps(FieldProps fieldProps, IEnumerable<FieldEntity> drawnByProps, IReadOnlyDictionary<FieldEntity, FieldEntity> reactableTwins)
    {
        props = fieldProps;
        if (props == null) return;
        foreach (var e in drawnByProps)
        {
            if (e.HasMixin("MS2InteractMesh")) ownProps.Add(e);
            else if (FieldBuilder.OutlineOnlyInteract(e)) outlineProps.Add(e);
        }
        reactableProps = reactableTwins ?? reactableProps;
        foreach (var twin in reactableProps.Values) props.SetShown(twin, false);
    }

    /// <summary>Where the spawned objects' actors and meshes are made and drawn. Call before
    /// <see cref="Bind(LiveInteractObjects, IReadOnlyDictionary{FieldEntity, FieldNpcs.TriggerActor})"/>, which applies the
    /// objects added while the field loaded.</summary>
    public void SpawnWith(FieldNpcs npcs, Node3D parent, FieldBuilder builder = null)
    {
        spawner = npcs;
        spawnParent = parent;
        meshBuilder = builder;
    }

    /// <summary>The effects go through the field's effect service (as the trigger objects' do).</summary>
    public void Bind(IRegionSkillEffects service) => effects = service;

    /// <summary>The session's objects and the field's interact actors: every object registered so far is applied; the session
    /// then calls <see cref="Apply"/> for each state change.</summary>
    public void Bind(LiveInteractObjects objects, IReadOnlyDictionary<FieldEntity, FieldNpcs.TriggerActor> interactActors)
    {
        model = objects;
        actors = interactActors ?? actors;
        if (model == null) return;
        for (int i = 0; i < model.All.Count; i++) Apply(model.All[i]);
    }

    /// <summary>The field leaves: no more state changes come in, and the kept effects go.</summary>
    public void Detach()
    {
        if (effects != null)
        {
            foreach (var h in effectHandles.Values) if (h != 0) effects.FadeOut(h, 0);
            foreach (var h in particles.Values) if (h != 0) effects.FadeOut(h, 0);
            if (reactionHandle != 0) effects.FadeOut(reactionHandle, 0);
        }
        reactionHandle = 0;
        effectHandles.Clear();
        particles.Clear();
        foreach (var a in spawnedActors.Values) if (GodotObject.IsInstanceValid(a.Root)) a.Root.QueueFree();
        spawnedActors.Clear();
        foreach (var (na, nb) in spawnedMeshes.Values)
        {
            if (na != null && GodotObject.IsInstanceValid(na)) na.QueueFree();
            if (nb != null && GodotObject.IsInstanceValid(nb)) nb.QueueFree();
        }
        spawnedMeshes.Clear();
        spawnedMeshCache.Clear();
        foreach (var ra in reactAniMeshes.Values)
            if (ra.Node != null && GodotObject.IsInstanceValid(ra.Node)) ra.Node.QueueFree();
        reactAniMeshes.Clear();
        foreach (var l in outlined.Values) Free(l);
        outlined.Clear();
        foreach (var l in outlinedCubes.Values) Free(l);
        outlinedCubes.Clear();
        foreach (var l in outlinedBanners.Values) Free(l);
        outlinedBanners.Clear();
        foreach (var l in outlinedLifts.Values) Free(l);
        foreach (var l in outlinedPlaced.Values) Free(l);
        outlinedPlaced.Clear();
        foreach (var l in outlinedReactors.Values) Free(l);
        outlinedReactors.Clear();
        outlinedLifts.Clear();
        ownMarked.Clear();
        UpdateOutline();
        model = null;
    }

    /// <summary>Whether the entity's instances or prop nodes are drawn, its own or its reactable model's (null: it has none here).</summary>
    public bool? Shown(FieldEntity e)
    {
        bool? a = ShownOwn(e), b = ShownReactable(e);
        return a == null && b == null ? null : a == true || b == true;
    }

    /// <summary>Whether the entity's own model is drawn, its instances or its FieldProps node (null: it has none here).</summary>
    public bool? ShownOwn(FieldEntity e) =>
        e == null ? null : meshes.TryGetValue(e, out var t) ? t.Target.Shown : ownProps.Contains(e) ? props.Shown(e) : null;

    /// <summary>Whether the entity's reactable model is drawn, its instances or its FieldProps twin (null: it has none here).</summary>
    public bool? ShownReactable(FieldEntity e) =>
        e == null ? null : reactables.TryGetValue(e, out var r) ? r.Target.Shown
                         : props != null && reactableProps.TryGetValue(e, out var twin) ? props.Shown(twin) : null;

    /// <summary>The FieldProps twin drawing the entity's reactable model, or null.</summary>
    public FieldEntity ReactableProp(FieldEntity e) => e != null && props != null && reactableProps.TryGetValue(e, out var twin) ? twin : null;

    /// <summary>Whether the object's entity is drawn: its mesh instances, spawned mesh, react-ani mesh, or its actor (null: neither is drawn here).</summary>
    public bool? Drawn(LiveInteractObject o) =>
        o?.Entity == null ? null
        : reactAniMeshes.TryGetValue(o, out var ra) && ra.Active && GodotObject.IsInstanceValid(ra.Node) ? ra.Node.Visible
        : Shown(o.Entity) ?? (spawnedMeshes.TryGetValue(o, out var sm)
            ? (sm.NodeA?.Visible == true || sm.NodeB?.Visible == true) : ActorOf(o, out var a) ? a.Visible : null);

    /// <summary>The object's actor: a placed interact actor of its entity, or the actor its add made; null when it has none.</summary>
    public FieldNpcs.TriggerActor Actor(LiveInteractObject o) => ActorOf(o, out var a) ? a : null;

    bool ActorOf(LiveInteractObject o, out FieldNpcs.TriggerActor a)
    {
        a = null;
        return o?.Entity != null && (actors.TryGetValue(o.Entity, out a) || spawnedActors.TryGetValue(o, out a));
    }

    /// <summary>The object's box, or null.</summary>
    public StaticBody3D Box(LiveInteractObject o) => o != null && boxes.TryGetValue(o, out var b) ? b : null;

    /// <summary>One object's state, as the client's vfunc_3 does it (see the class summary).</summary>
    public void Apply(LiveInteractObject o)
    {
        if (model == null || o == null) return;
        bool spawnedNow = o.Spawned && o.Entity == null;
        if (spawnedNow) Spawn(o);
        if (LiveInteractObjects.MeshDraw(o, out bool visible, out string asset, out int collision))
        {
            if (asset != null) DeactivateReactAniMesh(o);
            LiveInteractObjects.ApplyMeshAsset(o, asset);   // vfunc_3 sets IsVisible, then the asset: one draw switch here
            SetVisible(o, visible);
            SwapCollision(o);
            if (asset != null && o.AssetType == 2 && ActorOf(o, out var actor))
                actor.PlayAnimation(asset);
            if (collision > 0) MakeBox(o);
            else if (collision == 0) ReleaseBox(o);
        }
        else if (LiveInteractObjects.WatchTowerAsset(o) is { } towerAsset && o.Entity != null)
        {
            if (o.AssetType == 2 && ActorOf(o, out var tower)) tower.PlayAnimation(towerAsset);
            else if (o.AssetType == 1)
            {
                // the tower's FUN_1413ff690 alone: the entity keeps the load's IsVisible
                DeactivateReactAniMesh(o);
                LiveInteractObjects.ApplyMeshAsset(o, towerAsset);
                SetVisible(o, o.Entity.Bool("IsVisible", true));
                SwapCollision(o);
            }
        }
        if (spawnedNow && o.Entity != null && outlined.TryGetValue(o, out var cur) && cur.Count == 0) Highlight(o, true);
        if (model.StateEffect(o, out string effect)) ShowEffect(o, effect);
    }

    /// <summary>The state effect a quest change shows or clears (WorldService::FUN_141bc5e20,
    /// <see cref="LiveInteractObjects.RefreshStateEffects"/>): ShowStateEffect / ClearStateEffect alone.</summary>
    public void StateEffect(LiveInteractObject o, string effect)
    {
        if (model == null || o == null) return;
        ShowEffect(o, effect);
    }

    int reactionHandle;

    /// <summary>StateInteraction::CreateReactionEffect (stateinteractdata.cpp:488-515) and the state's end (:342-345): the effect
    /// at the object's position + 1 z with its rotation, kept as the one handle the state holds, faded out when it ends.</summary>
    public void ReactionEffect(LiveInteractObject at, string effect, bool on)
    {
        if (effects == null) return;
        if (!on)
        {
            if (reactionHandle != 0) effects.FadeOut(reactionHandle, 0);
            reactionHandle = 0;
            return;
        }
        if (at == null || string.IsNullOrEmpty(effect)) return;
        reactionHandle = effects.Spawn(effect, StateAt(at), false, 0);
    }

    /// <summary>CInteractMeshObject::PlayReactAni (@0x1413ff840, interactobject.cpp:936-937) through FUN_1413ff690 (:909-921):
    /// an actor plays the sequence once; a mesh entity's NifAsset becomes the asset, switching to A/B when it matches either
    /// or spawning a dynamic mesh node for any other asset URN.</summary>
    public void ReactObjectAni(LiveInteractObject o, string ani)
    {
        if (model == null || o == null) return;
        if (o.AssetType == 2)
        {
            if (ActorOf(o, out var actor)) actor.PlayAnimation(ani);
        }
        else if (o.AssetType == 1)
        {
            if (string.Equals(ani, o.AssetA, StringComparison.Ordinal) || string.Equals(ani, o.AssetB, StringComparison.Ordinal))
            {
                DeactivateReactAniMesh(o);
                LiveInteractObjects.ApplyMeshAsset(o, ani);
                SetVisible(o, o.State != 2);
                SwapCollision(o);
            }
            else if (!string.IsNullOrEmpty(ani) && o.Entity != null && EnsureReactAniMesh(o, ani))
            {
                SetVisible(o, o.State != 2);
                SwapCollision(o);
            }
        }
    }

    void DeactivateReactAniMesh(LiveInteractObject o)
    {
        if (reactAniMeshes.TryGetValue(o, out var ra) && ra.Active)
        {
            if (ra.Node != null && GodotObject.IsInstanceValid(ra.Node)) ra.Node.Visible = false;
            reactAniMeshes[o] = (ra.Ani, ra.Node, false);
        }
    }

    bool EnsureReactAniMesh(LiveInteractObject o, string ani)
    {
        if (reactAniMeshes.TryGetValue(o, out var existing) && string.Equals(existing.Ani, ani, StringComparison.Ordinal)
            && existing.Node != null && GodotObject.IsInstanceValid(existing.Node))
        {
            reactAniMeshes[o] = (existing.Ani, existing.Node, true);
            return true;
        }
        var parent = OutlineParent ?? spawnParent;
        if (meshBuilder == null || parent == null || !GodotObject.IsInstanceValid(parent)) return false;
        var me = meshBuilder.ScenegraphModel(ani);
        if (me == null) return false;
        if (existing.Node != null && GodotObject.IsInstanceValid(existing.Node)) existing.Node.QueueFree();
        var xf = ModelBuilder.ToGodot(o.Entity.Transform);
        var node = BuildSpawnedMeshNode(o.Name + "_React", me, xf);
        node.Visible = false;
        parent.AddChild(node);
        reactAniMeshes[o] = (ani, node, true);
        return true;
    }

    /// <summary>The object's remove (InteractObject mode 10): its entity goes (hidden here), its state effect is removed and its
    /// box released (WorldService::FUN_141bc5d60 and the objects' dtors, interactobject.cpp:344-351).</summary>
    public void Remove(LiveInteractObject o)
    {
        if (o == null) return;
        SetVisible(o, false);
        ReleaseBox(o);
        if (effects != null && effectHandles.Remove(o, out int h) && h != 0) effects.FadeOut(h, 0);
        if (effects != null && particles.Remove(o, out int p) && p != 0) effects.FadeOut(p, 0);
        o.ShownState = 3;
        if (outlined.ContainsKey(o)) Highlight(o, false);
        if (spawnedActors.Remove(o, out var spawned) && GodotObject.IsInstanceValid(spawned.Root)) spawned.Root.QueueFree();
        if (spawnedMeshes.Remove(o, out var sm))
        {
            if (sm.NodeA != null && GodotObject.IsInstanceValid(sm.NodeA)) sm.NodeA.QueueFree();
            if (sm.NodeB != null && GodotObject.IsInstanceValid(sm.NodeB)) sm.NodeB.QueueFree();
        }
        if (reactAniMeshes.Remove(o, out var ra) && ra.Node != null && GodotObject.IsInstanceValid(ra.Node))
            ra.Node.QueueFree();
    }

    /// <summary>
    /// SetEntityHighlight(entity id, on, colour 1, false) (util.cpp:1426-1435) from CInteractObject::SetVisible (@0x1413fdca0,
    /// interactobject.cpp:485-494): FUN_141b71f20 (util.cpp:1400-1424) walks the entity's scene graph and gives each geometry
    /// the POutlineColor extra data (colour index 1, FUN_1414d37a0, ms2outlinepreprocessor.cpp:162), skipping a subtree whose
    /// user properties hold "noOutline"; MS2OutlinePreProcessor::PreRenderProcessList (@0x1414d3360, :105-153) then draws the
    /// tagged geometry into the outline mask in that colour and the local player's in black (CollectOutlineTargets, :219-).
    /// Here each drawn part of the entity gets a copy on <see cref="OutlinePass.Layer"/>: opaque static surfaces share flat
    /// unshaded materials, while surfaces that test alpha, morph, billboard or use baked skinning receive per-surface copies of
    /// <c>res://shaders/outline_mask.gdshader</c> (MS2ForceColorMaterial, ms2forcecolormaterial.cpp:20-41, @0x142776f60) carrying
    /// their alpha-test and vertex-motion parameters. Its shown instances get a mesh at the instance's place under
    /// <see cref="OutlineParent"/>, its FieldProps node or actor a child of each mesh (which follows the node's pose and
    /// visibility), and the local player's meshes a black child each while anything is outlined (rebuilt by
    /// <see cref="RefreshPlayerOutline"/> whenever the player is redressed).
    /// Built only on a change (here, a draw switch while highlighted, redress, the remove); nothing runs per frame.
    /// </summary>
    public void Highlight(LiveInteractObject o, bool on)
    {
        if (o == null) return;
        if (outlined.Remove(o, out var old)) Free(old);
        if (on)
        {
            var copies = new List<Node>();
            BuildOutline(o, copies);
            outlined[o] = copies;   // kept while highlighted even with none, so a later draw switch builds them
        }
        UpdateOutline();
    }

    /// <summary>
    /// SetEntityHighlight(entity id, on, 1, false) (util.cpp:1426-1435) on a map object weapon cube (PullObjectWeaponAction::vfunc_1,
    /// actionkeyobject.cpp:1892-1910): the cube's drawn instances get the same outline copies as <see cref="Highlight"/>, and a
    /// cube whose model animates itself (the beach's lit drums, drawn by world/FieldProps) its props node's meshes. Built
    /// only on a change; nothing runs per frame.
    /// </summary>
    public void HighlightCube(int key, bool on)
    {
        if (outlinedCubes.Remove(key, out var old)) Free(old);
        if (on)
        {
            var copies = InstanceOutline(CubeDraws?.Invoke(key));
            if (Outline != null && props != null && CubeEntity?.Invoke(key) is { } e && props.Drawn(e)) CopyMeshes(props.NodeOf(e), Ink.Green, copies);
            outlinedCubes[key] = copies;
        }
        UpdateOutline();
    }

    /// <summary>
    /// RegistUgcAction::HighlightUgcEntity (@0x140959d70, actionkeyobject.cpp:1801-1806): SetEntityHighlight(entity id, on, 1,
    /// false) on the polled ugc banner entity (RegistUgcAction::vfunc_1 :1763-1776 switches it off on the old one and on on
    /// the new one; vfunc_3 :1756-1760 off as the action leaves). Its drawn instances get the same green outline copies as
    /// <see cref="HighlightCube"/>; built only on a change.
    /// </summary>
    public void HighlightBanner(string entityId, bool on)
    {
        if (string.IsNullOrEmpty(entityId)) return;
        if (outlinedBanners.Remove(entityId, out var old)) Free(old);
        if (on) outlinedBanners[entityId] = InstanceOutline(BannerDraws?.Invoke(entityId));
        UpdateOutline();
    }

    /// <summary>
    /// CLiftableObject::SetHighlight (@0x141447d50, liftableobject.cpp:348-353): SetEntityHighlight(entity id, on, 1, false)
    /// on the field lift the action key polled (LiftCubeAction::vfunc_1 switches it off on the old lift and on on the new one,
    /// actionkeyobject.cpp:1279-1294; vfunc_2 off as it sends the lift, :1297-1315). Its drawn instances get the same green
    /// outline copies as <see cref="HighlightBanner"/>, and a lift whose model animates itself (drawn by world/FieldProps) its
    /// props node's meshes; built only on a change. A lift that is a placed cube is outlined as one (<see cref="HighlightPlaced"/>).
    /// </summary>
    public void HighlightLift(string name, bool on)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (LiftCube?.Invoke(name) is { } key) { HighlightPlaced(key, on); return; }
        if (outlinedLifts.Remove(name, out var old)) Free(old);
        if (on)
        {
            var copies = InstanceOutline(LiftDraws?.Invoke(name));
            if (Outline != null && props != null && LiftEntity?.Invoke(name) is { } e && props.Drawn(e)) CopyMeshes(props.NodeOf(e), Ink.Green, copies);
            outlinedLifts[name] = copies;
        }
        UpdateOutline();
    }

    /// <summary>
    /// FunctionCubeAction::vfunc_1 (@0x14095ae90, actionkeyobject.cpp:2054-2059) and vfunc_3 (:2112-2116):
    /// SetEntityHighlight(m_id, on, 1, false) (util.cpp:1426-1435) on the placed function cube the action key polled
    /// (GitHub issue #174: a speaker or disco ball in reach had no outline). Whatever draws the cube (its MultiMesh copies,
    /// the props' self-animating model or its KFM actor) gets green outline copies as its own children, so they move and
    /// go with it; built only on a change, and refreshed when the cube's node is replaced or removed (<see cref="RefreshPlaced"/>).
    /// </summary>
    public void HighlightPlaced(int key, bool on)
    {
        if (outlinedPlaced.Remove(key, out var old)) Free(old);
        if (on && Outline != null)
        {
            var copies = new List<Node>();
            var node = PlacedNode?.Invoke(key);
            CopyMeshes(node, Ink.Green, copies);
            CopyInstances(node, Ink.Green, copies);
            outlinedPlaced[key] = copies;
        }
        UpdateOutline();
    }

    /// <summary>
    /// CReactor::FUN_140b78b40 (@0x140b78b40, reactor.cpp:217-222): SetEntityHighlight(entity id, on, 1, false) on the reactor the
    /// action key polled (ReactorAction::vfunc_1 switches it off on the old one and on on the new one, actionkeyobject.cpp:2873,
    /// :2878). Its model's meshes get green outline copies as their children, so they follow its animation; built only on a change.
    /// The model layer switches it off before the model goes (<see cref="Net.ReactorLayer.Remove"/>).
    /// </summary>
    public void HighlightReactor(int objectId, bool on)
    {
        if (outlinedReactors.Remove(objectId, out var old)) Free(old);
        if (on && Outline != null)
        {
            var copies = new List<Node>();
            CopyMeshes(ReactorNode?.Invoke(objectId), Ink.Green, copies);
            outlinedReactors[objectId] = copies;
        }
        UpdateOutline();
    }

    /// <summary>A placed cube's node was added, replaced (rotate, late actor spawn in FieldCubes.BindSpawner) or removed
    /// (FieldCubes.NodeChanged): if that cell is highlighted, rebuild its outline copies on the new node or clear the stale entry.</summary>
    public void RefreshPlaced(int key)
    {
        if (outlinedPlaced.ContainsKey(key)) HighlightPlaced(key, PlacedNode?.Invoke(key) != null);
    }

    /// <summary>A copy of each drawn MultiMesh instance under <paramref name="root"/> (a placed cube's one-instance copies),
    /// as the MultiMeshInstance3D's child at the instance's transform.</summary>
    static void CopyInstances(Node root, Ink ink, List<Node> copies)
    {
        if (root == null || !GodotObject.IsInstanceValid(root) || SkipOutlineSubtree(root)) return;
        if (root is MultiMeshInstance3D { Multimesh: { Mesh: not null } mm } mmi && (mmi.Layers & NotDrawn) == 0
            && mmi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && !ModelBuilder.IsNoOutline(mm.Mesh))
            for (int i = 0; i < mm.InstanceCount; i++)
            {
                var copy = new MeshInstance3D { Name = "Outline", Mesh = mm.Mesh, Transform = InstanceRows.Transform(mm, i), Layers = OutlinePass.Bit, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                ApplyOutlineMaterials(copy, mm.Mesh, null, mmi.MaterialOverride, ink);
                mmi.AddChild(copy);
                copies.Add(copy);
            }
        int count = root.GetChildCount();
        for (int i = 0; i < count; i++) CopyInstances(root.GetChild(i), ink, copies);
    }

    /// <summary>The outline copies (colour index 1, green) of a set of MultiMesh instances at their transforms.</summary>
    List<Node> InstanceOutline(IReadOnlyList<(MultiMesh Mm, int Index, Transform3D Xf)> draws)
    {
        var copies = new List<Node>();
        if (Outline == null || draws == null) return copies;
        if (OutlineParent != null && GodotObject.IsInstanceValid(OutlineParent))
            foreach (var (mm, _, xf) in draws)
            {
                if (ModelBuilder.IsNoOutline(mm.Mesh)) continue;
                var copy = new MeshInstance3D { Name = "Outline", Mesh = mm.Mesh, Transform = xf, Layers = OutlinePass.Bit, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                ApplyOutlineMaterials(copy, mm.Mesh, null, null, Ink.Green);
                OutlineParent.AddChild(copy);
                copies.Add(copy);
            }
        return copies;
    }

    void BuildOutline(LiveInteractObject o, List<Node> copies)
    {
        if (o.Entity == null || Outline == null) return;
        if (meshes.TryGetValue(o.Entity, out var t) && t.Target.Shown) CopyInstances(t.Target, copies);
        if (reactables.TryGetValue(o.Entity, out var b) && b.Target.Shown) CopyInstances(b.Target, copies);
        if (OutlineOnlyDraws != null && OutlineOnlyDraws.TryGetValue(o.Entity, out var plain)) copies.AddRange(InstanceOutline(plain));
        if (props != null && ownProps.Contains(o.Entity) && props.Shown(o.Entity)) CopyMeshes(props.NodeOf(o.Entity), Ink.Green, copies);
        if (props != null && outlineProps.Contains(o.Entity) && props.Shown(o.Entity)) CopyMeshes(props.NodeOf(o.Entity), Ink.Green, copies);
        if (ReactableProp(o.Entity) is { } twin && props.Shown(twin)) CopyMeshes(props.NodeOf(twin), Ink.Green, copies);
        if (spawnedMeshes.TryGetValue(o, out var sm))
        {
            if (sm.NodeA != null && GodotObject.IsInstanceValid(sm.NodeA) && sm.NodeA.Visible) CopyMeshes(sm.NodeA, Ink.Green, copies);
            if (sm.NodeB != null && GodotObject.IsInstanceValid(sm.NodeB) && sm.NodeB.Visible) CopyMeshes(sm.NodeB, Ink.Green, copies);
        }
        if (reactAniMeshes.TryGetValue(o, out var ra) && ra.Active && ra.Node != null && GodotObject.IsInstanceValid(ra.Node) && ra.Node.Visible)
            CopyMeshes(ra.Node, Ink.Green, copies);
        if (ActorOf(o, out var a) && GodotObject.IsInstanceValid(a.Root) && a.Visible) CopyMeshes(a.Root, Ink.Green, copies);
    }

    void CopyInstances(TriggerFade.Target target, List<Node> copies)
    {
        if (OutlineParent == null || !GodotObject.IsInstanceValid(OutlineParent)) return;
        foreach (var (mm, _, xf) in target.All)
        {
            if (ModelBuilder.IsNoOutline(mm.Mesh)) continue;
            var copy = new MeshInstance3D { Name = "Outline", Mesh = mm.Mesh, Transform = xf, Layers = OutlinePass.Bit, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            ApplyOutlineMaterials(copy, mm.Mesh, null, null, Ink.Green);
            OutlineParent.AddChild(copy);
            copies.Add(copy);
        }
    }

    static readonly List<MeshInstance3D> collectBuf = new();

    /// <summary>A copy of each drawn mesh under <paramref name="root"/> as its child (the glow, shimmer, shadow-only twins,
    /// effect nodes, particle systems and simple shadows are not drawn entity meshes).</summary>
    static void CopyMeshes(Node root, Ink ink, List<Node> copies, HashSet<MeshInstance3D> marked = null)
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return;
        collectBuf.Clear();
        try
        {
            Collect(root, collectBuf);
            for (int i = 0; i < collectBuf.Count; i++)
            {
                var mi = collectBuf[i];
                var copy = new MeshInstance3D
                {
                    Name = "Outline", Mesh = mi.Mesh, Skin = mi.Skin, Layers = OutlinePass.Bit,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = mi.CustomAabb,
                };
                bool anyBaked = ApplyOutlineMaterials(copy, mi.Mesh, mi, null, marked != null && marked.Contains(mi) ? Ink.Red : ink);
                mi.AddChild(copy);
                if (anyBaked)
                {
                    if (BakedPlayer.Owners.TryGetValue(mi, out var bp))
                    {
                        bp.TwinAdded(mi.GetInstance(), copy);
                        bakedTwinOwners.AddOrUpdate(copy, bp);
                    }
                    else
                    {
                        CopyInstanceParam(mi, copy, ShaderParam.BakeA);
                        CopyInstanceParam(mi, copy, ShaderParam.BakeB);
                        CopyInstanceParam(mi, copy, ShaderParam.BakeT);
                    }
                }
                if (mi.Skin != null && mi.GetNodeOrNull(mi.Skeleton) is Node skel) copy.Skeleton = copy.GetPathTo(skel);
                copies.Add(copy);
            }
        }
        finally { collectBuf.Clear(); }
    }

    const uint NotDrawn = GlowPass.Bit | OutlinePass.Bit | Field.ShimmerLayer;

    /// <summary>
    /// Subtrees excluded from the outline mask:
    /// - CollectOutlineTargets (@0x1414d39a0, ms2outlinepreprocessor.cpp:242-245) skips EffectNode (CNifEffect, CSwooshEffect,
    ///   CBeamEffect, CLightningEffect, CRibbonEffect, CLightEffect, and PCBase effect dummies at pcbase.cpp:4235) and
    ///   NiPSParticleSystem.
    /// - CEffectObject (nifeffectparam.cpp:685-693) and CObjectShadow (unit_14160fb10.cpp:412-413) live outside the entity's
    ///   scene graph in the client (own WorldService object and CEffectService::GetLeastLoadedRoot()), whereas MS2Godot attaches
    ///   EffectObjectNode and BlobShadow under the actor.
    /// </summary>
    static bool SkipOutlineSubtree(Node n) =>
        n.IsQueuedForDeletion()
        || n is Net.EffectInstance or Net.EffectObjectNode or Net.EffectDummyNode3D or Net.EffectBoneNode3D
            or Ui.SeparateNode3D or Net.SwooshEffect or Net.BeamEffect or Net.LightningEffect
            or BlobShadow or FieldInstancedParticles or GpuParticles3D or CpuParticles3D
        || ModelBuilder.IsEffectNode(n);

    static void Collect(Node n, List<MeshInstance3D> found)
    {
        if (SkipOutlineSubtree(n)) return;
        if (n is MeshInstance3D mi && mi.Mesh != null && (mi.Layers & NotDrawn) == 0
            && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly && !ModelBuilder.IsNoOutline(mi.Mesh))
            found.Add(mi);
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++) Collect(n.GetChild(i), found);
    }

    /// <summary>What a copy writes into the mask: an outlined object (colour index 1), the local player's cover, or a marked part
    /// of the own avatar (colour index 0; FUN_1414d37a0, ms2outlinepreprocessor.cpp:162).</summary>
    enum Ink { Green, Black, Red }

    static Godot.Vector3 InkColour(Ink ink) => ink switch { Ink.Green => new(0, 1, 0), Ink.Red => new(1, 0, 0), _ => Godot.Vector3.Zero };

    static StandardMaterial3D FlatOutlineMaterial(Ink ink) => flatInks[(int)ink] ??= OutlineMaterial(InkColour(ink));

    static StandardMaterial3D OutlineMaterial(Godot.Vector3 c) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        AlbedoColor = new Color(c.X, c.Y, c.Z),
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,   // the silhouette, whichever faces the model draws
    };

    static Shader OutlineMaskBakedShader()
    {
        if (outlineMaskBakedShader != null) return outlineMaskBakedShader;
        outlineMaskShader ??= GD.Load<Shader>("res://shaders/outline_mask.gdshader");
        var src = outlineMaskShader.Code;
        int at = src.IndexOf('\n', src.IndexOf("shader_type", StringComparison.Ordinal)) + 1;
        return outlineMaskBakedShader = new Shader { Code = src.Insert(at, ModelBuilder.BakedSkinDefine) };
    }

    static ShaderMaterial OutlineMaskTemplate(Ink ink, bool baked)
    {
        ref var slot = ref (baked ? maskInksBaked : maskInks)[(int)ink];
        if (slot != null) return slot;
        var shader = baked ? OutlineMaskBakedShader() : (outlineMaskShader ??= GD.Load<Shader>("res://shaders/outline_mask.gdshader"));
        slot = new ShaderMaterial { Shader = shader };
        slot.SetShaderParameter(ShaderParam.ForceColor, InkColour(ink));
        return slot;
    }

    static ShaderMaterial SourceShader(Material surface)
    {
        if (surface is not ShaderMaterial sm) return null;
        return sm.NextPass is ShaderMaterial next && sm.Shader != next.Shader ? next : sm;
    }

    static bool NeedsMaskShader(ShaderMaterial src, out bool alphaTest, out bool morph, out bool billboard, out bool baked)
    {
        alphaTest = BoolParam(src, ShaderParam.AlphaTest);
        morph = IntParam(src, ShaderParam.MorphCount) > 0;
        billboard = IntParam(src, ShaderParam.BbMode, -1) >= 0;
        baked = ModelBuilder.IsBakedForm(src.Shader);
        return alphaTest || morph || billboard || baked;
    }

    static Material SurfaceMaterial(Mesh mesh, MeshInstance3D sourceMi, Material sourceOverride, int surface) =>
        sourceMi != null ? sourceMi.GetActiveMaterial(surface) : (sourceOverride ?? mesh.SurfaceGetMaterial(surface));

    static bool ApplyOutlineMaterials(MeshInstance3D copy, Mesh mesh, MeshInstance3D sourceMi, Material sourceOverride, Ink ink)
    {
        int count = mesh.GetSurfaceCount();
        bool anyMask = false;
        for (int s = 0; s < count; s++)
            if (SourceShader(SurfaceMaterial(mesh, sourceMi, sourceOverride, s)) is { } sm && NeedsMaskShader(sm, out _, out _, out _, out _))
            {
                anyMask = true;
                break;
            }
        if (!anyMask)
        {
            copy.MaterialOverride = FlatOutlineMaterial(ink);
            return false;
        }
        bool anyBaked = false;
        for (int s = 0; s < count; s++)
        {
            var mat = OutlineMaterialFor(SurfaceMaterial(mesh, sourceMi, sourceOverride, s), ink, out bool baked);
            copy.SetSurfaceOverrideMaterial(s, mat);
            if (baked) anyBaked = true;
        }
        return anyBaked;
    }

    /// <summary>The outline mask material for one surface (MS2ForceColorMaterial, ms2forcecolormaterial.cpp:20-41): shares
    /// the flat unshaded material for opaque static surfaces, else clones <c>outline_mask.gdshader</c> via
    /// <see cref="MaterialCopy.Of"/> carrying the surface's alpha-test, UV/alpha-anim, morph, billboard and baked-skin uniforms.</summary>
    static Material OutlineMaterialFor(Material surface, Ink ink, out bool baked)
    {
        baked = false;
        var src = SourceShader(surface);
        if (src == null || !NeedsMaskShader(src, out bool alphaTest, out bool morph, out bool billboard, out baked))
            return FlatOutlineMaterial(ink);
        var m = MaterialCopy.Of(OutlineMaskTemplate(ink, baked));
        if (alphaTest)
        {
            m.SetShaderParameter(ShaderParam.AlphaTest, true);
            CopyParam(src, m, ShaderParam.AlphaRef);
            CopyParam(src, m, ShaderParam.AlphaClip);
            CopyParam(src, m, ShaderParam.MatAlpha);
            CopyParam(src, m, ShaderParam.HasTex);
            CopyParam(src, m, ShaderParam.BaseTex);
            CopyParam(src, m, ShaderParam.BaseUv2);
            if (IntParam(src, ShaderParam.VcSource) is > 0 and int vs)
            {
                m.SetShaderParameter(ShaderParam.VcSource, vs);
                CopyParam(src, m, ShaderParam.VcOpacity);
            }
            else if (BoolParam(src, ShaderParam.HasVcolor) && BoolParam(src, ShaderParam.VcolorAmbDiff))
            {
                m.SetShaderParameter(ShaderParam.VcSource, 1);
                m.SetShaderParameter(ShaderParam.VcOpacity, true);
            }
            else if (BoolParam(src, ShaderParam.VcOpacity))
            {
                m.SetShaderParameter(ShaderParam.VcSource, 2);
                m.SetShaderParameter(ShaderParam.VcOpacity, true);
            }
            CopyParam(src, m, ShaderParam.FrozenTime);
            CopyParam(src, m, ShaderParam.UvTt);
            CopyParam(src, m, ShaderParam.UvTtMethod);
            CopyParam(src, m, ShaderParam.UvClamp);
            CopyParam(src, m, ShaderParam.UvFilter);
            if (IntParam(src, ShaderParam.UvCtlCount) > 0)
            {
                CopyParam(src, m, ShaderParam.UvCtlCount);
                CopyParam(src, m, ShaderParam.UvCtlTarget);
                CopyParam(src, m, ShaderParam.UvCtlKeys);
                CopyParam(src, m, ShaderParam.UvCtlTime);
                CopyParam(src, m, ShaderParam.UvCtlT);
                CopyParam(src, m, ShaderParam.UvCtlV);
                CopyParam(src, m, ShaderParam.UvCtlIn);
                CopyParam(src, m, ShaderParam.UvCtlOut);
            }
            if (IntParam(src, ShaderParam.AlphaAnimCount) > 0)
            {
                CopyParam(src, m, ShaderParam.AlphaAnimCount);
                CopyParam(src, m, ShaderParam.AlphaAnimType);
                CopyParam(src, m, ShaderParam.AlphaAnimTime);
                CopyParam(src, m, ShaderParam.AlphaAnimT);
                CopyParam(src, m, ShaderParam.AlphaAnimV);
                CopyParam(src, m, ShaderParam.AlphaAnimIn);
                CopyParam(src, m, ShaderParam.AlphaAnimOut);
                CopyParam(src, m, ShaderParam.AlphaAnimCurve);
            }
        }
        if (morph)
        {
            if (!alphaTest) CopyParam(src, m, ShaderParam.FrozenTime);
            CopyParam(src, m, ShaderParam.MorphCount);
            CopyParam(src, m, ShaderParam.MorphTime);
            CopyParam(src, m, ShaderParam.MorphClamp);
            CopyParam(src, m, ShaderParam.MorphStatic);
            CopyParam(src, m, ShaderParam.MorphKeys);
            CopyParam(src, m, ShaderParam.MorphKey);
        }
        if (billboard)
        {
            CopyParam(src, m, ShaderParam.BbMode);
            CopyParam(src, m, ShaderParam.BbX);
            CopyParam(src, m, ShaderParam.BbXInv);
        }
        if (baked)
        {
            CopyParam(src, m, ShaderParam.BakeTex);
            CopyParam(src, m, ShaderParam.BakeLo);
            CopyParam(src, m, ShaderParam.BakeSpan);
            CopyParam(src, m, ShaderParam.BakeWidth);
            CopyParam(src, m, ShaderParam.BakeBlockRows);
        }
        return m;
    }

    static bool BoolParam(ShaderMaterial m, StringName name)
    {
        using var v = m.GetShaderParameter(name);
        return v.VariantType == Variant.Type.Bool && v.AsBool();
    }

    static int IntParam(ShaderMaterial m, StringName name, int fallback = 0)
    {
        using var v = m.GetShaderParameter(name);
        return v.VariantType == Variant.Type.Int ? v.AsInt32() : fallback;
    }

    static void CopyParam(ShaderMaterial from, ShaderMaterial to, StringName name)
    {
        using var v = from.GetShaderParameter(name);
        if (v.VariantType != Variant.Type.Nil) to.SetShaderParameter(name, v);
    }

    static void CopyInstanceParam(GeometryInstance3D from, GeometryInstance3D to, StringName name)
    {
        using var v = from.GetInstanceShaderParameter(name);
        if (v.VariantType != Variant.Type.Nil) to.SetInstanceShaderParameter(name, v);
    }

    static void Free(List<Node> copies)
    {
        foreach (var c in copies)
        {
            if (c is MeshInstance3D mi && bakedTwinOwners.TryGetValue(mi, out var bp))
            {
                bp.TwinRemoved(mi);
                bakedTwinOwners.Remove(mi);
            }
            if (GodotObject.IsInstanceValid(c)) c.QueueFree();
        }
        copies.Clear();
    }

    /// <summary>Rebuilds the local player's black outline copies after gear/costume/held-item redress while any outline is active.</summary>
    public void RefreshPlayerOutline()
    {
        if (playerOutline.Count == 0 && !AnyOutlined()) return;
        if (ownMarked.Count > 0 && CopiesStand()) return;   // a drag redresses at every step, mostly without a new mesh
        Free(playerOutline);
        if (AnyOutlined()) CopyMeshes(Player?.Invoke(), Ink.Black, playerOutline, ownMarked);
    }

    /// <summary>
    /// CEquipModel::SetHighlight (@0x1411679d0) on a worn item of the own avatar: <paramref name="meshes"/> are outlined in the first outline colour (the mask's red channel, outlineColor0), the
    /// rest of the player stays the black cover; null or none takes the mark off. The item controllers' mark of a part under the
    /// cursor (CItemCustomizeController::vfunc_39 @0x141412500).
    /// </summary>
    public void MarkOwn(IReadOnlyList<MeshInstance3D> meshes)
    {
        int n = meshes?.Count ?? 0;
        if (n == 0 && ownMarked.Count == 0) return;
        if (n == ownMarked.Count)
        {
            bool same = true;
            for (int i = 0; i < n && same; i++) same = ownMarked.Contains(meshes[i]);
            if (same) return;
        }
        ownMarked.Clear();
        for (int i = 0; i < n; i++) ownMarked.Add(meshes[i]);
        Free(playerOutline);
        UpdateOutline();
    }

    /// <summary>The player's copies still are what a rebuild would make: the same drawn meshes, in order, each with its shape.</summary>
    bool CopiesStand()
    {
        var root = Player?.Invoke();
        if (root == null || !GodotObject.IsInstanceValid(root)) return false;
        collectBuf.Clear();
        try
        {
            Collect(root, collectBuf);
            if (collectBuf.Count != playerOutline.Count) return false;
            foreach (var m in ownMarked) if (!GodotObject.IsInstanceValid(m) || m.IsQueuedForDeletion()) return false;
            for (int i = 0; i < collectBuf.Count; i++)
                if (playerOutline[i] is not MeshInstance3D c || !GodotObject.IsInstanceValid(c) || c.GetParent() != collectBuf[i] || c.Mesh != collectBuf[i].Mesh) return false;
            return true;
        }
        finally { collectBuf.Clear(); }
    }

    bool AnyOutlined()
    {
        if (ownMarked.Count > 0) return true;
        foreach (var l in outlined.Values) if (l.Count > 0) return true;
        foreach (var l in outlinedCubes.Values) if (l.Count > 0) return true;
        foreach (var l in outlinedBanners.Values) if (l.Count > 0) return true;
        foreach (var l in outlinedLifts.Values) if (l.Count > 0) return true;
        foreach (var l in outlinedPlaced.Values) if (l.Count > 0) return true;
        foreach (var l in outlinedReactors.Values) if (l.Count > 0) return true;
        return false;
    }

    /// <summary>SetStepActive(0x11, any outlined) (ms2outlinepreprocessor.cpp:139): the mask and the composite run only while a
    /// copy is drawn, and the player's black copies are there only then.</summary>
    void UpdateOutline()
    {
        bool any = AnyOutlined();
        if (any && playerOutline.Count == 0) CopyMeshes(Player?.Invoke(), Ink.Black, playerOutline, ownMarked);
        else if (!any) Free(playerOutline);
        if (Outline != null && GodotObject.IsInstanceValid(Outline)) Outline.SetActive(any);
    }

    /// <summary>
    /// SSG_INTERACT_ADD (scenestategame.cpp:6350-6370) for an MS2InteractActor: the entity the factory makes gets KfmAsset
    /// ("urn:gamebryo-animation:" + the add's animation file), InitialSequence (asset A) and the reactable sequence (asset B,
    /// read here from the object) when an animation file is sent, then the add's Position, Rotation and Scale; its actor (<see cref="FieldNpcs.PlaceSpawned"/>)
    /// is then drawn as a placed interact actor is, and the state's vfunc_3 plays its sequence. An add that replaced an object
    /// of the same name (<see cref="LiveInteractObjects"/>) takes the old one's actor away first. An object with no animation
    /// file, or whose kfm the packs lack, keeps no entity (nothing drawn).
    /// </summary>
    void Spawn(LiveInteractObject o)
    {
        // the old spawned node goes whatever the new add draws, matched as the objects' names are (OrdinalIgnoreCase)
        LiveInteractObject replaced = null;
        foreach (var other in spawnedActors.Keys)
            if (other != o && string.Equals(other.Name, o.Name, StringComparison.OrdinalIgnoreCase)) { replaced = other; break; }
        if (replaced == null)
            foreach (var other in spawnedMeshes.Keys)
                if (other != o && string.Equals(other.Name, o.Name, StringComparison.OrdinalIgnoreCase)) { replaced = other; break; }
        if (replaced != null) Remove(replaced);

        if (o.AssetType == 1)
        {
            SpawnMesh(o);
            return;
        }
        if (spawner == null || spawnParent == null || o.AssetType != 2 || string.IsNullOrEmpty(o.Anim)) return;
        var raw = new XEntity { Id = o.Name, ModelName = "MS2InteractActor", Name = o.Name };
        raw.Props["KfmAsset"] = "urn:gamebryo-animation:" + o.Anim;
        raw.Props["InitialSequence"] = o.AssetA;
        raw.Props["Position"] = Fields(o.Position);
        raw.Props["Rotation"] = Fields(o.Rotation);
        raw.Props["Scale"] = o.Scale.ToString("R", CultureInfo.InvariantCulture);
        var e = new FieldEntity { Raw = raw };
        var actor = spawner.PlaceSpawned(spawnParent, e, o.Anim);
        if (actor == null) return;
        o.Entity = e;
        spawnedActors[o] = actor;
    }

    /// <summary>
    /// SSG_INTERACT_ADD (scenestategame.cpp:6350-6395) for an MS2InteractMesh (including CInteractBillBoardObject kind 8
    /// field balloons): resolves AssetA and AssetB ("urn:gamebryo-scenegraph:...") via <see cref="FieldBuilder.ScenegraphModel"/>
    /// and places their meshes under <see cref="OutlineParent"/> (Visuals, MS2 Z-up space).
    /// </summary>
    void SpawnMesh(LiveInteractObject o)
    {
        var parent = OutlineParent ?? spawnParent;
        if (meshBuilder == null || parent == null || !GodotObject.IsInstanceValid(parent)) return;
        var raw = new XEntity { Id = o.Name, ModelName = "MS2InteractMesh", Name = o.Name };
        raw.Props["NifAsset"] = o.AssetA ?? "";
        raw.Props["reactableAssetName"] = o.AssetB ?? "";
        raw.Props["Position"] = Fields(o.Position);
        raw.Props["Rotation"] = Fields(o.Rotation);
        raw.Props["Scale"] = (o.Scale > 0f ? o.Scale : 1f).ToString("R", CultureInfo.InvariantCulture);
        var e = new FieldEntity { Raw = raw };
        var xf = ModelBuilder.ToGodot(e.Transform);
        var meA = meshBuilder.ScenegraphModel(o.AssetA);
        var meB = !string.IsNullOrEmpty(o.AssetB) && !string.Equals(o.AssetB, o.AssetA, StringComparison.OrdinalIgnoreCase)
            ? meshBuilder.ScenegraphModel(o.AssetB) : null;
        if (meA == null && meB == null) return;
        Node3D nodeA = meA != null ? BuildSpawnedMeshNode(o.Name + "_A", meA, xf) : null;
        Node3D nodeB = meB != null ? BuildSpawnedMeshNode(o.Name + "_B", meB, xf) : null;
        if (nodeA != null) parent.AddChild(nodeA);
        if (nodeB != null) { nodeB.Visible = false; parent.AddChild(nodeB); }
        o.Entity = e;
        spawnedMeshes[o] = (nodeA, nodeB);
    }

    /// <summary>A spawned interact mesh's draws under a new node at <paramref name="xf"/>, built as a placed cube's are
    /// (FieldCubes.Build): each colour mesh with the entity's material colour (no MaterialColor: the NIF's own), and a shimmer
    /// mesh never as colour (ms2renderlistprocessor.cpp:198, :693) but as one draw of its field_lit SHIMMER form on the
    /// shimmer layer, no shadow, watched for ShimmerPass with its translate for fastshimmer mode 1's near test; a glow map's
    /// mask joins the glow pass for both (ModelBuilder.HasGlowTwin). The draws are children of the node, so the asset swap's
    /// and the visibility's switch (<see cref="SetVisible"/>) take the haze with the model, as the client's shimmer list
    /// walks the visible array only (unit_14150c5e0.cpp:97-128).</summary>
    Node3D BuildSpawnedMeshNode(string name, FieldBuilder.ModelEntry me, Transform3D xf)
    {
        var node = new Node3D { Name = name, Transform = xf };
        foreach (var (mesh, local) in me.Meshes)
        {
            if (!spawnedMeshCache.TryGetValue(mesh, out var built))
            {
                var field = meshBuilder.BuildFieldMesh(mesh, traced: false);   // a spawned entity is no traced lamp
                // a spawned entity carries no MaterialColor (FieldBuilder.ColorOf of its raw entity: alpha 0)
                spawnedMeshCache[mesh] = built = (mesh.Shimmer ? field : ModelBuilder.WithFieldColor(field, mesh, SpawnedColor, skin: false), meshBuilder.GlowOf(mesh));
            }
            if (mesh.Shimmer)
            {
                var sm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = built.Mesh, InstanceCount = 1 };
                InstanceRows.SetTransform(sm, 0, local);
                InstanceRows.SetColor(sm, 0, SpawnedColor);
                var shim = new MultiMeshInstance3D { Multimesh = sm, Layers = Field.ShimmerLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                node.AddChild(shim);
                ShimmerPass.Watch(shim, sm.GetAabb(), new[] { local.Origin });
                if (built.Glow != null)
                    node.AddChild(new MultiMeshInstance3D { Multimesh = sm, Layers = GlowPass.Bit, MaterialOverride = built.Glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                continue;
            }
            node.AddChild(new MeshInstance3D { Mesh = built.Mesh, Transform = local, Layers = 1u | Field.KeyLit(mesh) });
            if (built.Glow != null)
                node.AddChild(new MeshInstance3D { Mesh = built.Mesh, Transform = local, Layers = GlowPass.Bit, MaterialOverride = built.Glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        return node;
    }

    static readonly Color SpawnedColor = new(0, 0, 0, 0);

    static string Fields(Vec3 v) => string.Create(CultureInfo.InvariantCulture, $"{v.X:R}, {v.Y:R}, {v.Z:R}");

    /// <summary>
    /// <paramref name="kept"/>: CInteractObject::vfunc_12 (@0x1413fe5d0, interactobject.cpp:647-665), the row's success effect
    /// kept as m_nParticle at the object's position + 1 z with its rotation, object kind 1 (the local player its actor); a new
    /// one takes the handle without removing the old, as the client's does, and the object's release removes it. Otherwise
    /// the remove's one-shot (scenestategame.cpp:6415-6426) at the object's position, identity rotation, object kind 0.
    /// </summary>
    public void Effect(LiveInteractObject o, string effect, bool kept)
    {
        if (effects == null || o == null || string.IsNullOrEmpty(effect)) return;
        if (!kept) { effects.Insert(effect, new Xform(o.Position, Xform.Identity.R, 1), false, 0); return; }
        int h = effects.Spawn(effect, StateAt(o), false, 0, 1);
        if (h != 0) particles[o] = h;
    }

    /// <summary>The object's position + 1 z with its rotation (FromEulerAnglesXYZ of the degrees) and scale 1.</summary>
    static Xform StateAt(LiveInteractObject o)
    {
        var r = o.Rotation;
        const double d2r = Math.PI / 180;
        var q = Quat.FromAxis(0, r.X * d2r) * Quat.FromAxis(1, r.Y * d2r) * Quat.FromAxis(2, r.Z * d2r);
        return new Xform(new Vec3(o.Position.X, o.Position.Y, o.Position.Z + 1), q.ToMatrix(), 1);
    }

    /// <summary>Whether the entity's own model or its reactable model is drawn: <paramref name="visible"/> and, where it has a
    /// reactable model, the one its NifAsset is. Only a change switches them; it first drops the entity's BGTransparencyMgr
    /// fade (<see cref="FieldFade.Release"/>), whose end would put its hidden instances back, then switches both.</summary>
    void SetVisible(LiveInteractObject o, bool visible)
    {
        if (o.Entity == null) return;
        bool hasExtra = reactAniMeshes.TryGetValue(o, out var ra) && ra.Active && ra.Node != null && GodotObject.IsInstanceValid(ra.Node);
        bool showBase = visible && !hasExtra;
        bool hasA = meshes.TryGetValue(o.Entity, out var t);
        bool hasB = reactables.TryGetValue(o.Entity, out var b);
        bool propA = props != null && ownProps.Contains(o.Entity);
        var twin = ReactableProp(o.Entity);
        bool onB = (hasB || twin != null) && o.ShowsAssetB;
        bool wantA = showBase && !onB, wantB = showBase && onB;
        bool change = hasA && (t.Target.Shown != wantA || Fader.Fading(t.Id)) || hasB && (b.Target.Shown != wantB || Fader.Fading(b.Id))
                      || propA && props.Shown(o.Entity) != wantA || twin != null && props.Shown(twin) != wantB;
        if (change)
        {
            Fade?.Release(o.Entity);
            if (hasA) Fader.Stop(t.Id, t.Target, wantA);
            if (hasB) Fader.Stop(b.Id, b.Target, wantB);
            if (propA) props.SetShown(o.Entity, wantA);
            if (twin != null) props.SetShown(twin, wantB);
        }
        if (spawnedMeshes.TryGetValue(o, out var sm))
        {
            bool useB = sm.NodeB != null && o.ShowsAssetB;
            bool wantSpawnA = showBase && !useB, wantSpawnB = showBase && useB;
            if (sm.NodeA != null && GodotObject.IsInstanceValid(sm.NodeA) && sm.NodeA.Visible != wantSpawnA) { sm.NodeA.Visible = wantSpawnA; change = true; }
            if (sm.NodeB != null && GodotObject.IsInstanceValid(sm.NodeB) && sm.NodeB.Visible != wantSpawnB) { sm.NodeB.Visible = wantSpawnB; change = true; }
        }
        if (hasExtra && ra.Node.Visible != visible) { ra.Node.Visible = visible; change = true; }
        if (ActorOf(o, out var a) && GodotObject.IsInstanceValid(a.Root) && a.Visible != visible)
        {
            a.Visible = visible;
            change = true;
        }
        if (change && outlined.ContainsKey(o)) Highlight(o, true);   // the outline follows the drawn model (CInteractObject::SetVisible -> SetEntityHighlight)
    }

    /// <summary>The NIF collision of the model the entity's NifAsset is (<see cref="FieldBuilder.InteractCollider"/>).</summary>
    void SwapCollision(LiveInteractObject o)
    {
        if (o.Entity != null && o.AssetType == 1 && swapColliders.TryGetValue(o.Entity, out var c)) c.Swap(o.ShowsAssetB);
    }

    /// <summary>The entity's swapped collision, or null.</summary>
    public FieldBuilder.InteractCollider Collision(FieldEntity e) => e != null && swapColliders.TryGetValue(e, out var c) ? c : null;

    /// <summary>CInteractMeshObject::MakeNxBoxController (@0x1413ff170, interactobject.cpp:848-889).</summary>
    void MakeBox(LiveInteractObject o)
    {
        if (colliders == null || o.Row == null || boxes.ContainsKey(o)) return;
        var d = o.Row.ShapeDimension;
        var size = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
        var p = o.Position;
        var body = new StaticBody3D
        {
            Name = "InteractBox_" + o.Name,
            CollisionLayer = 1u,
            CollisionMask = 0,
            Transform = new Transform3D(new Basis(Vector3.Back, Mathf.DegToRad((float)o.Rotation.Z)),
                                        new Vector3((float)p.X, (float)p.Y, (float)p.Z + size.Z / 2)),
        };
        body.SetMeta(FieldBuilder.GroupMeta, 0);
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        colliders.AddChild(body);
        ColliderGroups.Set(body.GetInstanceId(), 0);
        boxes[o] = body;
    }

    /// <summary>CInteractMeshObject::ReleaseActor (@0x1413ff5f0, interactobject.cpp:892-906).</summary>
    void ReleaseBox(LiveInteractObject o)
    {
        if (!boxes.Remove(o, out var body)) return;
        if (GodotObject.IsInstanceValid(body)) body.QueueFree();
    }

    /// <summary>ClearStateEffect then ShowStateEffect's spawn (interactobject.cpp:451-482).</summary>
    void ShowEffect(LiveInteractObject o, string effect)
    {
        if (effects == null) return;
        if (effectHandles.Remove(o, out int h) && h != 0) effects.FadeOut(h, 0);
        if (effect.Length == 0) return;
        int handle = effects.Spawn(effect, StateAt(o), false, 0);
        if (handle != 0) effectHandles[o] = handle;
    }
}
