using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;

namespace Ms2Godot.World;

/// <summary>
/// Talking to an npc in the offline sandbox (the client's TalkAction + UITalkManager, with the sandbox answering the server's part).
/// - Who: MyPC::FindTalkableNpc -> WorldService::FindNearestNpc, friendly 2 first, then friendly 1: within TalkableDistance plus
///   the npc's capsule radius, in front of the player (TalkableFrontOnly), nearest first; then TalkAction's check on that npc
///   (<see cref="NpcQuestMarks.HasTalk"/>): a quest for it, a function kind, an npc script, or a started quest's talk. With
///   mouse control a click picks an npc too (<see cref="FindClickTarget"/>, walked to by <see cref="Movement.MouseMove"/>).
/// - The window: uitalkcinematic run by its own ActionScript (<see cref="MovieDialog"/>) with UITalkCinematic's C++ side
///   (<see cref="TalkCinematicController"/>), the movie a plain talk opens (UITalkManager::OnTalkPacket mode 1 -> FUN_141b1ff80,
///   uitalkcinematic.cpp:1456: sub scene 0x6200031).
/// - What (the server's part): the client sends NpcTalk (mode 1); the server answers with the script and page and the button
///   set. The sandbox opens one of the npc's randomPick scripts (picked at random, as the server picks among them), else its
///   &lt;select&gt;, else its first &lt;script&gt;; a page with choices gets button set 9 (SelectableDistractor), a page with more after
///   it 4 (Next), the last 3 (Close). Mode 2 goes to the next page, or for a choice to one of the scripts its goto lists; past
///   the last page (or a choice without a script) the talk ends (mode 0). The server's script conditions are not here.
/// - Quests (the Maple2 server's NpcTalkHandler.HandleTalk / HandleContinue, NpcScriptManager, QuestManager.GetAvailableQuests): the npc's
///   quests are those it starts that the player can start (the client's own check, CQuestManager::vfunc_1 on questdata.xml's
///   require, <see cref="SandboxQuests"/>) and the started ones it completes. With quests the talk has flag 4 and the quest list (Quest mode 1,
///   questmanager_2.cpp:996); with quests and a talk script and a &lt;select&gt;, flag 8 and the select page, whose last page lists
///   the quests then the talk (button set 5). Picking a quest opens its quest script (script/quest/questscript*.xml): 100-199
///   when not started, 200-299 when started, 300-399 when started and this npc completes it; the last page of each gets 6
///   (accept), 8 (progress) or 7 (complete). Accept (Quest mode 2) starts the quest, Complete (Quest mode 4) marks it
///   rewarded (<see cref="SandboxQuests"/>: session records, every condition counted as met, nothing given; the reward panel
///   is display only).
/// - Sounds: npcSoundStart when the talk opens (CNpc::PlayStartSound), each page's voiceID (ShowPage), npcSoundEnd when it ends
///   (UITalkManager::ResetTalk -> CNpc::PlayEndSound), all at the npc.
/// - Live (a <see cref="LiveSession"/>): the server plays its part. The talk key sends NpcTalk mode 1 with the npc's object id
///   (uitalkcinematic.cpp:1432); the server's mode 1 opens the window and mode 2 shows the next page, each with the talk type,
///   script id, page and button set, and the client finds the script itself (UITalkManager::FindTalkScript, :1945: type 8 the
///   npc's select talk, 4 the quest script of the first quest Quest mode 1 listed, 2 or 0x20 the npc's script with that id, 1 its
///   job talk); mode 0 ends it, mode 3 carries the talk rewards. The quest state is the session's quest book (the login list and
///   the quest packets, <see cref="LiveQuestState"/>), and the window's sends go out as NpcTalk 0 / 2 / 7 and Quest 2 / 4 / 0x12.
/// The player stands still while the window is open. Keys (UITalkCinematic::vfunc_13): the action key (Space) is Next, Esc ends
/// the talk, Up / Down move the choice focus.
/// </summary>
public sealed partial class NpcTalk : Node
{
    readonly PackSet packs;
    readonly List<FieldNpcs.Placed> npcs;
    readonly Player player;
    readonly ClientConstants constants;
    readonly LiveSession live;             // null offline
    LiveQuestState liveQuests;             // the live session's quest state, for the client's checks
    QuestRules liveRules;
    FieldNpcs.Placed liveRequested;        // NpcTalk mode 1 sent, the server has not answered yet
    ulong liveRequestedAt;
    FieldNpcs.Placed liveTalkingNpc;
    /// <summary>The server opened a talk with this npc (m_nTalking); every way the talk ends clears it and raises LiveSession.TalkOver.</summary>
    FieldNpcs.Placed liveTalking
    {
        get => liveTalkingNpc;
        set
        {
            bool over = liveTalkingNpc != null && value == null;
            liveTalkingNpc = value;
            if (over) live?.RaiseTalkOver();
        }
    }
    /// <summary>For the headless shop check.</summary>
    internal FieldNpcs.Placed LiveTalkingForCheck { get => liveTalking; set => liveTalking = value; }
    internal bool RequestLiveTalkForCheck(FieldNpcs.Placed npc) => RequestLiveTalk(npc);
#if MS2_TESTHOOKS
    /// <summary>For the live run's talk-dialog step: the select page's choice, as the movie's onselect gives it.</summary>
    internal bool SelectForCheck(int index) => side != null && side.OnCallback("onselect", new object[] { index });
#endif
    GameTables tables;                 // the language's tables, taken once per field
    static System.Collections.Generic.Dictionary<int, int> continentShadows;

    /// <summary>CFieldData::GetShadowContinent (fielddata.cpp:817) for the field <paramref name="mapId"/>: its continent's
    /// shadowContinent, 0 without a row.</summary>
    int ShadowContinentOf(int mapId)
    {
        try
        {
            continentShadows ??= PortalAction.ContinentShadows(packs);
            int code = FieldData.FindById(packs, mapId)?.ContinentCode ?? 0;
            return continentShadows.TryGetValue(code, out int v) ? v : 0;
        }
        catch { return 0; }
    }
    static QuestScriptTable questScripts;
    static SandboxQuests sandboxQuests;
    int flags;                         // the talk type of the server's last mode 1 / 2 (NpcTalkType)
    readonly List<int> talkQuests = new();   // the quests of the talk (QuestPacket.Talk)
    int questId;                       // the quest whose script runs, 0 for an npc script
    int subMode;                       // m_nSubMode: the last mode 3 packet's sub, 0 again once a mode 2 is sent
    UiAssets ui;
    CanvasLayer layer;
    MovieDialog window;
    TalkCinematicController side;
    FieldNpcs.Placed talking;
    /// <summary>The npc a mode 10 packet named (FUN_141b200d0's m_nNpcId): the talk is one without an npc (its window shows the
    /// script's npc, <see cref="specialNpc"/>), but the start sound, the end sound and the page voice are the packet npc's
    /// (<see cref="SpecialNpcTalk.SoundNpc"/>). Null for every other talk.</summary>
    FieldNpcs.Placed packetNpc;
    /// <summary>m_nSpecialNpc: the npc id a talk without an npc shows (<see cref="BeginTalkWithoutNpc"/>), 0 otherwise.</summary>
    int specialNpc;
    /// <summary>The talk's 0x10 flag (SetTalkState(nFlags | 0x10)): a talk without an npc, whatever m_nSpecialNpc is;
    /// FUN_141b213c0 tests both (uitalkcinematic.cpp:1790-1795).</summary>
    bool withoutNpc;
    /// <summary>The open talk without an npc has had its ResetTalk (TalkReset), which raised TalkOver once.</summary>
    bool noNpcTalkOver;
    NpcScriptTable.Script script;      // the server's script and page (m_nParam, m_nPage)
    int page;
    bool wasScripted;
    string playerName = "Player";
    /// <summary>$MyPCName: the live character's name, else the sandbox's.</summary>
    public string PlayerName { get => live?.Me.User?.Name ?? playerName; set => playerName = value; }
    /// <summary>The player's name as drawn in the talk (streamer mode's own label).</summary>
    string ShownPlayerName => StreamerView.ShownOwnName(PlayerName);
    public bool Open => window != null;
    /// <summary>The open talk is one without an npc (<see cref="withoutNpc"/>) and the npc it shows (<see cref="specialNpc"/>).</summary>
    public bool WithoutNpc => withoutNpc;
    public int SpecialNpc => specialNpc;

    /// <summary>The choice texts the talk window last listed (a live run logs them).</summary>
    public IReadOnlyList<string> ShownChoices => side?.ShownChoices ?? System.Array.Empty<string>();
    /// <summary>The page text the talk window shows (a live run logs it).</summary>
    public string ShownText => side?.ShownText ?? "";
    /// <summary>UITalkManager::m_nNpcId / m_nTalking: the npc the talk is with, null when there is no talk.</summary>
    public FieldNpcs.Placed TalkingNpc => talking;
    /// <summary>The npc scripts (LoadNpcTalks), the monologues included.</summary>
    public NpcScriptTable ScriptTable => Scripts(packs);
    /// <summary>A content's text with its object and value words replaced, for this character.</summary>
    public string ResolveText(string text) => Scripts(packs).Resolve(text, ShownPlayerName, player?.Gender);
    /// <summary>CNpc::GetName (@0x141093310) of an npc: a maid's own name, else its name in the tables.</summary>
    public string MaidNameOf(FieldNpcs.Placed npc) =>
        MaidReservedWords.NpcName(npc.MaidUid != 0 ? live?.Maids.Find(npc.MaidUid) : null, Scripts(packs).NpcDisplayName(npc.Row.Id));
    /// <summary>The maid words of a text an npc says (<see cref="MaidReservedWords"/>).</summary>
    public string MaidText(FieldNpcs.Placed npc, string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('$') < 0) return text;
        maidWords ??= MaidReservedWords.Source.Of(tables ??= GameTables.Shared(packs, GameOptions.StringLanguage));
        return MaidReservedWords.Replace(text, npc.MaidUid != 0 ? live?.Maids.Find(npc.MaidUid) : null, MaidNameOf(npc), maidWords,
            live?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }
    MaidReservedWords.Source maidWords;
    /// <summary>CEffectService::PlayVoiceAt: the voice event at a place, and its id for CEffectService's stop (0 when nothing plays).
    /// With "mute all" on nothing plays (CSoundEventEffect::vfunc_3 @0x141776760, soundeventmgr.cpp:460): a voice does not come in when the option goes off.</summary>
    public static int PlayVoiceAt(string voice, Vector3 at) =>
        string.IsNullOrEmpty(voice) || GameOptions.Current.SoundOption.MuteAll ? 0 : FieldAudio.Instance?.PlayEventVoice(voice, at, 0, 1, null) ?? 0;
    /// <summary>The page shown sends a quest packet on next: button set 6 accept (Quest 2), 7 complete (Quest 4), 8 progress (Quest 0x12).</summary>
    public bool OnQuestPage => side != null && side.ButtonSet is 6 or 7 or 8;
    public int Talks;
    /// <summary>The page shown (0 based) and its script id, for the shots.</summary>
    public int Page => page;
    public int ScriptId => script?.Id ?? 0;
    /// <summary>The script's content <paramref name="offset"/> pages from the one shown (0 the shown page, 1 the next), null past either end.</summary>
    public NpcScriptTable.Content ContentAt(int offset) =>
        script != null && page + offset >= 0 && page + offset < script.Contents.Count ? script.Contents[page + offset] : null;
    /// <summary>UITalkManager::GetCurrentPageName (@0x141b20ed0, uitalkcinematic.cpp:1693-1700): the current script page text, or "".</summary>
    public string CurrentPageName => ContentAt(0)?.Text ?? "";
    /// <summary>NpcTalk mode 3 sub 1 (UITalkManager::SetNpcNameTag): the talk npc's name tag text, for its emoticon.</summary>
    public event Action<FieldNpcs.Placed, string> NpcNameTag;
    /// <summary>NpcTalk mode 10 sub 1 (OnTalkPacket, uitalkcinematic.cpp:1054-1062): the npc's balloon line, for its chat
    /// balloon (the npc by the packet's field object id, WorldService::FindNpcById's m_148 key).</summary>
    public event Action<FieldNpcs.Placed, string> SpecialNpcBalloon;
    /// <summary>The talk page was shown (FUN_141b204d0, uitalkcinematic.cpp:1562-1565): the talk npc and m_nSubMode.</summary>
    public event Action<FieldNpcs.Placed, int> TalkPageShown;

    public NpcTalk(PackSet packs, List<FieldNpcs.Placed> npcs, Player player, ClientConstants constants, LiveSession live = null)
    {
        this.packs = packs; this.npcs = npcs; this.player = player; this.constants = constants; this.live = live;
        Name = "NpcTalk";
    }

