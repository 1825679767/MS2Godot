namespace Ms2.Ui;

/// <summary>
/// The status events the client's UIStatusEventDispatcher sends its listeners (UIStatusEventDispatcher::NotifyStatusChanged,
/// uistatuseventlistener.cpp:257; listener slot vfunc_oa0_3 + the event number). A HUD controller redraws its part on these.
/// </summary>
public enum StatusEvent
{
    Hp = 0,         // stat 4 current / total
    Sp = 1,         // stat 7
    Ep = 2,         // stat 10 (stamina)
    Exp = 3,        // the exp counter (ServerEnter / ExpUp) against the next-level exp of nextexp.xml
    Job = 4,        // sub job code + job name (string table 6)
    Name = 5,
    Level = 6,
    Guild = 7,
    Meso = 8,       // the meso counter shown in the upper HUD
    State = 9,
    Unknown10 = 10,
    Merat = 11,     // the merat balance
    Riding = 0xc,   // the own ride on (1) or off (0): MyPC::vfunc_120 / vfunc_121 (mypc.cpp:3317, :3365), listener vfunc_oa0_20
    RedMerat = 13,  // the red merat balance (OnMeretUse's NotifyStatusChanged(0xd), scenestategame.cpp:7089)
    SkillTier = 0xe,        // the own skill tier levels changed (CSkillTierOptionManager::Update in PC::Update, pc.cpp:4469-4473)
    TokenMoney = 0x14,      // NotifyChangedTokenMoney (OnCurrencyToken, scenestategame.cpp:7114)
    AdventureLevel = 0x11,  // Prestige kind 2 for the player (listener vfunc_oa0_30)
    AdventureExp = 0x12,    // Prestige kind 1 (vfunc_oa0_31)
}

/// <summary>The local player's numbers the HUD movies read (the client keeps these in PC stats and a few globals).</summary>
public sealed class PlayerState
{
    public string Name = "";
    /// <summary>The equipped title, shown before the name (GetPlayerNameWithTitles); empty = none.</summary>
    public string Title = "";
    public int Level = 1;
    /// <summary>The sub job code (PC::GetSubJob), the id in string/&lt;lang&gt;/jobname.xml (e.g. 100 Knight).</summary>
    public int SubJob;
    /// <summary>The job group (PC::GetJobGroupId, pc.cpp:1269: the job's jobGroupID in table/job.xml, 1 Beginner, 10 Knight
    /// ... 110).</summary>
    public int JobGroup;
    /// <summary>The job group of a sub job, as the job tables pair them (KMS table/job.xml jobGroupID with subJob1/subJob2, GMS2
    /// table/jobgroup.xml jobCode with subJobCode): 10 is the beginner's (group 1), else the group × 10 and group × 10 + 1 (100/101
    /// Knight ... 1100/1101 Soul Binder). Live the user block carries both (JobCode, Job); the offline HUD has the sub job only.</summary>
    public static int JobGroupOfSubJob(int subJob) => subJob < 100 ? 1 : subJob / 100 * 10;
    /// <summary>PC::GetGender: 0 male, 1 female (the user block's gender).</summary>
    public int Gender;
    public long HpCur, HpMax, SpCur, SpMax, EpCur, EpMax;
    /// <summary>The exp counter in this level (DAT_143ab28a0) and the rest exp bonus pool (DAT_143ab28a8).</summary>
    public long Exp, RestExp;
    public long Mesos, Merats;
    /// <summary>PC::GetMastery(1): the fishing mastery (the user block's mastery list, index 1).</summary>
    public uint FishingMastery;
    /// <summary>The merat wallet by kind, 0 cash, 1 free, 2 market, 3 event (g_143ab2a78, set by FUN_1409304d0 from the
    /// ServerEnter wallet, scenestategame.cpp:2104), and the red merat balance (SetRedMeratBalance).</summary>
    public long[] MeratWallet = new long[4];
    public long RedMerat;
    /// <summary>The token currencies by currency id (4 honor, 5 karma, 6 lu, 7 habi, 0xc reverse coin, 0xd mentor, 0xe
    /// mentee, 0xf star point, 0x10 meso market token): DAT_143ab28b0..28f0, from ServerEnter and OnCurrencyToken
    /// (scenestategame.cpp:2093, :7103).</summary>
    public readonly Dictionary<int, long> Tokens = new();
    /// <summary>IsStarPointEventActive (meratmarketbasketinfo.cpp:2574): the star shop game event names a known npc.</summary>
    public bool StarPointEvent;
    /// <summary>The player's adventure level (PC vfunc_141: the user block's m_530, then Prestige kind 2).</summary>
    public int AdventureLevel;
    /// <summary>The adventure data that outlives a field change (the client's globals DAT_143ab2958..3318): a live HUD
    /// binds the session's (LiveSession.Adventure), so a new HUD after a field move sees what the earlier one saw.</summary>
    public AdventureData Adventure = new();
    /// <summary>The worn lapenshards (MyPC's table, <see cref="LapenshardData"/>); a live HUD binds the session's.</summary>
    public LapenshardData Lapenshards = new();
    /// <summary>The exp in this level (DAT_143ab2958).</summary>
    public long AdventureExp { get => Adventure.Exp; set => Adventure.Exp = value; }
    /// <summary>The exp shown for the level above the filled level (DAT_143ab2968).</summary>
    public long AdventureNextExp { get => Adventure.NextExp; set => Adventure.NextExp = value; }
    /// <summary>The level at or below which a level shows full (DAT_143ab2960).</summary>
    public int AdventureFilledLevel { get => Adventure.FilledLevel; set => Adventure.FilledLevel = value; }
    /// <summary>The claimed adventure level rewards (DAT_143ab3308).</summary>
    public SortedSet<uint> AdventureClaimed => Adventure.Claimed;
    /// <summary>The adventure missions by id (DAT_143ab3318): the progress count and the claimed flag.</summary>
    public SortedDictionary<uint, (uint Progress, bool Complete)> AdventureMissions => Adventure.Missions;
    public int Channel;
    public bool Battle, Riding;
    /// <summary>The own mount's row while <see cref="Riding"/> (MyPC GetRidee()->GetData()); null otherwise.</summary>
    public RideeRow Ridee;
    public string NameWithTitle => string.IsNullOrEmpty(Title) ? Name : Title + " " + Name;
}

