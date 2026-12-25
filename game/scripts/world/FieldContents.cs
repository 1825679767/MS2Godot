using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Contracts;

namespace Ms2Godot.World;

/// <summary>
/// What a field shows besides its static meshes, with no server (offline sandbox): self-animating props (FieldProps), actors and
/// stand-in npcs (FieldNpcs) with their name tags, bodies (NpcPresence) and talk (NpcTalk), and the portals (FieldPortals, with
/// the client's quest masks for a fresh character) with the field move and its loading screen (LoadingMovie).
/// Field creates it before FieldBuilder runs (FieldBuilder.DrawsInstance hands it the animated models) and starts it once the
/// player exists. Keys: the action key (Space) in a portal moves to its target field; elsewhere it talks to the npc in front.
/// User args: --sandbox-shots DIR (scripted walk Tria -> portal -> target field -> back, with screenshots, then quit),
/// --sandbox-portal ID (the Tria portal that walk uses, default 20), --no-npcs. The talk shots (--sandbox-npc ID) talk to the
/// first spawned npc of that id; --sandbox-npc-near X,Y (map x, y) picks the one closest to that point instead, and
/// --sandbox-stand X,Y stands the player there facing it (default: 120 in front of it).
/// </summary>
public partial class FieldContents : Node3D
{
    readonly PackSet packs;
    readonly ModelBuilder builder;
    readonly AssetIndex assets;
    public readonly FieldProps Props;
    /// <summary>The trigger actors <see cref="Start"/> drew, for the field's triggers.</summary>
    public IReadOnlyList<FieldNpcs.TriggerActor> TriggerActors { get; private set; } = Array.Empty<FieldNpcs.TriggerActor>();
    /// <summary>The interact actors (MS2InteractActor) the field drew, by entity (world/FieldInteractDraws).</summary>
    public IReadOnlyDictionary<FieldEntity, FieldNpcs.TriggerActor> InteractActors { get; private set; } = new Dictionary<FieldEntity, FieldNpcs.TriggerActor>();
    public IReadOnlyDictionary<FieldEntity, FieldNpcs.TriggerActor> BreakableActors { get; private set; } = new Dictionary<FieldEntity, FieldNpcs.TriggerActor>();

    /// <summary>The reaction props' (doors, curtains) drawn actors, by entity (FieldNpcs.ReactionActors).</summary>
    public IReadOnlyDictionary<FieldEntity, FieldNpcs.TriggerActor> ReactionActors { get; private set; } = new Dictionary<FieldEntity, FieldNpcs.TriggerActor>();
    /// <summary>The field's actor maker and the node its actors are drawn under ("Characters"): the interact objects the server
    /// spawns (InteractObject mode 9) are made there (<see cref="FieldInteractDraws.SpawnWith"/>). Null before <c>Start</c>.</summary>
    public FieldNpcs Actors { get; private set; }
    public Node3D ActorParent { get; private set; }
    FieldMap map;
    FieldPortals portals;
    Player player;
    int fieldId;
    bool offline;

    // the loading screen (UILoadingProgress) over the field move
    CanvasLayer overlay;
    LoadingMovie loading;
    /// <summary>The cover of a field move under way, held by the tree root across the scene change (see <see cref="Enter"/>).</summary>
    static (CanvasLayer Overlay, LoadingMovie Loading) carried;
    int settleFrames = -1;
    bool started;
    /// <summary>The time the settle's last frame was first held (<see cref="SettleHeld"/>), 0 while not held.</summary>
    long settleHeldSince;
    /// <summary>The longest the loading screen waits after the settle frames, for the npc bakes and the effect preload
    /// together: one hold, one cap.</summary>
    const double SettleHoldMs = 2000;
    /// <summary>The settle frames end only once nothing they wait for is left (npc bodies waiting for their bake, effect
    /// files queued in the preload), or after <see cref="SettleHoldMs"/>.</summary>
    internal static bool SettleHeld(int waiting, double heldMs) => waiting > 0 && heldMs < SettleHoldMs;
    /// <summary>The field's settle is over and its loading screen was told to stop (or none was shown).</summary>
    internal bool SettleDone => started && settleFrames < 0;
    /// <summary>The settle's wait on the pipelines the field's first frames compile (<see cref="PipelineWait"/>, from the
    /// settle's first frame): they compile under the loading screen, not in the first frames of play.</summary>
    PipelineWait pipelines;
    long pipelinesSince;
    /// <summary>The pipeline wait went on past the settle's other holds (it alone kept the loading screen up).</summary>
    bool pipesExtended;
    /// <summary>True while a field's loading screen waits with effect files queued (<see cref="Net.EffectPreload.HeldBudgetMs"/>).</summary>
    public static bool SettleHeldForPreload { get; private set; }
    /// <summary>The field build's entity count (the client's GetBlockInfo count / total), shown by the loading screen.</summary>
    public LoadCount Load;
    bool moving;
    /// <summary>The move's field change has been asked (<see cref="ChangeField"/>, at the end of the frame): this field takes no other.</summary>
    bool fired;
    /// <summary>A move of this field is on its way to its field change (BeginMove): a newer one takes its place there. False again once it
    /// was given up, so that a move after it starts its own way.</summary>
    bool waiting;
    /// <summary>The session goes back to the login server: no field follows this one.</summary>
    bool leaving;

    NpcTalk talk;
    /// <summary>The field's npc talk (the live harness's talk step).</summary>
    public NpcTalk Talk => talk;
    /// <summary>MyPC::FUN_141529a50(0): <see cref="NpcTalk.StartNearest"/>. False while a move is on: the field's MyPC is gone then.</summary>
    public bool TalkToNearestNpc() => !moving && talk != null && talk.StartNearest();
    /// <summary>CUGCBallObject home balls layer (ugcballobject.cpp:66-370).</summary>
    public UgcBallLayer UgcBalls { get; private set; }
    /// <summary>The live action key's current action and its 100 ms poll clock.</summary>
    Ms2.Ui.ActionKeyPoll actionKeys;
    NpcEmoticons emoticons;
    List<FieldNpcs.Placed> spawned = new();
    int shotNpc;
    List<int> shotNpcs = new();
    List<int> emoticonNpcs;
    Vector2? shotNpcNear, shotStand;    // --sandbox-npc-near, --sandbox-stand (map x, y)
    bool liveQuestSends;            // --sandbox-quest-sends: the live shot run presses next on quest pages too
    Ms2.Ui.ActionKeyGate actionKeyGate;

    // proof run
    string shotDir;
    bool far = true;   // the far gate (Flag.UPDATE_FAR_EVERY_FRAME clears it)
    int shotPortal = 20;
    readonly Queue<(string what, float secs, Func<Vector3> dir, string shot)> steps = new();
    float stepTime;
    int shotWait = -1;

    public FieldContents(PackSet packs, ModelBuilder builder, AssetIndex assets)
    {
        this.packs = packs; this.builder = builder; this.assets = assets;
        Name = "FieldContents";
        Props = new FieldProps(builder);
        AddChild(Animations);   // a child from the start: a load stopped before Start frees it with the contents
    }

    /// <summary>Stops the field's props', actors' and stand-in npcs' animation while they cannot be seen.</summary>
    public readonly OffscreenAnimation Animations = new();

    public FieldContents() { }      // Godot needs a parameterless constructor for the type

    /// <summary>The scene-tree group every field's contents node joins, so the HUD finds it without walking the tree.</summary>
    public static readonly StringName Group = "field_contents";   // one interned name: a string here made a new tracked StringName at each lookup

    /// <summary>The xblock to load: the pending sandbox move's target, or null.</summary>
    public static string PendingXBlock => Travel.Pending?.XBlock;

    /// <summary>After the field is built: props, actors, npcs, portals; places the player at the arrival portal.</summary>
    public void Start(FieldMap map, string fieldName, Player player, bool offline)
    {
        if (!prepared) PrepareSync(map, fieldName, player, offline);
        FinishStart(map, fieldName, player, offline);
    }

    bool prepared;
    FieldNpcs preparedNpcs;
    long preparedPropsMs, preparedNpcsMs;
    string preparedPresence = "";

    int EstimatePrepareSteps(FieldMap map, bool offline, bool npcs)
    {
        int est = Props.Entities.Count;
        foreach (var e in map.Entities)
        {
            if (e.ModelName == "MS2Actor" || e.HasMixin("Actor")) est++;
            else if (offline && npcs && e.HasMixin("SpawnPointNPC") && e.Bool("IsSpawnOnFieldCreate", true) && e.Bool("IsVisible", true)) est += 2;
        }
        return Math.Max(1, est);
    }

