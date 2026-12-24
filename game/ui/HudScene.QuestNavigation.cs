using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// CQuestNavigator (questnavigator.cpp) and UIQuestNavigation (uiquestnavigation.cpp) in the field's HUD: the navigator
/// keeps the tracked quest, its trace and its 3D guide beam (Eff_Quest_Navigation.nif, OnCompleteMyPC :262 / FUN_140c99ee0 :215 /
/// RemoveNavigationEffect :200), the movie draws the markers over the player, the quest npcs (anchored at their "Eff_UI" dummy,
/// NpcNavigationEntity::vfunc_7 :294), active interact objects (CInteractObject::vfunc_7, m_nState == 1) and the portal on the path.
/// Both start when the field's contents are up (the client's NotifyCreateMyPC, the object notifies, NotifyCompleteMyPC), and each
/// frame runs the navigator (FUN_140c99ee0) and then the movie (vfunc_15).
/// </summary>
public partial class HudScene
{
    QuestNavigator questNavigator;
    QuestNavigationController questNavigation;
    Control questNavigationSlot;
    Action unwatchQuestNavigation;
    bool questNavigationOpened;                        // tried once per HUD: an open without a quest log is not retried each frame
    /// <summary>The tracked quest id (game option Etc m_n30 / tracingQuestID): read on NotifyCreateMyPC, written by SelectQuest,
    /// which saves the character file when it changes (questnavigator.cpp:290-299).</summary>
    static int questNavigationTracked
    {
        get => (int)GameOptions.Etc.TracingQuestId;
        set
        {
            if (GameOptions.Etc.TracingQuestId == (uint)value) return;
            GameOptions.Etc.TracingQuestId = (uint)value;
            GameOptions.SaveCharacterSettings();
        }
    }
    // CQuestNavigationMap's trace table, built once per quest table (one per string language) and gone with it
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<QuestTable, QuestNavigationMap> questNavigationMaps = new();
    QuestNavigationMap questNavigationMap;             // the one over questTable
    readonly Dictionary<int, World.FieldNpcs.Placed> questNavigationNpcs = new();
    // the field's interact objects by name: their row id and position, read once at open (the entities do not move)
    readonly Dictionary<string, (int RowId, Vec3 Position)> questNavigationProps = new(StringComparer.OrdinalIgnoreCase);
    // the trace's portals: live the server's registered portals with their CPortal shown flag, offline the field's own
    readonly QuestNavigationPortals questNavigationPortals = new();
    MovieDialog questNavigationMovie;
    // CQuestNavigator::m_10 (questnavigator.cpp:268): Eff_Quest_Navigation.nif attached to the field, culled until BeamShown
    Net.EffectInstance questNavigationBeam;
    Func<string, bool> questNavigationPropActive;
    const string QuestBeamArchive = "Resource/Model/Effect", QuestBeamEntry = "etc/eff_quest_navigation.nif";

    // The client loads the markers into layer 0x1f (uiquestnavigation.cpp:502), over the windows (0x19), so the player's "38 m"
    // drew across an open inventory (GitHub issue #151). Ours sits in the action guide's layer (9): under every window, over
    // the field, and shown and hidden by the same layer switches as the layer it replaces (field layers, visible steps, talk,
    // cut scene, beauty shop, mini games).
    const int QuestNavigationLayer = Ms2.Ui.CommonDepth.ActionGuide;   // = QuestNavigationController.LoadLayer

    void QuestNavigationSlot(Control ui) =>
        ui.AddChild(questNavigationSlot = new DepthSlot { Name = "uiquestnavigation", Layer = QuestNavigationLayer, MouseFilter = Control.MouseFilterEnum.Ignore });

    // the navigator while the field's contents are not up yet (QuestNavigatorEvents.WatchUntilFieldIsUp)
    QuestNavigator questNavigatorWaiting;
    Action unwatchQuestNavigatorWaiting;

