using System.Globalization;
using Ms2.Avm2;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIQuestGuideDialog (ms2/client/ms2/uiquesteventlistener.cpp), the C++ side of uiquestguidedialog, the quest tracker: the
/// field mission panel and an entity per tracked quest in progress, sent to the movie's own QuestGuideDialog, which lays
/// them out, pages them and draws their conditions, icons and buttons.
/// </summary>
public sealed class QuestGuideController : UiController
{
    /// <summary>The ctor (@0x141aa97d0) has no SetTweenEnabled: m_c4 stays 0, no open / close tween.</summary>
    protected override bool TweenEnabled => false;

    public override string Movie => "uiquestguidedialog";

    /// <summary>The CommonDepth layer of the movie: UIQuestGuideDialog's ctor sets m_2c to 0xd (uiquesteventlistener.cpp:337).</summary>
    public override int LoadLayer => CommonDepth.LowerBuiltinDialog;

    /// <summary>UIQuestGuideDialog's ctor sets the flag 0 (uiquesteventlistener.cpp:338): vfunc_56, an always-on
    /// one — the quest tracker never blocks the guide's own arrows.</summary>
    public override bool AlwaysOn => true;
    /// <summary>FUN_141ad9e50 reopens it after a field move (0x4e43).</summary>
    public override bool ReopenedAtFieldEnter => true;
    public override string TypeName => "QuestGuideDialog";  // GetTypeName @0x141aa9a90 (uiquesteventlistener.cpp:350)
    protected override string EntityMethod => "buildAll";

    public QuestTable Table;
    /// <summary>The character's quest state (CQuestManager's records).</summary>
    public IQuestState State;
    /// <summary>The field missions (QuestDataTable::GetQuestIdsByMap) and CFieldMetaTable::GetParentField.</summary>
    public FieldMissions Missions;
    public Func<int, int?> ParentField;
    /// <summary>WorldService::GetFieldId.</summary>
    public int FieldId;
    /// <summary>Local character id (DAT_143ab2828, uiquesteventlistener.cpp:166, 371, 398) keying the saved tracker page.</summary>
    public Func<long> CharacterId = () => 0;
    /// <summary>
    /// UIQuestGuideDialog::m_pageIndex (@0x1d0, uiquesteventlistener.h:123): saved 0-based page index per character id,
    /// shared across dialog close/reopen and scene reloads when supplied by the host.
    /// </summary>
    public IDictionary<long, int> SavedPages;
    /// <summary>The goto buttons of a quest (SetQuestGotoButtons' checks, QuestCommon); null = the array is not set.</summary>
    public Func<QuestData, QuestRecord, List<string>> GotoButtons;
    /// <summary>CQuest::HasMultiUserRoom in this field (<see cref="QuestCommon.HasMultiUserRoom"/>).</summary>
    public Func<QuestData, QuestRecord, bool> HasMultiUserRoom;
    /// <summary>CMsTime of a server time: the server's calendar time.</summary>
    public Func<long, DateTime> LocalTm = t => DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime;
    /// <summary>CFeatureManager::IsFeatureEnabled by id.</summary>
    public Func<int, bool> FeatureOn = _ => true;
    /// <summary>Client::Constants QuestGuidePageCount / QuestGuideMaxCount (Define defaults 4 and 40,
    /// unit_1402ab440_constantsblocks.cpp:917-918).</summary>
    public int PageCount = 4, MaxCount = 40;

    /// <summary>GetQuestNavigator()'s IsSelected (@0x140c9a490): the quest the navigator traces.</summary>
    public Func<int, bool> IsTraced = _ => false;
    /// <summary>GetQuestNavigator()'s SelectQuest (@0x140c9a420), 0 = none.</summary>
    public Action<int> SelectTraced = _ => { };
    /// <summary>GetQuestNavigator()'s TraceQuestTarget (@0x140c9a4c0) of a result naming its quest; null without a local player
    /// or field data (GetNavigation returns nothing then).</summary>
    public Func<TraceResult, int?> TraceQuest = _ => null;
    /// <summary>The field's CFieldDataCli m_fCameraHAngle (FieldData Camera HAngleDeg).</summary>
    public Func<float> CameraHAngle = () => 45f;
    /// <summary>The tick in ms m_navigationTick reads.</summary>
    public Func<long> Clock = () => Environment.TickCount64;

    /// <summary>GetServerTime (the recommended quest's completion-time limit, seconds).</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>PC::GetJobGroupId of the local player (a quest's require job list), null when not known.</summary>
    public Func<int?> JobGroup = () => null;
    /// <summary>CFieldMetaTable::GetNpcFields (@0x1406fb2a0): the fields an npc stands in.</summary>
    public Func<int, IReadOnlyList<int>> NpcFields = _ => Array.Empty<int>();
    /// <summary>GetQuestNavigationMap()->NearestMap (fields from the current field): the nearest of the fields, 0 when none.</summary>
    public Func<int, IEnumerable<int>, int> NearestMap = (_, _) => 0;

    /// <summary>FUN_141275260(id, 1, 1): the system notice of a common string id (AddQuestEntity's 0x5f1, the tracker is full).</summary>
    public Action<int> Notice;

    /// <summary>CMyCharacter::GetStage (@0x140d9f4e0): the dungeon stage the character stands in, null outside one.</summary>
    public Func<RoomStageDungeonCli> Stage = () => null;
    /// <summary>CStringTable::FUN_141811980(0x3c, id): a mission's name (GetName of DungeonMissionData).</summary>
    public Func<uint, string> MissionName = _ => "";
    /// <summary>CStringTable::FUN_141811980(0x45, room id): the dungeon room's goal text.</summary>
    public Func<uint, string> DungeonGoal = _ => "";
    /// <summary>The common string of a key (the row texts of <see cref="DungeonMissionCli.Text"/>).</summary>
    public Func<string, string> CommonText = _ => "";
    /// <summary>GetAllianceSymbol(alliance) (@0x140762e90): CFameTable::GetSymbol.</summary>
    public Func<int, string> AllianceSymbol = _ => "";

    /// <summary>m_30: the movie is up.</summary>
    public bool Loaded => Host?.Entity != null;

    /// <summary>Opt-in QoL flag: persist mission collapsed state, quest-list collapsed state and page in QuestGuideDialog.xml
    /// across relog (default false keeps original client behaviour, uiquesteventlistener.cpp:567-599).</summary>
    public bool RememberState;

    /// <summary>m_bMissionToggle: whether the field/dungeon mission panel is collapsed.</summary>
    public bool MissionCollapsed => missionToggle;
    /// <summary>Whether the quest list container is collapsed (opt-in QoL extension).</summary>
    public bool Collapsed { get; private set; }
    /// <summary>Saved 0-based page index for <see cref="CharacterId"/> (client per-character store, also persisted to
    /// QuestGuideDialog.xml when <see cref="RememberState"/> is enabled).</summary>
    public int SavedPageIndex => Pages.TryGetValue(ResolveCharacterId(), out int page) && page > 0 ? page : 0;

    /// <summary>The engine draws the tracker: there is no movie (ours).</summary>
    bool Drawn => PartHost != null;