/// <summary>Field context of the HUD (minimap and upper HUD).</summary>
public sealed class FieldState
{
    /// <summary>The map id (mapxblock / minimap image name, e.g. 02000001).</summary>
    public int MapId;
    /// <summary>The map's xblock name (mapxblock/&lt;name&gt;.xml).</summary>
    public string XBlock = "";
    /// <summary>The map's display name (string table mapname).</summary>
    public string Name = "";
    /// <summary>The name of the house the map belongs to (<see cref="AddressTable.FieldHouseName"/>); empty when there is none.</summary>
    public string HouseName = "";
    /// <summary>The map's CFieldDataCli m_nMapLevel; null when the map has no field data (CFieldDataCli::Find fails).</summary>
    public int? MapLevel;
    public int Channel = 1;
    public int[] Channels = { 1 };
}

/// <summary>
/// The MS2DataModel surface: what the client's UI controllers read from game state when they push data into the movies.
/// One instance per session; the game side (network, field) fills it and raises <see cref="Changed"/> the way the
/// client's packet handlers call UIStatusEventDispatcher.
/// </summary>
public sealed class UiModel
{
    public readonly PlayerState Player;
    public readonly FieldState Field = new();
    /// <summary>The tables the model reads. Fixed for a model made per window; a session layer's model (message box, tooltip)
    /// takes the new language's tables at our language switch (<see cref="UseTables"/>).</summary>
    public GameTables Tables { get; private set; }

