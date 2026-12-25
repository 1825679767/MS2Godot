using System.Globalization;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// Field-walk slice: loads one field (default Tria, 02000001_tw_tria) from the player's data, places the female
/// character at SpawnPointPC and lets her walk. The arrows move (camera relative), comma walks, the wheel zooms.
/// The camera follows the client's default field camera (CTargetCameraMode): a fixed yaw from the field data, and
/// pitch and target height that move with the zoom distance.
/// User args (after --): --field XBLOCK, --shots DIR (scripted walk with screenshots, then quit), --nav (navmesh overlay on; F9 toggles).
/// </summary>
public partial class Field : Node3D, World.ITargetCamera, World.ILocalCameraFollow, Ms2.Ui.ILocalCameraTarget, ITargetCameraView, Ms2.Ui.Hud.IFieldLights, Ms2.Ui.Hud.IFieldScene
{
    /// <summary>The field a session opens in when nothing names another (Tria): the setup step builds its navmesh.</summary>
    public const string StartField = "02000001_tw_tria";
    /// <summary>The start field's map id.</summary>
    public const int StartFieldId = 2000001;

    /// <summary>The start field in these files: <see cref="StartField"/>, or the xblock the field table gives its map id when no
    /// entry has that name (the Chinese files' Tria has a map of its own, and a server's move goes there).</summary>
    public static string StartFieldOf(PackSet packs)
    {
        try { return packs == null || FieldData.EntryByXBlock(packs, StartField) != null ? StartField : FieldData.XBlockOf(packs, StartFieldId) ?? StartField; }
        catch (Exception) { return StartField; }
    }

    /// <summary>The scene-tree group every field joins, so the HUD finds it without walking the tree.</summary>
    public static readonly StringName Group = "field";   // one interned name: a string here made a new tracked StringName at each lookup
    public Field() { AddToGroup(Group); }
    public override void _EnterTree()
    {
        if (FrameProbe.Enabled) AddChild(new FrameProbe());
        if (InstanceUniformCensus.Enabled) AddChild(new InstanceUniformCensus());
    }

    // CTargetCameraMode / CHomeCameraMode's near-plane test casts with RayCastFromPoint (targetcameramode.cpp:763-771,
    // homecameramode.cpp:617-625), which is CPhysXHelper::CastRay (physxhelper.cpp:433-449): one-sided on mesh triangles.
    // Every one of those casts passes the groups mask 0x209: groups 0, 3 and 9, so an npc capsule (group 4) or the PC
    // (group 2) never blocks the view
    const uint OcclusionGroups = 0x209;
    /// <summary>Solid world geometry layers for client-side Photo Mode wall collision: terrain, cubes, walls, static props,
    /// closed doors/breakables, and special world colliders (groups 0, 3, 7, 9; excludes PC/NPC capsules and water).</summary>
    const uint PhotoModeCollisionMask = OcclusionGroups | (1u << 7);
    readonly NodeRay occRay = new(OcclusionGroups);
    readonly SphereShape3D photoColSphere = new() { Radius = ToolCameraMode.PhotoModeCollisionRadius };
    readonly Godot.Collections.Array<Rid> photoColExclude = new();
    PhysicsShapeQueryParameters3D photoColQuery;
#if GODOT4_8_OR_GREATER
    readonly PhysicsCastMotionResult3D photoColResult = new();
#endif
    protected PackSet packs;
    protected Player player;
    protected Camera3D camera;
    /// <summary>Where the field's 3D sounds are heard. CSoundService's update (soundservice.cpp:975-999) sets the FMOD listener
    /// at the camera target's position (CameraMgr::FUN_140a38d60, bosstargetcamera.cpp:438: the own PC) with the camera's
    /// forward and up; Godot's default listener is the camera itself, about 1500 units back.</summary>
    AudioListener3D listener;
    /// <summary>CameraMgr m_pTarget when it is not the own pc: the watched pc (MyPC::StartObserving's SetTarget), null for the
    /// own player. <see cref="cameraTargetNone"/> is SetTarget(0, 0).</summary>
    OtherCameraTarget cameraTargetOther;
    bool cameraTargetNone;
    FieldBackdrop backdrop;      // the sky picture, moved each frame as the client's background movie (FieldBackdrop)
    /// <summary>The field in the tree (the one the option dialog's HDR switch reaches, as the client's SetHdr reaches the
    /// running post-processing service and light service).</summary>
    public static Field Active { get; private set; }
    FieldData fieldData;
    /// <summary>This field's fieldData row (WorldService GetFieldData); null when the xblock has none.</summary>
    public FieldData Data => fieldData;
    Ms2Bloom bloom;
    GlowPass glow;
    OutlinePass outline;
    ShimmerPass shimmer;
    Godot.Environment environment;
    XDocument mapXBlock;         // the field's mapxblock, whose minimap a trigger backdrop moves by too
    DirectionalLight3D sunLight;
    // the ray traced sun shadow (Settings.RtShadows): the casters gathered by the build, then the shadow once the sun is up
    RtCasterSet rtCasters;
    FieldBuilder rtBuilder;
    RtSunShadow rtShadow;
    RtAmbientOcclusion rtAo;
    // the night sky visibility (SkySight): the casters gathered by the build on a cycle field, then the bake over them
    RtCasterSet skyCasters;
    Func<string, Image> skyDecode;   // the cutout base maps' pixels the bake alpha tests, on its worker
    SkySight skySight;
    bool skyIn;
    bool rtSunTraced;   // the build left the static casters' map rows to the ray traced sun shadow
    float baseAmbient, baseSunDim, lightScale = 1f;
    Color ambientColor, sunColor, sunAmbient, sunSpecular;
    /// <summary>The prop fade between the player and the camera (BGTransparencyMgr).</summary>
    public World.FieldFade Fade { get; private set; }
    /// <summary>The field's npc spawn points by spawn id (WorldService::FUN_141bcfff0), for the npcs' spawn state.</summary>
    public FieldSpawnPoints SpawnPoints { get; private set; }
    /// <summary>The field's bush volumes (WorldService m_1f8), filled at the load; the remote layer hides pcs by them.</summary>
    public Ms2.Ui.AutoHideZones Bushes { get; } = new();
    /// <summary>The field's trigger objects (CTriggerService), which the live session's Trigger packets drive.</summary>
    public World.FieldTriggers Triggers { get; private set; }
    /// <summary>The field's breakable objects as drawn (CBreakableObject::SetState), which the live session's Breakable packets drive.</summary>
    public World.FieldBreakables Breakables { get; private set; }
    /// <summary>The field's vibrate objects' instances and colliders, driven by the session's vibrators.</summary>
    public World.FieldVibrateDraws Vibrates { get; private set; }
    /// <summary>WorldService::m_ac0 (ObjectSearchIndex props hidden by HideAndSeek mode 1).</summary>
    public World.FieldSearchProps SearchProps { get; private set; }

    /// <summary>WorldService::HideEntities (@0x141bda290, worldservice_1.cpp:8713-8733).</summary>
    public int HideEntities(IReadOnlyList<byte> ids) => SearchProps?.HideEntities(ids) ?? 0;

    /// <summary>Restores any props hidden by HideAndSeek mode 1.</summary>
    public void RestoreHiddenEntities() => SearchProps?.RestoreAll();
    /// <summary>The interact objects' state draws (CInteractMeshObject::vfunc_3: visibility, actor sequence, box, state effect).</summary>
    public World.FieldInteractDraws Interacts { get; private set; }
    /// <summary>The own plot boundary marks (the cube map service's f288), live only.</summary>
    public World.PlotBoundaryMarkDraws PlotMarks { get; private set; }
    /// <summary>The build guide lines (the cube map service's f2d8 instancing), live only.</summary>
    public World.PlotBuildGuideDraws BuildGuides { get; private set; }
    /// <summary>The field's sale posts and their owner change effect.</summary>
    public World.SalePostEffects SaleEffects { get; private set; }
    /// <summary>The field lifts' fades and removals (live only).</summary>
    public World.FieldLiftables Liftables { get; private set; }
    /// <summary>The field's ugc banner draws and colliders (UgcBannerObject::SetVisible); null before the build reaches them.</summary>
    public World.FieldBannerDraws Banners { get; private set; }
    /// <summary>The ranking boards' pictures (CInteractDisplayImage's decal mesh).</summary>
    public World.FieldRankingBoards RankingBoards { get; private set; }
    /// <summary>The ugc banners' pictures (CUgcManager::FUN_141888770): drawn on each banner's picture mesh.</summary>
    public World.FieldBannerPictures BannerPictures { get; private set; }
    /// <summary>The portal entities' effects, by entity; <see cref="PortalDraws"/> shows them by their CPortal's flag.</summary>
    readonly Dictionary<Ms2.Formats.World.FieldEntity, Node3D> portalEffects = new();
    Ms2.Ui.PortalDraws portalDraws;
    World.SpawnedPortalDraws spawnedPortals;
    /// <summary>The live check: whether a portal entity's effect is shown (when in its range); null when the entity has none.</summary>
    public bool? PortalDrawn(Ms2.Formats.World.FieldEntity e) =>
        e != null && portalEffects.TryGetValue(e, out var fx) && IsInstanceValid(fx) ? World.FieldEffects.Shown(fx) : null;
    /// <summary>The lift target boxes' quest markers (CLiftableTarget's effect).</summary>
    public World.LiftTargetMarkers LiftMarkers { get; private set; }
    Ms2.Ui.BreakableObjects devBreakables;    // offline only, with MS2_BREAKABLE_STATE

    /// <summary>Dev: MS2_BREAKABLE_STATE="name=state[,name=state]" (name * = every marker) gives an offline field breakable list for those states.</summary>
    Ms2.Ui.BreakableObjects DevBreakables() =>
        Net.LiveSession.Active || string.IsNullOrEmpty(TestHooks.Env(Hook.BREAKABLE_STATE)) ? null : devBreakables = new();

    /// <summary>A trigger cube event on the map cube in the entity's cell (MakeCellKey of its position): the IsVisible
    /// the weapon pick reads (TriggerObjectCube::vfunc_2, triggeractioncli.cpp:818-822). Nothing before the cube map is built;
    /// the build replays the stored states.</summary>
    void TriggerCubeVisible(FieldEntity e, bool show) => player?.Cubes?.SetVisible(e, show);

    void DevBreakableStates()
    {
        if (devBreakables == null) return;
        var list = new List<Ms2.Net.Packets.BreakableEntry>();
        foreach (var pair in TestHooks.Env(Hook.BREAKABLE_STATE).Split(','))
            if (pair.Split('=') is [var name, var st] && byte.TryParse(st, out byte state))
            {
                // SyncA 1: the cycle runs on the clock (SyncA 0 holds a moving marker at SyncC's point of it)
                if (name.Trim() != "*") list.Add(new(name.Trim(), state, 1, 0, 0));
                else foreach (var m in devBreakables.Sorted) list.Add(new(m.Name, state, 1, 0, 0));   // every marker
            }
        devBreakables.Apply(new Ms2.Net.Packets.BreakableUpdate(1, list));
        GD.Print($"MS2Godot breakables: {devBreakables.Count} markers, {Breakables.Count} drawn, {list.Count} dev states");
        foreach (var m in devBreakables.Sorted) GD.Print($"  breakable {m.Name} at {m.Position} state {m.State} drawn {Breakables.Shown(m.Entity)}");
    }
    FieldCamera cam = new();
    /// <summary>The follow mode's fov (CCameraMode m_setting.m_0): the field's camera fov scaled by the camera option's fov
    /// step (WorldService::FUN_141bcfc50, <see cref="Ms2.Formats.Options.CameraOptions.Fov"/>), set at the field load
    /// (CameraMgr::FUN_140aeb070 camera.cpp:911-912, CTargetCameraMode::vfunc_33 targetcameramode.cpp:487) and by the option
    /// page's save (<see cref="ApplyCameraOption"/>).</summary>
    float modeFov = Ms2.Formats.Options.CameraOptions.NoFieldFov;
    float baseModeFov = Ms2.Formats.Options.CameraOptions.NoFieldFov;
    float camYaw;                         // Ctrl + left/right arrows turn the camera round the player
    readonly TargetCameraZoom zoom = new();   // CTargetCameraMode's distance, angle and passes
    readonly HomeCameraMode homeCamera = new();   // CHomeCameraMode (mode 17), which replaces the follow mode on a home after ApplyHomeCamera
    float extraDistanceConst = Ms2.Formats.World.TargetCameraZoom.DefaultExtraDistance;   // the constants' CameraExtraDistance
    float pullNpcScale = 3f, pullPropScale = 0.5f;   // CameraExtraMoveScaleByMonster / ByMap, the code's values (unit_1402ab440_constantsblocks.cpp:811-812); the tables have 3 and 2
    float guideCamDistance = 1500f, guideCamZoomVelocity = 70f, guideCamVelocity = 1500f;   // the constants' ConstructionGuideCamDistance / ZoomVelocity / Velocity
    /// <summary>The own pc's cube mode (PC::IsInCubeMode), for GetPlayerHeight; set by the live session.</summary>
    public Func<bool> InCubeMode;
    /// <summary>The field's npcs that pull the camera back while the own player is near them; set by the live session.</summary>
    public CameraExtraSources CameraNpcs;
    /// <summary>The field's placed props that do (WorldService m_6d8).</summary>
    public readonly CameraExtraSources CameraProps = new();
    /// <summary>An object's place in MS2 axes, or null when it is not in the field (WorldService::FindObjectById).</summary>
    public Func<int, System.Numerics.Vector3?> ObjectPosition;
    World.FieldWeather fieldWeather;
    string defaultMapEffectId;
    // CEffectService m_strAreaEffectCur: the area effect weather 0 shows (the map effect, or a field effect event's), and the weather
    // property running now (FieldPropertyWeatherCli; 0 = none)
    string areaEffectId;
    byte weatherProperty;
    PackSet weatherPacks;
    ModelBuilder weatherBuilder;
    // CubeMapInformationService's height index (f2a8): the map's cube columns, changed by the cubes and vibrate objects at run
    // time; the field's rain reads it, across weather swaps
    Ms2.Ui.RainCubeHeights rainHeights;
    /// <summary>An object's MS2 position and facing Z rotation in degrees (WorldService::FUN_141bd1200, LocalCamera NPC target).</summary>
    public Func<int, (System.Numerics.Vector3 Position, float RotZ)?> ObjectPose;
    /// <summary>FUN_141b6efc0 of the npc or remote pc of an object id (WorldService::FUN_141bd1200): its drawn model's node, null
    /// without one.</summary>
    public Func<int, Node3D> ObjectModel;
    /// <summary>WorldService::FUN_141bd9e60 / FUN_141bda050: fade other PCs and NPCs except skipId for LocalCamera NPC target.</summary>
    public Action<bool, float, int> FadeOthersForLocalCamera;
    (System.Numerics.Vector3 Offset, System.Numerics.Vector3 Up)? homeCameraPending;   // ApplyHomeCamera before the player stands
    bool homeCameraOn;
    ToolCameraMode freeCamera = new();   // CToolCameraMode (mode 6), the home menu's free camera; a new one at each entry
    bool freeCameraPending, freeCameraOn;
    bool photoModePending, photoModeOn;
    float photoModeRadius = ToolCameraMode.DefaultPhotoModeRadius;
    float freeMouseX, freeMouseY;                 // the mouse's move since the free camera last read it (CameraMgr m_138)
    public const float MinCameraDistance = TargetCameraZoom.Nearest; // CCameraMode default nearest zoom (m_58)
    string shotDir;
    // scripted steps: seconds, input (right, forward), walk, shot file at the end
    readonly Queue<(float secs, Vector2 input, bool walk, string shot)> script = new();
    float stepTime;
    int shotSettle = -1;

    public override async void _Ready()
    {
        try { await LoadField(); }
        catch (OperationCanceledException)   // freed while it loaded (NextFrame); _ExitTree has dropped its move and cover
        {
            abandon?.Invoke();
        }
        catch (Exception ex)
        {
            GD.PushError("field load: " + ex);
            dropPrep?.Invoke();   // the pixels the model prep staged for this load (no texture load takes them now)
            dropPrep = null;
            // a loading screen this load carried but never adopted would stay over the field, and its move would be taken by the next load
            World.FieldContents.AbandonLoad(this, loadMove);
            FieldAudio.DropReadAhead(bgmReadAhead);   // nor its music's read ahead (the next cue start reads its own)
            DropUnbuiltPlayer();
            if (IsInstanceValid(this) && !IsLoaded)
            {
                EndLoad();   // what was built is shown, as when the build ran in one frame
                World.FieldContents.LoadFailed(this);
            }
        }
    }

    /// <summary>
    /// A load that threw between Player.Create and AddChild(player) (SpawnPlayer: the look, the action animations) leaves
    /// `player` set but outside the tree, and the camera never made. The field then ticks on it every frame: UpdateCamera
    /// reads its GlobalPosition ("!is_inside_tree") and aims the camera at it (Basis.LookingAt "the vector cannot be zero"),
    /// thousands of errors over the one that matters. A player that never entered the tree is freed and the field goes on
    /// as one without a local player (the replay field's case), which every per-frame site already handles.
    /// </summary>
    void DropUnbuiltPlayer()
    {
        if (player == null || player.IsInsideTree()) return;
        // its idle bore may already be queued on the worker (SpawnPlayer): the samples are let go with the body
        player.Anims?.DropPrefetch();
        if (IsInstanceValid(player)) player.Free();
        player = null;
    }