    /// <summary>The movie has a m_dragBar; the drawn tracker is dragged by its list and writes the same file.</summary>
    protected override bool HasDragBar => Drawn || base.HasDragBar;

    /// <summary>What the tracker shows, and the tracker itself, when the engine draws it; null with the movie.</summary>
    public QuestFrames Frames { get; private set; }
    public NativeQuestGuide Part { get; private set; }

    long stepped;           // the last frame the drawn rows moved in

    /// <summary>The page the player sees, 0 for the first (m_pageIndex).</summary>
    int ShownPage
    {
        get => Drawn ? Frames?.Page ?? 0 : Math.Max(0, Rt.ToInt32(Host.Get(Host.Entity, "m_pageIndex")));
        set { if (Drawn) Frames?.Turn(value); else Host.Set(Host.Entity, "m_pageIndex", value); }
    }

    bool missionToggle;     // m_bMissionToggle
    int recommendQuest;     // m_nRecommendQuest
    readonly List<int> addQueue = new(), removeQueue = new();      // m_addQueue, m_removeQueue
    bool recommendDirty, rebuild;      // m_bRecommendDirty, m_bRebuild
    bool missionUpdate;                // a mode 1 DungeonMission packet seen: updateMission on the next frame
    bool navigation;                   // m_navigation: the movie's updateNavigation, with feature 0x77
    bool navigationArmed;              // m_navigationTick
    long navigationLast;
    readonly TraceResult navigationResult = new();

    protected override void LoadSettings(DialogSettings s)
    {
        if (!RememberState) return;
        bool mission = missionToggle;
        bool collapsed = Collapsed;
        int page = -1;
        s.Get(UtilityPanelState.PanelElement, "missionCollapsed", ref mission);
        s.Get(UtilityPanelState.PanelElement, "collapsed", ref collapsed);
        s.Get(UtilityPanelState.PanelElement, "page", ref page);
        missionToggle = mission;
        Collapsed = collapsed;
        long id = ResolveCharacterId();
        if (page >= 0 && !Pages.ContainsKey(id)) Pages[id] = page;
    }

    protected override void SaveSettings(DialogSettings s)
    {
        if (!RememberState) return;
        int page = Host?.Entity != null ? ClientPage(ShownPage) : SavedPageIndex;
        Pages[ResolveCharacterId()] = page;
        s.Set(UtilityPanelState.PanelElement, "missionCollapsed", missionToggle);
        s.Set(UtilityPanelState.PanelElement, "collapsed", Collapsed);
        s.Set(UtilityPanelState.PanelElement, "page", page);
    }

    /// <summary>With <see cref="RememberState"/> the page and the collapsed parts read back show at once.</summary>
    public override void ReloadAfterImport()
    {
        if (RememberState && Host?.Folder?.Read(TypeName + ".xml") != null) Pages.Remove(ResolveCharacterId());     // the file's page, not this run's
        LoadTransform();
        if (!RememberState || !Loaded) return;
        ShownPage = MoviePage(SavedPageIndex);
        ApplyCollapsedVisibility();
        BuildAll();
    }

    /// <summary>Collapses or expands the quest list container and persists the choice when <see cref="RememberState"/> is on.</summary>
    public void SetCollapsed(bool collapsed)
    {
        Collapsed = collapsed;
        ApplyCollapsedVisibility();
        if (RememberState) SaveTransform();
    }

    void ApplyCollapsedVisibility()
    {
        if (!Loaded) return;
        if (Drawn) { Frames?.FoldList(Collapsed); return; }
        if (Host.Get(Host.Entity, "m_dragContainer") is { } drag && !Rt.IsNullish(drag)) Host.SetVisible(drag, !Collapsed);
        if (Collapsed && Host.Get(Host.Entity, "m_pageBar") is { } bar && !Rt.IsNullish(bar)) Host.SetVisible(bar, false);
    }

    /// <summary><see cref="SetPageRows"/>: as many as the client has.</summary>
    public const int AllRows = int.MaxValue;
    int pageRows = AllRows;

    /// <summary>Port extension for the touch controls: at most this many quests on a page, for a place with less room than the
    /// client's (its QuestGuidePageCount is the most there are). Not saved.</summary>
    public void SetPageRows(int listed)
    {
        listed = Math.Max(1, listed);
        // the movie takes the traced quest, which it shows above the list, from the page's count (getPageMaxCount)
        int rows = listed >= PageCount ? AllRows : listed + (Tracing ? 1 : 0);
        if (rows >= PageCount) rows = AllRows;
        if (rows == pageRows) return;
        int page = Loaded ? ShownPage : 0, client = ClientPage(page);
        bool paged = pageRows != AllRows && page != limitedPage.Movie;   // on this list the player went to another page
        int first = paged ? page * Listed(pageRows) : client * Listed(AllRows);
        pageRows = rows;
        limitedPage = (-1, -1);
        if (!Loaded) return;
        SetMost();
        // the page with the same first quest; the movie's own refreshPage is protected, its page buttons call it
        int last = Math.Max(0, ListedQuests - 1);
        page = Math.Min(first, last) / Listed(pageRows);
        if (pageRows != AllRows && !paged) limitedPage = (client, page);
        if (Drawn) { Frames?.Turn(page); return; }
        Host.Set(Host.Entity, "m_pageIndex", page + 1);
        Host.Invoke("onClickPrevPage", (object)null);
        if (Collapsed) ApplyCollapsedVisibility();
    }

    void SetMost()
    {
        if (Drawn) Frames?.SetMost(Math.Min(PageCount, pageRows), MaxCount);
        else Host.Invoke("setMaxEntity", Math.Min(PageCount, pageRows), MaxCount);
    }

    /// <summary>The quests of the list, without the traced one.</summary>
    int ListedQuests => Drawn ? Frames?.Listed.Count ?? 0 : Host.GetSlot(Host.Entity, "m_entities") is AsArray all ? all.Items.Count : 0;

    /// <summary>The quests the movie lists on a page with this limit (its getPageMaxCount).</summary>
    int Listed(int rows) => Math.Max(1, Math.Min(PageCount, rows) - (Tracing ? 1 : 0));

    /// <summary>The movie's page as one of the client's pages, and back: what is saved does not know <see cref="SetPageRows"/>.</summary>
    int ClientPage(int page) => pageRows == AllRows ? page : page == limitedPage.Movie ? limitedPage.Client : page * Listed(pageRows) / Listed(AllRows);
    int MoviePage(int page)
    {
        if (pageRows == AllRows) return page;
        limitedPage = (page, page * Listed(AllRows) / Listed(pageRows));
        return limitedPage.Movie;
    }

    /// <summary>The client's page that the movie's page was made from. Two pages of three quests begin before the client's second
    /// page of four does: only what is kept here gives that page back while the player has not turned it.</summary>
    (int Client, int Movie) limitedPage = (-1, -1);

    bool Tracing => Drawn ? Frames?.Traced != null : TracingEntity() != null;