    /// <summary>The field's talk in the tree (the mouse controller's npc pick reads it).</summary>
    public static NpcTalk Current { get; private set; }

    /// <summary>UIJobChangeDialog::IsHardJob of the open job change dialog (FindJobChangeDialog, cinematiccomponent.cpp:946), set by
    /// the HUD that opens it; false without the dialog.</summary>
    public Func<bool> JobChangeHard = () => false;

    /// <summary>The talk's reward list (UITalkManager's CTalkRewardData, FUN_141082d60); with or without the window.</summary>
    public Ms2.Ui.Hud.TalkCinematicController.TalkReward TalkRewardData => Rewards.Reward;
    /// <summary>The talk manager's rewards: the session's, or this field's own offline.</summary>
    TalkRewardIntake Rewards => live?.TalkRewards ?? (offlineRewards ??= new());
    TalkRewardIntake offlineRewards;
    /// <summary>The talk window's side (UITalkCinematic), for the dialogs that change its script or page while open.</summary>
    public TalkCinematicController Cinematic => side;

    /// <summary>IsDialogOpen(0x4e98), set by the HUD that has the gamble dialog.</summary>
    public Func<bool> GambleDialogOpen = () => false;

    /// <summary>The talk window's GetLowerCutGlobalY (uitalkcinematic.cpp:731): -1 without the window.</summary>
    public int LowerCutGlobalY => side?.GetLowerCutGlobalY() ?? -1;
    /// <summary>The height of the talk window's stage, which that line is on: 0 without the window.</summary>
    public double StageH => window?.Player.StageH ?? 0;
    /// <summary>The talk window's GetIllustGlobalX (uitalkcinematic.cpp:739): -1 without the window.</summary>
    public int IllustGlobalX => side?.GetIllustGlobalX() ?? -1;

    public override void _EnterTree()
    {
        Current = this;
        sizeSource = GetViewport();
        sizeSource.SizeChanged += RelayoutMovies;
        UiScale.Changed += RelayoutMovies;
        MessageBoxLayer.Ensure(this);    // the accept's unrequire-group box (CUIService::CreateAllDialogs has the one layer)
        if (live == null) return;
        live.NpcTalkReceived += OnLiveTalk;
        // a talk without an npc stops talking at its ResetTalk (SendNpcTalkMode0 sets m_nTalking 0 first, :1443), so a dialog that
        // FUN_141adc2c0 closes there and that ends the talk on its close (SendNpcTalkMode0) finds it over
        live.IsTalking = () => liveTalking != null || (withoutNpc && !noNpcTalkOver);
        live.BeginHomeDoctorTalk = BeginHomeDoctorTalk;
        live.BeginScriptTalk = BeginScriptTalk;
        live.TalkWithoutNpc = () => specialNpc > 0 || (flags & 0x10) != 0;   // FUN_141b213c0 (uitalkcinematic.cpp:1789)
        live.TalkSpecialNpc = () => specialNpc;
        live.TalkEnded += OnTalkEndedByUi;
        live.Quests.NpcOffer += OnQuestOffer;
        live.Quests.Started += OnLiveQuestStarted;          // the popup's UIQuestEventListener slots 1 and 3
        live.Quests.ProgressUpdated += OnLiveQuestProgress;
    }

    Viewport sizeSource;            // the viewport whose size_changed relays the talk out, while connected

    /// <summary>The open talk window and quest popup take the window's new size or the new UI scale, as every loaded movie does
    /// (<see cref="MovieDialog.Restore"/>). They are the field scene's movies, which the HUD's own relayout does not walk.</summary>
    void RelayoutMovies()
    {
        var size = ScreenMode.PixelSize(GetWindow());
        if (window != null) MovieDialog.Restore(new[] { window }, size);
        if (popupMovie != null) MovieDialog.Restore(new[] { popupMovie }, size);
    }

    /// <summary>A talk ui's close sent NpcTalk 0 (SendNpcTalkMode0): the talk is over (m_nTalking = 0) and ResetTalk hides the
    /// talk window.</summary>
    void OnTalkEndedByUi() { keepTalkingAfterTeardown = false; liveTalking = null; liveRequested = null; live.TalkNpcId = 0; Teardown(); }

    public override void _ExitTree()
    {
        if (Current == this) Current = null;
        if (sizeSource != null) { sizeSource.SizeChanged -= RelayoutMovies; sizeSource = null; }
        UiScale.Changed -= RelayoutMovies;
        talkVoice?.StopAll();                // a field change: the talk's voice goes with it
        GameTts.SetGameVoiceGate(null);
        talkTts?.Stop();
        talkTts = null;
        liveTalking = null;                  // a field left with the talk open: the talk state goes with it
        if (window != null) { window = null; MovieLayerHost.Layers.LeaveTalk(); }   // a field left with the talk open
        side?.ReleaseHold();                 // the talk's state goes with the field: no hold carries over
        side = null;
        ClosePopupMovie();
        if (live == null) return;
        ReleaseTalkLoaded();                 // the field's talk window is gone: OpenOrQueueDialog lists again (FindTalkCinematic none)
        live.NpcTalkReceived -= OnLiveTalk;
        live.TalkEnded -= OnTalkEndedByUi;
        live.IsTalking = () => false;
        live.TalkWithoutNpc = () => false;
        live.TalkSpecialNpc = () => 0;
        live.Quests.NpcOffer -= OnQuestOffer;
        live.Quests.Started -= OnLiveQuestStarted;
        live.Quests.ProgressUpdated -= OnLiveQuestProgress;
    }
    public NpcTalk() { }

    /// <summary>Builds the npc script table on a worker while the field builds: the first talk check (the talk key's
    /// FindTalkable, the mouse pick) reads it, and its build (every script file and the script strings) takes about half a
    /// second, so it does not run on that frame. A read that fails is built again by that check, as before.</summary>
    public static void PrefetchScripts(PackSet packs) => TextTables.Prefetch(TextTables.NpcScripts, packs);

    /// <summary>FUN_1401aa6a0: the npc's "title name" from the shared script table.</summary>
    internal static string NpcDisplayName(PackSet packs, int npcId) => Scripts(packs).NpcDisplayName(npcId);

    static NpcScriptTable Scripts(PackSet packs) => TextTables.NpcScripts.Get(packs, GameOptions.StringLanguage);

    /// <summary>The client's quest data (QuestDataTable), loaded once per string language.</summary>
    public static QuestTable ClientQuests(PackSet packs) => TextTables.Quests.Get(packs, GameOptions.StringLanguage);

    static QuestScriptTable QuestScripts(PackSet packs) =>
        questScripts ??= new QuestScriptTable(packs, (p, c, k) => FeatureElements.Collect(packs, p, c, k));

    // the records are the character's, kept over a language change; their rules read the language's table
    SandboxQuests Records
    {
        get
        {
            var table = ClientQuests(packs);
            if (sandboxQuests == null) sandboxQuests = new SandboxQuests(table);
            else sandboxQuests.Use(table);
            return sandboxQuests;
        }
    }

    /// <summary>The character's quest records as the client's checks read them: the live session's, else the sandbox's.</summary>
    IQuestContext QuestContext => live != null ? LiveQuests : Records;
    QuestRules Rules => live != null ? (liveRules ??= new QuestRules(ClientQuests(packs), LiveQuests)) : Records.Rules;

    // The level and the job are read at each question: this state lives as long as the field, and a quest's reward can raise the
    // level that the next quest's require reads (the mark of its start npc would stay off until the next field).
    LiveQuestState LiveQuests => liveQuests ??= live.QuestStartState(packs, ClientQuests(packs));

    /// <summary>The record's state: 0 none, 1 started, 2 rewarded.</summary>
    int QuestState(int id) => QuestContext.Get(id)?.State ?? 0;

    /// <summary>
    /// FUN_140746ba0(quest, npc, 0) (questdata.cpp @0x140746ba0) is 0: the character has the quest's record, started (state 1),
    /// the npc completes it (m_2ec), and every condition is met (FUN_1407456d0).
    /// </summary>
    bool CanComplete(int quest, int npc) =>
        QuestContext.Get(quest) is { IsActive: true, Complete: true } && ClientQuests(packs).Quest(quest) is { } d && (npc == 0 || d.CompleteNpc == npc);

    static bool FeatureOn(string name) => string.IsNullOrEmpty(name) || StubHudData.Instance.FeaturesOn.Contains(name);

    /// <summary>FUN_14074b840 (questdata.cpp @0x14074b840): the QuestProgress feature, no conditions, start npc = complete npc.</summary>
    bool AcceptRedirects(int quest) =>
        FeatureOn("QuestProgress") && ClientQuests(packs).Quest(quest) is { } d && d.Conditions.Count == 0 && d.StartNpc == d.CompleteNpc;

    /// <summary>FUN_14074b950 (questdata.cpp @0x14074b950): the QuestProgress feature and one following quest that starts at
    /// this quest's complete npc; that quest, else 0.</summary>
    int CompleteRedirectTo(int quest)
    {
        var t = ClientQuests(packs);
        if (!FeatureOn("QuestProgress") || t.Quest(quest) is not { } d || d.Following.Count != 1) return 0;
        return t.Quest((int)d.Following[0]) is { } next && next.StartNpc == d.CompleteNpc ? (int)d.Following[0] : 0;
    }

    /// <summary>
    /// Maple2's QuestManager.GetAvailableQuests in quest id order (the npc's quests that can start, then the started ones it
    /// completes), with the start check the client's (CQuestManager::vfunc_1, <see cref="QuestRules.CanStart(int, int)"/>):
    /// the Maple2 server reads the require from its own ingest, which lost quest 90000000's job (01, Newbie), so it offers quests the
    /// client then shows as not startable. Only quests with a talk script.
    /// </summary>
    List<int> AvailableQuests(int npc)
    {
        var qs = QuestScripts(packs);
        var r = Records;
        return ClientQuests(packs).Quests.Where(d => (d.StartNpc == npc && r.Rules.CanStart(d.Id, npc) == true)
                                               || (d.CompleteNpc == npc && QuestState(d.Id) == 1))
                                   .Select(d => d.Id).Where(id => qs.ScriptIds(id).Any()).ToList();
    }

    /// <summary>The Maple2 server GetQuestScriptState: the first script of 100-199 for a quest not started, 200-299 for a started one,
    /// 300-399 when this npc completes it.</summary>
    NpcScriptTable.Script QuestScript(int quest, int npc)
    {
        var ids = QuestScripts(packs).ScriptIds(quest).ToList();
        int state = QuestState(quest);
        var (lo, hi) = state == 0 ? (100, 200) : state == 1 ? (200, 300) : (0, 0);
        if (state == 1 && ClientQuests(packs).Quest(quest)?.CompleteNpc == npc) (lo, hi) = (300, 400);
        int id = ids.FirstOrDefault(i => i >= lo && i < hi);
        return id == 0 ? null : QuestScripts(packs).Find(quest, id);
    }

    /// <summary>One of the npc's randomPick scripts (the Maple2 server GetInitialScriptType Script), null when it has none.</summary>
    static NpcScriptTable.Script PickScript(NpcScriptTable.Npc n)
    {
        var picks = n?.Scripts.Where(x => x.Kind == "script" && x.RandomPick).ToList();
        return picks is { Count: > 0 } ? picks[Random.Shared.Next(picks.Count)] : null;
    }

    /// <summary>
    /// FUN_1416e6100(quest, 1) (questuidata.cpp:421) on the sandbox records, with the talk npc: rewarded 0x5dc, completable
    /// 0x5db (FUN_140746ba0), started 0x5da (IsQuestActive), can start 0x5d9 (vfunc_1), else 0x5d8 (s_quest_state_init, an
    /// empty string: "A New Path (/Lv. 10)" in the capture of a character the require keeps out).
    /// </summary>
    int StateString(int quest, int npc)
    {
        if (ClientQuests(packs).Quest(quest) == null) return 0;
        var r = QuestContext;
        if (r.Get(quest)?.IsRewarded == true) return 0x5dc;
        if (CanComplete(quest, npc)) return 0x5db;
        if (r.Get(quest)?.IsActive == true) return 0x5da;
        return Rules.CanStart(quest, npc) == true ? 0x5d9 : 0x5d8;
    }

    static readonly Func<Ms2.Formats.Options.GameOption.Etc> questDisplayOptions = static () => GameOptions.Etc;

    /// <summary>The npcs' quest lists over the client's quest data (QuestDataTable m_430), built once per string language. The
    /// character's quest display options go on here, on the main thread: the table's load may run on a worker and reads no option.</summary>
    public static NpcQuestMarks QuestMarks(PackSet packs)
    {
        var marks = TextTables.QuestMarks.Get(packs, GameOptions.StringLanguage);
        marks.Options = questDisplayOptions;
        return marks;
    }