    /// <summary>A field is entered: until <see cref="OpenQuestNavigation"/> the quest events select and drop the tracked quest here.</summary>
    void WaitQuestNavigation()
    {
        StopWaitingQuestNavigation();
        if (questNavigator != null || questTable == null || questGuideSide?.State is not { } state || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        questNavigatorWaiting = new QuestNavigator(questTable, state)
        {
            FieldId = () => xblockFieldId,
            ParentField = ParentFieldOf,
            LoadTracked = () => questNavigationTracked,
            SaveTracked = id => questNavigationTracked = id,
        };
        unwatchQuestNavigatorWaiting = QuestNavigatorEvents.WatchUntilFieldIsUp(live.Quests, questNavigatorWaiting, state.Get);
    }

    void StopWaitingQuestNavigation()
    {
        unwatchQuestNavigatorWaiting?.Invoke();
        unwatchQuestNavigatorWaiting = null;
        questNavigatorWaiting = null;
    }

    /// <summary>GetQuestNavigator()->IsSelected: before any navigator (offline, while the field loads) the saved id.</summary>
    bool QuestTraced(int id) => (questNavigator ?? questNavigatorWaiting)?.IsSelected(id) ?? (id != 0 && questNavigationTracked == id);

    void SelectTracedQuest(int id)
    {
        if ((questNavigator ?? questNavigatorWaiting) is { } n) n.SelectQuest(id);
        else questNavigationTracked = id;
    }

    /// <summary>The field is up: the navigator and the movie are made and every object of the field gets its marker.</summary>
    void OpenQuestNavigation(World.FieldContents fc)
    {
        questNavigationOpened = true;
        var log = QuestLogSource();
        if (log == null || questTable == null) return;
        try { questNavigationMap ??= questNavigationMaps.GetValue(questTable, t => new QuestNavigationMap(t, fieldMeta, QuestMapGraph.Shared(assets.Packs).Graph)); }
        catch (Exception e) { GD.PushWarning("quest navigation map: " + e.Message); }
        var live = Ms2Godot.Net.LiveSession.Instance;
        int FieldNow() => live?.FieldId is int f and not 0 ? f : fc.FieldId;
        var nav = questNavigator = new QuestNavigator(questTable, log.State)
        {
            Map = questNavigationMap,
            FieldId = FieldNow,
            ParentField = ParentFieldOf,
            PlayerPosition = QuestNavigationPlayer,
            NearestNpc = QuestNavigationNearestNpc,
            NearestInteract = QuestNavigationNearestInteract,
            NearestLiftable = QuestNavigationNearestLiftable,
            Portals = () => questNavigationPortals.Trace,
            CanShowBeam = QuestBeamAllowed,
            LoadTracked = () => questNavigationTracked,
            SaveTracked = id => questNavigationTracked = id,
        };
        try { nav.Strings = QuestStrings.Load(assets.Packs, GameOptions.StringLanguage); }
        catch (Exception e) { GD.PushWarning("quest navigation strings: " + e.Message); }

        var c = questNavigation = new QuestNavigationController
        {
            FieldId = FieldNow,
            CanShowBeam = QuestBeamAllowed,
            PlayerPosition = () => QuestNavigationPlayer() is { } p ? new QuestNavigationController.Point((float)p.X, (float)p.Y, (float)p.Z) : null,
            NpcDead = id => questNavigationNpcs.TryGetValue(id, out var n) ? QuestNavigationNpcDead(id, n) : null,
            NpcAnchor = id => questNavigationNpcs.TryGetValue(id, out var n) ? NpcAnchorOf(n) : null,
            PropActive = QuestNavigationPropActive,
            PropPosition = name => questNavigationProps.TryGetValue(name, out var e) ? new QuestNavigationController.Point((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z) : null,
            PortalPosition = id => questNavigationPortals.PositionOf(id) is { } p ? new QuestNavigationController.Point((float)p.X, (float)p.Y, (float)p.Z) : null,
            PortalShown = questNavigationPortals.ShownOf,
            Project = ProjectQuestNavigation,
            NpcNametagOffset = World.FieldContents.Constants(assets.Packs).Float("OffsetNpcNametag", 5),
        };
        questNavigationPropActive = name => QuestNavigationPropActive(name) == true;
        // NotifyCreateMyPC: the tracked quest back; the quest guide lists its entities with the navigator's state
        // (SetQuestNavigationState), so a tracked id the restore dropped is listed again without the top slot
        int trackedBefore = questNavigatorWaiting?.Result.QuestId ?? questNavigationTracked;
        StopWaitingQuestNavigation();
        nav.OnCreateMyPc();
        if (nav.Result.QuestId != trackedBefore) questGuideSide?.QueueRebuild();
        // the object notifies: OnAddNpc, OnAddInteract, OnAddPortal
        // offline the field's own spawns; live the npcs of FieldAddNpc, those made before the field was up and then each add
        // and remove as it comes (OnFieldAddNpc / OnFieldRemoveNpc)
        int offlineId = 0;
        foreach (var n in fc.SpawnedNpcs)
            AddQuestNavigationNpc(n.ObjectId != 0 ? n.ObjectId : --offlineId, n);      // offline npcs have no object id: a negative key
        if (live != null)
            foreach (var n in live.LiveNpcs)
                AddQuestNavigationNpc(n.ObjectId, n);
        foreach (var e in fc.Map?.Entities ?? Enumerable.Empty<FieldEntity>())
        {
            if (!Ms2.Ui.LiveInteractObjects.IsInteractEntity(e)) continue;
            string key = QuestNavigationFinders.InteractKey(e);
            if (string.IsNullOrEmpty(key)) continue;
            int rowId = (int)e.Number("interactID");
            if (rowId <= 0) continue;
            questNavigationProps[key] = (rowId, e.Position);
            c.AddInteract(key, rowId, MinimapIcons.InteractRowOf(assets.Packs, rowId).type);
        }
        // OnAddLiftable: a marker for every lift bound to its field entity (NotifyAddLiftable at BindEntity); those attached
        // before this open now, the later ones as they bind; the lift state and position for the markers
        Action unwatchLifts = live != null ? c.WatchLifts(live.Liftables) : null;
        // OnAddPortal: live the portals the server registered (their shown flag is the packet's, then the quest mask with the
        // player's quests: a hidden xblock portal that the tracked quest's mask opens is on the trace), each later register
        // as it comes; offline the field's own portals
        Action unwatchPortals = null;
        if (live?.Portals is { } lps && lps.FieldId == fc.FieldId)
            unwatchPortals = questNavigationPortals.Watch(lps, id => c.AddPortal(id));
        else
            foreach (var p in fc.Portals.All)
            {
                var portal = p;
                questNavigationPortals.Add(p.Id, p.TargetField, () => portal.Position, () => portal.Visible);
                c.AddPortal(p.Id);
            }
        // NotifyCompleteMyPC: the player's marker, the beam (Eff_Quest_Navigation.nif, questnavigator.cpp:262-282) and the context
        CreateQuestNavigationBeam();
        c.CompleteMyPc();
        nav.OnCompleteMyPc();

        questNavigationMovie = new MovieDialog(assets, c, NewModel(), ScreenMode.PixelSize(GetWindow()));
        questNavigationSlot.AddChild(questNavigationMovie);

        if (live != null)
        {
            // UIQuestEventListener: the navigator's slots 1, 2, 3, 5, 6 and 7 as the dispatcher routes each quest packet
            Action unwatchQuests = Ms2.Ui.Hud.QuestNavigatorEvents.Watch(live.Quests, nav, log.State.Get);
            Action<World.FieldNpcs.Placed> onNpcAdded = n => AddQuestNavigationNpc(n.ObjectId, n);
            Action<int> onNpcRemoved = id =>
            {
                // NotifyRemoveNpc: the marker goes before the npc is freed
                if (questNavigationNpcs.Remove(id)) questNavigation?.RemoveNpc(id);
            };
            live.NpcAdded += onNpcAdded;
            live.NpcRemoved += onNpcRemoved;
            unwatchQuestNavigation = () =>
            {
                unwatchQuests();
                live.NpcAdded -= onNpcAdded;
                live.NpcRemoved -= onNpcRemoved;
                unwatchLifts?.Invoke();
                unwatchPortals?.Invoke();
            };
        }
    }

    /// <summary>The frame: the navigator's trace, the 3D beam pose (FUN_140c99ee0, questnavigator.cpp:227-236), then the movie's markers.</summary>
    void QuestNavigationTick()
    {
        if (questNavigator == null) return;
        // IsShown each frame: a portal the server or a quest mask shows or hides after the field is up
        questNavigationPortals.Sync();
        questNavigator.Frame();
        UpdateQuestNavigationBeam();
        questNavigation.Tick(questNavigator.Result, questNavigator.Context);
    }

    /// <summary>CQuestNavigator::OnCompleteMyPC (@0x140c9a1c0, questnavigator.cpp:262-282): load Eff_Quest_Navigation.nif onto the field, culled.</summary>
    void CreateQuestNavigationBeam()
    {
        RemoveQuestNavigationBeam();
        field ??= FindField(this);
        if (field == null) return;
        try
        {
            var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), assets.Packs);
            builder.TextureArchives = new[] { QuestBeamArchive, ModelBuilder.TextureArchive };
            var scene = EffectScene.Load(GlowWeights.Load(builder.Spec, assets.Packs, QuestBeamArchive, QuestBeamEntry), started: false);
            questNavigationBeam = new Net.EffectInstance(scene, builder, 1e7f, 1) { Name = "QuestNavigationBeam", FileSpace = Transform3D.Identity, Visible = false };
            field.AddChild(questNavigationBeam);
        }
        catch (Exception ex) { GD.PushWarning("quest navigation beam: " + ex.Message); }
    }

