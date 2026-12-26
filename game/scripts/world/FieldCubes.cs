using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The house's run-time cubes (CubeMapInformationService f98 / f2b8, cubemapinformationservice_3.cpp), drawn and collided
/// from the field's <see cref="CubeCellMap"/>:
/// <list type="bullet">
/// <item>A placed cube (LoadCubes, ResponseCube place / remove / rotate / replace) gets a node and a body of its own,
/// outside the static MultiMesh batches and FieldBodies chunks, so a change is O(1) and the static shape indices stay.
/// CreateCube (:2599-2703) makes the install's preset entity when it has one, else an MS2CubeProp whose scene graph is the
/// install asset (FUN_1410b77e0's "urn:gamebryo-scenegraph:" name), at the cell times 150 turned by the rotation about z
/// at scale 1. FUN_1410d0e30 (:3715-3755) then sets GeneratePhysX and builds its box (install physXdimension, or
/// FUN_1410c5570's GeneratePhysXDimension / 150 cube when that is zero) when the install's generatePhysX is set, sets
/// MapAttribute from the install, and puts the entity's PhysX in the install's group (propCollisionGroup, 9 for 0) when
/// that is 8 or 9; a cube made at a map cube's key outside the area is not drawn (its collision stays).</item>
/// <item>A map cube (the field's own MS2CubeProp at an f2b8 key, FieldBuilder.MapCubes) leaves with its draws and shapes
/// (and its npc ground shapes) when a placed cube takes its key, and comes back when the remove without keep rebuilds it
/// (FUN_1410be0c0, :4187-4228): a new entity of the cell's model at the stored position and rotation (:4208, not turned to
/// zero) that FUN_1410d0e30 gives GeneratePhysX of a 150 cube (field6c 1, offset 150, :4218-4219) in group 9, so the rebuilt
/// cube collides with that box in place of the map cube's own shapes (its dimension, NIF meshes, DisableCollision), which
/// stay off; it is drawn unless IsCellInBounds fails (:3741-3753) until the next area rule.</item>
/// <item>The area rule FUN_1410c3670 (:4733-4796): every f2b8 key's cube outside the area box loses its draw and its
/// collision (group 5, which no query takes), the ones inside get both back; then the area's three walls are rebuilt
/// (GenerateAreaPhysX 1, 0, 2: group 7 boxes).</item>
/// <item>A cube sent away (FUN_1410caf20, cubemapinformationservice_3.cpp:3135-3160: a lifted weapon cube, ResponseCube 0x11
/// and 0x1b), a placed one or a map one, loses its draw and, unless it is a ground cube, its collision until it comes back
/// (FUN_1410c9db0, :3639-3676), when a ground cube plays the common resource's regenerate_Cube effect at its entity
/// (<see cref="Bind"/>). A cube away before the layer attached is hidden when it does. The map cubes FieldBuilder indexes
/// are a house's, a field with plots' plot cubes (its ground and sale post cubes, the ones with a group) and every field's
/// object weapon cubes.
/// STILL-OPEN: a cube that is neither placed nor indexed (a map cube that is not a weapon or a plot cube, on a field that is not a house)
/// is away only in the cube map: no server we run lists one (the lift and the away list name weapon cubes), and indexing
/// every cube of every field for it would be a load and memory cost on each field.</item>
/// </list>
/// The layer lives as long as the field node: a field's world is built once, added once and freed when the field is left (it is
/// never re-parented), so a tree exit is the field's end. The run-time bodies in the NpcGroundSpace and TwoSidedSpace go with the
/// spaces (their Rids are freed on the exit; RemoveBody ignores a Rid it no longer holds) and are not made again on a re-entry.
/// A function cube's entity (its preset, or MS2FunctionCubeNIF of the install asset) is drawn as a preset cube's
/// (<see cref="FunctionCubeDrawn"/>), still: its state sequences and effects are CFunctionCubeObject's.
/// MS2FunctionCubeKFM and actor-preset function cubes are actors with their state sequences (FieldCubes.Animated.cs).
/// CreateCube makes the cube's entity as any scene entity (EntityWorldManager::FUN_1411ce7c0, entityworldmanager.cpp:253):
/// a model that animates itself (FieldProps.TakesModel: NiTransformController on its nodes) is built by world/FieldProps
/// (<see cref="Props"/>, FieldProps.BuildPlaced) and runs its controllers, and an entity whose preset sets Transparency is
/// in the camera fade (<see cref="Fade"/>, FieldFade.AddPlaced; the MS2CubeProp entity of an install asset sets it false).
/// GitHub issue #174: the Garden Party fence stood still and solid. A cube with a UGC look keeps the still copies (its
/// look draws on one of them).
/// A placed cube's see-through meshes are alpha objects keyed by their own bound (<see cref="Sort"/>). Deliberate difference: the
/// client's hardware instancing draws equal cubes as one object with one merged key; here each cube has its own.
/// A placed cube's shimmer meshes draw on the shimmer layer as a field entity's (<see cref="Build"/>). A fitting doll cube is
/// the FittingDollPC its FittingDoll spawn builds (FittingDollLayer), and the install's bare doll until then (FieldCubes.Dolls.cs).
/// STILL-OPEN: installs whose model does not resolve (counted in NoModel) are not
/// drawn; a placed cube is not in the trigger / fall-return lists; CCloneCube is not made; the rebuilt map cube's box is built from the model entity's flat defaults, not the map entity's own property overrides; the area
/// rule's group restore for a map cube with DisableCollision set in the map is not followed (its shapes are not built).
/// </summary>
public sealed partial class FieldCubes : Node
{
    /// <summary>The GeneratePhysX box's group (FieldBuilder.GeneratedBoxGroup, cubemapinformationservice_3.cpp:4343).</summary>
    const int BoxGroup = 9;