    /// <summary>
    /// CQuestManager::GetNpcQuestState for the npc on the character's records (the live session's, else the sandbox's): the
    /// mark its overhead emoticon shows (CNpc's RefreshQuestState).
    /// </summary>
    public NpcQuestMarks.Mark QuestMark(int npcId) => QuestMarks(packs).Get(npcId, QuestContext, Rules);

    /// <summary>The npc's quest state for the minimap (CProxyGameObject::GetQuestState with ResolveQuestIcon, the guide and the
    /// tooltip lines, <see cref="NpcQuestMarks.GetMinimap"/>) on the character's records.</summary>
    public NpcQuestMarks.Minimap MinimapQuest(int npcId, int playerLevel, Func<string, string> common) =>
        QuestMarks(packs).GetMinimap(npcId, QuestContext, Rules, playerLevel, common);

    /// <summary>The sandbox: start a quest on its records, its conditions met or not (the emoticon shots).</summary>
    public bool SandboxAccept(int questId, bool conditionsMet) => live == null && Records.Accept(questId, conditionsMet);

    /// <summary>The sandbox: drop a quest's record (the emoticon shots step one quest through its states).</summary>
    public void SandboxForget(int questId) { if (live == null) Records.Forget(questId); }

    /// <summary>The own character's level: the live user's (LevelSource), the stub's offline.</summary>
    int PlayerLevel() => PlayerStats().Level;

    (int Level, int JobGroup) PlayerStats() => TalkPlayerStats.Resolve(live != null, live?.Me.User?.Level, live?.Me.User?.JobCode,
        StubHudData.Instance.Player.Level, StubHudData.Instance.Player.Job);

    /// <summary>The complete talk's reward figures (FUN_140761ba0 ... FUN_140761ea0, FUN_140761c60) from the quest table.</summary>
    TalkCinematicController.QuestReward RewardOf(int quest)
    {
        var t = ClientQuests(packs);
        var d = t.Quest(quest);
        if (d == null) return null;
        var ctx = new QuestRewards.Context(PlayerLevel(), 0);
        var r = new TalkCinematicController.QuestReward
        {
            Exp = t.Rewards.Exp(d, ctx),
            Meso = t.Rewards.Meso(d, ctx),
            Karma = t.Rewards.Karma(d),
            Lu = t.Rewards.Lu(d),
            GuildExp = t.Rewards.GuildExp(d, ctx),
            GuildFund = t.Rewards.GuildFund(d, ctx),
            FamePoint = t.Rewards.FamePoint(d),
            GuildCoin = t.Rewards.GuildCoin(d, ctx),
        };
        foreach (var x in d.Complete.ChoiceRewards) r.ChoiceRewards.Add((x.ItemId, x.Rank, x.Count));
        r.ForEveryone = d.Complete.ForEveryone ?? 0;
        return r;
    }

    /// <summary>TalkAction::vfunc_1's check (actionkeyobject.cpp:1385-1398) on the found npc, on the character's quest records.</summary>
    bool HasTalk(NpcRow r) => QuestMarks(packs).HasTalk(r.Id, r.Kind, Scripts(packs).HasNpcTalks(r.Id), QuestContext, Rules,
        hasQuestTalk ??= (quest, script) => QuestScripts(packs).Find(quest, script) != null);
    Func<int, int, bool> hasQuestTalk;

    /// <summary>UITalkManager's talk interval (<see cref="TalkInterval"/>): one for the run, as the manager is, so a talk ended
    /// by a field move still counts in the next field.</summary>
    static readonly TalkInterval interval = new();
    int? cooldownMs;

    static uint NowMs => unchecked((uint)Time.GetTicksMsec());

    /// <summary>UITalkManager::IsTalkIntervalElapsed: TalkCooldown ms since the last talk ended.</summary>
    public bool TalkIntervalElapsed =>
        interval.Elapsed(NowMs, cooldownMs ??= FieldContents.Constants(packs).Int(TalkInterval.CooldownKey, TalkInterval.DefaultCooldownMs));

    /// <summary>TalkAction::vfunc_1's npc (actionkeyobject.cpp:1366-1390): none before the talk interval has passed
    /// (:1375), else the talkable npc (MyPC::FindTalkableNpc).</summary>
    public FieldNpcs.Placed TalkActionNpc() => TalkIntervalElapsed ? FindTalkable() : null;

    /// <summary>TalkAction m_n18: the npc id of the npc the last poll kept (0 for none), what a mouse pick compares
    /// (CMouseInteractNpc::vfunc_3 reads +0x18).</summary>
    public int TalkActionNpcId { get; private set; }
    FieldNpcs.Placed talkActionNpc;    // m_nNpcId (the object) and m_strName

    /// <summary>TalkAction::vfunc_6 for the action tooltip (<see cref="Ms2.Ui.ActionCaption.Talk"/>), kept while the kept npc
    /// stays the same.</summary>
    public string TalkActionCaption(Ms2.Ui.GameTables t)
    {
        if (TalkActionNpcId == 0 || t == null) return "";
        if (talkCaptionNpc == TalkActionNpcId && talkCaption != null) return talkCaption;
        talkCaptionNpc = TalkActionNpcId;
        return talkCaption = Ms2.Ui.ActionCaption.Talk(t, TalkActionNpcId, talkActionNpc?.Row?.Name ?? "");
    }
    int talkCaptionNpc;
    string talkCaption;

    /// <summary>
    /// TalkAction::vfunc_1 (@0x140957bb0, actionkeyobject.cpp:1366-1405) for the action key's poll: 0 in cube mode, while a
    /// guide event restricts talking (IsRestricted(2)), before the talk interval has passed, or in state 8 / 9 (ladder,
    /// rope); else the kept npc cleared, then the talkable npc (MyPC::FindTalkableNpc: shown, and with a mark, a function,
    /// npc talks or a quest talk) kept, and 1.
    /// </summary>
    public bool PollTalkAction(bool cubeMode, int ownState)
    {
        if (player == null || cubeMode) return false;
        if (Ms2.Ui.Guide.GuideManager.Current?.IsRestricted(Ms2.Ui.Guide.GuideLimit.ActionTalk) == true) return false;
        if (!TalkIntervalElapsed) return false;
        if (ownState is 8 or 9) return false;
        TalkActionNpcId = 0;
        talkActionNpc = null;
        var n = FindTalkable();
        if (n == null) return false;
        TalkActionNpcId = n.Row.Id;
        talkActionNpc = n;
        return true;
    }

    /// <summary>TalkAction::vfunc_2 (@0x140957e80, :1415-1428): the talk with the kept npc (MyPC::FUN_141529a50 by its object
    /// id); the talk start refuses while talking (<see cref="Start"/>).</summary>
    public bool UseTalkAction() =>
        talkActionNpc != null && IsInstanceValid(talkActionNpc.Root) && Start(talkActionNpc);

    /// <summary>
    /// MyPC::FindTalkableNpc (mypc.cpp:2825, @0x141529640): WorldService::FindNearestNpc friendly 2, else friendly 1; then
    /// TalkAction::vfunc_1 (actionkeyobject.cpp:1382-1405) talks to that npc only if it has something to say. The nearest npc
    /// is picked first: one with nothing to say keeps the key from a talkable npc further away, as in the client.
    /// TalkAction refuses a hidden npc (GameObject::FUN_14123c660, m_unk_b0, actionkeyobject.cpp:1385; GameObject::vfunc_23 sets
    /// it with the entity's visible property, here the root's Visible) even when a shown one stands further away.
    /// </summary>
    public FieldNpcs.Placed FindTalkable()
    {
        var n = NearestTalkNpc();
        return n != null && n.Root.Visible && HasTalk(n.Row) ? n : null;
    }

    /// <summary>MyPC::FindTalkableNpc alone, without TalkAction's checks of the npc it gives.</summary>
    FieldNpcs.Placed NearestTalkNpc() => player == null ? null : FindNearestNpc(2) ?? FindNearestNpc(1);

    /// <summary>MyPC::FUN_141529a50(0) (@0x141529a50, mypc.cpp:3013-3025): the talk with <see cref="NearestTalkNpc"/>, which the talk
    /// start may refuse (<see cref="Start"/>: a talk is open or its request is out, the pc's state). It asks neither that the npc
    /// is shown nor that it has something to say; the server closes a talk with nothing to say.</summary>
    public bool StartNearest() => Start(NearestTalkNpc());

    /// <summary>
    /// WorldService::FindNearestNpc(friendly, TalkableDistance, TalkableFrontOnly, 1) (worldservice_1.cpp:6438): the npcs of that
    /// friendly value within the range plus their capsule radius (m_rangeBonus, +0x2d8), not behind the player's facing plane
    /// unless the npc has property tag 8 "dummy_npc" (:6467, npcdata.cpp's tag list), nearest first. It does not look at
    /// visibility.
    /// </summary>
    FieldNpcs.Placed FindNearestNpc(int friendly)
    {
        float range = constants.Float("TalkableDistance", 300);
        bool frontOnly = constants.Float("TalkableFrontOnly", 1) != 0;
        var me = player.GlobalPosition;
        var face = new Vector3(Mathf.Sin(player.Visual.Rotation.Y), 0, Mathf.Cos(player.Visual.Rotation.Y));
        if (live != null) return live.NearestTalkNpc(friendly, me, face, range, frontOnly);
        FieldNpcs.Placed best = null; float bestD = float.MaxValue;
        foreach (var n in npcs) NearerTalkNpc(n, friendly, me, face, range, frontOnly, ref best, ref bestD);
        return best;
    }

    /// <summary>One npc of <see cref="FindNearestNpc"/>'s search: of that friendly value, within the range plus its capsule
    /// radius, not behind the facing plane unless "dummy_npc", and nearer than <paramref name="best"/>.</summary>
    public static void NearerTalkNpc(FieldNpcs.Placed n, int friendly, Vector3 me, Vector3 face, float range, bool frontOnly,
        ref FieldNpcs.Placed best, ref float bestD)
    {
        if (n.Row.Friendly != friendly) return;
        var to = n.Position - me;
        float d = to.Length();
        if (d > range + n.Row.CapsuleRadius) return;
        if (frontOnly && !n.Row.HasTag("dummy_npc") && new Vector3(to.X, 0, to.Z).Dot(face) < 0) return;
        if (d < bestD) { bestD = d; best = n; }
    }

    /// <summary>
    /// CMouseInteractNpc::FindTarget (mouseinteract.cpp:307) for a click ray (Godot space): the first npc, in object id order
    /// (the npc map), that is shown, not an enemy, passes <see cref="NpcMousePick.Picks"/> (its kind, npc talks or shown quest
    /// mark, while a guide event does not restrict talking and the talk interval has passed; or hold nodes, PCBase::vfunc_117,
    /// while the own pc is not in StateHold) and whose sphere the ray passes through. No distance limit: the pick range
    /// (m_pickRange) is the hover cursor's only.
    /// </summary>
    public FieldNpcs.Placed FindClickTarget(Vector3 origin, Vector3 dir)
    {
        if (player == null) return null;
        // mouseinteract.cpp:314-317: no talk pick while a guide event restricts talking or before the talk interval has passed
        bool talkAllowed = Ms2.Ui.Guide.GuideManager.Current?.IsRestricted(Ms2.Ui.Guide.GuideLimit.ActionTalk) != true
            && TalkIntervalElapsed;
        bool holdAllowed = player.State != Player.MoveState.Hold;      // :318-319: no hold pick in state 0x20
        foreach (var n in (live != null ? live.TalkNpcs : npcs).OrderBy(x => x.ObjectId))
        {
            if (!n.Root.Visible || n.Row.Friendly == 0) continue;
            if (!NpcMousePick.Picks(n.Row.Kind, Scripts(packs).HasNpcTalks(n.Row.Id), QuestMark(n.Row.Id).State,
                    live != null && live.NpcHoldable(n.ObjectId), talkAllowed, holdAllowed)) continue;
            float half = n.Row.CapsuleHeight * 0.5f;
            var c = n.Position + new Vector3(0, half, 0);
            if (NpcMousePick.RayHitsSphere(new(origin.X, origin.Y, origin.Z), new(dir.X, dir.Y, dir.Z), new(c.X, c.Y, c.Z), half)) return n;
        }
        return null;
    }

    /// <summary>CMouseController::UpdateHover's activate (unit_140ad1860_mousecontroller.cpp:705-715): when the action key's
    /// current action is the talk (0x14) and its npc id is the clicked npc's (CMouseInteractNpc::vfunc_3, mouseinteract.cpp:
    /// 283-289), the current action runs (CMouseInteract::vfunc_4, ActivateCurrentAction) and true is returned.</summary>
    public bool TalkIfCurrent(FieldNpcs.Placed clicked)
    {
        var fc = FieldContents.Current;
        if (clicked == null || fc == null || fc.CurrentAction != Ms2.Ui.ActionKeyTarget.Talk || TalkActionNpcId != clicked.Row?.Id)
            return false;
        fc.ActivateCurrentAction();
        return true;
    }