    /// <summary>CQuestNavigator::FUN_140c99ee0 (@0x140c99ee0, questnavigator.cpp:224-236): show/hide beam and pose at local
    /// player (or mount while riding, PCBase::vfunc_18, pcbase.cpp:940-945) facing the trace yaw.</summary>
    void UpdateQuestNavigationBeam()
    {
        if (questNavigationBeam == null || !IsInstanceValid(questNavigationBeam)) return;
        var focus = QuestNavigationFocusGodot();
        bool show = questNavigator.BeamShown && focus.HasValue;
        if (questNavigationBeam.Visible != show) questNavigationBeam.Visible = show;
        if (show)
        {
            questNavigationBeam.GlobalPosition = focus.Value;
            questNavigationBeam.Rotation = new Vector3(0, Mathf.DegToRad((float)questNavigator.Result.BeamYawDeg), 0);
        }
    }

    /// <summary>CQuestNavigator::RemoveNavigationEffect (@0x140c99e30, questnavigator.cpp:200-211): detach and free the beam.</summary>
    void RemoveQuestNavigationBeam()
    {
        if (questNavigationBeam != null && IsInstanceValid(questNavigationBeam)) questNavigationBeam.QueueFree();
        questNavigationBeam = null;
    }

    /// <summary>Whether the live 3D quest guide beam is currently visible (for live checks / inspection).</summary>
    internal bool QuestNavigationBeamVisible => questNavigationBeam != null && IsInstanceValid(questNavigationBeam) && questNavigationBeam.Visible;