    /// <summary>Ours (the client applies a language change at the next start): the model reads <paramref name="tables"/>
    /// from now on. Main thread.</summary>
    public void UseTables(GameTables tables) => Tables = tables ?? GameTables.Empty;
    /// <summary>CKeyTable: the keys and their bound actions (key captions on the quick slots).</summary>
    public KeyTable Keys { get => keys ??= KeyTable.CreateEmpty(); set => keys = value; }
    KeyTable keys;     // made on the first read: most models are given their own table
    /// <summary>The server's KeyTable packet state (Ms2.Net): the bindings applied to <see cref="Keys"/> and the quick slot pages
    /// with the current page. Null = none received.</summary>
    public Ms2.Net.Packets.ServerKeyTable ServerKeys;
    /// <summary>The own skill system's skill sets (CSkillSystem m_lstSkillSets / m_spSkillSet): a mount's skillSetID while it
    /// is ridden.</summary>
    public Skills.SkillSetList SkillSets = new();
    /// <summary>The own PC's Mushking Royale skins (a global session's), which stand in for two items on the quick slots.</summary>
    public Skills.SurvivalSkins SurvivalSkins = new();
    /// <summary>The own PC's CSkillTierOptionManager (PC m_spSkillTier1110): the skill levels its item tier options give.</summary>
    public readonly Skills.SkillTierOptionManager SkillTiers = new();
    /// <summary>MyPC::GetLapenshardSkillLevel of the own player (mypc.cpp:4335); 0 for a skill no worn lapenshard gives.</summary>
    public Func<uint, ushort> LapenshardSkillLevel = _ => 0;
    /// <summary>PC::GetNormalAttackSkillId of the own player now (<see cref="Skills.SlotWorld.NormalAttackSkill"/>); 0 before the first.</summary>
    public int NormalAttackSkill;
    /// <summary>The client's feature switches (CFeatureManager::IsFeatureEnabled id) the HUD code tests.</summary>
    public readonly HashSet<int> Features = new() { Feature.SearchTooltip, Feature.InputMode, Feature.GamePad };
    /// <summary>The server clock the upper HUD shows (GetServerTime); null = local time. A live HUD sets
    /// <see cref="ServerClock"/> of the server's Unix time.</summary>
    public Func<DateTime> ServerTime;

    /// <summary>CMsTime(GetServerTime()) as UIUpperHudDialog::UpdateClock reads it (uiupperhuddialog.cpp:694): the server's
    /// Unix time in the zone the server gave (<see cref="Ms2.Net.MsTime.LocalTm"/>), not the PC's zone; local time while
    /// there is no server (null).</summary>
    public static Func<DateTime> ServerClock(Func<long?> serverUnixTime) =>
        () => serverUnixTime() is long t ? Ms2.Net.MsTime.LocalTm(t) : DateTime.Now;
    /// <summary>A label the host shows when the values are not from a live character (fixture data); null = live.</summary>
    public string FixtureLabel;
    /// <summary>GetBlockManager(): the session's account blocks (CBlockManager); null = nothing blocked.</summary>
    public Func<BlockBook> BlockManager = () => null;
    /// <summary><see cref="BlockManager"/>'s book now.</summary>
    public BlockBook Blocks => BlockManager();
    /// <summary>UISwfEntityManager m_258: the key of the top-most dialog (FUN_1422d4dd0). A dialog's open (UIDialog,
    /// uidialog.cpp:583) and a movie's "OnTopMostLayer" callback (gfxmovieheadupdisplay.cpp:100) set it; FUN_1422d4e20
    /// compares a dialog's key with it.</summary>
    public string TopLayer;

    readonly List<int> openDialogs = new();   // s_openDialogs (DAT_143af2258, uidialog.cpp:59): the head is the last element

    /// <summary>s_openDialogs.GetHead() (invenslot.cpp:1961): the type of the dialog opened or raised last among those that
    /// register (UIDialog m_164), 0 for an empty list.</summary>
    public int OpenDialogHead => openDialogs.Count == 0 ? 0 : openDialogs[^1];

    internal void ListOpenDialog(int type) => openDialogs.Add(type);
    /// <summary>A dialog that is behind every other one from its open (<see cref="UiController.ListedLast"/>).</summary>
    internal void ListOpenDialogLast(int type) => openDialogs.Insert(0, type);

    /// <summary>CAtlList::Find searches from the head: the head-most entry of the type moves to the head (MoveToHead).</summary>
    internal void RaiseOpenDialog(int type)
    {
        int at = openDialogs.LastIndexOf(type);
        if (at < 0) return;
        openDialogs.RemoveAt(at);
        openDialogs.Add(type);
    }

    internal void UnlistOpenDialog(int type)
    {
        int at = openDialogs.LastIndexOf(type);
        if (at >= 0) openDialogs.RemoveAt(at);
    }

    Action<StatusEvent> changed;
    /// <summary>The model whose local player this one shares (see the constructor); null = its own.</summary>
    readonly UiModel localPlayerOf;

    /// <summary>The status events (UIStatusEventDispatcher's listeners). A model made over another's local player also gets
    /// that model's events: the client has one dispatcher, so a dialog that reads the local player (the minimap's riding
    /// event, uiminimapentity.cpp:1695-1698) hears the same changes the HUD does. A listener removed here is removed there.</summary>
    public event Action<StatusEvent> Changed
    {
        add { changed += value; if (localPlayerOf != null) localPlayerOf.Changed += value; }
        remove { changed -= value; if (localPlayerOf != null) localPlayerOf.Changed -= value; }
    }