    async System.Threading.Tasks.Task LoadField()
    {
        string fieldName = FieldNameFor(StartField);
        var args = TestHooks.Args();
        bool fieldArg = false;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == Flag.SHOTS) shotDir = args[i + 1];
            if (args[i] == Flag.FIELD) { fieldName = args[i + 1]; fieldArg = true; }
        }
        bool navOn = System.Array.IndexOf(args, Flag.NAV) >= 0;
        int questNpc = 0;
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == Flag.QUEST_NPC) int.TryParse(args[i + 1], out questNpc);
        if (SpawnsLocalPlayer && World.FieldContents.PendingXBlock != null) fieldName = World.FieldContents.PendingXBlock;   // sandbox portal move
        var data = Settings.DataDir;
        var nifxml = Settings.NifXml;
        if (string.IsNullOrEmpty(data) || string.IsNullOrEmpty(nifxml))
        {
            GD.PushError("Set MS2_DATA (client Data folder) and MS2_NIFXML (niftools nif.xml), or fill in local.cfg (see settings.example.cfg).");
            GetTree().Quit(2);
            return;
        }

        GlowPass.Wanted = TestHooks.Env(Hook.NOGLOW) != "1";   // glow twins are built only for a field with the glow pass
        var sw = System.Diagnostics.Stopwatch.StartNew();
        packs = PackSet.Shared(data);
        DataCache.BuildTablesOnce(packs);   // before the first table is read; nothing after a setup step or the game scene's own call
        // --field takes an xblock name or a map id; a map id gives the xblock of that map's own fielddata entry (its <xblock name>,
        // which is not the id: map 52000065 is xblock "52000065_QD")
        if (fieldArg && int.TryParse(fieldName, out int fieldId))
        {
            try { fieldName = FieldData.FindById(packs, fieldId)?.XBlock ?? fieldName; }
            catch (Exception ex) { GD.PushWarning("fielddata: " + ex.Message); }
        }
        else if (!fieldArg && fieldName == StartField) fieldName = StartFieldOf(packs);
        BeginLoad();
        if (coverStarted) await NextFrame();         // the new loading screen enters the tree and is drawn before the build
        bgmReadAhead = FieldAudio.ReadAheadFieldBgm(data, packs, fieldName);   // its cue starts at the load's end (FieldAudio.Start)
        PrefetchFieldTables();
        var spec = ModelBuilder.SharedSpec(nifxml);
        var builder = new ModelBuilder(spec, packs);
        AssetIndex assets;
        FlatLibrary flats;
        FieldMap map;
        if (staged)
        {
            // Parse XBlock, flat definitions, and asset index off the main thread so the loading spinner never freezes
            // at 0% during heavy field loads (EntityWorldManager::LoadMap, worldservice_1.cpp:3320-3383).
            _ = UiCode.RootPath;
            var loadTask = System.Threading.Tasks.Task.Run(() =>
            {
                var a = AssetIndex.For(packs);
                var f = new FlatLibrary(packs);
                var m = FieldMap.Load(packs, f, fieldName);
                return (a, f, m);
            });
            _ = loadTask.ContinueWith(static t => _ = t.Exception, System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted);
            while (!loadTask.IsCompleted) await NextFrame();
            (assets, flats, map) = await loadTask;
        }
        else
        {
            assets = AssetIndex.For(packs);
            flats = new FlatLibrary(packs);
            await Budget();
            map = FieldMap.Load(packs, flats, fieldName);
        }
        // the navmesh (F9 / --nav: its overlay) loads on a worker thread beside the build: a first visit builds it, seconds of
        // CPU and hundreds of MB of allocations, so the loading screen waits for it (below) rather than the play's first seconds
        var nav = NavDebug.Start(this, packs, assets, spec, flats, fieldName, navOn);
        SpawnPoints = new FieldSpawnPoints(map.Entities);
        Bushes.Fill(map.Entities);
        long tMap = sw.ElapsedMilliseconds;
        await Budget();
        FieldData fd = null;
        try { fd = FieldData.FindByXBlock(packs, fieldName); }
        catch (Exception ex) { GD.PushWarning("fielddata: " + ex.Message); }
        fieldData = fd;
        FieldShadows.Begin(packs, fd?.ShadowOptionHighLevel ?? 0);
        bool hdrOn = Ms2.Formats.Options.GraphicGates.IsHdrEnabled(fd, GameOptions.Current.GraphicOption);
        var fb = new FieldBuilder(packs, assets, builder) { InstancingGrid = fd?.InstancingGrid ?? 0, CastsShadows = FieldShadows.MapObjects, ShadowLevel = FieldShadows.Level };
        var contents = new World.FieldContents(packs, builder, assets);   // animated props, actors, npcs, portals
        fb.DrawsInstance = contents.Props.TakesModel;
        fb.Lease = models;
        // RtShadowGate's terms, short-circuited (the option off reads nothing more): a field whose sun casts no map keeps every
        // shadow row as today
        // The ray traced ambient occlusion (Settings.RtAo) traces the same casters: the set is gathered when either runs,
        // and the map rows leave only for the sun's
        bool rq = (Settings.RtShadows || Settings.RtAo) && RtSunShadow.DeviceHasRayQuery();
        rtSunTraced = Settings.RtShadows && FieldShadows.MapObjects && SunCasts(map) && rq;
        rtCasters = RtGate.Gathers(rtSunTraced, RtGate.AoActive(Settings.RtAo, rq)) ? new RtCasterSet() : null;
        fb.RtCasters = rtCasters;
        fb.RtSunTraced = rtSunTraced;
        rtBuilder = rtCasters != null ? fb : null;
        fb.Load = contents.Load = new World.LoadCount();   // the entity count the loading screen shows
        fb.Lights = FieldLightSet.Read(map.Entities);       // before the build: each draw takes the lights that reach it
        // the day and night cycle runs here; its field test reads the mapxblock, which BuildEnvironment then takes as read
        dayNightXBlock = Settings.DayNight ? LoadXBlock(packs, fieldName) : null;
        bool dayNightHere = Settings.DayNight && DayNightFields.Applies(fd, BgDay(dayNightXBlock));
        fb.DayNight = builder.DayNight = dayNightHere;   // before the prep: its workers mark lamp parts only then
        fb.SkyCasters = skyCasters = dayNightHere ? new RtCasterSet() : null;
        skyDecode = dayNightHere ? builder.DecodeQuiet : null;
        FieldLights.Clear();   // the region skills replayed during the build and packets in the load wait for this field's Add
        lightSet = fb.Lights;
        abandon = () =>   // what a stopped load holds off the tree
        {
            fb.Abandon();
            if (GodotObject.IsInstanceValid(contents) && contents.GetParent() == null) contents.Free();
        };
        int shownPct = -1;
        void ReportScaledProgress(int scaled)
        {
            int pct = scaled * 100 / Ms2.Ui.LoadingProgressController.ProgressScaleTotal;
            if (pct > shownPct)
            {
                shownPct = pct;
                World.FieldContents.CoverProgress(scaled, Ms2.Ui.LoadingProgressController.ProgressScaleTotal);
            }
        }
        contents.Load.Changed += (c, t) => ReportScaledProgress(Ms2.Ui.LoadingProgressController.StaticProgress(c, t));
        // the field enter's FUN_141739450(false) (CSceneStateGame::vfunc_1, scenestategame.cpp:2006): a closed taxi station
        // draws its DisabledAsset, so the swap comes before the build reads NifAsset; the open one's effect after it
        int taxiField = fd?.Id ?? 0;
        var taxis = World.TaxiStations.BeforeBuild(map, World.TaxiStations.IsOpen(packs, taxiField));
        await Budget();
        // a house's map cubes and a plot field's plot cubes leave and come back with placed cubes (and a house's with the area)
        (fb.IndexCubes, fb.IndexPlotCubes) = MapCubeIndex(packs, fd);
        // workers read the field's models and decode their textures ahead of the build (FieldBuilder.Prep); the pixels
        // stay staged for the effects and props built after it, to the end of the load (DropPrep)
        fb.StartPrep(map);
        dropPrep = fb.DropPrep;
        try
        {
#if MS2_TESTHOOKS
            if (AfterPrepStart is { } afterPrep) { AfterPrepStart = null; afterPrep(fb, builder); }
#endif
            // the day and night cycle's night lamp lights: only with the option on and on a field the cycle runs on (after the
            // taxi swap: a closed station's sign gives none); before the build, the models taken from the prep's workers. The
            // path tracer's lights of the glowing objects come from the same pass, only with it on (ptLamps)
            bool traced = PathTracer.Active;
            if (dayNightHere || traced)
            {
                foreach (var _ in fb.AddNightLamps(map.Entities, traced)) await Budget();
                GD.Print($"MS2Godot night lamps: {fb.NightLampsAdded} of {fb.NightLampCandidates} ({fb.NightLampGlows} glowing objects, {fb.NightLampOwnLit} lit by the field, {fb.NightLampEffects} effect models, {fb.NightLampTiles} lava and fluid tiles left out), {fb.NightLampMs:0.0} ms {fb.NightLampKB:0} KB, lamp heads read {fb.NightLampHeadReads} in {fb.NightLampHeadMs:0.0} ms ({fb.NightLampHeadsStored} from the setup)");
            }
            // the raster's lamp lights (the cycle's, not the tracer's: it lights the lamps itself): each pixel takes the lamps
            // nearest it (LampGrid), the field's draws none of the night lamp rows of the lamps it carries; set after the
            // lights (FieldLights.SetLamps)
            SetUpLamps(fb, dayNightHere, traced);
            foreach (var _ in fb.BuildSteps(map)) await Budget();
            ptFreezeAt = fb.FreezeAt;
            if (traced)
            {
                int asProps = 0;
                foreach (var e in fb.DrawnElsewhere) if (fb.TracedEntities.Contains(e)) asProps++;
                GD.Print($"MS2Godot path traced lamps drawn as props: {asProps}");
            }
        }
        finally { fb.EndPrep(); }
        var alphaSort = AddFieldDraws(fb, map, contents, builder, fieldName);
        var regionSkills = AddFieldEffects(fb, map, fd, contents, builder, taxis, taxiField, dayNightHere, out var particlesByEntity);
        while (EffectPreloader.Step()) await Budget();
        long tBuild = sw.ElapsedMilliseconds;
        GD.Print($"MS2Godot effect preload: {EffectPreloader.Files} effect files, {EffectPreloader.Scenes} scenes, {EffectPreloader.Built} built, {EffectPreloader.Ms:0} ms (longest step {EffectPreloader.MaxStepMs:0} ms); workers parsed {EffectPreloader.ParsedOff} scenes and decoded {EffectPreloader.DecodedOff} textures, the steps {EffectPreloader.ParsedInStep} and {EffectPreloader.DecodedInStep}");
        await Budget();
        GD.Print($"MS2Godot load count {contents.Load.Count} / {contents.Load.Total} entities placed");
        ReportBuild(fb, map, fieldName, tMap, tBuild);
        cameraPlanes = CameraFrustum.Gameplay(flats);
        BuildEnvironment(map, fieldName, hdrOn);
        regionSkills.Fog.Open();   // the fog effects of the field entry's packets run from the field's own fog
        await Budget();
        GD.Print($"MS2Godot lights: {FieldLights.Add(fb.Lights, Ms2.Formats.Options.GraphicGates.LightDimmerScale(hdrOn))}, {fb.LightMaskedDraws} draws masked");
        FieldLights.SetLamps(lampGrid);
        // the lamps nearest the camera's target cast real shadows (LampShadows): only over the raster's own shadow casters,
        // with which a shadow map sees the walls and housings (none built: no map, as it would see nothing)
        if (lampGrid != null && fb.CastsShadows && fb.RtCasters == null && Settings.LampShadows > 0)
            AddChild(lampShadows = new LampShadows(this, lampGrid, Settings.LampShadows) { Name = "LampShadows" });
        StartDayNight();
        await Budget();
        AddPlayerAndCubes(fb, map, flats, contents, builder, regionSkills, particlesByEntity, alphaSort);
        await Budget();
        // Build animated props, actors, stand-in NPCs, mobs, and NPC presence time-sliced under the carried cover
        // (before Restore and CompactUnderCover) so the loading screen stays responsive and advances from 70% to 99%.
        AddChild(contents);
        contents.Animations.Sun = sunLight;
        contents.Animations.Focus = () => CameraTarget;   // the far gate's focus (WorldService::Update, worldservice_1.cpp:9677-9698)
        contents.Animations.InCutScene = () => Ui.MovieLayerHost.Layers.InCutScene;
        bool offlineContents = SpawnsLocalPlayer && !Net.LiveSession.Active;
        await contents.PrepareAsync(map, fieldName, player, offlineContents, staged ? Budget : null,
            (c, t) => ReportScaledProgress(Ms2.Ui.LoadingProgressController.ContentsProgress(c, t)));
        // the navmesh's load ends under the loading screen (only there: a field built in one frame does not wait for it)
        if (staged)
        {
            long waitFrom = sw.ElapsedMilliseconds;
            while (!nav.Loaded) await NextFrame();
            var how = nav.Failure is { } failure ? $"failed after {nav.LoadMs:0} ms ({failure})" : $"loaded in {nav.LoadMs:0} ms";
            GD.Print($"MS2Godot navmesh {fieldName}: {how}, the loading screen waited {sw.ElapsedMilliseconds - waitFrom} ms for it");
            UiCode.CompactUnderCover(fieldName);   // the build's last step, under the loading screen (its settle frames follow, still covered)
        }
        // From here to the end of the load, one frame: FieldContents.FinishStart adopts the loading screen into the field,
        // so no frame is drawn between it and Loaded. The field is enabled again first, as it was throughout the one-frame
        // build: its colliders are back in the physics space for what follows (the camera's near-plane test in its first placement).
        Restore();
        abandon = null;
        contents.FinishStart(map, fieldName, player, offlineContents);
        fb.DropPrep();   // the prepped pixels the field's effects and props did not take either
        dropPrep = null;
        BindFieldObjects(fb, map, assets, flats, contents, builder);
        SetUpFieldCamera(fd, map, builder, hdrOn);
        OnFieldBuilt(builder, map, fieldName);
        Built?.Invoke(this, builder);
        StartFieldAudio(map, data, fieldName);
        // the own PC's idle bore effects, listed for the own preload before the own sounds are queued
        await ListOwnBoreEffects();
        BuildOwnBoreClips();
        StartFieldSoundsAndQuest(builder, map, fieldName, nav, questNpc);
        EndLoad();
    }

    // The parts of LoadField without a wait in them, each a method of its own: the locals and temporaries of one method
    // all have their own place in its stack frame, and Mono on ARM64 handles only frames of limited size (docs/stack-frames.md).

    /// <summary>LoadField: the built draws enter the tree, with the objects that fade, move or switch them.</summary>
    AlphaSort AddFieldDraws(FieldBuilder fb, FieldMap map, World.FieldContents contents, ModelBuilder builder, string fieldName)
    {
        var fieldWorld = fb.World;
        AddChild(fieldWorld);
        var alphaSort = new AlphaSort(fb.AlphaEntries, fieldWorld);   // the client's alpha key on the field's blended draws
        AddChild(alphaSort);
        Fade = new World.FieldFade(fb.FadeDraws, () => player?.GlobalPosition, () => camera);   // BGTransparencyMgr
        Fade.QuickOn = static () => Settings.QuickPropFade;   // the quick fade, an option (not in the original)
        Fade.MountHeight = () => player?.Mount?.Data?.Height ?? 0f;
        if (Net.LiveSession.Instance?.Vibrates is { } liveVibrates) Fade.LiveTransparency = liveVibrates.TransparencyOf;
        if (Net.LiveSession.Instance is { } liveSession) Fade.Guide = liveSession.OwnConstructionGuideAt;   // the own construction guide's rays
        AddChild(Fade);
        Triggers = new World.FieldTriggers(map.Entities, fb.TriggerMeshDraws, fb.TriggerColliders, fb.TriggerFadeDraws) { FieldName = fieldName };
        AddChild(Triggers.Fader);
        Triggers.Still = new World.TriggerMeshAnimation(fb.AnimatedTriggerDraws, fb.AlphaEntries, m => builder.BuildMesh(m, skin: false, instanceColor: true)) { CameraFade = Fade };
        if (Net.LiveSession.Instance is { } flagSession) Triggers.MeshFlags = flagSession.MeshFlags;
        Triggers.CubeVisible += TriggerCubeVisible;
        Breakables = new World.FieldBreakables(Net.LiveSession.Instance?.Breakables ?? DevBreakables(), fb.BreakableMeshDraws, fb.BreakableFadeDraws, fb.Colliders);
        AddChild(Breakables.Fader);
        Vibrates = new World.FieldVibrateDraws(Net.LiveSession.Instance?.Vibrates, fb.VibrateMeshDraws, fb.VibrateFadeDraws, fb.VibrateColliders)
        {
            Gravity = map.OfModel("MS2PhysXScene").Any() ? Movement.MoveConfig.FieldGravity(map) : null,   // the debris bodies' scene
        };
        AddChild(Vibrates.Fader);
        SearchProps = new World.FieldSearchProps(fb.SearchIndexEntities, fb.SearchIndexMeshDraws, fb.SearchIndexColliders, fb.TriggerColliders, fb.VibrateColliders);
        SearchProps.UseProps(contents.Props);
        Interacts = new World.FieldInteractDraws(fb.InteractMeshDraws, fb.Colliders, fb.InteractReactableDraws, fb.InteractColliders) { Fade = Fade, OutlineParent = fb.Visuals, OutlineOnlyDraws = fb.InteractOutlineDraws, Player = () => player?.Visual, CubeDraws = key => fb.MapCubes.TryGetValue(key, out var c) ? c.Draws : null, CubeEntity = key => fb.MapCubes.TryGetValue(key, out var c) ? c.Entity : null };
        Interacts.UseProps(contents.Props, fb.DrawnElsewhere, fb.ReactableElsewhere);   // the animated ones, built with the contents
        Triggers.UseProps(contents.Props, fb.DrawnElsewhere);   // trigger meshes, ropes and cubes drawn as animated props
        Fade.UseProps(contents.Props, fb.DrawnElsewhere, fb.ReactableElsewhere);       // BGTransparencyMgr fades those too
        Fade.Warm();   // the draws' fade passes built behind the loading screen, not in the first fade's frame
        AddChild(Interacts.Fader);
        Liftables = new World.FieldLiftables(Net.LiveSession.Instance?.Liftables, fb.LiftableMeshDraws, fb.LiftableFadeDraws, fb.LiftableColliders);
        int liftsDrawn = Liftables.Count;
        Liftables.UseProps(contents.Props, fb.DrawnElsewhere);   // the lifts drawn as animated props fade as their props node
        Interacts.LiftDraws = Liftables.DrawsOf;   // LiftCubeAction's SetHighlight outline (liftableobject.cpp:348-353)
        Interacts.LiftEntity = Liftables.PropEntityOf;
        AddChild(Liftables.Fader);
        if (Liftables.Count > 0) GD.Print($"MS2Godot lifts: {liftsDrawn} drawn, {Liftables.Count - liftsDrawn} drawn as props");
        Banners = new World.FieldBannerDraws(Net.LiveSession.Instance?.BannerRegistry, fb.BannerMeshDraws, fb.BannerOutlineDraws, fb.BannerColliders);
        Banners.UseProps(contents.Props, fb.DrawnElsewhere);   // the animated banners' SetVisible
        Interacts.BannerDraws = Banners.DrawsOf;   // RegistUgcAction::HighlightUgcEntity's outline
        RankingBoards = new World.FieldRankingBoards(fb.RankingBoardDecals);
        BannerPictures = new World.FieldBannerPictures(fb.BannerDecals);
        contents.Props.Entities.AddRange(fb.DrawnElsewhere);
        fieldProps = contents.Props;
        staticShadowNodes = fb.ShadowNodes;
        deferredShadowGroups = fb.DeferredShadowGroups;
        hasRtCasters = fb.RtCasters != null;
        contents.Props.NotReceiving.UnionWith(fb.NotReceivingElsewhere);
        foreach (var (e, off) in fb.LightOffElsewhere) contents.Props.LightOff[e] = off;
        contents.Props.Traced.UnionWith(fb.TracedEntities);   // a traced lamp drawn as a prop leaves its lit parts off the bounces
        contents.Props.TracedParts = fb.TracedParts;
        return alphaSort;
    }

    /// <summary>LoadField: the camera with its passes, constants and modes.</summary>
    void SetUpFieldCamera(FieldData fd, FieldMap map, ModelBuilder builder, bool hdrOn)
    {
        var hdr = new FieldHdr();
        cam = fd?.Camera ?? cam;
        hdr = fd?.Hdr ?? hdr;
        if (fd != null) BlobShadow.Strength = fd.SimpleShadow;
        if (player != null && fd != null) player.CheckClimb = fd.CheckClimb;
        if (player != null) player.Gms2Data = Ms2.Ui.LobbyFeatures.RegionOf(packs) == 2;
        zoom.Setting = cam;
        zoom.ZoomOutScale = Settings.CameraZoomMax / 100f;
        homeCamera.ZoomOutScale = Settings.CameraZoomMax / 100f;
        zoom.Reset();
        var camOption = GameOptions.Current.CameraOption;
        // CameraMgr::FUN_140aeb070 (camera.cpp:911-912): the fov step's fov through the follow mode's vfunc_11, so m_ac while
        // the changeCameraAngle toggle is on (CameraAngleToggle)
        float unoffsetFov = Ms2.Formats.Options.CameraOptions.FieldFov(fieldData, camOption, MouseMode);
        baseModeFov = Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, unoffsetFov);
        modeFov = Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, Ms2.Formats.Options.CameraOptions.ApplyExtraFov(unoffsetFov, Settings.CameraFovOffset));
        Fade.SetUserFlags(Ms2.Formats.Options.CameraOptions.TransparencyUserFlags(camOption));   // MyPC::vfunc_10 (mypc.cpp:1001)
        try
        {
            var k = Ms2.Ui.FeatureElements.Constants(packs);
            looseFinalConst = k.Float("CameraFinalLoose", looseFinalConst);
            looseNowConst = k.Float("CameraCurrentLoose", looseNowConst);
            looseUpdateConst = k.Float("CameraUpdateLoose", looseUpdateConst);
            Player.EscapeHit = Ms2.Ui.Skills.EscapeHitMethods.From(k);   // StateHit::vfunc_8's constants (statehit.cpp:184-187)
            Player.CancelSwingKeyIsDown = k.Int("CancelSwing_KeyIsDown", 0);   // StateSkill::FUN_1417ed7f0 (stateskill.cpp:1523)
            shimmerRadius = k.Float("FastShimmerRadius", shimmerRadius);
            extraDistanceConst = k.Float("CameraExtraDistance", extraDistanceConst);
            pullNpcScale = k.Float("CameraExtraMoveScaleByMonster", pullNpcScale);
            pullPropScale = k.Float("CameraExtraMoveScaleByMap", pullPropScale);
            portalCamVelocity = k.Float("CameraVelocityInPortalMove", portalCamVelocity);   // unit_1402ab440_constantsblocks.cpp:836 (default 600, table 6000)
            guideCamDistance = k.Float("ConstructionGuideCamDistance", guideCamDistance);
            guideCamZoomVelocity = k.Float("ConstructionGuideCamZoomVelocity", guideCamZoomVelocity);
            guideCamVelocity = k.Float("ConstructionGuideCamVelocity", guideCamVelocity);
            zoom.ExtraDistance = ExtraDistance();   // the follow mode made at the field entry (targetcameramode.cpp:128)
            shimmerHeight = k.Float("FastShimmerHeight", shimmerHeight);
            bossShimmerDistance = k.Float("BossShimmerScaleUpActiveDistance", bossShimmerDistance);
            bossShimmerSize = k.Float("BossShimmerScaleUpSize", bossShimmerSize);
        }
        catch (Exception ex) { GD.PushWarning("constants: " + ex.Message); }
        // the field's <optimize fastshimmer> and the near box of mode 1 (MS2ShimmerSortProcessor, unit_14150c5e0.cpp:86-185)
        shimmerMode = fd?.FastShimmer ?? 1;
        shimmerPlayerShown = new Vector3(float.NaN, 0, 0);
        RenderingServer.GlobalShaderParameterSet(ShimmerParam, ShimmerShown = ShimmerGlobal(shimmerMode, shimmerRadius, shimmerHeight, true));
        SetLoose(Ms2.Formats.Options.CameraOptions.LooseScale(camOption));   // CameraMgr::FUN_140aec4c0 (camera.cpp:1838-1842)
        // Gamebryo's camera FOV is vertical, as Godot's (keep height). The planes are the field camera entity's
        // (MS2GameplayCamera.flat: 10 / 100000, CameraFrustum); the camera modes' 250 / 18000 are its depth of field
        var planes = cameraPlanes;
        camera = new Camera3D { Fov = modeFov, Near = planes.Near, Far = planes.Far, Current = true, CullMask = MainCullMask };
        RasterOrigin();
        rasterSource = GetViewport();
        rasterSource.SizeChanged += RasterOrigin;
        bloom = new Ms2Bloom { Threshold = hdr.Threshold, Offset = hdr.Offset, BloomScale = hdr.BloomScale, GlowScale = hdr.GlowScale };
        var effects = new Godot.Collections.Array<CompositorEffect>();   // perf-ok: once per field load
        if (rtShadow?.Pass != null) effects.Add(rtShadow.Pass);   // before the opaque pass: the sun visibility the field shaders read
        if (rtAo?.Pass != null) effects.Add(rtAo.Pass);   // before the opaque pass too: the ambient occlusion
        effects.Add(bloom);
        camera.Compositor = new Compositor { CompositorEffects = effects };
        if (TestHooks.Env(Hook.NOGLOW) != "1") glow = GlowPass.Attach(this, camera);   // MS2_NOGLOW=1: the bloom without the glow share (before shots)
        bloom.Glow = glow;   // set once: the render callback reads it, and with HDR off ConvertOnly returns before the read
        outline = OutlinePass.Attach(this, camera);   // drawn only while an interact object is outlined
        bloom.Outline = outline;
        if (Interacts != null) Interacts.Outline = outline;
        shimmer = ShimmerPass.Attach(this, camera);   // drawn only while the option is on and a shimmer mesh is on screen
        shimmer.Occlude = shimmerMode == 0;
        bloom.Shimmer = shimmer;   // mode 0's occluders read the scene depth, asked for only while the target is drawn (SyncDepth)
        Active = this;
        Net.CameraShakes.Effects.Clear();   // the camera set up in this field (camera.cpp:803): the last field's shakes are gone
        Net.CameraShakes.SyncOption();
        SwitchPostProcess(hdrOn);
        ApplyShimmer(GameOptions.Current.GraphicOption);
        // CDepthOfFieldManager::Initialize (depthoffieldmanager.cpp:56-79): the step from advancedEffect, which only GameOption.xml
        // sets (SetAdvancedEffect has no caller); with multisampling the mask reads the resolved depth, asked for only then
        bool dof = Ms2.Formats.Options.DepthOfField.Enabled(GameOptions.Current.GraphicOption);
        bloom.Dof = dof;
        Net.EffectInstance.SoftParticles = dof;   // the same option enables SoftParticlesManager (gameoptionstruct.cpp:1983-1987)
        bloom.SyncDepth();
        AddChild(camera);
        if (PathTracer.Active) PtSet(true);
        listener = new AudioListener3D();
        AddChild(listener);
        listener.MakeCurrent();
        if (player != null) { UpdateCamera(); AttachMovementOptions(builder); }
        TriggerCamera = new World.TriggerCamera(this);
        Net.CameraShakes.Effects.Emptied = TriggerCamera.StopEffects;   // FUN_140af1de0: the shake list run empty is FUN_140af1a90 (camera.cpp:1700-1702)
        Triggers.Bind(TriggerCamera, packs, builder?.Spec);   // the camera trigger objects' steps
        cameraMoveSpec = builder?.Spec;
        CameraProps.AddProps(map.Entities, extraDistanceConst);
        // WorldService::FUN_141bbd640 (worldservice_1.cpp:10223-10253): the field's local cameras into CameraMgr
        TriggerCamera.Setups.AddRange(Ms2.Ui.LocalCameraSetup.All(map.Entities));
        // WorldService (worldservice_1.cpp:6951-6952): with useFileSetting, LoadMapLocalTargetCamera reads the field's camera
        // file's local camera variants (the concert dialog's camera button steps through them)
        try { TriggerCamera.Cycle.Load(TriggerCamera.Setups, Ms2.Formats.World.LocalTargetCameraFile.Load(packs, fieldData)); }
        catch (Exception ex) { GD.PushWarning("local camera file: " + ex.Message); }
        TriggerCamera.Bind(this, this);
        TriggerCamera.LooseConstants = (looseFinalConst, looseNowConst, looseUpdateConst);
        TriggerCamera.LookCenterBlocked = NearPlaneBlocked;
        TriggerCamera.SoftSwitches = static () => Settings.SmoothCameraSwitch;   // an option, not in the original
        TriggerCamera.ObjectPosition = id => ObjectPosition?.Invoke(id);   // made once a field: the boss mode reads its boss per frame
        TriggerCamera.ObjectPose = id => ObjectPose?.Invoke(id);
        TriggerCamera.SetCameraOffOwnPlayer = on => cameraOffOwnPlayer = on;
        TriggerCamera.FadeOthers = (enter, dur, skipId) => FadeOthersForLocalCamera?.Invoke(enter, dur, skipId);
        // WorldService::OnObjectCreated (worldservice_1.cpp:3130-3134): FUN_140aec4c0 loads the map camera (LoadMapCamera) and
        // FUN_140aec8a0(false) applies it; only a bosstarget file changes the mode (Ms2.Ui.BossTargetCamera)
        Ms2.Formats.World.BossTargetCameraData bossCameraData = null;
        try { bossCameraData = Ms2.Formats.World.BossTargetCameraData.Load(packs, fieldData); }
        catch (Exception ex) { GD.PushWarning("boss camera: " + ex.Message); }
        TriggerCamera.ApplyMapCamera(bossCameraData);
        bloom.DofRange = TriggerCamera.Effects;   // the range the depth of field reads (gfRange), the trigger cameras' to set
        // PCBase::vfunc_68 (pcbase.cpp:1864-1868): in a local camera only the camera's target turns, and only when the setup lets it
        if (player != null)
        {
            player.TurnsTowardTargetYaw = () => TriggerCamera.Local is not { } l || (!CameraOffOwnPlayer && l.Setup.CharacterMovable);
            player.SuppressIdleSync = static () => Active?.PhotoModeOn == true;
            player.PortalCameraFlyBy = StartPortalFlyBy;
            player.CameraSnap = SnapCamera;
        }
        Net.RemotePc.CameraTurnGate = static pc => Active?.RemoteCameraLetsTurn(pc) ?? true;
        // Unk_PCMove::FUN_141683ef0's camera term (unit_141682f80.cpp:515): the active field's camera mode (Ms2.Ui.InputBlock),
        // also holding own movement/cast keys while client-only Photo Mode moves the free camera.
        Ms2.Ui.InputBlock.PhotoMode = static () => Active is { PhotoModeOn: true };
        Ms2.Ui.InputBlock.OwnCameraAllowsMove = static () => Active is not { PhotoModeOn: true } && (Active?.TriggerCamera?.AllowsMove ?? true);
    }

    /// <summary>LoadField: the npc and step sounds, the own player's last hooks and the quest guide.</summary>
    void StartFieldSoundsAndQuest(ModelBuilder builder, FieldMap map, string fieldName, NavDebug nav, int questNpc)
    {
        // the sounds of the field's npcs' effects (their spawn, hit, dead and skill effects, EffectPreload.NpcFiles), decoded
        // ahead on the pool threads so an npc's first cast, hit or death does not decode its sound in that frame; the files are
        // read on the pool too, and an npc that spawns later queues its own files (NpcLayer)
        if (Audio != null && EffectPreloader != null && packs != null)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int files = EffectPreloader.NpcFiles.Count;
            Audio.PredecodeNpcSounds(EffectPreloader);
            Audio.PredecodeHitSounds(EffectPreloader);   // and the hit sounds of the own PC's and the npcs' attacks on each other
            if (Net.LiveSession.Instance?.Me.User is { } me)
                Audio.PredecodeOwnSounds(EffectPreloader, me.JobCode, me.Gender);   // and the own skills' sounds and attack voice
            GD.Print($"MS2Godot npc sounds queued: {files} effect files, {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms");
        }
        // feature 0x60 is FeatureTable.Names[0x5f], "MusicConcert" (CFieldData::FUN_1403756f0)
        if (Audio != null && packs != null)
            Audio.InMusicConcert = EffectPart.IsMusicConcert(hdrFieldId(fieldName), Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, Ms2.Ui.FeatureTable.Names[0x60 - 1]));
        if (Audio != null) Audio.Viewer = () => CameraTarget;
        if (player != null && Audio?.Footsteps is { } steps)
        {
            // the ground's effect files of a step or a landing: the sound parts play in FootstepSounds, the nif parts here
            var ground = new World.GroundEffects(packs, builder) { Lease = models };
            AddChild(ground);
            steps.EffectFile = f => ground.Play(f, player.GlobalPosition, player.Visual?.GlobalRotation.Y ?? 0);
            steps.Ground = () => player.GroundMaterial;
            // PlayEffects' tests for MyPC (groundeffectdata.cpp:278-291): the job group's battle stance "run*" skip; MyPC passes
            // the optimizer test; the first-person camera's hide flag (m_unk_b0) stays off: that mode (CFPSCameraMode, camera mode
            // 10) is not ported; its two entries are a camera function cube that no item installs (ObjectData.FunctionCube.Camera)
            // and the camera mode cycle of the developer camera keys (CameraMgr::FUN_140aea7f0: Ctrl+F6, camera.cpp:1952-1988; the
            // region gate at :1917-1918 opens them to every account in the KR region and to GM level 52 and up in the NA region),
            // a developer tool with no content behind it, left unported with Ctrl+F4 and Shift+F5 (not a player gap)
            steps.Allows = (action, g) => Ms2.Net.Replay.GroundEffectGate.Allows(true, Net.LiveSession.Instance?.Me.User?.JobCode ?? 0,
                player.InBattle, action, g, false, true, true);
            player.StepKey += steps.Step;   // the body's run*/walk* keys (PCBase::TextKeyEvent)
            player.Landed += steps.Land;
        }
        if (player != null)
        {
            player.ValidPosition = nav.ValidPosition;
            AddChild(new World.VoidFallFadeLayer(player));   // the void fall fade option's dip (off = the client's cut)
        }
        if (SpawnsLocalPlayer) Quest = World.QuestGuide.Start(this, packs, builder, map, player, hdrFieldId(fieldName), questNpc);   // --quest-npc ID: the quest guide beam

        if (shotDir != null)
        {
            DirAccess.MakeDirRecursiveAbsolute(shotDir);
            script.Enqueue((1.0f, Vector2.Zero, false, "field_spawn.png"));
            script.Enqueue((1.2f, new Vector2(0, 1), true, "field_walk.png"));
            script.Enqueue((0.5f, Vector2.Zero, false, null));
            script.Enqueue((2.0f, new Vector2(0, 1), false, "field_run_fwd.png"));
            script.Enqueue((2.1f, new Vector2(1, 0), false, "field_run_right.png"));
            script.Enqueue((0.6f, new Vector2(0, 1), false, "field_stairs_1.png"));
            script.Enqueue((0.6f, new Vector2(0, 1), false, "field_stairs_2.png"));
            script.Enqueue((0.8f, new Vector2(0, 1), false, "field_stairs_3.png"));
            script.Enqueue((3.0f, new Vector2(0, -1), false, "field_run_back.png"));
            script.Enqueue((3.0f, new Vector2(-1, 0.3f), false, "field_run_left.png"));
            script.Enqueue((1.0f, Vector2.Zero, false, "field_idle_end.png"));
        }
    }

    /// <summary>LoadField: the tables the field and the first windows read, read ahead on the workers.</summary>
    void PrefetchFieldTables()
    {
        AssetIndex.Prefetch(packs);
        packs.Prefetch("Resource/Exported", "Resource/Model/Map", "Resource/Model/Effect", "Resource/Model/Npc", "Resource/Model/Textures", "Resource/Image", "Resource/Model/Character", "Resource/Model/Item");   // every field's build opens these; their indexes open side by side
        World.FieldContents.Prefetch(packs);   // the npc and region spawn tables
        Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).PrefetchSkillDamage(Flow.Session.Chosen?.User?.JobCode ?? 0);   // the own job's skills; any other one is read at its first lookup, a field's npcs' and the skill book's behind the loading screen (EffectPreload)
        _ = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).PrefetchItemTooltip();   // the first item tooltip reads them
        World.NpcTalk.PrefetchScripts(packs);   // the first talk check reads it
        // shared UI movie parses overlap the field build; then the level-up notice and the revival dialog, which open on their own in play
        Ui.UiAssets.Prefetch(packs, new[] { "gfxfontlib", "commonNameTag", "component_v1" }, "uirewardnotify", "uirevivaldialog");
        Ui.WindowTables.Prefetch(packs, GameOptions.StringLanguage);   // the world map, guild and mail windows' tables, read once per pack set
        // the PC's time zone (TimeZoneInfo.Local: the zone file read and parsed, 14-18 ms CPU cold) is read once per process at the first
        // local time; on a worker here, not at the first chat line's timestamp or an AS3 Date on the main thread
        System.Threading.Tasks.Task.Run(() => _ = DateTime.Now);
        Ui.AvatarView.RegisterScripts();   // the model previews' script registration, once per session, under the loading screen
    }

    /// <summary>LoadField: the lamp grid of the raster, or the lamps of the path tracer.</summary>
    void SetUpLamps(FieldBuilder fb, bool dayNightHere, bool traced)
    {
        long gridT0 = System.Diagnostics.Stopwatch.GetTimestamp(), gridB0 = GC.GetTotalAllocatedBytes(true);
        lampGrid = dayNightHere && !traced && fb.Lamps != null ? FieldLights.LampsFor(fb.Lights, fb.Lamps, fb.FreezeAt) : null;
        if (lampGrid != null)
        {
            double gridMs = System.Diagnostics.Stopwatch.GetElapsedTime(gridT0).TotalMilliseconds;
            double gridKB = (GC.GetTotalAllocatedBytes(true) - gridB0) / 1024.0;   // every thread's: the ranking runs on the pool
            fb.Lights.GridRows = lampGrid.RowsOf(fb.Lights);
            GD.Print($"MS2Godot lamp grid: {lampGrid.Lights.Count} lamps ({lampGrid.Dropped} without a known emission, {lampGrid.Shut} shut in by their own model), {lampGrid.Nx}x{lampGrid.Nz} cells of {lampGrid.Cell:0}, "
                + $"{lampGrid.Overflow} cells missing over {LampGrid.OverflowShare:P0} (worst {lampGrid.WorstMissing:P1}), "
                + $"{lampGrid.Visible} of them by a display step or more (worst {lampGrid.WorstSteps:0.0} at {lampGrid.WorstX:0},{lampGrid.WorstZ:0}), "
                + $"{lampGrid.CycleLights} cycling ({lampGrid.LensesOpen} lenses open, {lampGrid.LensesClosed} closed, farthest {lampGrid.LensFar:0.0} from the head), "
                + $"{gridMs:0.0} ms {gridKB:0} KB (all threads)");
        }
        ptLamps = traced ? Ms2.Formats.World.NightLamps.Traced(fb.Lights, fb.Lamps, FieldLights.TracedLampCap) : null;
        if (traced)
        {
            fb.TraceLamps(ptLamps);
            GD.Print($"MS2Godot path traced lamp lights: {ptLamps.Count} (cap {FieldLights.TracedLampCap})");
        }
    }

    /// <summary>LoadField: the field's effects, weather and region skills, and the effects to preload.</summary>
    World.RegionSkills AddFieldEffects(FieldBuilder fb, FieldMap map, FieldData fd, World.FieldContents contents, ModelBuilder builder, List<FieldEntity> taxis, int taxiField, bool dayNightHere, out Dictionary<FieldEntity, Node3D> particlesByEntity)
    {
        var rangedEffects = new Dictionary<FieldEntity, Node3D>();
        AddChild(World.FieldEffects.Build(packs, builder, fb.EffectEntities, portalEffects, dayNightHere ? timeShown : null, rangedEffects));
        if (timeShown.Count > 0) GD.Print($"MS2Godot time shown effects: {timeShown.Count(t => t.kind == TimeShowKind.Night)} night, {timeShown.Count(t => t.kind == TimeShowKind.Day)} day");
        var attachedEffects = new Dictionary<FieldEntity, List<Node3D>>();
        AddChild(World.FieldEffects.BuildAttached(packs, builder, fb.AttachedEffects, attachedEffects));
        Triggers.BindAttached(attachedEffects);
        if (fb.AttachedNotPlaced > 0) GD.Print($"MS2Godot attached nifs: {fb.AttachedNotPlaced} not placed");
        if (fb.PortalsNotFollowing > 0) GD.Print($"MS2Godot portals: {fb.PortalsNotFollowing} without an effect model, drawn by their load IsVisible");
        var particleCopies = new Dictionary<FieldEntity, (World.FieldInstancedParticles batch, int copy)>();
        AddChild(World.FieldEffects.BuildInstancedParticles(builder, fb.InstancedParticleBatches(), particleCopies));
        Triggers.BindInstancedParticles(particleCopies);
        particlesByEntity = new Dictionary<FieldEntity, Node3D>();
        AddChild(World.FieldEffects.BuildParticles(builder, fb.ParticleEntities, fb.StaticParticleModelsNotIn(particleCopies), particlesByEntity));
        AddClip(fb, contents.Props, rangedEffects, attachedEffects, particlesByEntity);
        Triggers.BindParticles(particlesByEntity);
        weatherPacks = packs;
        weatherBuilder = builder;
        rainHeights = Ms2.Ui.RainCubeHeights.Build(map.Entities);
        defaultMapEffectId = fd?.MapEffectId;
        areaEffectId = defaultMapEffectId;
        if (World.FieldWeather.Create(packs, builder, defaultMapEffectId, rainHeights, () => player?.GlobalPosition) is { } weather)
        {
            fieldWeather = weather;
            AddChild(weather);
        }
        if (taxis.Count > 0) AddChild(World.TaxiStations.Start(packs, builder, taxis, taxiField, fb.TaxiEnabledDraws, fb.TaxiDisabledDraws, Fade));
        var regionSkills = new World.RegionSkills(packs, builder) { Lease = models, Fog = new Ms2.Formats.World.FogEffects(() => FogNow, ShowEffectFog) };   // WorldService's region skill objects (OnRegionSkill 0x4C)
        AddChild(regionSkills);
        effectService = regionSkills;   // and the click mark of click to move
        regionSkills.PlayAreaEffect(defaultMapEffectId);   // the map effect's screen parts (the sky object is fieldWeather's)
        World.ScreenPassNode.Preload();
        if (mouseMove != null && IsInstanceValid(mouseMove)) mouseMove.Effects = regionSkills;
        Triggers.Bind(regionSkills);   // the effect trigger objects' effects go through the same effect service
        Breakables.Bind(regionSkills); // and the broken breakables' dead effects
        Vibrates.Bind(regionSkills);   // and the vibrate objects' XmlFilePath effects
        Interacts.Bind(regionSkills);  // and the interact objects' state effects
        Liftables.Bind(regionSkills, Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource("EFFECT_LIFTABLE_QUEST_EFFECT"));   // the lifts' quest effect
        LiftMarkers = new World.LiftTargetMarkers(Net.LiveSession.Instance?.LiftTargets, regionSkills);   // and the lift target markers
        // the skill effects of the npcs the field can spawn and of the own PC, built behind the loading screen (EffectPreload)
        AddChild(EffectPreloader = new Net.EffectPreload(packs, builder, models));
        EffectPreloader.AddFieldNpcs(map, World.FieldContents.Regions(packs), fd?.Id ?? 0);
        EffectPreloader.AddBook(Net.LiveSession.Instance?.SkillBook);
        if (Net.LiveSession.Instance != null)   // the level-up effects (a live session's packets play them)
            EffectPreloader.AddOwnCommon(Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource);
        return regionSkills;
    }

    /// <summary>LoadField: the log line of the static build.</summary>
    void ReportBuild(FieldBuilder fb, FieldMap map, string fieldName, long tMap, long tBuild)
    {
        GD.Print($"MS2Godot field {fieldName}: {map.Entities.Count} entities, {fb.Instances} instances in {fb.MultiMeshes} multimeshes ({fb.DrawCells} opaque static groups, {fb.OwnShells} own-group shells, {fb.SplitObjects} split blended objects, {fb.FrozenGroups} static meshes held at the add time, grid {fb.InstancingGrid}, {fb.NotReceivingDraws} draws without the sun shadow, {fb.NotReceivingBlended} of them blended), " +
                 $"colliders {fb.Boxes} boxes / {fb.Meshes} PhysX-mesh entities ({fb.SkippedNifMeshes} GeneratePhysX or breakable entities without their NIF meshes) / {fb.Whiteboxes} whiteboxes, {fb.Missing} unresolved models; " +
                 $"entity set {tMap} ms, build {tBuild - tMap} ms");
    }

    /// <summary>LoadField: the own player, the placed cubes and the sale posts.</summary>
    void AddPlayerAndCubes(FieldBuilder fb, FieldMap map, FlatLibrary flats, World.FieldContents contents, ModelBuilder builder, World.RegionSkills regionSkills, Dictionary<FieldEntity, Node3D> particlesByEntity, AlphaSort alphaSort)
    {
        Movement.MoveProof.Effects = (packs, builder);   // the scripted run's fx step
        if (SpawnsLocalPlayer) SpawnPlayer(builder, map);
        // the placed cubes and the house area (CubeMapInformationService f98 / f2b8): own nodes and bodies, beside the static build
        if (player?.Cubes != null) AddChild(PlacedCubes = new World.FieldCubes(fb, player.Cubes.Cells, flats, Net.LiveSession.ItemDataOf) { Props = contents.Props, Particles = particlesByEntity, Fade = Fade, Sort = alphaSort, Lifts = Net.LiveSession.Instance?.Liftables, Dolls = Net.LiveSession.Instance?.FittingDolls, DollModel = item => Net.FittingDollLayer.BuildGuideDoll(builder, item), OwnAccount = () => Net.LiveSession.Instance?.OwnAccountId ?? 0 });
        if (Interacts != null)
        {
            Interacts.PlacedNode = key => PlacedCubes?.NodeAt(key);   // the polled function cube's outline, and a lift cube's
            Interacts.LiftCube = name => Net.LiveSession.Instance?.Liftables.Find(name)?.CubeKey;
            if (PlacedCubes != null) PlacedCubes.NodeChanged = Interacts.RefreshPlaced;
        }
        BindRainColumns();
        var commonFx = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        PlacedCubes?.Bind(regionSkills, commonFx.CommonResource(Ms2.Ui.CubeCellMap.RegenerateEffectKey),   // a ground cube's return effect
            commonFx.CommonResource(Ms2.Ui.CubeCellMap.RemoveEffectKey));   // a placed cube's removal effect
        // the set items and the own house's TROPHY_BUFF (CubeSetEffects): the field's cubes are in, every set runs
        PlacedCubes?.BindSets(commonFx.UgcMapSetItems, id => commonFx.Housing?.Get(id)?.SetItemId ?? 0u, commonFx.UgcMapSetItemEffectCountLimit,
            commonFx.CommonResource(Ms2.Ui.CubeSetEffects.HouseEffectKey), Net.LiveSession.Instance is { } live ? live.CubeHouseFacts : null);
        SaleEffects = new World.SalePostEffects(map, regionSkills, Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource(Ms2.Ui.SalePosts.EffectKey));   // a plot owner change's effect at its sale post
        if (player != null) { Triggers.Bind(player.Climbs); player.ForceRegions = regionSkills.Objects; player.Platforms = Net.LiveSession.Instance?.Breakables ?? devBreakables; }   // FUN_141bc8420's zones
        if (player?.Platforms != null) AddChild(new World.MarkerStep { Markers = player.Platforms, Live = Net.LiveSession.Instance != null });   // the markers move before the player steps
    }

    /// <summary>LoadField: what the props, actors and portals of the contents are bound to, once they stand.</summary>
    void BindFieldObjects(FieldBuilder fb, FieldMap map, AssetIndex assets, FlatLibrary flats, World.FieldContents contents, ModelBuilder builder)
    {
        Fade.WarmProps();   // and the animated props' (built just now), not in the first test's frame
        World.FieldContents.WarmInstanceForms("load");   // the instance forms of the characters built, not compiled in their first fade, chaos or portrait
        Triggers.Bind(contents.TriggerActors);   // the actor trigger objects' drawn actors
        BannerPictures.UseProps(contents.Props, fb.DrawnElsewhere);   // the animated banners' picture meshes (built just now)
        PlacedCubes?.BindSpawner(contents.Actors, contents.ActorParent);   // the KFM function cubes' actors (Y-up parent)
        // the portal entities' draws: live, the registered portals' shown flags (contents.Start attached them), then each change;
        // offline, the sandbox's list (its quest masks for a fresh character)
        portalDraws = new Ms2.Ui.PortalDraws((e, shown) => { if (portalEffects.TryGetValue(e, out var fx)) World.FieldEffects.Show(fx, shown); });
        if (Net.LiveSession.Active)
        {
            portalDraws.Bind(Net.LiveSession.Instance?.Portals);
            // the portals the server spawns have no xblock entity: their template entity's model, drawn on its own
            spawnedPortals = new World.SpawnedPortalDraws(packs, builder, flats, assets, this);
            spawnedPortals.Bind(Net.LiveSession.Instance?.Portals);
            liveContents = contents;   // what a channel switch that keeps the field binds again (BindServerObjects)
        }
        else if (contents.Portals != null)
            foreach (var p in contents.Portals.All)
                if (portalEffects.TryGetValue(p.Entity, out var fx)) World.FieldEffects.Show(fx, p.Visible);
        Breakables.BindActors(contents.BreakableActors);   // the breakable actors, at their markers' states
        BindReactionDoors(map, contents.ReactionActors);   // the doors and curtains that open for a player in their box
        if (Net.LiveSession.Instance is { } lsInteract)   // the objects contents.Start attached, then each state change
        {
            Interacts.SpawnWith(contents.Actors, contents.ActorParent, fb);   // mode 9 chests & billboard balloons
            PlotMarks = new World.PlotBoundaryMarkDraws(fb, contents.Props, packs);   // the own plot boundary marks
            AddChild(BuildGuides = new World.PlotBuildGuideDraws(fb));   // the build guide lines
            BindInteractObjects(lsInteract, contents);
        }
        devBreakables?.AttachField(map.Entities);
        DevBreakableStates();
    }

    /// <summary>LoadField: the field audio and the common sounds decoded ahead.</summary>
    void StartFieldAudio(FieldMap map, string data, string fieldName)
    {
        Audio = FieldAudio.Start(this, data, packs, fieldName, map, player, player?.Anim);   // sound: game/audio
        if (Audio != null) Triggers.Bind(Audio);   // the sound trigger objects' music and ambient sounds
        // the own PC's common effects' sounds (level-up, job change), decoded ahead as their scenes are (EffectPreload.AddOwnCommon)
        // the job code is 0 at the first field after login (the own user comes with this field's FieldAddUser): the plain event,
        // which is every job's while these effects have no job sounds (EffectPart.JobEvents is null for all three)
        if (Audio != null && Net.LiveSession.Instance is { } own && packs != null)
        {
            var common = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
            Audio.PredecodeEffectSounds(Ms2.Formats.World.EffectTable.For(packs),
                System.Linq.Enumerable.Select(Net.EffectPreload.OwnCommonEffectKeys, common.CommonResource), own.Me.User?.JobCode ?? 0);
            // the guide arrow's loop sound (GuideEventController.UpdateArrowSound), and the item drops' and picks' sounds
            Audio.PredecodeEffectSounds(Ms2.Formats.World.EffectTable.For(packs),
                new[] { common.CommonResource(Ms2.Ui.Hud.GuideEventController.ArrowSoundKey) }, 0);
            Audio.PredecodeDropSounds(packs);
        }
    }

    // ---- the field load across frames, behind the loading screen ----------------------------------------------------
    //
    // The client builds the world over several frames while the loading screen keeps drawing: LoadMap pauses the scene
    // graph's update (MS2SceneGraphService::SetPauseUpdate(1)) and requests the block (WorldService m_state 2), the
    // entities enter the world as their NIFs finish loading on the asset loader thread (each OwnedEntityEnterWorld moves
    // the loading percent), and at elr_EntityCreationCompleted (m_state 4) FUN_141bcda90 runs the field's one-shot setup
    // and resumes the update; IsLoadingComplete (FUN_141bcfbd0) is m_state 4 with m_2b4. Godot creates nodes on the main
    // thread only, so here the build gives the frame back whenever it has run BudgetMs: the same steps in the same order,
    // with the field hidden and paused (process, physics and input off, colliders out of the physics space, its canvas
    // layers hidden) at every frame boundary. The last frame enables and shows it again, runs FieldContents.Start and the
    // camera, HUD and audio setup, and raises Loaded (LoadComplete), so everything after the world build runs in one frame
    // as before. The loading screen is not in the field while it loads (FieldContents.CoverLoad), so hiding the field
    // never hides it.
    // The pause is the scene graph's only: StartProgress (CUIService FUN_141adb900) pauses no dialog (its
    // FUN_141adbcd0(0) is UISwfEntityManager::SetEnabled(false), uiswfentitymanager.cpp:794, which only resets the
    // hide-UI toggle on every movie), and CUIService::OnTick (uiservice.cpp:1894) keeps ticking every open, visible
    // dialog under the loading screen. So the HUD keeps running here too. The field's own entities are paused with the
    // field (UpdateDynamicEntities, ms2scenegraphservice.cpp:239); the old field's are freed with its scene.

    /// <summary>Main-thread time a field load takes per frame before it gives the frame back.</summary>
    const long BudgetMs = 10;
    readonly System.Diagnostics.Stopwatch frameClock = new();
    ProcessModeEnum loadProcessMode;
    bool loadVisible;
    StagedLayers layers;            // the field's canvas layers, hidden while it loads

    /// <summary>True once the field is built (the client's IsLoadingComplete); false while a field load is under way.</summary>
    public static bool LoadComplete { get; private set; }
    /// <summary>Raised once, when the whole field is built and shown.</summary>
    public event Action Loaded;
    public bool IsLoaded { get; private set; }

    void BeginLoad()
    {
        LoadComplete = false;
        began = true;
        loadProcessMode = ProcessMode;
        loadVisible = Visible;
        ProcessMode = ProcessModeEnum.Disabled;     // no process, physics or input below the field while it builds
        Visible = false;
        loadMove = World.Travel.Pending;
        coverStarted = World.FieldContents.CoverLoad(packs, this);
        staged = World.FieldContents.Covered;
        frameClock.Restart();
    }
    bool coverStarted, staged;
    Action abandon;
    /// <summary>Lets go of the load's prepped pixels (FieldBuilder.DropPrep) when the load fails after the prep started.</summary>
    Action dropPrep;