    void CloseQuestNavigation()
    {
        StopWaitingQuestNavigation();
        unwatchQuestNavigation?.Invoke();
        unwatchQuestNavigation = null;
        RemoveQuestNavigationBeam();
        questNavigation?.Unload();
        questNavigator = null;
        questNavigation = null;
        questNavigationPropActive = null;
        if (questNavigationMovie != null && IsInstanceValid(questNavigationMovie)) questNavigationMovie.QueueFree();
        questNavigationMovie = null;
    }

    /// <summary>
    /// A field move keeps the HUD: the navigator, the movie and the old field's npcs, interact objects and portals go, and
    /// the next field's load opens them again (the client's field leave and NotifyCreateMyPC / NotifyCompleteMyPC).
    /// </summary>
    void ResetQuestNavigation()
    {
        CloseQuestNavigation();
        questNavigationNpcs.Clear();
        questNavigationProps.Clear();
        questNavigationPortals.Clear();
        questNavigationOpened = false;
    }

    /// <summary>For the field move check: open, the movie, the portal entries and the npc entries whose node is freed.</summary>
    internal (bool Opened, MovieDialog Movie, int Portals, int FreedNpcs) QuestNavigationState
    {
        get
        {
            int freed = 0;
            foreach (var n in questNavigationNpcs.Values) if (n.Root == null || !IsInstanceValid(n.Root) || n.Root.IsQueuedForDeletion()) freed++;
            return (questNavigationOpened, questNavigationMovie, questNavigationPortals.Count, freed);
        }
    }