    /// <param name="tables">The tables the movies read.</param>
    /// <param name="localPlayerOf">The model whose local player this one stands for (the client keeps one local player behind
    /// WorldService::GetLocalPlayer, whichever dialog asks): the same player numbers, the same "a local player exists"
    /// answer and that model's status events, all read live. Null = a state of its own with no local player.</param>
    public UiModel(GameTables tables, UiModel localPlayerOf = null)
    {
        Tables = tables ?? GameTables.Empty;
        this.localPlayerOf = localPlayerOf;
        Player = localPlayerOf?.Player ?? new();
    }

    public void Notify(StatusEvent e) => Notify(e, 0);

    long? statusDelta;
    /// <summary>The amount the status event being delivered carries (NotifyStatusChanged(0xb, nDelta), scenestategame.cpp:7050:
    /// the merat change; NotifyChangedTokenMoney's amount at +0x28): 0 for an event without one. Valid inside a listener.</summary>
    public long StatusDelta => statusDelta ?? localPlayerOf?.StatusDelta ?? 0;

    /// <summary>NotifyStatusChanged(e, delta): the listeners hear the event with <see cref="StatusDelta"/> set to <paramref name="delta"/>.</summary>
    public void Notify(StatusEvent e, long delta)
    {
        long? was = statusDelta;
        statusDelta = delta;
        try { changed?.Invoke(e); }
        finally { statusDelta = was; }
    }
    public DateTime Now => ServerTime?.Invoke() ?? DateTime.Now;

    /// <summary>Shared streamer-mode switch inherited by child models so every HUD surface reads one source of truth.</summary>
    public Func<bool> StreamerMode;
    public bool IsStreamerMode => StreamerMode?.Invoke() ?? localPlayerOf?.IsStreamerMode ?? false;
    StreamerNames streamerNames = new();
    /// <summary>The player labels of streamer mode, one set for a model and its child models. A scene gives its models the same set,
    /// so a player has the same label in every window.</summary>
    public StreamerNames StreamerNames { get => localPlayerOf?.StreamerNames ?? streamerNames; set => streamerNames = value ?? new(); }
    /// <summary>The text to draw for a player's name in a line, notice or box: the name, or with streamer mode on their label.</summary>
    public string ShownName(string name) => StreamerNames.Label(name, HasLocalPlayer && name == Player.Name, IsStreamerMode);
    /// <summary>The own character's name to draw ($MyPCName and the other own-name words): null without a character.</summary>
    public string ShownSelfName => HasLocalPlayer && Player.Name is { } own ? ShownName(own) : null;
    /// <summary>The text to draw for a club's or group chat's name in a line, notice or box: the name, or with streamer mode on its label.</summary>
    public string ShownGroup(string name) => StreamerNames.GroupLabel(name, IsStreamerMode);
    /// <summary>The text to draw for a guild's name in a line, notice or box: the name, or with streamer mode on the neutral word.</summary>
    public string ShownGuild(string name) => StreamerNames.GuildLabel(name, IsStreamerMode);

    /// <summary>Opt-in magnetic edge snapping for dragged dialogs (default off, bypassed while holding Alt).</summary>
    public Func<bool> WindowEdgeSnap;
    public bool IsWindowEdgeSnap => WindowEdgeSnap?.Invoke() ?? localPlayerOf?.IsWindowEdgeSnap ?? false;

    /// <summary>Window open/close animation speed choice (Classic / Snappy / Instant; Classic default).</summary>
    public Func<Ms2.Formats.Options.WindowAnimationMode> WindowAnimation;
    public Ms2.Formats.Options.WindowAnimationMode EffectiveWindowAnimation =>
        WindowAnimation?.Invoke() ?? localPlayerOf?.EffectiveWindowAnimation ?? Ms2.Formats.Options.WindowAnimationMode.Classic;

    /// <summary>Lines per mouse wheel notch in UI lists/scrollbars/text (1 = Classic retail default; &gt; 1 also enables faster held scrollbar arrows).</summary>
    public Func<int> UiScrollSpeed;
    public int EffectiveUiScrollSpeed =>
        UiScrollSpeed?.Invoke() ?? localPlayerOf?.EffectiveUiScrollSpeed ?? Ms2.Formats.Options.UiScrollOptions.DefaultStep;

