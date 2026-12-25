using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Pixels;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// Builds a field from its entity set: one MultiMesh per (model, mesh) for the visible NIF entities, and static
/// colliders: each NIF's own PhysX meshes (none for a GeneratePhysX entity), the generated box of a GeneratePhysX entity, and PhysXWhitebox boxes,
/// as physics server bodies (<see cref="FieldBodies"/>, a hit's shape tag in <see cref="ShapeTag"/>). Everything sits under a "World" node that rotates MS2 Z-up to Godot Y-up,
/// in file units.
/// </summary>
public sealed partial class FieldBuilder
{
    public const string MapArchive = "Resource/Model/Map";
    const float ChunkSize = 1500f;                     // collider bodies per 10 x 10 cubes
    // The metas below are on the collider nodes that stay nodes (breakables, interact boxes, tests' own bodies); a field
    // body's shapes carry the same values in their ShapeTag and its group in FieldBody.Group (read both through ColliderTags).
    /// <summary>Meta on a collision shape of a fall-return cube: the entity's index in the field (see the collision pass).</summary>
    public static readonly StringName FallReturnMeta = "ms2_fall_return";
    /// <summary>Meta on a collision shape of a breakable entity (its NIF's shapes and its box): the marker's name, the
    /// entity's id, for PCBase::vfunc_68's FindMarkerByEntity (a moving platform carries what stands on it).</summary>
    public static readonly StringName BreakableMeta = "ms2_breakable";
    /// <summary>Meta on a collision shape whose entity's PropCollisionGroup is not the group of its body (a GeneratePhysX
    /// cube box); a shape without it has its body's group.</summary>
    public static readonly StringName KindMeta = "ms2_kind";
    /// <summary>Meta on a collider body or node: its PropCollisionGroup.</summary>
    public static readonly StringName GroupMeta = "ms2_group";
    /// <summary>Meta on a collision shape whose entity has a MapAttribute (0xde5dd580): the ground material that
    /// PCBase::UpdateGroundMaterial reads from the entity in the controller's hit report.</summary>
    public static readonly StringName GroundMeta = "ms2_ground";
    /// <summary>Meta on a non-FieldBody collision shape whose entity refuses couple emotion placement (statecoupleemotion.cpp:1298-1309).</summary>
    public static readonly StringName CoupleBlockedMeta = "ms2_couple_blocked";
    public const int GeneratedBoxGroup = 9;

    readonly PackSet packs;
    readonly AssetIndex assets;
    readonly ModelBuilder builder;

    public int Instances, MultiMeshes, Boxes, Meshes, Whiteboxes, Missing, OwnShells, SplitObjects;
    /// <summary>The opaque map cubes not drawn because an earlier one at their position has their world box and shape (<see cref="Ms2.Ui.DoubledCubes"/>).</summary>
    public int DoubledCubesLeftOut;
    /// <summary>The field's shimmer meshes (ModelMesh.Shimmer), each one draw on <see cref="Field.ShimmerLayer"/>.</summary>
    public int ShimmerDraws;
    /// <summary>Of those, the ones with a glow map, each also one draw on the glow layer (GitHub issue #191).</summary>
    public int ShimmerGlowDraws;
    /// <summary>The field's line list meshes (ModelMesh.Lines), each one MultiMesh of its group.</summary>
    public int LineDraws;
    /// <summary>GeneratePhysX entities whose NIF has PhysX meshes the client does not build (their box stands in).</summary>
    public int SkippedNifMeshes;
    /// <summary>The field's &lt;ui instancingGrid&gt; (FieldData.InstancingGrid): the instancing cell edge, 0 = one cell.</summary>
    public int InstancingGrid { get; set; }
    /// <summary>The field's objects cast the sun's shadow (FieldShadows.MapObjects): below the level the client clears every
    /// caster (SetShadowCaster(node, false), worldservice_1.cpp:3428-3430), so no shadow cells are made.</summary>
    public bool CastsShadows { get; set; } = true;
    /// <summary>The field's shadow level (FieldShadows.Level), for which entities receive the sun's shadow (ShadowReceivers).</summary>
    public int ShadowLevel { get; set; } = 2;

    /// <summary>
    /// How far behind its colour an own-group shell twin sorts (game units): Godot sorts the alpha list by priority, then by
    /// instance depth, with an unstable sort, so the twin has to be strictly deeper to be drawn right before its colour.
    /// </summary>
    const float OwnShellSortOffset = 0.05f;

    /// <summary>Optional: true for a model drawn elsewhere per entity (world/FieldProps: self-animating NIFs); its visible
    /// entities go to <see cref="DrawnElsewhere"/> instead of a MultiMesh. Collision stays here.</summary>
    public Func<string, ModelData, KfAnimation, bool> DrawsInstance;
    /// <summary>The field's hold on the models it uses (NifCache); the field disposes it when it is freed.</summary>
    public NifCache.Lease Lease;
    public readonly List<FieldEntity> DrawnElsewhere = new();
    /// <summary>The <see cref="DrawnElsewhere"/> entities that receive no sun shadow (ShadowReceivers), for world/FieldProps.</summary>
    public readonly HashSet<FieldEntity> NotReceivingElsewhere = new();
    /// <summary>The field's point and spot lights (FieldLights); null or empty: no light masks.</summary>
    public FieldLightSet Lights { get; set; }
    /// <summary>The <see cref="DrawnElsewhere"/> entities that some field lights do not reach, with those lights' bits
    /// (<see cref="FieldLightSet.Unlit"/>), for world/FieldProps.</summary>
    public readonly Dictionary<FieldEntity, uint> LightOffElsewhere = new();
    /// <summary>Draws given a light mask (ms2_light_off != 0).</summary>
    public int LightMaskedDraws;
    /// <summary>Visible EffectMesh entities (fountains' effect models) and every portal entity with an effect model, hidden at
    /// the load or not (portals: Ms2.Ui.PortalDraws): playing effects, drawn by world/FieldEffects.</summary>
    public readonly List<(FieldEntity entity, string archive, string entry)> EffectEntities = new();
    /// <summary>
    /// The AttachedObjects nifs of the built entities (FieldEntity.AttachedObjects; SceneGraphService::AttachSceneGraph puts
    /// each under the entity's scene root): its placement composed with the entry's own transform, and the nif. Every one in
    /// the data is an effect model (the Golden Tower plates' target ring, steam, barriers), so each plays through the effect
    /// runtime there (world/FieldEffects.BuildAttached) and shows and hides with its entity (world/FieldTriggers.BindAttached).
    /// STILL-OPEN: one on a moving entity (a liftable) stays at the entity's placement.
    /// </summary>
    public readonly List<(FieldEntity entity, Xform world, string archive, string entry)> AttachedEffects = new();
    /// <summary>AttachedObjects entries not placed: a nif not in the asset index or outside the effect archive, or an attach
    /// point other than the scene root (none in the data).</summary>
    public int AttachedNotPlaced;
    /// <summary>Portal entities whose model is not an effect model: drawn (or not) by their load IsVisible alone.
    /// STILL-OPEN: their draws do not follow the CPortal's shown flag.</summary>
    public int PortalsNotFollowing;
    /// <summary>Visible dynamic Mesh entities whose model holds particle systems, with the model's particles-only effect
    /// scene: world/FieldEffects runs them, as the field's meshes draw the rest of the model.</summary>
    public readonly List<(FieldEntity entity, EffectScene particles)> ParticleEntities = new();
    /// <summary>The models of static entities with particle systems (<see cref="IsStatic"/>): only those of a switched
    /// instancing run (<see cref="InstancedParticleBatches"/>).</summary>
    public readonly List<string> StaticParticleModels = new();
    /// <summary>The <see cref="StaticParticleModels"/> of the entities not in <paramref name="run"/> (the switched
    /// instancings' copies): the ones that draw no particles.</summary>
    public List<string> StaticParticleModelsNotIn<T>(IReadOnlyDictionary<FieldEntity, T> run) =>
        staticParticles.Values.SelectMany(s => s.ents).Where(e => !run.ContainsKey(e)).Select(e => e.ModelName).ToList();
    readonly Dictionary<string, (EffectScene particles, List<FieldEntity> ents)> staticParticles = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Optional: the field load's entity count, bumped as each entity of the set is placed (see <see cref="World.LoadCount"/>).</summary>
    public World.LoadCount Load;
    /// <summary>One drawn copy of a mesh of an entity: instance <see cref="Index"/> of <see cref="Mm"/>.</summary>
    public sealed class FadeDraw { public MultiMesh Mm; public int Index; public ModelMesh Mesh; public Node3D Parent; public bool NotReceiving; public uint LightOff;
        /// <summary>The node that draws <see cref="Mm"/> when it is also the one that casts its shadow (a placed cube's); null when
        /// the shadow is another MultiMesh's (the batches' caster cells).</summary>
        public MultiMeshInstance3D Caster;
        /// <summary>A shimmer mesh's draw, on the shimmer layer (<see cref="AddHazeDraw"/>).</summary>
        public bool Haze;
    }
    /// <summary>The draws of every entity BGTransparencyMgr can fade (<see cref="IsFadeTarget"/>), for world/FieldFade.</summary>
    public readonly Dictionary<FieldEntity, List<FadeDraw>> FadeDraws = new();

    /// <summary>
    /// WorldService::FUN_141bbfe30 (worldservice_1.cpp:3638-3659) records an entity for BGTransparencyMgr when its model
    /// contains MS2MapProperties (0x2ea80520) and its Transparency (0x9004569a) is true, unless the hardware instancing
    /// service lists it as excluded; only an entity made at run time by MS2EntityManagerService::CreateEntity is put on that
    /// list (ms2entitymanagerservice.cpp:166-167), never a field's own entity.
    /// </summary>
    public static bool IsFadeTarget(FieldEntity e) => e.HasMixin("MS2MapProperties") && e.Bool("Transparency");

    /// <summary>
    /// The instances (drawn and shadow-only) of every trigger mesh and trigger cube entity (<see cref="IsTriggerDrawn"/>), for
    /// world/FieldTriggers: the server shows and hides them by trigger id (TriggerObjectMesh::vfunc_2,
    /// triggeractioncli.cpp:643; TriggerObjectCube::vfunc_2, :818-822).
    /// </summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> TriggerMeshDraws = new();
    /// <summary>The drawn instances of every trigger mesh entity, which a Trigger packet's fade draws alone (<see cref="World.TriggerFade"/>).</summary>
    public readonly Dictionary<FieldEntity, List<FadeDraw>> TriggerFadeDraws = new();
    /// <summary>The draws (colour, shell, glow) of each batch that holds a dynamic trigger mesh whose material animates itself, by
    /// its MultiMesh, with the model mesh: what world/TriggerMeshAnimation draws the stopped ones beside.</summary>
    public readonly Dictionary<MultiMesh, List<(MultiMeshInstance3D Node, ModelMesh Mesh)>> AnimatedTriggerDraws = new();
    // the group being built holds a dynamic trigger mesh (AnimatedTriggerDraws)
    bool triggerAnimated;