#if MS2_TESTHOOKS
    /// <summary>Test seam (tests/field_load_error.tscn): called once, on the next load, right after the model prep starts;
    /// an exception it throws is a load error at that point.</summary>
    internal static Action<FieldBuilder, ModelBuilder> AfterPrepStart;
#endif
    World.Travel.Move loadMove;   // the move this load took (FieldContents.Start consumes it)

    /// <summary>Gives the frame back once this frame's share of the load has run; the field stays hidden meanwhile. Only
    /// behind a loading screen: a field built without one (no move: the character creation scene, a replay, a dev run)
    /// is built in one frame as before, with nothing drawn until it is whole.</summary>
    async System.Threading.Tasks.Task Budget()
    {
        if (!staged || frameClock.ElapsedMilliseconds < BudgetMs) return;
        await NextFrame();
    }

    async System.Threading.Tasks.Task NextFrame()
    {
        HideLayers();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        // the awaiter belongs to the tree, not to the field: a field freed meanwhile (its scene changed) stops its load here
        if (!IsInstanceValid(this) || !IsInsideTree()) throw new OperationCanceledException();
        frameClock.Restart();
    }

    /// <summary>
    /// The trigger's ChangeBackground (RecvOp 0xFE, CSceneStateGame::OnChangeBackground @0x14173b380, scenestategame.cpp:6675):
    /// CUIService::LoadBackground (@0x141ad9a60, uiservice.cpp:545) does nothing for an empty name; otherwise it makes a
    /// GFxMovieBackground(name, 1, 1), so the new picture scrolls with the camera's pitch and slides with the player's minimap
    /// x whatever the field's &lt;ui&gt; flags, and GFxManager::LoadBackgroundMovie (@0x1422adc90, gfxmanager.cpp:174) puts it in
    /// the background slot in place of the field's own. Returns the picture's entry, or null when none is shown.
    /// STILL-OPEN: the client's later reloads of the field's own background (the UI toggle, scenestategame.cpp:6982; the
    /// screenshot scene, uiscenegame.cpp:1739; uiservice.cpp:2951) put the bgDay picture back; they are not ported.
    /// </summary>
    public string ChangeBackground(string name)
    {
        if (string.IsNullOrEmpty(name) || environment == null) return null;
        backdrop?.Free();
        serverBackdrop = true;   // the day and night cycle leaves the new picture untinted
        backdrop = FieldBackdrop.Load(this, environment, packs, name, true, true, mapXBlock);
        return backdrop?.Entry;
    }

    /// <summary>A Node3D's visibility does not reach canvas layers: the field's own (the backdrop) are hidden one by one.
    /// The layers are tracked as they enter the field (StagedLayers), not searched for in the whole field every frame.</summary>
    void HideLayers() => (layers ??= new StagedLayers(this)).Hide();

    /// <summary>A field that leaves the tree while it loads (its scene changed) drops the move and the loading screen it
    /// took here, before the next scene's field starts its own load in the same scene change (its awaiter only stops it
    /// on the next frame).</summary>
    public override void _ExitTree()
    {
        if (Active == this) { Active = null; FieldShadows.Clear(); Net.CameraShakes.Effects.Clear(); }   // CameraMgr::FUN_140aead90 (camera.cpp:853-866)
        TriggerCamera?.StopEffects();   // FUN_140aead90's FUN_140af1a90 (:866): a running camera path lets go of this field's model
        if (TriggerCamera != null && Net.CameraShakes.Effects.Emptied?.Target == TriggerCamera) Net.CameraShakes.Effects.Emptied = null;
        Breakables?.Detach();
        Vibrates?.Detach();
        UnbindRainColumns();
        SearchProps?.RestoreAll();
        if (Interacts != null)
        {
            if (PlacedCubes != null) PlacedCubes.NodeChanged = null;
            if (Net.LiveSession.Instance is { } ls) UnbindInteracts(ls, Interacts);
            Interacts.Detach();
        }
        Liftables?.Detach();
        Banners?.Detach();
        RankingBoards?.Detach();
        BannerPictures?.Detach();
        LiftMarkers?.Detach();
        portalDraws?.Detach();
        spawnedPortals?.Detach();
        spawnedPortals = null;
        FieldLights.Clear(lightSet);
        LeaveDayNight();
        if (began && !IsLoaded)
        {
            World.FieldContents.AbandonLoad(this, loadMove);
            FieldAudio.DropReadAhead(bgmReadAhead);   // its cue never starts: the payload read ahead for it is not kept
        }
        layers?.Stop();
        player?.Anims?.DropPrefetch();   // the own body's first-cast prefetch (LiveSession.PrefetchOwnCasts) leaves with it
        FaceGrids.Clear();  // a freed body's RID may be reused by the next field's
        ColliderGroups.Clear();   // one field's colliders at a time
        models.Dispose();   // the models stay cached for the next field until the sweep finds them unused (NifCache)
        // the bloom's passes and targets: its predelete never reaches C# once the GC frees it, so each field left them on the
        // device to the quit (7 shaders, 7 pipelines, 2 samplers, a texture and the frame targets a warp)
        bloom?.Release();
        rtShadow?.Release();
        rtShadow = null;
        rtAo?.Release();
        rtAo = null;
        rtCasters = null;
        rtBuilder = null;
        skySight?.Release();
        skySight = null;
        skyCasters = null;
        skyDecode = null;
        // the root viewport outlives the field: a size change during the scene change (the HUD scene restoring the window's
        // content scale mode as it leaves) must not reach a field that is no longer in the tree
        if (rasterSource != null) { rasterSource.SizeChanged -= RasterOrigin; rasterSource = null; }
    }

    World.FieldContents liveContents;   // a live field's contents, for BindServerObjects; null offline and before the build's end

    void BindInteractObjects(Net.LiveSession ls, World.FieldContents contents)
    {
        Interacts.Bind(ls.InteractObjects, contents.InteractActors);
        BindInteracts(ls, Interacts);
        RankingBoards.Bind(ls.DisplayRanking, ls.InteractObjects?.All);   // the boards' pictures (FUN_1414017b0)
        RankingBoards.BindPosters(ls.GuildPosters, ls.InteractObjects?.All);   // the guild house posters (UpdatePoster)
        BannerPictures.Bind(ls.BannerPictures);   // the banners' pictures (the HUD binds them when it opens later)
    }

    /// <summary>What keeps this field from staying for another channel of its map, null when it can: it is loaded live, and everything
    /// the server changed in it can be put back as the load left it. A lift the server took away, another backdrop and a trigger's
    /// camera cannot.</summary>
    internal string ChannelKeepRefusal()
    {
        if (!IsLoaded || liveContents == null) return "the field is not loaded";
        if (serverBackdrop) return "a backdrop of the server";
        if (PlacedCubes is { Count: > 0 }) return "placed cubes";
        if (Liftables is not { RemovedAny: false }) return "a lift the server took away";
        if (PhotoModeOn || FreeCameraOn) return "the photo or the free camera";
        return TriggerCamera is null or { AllowsMove: true, RunsModeSetting: false, MoveOn: false, HasNpcTarget: false, PendingMode: 0 }
            ? null : "a trigger's camera";
    }

    /// <summary>The field stays for another channel of its map: what the old channel's server put into it goes, and what it
    /// changed is as the load left it. The new channel's objects then come in with <see cref="BindServerObjects"/>.</summary>
    internal void ResetForChannel()
    {
        if (Net.LiveSession.Instance is { } ls) UnbindInteracts(ls, Interacts);
        Interacts.Detach();
        RankingBoards.Detach();
        BannerPictures.Detach();
        portalDraws?.Detach();
        spawnedPortals?.Detach();
        Triggers.ResetToLoad();
        Audio?.ResetForChannel();   // after the triggers put theirs off
        Breakables.ResetToLoad();
        Liftables.ResetToLoad();
        Vibrates.ResetToLoad();
        LiftMarkers.ResetToLoad();
        effectService.ResetForChannel();
        // the camera's shakes and a trigger's camera effects end with the field in _ExitTree
        Net.CameraShakes.Effects.Clear();
        TriggerCamera?.StopEffects();
        // the old channel's weather: the session forgot the property without a field to take it off (LeaveField)
        if (weatherProperty != 0) ApplyWeatherProperty(0);
        // what the own body stands on may have been the old channel's (an npc's box, a lift, a broken prop): it falls by itself
        // instead of holding where it stood
        Movement.SceneChange.Report();
    }

    /// <summary>The new channel's registries on this field's draws, once the session attached the field's entities to them: the
    /// binds the load ends with.</summary>
    internal void BindServerObjects()
    {
        if (Net.LiveSession.Instance is not { } ls || liveContents == null) return;
        Triggers.Bind(liveContents.TriggerActors);
        portalDraws?.Bind(ls.Portals);
        spawnedPortals?.Bind(ls.Portals);
        Breakables.BindActors(liveContents.BreakableActors);
        BindInteractObjects(ls, liveContents);
    }

    /// <summary>The session's interact object and map weapon hooks to this field's draws (<see cref="UnbindInteracts"/> takes
    /// every one back as the field leaves).</summary>
    internal static void BindInteracts(Net.LiveSession ls, World.FieldInteractDraws d)
    {
        ls.InteractStateDrawn = d.Apply;
        ls.InteractRemoved = d.Remove;
        ls.InteractEffect = d.Effect;
        ls.InteractStateEffect = d.StateEffect;
        ls.InteractReactionEffect = d.ReactionEffect;
        ls.InteractReactObjectAni = d.ReactObjectAni;
        ls.InteractHighlight = d.Highlight;
        ls.WeaponHighlight = d.HighlightCube;
        ls.RegistUgcAction.Highlight = d.HighlightBanner;   // RegistUgcAction::HighlightUgcEntity (actionkeyobject.cpp:1801-1806)
        ls.Liftables.HighlightSet = d.HighlightLift;   // CLiftableObject::SetHighlight (liftableobject.cpp:348-353)
        ls.FunctionCubeHighlight = d.HighlightPlaced;   // FunctionCubeAction::vfunc_1 / vfunc_3 (actionkeyobject.cpp:2054-2059, :2112-2116)
        ls.ReactorHighlight = d.HighlightReactor;   // CReactor::FUN_140b78b40 (reactor.cpp:217-222)
        ls.OwnVisualRedressed = d.RefreshPlayerOutline;
    }

    /// <summary>The hooks <see cref="BindInteracts"/> set, when they are still this field's: a packet between fields (a pull
    /// weapon poll, an interact state) then reaches no freed field's draws. A later field's hooks are left alone.</summary>
    internal static void UnbindInteracts(Net.LiveSession ls, World.FieldInteractDraws d)
    {
        if (ls.InteractStateDrawn?.Target != d) return;
        ls.InteractStateDrawn = null; ls.InteractRemoved = null; ls.InteractEffect = null; ls.InteractStateEffect = null;
        ls.InteractReactionEffect = null; ls.InteractReactObjectAni = null; ls.InteractHighlight = null; ls.WeaponHighlight = null;
        ls.RegistUgcAction.Highlight = null;
        ls.Liftables.HighlightSet = null;
        ls.ReactorHighlight = null;
        // the poll's highlighted cube was this field's: forgotten with no draw left to switch off
        ls.FunctionCubeHighlight = null;
        ls.OwnVisualRedressed = null;
        ls.ClearFunctionCubePoll();
    }

    FieldLightSet lightSet;         // this field's lights (FieldLights.Add), dropped when it leaves
    Ms2.Formats.World.LampGrid lampGrid;   // this field's raster lamp lights (FieldLights.SetLamps)
    Viewport rasterSource;          // the viewport whose size_changed moves the projection window, while connected
    readonly NifCache.Lease models = new();   // the field's hold on the cached models it built from (NifCache)
    /// <summary>The field's hold on the cached models it uses (its build's and its effects'), released as it leaves the tree.</summary>
    internal NifCache.Lease ModelLease => models;
    /// <summary>The field's skill effect preload (<see cref="Net.EffectPreload"/>); null before the build reaches it.</summary>
    internal Net.EffectPreload EffectPreloader { get; private set; }

    /// <summary>The own body's BORE text keys being read on the worker (SpawnPlayer), null without an own player.</summary>
    System.Threading.Tasks.Task<System.Collections.Generic.List<string>> ownBoreKeys;

    /// <summary>
    /// The own PC's idle bore effects listed for the own preload (EffectPreload.AddOwnBodyKeys with the face item's group),
    /// behind the loading screen: the first bore (after BoreWaitingTickMs of standing) otherwise read, built and voiced its
    /// emotion effect in its frame. The keys come from the worker (ActionAnims.ActTextKeys); the load waits frames for them
    /// only if the worker has not finished by now. The listed files' sounds are queued with the own skills' right after
    /// (FieldAudio.PredecodeOwnSounds), and the loading screen stays up while listed files are queued (EffectPreload.Queued).
    /// </summary>
    async System.Threading.Tasks.Task ListOwnBoreEffects()
    {
        var keys = ownBoreKeys;
        ownBoreKeys = null;
        if (keys == null || EffectPreloader == null || player == null) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        // behind the loading screen whole frames until the worker is done, else blocked on it (LoadWait: no spin on its state)
        int waited = await LoadWait.ForTask(keys, staged, NextFrame);
        int before = EffectPreloader.OwnFiles.Count;
        if (keys.IsCompletedSuccessfully) EffectPreloader.AddOwnBodyKeys(keys.Result, player.FaceEmotion?.Group);
        GD.Print($"MS2Godot own bore effects: {EffectPreloader.OwnFiles.Count - before} files listed from {(keys.IsCompletedSuccessfully ? keys.Result.Count : 0)} keys, {waited} frames waited, {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms");
    }
    /// <summary>
    /// The own PC's bore clips built behind the loading screen: ActionAnims.Played builds a sequence at its first play and keeps
    /// it per weapon prefix and name, so the first time the bore timer (BoreWaitingTickMs of standing) picked bore_a, bore_b or
    /// bore_c that frame read and built its clip. Every entry of the BORE list is built here for the weapon the PC holds at the
    /// load; a weapon of another class taken later builds its own at its first bore, as before.
    /// </summary>
    void BuildOwnBoreClips()
    {
        if (player?.Anims is not { } anims) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        int n = anims.Count(Movement.ActionAnims.Act.Bore), built = 0;
        for (int i = 0; i < n; i++)
            if (anims.Played(anims.EntryName(Movement.ActionAnims.Act.Bore, i), player.WeaponPrefix) != null) built++;
        GD.Print($"MS2Godot own bore clips: {built} of {n} built, {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms");
    }
    /// <summary>The world-space faces and grids of this field's mesh shapes, shared by the player's and every remote PC's
    /// controller (NxController.FaceGrids), dropped when the field leaves the tree.</summary>
    public readonly Movement.NxController.FaceGrids FaceGrids = new();

    bool began, restored;
    /// <summary>The token of this load's music read ahead (<see cref="FieldAudio.ReadAheadFieldBgm"/>), 0 for none.</summary>
    long bgmReadAhead;
    void Restore()
    {
        if (!began || restored) return;
        restored = true;
        layers?.Restore();
        layers = null;
        Visible = loadVisible;
        ProcessMode = loadProcessMode;
    }

    void EndLoad()
    {
        Restore();
        IsLoaded = true;
        LoadComplete = true;
        NifCache.FieldLoaded();   // the props of a field left before the previous one go now, not after their lifetime
        Loaded?.Invoke();
    }

    // Hooks for scenes that build on the field (the replay scene in net/): the field to load, whether the walkable player
    // exists, and a call once the field, environment and camera are in place.
    protected virtual string FieldNameFor(string defaultName) => defaultName;
    protected virtual bool SpawnsLocalPlayer => true;
    protected virtual void OnFieldBuilt(ModelBuilder builder, FieldMap map, string fieldName) { }
    /// <summary>Raised after the field is built (live mode adds its remote players and npcs here).</summary>
    public static event Action<Field, ModelBuilder> Built;
    public PackSet Packs => packs;
    /// <summary>The field's cube map, the player's CubeGrid (null before the player is made).</summary>
    public Movement.CubeGrid Cubes => player?.Cubes;

    /// <summary>Which map cubes the field's build keeps with their draws (<see cref="Ms2.Ui.CubeCellMap.KeepsMapCube"/>):
    /// every one in a house (FieldBuilder.IndexCubes), the plots' ones in a field with plots (FieldBuilder.IndexPlotCubes).
    /// The UGC map file is looked up, not parsed.</summary>
    public static (bool House, bool Plots) MapCubeIndex(PackSet packs, FieldData fd) =>
        fd == null ? (false, false) : (fd.MapType == Ms2.Ui.Hud.HomeMenuEntry.HomeMapType, UgcMapTable.HasFile(packs, fd.Id));
    /// <summary>The placed cubes' and the house area's layer (null without a local player).</summary>
    public World.FieldCubes PlacedCubes { get; private set; }

    protected FieldAudio Audio;
    protected World.QuestGuide Quest;

    int hdrFieldId(string fieldName) { try { return FieldData.FindByXBlock(packs, fieldName)?.Id ?? 0; } catch { return 0; } }

    /// <summary>The HDR switch of SetSoftParticlesOption @0x1409a4c60 (applyeffect.cpp:473-494), run after the field load by
    /// ApplyEffect::Initialize (applyeffect.cpp:727-735, from worldservice_1.cpp:6696): BloomRenderStep (step 3) on or off, and
    /// GlowRenderClick (click 8) on only with step 3 active. Off, the frame is only converted out (Ms2Bloom.ConvertOnly) and
    /// the glow target is not drawn. The soft particles have their own switch (EffectInstance.SoftParticles).</summary>
    void SwitchPostProcess(bool hdrOn)
    {
        if (bloom != null) bloom.ConvertOnly = !hdrOn;
        glow?.SetActive(hdrOn);
        this.hdrOn = hdrOn;
        if (shimmer != null) shimmer.Enabled = shimmerOn && hdrOn;   // the click is read only by the bloom's final pass
    }
    bool hdrOn;   // the last SwitchPostProcess
    /// <summary>The field's shimmer viewport (ShimmerPass), null before the setup.</summary>
    public ShimmerPass Shimmer => shimmer;
    /// <summary>The bloom and its final pass run (HDR on, SwitchPostProcess).</summary>
    public bool PostProcessOn => hdrOn;

    /// <summary>SetHdr @0x14125e300 (gameoptionstruct.cpp:2081-2090) on the running field: the post-processing switch
    /// (SwitchPostProcess), then MS2LightService::ScaleLightIntensity @0x1414c0820 (ms2lightservice.cpp:395-403), every
    /// light's stored Dimmer times 1.0 (HDR on) or 1.1. <paramref name="g"/> is the option being stored (the dialog's state).
    /// SetHdr tests the field's raw m_bHdr where this calls IsHdrEnabled; the two agree while FieldHdr.Enabled is always true
    /// (fielddatacli.cpp:75 and :250; every global field row has its hdr element).</summary>
    public void ApplyHdr(Ms2.Formats.Options.GameOption.Graphic g)
    {
        bool hdrOn = Ms2.Formats.Options.GraphicGates.IsHdrEnabled(fieldData, g);
        SwitchPostProcess(hdrOn);
        float k = Ms2.Formats.Options.GraphicGates.LightDimmerScale(hdrOn);
        SetSunAndAmbient(k);
        FieldLights.Rescale(k);
    }

    /// <summary>The ambient light's AmbientColor (entity property 0xb086f4a8), which the field property of kind 8 sets
    /// (FieldPropertyAmbientLightCli::vfunc_4, fieldpropertycli.cpp:202; the fade, WorldService::UpdateAmbientLight,
    /// worldservice_1.cpp:4362). The Dimmer stays the field's own. It reads back the colour shown (the day and night cycle's tint
    /// while the cycle drives it), so a fade starts from what is on screen.</summary>
    System.Numerics.Vector3 Ms2.Ui.Hud.IFieldLights.Ambient
    {
        get { var c = DayNightShownAmbient(); return new(c.R, c.G, c.B); }
        set
        {
            ambientColor = new Color(value.X, value.Y, value.Z);
            serverAmbient = !DayNightOwnColour(ambientColor, dayNightAmbient);   // the cycle leaves a set colour, takes the field's own back
            if (environment != null) environment.AmbientLightColor = ambientColor;
            SetSunAndAmbient(lightScale);
        }
    }

    /// <summary>The directional light's DiffuseColor (0x2d8cf386); setting it sets its SpecularColor (0xc3f0329e) too, as the field
    /// property of kind 9 does (fieldpropertycli.cpp:222-237, UpdateDirectionalLight, worldservice_1.cpp:4396). Its AmbientColor
    /// is untouched. It reads back the colour shown, as the ambient does.</summary>
    System.Numerics.Vector3 Ms2.Ui.Hud.IFieldLights.Sun
    {
        get { var c = DayNightShownSun(); return new(c.R, c.G, c.B); }
        set
        {
            sunColor = sunSpecular = new Color(value.X, value.Y, value.Z);
            serverSun = !DayNightOwnColour(sunColor, dayNightSun);   // the cycle leaves a set colour, takes the field's own back
            if (sunLight != null) sunLight.LightColor = sunColor;
            SetSunAndAmbient(lightScale);
        }
    }

    bool hasPhysXScene;
    /// <summary>The scene gravity set after the field was built (units/s^2), for the other players' controllers.</summary>
    public System.Action<float> SceneGravitySet;

    /// <summary>The field property of kind 1 (WorldService::SetGravity, worldservice_1.cpp:5268-5289): the field's MS2PhysXScene
    /// Gravity becomes (0, 0, z), which every controller's GetGravity(false) reads (gameobjectcontrollerphysxhelpers.cpp:393-405):
    /// the jump speed sqrt(2 * 2h * -g) and its apex (:314-319), the jump curve (:361) and the fall (:385-387). The PhysX to world
    /// scale is 100. No scene entity: nothing changes.
    /// SetGravity skips the entity holding model 0x7b4582d6 (MS2PhysXSceneForItem), so the worn chains' item scene keeps its
    /// gravity (<see cref="Ms2.Formats.Model.PhysXChainSim.ItemGravity"/>).
    /// STILL-OPEN: a zero or positive value makes the client's jump speed the square root of zero or less, so ours keeps the
    /// gravity it has for it (no main quest field sends one).</summary>
    bool Ms2.Ui.Hud.IFieldScene.SetGravity(float z)
    {
        if (!hasPhysXScene) return false;
        if (!(z < 0f)) return true;
        float g = z * 100f;
        if (player != null) player.Gravity = g;
        if (Vibrates != null) Vibrates.Gravity = g;
        World.FieldContents.Current?.UgcBalls?.WakeAll();   // WorldService::FUN_141bca630 (worldservice_1.cpp:856-864)
        SceneGravitySet?.Invoke(g);
        return true;
    }

    /// <summary>The ambient and directional lights' Dimmer, times the HDR light scale <paramref name="k"/>.</summary>
    void SetSunAndAmbient(float k)
    {
        lightScale = k;
        float ambient = baseAmbient * k, sunDim = baseSunDim * k;
        if (environment != null) environment.AmbientLightEnergy = ambient;
        if (sunLight != null) sunLight.LightEnergy = sunDim;
        Vector3 Rgb(Color c, float m) => new(c.R * m, c.G * m, c.B * m);
        Color amb = ambientColor, sun = sunColor, sunAmb = sunAmbient, spec = sunSpecular;
        if (dayNightOn)
        {
            SetFxLight(Rgb(amb, ambient), Rgb(sun, sunDim), Rgb(sunAmb, sunDim), Rgb(spec, sunDim));
            DayNightColours(ref amb, ref sun, ref sunAmb, ref spec);
            if (environment != null) environment.AmbientLightColor = amb;
            dayNightShownAmbient = amb; dayNightShownSun = sun;
        }
        RenderingServer.GlobalShaderParameterSet("ms2_ambient", Rgb(amb, ambient));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_color", Rgb(sun, sunDim));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_ambient", Rgb(sunAmb, sunDim));
        RenderingServer.GlobalShaderParameterSet("ms2_sun_specular", Rgb(spec, sunDim));
    }

    void BuildEnvironment(FieldMap map, string fieldName, bool hdrOn)
    {
        XDocument x = dayNightXBlock;   // read before the build when the option is on
        dayNightXBlock = null;
        if (x == null)
        {
            try { x = MapXBlock.Load(packs, fieldName); }
            catch (Exception ex) { GD.PushWarning("mapxblock: " + ex.Message); }
        }
        // The depth fog as the client's field entry applies it: CFieldDataCli::LoadXBlock's fog (FieldFog.Parse), then
        // ApplyEffect::ApplyFieldFog (@0x1409a49b0, applyeffect.cpp:497-514) passes IsFogEnabled to ApplyFieldFogRange and
        // SetFogRange (applyeffect.cpp:417-424, 586-622). IsFogEnabled (@0x14125e020, gameoptionstruct.cpp:2022-2028) is
        // false when the field's m_bFog is, so a mapxblock without a fog element has no depth fog; else the graphic option's
        // fog flag, true from its reset (gameoptionstruct.cpp:1921) and never loaded or changed, so on. The range and colour
        // are the field's, the constructor's 1000, 10000 and 0 when the block has none (fielddatacli.cpp:73).
        var ff = Ms2.Ui.FieldFog.Parse(x);
        bool fogOn = Ms2.Formats.Options.GraphicGates.IsFogEnabled(ff.Fog);
        // The range the shaders get: SetFogRange's depth and max fog value under the field camera, turned back into a near
        // and far by SCM_DEF_FOG_NEARFAR (CameraFrustum.ShaderFogRange): the block's own range when its far is above its near.
        var (fogNear, fogFar) = cameraPlanes.ShaderFogRange(ff.FogNear, ff.FogFar);
        Color fog = Unpacked(ff.FogColor);
        // The clear colour the background shows where nothing is drawn: black on every field (FieldFog.Clear,
        // CSceneStateGame::OnEnter scenestategame.cpp:1297, and the D3D9 Clear of the client's captures), behind its background
        // movie's picture. The fog colour is only the depth fog's.
        Color clear = Unpacked(Ms2.Ui.FieldFog.Clear(ff));

        loadedFog = ff;
        // mapxblock heightfog: colour, upper, lower, percentage (a standard height blend in field_lit)
        if (ff.HeightFog)
        {
            var hc = Unpacked(ff.HeightFogColor);
            RenderingServer.GlobalShaderParameterSet("ms2_hfog_color", hfogColorShown = new Vector3(hc.R, hc.G, hc.B));
        }
        SetHeightFog(Ms2.Ui.FieldFog.HeightFogGlobal(ff.HeightFog, ff.HeightFogUpper, ff.HeightFogLower, ff.HeightFogPercentage));

        float ambient = 0.8f, sunDim = 0.8f;
        ambientColor = Colors.White; sunColor = Colors.White; sunAmbient = Colors.Black; sunSpecular = Colors.White;
        var sunDir = new Vec3(0, 0, -1);
        bool sunCasts = this.sunCasts = SunCasts(map), sunBackfaces = false;
        foreach (var e in map.Entities)
        {
            if (e.ModelName.StartsWith("MS2AmbientLight"))
            {
                var c = e.Numbers("AmbientColor");
                if (c != null) ambientColor = new Color((float)c[0], (float)c[1], (float)c[2]);
                ambient = (float)e.Number("Dimmer", 1);
            }
            else if (e.ModelName.StartsWith("MS2DirectionalLight"))
            {
                var c = e.Numbers("DiffuseColor");
                if (c != null) sunColor = new Color((float)c[0], (float)c[1], (float)c[2]);
                var a = e.Numbers("AmbientColor");
                if (a != null) sunAmbient = new Color((float)a[0], (float)a[1], (float)a[2]);
                var sp = e.Numbers("SpecularColor");
                if (sp != null) sunSpecular = new Color((float)sp[0], (float)sp[1], (float)sp[2]);
                sunDim = (float)e.Number("Dimmer", 1);
                sunBackfaces = e.Bool("RenderBackfaces", false);
                sunDir = e.Transform.Apply(new Vec3(1, 0, 0)) - e.Transform.Apply(new Vec3(0, 0, 0));   // Gamebryo lights shine along +X
            }
        }

        // The client's depth fog for field_lit and character_lit (ms2_fog.gdshaderinc): the colour as its gamma value, and the
        // bias the camera distance, set each frame by UpdateCamera; a view without a target camera mode (the lobby) keeps the
        // CCameraMode default m_50 = 1200 (cameramode.cpp:284, :297). The environment fog below serves the other materials.
        fogSet = new Ms2.Formats.World.FogState(ff.FogNear, ff.FogFar, ff.FogColor);
        RenderingServer.GlobalShaderParameterSet("ms2_fog_color", fogColorShown = new Vector3(fog.R, fog.G, fog.B));
        fogParams = new Vector4(fogNear, fogFar, DefaultFogBias, fogOn ? 0f : 1f);
        RenderingServer.GlobalShaderParameterSet("ms2_fog", fogParams);
        // The colour buffer holds gamma values (field_lit.gdshader) and Godot turns an environment colour from sRGB to
        // linear, so the background and fog colours are passed through LinearToSrgb: Godot's value is the client's
        // gamma value, and the depth fog mixes in gamma space as the client's does.
        // Each light's Dimmer as it enters the world: times 1.1 unless HDR is on (HandleEntityEnterWorld @0x1414c08e0,
        // ms2lightservice.cpp:407-433; GraphicGates.LightDimmerScale). STILL-OPEN: the client tests the bloom step's active
        // flag as the light enters, and on the first field the lights may enter before ApplyEffect::Initialize turns that
        // step on; here the scale follows the switch as Initialize leaves it.
        baseAmbient = ambient; baseSunDim = sunDim;
        float k = Ms2.Formats.Options.GraphicGates.LightDimmerScale(hdrOn);
        ambient *= k; sunDim *= k;
        var env = environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = clear.LinearToSrgb(),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = ambientColor,
            AmbientLightEnergy = ambient,
            FogEnabled = fogOn,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogLightColor = fog.LinearToSrgb(),
            FogDepthBegin = fogNear,
            FogDepthEnd = fogFar,
            FogDensity = 1f,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
        };
        AddChild(new WorldEnvironment { Environment = env });
        mapXBlock = x;
        backdrop = FieldBackdrop.Add(this, env, packs, x, fieldData);
        // The field shader draws the sun itself (ms2_sun_*); from this light it reads only the shadow, which scales the
        // shader's own sun term (field_lit.gdshader light()), so the sun is counted once. Its shadow is the light's
        // CastShadows, forced off below the mapObject shadow level (MS2LightService::UpdateLightShadow, ms2lightservice.cpp:356-385)
        // The casters' faces follow the light entity's RenderBackfaces (ShadowGenerator mixin; the MS2DirectionalLight flat
        // default is False): MS2LightService::CreateQueuedLights (ms2lightservice.cpp:561) calls the SDK
        // LightService::UpdateShadowCaster (@0x14202b2b0, ecr/LightService.cpp:1072-1075), which passes it to
        // NiShadowGenerator::SetRenderBackfaces, overriding the generator constructor's true (NiShadowGenerator.cpp:56, 99).
        // NiShadowRenderClick hands it to NiDX9ShadowWriteShader (NiShadowRenderClick.cpp:32-33), which flips each draw
        // mode's cull only when it is set (NiDX9ShadowWriteShader.cpp:19-31, 56-67). ShadowReverseCullFace is that flip.
        // The follow camera's sun shadow is one map, not camera-fitted splits: HandleCameraFollowDirectionalLight
        // (@0x141509e60, ms2shadowclickgenerator.cpp:597-674) builds a fixed orthographic box (half size 2000, near 1,
        // far 25000) around the camera target, pushed 1500 along the view. It does not change with zoom. Godot's default
        // PSSM split fit follows the camera and dropped the player's and npcs' shadows near the feet when zoomed in, so the
        // sun uses one orthogonal map over the same 4000 range. STILL-OPEN: the box is camera-fitted, not target-centred
        // as in the client (its texel, 1.75 units, is near the client's 1.95, and the edge filter below is matched in units);
        // Godot exposes no custom directional shadow projection.
        // The edge filter: the light flat (MS2DirectionalLight_Outside_ preset, ms2directionallight.flat) sets ShadowTechnique
        // NiPCFShadowTechnique and SizeHint 2048 over the 4000 box, 1.95 units a texel. That technique's PCFShadowMap fragment
        // (NiShadowManager.cpp:180-202; StandardMaterialNodeLibraryFragments.xml:2049) is a 4x4 tap grid weighted
        // (1-frac, 1, 1, frac) per axis, a 3-texel box: a smooth linear ramp about 5.9 units wide, with no noise.
        // Godot's orthogonal map is not that map: it is the whole directional atlas (4096) fitted to the bounding sphere of the
        // camera's view slice, so its texel follows the camera's fov and aspect (1.75 units at fov 40, 16:9, the 4000 range),
        // and its soft filter samples a disk of ShadowBlur times the quality radius in texels. FitSunBlur sets the blur from
        // that texel so the disk is SunPcfRadius units, whatever the fov: the radius whose edge rises from 10% to 90% over the
        // client's 4.69 units across the sun's ground direction and 4.69 / |sun.y| along it (tests/SunShadowFootprintCheck.cs,
        // a standing player at Tria, HDR off: 2.6 units, blur 0.50 at fov 40; the former fixed blur 2/3, 3.5 units, rose over
        // 5.96 across and 6.97 along at Tria, 5.69 and 8.43 at Lith Harbor).
        // The filter quality is global (RenderingServer), so it is set once for every scene in project.godot
        // (rendering/lights_and_shadows/directional_shadow/soft_shadow_filter_quality = 4, Soft High), not here.
        var sun = sunLight = new DirectionalLight3D { LightColor = sunColor, LightEnergy = sunDim, ShadowEnabled = sunCasts && FieldShadows.MapObjects, DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal, DirectionalShadowMaxDistance = Ms2.Formats.Options.ViewDistanceOptions.ScaleShadowDistance(4000f, Settings.ViewDistance), ShadowReverseCullFace = sunBackfaces };
        AddChild(sun);
        FitSunBlur();
        var d = FieldBuilder.ToGodotPoint(sunDir).Normalized();
        sun.LookAtFromPosition(Vector3.Zero, d, Mathf.Abs(d.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
        SetSunAndAmbient(k);
        RenderingServer.GlobalShaderParameterSet("ms2_sun_dir", d);
        PrepareDayNight((string)x?.Root?.Element("clientProperty")?.Attribute("bgDay"), d, fog, clear,
            ff.HeightFog ? Unpacked(ff.HeightFogColor) : Colors.Black);
        // no shadow map: the field meshes light per vertex (field_lit.gdshader, NiStandardMaterial's PERVERTEXFORLIGHTS)
        RenderingServer.GlobalShaderParameterSet("ms2_sun_shadow", sun.ShadowEnabled ? 1f : 0f);
        // the ray traced shadow holds the static casters (the build gave the map no rows for them); the sun keeps its map for
        // the moving ones, and field_lit takes the darker of the two
        // the ambient occlusion shares the structure (its own pass, the same casters)
        bool sunPass = rtSunTraced && RtShadowGate.Active(true, true, sun.ShadowEnabled);
        bool aoPass = RtGate.AoActive(Settings.RtAo, true);   // the device was asked as the build began (rtCasters)
        if (rtCasters != null && rtBuilder?.World != null && (sunPass || aoPass))
        {
            var structure = RtStructure.ForField(rtCasters, rtBuilder.World, rtBuilder.BaseTexture);
            if (sunPass) { rtShadow = new RtSunShadow(structure, sun); AddChild(rtShadow); }
            if (aoPass) { rtAo = new RtAmbientOcclusion(structure); AddChild(rtAo); }
        }
        rtCasters = null;
        skySight = SkySight.Start(skyCasters, skyDecode);   // the night's sky visibility, baked on the workers; in once Poll finds it done
        skyCasters = null;
        skyDecode = null;
    }

    /// <summary>The field's sun casts a shadow map: the last MS2DirectionalLight's CastShadows (false with no sun).</summary>
    static bool SunCasts(FieldMap map)
    {
        bool casts = false;
        foreach (var e in map.Entities)
            if (e.ModelName.StartsWith("MS2DirectionalLight")) casts = e.Bool("CastShadows", true);
        return casts;
    }

    void SpawnPlayer(ModelBuilder builder, FieldMap map)
    {
        var (visual, anim, md, bodyDir) = Look.PlayerLook.Build(builder, packs, enchantGlow: true);
        if ((Net.LiveSession.Active ? Net.LiveSession.Instance.OwnLook() : Look.PlayerLook.OfflineWorn) is { Count: > 0 } worn)
        {
            // the tooltip's compare reads them; a field change with the same look finds them read and queues nothing
            var items = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Items;
            foreach (var e in worn)
                if (!items.HasLoaded(e.Id))
                {
                    _ = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).PrefetchItems(worn.Select(w => w.Id).ToArray());
                    break;
                }
        }

        player = Player.Create(visual, anim, FaceGrids);
        var own = player;
        Look.PlayerLook.SetWindStill(visual, () => own.State == Player.MoveState.Crawl);   // the cape wind skips a crawler (GetCurStateId 3)
        // the other players' bodies draw the local player's shader forms in their BAKED_SKIN form once on the bake
        // (RemoteBakes): marked here, compiled with the load (WarmInstanceForms), not in the first body's move onto it
        if (Settings.BakedRemoteAnimation) AnimBake.WantForms(visual);
        player.Gender = bodyDir == "male" ? 0 : 1;
        player.RootName = md.RootName;
        player.Weapons = Net.EquipApplier.RigOf(visual);
        player.DyeCycles = Net.EquipApplier.DyeCyclesOf(visual);
        player.SetFace(Look.FaceTexture.For(visual, builder, packs, player.Gender));
        BlobShadow.Load(packs);
        // the player's CObjectShadow, of the myPC row (MyPC::vfunc_49, mypc.cpp:2879-2887)
        FieldShadows.Character(player, visual, Ms2.Formats.Options.GraphicOptionTable.MyPC, 100f, 3f);
        player.Anims = Movement.ActionAnims.Load(packs, builder, md, anim, bodyDir);
        // the idle bore's sequences, read and sampled on the worker (ActionAnims.PrefetchAct): its first play builds the clip
        // from the samples instead of reading its kf in that frame of play
        player.Anims.PrefetchAct(Movement.ActionAnims.Act.Bore);
        // and their text keys (the emo_ key of Bore_A plays an emotion effect with a voice), read on the worker after the
        // prefetch: the load lists their effects for the own preload before the own sounds are queued (ListOwnBoreEffects)
        ownBoreKeys = player.Anims.ActTextKeys(Movement.ActionAnims.Act.Bore);
        if (System.Array.IndexOf(TestHooks.Args(), Flag.BATTLE) >= 0 || Net.LiveSession.Instance?.SelfInBattle == true)
            player.SetBattleStance(true);
        player.Climbs = Movement.Climbables.From(map);
        player.Cubes = Movement.CubeGrid.From(map);
        foreach (var (e, shown) in Triggers.CubesShown()) TriggerCubeVisible(e, shown);   // the trigger packets before the build
        player.Cubes.Cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        player.Cubes.Cells.ItemDataOf = Net.LiveSession.ItemDataOf;
        Movement.MoveConfig.LoadConstants(packs);
        player.Gravity = Movement.MoveConfig.FieldGravity(map);
        Look.ChainSwing.SceneGravity = PhysXChainSim.ItemGravity(map);   // the worn PhysX chains fall in the item scene
        hasPhysXScene = map.OfModel("MS2PhysXScene").Any();
        var sp = map.Entities.FirstOrDefault(e => e.ModelName == "SpawnPointPC")
              ?? map.Entities.FirstOrDefault(e => e.ModelName.StartsWith("SpawnPointPC"));
        var pos = sp?.Position ?? new Vec3(0, 0, 0);
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == Flag.SPAWN)   // x,y,z in field units, for looking at a given spot
            {
                var v = args[i + 1].Split(',');
                pos = new Vec3(double.Parse(v[0], CultureInfo.InvariantCulture), double.Parse(v[1], CultureInfo.InvariantCulture), double.Parse(v[2], CultureInfo.InvariantCulture));
            }
        // --effect-light <effect xml>: starts the light parts of that effect at the spawn spot, for a before/after look at an effect light
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == Flag.EFFECT_LIGHT)
                foreach (var part in new EffectTable(packs).Get(args[i + 1]) ?? new List<EffectPart>())
                    if (part.Light != null)
                        GD.Print("MS2Godot effect light " + (FieldLights.Start(part.Light, new Vec3(pos.X + part.Translate[0], pos.Y + part.Translate[1], pos.Z + part.Translate[2])) != null ? "started" : "not started"));
        player.SpawnPoint = FieldBuilder.ToGodotPoint(pos) + new Vector3(0, 5, 0);
        // WorldService's world box: reset inverted (worldservice_1.cpp:10125-10126), then grown by every MS2Bounding entity's
        // position (worldservice_1.cpp:10394-10405); a field without one keeps the inverted box
        var bounds = map.Entities.Where(e => e.ModelName == "MS2Bounding" || e.HasMixin("MS2Bounding")).Select(e => e.Position).ToList();
        player.BoundsMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        player.BoundsMax = new Vector3(-float.MaxValue, -float.MaxValue, -float.MaxValue);
        foreach (var b in bounds)
        {
            player.BoundsMin = player.BoundsMin.Min(new Vector3((float)b.X, (float)b.Y, (float)b.Z));
            player.BoundsMax = player.BoundsMax.Max(new Vector3((float)b.X, (float)b.Y, (float)b.Z));
        }
        // the server's bounding prism (kms2525 MapEntityMapper.cs:162-174, MapEntityStorage.cs:105-113): the first two
        // MS2Bounding entities in the xblock's order span x/y; base = the lower z, height = the z distance; a third is ignored
        if (bounds.Count >= 2)
        {
            Vec3 a = bounds[0], b = bounds[1];
            player.PrismMin = new Vector3((float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y), (float)Math.Min(a.Z, b.Z));
            player.PrismMax = new Vector3((float)Math.Max(a.X, b.X), (float)Math.Max(a.Y, b.Y), (float)Math.Min(a.Z, b.Z) + (float)Math.Abs(b.Z - a.Z));
        }
        AddChild(player);
        player.GlobalPosition = player.SpawnPoint;
        // spawn facing: the model's forward is MS2 -Y, turned by the spawn point's Z rotation
        double yaw = (sp?.RotationDeg.Z ?? 0) * Math.PI / 180;
        var face = FieldBuilder.ToGodotPoint(new Vec3(Math.Sin(yaw), -Math.Cos(yaw), 0));
        player.Face(face);
        GD.Print($"spawn {sp?.Name} ms2 {pos} -> godot {player.SpawnPoint}");
    }

    Movement.MouseMove mouseMove;
    World.RegionSkills effectService;   // the field's CEffectService, for the click mark (CMouseController::SpawnClickEffect)

    /// <summary>CMouseController::HasMode (@0x140ad21b0): click-to-move is on, so the camera option's mouse-mode fov step
    /// applies (GetCameraFovStep @0x14125b6e0).</summary>
    public bool MouseMode => mouseMove != null && IsInstanceValid(mouseMove);

    /// <summary>CMouseController::HasMove (@0x140ad21f0, unit_140ad1860_mousecontroller.cpp:433-437): the click-to-move
    /// has a move (m_vMove is not zero).</summary>
    public bool MouseMoving => MouseMode && mouseMove.Moving;

    /// <summary>Whether a click there picks an npc, a portal or an object; false with the keyboard control.</summary>
    public bool MousePicksAt(Vector2 at) => MouseMode && mouseMove.PicksAt(at);

    /// <summary>A finger's drag on the free field, in pixels (the touch controls, not in the client). In the free camera and the
    /// photo mode it is the mouse's move. In the follow camera it turns the view round the player and, when the drag is mostly
    /// up or down, tilts it; the original follow camera has a fixed yaw, so the option for it can be off. The cameras a field,
    /// a trigger or the house sets stay as they are.</summary>
    public void TouchLook(float dx, float dy, float screenWidth)
    {
        int pct = Settings.CameraMouseSensitivity;
        if (freeCameraOn || freeCameraPending || photoModeOn || photoModePending)
        {
            freeMouseX += Ms2.Formats.Options.CameraSensitivity.MouseDelta(dx, pct, false);
            freeMouseY += Ms2.Formats.Options.CameraSensitivity.MouseDelta(dy, pct, Settings.CameraMouseInvertY);
            return;
        }
        if (!TouchLookFree || screenWidth <= 0f) return;
        float k = Mathf.Pi / screenWidth;
        camYaw -= Ms2.Formats.Options.CameraSensitivity.MouseDelta(dx, pct, false) * k;
        if (Mathf.Abs(dy) <= Mathf.Abs(dx)) return;
        float pitch = zoom.Pitch ?? zoom.PitchOf(zoom.Distance);
        zoom.Pitch = Mathf.Clamp(pitch + Ms2.Formats.Options.CameraSensitivity.MouseDelta(dy, pct, Settings.CameraMouseInvertY) * k, 0.15f, 1.57f);
    }

    /// <summary>Back to the field's own camera direction and tilt: the option that lets a finger turn it went off.</summary>
    public void TouchLookBack()
    {
        camYaw = 0f;
        zoom.Pitch = null;
    }

    /// <summary>The follow camera is on, so a finger may turn it.</summary>
    public bool TouchLookFree => CameraModeType == World.TriggerCamera.Target && !homeCameraOn && homeCameraPending == null;

    /// <summary>CMouseController::SetEnabled (@0x140ad20f0, unit_140ad1860_mousecontroller.cpp:409-421; called from
    /// gameoptionstruct.cpp:1321-1328): toggles click-to-move on the active field, then puts the fov of the new mode's
    /// fov step on the camera when it differs (FUN_141bcfc50, FUN_140ad4b40, FUN_140ad4ff0).</summary>
    public void SetMouseControl(bool enabled)
    {
        if (player == null || camera == null) return;
        if (enabled)
        {
            if (mouseMove != null && IsInstanceValid(mouseMove)) return;
            AddChild(mouseMove = new Movement.MouseMove(player, camera) { Name = "MouseMove", Effects = effectService });
        }
        else if (mouseMove != null && IsInstanceValid(mouseMove))
        {
            player.MouseInput = Vector2.Zero;
            mouseMove.QueueFree();
            mouseMove = null;
        }
        float baseFov = Ms2.Formats.Options.CameraOptions.FieldFov(fieldData, GameOptions.Current.CameraOption, MouseMode);
        float fov = Ms2.Formats.Options.CameraOptions.ApplyExtraFov(baseFov, Settings.CameraFovOffset);
        if (CurrentModeFov != fov) SetCurrentModeFov(fov, baseFov);
    }

    /// <summary>For the perf gate: turns the camera round the player by <paramref name="radians"/>.</summary>
    internal void TurnCamera(float radians) => camYaw += radians;

    /// <summary>The effect entities shown up to a distance only.</summary>
    public World.FieldClip Clip { get; private set; }

    /// <summary>Puts the field's effect entities with a ClippingDistance under the distance rule: their effects, attached
    /// effects, particle systems and animated props.</summary>
    void AddClip(FieldBuilder fb, World.FieldProps props, Dictionary<FieldEntity, Node3D> effects, Dictionary<FieldEntity, List<Node3D>> attached,
        Dictionary<FieldEntity, Node3D> particles)
    {
        var clip = new World.FieldClip(props, () => camera, () => CurrentModeFov, () => player?.MoveStateId ?? 0);
        var drawn = new List<Node3D>();
        void Add(FieldEntity e, bool prop)
        {
            drawn.Clear();
            if (effects.TryGetValue(e, out var fx)) drawn.Add(fx);
            if (attached.TryGetValue(e, out var list)) drawn.AddRange(list);
            if (particles.TryGetValue(e, out var ps)) drawn.Add(ps);
            clip.Add(e, drawn, prop);
        }
        foreach (var e in effects.Keys) Add(e, false);
        foreach (var e in fb.DrawnElsewhere) if (e.ClippingDistance > 0) Add(e, true);
        Clip = clip;
        AddChild(clip);
        if (clip.Count > 0) GD.Print($"field effects shown up to a distance: {clip.Count}");
    }

    /// <summary>CameraMgr::FUN_140ad4b40: the current mode's fov (m_setting.m_0): the local, boss target or look-center mode's, or the lock, fly-by or
    /// action mode's while it runs.</summary>
    float CurrentModeFov => TriggerCamera switch
    {
        { Local: { } local } => local.Fov,
        { Boss: { } boss } => boss.Setting.Fov,
        { LookCenterMode: { } lookCenter } => lookCenter.Setting.Fov,
        { RunsModeSetting: true } tc => tc.Current.Fov,
        _ => modeFov,
    };

    /// <summary>FUN_140ad4ff0 (@0x140ad4ff0, unit_140ad1860_mousecontroller.cpp:1104-1112): the current mode's vfunc_11.
    /// The follow mode keeps it as its fov and the camera takes it while that mode places the camera (CCameraMode
    /// m_pOwner->FUN_140947940, cameramode.cpp:157-164). A running local, lock, fly-by or action mode takes it instead
    /// (TriggerCamera.SetActiveFov), and the camera shows it on that mode's next frame.
    /// Deviation: the client leaves the follow mode's fov as it was, so after such a mode the old mouse-mode fov comes back
    /// until the next option save; here the follow mode keeps the new one too.</summary>
    void SetCurrentModeFov(float fov, float unoffsetFov)
    {
        // the local, boss target and look-center modes' vfunc_11 is CTargetCameraMode's (m_ac with the toggle on); the lock, fly-by and action modes' is not
        if (TriggerCamera is { } tc && !tc.SetTargetModeFov(Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, fov)) && tc.RunsModeSetting) tc.SetActiveFov(fov);
        SetFollowFov(fov, unoffsetFov);
    }

    // CTargetCameraMode::vfunc_11 (@0x14183ba70, targetcameramode.cpp:402-408) on the follow mode: m_setting.m_0, and the
    // camera's fov while this mode places it; m_ac (40) in place of the given fov while the changeCameraAngle toggle is on
    // (CameraMgr::FUN_140af01d0, camera.cpp:1440-1445). The home mode's vfunc_11 (homecameramode.cpp:355-360) does the same
    // with m_a4 (40), and the home mode shows this fov here.
    void SetFollowFov(float fov, float unoffsetFov)
    {
        fov = Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, fov);
        baseModeFov = Ms2.Ui.CameraAngleToggle.ModeFov(cameraAngleOn, unoffsetFov);
        modeFov = fov;
        if (camera == null || triggerCameraShown) return;
        camera.Fov = fov;
        RasterOrigin();
    }

    /// <summary>CameraMgr m_240, the changeCameraAngle toggle (<see cref="Ms2.Ui.CameraAngleToggle"/>): CameraMgr is one for the
    /// session and the field leave (FUN_140aead90) does not clear it, so it is static here.</summary>
    static bool cameraAngleOn;

    /// <summary>The changeCameraAngle toggle is on (CameraMgr::FUN_140af01d0).</summary>
    public static bool CameraAngleOn => cameraAngleOn;

    /// <summary>
    /// UISceneGame::vfunc_13's changeCameraAngle key (uiscenegame.cpp:1455-1461): with the field camera set up, CameraMgr::
    /// FUN_140aefa70 (camera.cpp:1241-1248) flips m_240 when the follow mode is current, then runs its vfunc_33
    /// (targetcameramode.cpp:473-494): vfunc_16 sets the farthest distance (the option's m_23c; with the toggle on m_b0, which
    /// the client never writes: ours keeps the option's, see <see cref="Ms2.Ui.CameraAngleToggle"/>), vfunc_11 the fov (the fov step's,
    /// or m_ac 40), vfunc_12 the field's yaw (plus m_a8, 0) and vfunc_10 the re-target (m_f0 = 0, SetTarget(target, 1)).
    /// </summary>
    public void ChangeCameraAngle()
    {
        if (!Ms2.Ui.CameraAngleToggle.Flips(camera != null && player != null, true, CameraModeType)) return;
        cameraAngleOn = !cameraAngleOn;
        float baseFov = Ms2.Formats.Options.CameraOptions.FieldFov(fieldData, GameOptions.Current.CameraOption, MouseMode);
        SetFollowFov(Ms2.Formats.Options.CameraOptions.ApplyExtraFov(baseFov, Settings.CameraFovOffset), baseFov);
        ((World.ILocalCameraFollow)this).Retarget(null);
    }

    /// <summary>
    /// CGameOptionCamera::vfunc_10 (@0x141248f10, gameoption.cpp:501-535), the camera option page's save: where the field's
    /// &lt;ui applyCameraOption&gt; is not 0 (fielddatacli.cpp:234; 1 with no field) the fov of the option's fov step goes
    /// to the current mode (FUN_140ad4ff0), the loose constants times the camera speed step to the current mode and the
    /// follow mode (CameraMgr::FUN_140aeb880 and vfunc_29), and a running local mode takes the fov as its setup's
    /// (FUN_140d4fa10); the follow mode takes the fov (vfunc_11). Background transparency follows the option either way
    /// (BGTransparencyMgr::SetUserFlags, gameoption.cpp:534).
    /// </summary>
    public void ApplyCameraOption(Ms2.Formats.Options.GameOption.Camera option)
    {
        if (fieldData?.ApplyCameraOption ?? true)
        {
            float baseFov = Ms2.Formats.Options.CameraOptions.FieldFov(fieldData, option, MouseMode);
            float fov = Ms2.Formats.Options.CameraOptions.ApplyExtraFov(baseFov, Settings.CameraFovOffset);
            float scale = Ms2.Formats.Options.CameraOptions.LooseScale(option);
            SetLoose(scale);
            if (TriggerCamera is { } tc)
            {
                tc.ApplyOption(fov, looseFinal, looseNow, looseUpdate);
                if (cameraAngleOn) tc.SetTargetModeFov(Ms2.Ui.CameraAngleToggle.Fov);   // its vfunc_11 part takes m_ac
            }
            SetFollowFov(fov, baseFov);
        }
        Fade?.SetUserFlags(Ms2.Formats.Options.CameraOptions.TransparencyUserFlags(option));
        Net.CameraShakes.Effects.Strength = Ms2.Formats.Options.CameraOptions.VibrateScale(option.VibrateEffect, Settings.CameraShakeStrength);
    }

    /// <summary>Applies Experimental camera FOV offset and max zoom-out range live on the active field.</summary>
    public void ApplyExperimentalCamera()
    {
        float zoomScale = Settings.CameraZoomMax / 100f;
        bool rangeChanged = zoom.ZoomOutScale != zoomScale;
        zoom.ZoomOutScale = zoomScale;
        homeCamera.ZoomOutScale = zoomScale;
        float maxAllowed = (zoomScale > 1f ? zoom.MaxZoom * zoomScale : zoom.MaxZoom) + zoom.ExtraDistance;
        // only a smaller range cuts the zoom: with the range unchanged, a camera beyond it is gliding back (CameraPull)
        if (rangeChanged && zoom.Distance > maxAllowed) zoom.SetView(maxAllowed, zoom.Pitch);
        if (homeCameraOn) homeCamera.ClampDistance();
        ApplyCameraOption(GameOptions.Current.CameraOption);
    }

    /// <summary>Applies Experimental view distance live to the active field's sun shadow range.</summary>
    public void ApplyViewDistance()
    {
        if (sunLight != null && IsInstanceValid(sunLight))
        {
            sunLight.DirectionalShadowMaxDistance = Ms2.Formats.Options.ViewDistanceOptions.ScaleShadowDistance(4000f, Settings.ViewDistance);
            rtShadow?.SetFar(sunLight.DirectionalShadowMaxDistance);
            RefitSunBlur();
        }
    }

    /// <summary>Forces FitSunBlur to recompute blur scaling for the current sun shadow state.</summary>
    internal void RefitSunBlur()
    {
        sunFitFov = -1f;
        FitSunBlur();
    }

    bool sunCasts, hasRtCasters;
    List<MultiMeshInstance3D> staticShadowNodes;
    List<FieldBuilder.DeferredShadowGroup> deferredShadowGroups;
    World.FieldProps fieldProps;
    LampShadows lampShadows;

    /// <summary>Whether the field's directional sun light currently casts shadows (tests).</summary>
    public bool SunShadowEnabled => sunLight != null && IsInstanceValid(sunLight) && sunLight.ShadowEnabled;

    /// <summary>Number of visible static shadow-caster MultiMesh cells in the field (tests).</summary>
    public int VisibleStaticShadowCasters
    {
        get
        {
            if (staticShadowNodes == null) return 0;
            int n = 0;
            for (int i = 0; i < staticShadowNodes.Count; i++)
                if (IsInstanceValid(staticShadowNodes[i]) && staticShadowNodes[i].Visible) n++;
            return n;
        }
    }

    /// <summary>Number of map copies the visible static shadow-caster cells draw (tests): cells built late, by a level change after
    /// a load without shadows, may split one place's copies over two cells, never their number.</summary>
    public int VisibleStaticShadowCopies
    {
        get
        {
            if (staticShadowNodes == null) return 0;
            int n = 0;
            for (int i = 0; i < staticShadowNodes.Count; i++)
                if (IsInstanceValid(staticShadowNodes[i]) && staticShadowNodes[i].Visible) n += staticShadowNodes[i].Multimesh?.InstanceCount ?? 0;
            return n;
        }
    }

    /// <summary>
    /// Applies a graphics shadow-level change live on the active field without a field change (CMainSystem::ApplyFrameLimit
    /// @0x141474450 -> SetFrameLimit @0x141610410 -> FUN_141610490 @0x141610490): updates FieldShadows.Level, character/NPC/mount
    /// simple blob shadows and real casters, static map shadow cells (building deferred cells once if the field loaded with
    /// shadows off), animated props, placed cubes, sun shadow state, RT sun shadow pass and lamp shadows. Returns the elapsed
    /// milliseconds of the apply (including any one-time deferred caster build).
    /// </summary>
    public double ApplyShadowLevel(int shadowLevel)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (!FieldShadows.ApplyLevel(packs, shadowLevel)) return sw.Elapsed.TotalMilliseconds;
        bool mapObjects = FieldShadows.MapObjects;
        int built = 0;
        if (mapObjects && deferredShadowGroups is { Count: > 0 } && staticShadowNodes != null)
            built = FieldBuilder.BuildDeferredShadowCells(deferredShadowGroups, staticShadowNodes);
        if (staticShadowNodes != null)
            for (int i = 0; i < staticShadowNodes.Count; i++)
                if (IsInstanceValid(staticShadowNodes[i])) staticShadowNodes[i].Visible = mapObjects;
        fieldProps?.ApplyShadowLevel(mapObjects);
        PlacedCubes?.ApplyShadowLevel(mapObjects);
        Fade?.CastersChanged();
        bool wantSunShadow = sunCasts && mapObjects;
        if (PathTraced)
        {
            pt?.SetRasterSunShadow(wantSunShadow);
        }
        else if (sunLight != null && IsInstanceValid(sunLight))
        {
            sunLight.ShadowEnabled = wantSunShadow;
            RenderingServer.GlobalShaderParameterSet("ms2_sun_shadow", wantSunShadow ? 1f : 0f);
            if (wantSunShadow) RefitSunBlur();
        }
        rtShadow?.SetEnabled(wantSunShadow);
        if (mapObjects && lampGrid != null && !hasRtCasters && Settings.LampShadows > 0 && lampShadows == null)
            AddChild(lampShadows = new LampShadows(this, lampGrid, Settings.LampShadows) { Name = "LampShadows" });
        else if (!mapObjects && lampShadows != null)
        {
            if (IsInstanceValid(lampShadows)) { RemoveChild(lampShadows); lampShadows.QueueFree(); }
            lampShadows = null;
        }
        double ms = sw.Elapsed.TotalMilliseconds;
        if (built > 0) GD.Print($"options: shadow level {FieldShadows.Level} built {built} deferred static casters in {ms:F1} ms");
        return ms;
    }

    /// <summary>The follow camera's loose for the camera option's speed scale (m_n04 / 100): CameraFinalLoose,
    /// CameraCurrentLoose and CameraUpdateLoose times it as m_9c, m_a0 and m_a4 (CTargetCameraMode::vfunc_29,
    /// targetcameramode.cpp:676-681), as the field load (CameraMgr::FUN_140aec4c0, camera.cpp:1838-1842) and the option
    /// page's save (gameoption.cpp:513-517) set them.</summary>
    void SetLoose(float scale)
    {
        looseScale = scale;
        looseFinal = looseFinalConst * scale;
        looseNow = looseNowConst * scale;
        looseUpdate = looseUpdateConst * scale;
    }

    /// <summary>
    /// Command line movement options, all off by default as in the client: --mouse-move (interface/EnableMouseControl),
    /// --gamepad (gamepad/bGamePadUse), --ride RIDING_ID (get on a mount, as a RideOnAction would).
    /// </summary>
    void AttachMovementOptions(ModelBuilder builder)
    {
        bool enableMouse = GameOptions.MouseControl.Value;
        var args = TestHooks.Args();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == Flag.MOUSE_MOVE) enableMouse = true;
            if (args[i] == Flag.GAMEPAD) Movement.MoveInput.GamePad = true;
            if (args[i] == Flag.RIDE && i + 1 < args.Length && int.TryParse(args[i + 1], out int ride))
            {
                try { player.RideOn(Mount.Load(packs, builder, ride)); GD.Print($"riding {ride}"); }
                catch (Exception ex) { GD.PushWarning($"ride {ride}: {ex.Message}"); }
            }
        }
        if (enableMouse) SetMouseControl(true);
    }

    /// <summary>The cull mask bit of a camera that draws the client's depth and height fog (ms2_fog.gdshaderinc FOG_LAYER):
    /// a layer no instance uses, so it only marks the camera; the UI character views leave it out.</summary>
    public const uint FogLayer = 1u << 20;
    /// <summary>The field camera's cull mask: every render layer but the glow, outline and shimmer layers, the fog bit and the
    /// shimmer meshes' visibility bit (ShimmerPass.Watch).</summary>
    public const uint MainCullMask = (GlowPass.MainMask & ~OutlinePass.Bit & ~ShimmerLayer) | FogLayer | ShimmerPass.WatchBit;
    /// <summary>The render layer of the shimmer meshes (ModelData.TaggedShimmer). The client draws them only in its shimmer pass
    /// (click 6, MS2ShimmerSortProcessor) and never in the main list (ms2renderlistprocessor.cpp:198, :693): the field camera
    /// leaves this layer out and only ShimmerPass draws it, while the option is on (<see cref="ApplyShimmer"/>).</summary>
    public const uint ShimmerLayer = 1u << 18;
    static readonly StringName ShimmerParam = "ms2_shimmer", ShimmerPlayerParam = "ms2_shimmer_player";
    // FastShimmerRadius / FastShimmerHeight (the constants table; these are its values in both data sets) and the field's mode
    float shimmerRadius = 600f, shimmerHeight = 450f;
    // BossShimmerScaleUpActiveDistance / BossShimmerScaleUpSize (constant defaults, unit_1402ab440_constantsblocks.cpp:1493-1494)
    float bossShimmerDistance = 5000f, bossShimmerSize = 3f;
    int shimmerMode = 1;
    Vector3 shimmerPlayerShown;
    bool shimmerOn;   // the shimmer option (ApplyShimmer)
    /// <summary>The ms2_shimmer global this field set: its fastshimmer mode, FastShimmerRadius, FastShimmerHeight.</summary>
    public Vector4 ShimmerShown { get => shimmerShown; private set { shimmerShown = value; ShimmerPass.NearTest = value.X == 1; } }
    Vector4 shimmerShown;
    /// <summary>The ms2_shimmer global for fastshimmer <paramref name="mode"/>: mode 1 with no local player
    /// (<paramref name="player"/> false) is mode 2, since MS2ShimmerSortProcessor applies the radius test only with an actor
    /// (unit_14150c5e0.cpp:106).</summary>
    public static Vector4 ShimmerGlobal(int mode, float radius, float height, bool player) =>
        new(mode == 1 && !player ? 2 : mode, radius, height, 0);

    /// <summary>The near box's scale (FUN_14150cce0, the DAT_1439f8010 that MS2ShimmerSortProcessor multiplies FastShimmerRadius and
    /// FastShimmerHeight by, unit_14150c5e0.cpp:112-115): the world service's update sets 1, then <paramref name="size"/>
    /// (BossShimmerScaleUpSize) while a live boss is within <paramref name="distance"/> (BossShimmerScaleUpActiveDistance) of
    /// the local player across (worldservice_1.cpp:9800-9813).</summary>
    public static float ShimmerScale(Vector3 player, float distance, float size) =>
        ShimmerPass.BossNear(player, distance) ? size : 1f;

    /// <summary>BossShimmerScaleUpActiveDistance and BossShimmerScaleUpSize as this field read them.</summary>
    public (float Distance, float Size) ShimmerBossScale => (bossShimmerDistance, bossShimmerSize);

    /// <summary>SetShimmer @0x14125e3b0 (gameoptionstruct.cpp:2093-2109) on the running field: on, the shimmer click 6 runs (the
    /// shimmer meshes bend the scene behind them); off, the click and the HeatShimmer step stop and the meshes are not drawn.</summary>
    public void ApplyShimmer(Ms2.Formats.Options.GameOption.Graphic g)
    {
        if (camera == null) return;
        shimmerOn = g.DisplayShimmer;
        if (shimmer != null) shimmer.Enabled = shimmerOn && hdrOn;
    }
    /// <summary>CCameraMode's distance before any mode sets it (cameramode.cpp:284, :297), the fog bias of a view without one.</summary>
    const float DefaultFogBias = 1200f;

    /// <summary>CameraMgr::Update (camera.cpp:828-829): the fog bias is the camera mode's distance (m_50) every frame.</summary>
    void SetFogBias(float bias)
    {
        if (fogParams.Z == bias) return;
        fogParams.Z = bias;
        RenderingServer.GlobalShaderParameterSet("ms2_fog", fogParams);
    }
    Vector4 fogParams;   // ms2_fog: the shaders' near and far (CameraFrustum.ShaderFogRange), bias, off (1: SetFogRange(false, ...))
    CameraFrustum cameraPlanes = CameraFrustum.GameplayDefault;   // the field camera's planes, which the fog range is rebuilt under
    Vector3 fogColorShown, hfogShown, hfogColorShown;   // the other fog globals as last set (the game cannot read them back)

    /// <summary>The fog globals as last set, for the live checks: the shaders' near, far and off of ms2_fog (its bias follows the camera), its
    /// colour, ms2_hfog and its colour.</summary>
    public string FogShown => $"{fogParams.X},{fogParams.Y},{fogParams.W} {fogColorShown} {hfogShown} {hfogColorShown}";

    /// <summary>The fog this field's load applied, for the telescope's skip to put back (CInteractTelescopeObject::OnCutSceneSkip
    /// sets the field's CFieldDataCli fog again, interactobject.cpp:1016-1022): the mapxblock's fog as LoadXBlock reads it, so
    /// the skip shows what the load showed (a block without a fog element has its depth fog off).</summary>
    public Ms2.Ui.FieldFog LoadedFog => loadedFog ?? new Ms2.Ui.FieldFog();
    Ms2.Ui.FieldFog loadedFog;
    /// <summary>A 0xAARRGGBB colour's rgb (the gamma value, as the mapxblock's).</summary>
    static Color Unpacked(uint color) => new(((color >> 16) & 0xff) / 255f, ((color >> 8) & 0xff) / 255f, (color & 0xff) / 255f);

    /// <summary>ApplyEffect::SetFogRange (@0x1409a4450, applyeffect.cpp:586-622): the depth fog on or off (NiFogProperty
    /// SetFog), its near and far, and its colour (0xAARRGGBB; the rgb is the gamma value, as the mapxblock's). The field_lit
    /// family's fog (ms2_fog, its w the off switch) and the environment fog of the other materials both follow, with the
    /// range the shaders get under the field camera (CameraFrustum.ShaderFogRange).</summary>
    public void SetFogRange(bool on, float near, float far, uint color)
    {
        // the day and night cycle leaves a fog the server or a trigger sets, and takes the field's own back (the telescope's skip)
        fogSet = new Ms2.Formats.World.FogState(near, far, color);
        serverFog = loadedFog is not { } own || on != own.Fog || near != own.FogNear || far != own.FogFar || color != own.FogColor;
        var c = Unpacked(color);
        (near, far) = cameraPlanes.ShaderFogRange(near, far);
        RenderingServer.GlobalShaderParameterSet(FogColourName, fogColorShown = new Vector3(c.R, c.G, c.B));
        fogParams = new Vector4(near, far, fogParams.Z, on ? 0f : 1f);
        RenderingServer.GlobalShaderParameterSet(FogRangeName, fogParams);
        if (environment != null)
        {
            environment.FogEnabled = on && pt == null;   // the traced picture draws the fog itself (PtEncode), from fogParams
            environment.FogLightColor = c.LinearToSrgb();
            environment.FogDepthBegin = near;
            environment.FogDepthEnd = far;
        }
        if (dayNightOn && !serverFog) ApplyDayNight(dayNightState);
    }

    static readonly StringName FogRangeName = "ms2_fog";
    Ms2.Formats.World.FogState fogSet;   // the depth fog as last set, before the shaders' range (ApplyEffect's m_fFogNear, m_fFogFar, m_uiFogColor)

    /// <summary>ApplyEffect::GetFog (applyeffect.cpp:304-309): the depth fog a fog effect starts from. While the day and night cycle
    /// colours the field's own fog it is that colour, so the effect starts from what is seen.</summary>
    public Ms2.Formats.World.FogState FogNow => !dayNightOn || serverFog ? fogSet : fogSet with
    {
        Color = Ms2.Formats.World.FogState.Rgb(Mathf.RoundToInt(fogColorShown.X * 255f), Mathf.RoundToInt(fogColorShown.Y * 255f), Mathf.RoundToInt(fogColorShown.Z * 255f)),
    };

    /// <summary>A fog effect's SetFogRange (fogeffectparam.cpp:148-151, :158-170): on only where the field has a fog of its own
    /// (IsFogEnabled), so on a map without one the effect is not seen. A fog that is already set is left alone.</summary>
    void ShowEffectFog(Ms2.Formats.World.FogState s)
    {
        bool on = Ms2.Formats.Options.GraphicGates.IsFogEnabled(LoadedFog.Fog);
        if (s != fogSet || on != (fogParams.W == 0f)) SetFogRange(on, s.Near, s.Far, s.Color);
    }

    /// <summary>ApplyEffect::ApplyFieldFog (@0x1409a49b0, applyeffect.cpp:497-514): the field's own depth fog and height fog again.</summary>
    public void ApplyFieldFog()
    {
        var f = LoadedFog;
        SetFogRange(Ms2.Formats.Options.GraphicGates.IsFogEnabled(f.Fog), f.FogNear, f.FogFar, f.FogColor);
        SetFogEffect(f.HeightFog, f.HeightFogColor, f.HeightFogUpper, f.HeightFogLower, f.HeightFogPercentage);
    }

    /// <summary>ApplyEffect::SetFogEffect (@0x1409a46a0, applyeffect.cpp:625): the height fog's colour, upper and lower heights
    /// and percentage, as the load sets ms2_hfog (<see cref="Ms2.Ui.FieldFog.HeightFogGlobal"/>); off clears density to 0
    /// (matching CalculateHeightFog's upper=-10000 disable for all geometry above -10000, verified across all KMS/GMS2 maps
    /// by TelescopeTests).</summary>
    public void SetFogEffect(bool on, uint color, float upper, float lower, float percentage)
    {
        serverHeightFog = loadedFog is not { } own || on != own.HeightFog || color != own.HeightFogColor || upper != own.HeightFogUpper
            || lower != own.HeightFogLower || percentage != own.HeightFogPercentage;
        if (on)
            RenderingServer.GlobalShaderParameterSet("ms2_hfog_color",
                hfogColorShown = new Vector3(((color >> 16) & 0xff) / 255f, ((color >> 8) & 0xff) / 255f, (color & 0xff) / 255f));
        SetHeightFog(Ms2.Ui.FieldFog.HeightFogGlobal(on, upper, lower, percentage));
        if (dayNightOn && !serverHeightFog) ApplyDayNight(dayNightState);
    }

    void SetHeightFog((float Upper, float Lower, float Density) h) =>
        RenderingServer.GlobalShaderParameterSet("ms2_hfog", hfogShown = new Vector3(h.Upper, h.Lower, h.Density));

    /// <summary>The world radius of the sun shadow's soft filter disk that rises as the client's 3 texel PCF box (see the
    /// sun setup).</summary>
    const float SunPcfRadius = 2.6f;
    // the directional soft filter's quality radius by rendering/lights_and_shadows/directional_shadow/soft_shadow_filter_quality
    // (RendererSceneRenderRD::directional_soft_shadow_filter_set_quality: hard, very low, low, medium, high, ultra)
    static readonly float[] SoftQualityRadius = { 1f, 1.5f, 2f, 2f, 3f, 4f };
    float sunFitFov, sunFitAspect;
    int sunAtlas;
    float sunQualityRadius;

    /// <summary>Sets the sun's ShadowBlur so its filter disk is <see cref="SunPcfRadius"/> units on the fitted map: once the
    /// sun is made, then from <see cref="RasterOrigin"/>, which every fov change and view resize calls; the fov/aspect
    /// compare only skips a call that changes neither.</summary>
    void FitSunBlur()
    {
        if (sunLight == null || !sunLight.ShadowEnabled || camera == null) return;
        float fov = camera.Fov;
        var size = rasterSource != null ? rasterSource.GetVisibleRect().Size : Vector2.Zero;
        float aspect = size.Y > 0 ? size.X / size.Y : 16f / 9f;
        if (fov == sunFitFov && aspect == sunFitAspect) return;
        sunFitFov = fov; sunFitAspect = aspect;
        if (sunAtlas == 0)
        {
            sunAtlas = Math.Max((int)ProjectSettings.GetSetting("rendering/lights_and_shadows/directional_shadow/size", 4096), 4);
            int q = (int)ProjectSettings.GetSetting("rendering/lights_and_shadows/directional_shadow/soft_shadow_filter_quality", 2);
            sunQualityRadius = SoftQualityRadius[Math.Clamp(q, 0, SoftQualityRadius.Length - 1)];
        }
        float texel = SunShadowTexel(fov, aspect, camera.Near, Math.Min(camera.Far, sunLight.DirectionalShadowMaxDistance), sunAtlas);
        sunLight.ShadowBlur = SunPcfRadius / (sunQualityRadius * texel);
    }

    /// <summary>The texel of Godot's orthogonal directional map in world units: the whole atlas over the bounding sphere of
    /// the view slice from the near plane to the shadow range (centred on the slice's 8 corners), widened by a texel each
    /// side (RendererSceneCull::_light_instance_setup_directional_shadow). The fov is vertical (keep height).</summary>
    internal static float SunShadowTexel(float fovDeg, float aspect, float near, float far, int atlas)
    {
        float t = Mathf.Tan(Mathf.DegToRad(fovDeg) * 0.5f), mid = (near + far) * 0.5f;
        float Corner(float z) => Mathf.Sqrt((z - mid) * (z - mid) + z * t * z * t * (1f + aspect * aspect));
        float r = Math.Max(Corner(near), Corner(far)) * atlas / (atlas - 2f);
        return 2f * r / atlas;
    }

    /// <summary>CTargetCameraMode::vfunc_8: the distance, coast and passes run in <see cref="TargetCameraZoom"/>; each pass shows
    /// the camera through <see cref="ITargetCameraView.Show"/>.</summary>
    void UpdateCamera(double dt = 0)
    {
        if (player == null || !player.IsInsideTree()) return;   // a player that failed to build never entered the tree
        pullStepped = false;
        zoom.PassFarthest = homeCamera.PassFarthest = Settings.CameraZoomNoStop;   // the option, live (off = the client's stop)
#if MS2_TESTHOOKS
        PullClockPasses = 0;
#endif
        if (freeCameraOn || freeCameraPending || photoModeOn || photoModePending)
        {
            ResetCameraBlend();   // the follow camera's option blends end with it
            UpdateFreeCamera(dt);
            return;
        }
        if (homeCameraOn || homeCameraPending != null)
        {
            ResetCameraBlend();
            UpdateHomeCamera(dt);
            return;
        }
        if (CameraModeType == World.TriggerCamera.Target) otherModeFarthest.Clear();   // the follow mode is current
        if (CameraTarget is not { } p) return;   // vfunc_8 stops without a target: the camera holds where it is
        var ms2yaw = Mathf.DegToRad(cam.HAngleDeg + 180f) + camYaw;
        CameraYaw = ms2yaw;
        // the mount_glide_camera option (not in the original): framed in Show, the follow mode's passes only (home also shows);
        // the own player's mount and glide only, so not while the camera follows someone else (party spectate, a guide focus)
        if (MountGlideFramed) mountGlide.Step(player.Mount?.Data?.Height ?? 0f, player.IsGliding, (float)dt);
        else mountGlide.Reset();
        // the smooth_camera_cuts option's clock: once a frame here, as the zoom runs up to TargetCameraZoom.MaxPasses passes
        // (each a Show) in one frame; turning the option off ends a blend under way
        if (cutting)
        {
            if (!Settings.SmoothCameraCuts) cutting = false;
            else
            {
                cutElapsed += Mathf.Max((float)dt, 0f);
                cutWeight = Ms2.Ui.CameraSwitchBlend.CutWeight(cutElapsed);
                if (cutWeight >= 1f) cutting = false;
            }
        }
        followPass = true;
        SetZoomScales(ref zoom.WheelScale, ref zoom.HeldScale);
        LastFollowPasses = zoom.Update(new System.Numerics.Vector3(p.X, p.Y, p.Z), ms2yaw, (float)dt, ZoomAxis(), this, WheelNotches());
        LastCameraDt = (float)dt;
        followPass = false;
        zoomInput = 0;
        SetFogBias(zoom.Distance);
        Shake();
    }

    /// <summary>The camera mode CameraMgr runs: 2 (follow), 6 (free), 17 (0x11 home), 18 (0x12 boss target),
    /// or 19 (0x13 look-center), which fall-return / auto-target / UI checks read.</summary>
    public int CameraModeId => freeCameraOn ? ToolCameraMode.ModeId : homeCameraOn ? HomeCameraMode.ModeId
        : TriggerCamera?.Boss != null ? World.TriggerCamera.BossTarget
        : TriggerCamera?.LookCenterMode != null ? World.TriggerCamera.LookCenter : 2;

    /// <summary>True while any non-follow trigger camera mode (FlyBy, Lock, Action, LocalTarget, BossTarget, LookCenter)
    /// drives the camera so Field._Process clears zoomInput and derives player.CameraYaw from the active mode's rotation,
    /// matching MyPC::vfunc_67 (@0x141522CE0, mypc.cpp:1254-1258) -> CameraMgr::FUN_140af8290 (camera.h:262) ->
    /// CCameraMode::FUN_140af8260 (cameramode.h:191).</summary>
    internal static bool UsesTriggerCameraYaw(World.TriggerCamera tc) =>
        tc != null && Ms2.Net.CameraMath.UsesTriggerCameraYaw(tc.ModeType);

    /// <summary>WorldService::GetPlayerHeight as a camera mode is made or re-targeted (<see cref="Ms2.Formats.World.TargetCameraZoom.ExtraDistanceOf"/>).</summary>
    float ExtraDistance() => Ms2.Formats.World.TargetCameraZoom.ExtraDistanceOf(extraDistanceConst, fieldData, InCubeMode?.Invoke() ?? false);

    /// <summary>
    /// The world update's end (worldservice_1.cpp:9690-9870), after the camera's own update: the largest extra distance over the
    /// npcs and then the placed props whose range the own player is in (also while the camera follows someone else), the player
    /// height without one or without an own player, goes to the follow or the look-center camera while that one runs. Under
    /// any other mode it waits: the next follow frame takes it.
    /// </summary>
    void PullCameraBack()
    {
        int mode = CameraModeType;
        var look = mode == World.TriggerCamera.LookCenter ? TriggerCamera.LookCenterMode : null;
        if (look == null && mode != World.TriggerCamera.Target) return;
        if (photoModeOn || photoModePending || freeCameraPending || homeCameraPending != null) return;
        float height = ExtraDistance(), best = height, scale = pullPropScale;
        if ((CameraNpcs is { Count: > 0 } || CameraProps.Count > 0) && player != null && player.IsInsideTree())
        {
            var p = player.GlobalPosition;
            float held = look?.ExtraDistance ?? zoom.ExtraDistance;
            if (CameraNpcs != null && CameraNpcs.Best(p.X, p.Z, held, ref best)) scale = pullNpcScale;
            if (CameraProps.Best(p.X, p.Z, held, ref best)) scale = pullPropScale;
        }
        if (look != null) look.SetExtra(best, height, scale);
        else zoom.SetExtra(best, height, scale);
    }

    /// <summary>CBossTargetCamera::FUN_140a38550: the boss npc the boss camera looks at, while it runs (each caller checks
    /// GetModeType() == 0x12).</summary>
    public void BossTargeted(int objectId)
    {
        if (!freeCameraOn && !homeCameraOn) TriggerCamera?.SetBoss(objectId);
    }

    /// <summary>
    /// UgcHomeOptionData::ApplyCamera's mode switch (ugchomebgdata.cpp:166-172): CameraMgr::SetMode(0x11, 1), then the mode's
    /// re-target (vfunc_10), which puts the zoom at the farthest distance and the eye in place at once. The offset and the up axis are
    /// the option row's, in MS2 axes (<see cref="Ms2.Formats.World.UgcHomeOptionData.GetCameraOffset"/>). It runs at the next camera
    /// update, with the player where it then is.
    /// The call after ApplyCamera in the client, FUN_140b6bd30 (ugchomebgdata.cpp:172, :282-286), runs the running mode's vfunc_10
    /// when there is one: for the home mode that is SetTarget(FUN_140a38d60(), 1) (homecameramode.cpp:198-201), the re-target.
    /// <see cref="Ms2.Formats.World.HomeCameraMode.Enter"/> is that re-target here (the farthest zoom, the eye placed at once), so
    /// nothing else of FUN_140b6bd30 needs a port.
    /// </summary>
    public void ApplyHomeCamera(System.Numerics.Vector3 offset, System.Numerics.Vector3 up) => homeCameraPending = (offset, up);

    /// <summary>
    /// FieldPropertyWeatherCli::vfunc_4/vfunc_5 (fieldpropertycli.cpp:197-199) and CEffectService::FUN_1411a7e80
    /// (effectservice.cpp:1934-1966): swaps the field's area effect, its weather sky object and its screen parts
    /// (<see cref="World.RegionSkills.PlayAreaEffect"/>), to the CommonResource effect XML for weather 1..7, or restores the
    /// field's default <c>mapEffectId</c> when <paramref name="weather"/> is 0.
    /// </summary>
    public void ApplyWeatherProperty(byte weather)
    {
        weatherProperty = weather;
        if (fieldWeather != null && GodotObject.IsInstanceValid(fieldWeather))
        {
            fieldWeather.QueueFree();
            fieldWeather = null;
        }
        if (weatherPacks == null || weatherBuilder == null) return;
        string effectId = areaEffectId;
        if (Ms2.Ui.Hud.FieldProperties.WeatherEffectKey(weather) is { } key)
            effectId = Ms2.Ui.GameTables.Shared(weatherPacks, GameOptions.StringLanguage).CommonResource(key);
        if (World.FieldWeather.Create(weatherPacks, weatherBuilder, effectId, rainHeights, () => player?.GlobalPosition) is { } next)
        {
            fieldWeather = next;
            AddChild(next);
        }
        if (effectService != null && IsInstanceValid(effectService)) effectService.PlayAreaEffect(effectId);
    }

    /// <summary>The field's own <c>mapEffectId</c> (FieldData), the area effect a field effect event replaces.</summary>
    public string MapEffectId => defaultMapEffectId;
    /// <summary>The area effect weather 0 shows now (m_strAreaEffectCur).</summary>
    public string AreaEffectId => areaEffectId;

    /// <summary>
    /// CEffectService::SetAreaEffectName (@0x1411a7e00, effectservice.cpp:1922), from a field effect event's start or end and from the
    /// field enter (vfunc_1 @0x1411a8070, :1971-1987): the area effect becomes <paramref name="effectId"/>. With a weather property
    /// running the weather keeps playing (OnTick, :2353-2380, plays the next weather while m_bAreaEffect is set) and the new area effect
    /// shows once the weather goes back to 0 (FUN_1411a7e80 case 0); without one it plays now.
    /// </summary>
    public void ApplyAreaEffect(string effectId)
    {
        if (effectId == areaEffectId) return;
        areaEffectId = effectId;
        if (weatherProperty == 0) ApplyWeatherProperty(0);
    }

    Ms2.Ui.CubeCellMap rainCells;
    Ms2.Ui.FieldVibrates rainVibrates;

    /// <summary>The height index's run-time writers (<see cref="Ms2.Ui.RainCubeHeights.Apply"/>): the cube map's changes and
    /// the vibrate objects' break, drop and return. Each change that writes the index marks the rain dirty (DestroyRain).</summary>
    void BindRainColumns()
    {
        if (rainHeights == null) return;
        rainCells = player?.Cubes?.Cells;
        rainVibrates = Net.LiveSession.Instance?.Vibrates;
        if (rainCells != null) rainCells.Changed += OnRainCubeChanged;
        if (rainVibrates != null) { rainVibrates.CellCleared = OnRainVibrateCleared; rainVibrates.CellReturned = OnRainVibrateReturned; }
    }

    void UnbindRainColumns()
    {
        if (rainCells != null) rainCells.Changed -= OnRainCubeChanged;
        if (rainVibrates != null && rainVibrates.CellCleared == OnRainVibrateCleared) { rainVibrates.CellCleared = null; rainVibrates.CellReturned = null; }
        rainCells = null;
        rainVibrates = null;
    }

    void OnRainCubeChanged(Ms2.Ui.CubeChange c)
    {
        if (rainHeights.Apply(c, rainCells, rainVibrates)) DestroyRain();
    }

    void OnRainVibrateCleared(Ms2.Ui.FieldVibrates.Entry e)
    {
        if (rainHeights.VibrateCleared(e, rainCells, rainVibrates)) DestroyRain();
    }

    void OnRainVibrateReturned(Ms2.Ui.FieldVibrates.Entry e)
    {
        if (rainHeights.VibrateReturned(e, rainCells)) DestroyRain();
    }

    /// <summary>CEffectService::DestroyRain (effectservice.cpp:1914): the rain drop system refills its columns.</summary>
    void DestroyRain()
    {
        if (fieldWeather != null && GodotObject.IsInstanceValid(fieldWeather)) fieldWeather.Rain?.MarkDirty();
    }

    /// <summary>The free camera is on (CameraMgr mode 6 is the running mode, housing / photo studio).</summary>
    public bool FreeCameraOn => freeCameraOn || freeCameraPending;

    /// <summary>Client-only Photo Mode free camera is on (bounded to <see cref="photoModeRadius"/> around the own PC,
    /// leaving wire camera mode and movement packets untouched).</summary>
    public bool PhotoModeOn => photoModeOn || photoModePending;

    /// <summary>True when a trigger camera mode (lock, fly-by, action, local, boss, look-center) or cameraMove path is active.</summary>
    public bool IsTriggerCameraRunning => TriggerCamera != null
        && (TriggerCamera.ModeType != World.TriggerCamera.Target || TriggerCamera.MoveOn || TriggerCamera.PendingMode != 0);

    /// <summary>Enters or exits client-side Photo Mode bounded, wall-colliding free camera (ToolCameraMode) without
    /// altering wire CameraModeId. Range is clamped to the field's normal camera max zoom + 150 cm margin (capped at 1450 cm).</summary>
    public void SetPhotoModeCamera(bool on, float maxRadius = ToolCameraMode.DefaultPhotoModeRadius)
    {
        if (on)
        {
            photoModePending = true;
            photoModeRadius = ToolCameraMode.EffectivePhotoModeRadius(maxRadius, cam.Distance, extraDistanceConst);
            freeMouseX = freeMouseY = 0;
            mouseMove?.ClearForPhotoMode();
            return;
        }
        photoModePending = false;
        photoModeOn = false;
        shownCam = null;
        camBlending = false;
        ResetCameraBlend();
    }

    /// <summary>The current free camera pose in MS2 units (for tests and diagnostics).</summary>
    public System.Numerics.Vector3 FreeCameraPositionMs2 => freeCamera.Position;

    /// <summary>
    /// CameraMgr::SetPendingMode(6) (uihomemenudialog.cpp:668-672, applied by CameraMgr::Update, camera.cpp:819-824), or, off, the
    /// mode being left: the next camera update runs the previous mode again. Leaving the home menu's free camera also applies the home
    /// camera again (ApplyHomeCamera, uihomemenudialog.cpp:678-684), which the caller does.
    /// </summary>
    public void SetFreeCamera(bool on)
    {
        if (on) { freeCameraPending = true; freeMouseX = freeMouseY = 0; return; }
        freeCameraPending = false;
        freeCameraOn = false;
        shownCam = null;
        camBlending = false;
        ResetCameraBlend();
    }

    /// <summary>The player's model bound, as vfunc_24 reads its centre and radius (toolcameramode.cpp:104-110). STILL-OPEN: the
    /// client's NiBound is a run-time sphere of the model's nodes; this is the sphere around the movement capsule.</summary>
    static ToolCameraBound PlayerBound(float groundZ) => new(Movement.MoveConfig.Height / 2f, groundZ + Movement.MoveConfig.Height / 2f);

    /// <summary>CToolCameraMode::vfunc_9 and vfunc_8 (<see cref="ToolCameraMode.Update"/>) with the keyboard, the mouse and the wheel.</summary>
    void UpdateFreeCamera(double dt)
    {
        var target = ToMs2(player.GlobalPosition);
        var bound = PlayerBound(target.Z);
        bool inPhoto = photoModeOn || photoModePending;
        if (freeCameraPending || photoModePending)
        {
            if (freeCameraPending) { freeCameraPending = false; freeCameraOn = true; }
            if (photoModePending) { photoModePending = false; photoModeOn = true; }
            freeCamera = new ToolCameraMode
            {
                MaxRadius = inPhoto ? photoModeRadius : 0f,
                LimitToBounds = Net.LiveSession.Instance?.FieldProperties.IsPhotoStudio == true,   // CToolCameraMode::vfunc_6 (toolcameramode.cpp:82, property 0xb)
                BoundsMin = new System.Numerics.Vector3(player.BoundsMin.X, player.BoundsMin.Y, player.BoundsMin.Z),
                BoundsMax = new System.Numerics.Vector3(player.BoundsMax.X, player.BoundsMax.Y, player.BoundsMax.Z),
            };   // SetMode(6) makes a new CToolCameraMode each time (camera.cpp:2030-2031): it frames again
            var from = PoseOf(shownCam ?? camera.GlobalTransform);   // CCameraMode::vfunc_6 takes the previous mode's pose
            freeCamera.Enter(from.Position, from.Rotation, target, cam.HAngleDeg, bound);
            zoomInput = 0;
        }
        freeCamera.MaxRadius = photoModeOn ? photoModeRadius : 0f;
        bool active = Movement.MoveInput.IsAppActive;
        bool held = Ms2.Ui.InputBlock.ToolCameraBlocked;   // FUN_14116d7a0(0xb), camera.cpp:1912
        bool keys = active && !held;
        bool overUi = Ui.As3View.AnyMouseOverUi(GetViewport());
        var input = new ToolCameraInput
        {
            W = keys && Input.IsKeyPressed(Key.W), S = keys && Input.IsKeyPressed(Key.S),
            A = keys && Input.IsKeyPressed(Key.A), D = keys && Input.IsKeyPressed(Key.D),
            Shift = active && Input.IsKeyPressed(Key.Shift),
            LeftButton = active && !overUi && Input.IsMouseButtonPressed(MouseButton.Left),
            RightButton = active && !overUi && Input.IsMouseButtonPressed(MouseButton.Right),
            MouseX = Ms2.Formats.Options.CameraSensitivity.TakeMouse(ref freeMouseX, Settings.CameraMouseSensitivity),
            MouseY = Ms2.Formats.Options.CameraSensitivity.TakeMouse(ref freeMouseY, Settings.CameraMouseSensitivity),
            Wheel = zoomInput, InputHeld = held,
        };
        zoomInput = 0;
        freeCamera.Update((float)dt, target, bound, input);
        if (photoModeOn) ClampPhotoModeCameraAgainstWorld();
        var setting = new World.CameraSetting
        {
            Position = new Vector3(freeCamera.Position.X, freeCamera.Position.Y, freeCamera.Position.Z),
            Rotation = new Vector3(freeCamera.Rotation.X, freeCamera.Rotation.Y, freeCamera.Rotation.Z),
        };
        var shown = setting.Transform();
        camera.GlobalTransform = shown;
        shownCam = shown;
        if (!photoModeOn)
        {
            player.CameraYawValid = Ms2.Net.CameraMath.TryMoveYaw(-shown.Basis.Z.X, -shown.Basis.Z.Z, out float freeYaw);
            if (player.CameraYawValid) player.CameraYaw = freeYaw;   // movement is camera relative
            player.CameraEuler = setting.Rotation;
        }
        SetFogBias(DefaultFogBias);
        // CToolCameraMode::vfunc_3 (toolcameramode.cpp:231) clamps the moved eye and sets it through CCameraMode::vfunc_3; the tool
        // mode reads it back only when it moves the eye (:143, :172), which would keep the move as the lock mode would. Ours
        // shows the shake as this frame's offset (the tool mode is a developer view, not a retail one).
        Net.CameraShakes.Apply(camera, Net.CameraShakes.Now);
    }

    /// <summary>Client-side Photo Mode anti-cheat wall/geometry collision: sphere-casts from the player's head to the
    /// desired free camera position and stops at the first solid hit (terrain, cubes, walls, closed doors, floors/ceilings)
    /// so the camera can never clip through or peek into closed rooms. Zero per-frame allocation.</summary>
    void ClampPhotoModeCameraAgainstWorld()
    {
        if (player == null || !IsInstanceValid(player)) return;
        var headGodot = player.GlobalPosition + new Vector3(0f, ToolCameraMode.PhotoModeHeadHeight, 0f);
        var desiredGodot = new Vector3(freeCamera.Position.X, freeCamera.Position.Z, -freeCamera.Position.Y);
        var motion = desiredGodot - headGodot;
        if (motion.LengthSquared() < 1e-4f) return;
        var world = player.GetWorld3D();
        if (world == null) return;
        var space = world.DirectSpaceState;
        photoColExclude.Clear();
        photoColExclude.Add(player.GetRid());
        photoColQuery ??= new PhysicsShapeQueryParameters3D
        {
            Shape = photoColSphere,
            CollisionMask = PhotoModeCollisionMask,
            CollideWithBodies = true,
            CollideWithAreas = false,
            Exclude = photoColExclude,
        };
        photoColQuery.Transform = new Transform3D(Basis.Identity, headGodot);
        photoColQuery.Motion = motion;
        float safe = 1f;
#if GODOT4_8_OR_GREATER
        if (space.CastMotionInto(photoColQuery, photoColResult))
            safe = photoColResult.SafeFraction;
#else
        var r = space.CastMotion(photoColQuery);   // perf-ok: fallback when CastMotionInto is unavailable
        if (r.Length >= 2) safe = r[0];
#endif
        if (safe >= 1f) return;
        var headMs2 = ToMs2(headGodot);
        freeCamera.Position = ToolCameraMode.ResolveCollision(headMs2, freeCamera.Position, safe);
    }

    /// <summary>CHomeCameraMode::vfunc_8: <see cref="HomeCameraMode.Update"/> with the field's shown camera, as the follow mode does.</summary>
    void UpdateHomeCamera(double dt)
    {
        // the mode follows CameraMgr's target (FUN_140a38d60, CHomeCameraMode::vfunc_8, homecameramode.cpp:210): the own construction guide while
        // the camera is on it (GuideCameraFocus), else the own player
        pullStepped = false;
        var p = CameraTarget ?? player.GlobalPosition;
        var target = new System.Numerics.Vector3(p.X, p.Y, p.Z);
        if (homeCameraPending is { } pend)
        {
            homeCameraPending = null;
            homeCamera.Setting = cam;
            homeCamera.ExtraDistance = ExtraDistance();   // the mode's ctor and vfunc_24 (homecameramode.cpp:128, :383)
            // the mode left's m_54 (the ctor copies it, cameramode.cpp:84-88, :285): the home camera's under it, the free or trigger
            // camera's after a guide Focus under it, else the follow camera's (Ms2.Ui.OtherModeFarthest)
            homeCamera.Enter(pend.Offset, pend.Up, target, otherModeFarthest.Copy(homeCameraOn ? homeCamera.MaxZoom : null, zoom.MaxZoom));
            otherModeFarthest.Clear();
            homeCameraOn = true;
            shownCam = null;   // the mode's m_c0 is 0: the first shown camera is the placed one (homecameramode.cpp:166, :379)
            camBlending = false;
        }
        SetZoomScales(ref homeCamera.WheelScale, ref homeCamera.HeldScale);
        homeCamera.Update(target, (float)dt, ZoomAxis(), this, WheelNotches());
        zoomInput = 0;
        SetFogBias(homeCamera.Distance);
        // the home mode takes CCameraMode::vfunc_3 (@0x140afd570, cameramode.cpp:97; CHomeCameraMode has none): the shake moves
        // m_setting.m_c only, and vfunc_37 sets it from m_dc again the next frame (homecameramode.cpp:557-559), so the shake is
        // this frame's offset and the shown camera does not snap (no m_f0, unlike the follow mode's Shake)
        Net.CameraShakes.Apply(camera, Net.CameraShakes.Now);
    }

    /// <summary>
    /// The camera effects on the follow camera (<see cref="Net.CameraShakes.Apply"/>): CTargetCameraMode::vfunc_3 takes the
    /// moved eye and clears m_f0, so the next vfunc_39 takes the placed camera at once instead of easing to it
    /// (<see cref="shakeSnap"/>).
    /// </summary>
    void Shake()
    {
        if (Net.CameraShakes.Apply(camera, Net.CameraShakes.Now)) shakeSnap = true;
    }

    /// <summary>The last frame's shake moved the eye (m_f0 0): the shown camera takes the placed one.</summary>
    bool shakeSnap;

    /// <summary>One pass's shown camera (vfunc_39): the player turns with the placed camera, the sync record's camera field is
    /// set, and the shown camera eases to the placed one; returns whether its near plane is blocked.</summary>
    bool ITargetCameraView.Show(System.Numerics.Vector3 placed, System.Numerics.Vector3 at, System.Numerics.Vector3 offset, float dt)
    {
        player.CameraYaw = Mathf.Atan2(offset.X, offset.Z);   // movement is camera relative (home top view 0,0 -> 0 matches pcbase.cpp:1335)
        player.CameraYawValid = true;
        var look = new Vector3(at.X, at.Y, at.Z);
        var e = new Vector3(placed.X, placed.Y, placed.Z);
        // the home mode's rotation takes the option row's up axis (FUN_140afdd40 with m_10c, homecameramode.cpp:392): the top view looks straight down
        var up = homeCameraOn ? new Vector3(homeCamera.Up.X, homeCamera.Up.Y, homeCamera.Up.Z) : Vector3.Up;
        {   // the sync record's camera field: FUN_140afdd40 over the placed eye, look and up, in MS2 axes (x, -z, y); the top view's up is UNIT_Y
            var (ex, ey, ez) = Ms2.Net.CameraMath.Euler(e.X, -e.Z, e.Y, look.X, -look.Z, look.Y, up.X, -up.Z, up.Y);
            var euler = new Vector3(ex, ey, ez);
            player.CameraEuler = euler;
            if (!homeCameraOn) followCameraEuler = euler;
            if (!eulerLogged) { eulerLogged = true; GD.Print($"field: camera hAngle {cam.HAngleDeg} vAngle {cam.VAngleDeg} eye {e} look {look} -> CameraEuler ({ex:F2}, {ey:F2}, {ez:F2})"); }
        }
        if (followPass && !mountGlide.Idle)
        {   // the mount_glide_camera option: drawn only; the facing and the sync record above keep the placed camera
            mountGlide.Apply(at, placed - at, zoom.FramingFarthest(ExtraDistance()), out var fl, out var fe);
            look = new Vector3(fl.X, fl.Y, fl.Z);
            e = new Vector3(fe.X, fe.Y, fe.Z);
        }
        var ideal = Transform3D.Identity.LookingAt(look - e, up);
        ideal.Origin = e;
        var eased = EaseCamera(ideal, dt, out bool snapped);
        if (snapped) ResetPullIn();   // a new mode, a cut, a teleport the ease jumps: the pull starts again from the full arm
        FollowGap = eased == ideal ? 0 : eased.Origin.DistanceTo(e);
        // the smooth camera collision option: the shown eye comes in front of an obstacle and the view is never blocked, so
        // the client's zoom-out passes do not run and the player's zoom stays (a deviation, Ms2.Formats.World.CameraPullIn)
        bool smooth = Settings.CameraSmoothCollision;
        bool pullMoved = false;
        var pulled = eased;
        if (smooth)
        {   // the zoom can run more than one pass (a Show each) in a frame: the pull's clock goes once a frame, while every
            // pass still caps the arm at the obstacle
#if MS2_TESTHOOKS
            if (!pullStepped && dt > 0) PullClockPasses++;
#endif
            pulled = PullIn(eased, look, pullStepped ? 0f : dt, out pullMoved);
            pullStepped = true;
        }
        else { pullIn.Reset(); pullArm = 0f; }
        // the smooth_camera_cuts blend is drawn only: the near plane test (the zoom's pull in) takes the follow camera's own pose
        bool blend = followPass && cutting;
        var shown = blend ? CutBlend(pulled, cutWeight) : pulled;
        CameraAtPlacedView = !blend && eased == ideal && !pullMoved;
        ShownArm = shown.Origin.DistanceTo(look);
        camera.GlobalTransform = shown;
        bool blocked = !smooth && NearPlaneBlocked(eased, look);
#if MS2_TESTHOOKS
        if (followPass && ForceBlockedPasses > 0) { ForceBlockedPasses--; blocked = true; }   // scene checks: extra zoom passes
#endif
        return blocked;
    }

    // the smooth_camera_cuts option (not in the original): the camera shown before a cut back to the follow camera, and the
    // seconds since it
    bool cutting;

    /// <summary>The mount_glide_camera option's framing (not in the original), and whether the follow mode's passes run now.</summary>
    readonly Ms2.Ui.MountGlideFraming mountGlide = new();
    bool followPass;

    /// <summary>The follow camera's framing by the mount_glide_camera option (scene checks read it).</summary>
    public Ms2.Ui.MountGlideFraming MountGlide => mountGlide;
    float cutElapsed, cutWeight;
    Transform3D cutFrom;

    bool MountGlideFramed => Settings.MountGlideCamera && !CameraOffOwnPlayer;

    /// <summary>Seconds into the smooth_camera_cuts blend, -1 with none; the follow mode's zoom passes (Shows) in the last
    /// frame and that frame's seconds (scene checks).</summary>
    public float CameraCutSeconds => cutting ? cutElapsed : -1f;
    public int LastFollowPasses { get; private set; }
    public float LastCameraDt { get; private set; }