    /// <summary>The movie's getTracingEntity, which is protected: the entity of the quest row in the top container.</summary>
    Ms2.Avm2.Flash.AsDisplayObject TracingEntity()
    {
        if (!Loaded || Host.GetSlot(Host.Entity, "m_topContainer") is not Ms2.Avm2.Flash.AsContainer top) return null;
        foreach (var row in top.Children)
            if (row?.Class?.Name == "qg_movie_guide_entity")
                return Host.GetSlot(row, "instance") is Ms2.Avm2.Flash.AsContainer { Children.Count: > 0 } inner ? inner.Children[0] : null;
        return null;
    }

    /// <summary>How far below the guide's top its page bar is: the mission panel's and the traced quest's height.</summary>
    public float ListTop => Drawn ? (float)(Part?.BarY ?? 0) : Loaded && Host.Get(Host.Entity, "m_pageBar") is Ms2.Avm2.Flash.AsDisplayObject bar ? (float)bar.y : 0f;

    /// <summary>The quests on a full page, whatever <see cref="SetPageRows"/> left of it; 0 with the list folded.</summary>
    public int ListedRows => !Loaded || Collapsed ? 0
        : Math.Min(ListedQuests, PageCount - (Tracing ? 1 : 0));

    /// <summary>The most that a page of this many quests takes below the page bar: the tallest there are, on any page (a title of
    /// two lines or the dungeon buttons make one taller), each with the 5 the movie's refreshPage leaves below it.</summary>
    public float ListHeight(int rows)
    {
        if (rows <= 0 || !Loaded) return 0f;
        Span<double> tallest = stackalloc double[Math.Min(rows, MaxPageRows)];
        tallest.Clear();
        if (Part != null)
        {
            var listed = Part.Shows.Listed;
            for (int i = 0; i < listed.Count; i++) Taller(tallest, Part.RoomOf(listed[i]));
            return Sum(tallest);
        }
        if (Host.GetSlot(Host.Entity, "m_entities") is not AsArray all) return 0f;
        foreach (object o in all.Items)
        {
            // getEntityByMovie; its get height is the height of m_over
            if (Host.GetSlot(o, "instance") is not Ms2.Avm2.Flash.AsContainer { Children.Count: > 0 } movie
                || Host.GetSlot(movie.Children[0], "m_over") is not Ms2.Avm2.Flash.AsDisplayObject over) continue;
            Taller(tallest, over.height + 5);
        }
        return Sum(tallest);

        static void Taller(Span<double> tallest, double h)
        {
            for (int i = 0; i < tallest.Length; i++)
                if (h > tallest[i]) (h, tallest[i]) = (tallest[i], h);
        }
        static float Sum(Span<double> of)
        {
            double sum = 0;
            foreach (double h in of) sum += h;
            return (float)sum;
        }
    }
    const int MaxPageRows = 32;

    /// <summary><see cref="SetPageRows"/> with as many quests as this height below the page bar takes, whichever page shows.</summary>
    public void SetPageRoom(float height)
    {
        int most = ListedRows, rows = 1;
        if (most == 0) return;
        while (rows < most && ListHeight(rows + 1) <= height) rows++;
        SetPageRows(rows >= most ? AllRows : rows);
    }