    /// <summary>Populates <paramref name="dst"/> with open draggable sibling dialog bounds (stage units) for edge snapping.</summary>
    public Action<UiController, List<DialogRect>> CollectSiblingDialogs;

    /// <summary>Optional bottom HUD height in stage units used as an additional magnetic snap edge when snapping is on.</summary>
    public Func<float> BottomHudMargin;

    internal void GatherSiblingDialogs(UiController self, List<DialogRect> dst)
    {
        dst.Clear();
        (CollectSiblingDialogs ?? localPlayerOf?.CollectSiblingDialogs)?.Invoke(self, dst);
    }

    internal float EffectiveBottomHudMargin() => BottomHudMargin?.Invoke() ?? localPlayerOf?.EffectiveBottomHudMargin() ?? 0f;
    /// <summary>
    /// CFeatureManager::IsFeatureEnabled (featuremanager.cpp:845): 0 is off, 1 is on, any other id is its name's level
    /// within the server type's (<see cref="FeatureEnabledByName"/>, names by <see cref="FeatureTable"/>). A host without
    /// the feature table uses <see cref="Features"/>.
    /// </summary>
    public bool IsFeatureEnabled(int id) => FeatureEnabledByName == null ? Features.Contains(id)
        : id == 1 || (id > 1 && id <= FeatureTable.Names.Length && FeatureEnabledByName(FeatureTable.Names[id - 1]));
    /// <summary>The global client's feature 0x128, "MeratMarketClosing": merets are no longer sold. The Korean client has no such id (its table
    /// ends at 0x117, <see cref="FeatureTable"/>), so it is asked by name; its data leaves the name off.</summary>
    public bool MeratMarketClosing => FeatureEnabledByName?.Invoke("MeratMarketClosing") == true;
    /// <summary>Feature 0xc4, "MainMenuText" (featuremanager.cpp:522): the game menu's top entries carry their caption
    /// (uigamemenudialog.cpp:1636-1664). Level 1 in KMS data, 99 in GMS2 data (icons only there).</summary>
    public const int MainMenuTextFeature = 0xc4;
    /// <summary>Our "Show button labels" option: null = what the data set does (<see cref="MainMenuTextFeature"/>),
    /// else captions forced on or off. Null delegate = the data set's.</summary>
    public Func<bool?> MenuButtonLabels;

    /// <summary>CContentShutdown::Get(content): the server's switched-off contents (<see cref="ContentShutdownState"/>); null: none.</summary>
    public Func<int, bool> ContentShutdown;
    public bool IsContentShutdown(int content) => ContentShutdown?.Invoke(content) == true;
    /// <summary>Whether the game menu's top entries show their caption: the option when set, else feature 0xc4.</summary>
    public bool MenuLabelsShown() => MenuButtonLabels?.Invoke() ?? IsFeatureEnabled(MainMenuTextFeature);
    /// <summary>
    /// CFeatureManager by name (table/feature.xml level within the server type's level): what the movies' Common class is
    /// told (<see cref="FeatureTable.EnabledString"/>). Null: the host has no feature table and the movies see none on.
    /// </summary>
    public Func<string, bool> FeatureEnabledByName;

    /// <summary>UIObject::vfunc_45's "externalWeb" (uiobject.cpp:128): the address a movie's text link asks the external
    /// browser to open (FUN_1418fe1c0, offscreenwebbrowser.cpp:76). Null = no browser here.</summary>
    public Action<string> OpenExternalWeb;

    /// <summary>UIObject::vfunc_45's "webPage" (uiobject.cpp:118): FindWebBrowser(0x4e6a)->Navigate(url, true).</summary>
    public Action<string> OpenWebPage;

    /// <summary>UIObject::vfunc_45's "worldmap" (uiobject.cpp:131-137): UIWorldMapDialog (0x4e42) SetPendingField(id) and
    /// the open. Null = no world map here.</summary>
    public Action<int> OpenWorldMapAtField;

    /// <summary>UIObject::vfunc_45's "quest" (uiobject.cpp:138-148): UIQuestDialog::HasAvailable(id), asked before the focus.
    /// Null = no quest log here (GetDialog&lt;UIQuestDialog&gt;(0x4e3e) gave none).</summary>
    public Func<int, bool> QuestLinkAvailable;

    /// <summary>UIObject::vfunc_45's "quest" (uiobject.cpp:138-148): UIQuestDialog::FocusQuest(id) and the open. Null = no
    /// quest log here.</summary>
    public Action<int> OpenQuestLogAtQuest;