    /// <summary>
    /// For the field move check: the main thread's bytes over <paramref name="frames"/> frames of the HUD's own part of
    /// the trace (FindNearestNpc over every npc of the field, with its IsDead test, then the frame's portal IsShown sync and
    /// the navigator), after ten warm-up frames; and how many npcs the search went over.
    /// </summary>
    internal (long Bytes, int Npcs) QuestNavigationFrameBytes(int frames)
    {
        var ids = new HashSet<int>();
        foreach (var n in questNavigationNpcs.Values) if (n.Row != null) ids.Add(n.Row.Id);
        for (int i = 0; i < 10; i++) { QuestNavigationNearestNpc(ids); QuestNavigationTick(); }
        long b = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < frames; i++) { QuestNavigationNearestNpc(ids); QuestNavigationTick(); }
        return (GC.GetAllocatedBytesForCurrentThread() - b, questNavigationNpcs.Count);
    }

    /// <summary>OnAddNpc: the npc's marker (NotifyAddNpc) by its object id.</summary>
    void AddQuestNavigationNpc(int id, World.FieldNpcs.Placed n)
    {
        if (questNavigation == null || n?.Row == null) return;
        questNavigationNpcs[id] = n;
        questNavigation.AddNpc(id, n.Row.Id);
    }

    /// <summary>CNpc IsDead: a live npc by its object id, an offline one hidden; a freed npc counts as dead.</summary>
    static bool QuestNavigationNpcDead(int id, World.FieldNpcs.Placed n)
    {
        if (n.Root == null || !IsInstanceValid(n.Root)) return true;
        return id > 0 && Ms2Godot.Net.LiveSession.Instance is { } live ? live.NpcDead(id) : !n.Root.Visible;
    }

    /// <summary>For the live run: the own pc put <paramref name="right"/> to the right of and <paramref name="ahead"/> beyond the
    /// target the navigator traces for <paramref name="questId"/> as the camera sees it (Godot axes: forward (-sin yaw, -cos yaw),
    /// right (cos yaw, -sin yaw)), at the target's height; false while that quest has no target. Quest 0 takes the first
    /// started quest of the log that has one.</summary>
    internal bool StandAtQuestTargetScripted(int questId, float right, float ahead)
    {
        if (questNavigator == null) return false;
        TraceResult r = null;
        foreach (var q in QuestLogSource()?.State.Records ?? Array.Empty<QuestRecord>())
        {
            if (questId != 0 ? q.Id != questId : !q.IsActive) continue;
            var tr = new TraceResult { QuestId = q.Id };
            if (questNavigator.TraceQuestTarget(tr) == 0 && tr.Kind != TraceKind.None) { r = tr; break; }
        }
        if (r == null) return false;
        GD.Print($"live: standat quest {r.QuestId} target {r.Kind} at ({r.X:F0}, {r.Y:F0}, {r.Z:F0}) yaw {r.BeamYawDeg:F0} {r.DistanceText}");
        if (player == null) player = FindPlayer(this);
        if (player == null) return false;
        float s = Mathf.Sin(player.CameraYaw), c = Mathf.Cos(player.CameraYaw);
        var t = FieldBuilder.ToGodotPoint(new Vec3(r.X, r.Y, r.Z + 20));
        player.GlobalPosition = t + new Vector3(right * c - ahead * s, 0, -right * s - ahead * c);
        player.Velocity = Vector3.Zero;
        return true;
    }

    /// <summary>WorldService::Update focus position (worldservice_1.cpp:9677-9683) and PCBase::vfunc_18 (pcbase.cpp:940-945):
    /// the mount's world position while riding, else the player's.</summary>
    Vector3? QuestNavigationFocusGodot()
    {
        if (player == null) player = FindPlayer(this);
        if (player == null || !IsInstanceValid(player)) return null;
        var ridee = player.Mount?.Visual;
        return ridee != null && IsInstanceValid(ridee) ? ridee.GlobalPosition : player.GlobalPosition;
    }

    (double X, double Y, double Z)? QuestNavigationPlayer()
    {
        if (QuestNavigationFocusGodot() is not { } g) return null;
        var p = World.FieldPortals.ToMs2(g);
        return (p.X, p.Y, p.Z);
    }

    /// <summary>NpcNavigationEntity::vfunc_7 (@0x140e79010, uiquestnavigation.cpp:294-305): the npc's "Eff_UI" dummy
    /// world position (FUN_141675150("Eff_UI")->GetWorldTranslate()), else its root position (vfunc_18).</summary>
    static QuestNavigationController.Point NpcAnchorOf(World.FieldNpcs.Placed n)
    {
        var world = World.DummyAnchor.Point(n.Row?.EffectDummies, "Eff_UI", n.Model, "Scene Root") ?? n.Position;
        var p = World.FieldPortals.ToMs2(world);
        return new QuestNavigationController.Point((float)p.X, (float)p.Y, (float)p.Z);
    }

    /// <summary>CInteractObject::vfunc_7 (@0x141404070, interactobject.cpp:1806: m_nState == 1; CInteractGatheringObject::vfunc_7
    /// @0x141402940, :1512): live through LiveInteractObjects.IsReactable, offline any xblock interact object in the field.</summary>
    bool? QuestNavigationPropActive(string name)
    {
        if (Ms2Godot.Net.LiveSession.Instance?.InteractObjects is { } io)
            return io.ByName(name) is { } o ? io.IsReactable(o) : null;
        return questNavigationProps.ContainsKey(name) ? true : null;
    }

    /// <summary>WorldService::FindNearestNpcById (@0x141bd49d0, worldservice_1.cpp:7403-7431) over the quest's npc ids:
    /// the closest live npc of the field by the 3D distance from the player's focus position (mount while riding,
    /// worldservice_1.cpp:9679-9683; GameObject +0xbc, FUN_14123daa0, gameobject.cpp:960-963), not the planar distance of
    /// the interact/liftable searches.</summary>
    (double X, double Y, double Z, float Dist)? QuestNavigationNearestNpc(HashSet<int> ids)
    {
        if (ids.Count == 0 || QuestNavigationPlayer() is not { } me) return null;
        (double, double, double, float)? best = null;
        float bestDist = float.MaxValue;
        foreach (var n in questNavigationNpcs.Values)
        {
            if (!ids.Contains(n.Row.Id) || QuestNavigationNpcDead(n.ObjectId != 0 ? n.ObjectId : -1, n)) continue;
            var p = World.FieldPortals.ToMs2(n.Position);
            float d = (float)QuestTrace.Distance(me, (p.X, p.Y, p.Z));
            if (d < bestDist) { bestDist = d; best = (p.X, p.Y, p.Z, d); }
        }
        return best;
    }

    /// <summary>WorldService::FindNearestInteractObject over the quest's interact ids (planar, active only, <see cref="QuestNavigationFinders"/>).</summary>
    (double X, double Y, double Z, float Dist)? QuestNavigationNearestInteract(HashSet<int> ids)
    {
        if (ids.Count == 0 || QuestNavigationPlayer() is not { } me) return null;
        return QuestNavigationFinders.NearestInteract(questNavigationProps, ids, me.X, me.Y, questNavigationPropActive);
    }

    /// <summary>WorldService::FindNearestLiftableObject over the quest's liftable ids: the closest lift still in state 0.</summary>
    (double X, double Y, double Z, float Dist)? QuestNavigationNearestLiftable(HashSet<int> ids)
    {
        if (ids.Count == 0 || Ms2Godot.Net.LiveSession.Instance is not { } live || QuestNavigationPlayer() is not { } me) return null;
        return live.Liftables.FindNearest(ids, me.X, me.Y);
    }

    /// <summary>The camera's projection for the markers: the stage point and the camera-pitch shift there.</summary>
    (float X, float Y, float Shift)? ProjectQuestNavigation(QuestNavigationController.Point pos)
    {
        var c = FrameCamera();
        var godot = new Vector3(pos.X, pos.Z, -pos.Y);
        if (c == null || c.IsPositionBehind(godot)) return null;
        var p = c.UnprojectPosition(godot);
        field ??= FindField(this);
        return (p.X / u, p.Y / u, PlayerNameTag.PitchShift(field, godot));
    }

    /// <summary>
    /// CQuest::RequestTrackingState (questmanager_1.cpp:215): the tracking packet of a quest the character holds, sent only when the
    /// state changes and the quest is not a forced one. The server keeps it on the quest, so the next login tracks the same quests.
    /// </summary>
    void RequestQuestTracking(Ms2.Quest.IQuestState state, int questId, bool tracked)
    {
        if (state == null || questTable == null || !Ms2.Quest.QuestTrackingAsk.Sends(questTable, state, questId, tracked)) return;
        Ms2Godot.Net.LiveSession.Instance?.SendTalk(new Ms2.Net.Packets.QuestTrackingRequest(questId, tracked));
    }

    /// <summary>Scripted runs: the quest log's star of a quest clicked on or off (the movie's onRegister).</summary>
    public bool QuestStarScripted(int questId, bool tracked)
    {
        if (questLogSide?.Log == null) OpenQuestLogIgnoringGuide();
        if (questLogSide == null) return false;
        questLogSide.OnCallback("onRegister", new object[] { (uint)questId, tracked });
        return true;
    }

    /// <summary>For the live run: the quest guide's trace button of <paramref name="questId"/> pressed (onTrace), which selects the
    /// quest in the navigator and so shows its ring and distance at the pc; false while the guide is not open.</summary>
    public bool QuestTraceScripted(int questId, bool on)
    {
        if (questGuideSide == null) return false;
        questGuideSide.OnCallback("onTrace", new object[] { (uint)questId, on });
        return true;
    }
}