    readonly FieldBuilder fb;
    readonly CubeCellMap cells;
    readonly FlatLibrary flats;
    readonly Func<int, Ms2.Ui.Items.ItemData> itemOf;
    readonly Node3D parent;
    readonly Dictionary<int, Placed> placed = new();
    // the built mesh and glow material of a model mesh, shared by every placed cube that draws it
    readonly Dictionary<(ModelMesh, bool Traced), (Mesh Mesh, Material Glow)> meshes = new();
    // the map cubes a placed cube took (FieldBuilder.MapCubes keys), and those the area rule turned off
    readonly HashSet<int> mapTaken = new(), mapOut = new();
    // the rebuilt map cubes made outside the area while the house has an owner: not drawn, colliding (FUN_1410d0e30)
    readonly HashSet<int> mapUndrawn = new();
    // the map cubes whose draws are folded (hidden), and those whose shapes are disabled
    readonly HashSet<int> folded = new(), shapesOff = new();
    // the map cubes away until their respawn (FUN_1410caf20), and those of them out of collision too (not ground cubes)
    readonly HashSet<int> mapAway = new(), awayOff = new();
    // the map cubes the client rebuilt (FUN_1410be0c0): their own shapes stay off, the 150 box of the new entity collides instead
    readonly Dictionary<int, FieldBody> rebuilt = new();
    // the map cubes whose own world shapes are off (taken, outside the area, or replaced by the rebuilt box)
    readonly HashSet<int> ownOff = new();
    FieldBody walls;
    bool attached;
    /// <summary>The field's animated props (FieldContents.Props): a placed model that animates itself is built there; null: drawn
    /// still. Set before the layer enters the tree.</summary>
    public FieldProps Props { get; init; }
    /// <summary>The particle systems of the field's dynamic entities (world/FieldEffects.BuildParticles, by entity): a map cube's
    /// run as its own effect and hide with its away; null: none. Set before the layer enters the tree.</summary>
    public IReadOnlyDictionary<FieldEntity, Node3D> Particles { get; init; }
    /// <summary>The field's camera fade (BGTransparencyMgr): a placed target entity joins it; null: none fades. Set before the
    /// layer enters the tree.</summary>
    public FieldFade Fade { get; init; }
    /// <summary>The field's alpha sort: a placed cube's see-through meshes take their key there as the map's do; null: they keep
    /// Godot's own order. Set before the layer enters the tree.</summary>
    public AlphaSort Sort { get; init; }
    /// <summary>The session's lifts: a placed cube with the liftable byte is one of them (FieldCubes.Lifts.cs); null: none is. Set
    /// before the layer enters the tree.</summary>
    public LiftableObjects Lifts { get; init; }
    /// <summary>Called when a placed cube's drawn node is added, replaced or removed (cell key): lets
    /// <see cref="FieldInteractDraws.RefreshPlaced"/> keep a highlighted cube's outline in sync on rotate or late actor spawn.</summary>
    public Action<int> NodeChanged { get; set; }
    // the field's effect service and the common resource's regenerate_Cube and remove_Cube effects (Bind)
    IRegionSkillEffects effects;
    string regenerateEffect, removeEffect;

    sealed class Placed
    {
        public FieldEntity Entity;
        public Node3D Node;
        public FieldBody Body;
        public int Group;
        public Rid Ground, Overlap;
        // the area rule's draw and collision (FUN_1410c3670, DrawsPlacedAt), the away (FUN_1410caf20: undrawn, and out of
        // collision unless ground), and the layer the body is on now
        public bool Shown = true, Colliding = true, Away, AwayOff, LayerOn = true;
        // a generated box (property 0x38141815) and the group its function cube's state last wrote (FUN_141227cd0: 9 or 5, 0
        // none): the area and away writes after it put the box back in its own group or in 5, so they clear it
        public bool Generated;
        public int StateGroup;
        // the group the body's layer is on now (LayerOn)
        public int LayerGroup;
        // the NIF drawn (FieldCubes.Furniture.cs) and the last bone looked up on it, kept: the pose asks every frame
        public ModelData Model;
        public string BoneName;
        public UseFurnitureState.BoneFind BoneFound;
        public System.Numerics.Vector3 BonePos;
        public System.Numerics.Matrix4x4 BoneRot;
        // the z rotation it was made with and its node's transform then, the base of a turn in flight (TurnTo); YUp for a
        // KFM actor's root under the Y-up actor parent, which turns about +Y (MS2 +Z there)
        public float Rotation;
        public Transform3D Xf;
        // the z rotation drawn now, and the size against its own scale (Scales)
        public float Degrees, Size = 1f;
        public bool YUp;
        // the UGC look (CubeLooks.KeyOf) and the copy of its cubeTextureName mesh (CUgcManager::FUN_1418873c0)
        public string LookKey;
        public MultiMeshInstance3D LookTarget;
        // built by FieldProps (Props), not as the still copies
        public bool ByProps;
        // its see-through draws in the field's alpha sort (Sort); null: it has none
        public List<AlphaSort.Entry> Sorted;
        // a lift's cube: its draws, which its lift's state fades (FieldCubes.Lifts.cs); null: no lift's
        public TriggerFade.Target Lift;
        public int LiftId;
        // a fitting doll's cube before its spawn (FieldCubes.Dolls.cs)
        public bool Doll;
    }

    static readonly StringName CubeCanCastMeta = "ms2_cube_can_cast";

    /// <summary>Updates shadow casting on all currently placed still cubes when the shadow level changes live.</summary>
    public void ApplyShadowLevel(bool mapObjects)
    {
        fb.CastsShadows = mapObjects;
        foreach (var p in placed.Values)
        {
            if (p.ByProps || p.Node == null || !GodotObject.IsInstanceValid(p.Node)) continue;
            var setting = mapObjects && p.Entity != null && p.Entity.CastsShadow
                ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off;
            int count = p.Node.GetChildCount();
            for (int i = 0; i < count; i++)
                if (p.Node.GetChild(i) is MultiMeshInstance3D mm && mm.HasMeta(CubeCanCastMeta))
                    mm.CastShadow = setting;
        }
    }

    // CCubeMotionManager's rotate map (CubeTurns), advanced in _Process; applyTurn is TurnAt, made once
    readonly CubeTurns turns = new();
    System.Func<int, float, bool> applyTurn;

    /// <summary>CCubeMotionManager's scale map, which the build mode's craft fills (<see cref="CubeCraftState.Scales"/>); advanced
    /// in _Process.</summary>
    public CubeScales Scales { get; } = new();
    System.Action<int, float> applyScale;

    /// <summary>CCubeMotionManager::FUN_14115b500 (@0x14115b500, cubemotionmanager.cpp:284-287): a rotation tween is in
    /// flight for the cube at <paramref name="key"/>.</summary>
    public bool IsTurning(int key) => turns.TryAt(key, out _);

    /// <summary>The placed cubes drawn or collided now.</summary>
    public int Count => placed.Count;
    /// <summary>Placed cubes not drawn, by cause: function cube, no item data, no model.</summary>
    public int FunctionCubes, NoItem, NoModel;
    /// <summary>The cubes' draw parent (under the field's World: MS2 axes).</summary>
    public Node3D Root => parent;

    public FieldCubes(FieldBuilder fb, CubeCellMap cells, FlatLibrary flats, Func<int, Ms2.Ui.Items.ItemData> itemOf)
    {
        Name = "FieldCubes";
        this.fb = fb; this.cells = cells; this.flats = flats; this.itemOf = itemOf;
        Scales.BaseOf = key => !placed.ContainsKey(key) && this.fb.MapCubes.TryGetValue(key, out var c) ? (float)c.Entity.Scale : 1f;
        Scales.Started = UpdateAnimatedProcess;
        parent = new Node3D { Name = "Cubes" };
        fb.World.AddChild(parent);
    }

    /// <summary>The field's effect service and the common resource's effect paths: regenerate_Cube
    /// (<see cref="CubeCellMap.RegenerateEffectKey"/>) for a ground cube's return, remove_Cube
    /// (<see cref="CubeCellMap.RemoveEffectKey"/>) for a placed cube's removal; without them none plays.</summary>
    public void Bind(IRegionSkillEffects service, string regenerate, string remove)
    {
        effects = service;
        regenerateEffect = regenerate;
        removeEffect = remove;
    }