    /// <summary>UIObject::vfunc_45's "itemdictionary" / "npcdictionary" (uiobject.cpp:149-168): UIGameDictionaryDialog (0x4f0b)
    /// OpenTabWithSearch(tab, search, 1). Null = no dictionary here.</summary>
    public Action<int, string> OpenDictionaryTabWithSearch;

    /// <summary>FindNpcData(id)'s CNpcData::GetFriendly (npcdata.cpp:1449), the "npcdictionary" tab: 1 the friendly npcs, 2
    /// the others. Null = no npc row, the link does nothing.</summary>
    public Func<int, int?> NpcFriendly;

    /// <summary>UIObject::vfunc_45's "dungeon" (uiobject.cpp:175-183): UIDungeonRoomDialog (0x4ebd) OpenRoom(id) and the open.
    /// Null = no dungeon room window here.</summary>
    public Action<int> OpenDungeonRoom;

    /// <summary>UIObject::vfunc_45's "petCollectGroup" (uiobject.cpp:169-174): the open UIPetSystemDialog (0x4f38)
    /// OpenCollectTab(id); a closed pet window does nothing. Null = no pet window here.</summary>
    public Action<int> OpenPetCollectGroup;

    /// <summary>ShowSystemNotice(text, 1, 1) of a common string key: the "quest" link's unknown quest notice
    /// (s_quest_dialog_unknown_quest, uiobject.cpp:143). Null = no notice host.</summary>
    public Action<string> ShowCommonNotice;

    /// <summary>The item slot bindings by name (CreateItemInfoSlot's Unk_NotifyContext::RegisterBinding), which every
    /// movie of the model reads through <see cref="UiController.GetBinding"/>.</summary>
    public readonly Dictionary<string, Items.ItemInfoSlot> ItemSlots = new();

    /// <summary>A slot of <see cref="ItemSlots"/> unregistered by <see cref="UnregisterItemSlot"/>: each loaded movie's setters
    /// bound to the name are called with null (BindData::ClearBinding).</summary>
    public event Action<string> ItemSlotUnregistered;

    /// <summary>
    /// DestroyItemInfoSlot (itemcustomizecontroller_2.cpp:200) -> Unk_NotifyContext::UnregisterBinding (notifycontext.cpp:190):
    /// the slot leaves the binding table and BindData::ClearBinding (:83) first calls the binding's setter with null, so the
    /// movie's slot drops its item (a slot the movie then gives "setData" "" stays empty). False when no slot has the name.
    /// </summary>
    public bool UnregisterItemSlot(string name)
    {
        if (name == null || !ItemSlots.Remove(name)) return false;
        ItemSlotUnregistered?.Invoke(name);
        return true;
    }
    /// <summary>
    /// Unk_NotifyContext::UnregisterBinding (notifycontext.cpp:190) of a name a controller's own GetBinding answers (a page's bag,
    /// a pet bag, a gem slot): the setters bound to the name are called with null and leave the table, as
    /// <see cref="UnregisterItemSlot"/> does for a slot of <see cref="ItemSlots"/>. A name in <see cref="ItemSlots"/> goes too.
    /// </summary>
    public void UnregisterBinding(string name)
    {
        if (name == null) return;
        ItemSlots.Remove(name);
        ItemSlotUnregistered?.Invoke(name);
    }