    /// <summary>CMouseInteractTalkCancel::vfunc_2's test (mouseinteract.cpp:607-620): the talk's sub scene (0x6200031) shows
    /// and its UITalkCinematic (0x4e40) is loaded.</summary>
    public bool CinematicLoaded => window != null && side != null && side.IsLoaded;

    /// <summary>CMouseInteractTalkCancel::vfunc_4 (mouseinteract.cpp:628-632): UITalkManager::SendNpcTalkMode0.</summary>
    public void SendEnd() => side?.EndTalk();

    /// <summary>The script the server opens a plain talk with (see the class summary).</summary>
    static NpcScriptTable.Script FirstScript(NpcScriptTable.Npc n)
    {
        if (n == null) return null;
        var picks = n.Scripts.Where(x => x.Kind == "script" && x.RandomPick).ToList();
        if (picks.Count > 0) return picks[Random.Shared.Next(picks.Count)];
        return n.Select ?? n.Scripts.FirstOrDefault(x => x.Kind == "script");
    }

    /// <summary>The page as the client builds it (CCinematicContent): the text with its words, the illust, the voice, the choices.</summary>
    TalkCinematicController.TalkContent ContentOf(NpcScriptTable.Script script, int page)
    {
        var st = Scripts(packs);
        var content = TalkCinematicController.TalkContent.Of(script.Contents[page], text => st.Resolve(text, ShownPlayerName, player?.Gender));
        (content.Page, content.Pages) = (page, script.Contents.Count);
        return content;
    }

    /// <summary>
    /// The local player's job-group illust name for a myTalk page ("{job group}_{f|m}", UITalkCinematic::FUN_141b1c720,
    /// uitalkcinematic.cpp:682-688), "" while feature 0x96 or the "display PC illust" option (the status block's byte 6) is off.
    /// </summary>
    string PlayerIllustName()
    {
        if (!GameOptions.FeatureEnabled(0x96) || GameOptions.Current?.StatusOption?.DisplayPcIllust != true) return "";
        int job = live != null ? live.Me.User?.JobCode ?? 0 : StubHudData.Instance.Player.JobCode;     // the job group, as PlayerStateLive reads it
        int gender = live != null ? live.Me.User?.Gender ?? 0 : player?.Gender ?? 0;
        return $"{job}_{(gender == 1 ? "f" : "m")}";
    }

    /// <summary>The Maple2 server NpcScriptManager.GetButton: the page's own set, 9 with choices, 4 with pages after it; on the last page 5
    /// for a select talk, 6 / 8 / 7 for a quest's 100 / 200 / 300 script, else 3.</summary>
    int ButtonsOf(int i) => script.ButtonSet(i, flags, questId);

    /// <summary>A neutral page for an npc whose only talk is its function (a shop, a storage ...), which the sandbox does not open.</summary>
    static NpcScriptTable.Script Neutral() => new() { Kind = "script", Contents = { new NpcScriptTable.Content { Text = "..." } } };

    static readonly NodePath MouseMovePath = "MouseMove";

    public bool Start(FieldNpcs.Placed npc)
    {
        // UITalkManager::FUN_141b1fcf0 (uitalkcinematic.cpp:1403-1410): not while talking (a talk ui open from a talk is a talk too), nor before the talk interval
        if (window != null || npc == null || !TalkIntervalElapsed || (live != null && liveTalking != null)) return false;
        // :1411-1415: only the idle, walk, emotion, emotion idle and ride states of the own pc (TalkGate); the sandbox has no state
        if (live != null && !Ms2.Quest.TalkGate.StateAllows(live.OwnCurStateIdNow)) return false;
        // :1419-1426 the npc's talk ui: its dialog's vfunc_73 may refuse the talk (a notice or a box says why), the shop dialog 0x4e3b is closed
        if (live != null && !live.TalkUi.Start(TalkUiOf(npc))) return false;
        // :1427 CUIService::FUN_141adc170: the message box queue is dropped and every shown box closes (FUN_14151f460(1));
        // :1430-1431 a mouse controller with a mode is reset to idle (its running move ends).
        Ms2.Ui.Hud.MessageBoxQueue.Clear(1);
        // :1432 FUN_141b218b0: the mirror npc (kind 0x23) needs a worn cap whose model allows a transform, else a notice refuses the talk
        if (live != null && CapCheckRefuses(npc)) return false;
        if (player != null && IsInstanceValid(player)) player.GetParent()?.GetNodeOrNull<Movement.MouseMove>(MouseMovePath)?.ResetToIdle();
        if (live != null) return RequestLiveTalk(npc);
        var n = Scripts(packs).Find(npc.Row.Id);
        // Maple2's HandleTalk: the quests (flag 4), the talk script (flag 2), and with more than one of them and a select, flag 8
        talkQuests.Clear();
        talkQuests.AddRange(AvailableQuests(npc.Row.Id));
        var pick = PickScript(n);
        flags = 0; questId = 0;
        if (talkQuests.Count > 0) flags |= 4;
        if (pick != null) flags |= 2;
        if (talkQuests.Count > 0 && pick != null && n?.Select != null) flags |= 8;
        if ((flags & 8) != 0) script = n.Select;
        else if ((flags & 4) != 0)
        {
            flags = 4;
            questId = talkQuests[0];
            script = QuestScript(questId, npc.Row.Id);
        }
        else script = FirstScript(n);
        if (script == null || script.Contents.Count == 0) { script = Neutral(); questId = 0; }
        page = 0;
        OpenWindow(npc, ButtonsOf(0), (flags & 4) != 0 ? talkQuests : Enumerable.Empty<int>());
        return true;
    }

    /// <summary>
    /// UITalkManager::FUN_141b218b0 (uitalkcinematic.cpp:1879-1910) for the own player: <see cref="Ms2.Ui.Hud.TalkCapCheck"/> of the
    /// npc's kind, the worn cap (PC::FUN_141655e10(6)) and the worn transparency gem's slot 0 flag (PCGemEquip::IsSlotHidden). A refusal
    /// shows its common string as a system notice (FUN_141275260(id, 1, 1)) and returns true.
    /// </summary>
    bool CapCheckRefuses(FieldNpcs.Placed npc)
    {
        if (npc.Row.Kind != Ms2.Ui.Hud.TalkCapCheck.MirrorKind) return false;
        var t = GameTables.Shared(packs, GameOptions.StringLanguage);
        long now = live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var cap = Ms2.Ui.Items.WornEquipment.Of(live.Me.ToPcInfo(now), t.Items)?.TopUsable((int)Ms2.Net.Packets.EquipSlot.CP, it => Ms2.Ui.Items.ItemLevels.Usable(it, now));
        bool hidden = Ms2.Ui.Hud.GemEquip.IsSlotHidden(live.Me.Gems, 0);
        int id = Ms2.Ui.Hud.TalkCapCheck.Notice(npc.Row.Kind, cap, t.ItemModels, hidden);
        if (id == 0) return false;
        if (Ms2.Formats.Text.CommonStringIds.Key(id) is { } key && t.Common(key) is { Length: > 0 } text) live.SystemNoticeSink?.Invoke(text);
        return true;
    }