    /// <summary>A trigger mesh the client updates every frame, so a record's start or stop of its controllers shows
    /// (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:643-686). A static one stands still either way.</summary>
    public static bool IsAnimatedTrigger(FieldEntity e) =>
        !IsStatic(e) && Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) is Ms2.Net.Packets.TriggerObjectKind.Mesh;

    void NoteTriggerDraw(MultiMesh mm, MultiMeshInstance3D node, ModelMesh mesh)
    {
        if (!triggerAnimated || !mesh.HasOwnControllers) return;
        if (!AnimatedTriggerDraws.TryGetValue(mm, out var nodes)) AnimatedTriggerDraws[mm] = nodes = new();
        nodes.Add((node, mesh));
    }

    /// <summary>
    /// The colliders of a trigger mesh entity: its own body (not a merged chunk) and its own overlap copies, whose collision
    /// group the Trigger packet switches (FUN_140b60e40, see world/FieldTriggers). <see cref="Group"/> is the entity's
    /// PropCollisionGroup (0xada5c5d2), the group a shown mesh gets.
    /// </summary>
    public sealed class TriggerCollider
    {
        public FieldBody Body;
        public TwoSidedSpace Overlap;
        public int OverlapKey = -1;
        public int Group;

        /// <summary>CPhysXHelper::FUN_141689d00 (physxhelper.cpp:326): the actor and each of its shapes go to
        /// <paramref name="group"/> (layer bit n = group n), as a field body's group meta says.</summary>
        public void SetGroup(int group)
        {
            Movement.SceneChange.Report();                     // SetEntityCollisionGroup's refresh (physxhelper.cpp:418)
            Body.CollisionLayer = 1u << group;
            Body.Group = group;
            ColliderGroups.Set(Body.GetInstanceId(), group);   // a ray may have cached the old group (RayQuery.Nearest)
            if (OverlapKey >= 0) Overlap.SetLayer(OverlapKey, 1u << group);
        }

        /// <summary>The body and its overlap copies in the world in their <see cref="Group"/>, or out of it (no layer).</summary>
        public void SetOn(bool on)
        {
            if (on) { SetGroup(Group); return; }
            Movement.SceneChange.Report();                     // the interact swap's FUN_141bc8e00 (interactobject.cpp:901)
            Body.CollisionLayer = 0;
            if (OverlapKey >= 0) Overlap.SetLayer(OverlapKey, 0);
        }
    }

    /// <summary>
    /// The NIF collision of an interact mesh whose object has a reactable model (<see cref="Ms2.Ui.LiveInteractObjects.ReactableModels"/>):
    /// <see cref="A"/> its own model's PhysX shapes, <see cref="B"/> asset B's, each on a body of its own (null: that model
    /// has none). Setting NifAsset swaps the scene graph (SceneGraphService::HandleEntityUpdatedMessage -> ReplaceAsset,
    /// SceneGraphService.cpp:1519-1538, 2046-2066: RemoveEntityFromAssetData sends SceneGraphRemoved, AddEntityToAssetData
    /// SceneGraphAdded), and ecrPhysX::PropService follows it: SceneGraphRemoved takes the entity's PhysX prop out of the scene
    /// (HandleSceneGraphRemovedMessage, PropService.cpp:503-540), SceneGraphAdded makes one from the new NIF's PhysX props
    /// (HandleSceneGraphAddedMessage, :445-500, AddPhysXPropToPropData :855). So while NifAsset is asset B only B's shapes
    /// collide. Built for an entity with no DisableCollision and no GeneratePhysX (HandleSceneGraphAddedMessage returns before
    /// any prop for 0x38141815, PropService.cpp:458-462, and its generated box is not the scene graph's), that is no trigger
    /// or vibrate object.
    /// STILL-OPEN: a DisableCollision, trigger or vibrate entity with a reactable model (none in the KMS and GMS2 data) keeps
    /// its own model's collision; whether PropService's deferred removal (a prop still in a simulation step,
    /// m_pPropsPendingRemoval) leaves A's shapes for a frame.
    /// </summary>
    public sealed class InteractCollider
    {
        public TriggerCollider A, B;
        public bool OnB { get; private set; }

        /// <summary>The entity's NifAsset is asset B (<paramref name="onB"/>) or its own: that model's shapes are the ones in the world.</summary>
        public void Swap(bool onB)
        {
            if (OnB == onB) return;
            OnB = onB;
            A?.SetOn(!onB);
            B?.SetOn(onB);
        }
    }

    /// <summary>Every interact mesh's swapped collision (<see cref="InteractCollider"/>), for world/FieldInteractDraws.</summary>
    public readonly Dictionary<FieldEntity, InteractCollider> InteractColliders = new();

    /// <summary>The colliders of every trigger mesh entity that has any (<see cref="TriggerCollider"/>).</summary>
    public readonly Dictionary<FieldEntity, TriggerCollider> TriggerColliders = new();
    /// <summary>
    /// When set (by ladder collision checks), splits ladder and rope NIF PhysX meshes into their own physics bodies per
    /// collision group (<see cref="ClimbBodies"/>) instead of merging them into chunk bodies. Off on live field loads.
    /// </summary>
    public bool SeparateClimbBodies;

    /// <summary>
    /// Populated only when <see cref="SeparateClimbBodies"/> is set: the body holding each climbable entity's NIF PhysX
    /// meshes (one per collision group, or the trigger / vibrate collider body when it owns one).
    /// </summary>
    public readonly Dictionary<FieldEntity, FieldBody> ClimbBodies = new();

    /// <summary>
    /// A trigger object whose event fades the entity and switches its colliders (TriggerObject::Create,
    /// Ms2.Net.Packets.TriggerObjects.KindOf): the mesh kind (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:651,679) and
    /// the rope / ladder kind (TriggerObjectRope::vfunc_2, triggeractioncli.cpp:744,746). The trigger mesh draws and
    /// colliders above hold both.
    /// </summary>
    public static bool IsTriggerMesh(FieldEntity e) =>
        Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) is Ms2.Net.Packets.TriggerObjectKind.Mesh or Ms2.Net.Packets.TriggerObjectKind.Rope;

    /// <summary>
    /// A trigger object whose event shows or hides the entity's draws: a trigger mesh (<see cref="IsTriggerMesh"/>) or a
    /// trigger cube, whose event sets the entity's IsVisible alone (TriggerObjectCube::vfunc_2, triggeractioncli.cpp:818-822)
    /// and leaves its colliders.
    /// </summary>
    public static bool IsTriggerDrawn(FieldEntity e) =>
        Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) is Ms2.Net.Packets.TriggerObjectKind.Mesh or Ms2.Net.Packets.TriggerObjectKind.Rope
            or Ms2.Net.Packets.TriggerObjectKind.Cube;

    /// <summary>
    /// The instances (drawn and shadow-only) of every field breakable (MS2Breakable), for world/FieldBreakables: the
    /// server's Breakable state hides (state 4) and shows them (CBreakableObject::SetState, breakableobject.cpp:270).
    /// </summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> BreakableMeshDraws = new();
    /// <summary>The drawn instances of every field breakable, which state 4's 500 ms fade draws alone.</summary>
    public readonly Dictionary<FieldEntity, List<FadeDraw>> BreakableFadeDraws = new();

    /// <summary>A field breakable object (CBreakableObject, the MS2Breakable mixin).</summary>
    public static bool IsBreakable(FieldEntity e) => e.HasMixin("MS2Breakable");

    /// <summary>The cell key of the entity's Position property, for its shapes' tags (<see cref="ShapeTag.Cell"/>).</summary>
    public static int CellOf(FieldEntity e)
    {
        var p = e.Position;
        return ShapeTag.CellOf(p.X, p.Y, p.Z);
    }

    /// <summary>The entity is a cube of the map with its field70 set (FUN_1410cf160, cubemapinformationservice_3.cpp:4026-4047: an
    /// MS2SalePost is tested first).</summary>
    static bool IsMapCube(FieldEntity e) => e.HasMixin("MS2CubeProp") && !e.HasMixin("MS2SalePost");

    /// <summary>
    /// The instances (drawn and shadow-only) of every registered vibrate object (Ms2.Ui.FieldVibrates.Registers), for
    /// world/FieldVibrateDraws: a vibrator moves them (its shake and its return's drop), and fades and shows them.
    /// </summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> VibrateMeshDraws = new();
    /// <summary>The drawn instances of every registered vibrate object, which its fades draw alone.</summary>
    public readonly Dictionary<FieldEntity, List<FadeDraw>> VibrateFadeDraws = new();
    /// <summary>The colliders of every registered vibrate object: its own body, whose group a break switches
    /// (CPhysXHelper::SetEntityCollisionGroup, see world/FieldVibrateDraws).</summary>
    public readonly Dictionary<FieldEntity, TriggerCollider> VibrateColliders = new();

    /// <summary>A vibrate object of the field load's registry (WorldService m_5e8: MS2Vibrate, Enabled, a size).</summary>
    public static bool IsVibrate(FieldEntity e) => Ms2.Ui.FieldVibrates.Registers(e);

    /// <summary>WorldService::m_ac0 (worldservice_1.cpp:10310-10325): MS2MapProperties entities with a positive
    /// ObjectSearchIndex (property 0x72803bc9), hidden by HideAndSeek mode 1 (WorldService::HideEntities).</summary>
    public readonly Dictionary<uint, FieldEntity> SearchIndexEntities = new();
    /// <summary>The MultiMesh instances of each searchable entity, for <see cref="World.FieldSearchProps"/>.</summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> SearchIndexMeshDraws = new();
    /// <summary>The own colliders of each searchable entity (when not already a trigger/vibrate/interact collider).</summary>
    public readonly Dictionary<FieldEntity, TriggerCollider> SearchIndexColliders = new();

    /// <summary>ObjectSearchIndex (property 0x72803bc9, worldservice_1.cpp:10322) on an MS2MapProperties entity, or 0.</summary>
    public static uint SearchIndexOf(FieldEntity e) =>
        e.HasMixin("MS2MapProperties") && e.Number("ObjectSearchIndex") is double n && n > 0 ? (uint)n : 0u;

    /// <summary>
    /// The instances (drawn and shadow-only) of every field lift (MS2Liftable), for world/FieldLiftables: a lift's
    /// SetActive fades it out and shows it again (CLiftableObject::SetActive, liftableobject.cpp:371-396).
    /// </summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> LiftableMeshDraws = new();
    /// <summary>The drawn instances of every field lift, which SetActive(0)'s 500 ms fade draws alone.</summary>
    public readonly Dictionary<FieldEntity, List<FadeDraw>> LiftableFadeDraws = new();
    /// <summary>The colliders of every field lift: its own body, whose group SetState switches (9 for states 0 and 2, 5 for
    /// state 1: SetEntityCollisionGroup, liftableobject.cpp:296-305; see world/FieldLiftables).</summary>
    public readonly Dictionary<FieldEntity, TriggerCollider> LiftableColliders = new();

    /// <summary>
    /// The instances (drawn and shadow-only) of every ugc banner entity (MS2UccProp, WorldService::RebuildUgcBanners
    /// worldservice_1.cpp:8760-8774), for world/FieldBannerDraws: UgcBannerObject::SetVisible sets the entity's IsVisible
    /// (0xa0b6b179) and its collision group (ugcbannerobject.cpp:38-45, FUN_140b60e40).
    /// </summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> BannerMeshDraws = new();
    /// <summary>The drawn instances (no shadow-only ones) of every ugc banner entity at their load transform, which the
    /// RegistUgcAction highlight outlines (HighlightUgcEntity, actionkeyobject.cpp:1801-1806).</summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index, Transform3D Xf)>> BannerOutlineDraws = new();
    /// <summary>The drawn instances (no shadow-only ones) of every interact object entity that has neither the MS2InteractMesh nor the
    /// MS2InteractActor mixin (the telescopes, the UI objects, the ranking boards, the guild posters: kinds 2, 3, 5, 7), at their
    /// load transform. Nothing hides them; CInteractObject::SetVisible's highlight (SetEntityHighlight, util.cpp:1426-1435) walks
    /// their scene graph like any other interact object's, so world/FieldInteractDraws outlines these.</summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index, Transform3D Xf)>> InteractOutlineDraws = new();

    /// <summary>An interact object entity whose draws only <see cref="InteractOutlineDraws"/> holds (no state hides them).</summary>
    public static bool OutlineOnlyInteract(FieldEntity e) =>
        Ms2.Ui.LiveInteractObjects.IsInteractEntity(e) && !e.HasMixin("MS2InteractMesh") && !e.HasMixin("MS2InteractActor");

    /// <summary>The colliders of every ugc banner entity: its own body, whose group SetVisible switches (5 hidden, its
    /// PropCollisionGroup shown; FUN_140b60e40, unit_140b602f0_gamerankingitemtail.cpp:109-121).</summary>
    public readonly Dictionary<FieldEntity, TriggerCollider> BannerColliders = new();

    /// <summary>
    /// The picture mesh of every ranking board (CInteractDisplayImage; <see cref="Ms2.Ui.InteractDisplayRanking.IsBoard"/>): the
    /// colour draw of the mesh its Index00MeshName names, which CUgcManager::FUN_141888770 gives the picture as decal map 0
    /// (ugcmanager_4.cpp:2409-2436). A board draws in a group of its own (<see cref="BatchKey"/>), so the draw is its alone;
    /// world/FieldRankingBoards sets its material. The guild posters in guild houses (CInteractGuildPosterObject, kind 7) have
    /// a decal mesh name too and are recorded here the same way; world/FieldRankingBoards.BindPosters fills them
    /// (CInteractGuildPosterObject::UpdatePoster and FUN_141403180, interactobject.cpp:1616-1651; Ms2.Ui.GuildPosterObjects).
    /// </summary>
    public readonly Dictionary<FieldEntity, MultiMeshInstance3D> RankingBoardDecals = new();

    /// <summary>
    /// The picture mesh of every ugc banner (<see cref="IsUgcBanner"/>): the colour draw of the mesh its Index00MeshName names,
    /// which CUgcManager::FUN_141888770 gives the registered or rolling picture as decal map 0 (ugcmanager_4.cpp:2409-2436),
    /// and whose own decal CacheBannerObjectTextures keeps (:2594-2634) to put back. A banner's picture mesh draws in a group
    /// of its own (<see cref="BatchKey"/>); world/FieldBannerPictures sets its material.
    /// </summary>
    public readonly Dictionary<FieldEntity, MultiMeshInstance3D> BannerDecals = new();
    // the board and banner picture meshes' MultiMeshes by entity, until their colour draw is made (NoteBoardDecal)
    readonly Dictionary<MultiMesh, FieldEntity> boardDecalOf = new();

    void NoteBoardDecal(MultiMesh mm, MultiMeshInstance3D node)
    {
        if (boardDecalOf.Count == 0 || !boardDecalOf.Remove(mm, out var e)) return;
        if (IsUgcBanner(e)) BannerDecals[e] = node;
        else RankingBoardDecals[e] = node;
    }

    /// <summary>A placed entity whose Index00MeshName mesh takes a picture: a ranking board or a ugc banner.</summary>
    static bool HasPictureMesh(FieldEntity e) => Ms2.Ui.InteractDisplayRanking.IsBoard(e) || IsUgcBanner(e);

    /// <summary>A ugc banner entity (the MS2UccProp mixin, model 0xc7f9dd65).</summary>
    public static bool IsUgcBanner(FieldEntity e) => e.HasMixin(Ms2.Ui.MouseInteract.UgcBannerMixin);

    /// <summary>A field lift (CLiftableObject, the MS2Liftable mixin; the field load's model 0x32767dd).</summary>
    public static bool IsLiftable(FieldEntity e) => e.HasMixin(Ms2.Ui.LiftableObjects.Model);

    /// <summary>
    /// The instances (drawn and shadow-only) of every MS2InteractMesh entity, for world/FieldInteractDraws: an interact object's
    /// state 2 hides them and its other states show them (CInteractMeshObject::vfunc_3, IsVisible 0xa0b6b179).
    /// </summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> InteractMeshDraws = new();

    /// <summary>
    /// The instances (drawn and shadow-only) of each MS2InteractMesh entity's reactable model (asset B, which state 1 sets as
    /// the entity's NifAsset: CInteractMeshObject::vfunc_1 and FUN_1413ff690, interactobject.cpp:752-777 and :909-921;
    /// <see cref="Ms2.Ui.LiveInteractObjects.ReactableModels"/>), keyed by the entity. A twin of the entity with that NifAsset
    /// draws them in the field's groups; world/FieldInteractDraws hides them at the load and shows them in place of the
    /// entity's <see cref="InteractMeshDraws"/> while its NifAsset is asset B. A fade target's twin draws are the entity's
    /// <see cref="FadeDraws"/> too (BGTransparencyMgr fades the entity whichever model it has); they are in no trigger,
    /// breakable, vibrate or lift list, and the twin has no particles or effect. Its collision is <see cref="InteractColliders"/>.
    /// A reactable model that animates itself has its twin drawn by world/FieldProps instead (<see cref="ReactableElsewhere"/>);
    /// an entity whose own model does is drawn there too (<see cref="DrawnElsewhere"/>), beside a twin here.
    /// Data census: 0 of 2,649 reactable MS2InteractMesh entities across 1,927 KMS xblocks and 0 of 2,531 across 1,869 GMS2
    /// xblocks carry the EffectMesh mixin required by <see cref="FieldEntity.PlaysAsEffect"/>, so <see cref="ReactableNotDrawn"/>
    /// is 0 on every KMS and GMS2 map.
    /// </summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> InteractReactableDraws = new();
    /// <summary>
    /// The interact meshes whose reactable model animates itself, with the twin (the entity with asset B as its NifAsset) that
    /// world/FieldProps draws for it: it is one of <see cref="DrawnElsewhere"/>, and world/FieldInteractDraws shows it in place
    /// of the entity's own draw while its NifAsset is asset B.
    /// </summary>
    public readonly Dictionary<FieldEntity, FieldEntity> ReactableElsewhere = new();
    /// <summary>The reactable twins made by the build, with the entity each stands for.</summary>
    readonly Dictionary<FieldEntity, FieldEntity> reactableOf = new();
    /// <summary>The enabled (NifAsset) and disabled (DisabledAsset twin) MultiMesh draws of each swappable MS2TaxiStation,
    /// switched in place by <see cref="World.TaxiStations"/> on field enter, OnTaxi, and OnResponseCube 0x14.</summary>
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> TaxiEnabledDraws = new();
    public readonly Dictionary<FieldEntity, List<(MultiMesh Mm, int Index)>> TaxiDisabledDraws = new();
    readonly Dictionary<FieldEntity, FieldEntity> taxiDisabledOf = new();

    static bool IsTaxiSwappable(FieldEntity e) =>
        e.HasMixin("MS2TaxiStation") && e.Get("DisabledAsset") is { Length: > 0 };

    /// <summary>The field's collider root (in the field's z-up space), where world/FieldInteractDraws adds an interact object's
    /// box.</summary>
    public Node3D Colliders { get; private set; }
    /// <summary>The field's static collider bodies, under <see cref="Colliders"/>.</summary>
    public FieldBodies Bodies { get; private set; }
    /// <summary>The field's overlap copies and npc ground, under <see cref="Colliders"/> (world/FieldCubes adds to both).</summary>
    public TwoSidedSpace TwoSided { get; private set; }
    public NpcGroundSpace NpcGround { get; private set; }
    /// <summary>The field's draws, under <see cref="World"/>.</summary>
    public Node3D Visuals { get; private set; }

    /// <summary>A runtime state hides or moves the copy's draws: <see cref="AddTriggerDraw"/> registers them in one of its
    /// lists (cube, reactable twin, interact mesh, vibrate, breakable, liftable, search, banner, trigger). Keep the two in step:
    /// the ray traced shadow leaves these copies to the shadow map, whose rows follow those lists.</summary>
    bool RuntimeDrawn(FieldEntity e) =>
        cubeOf.ContainsKey(e) || reactableOf.ContainsKey(e) || taxiDisabledOf.ContainsKey(e) || IsTaxiSwappable(e)
        || e.HasMixin("MS2InteractMesh") || IsVibrate(e) || IsBreakable(e)
        || IsLiftable(e) || SearchIndexOf(e) != 0 || IsUgcBanner(e) || IsTriggerDrawn(e);

    void AddTriggerDraw(FieldEntity e, MultiMesh mm, int index, in Transform3D xf)
    {
        if (cubeOf.TryGetValue(e, out var cube)) cube.Draws.Add((mm, index, xf));
        if (reactableOf.TryGetValue(e, out var of))
        {
            if (!InteractReactableDraws.TryGetValue(of, out var twin)) InteractReactableDraws[of] = twin = new List<(MultiMesh, int)>();
            twin.Add((mm, index));
            return;
        }
        if (taxiDisabledOf.TryGetValue(e, out var taxiOf))
        {
            if (!TaxiDisabledDraws.TryGetValue(taxiOf, out var twin)) TaxiDisabledDraws[taxiOf] = twin = new List<(MultiMesh, int)>();
            twin.Add((mm, index));
            return;
        }
        if (IsTaxiSwappable(e))
        {
            if (!TaxiEnabledDraws.TryGetValue(e, out var own)) TaxiEnabledDraws[e] = own = new List<(MultiMesh, int)>();
            own.Add((mm, index));
        }
        if (e.HasMixin("MS2InteractMesh"))
        {
            if (!InteractMeshDraws.TryGetValue(e, out var own)) InteractMeshDraws[e] = own = new List<(MultiMesh, int)>();
            own.Add((mm, index));
        }
        if (IsVibrate(e))
        {
            if (!VibrateMeshDraws.TryGetValue(e, out var own)) VibrateMeshDraws[e] = own = new List<(MultiMesh, int)>();
            own.Add((mm, index));
        }
        if (IsBreakable(e))
        {
            if (!BreakableMeshDraws.TryGetValue(e, out var own)) BreakableMeshDraws[e] = own = new List<(MultiMesh, int)>();
            own.Add((mm, index));
        }
        if (IsLiftable(e))
        {
            if (!LiftableMeshDraws.TryGetValue(e, out var own)) LiftableMeshDraws[e] = own = new List<(MultiMesh, int)>();
            own.Add((mm, index));
        }
        if (SearchIndexOf(e) != 0)
        {
            if (!SearchIndexMeshDraws.TryGetValue(e, out var own)) SearchIndexMeshDraws[e] = own = new List<(MultiMesh, int)>();
            own.Add((mm, index));
        }
        if (IsUgcBanner(e))
        {
            if (!BannerMeshDraws.TryGetValue(e, out var own)) BannerMeshDraws[e] = own = new List<(MultiMesh, int)>();
            own.Add((mm, index));
        }
        if (!IsTriggerDrawn(e)) return;
        if (!TriggerMeshDraws.TryGetValue(e, out var list)) TriggerMeshDraws[e] = list = new List<(MultiMesh, int)>();
        list.Add((mm, index));
    }

    /// <summary>One drawn instance of an entity's shimmer mesh: its entity's draws, and what a trigger, vibrate, breakable or lift
    /// fade draws alone (<see cref="World.TriggerFade"/>). Not the camera fade's (<see cref="FadeDraws"/>).</summary>
    void AddHazeDraw(FieldEntity e, MultiMesh mm, int index, in Transform3D xf, ModelMesh mesh, Node3D parent)
    {
        AddTriggerDraw(e, mm, index, xf);
        if (reactableOf.ContainsKey(e) || taxiDisabledOf.ContainsKey(e)) return;
        void To(Dictionary<FieldEntity, List<FadeDraw>> of)
        {
            if (!of.TryGetValue(e, out var own)) of[e] = own = new List<FadeDraw>();
            own.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, Haze = true });
        }
        if (IsVibrate(e)) To(VibrateFadeDraws);
        if (IsBreakable(e)) To(BreakableFadeDraws);
        if (IsLiftable(e)) To(LiftableFadeDraws);
        if (IsTriggerMesh(e)) To(TriggerFadeDraws);
    }

    void AddFadeDraw(FieldEntity e, MultiMesh mm, int index, in Transform3D xf, ModelMesh mesh, Node3D parent, bool notReceiving, uint lightOff)
    {
        AddTriggerDraw(e, mm, index, xf);
        if (OutlineOnlyInteract(e))
        {
            if (!InteractOutlineDraws.TryGetValue(e, out var outline)) InteractOutlineDraws[e] = outline = new List<(MultiMesh, int, Transform3D)>();
            outline.Add((mm, index, xf));
        }
        if (HasPictureMesh(e)
            && string.Equals(mesh?.FileName, e.Get(Ms2.Ui.InteractDisplayRanking.DecalMeshProperty), StringComparison.Ordinal))
            boardDecalOf[mm] = e;
        if (reactableOf.TryGetValue(e, out var of))
        {
            // the client's entity is one with asset B, so BGTransparencyMgr fades it as it would the entity's own
            if (IsFadeTarget(of))
            {
                if (!FadeDraws.TryGetValue(of, out var faded)) FadeDraws[of] = faded = new List<FadeDraw>();
                faded.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, NotReceiving = notReceiving, LightOff = lightOff });
            }
            return;
        }
        if (taxiDisabledOf.TryGetValue(e, out var taxiFadeOf))
        {
            if (IsFadeTarget(taxiFadeOf))
            {
                if (!FadeDraws.TryGetValue(taxiFadeOf, out var faded)) FadeDraws[taxiFadeOf] = faded = new List<FadeDraw>();
                faded.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, NotReceiving = notReceiving, LightOff = lightOff });
            }
            return;
        }
        if (IsVibrate(e))
        {
            if (!VibrateFadeDraws.TryGetValue(e, out var own)) VibrateFadeDraws[e] = own = new List<FadeDraw>();
            own.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, NotReceiving = notReceiving, LightOff = lightOff });
        }
        if (IsBreakable(e))
        {
            if (!BreakableFadeDraws.TryGetValue(e, out var own)) BreakableFadeDraws[e] = own = new List<FadeDraw>();
            own.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, NotReceiving = notReceiving, LightOff = lightOff });
        }
        if (IsUgcBanner(e))
        {
            if (!BannerOutlineDraws.TryGetValue(e, out var own)) BannerOutlineDraws[e] = own = new List<(MultiMesh, int, Transform3D)>();
            own.Add((mm, index, xf));
        }
        if (IsLiftable(e))
        {
            if (!LiftableFadeDraws.TryGetValue(e, out var own)) LiftableFadeDraws[e] = own = new List<FadeDraw>();
            own.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, NotReceiving = notReceiving, LightOff = lightOff });
        }
        if (IsTriggerMesh(e))
        {
            if (!TriggerFadeDraws.TryGetValue(e, out var drawn)) TriggerFadeDraws[e] = drawn = new List<FadeDraw>();
            drawn.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, NotReceiving = notReceiving, LightOff = lightOff });
        }
        if (!IsFadeTarget(e)) return;
        if (!FadeDraws.TryGetValue(e, out var list)) FadeDraws[e] = list = new List<FadeDraw>();
        list.Add(new FadeDraw { Mm = mm, Index = index, Mesh = mesh, Parent = parent, NotReceiving = notReceiving, LightOff = lightOff });
    }

    /// <summary>The blended draws with the client's alpha key, for <see cref="AlphaSort"/>.</summary>
    public readonly List<AlphaSort.Entry> AlphaEntries = new();

    /// <summary>
    /// Index the map's cube props for the cube layer (world/FieldCubes): set before the build for a house field (CFieldData
    /// m_nMapType 3), <see cref="IndexPlotCubes"/> for a field with plots (<see cref="Ms2.Ui.CubeCellMap.KeepsMapCube"/>). Each cell's first MS2CubeProp entity, the one FUN_1410c1330 keeps in f2b8 (Movement.CubeGrid.From
    /// takes the same one), records its draws and collision shapes in <see cref="MapCubes"/>, so the cube at the cell can be
    /// hidden with its collision without touching the batches or the shape order.
    /// </summary>
    public bool IndexCubes;

    /// <summary>Index only the map cubes with a CubeSalableGroup (a plot's ground and sale post) as <see cref="IndexCubes"/>
    /// does every one: set before the build for a field with plots, whose owners' cubes take those cells.</summary>
    public bool IndexPlotCubes;

    /// <summary>A map cube's static draws and shapes (<see cref="IndexCubes"/>).</summary>
    public sealed class MapCube
    {
        public FieldEntity Entity;
        /// <summary>Every instance of the entity's meshes (colour, alpha object, shadow caster, shimmer) with the transform the
        /// build gave it (kept here: a MultiMesh's instance transform is not read back).</summary>
        public readonly List<(MultiMesh Mm, int Index, Transform3D Xf)> Draws = new();
        /// <summary>Its shapes on the field's bodies (a chunk's shape index).</summary>
        public readonly List<(FieldBody Body, int Shape)> Shapes = new();
        /// <summary>Its overlap copies in the TwoSidedSpace (group body, shape index).</summary>
        public readonly List<(int Group, int Shape)> Overlaps = new();
        /// <summary>Its shapes in the NpcGroundSpace (the server's collider of the entity).</summary>
        public readonly List<int> Ground = new();
    }

    /// <summary>The map cubes by cell key (Ms2.Ui.CubeCell.Key), with <see cref="IndexCubes"/>; empty otherwise.</summary>
    public readonly Dictionary<int, MapCube> MapCubes = new();
    readonly Dictionary<FieldEntity, MapCube> cubeOf = new();
    readonly HashSet<(int, int, int)> cubeCells = new();
    // the world boxes and shapes of the plain opaque map cubes drawn so far, by position: a later one a drawn one hides is not drawn (GitHub issue #211)
    readonly Ms2.Ui.DoubledCubes doubledCubes = new();

    // the entity's MapCube when it is the first cube prop of its cell (Movement.CubeGrid.From / CubeCellMap.AddMapCube's rule)
    MapCube IndexCube(FieldEntity e)
    {
        // a house indexes every map cube, a field with plots its plots' cubes; any field indexes its object weapon cubes (the
        // pull's highlight copies their draws)
        if (!e.HasMixin("MS2CubeProp")) return null;
        bool weapon = e.Bool("IsObjectWeapon");
        if (!(IndexCubes || IndexPlotCubes || weapon)) return null;
        var p = e.Position;
        var cell = ((int)((float)p.X / Ms2.Ui.CubeCell.Size), (int)((float)p.Y / Ms2.Ui.CubeCell.Size), (int)((float)p.Z / Ms2.Ui.CubeCell.Size));
        // first cube wins the cell, kept or not: a later cube of the cell is never the map cube (FUN_1410c1330)
        if (!cubeCells.Add(cell)) return null;
        if (!weapon && !Ms2.Ui.CubeCellMap.KeepsMapCube(IndexCubes, IndexPlotCubes, IndexCubes ? 0 : Ms2.Ui.CubeCellMap.MapTraits(e.Get).Group))
            return null;
        int key = Ms2.Ui.CubeCell.Key(cell.Item1, cell.Item2, cell.Item3);
        if (MapCubes.ContainsKey(key)) return null;
        var c = new MapCube { Entity = e };
        MapCubes[key] = c;
        cubeOf[e] = c;
        return c;
    }

    internal sealed class ModelEntry
    {
        public string Key;               // the models cache key (an llid, PlacedKey + the pack path, "sg:" + a stem), as DrawsInstance took it
        public ModelData Data;
        public List<(ModelMesh mesh, Transform3D local)> Meshes;
        public List<(ModelMesh mesh, Transform3D local)> Lines;    // the line list meshes (ModelData.Lines), placed as Meshes
        public Aabb Bounds;              // union of the mesh bounds in model space
        public Ms2.Ui.CubeShape? Shape;  // a map cube model's triangles and area (Ms2.Ui.DoubledCubes), once read
        public List<Shape3D> Collision;  // cooked PhysX meshes of the NIF, model space
        public List<Shape3D> Overlap;    // the same meshes for the overlap tests (TwoSidedSpace), by index
        public bool Elsewhere;           // DrawsInstance took it (per field)
        public bool AnimatesMaterial;    // a mesh has a shader-run controller (alpha, flipbook, uv scroll, morph): IsStatic splits the batch
        public EffectScene Particles;    // the model's emitting particle systems (ModelAsset.Particles); null: none
        public Vector3 SphereCenter;     // the model's NiBound in model space (ModelSphere)
        public float SphereRadius;
        public (Vector3 Head, float Size, float[] Sight, LampHead Light)? LampHead;   // a lamp model's head, light size and sight in its own space (LampCentre), once read; Light: its source while the sight is not read yet
    }

    /// <summary>
    /// The entity scene graph's model bound: each mesh's stored model bound (NiMesh "Bounding Sphere") moved to model space,
    /// merged as NiNode::UpdateWorldBound does (NiNode.cpp:330-352: the first bound of non-zero radius, then NiBound::Merge).
    /// The client merges level by level down the node tree; here the meshes are merged in model order, flat, which gives the
    /// same sphere when the model has one mesh and a slightly different one otherwise (Merge is not associative).
    /// A similarity transform moves the merged sphere as it moves each part, so the world bound is this one moved by the
    /// entity's placement (c' = s R c + T, r' = s r: NiBound::Update).
    /// </summary>
    static (Vector3 center, float radius) ModelSphere(List<(ModelMesh mesh, Transform3D local)> meshes)
    {
        Vector3 c = default; float r = 0;
        foreach (var (m, local) in meshes)
        {
            if (m.Bound == null) continue;
            var bc = local * new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]);
            float br = local.Basis.Scale.X * m.Bound[3];
            if (r == 0) { c = bc; r = br; }
            else (c, r) = AlphaSort.Merge(c, r, bc, br);
        }
        return (c, r);
    }

    /// <summary>The lights that do not reach entity <paramref name="e"/> drawn with model <paramref name="me"/>
    /// (<see cref="FieldLightSet.Unlit"/>, on its world bound in field units); 0 for all.</summary>
    uint LightOff(FieldEntity e, ModelEntry me)
    {
        if (Lights == null || Lights.Lights.Count == 0) return 0;
        var c = ModelBuilder.ToGodot(e.Transform) * me.SphereCenter;   // Z-up field space, as the entity transform
        return Lights.Unlit(e, new Vec3(c.X, c.Y, c.Z), (float)e.Scale * me.SphereRadius);
    }

    static readonly StringName LightOffParam = "ms2_light_off";

    void MaskLights(GeometryInstance3D node, uint lightOff)
    {
        if (lightOff == 0) return;
        node.SetInstanceShaderParameter(LightOffParam, (float)(lightOff & ((1u << FieldLightSet.MaskBits) - 1)));
        LightMaskedDraws++;
    }

    /// <summary>
    /// Adds the day and night cycle's night lamp lights (<see cref="NightLamps"/>) to <see cref="Lights"/> when it runs here
    /// (<see cref="DayNight"/>), before the build, up to the cap, and keeps every candidate in <see cref="Lamps"/> (the path
    /// tracer's lights, <see cref="NightLamps.Traced"/>; without the cycle only the glowing objects, the lamps' heads lighting
    /// only at night) (after <see cref="StartPrep"/>, whose workers read the models it takes): one per shown lamp model (<see cref="NightGlow.LampModel"/>), warm, at its head (the centre of the parts
    /// that glow or light themselves, else the model's bound, sized by those parts); and one per other shown map model whose self-lit parts are lit
    /// enough (<see cref="NightGlow.LightTexture"/>, <see cref="NightLamps.GlowColour"/>), in their colour, at their centre,
    /// reaching by their size. Loads those models into the field's cache, where the build finds them; a step per entity, so
    /// the loading screen keeps its frames. <see cref="NightLampsAdded"/> holds how many were added once it ends. Only for the
    /// path tracer (<paramref name="traced"/>) and with the cycle (the raster's lamp grid, LampGrid) are the lit parts' emission
    /// and surface read (<see cref="PartsEmit"/>); their cycle and lit meshes only for the path tracer. Under the path tracer
    /// (<paramref name="traced"/>) a model the effect runtime plays is left out (<see cref="NightLamps.LightsTracer"/>) and
    /// counted in <see cref="NightLampEffects"/>; the raster's lamp grid keeps it. On the raster a lava or fluid surface tile
    /// (<see cref="NightLamps.SurfaceTile"/>) is no candidate, counted in <see cref="NightLampTiles"/>.
    /// </summary>
    internal IEnumerable<int> AddNightLamps(IEnumerable<FieldEntity> entities, bool traced)
    {
        var lamps = new List<NightLamps.Lamp>();
        NightLampGlows = 0;
        NightLampEffects = 0;
        NightLampTiles = 0;
        long ticks = 0, bytes = 0;
        foreach (var e in entities)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), b0 = GC.GetAllocatedBytesForCurrentThread();
            if (!e.Bool("IsVisible", true) || Ms2.Ui.FieldCollision.NifLlid(e) is not { } llid) continue;
            var (archive, entry) = assets.Resolve(llid);
            if (!string.Equals(archive, NightGlow.Archive, StringComparison.OrdinalIgnoreCase)) continue;
            // a lava or fluid surface tile glows on its own glow map and gives the raster no light (NightLamps.SurfaceTile)
            if (!traced && NightLamps.SurfaceTile(e, entry)) { NightLampTiles++; continue; }
            bool lamp = NightGlow.LampModel(archive, entry);
            // the prep's workers read it (the pass runs after StartPrep): wait for them, a frame at a time
            if (entry != null && !models.ContainsKey(llid))
            {
                string key = (archive + "/" + entry).ToLowerInvariant();
                while (!PrepReady(key)) yield return 0;
            }
            t0 = System.Diagnostics.Stopwatch.GetTimestamp(); b0 = GC.GetAllocatedBytesForCurrentThread();
            if (Model(llid) is not { } me) { yield return 0; continue; }
            // a model the effect runtime plays (the aurora, the light effects) is not part of the traced field
            // (NightLamps.LightsTracer); the raster's lamp grid keeps it as it was
            if (traced && entry != null && !NightLamps.LightsTracer(e, archive, me.Data)) { NightLampEffects++; yield return 0; continue; }
            var xf = ModelBuilder.ToGodot(e.Transform);   // Z-up field space, as the entity transform
            if (lamp && DayNight)
            {
                // the process's model cache may hold it from a field without the cycle, read unmarked (same values again)
                if (me.Data != null) NightGlow.Mark(archive, entry, me.Data, true, GlowBrightness);
                // the lit parts' emission and surface: the path tracer's light, and the raster's lamp light (LampGrid)
                var lit = LampLit;
                var (local0, size, localSight) = LampCentre(me, (archive + "/" + entry).ToLowerInvariant(), lit, traced);
                var w = xf * local0;
                var at = new Vec3(w.X, w.Y, w.Z);
                var lampLit = new List<ModelMesh>();
                float surface = 0;
                var emit = PartsEmit(me, lit, (float)e.Scale, out surface, litParts: traced ? lampLit : null, mark: traced);
                // the raster's lamp light leaves the head, its canopy shutting the light going up and its floor plate and post
                // the light going steeply down (LampGrid.HeadSight)
                var sight = traced ? null : LampGrid.Turned(localSight, Numerics(xf.Basis));
                if (!traced) foreach (var (m, _) in me.Meshes) OwnShadowFree.Add(m);
                var headLamp = new NightLamps.Lamp(at, NightLamps.RangeFor((float)(at.Z - e.Position.Z)), Size: size * (float)e.Scale, Emit: emit,
                    Surface: surface, Sight: sight, Drop: (float)(at.Z - e.Position.Z));
                lamps.Add(headLamp);
                lampMeshes[headLamp] = lampLit;
                lampEntity[headLamp] = e;
            }
            else if (GlowLight(me, xf, (float)e.Scale, me.AnimatesMaterial && IsStatic(e), traced, out var glowLit) is { } glow)
            {
                lamps.Add(glow);
                lampMeshes[glow] = glowLit;
                lampEntity[glow] = e;
                NightLampGlows++;
            }
            ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            bytes += GC.GetAllocatedBytesForCurrentThread() - b0;
            yield return 0;
        }
        NightLampOwnLit = lamps.Count(l => NightLamps.HasOwnLight(Lights, l.Head, l.Range));
        NightLampsAdded = DayNight ? NightLamps.Add(Lights, lamps) : 0;
        NightLampCandidates = lamps.Count;
        Lamps = lamps;
        NightLampMs = ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        NightLampKB = bytes / 1024.0;
    }

    /// <summary>A lamp model's head and the size of its light (model units, <see cref="LampHead.Of"/>): the centre of what its
    /// lit parts emit where the field shader lights their texture at night, off its foot. A lamp painted in one mesh
    /// (fa_fi_prop_light_a01: post, panes and trim) glows on its panes; the middle of its bound stood at half the post's
    /// height, its size the whole lamp. With them, for the raster (not <paramref name="traced"/>: the path tracer's shadow
    /// rays shut the light themselves), how much of its light going up its canopy shuts (LampGrid.Canopy, the model's own
    /// space), looked out from <see cref="SourcePoints"/> places across what it emits (LampHead.Points), each way from those
    /// on its side, and how much going down its floor plate and post shut (LampGrid.PlateCut, from LampGrid.PlatePoints places:
    /// the ground close round the post and the post under the head stand in the head's shadow); the two as one sight of
    /// eight (the floor's four after the canopy's), the canopy's alone when nothing shuts the light going down. Taken from the setup's per-install read
    /// (LampHeads, <paramref name="key"/>: the model's archive and entry in lower case) when it holds the model, else read here,
    /// once per model and field (<see cref="ModelEntry.LampHead"/>; the sight on the first raster read); each placement turns
    /// the sight (LampGrid.Turned); a model without lit bounds keeps its sphere's centre.</summary>
    (Vector3 Head, float Size, float[] Sight) LampCentre(ModelEntry me, string key, Func<ModelMesh, bool> lit, bool traced)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        // the setup's read of every lamp model (LampHeads, per install): the same head, size and sight, read once
        bool took = false;
        if (me.LampHead is not { } && LampHeads.Find(packs, builder.Spec, key) is { } stored)
        {
            me.LampHead = (stored.At, stored.Size, stored.Sight, null);
            NightLampHeadsStored++;
            took = true;
        }
        bool read = me.LampHead is not { } || (!traced && me.LampHead.Value.Light != null);
        if (me.LampHead is not { } known)
        {
            var (head, size, light) = ReadLampHead(me.Meshes, me.SphereCenter, lit, EmissionMap);
            known = (head, size, null, light);
        }
        if (!traced && known.Light is { } source)
            known = (known.Head, known.Size, ReadLampSight(me.Meshes, known.Head, source, lit), null);
        me.LampHead = known;
        if (read) NightLampHeadReads++;
        if (read || took)
        {
            NightLampHeadMs += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }
        return (known.Head, known.Size, known.Sight);
    }

    /// <summary>A lamp model's head and light size (<see cref="LampCentre"/>), and its light (<see cref="LampHead.Of"/>) for
    /// <see cref="ReadLampSight"/>; no engine call.</summary>
    static (Vector3 Head, float Size, LampHead Light) ReadLampHead(List<(ModelMesh mesh, Transform3D local)> meshes, Vector3 sphereCenter,
        Func<ModelMesh, bool> lit, Func<string, bool, float, float, float, (float[] Map, int W, int H)?> emission)
    {
        var parts = new List<(ModelMesh, Func<System.Numerics.Vector3, System.Numerics.Vector3>)>(meshes.Count);
        foreach (var (m, local) in meshes)
        {
            var at = local;
            parts.Add((m, v => { var r = at * new Vector3(v.X, v.Y, v.Z); return new(r.X, r.Y, r.Z); }));
        }
        var (head, size, light) = LampHead.Of(parts, lit, emission);
        var centre = meshes.Exists(p => p.mesh.Bound != null && lit(p.mesh)) ? new Vector3(head.X, head.Y, head.Z) : sphereCenter;
        return (centre, size, light);
    }

    /// <summary>A lamp model's raster sight from its head (<see cref="LampCentre"/>, LampGrid.HeadSight); no engine call.</summary>
    static float[] ReadLampSight(List<(ModelMesh mesh, Transform3D local)> meshes, Vector3 c, LampHead source, Func<ModelMesh, bool> lit)
    {
        var from = new List<Vec3>(SourcePoints);
        foreach (var p in source.Points(SourcePoints)) from.Add(new Vec3(p.X, p.Y, p.Z));
        // the parts that do not light, and the solid faces of a lit part's texture that do not glow (LampHead.Dark: a
        // lamp painted in one mesh, its post and floor plate)
        var occ = Occluders(meshes, Transform3D.Identity, lit);
        var dark = source.Dark;
        var tris = new float[occ.Length + dark.Length];
        occ.CopyTo(tris, 0);
        dark.CopyTo(tris, occ.Length);
        var under = new List<Vec3>(LampGrid.PlatePoints);
        foreach (var p in source.Points(LampGrid.PlatePoints)) under.Add(new Vec3(p.X, p.Y, p.Z));
        return LampGrid.HeadSight(new Vec3(c.X, c.Y, c.Z), from, under, tris);
    }

    /// <summary>The lit parts of a lamp model as <see cref="AddNightLamps"/> takes them: the night glow's (NightGlow.Mark) and
    /// the self-lit ones.</summary>
    internal static readonly Func<ModelMesh, bool> LampLit = m => m.NightGlow != NightGlowForm.None || NightGlow.SelfLit(m);

    /// <summary>The texture archives a field model's textures come from, first to last (<see cref="ModelBuilder.TextureArchives"/>
    /// as a field sets it).</summary>
    internal static readonly string[] FieldTextureArchives = { MapArchive, ModelBuilder.TextureArchive, "Resource/Model/Effect" };

    /// <summary>A lamp model's head, light size and raster sight in its own space as <see cref="LampCentre"/> reads them in a
    /// field with the day/night cycle, read from the packs with no engine call (the setup's per-install read, LampHeads);
    /// null when the model does not read.</summary>
    internal static (Vector3 Head, float Size, float[] Sight)? ReadLampModel(NifSpec spec, PackSet packs, string archive, string entry)
    {
        var pa = ReadAsset(spec, packs, archive, entry, true, f => Brightness(packs, FieldTextureArchives, f));
        if (pa.Asset is not { } asset) return null;
        var (head, size, light) = ReadLampHead(asset.Meshes, ModelSphere(asset.Meshes).center, LampLit,
            (f, alpha, strength, low, high) => Emission(packs, FieldTextureArchives, f, alpha, strength, low, high));
        return (head, size, light is { } source ? ReadLampSight(asset.Meshes, head, source, LampLit) : null);
    }

    /// <summary>The lamp models whose head and sight <see cref="LampCentre"/> read live in this field (the model entries are the
    /// field's own, so each field reads its lamps again unless the setup's file holds them, <see cref="NightLampHeadsStored"/>)
    /// and the time <see cref="LampCentre"/> took for those and the stored ones, the file's first read with it (ms, part of
    /// <see cref="NightLampMs"/>).</summary>
    internal int NightLampHeadReads;
    internal double NightLampHeadMs;

    /// <summary>The lamp models whose head and sight came from the setup's per-install read (LampHeads) in this field.</summary>
    internal int NightLampHeadsStored;

    /// <summary>How many places across a lamp's light its sight looks out from (<see cref="LampCentre"/>).</summary>
    const int SourcePoints = 8;

    // a placement's basis (z-up) as LampGrid.Turned takes it: rows the images of the model's axes (Godot's columns)
    static System.Numerics.Matrix4x4 Numerics(Basis b) => new(
        b.Column0.X, b.Column0.Y, b.Column0.Z, 0,
        b.Column1.X, b.Column1.Y, b.Column1.Z, 0,
        b.Column2.X, b.Column2.Y, b.Column2.Z, 0,
        0, 0, 0, 1);

    // a texture's emission map (GlowTexels.Map) for a lamp's head; read only once per lamp model (ModelEntry.LampHead)
    (float[] Map, int W, int H)? EmissionMap(string fileName, bool alpha, float strength, float low, float high) =>
        Emission(packs, builder.TextureArchives, fileName, alpha, strength, low, high);

    // the same for a texture in archives (no engine call)
    static (float[] Map, int W, int H)? Emission(PackSet packs, string[] archives, string fileName, bool alpha, float strength, float low, float high)
    {
        var (archive, entry) = ModelBuilder.FindTexture(packs, archives, fileName);
        return archive != null && GlowTexels.Map(packs.Read(archive, entry), alpha, strength, low, high, out int w, out int h) is { } map
            ? (map, w, h) : null;
    }

    /// <summary>The main thread's time (ms) and allocations (KB) of <see cref="AddNightLamps"/>'s steps, its waits for the prep
    /// workers left out.</summary>
    internal double NightLampMs, NightLampKB;

    // the triangles of a model's parts that do not light (lit) and stand solid (opaque, unskinned), placed by xf (field z-up,
    // nine floats a triangle): what shuts in the light of a lamp or glowing object in its own model (LampGrid.Sight)
    static float[] Occluders(ModelEntry me, Transform3D xf, Func<ModelMesh, bool> lit) => Occluders(me.Meshes, xf, lit);

    static float[] Occluders(List<(ModelMesh mesh, Transform3D local)> meshes, Transform3D xf, Func<ModelMesh, bool> lit)
    {
        int count = 0;
        foreach (var (m, _) in meshes)
            if (Solid(m)) count += m.Indices.Length / 3 * 9;
        var t = new float[count];
        int o = 0;
        foreach (var (m, local) in meshes)
        {
            if (!Solid(m)) continue;
            var w = xf * local;
            float[] p = m.Positions;
            int[] ix = m.Indices;
            for (int i = 0; i + 2 < ix.Length; i += 3)
                for (int c = 0; c < 3; c++)
                {
                    int k = ix[i + c] * 3;
                    var v = w * new Vector3(p[k], p[k + 1], p[k + 2]);
                    t[o++] = v.X; t[o++] = v.Y; t[o++] = v.Z;
                }
        }
        return t;

        bool Solid(ModelMesh m) => !m.Skinned && m.Blend == BlendForm.Opaque && m.Positions != null && m.Indices != null && !lit(m);
    }

    /// <summary>The lamps and glowing objects <see cref="AddNightLamps"/> found, every one (null before it runs).</summary>
    internal List<NightLamps.Lamp> Lamps;

    /// <summary>The scene time the last <see cref="BuildSteps"/> holds static entities' material controllers at
    /// (<see cref="ModelBuilder.FreezeTimeNow"/>; -1 before one runs).</summary>
    internal float FreezeAt = -1f;

    /// <summary>How many night lamp lights <see cref="AddNightLamps"/> added, of how many candidates (lamps and glowing
    /// objects), how many candidates were glowing objects and how many already had a field light; how many lava or fluid surface
    /// tiles the raster left out.</summary>
    internal int NightLampsAdded, NightLampCandidates, NightLampGlows, NightLampOwnLit, NightLampEffects, NightLampTiles;

    /// <summary>The day and night cycle runs on this field (set on the main thread before <see cref="StartPrep"/>): only then
    /// does a model read mark its lamp parts (<see cref="NightGlow.Mark"/>); the prep workers read this copy, never the
    /// option itself.</summary>
    internal bool DayNight;

    // the night light of a map model that is no lamp: at the centre of its self-lit parts lit enough, in their mean lit colour
    // (weighted by lit share and size), reaching by their size; null when none is lit enough. When the shaders fade one of
    // its lit parts on its alpha controller, the parts too (NightLamps.GlowCycle, the path tracer's light; frozen: a static
    // entity's controllers, held at the build's time; litParts: the parts the light comes from; traced: for the path tracer;
    // with the cycle (DayNight) the emission, surface and parts' cycle too, for the raster's lamp grid; else none of them)
    NightLamps.Lamp? GlowLight(ModelEntry me, Transform3D xf, float scale, bool frozen, bool traced, out List<ModelMesh> litParts)
    {
        litParts = new List<ModelMesh>();
        Vector3 centre = default;
        int n = 0;
        double r = 0, g = 0, b = 0, wsum = 0;
        float share = 0;
        foreach (var (m, local) in me.Meshes)
        {
            if (m.Bound == null || NightGlow.LightTexture(m) is not var (tex, alpha)) continue;
            if (Texels(tex, alpha) is not { } lit || !NightLamps.Glows(lit)) continue;
            double w = lit.Share * Math.Max(1f, m.Bound[3] * m.Bound[3]);
            r += w * lit.R; g += w * lit.G; b += w * lit.B; wsum += w;
            share = MathF.Max(share, lit.Share);
            centre += local * new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]);
            n++;
        }
        if (n == 0) return null;
        centre /= n;
        float radius = 0;
        foreach (var (m, local) in me.Meshes)
        {
            if (m.Bound == null || NightGlow.LightTexture(m) == null) continue;
            var c = local * new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]);
            radius = MathF.Max(radius, c.DistanceTo(centre) + m.Bound[3] * local.Basis.Scale.X);
        }
        var colour = NightLamps.GlowColour(new((float)(r / wsum), (float)(g / wsum), (float)(b / wsum), share));
        if (colour == null) return null;
        var at = xf * centre;
        if (!traced && !DayNight) return new NightLamps.Lamp(new Vec3(at.X, at.Y, at.Z), NightLamps.RangeForSize(radius * scale), colour, radius * scale);
        // the raster's lamp light (LampGrid, with the cycle) takes the emission, surface and parts' cycle, not the lit meshes
        var parts = new List<NightLamps.GlowCycle.Part>();
        var partMeshes = new List<int>();
        Func<ModelMesh, bool> lightPart = m => NightGlow.LightTexture(m) != null;
        var emit = PartsEmit(me, lightPart, scale, out var surface, parts, traced ? litParts : null, traced, partMeshes);
        var head = new Vec3(at.X, at.Y, at.Z);
        // a cycling object's light stands at the lens it shows (both renderers, NightLamps.GlowCycle.Lens), the raster's shut
        // in by its own model as seen from each lens (the tracer's shadow rays stop at the housing)
        bool cycles = NightLamps.GlowCycle.AnyFades(parts);
        if (!traced)
            foreach (var (m, _) in me.Meshes)
                if (!cycles || lightPart(m)) OwnShadowFree.Add(m);
        if (cycles)
        {
            var occ = traced ? null : Occluders(me, xf, lightPart);
            var housing = xf * me.SphereCenter;
            for (int k = 0; k < parts.Count; k++)
            {
                var (m, local) = me.Meshes[partMeshes[k]];
                var w = xf * local;
                var c = w * new Vector3(m.Bound[0], m.Bound[1], m.Bound[2]);
                float lensSize = m.Bound[3] * local.Basis.Scale.X * scale;
                var lensAt = NightLamps.GlowCycle.Lens(Triangles(m, w), new Vec3(c.X, c.Y, c.Z), lensSize,
                    new Vec3(housing.X, housing.Y, housing.Z), out bool open);
                parts[k] = parts[k] with { At = lensAt, Size = lensSize, Open = open, Sight = occ == null ? null : LampGrid.Sight(lensAt, occ) };
            }
        }
        return new NightLamps.Lamp(head, NightLamps.RangeForSize(radius * scale), colour, radius * scale, emit,
            NightLamps.GlowCycle.Of(parts, frozen), surface,
            traced || cycles ? null : LampGrid.Sight(head, Occluders(me, xf, lightPart)), at.Z - xf.Origin.Z);
    }

    // a mesh's triangles placed by w (field z-up, nine floats a triangle; none without positions or indices)
    static float[] Triangles(ModelMesh m, Transform3D w)
    {
        if (m.Positions == null || m.Indices == null) return Array.Empty<float>();
        float[] p = m.Positions;
        int[] ix = m.Indices;
        var t = new float[ix.Length / 3 * 9];
        int o = 0;
        for (int i = 0; i + 2 < ix.Length; i += 3)
            for (int c = 0; c < 3; c++)
            {
                int k = ix[i + c] * 3;
                var v = w * new Vector3(p[k], p[k + 1], p[k + 2]);
                t[o++] = v.X; t[o++] = v.Y; t[o++] = v.Z;
            }
        return t;
    }

    // what a model's lit parts (those passing part) emit at full night, linear rgb: each part's mean emitted radiance
    // (GlowTexels.Emitted) as the field shader draws it (a glow map or an additive part's own texture added as it is; a lamp
    // part's night glow, its base texture times its form's strength and mask), weighted by the part's surface (its triangles'
    // area, else its bound's radius squared); null when none is known. surface: the lit parts' area at the entity's scale
    // (field units squared, 0 when not known). parts, when given, takes each lit part's (NightLamps.GlowCycle.Part);
    // litParts each lit part's meshes (LampPartKeys: a posed skinned copy and the model's own mesh); mark: the parts go into
    // LampParts (the path tracer's lamps; the raster's lamp grid reads the emission only); partMeshes each part's index in
    // me.Meshes. The path tracer and the raster's lamp grid both light by this emission, on one scale (NightLamps.TracedScale)
    float[] PartsEmit(ModelEntry me, Func<ModelMesh, bool> part, float scale, out float surface,
        List<NightLamps.GlowCycle.Part> parts = null, List<ModelMesh> litParts = null, bool mark = true, List<int> partMeshes = null)
    {
        double r = 0, g = 0, b = 0, wsum = 0, area = 0;
        for (int mi = 0; mi < me.Meshes.Count; mi++)
        {
            var (m, local) = me.Meshes[mi];
            if (m.Bound == null || !part(m)) continue;
            float[] sum = null;
            if (NightGlow.LightTexture(m) is var (tex, alpha) && Emitted(tex, alpha, 1f, -1f, 0f) is { } lit)
                sum = Add(sum, lit);
            if (m.NightGlow != NightGlowForm.None && m.Textures.TryGetValue("base", out var bt) && !string.IsNullOrEmpty(bt))
            {
                var (k, lo, hi) = NightGlow.Param(m.NightGlow, m.NightGlowTop);
                if (Emitted(bt, m.Blend != BlendForm.Opaque, k, lo, hi) is { } night)
                    sum = Add(sum, night);
            }
            if (sum == null) continue;
            if (mark) LampParts.Add(m);
            if (litParts != null) LampPartKeys.Add(litParts, me.Data, mi, m);
            double rad = m.Bound[3] * local.Basis.Scale.X * scale, tri = TriangleArea(m, local) * scale * scale;
            double w = Math.Max(tri > 0 ? tri : rad * rad, 1e-6);
            area += tri;
            float er = Math.Min(sum[0], 1f), eg = Math.Min(sum[1], 1f), eb = Math.Min(sum[2], 1f);
            r += w * er; g += w * eg; b += w * eb; wsum += w;
            parts?.Add(new(new[] { er, eg, eb }, (float)w, m.AlphaAnim, m.MaterialAlpha));
            partMeshes?.Add(mi);
        }
        surface = (float)area;
        return wsum > 0 ? new[] { (float)(r / wsum), (float)(g / wsum), (float)(b / wsum) } : null;

        static float[] Add(float[] a, float[] c) => a == null ? c : c == null ? a : new[] { a[0] + c[0], a[1] + c[1], a[2] + c[2] };
    }

    // a mesh's triangles' area placed by local (model units squared); 0 without its triangles
    static double TriangleArea(ModelMesh m, Transform3D local)
    {
        if (m.Positions is not { } p || m.Indices is not { } ix) return 0;
        double s = 0;
        for (int i = 0; i + 2 < ix.Length; i += 3)
        {
            Vector3 a = local * At(ix[i]), b = local * At(ix[i + 1]), c = local * At(ix[i + 2]);
            s += (b - a).Cross(c - a).Length() * 0.5;
        }
        return s;

        Vector3 At(int k) => new(p[k * 3], p[k * 3 + 1], p[k * 3 + 2]);
    }

    /// <summary>The parts whose emission makes a lamp's or glowing object's traced light (<see cref="AddNightLamps"/>): their
    /// sun shadow casters cast for the rasterizer only, as the traced light is the sphere of those parts and would be shut
    /// in by them (<see cref="AddShadowCells"/>).</summary>
    internal readonly HashSet<ModelMesh> LampParts = new(ReferenceEqualityComparer.Instance);

    /// <summary>The raster's lamps' own meshes that cast no lamp shadow (no LampShadows.StaticLayer): a lamp's whole model, whose
    /// shut-in its lamp grid light already holds (LampGrid.Sight); of a cycling object only the lit parts, its light standing
    /// at the lens outside the housing, which casts.</summary>
    internal readonly HashSet<ModelMesh> OwnShadowFree = new(ReferenceEqualityComparer.Instance);

    // each lamp's and glowing object's lit parts and entity (AddNightLamps), for TraceLamps
    readonly Dictionary<NightLamps.Lamp, List<ModelMesh>> lampMeshes = new();
    readonly Dictionary<NightLamps.Lamp, FieldEntity> lampEntity = new();

    /// <summary>The lit parts of the lamps the path tracer carries as traced lights (<see cref="TraceLamps"/>), with their kind
    /// (<see cref="LampPartGlow"/>, <see cref="LampPartHead"/>): drawn for a traced entity (<see cref="TracedEntities"/>),
    /// their emission is left off the paths' bounces where their traced light brings it (<see cref="BuildFieldMesh"/>).</summary>
    internal readonly Dictionary<ModelMesh, int> TracedParts = new(ReferenceEqualityComparer.Instance);
    /// <summary>A glowing object's lit part (<see cref="NightLamps.Lamp.DayLit"/>): its traced light shines day and night, so
    /// its emission is off the bounces always (field_lit rt_lamp_part 1).</summary>
    internal const int LampPartGlow = 1;
    /// <summary>A lamp head's lit part: its traced light takes the night share (ms2_night_glow), so its emission stays on the
    /// bounces for the rest, by day in full (field_lit rt_lamp_part 2).</summary>
    internal const int LampPartHead = 2;

    /// <summary>The entities whose lamp the path tracer carries as a traced light (<see cref="TraceLamps"/>): they draw in
    /// their own groups (<see cref="Group"/>), so a copy of the same model left out by the tracer's cap keeps its parts'
    /// emission on the bounces, as no light carries its power.</summary>
    internal readonly HashSet<FieldEntity> TracedEntities = new(ReferenceEqualityComparer.Instance);

    /// <summary>Takes the path tracer's pick of <see cref="Lamps"/> (NightLamps.Traced), before <see cref="BuildSteps"/>.</summary>
    internal void TraceLamps(IEnumerable<NightLamps.Lamp> traced)
    {
        foreach (var l in traced)
        {
            if (lampMeshes.TryGetValue(l, out var lit))
                foreach (var m in lit) TracedParts[m] = l.DayLit ? LampPartGlow : LampPartHead;
            if (lampEntity.TryGetValue(l, out var e)) TracedEntities.Add(e);
        }
    }
    static readonly StringName ShadowRenderers = "shadow_renderers";
    const int ShadowRasterizer = 1;

    // a texture's emitted radiance (GlowTexels.Emitted), read once per pack set and held by it
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, float[]>> emitted = new();

    float[] Emitted(string fileName, bool alpha, float strength, float low, float high)
    {
        var cache = emitted.GetOrCreateValue(packs);
        string key = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(alpha ? 'a' : 'g')}:{strength}:{low}:{high}:{fileName.ToLowerInvariant()}");
        if (cache.TryGetValue(key, out var hit)) return hit;
        var (archive, entry) = builder.FindTexture(fileName);
        var res = archive == null ? null : GlowTexels.Emitted(packs.Read(archive, entry), alpha, strength, low, high);
        cache[key] = res;
        return res;
    }

    // a painted lamp's base texture's brightness grid (GlowTexels.Brightness) for its top (NightGlow.Top): read once per
    // lamp model as it loads (the prep's workers, or the main thread for a model the cache read without the cycle)
    (float[] Map, int W, int H)? GlowBrightness(string fileName) => Brightness(packs, builder.TextureArchives, fileName);

    // the same for a texture in archives (no engine call)
    static (float[] Map, int W, int H)? Brightness(PackSet packs, string[] archives, string fileName)
    {
        var (archive, entry) = ModelBuilder.FindTexture(packs, archives, fileName);
        return entry != null && GlowTexels.Brightness(packs.Read(archive, entry), out int w, out int h) is { } map ? (map, w, h) : null;
    }

    // the lit texels of a glow or additive texture, read once per pack set and held by it (null: not found or not readable)
    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, GlowTexels.Result?>> texels = new();

    GlowTexels.Result? Texels(string fileName, bool alpha)
    {
        var cache = texels.GetOrCreateValue(packs);
        string key = (alpha ? "a:" : "g:") + fileName.ToLowerInvariant();
        if (cache.TryGetValue(key, out var hit)) return hit;
        var (archive, entry) = builder.FindTexture(fileName);
        var res = archive == null ? null : GlowTexels.Of(packs.Read(archive, entry), alpha);
        cache[key] = res;
        return res;
    }

    readonly Dictionary<string, ModelEntry> models = new(StringComparer.OrdinalIgnoreCase);

    public FieldBuilder(PackSet packs, AssetIndex assets, ModelBuilder builder)
    {
        this.packs = packs; this.assets = assets; this.builder = builder;
        builder.TextureArchives = [.. FieldTextureArchives];   // effect meshes (fountains, torches) use Effect.m2d textures
    }

    /// <summary>MS2 (x, y, z) -> Godot (x, z, -y).</summary>
    public static Vector3 ToGodotPoint(Vec3 p) => new((float)p.X, (float)p.Z, (float)-p.Y);

    /// <summary>MS2 z-up to Godot y-up as <see cref="ToGodotPoint"/> maps it: x stays, y to -z, z to y. The basis is
    /// written with 0 and 1 entries: a rotation by -pi/2 has a float cosine of -4.4e-8, not 0, and moves points off.</summary>
    public static Transform3D ZupToYup => new(new Basis(new Vector3(1, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 1, 0)), Vector3.Zero);

    /// <summary>SceneGraphService::AttachSceneGraph for each of the entity's AttachedObjects entries: the node named by the
    /// attach point (the scene root when empty), here only the root (the point empty or the model's root name; empty only for
    /// an entity without a NIF model, <paramref name="me"/> null).</summary>
    void AddAttached(FieldEntity e, ModelEntry me)
    {
        if (e.Raw == null || !e.Raw.Sets.ContainsKey("AttachedObjects")) return;
        foreach (var a in e.AttachedObjects())
        {
            var (aa, ae) = assets.Resolve(a.Llid);
            bool root = a.AttachPoint.Length == 0 || (me != null && string.Equals(a.AttachPoint, me.Data.RootName, StringComparison.Ordinal));
            if (aa == null || ae == null || !root || !string.Equals(aa, FieldEntity.EffectArchive, StringComparison.OrdinalIgnoreCase))
            {
                AttachedNotPlaced++;
                continue;
            }
            AttachedEffects.Add((e, e.Transform.Compose(a.Local), aa, ae));
        }
    }

    ModelEntry Model(string llid)
    {
        if (models.TryGetValue(llid, out var me)) return me;
        var (archive, entry) = assets.Resolve(llid);
        return ModelAt(llid, archive, entry);
    }

    // the model of one pack entry, cached in models by key (an llid, or PlacedKey + the pack path)
    ModelEntry ModelAt(string llid, string archive, string entry)
    {
        ModelEntry me = null;
        if (archive != null && entry != null && packs.Exists(archive, entry))
        {
            // the process's model cache (NifCache): a model a field built before is not parsed again; this field holds
            // it (Lease) until it is freed
            var asset = NifCache.Model(packs, (archive + "/" + entry).ToLowerInvariant(), NifCache.CacheClass.DependTime, Lease,
                                       () => LoadAsset(archive, entry));
            if (asset != null)
            {
                if (asset.ControllersError != null) GD.PushWarning($"controllers {llid}: {asset.ControllersError}");
                me = new ModelEntry { Key = llid, Data = asset.Data, Meshes = asset.Meshes, Lines = asset.Lines, Bounds = asset.Bounds, Collision = asset.Collision,
                                      Overlap = asset.Overlap, Elsewhere = DrawsInstance?.Invoke(llid, asset.Data, asset.Controllers) == true,
                                      AnimatesMaterial = asset.Data.Meshes.Any(m => m.AnimatesMaterial), Particles = asset.Particles };
                (me.SphereCenter, me.SphereRadius) = ModelSphere(asset.Meshes);
            }
        }
        if (me == null) Missing++;
        models[llid] = me;
        return me;
    }

    const string PlacedKey = "placed:";

    /// <summary>
    /// The model a placed cube's entity draws (CubeMapInformationService::CreateCube, cubemapinformationservice_3.cpp:2655-2665):
    /// with an install preset the preset entity's own NifAsset (<paramref name="e"/> is that entity), else the MS2CubeProp
    /// entity CreateCube names "urn:gamebryo-scenegraph:" + the install asset's file stem (FUN_1410b77e0, :1674-1700), found
    /// here as the item's carried model is: the asset's pack entry, else the pack's file of that name. Cached with the
    /// field's models; null when it does not load.
    /// </summary>
    internal ModelEntry PlacedModel(FieldEntity e, string installAsset)
    {
        if (Ms2.Ui.FieldCollision.NifLlid(e) is { } llid) return Model(llid);
        if (string.IsNullOrEmpty(installAsset) || Ms2.Ui.Items.ItemData.ModelPackEntry(installAsset) is not var (pack, file)) return null;
        string key = PlacedKey + installAsset;
        if (models.TryGetValue(key, out var me)) return me;
        string entry = packs.Exists(pack, file.ToLowerInvariant()) ? file.ToLowerInvariant() : packs.FindByFileName(pack, System.IO.Path.GetFileName(file));
        if (Array.IndexOf(builder.TextureArchives, pack) < 0) builder.TextureArchives = [.. builder.TextureArchives, pack];
        return ModelAt(key, pack, entry);
    }

    static readonly string[] ScenegraphArchives = { "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Effect" };

    /// <summary>
    /// Resolves a spawned entity's NifAsset URN ("urn:gamebryo-scenegraph:&lt;name&gt;" or "urn:llid:&lt;id&gt;", e.g. a
    /// field billboard balloon spawned via SSG_INTERACT_ADD mode 9, scenestategame.cpp:6350-6395) to a cached <see cref="ModelEntry"/>.
    /// </summary>
    internal ModelEntry ScenegraphModel(string urn)
    {
        if (string.IsNullOrEmpty(urn)) return null;
        if (urn.StartsWith("urn:llid:", StringComparison.OrdinalIgnoreCase)) return Model(urn["urn:llid:".Length..]);
        string stem = urn.StartsWith("urn:gamebryo-scenegraph:", StringComparison.OrdinalIgnoreCase)
            ? urn["urn:gamebryo-scenegraph:".Length..] : urn;
        if (string.IsNullOrEmpty(stem)) return null;
        string key = "sg:" + stem.ToLowerInvariant();
        if (models.TryGetValue(key, out var me)) return me;
        string fileName = stem.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) ? stem : stem + ".nif";
        foreach (var pack in ScenegraphArchives)
        {
            string entry = packs.Exists(pack, fileName.ToLowerInvariant()) ? fileName.ToLowerInvariant()
                : packs.FindByFileName(pack, System.IO.Path.GetFileName(fileName));
            if (entry == null) continue;
            if (Array.IndexOf(builder.TextureArchives, pack) < 0) builder.TextureArchives = [.. builder.TextureArchives, pack];
            return ModelAt(key, pack, entry);
        }
        return null;
    }

    /// <summary>The mesh the field's MultiMeshes draw for a model mesh (ModelBuilder.BuildMesh with the instance colour). For the
    /// copies of a traced lamp (<paramref name="traced"/>, <see cref="TracedEntities"/>), its lit part (<see cref="TracedParts"/>)
    /// leaves its emission off the paths' bounces, which its traced light lights.</summary>
    internal ArrayMesh BuildFieldMesh(ModelMesh mesh, bool traced)
    {
        var built = builder.BuildMesh(mesh, skin: false, instanceColor: true);
        if (traced && TracedParts.TryGetValue(mesh, out int kind))
            for (var m = built.SurfaceGetMaterial(0) as ShaderMaterial; m != null; m = m.NextPass as ShaderMaterial)
                m.SetShaderParameter(ShaderParam.RtLampPart, kind);
        return built;
    }

    /// <summary>The glow pass material of a model mesh, or null (ModelBuilder.GlowMaterial).</summary>
    internal Material GlowOf(ModelMesh mesh) => builder.GlowMaterial(mesh, mesh.Uvs1 != null, -1f);

    /// <summary>The instance colour the field draws an entity with: its MaterialColor tint (EntityTint.Of), or alpha 0 for the
    /// NIF material's own ambient and diffuse.</summary>
    internal static Color ColorOf(FieldEntity e) => InstanceColor(e);

    /// <summary>A field model as the field build uses it: its data, meshes at the file's pose, bounds, collision and
    /// its own controllers' animation (FieldProps). Shared by every field that uses the model (NifCache); read only.</summary>
    sealed class ModelAsset
    {
        public ModelData Data;
        public readonly List<(ModelMesh mesh, Transform3D local)> Meshes = new();
        public readonly List<(ModelMesh mesh, Transform3D local)> Lines = new();
        public Aabb Bounds;
        public readonly List<Shape3D> Collision = new();
        public readonly List<Shape3D> Overlap = new();
        public KfAnimation Controllers;     // null: none
        public string ControllersError;
        public EffectScene Particles;       // null: no emitting particle system (ParticlesOf)
    }

    /// <summary>
    /// A field model's particle systems as an effect scene with no meshes but the mesh-particle masters (the field draws
    /// the rest; the masters only as each particle's clone, NifModel.MasterParticleBlocks). Every node of the model's graph
    /// updates with it, so its NiPSParticleSystems simulate as an effect's do (EffectInstance). A system with no emitter, or
    /// under a node that is culled in the file (its subtree is not drawn), is left out.
    /// STILL-OPEN: a visibility controller that unculls such a node over time; a static entity's systems (updated once, at
    /// add time, so nothing is emitted: FieldBuilder.IsStatic) are not run at all.
    /// </summary>
    static EffectScene ParticlesOf(NifFile nif) => EffectScene.LoadParticlesOnly(nif, started: false);

    /// <summary>A field model read with no engine call (<see cref="ReadAsset"/>, on a prep worker or the main thread): the
    /// <see cref="ModelAsset"/> but its collision shapes, whose faces are here, and the warnings the read made, which
    /// <see cref="LoadAsset"/> pushes on the main thread in the order they came.</summary>
    sealed class PreppedAsset
    {
        public ModelAsset Asset;   // null: the read failed (the last warning says why)
        public readonly List<(Vector3[] Faces, bool Convex)> Shapes = new();
        public readonly List<string> Warnings = new();
    }

    static PreppedAsset ReadAsset(NifSpec spec, PackSet packs, string archive, string entry, bool dayNight, Func<string, (float[] Map, int W, int H)?> bright)
    {
        var pa = new PreppedAsset();
        var me = new ModelAsset();
        try
        {
            // a model path that names a KFM reads the KFM's nif
            var nif = GlowWeights.Load(spec, packs, archive, KfmFile.ModelEntry(packs, archive, entry));
            var md = ModelData.Load(nif);
            NightGlow.Mark(archive, entry, md, dayNight, bright);
            // ModelBuilder.Read's warnings, pushed by LoadAsset
            foreach (var w in md.Warnings) pa.Warnings.Add($"model {archive}/{entry}: {w}");
            me.Data = md;
            try { me.Controllers = KfAnimation.PropControllers(nif); }
            catch (Exception ex) { me.ControllersError = ex.Message; }
            try { me.Particles = ParticlesOf(nif); }
            catch (Exception ex) { pa.Warnings.Add($"particles {archive}:{entry}: {ex.Message}"); }
            foreach (var cm in PhysXCollision.Load(nif))
            {
                // A triangle's front is its PhysX normal (v1 - v0) x (v2 - v0); Godot takes Plane(v0, v1, v2), the
                // opposite, so each triangle goes in as (v0, v2, v1). The CCT's triangle sweeps test a triangle from
                // its front only unless it carries TCF_DOUBLE_SIDED (NxUtilLib.h:17-24, the flags getTriangle fills,
                // CharacterControllerCallbacks.cpp:173), and no MS2 NiPhysXMeshDesc sets NX_MESH_DOUBLE_SIDED (Mesh
                // Flags 0), so a triangle mesh is one-sided: a capsule inside a closed prop's volume touches none of
                // it. A convex shape's hull triangles go to the sweeps with edge flags 7 and no TCF_DOUBLE_SIDED
                // (outputConvexToStream, CharacterControllerCallbacks.cpp:367), so they are one-sided too.
                var faces = new Vector3[cm.Triangles.Length];
                for (int i = 0; i < faces.Length; i++)
                {
                    int v = cm.Triangles[i - i % 3 + (3 - i % 3) % 3] * 3;     // 0, 2, 1 of each triangle
                    faces[i] = new Vector3(cm.Vertices[v], cm.Vertices[v + 1], cm.Vertices[v + 2]);
                }
                if (faces.Length < 3) continue;
                pa.Shapes.Add((faces, cm.Convex));
            }
            bool first = true;
            foreach (var m0 in md.Meshes.Concat(md.Lines))
            {
                // a skinned mesh is drawn at the file's node pose (nothing animates it here), not at its bind shape
                var m = m0.Skinned ? md.Posed(m0) : m0;
                var world = m.Skinned ? Xform.Identity
                          : (m.ParentBone >= 0 ? md.Bones[m.ParentBone].World : Xform.Identity).Compose(m.Local);
                var local = ModelBuilder.ToGodot(md.RootLocal.Compose(world));
                (m.Lines ? me.Lines : me.Meshes).Add((m, local));
                for (int i = 0; i < m.Positions.Length; i += 3)
                {
                    var p = local * new Vector3(m.Positions[i], m.Positions[i + 1], m.Positions[i + 2]);
                    if (first) { me.Bounds = new Aabb(p, Vector3.Zero); first = false; }
                    else me.Bounds = me.Bounds.Expand(p);
                }
            }
            pa.Asset = me;
        }
        catch (Exception ex)
        {
            pa.Warnings.Add($"model {archive}:{entry}: {ex.Message}");
        }
        return pa;
    }

    /// <summary>A field model as <see cref="ModelAt"/> caches it: the prep's read when a worker made it
    /// (<see cref="TakePrepped"/>), else read here; its warnings pushed and its collision shapes made (main thread).</summary>
    ModelAsset LoadAsset(string archive, string entry)
    {
        var pa = TakePrepped((archive + "/" + entry).ToLowerInvariant());
        if (pa == null) { pa = ReadAsset(builder.Spec, packs, archive, entry, DayNight, GlowBrightness); prepMainReads++; }
        foreach (var w in pa.Warnings) GD.PushWarning(w);
        var me = pa.Asset;
        if (me == null) return null;
        foreach (var (faces, convex) in pa.Shapes)
        {
            me.Collision.Add(new ConcavePolygonShape3D { Data = faces, BackfaceCollision = false });
            // checkOverlapCapsule has no sides: a triangle mesh counts from either side, and a convex shape is a
            // solid volume, so a capsule wholly inside a hull overlaps it
            me.Overlap.Add(convex ? new ConvexPolygonShape3D { Points = faces }
                                  : new ConcavePolygonShape3D { Data = faces, BackfaceCollision = true });
        }
        return me;
    }

    public Node3D Build(FieldMap map)
    {
        foreach (var _ in BuildSteps(map)) { }
        return World;
    }

    /// <summary>The finished field from <see cref="BuildSteps"/>.</summary>
    public Node3D World { get; private set; }

    /// <summary>
    /// Marks a collision shape as an entity's: CPhysXHelper::GetEntityFromActor (physxhelper.cpp:269) finds the entity of
    /// every field prop's actor, and the hit report keeps it. The value is the entity's MapAttribute (0xde5dd580), "" when
    /// it has none.
    /// </summary>
    public static void TagGround(CollisionShape3D cs, string material) => cs.SetMeta(GroundMeta, material ?? "");

    /// <summary>
    /// The MapAttribute of the entity a touched shape owner belongs to: null when the shape has no entity
    /// (GameObjectControllerHitReport::onShapeHit, 0x140cfade0, then clears the report's entity), "" when the entity has none.
    /// </summary>
    public static string GroundMaterial(Node owner) =>
        owner != null && owner.HasMeta(GroundMeta) ? (string)owner.GetMeta(GroundMeta) : null;

    // CubeMapInformationService::GeneratePhysX (Ms2.Ui.FieldCollision.GeneratedBox)
    BoxShape3D GeneratePhysXBox(FieldEntity e, out Transform3D at)
    {
        var (c, d, rotZ) = Ms2.Ui.FieldCollision.GeneratedBox(e);
        at = new Transform3D(new Basis(Vector3.Back, Mathf.DegToRad((float)rotZ)), new Vector3((float)c.X, (float)c.Y, (float)c.Z));
        return BoxOf(new Vector3((float)d.X, (float)d.Y, (float)d.Z));
    }

    // boxes of one size share one shape resource: a field has thousands of boxes of a few sizes, and every shape is a
    // wrapper the SDK tracks for the whole session; nothing changes a shape after it is built
    readonly System.Collections.Generic.Dictionary<Vector3, BoxShape3D> boxes = new();
    internal BoxShape3D BoxOf(Vector3 size)
    {
        if (!boxes.TryGetValue(size, out var b)) boxes[size] = b = new BoxShape3D { Size = size };
        return b;
    }

    /// <summary>
    /// <see cref="Build"/> in steps: it yields after each entity of the first pass and after each instancing group, so a
    /// caller can spread the build over frames (Field: the field load behind the loading screen). The nodes are built off
    /// the tree; <see cref="World"/> holds the result once the sequence ends.
    /// </summary>
    public IEnumerable<int> BuildSteps(FieldMap map)
    {
        World = null;
        Load?.Begin(map.Entities.Count);
        doubledCubes.Clear();
        DoubledCubesLeftOut = 0;
        float freezeAt = FreezeAt = ModelBuilder.FreezeTimeNow();
        var world = new Node3D { Name = "World", Transform = ZupToYup };
        building = world;
        var visuals = new Node3D { Name = "Visuals" };
        var colliders = new Node3D { Name = "Colliders" };
        Colliders = colliders;
        world.AddChild(visuals);
        world.AddChild(colliders);
        var twoSided = new TwoSidedSpace { Name = "TwoSided" };
        colliders.AddChild(twoSided);
        var npcGround = new NpcGroundSpace { Name = "NpcGround" };
        colliders.AddChild(npcGround);
        // the field's static colliders: physics server bodies (FieldBodies), a node for all of them rather than a StaticBody3D
        // per body and a CollisionShape3D per shape; a hit's shape tag (ColliderTags) holds what the shape node's metas did
        var bodies = new FieldBodies { Name = "Bodies" };
        colliders.AddChild(bodies);
        Bodies = bodies;
        TwoSided = twoSided;
        NpcGround = npcGround;
        Visuals = visuals;

        // key: the llid, plus the shell group and, for an own-group shell, the instancing batch (see ShellOf / BatchKey)
        var groups = new Dictionary<string, List<FieldEntity>>(StringComparer.OrdinalIgnoreCase);
        var chunks = new Dictionary<(int, int), FieldBody>();

        // colliders of entities with a PropCollisionGroup (8 = water) go to their own bodies, of that group and on the
        // layer of their group (bit n = group n; group 0 stays on layer 1), so a query's mask is the client's groups mask
        var groupChunks = new Dictionary<(int, int, int), FieldBody>();
        FieldBody Chunk(Vec3 p, int group = 0)
        {
            var key = ((int)Math.Floor(p.X / ChunkSize), (int)Math.Floor(p.Y / ChunkSize));
            if (group != 0)
            {
                if (!groupChunks.TryGetValue((key.Item1, key.Item2, group), out var gb))
                {
                    gb = bodies.Create(1u << group, 0, group);
                    groupChunks[(key.Item1, key.Item2, group)] = gb;
                }
                return gb;
            }
            if (!chunks.TryGetValue(key, out var body))
            {
                body = bodies.Create(1, 1, 0);   // a StaticBody3D's default layer and mask
                chunks[key] = body;
            }
            return body;
        }

        // the ladders' and ropes' meshes: one body per group, on the layers a chunk of that group has (ClimbBodies)
        var climbBodies = new Dictionary<int, FieldBody>();
        FieldBody ClimbBody(int group)
        {
            if (!climbBodies.TryGetValue(group, out var cb))
                climbBodies[group] = cb = group != 0 ? bodies.Create(1u << group, 0, group) : bodies.Create(1, 1, 0);
            return cb;
        }

        // the copies that receive no sun shadow (ShadowReceivers): their meshes (opaque and blended) draw in groups of their
        // own whose ms2_receive instance uniform (field_lit.gdshader) is 0; world/FieldProps does the same for its entities
        var notReceiving = ShadowReceivers.NotReceiving(map.Entities, ShadowLevel);

        // the interact mesh objects (Ms2.Ui.LiveInteractObjects): those whose state sets IsVisible are drawn whatever the load's
        // IsVisible (their registration's vfunc_3(0) sets it true), and those with a reactable model swap their draws and NIF
        // collision with it (InteractReactableDraws, InteractColliders)
        var interactRows = InteractObjectTable.Shared(packs);
        var reactableModels = Ms2.Ui.LiveInteractObjects.ReactableModels(map.Entities, interactRows);
        var stateShown = Ms2.Ui.LiveInteractObjects.StateShownMeshes(map.Entities, interactRows);
        var playedAsEffect = new HashSet<FieldEntity>();   // played through the effect runtime: no reactable twin (ReactableTwin)

        int entityIndex = -1;
        foreach (var e in map.Entities)
        {
            entityIndex++;
            yield return 0;                             // (before the entity: its paths may end with continue)
            bool grouped = false;
            try
            {
                var xf = ModelBuilder.ToGodot(e.Transform);

                if (e.ModelName is "PhysXWhitebox" or "MS2PhysXWhitebox")
                {
                    var d = e.Vector("ShapeDimensions");
                    if (d.X > 0 && d.Y > 0 && d.Z > 0)
                    {
                        // PhysXWhiteboxService: a box centred on the entity, half extents = ShapeDimensions / 2, in the
                        // entity's PropCollisionGroup (PhysXWhiteboxService.cpp:392-395, :440)
                        // its prop goes to the scene graph with the entity (PhysXWhiteboxService.cpp:173-183) and
                        // ecrPhysX::PropService keeps it as the entity's prop (:237-238) like any other, so a touched
                        // whitebox is the hit report's entity
                        var whitebox = BoxOf(new Vector3((float)d.X, (float)d.Y, (float)d.Z));
                        bodies.Add(Chunk(e.Position, (int)e.Number("PropCollisionGroup")), whitebox, xf,
                            new ShapeTag(e.Get("MapAttribute") ?? "", Cell: CellOf(e), CoupleBlocked: Ms2.Ui.Skills.CoupleEmotionCast.EntityRefusesPlacement(e), Unseen: true));
                        npcGround.Add(whitebox, xf);
                        Whiteboxes++;
                    }
                    continue;
                }

                var cube = IndexCube(e);
                if (SearchIndexOf(e) is var searchIdx and > 0) SearchIndexEntities[searchIdx] = e;

                // the npc ground (NpcGroundSpace) takes the server's collider for the entity: a fluid mesh none, a
                // GeneratePhysX entity its box only (not its NIF's PhysX meshes; a GeneratePhysX entity with no Mesh, such
                // as an MS2InteractActor, gets the box too), any other mesh its NIF's PhysX meshes; DisableCollision does
                // not matter there
                bool isMesh = e.HasMixin("Mesh");
                bool fluid = isMesh && e.Get("CubeType") == "Fluid";
                BoxShape3D generated = null;
                var generatedAt = default(Transform3D);
                if (e.HasMixin("MS2MapProperties") && e.Bool("GeneratePhysX"))
                {
                    generated = GeneratePhysXBox(e, out generatedAt);
                    if (!fluid) { int g = npcGround.Add(generated, generatedAt); cube?.Ground.Add(g); }
                }

                // an entity with no NIF model has nothing to draw: one with no NifAsset llid (a trigger mesh with a
                // ProxyNifAsset only) or one whose llid does not load. The GeneratePhysX box needs no NIF
                // (FieldCollision.GeneratesBox), so such an entity still gets its box below
                var llid = Ms2.Ui.FieldCollision.NifLlid(e);
                var me = llid != null ? Model(llid) : null;
                // a trigger actor has no NIF here (its model is the actor's, world/FieldNpcs.TriggerActor), but the client's
                // entity has its scene graph all the same, so its attached nifs go under the root (CreateAttachedSceneGraphs)
                // and world/FieldTriggers shows and hides them with the actor's events
                if (me == null && Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) == Ms2.Net.Packets.TriggerObjectKind.Actor) AddAttached(e, null);
                if (me == null && !Ms2.Ui.FieldCollision.GeneratesBox(e)) continue;
                // the NIF PhysX meshes of a model without PhysXProp never reach the scene (FieldCollision.NifPhysX): a field
                // breakable's only collision is the NxCollision box that follows the marker (world/FieldBreakables; kept
                // here, a moving platform's mesh would stay at rest under the box and stop the ride), an interact object's the
                // ShapeDimension box the server's object brings (world/FieldInteractDraws), and an effect mesh or a portal has
                // none. The npc ground leaves them out too: the server places and moves the npcs, so a floor missing from it
                // changes nothing live; an offline npc walk that samples npcGround on one of these floors would fall through it.
                bool nifPhysX = Ms2.Ui.FieldCollision.NifPhysX(e);
                if (me != null && isMesh && !fluid && generated == null && nifPhysX)
                    foreach (var shape in me.Collision) { int g = npcGround.Add(shape, xf); cube?.Ground.Add(g); }

                if (me != null)
                {
                    // a visible dynamic model's particle systems run (ParticlesOf), whichever draw takes its meshes; a model that
                    // plays through the effect runtime (PlaysAsEffect) runs them there, so a skinned EffectMesh map model, which
                    // stays on the prop path, runs them here
                    var (ea, ee) = assets.Resolve(llid);
                    // a portal's entity is built whatever its load IsVisible: its CPortal shows and hides it (Ms2.Ui.PortalDraws)
                    bool portal = e.HasMixin("Portal");
                    bool asEffect = ea != null && ee != null && (portal ? e.IsEffectModel(ea, me.Data) : e.PlaysAsEffect(ea, me.Data));
                    if (portal && !asEffect) PortalsNotFollowing++;
                    // a ugc banner's entity is built whatever its load IsVisible too: UgcBannerObject::SetVisible shows and
                    // hides it (ugcbannerobject.cpp:38-45; world/FieldBannerDraws hides the ones loaded hidden, the static draws
                    // here and the animated props by FieldBannerDraws.UseProps)
                    bool shown = e.Bool("IsVisible", true) || stateShown.Contains(e) || IsUgcBanner(e);
                    // a trigger mesh, rope / ladder or cube is built whatever its load IsVisible as well: the client makes
                    // the entity either way and the Trigger packet's event shows or hides it (TriggerObjectMesh::vfunc_2,
                    // triggeractioncli.cpp:651,679: FadeEntity and FUN_140b60e40; TriggerObjectCube::vfunc_2, :821), so
                    // one loaded hidden that the field entry's states show is drawn (world/FieldTriggers starts it hidden).
                    // Its particle systems keep the load IsVisible. STILL-OPEN: they are in its scene graph, so a dynamic one loaded
                    // hidden should start them hidden and its events switch them; none in the data (KMS and GMS2: 2 hidden trigger
                    // draws with a particle model, both static on 52010018_qd, which run no particles shown or hidden; tests
                    // Ms2.Ui.Tests/TriggerHiddenParticlesCensusTests).
                    // One drawn as an animated prop (Elsewhere) is built there too, and world/FieldTriggers.UseProps hides
                    // the ones loaded hidden.
                    // an opaque map cube with the world box and shape of an earlier one at its position (a full block first,
                    // or one shape turned one way): the client draws both and they z-fight; ours draws the first only, its
                    // collision stays (Ms2.Ui.DoubledCubes). A blended one, a fluid or a model with an alpha blended mesh,
                    // neither hides nor is hidden
                    if (shown && e.HasMixin("MS2CubeProp"))
                    {
                        bool blended = fluid;
                        foreach (var (mesh, _) in me.Meshes) blended |= mesh.AlphaBlendOn;
                        var box = xf * me.Bounds;
                        var (lo, hi) = (box.Position, box.End);
                        me.Shape ??= Ms2.Ui.CubeShape.Of(me.Data);
                        if (doubledCubes.Covers(e, new Vec3(lo.X, lo.Y, lo.Z), new Vec3(hi.X, hi.Y, hi.Z), blended, me.Shape.Value))
                        {
                            DoubledCubesLeftOut++;
                            shown = false;
                        }
                    }
                    bool built = shown || IsTriggerDrawn(e);
                    if (me.Particles != null && shown && !asEffect)
                    {
                        // a static entity's own particle systems draw nothing (an emitter emits nothing on its first
                        // update, and a static entity is updated only on entering the world and on a property change);
                        // those of a switched instancing run as the instancing's (InstancedParticleBatches)
                        if (IsStatic(e))
                        {
                            StaticParticleModels.Add(e.ModelName);
                            // one instancing per model (llid): the entity class name is shared by every trigger mesh
                            if (!staticParticles.TryGetValue(llid, out var sp)) staticParticles[llid] = sp = (me.Particles, new List<FieldEntity>());
                            sp.ents.Add(e);
                        }
                        else ParticleEntities.Add((e, me.Particles));
                    }
                    if (asEffect) { EffectEntities.Add((e, ea, ee)); playedAsEffect.Add(e); }
                    else if (built && me.Elsewhere)
                    {
                        DrawnElsewhere.Add(e);
                        if (notReceiving.Contains(e)) NotReceivingElsewhere.Add(e);
                        if (LightOff(e, me) is var off and not 0) LightOffElsewhere[e] = off;
                    }
                    else if (built)
                    {
                        Group(groups, llid, e, me, notReceiving.Contains(e), TracedEntities.Contains(e));
                        grouped = true;            // counted when its group is placed
                    }
                    // the entity's scene graph exists: its attached nifs go under it (CreateAttachedSceneGraphs)
                    if (built || asEffect) AddAttached(e, me);
                }

                // DisableCollision (0x7e5f4195, DisableCollision by its uses): the client keeps the entity's actors but
                // clears their groups mask when the entity is added (WorldService::FUN_141bbd640,
                // worldservice_1.cpp:10478-10488, through CPhysXHelper::SetEntityCollisionGroup @0x141689ec0: the cube
                // actor of a GeneratePhysX entity, else each actor of its NIF PhysX props), so they are left out of the
                // world here.
                // STILL-OPEN: whether any client query that passes no groups mask still meets them
                // A trigger mesh keeps them: a Trigger packet's SetEntityCollisionGroup (FUN_140b60e40) sets its shapes'
                // groups mask again (FUN_141689d00 with no mask, physxhelper.cpp:337-350), so it collides once a packet
                // switches it; until then its body is on no layer
                bool disabled = e.Bool("DisableCollision");
                bool trigger = IsTriggerMesh(e);
                if (disabled && !trigger) continue;
                // a vibrate object's colliders also get a body of their own: its break and return switch their group
                // (CEntityVibrator, entityvibrator.cpp:338-342 and the return's SetEntityCollisionGroup)
                bool vibrate = !trigger && IsVibrate(e);
                // a ugc banner's colliders get a body of their own too: SetVisible moves them to group 5 and back
                // (UgcBannerObject::SetVisible, ugcbannerobject.cpp:38-45)
                bool banner = !trigger && !vibrate && IsUgcBanner(e);
                // a field lift's colliders get a body of their own too: its SetState moves them to group 5 when it is
                // picked up and to 9 when it is back (CLiftableObject::SetState, liftableobject.cpp:296-305)
                bool lift = !trigger && !vibrate && !banner && IsLiftable(e);
                // an interact mesh with a reactable model: its NIF PhysX shapes get a body of their own, which the swap to
                // asset B takes out of the world (InteractColliders). One with no twin (ReactableTwin) keeps its own model's
                // draws, so it keeps their shapes too
                bool swaps = !trigger && !vibrate && !banner && !lift && !disabled && !e.Bool("GeneratePhysX")
                             && reactableModels.TryGetValue(e, out var swapTo) && ReactableTwin(e, swapTo, playedAsEffect, out _) != null;
                bool searchable = !trigger && !vibrate && !banner && !lift && !swaps && SearchIndexOf(e) != 0;
                int group = (int)e.Number("PropCollisionGroup");
                // MyPC::FUN_141524a80 (mypc.cpp:2353-2366): a state sync taken while standing on a MS2CubeProp whose
                // IsFallReturn is set and whose PropCollisionGroup is 9 or 8 carries the cube's cell. Its shapes carry the
                // entity, so the hit report and the ground ray can name it (both actors of a cube are the same entity)
                bool fallReturn = e.HasMixin("MS2CubeProp") && e.Bool("IsFallReturn") && (group == 9 || group == 8);
                var material = e.Get("MapAttribute");
                string breakableId = IsBreakable(e) ? e.Raw?.Id?.ToLowerInvariant() : null;
                var tag = new ShapeTag(material ?? "", ShapeTag.NoKind, fallReturn ? entityIndex : -1, breakableId, CellOf(e), Ms2.Ui.Skills.CoupleEmotionCast.EntityRefusesPlacement(e), Cube: IsMapCube(e));
                // PropService::HandleSceneGraphAddedMessage (PropService.cpp:460-465, exe 0x142062560) returns before
                // AddPhysXPropToPropData for an entity whose GeneratePhysX (0x38141815) is set, whatever its model: such an
                // entity gets no NIF PhysX prop, and its only collision is the generated box below
                bool generate = e.Bool("GeneratePhysX");
                // A trigger mesh's colliders get a body of their own instead of the chunk's, so the Trigger packet can move
                // them to another group (TriggerObjectMesh::vfunc_2 -> FUN_140b60e40; world/FieldTriggers). The body is made
                // when the first shape comes, in the group it has at field load: the PropCollisionGroup for the NIF's
                // meshes, 9 for the GeneratePhysX box (one or the other, never both: see below)
                TriggerCollider tc = null;
                bool climb = SeparateClimbBodies && Movement.Climbables.IsClimbable(e);
                FieldBody Body(int at)
                {
                    if (!trigger && !vibrate && !banner && !lift && !swaps && !searchable)
                        return climb ? ClimbBodies[e] = ClimbBody(at) : Chunk(e.Position, at);
                    if (tc == null)
                    {
                        tc = new TriggerCollider { Group = group, Overlap = twoSided };
                        tc.Body = bodies.Create(disabled ? 0u : 1u << at, 0, at);
                        if (vibrate) VibrateColliders[e] = tc;
                        else if (trigger) TriggerColliders[e] = tc;
                        else if (banner) BannerColliders[e] = tc;
                        else if (lift) LiftableColliders[e] = tc;
                        else if (swaps) InteractColliders[e] = new InteractCollider { A = tc };
                        else SearchIndexColliders[e] = tc;
                    }
                    if (climb) ClimbBodies[e] = tc.Body;
                    return tc.Body;
                }
                int nifShapes = me?.Collision.Count ?? 0;
                if ((generate || !nifPhysX) && nifShapes > 0) SkippedNifMeshes++;
                else if (nifShapes > 0)
                {
                    // the NIF's own PhysX meshes (deform pieces, stairs, water surface, props), every shape in the entity's
                    // PropCollisionGroup (ecrPhysX PropService::SetCollisionGroup, PropService.cpp:1471-1499)
                    for (int i = 0; i < me.Collision.Count; i++)
                    {
                        var into = Body(group);
                        cube?.Shapes.Add((into, into.ShapeCount));
                        bodies.Add(into, me.Collision[i], xf, tag);
                        if (tc == null)
                        {
                            int at = twoSided.Add(me.Overlap[i], xf, group);
                            cube?.Overlaps.Add((group, at));
                        }
                        else
                        {
                            if (tc.OverlapKey < 0) tc.OverlapKey = twoSided.AddOwn(disabled ? 0u : 1u << group);
                            twoSided.AddOwn(tc.OverlapKey, me.Overlap[i], xf);
                        }
                    }
                    Meshes++;
                }
                // FUN_1410cf160 (cubemapinformationservice_3.cpp:4026-4052) runs FUN_1410c5570, the GeneratePhysX box, for
                // an MS2CubeProp and for any other MS2PhysXProp (0xc9cd2193; MS2CubeProp contains it), but not for an
                // MS2SalePost (0xf01a7608), which it tests first
                if (Ms2.Ui.FieldCollision.GeneratesBox(e))
                {
                    // CubeMapInformationService::GeneratePhysX: a box of GeneratePhysXDimension (150 cube when unset)
                    // standing on the entity position, turned by the Z rotation only; scale is ignored.
                    // GeneratePhysX puts its shape in group 9 whatever the entity's PropCollisionGroup
                    // (cubemapinformationservice_3.cpp:4343). At field load nothing sets the entity's group on it; the other
                    // SetEntityCollisionGroup callers run at run time only (housing's cell window FUN_1410c3670 and
                    // cubemapinformationservice_3.cpp:3155, 3666-3669, 3736, 4761/4776; functioncubeobject.cpp:998/1000;
                    // liftableobject.cpp:301/305; entityvibrator.cpp:287/345/485/581; worldservice_1.cpp:8727, 10392),
                    // or at field load only for 0x7e5f4195 entities (worldservice_1.cpp:10478-10488), which the stand-in
                    // skips. The entity keeps its own group for the hit report's tests (FUN_141675ed0 reads the property,
                    // pcbase.cpp:4335-4342): the tag's Kind
                    var box = generated ?? GeneratePhysXBox(e, out generatedAt);
                    var into = Body(GeneratedBoxGroup);
                    cube?.Shapes.Add((into, into.ShapeCount));
                    // with no NifAsset the box is all there is of the entity, and nothing of it is drawn (ShapeTag.Unseen)
                    bodies.Add(into, box, generatedAt, tag with { Kind = group, Unseen = llid == null });
                    Boxes++;
                }
            }
            finally { if (!grouped) Load?.Add(); }      // nothing of it is left to place
        }

        // the interact meshes' reactable models (InteractReactableDraws): a twin of the entity with asset B as its NifAsset joins
        // the groups as the entity would with that asset (same transform, colour, lights and shadow receipt). A reactable model
        // that animates itself is drawn by world/FieldProps instead, as the entity would be with that asset (ReactableElsewhere).
        // An entity played as an effect gets none: its own draw could not be hidden for it
        entityIndex = -1;
        foreach (var e in map.Entities)
        {
            entityIndex++;
            if (!reactableModels.TryGetValue(e, out var llidB)) continue;
            yield return 0;
            var twin = ReactableTwin(e, llidB, playedAsEffect, out var me);
            if (twin == null) { if (me != null) ReactableNotDrawn++; continue; }
            ReactableCollision(e, me, bodies, twoSided);
            ReactableTwins++;
            if (me.Elsewhere)
            {
                DrawnElsewhere.Add(twin);
                if (notReceiving.Contains(e)) NotReceivingElsewhere.Add(twin);
                if (LightOff(twin, me) is var off and not 0) LightOffElsewhere[twin] = off;
                ReactableElsewhere[e] = twin;
                continue;
            }
            reactableOf[twin] = e;
            Group(groups, llidB, twin, me, notReceiving.Contains(e), TracedEntities.Contains(e));
        }

        // MS2TaxiStation DisabledAsset twins (TaxiDisabledDraws): built alongside the entity's own NifAsset (TaxiEnabledDraws)
        // so CSceneStateGame::FUN_141739450 (world/TaxiStations) can swap between closed and open models in place on OnTaxi
        // and OnResponseCube 0x14 without rebuilding the field.
        foreach (var e in map.Entities)
        {
            if (!IsTaxiSwappable(e)) continue;
            string disabledLlid = e.Get("DisabledAsset");
            var twin = ReactableTwin(e, disabledLlid, playedAsEffect, out var me);
            if (twin == null || me.Elsewhere) continue;
            taxiDisabledOf[twin] = e;
            Group(groups, disabledLlid, twin, me, notReceiving.Contains(e), TracedEntities.Contains(e));
        }

        foreach (var (key, ents) in groups)
        {
            var me = models[key.Split('\n')[0]];
            bool noRecv = FieldGroupKey.IsNotReceiving(key);
            uint lightOff = groupLightOff.TryGetValue(key, out var lo) ? lo : 0;
            bool frozen = FieldGroupKey.IsFrozen(key);
            bool tracedGroup = FieldGroupKey.IsTraced(key);
            triggerAnimated = !frozen && me.Meshes.Any(m => m.mesh.HasOwnControllers) && ents.Any(IsAnimatedTrigger);
            int mi = 0;
            // shells (FUN_1413fa4c0): the shared group draws through ModelBuilder.MakeFluidShell; an own group draws each
            // blended mesh's depth-only shell as a twin instance sorted just behind its colour, so it comes right before it
            var shell = ShellOf(ents[0]);
            var ownBlended = new List<MultiMesh>();
            // a plain group's blended meshes draw as the client's alpha objects: one per instancing batch, one per other copy
            var objects = shell == Shell.None ? AlphaObjects(ents) : null;
            if (objects != null && objects.Count < 2) objects = null;
            foreach (var (mesh, local) in me.Meshes)
            {
                // a shimmer mesh is never drawn as colour (ms2renderlistprocessor.cpp:198, :693): one draw of the heat shimmer's
                // offset (field_lit SHIMMER) on its own layer, which the shimmer option turns off; no shadow. A glow
                // map's mask joins the glow pass on the same instances, whatever the shimmer option (ModelBuilder.HasGlowTwin).
                // It stays in its entity's scene graph, and MS2ShimmerSortProcessor walks the visible array only
                // (unit_14150c5e0.cpp:97-128), so an entity the trigger, interact, breakable or lift state hides drops its haze,
                // and a vibrating one shakes it: each instance joins its entity's draws (AddTriggerDraw), as the colour ones do.
                // A fade of the entity does not weaken it: SetNodeAlpha skips a material with an NiAlphaController
                // (alphaanimation.cpp:412-421, :497), which every haze that fades has but one (HazeFadeSweepTests), so the haze stays
                // at its strength from a show's start and until a hide's end. That one (trigger mesh 3004 of 52000032, shown over
                // 0.3 s) takes the fade in its material alpha (TriggerFade).
                // STILL-OPEN: the camera fade (BGTransparencyMgr) gives a haze a copy of its material with the controller
                // (NiObjectNET::CopyMembers); whether the controller's alpha or the fade's is drawn is not read, and it stays as it is.
                if (mesh.Shimmer)
                {
                    var sm = new MultiMesh
                    {
                        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                        UseColors = true,
                        Mesh = BuildFieldMesh(mesh, tracedGroup),
                        InstanceCount = ents.Count,
                    };
                    if (frozen) { ModelBuilder.Freeze(sm.Mesh, freezeAt); FrozenGroups++; }
                    var origins = new Vector3[ents.Count];   // fastshimmer mode 1 tests each instance's translate (ShimmerWatch)
                    for (int i = 0; i < ents.Count; i++)
                    {
                        var xf = ModelBuilder.ToGodot(ents[i].Transform) * local;
                        InstanceRows.SetTransform(sm, i, xf);
                        InstanceRows.SetColor(sm, i, InstanceColor(ents[i]));
                        AddHazeDraw(ents[i], sm, i, xf, mesh, visuals);
                        origins[i] = xf.Origin;
                    }
                    var shim = new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi++}_shimmer", Multimesh = sm, Layers = Field.ShimmerLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                    visuals.AddChild(shim);
                    ShimmerPass.Watch(shim, sm.GetAabb(), origins);   // ShimmerPass draws while one is on screen
                    if (builder.GlowMaterial(mesh, mesh.Uvs1 != null, frozen ? freezeAt : -1f) is { } sgm)
                    {
                        var sg = new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi - 1}_shimmer_glow", Multimesh = sm, Layers = GlowPass.Bit, MaterialOverride = sgm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                        visuals.AddChild(sg);
                        SortBlended(sg, mesh, shell, ents, local);
                        ShimmerGlowDraws++;
                    }
                    ShimmerDraws++;
                    MultiMeshes++;
                    Instances += ents.Count;
                    continue;
                }
                if (objects != null && mesh.AlphaBlendOn)
                {
                    var shared = BuildFieldMesh(mesh, tracedGroup);
                    if (frozen) { ModelBuilder.Freeze(shared, freezeAt); FrozenGroups++; }
                    var glow = builder.GlowMaterial(mesh, mesh.Uvs1 != null, frozen ? freezeAt : -1f);
                    for (int k = 0; k < objects.Count; k++)
                    {
                        var obj = objects[k];
                        var om = new MultiMesh
                        {
                            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                            UseColors = true,
                            Mesh = shared,
                            InstanceCount = obj.Count,
                        };
                        for (int i = 0; i < obj.Count; i++)
                        {
                            var xf = ModelBuilder.ToGodot(obj[i].Transform) * local;
                            InstanceRows.SetTransform(om, i, xf);
                            InstanceRows.SetColor(om, i, InstanceColor(obj[i]));
                            AddFadeDraw(obj[i], om, i, xf, mesh, visuals, noRecv, lightOff);
                        }
                        var on = new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi}_o{k}", Multimesh = om, Layers = LampShadows.StaticLayers, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                        NoteBoardDecal(om, on);
                        if (noRecv) { on.SetInstanceShaderParameter(ReceiveParam, 0f); NotReceivingDraws++; NotReceivingBlended++; }
                        MaskLights(on, lightOff);
                        visuals.AddChild(on);
                        NoteTriggerDraw(om, on, mesh);
                        SortAsObject(on, mesh, obj, local);
                        if (glow != null)
                        {
                            var gn = new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi}_o{k}_glow", Multimesh = om, Layers = GlowPass.Bit, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                            visuals.AddChild(gn);
                            NoteTriggerDraw(om, gn, mesh);
                            SortAsObject(gn, mesh, obj, local);
                        }
                        MultiMeshes++;
                        Instances += obj.Count;
                    }
                    SplitObjects += objects.Count;
                    mi++;
                    continue;
                }
                // an opaque mesh: its copies in compact groups, one MultiMesh each (AddDrawCells); from here on, a blended one
                if (!mesh.AlphaBlendOn)
                {
                    AddDrawCells(visuals, ents, mesh, local, frozen ? freezeAt : -1f, noRecv, lightOff, $"{ents[0].ModelName}{mi++}", tracedGroup);
                    continue;
                }
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    Mesh = BuildFieldMesh(mesh, tracedGroup),
                    InstanceCount = ents.Count,
                };
                if (frozen) { ModelBuilder.Freeze(mm.Mesh, freezeAt); FrozenGroups++; }
                if (shell == Shell.Shared) ModelBuilder.MakeFluidShell((ArrayMesh)mm.Mesh);
                if (shell == Shell.Own && ModelBuilder.ShellMaterial((ArrayMesh)mm.Mesh) is { } depthOnly)
                {
                    var sn = new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi}_shell", Multimesh = mm, MaterialOverride = depthOnly, SortingOffset = -OwnShellSortOffset, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                    visuals.AddChild(sn);
                    NoteTriggerDraw(mm, sn, mesh);
                    AlphaEntries.Add(new AlphaSort.Entry { Node = sn, Composite = true, Extra = -OwnShellSortOffset });
                    OwnShells++;
                    ownBlended.Add(mm);
                }
                for (int i = 0; i < ents.Count; i++)
                {
                    var xf = ModelBuilder.ToGodot(ents[i].Transform) * local;
                    InstanceRows.SetTransform(mm, i, xf);
                    InstanceRows.SetColor(mm, i, InstanceColor(ents[i]));
                    AddFadeDraw(ents[i], mm, i, xf, mesh, visuals, noRecv, lightOff);
                }
                // the sun's shadow: a MultiMesh is culled as a whole, and its box spans the field, so as one caster every copy is drawn
                // again in every shadow cascade. The shadow casters are per-cell twins (tight boxes, culled per cascade); an opaque
                // mesh's visible copies are split in compact groups (AddDrawCells, above), a blended mesh's stay one MultiMesh for
                // its alpha sort key. A blended mesh gets none: its BLEND/ADD (depth_draw_never) or SHELL material
                // is transparent, and Godot leaves transparent materials out of the shadow pass (observed: Henesys, Ellinia and Tria
                // stills are pixel-identical with and without its casters). The glow twin casts none.
                // STILL-OPEN: the client's shadow culling keeps a blended mesh whose own material alpha is 1
                // (ShadowCullingProcess::Process, unit_141753550.cpp:114-115, as ModelBuilder.ShadowCullingKeeps); 1471 of the
                // 3846 blended map meshes in the restore data are such, and here they cast nothing.
                var node = new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi++}", Multimesh = mm, Layers = LampShadows.StaticLayers, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                NoteBoardDecal(mm, node);
                if (noRecv) { node.SetInstanceShaderParameter(ReceiveParam, 0f); NotReceivingDraws++; NotReceivingBlended++; }
                MaskLights(node, lightOff);
                visuals.AddChild(node);
                NoteTriggerDraw(mm, node, mesh);
                SortBlended(node, mesh, shell, ents, local);
                if (builder.GlowMaterial(mesh, mesh.Uvs1 != null, frozen ? freezeAt : -1f) is { } gm)
                {
                    var gn = new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi}_glow", Multimesh = mm, Layers = GlowPass.Bit, MaterialOverride = gm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                    visuals.AddChild(gn);
                    NoteTriggerDraw(mm, gn, mesh);
                    SortBlended(gn, mesh, shell, ents, local);
                }
                MultiMeshes++;
                Instances += ents.Count;
            }
            // the line list meshes (D3DPT_LINELIST, ModelBuilder.BuildLineMesh): an opaque line casts no shadow (D3D9 has none
            // for lines; the shadow pass draws triangles), and each instance joins its entity's draws as the colour ones do
            foreach (var (mesh, local) in me.Lines)
            {
                var lm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = ModelBuilder.BuildLineMesh(mesh), InstanceCount = ents.Count };
                for (int i = 0; i < ents.Count; i++)
                {
                    var xf = ModelBuilder.ToGodot(ents[i].Transform) * local;
                    InstanceRows.SetTransform(lm, i, xf);
                    AddTriggerDraw(ents[i], lm, i, xf);
                }
                visuals.AddChild(new MultiMeshInstance3D { Name = $"{ents[0].ModelName}{mi++}_lines", Multimesh = lm, Layers = LampShadows.StaticLayers, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                LineDraws++;
                MultiMeshes++;
                Instances += ents.Count;
            }
            // an own composite is one slot of the client's alpha list (all its shells, then all its colour): with more than one
            // blended mesh, they share one box, so every shell sorts at the same centre, just behind every colour
            if (ownBlended.Count > 1)
            {
                var box = ownBlended[0].GetAabb();
                foreach (var b in ownBlended) box = box.Merge(b.GetAabb());
                foreach (var b in ownBlended) b.CustomAabb = box;
            }
            int placed = ents.Count;                    // the group's entities are placed (a reactable or taxi twin is not one)
            if (reactableOf.Count > 0) foreach (var x in ents) if (reactableOf.ContainsKey(x)) placed--;
            if (taxiDisabledOf.Count > 0) foreach (var x in ents) if (taxiDisabledOf.ContainsKey(x)) placed--;
            Load?.Add(placed);
            yield return 0;
        }
        World = world;
        building = null;
    }

    /// <summary>The reactable twins the build made: in the groups (<see cref="InteractReactableDraws"/>) or for world/FieldProps
    /// (<see cref="ReactableElsewhere"/>).</summary>
    public int ReactableTwins;
    /// <summary>The reactable models with no twin: asset B or the entity's own model played as an effect.</summary>
    public int ReactableNotDrawn;
    /// <summary>The reactable models whose PhysX shapes the build made (<see cref="InteractCollider.B"/>).</summary>
    public int ReactableColliders;

    /// <summary>The twin an interact mesh draws its reactable model <paramref name="llidB"/> with: the entity with asset B as its
    /// NifAsset, drawn in the groups or, where asset B animates itself (<see cref="ModelEntry.Elsewhere"/>), by world/FieldProps.
    /// Null when it gets none: asset B does not load (<paramref name="me"/> null) or plays as an effect, or the entity's own
    /// model is played as an effect (<paramref name="playedAsEffect"/>; its own draw could not be hidden for it). Such an entity
    /// keeps its own model's draws and NIF collision: no swap.</summary>
    FieldEntity ReactableTwin(FieldEntity e, string llidB, HashSet<FieldEntity> playedAsEffect, out ModelEntry me)
    {
        me = Model(llidB);
        if (me == null || playedAsEffect.Contains(e)) return null;
        var raw = new XEntity { Id = e.Raw.Id, ModelName = e.Raw.ModelName, Name = e.Raw.Name, Sets = e.Raw.Sets,
                                Props = new Dictionary<string, string>(e.Raw.Props, StringComparer.Ordinal) };
        raw.Props["NifAsset"] = llidB;
        var twin = new FieldEntity { Raw = raw, Flat = e.Flat };
        var (ba, be) = assets.Resolve(llidB);
        return ba != null && be != null && twin.PlaysAsEffect(ba, me.Data) ? null : twin;
    }

    /// <summary>Asset B's NIF PhysX shapes for an <see cref="InteractCollider"/>: a body of its own, out of the world until the
    /// swap, in the entity's PropCollisionGroup, at the entity's transform, tagged with its MapAttribute as the entity's own are.</summary>
    void ReactableCollision(FieldEntity e, ModelEntry me, FieldBodies bodies, TwoSidedSpace twoSided)
    {
        if (me.Collision.Count == 0 || e.Bool("DisableCollision") || e.Bool("GeneratePhysX") || !Ms2.Ui.FieldCollision.NifPhysX(e)
            || IsTriggerMesh(e) || IsVibrate(e)) return;
        int group = (int)e.Number("PropCollisionGroup");
        var tc = new TriggerCollider { Group = group, Overlap = twoSided };
        tc.Body = bodies.Create(0, 0, group);
        var xf = ModelBuilder.ToGodot(e.Transform);
        var tag = new ShapeTag(e.Get("MapAttribute") ?? "", Cell: CellOf(e), CoupleBlocked: Ms2.Ui.Skills.CoupleEmotionCast.EntityRefusesPlacement(e), Cube: IsMapCube(e));
        for (int i = 0; i < me.Collision.Count; i++)
        {
            bodies.Add(tc.Body, me.Collision[i], xf, tag);
            if (tc.OverlapKey < 0) tc.OverlapKey = twoSided.AddOwn(0u);
            twoSided.AddOwn(tc.OverlapKey, me.Overlap[i], xf);
        }
        if (!InteractColliders.TryGetValue(e, out var ic)) InteractColliders[e] = ic = new InteractCollider();
        ic.B = tc;
        ReactableColliders++;
    }

    /// <summary>Puts a visible entity drawn with <paramref name="llid"/> in its group: copies reached by different field lights
    /// draw apart, each with its light mask (the client's instancing batches split on their nearby-light list the same way,
    /// Unk_MeshInstancingConfig::Equals). The copies of a traced lamp (<paramref name="traced"/>, <see cref="TracedEntities"/>)
    /// draw apart from the copies the path tracer's cap left out.</summary>
    void Group(Dictionary<string, List<FieldEntity>> groups, string llid, FieldEntity e, ModelEntry me, bool noRecv, bool traced)
    {
        uint off = LightOff(e, me);
        var key = FieldGroupKey.Of(BatchKey(llid, e), noRecv, off, traced, me.AnimatesMaterial && IsStatic(e));
        if (off != 0) groupLightOff[key] = off;
        if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<FieldEntity>();
        list.Add(e);
    }

    Node3D building;
    /// <summary>Frees the world of a <see cref="BuildSteps"/> sequence left unfinished (its field was freed meanwhile):
    /// it is not in the tree, so nothing else frees it.</summary>
    public void Abandon()
    {
        EndPrep();
        DropPrep();
        if (building != null && GodotObject.IsInstanceValid(building)) building.Free();
        building = null;
    }

    /// <summary>Edge of a cell of the shadow casters (<see cref="AddShadowCells"/>), game units.</summary>
    const float ShadowCell = 3000f;
    public int ShadowCasters;
    /// <summary>The per-cell shadow-only MultiMesh nodes built by <see cref="AddShadowCells"/>, toggled live when the
    /// shadow option changes.</summary>
    public readonly List<MultiMeshInstance3D> ShadowNodes = new();
    /// <summary>Static caster group deferred when a field loads with <see cref="CastsShadows"/> off; built once on
    /// demand if the player enables map-object shadows live without a field change.</summary>
    public readonly record struct DeferredShadowGroup(Node Parent, string Name, Mesh Mesh, List<FieldEntity> Entities,
        Transform3D Local, bool LampPart, bool OwnShadowFree);
    public readonly List<DeferredShadowGroup> DeferredShadowGroups = new();
    /// <summary>The opaque static meshes' drawn groups (<see cref="AddDrawCells"/>).</summary>
    public int DrawCells;
    /// <summary>Triangles (mesh triangles times copies) from which <see cref="AddDrawCells"/> splits an opaque mesh's copies in
    /// two. Measured main pass at the census cameras (one MultiMesh per mesh: Tria 1.03M primitives, Kerning 629k, Black Bean
    /// 275k): 12000 sends 679k, 207k and 200k for 62, 50 and 17 more MultiMeshes; one MultiMesh per 3000-unit cell sends 234k,
    /// 52k and 179k but adds 850 nodes to Tria's load, 8000 adds 126 there for 577k, 32000 adds 14 for 988k.</summary>
    public const long DrawSplit = 12000;

    /// <summary>The colour draws of one opaque mesh of a group: its copies split in compact groups (<see cref="KdSplit"/>), one
    /// MultiMesh each. A MultiMesh is culled as a whole by its box, so one that spans the field sends every copy through the
    /// vertex stage whatever the camera sees; a group's box is culled on its own. A mesh whose copies hold fewer than
    /// <see cref="DrawSplit"/> triangles stays one MultiMesh. Opaque only: a blended mesh keeps one draw for its alpha sort key.
    /// The copies keep their transform, colour, fade, trigger and shadow casters (<see cref="AddShadowCells"/>, over every copy
    /// of the mesh, as before); a fade or trigger reaches a copy through its own group's MultiMesh and index.</summary>
    void AddDrawCells(Node3D parent, List<FieldEntity> ents, ModelMesh mesh, Transform3D local, float freezeAt, bool noRecv, uint lightOff, string name,
        bool traced)
    {
        var built = BuildFieldMesh(mesh, traced);
        if (freezeAt >= 0f) { ModelBuilder.Freeze(built, freezeAt); FrozenGroups++; }
        var glow = builder.GlowMaterial(mesh, mesh.Uvs1 != null, freezeAt);
        int c = 0;
        var groups = new List<List<FieldEntity>>();
        KdSplit(ents, (mesh.Indices?.Length ?? 0) / 3, groups);
        foreach (var list in groups)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = built, InstanceCount = list.Count };
            for (int i = 0; i < list.Count; i++)
            {
                var xf = ModelBuilder.ToGodot(list[i].Transform) * local;
                InstanceRows.SetTransform(mm, i, xf);
                InstanceRows.SetColor(mm, i, InstanceColor(list[i]));
                AddFadeDraw(list[i], mm, i, xf, mesh, parent, noRecv, lightOff);
            }
            var node = new MultiMeshInstance3D { Name = $"{name}_c{c}", Multimesh = mm, Layers = LampShadows.StaticLayers, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            NoteBoardDecal(mm, node);
            if (noRecv) { node.SetInstanceShaderParameter(ReceiveParam, 0f); NotReceivingDraws++; }
            MaskLights(node, lightOff);
            parent.AddChild(node);
            NoteTriggerDraw(mm, node, mesh);
            if (glow != null)
            {
                var gn = new MultiMeshInstance3D { Name = $"{name}_c{c}_glow", Multimesh = mm, Layers = GlowPass.Bit, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                parent.AddChild(gn);
                NoteTriggerDraw(mm, gn, mesh);
            }
            MultiMeshes++;
            DrawCells++;
            c++;
        }
        Instances += ents.Count;
        if (!mesh.NoShadow && SkyCasters != null) SkyCasters.Add(mesh, ents, Affine(local), runtimeDrawn ??= RuntimeDrawn);
        if (!mesh.NoShadow)
        {
            bool lampPart = LampParts.Contains(mesh);
            bool ownShadowFree = OwnShadowFree.Contains(mesh);
            if (RtCasters == null)
            {
                if (CastsShadows) AddShadowCells(parent, ents[0].ModelName, built, ents.Where(e => e.CastsShadow).ToList(), local, lampPart, ownShadowFree);
                else DeferShadowCells(parent, ents[0].ModelName, built, ents, local, lampPart, ownShadowFree);
            }
            else if (RtSunTraced)
            {
                // the static copies are traced; the map keeps the copies a runtime state hides or moves, and every copy of a
                // mesh the trace does not take
                var toMap = new List<FieldEntity>();
                RtCasters.Add(mesh, ents, Affine(local), runtimeDrawn ??= RuntimeDrawn, toMap);
                if (toMap.Count > 0 && CastsShadows) AddShadowCells(parent, ents[0].ModelName, built, toMap, local, lampPart, ownShadowFree);
            }
            else
            {
                // the ambient occlusion alone traces them: the sun's map keeps every casting copy as without the option
                RtCasters.Add(mesh, ents, Affine(local), runtimeDrawn ??= RuntimeDrawn);
                if (CastsShadows) AddShadowCells(parent, ents[0].ModelName, built, ents.Where(e => e.CastsShadow).ToList(), local, lampPart, ownShadowFree);
                else DeferShadowCells(parent, ents[0].ModelName, built, ents, local, lampPart, ownShadowFree);
            }
        }
    }

    Func<FieldEntity, bool> runtimeDrawn;

    /// <summary>The ray traced sun shadow's static casters (<see cref="RtSunShadow"/>), gathered as the field builds in place
    /// of their shadow map rows (<see cref="RtCasterSet.Add"/>). Null (the default) gathers nothing and every casting copy
    /// gets its map row.</summary>
    public RtCasterSet RtCasters { get; set; }

    /// <summary>The static casters the night sky visibility traces (<see cref="SkySight"/>): the same copies as
    /// <see cref="RtCasters"/>, gathered on a field with the day and night cycle whatever the ray tracing options. Null (the
    /// default) gathers nothing.</summary>
    public RtCasterSet SkyCasters { get; set; }

    /// <summary>The ray traced sun shadow takes <see cref="RtCasters"/>' copies out of the shadow map. False when only the ray
    /// traced ambient occlusion gathers them: every casting copy keeps its map row then.</summary>
    public bool RtSunTraced { get; set; }

    static RtAffine Affine(Transform3D t)
    {
        var b = t.Basis;
        return new(b.Column0.X, b.Column1.X, b.Column2.X, t.Origin.X, b.Column0.Y, b.Column1.Y, b.Column2.Y, t.Origin.Y, b.Column0.Z, b.Column1.Z, b.Column2.Z, t.Origin.Z);
    }

    /// <summary>The mesh's base map as the field draws it, or null.</summary>
    public Texture2D BaseTexture(ModelMesh m) => m.Textures.TryGetValue("base", out var n) ? builder.Texture(n) : null;

    /// <summary>Splits copies of a mesh of <paramref name="tris"/> triangles at the median of their widest position extent,
    /// again in each half, until a group holds one copy or fewer than <see cref="DrawSplit"/> triangles.</summary>
    static void KdSplit(List<FieldEntity> l, long tris, List<List<FieldEntity>> outp)
    {
        if (l.Count < 2 || tris * l.Count < DrawSplit) { outp.Add(l); return; }
        double x0 = double.MaxValue, y0 = x0, z0 = x0, x1 = double.MinValue, y1 = x1, z1 = x1;
        foreach (var e in l)
        {
            var p = e.Position;
            x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
            x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
        }
        double dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        Func<FieldEntity, double> key = dx >= dy && dx >= dz ? e => e.Position.X : dy >= dz ? e => e.Position.Y : e => e.Position.Z;
        var sorted = l.OrderBy(key).ToList();
        int h = sorted.Count / 2;
        KdSplit(sorted.GetRange(0, h), tris, outp);
        KdSplit(sorted.GetRange(h, sorted.Count - h), tris, outp);
    }

    static (int, int, int) CellKey(FieldEntity e) =>
        ((int)Math.Floor(e.Position.X / ShadowCell), (int)Math.Floor(e.Position.Y / ShadowCell), (int)Math.Floor(e.Position.Z / ShadowCell));

    /// <summary>When a field loads with shadows off: runtime-drawn entities (triggers, cubes, breakables, interacts) build
    /// hidden shadow cells now so their runtime draw lists stay wired; purely static entities defer until shadows turn on.</summary>
    void DeferShadowCells(Node parent, string name, Mesh mesh, List<FieldEntity> ents, Transform3D local, bool lampPart, bool ownShadowFree)
    {
        List<FieldEntity> runtimeEnts = null, staticEnts = null;
        for (int i = 0; i < ents.Count; i++)
        {
            var e = ents[i];
            if (!e.CastsShadow) continue;
            if (RuntimeDrawn(e)) (runtimeEnts ??= new()).Add(e);
            else (staticEnts ??= new()).Add(e);
        }
        if (runtimeEnts != null) AddShadowCells(parent, name, mesh, runtimeEnts, local, lampPart, ownShadowFree, visible: false);
        if (staticEnts != null) DeferredShadowGroups.Add(new DeferredShadowGroup(parent, name, mesh, staticEnts, local, lampPart, ownShadowFree));
    }

    /// <summary>Builds all deferred static shadow cells once when map-object shadows are turned on live after loading
    /// with shadows off, appending the new nodes to <paramref name="shadowNodes"/> and clearing <paramref name="groups"/>.</summary>
    public static int BuildDeferredShadowCells(List<DeferredShadowGroup> groups, List<MultiMeshInstance3D> shadowNodes)
    {
        if (groups == null || groups.Count == 0) return 0;
        int built = 0;
        for (int g = 0; g < groups.Count; g++)
        {
            var d = groups[g];
            if (d.Parent == null || !GodotObject.IsInstanceValid(d.Parent)) continue;
            var caster = ModelBuilder.FieldCaster(d.Mesh);
            foreach (var cell in d.Entities.GroupBy(CellKey))
            {
                var list = cell.ToList();
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = d.Mesh, InstanceCount = list.Count };
                for (int i = 0; i < list.Count; i++)
                {
                    var xf = ModelBuilder.ToGodot(list[i].Transform) * d.Local;
                    InstanceRows.SetTransform(mm, i, xf);
                    InstanceRows.SetColor(mm, i, InstanceColor(list[i]));
                }
                var sn = new MultiMeshInstance3D { Name = d.Name + "_shadow", Multimesh = mm, Layers = d.OwnShadowFree ? 1u : LampShadows.StaticLayers, MaterialOverride = caster, CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly };
                if (d.LampPart) sn.Set(ShadowRenderers, ShadowRasterizer);
                d.Parent.AddChild(sn);
                shadowNodes.Add(sn);
                built++;
            }
        }
        groups.Clear();
        return built;
    }

    /// <summary>The sun shadow casters of one mesh: per cell, the drawn mesh and material with the drawn transforms and
    /// instance colours, shadow only. The same triangles reach the shadow map as from the drawn MultiMesh, culled per cell.
    /// Only the copies whose FieldEntity.CastsShadow holds are passed (IsCastingShadow: grass, flowers, fences, water).</summary>
    void AddShadowCells(Node parent, string name, Mesh mesh, List<FieldEntity> ents, Transform3D local, bool lampPart = false, bool ownShadowFree = false, bool visible = true)
    {
        // the drawn material in its form with no instance uniform (ModelBuilder.FieldCaster): a cell holds no block of the
        // instance uniform buffer (InstanceUniformCensus.BufferBlocks), of which the cells of a large field (82000000: about
        // 2700) took two thirds at the default size
        var caster = ModelBuilder.FieldCaster(mesh);
        foreach (var cell in ents.GroupBy(CellKey))
        {
            var list = cell.ToList();
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = list.Count };
            for (int i = 0; i < list.Count; i++)
            {
                var xf = ModelBuilder.ToGodot(list[i].Transform) * local;
                InstanceRows.SetTransform(mm, i, xf);
                InstanceRows.SetColor(mm, i, InstanceColor(list[i]));
                AddTriggerDraw(list[i], mm, i, xf);
            }
            // the static batches' casters cast the raster's lamp shadows (LampShadows.StaticLayer) but a lamp's own model
            // (OwnShadowFree), whose shut-in its grid light holds
            var sn = new MultiMeshInstance3D { Name = name + "_shadow", Multimesh = mm, Layers = ownShadowFree ? 1u : LampShadows.StaticLayers, MaterialOverride = caster, CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly, Visible = visible };
            // a lamp's lit parts: the path tracer's lamp light is their sphere (NightLamps.Emitter), not shut in by them
            if (lampPart) sn.Set(ShadowRenderers, ShadowRasterizer);
            parent.AddChild(sn);
            ShadowNodes.Add(sn);
            ShadowCasters++;
        }
    }

    /// <summary>
    /// The client's alpha objects for the copies of one plain (non-shell) model, in placement order. Only an entity with
    /// UseInstancing is batched (HardwareInstancingService::BuildInstancings); it joins the first batch whose
    /// Unk_MeshInstancingConfig::Equals matches: IsCastingShadow, IsReceivingShadow, the instancing cell (the shell flag
    /// skips it; plain batches always compare it) and MaterialColor (GetEntityColor, exact float compare). A batch of one is
    /// dropped and draws as its entity. Every other copy is its own entity, whose meshes go to the alpha list one by one
    /// (MS2RenderListProcessor::PreRenderProcessList), so each blended mesh of each object is one draw sorted at its own box.
    /// Not modelled: the nearby-light list (FUN_1413d7160) that Equals also compares. It tests
    /// |light.Position - scene.WorldTranslate| &lt;= light.Range + scene.WorldBound.Radius, and the client's live NiBound
    /// radius is not available here, so such batches stay together (an under-split, 46 objects in 44 groups over all fields).
    /// Null when a copy is kind A (placed IsHighPrioAlphaObject or Fluid on an instanced copy): those stay one draw.
    /// </summary>
    List<List<FieldEntity>> AlphaObjects(List<FieldEntity> ents)
    {
        var objects = new List<List<FieldEntity>>();
        var batches = new Dictionary<(int, int, int, Color, bool, bool), List<FieldEntity>>();
        foreach (var e in ents)
        {
            if (!e.Bool("UseInstancing")) { objects.Add(new List<FieldEntity> { e }); continue; }
            if (e.Bool("IsHighPrioAlphaObject") || e.Get("CubeType") == "Fluid") return null;
            var key = InstancingKey(e);
            if (!batches.TryGetValue(key, out var list)) { batches[key] = list = new List<FieldEntity>(); objects.Add(list); }
            list.Add(e);
        }
        return objects;
    }

    /// <summary>
    /// The instancing batch key of a UseInstancing entity (Unk_MeshInstancingConfig::Equals, see <see cref="AlphaObjects"/>):
    /// the instancing cell, MaterialColor, IsCastingShadow and IsReceivingShadow.
    /// </summary>
    (int, int, int, Color, bool, bool) InstancingKey(FieldEntity e)
    {
        var p = e.Position;
        var c = e.Numbers("MaterialColor");
        var colour = c != null && c.Length >= 3 ? new Color((float)c[0], (float)c[1], (float)c[2]) : new Color(0.70588237f, 0.70588237f, 0.70588237f);
        // Unk_InstancingCell: (int)pos / nCellSize per axis, all zero when the field sets no instancingGrid
        int g = InstancingGrid;
        return (g != 0 ? (int)(float)p.X / g : 0, g != 0 ? (int)(float)p.Y / g : 0, g != 0 ? (int)(float)p.Z / g : 0,
                colour, e.Bool("IsCastingShadow", true), e.Bool("IsReceivingShadow", true));
    }

    /// <summary>
    /// The instancings of static particle models whose shared particle systems run (world/FieldInstancedParticles): a batch
    /// of two or more UseInstancing copies of one model (HardwareInstancingService::BuildInstancings,
    /// hardwareinstancingservice.cpp:830-904; a batch of one is dropped) that a trigger mesh or rope switches: its events fade
    /// the copy (WorldService::FadeEntity, TriggerObjectMesh::vfunc_2 and TriggerObjectRope::vfunc_2,
    /// triggeractioncli.cpp:643-651, 738-744), which hides and shows it in the instancing and makes the instancing dirty
    /// (entityinstancing.cpp:299-366). The source's meshes, the particle systems with them, are updated only while it is
    /// dirty (MeshInstancing::UpdateNodes, meshinstancing.cpp:133-142), so every other instancing and every lone static
    /// entity draws no particles (<see cref="StaticParticleModels"/>). Not by:
    /// <list type="bullet">
    /// <item>a trigger cube: its event sets the entity's IsVisible alone (TriggerObjectCube::vfunc_2, triggeractioncli.cpp:818-822),
    /// with no fade, so the instancing stays clean;</item>
    /// <item>UseInstancingUpdate (flag26, meshinstancing.cpp:62): it updates the instancing's root every frame, its copies,
    /// and not the source's meshes (UpdateNodes, meshinstancing.cpp:133-134).</item>
    /// </list>
    /// </summary>
    public List<(EffectScene particles, List<FieldEntity> members)> InstancedParticleBatches()
    {
        var result = new List<(EffectScene, List<FieldEntity>)>();
        foreach (var (model, (particles, ents)) in staticParticles)
        {
            var batches = new Dictionary<(int, int, int, Color, bool, bool), List<FieldEntity>>();
            var order = new List<List<FieldEntity>>();
            foreach (var e in ents)
            {
                if (!e.Bool("UseInstancing")) continue;
                var key = InstancingKey(e);
                if (!batches.TryGetValue(key, out var list)) { batches[key] = list = new List<FieldEntity>(); order.Add(list); }
                list.Add(e);
            }
            foreach (var b in order)
            {
                if (b.Count >= 2 && b.Exists(IsTriggerMesh)) result.Add((particles, b));
            }
        }
        return result;
    }

    /// <summary>An unsplit blended node: a plain object keyed by its bound, or a shell composite keyed by its centre (radius 0).</summary>
    void SortBlended(GeometryInstance3D node, ModelMesh mesh, Shell shell, List<FieldEntity> members, Transform3D local)
    {
        if (shell == Shell.None) SortAsObject(node, mesh, members, local);
        else AlphaEntries.Add(new AlphaSort.Entry { Node = node, Composite = true });
    }

    /// <summary>
    /// A plain alpha object's key: the client's NiMesh world bound over its members, in member order (AlphaSort.WorldBound).
    /// The client's member order is ascending EntityID; placement order is used here (the sequential-ID reading).
    /// </summary>
    void SortAsObject(GeometryInstance3D node, ModelMesh mesh, List<FieldEntity> members, Transform3D local)
    {
        if (mesh.Bound == null) { AlphaEntries.Add(new AlphaSort.Entry { Node = node, Composite = true }); return; }
        var (c, r) = AlphaSort.WorldBound(mesh.Bound, members.Select(e => ModelBuilder.ToGodot(e.Transform) * local));
        AlphaEntries.Add(new AlphaSort.Entry { Node = node, Center = c, Radius = r, Bound = mesh.Bound });
    }

    /// <summary>
    /// The entity's tint (EntityTint: its MaterialColor unless that is 180/255 grey) as the instance colour, ambient = diffuse;
    /// without one alpha 0, and the shader keeps the NIF material's own ambient and diffuse.
    /// </summary>
    static Color InstanceColor(FieldEntity e) =>
        EntityTint.Of(e) is var (r, g, b) ? new Color(r, g, b) : new Color(0, 0, 0, 0);

    enum Shell { None, Shared, Own }

    // each light-masked group's light bits (FieldGroupKey.LightOff)
    readonly Dictionary<string, uint> groupLightOff = new(StringComparer.OrdinalIgnoreCase);

    static readonly StringName ReceiveParam = "ms2_receive";
    /// <summary>MultiMeshes (opaque and blended) drawn with the sun's shadow off (ShadowReceivers).</summary>
    public int NotReceivingDraws, NotReceivingBlended;

    /// <summary>
    /// The alpha shell group of a placed entity. Only hardware-instanced entities get one: HardwareInstancingService
    /// instances an entity with UseInstancing, MeshInstancing::Init reads its UseShellRender, and RefreshRootAndSource then
    /// runs FUN_1413fa4c0 on the batch's source entity: z write on, AlphaShellComposite::MarkScene with group 1 (one
    /// composite shared by every such batch) when FUN_1413fa390 holds, else a group of its own. FUN_1413fa390 is
    /// IsHighPrioAlphaObject || CubeType == "Fluid" on the source, which CreateEntity makes from the model alone, so it
    /// reads the flat defaults, not the placed entity's overrides.
    /// </summary>
    static Shell ShellOf(FieldEntity e)
    {
        if (!e.Bool("UseInstancing") || !e.Bool("UseShellRender")) return Shell.None;
        var flat = e.Flat?.Props;
        bool highPrio = flat != null && flat.TryGetValue("IsHighPrioAlphaObject", out var h) && (h.Equals("True", StringComparison.OrdinalIgnoreCase) || h == "1");
        bool fluid = flat != null && flat.TryGetValue("CubeType", out var c) && c == "Fluid";
        return highPrio || fluid ? Shell.Shared : Shell.Own;
    }

    /// <summary>Whether a placed entity's blended meshes are keyed as a shell composite, by their box centre (<see cref="ShellOf"/>).</summary>
    internal static bool IsShell(FieldEntity e) => ShellOf(e) != Shell.None;

    /// <summary>
    /// SceneGraphService::OnEntityAdded (SceneGraphService.cpp:2377-2380): an entity is static when its model contains Bakeable
    /// and its IsStatic is true (false when unset), and SetIsDynamic(!isStatic). A static entity goes to AddToUpdateOnce
    /// (:1255-1262) and is updated once, at the game time it is added; a dynamic one is updated every tick on the game clock
    /// (MS2SceneGraphService UpdateDynamicEntities @0x1414f12f0, every bucket through UpdateBucket @0x1414f1f50, with no culling).
    /// </summary>
    public static bool IsStatic(FieldEntity e) => e.HasMixin("Bakeable") && e.Bool("IsStatic");

    public int FrozenGroups;

    /// <summary>
    /// The draw group of a placed entity: its llid, split by shell group; an own-group shell further by the instancing batch.
    /// Unk_MeshInstancingConfig::Equals matches a shell batch (UseShellRender) on the asset, IsCastingShadow,
    /// IsReceivingShadow and MaterialColor, and not on the instancing cell. Its nearby-light list (FUN_1413d7160) splits
    /// batches too; the light-mask suffix of the group key (LightOff) does that where the lit sets differ.
    /// </summary>
    static string BatchKey(string llid, FieldEntity e) => ShellKey(llid, e)
        + (HasPictureMesh(e) ? "\nboard\n" + e.Raw?.Id : "");   // its own picture (RankingBoardDecals, BannerDecals)

    static string ShellKey(string llid, FieldEntity e) => ShellOf(e) switch
    {
        Shell.Shared => llid + "\n1",
        Shell.Own => $"{llid}\n2\n{e.Get("MaterialColor")}\n{e.Bool("IsCastingShadow", true)}\n{e.Bool("IsReceivingShadow", true)}",
        _ => llid,
    };
}