#if MS2_TESTHOOKS
    /// <summary>Scene checks: the next follow passes report a blocked near plane, so the zoom runs that many more passes in
    /// the frame (TargetCameraZoom.MaxPasses), as a blocked view or a coast the target outruns does.</summary>
    public int ForceBlockedPasses;
#endif

    /// <summary>The follow camera's option blends (not in the original) stop at once: the smooth_camera_cuts blend ends and the
    /// mount_glide_camera framing snaps to the one for the player's state now. A same-field warp, death and revival
    /// (<see cref="Player.CameraSnap"/>) and the free, photo and home cameras call it, so nothing eases in from the old place.</summary>
    public void ResetCameraBlend()
    {
        cutting = false;
        if (player != null && MountGlideFramed) mountGlide.Snap(player.Mount?.Data?.Height ?? 0f, player.IsGliding);
        else mountGlide.Reset();
    }

    /// <summary><see cref="Player.CameraSnap"/>: a same-field warp, death and revival. The option blends stop and the smooth
    /// camera collision's arm starts again from the full one at the new place, so a pull from the old place does not ease
    /// out there. Not in <see cref="ResetCameraBlend"/>: the home camera, which also pulls in, calls that every frame.</summary>
    void SnapCamera() { ResetCameraBlend(); ResetPullIn(); }

    /// <summary>The smooth camera collision's arm starts again from the full one on the next pass.</summary>
    void ResetPullIn()
    {
        pullIn.Reset();
        pullArm = 0f;
#if MS2_TESTHOOKS
        PullInResets++;
#endif
    }