    /// <summary>
    /// The window on <see cref="script"/>'s <see cref="page"/> (FUN_141b1ff80: SetSubScene 0x6200031, the npc's start sound), with the
    /// button set and the quest list (Quest mode 1 before the talk) the server gave.
    /// </summary>
    void OpenWindow(FieldNpcs.Placed npc, int buttonSet, IEnumerable<int> quests)
    {
        talking = npc;
        noNpcTalkOver = false;
        // a talk without an npc shows m_nSpecialNpc's data (GetTalkNpcId, uitalkcinematic.cpp:1786-1790)
        var row = npc?.Row ?? FieldContents.Npcs(packs).Find(specialNpc) ?? new NpcRow { Id = specialNpc };
        ui ??= new UiAssets(packs);
        tables ??= GameTables.Shared(packs, GameOptions.StringLanguage);
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the talk window runs interpreted");
        var size = (Vector2)ScreenMode.PixelSize(GetWindow());
        side = new TalkCinematicController
        {
            Rewards = Rewards,
            TalkMaid = () => npc is { MaidUid: not 0 } ? live?.Maids.Find(npc.MaidUid) : null,
            TalkNpcIsMaid = () => npc is { MaidUid: not 0 },
            MaidName = () => MaidNameOf(npc),
            MaidWords = npc == null ? null : text => MaidText(npc, text),
            SingleClickChoices = () => Settings.TalkSingleClick,
            FastTalk = () => Settings.TalkFast,
            TextPercent = () => Settings.TextSize,
            Talking = true,
            TalkNpcId = row.Id,
            Content = ContentOf(script, page),
            ButtonSet = buttonSet,
            ScriptId = script.Id,
            Page = page,
            Flags = flags,
            AutoPressSeconds = FieldContents.Constants(packs).UInt("AutoPressActionKeyDuration", 500) / 1000.0,
            PickTalkChoices = () => Scripts(packs).Find(row.Id)?.Select?.Contents.FirstOrDefault()?.Distractors.Select(d => MaidText(npc, ResolveText(d.Text ?? ""))).ToList(),
            QuestOf = q => ClientQuests(packs).Quest(q) is { } d ? new(ClientQuests(packs).QuestName(q), d.Level, NpcQuestMarks.Suffix(d)) : null,
            QuestStateString = q => StateString(q, row.Id),
            IsQuestActive = q => QuestState(q) == 1,
            IsQuestRewarded = q => QuestState(q) == 2,
            QuestRewardOf = RewardOf,
            AcceptRedirects = AcceptRedirects,
            CompleteRedirectTo = CompleteRedirectTo,
            HasSummonPortal = q => ClientQuests(packs).Quest(q)?.SummonPortalField is > 0,
            HasUnrequireGroup = q => ClientQuests(packs).Quest(q)?.Require.UnrequireGroup.Length > 0,
            NpcName = id => Scripts(packs).NpcDisplayName(id),
            NpcIllust = id => id == row.Id ? row.Illust ?? "" : "",
            FileExists = ImageExists,
            PlayerName = () => ShownPlayerName ?? "",
            PlayerIllustName = PlayerIllustName,
            ClientSize = () => MovieDialog.ClientSize(GetWindow(), window),
            ClientLeft = () => window?.ClientLeft ?? 0,
            ReduceFlashing = () => Settings.ReduceFlashing,
        };
        // made before the sends below are wired, so a press stops the page's voice before the answer's page can start one; a
        // DELIBERATE DEPARTURE from uitalkcinematic.cpp, which never stops a page's voice (TalkVoice)
        talkVoice = new TalkVoice(side, StartTalkVoice, StopTalkVoice);
        Func<bool> voicePlaying = () => talkVoice is { Count: > 0 };
        GameTts.SetGameVoiceGate(voicePlaying);
        talkTts = GameTts.BindTalk(side, voicePlaying);
        side.QuestIds.AddRange(quests);
        if (live != null)
        {
            // the client's sends; Quest 2 / 4 carry the talk npc's object id (UITalkManager::GetNpcId is the npc's object id, 0
            // in a talk without an npc). Without an npc (FUN_141b213c0) the talk is the client's own: SendNpcTalkMode2 turns the
            // page (FUN_141b215b0(0), :1668-1670) and SendNpcTalkMode0 sends nothing (:1445)
            int obj = npc?.ObjectId ?? 0;
            if (npc == null)
            {
                side.SendNext += _ => NextPageWithoutNpc();
                side.SendEnd += () => { };
            }
            else
            {
                // FUN_141b213c0 is tested at the send (:1445, :1668): a mode 10 page makes this talk the client's own
                side.SendNext += pick => { if (withoutNpc) NextPageWithoutNpc(); else live.SendTalk(new NpcTalkNextRequest(pick)); };
                side.SendEnd += () => { liveTalking = null; if (!withoutNpc) live.SendTalk(new NpcTalkEndRequest()); };
                // DELIBERATE DEPARTURE (TalkCinematicController.PredictNext): a plain next within the server's script shows its page
                // before the answer; a talk turned the client's own (mode 10) pages itself
                side.PredictNext = (sid, pg) => !withoutNpc && script is { } s && s.Id == sid && s.NextPageIsPlain(pg, flags, questId)
                    ? new TalkCinematicController.PagePrediction(ContentOf(s, pg + 1), ButtonsOf(pg + 1), sid, pg + 1, flags)
                    : null;
            }
            side.SendQuestAccept += (q, _) => { GD.Print($"talk: quest {q} accept sent"); live.SendTalk(new QuestAcceptRequest(q, obj)); };
            side.SendQuestComplete += (q, _, choice) => { GD.Print($"talk: quest {q} complete sent"); live.SendTalk(new QuestCompleteRequest(q, obj, choice)); };
            side.SendQuestRedirect += (q, kind) => live.SendTalk(new NpcTalkQuestRedirectRequest(q, kind));
            side.SendQuestProgress += q => live.SendTalk(new QuestProgressRequest(q));
            side.SendTakeBoat += _ => live.SendTalk(new TakeBoatRequest(obj));
            side.LeaveForField += LeaveForField;   // the take-boat page: the window closes, the talk waits for the server's close
            side.SendBonusSpin += () => live.SendTalk(new BonusGameRequest(BonusGameRequest.SpinCommand));
            side.RouletteDialogOpen = () => live.Roulette.DialogOpen();   // the HUD's roulette dialog (0x4e6d)
            side.SendJobChange += () => live.SendTalk(new JobAdvanceRequest(obj));
            side.CloseJobChangeDialog += () => live.RaiseTalkUiClose(JobChangeDialogController.UiId);   // CloseDialog(0x4e7c)
            side.SendHomeDoctor += () => live.SendTalk(new HomeDoctorRequest());
            side.ToggleSellUgcMapDialog += live.RaiseHomeSellToggled;   // ToggleDialog(0x4e82)
            side.SendCustomSelect += pick => live.SendTalk(new NpcTalkDistractorRequest(obj, pick));
            side.HasNoHome = () => live.Home.HasNoHome;
            side.OwnAccount = () => live.OwnAccountId;
            side.UgcSignPlotKnown = plot => live.FieldPlots?.HasPlot(plot) == true;
            side.UgcSignPlotOwner = plot => live.FieldPlots?.FindOwner(plot, 0)?.OwnerId ?? 0;
            side.SendUgcSign += (sub, plot, value) => live.SendTalk(new UgcSignRequest(sub, plot, value));
            // CPaneltyResolveCinematicComponent::vfunc_2's reads: the RevivalConfirm count, level, meso and the field's shadow continent
            side.SendResolvePenalty += _ => live.SendTalk(new ResolvePenaltyRequest(obj));
            side.RevivalConfirmCount = () => live.Me.RevivalConfirmCount;
            side.PlayerLevel = () => live.Me.User?.Level ?? 0;
            side.Meso = () => live.Me.Meso;
            side.ShadowContinent = () => ShadowContinentOf(live.FieldId ?? 0);
            side.SystemNotice += id => live.SystemNoticeSink?.Invoke(tables.Common(id));
        }
        else
        {
            side.SendNext += OnNext;
            // Maple2's QuestHandler Accept / Complete on the sandbox records
            side.SendQuestAccept += (q, _) =>
            {
                bool started = Records.Accept(q);
                GD.Print($"talk: quest {q} accept: {(started ? "started" : "refused")}");
                if (started) PopupDialog().OnQuestStarted(q);      // the server's Quest mode 2: the popup's listener slot 1
            };
            side.SendQuestComplete += (q, _, _) => GD.Print($"talk: quest {q} complete: {(Records.Complete(q) ? "rewarded" : "refused")}");
            side.SendQuestRedirect += OnQuestRedirect;
            side.SendQuestProgress += q => GD.Print($"talk: quest {q} progress (Quest mode 0x12; the Maple2 server does not handle it)");
            side.SendEnd += () => { };                      // NpcTalk mode 0: nothing to tell offline
            side.SendTakeBoat += _ => GD.Print("talk: TakeBoat not sent (offline)");
            side.LeaveForField += LeaveForField;
            side.SendBonusSpin += () => GD.Print("talk: BonusGame spin not sent (offline)");
            side.SendJobChange += () => GD.Print("talk: job change not sent (offline)");
            side.SendResolvePenalty += _ => GD.Print("talk: ResolvePenalty not sent (offline)");
            side.SendHomeDoctor += () => GD.Print("talk: RequestHomeDoctor not sent (offline)");
            side.SendCustomSelect += pick => GD.Print($"talk: custom choice {pick} not sent (offline)");
            side.SystemNotice += id => GD.Print($"talk: system notice {tables.Common(id)}");
        }
        side.JobChangeHard = () => JobChangeHard();
        side.SendNext += _ => subMode = 0;              // SendNpcTalkMode2 (uitalkcinematic.cpp:1675)
        // UITalkManager::GetTalkNpc (uitalkcinematic.cpp:1778) is FindNpcById each time; ShowPage's voice (:467) and the page's
        // emoticon (:1559-1563) need that npc and do nothing when it has left
        bool shownBefore = sameTalk;
        side.PageShown += () =>
        {
            if (shownBefore) { shownBefore = false; return; }      // the page of a window that was laid out again
            if (TalkNpcNow() is { } npc) TalkPageShown?.Invoke(npc, subMode);
        };
        side.TalkReset += () =>
        {
            // UITalkManager::ResetTalk (uitalkcinematic.cpp:1507) finds the npc again by id (FindNpcById, :1523) and plays its end
            // sound only if it is still there; a talk that ended because the npc left has no one to play it
            var npc = TalkNpcNow();
            if (npc != null) Sound(npc.Row.SoundEnd, npc.Position);
            // then FUN_141adc2c0 (:1528), right there: a talk without an npc never sets liveTalking, so its setter cannot raise
            // TalkOver. Raised here and not at Teardown, so a talk that ends at its load (ShowCurrentPage failing) closes the
            // dialogs before OnLoadComplete's OpenPendingDialogs opens the queued one (:277-279), as the client does
            if (withoutNpc && !noNpcTalkOver) { noNpcTalkOver = true; live?.RaiseTalkOver(); }
        };
        // the page's voice (ShowPage :430, PlayVoiceAt at the talk npc) is TalkVoice's, which stops it as the talk moves on
        side.PlaySystemSound += Ms2.Ui.UiSound.PlayName;   // PlaySystemSound, through the UI sound player (and the live check's request log)
        side.CloseComplete += TeardownLater;
        if (live != null)
        {
            // FindTalkCinematic(0x4e40)->GetLoaded for OpenOrQueueDialog, and OpenPendingDialogs at the end of OnLoadComplete
            var talkSide = side;
            talkLoadedHook = () => side == talkSide && talkSide.IsLoaded;
            live.TalkDialogs.TalkLoaded = talkLoadedHook;
            side.LoadComplete += live.TalkDialogs.OpenPending;
        }
        layer = new CanvasLayer { Layer = Ms2Godot.Ui.UiCanvasOrder.Talk, Name = "TalkCinematic" };   // Cinematic (28): under the message box, cut scene, guide and system lines
        AddChild(layer);
        MovieLayerHost.Layers.EnterTalk();             // the field's scene gives way to the talk scene (0x6200031)
        wasScripted = player.ScriptDriven;
        player.ScriptDriven = true;
        player.Input2 = Vector2.Zero;
        if (!sameTalk && SpecialNpcTalk.SoundNpc(npc, packetNpc) is { } soundNpc) Sound(soundNpc.Row.SoundStart, soundNpc.Position);   // CNpc::PlayStartSound (FUN_141b1ff80, FUN_141b200d0: only with the npc found)
        // a local player with its name, level and job group: the reward slots' item tooltips and the complete talk's rewards
        PadShotKeys();
        var model = StreamerView.Model(TalkCinematicController.FieldModel(tables, PlayerName, PlayerLevel(), PlayerStats().JobGroup));
        window = TalkDialog(model, size);
        layer.AddChild(window);
        Talks++;
        GD.Print($"talk npc {row.Id} {row.Name}{(npc == null ? " (without an npc)" : "")}: script {script.Id} ({script.Contents.Count} page(s)), illust {row.Illust}");
    }