    public override void _EnterTree()
    {
        if (attached) return;
        attached = true;
        cells.Changed += OnChanged;
        cells.AreaApplied += OnArea;
        if (Dolls != null) Dolls.Spawned += OnDollSpawned;
        AttachLifts();   // before the cubes below: a lift cube is added as its lift stands
        if (cells.Functions != null) cells.Functions.StateChanged += OnCubeState;
        Net.ProfileImageService.Looks.Ready += OnLookReady;
        // what the map holds already (a LoadCubes or a LoadUgcMap before the field was ready)
        foreach (int key in fb.MapCubes.Keys)
            if (!cells.IsMapCubeAt(key)) SetMapCube(key, taken: true);
        foreach (var (key, item) in PlacedItems()) Add(key, item, cells.TryRotation(key, out var r) ? r : 0f);
        if (cells.Bounds != null) OnArea();
        // the cubes a 0x11 or a 0x1b sent away before the field was ready
        foreach (int key in cells.AwayKeys) SetAway(key, true);
        AttachPlan();   // the loaded house layout plan (FieldCubes.Plan)
    }

    // the field's end (see the class summary): the spaces free their run-time bodies themselves, nothing is rebuilt on a re-entry
    public override void _ExitTree()
    {
        if (!attached) return;
        attached = false;
        cells.Changed -= OnChanged;
        cells.AreaApplied -= OnArea;
        if (Dolls != null) Dolls.Spawned -= OnDollSpawned;
        DetachLifts();
        if (cells.Functions != null) cells.Functions.StateChanged -= OnCubeState;
        Net.ProfileImageService.Looks.Ready -= OnLookReady;
        ClearSets();   // the field's clear stops the set and house effects (:5519-5530)
        turns.Clear();
        Scales.Clear();
        DetachAnimatedTracker();
        DetachPlan();
    }

    List<(int, Ms2.Net.Packets.CubeItemInfo)> PlacedItems()
    {
        var list = new List<(int, Ms2.Net.Packets.CubeItemInfo)>(cells.PlacedKeys.Count);
        foreach (int key in cells.PlacedKeys)
            if (!placed.ContainsKey(key) && cells.TryCubeItemAtKey(key, out var item) && item.ItemId != 0) list.Add((key, item));
        return list;
    }

