using Ms2.Formats.World;
using System.Globalization;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.WorldMap;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWorldMapDialog (ms2/client/ms2/uiworldmapdialog.cpp, UI id 0x4e42, "WorldMapDialog"), the C++ side of the world map
/// movie uiworldmapdialog: it opens on the world of the field the player is in, asks the server for the icons (packet
/// RequestWorldmap mode 0) and on the answer queues the world's tiles, sorted by distance to the current tile, which go to
/// the movie's createMap five a frame (all at once to a window without a movie, <see cref="IWorldMapWindow"/>). The radio buttons, the world tabs, a tile click and the search land here.
/// The tile data is WorldMapManager's (<see cref="WorldMapTable"/>).
/// </summary>
public sealed class WorldMapController : UiController, IMessageBoxListener
{
    public override string Movie => "uiworldmapdialog";
    protected override bool TweenEnabled => true;   // UIWorldMapDialog ctor: SetTweenEnabled(1) (uiworldmapdialog.cpp:260)

    /// <summary>The dialog's UI id (uiworldmapdialog.cpp), the layer it holds on s_keyInput.</summary>
    public const int UiId = 0x4e42;
    protected override string EntityMethod => "initializeIsland";
    public override string TypeName => "WorldMapDialog";

    /// <summary>The window drawn by the engine instead of the movie (<see cref="WorldMapWindowHost"/>), null with the movie.</summary>
    public IWorldMapWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Place((stageW - w * Native.Fit) / 2, (stageH - h * Native.Fit) / 2);
        return true;
    }

    void Place(double x, double y)
    {
        Host.Set(Host.Entity, "x", x);
        Host.Set(Host.Entity, "y", y);
    }

    /// <summary>A native window that is drawn smaller to fit the stage stays whole on it, also where the player left it.</summary>
    public override void Layout(double stageW, double stageH)
    {
        Native?.FitTo(stageW, stageH);
        base.Layout(stageW, stageH);
        if (Native is not { Fit: < 1 } || Host.Entity == null) return;
        var (x, y) = Position();
        var (nx, ny) = Native.Inside(x, y, stageW, stageH);
        if (nx != x || ny != y) Place(nx, ny);
    }

    public override bool KeysWhileTextFocused => true;   // m_5c = 1 in the ctor (uiworldmapdialog.cpp:262)
    /// <summary>In the page for fingers Escape first leaves its menu, its search or its panel.</summary>
    public override bool EscapeKey() => !IsClosed && Native?.LeaveSearch() == true || base.EscapeKey();

    public WorldMapTable Table;
    public FieldMeta Meta;
    /// <summary>WorldService::GetFieldId.</summary>
    public int FieldId;
    /// <summary>PC::GetJobGroupId (initializeIsland), vfunc_77 the name, vfunc_78 the level.</summary>
    public int JobGroupId, PlayerLevel = 1;
    public string PlayerName = "";
    /// <summary>MyPC GetHomeMapId (0 = no home) and GetHomeAddress.</summary>
    public int HomeField;
    public string HomeAddress = "";
    /// <summary>DAT_143ab3058: the fields the player has been to (the server sends them); the others are sealed.</summary>
    public IEnumerable<uint> VisitedFields = Array.Empty<uint>();
    /// <summary>DAT_143ab3078: the taxi stations the player has found (the server sends them).</summary>
    public ICollection<uint> FoundTaxis = Array.Empty<uint>();
    /// <summary>CQuestManager IsQuestRewarded (a tile with a quest shows once it is rewarded, MapTile::FUN_141b94b90).</summary>
    public Func<uint, bool> QuestRewarded = _ => false;
    /// <summary>The <see cref="QuestRewarded"/> hook over a quest book read at each call (the session's may change): CQuestManager
    /// IsQuestRewarded, a quest whose state is <see cref="QuestStateValue.Completed"/> (2, set by the quest packet's Complete mode
    /// that rewards it); a missing book or quest is not rewarded.</summary>
    public static Func<uint, bool> QuestRewardedIn(Func<QuestBook> book) =>
        id => book()?.Get((int)id)?.State == (int)QuestStateValue.Completed;
    /// <summary>DungeonRoomTable: false when the tile's dungeon room is closed today (MapTile::FUN_141b94b90).</summary>
    public Func<uint, bool> DungeonOpenToday = _ => true;
    /// <summary>CFieldMetaTable FUN_1406fc620: a boss's guaranteed spawn time (the LegionBattle rows,
    /// <see cref="SpawnNpcGuarantees"/>); null for none.</summary>
    public Func<int, long?> SpawnGuarantee = _ => null;
    /// <summary>GetServerTime, Unix seconds (the field details' same-day test).</summary>
    public Func<long> ServerUnixTime = () => 0;
    /// <summary>WorldMapManager m_c8 (the world map icon events, <see cref="WorldmapEventIcons"/>): the field's event tag or null.</summary>
    public Func<uint, WorldmapEventIcon> EventIcon = _ => null;
    /// <summary>
    /// SendRequestWorldmapMode0 / Mode1 (packet RequestWorldmap: mode, then the radio mode and the world / the world).
    /// Null = no server: the icon request is answered at once with no icons (<see cref="OnIconPacket"/>) and mode 1
    /// (hot spots) gets no answer.
    /// </summary>
    public Action<int, int, int> SendRequestWorldmap;
    /// <summary>g_143ab2a90.FUN_140a5f7b0(10 / 0xb): the air taxi tickets (setAirTaxiCount).</summary>
    public int AirTaxiTickets => TicketCount(CashCall.AirTaxiTag);
    public int AdvancedAirTaxiTickets => TicketCount(CashCall.AdvancedAirTaxiTag);
    /// <summary>QuestDataTable's field mission quests (questType 4): their number is the exploration total.</summary>
    public FieldMissions Missions;
    /// <summary>CQuestManager's records (vfunc_o10_3), read by the tiles' field mission counts; null counts none cleared.</summary>
    public IQuestState MissionState;
    /// <summary>CFieldMissionTable: the exploration rewards by round.</summary>
    public FieldMissionTable MissionRewards;
    /// <summary>CommonResource icon keys for stat and skill point exploration rewards (commonresource.cpp:138-140, :320-325).</summary>
    public const string StatPointIconKey = "stat_point_icon_path", SkillPointIconKey = "skill_point_icon_path", SkillPoint2IconKey = "skill_point2_icon_path";

    /// <summary>SendQuest (@0x141b5cbc0, uiworldmapdialog.cpp:1783-1792): sends SendOp::Quest mode 0x1a with GetNextRound(). Null sends nothing.</summary>
    public Action<Ms2.Net.Wire.IOutPacket> SendQuest;
    /// <summary>UIDialog m_170 open value: "missionAttack" sets m_214 (uiworldmapdialog.cpp:393-396). Cleared on Close.</summary>
    public string OpenValue;
    /// <summary>CFieldData::FUN_140374410: whether a field is a home; null = none is.</summary>
    public Func<int, bool> InHome;
    /// <summary>MyPC::FUN_14152e950 (@0x14152e950, mypc.cpp:3958): the map the own character entered the home from, 0 for none.</summary>
    public Func<int> HomeReturnMap;
    /// <summary>m_214: opened in Sky Fortress mission-attack mode.</summary>
    public bool MissionAttack => missionAttack;
    /// <summary>CQuestManager::FUN_1416d0e60 (@0x1416d0e60, questmanager_2.cpp:1788): whether <c>fieldId</c> has an active mission-attack quest.</summary>
    public Func<uint, bool> IsMissionAttackField = _ => false;
    /// <summary>CQuestManager::FUN_1416d0800 (@0x1416d0800, questmanager_2.cpp:1707): the alliance of the field's active mission
    /// attack quest, 0 for none; the tile shows the alliance's name movie (:1913-1916).</summary>
    public Func<uint, int> MissionAttackAlliance;
    /// <summary>CQuestManager::GetRemainingMissionAttackCount (@0x1416d0e20, questmanager_2.cpp:1759): remaining daily mission-attack moves.</summary>
    public Func<int> RemainingMissionAttackCount = () => 0;
    /// <summary>CQuestManager::SendQuestMode15 (@0x1416d0c90, questmanager_2.cpp:1766): called by OnMissionAttackConfirm on yes.</summary>
    public Action<uint> SendMissionAttack;

    /// <summary>
    /// CQuestManager m_group: the last exploration round rewarded (the server's quest packet), 0 for none; and
    /// CountCompletedQuests80, the field missions completed (state 2 in m_quests80). Both 0 without the server.
    /// </summary>
    public int MissionGroup, CompletedMissions;

    // ---- the dialog's state (uiworldmapdialog.h) ----
    int world;                 // m_nWorld (GetSelectedWorld)
    int field;                 // m_nField (FUN_141b69690): the field the map is opened on
    int mode;                  // m_nMode: the radio button (0 default, 1 hot spots, 2 quests, 3 hunting, 4 fishing)
    bool searching;            // m_1c0
    uint selected;             // m_1c4: the searched / clicked field
    uint pending;              // m_1c8 (SetPendingField)
    string pendingSearch = ""; // m_strSearch (SetPendingSearch)
    bool missionMode;          // m_210
    bool missionAttack;        // m_214
    bool skyFortress;          // m_218
    readonly int[] islandIndex = new int[2];   // m_islandIndex
    readonly HashSet<uint> visited = new();    // m_1a0
    readonly LinkedList<WorldMapTable.Tile> queue = new();   // m_tiles
    /// <summary>m_display.m_18[3] / [4]: the setting block's displayProperQuest / displayProperDungeon.</summary>
    public bool DisplayProperQuest, DisplayProperDungeon;

    /// <summary>vfunc_53 (@0x141b55120, :446-452): the two level filters; the three quest filters are the game option's.</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        s.Set("setting", "displayProperQuest", DisplayProperQuest);
        s.Set("setting", "displayProperDungeon", DisplayProperDungeon);
    }

    /// <summary>vfunc_54 (@0x141b551c0, :464-477): both off, then what the file has.</summary>
    protected override void LoadSettings(DialogSettings s)
    {
        DisplayProperQuest = DisplayProperDungeon = false;
        s.Get("setting", "displayProperQuest", ref DisplayProperQuest);
        s.Get("setting", "displayProperDungeon", ref DisplayProperDungeon);
    }

    /// <summary>The quest lines (AddQuestIcons, FUN_141b58f80); null offline, where the character has no quests.</summary>
    public WorldMapQuests Quests;

    /// <summary>
    /// CGameOption etc m_b20 / m_b21 / m_b22 (displayEpicQuest, displayWorldQuestV2, displayRepeatQuest), which the quest log's
    /// onOkSetting writes: m_display.m_18[0..2], read at the load (vfunc_54 :466) and by OnDisplaySettingsChanged (:1648).
    /// </summary>
    public Func<(bool Epic, bool World, bool Repeat)> QuestDisplayOptions = () => (true, true, true);

    void ReadQuestDisplayOptions()
    {
        if (Quests != null) (Quests.DisplayEpic, Quests.DisplayWorld, Quests.DisplayRepeat) = QuestDisplayOptions();
    }

    void BindQuestStrings()
    {
        Quests.Common = id => Model.Tables.Common(id);       // GetStringCommon of a block id
        Quests.MapName = MapName;
    }

    /// <summary>AddQuestIcons (:1301) after ClearAddtionalInfos: the quest mode's lines of every tile.</summary>
    void AddQuestIcons()
    {
        if (Quests == null || !HasPlayer()) return;
        BindQuestStrings();
        Quests.DisplayProper = DisplayProperQuest;
        Quests.BuildTileLines(PlayerLevel);
    }

    /// <summary>FUN_141b58f80 (:1162): the npc quest lines every tile shows (IconInfo m_80).</summary>
    void AddNpcQuestIcons()
    {
        if (Quests == null || !HasPlayer()) return;
        BindQuestStrings();
        Quests.DisplayProper = DisplayProperQuest;
        Quests.FieldId = field;         // m_nField (FUN_141b69690), GetFieldToShow's field
        Quests.BuildNpcLines(PlayerLevel);
    }

    public int SelectedWorld => world;
    public int Mode => mode;
    public uint SelectedField => selected;
    public int QueuedTiles => queue.Count;
    public bool FieldMissionMode => missionMode;

    // ---- strings ----
    string Common(string key) => Model.Tables.Common(key) ?? "";
    static string Fill(string text, params object[] args)
    {
        for (int i = 0; i < args.Length; i++)
            text = text.Replace("{" + i + "}", Convert.ToString(args[i], CultureInfo.InvariantCulture));
        return text;
    }
    string MapName(uint id) => Model.Tables.MapName((int)id) ?? "";   // CStringTable FUN_141811980(3, id)

    /// <summary>OnLoadComplete (:370).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Table == null) return;
        if (Native != null)
        {
            Native.SetIslands(Model.IsFeatureEnabled(3), islandIndex[0]);
            Native.SetFilters(DisplayProperQuest, DisplayProperDungeon);
            Native.ZoomGlide = zoomGlide;
            ReadQuestDisplayOptions();
            field = GetFieldToShow();
            Native.SetPlace(MapName((uint)field));
            ShowField();
            return;
        }
        // the boss icon tooltip (GetBossIconTooltip :779): its argument is the icon's key, the field
        Func<object[], object> bossTooltip = args => BossIconTooltip(UInt(args, 0));
        Host.Invoke("setTooltipFunctionBossIcon", bossTooltip);
        Host.Invoke("initializeIsland", (uint)JobGroupId, Host.Obj(("karkarIsland", Model.IsFeatureEnabled(3))));
        for (int i = 0; i < 2; i++) Host.Invoke("setCachedIslandIndexByWorld", (uint)i, (uint)islandIndex[i]);
        ReadQuestDisplayOptions();      // vfunc_54: the display setting block
        // GitHub issue #177: the wheel steps through many scales and drags at each; a button shows the player's field.
        // Each open is a new movie (host, runtime, entity): the view is made for it.
        zoom = new WorldMapZoomView(Host) { Glide = zoomGlide, HoldScale = ZoomHoldScale, ReleaseScale = ZoomReleaseScale };
        zoom.Attach();
        field = GetFieldToShow();
        AddLocateButton();
        ShowField();
    }

    /// <summary>The rest of the load: the world and the details of the field the map opens on, and the exploration panel.</summary>
    void ShowField()
    {
        if (Table.FindField((uint)field) is not { } f) return;
        world = Table.WorldOfField(f.Continent);
        // uiworldmapdialog.cpp:393-396: m_170 == "missionAttack" sets m_214 before initial tiles are built
        if (string.Equals(OpenValue, "missionAttack", StringComparison.OrdinalIgnoreCase)) missionAttack = true;
        SendRequestWorldmapMode0();
        SetFieldSearchInfo((uint)field, missionMode);
        UpdateFieldMission();
        if (missionMode) Select((uint)field);
        if (!missionAttack) return;
        if (Native != null) Native.SetMissionAttack(RemainingMissionAttackCount());
        else Host.Invoke("setMissionAttackMode", 1, RemainingMissionAttackCount());
    }

    /// <summary>The movie is unloaded without a close (a field change that drops it): the zoom view lets go of its layers,
    /// so a glide's text hold ends with it.</summary>
    protected internal override void OnUnload()
    {
        zoom?.Detach();
        zoom = null;
        locateButton = null;
        base.OnUnload();
    }

    /// <summary>vfunc_67 (:298): the island indices are kept for the next open; the queue and the search are dropped.</summary>
    public override void Close()
    {
        if (Native != null) islandIndex[0] = Native.Island;
        else for (int i = 0; i < 2; i++) islandIndex[i] = Rt.ToInt32(Host.Invoke("getCachedIslandIndex", (uint)i));
        zoom?.Detach();
        zoom = null;
        locateButton = null;
        base.Close();
        queue.Clear();
        searching = false;
        selected = 0;
        pending = 0;
        visited.Clear();
        missionMode = false;
        missionAttack = false;
        OpenValue = null;
        TaxiMode = 0;                 // m_194 = 0
        keys.Give();                  // vfunc_47(m_194 == 0)
    }

    /// <summary>m_194: set by <see cref="SetTaxiMode"/>; a found station's tile then shows "default" here and "active"
    /// elsewhere.</summary>
    public int TaxiMode { get; private set; }

    /// <summary>
    /// SetTaxiMode (@0x141b5af80, uiworldmapdialog.cpp:1502): m_194 = n, then vfunc_47(m_194 == 0): UIObject::vfunc_47
    /// (@0x14131edb0) is FUN_141901420, the move and skill channels of s_keyInput (<see cref="KeyInput"/>) with the dialog's id as
    /// the layer, held while the taxi mode is on. Tiles built after the call read it.
    /// </summary>
    public void SetTaxiMode(int n)
    {
        TaxiMode = n;
        if (TaxiMode == 0) keys.Give(); else keys.Take();
    }

    /// <summary>The move and skill keys the taxi mode holds.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, UiId);
    protected override KeyLayerHold KeyHold => keys;

    // ---- the exploration panel (m_fieldMission) ----

    /// <summary>CQuestManager::GetNextRound (questmanager_2.cpp:1571): the round after the last one rewarded.</summary>
    int NextRound => MissionRewards?.GetNextRound(MissionGroup) ?? 0;

    /// <summary>
    /// UpdateFieldMission (:1664): the panel's data when there are field mission quests: the next round (the last round
    /// once it is rewarded, IsLastRound, then the claim is off), the completed share as string 0x98e (built into the client:
    /// the number with a % sign), done / total, the round's goal (s_fieldmission_desc), whether there is a round before and
    /// after, whether the claim is on (IsRoundTargetReached: done &gt;= the round) and the reward.
    /// </summary>
    void UpdateFieldMission()
    {
        var o = FieldMissionData();
        if (o == null) return;
        SetFieldMissionData(o);
        if (missionMode) ShowFieldMissionMode();
    }

    void SetFieldMissionData(Dictionary<string, object> o)
    {
        if (Native != null) Native.SetMissions(o);
        else if (Host.Child("m_fieldMission") is { } panel) Host.Invoke(panel, "setData", o);
    }

    void ShowFieldMissionMode()
    {
        if (Native != null) Native.SetMissionMode(true); else Host.Invoke("setFieldMissionMode", 1);
    }

    /// <summary>SetFieldMissionMode (@0x141b5c230, :1696): the field mission mode is on; an open map switches to it now. A shut
    /// one has to be opened by the caller (FUN_141924680): its load reads the flag (<see cref="OnLoadComplete"/>).</summary>
    public void SetFieldMissionMode()
    {
        missionMode = true;
        if (Host?.Entity != null && !IsClosed) ShowFieldMissionMode();
    }

    /// <summary>
    /// OnQuest mode 0x1a (questmanager_2.cpp:1108-1111): m_group is the round the server rewarded, and the open dialog runs
    /// UpdateFieldMission with it and the completed count. The quest packets that complete a field mission (mode 4) do not
    /// redraw the panel; the next open or mode 0x1a does.
    /// </summary>
    public void OnExplorationReward(int group, int completed)
    {
        MissionGroup = group;
        CompletedMissions = completed;
        if (Host?.Entity != null) UpdateFieldMission();
    }

    /// <summary>UpdateFieldMission's object for m_fieldMission.setData; null when there are no field missions.</summary>
    public Dictionary<string, object> FieldMissionData()
    {
        int total = Missions?.QuestCount ?? 0;
        if (total == 0 || MissionRewards == null) return null;
        int round = NextRound;
        bool enable = CompletedMissions >= round;
        if (MissionGroup == MissionRewards.GetMaxRound())
        {
            round = MissionRewards.GetMaxRound();
            enable = false;
        }
        var o = new Dictionary<string, object>
        {
            ["rewardCount"] = round,
            ["rate"] = (CompletedMissions * 100 / total).ToString(CultureInfo.InvariantCulture) + "%",
            ["count"] = $"{CompletedMissions}/{total}",
            ["desc"] = Fill(Common("s_fieldmission_desc"), round),
            ["prev"] = MissionRewards.GetPrevRound(round) != 0,
            ["next"] = MissionRewards.GetNextRound(round) != 0,
            ["enable"] = enable ? 1 : 0,
        };
        SetFieldMissionReward(round, o);
        return o;
    }

    /// <summary>UpdateFieldMissionRound (:1796): another round's goal and reward; the claim only on the next round.</summary>
    void UpdateFieldMissionRound(int round)
    {
        bool enable = NextRound == round && CompletedMissions >= NextRound;
        var o = new Dictionary<string, object>
        {
            ["rewardCount"] = round,
            ["enable"] = enable ? 1 : 0,
            ["desc"] = Fill(Common("s_fieldmission_desc"), round),
            ["prev"] = MissionRewards.GetPrevRound(round) != 0,
            ["next"] = MissionRewards.GetNextRound(round) != 0,
        };
        SetFieldMissionReward(round, o);
        SetFieldMissionData(o);
    }

    /// <summary>
    /// SetFieldMissionReward (@0x141b5c2b0, uiworldmapdialog.cpp:1707-1751):
    /// type 1 binds a new item of the reward's id, rank and count as the dialog's type name (CreateItemInfoSlot with no index,
    /// icon type or flags) and sets s_fieldmission_reward;
    /// type 3 (skill point) binds an icon/text ItemInfoSlot (FUN_141415560) with CommonResource::GetPath(subJobLevel), tip
    /// s_fieldmission_skill_reward, flags 1, tip align 4, value as count, and s_fieldmission_point_reward;
    /// type 2 (stat point) binds the same with CommonResource::m_strStatPointIconPath (+0x1d0) and s_fieldmission_stat_reward.
    /// </summary>
    void SetFieldMissionReward(int round, Dictionary<string, object> o)
    {
        var reward = MissionRewards.GetReward(round);
        if (reward == null) return;
        if (reward.Type == 1)
        {
            var item = Items.Item.CreatePlain(Model.Tables.Items, reward.ItemId, reward.ItemRank);
            if (item == null) return;
            item.SetCountClamped(reward.ItemCount);
            Model.UnregisterItemSlot(TypeName);                                               // DestroyItemInfoSlot
            Model.ItemSlots[TypeName] = new Items.ItemInfoSlot(TypeName, item, 0, 0, 0);     // CreateItemInfoSlot
            o["binding"] = TypeName;
            o["reward"] = Common("s_fieldmission_reward");
        }
        else if (reward.Type == 3)
        {
            string icon = Model.Tables.CommonResource(reward.SubJobLevel == 2 ? SkillPoint2IconKey : SkillPointIconKey);
            string tip = ClientFormat.Format(Common("s_fieldmission_skill_reward"), reward.Value);
            string count = reward.Value.ToString(CultureInfo.InvariantCulture);
            Model.UnregisterItemSlot(TypeName);                                               // DestroyItemInfoSlot
            Model.ItemSlots[TypeName] = new Items.ItemInfoSlot(TypeName, icon, tip, 1, 4, count);   // FUN_141415560
            o["binding"] = TypeName;
            o["reward"] = Common("s_fieldmission_point_reward");
        }
        else if (reward.Type == 2)
        {
            string icon = Model.Tables.CommonResource(StatPointIconKey);
            string tip = ClientFormat.Format(Common("s_fieldmission_stat_reward"), reward.Value);
            string count = reward.Value.ToString(CultureInfo.InvariantCulture);
            Model.UnregisterItemSlot(TypeName);                                               // DestroyItemInfoSlot
            Model.ItemSlots[TypeName] = new Items.ItemInfoSlot(TypeName, icon, tip, 1, 4, count);   // FUN_141415560
            o["binding"] = TypeName;
            o["reward"] = Common("s_fieldmission_point_reward");
        }
    }

    /// <summary>The bound exploration reward slot's tooltip (ItemInfoSlot vfunc_0: text tooltip for stat/skill point slots,
    /// item tooltip for item rewards).</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name != TypeName || !Model.ItemSlots.TryGetValue(name, out var slot)) return base.GetSlotTooltip(name);
        return slot.Tooltip(Model);
    }

    /// <summary>
    /// UIWorldMapDialog::SendQuest (@0x141b5cbc0, uiworldmapdialog.cpp:1783-1792): when CQuestManager::IsRoundTargetReached
    /// holds for a valid next round, sends SendOp::Quest mode 0x1a with GetNextRound().
    /// </summary>
    void SendFieldMissionReward()
    {
        int next = NextRound;
        if (next > 0 && CompletedMissions >= next)
            SendQuest?.Invoke(new QuestFieldMissionRewardRequest(next));
    }

    /// <summary>GetFieldToShow (@0x141b57410, :843-880): the field, in a home the map the own character came from
    /// (<see cref="HomeReturnMap"/>), else its parent, else the manager's selected field
    /// (<see cref="WorldMap.WorldMapFieldTrail"/>).</summary>
    int GetFieldToShow()
    {
        int f = FieldId;
        if (InHome != null && InHome(f)) f = HomeReturnMap?.Invoke() ?? 0;
        if (Table.FindTile((uint)f) != null) return f;
        if (Table.ParentField(f) is int p) return p;
        uint def = Table.SelectedField;
        if (def > 0) return Table.FindTile(def) != null ? (int)def : f;
        return f;
    }

    /// <summary>
    /// Told the tile images <see cref="BuildWorldTiles"/> queued, in the order <see cref="Process"/> hands them to the movie
    /// (the sealed image for a field not visited, else the normal one, as <see cref="TileObject"/> gives them): the host reads
    /// the files on a worker meanwhile, five a frame being drawn from the queue. Port-only; the client reads each tile in
    /// its frame (GFxImageLoader::LoadProtocolImage).
    /// </summary>
    public Action<IReadOnlyList<string>> TilesQueued;

    /// <summary>SendRequestWorldmapMode0 (:1140); offline the answer comes at once.</summary>
    void SendRequestWorldmapMode0()
    {
        if (SendRequestWorldmap != null) SendRequestWorldmap(0, mode, world);
        else OnIconPacket();
    }

    /// <summary>
    /// vfunc_79 (:400-421), the Worldmap packet: mode 0 the icons (<see cref="OnIconPacket"/>), mode 1 the additional infos
    /// (<see cref="OnAdditionalInfoPacket"/>); any other mode nothing.
    /// </summary>
    public void OnWorldmap(Worldmap p)
    {
        if (p.Mode == 0) OnIconPacket(p);
        else if (p.Mode == 1) OnAdditionalInfoPacket(p.Additional);
    }

    /// <summary>
    /// OnIconPacket (:884), packet 0x84 mode 0: the icons (LoadIconPacket; null = no server, no icons), in quest mode its
    /// lines, the visited fields, the npc quest lines, then the tiles.
    /// </summary>
    public void OnIconPacket(Worldmap packet = null)
    {
        if (Host?.Entity == null || IsClosed) return;
        LoadIconPacket(packet);
        if (mode == 2) { rankings.Clear(); AddQuestIcons(); }  // ClearAddtionalInfos, AddQuestIcons
        foreach (uint id in VisitedFields) visited.Add(id);     // FUN_141b58f00
        AddNpcQuestIcons();
        AddDungeonIcons();
        AddPartyMemberIcons();
        AddBuddyIcons();
        SelectPendingField();
        ApplyPendingSearch();
        BuildWorldTiles();
    }

    /// <summary>OnAdditionalInfoPacket (:903-908): LoadAddtionalInfos, then UpdateAdditionalInfos.</summary>
    public void OnAdditionalInfoPacket(IReadOnlyList<WorldmapRanking> infos)
    {
        if (Host?.Entity == null || IsClosed || infos == null) return;
        LoadAdditionalInfos(infos);
        UpdateAdditionalInfos();
    }

    /// <summary>
    /// The boss part of the manager's icon infos (IconInfo m_20: m_0 the npc, m_20 the type, m_8 the channels) by field.
    /// m_80 (AddSpecialNpc, the records by npc) has no reader in the client: not kept.
    /// </summary>
    sealed class BossIcon
    {
        public int Npc, Type;
        public readonly List<int> Channels = new();
    }
    readonly Dictionary<uint, BossIcon> bossIcons = new();
    /// <summary>AddtionalInfo m_1c (LoadAddtionalInfos): the hot spot rank and its channel by field.</summary>
    readonly Dictionary<uint, (int Ranking, int Channel)> rankings = new();

    /// <summary>The boss icons the last icon packet left: field, npc, type and channels (for checks).</summary>
    public IEnumerable<(uint Field, int Npc, int Type, IReadOnlyList<int> Channels)> BossIcons =>
        bossIcons.Where(b => b.Value.Npc != 0).OrderBy(b => b.Key).Select(b => (b.Key, b.Value.Npc, b.Value.Type, (IReadOnlyList<int>)b.Value.Channels));

    /// <summary>CMainSystem::FUN_1414738f0 (mainsystem.cpp:449): a channel group's channel count, DynamicChannel kind 0's
    /// table (networkservice.cpp:986) for groups 0-7, 0 for any other.</summary>
    public Func<int, int> ChannelLimit = _ => 0;

    /// <summary>Client::Constants WorldmapBossTooltipCount (Define default 9, constantsblocks.cpp:1490): the channels a boss
    /// tooltip lists.</summary>
    public int BossTooltipCount = 9;

    /// <summary>
    /// WorldMapManager::LoadIconPacket (worldmapmanager.cpp:646-656): ClearIconInfos (the boss, dungeon and party parts), the
    /// special npcs, the second list, the additional infos when sent.
    /// </summary>
    void LoadIconPacket(Worldmap p)
    {
        bossIcons.Clear();
        dungeonIcons.Clear();
        partyIcons.Clear();
        buddyIcons.Clear();
        if (p == null) return;
        if (p.Npcs != null) LoadSpecialNpcs(p.Npcs);
        if (p.Extra != null) LoadSpecialNpcs(p.Extra);
        if (p.Additional != null) LoadAdditionalInfos(p.Additional);
    }

    /// <summary>
    /// LoadSpecialNpcs (worldmapmanager.cpp:660-718), outside debug mode: a record whose field has no data or whose channel is
    /// above the field's channel group limit is dropped; the rest sorted by channel. Per record with npc data: the field's
    /// first npc takes the icon (npc and type), a record of another npc for that field is skipped, a channel above 0 is
    /// listed.
    /// </summary>
    void LoadSpecialNpcs(IReadOnlyList<SpecialNpcInfo> list)
    {
        var records = new List<SpecialNpcInfo>(list.Count);
        foreach (var r in list)
        {
            if (Table.FindField((uint)r.FieldId) is not { } f) continue;
            if (r.Channel > ChannelLimit(f.ChannelGroupId)) continue;
            records.Add(r);
        }
        foreach (var r in records.OrderBy(r => r.Channel))
        {
            if (Npcs?.Find(r.NpcId) == null) continue;
            if (!bossIcons.TryGetValue((uint)r.FieldId, out var b)) bossIcons[(uint)r.FieldId] = b = new BossIcon();
            if (b.Npc == 0) { b.Npc = r.NpcId; b.Type = r.Type; }
            if (b.Npc != r.NpcId) continue;
            if (r.Channel > 0) b.Channels.Add(r.Channel);
        }
    }

    /// <summary>LoadAddtionalInfos (worldmapmanager.cpp:731-750): ClearAddtionalInfos, then each record's rank and channel.</summary>
    void LoadAdditionalInfos(IReadOnlyList<WorldmapRanking> infos)
    {
        rankings.Clear();
        foreach (var r in infos) rankings[(uint)r.FieldId] = (r.Ranking, r.Channel);
    }

    /// <summary>
    /// FUN_141b5e160 (:1969-1992): a field's boss icon with npc data gives npcID, the frame ("event" for an event_icon npc,
    /// else "elite" for class 3 or less or 7, else "boss") and bossIcon.
    /// </summary>
    void BossMembers(uint field, Dictionary<string, object> o)
    {
        if (!bossIcons.TryGetValue(field, out var b) || b.Npc == 0) return;
        if (Npcs?.Find(b.Npc) is not { } n) return;
        o["npcID"] = (uint)b.Npc;
        o["bossFrameName"] = n.HasTag("event_icon") ? "event" : n.Class <= 3 || n.Class == 7 ? "elite" : "boss";
        o["bossIcon"] = true;
    }

    /// <summary>
    /// GetBossIconTooltip (@0x141b56c30, :779-840), null without a local player, an icon or npc data: the WorldMapTooltip_Boss
    /// class (align 1, delays 300 / 5000), s_worldmap_tooltip_boss (0x71a) of the npc's title and name and its level ("??"
    /// with hide_hpbar_level). Type 1 lists the first <see cref="BossTooltipCount"/> channels (0x71b the current one, 0x71c
    /// the others) and 0x71d of the rest's count; any other type s_worldmap_tooltip_channel_all and enableLClick 0x764.
    /// Then the reward preview.
    /// </summary>
    public AsTooltip BossIconTooltip(uint field)
    {
        if (!HasPlayer()) return null;
        if (!bossIcons.TryGetValue(field, out var b)) return null;
        if (Npcs?.Find(b.Npc) is not { } n) return null;
        var tip = new AsTooltip { ["tooltip"] = "WorldMapTooltip_Boss", ["onDelay"] = 300, ["offDelay"] = 5000 };
        tip.SetTooltipAlign(1);
        string name = Model.Tables.NpcNameWithTitle(b.Npc) ?? "";     // FUN_1401aa6a0
        string title = Model.Tables.Common(0x71a) ?? "";
        tip["text"] = n.HideHpBarLevel ? Fill(title, name, "??") : Fill(title, name, (ushort)n.Level);
        if (b.Type == 1)
        {
            int shown = Math.Min(b.Channels.Count, Math.Max(BossTooltipCount, 0));
            var channels = new string[shown];
            for (int i = 0; i < shown; i++) channels[i] = ChannelLine(b.Channels[i]);
            tip["channels"] = channels;
            if (b.Channels.Count > BossTooltipCount)
                tip["extra"] = Fill(Model.Tables.Common(0x71d) ?? "", b.Channels.Count - BossTooltipCount);
        }
        else
        {
            tip["extra"] = Common("s_worldmap_tooltip_channel_all");
            tip["enableLClick"] = Model.Tables.Common(0x764) ?? "";
        }
        Ms2.Ui.Hud.NpcRewardPreview.Apply(Model, b.Npc, tip);        // BuildNpcRewardPreview (:837)
        return tip;
    }

    /// <summary>CRewardPreviewTable::GetBoss(npc) != null (OnBoss's type 1 test); null: the model's table.</summary>
    public Func<int, bool> HasBossRewardPreview;
    /// <summary>UIBossRewardPreviewDialog (0x4efb): RequestCloseDialog, SetNpcId(npc), OpenDialog.</summary>
    public Action<int> OpenBossRewardPreview;
    /// <summary>UIWorldChampionRewardDialog (0x4f68)'s SendWorldChampionMode8 (OnBoss's type 2).</summary>
    public Action WorldChampionReward;

    /// <summary>
    /// OnBoss (:555-585): the clicked icon's key (the field); its boss of type 1 opens the boss reward preview on the npc
    /// (behind feature 0x1a, when the npc has a preview), of type 2 asks the world champion rewards.
    /// </summary>
    void OnBoss(uint field)
    {
        if (!BossOpens(field)) return;
        var b = bossIcons[field];
        if (b.Type == 1) OpenBossRewardPreview?.Invoke(b.Npc);
        else if (b.Type == 2) WorldChampionReward?.Invoke();
    }

    /// <summary>Whether a press on the field's boss shows something, for a window that only then offers it.</summary>
    public bool BossOpens(uint field) => bossIcons.TryGetValue(field, out var b) && b.Npc != 0 && (b.Type == 2
        || b.Type == 1 && FeatureEnabled(DungeonRoomFeature) && (HasBossRewardPreview?.Invoke(b.Npc) ?? Model?.Tables.RewardPreviews.GetBoss(b.Npc) != null));

    void SelectPendingField()
    {
        if (pending == 0) return;
        SelectFieldByName(MapName(pending));
        SetFieldSearchInfo(pending, false);
        pending = 0;
    }

    void SetSearchText(string text)
    {
        if (Native != null) Native.SearchText = text;
        else if (Host.Child("m_fieldSearch") is { } input) Host.Set(input, "text", text);
    }

    void ApplyPendingSearch()
    {
        if (pendingSearch.Length == 0) return;
        SetSearchText(pendingSearch);
        NameSearch(pendingSearch);
        pendingSearch = "";
    }

    /// <summary>SetPendingField (:1630): select a field once the dialog is open.</summary>
    public void SetPendingField(uint id)
    {
        pending = id;
        if (!IsClosed) SelectPendingField();
    }

    /// <summary>SetPendingSearch (:1639).</summary>
    public void SetPendingSearch(string text)
    {
        pendingSearch = text ?? "";
        if (!IsClosed) ApplyPendingSearch();
    }

    /// <summary>GetCurrentTile (:1815): the searched tile in this world, else the field's, else the world's default.</summary>
    WorldMapTable.Tile GetCurrentTile()
    {
        var tile = Table.FindTile((uint)field);
        if (searching)
        {
            var s = Table.FindTile(selected);
            if (s == null) return tile;
            if (s.World == world) return s;
        }
        if (Table.FindField((uint)field) is { } f && (Table.WorldOfField(f.Continent) != world || tile == null))
            tile = Table.DefaultTile(world);
        return tile;
    }

    /// <summary>
    /// BuildWorldTiles (:939): the selected world's tiles by type, then by distance to the current tile (FUN_141b62110),
    /// queued for createMap; the movie is cleared and told the world, the tile count, the radio button and the grid bounds.
    /// </summary>
    void BuildWorldTiles()
    {
        var cur = GetCurrentTile();
        if (cur == null) return;
        queue.Clear();
        var groups = Table.Worlds.Where(kv => kv.Key == world).Select(kv => kv.Value).ToList();
        int count = groups.Sum(g => g.Count);
        if (Native == null)
        {
            Host.Invoke("clearMapTile");
            Host.Invoke("selectWorld", world);
            Host.Invoke("makeDisplayTile", count);
            Host.Invoke("setInitalRadioBtn", mode);
            Host.Invoke("setVisibleRadioGroup", 0);
            Host.Invoke("setAirTaxiCount", AirTaxiTickets, AdvancedAirTaxiTickets);
        }
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var g in groups)
        {
            var sorted = new List<WorldMapTable.Tile>();
            foreach (var t in g)
            {
                float dx = t.X - cur.X, dy = t.Y - cur.Y, dz = t.Z - cur.Z;
                t.Distance = (uint)MathF.Sqrt(dx * dx + dy * dy + dz * dz);     // GetDistance
                sorted.Add(t);
                maxX = Math.Max(maxX, t.X); minX = Math.Min(minX, t.X);
                maxY = Math.Max(maxY, t.Y); minY = Math.Min(minY, t.Y);
            }
            WorldMapTable.Sort(sorted, (a, b) => a.TileType == b.TileType ? a.Distance < b.Distance : a.TileType < b.TileType);
            foreach (var t in sorted) queue.AddLast(t);
        }
        if (TilesQueued != null)
        {
            var images = new List<string>(queue.Count);
            foreach (var t in queue)
            {
                bool unsealed = missionAttack ? IsMissionAttackField(t.FieldId) : visited.Contains(t.FieldId);
                images.Add(unsealed ? t.NormalImage : t.SealedImage);
            }
            TilesQueued(images);
        }
        if (Native != null)
        {
            // the movie makes a clip for each field and gets five a frame; the window takes them all at once
            Native.Begin(world, mode, AirTaxiTickets, AdvancedAirTaxiTickets, minX, maxX, minY);
            foreach (var t in queue) { CreateMapTile(t); UpdateAdditionalInfo(t); }
            queue.Clear();
            Native.Complete();
        }
        else Host.Invoke("precalculateSize", minX, maxX, minY, maxY);
        FocusTile(cur);
    }

    /// <summary>vfunc_72 (:320) every frame: FlushQueuedTiles (:1544), five tiles a frame, then the radio group and onTileComplete.</summary>
    public void Process()
    {
        if (Host?.Entity == null || IsClosed) return;
        zoom?.Process();
        if (queue.Count == 0) return;
        for (int i = 0; queue.Count > 0 && i < 5; i++)
        {
            var t = queue.First.Value;
            queue.RemoveFirst();
            CreateMapTile(t);
            UpdateAdditionalInfo(t);
        }
        if (queue.Count == 0)
        {
            Host.Invoke("setVisibleRadioGroup", 1);
            Host.Invoke("onTileComplete");
            zoom?.AdjustTiles();
        }
    }

    /// <summary>MapTile::FUN_141b94b90 (wireframemanager.cpp:117): a dungeon tile closed today or a quest tile not yet rewarded is not shown.</summary>
    bool TileShown(WorldMapTable.Tile t) =>
        (t.Dungeon == 0 || DungeonOpenToday(t.Dungeon)) && (t.Quest == 0 || QuestRewarded(t.Quest));

    /// <summary>CreateMapTile (:1597): the tile's object goes to createMap.</summary>
    void CreateMapTile(WorldMapTable.Tile t)
    {
        if (TileObject(t) is not { } o) return;
        if (Native != null) Native.AddField(o); else Host.Invoke("createMap", o);
    }

    /// <summary>CreateMapTile's object (:1597-1624), null for a tile that is not shown.</summary>
    public Dictionary<string, object> TileObject(WorldMapTable.Tile t)
    {
        if (!TileShown(t)) return null;
        var o = new Dictionary<string, object>();
        TileMembers(t, o);
        BossMembers(t.FieldId, o);
        // the icon parts (e330 portals, e580 npc quests, e9e0 party, ec30 buddies): no portal icons
        o["portal"] = Array.Empty<object>(); o["portaltimes"] = Array.Empty<object>();
        Quests?.Members(Quests.NpcLines(t.FieldId), o);     // FUN_141b5e580: the npc quest lines
        if (Quests == null) { o["quest"] = Array.Empty<object>(); o["questType"] = Array.Empty<object>(); o["questLevel"] = Array.Empty<object>(); }
        PartyMembers(t.FieldId, o);
        BuddyMembers(t.FieldId, o);
        TaxiMembers(t, o);
        SpecialNpcMembers(t, o);
        FieldMissionMembers(t.FieldId, o);
        SetEventScript(t.FieldId, o);
        SetDungeonScript(t.FieldId, o);
        return o;
    }

    /// <summary>
    /// FUN_141b5f740 @0x141b5f740 (uiworldmapdialog.cpp:2151-2184): a field with field mission quests (GetQuestIdsByMap on
    /// the tile's own field, questdata.cpp:1889) gets "fieldMission" {total, clear, tooltip} and "missionMode" (m_210), which
    /// the tile's setFieldMission draws as the exploration stars the "Show" toggle shows. A quest counts as cleared when its
    /// record is rewarded (state 2) or complete; the tooltip is each quest's condition texts (GetQuestConditionTexts,
    /// questuidata.cpp:333) joined with nothing between them, the quests split by a line break. Nothing for a field without one.
    /// </summary>
    void FieldMissionMembers(uint fieldId, Dictionary<string, object> o)
    {
        var ids = Missions?.QuestIds((int)fieldId);
        if (ids == null || ids.Count == 0) return;
        var tooltip = new System.Text.StringBuilder();
        int clear = 0;
        foreach (int id in ids)
        {
            var r = MissionState?.Get(id);
            if (r != null && (r.State == 2 || r.Complete)) clear++;
            if (tooltip.Length != 0) tooltip.Append('\n');
            var q = Missions.Quest(id);
            for (int j = 0; q != null && j < q.Conditions.Length; j++) tooltip.Append(Missions.ConditionText(id, j, r));
        }
        o["missionMode"] = missionMode ? 1 : 0;
        o["fieldMission"] = new Dictionary<string, object> { ["total"] = (uint)ids.Count, ["clear"] = clear, ["tooltip"] = tooltip.ToString() };
    }

    /// <summary>The party book whose online members the party icons list (CPartyManager::GetMembers).</summary>
    public PartyBook Party;
    /// <summary>The local player's character id (PCBase::FUN_141656a80): AddPartyMemberIcons skips it.</summary>
    public Func<long> SelfCharacterId = () => 0;
    /// <summary>GetCurrentChannel (@0x14092f640): FUN_141b621d0 picks the enabled channel line for it, the disabled one for any other.</summary>
    public Func<int> CurrentChannel = () => 0;

    /// <summary>IconInfo m_98 by field: the (name line, channel line) pairs of the party icons, AddPartyMemberIcons's output.</summary>
    readonly Dictionary<uint, List<(string Name, string Channel)>> partyIcons = new();

    /// <summary>
    /// AddPartyMemberIcons @0x141b59840 (:1247): without a local player nothing; each member who is not offline, is not in a
    /// dungeon (channel m_38 == 0) and is not the local player adds (s_worldmap_tooltip_party with the name, FUN_141b621d0's
    /// channel line) to the icon info of the member's field m_28.
    /// </summary>
    void AddPartyMemberIcons()
    {
        if (!HasPlayer() || Party == null) return;
        long self = SelfCharacterId();
        foreach (var m in Party.Members)
        {
            if (m.Offline || m.User.Channel == 0 || m.User.CharacterId == self) continue;
            uint field = (uint)m.User.CurrentMapId;
            if (!partyIcons.TryGetValue(field, out var list)) partyIcons[field] = list = new();
            list.Add((Fill(Common("s_worldmap_tooltip_party"), ShownName(m.User.Name, false)), MemberChannelLine(m.User.Channel)));
        }
    }

    /// <summary>The friend list whose online friends the buddy icons list (CBuddyManager::GetAllBuddies).</summary>
    public BuddyBook Buddies;

    /// <summary>IconInfo m_b0 by field: the (name line, channel line) pairs of the buddy icons, AddBuddyIcons's output.</summary>
    readonly Dictionary<uint, List<(string Name, string Channel)>> buddyIcons = new();

    /// <summary>
    /// AddBuddyIcons @0x141b59a80 (:1273): without a local player nothing; each entry that is online, is not a party member
    /// (IsMemberByCharId of its character id) and is not in a dungeon (channel 0) adds (s_worldmap_tooltip_friend with the name,
    /// FUN_141b621d0's channel line) to the icon info of the entry's map m_9c.
    /// </summary>
    void AddBuddyIcons()
    {
        if (!HasPlayer() || Buddies == null) return;
        foreach (var b in Buddies.Buddies)
        {
            if (!b.Online) continue;
            if (Party != null && Party.Members.Any(m => m.User.CharacterId == b.CharacterId)) continue;
            if (b.Channel == 0) continue;
            uint field = (uint)b.MapId;
            if (!buddyIcons.TryGetValue(field, out var list)) buddyIcons[field] = list = new();
            list.Add((Fill(Common("s_worldmap_tooltip_friend"), ShownName(b.Name, false)), MemberChannelLine(b.Channel)));
        }
    }

    /// <summary>FUN_141b5ec30 @0x141b5ec30 (:2058): the tile's buddy and buddyChannel arrays.</summary>
    void BuddyMembers(uint field, Dictionary<string, object> o)
    {
        var names = new List<object>(); var channels = new List<object>();
        if (buddyIcons.TryGetValue(field, out var list))
            foreach (var (name, channel) in list) { names.Add(name); channels.Add(channel); }
        o["buddy"] = names.ToArray(); o["buddyChannel"] = channels.ToArray();
    }

    /// <summary>FUN_141b621d0 @0x141b621d0: BlockFormat(0x71b, channel) for the current channel, else (0x71c, channel).</summary>
    string ChannelLine(int channel) =>
        Fill(Common(channel == CurrentChannel() && !IsStreamerMode ? "s_worldmap_tooltip_channel_enabled" : "s_worldmap_tooltip_channel_disabled"), channel);

    /// <summary>The channel line of a member's or friend's icon; streamer mode hides which channel they are in. The lines of a boss or a
    /// ranking name channels nobody is in, so they keep the number and only lose the mark of the current one.</summary>
    string MemberChannelLine(int channel) => IsStreamerMode ? Fill(Common("s_worldmap_tooltip_channel_disabled"), "?") : ChannelLine(channel);

    /// <summary>The names and channels of the tiles again, for the mode as it now is.</summary>
    public override void OnStreamerModeChanged()
    {
        if (Host?.Entity == null || IsClosed) return;
        partyIcons.Clear();
        buddyIcons.Clear();
        AddPartyMemberIcons();
        AddBuddyIcons();
        BuildWorldTiles();
    }

    /// <summary>FUN_141b5e9e0 @0x141b5e9e0 (:2041): the tile's party and partyChannel arrays.</summary>
    void PartyMembers(uint field, Dictionary<string, object> o)
    {
        var names = new List<object>(); var channels = new List<object>();
        if (partyIcons.TryGetValue(field, out var list))
            foreach (var (name, channel) in list) { names.Add(name); channels.Add(channel); }
        o["party"] = names.ToArray(); o["partyChannel"] = channels.ToArray();
    }

    /// <summary>
    /// The dungeon part of the manager's icon infos (IconInfo m_48: m_18 the dungeon, m_1c isUseBossIcon, m_1d
    /// isTimeUp == 1) by field. LoadIconPacket's ClearIconInfos and ClearDungeonInfos empty it.
    /// </summary>
    readonly Dictionary<uint, (int Dungeon, bool Boss, bool TimeUp)> dungeonIcons = new();

    /// <summary>
    /// AddDungeonIcons (:1336): for each field with dungeon (portalType 8) portals and no dungeon yet, each of its
    /// dungeons whose first room passes the display filter sets the field's dungeon (the last one wins).
    /// </summary>
    void AddDungeonIcons()
    {
        if (Rooms == null || Meta == null) return;
        foreach (int field in FieldMeta.AtlMapOrder(Meta.PortalType8.Keys))
        {
            if (dungeonIcons.ContainsKey((uint)field)) continue;
            foreach (int dungeon in Meta.PortalType8[field])
            {
                var rooms = Rooms.GetRooms(dungeon);
                if (rooms.Count == 0 || !DungeonShown(rooms[0])) continue;
                dungeonIcons[(uint)field] = (dungeon, rooms[0].IsUseBossIcon, rooms[0].IsTimeUp == 1);
            }
        }
    }

    /// <summary>
    /// DisplaySetting::FUN_141b95270 (worldmapmanager.cpp:351): with "display proper dungeons" on (m_18[4]) only a room
    /// whose limitPlayerLevel suits the player's level.
    /// </summary>
    bool DungeonShown(DungeonRoomData room) => !DisplayProperDungeon || LevelInRange(room.LimitPlayerLevel, PlayerLevel);

    /// <summary>IsDungeonLevelInRange (dungeonroom.cpp:751), the arguments as FUN_141b95270 passes them.</summary>
    static bool LevelInRange(int level, int dungeonLevel) =>
        Math.Abs((ushort)level - (ushort)dungeonLevel) <= 5 || dungeonLevel >= 50 && level >= 50 && level <= dungeonLevel;

    /// <summary>
    /// WorldMapManager::SetEventScript @0x141b9a390 (src/ms2/guess/worldmapmanager.cpp:1203-1215), called by CreateMapTile
    /// (uiworldmapdialog.cpp:1597-1625) after the field mission members: a field with an event icon gets eventField 1, the icon
    /// frame, the event text by common string key (GetStringCommonByKey, "" for a key the table lacks), the tag offsets and
    /// scale. The movie's createEventTag lights the tile's selected frame for any event field and adds the tag only when both
    /// the frame and the text are set.
    /// </summary>
    void SetEventScript(uint field, Dictionary<string, object> o)
    {
        if (EventIcon(field) is not { } i) return;
        o["eventField"] = 1;
        o["eventIcon"] = i.IconFrame;
        o["eventStr"] = Common(i.EventStr);
        o["eventTagOffsetX"] = i.OffsetX;
        o["eventTagOffsetY"] = i.OffsetY;
        o["eventTagScale"] = (double)i.Scale;
    }

    /// <summary>WorldMapManager::SetDungeonScript (worldmapmanager.cpp:1169): portalID and dungeonType.</summary>
    void SetDungeonScript(uint field, Dictionary<string, object> o)
    {
        if (!dungeonIcons.TryGetValue(field, out var d) || d.Dungeon == 0) return;
        o["portalID"] = d.Dungeon;
        o["dungeonType"] = d.Boss ? (d.TimeUp ? "boss_special" : "boss") : (d.TimeUp ? "dungeon_special" : "dungeon");
    }

    /// <summary>FUN_141b5d4b0 (:1869): the tile's own members.</summary>
    void TileMembers(WorldMapTable.Tile t, Dictionary<string, object> o)
    {
        var f = Table.FindField(t.FieldId);
        if (f == null) return;
        // FUN_141b5d4b0 (uiworldmapdialog.cpp:1879-1892): common string 0x72c, and the gate's field line under it
        uint gateField = TileShadowGate(t.FieldId);
        o["shadowgate"] = gateField == 0 ? "" : Common("s_worldmap_tooltip_shadowgate") + "\n" + ShadowGateLine(gateField);
        o["mypc"] = field == t.FieldId && world == t.World ? Fill(Common("s_worldmap_tooltip_myname"), ShownName(PlayerName, true)) : "";   // 0x70e
        string house = Fill(Common("s_worldmap_tooltip_myhome"), ShownAddress(HomeAddress));    // 0x70f
        o["myhouse"] = HomeField != 0 && ParentFieldId(HomeField) == t.FieldId ? house : "";
        o["index"] = t.Index;
        o["town"] = t.Town;
        o["publicField"] = t.Public;
        o["fieldName"] = MapName(t.FieldId);
        o["pvpField"] = f.PkMode;
        bool showName = !t.Town;
        int alliance = MissionAttackAlliance?.Invoke(t.FieldId) ?? 0;       // :1913-1919, ahead of the tile's own movie
        if (alliance != 0)
        {
            o["nameMovie"] = FameTable.AllianceName(alliance);
            o["nameAlign"] = 0;
            showName = false;
        }
        else if (t.NameMovie.Length != 0)
        {
            o["nameMovie"] = t.NameMovie;
            o["nameAlign"] = t.NameAlign;
            o["nameAlignOffsetX"] = t.NameOffsetX;
            o["nameAlignOffsetY"] = t.NameOffsetY;
            showName = false;
        }
        o["showFieldName"] = showName;
        o["fieldTooltip"] = TileTooltip(t, f);
        o["fieldSN"] = t.FieldId;
        o["continent"] = t.World;
        o["gridX"] = t.X; o["gridY"] = t.Y; o["gridZ"] = t.Z;
        o["size"] = t.Size;
        o["tileType"] = t.TileType;
        o["normalImage"] = t.NormalImage;
        o["sealedImage"] = t.SealedImage;
        o["usingShadow"] = t.World == 105;     // WorldMapShadowUsingContinent (constantsblocks.cpp:1566, not in constants.xml)
        // uiworldmapdialog.cpp:1944-1957: in mission-attack mode (m_214), only fields with an active mission-attack quest are unsealed
        o["sealed"] = missionAttack ? !IsMissionAttackField(t.FieldId) : !visited.Contains(t.FieldId);
        if (t.TileType == 1) o["tracing"] = skyFortress ? 1 : 0;
    }

    int ParentFieldId(int id) => Table.ParentField(id) ?? id;    // GetParentFieldId (:2257)

    /// <summary>CFishingManager::GetSpotDescription (fishingmanager.cpp:1102) with the player's fishing mastery (GetMastery(1)).</summary>
    string FishingSpot(uint field) => Model.Tables.Fishing.Description((int)field, Model.Player.FishingMastery, Common);

    /// <summary>
    /// The field a shadow gate npc moves to: an npc of kind 0x55 whose CJobConditionTable row names a moveFieldID (worldmapmanager.cpp:462,
    /// :1060, :1314); 0 for any other npc.
    /// </summary>
    uint ShadowGateMove(NpcRow row, int npc) => ShadowGateMove(row.Kind, Model.Tables.JobConditions, npc);

    /// <summary>The gate test on its own: kind 0x55 and a row in the job condition table. STILL-OPEN: neither shipped data set
    /// has an npc of kind 0x55, so no tile shows a gate there; the path runs on a data set that has one.</summary>
    public static uint ShadowGateMove(int kind, JobConditionTable jobs, int npc) =>
        kind == 0x55 && jobs.GetData(npc) is { } gate ? gate.MoveFieldId : 0;

    /// <summary>The "s_worldmap_tooltip_shadowgate_field" line for the target field, its value words replaced
    /// (worldmapmanager.cpp:1063-1065, :1318-1320; uiworldmapdialog.cpp:1885-1886).</summary>
    string ShadowGateLine(uint target) =>
        Model.Tables.ReservedWords.ReplaceValueWords(Fill(Common("s_worldmap_tooltip_shadowgate_field"), MapName(target)), ShownName(PlayerName, true));

    /// <summary>
    /// The shadow gate of a tile (WorldMapManager::BuildWorldTiles, worldmapmanager.cpp:451-473, m_54 / m_58): the last npc
    /// of the field's list of kind 0x55 whose row names a move field that exists. 0 = no gate.
    /// </summary>
    uint TileShadowGate(uint field)
    {
        uint gate = 0;
        if (Npcs == null || Meta == null || !Meta.FieldNpcs.TryGetValue((int)field, out var ids)) return 0;
        foreach (int npc in ids)
            if (Npcs.Find(npc) is { } row && ShadowGateMove(row, npc) is var move && move != 0 && Table.FindField(move) != null)
                gate = move;
        return gate;
    }

    /// <summary>GetTileTooltip (:1566): name and level (red-free above the player's level + 5), the fishing spot, the hint.</summary>
    string TileTooltip(WorldMapTable.Tile t, WorldMapTable.Field f)
    {
        string level = Fill(Common("s_worldmap_tooltip_level"), f.MapLevel);       // 0x713
        string text = Fill(Common(PlayerLevel + 5 < f.MapLevel ? "s_worldmap_tooltip_mapname_high" : "s_worldmap_tooltip_mapname_low"),
            MapName(t.FieldId), level);                                          // 0x717 / 0x716
        string fishing = FishingSpot(t.FieldId);
        if (fishing.Length > 0) text += "\n" + fishing;
        string hint = Common("s_worldmap_tooltip_dbclick");
        if (hint.Length > 0) text += "\n" + hint;
        return text;
    }

    /// <summary>
    /// FUN_141b5ee80 (:2080): a taxi station's icon state: found ones "enabled" ("default" here, "active" elsewhere while
    /// m_194, <see cref="TaxiMode"/>, is set), the others "disabled". The fare line is CTaxiManager::GetTaxiFare (<see cref="TaxiManager"/>).
    /// </summary>
    internal void TaxiMembers(WorldMapTable.Tile t, Dictionary<string, object> o)
    {
        if (Meta != null && Meta.TaxiStations.TryGetValue((int)t.FieldId, out bool homePrivilege) && !homePrivilege)
        {
            string state = "disabled";
            bool here = false;
            if (FoundTaxis.Contains(t.FieldId))
            {
                here = t.FieldId == field;
                state = TaxiMode != 0 ? (here ? "default" : "active") : "enabled";
            }
            // nFare (GetTaxiFare from the field the map is opened on, only for a found station): above 0 the cost line
            // (0x725 with the grouped fare, FUN_1409404f0) and no description; otherwise the description (:2108-2117)
            long fare = FoundTaxis.Contains(t.FieldId) ? Taxi.GetTaxiFare(field, (int)t.FieldId, (short)PlayerLevel) : 0;
            string cost = "", desc = "";
            if (fare > 0) cost = Fill(Model.Tables.Common(0x725), fare.ToString("N0", CultureInfo.InvariantCulture));
            else desc = here ? Common("s_worldmap_tooltip_taxi_current")                            // 0x727
                : state == "disabled" ? Common("s_worldmap_tooltip_taxi_seal")                       // 0x726
                : Common("s_worldmap_tooltip_taxi_other_continent");                                 // 0x728
            // FUN_141b71c00: "goodtaxi" from TaxiCallBestDriverLevel (not in the tables) up
            o[PlayerLevel >= TaxiCallBestDriverLevel ? "goodtaxi" : "taxi"] = state;
            o["taxicost"] = cost;
            o["taxidesc"] = desc;
            o["taxiTitle"] = Fill(Common("s_worldmap_tooltip_taxi_title"), MapName(t.FieldId));   // 0x724
        }
        else
        {
            o["taxi"] = ""; o["goodtaxi"] = ""; o["taxicost"] = "";
        }
    }


    // ---- the taxi (uiworldmapdialog.cpp OnTaxi :516, OnMessage :755, TakeTaxi @0x141b5a550) ----
    TaxiManager taxi; FieldMeta taxiMeta;
    /// <summary>TSingleton&lt;CTaxiManager&gt; over the field's portal graph.</summary>
    internal TaxiManager Taxi => taxi != null && ReferenceEquals(taxiMeta, Meta) ? taxi : (taxi = new TaxiManager(taxiMeta = Meta));
    uint taxiTarget;             // m_190
    /// <summary>GetLocalPlayer != null (TakeTaxi :1371). False = no player: nothing runs.</summary>
    public Func<bool> HasPlayer = () => false;
    /// <summary>IsDead.</summary>
    public Func<bool> PlayerDead = () => false;
    /// <summary>GetCurStateId.</summary>
    public Func<int> PlayerStateId = () => 0;
    /// <summary>FUN_141527160(state): whether the player can enter the state (OnTaxi :536, TakeTaxi).</summary>
    public Func<int, bool> CanEnterState = _ => false;
    /// <summary>WorldService::FUN_141bcfd30(0x85359406, position, TaxiStationFindDistance, 1, 0) != 0.</summary>
    public Func<bool> StationNear = () => false;
    /// <summary>DAT_143ab2898, the mesos held.</summary>
    public Func<long> Mesos = () => 0;
    /// <summary>IsRiding.</summary>
    public Func<bool> PlayerRiding = () => false;
    /// <summary>The own pc's ridee: its data (null = none, SendRequestRideMode1 returns with no send), its basic type and enableRideOffUI.</summary>
    public Func<(bool HasData, int Type, bool EnableRideOffUI)> RideeData = () => (false, 0, false);
    /// <summary>The outbound packet queue (the live session's Send); null sends nothing.</summary>
    public Action<Ms2.Net.Wire.IOutPacket> SendPacket;
    /// <summary>FUN_141275260(id, 1, 0), the system notice SendRequestRideMode1 shows when a battle or object mount refuses.</summary>
    public Action<int> SystemNotice;

    /// <summary>
    /// TakeTaxi's rider branch (uiworldmapdialog.cpp:1401-1405): RideOffActionTaxi(0) with m_n28 = the field through
    /// SendRequestRideMode1 (mypc.cpp:3566, <see cref="RideOff.Request"/>): a battle or object mount refuses with the s_action_cant_ride
    /// notice (0x655) and nothing is sent; with no ridee data nothing is sent. The call does not start here: it starts when the
    /// answer's ride off arrives (<see cref="AfterRideOff"/>), so a ride off the server does not answer starts nothing.
    /// </summary>
    void RideOffForTaxi(int fieldId)
    {
        var ride = RideeData();
        if (RideOff.Request(true, ride.HasData, ride.Type, ride.EnableRideOffUI, RideOffTaxiRequest.ActionType, false, new RideOffTaxiRequest(fieldId),
                p => SendPacket?.Invoke(p)) == RideOff.Outcome.CantRide)
            SystemNotice?.Invoke(RideOff.CantRideNoticeId);
    }

    /// <summary>
    /// MyPC::vfunc_121's case 3 (mypc.cpp:3414-3419): a ride off answered with a RideOffActionTaxi whose m_n28 is not 0 starts
    /// StateTaxiCall with that field (vfunc_59(0x25, StateTaxiCallData), no station turn and no FUN_141527160 test: those are the
    /// on-foot branch of TakeTaxi). False for any other action.
    /// </summary>
    public bool AfterRideOff(RideOffAction action)
    {
        if (action is not RideOffTaxi { TaxiId: not 0 } t) return false;
        StartTaxiCall?.Invoke(t.TaxiId);
        return true;
    }
    /// <summary>vfunc_59(0x25, StateTaxiCallData(field)): the call starts (the turn is <see cref="TurnForTaxiCall"/>'s).</summary>
    public Action<int> StartTaxiCall;
    /// <summary>The player's rotation (vfunc_20), MS2 Euler degrees.</summary>
    public Func<Ms2.Formats.Model.Vec3> PlayerRotation = () => default;
    /// <summary>The field's stations' Rotation (property 0x68c7c29d), in the world service's order.</summary>
    public Func<IReadOnlyList<Ms2.Formats.Model.Vec3>> StationRotations = () => Array.Empty<Ms2.Formats.Model.Vec3>();
    /// <summary>SetRotationAndTargetYaw (pcbase.cpp:1448): the player faces the rotation's z at once, its target yaw too.</summary>
    public Action<Ms2.Formats.Model.Vec3> TurnForTaxiCall;
    const int StateTaxiCall = 0x25, StateCashCall = CashCall.StateId;

    /// <summary>CFieldData::FUN_140374410 (fielddata.cpp:637): m_nMapType == 3.</summary>
    bool FieldMapType3(int id) => Table.FindField((uint)id) is { MapType: 3 };

    /// <summary>FUN_14151f150, how a box is shown (a seam for tests).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The notice FUN_140d73bc0(id, 0, 0, ""): common string <paramref name="id"/>.</summary>
    void Notice(int id) => ShowBox(MessageBoxQueue.Create(0, MessageBoxData.Common(id), null, ""));

    /// <summary>
    /// OnTaxi (:516-545). Nothing while m_214 (the mission attack) is set; the name is read, m_190 = the field. Same field:
    /// notice 0x8a; a fare of 0 or less (another continent, no route): the s_err_taxi_continent box; the player cannot enter
    /// StateTaxiCall (0x25): notice 0x93; else the yes / no box (0x8b: the map name and the fare) with the tag "onTaxi".
    /// A missing player returns before the call (the callback's own player check, :373).
    /// </summary>
    void OnTaxi(object[] args)
    {
        if (missionAttack || args.Length < 2 || !HasPlayer()) return;
        taxiTarget = UInt(args, 1);          // args: the name (FUN_1422b8f40), then the field (PopUInt)
        long fare = Taxi.GetTaxiFare(field, (int)taxiTarget, (short)PlayerLevel);
        if (field == taxiTarget) { Notice(0x8a); return; }
        if (fare <= 0) { ShowBox(MessageBoxQueue.Create(0, Common("s_err_taxi_continent"), null, "")); return; }
        if (!CanEnterState(StateTaxiCall)) { Notice(0x93); return; }
        ShowBox(MessageBoxQueue.Create(1, Fill(Model.Tables.Common(0x8b), MapName(taxiTarget), fare), this, "onTaxi"));
    }

    /// <summary>
    /// OnMessage (:755-775): a box's answer is taken from the queue first (FUN_14151f200); yes (0) on "onTaxi" is TakeTaxi(m_190),
    /// on "onCashTaxi" TakeCashTaxi(m_190), handled. Any other yes is handled too (return 1 at :774); another answer is not.
    /// Yes on "onPortal" is MoveByPortal(m_198). STILL-OPEN: "onTopMostLayer" (the movie layer FUN_1422d4dd0) is not ported here.
    /// </summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        MessageBoxQueue.Next();
        if (button != 0) return false;
        if (tag == "onTaxi") { TakeTaxi((int)taxiTarget); return true; }
        if (tag == "onPortal") { MoveByPortal((int)portalTarget); return true; }
        if (tag == "onCashTaxi") { TakeCashTaxi((int)taxiTarget); return true; }
        // OnMissionAttackConfirm (@0x141b5af30, uiworldmapdialog.cpp:1492-1499): yes sends Quest mode 0xf for m_1c4
        if (tag == "missionAttack") { SendMissionAttack?.Invoke(selected); return true; }
        return true;     // :774: any yes answer is handled, whatever the tag
    }

    // ---- the time event portal (OnPortal :604-623, MoveByPortal @0x141b5afe0 :1510, vfunc_79's 0x85 :413) ----
    // The tile's "portal" / "portaltimes" arrays (FUN_141b5e330) come from UIWorldMap::IconInfo m_68, which no recovered client
    // code fills (every GetOrAddIconInfo caller writes the boss, quest, party or buddy lines): the movie's portal icon and its
    // "OnPortal" call are reached only by a tile that has them.
    uint portalTarget;           // m_198
    /// <summary>PCBase::vfunc_65 (@0x14166ced0): the player is in battle stance.</summary>
    public Func<bool> PlayerInBattle = () => false;
    /// <summary>The RequestMoveEventField send (the live session's); null sends nothing.</summary>
    public Action<Ms2.Net.Wire.IOutPacket> SendMoveEventField;

    /// <summary>
    /// "OnPortal" (:604-623): m_198 = the field. The current field (WorldService::GetFieldId): notice 0xa3
    /// (s_err_timeevent_samefield); a field outside the current field's continent group (FUN_141b60b40, :2348: either field
    /// unknown is outside too): notice 0xa4 (s_err_timeevent_same_continent); else the yes / no box 0xa8
    /// (s_worldmap_timeevent_move) with the tag "onPortal".
    /// </summary>
    void OnPortal(object[] args)
    {
        if (args.Length < 1) return;
        portalTarget = UInt(args, 0);
        if (FieldId == portalTarget) { Notice(0xa3); return; }
        if (!SameContinentGroup(FieldId, (int)portalTarget)) { Notice(0xa4); return; }
        ShowBox(MessageBoxQueue.Create(1, MessageBoxData.Common(0xa8), this, "onPortal"));
    }

    /// <summary>FUN_141b60b40 (:2348): both fields known and Constants::AreSameGroup of their continents.</summary>
    bool SameContinentGroup(int from, int to) =>
        Table.FindField((uint)from) is { } a && Table.FindField((uint)to) is { } b && AreSameGroup(a.Continent, b.Continent);

    /// <summary>
    /// MoveByPortal (@0x141b5afe0, :1510): no player or a dead one: nothing. In battle: notice 0xa2 (s_err_timeevent_battle);
    /// a field of map type 3: notice 0x51; the current field: 0xa3. Else the world map closes (CloseDialog 0x4e42) and
    /// RequestMoveEventField goes out with the field.
    /// </summary>
    void MoveByPortal(int fieldId)
    {
        if (!HasPlayer() || PlayerDead()) return;
        if (PlayerInBattle()) { Notice(0xa2); return; }
        if (FieldMapType3(fieldId)) { Notice(0x51); return; }
        if (FieldId == fieldId) { Notice(0xa3); return; }
        Close();
        SendMoveEventField?.Invoke(new Ms2.Net.Packets.RequestMoveEventField(fieldId));
    }

    /// <summary>vfunc_79's inbound MoveEventField (:413-419): mode 0 shows notice 0xa1 (s_err_timeevent_move_field), mode 1
    /// notice 0xa4 (s_err_timeevent_same_continent); any other mode nothing. False when nothing is shown.</summary>
    public bool OnMoveEventField(byte mode)
    {
        if (mode == 0) { Notice(0xa1); return true; }
        if (mode == 1) { Notice(0xa4); return true; }
        return false;
    }

    /// <summary>
    /// TakeTaxi (@0x141b5a550, :1369): no player, a dead player, or state 0x25 / 0x2a: nothing. No station near: notice 0x89;
    /// a field of map type 3: 0x51; the current field: 0x8a; mesos less than the fare: 0x34. Then the dialog closes; a
    /// rider rides off (RideOffActionTaxi) and the taxi comes after the dismount; otherwise, if the player can enter state
    /// 0x25, it turns to the station and enters it with the field.
    /// </summary>
    void TakeTaxi(int fieldId)
    {
        if (!HasPlayer() || PlayerDead()) return;
        int st = PlayerStateId();
        if (st == StateTaxiCall || st == StateCashCall) return;
        if (!StationNear()) { Notice(0x89); return; }
        if (FieldMapType3(fieldId)) { Notice(0x51); return; }
        if (field == fieldId) { Notice(0x8a); return; }
        long fare = Taxi.GetTaxiFare(field, fieldId, (short)PlayerLevel);
        if (Mesos() - fare < 0) { Notice(0x34); return; }
        Close();                                                    // CloseDialog(0x4e42)
        if (PlayerRiding()) { RideOffForTaxi(fieldId); return; }
        if (!CanEnterState(StateTaxiCall)) return;
        TurnForTaxiCall?.Invoke(TaxiStationAction.CallRotation(StationRotations(), PlayerRotation()));   // :1410-1421
        StartTaxiCall?.Invoke(fieldId);
    }

    // ---- the air taxi (CheckCashTaxi @0x141b60e90 :2383, FUN_141b614c0 :2444, TakeCashTaxi @0x141b5aa70 :1429) ----
    /// <summary>MyPC::IsInCubeMode.</summary>
    public Func<bool> PlayerInCubeMode = () => false;
    /// <summary>PC::IsVip (pc.cpp:2209).</summary>
    public Func<bool> PlayerVip = () => false;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;

    /// <summary>
    /// The dungeon room dialog (0x4ebd) the world map opens, as <c>Unk_GetUI&lt;UIDungeonRoomDialog&gt;(0x4ebd)</c> then RequestCloseDialog,
    /// the call, OpenDialog. UIWorldMapDialog::vfunc_28 "OnDungeon" (uiworldmapdialog.cpp:586-603): <c>OpenDungeonOrRoom(id)</c>, and the dialog opens only
    /// when that answers true. Null = no dialog (the client's pointer is 0), nothing happens.
    /// </summary>
    public Func<uint, bool> OpenDungeonOrRoomDialog;
    /// <summary>The feature OnDungeon and OnBoss test (IsFeatureEnabled(0x1a), uiworldmapdialog.cpp:564, :588).</summary>
    public const int DungeonRoomFeature = 0x1a;
    /// <summary>
    /// The same open with <c>OpenRoom(id)</c> (its answer is not read, the dialog opens either way): OnMouseClickTile's tile room
    /// (:655-664) and onClickSearchInfoIcon's "dungeon" icon (:685-702).
    /// </summary>
    public Action<uint> OpenRoomDialog;
    /// <summary>CFeatureManager::IsRegionJP.</summary>
    public bool RegionJP;
    /// <summary>CGameRule::IsFreeAirTaxiActive (gamerule.cpp:975): a FreeAirTaxi game event runs.</summary>
    public Func<bool> FreeAirTaxi = () => false;
    /// <summary>g_143ab2a90.FUN_140a5f7b0(tag, 0) (<see cref="CashCall.CountByTag"/>).</summary>
    public Func<int, int> TicketCount = _ => 0;
    /// <summary>CEquipment::GetAbilityRate(0xaa), the air taxi fare's discount.</summary>
    public Func<float> AirTaxiDiscountRate = () => 0f;
    /// <summary>Client::Constants MeratAirTaxiPrice.</summary>
    public Func<long> MeratAirTaxiPrice = () => CashCall.DefaultMeratAirTaxiPrice;
    /// <summary>Client::Constants WarpOpenContinent (Values&lt;int&gt;), read by Constants::AreSameGroup.</summary>
    public ICollection<int> WarpOpenContinents = Array.Empty<int>();
    /// <summary>CFieldDataCli::GetShadowContinent != 0 for a continent code (MapContinentTable's shadowContinent).</summary>
    public Func<int, bool> IsShadowContinent = _ => false;
    /// <summary>GetMeratBalance, the merats held (the wallet's sum, else the plain merat count).</summary>
    public Func<long> Merats = () => 0;
    /// <summary>IClientPlatform vfunc_40(price), OnTaxiMeratConfirm's merat check: CClientPlatformBase::vfunc_40
    /// (ms2clientplatformbase.cpp:316), GetMeratBalance() - price &gt;= 0 (the KMS platform does not override it).</summary>
    public Func<long, bool> MeratPlatformCheck;
    bool MeratsCover(long price) => MeratPlatformCheck?.Invoke(price) ?? Merats() - price >= 0;
    /// <summary>TSingleton&lt;CCashCallManager&gt;::FUN_140b030b0(field) (<see cref="CashCall.Start"/>); null does nothing.</summary>
    public Action<int> StartCashCall;

    /// <summary>Constants::AreSameGroup (@0x1402b7750, constantsblocks.cpp:303): the same continent, or both in WarpOpenContinent.</summary>
    internal bool AreSameGroup(int a, int b) => a == b || (WarpOpenContinents.Contains(a) && WarpOpenContinents.Contains(b));

    /// <summary>ScaleValue (@0x140632990): (__int64)(value * rate + 1e-6).</summary>
    static long ScaleValue(long value, float rate) => (long)((double)value * (double)rate + 0.000001);

    /// <summary>
    /// CheckCashTaxi (@0x141b60e90, :2383-2441): m_190 = the field. A dead player: notice 0x91; one that cannot enter StateCashCall
    /// (0x2a): 0x93; in cube mode: 0x92; in state 0x25 or 0x2a: 0x91; the current field (WorldService::GetFieldId): 0x8a; a field
    /// whose &lt;cashCall cashTaxiNotDeparture&gt; is set: 0x8f. The map's field or the target missing from the field table: nothing.
    /// A target with cashTaxiNotDestination: box 0x90 with its name; one with an enterAdminLevel (FUN_140a55d20, fielddatacli.cpp:296,
    /// the release build's debug mode is off): box 0x99d; the two fields' continents not in one group (FUN_141b60b40): 0x8e. Then
    /// the fare box (<see cref="OfferCashTaxi"/>).
    /// </summary>
    void CheckCashTaxi(uint fieldId)
    {
        taxiTarget = fieldId;
        if (PlayerDead()) { Notice(0x91); return; }
        if (!CanEnterState(StateCashCall)) { Notice(0x93); return; }
        if (PlayerInCubeMode()) { Notice(0x92); return; }
        int st = PlayerStateId();
        if (st == StateTaxiCall || st == StateCashCall) { Notice(0x91); return; }
        if (FieldId == taxiTarget) { Notice(0x8a); return; }
        // m_298, WorldService's CFieldDataCli of the current field (never null in the client): a field the table lacks reads as allowed
        if (Table.FindField((uint)FieldId) is { CashTaxiDepartureAllowed: false }) { Notice(0x8f); return; }
        if (Table.FindField((uint)field) is not { } from) return;
        if (Table.FindField(taxiTarget) is not { } to) return;
        if (!to.CashTaxiDestinationAllowed)
        {
            ShowBox(MessageBoxQueue.Create(0, Fill(Model.Tables.Common(0x90) ?? "", MapName(taxiTarget)), null, ""));
            return;
        }
        if (to.EnterAdminLevel > 0) { ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x99d) ?? "", null, "")); return; }
        if (!AreSameGroup(from.Continent, to.Continent)) { Notice(0x8e); return; }
        OfferCashTaxi();
    }

    /// <summary>
    /// FUN_141b614c0 (:2444-2502): a VIP with feature 0x57: the s_taxi_transfer_vip_user box. A field not visited (m_1a0): with fewer
    /// air_taxi_advanced items than <see cref="CashCall.AdvancedTicketsNeeded"/>, with feature 0x83 the merat box (MeratAirTaxiPrice
    /// less the 0xaa discount, OnTaxiMeratConfirm), else the s_err_cash_taxi_need_advanced_ticket box; with enough, the
    /// s_cash_taxi_transfer_advanced box. A visited field: a free air taxi event's box 0x8d, any air_taxi or air_taxi_advanced item's
    /// box 0x8c, else the meso fare box (CTaxiManager::GetAirTaxiFare less the 0xaa discount, the fare kept in the box,
    /// OnTaxiMesoConfirm). The "onCashTaxi" boxes are yes / no (type 1) with this dialog as the listener.
    /// STILL-OPEN: the merat branch's IClientPlatform vfunc_43(2, 0, 1000) before the price.
    /// </summary>
    void OfferCashTaxi()
    {
        string name = MapName(taxiTarget);
        if (PlayerVip() && FeatureEnabled(CashCall.VipAirTaxiFeature))
        {
            ShowBox(MessageBoxQueue.Create(1, Fill(Common("s_taxi_transfer_vip_user"), name), this, "onCashTaxi"));
            return;
        }
        if (!visited.Contains(taxiTarget))
        {
            if (TicketCount(CashCall.AdvancedAirTaxiTag) < CashCall.AdvancedTicketsNeeded(RegionJP))
            {
                if (FeatureEnabled(CashCall.MeratAirTaxiFeature))
                {
                    long price = MeratAirTaxiPrice();
                    if (price != 0) price = ScaleValue(price, 1.0f - AirTaxiDiscountRate());
                    ShowBox(MessageBoxQueue.CreateWithCallback(Fill(Common("s_err_cash_taxi_need_advanced_ticket_merat"), price), 1,
                        OnTaxiMeratConfirm));      // ShowYesNoMessageBox (@0x140d74230): type 1 with the callback
                }
                else ShowBox(MessageBoxQueue.Create(0, Common("s_err_cash_taxi_need_advanced_ticket"), null, ""));
                return;
            }
            ShowBox(MessageBoxQueue.Create(1, Fill(Common("s_cash_taxi_transfer_advanced"), name), this, "onCashTaxi"));
            return;
        }
        if (FreeAirTaxi())
            ShowBox(MessageBoxQueue.Create(1, Fill(Model.Tables.Common(0x8d) ?? "", name), this, "onCashTaxi"));
        else if (TicketCount(CashCall.AirTaxiTag) > 0 || TicketCount(CashCall.AdvancedAirTaxiTag) > 0)
            ShowBox(MessageBoxQueue.Create(1, Fill(Model.Tables.Common(0x8c) ?? "", name), this, "onCashTaxi"));
        else
        {
            long fare = TaxiManager.GetAirTaxiFare((short)PlayerLevel);
            if (fare != 0) fare = ScaleValue(fare, 1.0f - AirTaxiDiscountRate());
            var box = MessageBoxQueue.CreateWithCallback(Fill(Common("s_cash_taxi_transfer_meso"), name, fare), 1, OnTaxiMesoConfirm);
            box.Append(fare);      // FUN_141b62e40: AppendInt64(price)
            ShowBox(box);
        }
    }

    /// <summary>OnTaxiMesoConfirm (@0x141b5ad60, :1451): yes with fewer mesos than the box's fare: notice 0x34; else TakeCashTaxi.</summary>
    bool OnTaxiMesoConfirm(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        long price = data.ArgLong(0, 0);
        if (Mesos() < price) { Notice(0x34); return true; }
        TakeCashTaxi((int)taxiTarget);
        return true;
    }

    /// <summary>OnTaxiMeratConfirm (@0x141b5ae00, :1466): yes: the platform's merat check of MeratAirTaxiPrice, failing: notice 0x35;
    /// else TakeCashTaxi.</summary>
    bool OnTaxiMeratConfirm(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        if (!MeratsCover(MeratAirTaxiPrice())) { Notice(0x35); return true; }
        TakeCashTaxi((int)taxiTarget);
        return true;
    }

    /// <summary>
    /// TakeCashTaxi (@0x141b5aa70, :1429): from a field with pkMode 0 (WorldService's field) to a shadow continent's field with a
    /// pkMode: the yes / no box 0x971 with the field (OnPkFieldTaxiConfirm); else the cash call (CCashCallManager::FUN_140b030b0)
    /// and the dialog closes (vfunc_67), whatever the call did.
    /// </summary>
    void TakeCashTaxi(int fieldId)
    {
        var from = Table.FindField((uint)FieldId);
        var to = Table.FindField((uint)fieldId);
        if (from != null && to != null && IsShadowContinent(to.Continent) && from.PkMode == 0 && to.PkMode != 0)
        {
            var box = MessageBoxQueue.Create(1, Model.Tables.Common(0x971) ?? "", null, "");
            box.Append((uint)fieldId);
            box.Callback = OnPkFieldTaxiConfirm;
            ShowBox(box);          // FUN_140d73c60
            return;
        }
        StartCashCall?.Invoke(fieldId);
        Close();
    }

    /// <summary>OnPkFieldTaxiConfirm (@0x141b5aec0, :1478): yes: the cash call to the box's field, then the dialog closes.</summary>
    bool OnPkFieldTaxiConfirm(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        StartCashCall?.Invoke(data.ArgInt(0, 0));
        Close();
        return true;
    }

    /// <summary>Client::Constants TaxiCallBestDriverLevel (+0x2b28).</summary>
    public int TaxiCallBestDriverLevel = int.MaxValue;

    /// <summary>WorldmapSpecialFunctionNpcID / Frame / Tooltip (the ctor :265, client constants).</summary>
    public List<(int Npc, string Frame, string Tooltip)> SpecialNpcs = new();

    /// <summary>FUN_141b5f540 (:2136): the first special npc standing in the field gives its frame and tooltip.</summary>
    void SpecialNpcMembers(WorldMapTable.Tile t, Dictionary<string, object> o)
    {
        if (Meta == null) return;
        foreach (var (npc, frame, tip) in SpecialNpcs)
            if (Meta.NpcFields.TryGetValue(npc, out var fs) && fs.Contains((int)t.FieldId))
            {
                o["specialFunctionNpc"] = frame;
                o["specialFunctionNpcTooltip"] = Common(tip);
                return;
            }
    }

    /// <summary>UpdateAdditionalInfo (:1029): the radio mode's part of a tile (updateAdditional).</summary>
    void UpdateAdditionalInfo(WorldMapTable.Tile t)
    {
        if (Native != null) { Native.UpdateField(AdditionalObject(t)); return; }
        Host.Invoke("updateAdditional", AdditionalObject(t));
        zoom?.AdjustTile(t.Index);      // makeRank's offset is zoomout's below scale 1 (GitHub issue #177)
    }

    /// <summary>The updateAdditional argument of a tile in the radio mode.</summary>
    public Dictionary<string, object> AdditionalObject(WorldMapTable.Tile t)
    {
        var o = new Dictionary<string, object> { ["index"] = t.Index, ["fieldSN"] = t.FieldId };
        switch (mode)
        {
            case 3:     // FUN_141b60000: a hunting ground within 3 levels
                if (Table.FindField(t.FieldId) is { MapType: 4 or 0xb } f && Math.Abs(f.MapLevel - PlayerLevel) <= 3) o["recommendMap"] = 1;
                break;
            case 2:     // FUN_141b5fb80: the quest lines; GetOrAddAddtionalInfo (worldmapmanager.cpp:839) makes an info for every
                        // tile, so a tile of the world with no line gets empty arrays
                if (world != t.World) break;
                if (Quests != null) Quests.Members(Quests.TileLines(t.FieldId), o);
                else { o["quest"] = Array.Empty<object>(); o["questType"] = Array.Empty<object>(); o["questLevel"] = Array.Empty<object>(); }
                break;
            case 1:     // FUN_141b5faa0 (:2188): the rank and its channel line; GetOrAddAddtionalInfo makes an info (0, channel 0)
                        // for a field the packet did not name
            {
                rankings.TryGetValue(t.FieldId, out var r);
                o["ranking"] = ((uint)r.Ranking).ToString(CultureInfo.InvariantCulture);
                o["rankingChannel"] = ChannelLine(r.Channel);
                break;
            }
            case 4:     // FUN_141b60170 (:2242): a field whose fishing spot suits the player's fishing mastery
                if (Model.Tables.Fishing.Recommended((int)t.FieldId, Model.Player.FishingMastery)) o["recommendMap"] = 1;
                break;
        }
        if (selected == t.FieldId) o["fieldSearchID"] = selected;
        return o;
    }

    /// <summary>UpdateAdditionalInfos (:1010): every tile of the world, once the queue is empty.</summary>
    void UpdateAdditionalInfos()
    {
        if (queue.Count != 0) return;
        foreach (var t in Table.WorldTiles(world)) UpdateAdditionalInfo(t);
    }

    /// <summary>SendRequestWorldmapMode1 (:1840): the radio mode's data.</summary>
    void SendRequestWorldmapMode1()
    {
        if (queue.Count != 0) return;
        switch (mode)
        {
            case 1: SendRequestWorldmap?.Invoke(1, 0, world); break;
            case 2: rankings.Clear(); AddQuestIcons(); UpdateAdditionalInfos(); break;     // ClearAddtionalInfos first
            case 0: case 3: case 4: UpdateAdditionalInfos(); break;
        }
    }

    /// <summary>FUN_141b61ff0 (:2506): the selected field; the old and new tiles are redrawn.</summary>
    void Select(uint key)
    {
        uint old = selected;
        selected = key;
        if (Table.FindTile(old) is { } o) UpdateAdditionalInfo(o);
        if (Table.FindTile(key) is { } n) UpdateAdditionalInfo(n);
    }

    /// <summary>SetFieldSearchInfo (:2359): m_searchInfo.setData(BuildFieldSearch): the field's details, or with "Show" on
    /// its exploration goals (<see cref="MissionSearch"/>). (BuildFieldSearch returns 1 either way, so the client sets an
    /// empty object for a field it does not know; ours sets nothing then.)</summary>
    void SetFieldSearchInfo(uint id, bool mission)
    {
        var o = mission ? MissionSearch(id) : FieldDetails(id);
        if (o != null) SetDetails(o);
    }

    /// <summary>The field chosen before the page was laid out anew is chosen again, with its details when they stood open. The player pressed
    /// nothing: the mission attack's question and a tile's dungeon room, which "OnMouseClickTile" opens, stay out.</summary>
    public void ChooseAgain(uint id, bool details)
    {
        if (details && Table.FindField(id) != null) SetFieldSearchInfo(id, false);
        Select(id);
    }

    /// <summary>What the list beside the map shows.</summary>
    void SetDetails(Dictionary<string, object> o)
    {
        if (Native != null) Native.SetDetails(o);
        else if (Host.Child("m_searchInfo") is { } info) Host.Invoke(info, "setData", o);
    }

    /// <summary>
    /// BuildMissionSearch @0x141b9bf10 (worldmapmanager.cpp:1403): the field's title (s_worldmap_search_map_title with
    /// its name and level), its fishing spot line, and "mission": one {text} per condition of each of the field's field
    /// mission quests (GetQuestIdsByMap, GetQuestConditionTexts: every condition's text, with its count suffix), the
    /// panel's "Exploration Goals" list. Null for a field the table does not know.
    /// </summary>
    public Dictionary<string, object> MissionSearch(uint id)
    {
        if (Table.FindField(id) is not { } f) return null;
        var missions = new List<object>();
        var ids = Missions?.QuestIds((int)id);
        if (ids != null)
            foreach (int quest in ids)
            {
                var record = MissionState?.Get(quest);
                var q = Missions.Quest(quest);
                for (int j = 0; q != null && j < q.Conditions.Length; j++)
                    missions.Add(new Dictionary<string, object> { ["text"] = Missions.ConditionText(quest, j, record) });
            }
        return new Dictionary<string, object>
        {
            ["fieldSN"] = id,
            ["title"] = Fill(Common("s_worldmap_search_map_title"), MapName(id), f.MapLevel),
            ["fishingSpot"] = FishingSpot(id),
            ["mission"] = missions,
        };
    }

    /// <summary>NpcDataTableCli (npcdata/*.xml, NpcDataCli::LoadXml): the npcs the search and the field panel list.</summary>
    public Ms2.Formats.World.NpcTable Npcs;
    /// <summary>DungeonRoomTable: the rooms behind a field's dungeon (portalType 8) portals.</summary>
    public DungeonRoomTable Rooms;
    /// <summary>
    /// CFieldMetaTable::FUN_1406fbb50 for an (npc, field) pair with a time window (FieldMeta.TimedNpcFields): the server
    /// time is inside it (FieldMeta.NpcFieldOpen, which the host gives).
    /// </summary>
    public Func<int, int, bool> NpcFieldOpen = (_, _) => false;

    bool NpcHere(int npc, int field) => Meta == null || !Meta.TimedNpcFields.Contains((npc, field)) || NpcFieldOpen(npc, field);

    /// <summary>
    /// FUN_1401aa6a0 (arcademaindata.cpp:60): "&lt;title&gt; &lt;name&gt;" from the string tables 0x13 (npctitle, the
    /// $npcTitle reserved word) and 2 (npcname), or the name alone when the npc has no title.
    /// </summary>
    string NpcName(int npc)
    {
        var row = Npcs?.Find(npc);
        string name = row?.Name ?? "";
        return string.IsNullOrEmpty(row?.Title) ? name : $"{row.Title} {name}";
    }

    /// <summary>
    /// NpcSearchName (worldmapmanager.cpp:1218): a monster as s_worldmap_search_monster (name, level, race), an npc with a
    /// function title as s_worldmap_search_npc_function (title, name), else the name; in an indoor field (one with a
    /// parent) s_worldmap_search_npc_indoor adds the field's name.
    /// </summary>
    string NpcSearchName(int npc, int fieldId)
    {
        string text;
        var row = Npcs?.Find(npc);
        if (row != null && row.Friendly == 0)
            text = Fill(Common("s_worldmap_search_monster"), NpcName(npc), row.Level, Model.Tables.RaceName(row.Race) ?? "");
        else
        {
            string title = Model.Tables.NpcFunctionName(npc) ?? "";
            text = title.Length > 0 ? Fill(Common("s_worldmap_search_npc_function"), title, NpcName(npc)) : NpcName(npc);
        }
        if (fieldId != 0 && Table.ParentField(fieldId) != null)
            return Fill(Common("s_worldmap_search_npc_indoor"), text, MapName((uint)fieldId));
        return text;
    }

    /// <summary>A dungeon row: "[{0}] {1}" of the group's name (FUN_140e14b70: TranslateEnumDungeonGroup,
    /// translateenum.cpp:50) and the room's (string table 0x14), the raid icon for group 2.</summary>
    Dictionary<string, object> DungeonItem(DungeonRoomData room, uint fieldId) => new()
    {
        ["text"] = Fill("[{0}] {1}", GroupName(room.GroupType), Model.Tables.FieldEnteranceName((int)room.Id) ?? ""),
        ["id"] = fieldId,
        ["icon"] = room.GroupType == 2 ? "dungeon_raid" : "dungeon",
        ["iconData"] = (uint)room.Id,
    };

    static readonly string[] GroupKeys =
    {
        null, "normal", "raid", "chaosRaid", "reverseRaid", "lapenta", "guildRaid", "darkStream", "worldBoss", "item", "vip",
        "event", "fameChallenge", "colosseum", "turka",
    };
    string GroupName(int group) => group > 0 && group < GroupKeys.Length ? Common("s_enum_dungeon_group_" + GroupKeys[group]) : "";

    /// <summary>The npc's list: bosses (class 4, 6), elites (3, 7), else monsters.</summary>
    static List<object> ByClass(int cls, List<object> bosses, List<object> elites, List<object> monsters) =>
        cls is 4 or 6 ? bosses : cls is 3 or 7 ? elites : monsters;

    /// <summary>
    /// BuildFieldDetails (worldmapmanager.cpp:1248): the title (name and level), the dungeons behind the field's portalType 8
    /// portals (by group, then level: WorldMapDungeonLess :1440), the npcs of the field and its connected fields
    /// (FUN_1406fc2f0, those with a search entry; each name once) as monsters, elites, bosses and notable npcs, the
    /// connected maps, the description and the cash taxi flag; a class 4 boss with a guaranteed spawn adds its time. An npc of
    /// kind 0x55 with a CJobConditionTable move field that exists is a shadow gate line.
    /// </summary>
    public Dictionary<string, object> FieldDetails(uint id)
    {
        if (Table.FindField(id) is not { } f) return null;
        var dungeons = new List<object>();
        if (Rooms != null && Meta != null && Meta.PortalType8.TryGetValue((int)id, out var portals))
        {
            var rooms = portals.SelectMany(Rooms.GetRooms).ToList();
            rooms.Sort((a, b) => a.GroupType != b.GroupType ? a.GroupType.CompareTo(b.GroupType) : a.DungeonLevel.CompareTo(b.DungeonLevel));
            foreach (var r in rooms) dungeons.Add(DungeonItem(r, id));
        }
        var monsters = new List<object>(); var bosses = new List<object>(); var elites = new List<object>();
        var npcs = new List<object>(); var gates = new List<object>();
        var connected = Meta?.ConnectedFields((int)id) ?? new List<int> { (int)id };
        var seen = new HashSet<string>();
        foreach (int c in connected)
        {
            if (!Table.Search.ContainsKey((uint)c) || Meta == null || !Meta.FieldNpcs.TryGetValue(c, out var ids)) continue;
            foreach (int npc in ids)
            {
                if (!NpcHere(npc, c)) continue;                         // FUN_1406fb610
                var row = Npcs?.Find(npc);
                if (row == null || NpcName(npc).Length == 0) continue;
                string name = NpcSearchName(npc, c);
                if (!seen.Add(name)) continue;
                if (row.Kind == 0x55)                                   // the shadow gate (:1314): a move field that exists
                {
                    if (ShadowGateMove(row, npc) is var move && move != 0 && Table.FindField(move) != null)
                        gates.Add(new Dictionary<string, object> { ["text"] = ShadowGateLine(move) });
                    continue;
                }
                if (row.Friendly is 1 or 2)
                {
                    if (row.Icon.Length == 0 && row.Kind == 0) continue;
                    npcs.Add(new Dictionary<string, object> { ["text"] = name });
                }
                else if (row.Friendly == 0)
                {
                    // a class 4 boss with a guaranteed spawn: its clock on the server's day, else its month/day (worldmapmanager.cpp:1336-1359)
                    if (row.Class == 4 && SpawnGuarantee(npc) is long when)
                        name += " " + ClientFormat.Format(Common("s_spawnnpc_guarantee"),
                                           SpawnNpcGuarantees.ClockOrDay(when, ServerUnixTime(), (m, d) => ClientFormat.Format(Common("s_common_month_day"), m, d)));
                    ByClass(row.Class, bosses, elites, monsters).Add(new Dictionary<string, object> { ["text"] = name });
                }
            }
        }
        var indoors = new List<object>();
        foreach (int c in connected)
        {
            if (!Table.Search.ContainsKey((uint)c) || c == id) continue;
            indoors.Add(new Dictionary<string, object> { ["text"] = MapName((uint)c) });
        }
        return new Dictionary<string, object>
        {
            ["fieldSN"] = id,
            ["title"] = Fill(Common("s_worldmap_search_map_title"), MapName(id), f.MapLevel),
            ["fishingSpot"] = FishingSpot(id),
            ["mapDesc"] = Model.Tables.MapTileDesc((int)id) ?? "",
            ["dungeon"] = dungeons, ["monster"] = monsters, ["bossMonster"] = bosses, ["eliteMonster"] = elites,
            ["shadowgate"] = gates, ["indoor"] = indoors, ["npc"] = npcs,
            ["cashtaxi"] = !f.IsIndoor && f.CashTaxiDestinationAllowed,
        };
    }

    /// <summary>
    /// BuildNameSearch (worldmapmanager.cpp:955): the text (case-insensitive, FUN_14083fec0) in the search fields' names
    /// (outdoor ones as maps, with the cash taxi icon where one may land; indoor ones as connected maps), in the dungeon
    /// room names behind the portalType 8 portals of fields with a tile, and in the npcs' search names (by m_npcFields'
    /// hash order, each name once; an npc counts in the first field it stands in, which must have a tile or an outdoor
    /// field with one); a class 4 boss with a guaranteed spawn adds its clock. An npc of kind 0x55 with a
    /// CJobConditionTable move field is a shadow gate line (the line's text is searched, :1060).
    /// </summary>
    public Dictionary<string, object> NameSearch(string text)
    {
        bool Has(string s) => s.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        var maps = new List<object>();
        var indoors = new List<object>();
        foreach (var info in Table.Search.Values)
        {
            if (!Has(info.Name)) continue;
            if (info.MappedId != info.FieldId)
                indoors.Add(new Dictionary<string, object> { ["text"] = info.Name, ["id"] = info.MappedId });
            else
            {
                var item = new Dictionary<string, object> { ["text"] = info.Name, ["id"] = info.FieldId, ["iconData"] = info.FieldId };
                if (Table.FindField(info.FieldId) is { } f && !f.IsIndoor && f.CashTaxiDestinationAllowed) item["icon"] = "cashTaxi";
                maps.Add(item);
            }
        }
        var dungeons = new List<object>();
        if (Rooms != null && Meta != null)
            foreach (int field in FieldMeta.AtlMapOrder(Meta.PortalType8.Keys))
            {
                if (Table.FindTile((uint)field) == null) continue;
                foreach (int portal in Meta.PortalType8[field])
                    foreach (var room in Rooms.GetRooms(portal))
                        if (Has(Model.Tables.FieldEnteranceName((int)room.Id) ?? "")) dungeons.Add(DungeonItem(room, (uint)field));
            }
        var monsters = new List<object>(); var bosses = new List<object>(); var elites = new List<object>();
        var npcs = new List<object>(); var gates = new List<object>();
        if (Npcs != null && Meta != null)
        {
            var seen = new HashSet<string>();
            // m_npcFields holds the npcs with npc data (LoadFieldMetaData skips the others)
            foreach (int npc in FieldMeta.AtlMapOrder(Meta.NpcFields.Keys.Where(n => Npcs.Find(n) != null)))
            {
                var fields = Meta.NpcFields[npc];
                if (fields.Count == 0) continue;
                int field = fields[0];
                if (Table.FindField((uint)field) == null) continue;
                var row = Npcs.Find(npc);
                if (!NpcHere(npc, field)) continue;
                if (Table.FindTile((uint)field) == null && (Table.ParentField(field) is not int outdoor || Table.FindTile((uint)outdoor) == null)) continue;
                if (NpcName(npc).Length == 0) continue;
                string name = NpcSearchName(npc, field);
                if (!seen.Add(name)) continue;
                if (row.Kind == 0x55)                                   // the shadow gate (:1060): a move field, no target check
                {
                    if (ShadowGateMove(row, npc) is var move && move != 0 && ShadowGateLine(move) is var label && Has(label))
                        gates.Add(new Dictionary<string, object> { ["text"] = label, ["id"] = (uint)field });
                    continue;
                }
                if (row.Friendly is 1 or 2)
                {
                    if (row.Icon.Length == 0 && row.Kind == 0) continue;
                    if (!Has(name)) continue;
                    npcs.Add(new Dictionary<string, object> { ["text"] = name, ["id"] = (uint)field });
                }
                else if (row.Friendly == 0)
                {
                    if (!Has(name)) continue;
                    if (row.Class is 6 or 7 && Table.ParentField(field) == null) continue;
                    // a class 4 boss with a guaranteed spawn: its clock (worldmapmanager.cpp:1096-1105)
                    if (row.Class == 4 && SpawnGuarantee(npc) is long when)
                        name += " " + ClientFormat.Format(Common("s_spawnnpc_guarantee"), SpawnNpcGuarantees.Clock(when));
                    ByClass(row.Class, bosses, elites, monsters).Add(new Dictionary<string, object> { ["text"] = name, ["id"] = (uint)field });
                }
            }
        }
        var o = new Dictionary<string, object>
        {
            ["map"] = maps, ["dungeon"] = dungeons, ["monster"] = monsters, ["eliteMonster"] = elites, ["bossMonster"] = bosses,
            ["shadowgate"] = gates, ["indoor"] = indoors, ["npc"] = npcs,
        };
        if (maps.Count + dungeons.Count + monsters.Count + elites.Count + bosses.Count + gates.Count + npcs.Count + indoors.Count == 0)
            o["title"] = Common("s_err_worldmap_search_none");
        SetDetails(o);   // FUN_141b60d40 (:2371)
        return o;
    }

    /// <summary>SearchFieldByName (:2287): the platform's text check (IClientPlatform vfunc_37) passes offline.</summary>
    void SearchFieldByName(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        NameSearch(text);
    }

    /// <summary>
    /// SelectFieldByName (:2299): the named field's tile is brought up (another world is switched to); no search entry is
    /// message 0xa6, a field without a tile 0xa7.
    /// </summary>
    void SelectFieldByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        var info = Table.FindSearch(name);
        if (info == null) { MessageBoxQueue.ShowMessageBox(Common("s_err_worldmap_search_nothing_field"), 0, null, "onTopMostLayer"); return; }
        var tile = Table.FindTile(info.MappedId);
        if (tile == null) { MessageBoxQueue.ShowMessageBox(Common("s_err_worldmap_search_invisible_field"), 0, null, "onTopMostLayer"); return; }
        ApplySearchedField();
        selected = info.MappedId;
        searching = true;
        if (tile.TileType == 0)
        {
            if (tile.World != world) { world = tile.World; SendRequestWorldmapMode0(); }
            else
            {
                UpdateAdditionalInfo(tile);
                FocusTile(tile);
            }
        }
        else if (Native != null) { Native.SetSkyFortress(true); skyFortress = true; }
        else if (Host.Child("m_skyFortressMode") is { } sky && Host.Child("m_toggle", sky) is { } toggle)
        {
            Host.Set(toggle, "selected", true);
            skyFortress = true;
        }
    }

    /// <summary>ApplySearchedField (:2270): a pending search's tile is redrawn and centred.</summary>
    void ApplySearchedField()
    {
        if (!searching || Table.FindTile(selected) is not { } tile) return;
        searching = false;
        selected = 0;
        UpdateAdditionalInfo(tile);
        FocusTile(tile);
    }

    /// <summary>setInitalPos (the movie centres the field at its open scale) at whatever scale the map is at now.</summary>
    void FocusTile(WorldMapTable.Tile t)
    {
        if (Native != null) Native.Focus(t.X, t.Y, t.Z, t.Size);
        else if (zoom is { Attached: true }) zoom.Focus(t.X, t.Y, t.Z, t.Size);
        else Host.Invoke("setInitalPos", t.X, t.Y, t.Z, t.Size);
    }

    WorldMapZoomView zoom;
    AsDisplayObject locateButton;

    /// <summary>The map's zoom and pan (null before the first open).</summary>
    public WorldMapZoomView Zoom => zoom;
    /// <summary>A gliding zoom ends at its step at once.</summary>
    public void SettleZoom() { zoom?.Settle(); Native?.SettleZoom(); }

    /// <summary>What a slot shows, written into <paramref name="members"/> (emptied first); false for an empty one.</summary>
    public bool SlotMembers(string name, List<(string, object)> members)
    {
        members.Clear();
        return Model != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Members(members, Model, Model.ItemSlotSources);
    }

    /// <summary>Whether a zoom step glides (the world map zoom animation option); an open map follows at once.</summary>
    public bool ZoomGlide
    {
        get => zoomGlide;
        set { zoomGlide = value; if (zoom != null) zoom.Glide = value; if (Native != null) Native.ZoomGlide = value; }
    }
    bool zoomGlide;

    /// <summary>The view the map is drawn in: holds the text under a layer at its screen scale while a zoom step glides, and
    /// ends the hold (see <see cref="WorldMapZoomView.HoldScale"/>). Read at each open.</summary>
    public Action<AsDisplayObject> ZoomHoldScale { get; set; }
    /// <summary>Ends <see cref="ZoomHoldScale"/>'s hold (see <see cref="WorldMapZoomView.ReleaseScale"/>).</summary>
    public Action ZoomReleaseScale { get; set; }

    /// <summary>
    /// The tile the locate button shows: the one the open state focuses (GetCurrentTile without a search), the field the
    /// map was opened on (its parent for an instanced or child map, GetFieldToShow), else its world's default tile.
    /// </summary>
    public WorldMapTable.Tile LocateTile()
    {
        if (Table == null) return null;
        var tile = Table.FindTile((uint)field);
        if (tile == null && Table.FindField((uint)field) is { } f) tile = Table.DefaultTile(Table.WorldOfField(f.Continent));
        return tile;
    }

    /// <summary>
    /// The locate button (GitHub issue #177): the original zoom-in also brought the player's field into view; with many
    /// scales the wheel keeps the view under the cursor and this button does that. Another world's field switches the
    /// world first (as a search does); the field then comes up where the open state shows it, at the current scale.
    /// </summary>
    public void LocateMe()
    {
        if (IsClosed || Host?.Entity == null || LocateTile() is not { } tile) return;
        searching = false;
        selected = 0;
        if (tile.World != world) { world = tile.World; SendRequestWorldmapMode0(); return; }
        FocusTile(tile);
    }

    /// <summary>The locate button: the map's own-position icon (worldmapicon_mypc) at the map's top right, inside its view.</summary>
    void AddLocateButton()
    {
        locateButton = null;
        if (Host.Entity is not AsContainer e || Host.RT.GetClass("worldmapicon_mypc") is not { } c) return;
        AsObject made = null;
        if (!Host.RT.Guard("construct worldmapicon_mypc", () => made = c.Construct()) || made is not AsSprite b) return;
        b.name = "m_locateButton";
        // under the settings popup (m_setting), which opens over it
        if (Host.Get(e, "m_setting") is AsDisplayObject popup && popup.Parent == e) e.addChildAt(b, e.getChildIndex(popup));
        else e.addChild(b);
        PlaceLocateButton(e, b);
        if (Host.Has(b, "setTooltipBasic")) Host.Invoke(b, "setTooltipBasic", MapName((uint)field));
        Func<object[], object> click = _ => { LocateMe(); return null; };
        b.addEventListener("click", (AsFunction)Host.ToAs(click));
        b.buttonMode = true;
        locateButton = b;
    }

    /// <summary>
    /// The locate button (the own-position icon's pin) at the settings button's size, under the settings bar (m_settingBg;
    /// the bar row is full: the mode tabs end where it starts) and centred on the settings button's column, so it covers
    /// neither the bar's text nor the tabs; without the bar, at the view's top right.
    /// </summary>
    void PlaceLocateButton(AsContainer e, AsSprite b)
    {
        // The icon's first child is its pulsing ring (it grows to about twice the pin): the button is the pin alone.
        if (b.numChildren > 1 && b.getChildAt(0) is AsMovieClip ring) { ring.visible = false; ring.stop(); }
        var to = Host.Get(e, "m_settingBtn") is AsDisplayObject s ? s.GetBounds(e) : new RectD(WorldMapZoom.MaskX + WorldMapZoom.MaskWidth - 36, WorldMapZoom.MaskY + 20, 28, 28);
        var row = Host.Get(e, "m_settingBg") is AsDisplayObject bar ? bar.GetBounds(e) : to;
        double top = row.Y + row.H + LocateGap;
        var own = b.GetBounds(e);
        if (!(own.W > 0) || !(own.H > 0)) return;
        double k = Math.Min(to.W / own.W, to.H / own.H) * LocateSize;
        b.scaleX = k; b.scaleY = k;
        own = b.GetBounds(e);
        b.x += to.X + to.W * 0.5 - (own.X + own.W * 0.5);
        b.y += top - own.Y;
    }

    /// <summary>The locate button's size against the settings button's, and its gap under the settings bar.</summary>
    const double LocateSize = 1.15, LocateGap = 6;

    /// <summary>The locate button (tests).</summary>
    public AsDisplayObject LocateButton => locateButton;

    /// <summary>
    /// The quest log's onOkSetting (uiquestdialog.cpp:443) with the world map open (FUN_141924630): OnDisplaySettingsChanged
    /// with the new display options.
    /// </summary>
    public void DisplaySettingsChanged()
    {
        if (Host?.Entity == null || IsClosed) return;
        OnDisplaySettingsChanged();
    }

    /// <summary>An open map draws its quest icons by the imported display options.</summary>
    public override void ReloadAfterImport()
    {
        base.ReloadAfterImport();
        DisplaySettingsChanged();
    }

    /// <summary>OnDisplaySettingsChanged (:1648): the display options again, the icons rebuilt and the world again.</summary>
    void OnDisplaySettingsChanged()
    {
        ReadQuestDisplayOptions();
        dungeonIcons.Clear();       // ClearDungeonInfos
        AddNpcQuestIcons();
        AddDungeonIcons();
        AddQuestIcons();
        BuildWorldTiles();
    }

    /// <summary>
    /// vfunc_13 (:328), Enter: in the focused search box processEnterKey runs the search; else the box takes the focus.
    /// True = taken.
    /// </summary>
    public bool EnterKey()
    {
        if (Host?.Entity == null || IsClosed) return false;
        if (Native != null)
        {
            if (!Native.SearchFocused) { if (!missionMode) Native.FocusSearch(true); return true; }
            Native.FocusSearch(false);
            SearchFieldByName(Native.SearchText);
            return true;
        }
        if (Host.Child("m_fieldSearch") is not { } input) return true;
        if (Rt.ToBoolean(Host.Get(input, "focused")))
        {
            if (Rt.ToBoolean(Host.Invoke(input, "processEnterKey")))
            {
                Host.Set(input, "focused", false);
                SearchFieldByName(Rt.ToString(Host.Get(input, "text")));
            }
        }
        else Host.Set(input, "focused", true);
        return true;
    }

    static int Int(object[] a, int i) => i < a.Length ? Rt.ToInt32(a[i]) : 0;
    static uint UInt(object[] a, int i) => i < a.Length ? Rt.ToUint32(a[i]) : 0;
    static bool Bool(object[] a, int i) => i < a.Length && Rt.ToBoolean(a[i]);
    static string Str(object[] a, int i) => i < a.Length ? Rt.ToString(a[i]) : "";

    /// <summary>vfunc_28 (:482).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Table == null) return false;
        switch (name.ToLowerInvariant())
        {
            case "onclose": Close(); return true;
            case "onradiobtn": mode = Int(args, 0); SendRequestWorldmapMode1(); return true;
            case "onchangeworld": world = Int(args, 0); SendRequestWorldmapMode0(); return true;
            case "onselected": SearchFieldByName(Str(args, 0)); return true;
            case "onsetting":
                DisplayProperQuest = Bool(args, 0);
                DisplayProperDungeon = Bool(args, 1);
                OnDisplaySettingsChanged();
                return true;
            case "onmouseclicktile":
            {
                uint key = UInt(args, 0);
                SetFieldSearchInfo(key, Bool(args, 1));
                Select(key);
                SetSearchText("");
                // uiworldmapdialog.cpp:654-656: mission attack confirmation prompt when m_214 is set and the tile has an active mission-attack quest
                if (missionAttack && IsMissionAttackField(key))
                    ShowBox(MessageBoxQueue.Create(1, Fill(Common("s_worldmap_mission_attack_msg"), MapName(key)), this, "missionAttack"));
                // :659-664: a tile with a dungeon room (MapTile +0x70, the tile's "dungeon" attribute) opens the room dialog on it
                if (Table.FindTile(key) is { Dungeon: not 0 } roomTile) OpenRoomDialog?.Invoke(roomTile.Dungeon);
                // STILL-OPEN: Ctrl's /MoveField chat command (:665-671)
                return true;
            }
            case "onclicksearchinfo":
            {
                uint key = UInt(args, 0);
                Select(key);
                SelectFieldByName(MapName(key));
                return true;
            }
            case "oncllckfieldmission":
                SetFieldSearchInfo(UInt(args, 0), Bool(args, 1));
                missionMode = Bool(args, 1);
                return true;
            case "onclickskyfortressmode": skyFortress = Bool(args, 0); return true;
            case "onclickmissionrewardprev":
                if (args.Length > 0 && MissionRewards?.GetPrevRound(Int(args, 0)) is int prev and not 0) UpdateFieldMissionRound(prev);
                return true;
            case "onclickmissionrewardnext":
                if (args.Length > 0 && MissionRewards?.GetNextRound(Int(args, 0)) is int next and not 0) UpdateFieldMissionRound(next);
                return true;
            case "ontaxi": OnTaxi(args); return true;
            case "oncashtaxi":         // :548-555: nothing while m_214 (the mission attack) is set
                if (!missionAttack && args.Length > 0 && HasPlayer()) CheckCashTaxi(UInt(args, 0));
                return true;
            case "onclicksearchinfoicon":
            {
                // :686-704: the kind, then the id. "dungeon" opens the dungeon room dialog (0x4ebd) on the room, with no player test;
                // "cashTaxi" checks the air taxi (no m_214 test on this path)
                if (args.Length < 2) return true;
                string kind = Str(args, 0);
                if (kind.Contains("dungeon", StringComparison.Ordinal)) { OpenRoomDialog?.Invoke(UInt(args, 1)); return true; }
                if (!HasPlayer()) return true;
                if (kind.Contains("cashTaxi", StringComparison.Ordinal)) CheckCashTaxi(UInt(args, 1));
                return true;
            }
            case "ondungeon":
                // :586-603: behind feature 0x1a; the id is a dungeon or a room id (OpenDungeonOrRoom)
                if (FeatureEnabled(DungeonRoomFeature) && args.Length > 0) OpenDungeonOrRoomDialog?.Invoke(UInt(args, 0));
                return true;
            case "onboss":
                if (args.Length > 0) OnBoss(UInt(args, 0));
                return true;
            case "onportal": OnPortal(args); return true;
            // UIWorldMapDialog::SendQuest (@0x141b5cbc0, uiworldmapdialog.cpp:706-709, :1783-1792): SendOp::Quest mode 0x1a
            case "onclickmissionreward":
                SendFieldMissionReward();
                return true;
        }
        return false;
    }

    /// <summary>
    /// CQuestManager::CanEnterSkyFortress (@0x1416d09d0, questmanager_2.cpp:1723-1745) and SendQuestMode15 (@0x1416d0c90,
    /// :1766-1785): checks content shutdown 0x53 (notice 0x2f7), Sky Fortress require quest (s_sky_fortress_warn_quest),
    /// same-field / non-sky-fortress-and-not-returnable (s_sky_fortress_warn_field), active mission-attack quest on target,
    /// and daily refresh limit (s_sky_fortress_warn_attack); on pass, increments refresh count and sends Quest mode 0xf.
    /// </summary>
    public static bool TrySendMissionAttack(int targetFieldId, int currentFieldId, bool shutdown53, bool requireQuestRewarded,
        string requireQuestName, bool canLeaveCurrentField, bool hasMissionAttackQuest, int refreshCount, int maxAttackCount,
        Func<int, string> commonById, Func<string, string> commonByKey, Action<string> systemNotice, Action incrementRefresh,
        Action<Ms2.Net.Wire.IOutPacket> send)
    {
        if (shutdown53)
        {
            systemNotice?.Invoke(commonById?.Invoke(0x2f7) ?? "");
            return false;
        }
        if (!requireQuestRewarded)
        {
            systemNotice?.Invoke(ClientFormat.Format(commonByKey?.Invoke("s_sky_fortress_warn_quest") ?? "", requireQuestName ?? ""));
            return false;
        }
        if (currentFieldId == targetFieldId || (currentFieldId != 62000000 && !canLeaveCurrentField))
        {
            systemNotice?.Invoke(commonByKey?.Invoke("s_sky_fortress_warn_field") ?? "");
            return false;
        }
        if (!hasMissionAttackQuest) return false;
        if (refreshCount >= maxAttackCount)
        {
            systemNotice?.Invoke(commonByKey?.Invoke("s_sky_fortress_warn_attack") ?? "");
            return false;
        }
        incrementRefresh?.Invoke();
        send?.Invoke(new QuestMissionAttackRequest(targetFieldId));
        return true;
    }
}