    /// <summary>A shot's pad (<c>--pad-shot KIND</c>, the offline field has no HUD scene to set it): the pad option on, the pad kind
    /// every prompt reads and the popup's key table (with the pad icons wired) as the game's, so the talk's buttons name the pad's keys.</summary>
    void PadShotKeys()
    {
        var args = TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == Flag.PAD_SHOT && int.TryParse(args[i + 1], out int kind))
            {
                GameOptionHost.ShotPadKind = kind;
                GameOptions.GamePad.Use = true;
                Ms2.Ui.KeyTable.Game ??= PopupModel().Keys;
                Ms2.Ui.KeyTable.GamepadUse ??= static () => GameOptions.GamePad.Use;
                Ms2.Ui.KeyTable.Game.LoadDefaultPadKeysIfUnset(kind);
                return;
            }
    }

    /// <summary>Maple2's NpcTalkHandler.HandleQuest for the sandbox: NpcTalk mode 7 opens the quest's script for this npc.</summary>
    void OnQuestRedirect(int quest, short kind)
    {
        if (side == null || talking == null) return;
        flags = 4;
        questId = quest;
        script = QuestScript(quest, talking.Row.Id);
        if (script == null || script.Contents.Count == 0) { side.OnServerEnd(); return; }
        page = 0;
        ServerPage();
    }

    /// <summary>FindQuestTalk(quest, step) != null: the quest has that talk script (100 accept, 300 complete).</summary>
    public static bool HasQuestTalk(PackSet packs, int quest, int step) => QuestScripts(packs).Find(quest, step) != null;

    /// <summary>
    /// UITalkManager::BeginTalkWithoutNpc (@0x141b213f0, uitalkcinematic.cpp:1798) with a quest's accept talk (script 100), as the quest
    /// postbox's FUN_140e7f920 (uiquestpostboxdialog.cpp) calls it: the quest's start npc as m_nSpecialNpc, flags 4 (and 0x10).
    /// </summary>
    public bool BeginTalkWithoutNpc(int quest, int startNpc) => BeginTalkWithoutNpc(quest, startNpc, 100);

    /// <summary>
    /// UITalkManager::BeginTalkWithoutNpc (@0x141b213f0, uitalkcinematic.cpp:1798) with the quest's talk of that step: FindQuestTalk(quest,
    /// step), the npc as m_nSpecialNpc, flags 4 (and 0x10). Its callers: the postbox's accept talk (100, the quest's start npc), the
    /// story quest's remote complete (FUN_140d73970: 300, the complete npc, from the one-second poll and the quest button) and the
    /// remote accept (FUN_1416d3510: 100, the start npc, <see cref="Ms2.Quest.RemoteAcceptTalks"/>). While talking it shows s_error_talk_already_talking and does nothing; no script,
    /// nothing. The pages are the client's own (FUN_141b215b0): no NpcTalk packet is sent, and the accept or complete carries npc object 0.
    /// </summary>
    public bool BeginTalkWithoutNpc(int quest, int npc, int step)
    {
        if (window != null || liveTalking != null || withoutNpc)
        {
            tables ??= GameTables.Shared(packs, GameOptions.StringLanguage);
            string text = tables.Common("s_error_talk_already_talking") ?? "";
            if (live != null) live.SystemNoticeSink?.Invoke(text);
            else GD.Print($"talk: system notice {text}");
            return false;
        }
        var s = QuestScripts(packs).Find(quest, step);
        if (s == null || s.Contents.Count == 0) return false;
        specialNpc = npc;
        withoutNpc = true;
        script = s;
        flags = 4 | 0x10;                                // SetTalkState(nFlags | 0x10, ...)
        questId = quest;
        talkQuests.Clear();
        talkQuests.Add(quest);
        page = 0;
        OpenWindow(null, ButtonsWithoutNpc(), talkQuests);
        return true;
    }

    /// <summary>
    /// StateHomeConvenient::Finish for the home doctor (statehomeconvenient.cpp:206-229): with a death penalty on
    /// (<paramref name="penalty"/>, PC::FUN_141661aa0 &gt; 0) the npc's pick talk GetNpcPickTalk(npc, 1) with flags 1 and button set
    /// 18 (CHomeDoctorCinematicComponent) on its first page, else the npc's script <paramref name="scriptId"/> (FUN_140856820) with
    /// flags 2 and the page's own set. Both go through UITalkManager::BeginTalkWithoutNpc (@0x141b213f0, uitalkcinematic.cpp:1798):
    /// while talking it shows s_error_talk_already_talking; no script, nothing.
    /// </summary>
    bool BeginHomeDoctorTalk(int npcId, bool penalty, int scriptId)
    {
        var n = Scripts(packs).Find(npcId);
        var s = penalty ? n?.Scripts.FirstOrDefault(x => x.Kind == "job") : n?.ById(scriptId);
        if (s == null || s.Contents.Count == 0) return false;
        if (TalkAlready()) return false;
        specialNpc = npcId;
        withoutNpc = true;
        script = s;
        flags = (penalty ? 1 : 2) | 0x10;                // SetTalkState(nFlags | 0x10, ...)
        questId = 0;
        talkQuests.Clear();
        page = 0;
        // m_nSound: the given set (0x12) for the first page, else FUN_141b21d70
        OpenWindow(null, penalty ? 0x12 : ButtonsWithoutNpc(), talkQuests);
        return true;
    }

    /// <summary>
    /// The inventory's talk buttons (UIInventoryDialog::vfunc_28, uiinventorydialog.cpp:899-918, onClickUnlimitedEnchant and
    /// onClickItemEnchantTransform): FUN_140856820(npc, kind), and with the script UITalkManager::BeginTalkWithoutNpc(script,
    /// npc, 2, 0), which while talking shows s_error_talk_already_talking and opens nothing. True when the script exists: the
    /// caller's open-dialog action (FUN_141b1eb90) runs then whether or not the talk opened.
    /// </summary>
    bool BeginScriptTalk(int npcId, int scriptId)
    {
        var s = Scripts(packs).Find(npcId)?.ById(scriptId);
        if (s == null) return false;
        if (s.Contents.Count == 0 || TalkAlready()) return true;
        specialNpc = npcId;
        withoutNpc = true;
        script = s;
        flags = 2 | 0x10;                                // SetTalkState(nFlags | 0x10, ...)
        questId = 0;
        talkQuests.Clear();
        page = 0;
        OpenWindow(null, ButtonsWithoutNpc(), talkQuests);
        return true;
    }

    /// <summary>BeginTalkWithoutNpc's GetTalking test: s_error_talk_already_talking as a system notice.</summary>
    bool TalkAlready()
    {
        if (window == null && liveTalking == null && !withoutNpc) return false;
        tables ??= GameTables.Shared(packs, GameOptions.StringLanguage);
        string text = tables.Common("s_error_talk_already_talking") ?? "";
        if (live != null) live.SystemNoticeSink?.Invoke(text);
        else GD.Print($"talk: system notice {text}");
        return true;
    }

    /// <summary>FUN_141b215b0(0) (uitalkcinematic.cpp:1826): the next page with its button set (m_nSound = FUN_141b21d70), and
    /// past the last one SendNpcTalkMode0, which without an npc sends nothing and resets the talk.</summary>
    void NextPageWithoutNpc()
    {
        if (side == null || script == null) return;
        page++;
        if (page >= script.Contents.Count) { side.OnServerEnd(); return; }
        side.OnServerPage(ContentOf(script, page), ButtonsWithoutNpc());
    }

    /// <summary>GetTalkButtonSet (talkscript.cpp:866, @0x140857990) for a talk without an npc (<see cref="NpcScriptTable.Script.ButtonSetByFlags"/>).</summary>
    int ButtonsWithoutNpc() => script.ButtonSetByFlags(flags, page, FieldContents.Npcs(packs).Find(specialNpc)?.NpcTypeGroup, script == packetScript);

    /// <summary>The last script a packet brought (CTalkScript::m_88).</summary>
    NpcScriptTable.Script packetScript;


    // ---- live -------------------------------------------------------------------------------------------------------

    /// <summary>The talk key on a live npc (uitalkcinematic.cpp:1432): NpcTalk mode 1 with its object id; the window opens on the
    /// server's answer.</summary>
    bool RequestLiveTalk(FieldNpcs.Placed npc)
    {
        if (liveTalking != null) return false;
        if (liveRequested != null && Time.GetTicksMsec() - liveRequestedAt < 3000) return false;
        liveRequested = npc; liveRequestedAt = Time.GetTicksMsec();
        live.SendTalk(new NpcTalkBeginRequest(npc.ObjectId));
        live.HoldNpcForTalk(npc.ObjectId);   // the walk it would make before the server's answer is the one that carried it out of range
        GD.Print($"talk: NpcTalk 1 sent to npc {npc.Row.Id} (object {npc.ObjectId})");
        return true;
    }

    /// <summary>
    /// The npc ResetTalk (uitalkcinematic.cpp:1507) plays PlayEndSound on, and GetTalkNpc (:1778) returns: FindNpcById(m_nNpcId) (:1523), so null when the npc has
    /// left the field. Offline (<paramref name="find"/> null) the sandbox's npcs never leave and the talked-to npc is used.
    /// </summary>
    public static FieldNpcs.Placed ResetTalkNpc(FieldNpcs.Placed talking, Func<int, FieldNpcs.Placed> find)
        => talking == null ? null : find == null ? talking : find(talking.ObjectId);

    /// <summary>UITalkManager::GetTalkNpc (uitalkcinematic.cpp:1778): the talk's npc found again by its id, null when it has left.</summary>
    FieldNpcs.Placed TalkNpcNow() => ResetTalkNpc(SpecialNpcTalk.SoundNpc(talking, packetNpc), live == null ? null : LiveNpc);

    FieldNpcs.Placed LiveNpc(int objectId) => live.TalkNpcs.FirstOrDefault(x => x.ObjectId == objectId);

    /// <summary>Quest mode 1 (questmanager_2.cpp:996): FUN_141b217b0 clears the talk's quest ids, FUN_141b217e0 adds each one.</summary>
    void OnQuestOffer(int npcObject, IReadOnlyList<int> ids)
    {
        talkQuests.Clear();
        talkQuests.AddRange(ids);
        GD.Print($"talk: Quest 1 from object {npcObject}: {string.Join(" ", ids)}");
    }

    /// <summary>UITalkManager::FindTalkScript (uitalkcinematic.cpp:1945) on the talk type and the server's script id.</summary>
    NpcScriptTable.Script FindTalkScript(FieldNpcs.Placed npc, int param)
    {
        var n = Scripts(packs).Find(npc.Row.Id);
        if ((flags & 8) != 0) return n?.PickSelect;                                // GetNpcPickTalk(npc, 0)
        if ((flags & 4) != 0) return talkQuests.Count > 0 ? QuestScripts(packs).Find(talkQuests[0], param) : null;   // FindQuestTalk(m_ids[0], param)
        if ((flags & 2) != 0 || (flags & 0x20) != 0) return n?.ById(param);         // FUN_140855cd0 -> FUN_140856820(npc, param)
        if ((flags & 1) != 0) return n?.Scripts.FirstOrDefault(x => x.Kind == "job");   // GetNpcPickTalk(npc, 1)
        return null;
    }

    /// <summary>The talk uis OpenTalkUi has a port for: the shop, the bank / storage store, the birthday card and the alliance quest dialog.</summary>
    static bool IsPortedTalkUi(int talkUi) => Ms2.Ui.Hud.NpcTalkUi.IsPorted(talkUi);

    /// <summary>Set when the window hid for a talk ui (HideForTalkUi): the Teardown that follows keeps the talk's npc.</summary>
    bool keepTalkingAfterTeardown;

    /// <summary>CNpc::GetTalkUiId of the npc's type (CNpcData::GetNpcType, so kinds 11-29 are shops; <see cref="Ms2.Ui.Hud.NpcTalkUi.UiIdOf"/>).</summary>
    int TalkUiOf(FieldNpcs.Placed npc)
    {
        tables ??= GameTables.Shared(packs, GameOptions.StringLanguage);
        return Ms2.Ui.Hud.NpcTalkUi.UiIdOf(npc.Row.NpcType, k => tables?.Fame.IsOfficerNpc(k) ?? false);
    }

    /// <summary>UITalkManager::OnTalkPacket (uitalkcinematic.cpp:971) for the window.</summary>
    void OnLiveTalk(NpcTalkMessage m)
    {
        if (NpcTalkMessage.SubMode(m) is { } sub) subMode = sub;
        switch (m)
        {
            case NpcTalkMessage.Open o:
                {
                    liveRequested = null;
                    var npc = LiveNpc(o.ObjectId);
                    if (npc == null || window != null) { GD.Print($"talk: mode 1 for object {o.ObjectId}: {(npc == null ? "no such npc" : "a talk is open")}"); return; }
                    flags = o.Flags; page = o.Page;
                    questId = (flags & 4) != 0 && talkQuests.Count > 0 ? talkQuests[0] : 0;
                    script = FindTalkScript(npc, o.ScriptId);
                    liveTalking = npc;
                    live.TalkNpcId = o.ObjectId;
                    live.HoldNpcForTalk(o.ObjectId);
                    live.BeginOwnTalk(npc.ObjectId, npc.Position, npc.Row.HasTag("dummy_npc"));   // MyPC::vfunc_94 (uitalkcinematic.cpp:1464)
                    rangeWindow.Begin((long)Time.GetTicksMsec(), ToNumerics(player?.GlobalPosition ?? default));
                    if (script == null || page >= script.Contents.Count)
                    {
                        // FUN_141b1ff80 (uitalkcinematic.cpp:1456-1477) without a script opens the npc's talk ui
                        // (CNpc::OpenTalkUi, NpcTalkUi.UiIdOf: the shop, the bank, the mail send, the black market, the
                        // birthday card, the alliance quest). Closing the shop, the bank, the black market or the birthday
                        // card sends SendNpcTalkMode0 (uishopdialog.cpp:711, UIStoreDialog::vfunc_67, uiblackmarketdialog.cpp:147,
                        // uibirthdaycarddialog.cpp:82); the mail send's close does not (uimaillistdialog.cpp:1391).
                        int talkUi = TalkUiOf(npc);
                        if (IsPortedTalkUi(talkUi))
                        {
                            GD.Print($"talk: npc {npc.Row.Id} opens talk ui 0x{talkUi:x}");
                            live.RaiseTalkUiOpen(talkUi);
                            return;
                        }
                        // CNpc::GetTalkUiId answers 0 for the kinds that have no talk ui (NpcTalkUi.UiIdOf): the client opens nothing
                        GD.Print($"talk: npc {npc.Row.Id} type {flags} script {o.ScriptId}: no talk script and no talk ui, NpcTalk 0 sent");
                        liveTalking = null;
                        live.TalkNpcId = 0;
                        live.SendTalk(new NpcTalkEndRequest());
                        return;
                    }
                    OpenWindow(npc, o.ButtonSet, (flags & 4) != 0 || (flags & 8) != 0 ? talkQuests : Enumerable.Empty<int>());
                    return;
                }
            case NpcTalkMessage.Next n:
                LivePage(n.Flags, n.QuestId, n.ScriptId, n.Page, n.ButtonSet, reload: false);
                return;
            case NpcTalkMessage.Reload r:
                LivePage(r.Flags, r.QuestId, r.ScriptId, r.Page, r.ButtonSet, reload: true);
                return;
            case NpcTalkMessage.ReloadNoQuest r:
                talkQuests.Clear();
                LivePage(r.Flags, null, r.ScriptId, r.Page, r.ButtonSet, reload: true);
                return;
            case NpcTalkMessage.ModifyScript ms:
                // uitalkcinematic.cpp:1035-1045: the reserved words of the new text replaced, then the open window's ModifyScript
                // (nothing without a shown page); the sound is the voice at the talk npc
                side?.ModifyScript(Scripts(packs).Resolve(ms.Script, ShownPlayerName, player?.Gender), ms.Voice, ms.Illust);
                return;
            case NpcTalkMessage.Close:
                {
                    // ResetTalk (uitalkcinematic.cpp:1507-1528): CNpc::CloseTalkUi after the talk is over (m_nTalking 0 first)
                    int closeUi = liveTalking != null ? TalkUiOf(liveTalking) : 0;
                    liveRequested = null; liveTalking = null; live.TalkNpcId = 0; keepTalkingAfterTeardown = false;
                    if (closeUi != 0) live.RaiseTalkUiClose(closeUi);
                }
                if (side != null) side.OnServerEnd(); else Rewards.Reward.Clear();     // ResetTalk (:1537)
                return;
            case NpcTalkMessage.MovePlayer mv:
                // UITalkCinematic mode 3 sub 3 (uitalkcinematic.cpp:1083-1093): sends "moveMyPC" (portalId, talkNpcObjectId) to beauty shop scene 0x620001f
                live.RaiseTalkMovePlayer(mv.Value);
                return;
            case NpcTalkMessage.OpenDialog d:
                // FUN_141b1eb90: the dialog by its type name, its argument first (SetModeByName for the enchant dialog)
                live.RaiseTalkDialogOpen(d.Dialog, d.Argument);
                return;
            case NpcTalkMessage.NameTag t:
                // GetTalkNpc: the npc of the talk's object id (m_nNpcId, set by mode 1)
                if ((liveTalking ?? talking) is { } tagged) NpcNameTag?.Invoke(tagged, t.Text);
                return;
            case NpcTalkMessage.SpecialNpc s:
                {
                    // sub 1 (uitalkcinematic.cpp:1054-1062): FindNpcById is by the FIELD OBJECT id (worldservice_1.cpp:6176,
                    // keyed by GetObjectId at :3159), as mode 1's object id; its balloon kept, then the first content's line
                    // in it (PCBase::ShowChatBalloon). Every other sub (:1064-1075) makes the packet's script the talk's own:
                    // flags 0x10, page 0, m_nSpecialNpc = the script's npc; a talk not yet open starts on it (FUN_141b200d0,
                    // the npc must be on the field), an open one shows its page 0 (ShowCurrentPage)
                    var special = LiveNpc(s.NpcId);
                    bool talkingNow = window != null || liveTalking != null || withoutNpc;
                    switch (SpecialNpcTalk.Decide(s.Sub, s.Script.Contents.Count, talkingNow, special != null))
                    {
                        case SpecialNpcTalk.Action.Balloon:
                            SpecialNpcBalloon?.Invoke(special, s.Script.Contents[0].Text);
                            return;
                        case SpecialNpcTalk.Action.Start:
                            GD.Print($"talk: mode 10 sub {s.Sub}: object {s.NpcId} starts the special npc {s.Script.NpcId}'s talk page");
                            specialNpc = s.Script.NpcId; withoutNpc = true;
                            script = packetScript = SpecialNpcTalk.ToScript(s.Script);
                            flags = 0x10; questId = 0; page = 0;
                            talkQuests.Clear();
                            // FUN_141b200d0 (:1479-1500): m_nNpcId is the packet's npc, whose start sound plays and which end sound and
                            // page voice follow (packetNpc). MyPC::vfunc_94 (:1489) turns the player to that npc and enters StateTalk as in
                            // mode 1; m_nTalking stays the talk-without-npc's (live.TalkNpcId 0): its end sends nothing
                            packetNpc = special;
                            live.BeginOwnTalk(special.ObjectId, special.Position, special.Row.HasTag("dummy_npc"));
                            OpenWindow(null, ButtonsWithoutNpc(), talkQuests);
                            return;
                        case SpecialNpcTalk.Action.ShowPage:
                            specialNpc = s.Script.NpcId; withoutNpc = true;
                            script = packetScript = SpecialNpcTalk.ToScript(s.Script);
                            flags = 0x10; questId = 0; page = 0;
                            if (side == null) return;
                            side.Flags = flags;
                            side.OnServerPage(ContentOf(script, 0), ButtonsWithoutNpc());
                            return;
                        default:
                            GD.Print($"talk: mode 10 sub {s.Sub} for object {s.NpcId}: {(s.Script.Contents.Count == 0 ? "no content" : "no such npc")}");
                            return;
                    }
                }
            case NpcTalkMessage.RewardItems or NpcTalkMessage.RewardMeso or NpcTalkMessage.RewardMerat or NpcTalkMessage.RewardExp or NpcTalkMessage.RewardAffinity:
                // the manager keeps them (and shows their notices) with or without a window
                Rewards.GambleDialogOpen = () => GambleDialogOpen();
                Rewards.Take(m, () => (tables ??= GameTables.Shared(packs, GameOptions.StringLanguage)).Items);
                return;
            case NpcTalkMessage.Cutscene c:
                // UITalkManager::PlayCutSceneMovie (@0x141b1f840, uitalkcinematic.cpp:1317-1324): the cut scene pane's PlayScene with the
                // scene's field id and the movie path (the wide text made narrow, FUN_14016a600); it plays at once in that field, else at
                // that field's entry (CutSceneMovie.PlayCurrentScene). The Maple2 server writes the script function's move field and
                // its moveFieldMovie.
                live.Movie.PlayScene(c.Value, c.Movie, live.FieldId ?? 0);
                GD.Print($"talk: scene movie {c.Movie} for field {c.Value}: {(live.Movie.IsPlaying && live.Movie.Path == c.Movie ? "plays" : "waits for the field")}");
                return;
            default:
                GD.Print($"talk: {m} not handled by the talk window");
                return;
        }
    }

    /// <summary>
    /// Modes 2 / 8 / 9 (FUN_141b204d0 @0x141b204d0, ReloadScript; only 8 and 9 open the window again, <paramref name="reload"/>): the quest list becomes the packet's id (mode 9 clears it), the
    /// script is found again and ShowCurrentPage (uitalkcinematic.cpp:1636-1663) shows its page. With no script it opens the npc's
    /// talk ui (CNpc::OpenTalkUi, see OnLiveTalk) or returns 0, and the talk ends (SendNpcTalkMode0); a page past the script's end
    /// returns 1: nothing is shown and nothing is sent.
    /// </summary>
    void LivePage(int newFlags, int? quest, int scriptId, int newPage, int buttonSet, bool reload)
    {
        flags = newFlags; page = newPage;
        if (quest is { } q) { talkQuests.Clear(); talkQuests.Add(q); }
        questId = (flags & 4) != 0 && talkQuests.Count > 0 ? talkQuests[0] : 0;
        var npc = talking ?? liveTalking;
        if (npc == null) return;
        script = FindTalkScript(npc, scriptId);
        if (reload) { ReloadScript(npc, scriptId, buttonSet); return; }
        if (script == null && side != null && IsPortedTalkUi(TalkUiOf(npc)))
        {
            // ShowCurrentPage (uitalkcinematic.cpp:1636-1663) with no script: CNpc::OpenTalkUi (the shop of a trade pick), then
            // the window hides; the talk goes on (m_nTalking) until the talk ui's close sends NpcTalk 0
            int talkUi = TalkUiOf(npc);
            GD.Print($"talk: type {flags} script {scriptId}: npc {npc.Row.Id} opens talk ui 0x{talkUi:x}");
            keepTalkingAfterTeardown = true;
            side.HideForTalkUi();
            live.RaiseTalkUiOpen(talkUi);
            return;
        }
        if (script == null)
        {
            GD.Print($"talk: type {flags} script {scriptId}: not in the client's scripts, the talk ends");
            if (side != null) side.EndTalk();
            else { liveTalking = null; live.SendTalk(new NpcTalkEndRequest()); }
            return;
        }
        if (page >= script.Contents.Count)
        {
            GD.Print($"talk: type {flags} script {scriptId} page {page}: past the script's {script.Contents.Count} page(s), nothing shown");
            side?.OnServerPagePastEnd();       // FUN_141b204d0 (:1561): ShowCurrentPage counts as shown, nothing is pending
            return;
        }
        if (side == null)
        {
            // mode 2 (FUN_141b204d0 @0x141b204d0, :1542-1560) shows the page in the window as it is: the take-boat page unloaded
            // it (UITalkCinematic::vfunc_3, m_nLoaded = 0), ShowPage returns 0 and the talk ends with NpcTalk 0, no window
            GD.Print($"talk: type {flags} script {scriptId} page {page}: the window is unloaded, the talk ends");
            liveTalking = null;
            live.TalkNpcId = 0;
            live.SendTalk(new NpcTalkEndRequest());
            return;
        }
        side.Flags = flags;
        side.QuestIds.Clear(); side.QuestIds.AddRange(talkQuests);
        side.OnServerPage(ContentOf(script, page), buttonSet, script.Id, page);
    }

    /// <summary>
    /// Modes 8 and 9 end in ReloadScript (uitalkcinematic.cpp:983-1002, :1570-1575, the same in the GMS2 client): the script is found again
    /// and only a found script calls SetSubScene(0x6200031); no script does nothing, it never sends NpcTalk 0 and never shows a page by
    /// itself. SetSubScene (gfxsceneservice.cpp:125-143) is a no-op while the talk scene is current, so an open window keeps its page; a
    /// window that was hidden for a talk ui, or none, opens again (a hidden window still waiting for its deferred teardown is torn
    /// down first, and that teardown no longer reaches the new window).
    /// </summary>
    void ReloadScript(FieldNpcs.Placed npc, int scriptId, int buttonSet)
    {
        if (script == null) { GD.Print($"talk: reload of script {scriptId}: not in the client's scripts, nothing opens"); return; }
        if (page >= script.Contents.Count) { GD.Print($"talk: reload of script {scriptId} page {page}: past the script's {script.Contents.Count} page(s), nothing shown"); return; }
        TalkReload.Apply(
            ref script, ref specialNpc, page, script.Contents.Count,
            window != null, side?.IsLoaded ?? false, side?.Talking ?? false,
            () => { side.Flags = flags; side.QuestIds.Clear(); side.QuestIds.AddRange(talkQuests); },
            () => { keepTalkingAfterTeardown = true; Teardown(); },
            () => OpenWindow(npc, buttonSet, talkQuests.ToList()));
    }

    /// <summary>FUN_141b70ea0 for an illust path (./Data/Resource/Image/...): the image is in the data.</summary>
    bool ImageExists(string path)
    {
        int at = path.IndexOf("resource/image/", StringComparison.OrdinalIgnoreCase);
        return at >= 0 && packs.Exists("Resource/Image", path[(at + "resource/image/".Length)..].ToLowerInvariant());
    }

    /// <summary>The server's answer to NpcTalk mode 2: the next page, a choice's script, or the end (mode 0).</summary>
    void OnNext(int pick)
    {
        if (side == null || script == null) return;
        if ((flags & 8) != 0)
        {
            // Maple2's HandleContinue on a select: the quests first (BeginQuest), then the talk (EnterTalk)
            if ((flags & 4) != 0 && pick >= 0 && pick < talkQuests.Count)
            {
                flags = 4;
                questId = talkQuests[pick];
                script = QuestScript(questId, talking.Row.Id);
            }
            else
            {
                flags = 2;
                questId = 0;
                script = PickScript(Scripts(packs).Find(talking.Row.Id));
            }
            if (script == null || script.Contents.Count == 0) { side.OnServerEnd(); return; }
            page = 0;
            ServerPage();
            return;
        }
        var c = script.Contents[page];
        if (c.Distractors.Count > 0)
        {
            var go = pick >= 0 && pick < c.Distractors.Count ? c.Distractors[pick].Goto : Array.Empty<int>();
            var n = Scripts(packs).Find(talking.Row.Id);
            var targets = go.Select(id => questId != 0 ? QuestScripts(packs).Find(questId, id) : n?.ById(id))
                            .Where(x => x != null && x.Contents.Count > 0).ToList();
            if (targets.Count == 0) { side.OnServerEnd(); return; }
            script = targets[Random.Shared.Next(targets.Count)];
            page = 0;
        }
        else if (page + 1 < script.Contents.Count) page++;
        else if (script.GotoConditionTarget(Scripts(packs).Find(talking.Row.Id)) is { } next) { script = next; page = 0; }
        else { side.OnServerEnd(); return; }
        ServerPage();
    }

    /// <summary>The server's mode 2 (Continue): the talk type, the quest (m_ids), the page and its button set.</summary>
    void ServerPage()
    {
        side.Flags = flags;
        if (questId != 0) { side.QuestIds.Clear(); side.QuestIds.Add(questId); }
        side.OnServerPage(ContentOf(script, page), ButtonsOf(page));
    }

    /// <summary>The player ends the talk (Esc: NpcTalk mode 0 and ResetTalk).</summary>
    public void End()
    {
        if (side == null && live != null && liveTalking != null) { liveTalking = null; live.SendTalk(new NpcTalkEndRequest()); return; }
        if (side == null) return;
        if (side.Talking) side.Key(TalkCinematicController.TalkKey.End);
        if (side is { Talking: true }) side.EndTalk();       // before the movie is loaded the key does nothing
    }

    TalkVoice talkVoice;
    Ms2.Ui.Accessibility.TalkTts talkTts;

    /// <summary>ShowPage's PlayVoiceAt (uitalkcinematic.cpp:455-469): at the talk npc's position, or the local player's for a talk
    /// without an npc (UITalkManager::FUN_141b213c0), where the client plays it at WorldService::GetLocalPlayer().</summary>
    int StartTalkVoice(string voice)
    {
        if (string.IsNullOrEmpty(voice)) return 0;
        if (TalkNpcNow() is { } npc) return PlayVoiceAt(voice, npc.Position);
        if (withoutNpc && player != null && IsInstanceValid(player)) return PlayVoiceAt(voice, player.GlobalPosition);
        return 0;
    }

    static void StopTalkVoice(int voice) => FieldAudio.Instance?.FadeOutEffectSound(voice);

    static void Sound(string path, Vector3 at)
    {
        if (!string.IsNullOrEmpty(path)) FieldAudio.Instance?.PlayEventAt(path, at);
    }

    Func<bool> talkLoadedHook;

    /// <summary>The talk window no longer answers OpenOrQueueDialog's GetLoaded (UITalkCinematic::vfunc_3 sets m_nLoaded 0,
    /// uitalkcinematic.cpp:202): the session's queue lists the next action's dialog until a window loads again.</summary>
    void ReleaseTalkLoaded()
    {
        if (talkLoadedHook != null && live != null && live.TalkDialogs.TalkLoaded == talkLoadedHook) live.TalkDialogs.TalkLoaded = null;
        talkLoadedHook = null;
    }

    /// <summary>
    /// The take-boat page's SetSubScene(0x620001d) (cinematiccomponent.cpp:1157): the talk scene leaves for the field's and
    /// UITalkCinematic::vfunc_3 unloads the window at once (uitalkcinematic.cpp:200); the talk itself goes on until the
    /// server's close (UITalkManager's m_nTalking). Deferred: the page's mode 2 and TakeBoat still go through the window's sends.
    /// </summary>
    void LeaveForField()
    {
        keepTalkingAfterTeardown = true;
        TeardownLater();
    }

    /// <summary>Teardown at the end of the frame, for the window that asked: a window opened by a reload in between is left alone.</summary>
    void TeardownLater()
    {
        var asked = window;
        Callable.From(() => { if (asked == window) Teardown(); }).CallDeferred();
    }

    void Teardown()
    {
        talkVoice?.StopAll();
        GameTts.SetGameVoiceGate(null);
        talkTts?.Stop();
        talkTts = null;
        if (window == null) return;
        ReleaseTalkLoaded();
        interval.TalkEnded(NowMs);                     // ResetTalk: m_nLastTick = GetTickCountMs2() (uitalkcinematic.cpp:1536)
        window.Host.Unload();
        layer?.QueueFree();
        // a talk without an npc whose window went without its ResetTalk (TalkReset above) still closes the talk's dialogs
        bool endsNoNpcTalk = withoutNpc && !keepTalkingAfterTeardown && !noNpcTalkOver;
        layer = null; window = null; side = null; talking = null; packetNpc = null; script = null; specialNpc = 0; withoutNpc = false;
        if (!keepTalkingAfterTeardown) liveTalking = null;      // a talk ui opened from the window keeps the talk until its close
        keepTalkingAfterTeardown = false;
        noNpcTalkOver = false;
        if (endsNoNpcTalk) live?.RaiseTalkOver();      // ResetTalk runs FUN_141adc2c0 for these too (cinematiccomponent.cpp:474, :1130)
        MovieLayerHost.Layers.LeaveTalk();             // and back to the field's scene
        player.ScriptDriven = wasScripted;
        player.Input2 = Vector2.Zero;
    }

    /// <summary>The down key on the open window: the choice focus one down (live steps).</summary>
    public void FocusDown() => side?.Key(TalkCinematicController.TalkKey.Down);

    /// <summary>The action key: Next on the open window, or start a talk with the npc in front.</summary>