    void OnChanged(CubeChange c)
    {
        switch (c.Kind)
        {
            case CubeChangeKind.Placed: Scales.Remove(c.Key); Add(c.Key, c.Item, c.Rotation); NodeChanged?.Invoke(c.Key); break;
            case CubeChangeKind.Removed: PlayRemove(c.Key); Scales.Remove(c.Key); Remove(c.Key); NodeChanged?.Invoke(c.Key); break;
            case CubeChangeKind.Rotated:
                // the same entity turns (FUN_1410c2840): an out-of-area cube stays hidden and out of collision. The draw
                // turns from its z rotation now to the new one in 200 ms (AddRotate, CubeTurns); the collision takes the
                // new turn at once
                if (placed.TryGetValue(c.Key, out var was))
                {
                    bool shown = was.Shown, colliding = was.Colliding;
                    int stateGroup = was.StateGroup;
                    float from = turns.TryAt(c.Key, out float mid) ? mid : was.Rotation;
                    // a KFM function cube's actor is the cube's entity (cubemapinformationservice_3.cpp:2636-2642): the turn keeps
                    // it, with its sequence and state, at its base turned to the new rotation; the cube's bodies are made again
                    Node3D kept = was.YUp && was.Node != null && IsInstanceValid(was.Node) && animByCell.TryGetValue(c.Key, out var an)
                        && ReferenceEquals(an.Actor?.Root, was.Node) ? was.Node : null;
                    var keptXf = kept == null ? default
                        : new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(c.Rotation - was.Rotation)) * was.Xf.Basis, was.Xf.Origin);
                    Remove(c.Key, keepActor: kept != null);
                    Add(c.Key, c.Item, c.Rotation, kept, keptXf);
                    if (kept != null && !placed.ContainsKey(c.Key))
                    {
                        // no entity for the new rotation: the kept actor goes as Remove would have taken it
                        RemoveAnimatedCube(c.Key);
                        kept.GetParent()?.RemoveChild(kept);
                        kept.QueueFree();
                    }
                    if (placed.TryGetValue(c.Key, out var now))
                    {
                        now.Shown = shown;
                        now.Colliding = colliding;
                        if (now.Generated) now.StateGroup = stateGroup;
                        ApplyPlaced(now);
                        SizeAt(c.Key, Scales.FactorOf(c.Key));   // the same entity keeps its scale
                        if (from != c.Rotation)
                        {
                            turns.Add(c.Key, from, c.Rotation, CubeCellMap.RotateMilliseconds);
                            TurnTo(now, from);
                        }
                        else turns.Remove(c.Key);
                        UpdateAnimatedProcess();
                    }
                    if (kept == null || !placed.ContainsKey(c.Key)) NodeChanged?.Invoke(c.Key);
                }
                break;
            case CubeChangeKind.MapRemoved: Scales.Remove(c.Key); SetMapCube(c.Key, taken: true); break;
            case CubeChangeKind.MapRestored: SetMapCube(c.Key, taken: false); break;
            case CubeChangeKind.Away: SetAway(c.Key, true); break;
            case CubeChangeKind.Back: SetAway(c.Key, false); break;
            case CubeChangeKind.Regenerate: Regenerate(c.Key); break;
        }
        SetsChanged(c);   // the set items and house effect (FieldCubes.Sets.cs)
        // WorldService::FUN_141bc8e00: a cube's colliders going or switching group wake the bodies standing still (their
        // ground may have gone): CubeMapInformationService::RemovePhysXActor / RemovePhysActor / DestroyFloorPhysX
        // (cubemapinformationservice_3.cpp:1362, 1391, 1377) on a remove, and the away / back group switch
        // (SetEntityCollisionGroup's refresh, physxhelper.cpp:418). A placed cube adds ground and reports nothing.
        if (c.Kind is not (CubeChangeKind.Placed or CubeChangeKind.Regenerate)) Movement.SceneChange.Report();
    }

    /// <summary>The entity CreateCube makes for the item at the cell, with FUN_1410d0e30's properties; null for a function
    /// cube this layer does not draw (<see cref="FunctionCubeDrawn"/>) or an item with no install model. A null counts in
    /// <see cref="NoItem"/>, <see cref="FunctionCubes"/> or <see cref="NoModel"/> unless <paramref name="count"/> is off
    /// (the layout plan's look-ups, which are no placed cubes).</summary>
    internal FieldEntity EntityOf(int key, int itemId, float rotation, out Ms2.Ui.Items.ItemData d, bool count = true, bool doll = false)
    {
        d = itemOf(itemId);
        if (d == null) { if (count) NoItem++; return null; }
        // HasFunctionCube (:2619): the function cube's entity, its preset or MS2FunctionCubeKFM / NIF (:2640-2650)
        string library = "MS2CubeProp";
        bool animatedFuncCube = false;
        if (d.InstallObjCode != 0 && cells.InstallObjectOf?.Invoke(itemId) is { Object.Cube.Enabled: true } fc)
        {
            if (!doll && !FunctionCubeDrawn(fc.Object.Cube, d.InstallPreset)) { if (count) FunctionCubes++; return null; }
            animatedFuncCube = fc.Object.Cube.UseKfm != 0;
            library = animatedFuncCube ? "MS2FunctionCubeKFM" : "MS2FunctionCubeNIF";
        }
        var (x, y, z) = CubeCell.Unpack(key);
        var raw = new XEntity { Id = "cube" + key.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        FlatModel flat;
        if (!string.IsNullOrEmpty(d.InstallPreset))
        {
            flat = flats.Get(d.InstallPreset);
            raw.ModelName = d.InstallPreset;
        }
        else
        {
            flat = flats.Get(library);
            raw.ModelName = library;
        }
        if (flat == null) { if (count) NoModel++; return null; }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        raw.Props["Position"] = string.Format(inv, "{0}, {1}, {2}", x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size);
        raw.Props["Rotation"] = string.Format(inv, "0, 0, {0}", rotation);
        raw.Props["Scale"] = "1";
        if (d.InstallGeneratePhysX != 0)
        {
            raw.Props["GeneratePhysX"] = "True";
            var dim = d.InstallPhysXDimension;
            if (dim != System.Numerics.Vector3.Zero) raw.Props["GeneratePhysXDimension"] = string.Format(inv, "{0}, {1}, {2}", dim.X, dim.Y, dim.Z);
        }
        if (!string.IsNullOrEmpty(d.InstallMapAttribute)) raw.Props["MapAttribute"] = d.InstallMapAttribute;
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    /// <summary>
    /// Whether this layer draws a function cube's entity as CreateCube makes it (cubemapinformationservice_3.cpp:2619-2665):
    /// its install preset, else MS2FunctionCubeNIF named "urn:gamebryo-scenegraph:" + the install asset's stem
    /// (FUN_1410b77e0, :1674-1700), a NIF drawn as a preset cube's. Not drawn: a fitting doll (FUN_1407072e0, objectdata.cpp:420:
    /// ControlType 3 with UiFunction 2, its FittingDollData entity, :2624-2632; a placed one before its spawn is, FieldCubes.Dolls.cs), an InstallNPC cube (kind 0xb, whose entity
    /// CreateCube makes invisible, IsVisible 0xa0b6b179 false, :2660-2663), and a KFM one (UsesKfm, objectdata.cpp:407, an
    /// MS2FunctionCubeKFM actor; an actor preset likewise, <see cref="EntityOf"/>), which the actor spawner draws instead
    /// (FieldCubes.Animated.cs).
    /// </summary>
    internal static bool FunctionCubeDrawn(Ms2.Formats.World.ObjectData.FunctionCube cube, string preset)
    {
        if (IsDoll(cube)) return false;
        if (cube.ControlType == 0xb) return false;
        return true;
    }

    /// <summary>The group FUN_1410d0e30 puts the cube's PhysX in: the install's propCollisionGroup, 9 for 0 (fieldA8), when
    /// that is 8 or 9; else the entity's own PropCollisionGroup.</summary>
    internal static int GroupOf(Ms2.Ui.Items.ItemData d, FieldEntity e)
    {
        int a8 = d.InstallPropCollisionGroup == 0 ? 9 : d.InstallPropCollisionGroup;
        return a8 is 8 or 9 ? a8 : (int)e.Number("PropCollisionGroup");
    }

    void Add(int key, Ms2.Net.Packets.CubeItemInfo item, float rotation, Node3D keptActor = null, Transform3D keptXf = default)
    {
        if (item == null || placed.ContainsKey(key)) return;
        bool doll = IsDoll(item.ItemId);
        if (doll && DollSpawnedAt(key)) { FunctionCubes++; return; }   // the spawn's doll is the cube's entity (FittingDollLayer)
        var e = EntityOf(key, item.ItemId, rotation, out var d, doll: doll);
        if (e == null) return;
        // plot mode 1's doll from the item alone: a pc, none of the install's shapes
        var pcDoll = doll && cells.PlotMode == 1 ? PlannerDoll(e, item.ItemId) : null;
        var me = pcDoll != null ? null : fb.PlacedModel(e, d.InstallAsset);
        bool isKfmFunc = e.Raw.ModelName == "MS2FunctionCubeKFM" || (e.Flat != null && e.Flat.Mixins.Contains("Actor"));
        bool generate = d.InstallGeneratePhysX != 0 && pcDoll == null;
        if (me == null && pcDoll == null && !isKfmFunc && !generate) { NoModel++; return; }
        var p = new Placed { Entity = e, Group = GroupOf(d, e), Generated = generate };
        bool lift = Lifts != null && cells.TryTraits(key, out var traits) && traits.Lift;
        List<FieldBuilder.FadeDraw> liftDraws = null;
        p.LayerGroup = p.Group;
        if (generate) p.StateGroup = cells.Functions?.AtCell(key)?.CollisionGroup ?? 0;
        var xf = ModelBuilder.ToGodot(e.Transform);
        p.Doll = doll;
        if (pcDoll != null) p.Node = pcDoll;
        else if (isKfmFunc && keptActor != null)
        {
            // a rotate's kept actor (OnChanged), at its base for the new rotation
            p.Node = keptActor;
            keptActor.Transform = keptXf;
        }
        else if (isKfmFunc) p.Node = TrySpawnAnimatedFunctionCube(key, e, d, item);
        if (p.Node == null && me != null)
        {
            string look = CubeLooks.KeyOf(item);
            var target = look != null ? CubeLooks.MeshOf(me.Data, d.UccMesh) : null;
            if (target == null && me.Elsewhere && Props?.BuildPlaced(me.Key, e, parent, fb.TracedEntities.Contains(e)) is { } built)
            {
                p.Node = built;
                p.ByProps = true;
                Fade?.AddPlaced(e, null, byProps: true);
            }
            else
            {
                bool fades = Fade != null && FieldBuilder.IsFadeTarget(e);
                var fadeDraws = fades || lift ? new List<FieldBuilder.FadeDraw>() : null;
                p.Node = Draw(e, me, xf, target, out p.LookTarget, fadeDraws, ref p.Sorted);
                if (p.Sorted != null && Sort != null)
                    foreach (var o in p.Sorted) Sort.Add(o);
                if (p.Node != null && fades) Fade.AddPlaced(e, fadeDraws, byProps: false);
                if (lift) liftDraws = fadeDraws;
            }
            p.Model = me.Data;
            if (p.LookTarget != null)
            {
                p.LookKey = look;
                ApplyLook(key, p, download: true);
            }
        }
        if (p.Node == null && !generate) { NoModel++; return; }
        p.Rotation = p.Degrees = rotation;
        if (p.Node != null)
        {
            p.Xf = p.Node.Transform;
            p.YUp = animByCell.TryGetValue(key, out var an) && ReferenceEquals(an.Actor.Root, p.Node);
        }
        p.Shown = cells.DrawsPlacedAt(key);

        var tag = new ShapeTag(e.Get("MapAttribute") ?? "", p.Group, Cell: FieldBuilder.CellOf(e), CoupleBlocked: Ms2.Ui.Skills.CoupleEmotionCast.EntityRefusesPlacement(e),
            Cube: d.InstallCubeProp != 0);
        var bodies = fb.Bodies;
        if (generate)
        {
            var (c, dim, rotZ) = FieldCollision.GeneratedBox(e);
            var at = new Transform3D(new Basis(Vector3.Back, Mathf.DegToRad((float)rotZ)), new Vector3((float)c.X, (float)c.Y, (float)c.Z));
            var box = fb.BoxOf(new Vector3((float)dim.X, (float)dim.Y, (float)dim.Z));
            p.Body = bodies.Create(1u << p.Group, 0, p.Group);
            bodies.Add(p.Body, box, at, tag);
            p.Ground = fb.NpcGround.AddBody(box, at);
        }
        else if (me != null && me.Collision.Count > 0 && FieldCollision.NifPhysX(e))
        {
            // the NIF's own PhysX meshes (PropService::AddPhysXPropToPropData), in the cube's group
            p.Body = bodies.Create(GroupLayer(p.Group), p.Group == 0 ? 1u : 0u, p.Group);
            p.Overlap = fb.TwoSided.AddBody(1u << p.Group);
            for (int i = 0; i < me.Collision.Count; i++)
            {
                bodies.Add(p.Body, me.Collision[i], xf, tag);
                fb.TwoSided.AddShape(p.Overlap, me.Overlap[i], xf);
                if (i == 0) p.Ground = fb.NpcGround.AddBody(me.Collision[i], xf);
                else fb.NpcGround.AddShape(p.Ground, me.Collision[i], xf);
            }
        }
        // a cube away already (sent away before the layer attached)
        p.Away = cells.IsAway(key);
        p.AwayOff = p.Away && !cells.AwayCollides(key);
        if (lift) AddLift(key, p, liftDraws);
        ApplyPlaced(p);
        placed[key] = p;
    }

    // a turn in flight: the node at its base transform turned by the z rotation's difference from the one it was made with
    void TurnTo(Placed p, float degrees)
    {
        p.Degrees = degrees;
        if (p.Node == null) return;
        var turn = new Basis(p.YUp ? Vector3.Up : Vector3.Back, Mathf.DegToRad(degrees - p.Rotation));
        p.Node.Transform = new Transform3D((turn * p.Xf.Basis).Scaled(new Vector3(p.Size, p.Size, p.Size)), p.Xf.Origin);
        if (p.Sorted != null && Sort != null)
            foreach (var o in p.Sorted) Sort.Moved(o);
    }

    // CubeTurns' apply: false once the cube is gone (Update drops the turn)
    bool TurnAt(int key, float degrees)
    {
        if (!placed.TryGetValue(key, out var p)) return false;
        TurnTo(p, degrees);
        return true;
    }

    // CubeScales' apply: the cube, placed or the map's, drawn that much of its own size about its origin; the collision stays
    void SizeAt(int key, float size)
    {
        if (placed.TryGetValue(key, out var p))
        {
            if (p.Size == size) return;
            p.Size = size;
            TurnTo(p, p.Degrees);
        }
        else if (!folded.Contains(key) && fb.MapCubes.TryGetValue(key, out var c)) DrawMap(c, size);
    }

    static void DrawMap(FieldBuilder.MapCube c, float size)
    {
        var scale = new Vector3(size, size, size);
        foreach (var (mm, at, xf) in c.Draws)
            InstanceRows.SetTransform(mm, at, size == 1f ? xf : new Transform3D(xf.Basis.Scaled(scale), xf.Origin));
    }

    // drawn when the area shows it and it is not away; in collision when the area keeps it and the away does not take it:
    // group 5 (out) or the cube's own group (in), no query takes group 5, so out is no layer; a generated cube's function cube
    // state wrote 9 or 5 after them (FUN_141227cd0, StateGroup). Deliberate difference: the client's state write of 9 on a cube
    // the area rule took out puts it back in collision until the next area pass; here the area's off wins (only a plot resize
    // racing a state change reaches it, and the cube is undrawn and out of the plot then)
    void ApplyPlaced(Placed p)
    {
        if (p.Node != null) p.Node.Visible = p.Shown && !p.Away;
        bool on = p.Colliding && !p.AwayOff && p.StateGroup != 5;
        int group = p.StateGroup == 9 ? 9 : p.Group;
        if (p.LayerOn == on && p.LayerGroup == group) return;
        p.LayerOn = on;
        p.LayerGroup = group;
        if (p.Body != null) p.Body.CollisionLayer = on ? GroupLayer(group) : 0u;
        if (p.Overlap.IsValid) fb.TwoSided.SetBodyLayer(p.Overlap, on ? 1u << group : 0u);
    }

    // FUN_141226c20's FUN_141227cd0 (functioncubeobject.cpp:988-1001): a function cube's still state puts its generated box in
    // group 9 or 5 (FunctionCubes.CollisionGroupOf); a cube without a generated entity is left as it is
    void OnCubeState(Ms2.Ui.FunctionCubes.Cube c)
    {
        if (c == null || c.CollisionGroup == 0 || !placed.TryGetValue(c.CellKey, out var p) || !p.Generated) return;
        p.StateGroup = c.CollisionGroup;
        ApplyPlaced(p);
    }

    // FieldBuilder's group bodies: group 0 on the StaticBody3D default layer 1, group n on bit n
    static uint GroupLayer(int group) => group == 0 ? 1u : 1u << group;

    Node3D Draw(FieldEntity e, FieldBuilder.ModelEntry me, Transform3D xf, ModelMesh lookMesh, out MultiMeshInstance3D lookTarget,
                List<FieldBuilder.FadeDraw> fadeDraws, ref List<AlphaSort.Entry> sorted)
    {
        var node = Build(e, me, xf, lookMesh, out lookTarget, ref sorted, fadeDraws);
        if (node != null) parent.AddChild(node);
        return node;
    }

    /// <summary>
    /// The model CKfmCubeGuide::LoadAsset (cubecraft_3.cpp:328-339) makes for a preset item's guide: the preset's own entity
    /// as an MS2MeshNoPhysX (its mesh, no PhysX) at the origin, unparented, for the caller to hang. Null for an item with no
    /// preset, a preset this library has no entity for or one whose model does not load. An actor preset (GetModelAsset's
    /// isActor, :331-333) is an MS2Actor: its KfmAsset's actor (<see cref="KfmNameOf"/>, as a placed preset function cube's),
    /// made at the origin with no rotation and scale 1 (FUN_1411ce7c0's ZERO, ZERO, 1.0f) and playing its InitialSequence;
    /// null before the field's actor spawner is bound. Either way the model comes back in godot space (Y-up), as an install
    /// asset's guide (ModelBuilder.Build) and a spawned actor do: a mesh preset's parts are in file space (Z-up, which the
    /// placed cubes get from the field's World), so they hang under the same Z-up to Y-up turn, below a root left at
    /// identity for the holder; without it the held and lifted furnishing was tipped 90 degrees about its x axis (a bed
    /// stood on end).
    /// </summary>
    public Node3D PresetGuideModel(int itemId)
    {
        var d = itemOf(itemId);
        if (d == null || string.IsNullOrEmpty(d.InstallPreset)) return null;
        var flat = flats.Get(d.InstallPreset);
        if (flat == null) return null;
        var raw = new XEntity { Id = "guide" + itemId.ToString(System.Globalization.CultureInfo.InvariantCulture), ModelName = d.InstallPreset };
        var e = new FieldEntity { Raw = raw, Flat = flat };
        if (flat.Mixins.Contains("Actor")) return PresetGuideActor(e, d);
        var me = fb.PlacedModel(e, d.InstallAsset);
        List<AlphaSort.Entry> unsorted = null;
        if (me == null || Build(e, me, FieldBuilder.ZupToYup, null, out _, ref unsorted) is not { } parts) return null;
        var model = new Node3D();   // the root stays the holder's to set (CarriedModel.OnPoint, the lift node's scale)
        model.AddChild(parts);
        return model;
    }

    /// <summary>CKfmCubeGuide::LoadAsset's MS2Actor (cubecraft_3.cpp:333-336): the preset's actor, out of its holder for the
    /// caller to hang (CKfmCubeGuide::vfunc_1 keeps it at its parent node's world translate and rotation, :343-350).</summary>
    Node3D PresetGuideActor(FieldEntity e, Ms2.Ui.Items.ItemData d)
    {
        if (spawner == null) return null;
        string kfm = KfmNameOf(e, d);
        if (string.IsNullOrEmpty(kfm)) return null;
        e.Raw.Props["Position"] = "0, 0, 0";
        e.Raw.Props["Rotation"] = "0, 0, 0";
        e.Raw.Props["Scale"] = "1";
        var holder = new Node3D();
        var actor = spawner.PlaceSpawned(holder, e, kfm);
        if (actor?.Root is not { } root) { holder.Free(); return null; }
        holder.RemoveChild(root);
        holder.Free();
        return root;
    }

    /// <summary>A placed cube's meshes, one MultiMesh copy each, under a new node at <paramref name="xf"/>; null when none draws.
    /// <paramref name="lookTarget"/>: the colour copy of <paramref name="lookMesh"/> (a UGC look's mesh), null without one.
    /// <paramref name="fadeDraws"/>, when given, gets each colour copy as the camera fade's draw (FieldFade.AddPlaced).
    /// <paramref name="sorted"/> gets the see-through draws' alpha keys, made only when there is one: ComputeDepth's world bound,
    /// a shell composite's box centre, the glow as its colour (FieldBuilder's SortBlended).</summary>
    Node3D Build(FieldEntity e, FieldBuilder.ModelEntry me, Transform3D xf, ModelMesh lookMesh, out MultiMeshInstance3D lookTarget,
                 ref List<AlphaSort.Entry> sorted, List<FieldBuilder.FadeDraw> fadeDraws = null)
    {
        lookTarget = null;
        var node = new Node3D { Transform = xf };
        var color = FieldBuilder.ColorOf(e);
        bool shadows = fb.CastsShadows && e.CastsShadow;
        int drawn = 0;
        bool traced = fb.TracedEntities.Contains(e);   // a traced lamp's parts (FieldBuilder.BuildFieldMesh)
        foreach (var (mesh, local) in me.Meshes)
        {
            if (!meshes.TryGetValue((mesh, traced), out var built)) meshes[(mesh, traced)] = built = (fb.BuildFieldMesh(mesh, traced), fb.GlowOf(mesh));
            if (mesh.Shimmer)
            {
                // a shimmer mesh is never drawn as colour (ms2renderlistprocessor.cpp:198, :693), for a placed cube's entity
                // as for a field one (FieldBuilder): one draw of its field_lit SHIMMER form on the shimmer layer, no shadow,
                // watched with the copy's translate for fastshimmer mode 1's near test; a glow map's mask joins the glow pass
                var sm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = built.Mesh, InstanceCount = 1 };
                InstanceRows.SetTransform(sm, 0, local);
                InstanceRows.SetColor(sm, 0, color);
                var shim = new MultiMeshInstance3D { Multimesh = sm, Layers = Field.ShimmerLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                node.AddChild(shim);
                ShimmerPass.Watch(shim, sm.GetAabb(), new[] { local.Origin });
                if (built.Glow != null)
                {
                    var sg = new MultiMeshInstance3D { Multimesh = sm, Layers = GlowPass.Bit, MaterialOverride = built.Glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                    node.AddChild(sg);
                    (sorted ??= new()).Add(SortEntry(sg, mesh, local, e));
                }
                drawn++;
                continue;
            }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = built.Mesh, InstanceCount = 1 };
            InstanceRows.SetTransform(mm, 0, local);
            InstanceRows.SetColor(mm, 0, color);
            // one copy: its box is the cube's own, so the colour draw casts the sun shadow itself (the static batches use
            // per-cell twins only because a MultiMesh is culled as a whole)
            bool canCast = !mesh.AlphaBlendOn && !mesh.NoShadow;
            bool casts = shadows && canCast;
            var colour = new MultiMeshInstance3D { Multimesh = mm, Layers = 1u | Field.KeyLit(mesh), CastShadow = casts ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off };
            if (canCast) colour.SetMeta(CubeCanCastMeta, true);
            node.AddChild(colour);
            fadeDraws?.Add(new FieldBuilder.FadeDraw { Mm = mm, Index = 0, Mesh = mesh, Parent = node, Caster = canCast ? colour : null });
            // a skinned mesh is drawn as its posed copy (FieldBuilder's model asset): the same name under the same node
            if (lookTarget == null && lookMesh != null && (ReferenceEquals(mesh, lookMesh) || (mesh.Name == lookMesh.Name && mesh.ParentBone == lookMesh.ParentBone)))
                lookTarget = colour;
            if (mesh.AlphaBlendOn) (sorted ??= new()).Add(SortEntry(colour, mesh, local, e));
            if (built.Glow != null)
            {
                var gn = new MultiMeshInstance3D { Multimesh = mm, Layers = GlowPass.Bit, MaterialOverride = built.Glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                node.AddChild(gn);
                if (mesh.AlphaBlendOn) sorted.Add(SortEntry(gn, mesh, local, e));
            }
            drawn++;
        }
        if (drawn == 0) { node.Free(); return null; }
        return node;
    }

    static AlphaSort.Entry SortEntry(GeometryInstance3D node, ModelMesh mesh, Transform3D local, FieldEntity e)
    {
        if (mesh.Bound is not { } b || FieldBuilder.IsShell(e)) return new AlphaSort.Entry { Node = node, Composite = true };
        return new AlphaSort.Entry { Node = node, OnNode = true, Center = local * new Vector3(b[0], b[1], b[2]), Radius = local.Basis.Scale.X * b[3] };
    }

    /// <summary>
    /// CUgcManager::FUN_1418873c0 (ugcmanager_4.cpp:2209-2240): the look's texture as the decal of the cube's cubeTextureName
    /// mesh (<see cref="CubeLookDraw"/>); without it, <paramref name="download"/> starts DownloadCubeLook for the cube's entity
    /// (its cell key here), whose <see cref="CubeLooks.Ready"/> applies it (<see cref="OnLookReady"/>).
    /// </summary>
    void ApplyLook(int key, Placed p, bool download)
    {
        var tex = Net.ProfileImageService.LookTexture(CubeLooks.FileName(p.LookKey));
        if (tex != null) CubeLookDraw.Apply(p.LookTarget, tex);
        else if (download) Net.ProfileImageService.Looks.Download(p.LookKey, key);
    }

    // CUgcDownloadCube::ProcessResult: each cube that asked (FUN_1410b8c90(entity id)->FUN_1408b51d0) gets its look again;
    // a cube replaced since by another look keeps that one
    void OnLookReady(string look, IReadOnlyList<long> ids)
    {
        for (int i = 0; i < ids.Count; i++)
            if (ids[i] is >= int.MinValue and <= int.MaxValue && placed.TryGetValue((int)ids[i], out var p)
                && p.LookTarget != null && GodotObject.IsInstanceValid(p.LookTarget) && p.LookKey == look)
                ApplyLook((int)ids[i], p, download: false);
    }

    // FUN_1410c1910 (cubemapinformationservice_3.cpp:5226-5230): a placed cube leaving f98 plays m_strRemoveEffect at its
    // entity (object kind 7), before the entity goes
    void PlayRemove(int key)
    {
        if (effects == null || string.IsNullOrEmpty(removeEffect) || !placed.TryGetValue(key, out var p) || p.Entity == null) return;
        effects.Insert(removeEffect, p.Entity.Transform, false, 0, Ms2.Audio.SoundMusicEffectState.CasterBackground);
    }

    // keepActor: a rotate keeps the KFM actor node and its animated entry (OnChanged)
    void Remove(int key, bool keepActor = false)
    {
        // the cube's turn goes with it: a replace is a new entity, whose turn CCubeMotionManager::Update drops
        // (cubemotionmanager.cpp:241-327); a rotate reads its from before this and starts a new turn after
        turns.Remove(key);
        if (!keepActor) RemoveAnimatedCube(key);
        if (!placed.Remove(key, out var p)) return;
        if (p.Lift != null) lifted.Stop(p.LiftId, p.Lift, true);   // a fade's copies, and the instances before the node goes
        Fade?.RemovePlaced(p.Entity);
        if (p.Sorted != null && Sort != null)
            foreach (var o in p.Sorted) Sort.Remove(o);
        if (p.ByProps) Props?.Forget(p.Entity);
        if (p.Node != null && !keepActor) { p.Node.GetParent()?.RemoveChild(p.Node); p.Node.QueueFree(); }   // a KFM actor sits under the actor parent
        if (p.Body != null) fb.Bodies.Remove(p.Body);
        if (p.Ground.IsValid) fb.NpcGround.RemoveBody(p.Ground);
        if (p.Overlap.IsValid) fb.TwoSided.RemoveBody(p.Overlap);
    }

    // the map cube at the key: taken by a placed cube (or back), then shown with its collision unless either holds
    void SetMapCube(int key, bool taken)
    {
        if (!fb.MapCubes.TryGetValue(key, out var c)) return;
        if (taken) mapTaken.Add(key); else mapTaken.Remove(key);
        // the away went with the cube that left (CubeCellMap drops it); a rebuilt cube is a new entity, not away
        mapAway.Remove(key);
        awayOff.Remove(key);
        // FUN_1410be0c0 makes a new entity, colliding until the next area rule; FUN_1410d0e30 (:3741-3753) leaves it
        // undrawn (instancing off, IsVisible false) when IsCellInBounds fails, its collision kept
        mapUndrawn.Remove(key);
        if (taken) DropRebuilt(key);
        else
        {
            mapOut.Remove(key);
            if (!cells.DrawsPlacedAt(key)) mapUndrawn.Add(key);
            Rebuild(key, c);
        }
        ShowMap(key, c);
    }

    // FUN_1410be0c0 + FUN_1410d0e30 (:3715-3737): the map cube's model entity made again at the stored position and rotation
    // (SetPropertyValue 0x68c7c29d = pCell->m_rot, :4208), with GeneratePhysX of a 150 cube (field6c = 1, offset 150, :4218-4219):
    // a box in group 9 in place of the shapes the map cube had (its own dimension, NIF meshes, DisableCollision)
    void Rebuild(int key, FieldBuilder.MapCube c)
    {
        if (rebuilt.ContainsKey(key)) return;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var p = c.Entity.Position;
        var raw = new XEntity { Id = "cube" + key.ToString(inv), ModelName = c.Entity.Raw.ModelName };
        raw.Props["Position"] = string.Format(inv, "{0}, {1}, {2}", p.X, p.Y, p.Z);
        raw.Props["Rotation"] = string.Format(inv, "0, 0, {0}", c.Entity.RotationDeg.Z);
        raw.Props["Scale"] = "1";
        raw.Props["GeneratePhysX"] = "True";
        var e = new FieldEntity { Raw = raw, Flat = c.Entity.Flat };
        var (centre, dim, rotZ) = FieldCollision.GeneratedBox(e);
        var at = new Transform3D(new Basis(Vector3.Back, Mathf.DegToRad((float)rotZ)), new Vector3((float)centre.X, (float)centre.Y, (float)centre.Z));
        var body = fb.Bodies.Create(GroupLayer(BoxGroup), 0, BoxGroup);
        fb.Bodies.Add(body, fb.BoxOf(new Vector3((float)dim.X, (float)dim.Y, (float)dim.Z)), at,
            new ShapeTag(e.Get("MapAttribute") ?? "", BoxGroup, Cell: FieldBuilder.CellOf(e), CoupleBlocked: Ms2.Ui.Skills.CoupleEmotionCast.EntityRefusesPlacement(e), Cube: true));
        rebuilt[key] = body;
    }

    // the rebuilt entity goes when a placed cube takes the key (the client destroys the cube at the cell)
    void DropRebuilt(int key)
    {
        if (rebuilt.Remove(key, out var b)) fb.Bodies.Remove(b);
    }

    // FUN_1410caf20 / FUN_1410c9db0 (cubemapinformationservice_3.cpp:3135-3160, :3639-3676) on the cube at the key, the placed
    // one or the map one: away, its instance and IsVisible are off and a cube that is not ground leaves collision (group 5);
    // back, both return (its PropCollisionGroup)
    void SetAway(int key, bool isAway)
    {
        if (placed.TryGetValue(key, out var p))
        {
            p.Away = isAway;
            p.AwayOff = isAway && !cells.AwayCollides(key);
            // a cube that is not ground takes group 5 away and its PropCollisionGroup back (:3153-3156, :3666-3670)
            if (!cells.AwayCollides(key)) p.StateGroup = 0;
            ApplyPlaced(p);
            return;
        }
        if (!fb.MapCubes.TryGetValue(key, out var c)) return;
        if (isAway && !cells.IsMapCubeAt(key)) return;   // a placed cube the layer does not draw holds the key
        if (isAway)
        {
            mapAway.Add(key);
            if (!cells.AwayCollides(key)) awayOff.Add(key);
        }
        else
        {
            mapAway.Remove(key);
            awayOff.Remove(key);
        }
        ShowMap(key, c);
    }

    void ShowMap(int key, FieldBuilder.MapCube c)
    {
        bool present = !mapTaken.Contains(key) && !mapOut.Contains(key);
        bool on = present && !awayOff.Contains(key);
        bool draw = present && !mapUndrawn.Contains(key) && !mapAway.Contains(key);
        // a folded instance keeps its origin and has a zero basis: drawn as nothing, its index and the batch stay
        // a cube whose model animates itself is drawn as a props node instead (FieldProps.TakesModel), and a dynamic cube's
        // particle systems (the lit drums' fuse sparks) run as their own effect: both hidden with the fold, as the away hides the
        // cube's whole node (FUN_1410caf20, cubemapinformationservice_3.cpp:3135-3160)
        if (draw ? folded.Remove(key) : folded.Add(key))
        {
            DrawMap(c, draw ? Scales.FactorOf(key) : 0f);
            Props?.SetAway(c.Entity, !draw);
            if (Particles != null && Particles.TryGetValue(c.Entity, out var fx)) FieldEffects.Show(fx, draw);
        }
        // the cube's collision (the map cube's, or the rebuilt one's) is on with the cube; the server's ground (the npc ground
        // shapes) follows it
        if (on ? shapesOff.Remove(key) : shapesOff.Add(key))
            foreach (int g in c.Ground) fb.NpcGround.SetShapeDisabled(g, !on);
        if (rebuilt.TryGetValue(key, out var body)) body.CollisionLayer = on ? GroupLayer(BoxGroup) : 0u;
        bool own = on && !rebuilt.ContainsKey(key);
        if (own ? ownOff.Remove(key) : ownOff.Add(key))
        {
            foreach (var (b, shape) in c.Shapes) b.SetShapeDisabled(shape, !own);
            foreach (var (group, shape) in c.Overlaps) fb.TwoSided.SetShapeDisabled(group, shape, !own);
        }
    }

    // FUN_1410c9db0 (:3652-3658): a ground cube's return plays m_strCubeEffect at its entity's scene node, object kind 7
    void Regenerate(int key)
    {
        if (effects == null || string.IsNullOrEmpty(regenerateEffect)) return;
        var e = placed.TryGetValue(key, out var p) ? p.Entity : fb.MapCubes.TryGetValue(key, out var c) ? c.Entity : null;
        if (e == null) return;
        effects.Insert(regenerateEffect, e.Transform, false, 0, Ms2.Audio.SoundMusicEffectState.CasterBackground);
    }

    /// <summary>FUN_1410c3670's loop and walls, after <see cref="CubeCellMap.ApplyArea"/> set the box.</summary>
    void OnArea()
    {
        foreach (int key in cells.MapCellKeys)
        {
            bool on = cells.ShowsMapCell(key);
            if (placed.TryGetValue(key, out var p))
            {
                // the rule writes the group only on a change (0x7e5f4195: 5 going out, PropCollisionGroup coming in, :4757-4778)
                if (p.Colliding != on) p.StateGroup = 0;
                p.Shown = on;
                p.Colliding = on;
                ApplyPlaced(p);
            }
            if (fb.MapCubes.TryGetValue(key, out var c))
            {
                // the rule sets IsVisible either way (:4766 / :4781), so an undrawn rebuilt cube follows it from here
                if (on) mapOut.Remove(key); else mapOut.Add(key);
                mapUndrawn.Remove(key);
                ShowMap(key, c);
            }
        }
        BuildWalls();
        Movement.SceneChange.Report();   // FUN_1410c3670's end (cubemapinformationservice_3.cpp:4795)
    }

    void BuildWalls()
    {
        if (walls != null) { fb.Bodies.Remove(walls); walls = null; }
        if (cells.Bounds is not { } b) return;
        walls = fb.Bodies.Create(1u << HomeArea.WallGroup, 0, HomeArea.WallGroup);
        foreach (var w in HomeArea.Walls(b, cells.Height))
            fb.Bodies.Add(walls, fb.BoxOf(new Vector3(w.Size.X, w.Size.Y, w.Size.Z)),
                new Transform3D(Basis.Identity, new Vector3(w.Centre.X, w.Centre.Y, w.Centre.Z)), new ShapeTag(null));
    }

    /// <summary>For the scene check: the map cube at <paramref name="key"/> is away (<see cref="CubeChangeKind.Away"/>).</summary>
    public bool MapAway(int key) => mapAway.Contains(key);
    /// <summary>For the scene check: the map cube at <paramref name="key"/> is drawn (its instances not folded).</summary>
    public bool MapDrawn(int key) => !folded.Contains(key);

    /// <summary>For the scene check: the instances of the map cube at <paramref name="key"/> with the transform the build gave them.</summary>
    public IReadOnlyList<(MultiMesh Mm, int Index, Transform3D Xf)> MapCubeDraws(int key) => fb.MapCubes.TryGetValue(key, out var c) ? c.Draws : null;
    /// <summary>For the scene check: the map cube at <paramref name="key"/> collides (its shapes not disabled).</summary>
    public bool MapColliding(int key) => !shapesOff.Contains(key);

    /// <summary>The rebuilt map cube's body at the key (tests), null without one.</summary>
    public FieldBody RebuiltAt(int key) => rebuilt.TryGetValue(key, out var b) ? b : null;
    /// <summary>For the scene check: the map cube's own shapes at <paramref name="key"/> collide (not taken, not outside the
    /// area, not replaced by the rebuilt box).</summary>
    public bool MapOwnColliding(int key) => !ownOff.Contains(key);

    /// <summary>For the scene check: the placed cube at <paramref name="key"/> is in collision (null: no placed cube).</summary>
    public bool? PlacedColliding(int key) => placed.TryGetValue(key, out var p) ? p.LayerOn : null;

    /// <summary>The placed cube's draw node at the key (tests), null without one.</summary>
    public Node3D NodeAt(int key) => placed.TryGetValue(key, out var p) ? p.Node : null;
    /// <summary>The placed cube's body at the key (tests), null without one.</summary>
    public FieldBody BodyAt(int key) => placed.TryGetValue(key, out var p) ? p.Body : null;
    /// <summary>The placed cube's entity at the key (its preset's or NIF's), null for none.</summary>
    public FieldEntity EntityAt(int key) => placed.TryGetValue(key, out var p) ? p.Entity : null;
    /// <summary>The placed cube at the key is drawn by world/FieldProps (a self-animating model).</summary>
    public bool ByPropsAt(int key) => placed.TryGetValue(key, out var p) && p.ByProps;
    /// <summary>The area walls' body (tests), null before the rule.</summary>
    public FieldBody Walls => walls;
}