#if MS2_TESTHOOKS
    /// <summary>Scene checks: how many times the smooth collision's arm was started again (a snap, a hand-over, a teleport).</summary>
    public int PullInResets;
    /// <summary>Scene checks: the passes in the last frame that moved the smooth collision's clock (one at most).</summary>
    public int PullClockPasses;
#endif

    /// <summary>The shown camera <see cref="Ms2.Ui.CameraSwitchBlend.CutWeight"/> of the way from the camera before the cut
    /// to the follow camera's: its origin along the line, its turn along the shortest arc.</summary>
    Transform3D CutBlend(Transform3D to, float w)
    {
        var q = cutFrom.Basis.GetRotationQuaternion().Slerp(to.Basis.GetRotationQuaternion(), w);
        return new Transform3D(new Basis(q), cutFrom.Origin.Lerp(to.Origin, w));
    }

    /// <summary>The shown eye's distance from the look point, the last time the follow or home mode showed the camera.</summary>
    public float ShownArm { get; private set; }

    /// <summary>The eased eye's distance from the placed one (the follow ease's gap), the last time the follow or home mode
    /// showed the camera; 0 once the ease has ended.</summary>
    public float FollowGap { get; private set; }

    /// <summary>The smooth camera collision option's arm (<see cref="CameraPullIn"/>) and the arm it drew last.</summary>
    CameraPullIn pullIn;
    float pullArm;
    bool pullStepped;   // the pull's clock went this frame (one of the zoom's passes)
    /// <summary>The arm rests this far in front of an obstacle, and starts to come in this far before one.</summary>
    const float PullInPad = 30f;
    /// <summary>The shortest arm the pull leaves (the eye stays out of the player's head).</summary>
    const float PullInMinArm = 20f;
    /// <summary>A cast that meets a prop the field fades goes on past it this many times at most.</summary>
    const int PullInFadePasses = 3;

    /// <summary>
    /// The smooth camera collision option: five casts (the near plane's centre and corners at the drawn FOV, each lengthened
    /// by <see cref="PullInPad"/>) from the look point outward give the free arm; the shown eye moves along the arm to it through
    /// <see cref="CameraPullIn"/>. A prop BGTransparencyMgr fades (world/FieldFade) does not stop a cast: it fades, as it does
    /// in the client. <paramref name="moved"/>: the pulled arm changed this frame.
    /// </summary>
    Transform3D PullIn(Transform3D shown, Vector3 look, float dt, out bool moved)
    {
        moved = false;
        var arm = shown.Origin - look;
        float full = arm.Length();
        if (full < 1e-3f) { pullIn.Reset(); pullArm = 0f; return shown; }
        var dir = arm / full;
        var fwd = -shown.Basis.Z.Normalized();
        float near = camera.Near;
        float hh = near * Mathf.Tan(Mathf.DegToRad(camera.Fov) * 0.5f);   // the camera keeps its height: Fov is vertical
        var vp = GetViewport().GetVisibleRect().Size;
        float hw = hh * (vp.Y > 0 ? vp.X / vp.Y : 1f);
        var c = shown.Origin + fwd * near;
        Vector3 hx = shown.Basis.X.Normalized() * hw, hy = shown.Basis.Y.Normalized() * hh;
        float stretch = (full + PullInPad) / full;
        var skip = player.GetRid();
        float hit = float.MaxValue;   // the nearest obstacle, as a length on the arm
        for (int k = 0; k < 5; k++)
        {
            var p = k switch { 0 => c, 1 => c - hx + hy, 2 => c + hx + hy, 3 => c - hx - hy, _ => c + hx - hy };
            var to = look + (p - look) * stretch;
            float len = to.DistanceTo(look);
            if (len < 1e-3f) continue;
            var rd = (to - look) / len;
            var from = look;
            for (int pass = 0; pass <= PullInFadePasses; pass++)
            {
                if (!occRay.Cast(this, from, to, skip, out var at)) break;
                if (pass < PullInFadePasses && Fade != null && Fade.Holds(at)) { from = at + rd; continue; }
                hit = Mathf.Min(hit, at.DistanceTo(look) / len * (full + PullInPad));
                break;
            }
        }
        float rest = hit == float.MaxValue ? float.MaxValue : Mathf.Max(hit - PullInPad, PullInMinArm);
        float clear = hit == float.MaxValue ? float.MaxValue : Mathf.Max(hit, PullInMinArm);
        float a = pullIn.Step(full, rest, clear, dt);
        moved = pullIn.Held && Mathf.Abs(a - pullArm) > 1e-3f;
        pullArm = a;
        if (a >= full) return shown;
        shown.Origin = look + dir * a;
        return shown;
    }

    /// <summary>The shown camera is the placed one, not on its way to it: the follow ease (vfunc_39's loose and its 3 s blend) has
    /// ended, so a screen point of a world anchor no longer moves while the player stands still. False while a trigger camera
    /// places the camera (the follow view is not the shown one then).</summary>
    public bool CameraAtPlacedView { get; private set; }

    bool eulerLogged;
    int zoomInput;
    int wheelIn, wheelOut;   // the frame's wheel notches in and out, read while zoomInput holds the wheel
    bool zoomInHeld, zoomOutHeld, zoomPadOnly;
    /// <summary>The zoom actions' held state (300008 / 300009, read through the key table by the HUD each frame): the target and home
    /// modes' vfunc_9 take them with the wheel as one axis (<see cref="Ms2.Formats.World.CameraZoomInput"/>). <paramref name="padOnly"/>:
    /// only pad keys hold them, so the pad's camera speed scales the push.</summary>
    public void HoldZoom(bool zoomIn, bool zoomOut, bool padOnly = false) { zoomInHeld = zoomIn; zoomOutHeld = zoomOut; zoomPadOnly = padOnly; }
    /// <summary>The camera speed options' zoom push scales: the mouse's for the wheel, the pad's for a zoom only pad keys hold.</summary>
    void SetZoomScales(ref float wheelScale, ref float heldScale)
    {
        wheelScale = Ms2.Formats.Options.CameraSensitivity.Scale(Settings.CameraMouseSensitivity);
        heldScale = Ms2.Formats.Options.CameraSensitivity.HeldZoomScale(zoomPadOnly, Settings.CameraPadSensitivity);
    }
    /// <summary>The camera turn of CTargetCameraMode::vfunc_9 (@0x14183b270, targetcameramode.cpp:310-331): Ctrl with the digit keys
    /// 4 / 5 gives z +1 / -1, with 6 / 7 y -1 / +1, all debug-only keys.</summary>
    static System.Numerics.Vector3 DebugTurnKeys()
    {
        var move = System.Numerics.Vector3.Zero;
        if (Ms2.Ui.InputBlock.SceneHeld || !Ms2.Ui.InputKeyHandler.IsKeyDown(Input.IsKeyPressed(Key.Ctrl), debugOnly: true)) return move;
        if (Input.IsKeyPressed(Key.Key4)) move.Z = 1f;
        else if (Input.IsKeyPressed(Key.Key5)) move.Z = -1f;
        if (Input.IsKeyPressed(Key.Key6)) move.Y = -1f;
        else if (Input.IsKeyPressed(Key.Key7)) move.Y = 1f;
        return move;
    }
    int ZoomAxis() => Ms2.Formats.World.CameraZoomInput.Axis(zoomInput, zoomInHeld, zoomOutHeld);
    /// <summary>The frame's wheel notches (+ in, - out; zoom in wins), 0 once the frame's wheel was taken (zoomInput 0).</summary>
    int WheelNotches() => Ms2.Formats.World.CameraZoomInput.Notches(zoomInput, wheelIn, wheelOut, zoomInHeld);
    /// <summary>Wheel notches, as the mouse handler counts them (+ in, - out), for scripted runs (MoveProof wheel).</summary>
    public void Wheel(int notches)
    {
        zoomInput = Math.Sign(notches);
        wheelIn = Math.Max(notches, 0);
        wheelOut = Math.Max(-notches, 0);
    }
    /// <summary>The zoom distance (m_50), for scripted runs (MoveProof cam).</summary>
    public float CameraDistance => zoom.Distance;
    /// <summary>CCameraMode::vfunc_17 (m_54): the follow camera's farthest zoom, for the popup menu's height offset.</summary>
    public float CameraFarthest => zoom.MaxZoom;

    /// <summary>
    /// CameraMgr::FUN_140af9b40 then CTargetCameraMode::SetZoomVelocity, as the construction guide camera runs them
    /// (MyPC::FocusConstructionGuideCamera @0x14152a360, mypc.cpp:3808-3815, and FUN_14152a700 with WorldService::FUN_141bbbda0,
    /// :3836-3841): the mode's farthest zoom (vfunc_16, m_54) becomes <paramref name="farthest"/>, and in the follow mode the zoom
    /// velocity becomes <paramref name="velocity"/> (+ toward the target), so the camera coasts out to the new farthest zoom or
    /// back in to the field's. The home mode takes only the farthest zoom; its snapped re-target moves the distance there.
    /// </summary>
    public void GuideCameraZoom(Ms2.Ui.GuideCameraFocus focus, Ms2.Ui.GuideCameraFocus.Step step)
    {
        focus.GuideDistance = guideCamDistance;
        focus.GuideZoomVelocity = guideCamZoomVelocity;
        bool follow = !freeCameraOn && !homeCameraOn && CameraModeType == World.TriggerCamera.Target;
        focus.ApplyZoom(step, zoom.Setting.Distance, zoom, homeCameraOn ? homeCamera : null, follow, otherModeFarthest);   // the field data's m_23c
    }

    /// <summary>The free or trigger camera's farthest zoom when no home camera is under it, which the home camera copies on entry.</summary>
    readonly Ms2.Ui.OtherModeFarthest otherModeFarthest = new();

    /// <summary>
    /// Scripted runs (MoveProof view): the zoom distance (m_50, clamped to MinCameraDistance .. farthest + player height),
    /// the angle from the up axis in degrees as Ctrl + up/down sets it (null: the distance's own), and the Ctrl + left/right
    /// turn in degrees. Any zoom coast stops; the shown camera then eases to it as after a wheel notch.
    /// </summary>
    public void SetCameraView(float dist, float? pitchDeg, float? turnDeg)
    {
        zoom.SetView(dist, pitchDeg is float d ? Mathf.DegToRad(d) : null);
        if (turnDeg is float t) camYaw += Mathf.DegToRad(t);
    }

    // CTargetCameraMode::vfunc_39: the shown camera (m_c0) follows the one placed above (m_d8). Each frame it closes
    // t = dt * distance * loose of the eye's gap, plus a blend that grows over 3 s ((e^5x - 1) / (e^5 - 1)) once within
    // 10 units, and takes the placed camera when t > 1 or the gap is nil. The rotation goes the same t of the way by
    // its view and up axes (CCameraMode::FUN_140afdec0). loose (m_a0) starts at CameraCurrentLoose and moves toward
    // CameraFinalLoose (m_9c) at CameraUpdateLoose (m_a4) a second, each times the camera option's speed step / 100
    // (SetLoose); the CTargetCameraMode constructor's unscaled read (targetcameramode.cpp:166-168) is replaced at the
    // field load by CameraMgr::FUN_140aec4c0's scaled one.
    float looseFinalConst = 0.08f, looseNowConst = 0.002f, looseUpdateConst = 0.03f;
    float portalCamVelocity = 600f;   // Client::Constants CameraVelocityInPortalMove (unit_1402ab440_constantsblocks.cpp:836)
    float looseFinal = 0.08f, looseNow = 0.002f, looseUpdate = 0.03f;
    float looseScale = 1f;   // the camera option's speed scale (m_n04 / 100) the loose was last set with
    Transform3D? shownCam;
    bool camBlending;
    float camBlendTime;

    /// <summary>The follow ease: the shown camera toward <paramref name="placed"/>. <paramref name="snapped"/>: the shown camera
    /// jumped to the placed one as a new start (none shown yet, a teleport the ease does not follow); a shake's snap and the
    /// end of the ease are not one.</summary>
    Transform3D EaseCamera(Transform3D placed, float dt, out bool snapped)
    {
        snapped = false;
        if (shakeSnap) { shakeSnap = false; return (shownCam = placed).Value; }
        if (shownCam is not { } shown) { snapped = true; return (shownCam = placed).Value; }
        if (dt <= 0) return (shownCam = placed).Value;
        var gap = placed.Origin - shown.Origin;
        float dist = gap.Length(), blend = 0;
        if (camBlending)
        {
            if (dist >= 10f) camBlending = false;
            else
            {
                camBlendTime += dt;
                if (camBlendTime >= 3f) { blend = 1f; camBlending = false; }
                else blend = (Mathf.Exp(camBlendTime / 3f * 5f) - 1f) / 147.41316f;
            }
        }
        else if (!Mathf.IsZeroApprox(dist) && dist <= 10f) { camBlending = true; camBlendTime = 0; }
        if (Mathf.IsZeroApprox(dist)) return (shownCam = placed).Value;
        float speed = Mathf.Abs(looseUpdate) * dt;
        if (looseNow != looseFinal)
            looseNow = Mathf.Abs(looseNow - looseFinal) < speed ? looseFinal : looseNow + (looseNow > looseFinal ? -speed : speed);
        if (Settings.CameraSmoothFollow)
        {
            // the smooth follow option (Ms2.Formats.World.CameraFollow): the same share of the gap each second at any gap,
            // no 750 unit jump, no 3 s blend tail and no slow start; a teleport past SnapUnits is taken at once
            camBlending = false;
            if (dist > Ms2.Formats.World.CameraFollow.SnapUnits) { snapped = true; return (shownCam = placed).Value; }
            float s = Ms2.Formats.World.CameraFollow.Share(looseScale, dt);
            var eye = shown.Origin + s * gap;
            if (eye.DistanceTo(placed.Origin) <= Ms2.Formats.World.CameraFollow.SettleUnits) return (shownCam = placed).Value;
            return (shownCam = Toward(shown, placed, s, eye)).Value;
        }
        // vfunc_39 closes t = dt * distance * loose (+ the blend) of the gap each frame: at the client's 60 fps that is
        // t60 = distance * loose / 60 + blend a frame, taken here as the same share per second at any frame rate
        float t60 = dist * looseNow / FrameRate.Reference + blend;
        if (t60 > 1f)
        {
            snapped = dist >= 10f;   // under 10 it is the blend tail settling, not a jump
            return (shownCam = placed).Value;
        }
        float t = FrameRate.Ease(t60, dt);
        return (shownCam = Toward(shown, placed, t, shown.Origin + t * gap)).Value;
    }

    /// <summary>The shown camera <paramref name="t"/> of the way to the placed one at <paramref name="eye"/>: the rotation goes
    /// the same share by its view and up axes (CCameraMode::FUN_140afdec0), the horizon kept as
    /// <see cref="Ms2.Net.CameraMath.RotationEase"/> does.</summary>
    static Transform3D Toward(Transform3D shown, Transform3D placed, float t, Vector3 eye)
    {
        var view = (shown.Basis.Z + t * (placed.Basis.Z - shown.Basis.Z)).Normalized();
        var up = (shown.Basis.Y + t * (placed.Basis.Y - shown.Basis.Y)).Normalized();
        var side = up.Cross(view).Normalized();
        up = view.Cross(side).Normalized();
        if (Ms2.Net.CameraMath.LostHorizon(shown.Basis.Y.Y, placed.Basis.Y.Y, up.Y)) { up = -up; side = -side; }
        return new Transform3D(new Basis(side, up, view), eye);
    }

    /// <summary>The camera manager the camera trigger objects drive; while its mode is not the follow one it places the camera.</summary>
    public World.TriggerCamera TriggerCamera { get; private set; }

    Ms2.Formats.Nif.NifSpec cameraMoveSpec;
    readonly Dictionary<string, Ms2.Formats.World.ActionCameraPath> cameraMovePaths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// CameraMgr::FUN_140af0e40 (camera.cpp:2199-2313) for a cameraMove part: with attachToNode it needs the camera target
    /// (FUN_140a38d60), whose model root (FUN_141b6efc0, :2206) the camera path hangs under (<see cref="World.TriggerCamera.StartMove"/>);
    /// the path is the part's nif in Resource/Model/Camera, loaded once per field. The target is the one <see cref="Ms2.Ui.CameraMoveTarget"/>
    /// picks: none returns (:2204-2205); the local mode's npc (<see cref="ObjectModel"/>), the watched pc, ridee or construction
    /// guide (<see cref="OtherCameraTarget.Model"/>) or the own pc. True when the path started.
    /// </summary>
    public bool StartCameraMove(Ms2.Formats.World.EffectCameraMoveParam p, float startDelay)
    {
        if (TriggerCamera == null || player == null || p == null) return false;
        int npcId = TriggerCamera.NpcTargetId;
        Node3D root = Ms2.Ui.CameraMoveTarget.Of(cameraTargetNone, npcId, cameraTargetOther != null) switch
        {
            Ms2.Ui.CameraMoveTarget.Kind.Npc => ObjectModel?.Invoke(npcId),
            Ms2.Ui.CameraMoveTarget.Kind.Other => cameraTargetOther.Model?.Invoke(),
            Ms2.Ui.CameraMoveTarget.Kind.OwnPlayer => player,
            _ => null,
        };
        if (root == null || !IsInstanceValid(root)) return false;
        // FUN_141b6efc0's model root (the skeleton's parent, in the nif's Z-up frame); a target with no built model has none,
        // and the client returns with attachToNode (:2230-2233), so no path starts.
        var model = Net.EffectAttach.SkeletonOf(root)?.GetParentOrNull<Node3D>();
        if (model == null) return false;
        if (!cameraMovePaths.TryGetValue(p.FilePath, out var path))
            cameraMovePaths[p.FilePath] = path = Ms2.Formats.World.ActionCameraPath.Load(packs, new Ms2.Formats.World.ActionCameraData("", p.FilePath, false, 0f), cameraMoveSpec);
        return TriggerCamera.StartMove(p, startDelay, path, model);
    }

    /// <summary>
    /// CameraMgr::FUN_140af1f70 (camera.cpp:2318-2379), after the mode's frame and its shakes (CameraMgr::Update, :826-839):
    /// a running camera path places the shown camera and its fov (the mode's vfunc_11); at its end the fov the field had
    /// comes back (m_effect.m_fFOV, the trigger camera's when it places the camera). While the fly-by or action mode runs
    /// (m_108 off, <see cref="World.TriggerCamera.MoveAllowed"/>) the path only keeps its time.
    /// </summary>
    void MoveCamera(float dt)
    {
        var step = TriggerCamera.MoveFrame(dt, out var shown, out var fov);
        bool ended = (step & World.TriggerCamera.MoveStep.Ended) != 0;
        if ((step & World.TriggerCamera.MoveStep.Placed) != 0)
        {
            camera.GlobalTransform = shown;
            if (!ended && fov is { } f && camera.Fov != f) { camera.Fov = f; RasterOrigin(); }
            CameraAtPlacedView = false;
            cameraMoveShown = true;
            CameraMoves++;
        }
        if (ended)
        {
            MoveFovBack();
            if ((step & World.TriggerCamera.MoveStep.Detached) != 0) SetCameraTarget(null, snap: true);   // CameraMgr::FUN_140af1f70 (camera.cpp:2326): SetTarget(local player, 1)
        }
    }

    /// <summary>
    /// The fov the field had, back after the path placed the camera (m_effect.m_fFOV, camera.cpp:2324/2372): at the path's
    /// end, and also when another stop took the path first (a trigger camera's start, a new move). The client's
    /// FUN_140af1a90 gives the follow mode no fov back then (only a remembered setting, :1674-1682), so the path's last fov
    /// stayed on the follow view; here the follow view gets its own back.
    /// </summary>
    void MoveFovBack()
    {
        cameraMoveShown = false;
        float back = TriggerCamera?.Shown?.Fov ?? modeFov;
        if (camera.Fov != back) { camera.Fov = back; RasterOrigin(); }
    }

    /// <summary>Frames a cameraMove part's path placed the camera (<see cref="MoveCamera"/>).</summary>
    public int CameraMoves { get; private set; }
    bool triggerCameraShown;   // the trigger camera placed the camera last frame
    bool cameraMoveShown;      // a camera path placed the camera and has not given the fov back

    Vector3 followCameraEuler;   // CTargetCameraMode::m_setting.m_18, kept separate from active mode's player.CameraEuler (MyPC::m_posBF4)

    /// <summary>The follow mode's setting as CameraMgr reads it: the camera's fov, the CCameraMode near and far
    /// (cameramode.cpp:305-307), the placed eye and the follow camera's euler, in MS2 axes.</summary>
    World.CameraSetting World.ITargetCamera.Setting => new()
    {
        Fov = modeFov, DofNear = 250, DofFar = 18000,
        Position = zoom.PlacedEye is { } e ? new Vector3(e.X, -e.Z, e.Y) : default,
        Rotation = followCameraEuler,
    };

    /// <summary>CameraMgr::SetMode (camera.cpp:2076-2081): the target's current position raised by vfunc_27 plus the
    /// follow eye offset (FUN_14183c370), in MS2 axes.</summary>
    Vector3? World.ITargetCamera.FollowEyeAtTarget()
    {
        if (CameraTarget is not { } p) return null;
        float ms2yaw = Mathf.DegToRad(cam.HAngleDeg + 180f) + camYaw;
        zoom.Place(new System.Numerics.Vector3(p.X, p.Y, p.Z), zoom.Distance, ms2yaw, out var eye, out _, out _);
        return new Vector3(eye.X, -eye.Z, eye.Y);
    }

    /// <summary>
    /// MyPC::FUN_141528e50 (@0x141528e50, mypc.cpp:2773-2788): when a same-field portal warp arrives in follow mode (2)
    /// with bFlyCamera set, start a linear fly-by from the current camera setting to the new follow position over
    /// (oldPos - newPos).Length() / CameraVelocityInPortalMove seconds.
    /// </summary>
    void StartPortalFlyBy(Vector3 oldMs2, Vector3 newMs2)
    {
        float dist = (oldMs2 - newMs2).Length();
        FollowFlyBy(portalCamVelocity > 0f ? dist / portalCamVelocity : 0f);
    }

    /// <summary>MyPC::FUN_14152a700's end in the follow mode (mypc.cpp:3837-3850), after the target is the own pc again: the fly-by from
    /// the construction guide back to the pc (<see cref="Ms2.Ui.GuideCameraFocus.FlyBackSeconds"/>, MS2 positions). Returns its
    /// seconds, 0 for none.</summary>
    public float GuideCameraFlyBack(Ms2.Ui.GuideCameraFocus focus, Ms2.Ui.GuideCameraFocus.Step step, System.Numerics.Vector3 pcMs2, System.Numerics.Vector3 guideMs2)
    {
        focus.GuideVelocity = guideCamVelocity;
        float dur = focus.FlyBackSeconds(step, CameraModeType == World.TriggerCamera.Target, pcMs2, guideMs2);
        return FollowFlyBy(dur) ? dur : 0f;
    }

    /// <summary>The follow mode's fly-by of kind 1 the client starts after it moved the target (mypc.cpp:2773-2788, :3842-3850):
    /// from and to the current camera setting, SetFlyBy(1, 1) and SetMode(2, 1). False when the follow camera is not up or there is
    /// no time to fly.</summary>
    bool FollowFlyBy(float dur)
    {
        if (TriggerCamera == null || TriggerCamera.ModeType != World.TriggerCamera.Target) return false;
        if (freeCameraOn || freeCameraPending || photoModeOn || photoModePending || homeCameraOn || homeCameraPending != null) return false;
        if (dur <= 1e-4f) return false;
        var cur = ((World.ITargetCamera)this).Setting;
        if (shownCam is { } sc)
        {
            var pose = PoseOf(sc);
            cur.Position = new Vector3(pose.Position.X, pose.Position.Y, pose.Position.Z);
            cur.Rotation = new Vector3(pose.Rotation.X, pose.Rotation.Y, pose.Rotation.Z);
        }
        var fb = new World.CameraFlyBy { Kind = 1, Duration = dur, From = cur, To = cur };
        TriggerCamera.SetFlyBy(fb, 1, 1f);
        TriggerCamera.SetMode(World.TriggerCamera.Target, true);
        return true;
    }

    static System.Numerics.Vector3 ToMs2(Vector3 g) => new(g.X, -g.Z, g.Y);

    // a Godot camera transform as a camera pose in MS2 axes: its eye and the euler of the eye toward a point it looks at
    static Ms2.Ui.CameraPose PoseOf(Transform3D t)
    {
        var e = ToMs2(t.Origin);
        var l = ToMs2(t.Origin - t.Basis.Z * 1000f);
        var (x, y, z) = Ms2.Net.CameraMath.Euler(e.X, e.Y, e.Z, l.X, l.Y, l.Z);
        return new Ms2.Ui.CameraPose(e, new System.Numerics.Vector3(x, y, z));
    }

    /// <summary>The follow mode as the local mode's constructor reads it (localtargetcameramode.cpp:98-129): its yaw (m_68)
    /// and angle from the up axis (m_6c), distance, the shown camera as its setting (vfunc_39 puts m_c0 there), the look
    /// point (m_78), the shown and placed cameras, the loose and the zoom range and heights.</summary>
    Ms2.Ui.LocalCameraPrev World.ILocalCameraFollow.LocalPrev
    {
        get
        {
            // On entry without a hand-over the follow mode's shown and placed cameras are its own last setting
            // (CTargetCameraMode::vfunc_6 @0x14183a260, targetcameramode.cpp:136-171), not the camera on screen: right after
            // a cut scene that one is still the trigger camera's.
            var euler = followCameraEuler;
            var placed = zoom.PlacedEye is { } e
                ? new Ms2.Ui.CameraPose(new System.Numerics.Vector3(e.X, -e.Z, e.Y), new System.Numerics.Vector3(euler.X, euler.Y, euler.Z))
                : PoseOf(shownCam ?? camera.GlobalTransform);
            var shown = shownCam is { } s ? PoseOf(s) : placed;
            return new Ms2.Ui.LocalCameraPrev
            {
                Type = World.TriggerCamera.Target,
                Yaw = CameraYaw, Pitch = zoom.PlacedPitch, Distance = zoom.Distance,
                Setting = new Ms2.Ui.LocalCameraSetting(modeFov, 250, 18000, shown.Position, shown.Rotation),
                Center = zoom.Look is { } l ? new System.Numerics.Vector3(l.X, -l.Z, l.Y) : shown.Position,
                Shown = shown,
                Placed = placed,
                LooseFinal = looseFinal, LooseNow = looseNow, LooseUpdate = looseUpdate,
                Nearest = TargetCameraZoom.Nearest, Farthest = zoom.MaxZoom,
                ZoomOutHeight = zoom.Setting.ZoomOutHeightOffset, ZoomInHeight = zoom.Setting.ZoomInHeightOffset,
                VAngleDeg = zoom.Setting.VAngleDeg, ExtraDistance = zoom.ExtraDistance,
            };
        }
    }

    float World.ILocalCameraFollow.FollowDistance => zoom.Distance;
    (float Yaw, float PlayerHeight) World.ILocalCameraFollow.FieldView => (Mathf.DegToRad(cam.HAngleDeg + 180f), ExtraDistance());

    void World.ILocalCameraFollow.TakeShown(Ms2.Ui.CameraPose shown)
    {
        var p = shown.Position; var r = shown.Rotation;
        shownCam = new World.CameraSetting { Position = new Vector3(p.X, p.Y, p.Z), Rotation = new Vector3(r.X, r.Y, r.Z) }.Transform();
        zoom.HandOver();            // m_f8 = 1
        cutting = false;            // the follow camera eases on from the local mode's shown camera itself
        ResetPullIn();              // not in the original: a pull from before the local mode does not carry over
    }

    void World.ILocalCameraFollow.EnterFollow()
    {
        cutting = false;            // a cut blend not yet ended stops; SoftenCut starts the next one
        if (!zoom.Enter()) return;  // m_f8: the local mode's hand-over keeps m_50 and the shown camera
        shownCam = null;            // m_f0 = 0: the next pass takes the placed camera
        camBlending = false;        // m_fc = 0: no near-settle blend
        camBlendTime = 0;           // m_100 = 0: its timer
        // m_9c / m_a0 / m_a4 start again. Deviation: the client takes the constants unscaled here (m_1a80 / m_1ad8 / m_1b30),
        // dropping the camera option's speed until the next field load or option save; ours keeps the option's scale
        SetLoose(looseScale);
    }

    /// <summary>The smooth_camera_cuts option: a cut back to the follow camera (the shown camera dropped, m_f0 = 0) blends
    /// from the camera shown now, and the follow ease starts at its final loose instead of the client's slow restart.</summary>
    void World.ILocalCameraFollow.SoftenCut()
    {
        if (!Settings.SmoothCameraCuts || shownCam != null || camera == null || !camera.IsInsideTree()) return;
        cutFrom = camera.GlobalTransform;
        cutElapsed = cutWeight = 0;
        cutting = true;
        looseNow = looseFinal;
    }

    void World.ILocalCameraFollow.Retarget(float? distance)
    {
        cutting = false;            // a user's angle change (ChangeCameraAngle) stays a cut
        shownCam = null;            // m_f0 = 0: the next pass takes the placed camera
        camBlending = false;
        camYaw = 0;                 // m_68 = m_48, the field's yaw
        zoom.ExtraDistance = ExtraDistance();   // vfunc_24 (targetcameramode.cpp:373)
        zoom.SetView(distance ?? zoom.MaxZoom, null);   // vfunc_24: m_50 = m_54
    }

    /// <summary>
    /// CameraMgr::FUN_140a38d60, the camera's target, where the follow camera looks, the listener stands and effects measure
    /// their view distance from: the own player, or the watched pc while the party spectate runs; null without one (the own
    /// player out of the tree, the watched pc gone or hidden).
    /// </summary>
    public Vector3? CameraTarget =>
        cameraTargetNone ? null
        : cameraTargetOther != null ? cameraTargetOther.Position()
        : player != null && IsInstanceValid(player) && player.IsInsideTree() ? player.ShownPosition : null;

    /// <summary>The camera's target other than the own player (<see cref="SetCameraTarget"/>), null for the own player or none.</summary>
    public OtherCameraTarget CameraTargetOther => cameraTargetNone ? null : cameraTargetOther;

    /// <summary>A camera target other than the own player: its place in the game's axes (vfunc_17), its rotation z in degrees
    /// (vfunc_20), the local trigger cameras' turn (vfunc_21 with SetTargetYaw) and SetTarget's FUN_1416781a0 (the camera
    /// mode type on the pc); the getters give null once the pc is gone and the setters then do nothing.</summary>
    public sealed record OtherCameraTarget(Func<Vector3?> Position, Func<float?> RotZ, Action<float> SetRotZ, Action<int> SetCameraMode)
    {
        /// <summary>The other pc the camera targets (FUN_140a38d60), for its turn gate; null: not a pc.</summary>
        public Func<Net.RemotePc> Pc { get; init; }
        /// <summary>FUN_141b6efc0 of the target: its drawn model's node, the parent of a cameraMove part's path; null without one.</summary>
        public Func<Node3D> Model { get; init; }
    }

    /// <summary>PCBase::vfunc_68's turn gate for another pc (pcbase.cpp:1864-1869, <see cref="Ms2.Net.Replay.RemotePcStates.CameraLetsTurn"/>):
    /// in the local camera mode only the camera's target turns, and only when the running setup lets it move.</summary>
    public bool RemoteCameraLetsTurn(Net.RemotePc pc)
    {
        int mode = CameraModeType;
        if (mode != Ms2.Net.Replay.RemotePcStates.LocalTargetCameraMode) return true;   // the usual case: no target lookup
        bool target = !cameraTargetNone && cameraTargetOther?.Pc?.Invoke() is { } t && t == pc;
        return Ms2.Net.Replay.RemotePcStates.CameraLetsTurn(mode, target, TriggerCamera?.AllowsMove ?? true);
    }

    /// <summary>The current camera mode's type (vfunc_1): the free camera, the home camera, else the trigger camera's mode
    /// (the follow mode 2 when it runs none).</summary>
    public int CameraModeType =>
        freeCameraOn ? ToolCameraMode.ModeId : homeCameraOn ? HomeCameraMode.ModeId : TriggerCamera?.ModeType ?? World.TriggerCamera.Target;

    /// <summary>
    /// CTriggerService::FUN_141863460 (@0x141863460, triggerservice.cpp:857-881) -> CameraMgr::SetMode(2, bFade)
    /// (camera.cpp:1997-2065): replaces whichever mode is active — including free (mode 6) and home (mode 0x11) camera
    /// modes — with the follow mode (2), then resets the trigger camera.
    /// </summary>
    public void ResetTriggerCamera(float seconds)
    {
        freeCameraPending = false;
        freeCameraOn = false;
        photoModePending = false;
        photoModeOn = false;
        homeCameraPending = null;
        homeCameraOn = false;
        otherModeFarthest.Clear();   // SetMode(2): the follow mode is current
        shownCam = null;
        camBlending = false;
        ResetCameraBlend();
        Triggers?.ResetCamera(seconds);
        TriggerCamera?.ClearNpcTarget();
    }

    const uint BeautyRayGroups = 0x201;
    readonly RayQuery beautyRay = RayQuery.CastRay(BeautyRayGroups);

    /// <summary>BeautyShopScene.ComputePlayerPosition's ground cast: 100,000 straight down from <paramref name="from"/> (MS2
    /// axes) on groups 0x201, the body <paramref name="self"/> left out; the hit in MS2 axes, null on none. Split as
    /// RayQuery.NearestDown does, so a mesh floor up to 1 below the point (the NPC's Z) is hit as the client's CastRay hits it.</summary>
    static System.Numerics.Vector3? BeautyGround(RayQuery ray, PhysicsDirectSpaceState3D space, System.Numerics.Vector3 from, Rid self) =>
        ray.NearestDown(space, new Vector3(from.X, from.Z, -from.Y), 100000f, self, BeautyRayGroups) is { } h ? ToMs2(h.Position) : null;

    World.CameraSetting? beautyHomeSaved;

    /// <summary>
    /// UISceneGameBeautyShop::FUN_141ac8e90 (@0x141ac8e90, uiscenegame.cpp:650-686), RestoreFollowCamera (@0x141ac8660, :538)
    /// and SetBeautyShopCamera (@0x141ac87b0, :561): positions the player at the salon portal or 100 units in front of the
    /// NPC, faces south (0, -1, 0), and flies the camera over 0.8s into Lock mode (4).
    /// </summary>
    public void EnterBeautyShopCamera(int portalId, uint npcId)
    {
        if (player == null || !IsInstanceValid(player) || TriggerCamera == null) return;
        System.Numerics.Vector3? portalPos = null;
        if (portalId != 0 && Net.LiveSession.Instance?.Portals?.ById(portalId) is { HasEntity: true } portal)
            portalPos = new System.Numerics.Vector3((float)portal.Position.X, (float)portal.Position.Y, (float)portal.Position.Z);
        System.Numerics.Vector3? npcPos = npcId > 0 ? ObjectPosition?.Invoke((int)npcId) : null;
        World.CameraSetting cur;
        if (homeCameraOn)
        {
            var pose = PoseOf(shownCam ?? camera.GlobalTransform);
            cur = new World.CameraSetting
            {
                Fov = modeFov, DofNear = 250, DofFar = 18000,
                Position = new Vector3(pose.Position.X, pose.Position.Y, pose.Position.Z),
                Rotation = new Vector3(pose.Rotation.X, pose.Rotation.Y, pose.Rotation.Z),
            };
            beautyHomeSaved = cur;
        }
        else
        {
            cur = TriggerCamera.Current;
            beautyHomeSaved = null;
        }
        var playerMs2 = ToMs2(player.GlobalPosition);
        var camPosMs2 = new System.Numerics.Vector3(cur.Position.X, cur.Position.Y, cur.Position.Z);
        var space = GetWorld3D()?.DirectSpaceState;
        System.Numerics.Vector3? moved = space == null ? null : Ms2.Ui.Hud.BeautyShopScene.ComputePlayerPosition(
            playerMs2, camPosMs2, portalPos, npcPos, from => BeautyGround(beautyRay, space, from, player.GetRid()));
        if (moved is { } dst)
        {
            player.GlobalPosition = new Vector3(dst.X, dst.Z, -dst.Y);
            playerMs2 = dst;
        }
        player.SetRotZ(0f);   // RestoreFollowCamera (:543): face (0, -1, 0) in MS2 axes
        player.EnterWaitingSelect();   // RestoreFollowCamera (:544): pPlayer->vfunc_59(0xe, 0, 0, 0)
        var curRot = new System.Numerics.Vector3(cur.Rotation.X, cur.Rotation.Y, cur.Rotation.Z);
        bool homeTopDown = homeCameraOn && MathF.Abs(homeCamera.Up.Z) < 0.5f;
        var (eye, rot, _) = Ms2.Ui.Hud.BeautyShopScene.ComputeCameraPose(playerMs2, curRot, homeTopDown);
        var to = cur;
        to.Position = new Vector3(eye.X, eye.Y, eye.Z);
        to.Rotation = new Vector3(rot.X, rot.Y, rot.Z);
        var fb = new World.CameraFlyBy { Kind = 1, Duration = Ms2.Ui.Hud.BeautyShopScene.EnterFlyDuration, From = cur, To = to };
        TriggerCamera.SetFlyBy(fb, 1, 1.0f);
        TriggerCamera.SetMode(World.TriggerCamera.Lock, false);
    }

    /// <summary>
    /// UISceneGameBeautyShop::FUN_141ac8710 (@0x141ac8710, uiscenegame.cpp:549) and FUN_141ac8900 (@0x141ac8900, :582):
    /// faces the player south (0, -1, 0) and flies the camera over 1.0s back to the home camera (0x11, keep=false) when
    /// in a home or to the follow mode (2, keep=true) otherwise.
    /// </summary>
    public void LeaveBeautyShopCamera()
    {
        if (player != null && IsInstanceValid(player))
        {
            player.SetRotZ(0f);
            player.LeaveWaitingSelect();   // FUN_141ac8710 (:554-555): sub 0x4d, then vfunc_59(1, 0, 0, 0)
        }
        if (TriggerCamera == null) return;
        var (mode, keep) = Ms2.Ui.Hud.BeautyShopScene.LeaveCameraTarget(homeCameraOn);
        if (mode == HomeCameraMode.ModeId && beautyHomeSaved is { } hs)
        {
            var fb = TriggerCamera.MakeFlyBy(Ms2.Ui.Hud.BeautyShopScene.LeaveFlyDuration, hs);
            TriggerCamera.SetFlyBy(fb, 1, 1.0f);
            TriggerCamera.SetMode(World.TriggerCamera.Target, keep: false);   // when the fly-by finishes, UpdateCamera resumes UpdateHomeCamera (mode 0x11)
            beautyHomeSaved = null;
        }
        else
        {
            var fb = TriggerCamera.MakeFlyBy(Ms2.Ui.Hud.BeautyShopScene.LeaveFlyDuration, TriggerCamera.TargetSetting);
            TriggerCamera.SetFlyBy(fb, 1, 1.0f);
            TriggerCamera.SetMode(World.TriggerCamera.Target, keep);
        }
    }

    /// <summary>UICameraEditDialog close restore (FUN_140ad4ff0): updates the active beauty lock/fly-by FOV without altering follow modeFov.</summary>
    public void RestoreBeautyShopCameraFov(float fov) => TriggerCamera?.SetActiveFov(fov);

    /// <summary>
    /// CameraMgr::SetTarget (@0x140aeaf40, camera.cpp:882-900): FUN_1416781a0(0) on the old target, the target kept, the current
    /// mode's vfunc_24, then FUN_1416781a0(mode type) on the new target. FUN_1416781a0 (pcbase.cpp:2163) is the pc's m_unk_c00,
    /// which a remote pc's sync also sets (<see cref="Ms2.Net.Replay.RemotePcStates.SetCameraMode"/>); the own pc's is read
    /// only for modes 9, 10, 0xe and 0x11 (pcbase.cpp:1312, 1335, 2599, mypc.cpp:2957, cubecraft_1.cpp:853,
    /// motioncontroller.cpp:137, 192), which the spectate's target modes are not, so the own pc keeps none.
    /// vfunc_24 runs only with a target and snap (n != 0): the follow mode's (CTargetCameraMode, targetcameramode.cpp:363-389)
    /// sets the farthest zoom, the field's yaw and places the eye at once (<see cref="World.ILocalCameraFollow.Retarget"/>); the
    /// home mode's (CHomeCameraMode, homecameramode.cpp:374-400) does the same with its own axes
    /// (<see cref="HomeCameraMode.Retarget"/>); a trigger camera's (CLocalTargetCameraMode, localtargetcameramode.cpp:333-341)
    /// leaves the follow mode as it was. Without snap the next passes ease the eye over to the new target.
    /// <paramref name="other"/> null is the own player.
    /// STILL-OPEN: the free camera (tool mode) is a debug view and gets no snap.
    /// </summary>
    public void SetCameraTarget(OtherCameraTarget other, bool snap)
    {
        if (!cameraTargetNone) cameraTargetOther?.SetCameraMode(0);
        cameraTargetOther = other;
        cameraTargetNone = false;
        if (snap && CameraTarget is { } p && !freeCameraOn)
        {
            if (homeCameraOn)
            {
                if (homeCameraPending == null)
                {
                    homeCamera.Retarget(new System.Numerics.Vector3(p.X, p.Y, p.Z));
                    shownCam = null;     // m_c0 = 0: the next shown camera is the placed one
                    camBlending = false; // m_b0 = 0, m_b8 = 0
                }
            }
            else if ((TriggerCamera?.ModeType ?? World.TriggerCamera.Target) == World.TriggerCamera.Target)
                ((World.ILocalCameraFollow)this).Retarget(null);
            else TriggerCamera?.RetargetMode();   // the boss and the look-center mode's vfunc_24
        }
        other?.SetCameraMode(CameraModeType);
    }

    bool cameraOffOwnPlayer;

    /// <summary>The camera's target is not the own player (the spectate's watched pc, LocalCamera NPC target m_ae0, or none).</summary>
    public bool CameraOffOwnPlayer => cameraTargetNone || cameraTargetOther != null || cameraOffOwnPlayer || (TriggerCamera?.NpcTargetId ?? 0) != 0;

    /// <summary>CameraMgr::SetTarget(0, 0): no target (FUN_1416781a0(0) on the old one); the follow camera holds where it is
    /// and the listener stays.</summary>
    public void ClearCameraTarget()
    {
        if (!cameraTargetNone) cameraTargetOther?.SetCameraMode(0);
        cameraTargetNone = true;
    }

    /// <summary>The camera's target (<see cref="CameraTarget"/>: the own player, or the watched pc while the party spectate
    /// runs), as CLocalTargetCameraMode reads it (FUN_140a38d60, localtargetcameramode.cpp:167-199, 415-417).</summary>
    System.Numerics.Vector3? Ms2.Ui.ILocalCameraTarget.Position =>
        CameraTarget is { } t ? ToMs2(t) : null;
    bool Ms2.Ui.ILocalCameraTarget.IsPc => true;
    /// <summary>The camera target's rotation (vfunc_20, its z the facing in 0 .. 360) and the local camera's turn of it
    /// (vfunc_21 with SetTargetYaw, localtargetcameramode.cpp:267-269, 291-293): the own player's, or the watched pc's while
    /// the spectate runs; with no target 0 and no turn (the local camera reads neither then).</summary>
    System.Numerics.Vector3 Ms2.Ui.ILocalCameraTarget.Rotation
    {
        get => new(0, 0, cameraTargetNone ? 0
            : cameraTargetOther != null ? Mathf.PosMod(cameraTargetOther.RotZ() ?? 0, 360f)
            : player == null ? 0 : Mathf.PosMod(player.FacingRotZ, 360f));
        set
        {
            if (cameraTargetNone) return;
            if (cameraTargetOther != null) cameraTargetOther.SetRotZ(value.Z);
            else player?.SetRotZ(value.Z);
        }
    }
    bool Ms2.Ui.ILocalCameraTarget.LocalCamerasOn => TriggerCamera?.LocalCamerasOn ?? false;
    bool Ms2.Ui.ILocalCameraTarget.BoxContains(int boxId, System.Numerics.Vector3 p) => Triggers?.Contains(boxId, p) ?? false;
    bool Ms2.Ui.ILocalCameraTarget.BoxContains(int boxId, System.Numerics.Vector3 p, float margin) => Triggers?.Contains(boxId, p, margin) ?? false;

    /// <summary>CTargetCameraMode m_6c: the camera's angle from the up axis in radians, as last placed.</summary>
    public float CameraPitch => zoom.PlacedPitch;
    /// <summary>The camera mode's position (m_setting.m_c = m_c0.m_pos): the placed eye before the shown camera's easing.</summary>
    public Vector3? CameraEye => zoom.PlacedEye is { } e ? new Vector3(e.X, e.Y, e.Z) : null;
    /// <summary>CTargetCameraMode m_68: the camera's yaw in radians (hangle + 180 plus the Ctrl+arrow turn); the eye sits at
    /// (d sin yaw, d cos yaw) from the target in MS2 axes.</summary>
    public float CameraYaw { get; private set; }

    /// <summary>
    /// The client draws the world with D3D9 (NiDX9Renderer::Do_SetCameraData: CameraService's symmetric frustum, vertical FOV,
    /// aspect W/H, no half-pixel term), and D3D9 puts pixel centres on whole coordinates, where Vulkan puts them at +0.5: the
    /// client's world lands half a pixel right and down of the same projection here. The same frustum, as a Frustum
    /// projection whose window is moved half a pixel left and up, reproduces that raster. Fov stays the client's value, and
    /// the client-side uses of the frustum (NearPlaneBlocked) keep the symmetric one. The window follows the camera's
    /// current Near and Fov: a scene that changes either after the field camera is made calls this again.
    /// </summary>
    protected void RasterOrigin()
    {
        // the chosen resolution's pixels: the emulated content's on the root (its render target is the screen's while the UI
        // is drawn at the screen's pixels, ScreenMode.ContentRatio), else the viewport's own
        var vp = GetViewport();
        float h = vp == GetTree().Root && ScreenMode.Emulated is { } emulated ? emulated.Y : vp.GetTexture().GetHeight();
        if (h <= 0) return;
        float size = 2f * camera.Near * Mathf.Tan(Mathf.DegToRad(camera.Fov) * 0.5f);   // the near-plane height (keep height)
        float px = size / h;
        camera.Projection = Camera3D.ProjectionType.Frustum;
        camera.Size = size;
        camera.FrustumOffset = new Vector2(-0.5f * px, 0.5f * px);
        FitSunBlur();   // every fov change and view resize comes through here
    }

    /// <summary>The half width and half height of the near plane the blocked check casts from: CTargetCameraMode::vfunc_38
    /// (targetcameramode.cpp:732-736) takes the frustum's near plane and aspect with tan of the whole FOV, not its half,
    /// so its points lie outside the drawn near plane. The FOV is the mode's setting (FUN_140ad4b30, m_setting.m_0,
    /// cameramode.h:193; targetcameramode.cpp:733), which is the field's camera FOV scaled by the camera option's fov step,
    /// not the live camera's: a cut scene's FOV or an easing one does not move these points.</summary>
    public Vector2 BlockedCheckHalfExtents()
    {
        var (hw, hh) = Ms2.Formats.Options.CameraOptions.BlockedCheckHalfExtents(
            modeFov, baseModeFov, Settings.CameraFovOffset,
            GetViewport().GetVisibleRect().Size.Aspect(), camera.Near);
        return new Vector2(hw, hh);
    }

    /// <summary>The client's nine points of the near plane (corners, edge midpoints between them) each cast to the target
    /// and back; a hit both ways, or a hit from the target side alone, means the view is blocked.</summary>
    bool NearPlaneBlocked(Transform3D pose, Vector3 look)
    {
        var eye = pose.Origin;
        var fwd = -pose.Basis.Z.Normalized();
        var right = pose.Basis.X.Normalized();
        var up = pose.Basis.Y.Normalized();
        float near = camera.Near;
        var half = BlockedCheckHalfExtents();
        var c = eye + fwd * near;
        Vector3 hx = right * half.X, hy = up * half.Y;
        Span<Vector3> p = stackalloc Vector3[9];
        p[0] = c - hx + hy; p[1] = c + hx + hy; p[2] = c - hx - hy; p[3] = c + hx - hy;
        p[4] = (p[0] + p[3]) * 0.5f; p[5] = (p[0] + p[1]) * 0.5f; p[6] = (p[0] + p[2]) * 0.5f;
        p[7] = (p[1] + p[3]) * 0.5f; p[8] = (p[2] + p[3]) * 0.5f;
        var skip = player.GetRid();
        foreach (var from in p)
        {
            if (!occRay.Cast(this, from, look, skip, out var at))
            {
                if (occRay.Cast(this, look, from, skip, out _)) return true;
            }
            else
            {
                // the back cast from the hit runs the whole corner-to-target length, past the corner
                // (targetcameramode.cpp:768-772, homecameramode.cpp:622-626)
                var dir = (from - look).Normalized();
                var to = at + dir * from.DistanceTo(look);
                // The back cast starts on the face the front ray hit, and Godot reports that shape again at distance 0 (and
                // a grid neighbour sharing the face too). PhysX ignores a box whose ray starts inside it, on the face included
                // ("Rays starting from inside the box are ignored", NxIntersectionSegmentBox.h:81); the restored client's
                // view at such a spot does not change either. So a hit at the start point does not count, whatever shape it
                // is: the cast goes on from just past it, and any shape behind still blocks.
                bool back = occRay.Cast(this, at, to, skip, out var backAt);
                if (back && backAt.DistanceTo(at) < StartEps) back = occRay.Cast(this, at + dir * StartEps, to, skip, out _);
                if (back) return true;
            }
        }
        return false;
    }

    const float StartEps = 0.01f;

    public override void _UnhandledInput(InputEvent e)
    {
        if (Ms2.Ui.InputBlock.SceneHeld) return;       // no field under a move's loading screen or a lost connection
        if (e is InputEventMouseButton mb && mb.Pressed)
        {
            if (Ui.HudScene.PadWheelSending) return;   // cursor-mode right-stick scroll drives UI only, never zooms the 3D camera
            if (Ui.As3View.AnyMouseOverUi(GetViewport())) return;   // the UI movie's sampled flag (FUN_1422aeed0(2)) holds the wheel from the game
            // CameraMgr::FUN_140aea7f0 (camera.cpp:1912-1915) skips every mode's vfunc_9, where the camera reads the wheel, while a text field
            // has the focus (FUN_14116d7a0(0xb)); a wheel turn keeps the focus (only a left press moves it), so it zooms nothing then
            if (Ms2.Ui.InputBlock.TextFieldFocused()) return;
            // GetMouseDelta gives the wheel as 0 while the UI service holds it (CUIService::FUN_141adbd10): a window with the
            // skill channel (bank, trade, black market, ...), or the build palette's mode 1, where the wheel moves the
            // construction cursor only
            if (Ms2.Ui.InputBlock.WheelHeld(Net.LiveSession.Instance?.CubeKeys)) return;
            // Unk_PCMove::IsActionKeyDown: wheel forward reads as zoom in (300008), back as zoom out (300009), for the one
            // frame whose mouse delta holds it; zoom in wins when both come in one frame. Each notch is counted, so a fast
            // turn at a low frame rate zooms as far as at 60 fps (WheelNotches)
            if (mb.ButtonIndex != MouseButton.WheelUp && mb.ButtonIndex != MouseButton.WheelDown) return;
            if (zoomInput == 0) wheelIn = wheelOut = 0;   // a new frame's notches
            if (mb.ButtonIndex == MouseButton.WheelUp) { zoomInput = 1; wheelIn++; }
            else { wheelOut++; if (zoomInput != 1) zoomInput = -1; }
        }
        else if (e is InputEventMouseMotion mm && (freeCameraOn || freeCameraPending || photoModeOn || photoModePending))
        {
            // the camera speed options: scaled, and the vertical move flipped when inverted (both plain by default)
            int pct = Settings.CameraMouseSensitivity;
            freeMouseX += Ms2.Formats.Options.CameraSensitivity.MouseDelta(mm.Relative.X, pct, false);
            freeMouseY += Ms2.Formats.Options.CameraSensitivity.MouseDelta(mm.Relative.Y, pct, Settings.CameraMouseInvertY);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (player == null) return;
        if (shotDir != null)                     // otherwise Player reads the keyboard (Movement.MoveInput)
        {
            player.ScriptDriven = true;
            RunScript((float)delta);
        }
    }

    // the enter pass of the reaction props (WorldService update, worldservice_1.cpp:10684-10776): a door opens while a player is in its box
    readonly Ms2.Ui.ReactionDoors reactionDoors = new();
    readonly List<Vec3> reactionPlayers = new();

    void BindReactionDoors(FieldMap map, IReadOnlyDictionary<FieldEntity, World.FieldNpcs.TriggerActor> actors)
    {
        reactionDoors.Clear();
        reactionDoors.AttachField(map.Entities);
        reactionDoors.Play = (d, seq) => { if (actors.TryGetValue(d.Entity, out var a)) a.PlayAnimation(seq); };
    }

    void StepReactionDoors()
    {
        if (reactionDoors.Doors.Count == 0) return;
        reactionPlayers.Clear();
        if (player != null) { var g = player.GlobalPosition; reactionPlayers.Add(new(g.X, -g.Z, g.Y)); }   // field space (z up)
        Net.LiveSession.Instance?.AddPcPositions(reactionPlayers);
        reactionDoors.Step(Time.GetTicksMsec() / 1000.0, reactionPlayers);
    }

    public override void _Process(double delta)
    {
        Ui.PerfLog.Frame("field");                 // MS2_PERF: frame time and draw calls also without the HUD
        if (dayNightOn) StepDayNight(delta);
        PlotMarks?.Tick(delta * 1000.0);   // CubeMapInformationService OnTick's FUN_1410ca170 marks
        if (skySight != null && !skyIn) skyIn = skySight.Poll();
        if (lampGrid != null)
        {
            FieldLights.PollLattice(lampGrid);   // the lamps' left-out light, baked on a worker from the dusk
            FieldLights.CycleLamps(lampGrid, FrameRateClock.ShaderTime);
        }
        FieldLights.TickEffects((float)delta);
        StepReactionDoors();
        if (devBreakables != null)
        {
            // offline (MS2_BREAKABLE_STATE) the markers run on the local clock, as the session's do on the server tick (RemoteLayer)
            uint now = (uint)Time.GetTicksMsec();
            devBreakables.UpdateOnce(Engine.GetProcessFrames(), now, unchecked((int)now));   // done already when MarkerStep ran first
        }
        if (player != null)
        {
            // CTargetCameraMode::vfunc_9 (@0x14183b270, targetcameramode.cpp:310) reads Ctrl and the arrows with
            // CInputKeyHandler::IsKeyDown(key, bDebugOnly = true, 0), and IsKeyDown (@0x14116d950) returns false for a
            // debug-only key while IsDebugMode is off, so the camera turns only in debug mode. It does not test the text-field
            // mask (IsKeyDownGated only), so a focused text field does not stop it there either.
            bool bossMode = TriggerCamera?.Boss != null;
            if (bossMode)
            {
                // the boss mode's vfunc_9 is CTargetCameraMode's (@0x14183b270, targetcameramode.cpp:310-331): Ctrl with
                // the digit keys 4 / 5 (scan codes 5 / 6) gives z +1 / -1, with 6 / 7 (7 / 8) y -1 / +1 (both debug-only keys,
                // as above), the held zoom in / out actions x +1 / -1; FUN_140a38d90 hands it to the manager for the mode's frame
                var move = DebugTurnKeys();
                if (zoomInHeld) move.X = 1f;
                else if (zoomOutHeld) move.X = -1f;
                TriggerCamera.SetMove(move);
            }
            else if (TriggerCamera?.LookCenterMode != null)
            {
                // the look-center mode has CTargetCameraMode's vfunc_9 too, and its vfunc_8 zooms and turns as the follow mode's
                // (targetlookcentercameramode.cpp:97-190)
                var move = DebugTurnKeys();
                float wheelScale = 1f, heldScale = 1f;
                SetZoomScales(ref wheelScale, ref heldScale);
                TriggerCamera.LookCenterInput = new Ms2.Ui.TargetLookCenterCamera.Input(ZoomAxis(), WheelNotches(), wheelScale, heldScale, move.Y, move.Z,
                    Settings.CameraZoomNoStop, zoom.ZoomOutScale);
            }
            else if (!Ms2.Ui.InputBlock.SceneHeld && Ms2.Ui.InputKeyHandler.IsKeyDown(Input.IsKeyPressed(Key.Ctrl), debugOnly: true))   // vfunc_8: about one radian a second
            {
                float step = (float)Math.Min(delta, 1.0 / 15);
                if (Input.IsKeyPressed(Key.Left)) camYaw += step;
                if (Input.IsKeyPressed(Key.Right)) camYaw -= step;
                float pitch0 = zoom.Pitch ?? zoom.PitchOf(zoom.Distance);
                if (Input.IsKeyPressed(Key.Up)) zoom.Pitch = Mathf.Clamp(pitch0 + step, 0.15f, 1.57f);
                if (Input.IsKeyPressed(Key.Down)) zoom.Pitch = Mathf.Clamp(pitch0 - step, 0.15f, 1.57f);
            }
            TriggerCamera?.Update((float)delta, zoomInput);
            bool triggerCameraYaw = UsesTriggerCameraYaw(TriggerCamera);
            // non-follow trigger modes either consume the wheel (LocalTarget, LookCenter) or ignore it (Lock/FlyBy/Action/Boss)
            if (triggerCameraYaw) zoomInput = 0;
            Basis? modeShown = null;   // the mode's shown rotation (m_setting.m_18), before a cameraMove path takes the camera
            if (TriggerCamera?.Shown is { } s)
            {
                // a lock, fly-by, action or target sub-mode (CameraMgr::Update, camera.cpp:819-825) places the camera; the follow mode waits
                camera.GlobalTransform = s.Transform();
                modeShown = camera.GlobalBasis;
                // the projection is a Frustum one (RasterOrigin): its window is the near-plane height of the fov, so a new
                // fov takes a new window, else the old fov stays on screen
                if (camera.Fov != s.Fov) { camera.Fov = s.Fov; RasterOrigin(); }
                triggerCameraShown = true;
                CameraAtPlacedView = false;   // the follow view is not shown; Show sets it again when the follow mode places the camera
                if (TriggerCamera.ModeDistance is { } bias) SetFogBias(bias);   // CameraMgr::Update: the mode's m_50 (camera.cpp:828-829)
                if (TriggerCamera.Boss is { } boss)
                {
                    // the boss mode is a CTargetCameraMode: the sync record's camera field is its placed rotation, and the shake
                    // its inherited vfunc_3, which takes the moved eye and clears m_f0 (the next vfunc_39 takes the placed camera)
                    var r = boss.Placed.Rotation;
                    if (player != null) player.CameraEuler = new Vector3(r.X, r.Y, r.Z);
                    if (Net.CameraShakes.Apply(camera, Net.CameraShakes.Now)) boss.PlaceNext();
                }
                else
                {
                    // MyPC::FUN_141524a80 (mypc.cpp:2291-2292, :2330): every camera mode's m_setting.m_18 goes into the sync record
                    if (player != null) player.CameraEuler = s.Rotation;
                    // the shake moves the mode's eye through its vfunc_3 (CameraMgr::FUN_140af1de0, camera.cpp:1687-1706). The fly-by
                    // and action modes take CCameraMode::vfunc_3 (@0x140afd570, cameramode.cpp:97) and set their eye again the next
                    // frame (flybycameramode.cpp:79, actioncameramode.cpp:51); the look-center mode takes its own (@0x140a4dfd0,
                    // targetlookcentercameramode.cpp:371) and its vfunc_39 sets the eye from m_c0 again (:365): for these the shake
                    // is this frame's offset. The local mode inherits CTargetCameraMode::vfunc_3 (@0x14183bcd0), which also clears
                    // m_f0, so its next vfunc_39 takes the placed camera. The lock mode takes CCameraMode::vfunc_3 as well, but its
                    // vfunc_8 (@0x14144fde0, lockcameramode.cpp:27) is empty, so the client keeps every frame's move: the locked eye
                    // walks off by the sum of the waves (a random walk that depends on the frame rate) and stays off after the shake.
                    // Ours shakes around the locked eye and leaves it where the lock put it (a visible client bug, not kept).
                    if (Net.CameraShakes.Apply(camera, Net.CameraShakes.Now)) TriggerCamera.Local?.PlaceNext();
                }
            }
            else
            {
                // the follow mode's fov is set at load and by the option page, so it is put back only when the trigger camera
                // stops placing it
                if (triggerCameraShown) { camera.Fov = modeFov; RasterOrigin(); triggerCameraShown = false; }
                UpdateCamera(delta);
            }
            PullCameraBack();
            if (TriggerCamera?.MoveOn == true) MoveCamera((float)delta);
            else if (cameraMoveShown) MoveFovBack();
            if (triggerCameraYaw && modeShown is { } shownBasis)
            {
                // the move input's camera: MyPC::vfunc_67 (@0x141522CE0, mypc.cpp:1254-1258) and Ridee::vfunc_67 (@0x141706180,
                // ridee.cpp:819-823) take CameraMgr::FUN_140af8290, the active mode's m_setting.m_18 (camera.h:262, cameramode.h:191)
                // for EVERY mode (Lock, FlyBy, Action, LocalTarget, BossTarget, LookCenter), and PCBase::vfunc_67 (@0x14166cf40,
                // pcbase.cpp:1321-1335) moves along its Euler column 0 (the view direction) laid flat. The shake moves only the
                // eye (vfunc_3), and a cameraMove path places the NiCamera, not the mode (camera.cpp:838-839), so neither turns
                // the move. MyPC::vfunc_53 (mypc.cpp:2942-2946) runs in WorldService's actor loop (worldservice_1.cpp:9690-9704)
                // before CameraMgr::Update (:9734-9735): the move takes the last frame's rotation, as ours, whose player steps
                // before the field (priority -1).
                var f = -shownBasis.Z;
                player.CameraYawValid = Ms2.Net.CameraMath.TryMoveYaw(f.X, f.Z, out float moveYaw);
                if (player.CameraYawValid) player.CameraYaw = moveYaw;
            }
            // the listener at the camera target, turned as the camera (soundservice.cpp:975-999); without a target the client
            // leaves the listener where it was
            if (CameraTarget is { } heard) listener.GlobalTransform = new Transform3D(camera.GlobalBasis, heard);
        }
        // GFxMovieBackground::vfunc_8 (gfxmoviebackground.cpp:486-513): resize and setCameraDistance run without a local player too
        backdrop?.Update(camera, player);
        if (shimmerMode == 1 && shimmerOn)
        {
            // mode 1 draws only the shimmer objects near the local player (ms2_shimmer_far); with the option off
            // (ApplyShimmer) nothing reads it, and the first frame after it is on sends the position again. With no local
            // player the client tests no distance (pActor 0, unit_14150c5e0.cpp:106) and draws every one, as mode 2
            // a boss near the player widens the box (ShimmerScale); the client keeps the last scale without a player, when
            // mode 1 tests no distance anyway
            float s = player != null ? ShimmerScale(player.GlobalPosition, bossShimmerDistance, bossShimmerSize) : 1f;
            var g = ShimmerGlobal(shimmerMode, shimmerRadius * s, shimmerHeight * s, player != null);
            if (g != ShimmerShown) RenderingServer.GlobalShaderParameterSet(ShimmerParam, ShimmerShown = g);
            if (player != null)
            {
                var sp = player.GlobalPosition;
                if (sp != shimmerPlayerShown) RenderingServer.GlobalShaderParameterSet(ShimmerPlayerParam, shimmerPlayerShown = sp);
                // the target is drawn only while a haze on screen lies in this box (nShimmer, unit_14150c5e0.cpp:133-136)
                ShimmerPass.Near(sp, g.Y, g.Z);
            }
        }
        if (player == null) return;
        if (shotSettle > 0 && --shotSettle == 0)
        {
            var (_, _, _, shot) = script.Dequeue();
            var path = System.IO.Path.Combine(shotDir, shot);
            GetViewport().GetTexture().GetImage().SavePng(path);
            GD.Print($"shot {path} pos {player.GlobalPosition} anim {player.CurrentAnim} floor {player.Grounded}");
            shotSettle = -1;
            stepTime = 0;
            if (script.Count == 0) { packs.Dispose(); GetTree().Quit(0); }
        }
    }

    void RunScript(float dt)
    {
        if (shotSettle > 0) return;           // keep the step's input while the shot settles
        if (script.Count == 0) { player.Input2 = Vector2.Zero; return; }
        var (secs, input, walk, shot) = script.Peek();
        player.Input2 = input;
        player.WalkMode = walk;
        stepTime += dt;
        if (stepTime < secs) return;
        if (shot == null) { script.Dequeue(); stepTime = 0; return; }
        shotSettle = 2;                       // grab after the next drawn frames
    }
}