#if MS2_TESTHOOKS
    /// <summary>The action key presses this talk has taken (live steps).</summary>
    public int ActionKeysTakenScripted { get; private set; }
#endif

    public bool ActionKey()
    {
#if MS2_TESTHOOKS
        ActionKeysTakenScripted++;
#endif
        PopupKey(PopupNpcTalkController.PopupKey.Talk);    // the popup's vfunc_13 does not take the key
        if (window != null)
        {
            side.Key(TalkCinematicController.TalkKey.Next);
            return true;
        }
        return Start(TalkActionNpc());
    }

    /// <summary>
    /// UITalkCinematic::vfunc_13 (uitalkcinematic.cpp:243-270), the keys of the open window by a press in this key event: the end
    /// is Esc (IsEscapePressed @0x14116d840: WasKeyPressedGated(1), else the cancel action 0x49409 from the key table); the
    /// focus up and down are the arrow keys 0x79 and 0x7e (WasKeyPressed, fixed) or the move up and down actions 0x30d41 and
    /// 0x30d42 from the key table (W and S in the mouse preset). Edge reads: a held key's echoes give nothing. The pad's d-pad keys
    /// 0x92 and 0x93 and the stick rows of the table come through <see cref="PadKey"/> (the pad's press walk, HudScene.TickPad).
    /// </summary>
    public static TalkCinematicController.TalkKey? TalkKeyOf(InputEventKey k)
    {
        if (k is not { Pressed: true, Echo: false }) return null;
        if (k.PhysicalKeycode == Key.Escape || MoveInput.ActionPressed(Ms2.Ui.KeyTable.CancelAction, k)) return TalkCinematicController.TalkKey.End;
        if (k.PhysicalKeycode == Key.Up || MoveInput.ActionPressed(Ms2.Ui.KeyTable.MoveUpAction, k)) return TalkCinematicController.TalkKey.Up;
        if (k.PhysicalKeycode == Key.Down || MoveInput.ActionPressed(Ms2.Ui.KeyTable.MoveDownAction, k)) return TalkCinematicController.TalkKey.Down;
        return null;
    }

    /// <summary>The choice number of a press of the number keys 1 to 9 (the row or the keypad) without Ctrl, Alt, Shift or the
    /// Windows key; 0 for any other key, a release or an echo.</summary>
    public static int ChoiceNumberOf(InputEventKey k)
    {
        if (k is not { Pressed: true, Echo: false } || k.CtrlPressed || k.AltPressed || k.ShiftPressed || k.MetaPressed) return 0;
        return k.PhysicalKeycode switch
        {
            >= Key.Key1 and <= Key.Key9 => (int)(k.PhysicalKeycode - Key.Key0),
            >= Key.Kp1 and <= Key.Kp9 => (int)(k.PhysicalKeycode - Key.Kp0),
            _ => 0,
        };
    }

    /// <summary>A number key on the open window (<see cref="TalkCinematicController.ChoiceKey"/>): true when a choice page took
    /// it, so the quick slot of that key does not also fire. The caller keeps typed text out (a focused text field, the chat
    /// input).</summary>
    public bool ChoiceKey(InputEventKey k)
    {
        if (window == null || side == null || Ms2.Ui.InputBlock.SceneHeld || !KeysOpen(false)) return false;
        int n = ChoiceNumberOf(k);
        return n != 0 && side.ChoiceKey(n);
    }

    /// <summary>A pad key pressed this frame on the open window (<see cref="TalkCinematicController.PadKeyOf"/>): true when it moved
    /// the choice focus (the key is taken, as vfunc_13's non-zero return).</summary>
    public bool PadKey(int id, Ms2.Ui.KeyTable keys)
    {
        if (window == null || side == null || Ms2.Ui.InputBlock.SceneHeld) return false;
        if (TalkCinematicController.PadKeyOf(id, keys) is not { } k) return false;
        side.Key(k);
        return true;
    }

    /// <summary>The talk window is shown and no cutscene covers it: the client gives keys to a visible entity only.</summary>
    public bool IsViewShown => MovieDialog.IsViewShown(window) && !MovieLayerHost.Layers.InCutScene;

    /// <summary><see cref="TalkCinematicController.KeysOpen"/> for the added talk keys; <paramref name="interactConsumed"/> is a
    /// message box's action key still down (MessageBoxLayer.ConsumedInteract), for the held key.</summary>
    bool KeysOpen(bool interactConsumed) => TalkCinematicController.KeysOpen(MovieDialog.IsViewShown(window),
        MovieLayerHost.Layers.InCutScene, MessageBoxLayer.Instance?.Shown == true || interactConsumed,
        Ms2.Ui.InputBlock.Active, Ms2.Ui.InputBlock.PhotoModeActive, player?.IsDead == true);

    public override void _Input(InputEvent e)
    {
        if (Ms2.Ui.InputBlock.SceneHeld) return;       // the talk ended at the move, the next field's has not begun; or no connection to answer on
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) PopupKey(PopupNpcTalkController.PopupKey.Escape);
        if (window == null || side == null) return;
        if (e is not InputEventKey { Pressed: true } k) return;
        if (!IsViewShown) return;   // a hidden or covered talk window takes no key (the client's key walk skips it)
        var key = TalkKeyOf(k);
        if (key == null) return;
        var vp = GetViewport();   // taken before the dispatch, which can change the scene
        side.Key(key.Value);
        if (IsInstanceValid(vp)) vp.SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (window != null) player.Input2 = Vector2.Zero;
        if (window != null && side != null) FastTalk(delta);
        if (openAgain != null) OpenAgain(openAgain);
        else WatchPhoneScreen(delta);
        EndTalkIfNpcGone();
    }

    /// <summary>The held action key (TalkCinematicController.Hold: the client's repeat, or the fast talk option's), the key the field
    /// gives the talk's press (FieldContents' action key, keyboard or pad), never while text is typed; and the fast talk option's
    /// (Settings.TalkFast) open and close speed of the movie (TalkCinematicController.FrameSpeed).</summary>
    void FastTalk(double delta)
    {
        window.FrameSpeed = side.FrameSpeed;       // 1 with the option off
        bool down = TalkCinematicController.HoldKeyDown(MoveInput.IsAppActive, KeysOpen(MessageBoxLayer.ConsumedInteract),
            Ms2.Ui.InputBlock.TextFieldFocused() || UiFocus.IsTyping, Ms2.Ui.InputBlock.SceneHeld,
            MoveInput.ActionDown(Ms2.Ui.KeyTable.InteractAction) || Ms2.Ui.PadInput.Shared.IsActionKeyDown(Ms2.Ui.KeyTable.InteractAction));
        side.Hold(down, Ms2Godot.GameClock.Real(delta));
    }

    /// <summary>
    /// UITalkManager::EndTalkIfNpcGone (uitalkcinematic.cpp:1612), each frame from UISceneGame::vfunc_15 (uiscenegame.cpp:237):
    /// during a talk, the npc is found again by its object id (WorldService::FindNpcById), and the talk ends (SendNpcTalkMode0)
    /// when it is gone or out of talk range: CNpc::IsInTalkRange (npcactorandvibrate.cpp:1379), always in range with property
    /// tag 0x1a, else the distance from the player (FUN_14123daa0 from WorldService's focus position) within TalkableDistance
    /// (default 400) plus the npc's capsule radius. An npc re-added under the same object id is the one talked to from then on.
    /// It also ends while a guide event restricts talking (CGuideManager::IsRestricted(2), :1627).
    /// The rule is <see cref="Ms2.Net.Replay.NpcTalkRange.InRange"/>. The talk key's search (MyPC::FindTalkableNpc, mypc.cpp:2827) takes the
    /// same range, so a talk opened near its edge on a walking npc ended with the npc's walk, which the exe keeps drawing until the
    /// server's talk block (median 0.25 s later): the npc now stands from the key on (<see cref="Ms2.Net.Replay.NpcTalkRange.Step"/>), and the range holds to the distance the stopped npc ended up at (<see cref="Ms2.Net.Replay.NpcTalkRange.Floor"/>).
    /// Live only: the sandbox's npcs never leave.
    /// </summary>
    readonly Ms2.Net.Replay.NpcTalkRange.StopWindow rangeWindow = new();   // the open talk's floor (NpcTalkRange.Floor), from the npc's own walk only
    static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);

    void EndTalkIfNpcGone()
    {
        if (live == null || player == null || withoutNpc) return;   // FUN_141b213c0: no npc to lose (:1614)
        var npc = talking ?? liveTalking;
        if (npc == null) { rangeWindow.Clear(); return; }
        var now = LiveNpc(npc.ObjectId);
        if (now != null && now != npc)
        {
            if (talking == npc) talking = now;
            if (liveTalking == npc) liveTalking = now;
        }
        float limit = constants.Float("TalkableDistance", 400);
        float distance = now != null ? (now.Position - player.GlobalPosition).Length() : 0;
        // the npc may still be walking to the server's talk block (a walk block before it does not stop it): its walk is not the pc leaving (NpcTalkRange.Floor)
        float rangeFloor = now != null ? rangeWindow.Observe((long)Time.GetTicksMsec(), ToNumerics(now.Position)) : rangeWindow.Floor;
        bool inRange = now != null && Ms2.Net.Replay.NpcTalkRange.InRange(now.Row.IgnoreTalkDistance, distance, limit, now.Row.CapsuleRadius, rangeFloor);
        bool restricted = inRange && Ms2.Ui.Guide.GuideManager.Current?.IsRestricted(Ms2.Ui.Guide.GuideLimit.ActionTalk) == true;
        if (inRange && !restricted) return;
        GD.Print($"talk: npc {npc.Row.Id} (object {npc.ObjectId}) {(now == null ? "is gone" : restricted ? "is held by the guide" : "is out of talk range")}, the talk ends");
        if (now != null && !restricted) GD.Print($"talk: npc {npc.Row.Id} is {distance:0.0} from the player, the limit {limit:0.0} plus the radius {now.Row.CapsuleRadius:0.0}");
        if (side != null && side.Talking) side.EndTalk();
        else { liveTalking = null; talking = null; live.SendTalk(new NpcTalkEndRequest()); }
    }
}