    /// <summary>
    /// OnLoadComplete (@0x141aa9f60, uiquesteventlistener.cpp:391): UIDialog's, setMaxEntity(QuestGuidePageCount,
    /// QuestGuideMaxCount), the per-character saved page (m_pageIndex.Lookup(DAT_143ab2828), none: 0); with feature 0x77
    /// (QuestNavigation) the movie's updateNavigation is kept and its m_funcGetNavigation set to <see cref="GetNavigation"/>
    /// (:404-408); then BuildAll.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        (Part, Frames) = (null, null);
        if (Drawn)
        {
            Frames = new QuestFrames();
            Part = new NativeQuestGuide(Host, this, Frames);
            Frames.FoldList(Collapsed);
        }
        SetMost();
        ShownPage = MoviePage(SavedPageIndex);
        recommendQuest = 0;
        navigation = FeatureOn(QuestNavigationFeature);
        if (navigation && !Drawn) Host.Set(Host.Entity, "m_funcGetNavigation", (Func<object[], object>)GetNavigation);
        loadedBarsY = Drawn ? null : BarsY();
        BuildAll();
    }

    /// <summary>
    /// UIQuestGuideDialog::vfunc_67 (@0x141aa9cb0, uiquesteventlistener.cpp:367-372): records the movie's current
    /// m_pageIndex for the local character id (DAT_143ab2828) before closing.
    /// </summary>
    public override void Close()
    {
        SavePageIndex(persist: false);   // base.Close() runs SaveTransform()
        Part?.Remove();
        (Part, Frames) = (null, null);
        base.Close();
    }

    /// <summary>Saves the movie's current m_pageIndex for <see cref="CharacterId"/> (vfunc_67, uiquesteventlistener.cpp:369-372),
    /// and persists it to disk when <paramref name="persist"/> and <see cref="RememberState"/> are enabled.</summary>
    public void SavePageIndex(bool persist = true)
    {
        if (!Loaded) return;
        int page = ClientPage(ShownPage);
        if (page < 0) page = 0;
        Pages[ResolveCharacterId()] = page;
        if (persist && RememberState) SaveTransform();
    }

    long ResolveCharacterId()
    {
        long id = CharacterId();
        if (id != 0) loadedCharacterId = id;
        return id != 0 ? id : loadedCharacterId;
    }

    long loadedCharacterId;

    IDictionary<long, int> Pages => SavedPages ??= new Dictionary<long, int>();

    /// <summary>The y of the page bar, the drag bar and the list as the movie loads them, before BuildAll moves them.</summary>
    double[] loadedBarsY;

    static readonly string[] Bars = { "m_pageBar", "m_dragBar", "m_dragContainer" };

    double[] BarsY()
    {
        var y = new double[Bars.Length];
        for (int i = 0; i < Bars.Length; i++) y[i] = Rt.ToNumber(Host.Get(Host.Get(Host.Entity, Bars[i]), "y"));
        return y;
    }

    /// <summary>
    /// The field entry. The client closes the tracker at the old field's unload (CUIService::CloseClosableDialogs,
    /// uiservice.cpp:1496) and opens it again at the new field's entry (FUN_141ad9e50 lists 0x4e43, uiservice.cpp:732), so its
    /// movie loads again and OnLoadComplete (uiquesteventlistener.cpp:409) runs BuildAll on a fresh movie. Ours keeps the movie,
    /// so the page bar, the drag bar and the list go back to where the movie loaded them, and the list is built again on the
    /// next frame. The movie's clearAll removes the mission panel but does not move them (only addMission, updateMission, the
    /// panel's toggle and a tracing entity call its onResize), so a field without missions kept the old panel's height above
    /// the list.
    /// </summary>
    public void FieldEntered()
    {
        SavePageIndex();
        fieldEntered = true;
        rebuild = true;
    }

    bool fieldEntered;

    /// <summary>CFeatureManager's "QuestNavigation" (featuremanager.cpp:366).</summary>
    const int QuestNavigationFeature = 0x77;

    /// <summary>
    /// GetNavigation (@0x141aaf150, uiquesteventlistener.cpp:1287): the movie asks for one listed quest's arrow. Nothing
    /// without a local player or field data; else TraceQuestTarget of a fresh result with the quest id: anything but 1 gives
    /// tracing 1, the trace's yaw plus the field's camera angle and its distance text; 1 gives tracing 0, rotation 0 and
    /// s_quest_navigation_none.
    /// </summary>
    object GetNavigation(object[] args)
    {
        if (!Loaded || args.Length < 1 || Arrow(Rt.ToUint32(args[0])) is not { } a) return null;
        return Host.Obj(("tracing", a.On ? 1 : 0), ("rotation", a.Turn), ("distance", a.Distance));
    }

    (bool On, float Turn, string Distance)? Arrow(uint quest)
    {
        var r = navigationResult;
        r.Clear();
        r.QuestId = (int)quest;
        if (TraceQuest(r) is not int rc) return null;
        return rc != 1 ? (true, (float)(r.BeamYawDeg + CameraHAngle()), r.DistanceText ?? "") : (false, 0f, Table.Common("s_quest_navigation_none") ?? "");
    }

    /// <summary>The arrows of the quests that show, as the movie's updateNavigation asks for them.</summary>
    void UpdateArrows()
    {
        if (Part == null) return;
        if (Part.Traced is { } top) Point(top.Quest);
        for (int i = 0; i < Part.Rows.Count; i++) Point(Part.Rows[i].Quest);

        void Point(QuestFrameItem q)
        {
            if (q.Navigated && Arrow(q.Id) is { } a) Part.Shows.Navigate(q, a.On, a.Turn, a.Distance);
        }
    }

    /// <summary>vfunc_43 (uiquesteventlistener.cpp:381): UIDialog's, then ApplyAlignment (:1073) with CAlignmentInfo(6, 0, 330):
    /// top right, <see cref="TopOffset"/> down, by the dialog's size. The native part goes by its room: the box of a mission's goals
    /// reaches 2 px past it, and the part would stand elsewhere after a new layout than when the interface opened.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (PartHost is { } part) Host.Align(Host.Entity, 6, 0, TopOffset, (int)part.Area.W, (int)part.Area.H);
        else Host.Align(Host.Entity, 6, 0, TopOffset);
    }

    /// <summary>CAlignmentInfo(6, 0, 330) (uiquesteventlistener.cpp:1073): how far down the stage the guide's top sits.</summary>
    public const int TopOffset = 330;

    /// <summary>
    /// BuildAll (uiquesteventlistener.cpp:730): clearAll, AddMission, then buildAll with every tracked quest in progress
    /// (GetQuestsFiltered(1, 0xb, -1), GetTrackingState) and the recommended quest. The list goes in quest-id order and is not
    /// sorted here: the movie's buildAll sorts its entities itself (onSortEntity: getPriority of the quest data, then
    /// acceptedDate, the start time, earliest first), so the rows do not depend on this order except for quests of one priority
    /// and one start time.
    /// </summary>
    public void BuildAll()
    {
        if (!Drawn)
        {
            Host.Invoke("clearAll");
            AddMission();
        }
        var list = new List<object>();
        foreach (var r in State.Records)
        {
            if (r.State != 1 || TrackingState(r) == 0 || !QuestCommon.InMainQuestMap(Table.Quest(r.Id))) continue;
            list.Add(QuestEntity(r));
        }
        recommendQuest = RecommendedQuest();
        if (recommendQuest != 0 && RecommendedEntity(recommendQuest) is { } recommended) list.Add(recommended);
        if (Drawn) { Frames?.Build(MissionShown(out bool dungeon), dungeon, list); return; }
        Host.Invoke("buildAll", list);
        if (Collapsed) ApplyCollapsedVisibility();
    }

    /// <summary>CFeatureManager's feature 0x71: the tracker's dungeon section (AddMission, uiquesteventlistener.cpp:764).</summary>
    const int DungeonMissionFeature = 0x71;

    /// <summary>
    /// AddMission (uiquesteventlistener.cpp:759): in a dungeon stage with feature 0x71, addMission(obj, "dungeon") with
    /// <see cref="DungeonMissionObject"/> (nothing for a stage without a room or missions, nothing at all without the feature);
    /// outside a stage, addMission(obj, "field") with FUN_141aaddb0's conditions and the panel's toggle, when the field has missions.
    /// </summary>
    void AddMission()
    {
        if (MissionShown(out bool dungeon) is { } obj) Host.Invoke("addMission", obj, dungeon ? "dungeon" : "field");
    }

    AsObject MissionShown(out bool dungeon)
    {
        dungeon = Stage() != null;
        return !dungeon ? MissionObject() : FeatureOn(DungeonMissionFeature) ? DungeonMissionObject() : null;
    }

    void ShowMission(AsObject mission)
    {
        if (Drawn) Frames?.SetMission(mission); else Host.Invoke("updateMission", mission);
    }

    /// <summary>
    /// FillDungeonMissionEntity (@0x141aae150, uiquesteventlistener.cpp:1131): null without the movie, a stage, its room or any
    /// mission; else "dungeonGoal" (string table 0x45 by the room id, only when it has text), "conditions" with one row per mission
    /// (its <see cref="DungeonMissionCli.Text"/> through FUN_141aae4f0 @0x141aae4f0, "satisfied" false: the colour of the text says
    /// it) and the panel's "toggle".
    /// </summary>
    AsObject DungeonMissionObject()
    {
        if (!Loaded || Stage() is not { Room: { } room } stage || stage.Missions.Count == 0) return null;
        var conditions = new List<object>(stage.Missions.Count);
        for (int i = 0; i < stage.Missions.Count; i++)
        {
            var m = stage.Missions[i];
            conditions.Add(new Dictionary<string, object> { ["text"] = m.Text(MissionName(m.Id), CommonText), ["satisfied"] = false });
        }
        var goal = DungeonGoal(room.Id);
        return string.IsNullOrEmpty(goal)
            ? Host.Obj(("conditions", conditions), ("toggle", missionToggle ? 1 : 0))
            : Host.Obj(("dungeonGoal", goal), ("conditions", conditions), ("toggle", missionToggle ? 1 : 0));
    }

    /// <summary>
    /// FUN_141aab700 (@0x141aab700, uiquesteventlistener.cpp:683), the tracker's handler of the DungeonMission packet (RecvOp 0x100,
    /// registered at OnLoadComplete, dropped by vfunc_26): a first byte of 1 (some missions updated) is UpdateDungeonMission
    /// (@0x141aadbc0), updateMission with <see cref="DungeonMissionObject"/>; any other mode does nothing here. The tracker is
    /// built once, before any stage, so its handler runs before the stage's own handler has applied the packet's counts: the
    /// redraw waits for the next <see cref="Tick"/>, which reads the counts after the whole dispatch.
    /// </summary>
    public void OnDungeonMissionPacket(Maple2.PacketLib.Tools.ByteReader r)
    {
        if (r.ReadByte() == 1 && Loaded) missionUpdate = true;
    }

    /// <summary>
    /// vfunc_o178_9 (@0x141aab610, uiquesteventlistener.cpp:671), the dispatcher's slot for a field mission quest (type 4)
    /// started, rewarded or counted: with the movie up and the field having missions, updateMission with FUN_141aaddb0's
    /// object again; the movie's field mission entity redraws its rows (setData: each condition's text with its count, the
    /// line through a met one, the star of each goal on or off), in the same order.
    /// </summary>
    void UpdateMission()
    {
        if (Stage() != null) return;        // vfunc_o178_9 (:673): a dungeon stage has its own section
        if (Loaded && MissionObject() is { } obj) ShowMission(obj);
    }

    /// <summary>FUN_141aaddb0 (uiquesteventlistener.cpp:1096): "conditions" (text, satisfied) and "toggle"; null when the
    /// field has no missions.</summary>
    AsObject MissionObject()
    {
        var goals = Missions?.Goals(FieldId, ParentField, State);
        if (goals == null || goals.Count == 0) return null;
        var conditions = goals.Select(g => (object)new Dictionary<string, object> { ["text"] = g.Text, ["satisfied"] = g.Satisfied ? 1 : 0 }).ToList();
        return Host.Obj(("conditions", conditions), ("toggle", missionToggle ? 1 : 0));
    }

    /// <summary>A field mission quest (type 4): the dispatcher sends its start, reward and count to slot 9 only.</summary>
    bool FieldMission(int id) => Table.Quest(id)?.Type == 4;

    // ---- UIQuestEventListener: the quest manager's events (UIQuestEventDispatcher, questmanager_2.cpp:1004-1083) --------------
    // The dispatcher's vfunc_1 / 2 / 3 (@0x141aa88e0, @0x141aa8a30, @0x141aa8b70) send the quest types 3, 4, 5, 7 and 10 to slots
    // of their own (8-12; the tracker overrides slot 9 only, the field mission panel's update); the other types go to slots 1, 2
    // and 3.
    // A start queued before the movie is up is listed by OnLoadComplete's BuildAll and added again on the next frame; the
    // movie's createEntity takes an entity of the same id off first (hasEntity, removeEntity), so it is not listed twice.

    /// <summary>OnQuest mode 2 (a quest started), vfunc_o178_1 (@0x141aab3b0): a tracked quest is queued for adding; a main
    /// quest (type 0) marks the recommendation dirty.</summary>
    public void OnQuestStarted(int id)
    {
        if (FieldMission(id)) { UpdateMission(); return; }
        var d = Table.Quest(id);
        if (!QuestCommon.InMainQuestMap(d) || State.Get(id) is not { } r || TrackingState(r) == 0) return;
        addQueue.Add(id);
        if (d?.Type == 0) recommendDirty = true;
    }

    /// <summary>OnQuest mode 4 (a quest rewarded), vfunc_o178_2 (@0x141aab420): queued for removal; a main quest marks the
    /// recommendation dirty.</summary>
    public void OnQuestRewarded(int id)
    {
        if (FieldMission(id)) { UpdateMission(); return; }
        var d = Table.Quest(id);
        if (!QuestCommon.InMainQuestMap(d)) return;
        removeQueue.Add(id);
        if (d?.Type == 0) recommendDirty = true;
    }

    /// <summary>OnQuest mode 3 (a quest's progress), vfunc_o178_3 (@0x141aab480): a tracked quest's entity is updated.</summary>
    public void OnQuestProgress(int id)
    {
        if (FieldMission(id)) { UpdateMission(); return; }
        if (!QuestCommon.InMainQuestMap(Table.Quest(id)) || State.Get(id) is not { } r || TrackingState(r) == 0) return;
        UpdateQuestEntity(r);
    }

    /// <summary>OnQuest mode 6 or 7 (a quest removed or expired), vfunc_o178_5 (@0x141aab510): its entity goes now; a main
    /// quest marks the recommendation dirty.</summary>
    public void OnQuestRemoved(int id)
    {
        RemoveQuestEntity(id);
        if (Table.Quest(id)?.Type == 0) recommendDirty = true;
    }

    /// <summary>
    /// FUN_141aab840 (@0x141aab840, uiquesteventlistener.cpp:706), the tracker's handler of the party packet: a member, leader or
    /// match search change (modes 2, 3, 7, 8, 9 and 0x1e) updates every tracked quest with a room for more than one user, whose
    /// party search button follows the search.
    /// </summary>
    public void OnParty(int mode)
    {
        if (!Loaded || HasMultiUserRoom == null || mode is not (2 or 3 or 7 or 8 or 9 or 0x1e)) return;
        foreach (var r in State.Records)
        {
            if (r.State != 1 || TrackingState(r) == 0) continue;
            var d = Table.Quest(r.Id);
            if (d != null && QuestCommon.InMainQuestMap(d) && HasMultiUserRoom(d, r)) UpdateQuestEntity(r);
        }
    }

    /// <summary>OnQuest mode 9 (the tracking flag), vfunc_o178_6 (@0x141aab570): unless the tracker is closed (vfunc_55), a
    /// tracked quest is added, an untracked one removed.</summary>
    public void OnQuestTracking(int id)
    {
        if (IsClosed || State.Get(id) is not { } r) return;
        if (TrackingState(r) != 0) AddQuestEntity(id);
        else RemoveQuestEntity(id);
    }

    /// <summary>OnQuest mode 5, vfunc_o178_7 (@0x141aab4d0): AddQuestEntity of the id. With result 0 the quest manager has
    /// just dropped the quest (RemoveQuest(id, 1), questmanager_2.cpp:1050-1053), so AddQuestEntity finds nothing
    /// (uiquesteventlistener.cpp:805) and an entity already listed stays, as in the client. A give-up is answered with
    /// mode 6 (<see cref="OnQuestRemoved"/>).</summary>
    public void OnQuestResult(int id, int result) => AddQuestEntity(id);

    /// <summary>FUN_141aacf20: the whole list is built again on the next frame.</summary>
    public void QueueRebuild() => rebuild = true;

    /// <summary>
    /// vfunc_15 (@0x141aaa450), each frame in the game scene (sub scene 0x620001d) with the movie up: the removals, the
    /// recommendation (RefreshRecommendedQuest), the additions, a queued rebuild, then every 240 ms
    /// (m_navigationTick.Check(0xf0)) the movie's updateNavigation.
    /// </summary>
    public void Tick()
    {
        if (!Loaded) return;
        if (Part != null)
        {
            long time = Clock();
            if (stepped != 0 && time > stepped) Part.Step(time - stepped);
            stepped = time;
        }
        if (removeQueue.Count > 0)
        {
            foreach (int id in removeQueue) RemoveQuestEntity(id);
            removeQueue.Clear();
        }
        if (recommendDirty)
        {
            recommendDirty = false;
            RefreshRecommendedQuest();
        }
        if (addQueue.Count > 0)
        {
            foreach (int id in addQueue) AddQuestEntity(id);
            addQueue.Clear();
        }
        if (rebuild)
        {
            rebuild = false;
            if (fieldEntered)
            {
                Part?.PutBack();
                if (loadedBarsY != null)
                    for (int i = 0; i < Bars.Length; i++) Host.Set(Host.Get(Host.Entity, Bars[i]), "y", loadedBarsY[i]);
                ShownPage = MoviePage(SavedPageIndex);
            }
            fieldEntered = false;
            BuildAll();
        }
        if (missionUpdate)
        {
            missionUpdate = false;
            if (DungeonMissionObject() is { } obj) ShowMission(obj);
        }
        if (navigation)
        {
            // Unk_IntervalTimer::Check (0x140268870): at most once per interval, re-armed when it fires
            long now = Clock();
            if (!navigationArmed || now - navigationLast >= 0xf0)
            {
                (navigationArmed, navigationLast) = (true, now);
                if (Drawn) UpdateArrows(); else Host.Invoke("updateNavigation");
            }
        }
    }

    /// <summary>
    /// AddQuestEntity (@0x141aac190): a quest the character has and is not rewarded; with the tracker full (canAdd) only a
    /// forced one (FUN_14074b790), else the notice 0x5f1; then addEntity with its entity.
    /// </summary>
    bool AddQuestEntity(int id)
    {
        if (State.Get(id) is not { } r || r.IsRewarded) return false;
        if (!CanAdd() && !Table.ForceRegist(id))
        {
            Notice?.Invoke(0x5f1);
            return false;
        }
        if (!Loaded) return true;
        DropListed(id);
        if (Drawn) Frames?.Add(QuestEntity(r)); else Host.Invoke("addEntity", QuestEntity(r));
        return true;
    }

    /// <summary>
    /// The movie's createEntity takes an entity of the same id off before it adds one (hasEntity, removeEntity), but hasEntity
    /// only reads the page list: the traced row in the top container is not found, so a quest listed twice (a recommended
    /// row replaced by the accepted quest, or an add after a tick that already put the traced row up) drew both rows. Take
    /// the traced row and the listed row of the id off here, before the add. A recommended row of the same id is the row
    /// being replaced, so the recommendation is no longer listed.
    /// </summary>
    void DropListed(int id)
    {
        if (id == recommendQuest) recommendQuest = 0;
        if (Drawn) { Frames?.Remove((uint)id); return; }
        Host.Invoke("removeEntity", (uint)id);
        if (Rt.ToBoolean(Host.Invoke("hasEntity", (uint)id))) Host.Invoke("removeEntity", (uint)id);
    }

    /// <summary>CanAdd (@0x141aacd70): the movie's canAdd; false without the movie.</summary>
    bool CanAdd() => Drawn ? Frames?.CanAdd == true : Loaded && Rt.ToBoolean(Host.Invoke("canAdd"));

    /// <summary>
    /// The quest log's CanAdd call (uiquestdialog.cpp:406): the tracker's CanAdd, or null when the tracker dialog (0x4e43) is
    /// not open, which leaves the call unhandled.
    /// </summary>
    public bool? CanAddForLog() => Loaded ? CanAdd() : null;

    /// <summary>Whether the tracker shows the quest: the page list (hasEntity) or the traced row in the top container
    /// (getTracingEntity); null while the tracker is not loaded.</summary>
    public bool? TrackerHasQuest(int id) => Drawn && Loaded ? Frames?.Find((uint)id) != null : Loaded
        ? Rt.ToBoolean(Host.Invoke("hasEntity", (uint)id)) || (TracingEntity() is { } t && Rt.ToNumber(Host.Get(t, "id")) == id)
        : null;

    /// <summary>RemoveQuestEntity (@0x141aac360): the movie's removeEntity with the id.</summary>
    void RemoveQuestEntity(int id)
    {
        if (!Loaded) return;
        if (Drawn) Frames?.Remove((uint)id); else Host.Invoke("removeEntity", (uint)id);
    }

    /// <summary>
    /// UpdateQuestEntity (@0x141aabe50): updateEntity with the id, satisfied, progress 1, the icon, the title, then the goto
    /// buttons, conditions, period and navigation state as the entity has them.
    /// </summary>
    void UpdateQuestEntity(QuestRecord r)
    {
        if (!Loaded) return;
        var d = Table.Quest(r.Id);
        var o = new Dictionary<string, object>
        {
            ["id"] = (uint)r.Id,
            ["satisfied"] = r.Complete ? 1 : 0,
            ["progress"] = 1,
            ["icon"] = QuestIcon(d, r),
            ["title"] = NameWithLevel(r.Id),
        };
        EntityTail(o, d, r);
        if (Drawn) Frames?.Update(o); else Host.Invoke("updateEntity", o);
    }

    int TrackingState(QuestRecord r) => QuestCommon.TrackingState(Table, r, FieldId, ParentField);

    /// <summary>FUN_141aad6b0 (uiquesteventlistener.cpp:1038): one tracked quest's entity.</summary>
    internal Dictionary<string, object> QuestEntity(QuestRecord r)
    {
        var d = Table.Quest(r.Id);
        var o = new Dictionary<string, object>
        {
            ["id"] = (uint)r.Id,
            ["type"] = d?.Type ?? 0,
            ["repeat"] = d != null && d.Repeat != 0 ? 1 : 0,
            ["satisfied"] = r.Complete ? 1 : 0,
            ["progress"] = 1,
            ["icon"] = QuestIcon(d, r),
            ["title"] = NameWithLevel(r.Id),
            ["chapterName"] = ChapterName(r.Id),
            ["questIndex"] = QuestIndex(d?.Chapter ?? 0, r.Id),
            ["acceptedDate"] = (double)r.StartTime,
            ["forceRegistGuide"] = Table.ForceRegist(r.Id) && d != null && d.Fields.Contains((uint)FieldId),
        };
        EntityTail(o, d, r);
        return o;
    }

    /// <summary>The members FUN_141aad6b0 and UpdateQuestEntity both end with: SetQuestGotoButtons, SetQuestConditions,
    /// SetQuestPeriod, SetQuestNavigationState.</summary>
    void EntityTail(Dictionary<string, object> o, QuestData d, QuestRecord r)
    {
        // the quest's alliance (m_4c), when it has one: GetAllianceSymbol (questmasktable.cpp:562), the fame table's symbol
        if (d is { Alliance: not 0 }) o["alliance"] = AllianceSymbol(d.Alliance);
        // SetQuestGotoButtons (:897): the quest dialog's goto buttons without the give-up one
        if (GotoButtons?.Invoke(d, r) is { } buttons) o["gotoButton"] = buttons.Where(b => b != "giveup").Cast<object>().ToList();
        o["conditions"] = Conditions(d, r);
        // SetQuestPeriod (:857): a time-limited quest's end, or that it is over
        if (d != null && QuestCommon.IsTimeLimited(d) && Period(d, r) is { } period)
        {
            o["period"] = period;
            o["expired"] = r.Expired ? 1 : 0;
        }
        // SetQuestNavigationState (:883): with feature 0x77 the quest's navigation flag (CQuest::GetFlag, the data's useNavi)
        // and whether the navigator traces it
        bool on = FeatureOn(QuestNavigationFeature);
        o["navi"] = on && d is { UseNavi: true } ? 1 : 0;
        o["tracing"] = on && IsTraced(r.Id) ? 1 : 0;
    }

    /// <summary>SetQuestPeriod's text (@0x141aac6a0): s_quest_end_time_expired, or s_quest_end_time of CQuest::GetEndTime's calendar
    /// time; null while the end time is not known.</summary>
    string Period(QuestData d, QuestRecord r)
    {
        if (r.Expired) return Table.Common("s_quest_end_time_expired") ?? "";
        if (QuestCommon.EndTimeOn(d, r, State) is not long end) return null;
        var t = LocalTm(end);
        return Ms2.Quest.ClientFormat.Format(Table.Common("s_quest_end_time") ?? "", t.Year, t.Month, t.Day, t.Hour, t.Minute);
    }

    /// <summary>SetQuestConditions (uiquesteventlistener.cpp:833): each condition's text and whether its goal is reached,
    /// then the complete text (satisfied 0) for a completed quest.</summary>
    List<object> Conditions(QuestData d, QuestRecord r)
    {
        var l = new List<object>();
        if (d == null) return l;
        for (int i = 0; i < d.Conditions.Count; i++)
        {
            long progress = r.Progress != null && i < r.Progress.Length ? r.Progress[i] : 0;
            l.Add(new Dictionary<string, object> { ["text"] = Table.ConditionText(r.Id, i, State), ["satisfied"] = progress >= d.Conditions[i].Goal });
        }
        if (r.Complete) l.Add(new Dictionary<string, object> { ["text"] = Table.CompleteText(r.Id), ["satisfied"] = 0 });
        return l;
    }

    /// <summary>GetQuestIcon (uiquesteventlistener.cpp:1028): a complete quest's SelectStringByQuestId("epic", "satisfied",
    /// "repeat", "event") by its kind (cinematiccomponent.cpp:810); "progress" otherwise.</summary>
    static string QuestIcon(QuestData d, QuestRecord r)
    {
        if (!r.Complete) return "progress";
        return d?.Type switch { 0 => "epic", 2 => "event", 1 or 6 => d.Repeat != 0 ? "repeat" : "satisfied", _ => "satisfied" };
    }

    /// <summary>GetQuestNameWithLevel (questuidata.cpp:256): s_quest_name_with_level with GetQuestName and the quest level.</summary>
    string NameWithLevel(int id)
    {
        string name = Table.QuestName(id);
        var d = Table.Quest(id);
        return d == null ? name : ClientFormat.Format(Table.Common("s_quest_name_with_level") ?? "{0}", name, d.Level);
    }

    /// <summary>
    /// GetQuestChapterName (uiquesteventlistener.cpp:964): "[kind] chapter", the kind by quest type: common strings 1501-1503
    /// (s_quest_main_quest, s_quest_sub_quest, s_quest_event_quest, commonstringtable.cpp:3114-3116), s_quest_guild_quest,
    /// s_quest_field_quest, s_quest_alliance_quest.
    /// </summary>
    string ChapterName(int id)
    {
        var d = Table.Quest(id);
        if (d == null) return "";
        string kind = d.Type switch
        {
            0 => "s_quest_main_quest", 1 => "s_quest_sub_quest", 2 => "s_quest_event_quest", 6 => "s_quest_guild_quest",
            8 => "s_quest_field_quest", 9 => "s_quest_alliance_quest", _ => null,
        } is { } key ? Table.Common(key) ?? "" : "";
        return ClientFormat.Format("[{0}] {1}", kind, Table.ChapterText(d.Chapter)?.Name ?? "");
    }

    /// <summary>
    /// FUN_141aad4d0 (uiquesteventlistener.cpp:1019): "{index}/{count}": the quest's place among the character's quests of
    /// the chapter by start time (GetQuestIndexInChapter, -1 when absent) over the chapter's quest count.
    /// </summary>
    string QuestIndex(int chapter, int id)
    {
        int count = Table.QuestIdsByChapter(chapter).Count;
        int index = -1, n = 0;
        foreach (var q in State.Records.Where(q => Table.Quest(q.Id) is { } qd && qd.Chapter == chapter && QuestCommon.InMainQuestMap(qd)).OrderBy(q => q.StartTime))
        {
            ++n;
            if (q.Id == id) { index = n; break; }
        }
        return index.ToString(CultureInfo.InvariantCulture) + "/" + count.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// RefreshRecommendedQuest (@0x141aae5a0, uiquesteventlistener.cpp:1172): the recommended quest again; one picked is added
    /// as an entity (and kept as m_nRecommendQuest), none picked removes the one listed before.
    /// </summary>
    void RefreshRecommendedQuest()
    {
        if (!Loaded) return;
        int id = RecommendedQuest();
        if (id != 0)
        {
            if (RecommendedEntity(id) is not { } o) return;
            if (Drawn) Frames?.Add(o); else Host.Invoke("addEntity", o);
            recommendQuest = id;
        }
        else if (recommendQuest != 0)
        {
            RemoveQuestEntity(recommendQuest);
            recommendQuest = 0;
        }
    }

    /// <summary>
    /// OnChangeMyLevel (@0x141aab760, uiquesteventlistener.cpp:692; registered :360): with the movie up and a recommended
    /// quest listed, its entity again (the level line of its conditions), updateEntity.
    /// </summary>
    public void OnChangeMyLevel()
    {
        if (!Loaded || recommendQuest == 0) return;
        if (RecommendedEntity(recommendQuest) is not { } o) return;
        if (Drawn) Frames?.Update(o); else Host.Invoke("updateEntity", o);
    }

    /// <summary>
    /// FUN_141aae6d0 (@0x141aae6d0, uiquesteventlistener.cpp:1192), the recommended quest: with feature 0xd0, none while an
    /// epic quest (type 0) is in progress (state 1) or when none is rewarded (state 2); of the rewarded epic quests the one
    /// completed last (FUN_141aa4980: m_completeTime) that is not after the server time + 20 s; the first of its following
    /// quests (GetNextQuestId(id, 1): FUN_1416d3ed0, questmanager_2.cpp:2352) that is an epic quest, not locking, open to the
    /// player's job and can be accepted now. 0 when there is none.
    /// </summary>
    internal int RecommendedQuest()
    {
        if (!FeatureOn(0xd0) || State == null) return 0;
        bool any = false;
        foreach (var r in State.Records)
            if (r.State == 1 && Table.Quest(r.Id)?.Type == 0) return 0;
        long limit = ServerTime() + 0x14, bestTime = 0;
        int best = 0;
        foreach (var r in State.Records)
        {
            if (r.State != 2 || Table.Quest(r.Id)?.Type != 0) continue;
            any = true;
            if (r.CompleteTime > limit) continue;
            if (r.CompleteTime > bestTime) { bestTime = r.CompleteTime; best = r.Id; }
        }
        return any ? NextQuestId(best) : 0;
    }

    /// <summary>GetNextQuestId(id, 1) (@0x1416d2600) over GetFollowingQuests (@0x1416d26c0): the first following quest that
    /// FUN_1416d3ed0 lets through with the acceptance check; 0 without data for the quest or a local player.</summary>
    int NextQuestId(int id)
    {
        if (Table.Quest(id) is not { } d) return 0;
        foreach (uint next in d.Following)
            if (Table.Quest((int)next) is { } n && !n.Locking && n.Type == 0 && JobAllowed(n) && State.CanStart((int)next)) return (int)next;
        return 0;
    }

    /// <summary>FUN_1416d3ed0's job test: a quest with a require job list needs the player's job group in it
    /// (FUN_1407474d0 = -1 refuses).</summary>
    bool JobAllowed(QuestData d)
    {
        if (d.Require.Job.Length == 0) return true;
        return JobGroup() is int job && Array.IndexOf(d.Require.Job, job) >= 0;
    }

    /// <summary>
    /// FUN_141aae8d0 (@0x141aae8d0, uiquesteventlistener.cpp:1223): the recommended quest's entity: type 0, not satisfied, no
    /// progress, the icon "able" when the quest can be accepted now (vfunc_1(id, 0)) else "init", the title, the chapter
    /// name, accepted date 0, one condition (FUN_141aaedd0, "Find the npc in the map") and, below the quest's level, the
    /// s_quest_condition_lack_level one; "alliance" is the quest's alliance symbol (as in <see cref="EntityTail"/>) when it has one. Null
    /// without the quest's data.
    /// </summary>
    internal Dictionary<string, object> RecommendedEntity(int id)
    {
        if (Table.Quest(id) is not { } d) return null;
        var conditions = new List<object>
        {
            new Dictionary<string, object> { ["text"] = BeginableText(d), ["satisfied"] = 0 },
        };
        if (State.PlayerLevel < d.Require.Level)
            conditions.Add(new Dictionary<string, object>
            {
                ["text"] = ClientFormat.Format(Table.Common("s_quest_condition_lack_level") ?? "", d.Require.Level),
                ["satisfied"] = 0,
            });
        var entity = new Dictionary<string, object>
        {
            ["id"] = (uint)id,
            ["type"] = 0,
            ["repeat"] = d.Repeat != 0 ? 1 : 0,
            ["satisfied"] = 0,
            ["progress"] = 0,
            ["icon"] = State.CanStart(id) ? "able" : "init",
            ["title"] = NameWithLevel(id),
            ["chapterName"] = ChapterName(id),
            ["acceptedDate"] = 0.0,
            ["conditions"] = conditions,
        };
        if (d.Alliance != 0) entity["alliance"] = AllianceSymbol(d.Alliance);
        return entity;
    }

    /// <summary>
    /// FUN_141aaedd0 (@0x141aaedd0, uiquesteventlistener.cpp:1260): where the quest starts: the start npc's fields (one: it;
    /// several: the nearest to the player); none gives s_quest_desc_beginable_invalid_field, the player's field
    /// _current_field, else s_quest_desc_beginable with the field; the object words replaced.
    /// </summary>
    internal string BeginableText(QuestData d)
    {
        var fields = NpcFields(d.StartNpc);
        int field = fields.Count == 1 ? fields[0] : fields.Count > 1 ? NearestMap(FieldId, fields) : 0;
        uint npc = (uint)d.StartNpc;
        string text = field == 0 ? ClientFormat.Format(Table.Common("s_quest_desc_beginable_invalid_field") ?? "", npc)
            : field == FieldId ? ClientFormat.Format(Table.Common("s_quest_desc_beginable_current_field") ?? "", npc)
            : ClientFormat.Format(Table.Common("s_quest_desc_beginable") ?? "", (uint)field, npc);
        return Table.Words.ReplaceObjectWords(text);
    }

    /// <summary>
    /// The guide's go-to buttons (uiquesteventlistener.cpp:509-553): onMoveField, onMoveDungeon, onMoveReEntry, onClickDispatch,
    /// onClickPartyFind and onClickPartyFindCancel with the quest id. <see cref="QuestGotoRequests.Handle"/> sends them.
    /// </summary>
    public event Action<string, int> Goto;
    /// <summary>onClose / onEntityOverflow: CQuest::RequestTrackingState(0) of the quest (the tracking packet).</summary>
    public event Action<int> StopTracking;
    /// <summary>onLinkQuestDialog: UIQuestDialog::FocusQuest of the clicked quest (the open log goes to it, a shut one opens on it).</summary>
    public event Action<int> OpenQuest;
    /// <summary>onLinkFieldMission: UIWorldMapDialog::SetFieldMissionMode (the world map in its field mission mode).</summary>
    public event Action OpenFieldMission;

    /// <summary>vfunc_28 (uiquesteventlistener.cpp:456): the movie's calls.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name)
        {
            case "onFieldMissionToggle":
                if (args.Length > 0)
                {
                    missionToggle = Rt.ToBoolean(args[0]);
                    if (RememberState) SaveTransform();
                }
                return false;
            case "onMoveField": case "onMoveDungeon": case "onMoveReEntry": case "onClickDispatch": case "onClickPartyFind":
            case "onClickPartyFindCancel":
                // :509-553: SendQuestMode12 / 13 / 19, FUN_1416cf870, FUN_1416cf980(id, 0 / 1) with PopUInt of the first argument
                if (args.Length > 0) Goto?.Invoke(name, (int)Ms2.Avm2.Rt.ToUint32(args[0]));
                return false;
            case "onTrace":
                // :467-484: the trace button: on selects the quest in the navigator, off clears it when it is the selected one;
                // a change moves the entity into or out of the top slot (setTracingEntity)
                if (args.Length > 0)
                {
                    int id = (int)Rt.ToUint32(args[0]);
                    bool trace = args.Length > 1 && Rt.ToBoolean(args[1]);
                    bool changed = false;
                    if (!trace)
                    {
                        if (IsTraced(id)) { SelectTraced(0); changed = true; }
                    }
                    else { SelectTraced(id); changed = true; }
                    if (changed && Drawn) Frames?.Trace((uint)id, trace);
                    else if (changed && Loaded) Host.Invoke("setTracingEntity", (uint)id, trace);
                }
                return false;
            case "onClose":
                // uiquesteventlistener.cpp:455-460 (UIQuestGuideDialog::vfunc_28): the entity's close button stops tracking its
                // quest, when the quest manager holds it (vfunc_o10_3)
                if (args.Length > 0 && State?.Get((int)Rt.ToInt32(args[0])) != null) StopTracking?.Invoke((int)Rt.ToInt32(args[0]));
                return false;
            case "onEntityOverflow":
                // :486-492: an entity that does not fit stops tracking its quest, with the notice 0x5f1; both only when the
                // quest manager holds the quest (vfunc_o10_3)
                if (args.Length > 0 && State?.Get((int)Rt.ToInt32(args[0])) != null)
                {
                    StopTracking?.Invoke((int)Rt.ToInt32(args[0]));
                    Notice?.Invoke(0x5f1);
                }
                return false;
            case "onLinkQuestDialog":
                // :493-508: a click on the entity's name: a quest the manager holds (vfunc_o10_3) has to be tracked
                // (GetTrackingState), one it does not hold (the recommended quest) has to be startable now (vfunc_1(id, 0));
                // then UIQuestDialog::FocusQuest (@0x141a9bff0)
                if (args.Length > 0 && State != null)
                {
                    int id = (int)Rt.ToUint32(args[0]);
                    if (State.Get(id) is { } held ? TrackingState(held) != 0 : State.CanStart(id)) OpenQuest?.Invoke(id);
                }
                return false;
            case "onLinkFieldMission":
                // :525-529: a click on the field mission panel, outside a dungeon stage: UIWorldMapDialog::SetFieldMissionMode
                if (Stage() == null) OpenFieldMission?.Invoke();
                return false;
        }
        return false;
    }
}