    /// <summary>Host look-ups and overrides for item slot badges and state (<see cref="Items.ItemSlot.Sources"/>).</summary>
    public Items.ItemSlot.Sources ItemSlotSources;
    /// <summary>WorldService::GetLocalPlayer is set: a field with the player's character. A model over another's local
    /// player reads (and sets) that model's answer, as the client asks WorldService at each use.</summary>
    public bool HasLocalPlayer
    {
        get => localPlayerOf?.HasLocalPlayer ?? hasLocalPlayer;
        set { if (localPlayerOf != null) localPlayerOf.HasLocalPlayer = value; else hasLocalPlayer = value; }
    }
    bool hasLocalPlayer;
    /// <summary>WorldService::GetLocalPlayer as a record (the MyPC's equipment and gender): what an item tooltip with no
    /// owner (an item with no object id) reads for its set block. Null = no local player.</summary>
    public Func<Ms2.Net.Packets.PcInfo> LocalPlayer;
    /// <summary>CItemBreakManager::CanBreakItem (@0x140531270) for an item tooltip's break ingredients; null = none can.</summary>
    public Func<Items.Item, bool> CanBreakItem;
    /// <summary>The local player for a skill's tooltip beside an item (ASTooltip's owner pc, FUN_1409e1b80); null = no skill side.</summary>
    public Func<Skills.SkillTooltipPlayer> SkillTooltipPlayer;
    /// <summary>CQuestManager::GetQuestItemLinks (questmanager_2.cpp:1304) for an item tooltip's quest line: the quests the
    /// item starts or advances (Kind 0) or is equipped for (Kind 1), with the link State (0 can start, 1 in progress,
    /// 2 complete). Null = no links.</summary>
    public Func<Items.Item, IReadOnlyList<Items.QuestItemLink>> QuestItemLinks;
    /// <summary>CQuestManager::IsItemUsedByQuest (questmanager_2.cpp:1217): a quest links the item (GetQuestItemLinks is not empty).</summary>
    public bool IsItemUsedByQuest(Items.Item item) => item != null && QuestItemLinks?.Invoke(item) is { Count: > 0 };
    /// <summary>Whether a quest can link the item id at all, asked before an Item is built for it (IsItemUsedByQuest's cheap pre-check);
    /// null = unknown, which answers true.</summary>
    public Func<int, bool> ItemIdInQuests;
    public bool MayBeUsedByQuest(int itemId) => ItemIdInQuests?.Invoke(itemId) ?? true;
    /// <summary>The quest table an item tooltip's quest line names its quests from (GetQuestName, GetQuestData).</summary>
    public Ms2.Quest.QuestTable Quests { get => quests ??= QuestSource?.Invoke(); set => quests = value; }
    Ms2.Quest.QuestTable quests;
    /// <summary>Gives <see cref="Quests"/> at its first use when nothing has set it: a quest book's tooltip can be the first reader.</summary>
    public Func<Ms2.Quest.QuestTable> QuestSource;
    /// <summary>DAT_143ab291c, the own housing grade (<see cref="HousingState.Grade"/>) an install item's guide lines read;
    /// null reads 0.</summary>
    public Func<int> HousingGrade;
    /// <summary>CGameRule::FUN_14047bc50 (<see cref="SaleHousings.SalePrice"/>): an install item's housing price after the
    /// SaleHousing events (filter, money type, price) for its tooltip; null keeps the price.</summary>
    public Func<int, int, long, long> HousingSalePrice;
    /// <summary>FUN_141901d20 (<see cref="Hud.CubePaletteContext.OwnedCount"/>): a maid's owned count (item id, uid, UGC uid)
    /// an install item's tooltip price reads; null reads 0.</summary>
    public Func<int, long, long, int> CubeOwnedCount;
    /// <summary>FUN_141901f70 (<see cref="Hud.CubePaletteContext.StockAndPlacedCount"/>): the stock's count (item id, uid, UGC
    /// uid), with the placed ones while building, of a bag item's guide text; null reads 0.</summary>
    public Func<int, long, long, int> CubeStockCount;
    /// <summary>The housing state for a bag item's guide text: in an owner's house (<see cref="HousingState.InOwnersHouse"/>) the
    /// owner's grade and missing trophies count. Null: never in one.</summary>
    public Func<HousingState> Housing;
    /// <summary>DAT_143ab2964 and DAT_143ab2970: the level and adventure level a billboard needs (0: none), for its guide text.</summary>
    public Func<(int Level, int AdventureLevel)> SpammerMinLevels;
    /// <summary>PC::IsVip of the local player, for the color of an item's VIP limit row; null: not one.</summary>
    public Func<bool> IsVip;
    /// <summary>WeddingManager::IsInProgress, for the color of an item's wedding limit row; null: no wedding.</summary>
    public Func<bool> IsWeddingInProgress;
    /// <summary>The own account id a designed item or a written score is checked against (FUN_1406a5a50); null reads 0.</summary>
    public Func<long> OwnAccountId;
    /// <summary>CUserMaidManager and CManufactureManager: the own maids and what they make, for a maid item's tooltip.</summary>
    public Func<MaidBook> Maids;
    /// <summary>CUgcManager::FUN_1418859f0: the local file of a blueprint design's image by its url, null or "" while it is being
    /// downloaded (the call asks for it). Null hook: never there.</summary>
    public Func<string, string> UgcBlueprintImage;
    /// <summary>CUIService: an item break dialog (0x4e8d, 0x4e8e) is open, for the hints of an equipment item; null: none.</summary>
    public Func<int, bool> IsItemBreakDialogOpen;
    /// <summary>CAchieveManager::IsGradeCleared (<see cref="AchieveBook.IsGradeCleared"/>) for an install item's trophy
    /// line; null clears nothing.</summary>
    public Func<int, int, bool> IsAchieveGradeCleared;
    /// <summary>GetRequireAchieveText(id, grade, "") (<see cref="AchieveTexts.RequireText"/>) for that line; null gives "".</summary>
    public Func<int, int, string> RequireAchieveText;
    /// <summary>CAchieve::GetValue(grade): when a trophy grade was reached (0: not yet) and the server time beside it, for a
    /// market product that asks for a trophy; null: none is reached.</summary>
    public Func<int, int, (long Time, long Now)> AchieveTime;
    /// <summary>CUIService::FUN_141adcb40: the key that compares a one-handed weapon with the other hand is held; null: never.</summary>
    public Func<bool> CompareOtherHand;
    /// <summary>The client constant UgcMarketNewMusicScoreItemID (+0x8ff0, default 35100001, constantsblocks.cpp:1142): the item
    /// a music product is made of; null reads the default.</summary>
    public Func<int> MusicScoreItem;
    public int MusicScoreItemId => MusicScoreItem?.Invoke() ?? 35100001;