    bool ParseStartArgs()
    {
        var args = TestHooks.Args();
        bool npcs = true;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == Flag.SANDBOX_SHOTS && i + 1 < args.Length) shotDir = args[i + 1];
            if (args[i] == Flag.SANDBOX_PORTAL && i + 1 < args.Length) int.TryParse(args[i + 1], out shotPortal);
            if (args[i] == Flag.NO_NPCS) npcs = false;
            if (args[i] == Flag.ANIMATE_OFFSCREEN) Animations.Enabled = false;   // A/B proofs of OffscreenAnimation
            if (args[i] == Flag.UPDATE_FAR_EVERY_FRAME) far = false;              // A/B proofs of its far gate
            if (args[i] == Flag.SANDBOX_QUEST_SENDS) liveQuestSends = true;
            if (args[i] == Flag.SANDBOX_NPC && i + 1 < args.Length)
            {
                // one npc, or a comma list (a live run talks to each in turn)
                shotNpcs = args[i + 1].Split(',').Select(x => int.TryParse(x, out int v) ? v : 0).Where(v => v != 0).ToList();
                shotNpc = shotNpcs.FirstOrDefault();
            }
            if (args[i] == Flag.SANDBOX_EMOTICONS && i + 1 < args.Length)
                emoticonNpcs = args[i + 1].Split(',').Select(x => int.TryParse(x, out int v) ? v : 0).Where(v => v != 0).ToList();
            if (args[i] == Flag.SANDBOX_NPC_NEAR && i + 1 < args.Length) shotNpcNear = MapXY(args[i + 1]);
            if (args[i] == Flag.SANDBOX_STAND && i + 1 < args.Length) shotStand = MapXY(args[i + 1]);
        }
        return npcs;
    }

    /// <summary>The field's id, and the far gate's constants and field switch (GameObject's ctor reads SkipFrameGameObject and
    /// SkipFrameDistanceGameObject, gameobject.cpp:202-206; the field's isNoSkipFrame turns the gates off,
    /// WorldService::FUN_141bbc4e0, worldservice_1.cpp:625-631).</summary>
    void FarGate(string fieldName)
    {
        FieldData fd = null;
        try { fd = FieldData.FindByXBlock(packs, fieldName); } catch { }
        fieldId = fd?.Id ?? 0;
        if (fd?.NoSkipFrame == true || !far) Animations.SkipFar = false;
        try
        {
            var c = Constants(packs);
            Animations.SkipFrom(c.Float("SkipFrameGameObject", 5f), c.Float("SkipFrameDistanceGameObject", 2000f));
        }
        catch (Exception ex) { GD.PushWarning("far gate constants: " + ex.Message); }
    }

    void PrepareSync(FieldMap map, string fieldName, Player player, bool offline)
    {
        bool npcs = ParseStartArgs();
        FarGate(fieldName);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Props.Gate = Animations;
        AddChild(Props.Build());
        preparedPropsMs = sw.ElapsedMilliseconds;

        var fnpcs = new FieldNpcs(packs, assets, builder) { Gate = Animations };
        var people = new Node3D { Name = "Characters" };
        AddChild(people);
        fnpcs.PlaceActors(people, map);
        TriggerActors = fnpcs.TriggerActors;
        InteractActors = fnpcs.InteractActors;
        BreakableActors = fnpcs.BreakableActors;
        ReactionActors = fnpcs.ReactionActors;
        Actors = fnpcs;
        ActorParent = people;
        if (offline && npcs)
        {
            try { fnpcs.SpawnNpcs(people, map, Npcs(packs), fieldId, Masks(packs)); }
            catch (Exception ex) { GD.PushWarning("npcs: " + ex.Message); }
            try { fnpcs.SpawnMobs(people, map, Npcs(packs), Regions(packs), fieldId); }
            catch (Exception ex) { GD.PushWarning("mobs: " + ex.Message); }
        }
        preparedNpcsMs = sw.ElapsedMilliseconds;
        preparedPresence = "";
        if (offline && fnpcs.Spawned.Count > 0)
        {
            try
            {
                var constants = Constants(packs);
                var np = new NpcPresence(constants) { Viewer = player };
                AddChild(np);
                np.Build(fnpcs.Spawned, Ui(packs));
                preparedPresence = $"; {np.Bodies} npc bodies, {np.NameTags} name tags";
                spawned = fnpcs.Spawned;
            }
            catch (Exception ex) { GD.PushWarning("npc presence: " + ex.Message); }
        }
        preparedNpcs = fnpcs;
        prepared = true;
    }

    /// <summary>
    /// Time-sliced props, actors, stand-in NPCs, mobs, and NPC presence setup under a staged loading screen: yields to
    /// <paramref name="budget"/> between items while the carried cover remains on the tree root and reports continuous
    /// progress via <paramref name="progress"/>. Call <see cref="FinishStart"/> once the field is restored.
    /// </summary>
    public async System.Threading.Tasks.Task PrepareAsync(
        FieldMap map,
        string fieldName,
        Player player,
        bool offline,
        Func<System.Threading.Tasks.Task> budget,
        Action<int, int> progress = null)
    {
        if (budget == null) { PrepareSync(map, fieldName, player, offline); return; }
        bool npcs = ParseStartArgs();
        FarGate(fieldName);
        int total = EstimatePrepareSteps(map, offline, npcs), done = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Props.Gate = Animations;
        // Build animated props in one step (~50 ms on Tria): yielding between props calls Mesh.SurfaceGetArrays on
        // consecutive frames, which triggers Godot's RenderingServer mesh_get_surface synchronization warning.
        AddChild(Props.Build());
        done += Props.Entities.Count;
        progress?.Invoke(done, total);
        await budget();
        preparedPropsMs = sw.ElapsedMilliseconds;

        var fnpcs = new FieldNpcs(packs, assets, builder) { Gate = Animations };
        var people = new Node3D { Name = "Characters" };
        AddChild(people);
        foreach (var _ in fnpcs.PlaceActorsSteps(people, map))
        {
            progress?.Invoke(++done, total);
            await budget();
        }
        TriggerActors = fnpcs.TriggerActors;
        InteractActors = fnpcs.InteractActors;
        BreakableActors = fnpcs.BreakableActors;
        ReactionActors = fnpcs.ReactionActors;
        Actors = fnpcs;
        ActorParent = people;
        if (offline && npcs)
        {
            try
            {
                foreach (var _ in fnpcs.SpawnNpcsSteps(people, map, Npcs(packs), fieldId, Masks(packs)))
                {
                    progress?.Invoke(++done, total);
                    await budget();
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { GD.PushWarning("npcs: " + ex.Message); }
            try
            {
                foreach (var _ in fnpcs.SpawnMobsSteps(people, map, Npcs(packs), Regions(packs), fieldId))
                {
                    progress?.Invoke(++done, total);
                    await budget();
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { GD.PushWarning("mobs: " + ex.Message); }
        }
        preparedNpcsMs = sw.ElapsedMilliseconds;
        preparedPresence = "";
        if (offline && fnpcs.Spawned.Count > 0)
        {
            try
            {
                var constants = Constants(packs);
                var np = new NpcPresence(constants) { Viewer = player };
                AddChild(np);
                foreach (var _ in np.BuildSteps(fnpcs.Spawned, Ui(packs)))
                {
                    progress?.Invoke(++done, total);
                    await budget();
                }
                preparedPresence = $"; {np.Bodies} npc bodies, {np.NameTags} name tags";
                spawned = fnpcs.Spawned;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { GD.PushWarning("npc presence: " + ex.Message); }
        }
        progress?.Invoke(total, total);
        preparedNpcs = fnpcs;
        prepared = true;
    }

    /// <summary>Final synchronous step after <see cref="PrepareAsync"/> and field restore: attaches portals/live layers,
    /// adopts the carried loading cover, arrives at the target portal, and enters settle frames.</summary>
    public void FinishStart(FieldMap map, string fieldName, Player player, bool offline)
    {
        this.player = player;
        this.offline = offline;
        var fnpcs = preparedNpcs;
        long tProps = preparedPropsMs, tNpcs = preparedNpcsMs;
        string presence = preparedPresence;
        portals = new FieldPortals(map, fieldId, offline ? Masks(packs) : null);
        // live: the server's portal list (FieldPortal 0x48) and interact objects (InteractObject 0x63) bind this field's entities
        if (!offline && Ms2Godot.Net.LiveSession.Instance is { } lsPortals)
        {
            lsPortals.AttachPortals(fieldName, map.Entities);
            lsPortals.AttachInteractObjects(fieldName, map.Entities);
        }
        this.map = KeptAfterBuild(map);
        if (!offline && player != null && Ms2Godot.Net.LiveSession.Instance is { } liveSession)
        {
            // a live field: the server's npcs (FieldAddNpc) are the ones to talk to, and the server answers the talk
            try { AddChild(talk = new NpcTalk(packs, null, player, Constants(packs), liveSession) { FieldId = fieldId }); }
            catch (Exception ex) { GD.PushWarning("live npc talk: " + ex.Message); }
            try { AddChild(new NpcEmoticons(Ui(packs), Constants(packs), talk, null) { Viewer = player }); }
            catch (Exception ex) { GD.PushWarning("live npc emoticons: " + ex.Message); }
            // the booty popups over the player's function cubes (UIBootyPopup, CubeMapInformationService FUN_1410c8a90)
            try { AddChild(new BootyPopupLayer(Ui(packs), Constants(packs)) { Viewer = player }); }
            catch (Exception ex) { GD.PushWarning("live booty popups: " + ex.Message); }
            // the notice cubes' signs (UIUGCCubeNoticePopup, CubeMapInformationService FUN_1410c8e40)
            try { AddChild(new CubeNoticeLayer(Ui(packs)) { Viewer = player }); }
            catch (Exception ex) { GD.PushWarning("live cube notices: " + ex.Message); }
            // the UGC trigger labels over placed function cubes (UICubeUGCHead, 0x4e63, uicubeugchead.cpp:34-184)
            try { AddChild(new CubeUgcHeadLayer(Ui(packs)) { Viewer = player, Editor = liveSession.TriggerEditor }); }
            catch (Exception ex) { GD.PushWarning("live cube ugc heads: " + ex.Message); }
            // the countdown tooltips over timed field portals (UIDebugTooltip, 0x4e71, portal.cpp:178-319)
            try { AddChild(new PortalTooltipLayer(Ui(packs), liveSession)); }
            catch (Exception ex) { GD.PushWarning("live portal tooltips: " + ex.Message); }
            // CUGCBallObject home balls (ugcballobject.cpp:66-370)
            try { AddChild(UgcBalls = new UgcBallLayer(packs, builder, () => player != null && IsInstanceValid(player) ? player.Gravity : -980f)); }
            catch (Exception ex) { GD.PushWarning("live ugc balls: " + ex.Message); }
            // the nurturing nests' pets and their slime event bars (CNurturingCubeObject, UISlimeEventBar)
            try { AddChild(new NurturingPetLayer(packs) { Viewer = player, Spawner = Actors, ActorParent = ActorParent }); }
            catch (Exception ex) { GD.PushWarning("live nurturing pets: " + ex.Message); }
            // the breeding pens' spawned animals (CBreedingCubeObject::m_entPet, functioncubeobject.cpp:1463-1632)
            try { AddChild(new BreedingAnimalLayer(packs) { Viewer = player, Spawner = Actors, ActorParent = ActorParent }); }
            catch (Exception ex) { GD.PushWarning("live breeding animals: " + ex.Message); }
        }
        if (offline && fnpcs.Spawned.Count > 0)
        {
            try
            {
                var constants = Constants(packs);
                if (player != null) AddChild(talk = new NpcTalk(packs, fnpcs.Spawned.Where(x => !x.Mob).ToList(), player, constants) { FieldId = fieldId });
                // the emoticons after the name tags: their layer is drawn above
                AddChild(emoticons = new NpcEmoticons(Ui(packs), constants, talk, fnpcs.Spawned.Where(x => !x.Mob)) { Viewer = player });
            }
            catch (Exception ex) { GD.PushWarning("npc presence: " + ex.Message); }
        }
        GD.Print($"field contents {fieldName} ({fieldId}): {Props.Built} animated props ({Props.Animated} playing, {Props.Frozen} static held at their add pose) in {tProps} ms; " +
                 $"{fnpcs.Actors} actors, {fnpcs.Npcs} npcs ({fnpcs.Masked} quest-masked), {fnpcs.Mobs} mobs, {fnpcs.Missing} without a model, {fnpcs.KfRereads} kf rereads in {tNpcs - tProps} ms ({Ms2.Formats.World.PerFileTable.Rereads} per-file table rereads); " +
                 $"{portals.All.Count} portals ({portals.Masked} quest-masked, {portals.Hidden} hidden){presence}; " +
                 $"{Animations.Count} players that stop while unseen{(Animations.Enabled ? "" : $" (off: {Flag.ANIMATE_OFFSCREEN})")}, " +
                 $"far from {Animations.SkipDistance:0} updated every {Animations.SkipInterval:0.###} s{(Animations.SkipFar ? "" : " (off)")}");
        var closed = portals.All.Where(x => !x.Enabled).Select(x => x.Id).OrderBy(x => x).ToList();
        if (closed.Count > 0) GD.Print($"closed portals: {string.Join(" ", closed)}");

        bool adopted = BuildOverlay();
        var move = Travel.Pending;
        Travel.Pending = null;
        if (move != null && player != null) Arrive(move);
        if (move != null)
        {
            // the field is loaded: the loading screen shows 100%, then fades once the new field has drawn. A portal move's
            // cover was started before the move and is still up; a move without one (first entry) starts it here.
            if (!adopted) ShowLoading(Travel.LoadingImage, Travel.LoadingTip, hasLocalPlayer: false);
            // entered under the loading screen: no input until it stops (StopProgress, as its fade starts); with none, at once
            if (loading != null) Ms2.Ui.FieldMoveCover.Raise(); else Ms2.Ui.FieldMoveCover.Lower();
            loading?.Progress(Ms2.Ui.LoadingProgressController.ProgressScaleTotal, Ms2.Ui.LoadingProgressController.ProgressScaleTotal);
            StartSettle();
        }
        // a field shown without a loading screen (the sandbox's first field) is faded in at once: the client enters every
        // field through the loading screen, so its NotifyFadeInComplete always comes
        else if (talk != null) Callable.From(OnLoadingClosed).CallDeferred();
        else Ms2.Ui.FieldMoveCover.Lower();
        // Publish to tree group, Current, and SettleDone only once the field is restored and FinishStart has adopted its cover.
        actionKeyGate.Reset(RawActionDown());
        started = true;
        AddToGroup(Group);
        Current = this;
        // the session went back to the login server while this field loaded: it is not entered, its screen is the return's
        if (leaveMap != 0) { Ms2.Ui.FieldMoveCover.Raise(); CoverLeave(leaveMap); return; }
        if (shotDir != null && player != null) { if (offline) PlanShots(); else PlanLiveTalk(); }
    }

    static readonly object tableLock = new();
    /// <summary>The npc table of the set in the string language, one per run (<see cref="NpcTable.For"/>; a prefetch may be
    /// building it, and its Lazy makes the caller wait for it).</summary>
    public static NpcTable Npcs(PackSet packs) => NpcTable.For(packs, GameOptions.StringLanguage);
    static RegionSpawnTable regionTable;
    internal static RegionSpawnTable Regions(PackSet packs) { lock (tableLock) return regionTable ??= new RegionSpawnTable(packs); }

    /// <summary>Parses the npc and region spawn tables on a worker thread while the field builds (pure data, no engine objects).
    /// The language is read here first: the options' first load makes engine calls, which stay on the main thread.</summary>
    public static void Prefetch(PackSet packs)
    {
        _ = GameOptions.StringLanguage;
        System.Threading.Tasks.Task.Run(() => { try { Npcs(packs); Regions(packs); } catch { } });
    }

    /// <summary>The field's portals (with the quest masks) and spawned npcs, for the HUD's minimap; null until Start.</summary>
    public FieldPortals Portals => portals;
    public IReadOnlyList<FieldNpcs.Placed> SpawnedNpcs => spawned;
    public int FieldId => fieldId;
    /// <summary>The field's world objects that the HUD reads once the field is built (<see cref="KeptAfterBuild(FieldEntity)"/>),
    /// in file order; the full map until Start has built from it.</summary>
    public FieldMap Map => map;

    /// <summary>The map with only the entities read after Start: the build has placed the rest (props, cubes, actors,
    /// npc spawns, portals), and a town's full entity list is tens of MB held for the field's life.</summary>
    static FieldMap KeptAfterBuild(FieldMap map)
    {
        var kept = new List<FieldEntity>();
        foreach (var e in map.Entities)
            if (KeptAfterBuild(e)) kept.Add(e);
        return new FieldMap { XBlockName = map.XBlockName, Entities = kept };
    }

    /// <summary>An entity a later reader of <see cref="Map"/> takes (<see cref="Ms2.Ui.FieldKeptEntities.Kept"/>).</summary>
    static bool KeptAfterBuild(FieldEntity e) => Ms2.Ui.FieldKeptEntities.Kept(e);

    static QuestMaskTable maskTable;
    internal static QuestMaskTable Masks(PackSet packs) => maskTable ??= new QuestMaskTable(packs, e => Ms2.Ui.FeatureElements.IsAvailable(packs, e));   // IsElementAvailable on each <mask> (questmasktable.cpp:353)
    static ClientConstants constantTable;
    internal static ClientConstants Constants(PackSet packs) => constantTable ??= Ms2.Ui.FeatureElements.Constants(packs);
    static UiAssets uiAssets;
    internal static UiAssets Ui(PackSet packs) => uiAssets != null && uiAssets.Packs == packs ? uiAssets : uiAssets = UiAssets.Shared(packs);

    /// <summary>The server's field entry after a portal move: the player stands at the target portal, facing its way, until
    /// the own FieldAddUser comes. The client makes the MyPC there (OnAddUser, scenestategame.cpp:11117-11181), at the
    /// packet's position with the other players' ground snap; LiveSession.PlaceAtAddUser moves it there.</summary>
    void Arrive(Travel.Move move)
    {
        if (move.At is { } at)
        {
            var spot = FieldBuilder.ToGodotPoint(at) + new Vector3(0, 5, 0);
            player.GlobalPosition = spot; player.SpawnPoint = spot; player.ResetMotion();
            double a = move.RotZDeg * Math.PI / 180;
            player.Face(FieldBuilder.ToGodotPoint(new Vec3(Math.Sin(a), -Math.Cos(a), 0)));
            GD.Print($"arrived at the server's position, ms2 {at}");
            return;
        }
        var p = portals.ById(move.PortalId);
        if (p == null) { GD.Print($"arrival portal {move.PortalId} not in this field; staying at the spawn point"); return; }
        var pos = FieldBuilder.ToGodotPoint(p.Position) + new Vector3(0, 5, 0);
        player.GlobalPosition = pos;
        player.SpawnPoint = pos;
        player.ResetMotion();
        double yaw = p.RotZDeg * Math.PI / 180;
        player.Face(FieldBuilder.ToGodotPoint(new Vec3(Math.Sin(yaw), -Math.Cos(yaw), 0)));
        GD.Print($"arrived at portal {p.Id} ({p.Entity.Name}) from field {move.FromFieldId}, ms2 {p.Position}");
    }

    /// <summary>
    /// Master toggle for the loading screen's input guide (headless checks set this false so repeated low-level moves do
    /// not count the movie's own hidden guide clips as leaks). Actual visibility follows
    /// UILoadingProgress::StartProgress (@0x1419dfa60, uiloadingprogress.cpp:89-95): false when there is no local player
    /// (first entry from character select), otherwise <c>playerLevel &lt; ClientConstants.KeyboardGuideShowLevel</c>
    /// (clientconstants.h:455 +0x6e28, unit_1402ab440_constantsblocks.cpp:1050).
    /// </summary>
    public static bool ShowInputGuide = true;

    /// <summary>Computes showGuide per UILoadingProgress::StartProgress (uiloadingprogress.cpp:89-95).</summary>
    bool ShouldShowInputGuide(bool hasLocalPlayer)
    {
        if (!ShowInputGuide || !hasLocalPlayer) return false;
        int? level = offline
            ? Ms2Godot.Flow.Session.Chosen?.User.Level ?? Ms2Godot.Ui.StubHudData.Instance.Player.Level
            : Ms2Godot.Net.LiveSession.Instance?.Me.User?.Level;
        if (level is not { } lv) return false;
        return Ms2.Ui.LoadingProgressController.ShouldShowGuide(true, lv, Constants(packs), touchPlays: GetTree()?.CurrentScene is HudScene { TouchPlays: true });
    }

    /// <summary>The loading screen last started (by <see cref="CoverLoad"/> or a portal move), while it is up.</summary>
    static LoadingMovie shownCover;
    /// <summary>True while a field's loading screen covers the screen (GameFlow hands its first-entry picture over to it).</summary>
    public static bool CoverUp => shownCover != null && GodotObject.IsInstanceValid(shownCover) && shownCover.Active && shownCover.IsVisibleInTree();
    /// <summary>The loading screen is up and not yet stopped: the field under it is not seen (its fade-out shows the field).</summary>
    public static bool CoverOpaque => CoverUp && !shownCover.Stopping;
    /// <summary>The loading screen up is a server move's (showMove: GameToLogin, GameToGame, the login entry).</summary>
    public static bool CoverShowsMove => CoverUp && shownCover.ShowsMove;

    /// <summary>
    /// The start of a field load: the loading screen comes up before the field is built (WorldService::FUN_141bbc1d0 puts
    /// up LoadBackgroundMovie before EntityWorldManager::LoadMap). A portal move's cover is already up and carried at the
    /// tree root. A move without one (first entry) starts it here with the move's picture and tip, at the tree root, outside
    /// the field that is being built and kept hidden. Start adopts it either way (BuildOverlay). No move, no loading screen. True when it started one here.
    /// </summary>
    public static bool CoverLoad(PackSet packs, Node any, Texture2D screenShot = null)
    {
        coverOwner = any;
        if (carried.Overlay != null && GodotObject.IsInstanceValid(carried.Overlay)) return false;
        carried = default;
        if (Travel.Pending == null) return false;
        var root = any.GetTree().Root;
        var overlay = new CanvasLayer { Layer = UiCanvasOrder.LoadingCover, Name = "Loading" };
        // the root is busy while the scene that holds the field enters it: the layer goes in at the end of this frame's
        // process, before the frame is drawn (the field waits a frame for it)
        root.CallDeferred(Node.MethodName.AddChild, overlay);
        LoadingMovie cover;
        try
        {
            cover = new LoadingMovie(Ui(packs), ScreenMode.PixelSize(root));
            overlay.AddChild(cover);
        }
        catch (Exception ex) { GD.PushWarning("loading screen: " + ex.Message); carried = (overlay, null); return true; }
        // the first entry: CNetworkService::OnLoginToGame sets the mode to 0x3ed, UILoadingProgress (networkservice.cpp:910),
        // so the screen is the framed one (vfunc_52 is true on the lobby scene), not UILoadingProgressLobby's.
        // No local player exists yet (WorldService::GetLocalPlayer() == nullptr, uiloadingprogress.cpp:90-91), so showGuide is 0.
        var picture = Picture(packs, Travel.LoadingImage);
        cover.Start(picture, picture == null ? screenShot ?? Capture(root.GetViewport()) : null,
                    Travel.LoadingTip, showGuide: false, true, Travel.ProgressMap != 0, MaskOf(packs, Travel.Pending.FromFieldId));
        shownCover = cover;
        carried = (overlay, cover);
        return true;
    }

    static Node coverOwner;

    /// <summary>
    /// A field freed before it adopted its loading screen (its scene changed during the load) takes the screen down with
    /// it, unless a newer field load has taken the screen over (CoverLoad).
    /// </summary>
    public static void ReleaseCover(Node owner)
    {
        if (coverOwner != owner) return;
        coverOwner = null;
        if (carried.Overlay != null && GodotObject.IsInstanceValid(carried.Overlay)) carried.Overlay.QueueFree();
        if (shownCover != null && shownCover == carried.Loading) shownCover = null;   // an adopted screen is the field's own
        carried = default;
    }

    /// <summary>
    /// A field load that stopped before Start (an error in the build, or the field left the tree meanwhile): the loading
    /// screen it carried comes down (ReleaseCover) and the move it took is dropped, so the next field load (character
    /// creation's included) does not take that move and its cover; a move or screen a newer load has taken is left alone.
    /// </summary>
    public static void AbandonLoad(Node owner, Travel.Move move)
    {
        if (move != null && ReferenceEquals(Travel.Pending, move)) Travel.Pending = null;
        ReleaseCover(owner);
    }

    /// <summary>
    /// The load of <paramref name="field"/> threw and no newer move waits: what was built is shown, and the input the move took is given
    /// back (the menus, the chat and the way out still work). A loading screen the field had taken over already is stopped as after a
    /// whole load, and its stop gives the input back; with none left it is given back here. A return to the login server keeps it.
    /// </summary>
    public static void LoadFailed(Node field)
    {
        if (Travel.Pending != null || Covered || leaveMap != 0 || !Ms2.Ui.FieldMoveCover.Up) return;
        foreach (var child in field.GetChildren())
            if (child is FieldContents here && here.StopsScreen()) return;
        GD.PushWarning("field load failed: the input its move held is given back");
        Ms2.Ui.FieldMoveCover.Lower();
    }

    /// <summary>This field's loading screen is up and will be stopped: by the move under way, by the settle, or by one started here.</summary>
    bool StopsScreen()
    {
        if (moving) return true;
        if (loading is not { Active: true }) return false;
        if (settleFrames < 0 && !loading.Stopping) StartSettle();
        return true;
    }

    void StartSettle()
    {
        settleFrames = 3;
        pipelines = default;
        pipelinesSince = 0;
        pipesExtended = false;
    }

    /// <summary>
    /// The return to the login scene: a loading screen a field move carried to the tree root for the next field (Fire), which
    /// no field will adopt now, comes down, and the move it was for is dropped (the login scene's fields load none).
    /// </summary>
    public static void DropCarriedCover()
    {
        if (carried.Overlay != null && GodotObject.IsInstanceValid(carried.Overlay)) carried.Overlay.QueueFree();
        carried = default;
        coverOwner = null;
        shownCover = null;
        Travel.Pending = null;
    }

    /// <summary>True while a loading screen is carried for the field being built (one started by CoverLoad or a portal move's).</summary>
    public static bool Covered => carried.Overlay != null && GodotObject.IsInstanceValid(carried.Overlay);

    /// <summary>While the field loads: the entity count on the carried loading screen (UILoadingProgress::SetProgress).</summary>
    public static void CoverProgress(int count, int total)
    {
        if (carried.Overlay == null || !GodotObject.IsInstanceValid(carried.Overlay)) return;
        carried.Loading?.Progress(count, total);
    }

    /// <summary>ModelBuilder.WarmInstanceForms behind the loading screen (the load's last frame and its settle frames), with
    /// its count and time.</summary>
    internal static void WarmInstanceForms(string when)
    {
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        int n = ModelBuilder.WarmInstanceForms();
        if (n > 0) GD.Print($"MS2Godot instance forms: {n} warmed ({when}) in {System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds:F1} ms");
    }

    /// <summary>The loading screen layer; true when it is the cover a field move carried over from the previous field.</summary>
    bool BuildOverlay()
    {
        if (carried.Overlay != null && GodotObject.IsInstanceValid(carried.Overlay))
        {
            (overlay, loading) = carried;
            carried = default;
            overlay.Reparent(this, false);
            if (loading != null) loading.Closed += OnLoadingClosed;
            return loading != null;
        }
        carried = default;
        overlay = new CanvasLayer { Layer = UiCanvasOrder.LoadingCover, Name = "Loading" };
        AddChild(overlay);
        try
        {
            loading = new LoadingMovie(Ui(packs), ScreenMode.PixelSize(GetTree().Root));
            overlay.AddChild(loading);
            loading.Closed += OnLoadingClosed;
        }
        catch (Exception ex) { GD.PushWarning("loading screen: " + ex.Message); loading = null; }
        return false;
    }

    /// <summary>The field's contents in the tree once started (the mouse picks ask its action key).</summary>
    public static FieldContents Current { get; private set; }

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
        SettleHeldForPreload = false;
        if (loading != null && GodotObject.IsInstanceValid(loading)) loading.Closed -= OnLoadingClosed;
    }

    /// <summary>
    /// Something still has the loading lock to give back (<see cref="Ms2.Ui.FieldMoveCover"/>): a move, a field's load or settle, or a
    /// loading screen that has not ended its stop. False with the lock up means nobody will (<see cref="Ms2.Ui.InputHoldWatch"/>).
    /// </summary>
    public static bool CoverDue => Travel.Pending != null || Covered || leaveMap != 0 || Current is not { started: true } here || here.moving
        || !here.SettleDone || here.loading is { Active: true } || Net.LiveSession.Instance is { Migrating: true };

    void OnLoadingClosed()
    {
        GD.Print($"loading screen closed (process frame {Engine.GetProcessFrames()})");
        // the field takes input during the fade, so a move can start before it ends: that move owns the cover and its own screen
        // fades later; this fade's end neither lowers the cover nor runs the field entry's notifies on the field being left
        if (moving) return;
        Ms2.Ui.FieldMoveCover.Lower();      // the field takes input since StopProgress; a stop without the fade comes here at once
        var hud = GetTree()?.CurrentScene as HudScene;
        var cinematic = offline ? null : Ms2Godot.Net.LiveSession.Instance?.Cinematic;
        bool ran = new Ms2.Ui.Hud.FieldFadeIn
        {
            InFieldSubScene = () => MovieLayerHost.Layers.InFieldSubScene && cinematic?.KeyMode != true,
            Quests = () => hud?.QuestFieldFadeIn(),
            CutScene = () => cinematic?.OnFadeInComplete(),
            TalkPopup = () => talk?.OnFadeInComplete(),
            FameNotify = () => hud?.FameNotify?.OnFadeInComplete(),
            SidePopup = () => hud?.SidePopupOnFadeIn(),
            SurvivalPass = () => hud?.SurvivalPassOnFadeIn(),
            PkZone = () => hud?.PkZoneOnFadeIn(),
        }.Complete();
        if (!ran) GD.Print($"field fade-in: sub scene 0x{MovieLayerHost.Layers.CurrentSubScene:x} is up, no notify");
    }

    /// <summary>
    /// UILoadingProgress::StartProgress for a field move: the picture (or a screenshot when there is none), a random tip, and the
    /// keyboard guide when a local player is present and below <c>KeyboardGuideShowLevel</c>.
    /// </summary>
    void ShowLoading(string image, string tip, Texture2D screenShot = null, bool hasLocalPlayer = true)
    {
        if (loading == null) return;
        var picture = Picture(packs, image);
        loading.Start(picture, picture == null ? screenShot ?? Capture() : null, tip, ShouldShowInputGuide(hasLocalPlayer && player != null), true, Travel.ProgressMap != 0, MaskOf(packs, fieldId));
        shownCover = loading;
    }

    /// <summary>
    /// The loading screen over a screenshot of this field (or the picture a newer move chose meanwhile), then
    /// <paramref name="then"/>. The client's screenshot is the scene without the UI: UILoadingProgress::FUN_1419e07a0 (@0x1419e07a0, uiloadingprogress.cpp:304-326) copies
    /// GetScreenshotBuffer(1), the pre-GFx 3D render target, into its background texture when the movie asks for
    /// img://...:screenShot, so the live UI never leaves the screen. Rendered offscreen via
    /// <see cref="CharacterListScene.CaptureField"/> without hiding any live canvas layers.
    /// </summary>
    async void ShowLoadingOverField(Action then)
    {
        capturing = true;
        Image image = null;
        // no picture is no reason to stay: the move goes on without one, or the field stays under its cover for good
        try { image = await CharacterListScene.CaptureField(this); }
        catch (Exception ex) { GD.PushWarning("loading screen's screenshot: " + ex.Message); }
        capturing = false;
        // the field gone meanwhile (the session went back to the login scene) or its move given up: nothing is shown over
        // the scene that follows
        bool gone = !IsInstanceValid(this) || !IsInsideTree() || (moveAbandoned != null && moveAbandoned());
        if (gone) { waiting = false; return; }
        var shot = image != null ? ImageTexture.CreateFromImage(image) : null;
        ShowLoading(coverImage, coverTip, shot);
        then?.Invoke();
    }

    /// <summary>The picture and the tip of the last <see cref="StartScreen"/>.</summary>
    string coverImage, coverTip;
    /// <summary>A screenshot for the loading screen is being taken: the screen comes up with it.</summary>
    bool capturing;

    /// <summary>
    /// UILoadingProgress::StartProgress(<paramref name="target"/>) at a move's teardown, then <paramref name="then"/>. The client runs it at
    /// every teardown, with a screen up already or not (CUIService FUN_141adb900, uiservice.cpp:1317-1324), so the last move's map,
    /// picture and tip are the ones shown. A server move's screen is started for its map, a field move's for 0.
    /// </summary>
    void StartScreen(int target, bool serverMove, Action then)
    {
        Travel.ProgressMap = serverMove ? target : 0;
        // UILoadingProgress::GetLoadingImagePath: a picture of the target map, or a screenshot of this field (see PickForMove)
        coverImage = new LoadingImageTable(packs, Ms2.Ui.LobbyFeatures.LocaleOf(packs)).PickForMove(target, fieldId, new Random(), PendingSceneMovie, VisitedLookup(GetTree()), LoadingImageNow(), serverMove);
        coverTip = PickTip();
        if (capturing) return;      // the screen is on its way and comes up for this move
        if (coverImage != null) { ShowLoading(coverImage, coverTip); then?.Invoke(); }
        else ShowLoadingOverField(then);
    }

    /// <summary>The viewport's last drawn frame, or null when no window can draw (headless or minimized: nothing to take).</summary>
    Texture2D Capture() => Capture(GetViewport());

    /// <summary><paramref name="vp"/>'s last drawn frame, or null when no window can draw or the read gives no image.</summary>
    static Texture2D Capture(Viewport vp) =>
        DisplayServer.WindowCanDraw() && vp.GetTexture().GetImage() is { } image ? ImageTexture.CreateFromImage(image) : null;

    /// <summary>UILoadingProgress::GetMaskImagePath (@0x1419e0650, uiloadingprogress.cpp:281-289): the bgMask of the field being left
    /// (GetMapId, the last field a loading screen stopped for), "" for none (0: the entry from the character select).</summary>
    static string MaskOf(PackSet packs, int field)
    {
        try { return field == 0 ? "" : FieldData.FindById(packs, field)?.BgMask ?? ""; }
        catch (Exception ex) { GD.PushWarning("loading mask: " + ex.Message); return ""; }
    }

    /// <summary>The picture entry when the data has it, else null (the screenshot).</summary>
    static string Picture(PackSet packs, string entry)
    {
        try { return entry != null && packs.Exists(LoadingImageTable.ImageArchive, entry) ? entry : null; }
        catch { return null; }
    }

    string PickTip() => PickTip(packs);

    /// <summary>CLoadingDescriptionTable::GetRandomTip: a random loading tip, "" when the data has none.</summary>
    public static string PickTip(PackSet packs)
    {
        try
        {
            var tips = TextTables.LoadingTips.Get(packs, GameOptions.StringLanguage);
            // GetRandomTip's CMsTime now(_time64(0)): the PC's clock in the server's zone (loadingdescription.cpp:134-150)
            return tips.Pick(new Random(), Ms2.Net.MsTime.LocalTm(DateTimeOffset.UtcNow.ToUnixTimeSeconds())) ?? "";
        }
        catch { return ""; }
    }

    /// <summary>CLoadingImageTable's now: CMsTime now(GetServerTime()) (loadingimagetable.cpp:115-131), the server's time in the
    /// zone the server gave, not the PC's clock or zone.</summary>
    static DateTime LoadingImageNow() => Ms2.Ui.UiModel.ServerClock(() => Ms2Godot.Net.LiveSession.Instance?.ServerTime)();

    /// <summary>PortalAction::vfunc_2 + the server's answer: cover the screen with the target map's loading picture, then load it.</summary>
    public bool Enter(FieldPortals.Portal p)
    {
        if (moving) return false;
        string xblock = XBlockOf(packs, p.TargetField);
        if (xblock == null)
        {
            GD.Print($"portal {p.Id}: field {p.TargetField} is not in the data");
            return false;
        }
        GD.Print($"portal {p.Id} ({p.Entity.Name}) -> field {p.TargetField} {xblock} portal {p.TargetPortal}");
        BeginMove(p.TargetField, () => new Travel.Move(p.TargetField, xblock, p.TargetPortal, fieldId));
        return true;
    }

    /// <summary>UICutSceneMovie::HasSceneVideo's first half (uicutscenemovie.cpp:188-189): a talk's scene movie waits for its field
    /// (NpcTalk mode 3 sub 10), so the loading screen shows no picture (<see cref="LoadingImageTable.PickForMove"/>).</summary>
    static bool PendingSceneMovie => !string.IsNullOrEmpty(Ms2Godot.Net.LiveSession.Instance?.Movie?.ScenePath);

    /// <summary>GetMovieFile's DAT_143ab3058 for the loading screen's HasSceneVideo (a playOneTime row): the HUD's lookup, which folds
    /// the fields entered since the world map last read its tiles (this field among them, FUN_141bd7bf0 ran at its entry), the
    /// same one the field enter's movie asks (<see cref="HudScene.IsVisitedField"/>); the bare set without a HUD.</summary>
    static Func<int, bool> VisitedLookup(SceneTree tree) =>
        tree?.CurrentScene is HudScene hud ? id => hud.IsVisitedField(id) : Ms2Godot.Ui.StubHudData.Instance.VisitedFields.Contains;

    /// <summary>The field's xblock when the data has it, else null.</summary>
    static string XBlockOf(PackSet packs, int field)
    {
        try
        {
            string xblock = FieldData.XBlockOf(packs, field);
            return xblock != null && packs.Exists(XBlock.Archive, $"xblock/{xblock.ToLowerInvariant()}.xblock") ? xblock : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// A field move from this field: the talk ends, the loading screen comes up at once at 0% (the target map's picture or a
    /// screenshot of this field), and once it has been drawn the field scene changes with the move <paramref name="move"/>
    /// builds then (a newer move asked meanwhile replaces it: the last one the server sent is the one loaded).
    /// </summary>
    void BeginMove(int target, Func<Travel.Move> move, Func<bool> ready = null, Func<bool> abandoned = null)
    {
        nextMove = move;
        moveReady = ready;
        moveAbandoned = abandoned;
        bool under = waiting;
        waiting = true;
        moving = true;
        LeaveSettle();
        Ms2.Ui.FieldMoveCover.Raise();      // the field and MyPC go at the move (FUN_141bbc580): no input reaches them from now
        talk?.End();
        // the loading screen comes up at once at 0%; the load starts once a frame with it has been drawn. The client has no
        // wait of its own here: WorldService::LoadMap (worldservice_1.cpp:3320) calls FUN_141bbc1d0, which first runs the
        // move's teardown (FUN_141bbc580, :3353; it starts the progress screen, CUIService FUN_141adb900) and goes on
        // loading in the same call (EntityWorldManager::LoadMap, :3383); the one frame is what puts the screen up before
        // the old field goes. Headless or minimized no frame is drawn, and the load starts at the next frame.
        // A newer move while one waits (under) starts the screen again for its own map; the wait under way takes it from there.
        StartScreen(target, ready != null, under ? null : Go);
        (Travel.LoadingImage, Travel.LoadingTip) = (coverImage, coverTip);
        GD.Print($"field move -> {target}, loading picture {coverImage ?? "(screenshot)"}");

        void Go() => DrawnFrame.After(GetTree(), _ => Fire());
        void Fire()
        {
            if (!IsInstanceValid(this) || !IsInsideTree() || leaving) return;
            // a move to another server given up (the session went back to the login scene): nothing more loads here
            if (moveAbandoned != null && moveAbandoned()) { moveReady = null; moveAbandoned = null; nextMove = null; waiting = false; return; }
            // a move to another server: the loading screen stays up until the new server's field entry came
            if (moveReady != null && !moveReady()) { TreeTimers.NextFrame(GetTree(), Fire); return; }
            moveReady = null;
            moveAbandoned = null;
            if (shotDir != null) Shot("loading.png");
            Travel.Pending = nextMove?.Invoke();
            nextMove = null;
            // The client's loading screen (UILoadingProgress) is a UI object CUIService registers once (uiservice.cpp:2337),
            // not part of the field: StartProgress at the move (FUN_141adb900), StopProgress after the load, the same movie
            // on screen all the way through the field change. So the cover leaves this field for the tree root, as the
            // flow's first-entry cover (GameFlow's loading layer) does, and the next field takes it over; freed with
            // this scene, the screen would show the empty clear colour while the next field builds.
            if (overlay != null && loading != null && Travel.Pending != null)
            {
                overlay.Reparent(GetTree().Root, false);
                carried = (overlay, loading);
            }
            fired = true;
            ChangeField(GetTree());
        }
    }

    /// <summary>
    /// This field is left while its own load still settles (a move that comes right after the entry): its loading screen's stop is
    /// not due any more. The client has one stop per load: FUN_141adb900 starts the screen for the new map (uiservice.cpp:1317-1333)
    /// and HideLoadingProgress stops it when that map is in (:1373-1383). Without this the settle of the field being left stopped the
    /// screen the move had just put up, and the next field had no screen to stop and took no input until the move after it.
    /// </summary>
    void LeaveSettle()
    {
        settleFrames = -1;
        settleHeldSince = 0;
        SettleHeldForPreload = false;
        loading?.CancelStop();
    }

    Func<Travel.Move> nextMove;
    Func<bool> moveReady;
    Func<bool> moveAbandoned;

    /// <summary>
    /// The move's field change, at the end of the frame. Under the HUD only the field scene is swapped
    /// (<see cref="HudScene.SwapField"/>): the client's CUIService and its dialogs live for the process and a move only
    /// unloads the world (WorldService FUN_141bbc580, worldservice_1.cpp:9962). A field run on its own (field.tscn as the
    /// scene) changes the scene.
    /// </summary>
    static void ChangeField(SceneTree tree)
    {
        if (tree.CurrentScene is HudScene hud) hud.QueueFieldSwap();
        else tree.ChangeSceneToFile(Flow.Session.GameScene ?? "res://field.tscn");
    }

    /// <summary>
    /// GameToLogin 0 (CNetworkService::OnGameToLogin @0x14153bc00, networkservice.cpp:935): WorldService FUN_141bbc580(0, 2)
    /// takes the field down and starts the loading screen for map 2 (CUIService FUN_141adb900 -> UILoadingProgress::StartProgress(2),
    /// uiservice.cpp:1317-1324): the picture of map 2 when the table has one (GetLoadingImagePath, PickForMove), else a
    /// screenshot of the field being left, at 0%, with a tip. No field is built after it: the login server's MoveResult
    /// switches the scene to character select, which frees this one. Until then the field is under the screen and takes no
    /// input (FieldMoveCover). A field that still loads goes on under its own screen and takes the return's when it is built, instead
    /// of being entered (FinishStart), until <see cref="LeaveEnded"/>.
    /// </summary>
    public static void LeaveForLogin(SceneTree tree, int map)
    {
        Ms2.Ui.FieldMoveCover.Raise();
        leaveMap = map;
        if (tree.GetFirstNodeInGroup(Group) is FieldContents here && here.IsInsideTree() && here.started) here.CoverLeave(map);
    }

    /// <summary>The return's map while the session goes back to the login server (<see cref="LeaveForLogin"/>), 0 for none.</summary>
    static int leaveMap;

    /// <summary>The return to the login server is over: character select is there, or the return was given up.</summary>
    public static void LeaveEnded() => leaveMap = 0;

    void CoverLeave(int target)
    {
        leaving = true;             // a move that waited to change the field is dropped: nothing loads behind the return
        nextMove = null;
        moveReady = null;
        moveAbandoned = null;
        moving = true;
        LeaveSettle();
        talk?.End();
        StartScreen(target, serverMove: true, null);
        GD.Print($"field left for the login server, loading picture {coverImage ?? "(screenshot)"}");
    }

    /// <summary>
    /// UILoadingProgress::SetMoveChannelMessage (uiloadingprogress.cpp:149) on the loading screen up, if any: the reconnect
    /// line CSceneStateGame::OnUpdate puts there at each retry (scenestategame.cpp:1336-1342).
    /// </summary>
    public static void MoveChannelMessage(string text)
    {
        if (CoverUp) shownCover.Controller.SetMoveChannelMessage(text);
    }

    /// <summary>
    /// The wait of <see cref="ServerMove"/> for the next server's field entry: each frame it asks only whether the move was given
    /// up, the entry is there, or a field came up to take the move, and runs the whole move again once one holds. One closure
    /// for the whole wait; the move's setup (cover, packs, the move's builder) is not redone each frame. A move asked meanwhile ends
    /// the wait: the last one is the one loaded.
    /// </summary>
    static void WaitForEntry(SceneTree tree, int map, Func<bool> ready, Func<bool> abandoned)
    {
        Action poll = null;
        int serial = moveSerial;
        poll = () =>
        {
            if (serial != moveSerial) return;               // a newer move, as when the entry named another map than the move did
            if (abandoned != null && abandoned()) return;   // the session went back to the login scene
            if (ready() || tree.GetFirstNodeInGroup(Group) is FieldContents { started: true, fired: false, player: not null } here && here.IsInsideTree())
                ServerMove(tree, map, ready, abandoned);
            else TreeTimers.NextFrame(tree, poll);
        };
        TreeTimers.NextFrame(tree, poll);
    }

    /// <summary>The number of server moves asked: a wait of an older one ends (<see cref="WaitForEntry"/>).</summary>
    static int moveSerial;

    /// <summary>
    /// The server's field entry in game (LiveSession, RequestFieldEnter error 0): the same move a portal walk takes, to the
    /// entry's map, arriving where the entry says (LiveSession.Decorate), no portal of ours. The login entry builds its
    /// field through the same scene and Travel.Pending (GameFlow.BeginLoading). A map the data does not have loads the
    /// default field, as the login entry's does. No field up (a move while the previous one still loads): the field
    /// changes at once and the new field's load puts up its own loading screen (Field.BeginLoad -> CoverLoad).
    /// With <paramref name="ready"/> (a GameToGame: the old field goes at once, the entry comes from the next server) the
    /// field is built only once it returns true; the loading screen stays up until then.
    /// </summary>
    public static void ServerMove(SceneTree tree, int map, Func<bool> ready = null, Func<bool> abandoned = null)
    {
        if (abandoned != null && abandoned()) return;   // given up while it waited: the session went back to the login scene
        moveSerial++;
        Ms2.Ui.FieldMoveCover.Raise();
        var packs = PackSet.Shared(Settings.DataDir);
        Travel.Move Build()
        {
            string xblock = XBlockOf(packs, map);
            if (xblock == null) GD.Print($"field move: map {map} is not in the data, the default field loads");
            return Net.LiveSession.Decorate(xblock == null ? null : new Travel.Move(map, xblock, 0, (tree.GetFirstNodeInGroup(Group) as FieldContents)?.fieldId ?? 0));
        }
        if (tree.GetFirstNodeInGroup(Group) is FieldContents here && here.IsInsideTree() && here.started && !here.fired && here.player != null)
        {
            here.BeginMove(map, Build, ready, abandoned);
            return;
        }
        if (ready != null && !ready())
        {
            WaitForEntry(tree, map, ready, abandoned);
            return;
        }
        Travel.LoadingImage = null;
        Travel.LoadingTip = PickTip(packs);
        Travel.ProgressMap = ready != null ? map : 0;
        Travel.Pending = Build();
        ChangeField(tree);
    }

    public override void _Process(double delta)
    {
        if (loading == null) return;
        // what was built after the load's last frame (the settle frames: the server's spawns of the field enter) is warmed
        // behind the loading screen too
        if (settleFrames > 0) WarmInstanceForms("settle");
        // the last settle frame waits, one hold of at most SettleHoldMs for both, while
        // - npcs the server spawned in the field enter while their model's bake was still being read are on the skeleton
        //   route: they move to the bake under the screen, so their full clips, pose-free copies and moves are not paid on
        //   the first frames of play;
        // - the effects of what entered with the field (the own PC's skill book, the server's npcs) have files queued in the
        //   effect preload, which works its held budget per frame meanwhile;
        // - the models of the npcs the field can spawn are in the npc layer's prep (NpcLayer.ModelsQueued): their bodies are
        //   built under the screen, so a spawn in play builds no model's meshes, materials or textures
        // - the pipelines the field's first frames need compile meanwhile: the field keeps drawing under the screen, and the
        //   settle waits until no compile has been in flight for PipelineWait.QuietFrames frames (or its cap), so the frames
        //   that would pay them (a fresh install, a new driver) are covered; one read of the bit a frame, only while the
        //   screen is up, and a load that compiles nothing waits for nothing
        bool held = false, pipesHeld = false;
        int bodies = 0, files = 0, models = 0;
        if (settleFrames > 0)
        {
            if (pipelinesSince == 0) pipelinesSince = System.Diagnostics.Stopwatch.GetTimestamp();
            pipesHeld = pipelines.Step(PathTracer.PipelinesCompiling, System.Diagnostics.Stopwatch.GetElapsedTime(pipelinesSince).TotalMilliseconds);
        }
        if (settleFrames == 1)
        {
            bodies = offline ? 0 : Ms2Godot.Net.LiveSession.Instance?.NpcPendingBakes ?? 0;
            files = Net.EffectPreload.Queued;
            models = offline ? 0 : Ms2Godot.Net.LiveSession.Instance?.NpcModelsQueued ?? 0;
            if (settleHeldSince == 0 && bodies + files + models > 0) settleHeldSince = System.Diagnostics.Stopwatch.GetTimestamp();
            held = SettleHeld(bodies + files + models, settleHeldSince == 0 ? 0 : System.Diagnostics.Stopwatch.GetElapsedTime(settleHeldSince).TotalMilliseconds);
        }
        SettleHeldForPreload = held && files > 0;
        if (pipesHeld && !held && settleFrames == 1) pipesExtended = true;
        if (held || pipesHeld && settleFrames == 1) return;
        if (settleFrames > 0 && --settleFrames == 0)
        {
            settleFrames = -1;
            if (settleHeldSince != 0)
                GD.Print($"loading screen held {System.Diagnostics.Stopwatch.GetElapsedTime(settleHeldSince).TotalMilliseconds:0} ms for the npcs' bakes, models and the effect preload: {bodies} bodies still waiting, {models} npc models, {files} effect files left");
            settleHeldSince = 0;
            if (pipelines.Seen)
                GD.Print((pipesExtended ? "loading screen held for the pipeline compiles: " : "pipeline compiles seen under the load's other holds: ") +
                         $"{pipelines.Compiling} of {pipelines.Frames} settle frames compiling, " +
                         $"{System.Diagnostics.Stopwatch.GetElapsedTime(pipelinesSince).TotalMilliseconds:0} ms (process frame {Engine.GetProcessFrames()})" +
                         (pipelines.Capped ? $"; cap of {PipelineWait.CapFrames} frames / {PipelineWait.CapMs:0} ms reached with compiles still coming" : ""));
            if (shotDir != null) Shot("loading_100.png");
            (GetTree()?.CurrentScene as HudScene)?.ShowFieldNameOnEntry();   // CUIService::FUN_141adba40: field-name banner as HideLoadingProgress starts
            loading.Stop(true);       // UILoadingProgress::StopProgress: the 500 ms fade
        }
        if (shotWait > 0 && --shotWait == 0) { shotWait = -1; NextStep(true); }
    }

    const long PadActionKey = Ms2.Ui.KeyTable.InteractAction;

    static bool RawActionDown() =>
        Movement.MoveInput.ActionDown(PadActionKey) || Ms2.Ui.PadInput.Shared.IsActionKeyDown(PadActionKey);

    public override void _PhysicsProcess(double delta)
    {
        bool rawDown = RawActionDown();
        if (player == null || portals == null || moving)
        {
            actionKeyGate.Step(rawDown, actionKeysAllowed: false, boxShown: false, ref Ms2Godot.Ui.MessageBoxLayer.ConsumedInteract);
            return;
        }
        if (shotDir != null) { RunSteps((float)delta); return; }
        if (Ms2.Ui.InputBlock.SceneHeld)
        {
            actionKeyGate.Step(rawDown, actionKeysAllowed: false, boxShown: false, ref Ms2Godot.Ui.MessageBoxLayer.ConsumedInteract);
            return;     // no interaction under a move's loading screen or without a connection
        }
        // the action key reads nothing while a text field has the focus: the key table runs no action key then
        // (CKeyTable::FUN_141431fc0) and the actions test the move gate themselves (Unk_PCMove::FUN_141683ef0 in
        // TaxiStationAction::vfunc_1 and HoldAction's, actionkeyobject.cpp:776, 2211, 2257, 2315)
        // the action key 0x493e2 is a key-table action (Unk_ActionKeyManager's key; cinematiccomponent.cpp:277, :427 name it through
        // GetKeyTable()->GetActionKeyName): the keyboard's key is whatever the table binds (Space in DefaultKey.xml, F in
        // DefaultMouseControlKey.xml, where Space jumps), read like the move keys; the pad's key for it (DefaultXboxKey 300002:
        // the left face button) is read as the keyboard's
        var (action, pressed) = actionKeyGate.Step(
            rawDown,
            Ms2.Ui.InputBlock.ActionKeys,
            Ms2Godot.Ui.MessageBoxLayer.Instance?.Shown == true || rawDown && GetTree()?.CurrentScene is HudScene { GamePadMenuHasKeys: true },
            ref Ms2Godot.Ui.MessageBoxLayer.ConsumedInteract);
        if (!offline)
        {
            // live: at most every 100 ms the action key's poll runs its actions by ascending key and the first that applies
            // is the current one (Unk_ActionKeyManager::Update, a CRBMap): gathering (4), the npc hold (6), the taxi (8), the
            // interact npc (0x11) and interact (0x12) objects, the server-listed portal the player stands in (0x13, PortalAction
            // vfunc_1), the talkable npc (0x14, TalkAction vfunc_1), the liftable cube in reach (0x15, LiftCubeAction vfunc_1,
            // from the ridee when riding), the billboard (0x18), the reactor (0x1a), the hold pc (0x1b). The key runs only the
            // current action (ActivateCurrentAction), so a refused interact does not reach the talk. Active
            // StateInteraction casts tick every frame (0 B/frame). A lift keeps the highlight its last poll gave when an earlier
            // action (the talk) takes the key: LiftCubeAction has no vfunc_3 (ActionKeyObject's is empty, :732), as in the client.
            // In cube mode (PC::IsInCubeMode) the poll runs the cube-mode map instead (GetActiveActionMap,
            // actionkeyobject.cpp:707-717): put down liftable (0xc), portal (0x13), talk (0x14, whose vfunc_1 refuses in cube
            // mode, :1370).
            var playerMs2 = FieldPortals.ToMs2(player.GlobalPosition);
            bool cubeMode = Ms2Godot.Net.LiveSession.Instance is { } cs && cs.CubeCraft.InCubeMode;
            if (actionKeys.Due((uint)Time.GetTicksMsec()))
            {
                var wasCurrent = actionKeys.Current;
                // ActionKeyTarget.Interact stands for the keys 4, 6, 8, 0xd, 0x11 and 0x12: read its key before the poll moves its flags
                leaveWasCode = wasCurrent is Ms2.Ui.ActionKeyTarget.Interact or Ms2.Ui.ActionKeyTarget.BillBoard
                    && Ms2Godot.Net.LiveSession.Instance is { } wls ? wls.ActionKeyCode(wasCurrent) : -1;
                if (cubeMode)
                {
                    bool onPutDown = LivePutDownPoll(playerMs2);
                    actionKeys.Update(Ms2.Ui.ActionKeyPoll.PickCubeMode(onPutDown, !onPutDown && LivePortalPoll(), false), acceptPortal ??= LivePortalAccept, leaveOldAction ??= LeaveOldAction);
                }
                else if (Ms2Godot.Net.LiveSession.Instance is { Fishing.Fishing: true } fls)
                {
                    // the fishing map (GetActiveActionMap): FishingAction (5) only
                    actionKeys.Update(Ms2.Ui.ActionKeyPoll.PickFishing(fls.PollFishingCast()), acceptPortal ??= LivePortalAccept, leaveOldAction ??= LeaveOldAction);
                }
                else if (Ms2Godot.Net.LiveSession.Instance is { } rpls && rpls.PollReleasePc())
                {
                    // key 0: ReleasePCAction (actionkeyobject.cpp:528, 2390-2423) is the normal map's first; the walk ends there
                    actionKeys.Update(Ms2.Ui.ActionKeyPoll.Pick(false, false, false, false, false, releasePc: true),
                        acceptPortal ??= LivePortalAccept, leaveOldAction ??= LeaveOldAction);
                }
                else
                {
                    // key 1: FunctionCubeAction (actionkeyobject.cpp:515, 2040) comes next in Unk_ActionKeyManager::m_actions,
                    // then key 2: HomemadeCubeAction (:523, 2600), then key 3: NurturingCubeAction (:524, 2685)
                    bool onFunctionCube = LiveFunctionCubePoll(playerMs2);
                    bool onHomemadeCube = !onFunctionCube && Ms2Godot.Net.LiveSession.Instance is { } hmls && hmls.PollHomemadeCube(playerMs2);
                    bool onNurturing = !onFunctionCube && !onHomemadeCube && Ms2Godot.Net.LiveSession.Instance is { } nls && nls.PollNurturing(playerMs2);
                    bool onInteract = !onFunctionCube && !onHomemadeCube && !onNurturing && LiveInteractPoll(playerMs2);
                    bool onFittingDoll = !onFunctionCube && !onHomemadeCube && !onNurturing && !onInteract && Ms2Godot.Net.LiveSession.Instance is { } fdls && fdls.PollFittingDoll(playerMs2);
                    bool onPortal = !onFunctionCube && !onHomemadeCube && !onNurturing && !onInteract && !onFittingDoll && LivePortalPoll();
                    bool onTalk = !onFunctionCube && !onHomemadeCube && !onNurturing && !onInteract && !onFittingDoll && !onPortal && talk != null && Ms2Godot.Net.LiveSession.Instance is { } tls
                        && talk.PollTalkAction(false, tls.OwnCurStateIdNow);
                    bool before = onFunctionCube || onHomemadeCube || onNurturing || onInteract || onFittingDoll || onPortal || onTalk;
                    bool onLift = !before && LiveLiftPoll(playerMs2);
                    bool onBoard = !before && !onLift && LiveInteractBillBoardPoll(playerMs2);
                    bool onBanner = !before && !onLift && !onBoard
                        && Ms2Godot.Net.LiveSession.Instance is { } bnls && bnls.PollBannerAction(playerMs2);
                    bool onReactor = !before && !onLift && !onBoard && !onBanner && LiveReactorPoll(playerMs2);
                    bool onHoldPc = !before && !onLift && !onBoard && !onBanner && !onReactor
                        && Ms2Godot.Net.LiveSession.Instance is { } hls && hls.PollHoldPc();
                    bool onTree = !before && !onLift && !onBoard && !onBanner && !onReactor && !onHoldPc
                        && Ms2Godot.Net.LiveSession.Instance is { } tws && tws.PollTreeWatering(playerMs2);
                    bool onPickUp = !before && !onLift && !onBoard && !onBanner && !onReactor && !onHoldPc && !onTree
                        && Ms2Godot.Net.LiveSession.Instance is { } pls && pls.PollPickUp();
                    var polled = Ms2.Ui.ActionKeyPoll.Pick(onInteract, onPortal, onTalk, onLift, onBoard, onReactor, onHoldPc, onTree,
                        functionCube: onFunctionCube, fittingDoll: onFittingDoll, nurturing: onNurturing, homemadeCube: onHomemadeCube, banner: onBanner, pickUp: onPickUp);
                    // the hold (6) is polled inside the interact part, between gathering (4) and quest user find (7)
                    if (onInteract && Ms2Godot.Net.LiveSession.Instance is { HoldPolled: true })
                        polled = Ms2.Ui.ActionKeyTarget.Hold;
                    // QuestUserFindAction (7, actionkeyobject.cpp:3006-3063) sits between hold (6) and taxi (8)
                    else if (onInteract && Ms2Godot.Net.LiveSession.Instance is { UserFindPolled: true })
                        polled = Ms2.Ui.ActionKeyTarget.QuestUserFind;
                    // PullObjectWeaponAction (0xd) sits after the taxi (8) and before the interact npc (0x11)
                    else if (onInteract && Ms2Godot.Net.LiveSession.Instance is { PullPolled: true })
                        polled = Ms2.Ui.ActionKeyTarget.PullWeapon;
                    // RegistUgcAction (0x10, actionkeyobject.cpp:516, 1736-1807): after 0xd/0xe, ahead of 0x11..0x1c; polled
                    // only when no lower key won (the walk stops at the first vfunc_1, :561-571)
                    if (Ms2Godot.Net.LiveSession.Instance is { } ubls
                        && Ms2.Ui.ActionKeyPoll.RegistUgcReached(polled, ubls.ActionKeyCode(polled))
                        && ubls.PollUgcBanner(playerMs2))
                        polled = Ms2.Ui.ActionKeyTarget.RegistUgc;
                    actionKeys.Update(polled, acceptPortal ??= LivePortalAccept, leaveOldAction ??= LeaveOldAction);
                }
                RefreshActionTooltip();
            }
            LiveInteractTick(playerMs2, player.State != Player.MoveState.Idle);
            if (!action) return;
            if (talk != null && talk.Open) { if (pressed && talk.IsViewShown) talk.ActionKey(); return; }   // a hidden talk keeps the key, takes nothing
            if (!ActionKeyRuns()) return;   // UISceneGamePlay::vfunc_14 / UISceneGame::vfunc_13 (uiscenegame.cpp:1112-1115, :1429-1436): field scene, alive, no state flag
            RunCurrentAction(playerMs2, cubeMode, fromKey: true, pressed: pressed);
            return;
        }
        if (talk != null && talk.Open) { if (pressed && talk.IsViewShown) talk.ActionKey(); return; }   // a hidden talk keeps the key, takes nothing
        if (pressed && TryEnter()) return;
        if (pressed) talk?.ActionKey();
    }

    int tooltipCode = Ms2.Ui.Hud.ActionTooltipController.NoAction;

    /// <summary>
    /// Unk_ActionKeyManager::Update's end (actionkeyobject.cpp:571-601): the tooltip (UIActionTooltip 0x4e5c) refreshes when
    /// m_nCur changes or the current action asks with vfunc_10 (HoldAction's m_n18), else when it shows another action, title
    /// or caption than the current one. A changed action becomes m_nCur only when its vfunc_4 accepts (ActionKeyPoll.Offer).
    /// </summary>
    void RefreshActionTooltip()
    {
        if (GetTree().CurrentScene is not HudScene { ActionTooltip: { } tip } || Ms2Godot.Net.LiveSession.Instance is not { } ls) return;
        int code = ls.ActionKeyCode(actionKeys.Current);
        bool refresh = ls.ActionKeyRefreshAsked(code);
        if (code != tooltipCode) { tooltipCode = code; refresh = true; }
        else if (!refresh && tip.NeedsRefresh()) refresh = true;
        if (refresh) tip.Refresh();
    }

    /// <summary>The action key's current action (m_nCur) as the last poll left it; None offline.</summary>
    public Ms2.Ui.ActionKeyTarget CurrentAction => offline ? Ms2.Ui.ActionKeyTarget.None : actionKeys.Current;

    /// <summary>The interact key's gate (<see cref="Ms2.Ui.InputBlock.InteractKeyRuns"/>): the field scene is the current sub
    /// scene, the own pc is not dead and holds no state flag. GitHub issue #96.</summary>
    bool ActionKeyRuns() => Ms2.Ui.InputBlock.InteractKeyRuns(MovieLayerHost.Layers.CurrentSubScene, player.IsDead,
        Ms2.Ui.InputBlock.OwnStateFlags());

    /// <summary>CMouseInteract::vfunc_4 (mouseinteract.cpp:227-234): a mouse pick runs the action key's current action
    /// (Unk_ActionKeyManager::ActivateCurrentAction) as the key does.</summary>
    public void ActivateCurrentAction()
    {
        if (offline || player == null || moving || Ms2.Ui.InputBlock.PhotoModeActive || Ms2.Ui.InputBlock.RequestsHeld) return;
        bool cubeMode = Ms2Godot.Net.LiveSession.Instance is { } cs && cs.CubeCraft.InCubeMode;
        RunCurrentAction(FieldPortals.ToMs2(player.GlobalPosition), cubeMode, fromKey: false, pressed: true);
    }

    void RunCurrentAction(Ms2.Formats.Model.Vec3 playerMs2, bool cubeMode, bool fromKey, bool pressed)
    {
        var ls = Ms2Godot.Net.LiveSession.Instance;
        bool held = ls != null && ls.HeldItem.Held;
        bool fishingMap = ls is { Fishing.Fishing: true };
        Ms2.Ui.ActionKeyTarget target;
        if (fromKey)
        {
            // UISceneGame::vfunc_13 (uiscenegame.cpp:1429-1436): TryActivateCurrentAction runs hold-enabled actions
            // (InteractNpcAction 0x11, vfunc_11() == true) while 0x493e2 is held; every other action runs on pressed only.
            int code = ls != null ? ls.ActionKeyCode(actionKeys.Current) : Ms2.Ui.Hud.ActionTooltipController.NoAction;
            target = actionKeys.OnKey(down: true, pressed: pressed, actionCode: code, heldItem: held, cubeMode: cubeMode, fishingMap: fishingMap);
        }
        else
        {
            // ActivateCurrentAction (actionkeyobject.cpp:619-620): with an item held (GetHeldItem) the click does nothing
            target = !held && actionKeys.InActiveMap(cubeMode, fishingMap) ? actionKeys.OnPress(heldItem: false) : Ms2.Ui.ActionKeyTarget.None;
        }
        if (target == Ms2.Ui.ActionKeyTarget.None) return;
        switch (target)
        {
            case Ms2.Ui.ActionKeyTarget.FunctionCube: if (Ms2Godot.Net.LiveSession.Instance is { } fcs) fcs.UseFunctionCube(); break;
            case Ms2.Ui.ActionKeyTarget.HomemadeCube: if (Ms2Godot.Net.LiveSession.Instance is { } hms) hms.UseHomemadeCube(); break;
            case Ms2.Ui.ActionKeyTarget.Nurturing: if (Ms2Godot.Net.LiveSession.Instance is { } nus) nus.UseNurturing(); break;
            case Ms2.Ui.ActionKeyTarget.RegistUgc: if (Ms2Godot.Net.LiveSession.Instance is { } ubs) ubs.UseUgcBanner(); break;
            case Ms2.Ui.ActionKeyTarget.Interact:
            case Ms2.Ui.ActionKeyTarget.BillBoard: LiveInteractUse(playerMs2); break;
            case Ms2.Ui.ActionKeyTarget.Banner: if (Ms2Godot.Net.LiveSession.Instance is { } bnus) bnus.UseBannerAction(playerMs2); break;
            case Ms2.Ui.ActionKeyTarget.Portal: LivePortalUse(); break;
            case Ms2.Ui.ActionKeyTarget.Lift: if (Ms2Godot.Net.LiveSession.Instance is { } lls) lls.UseLift(); break;
            case Ms2.Ui.ActionKeyTarget.PullWeapon: if (Ms2Godot.Net.LiveSession.Instance is { } pws) pws.UseWeaponPull(); break;
            case Ms2.Ui.ActionKeyTarget.Reactor: if (!moving && Ms2Godot.Net.LiveSession.Instance is { } rls) rls.UseReactor(); break;
            case Ms2.Ui.ActionKeyTarget.HoldPc: if (Ms2Godot.Net.LiveSession.Instance is { } hps) hps.UseHoldPc(); break;
            case Ms2.Ui.ActionKeyTarget.ReleasePc: if (Ms2Godot.Net.LiveSession.Instance is { } rps) rps.UseReleasePc(); break;
            case Ms2.Ui.ActionKeyTarget.TreeWatering: if (Ms2Godot.Net.LiveSession.Instance is { } tus) tus.UseTreeWatering(); break;
            case Ms2.Ui.ActionKeyTarget.Hold: if (Ms2Godot.Net.LiveSession.Instance is { } hos) hos.UseHold(); break;
            case Ms2.Ui.ActionKeyTarget.QuestUserFind: if (Ms2Godot.Net.LiveSession.Instance is { } ufs) ufs.UseQuestUserFind(); break;
            // PutDownLiftableAction::vfunc_2 (@0x14095ad50): the active craft's ConfirmPlacement, which sends
            // RequestCube 10 for a free cell (see CubeCraftState.ConfirmPlacement for what stays open).
            case Ms2.Ui.ActionKeyTarget.PutDownLiftable:
                if (Ms2Godot.Net.LiveSession.Instance is { } pls) pls.ConfirmPlacement();
                break;
            case Ms2.Ui.ActionKeyTarget.Talk: talk?.UseTalkAction(); break;
            case Ms2.Ui.ActionKeyTarget.Fishing: if (Ms2Godot.Net.LiveSession.Instance is { } fs) fs.UseFishingCast(); break;
            case Ms2.Ui.ActionKeyTarget.FittingDoll: if (Ms2Godot.Net.LiveSession.Instance is { } fds) fds.UseFittingDoll(); break;
        }
    }

    System.Action<Ms2.Ui.ActionKeyTarget, Ms2.Ui.ActionKeyTarget> leaveOldAction;
    int leaveWasCode;

    /// <summary>
    /// The old action's vfunc_3 of Unk_ActionKeyManager::Update (actionkeyobject.cpp:575-577), which runs before the polled action's
    /// vfunc_4 can refuse (<see cref="Ms2.Ui.ActionKeyPoll.Update"/>): a portal's closes the dungeon room dialog, the function cube's
    /// and the banner's (RegistUgcAction::vfunc_3, :1756-1760) end their polls, the interact and billboard actions
    /// (InteractAction::vfunc_3, :1501-1509) forget their pick.
    /// </summary>
    void LeaveOldAction(Ms2.Ui.ActionKeyTarget was, Ms2.Ui.ActionKeyTarget polled)
    {
        var ls = Ms2Godot.Net.LiveSession.Instance;
        if (was == Ms2.Ui.ActionKeyTarget.Portal && polled != was) ls?.LeavePortal();
        else if (was == Ms2.Ui.ActionKeyTarget.FunctionCube && polled != was) ls?.ClearFunctionCubePoll();
        else if (was == Ms2.Ui.ActionKeyTarget.HomemadeCube && polled != was) ls?.ClearHomemadeCubePoll();
        else if (was == Ms2.Ui.ActionKeyTarget.Nurturing && polled != was) ls?.ClearNurturingPoll();
        else if (was == Ms2.Ui.ActionKeyTarget.RegistUgc && polled != was) ls?.LeaveUgcBanner();
        else if (leaveWasCode >= 0) ls?.LeaveActionKey(leaveWasCode, polled);
    }

    /// <summary>Live: the action key's poll at the player's point; true when the player stands in a portal the key goes to.</summary>
    System.Func<bool> acceptPortal;

    /// <summary>PortalAction::vfunc_4 for the action key's change of m_nCur (<see cref="Ms2.Ui.ActionKeyPoll.Offer"/>).</summary>
    bool LivePortalAccept() => Ms2Godot.Net.LiveSession.Instance is { } ls && ls.AcceptPortal();

    public bool LivePortalPoll()
    {
        if (offline || player == null || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return false;
        return ls.PollPortal(FieldPortals.ToMs2(player.GlobalPosition));
    }

    /// <summary>Live: the action key on the polled portal (its checks, then the move request or nothing).</summary>
    public void LivePortalUse()
    {
        if (offline || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return;
        ls.UsePortal();
    }

    /// <summary>Live: the function cube poll (key 1, actionkeyobject.cpp:2040) from the player's point, or the ridee's when
    /// riding (PCBase::FUN_1416767d0, pcbase.cpp:3235).</summary>
    public bool LiveFunctionCubePoll(Ms2.Formats.Model.Vec3 at)
    {
        if (offline || player == null || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return false;
        var ridee = player.Mount?.Visual;
        return ls.PollFunctionCube(ridee != null && IsInstanceValid(ridee) ? FieldPortals.ToMs2(ridee.GlobalPosition) : at);
    }

    /// <summary>Live: the interact poll at the player's point; the npc search measures from the ridee when riding
    /// (WorldService::FindNearestNpc, worldservice_1.cpp:6443-6448).</summary>
    public bool LiveInteractPoll(Ms2.Formats.Model.Vec3 at)
    {
        if (offline || player == null || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return false;
        var ridee = player.Mount?.Visual;
        var npcAt = ridee != null && IsInstanceValid(ridee) ? FieldPortals.ToMs2(ridee.GlobalPosition) : at;
        return ls.PollInteract(at, npcAt, player.FacingRotZ, player.Cubes);
    }

    /// <summary>Live: the lift poll from the player's point, or the ridee's when riding (PCBase::FUN_1416767d0,
    /// pcbase.cpp:3235).</summary>
    public bool LiveLiftPoll(Ms2.Formats.Model.Vec3 at)
    {
        if (offline || player == null || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return false;
        var ridee = player.Mount?.Visual;
        return ls.PollLift(ridee != null && IsInstanceValid(ridee) ? FieldPortals.ToMs2(ridee.GlobalPosition) : at);
    }

    /// <summary>Live: the put-down poll (key 0xc) from the player's point and facing, the ridee's when riding
    /// (PCBase::FUN_1416767d0, GetRideeAwareRotation), against the field's cubes.</summary>
    public bool LivePutDownPoll(Ms2.Formats.Model.Vec3 at)
    {
        if (offline || player == null || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return false;
        var ridee = player.Mount?.Visual;
        return ls.PollPutDown(ridee != null && IsInstanceValid(ridee) ? FieldPortals.ToMs2(ridee.GlobalPosition) : at, player.FacingRotZ,
            player.Cubes);
    }

    /// <summary>Live: the reactor poll (key 0x1a) from the player's point, or the ridee's when riding
    /// (ReactorAction::FUN_14095fcb0, PCBase::FUN_1416767d0).</summary>
    public bool LiveReactorPoll(Ms2.Formats.Model.Vec3 at)
    {
        if (offline || player == null || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return false;
        var ridee = player.Mount?.Visual;
        return ls.PollReactor(ridee != null && IsInstanceValid(ridee) ? FieldPortals.ToMs2(ridee.GlobalPosition) : at);
    }

    public bool LiveInteractBillBoardPoll(Ms2.Formats.Model.Vec3 at) =>
        !offline && player != null && !moving && Ms2Godot.Net.LiveSession.Instance is { } ls && ls.PollInteractBillBoard(at);

    public void LiveInteractTick(Ms2.Formats.Model.Vec3 at, bool playerMoved)
    {
        if (offline || moving || Ms2Godot.Net.LiveSession.Instance is not { } ls) return;
        ls.TickInteract(at, playerMoved);
        ls.TickReactor(at, playerMoved);
    }

    public bool LiveInteractUse(Ms2.Formats.Model.Vec3 at) =>
        !offline && !moving && Ms2Godot.Net.LiveSession.Instance is { } ls && ls.UseInteract(at);

    /// <summary>The own pc, for the live harness's scripted steps (LiveSession MS2_LIVE_MOVES "hop:").</summary>
    public Player LivePlayer => player;

    /// <summary>A scripted live run: puts the player in the registered portal <paramref name="id"/>'s box (as a walk into it
    /// ends); false when the server listed no such portal with a box here. The put skips the walk from outside every
    /// box, so the last-used latch (DAT_143ab288c, cleared by PortalAction::vfunc_1 when no portal holds the player) is
    /// cleared as that walk would: after arriving inside another portal's box the latch would still name the last map's portal.</summary>
    public bool StandInPortal(int id)
    {
        if (player == null || Ms2Godot.Net.LiveSession.Instance is not { Portals: { } portals } ls || portals.ById(id) is not { HasBox: true } p) return false;
        ls.PortalAction.LastUsed = 0;
        player.GlobalPosition = FieldBuilder.ToGodotPoint(p.Center) + new Vector3(0, 5, 0);
        player.Velocity = Vector3.Zero;
        return true;
    }

    bool TryEnter()
    {
        var p = portals.At(FieldPortals.ToMs2(player.GlobalPosition));
        return p != null && Enter(p);
    }

    // ---- proof run: Tria -> portal -> target field, walk off and back in, back in Tria ----

    void PlanShots()
    {
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        player.ScriptDriven = true;
        int leg = Travel.ShotLeg++;
        if (leg == 0 && emoticonNpcs != null) { PlanEmoticons(); return; }
        if (leg == 0)
        {
            var p = portals.ById(shotPortal);
            if (p == null) { GD.PushError($"no portal {shotPortal}"); GetTree().Quit(4); return; }
            // stand 300 in front of the portal, facing it, then walk in and use it
            double yaw = p.RotZDeg * Math.PI / 180;
            var front = FieldBuilder.ToGodotPoint(new Vec3(Math.Sin(yaw), -Math.Cos(yaw), 0));
            var target = FieldBuilder.ToGodotPoint(p.Position);
            steps.Enqueue(("settle", 1.5f, null, "1_spawn.png"));
            PlanTalk();
            steps.Enqueue(("teleport", 0, () => { player.GlobalPosition = target + front * 300 + new Vector3(0, 20, 0); player.Face(-front); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 1.0f, null, "2_before_portal.png"));
            steps.Enqueue(("walk", 4f, () => target - player.GlobalPosition, null));
            steps.Enqueue(("enter", 0, null, "3_in_portal.png"));
        }
        else if (leg == 1)
        {
            steps.Enqueue(("settle", 1.5f, null, "4_arrived.png"));
            var start = player.GlobalPosition;
            var face = new Vector3(Mathf.Sin(player.Visual.Rotation.Y), 0, Mathf.Cos(player.Visual.Rotation.Y));
            // walk off along the arrival facing; when something blocks the body, turn a quarter and try again
            var tries = new[] { face, face.Rotated(Vector3.Up, Mathf.Pi / 2), face.Rotated(Vector3.Up, -Mathf.Pi / 2), -face };
            int tryIndex = 0; float tryTime = 0; var tryFrom = start;
            steps.Enqueue(("walk", 1.6f, () =>
            {
                tryTime += (float)GetPhysicsProcessDeltaTime();
                if (tryTime > 0.3f && (player.GlobalPosition - tryFrom).Length() < 20 && tryIndex < tries.Length - 1) { tryIndex++; tryTime = 0; tryFrom = player.GlobalPosition; }
                return tries[tryIndex];
            }, "5_walked_off.png"));
            steps.Enqueue(("walk", 4f, () => start - player.GlobalPosition, null));
            steps.Enqueue(("enter", 0, null, "6_back_in_portal.png"));
        }
        else
        {
            steps.Enqueue(("settle", 1.5f, null, "7_back_in_tria.png"));
            steps.Enqueue(("settle", 0.6f, null, "8_later.png"));      // the props' controllers move between the two
            steps.Enqueue(("quit", 0, null, null));
        }
    }

    static Vector2? MapXY(string arg)
    {
        var v = arg.Split(',');
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return v.Length == 2 && float.TryParse(v[0], System.Globalization.NumberStyles.Float, inv, out float x)
            && float.TryParse(v[1], System.Globalization.NumberStyles.Float, inv, out float y) ? new Vector2(x, y) : null;
    }

    /// <summary>The talk shots' npc of this id: the first spawned, or with --sandbox-npc-near the one closest to that map point.</summary>
    FieldNpcs.Placed Pick(IEnumerable<FieldNpcs.Placed> npcs, int id)
    {
        var all = npcs.Where(x => x.Row.Id == id);
        if (shotNpcNear is not { } near) return all.FirstOrDefault();
        var at = FieldBuilder.ToGodotPoint(new Vec3(near.X, near.Y, 0));
        return all.OrderBy(x => new Vector2(x.Position.X - at.X, x.Position.Z - at.Z).LengthSquared()).FirstOrDefault();
    }

    /// <summary>Stands the player before the talk shots' npc, facing it: at --sandbox-stand, else 120 in front of it.</summary>
    void StandBefore(FieldNpcs.Placed n)
    {
        if (shotStand is { } s)
        {
            var p = FieldBuilder.ToGodotPoint(new Vec3(s.X, s.Y, 0));
            p.Y = n.Position.Y + 20;
            player.GlobalPosition = p;
            var to = n.Position - p; to.Y = 0;
            if (to.LengthSquared() > 0) player.Face(to.Normalized());
            GD.Print($"talk npc {n.Row.Id} at {n.Position.X:0},{-n.Position.Z:0}; player stands at {s.X:0},{s.Y:0}");
            return;
        }
        double yaw = n.Root.Rotation.Y;
        var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
        player.GlobalPosition = n.Position + front * 120 + new Vector3(0, 20, 0); player.Face(-front);
        var at = player.GlobalPosition;
        GD.Print($"talk npc {n.Row.Id} at {n.Position.X:0},{-n.Position.Z:0}; player stands at {at.X:0},{-at.Z:0}");
    }

    /// <summary>Proof of the npc presence and talk: stand before an npc with a name tag and a script, talk, page, close, walk into it.</summary>
    /// <summary>
    /// The emoticon shots (--sandbox-shots DIR --sandbox-emoticons ID[,ID...]): a shot before each npc named, then a quest giver
    /// of the field (an npc that starts and completes a quest it can offer now) through its marks: can start, in progress,
    /// can complete. Then the emoticons' frame cost.
    /// </summary>
    void PlanEmoticons()
    {
        steps.Enqueue(("settle", 1.5f, null, "e0_spawn.png"));
        if (talk == null || emoticons?.Controller == null) { GD.Print("no emoticons"); steps.Enqueue(("quit", 0, null, null)); return; }
        var friendly = spawned.Where(x => !x.Mob && x.Row.Friendly != 0).ToList();
        foreach (var n in friendly)
        {
            var m = talk.QuestMark(n.Row.Id);
            if (!string.IsNullOrEmpty(n.Row.Icon) || m.State != 4)
                GD.Print($"emoticon npc {n.Row.Id} kind {n.Row.Kind} icon '{n.Row.Icon}' mark {m.State} quest {m.QuestId}");
        }
        foreach (int id in emoticonNpcs)
        {
            var n = Pick(spawned, id);
            if (n == null) { GD.Print($"no npc {id}"); continue; }
            steps.Enqueue(("teleport", 0, () => { StandBefore(n); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 1.5f, null, $"e1_{id}.png"));
        }
        var quests = NpcTalk.ClientQuests(packs);
        var giver = friendly.Select(n => (n, m: talk.QuestMark(n.Row.Id)))
                            .FirstOrDefault(x => x.m.State == 0 && quests.Quest(x.m.QuestId) is { } d && d.CompleteNpc == x.n.Row.Id);
        if (giver.n != null)
        {
            int q = giver.m.QuestId;
            GD.Print($"emoticon quest giver {giver.n.Row.Id}: quest {q}");
            steps.Enqueue(("teleport", 0, () => { StandBefore(giver.n); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 1.5f, null, "e2_quest_start.png"));
            steps.Enqueue(("teleport", 0, () => { GD.Print($"accept {q} (in progress): {talk.SandboxAccept(q, false)}"); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 1.5f, null, "e3_quest_progress.png"));
            steps.Enqueue(("teleport", 0, () => { talk.SandboxForget(q); GD.Print($"accept {q} (met): {talk.SandboxAccept(q, true)}"); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 1.5f, null, "e4_quest_complete.png"));
        }
        else GD.Print("no quest giver with a startable quest it also completes");
        steps.Enqueue(("teleport", 0, () =>
        {
            var c = emoticons.Controller;
            GD.Print($"emoticons: {c.Entities.Count} entities, {c.Entities.Values.Count(e => e.Active)} active, {c.ClipsMade} clips, " +
                     $"{emoticons.FrameMs / Math.Max(1, emoticons.Frames):0.000} ms a frame over {emoticons.Frames} frames");
            return Vector3.Zero;
        }, null));
        steps.Enqueue(("quit", 0, null, null));
    }

    void PlanTalk()
    {
        var n = shotNpc != 0 ? Pick(spawned, shotNpc) : spawned.FirstOrDefault(x => x.Row.Nametag && x.Row.Friendly == 2 && !x.Row.CapsuleIgnore && x.Row.Illust != null
              && packs.Exists("Resource/Image", $"quest/illust/{x.Row.Illust.ToLowerInvariant()}.dds"));
        if (n == null || talk == null) { GD.Print("no npc for the talk shots"); return; }
        steps.Enqueue(("teleport", 0, () => { StandBefore(n); return Vector3.Zero; }, null));
        steps.Enqueue(("settle", 1.2f, null, "1a_npc_nametag.png"));
        // a chosen npc is talked to twice: a quest giver's first talk accepts (the select's first choice is its first quest),
        // the second shows the started quest's progress or complete talk
        for (int round = 1; round <= (shotNpc != 0 ? 2 : 1); round++)
        {
            string r = round == 1 ? "" : $"r{round}_";
            steps.Enqueue(("teleport", 0, () => { GD.Print($"talkable: {talk.FindTalkable()?.Row.Id}"); talk.ActionKey(); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 2.0f, null, $"1b_{r}talk.png"));
            // the action key through the pages (a choice page picks its first choice), a shot of each, up to 12
            for (int k = 1; k <= 12; k++)
            {
                int at = k;
                steps.Enqueue(("teleport", 0, () =>
                {
                    if (talk.Open) { talk.ActionKey(); GD.Print($"talk page {at}: script {talk.ScriptId} page {talk.Page + 1}"); }
                    return Vector3.Zero;
                }, null));
                steps.Enqueue(("settle", 0.8f, null, $"1c_{r}talk_page{at:00}.png"));
            }
            steps.Enqueue(("teleport", 0, () => { talk.End(); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 1.5f, null, $"1d_{r}talk_closed.png"));
        }
        steps.Enqueue(("walk", 2.0f, () => n.Position - player.GlobalPosition, null));
        steps.Enqueue(("settle", 0.3f, null, "1e_walked_into_npc.png"));
        steps.Enqueue(("teleport", 0, () =>
        {
            var d = player.GlobalPosition - n.Position; d.Y = 0;
            GD.Print($"walked into npc {n.Row.Id}: stopped {d.Length():0} from its centre (capsule radius {n.Row.CapsuleRadius})");
            return Vector3.Zero;
        }, null));
    }

    /// <summary>
    /// The live talk proof (--sandbox-shots DIR --sandbox-npc ID[,ID...] on a live session): wait for the server's npcs, then for each
    /// npc in turn stand in front of it and talk to it through every page, with a shot of each. One npc is talked to twice.
    /// On a quest page (accept, complete, progress) the run stops pressing next and ends the talk, since that next makes the server
    /// start or complete the quest and grant its rewards; --sandbox-quest-sends lets it press next there too (only for a character
    /// whose quest records may change).
    /// </summary>
    void PlanLiveTalk()
    {
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        Travel.ShotLeg++;
        var live = Ms2Godot.Net.LiveSession.Instance;
        FieldNpcs.Placed Find(int id) => live == null ? null : Pick(live.TalkNpcs, id);
        var order = shotNpcs.Count == 1 ? new List<int> { shotNpcs[0], shotNpcs[0] } : shotNpcs;
        steps.Enqueue(("wait", 40f, () => order.All(id => Find(id) != null) ? Vector3.One : Vector3.Zero, "1_live_field.png"));
        steps.Enqueue(("teleport", 0, () =>
        {
            GD.Print($"live npcs: {string.Join(" ", live?.TalkNpcs.Select(x => x.Row.Id).Distinct().OrderBy(x => x) ?? Enumerable.Empty<int>())}");
            return Vector3.Zero;
        }, null));
        for (int round = 0; round < order.Count; round++)
        {
            int npcId = order[round];
            string r = round == 0 ? "" : $"r{round + 1}_";
            steps.Enqueue(("teleport", 0, () =>
            {
                var n = Find(npcId);
                if (n == null) { GD.PushError($"no live npc {npcId}"); return Vector3.Zero; }
                StandBefore(n);
                return Vector3.Zero;
            }, null));
            steps.Enqueue(("settle", 1.0f, null, $"1a_{r}npc_{npcId}.png"));
            steps.Enqueue(("teleport", 0, () => { GD.Print($"talkable: {talk?.FindTalkable()?.Row.Id}"); talk?.ActionKey(); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 3.0f, null, $"1b_{r}talk.png"));
            for (int k = 1; k <= 12; k++)
            {
                int at = k;
                steps.Enqueue(("teleport", 0, () =>
                {
                    if (talk == null || !talk.Open) return Vector3.Zero;
                    if (talk.OnQuestPage && !liveQuestSends)
                    {
                        GD.Print($"talk page {at}: script {talk.ScriptId} is a quest page, the talk ends ({Flag.SANDBOX_QUEST_SENDS} to go on)");
                        talk.End();
                        return Vector3.Zero;
                    }
                    talk.ActionKey(); GD.Print($"talk page {at}: script {talk.ScriptId} page {talk.Page + 1}");
                    return Vector3.Zero;
                }, null));
                steps.Enqueue(("settle", 1.5f, null, $"1c_{r}talk_page{at:00}.png"));
            }
            steps.Enqueue(("teleport", 0, () => { talk?.End(); return Vector3.Zero; }, null));
            steps.Enqueue(("settle", 2.0f, null, $"1d_{r}talk_closed.png"));
        }
        steps.Enqueue(("quit", 0, null, null));
    }

    void RunSteps(float dt)
    {
        if (shotWait > 0 || steps.Count == 0) { player.Input2 = Vector2.Zero; return; }
        var (what, secs, dir, shot) = steps.Peek();
        switch (what)
        {
            case "teleport": dir(); steps.Dequeue(); return;
            case "quit": GD.Print("sandbox shots done"); packs.Dispose(); GetTree().Quit(0); steps.Clear(); return;
            case "walk":
                {
                    var d = dir();
                    d.Y = 0;
                    var p = portals.At(FieldPortals.ToMs2(player.GlobalPosition));
                    bool arrived = shot == null && p != null && d.Length() < 40;
                    SetInput(d.Length() > 1e-3f ? d.Normalized() : Vector3.Zero);
                    stepTime += dt;
                    if (arrived || stepTime >= secs) Finish(shot);
                    return;
                }
            case "wait":
                player.Input2 = Vector2.Zero;
                stepTime += dt;
                if (dir() != Vector3.Zero || stepTime >= secs) Finish(shot);
                return;
            case "enter":
                {
                    player.Input2 = Vector2.Zero;
                    var p = portals.At(FieldPortals.ToMs2(player.GlobalPosition));
                    if (p == null) { GD.PushError($"not in a portal at {FieldPortals.ToMs2(player.GlobalPosition)}"); Shot("error_not_in_portal.png"); GetTree().Quit(5); steps.Clear(); return; }
                    Shot(shot);
                    steps.Clear();
                    Enter(p);
                    return;
                }
            default:
                player.Input2 = Vector2.Zero;
                stepTime += dt;
                if (stepTime >= secs) Finish(shot);
                return;
        }
    }

    void Finish(string shot)
    {
        player.Input2 = Vector2.Zero;
        if (shot == null) { steps.Dequeue(); stepTime = 0; return; }
        shotWait = 3;
    }

    void NextStep(bool takeShot)
    {
        var (_, _, _, shot) = steps.Dequeue();
        stepTime = 0;
        if (takeShot && shot != null) Shot(shot);
    }

    void Shot(string file)
    {
        var path = System.IO.Path.Combine(shotDir, $"{Travel.ShotLeg - 1}_{file}");
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"shot {path} pos ms2 {FieldPortals.ToMs2(player.GlobalPosition)}");
    }

    /// <summary>World direction -> the player's camera-relative input (Player: forward = (-sin, 0, -cos) of CameraYaw).</summary>
    void SetInput(Vector3 d)
    {
        var fwd = new Vector3(-Mathf.Sin(player.CameraYaw), 0, -Mathf.Cos(player.CameraYaw));
        var right = new Vector3(-fwd.Z, 0, fwd.X);
        player.Input2 = new Vector2(d.Dot(right), d.Dot(fwd));
        player.WalkMode = false;
    }
}