    /// <summary>The align widgets (UIAlignWidgetManager) of the movies sharing this model; null lays every movie out by
    /// itself.</summary>
    public AlignWidgetManager AlignWidgets;

    // ---- what the controllers compute from the state (the client's helper functions) ----

    /// <summary>CExpTable::GetNextExp(level) (UIExpBar::GetNextLevelExp, uiexpbar.cpp:137).</summary>
    public long NextLevelExp => Tables.NextExp(Player.Level);
}

/// <summary>Feature ids the HUD controllers test (CFeatureManager::IsFeatureEnabled).</summary>
public static class Feature
{
    /// <summary>0x2f: the search button's dictionary tooltip (uiupperhuddialog.cpp:270).</summary>
    public const int SearchTooltip = 0x2f;
    /// <summary>0xaf: keyboard / mouse input mode buttons (uiupperhuddialog.cpp:280).</summary>
    public const int InputMode = 0xaf;
    /// <summary>0xb5: game pad buttons (uiupperhuddialog.cpp:292).</summary>
    public const int GamePad = 0xb5;
    /// <summary>0xc9: the client version text (uiupperhuddialog.cpp:300).</summary>
    public const int VersionText = 0xc9;
    /// <summary>0x3d: merats (UIUpperHudDialog vfunc_46 hides m_marat without it, uiupperhuddialog.cpp:462; vfunc_oa0_14).</summary>
    public const int Merat = 0x3d;
    /// <summary>0x95 "FameContents": the faction quests, whose category the quest journal then has.</summary>
    public const int FameContents = 0x95;
    /// <summary>The token pocket's currencies (UIUpperHudDialog FUN_1413586c0, uiupperhuddialog.cpp:845): 0x11 honor,
    /// 0x2e karma, 0xc habi, 0x76 reverse coin, 0x91 mentor and mentee, 0xf3 meso market token.</summary>
    public const int PvPRankingDuelMode = 0x11, ItemSocketSystem = 0x2e, HabiToken = 0xc, ReverseRaid01 = 0x76,
        Mentoring = 0x91, MesoMarketToken = 0xf3;
    /// <summary>0x43: red merats (CFeatureManager::FUN_14036d650, featuremanager.cpp).</summary>
    public const int RedMerat = 0x43;
    /// <summary>0xba: the merat spend line that follows the merat use chat lines (OnMeret, scenestategame.cpp:7044).</summary>
    public const int MeratMessage = 0xba;
    /// <summary>0xbd: the adventure level bar's layer is hidden and shown with the field's (CUIService FUN_141adb4c0,
    /// uiservice.cpp:1818).</summary>
    public const int AdventureLevel = 0xbd;
    /// <summary>0x2d: the character abilities (FUN_1401e0800, characterability.cpp).</summary>
    public const int CharacterAbility = 0x2d;
    /// <summary>0xb: the fishing book's data, the Fishing packets (CSceneStateGame handler of opcode 0xC4).</summary>
    public const int Fishing = 0xb;
}
