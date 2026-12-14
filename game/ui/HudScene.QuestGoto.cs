using Godot;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The quest windows' go-to buttons (CQuestManager::SendQuestMode12 / 13 / 19, FUN_1416cf870, FUN_1416cf980) and the story
/// quest's dispatch box (CStoryQuest::FUN_140d73960, answered by SendQuestMode20).
/// </summary>
public partial class HudScene
{
    readonly QuestButtonInputs questInputs = new();

    /// <summary>CQuestManager::m_field180: the result window was closed since the field faded in (<see cref="DungeonClearMark"/>).
    /// The quest manager lives for the client's life, so the mark outlives a field move until its fade-in.</summary>
    readonly DungeonClearMark dungeonClear = new();

    /// <summary>CQuestManager::FUN_1416d0760, for the quest inputs the field's npc talk builds.</summary>
    public bool DungeonClearMarked => dungeonClear.Marked;

    /// <summary>The quest manager's part of UISceneGamePlay::vfunc_58 (@0x141aca570, uiscenegame.cpp:1163): FUN_1416ca670 clears the mark,
    /// sets every story quest's m_78 and runs FUN_1416d3220: the remote complete poll (FUN_1416d3430, <see cref="StoryQuestTalks"/>), then, when
    /// it opened nothing, the remote accept talk (FUN_1416d3510, <see cref="RemoteAcceptTalks"/>).</summary>
    public void QuestFieldFadeIn()
    {
        dungeonClear.ClearAtFieldFadeIn();
        if (storyTalks == null) return;
        storyTalks.FadeIn();
        bool begun = storyTalks.PollNow((uint)Time.GetTicksMsec(), StoryTalkSubScene());
        remoteAccept?.FadeIn(begun);
    }

    /// <summary>GFxSceneService::GetSubSceneId() == 0x620001d: the game scene shows a field. Our stand-in: a field is shown, no move's load
    /// is pending (fieldScene is never null after the HUD opens, so the load between SwapField and WorldLoadComplete is what the check waits for),
    /// and neither the NPC talk scene (0x6200031, which BeginTalkWithoutNpc itself enters, uitalkcinematic.cpp:1815) nor the cut scene
    /// (0x6200041) nor another sub scene (the beauty shop 0x620001f, the UI hide key 0x6200020, the mini games 0x6200022,
    /// <see cref="Ms2.Ui.MovieLayers.InFieldSubScene"/>) is current. A talk that is open when the quest gets ready therefore waits
    /// for its close instead of spending m_78 on a refusal.
    /// 0x6200086 (a squad survival instance, entered by OnRequestFieldEnter, <see cref="Ms2Godot.Net.LiveSession"/>) is another sub scene here
    /// until a talk, a cut scene or a beauty shop replaces it.</summary>
    bool StoryTalkSubScene() => fieldScene != null && IsInstanceValid(fieldScene) && !worldLoadPending && MovieLayerHost.Layers.InFieldSubScene
                                && Ms2Godot.Net.LiveSession.Instance?.Cinematic.KeyMode != true;

    /// <summary>CQuestManager::UpdateQuests (@0x1416ca440, questmanager_2.cpp:674-689): the remote complete poll (FUN_1416d3430 once a second),
    /// then m_levelDirty's remote accept walk (FUN_1416d3510) once the sub scene is the game's. The sub scene is asked again for the second
    /// part: a talk the poll opened enters the talk scene (uitalkcinematic.cpp:1815), so the flag waits for its close.
    /// Allocation-free while nothing is due: the period is a millisecond reading and the quests kept are a small list
    /// (<see cref="StoryQuestTalks.Tick"/>); the flag is one bool.</summary>
    void StoryTalkTick()
    {
        storyTalks?.Tick((uint)Time.GetTicksMsec(), StoryTalkSubScene());
        if (remoteAccept is { LevelDirty: true } r) r.Tick(StoryTalkSubScene());
    }

    StoryQuestTalks storyTalks;
    RemoteAcceptTalks remoteAccept;
    readonly QuestButtonInputs storyPollInputs = new();

    /// <summary>The inputs the poll reads while a quest waits (its field, the home convenience, the dungeon clear mark): the same values as
    /// <see cref="QuestInputs"/> for them, without the rest of its work.</summary>
    QuestButtonInputs StoryPollInputs()
    {
        var i = storyPollInputs;
        i.FieldId = xblockFieldId;
        i.HomeConvenience = Ms2Godot.Net.LiveSession.Instance?.OwnsHome == true;     // FUN_1418fd280
        i.DungeonClearMarked = dungeonClear.Marked;
        return i;
    }

    /// <summary>
    /// The button rules' inputs, read when a button list is built or a button is pressed: this field, and from the live
    /// session the entry of the field (OnRequestFieldEnter, scenestategame.cpp:2341-2343: the service type, the field kind
    /// and the instance id) and the party's match search.
    /// </summary>
    QuestButtonInputs QuestInputs()
    {
        var i = questInputs;
        int field = xblockFieldId;
        i.FieldId = field;
        // FUN_1409312f0 is false for a dead local player (unit_14092f420_accountsessionstate.cpp:971-986); offline there is no player to be dead
        i.LocalPlayerAlive = Ms2Godot.Net.LiveSession.Instance is not { } alive || !alive.Me.Dead;
        i.HasFieldData = true;
        i.DungeonClearMarked = dungeonClear.Marked;
        i.HomeConvenience = Ms2Godot.Net.LiveSession.Instance?.OwnsHome == true;     // FUN_1418fd280
        i.DirectQuestFindParty = Ms2.Ui.LobbyFeatures.IsEnabled(assets.Packs, Ms2.Ui.FeatureTable.Names[0xdc - 1]);
        if (i.FieldExists == null || questInputsField != field) { questInputsField = field; i.FieldExists = f => f == field; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var entry = live?.CurrentEntry;
        i.ServiceType = entry?.FieldType ?? 0;
        i.FieldKind = entry?.InstanceType ?? 0;
        i.InstanceId = entry?.InstanceId ?? 0;
        // DAT_1439f4a7c, the channel EnterGame / the server list set (uiserverlistdialog.cpp:618, :633), read by FUN_1409312f0
        // (the re-entry button); 0 offline
        i.Flag1439f4a7c = live != null && live.CurrentChannel != 0;
        // read through Instance at each call, so a new session after a reconnect is asked, not the first one
        i.IsMatchSearching = questMatchSearching ??= bit => Ms2Godot.Net.LiveSession.Instance?.Party.IsMatchSearching(bit) == true;
        return i;
    }

    int questInputsField = -1;
    Func<int, bool> questMatchSearching;

    /// <summary>The go-to requests of a quest window over its quest state.</summary>
    QuestGotoRequests QuestGoto(Func<IQuestState> state) => new()
    {
        Data = id => questTable?.Quest(id),
        State = state,
        Inputs = QuestInputs,
        Meta = () => fieldMeta ??= QuestMapGraph.SharedMeta(assets.Packs),
        Rooms = () => hudModel.Tables.DungeonRooms,
        Send = SendQuestRequest,
        StartPopupQuestTalk = q => World.NpcTalk.Current?.StartPopupQuestTalk(q),
        StoryTalk = id => storyTalks?.Button(id) == true,
    };

    /// <summary>Sends a go-to or dispatch request; with MS2_LIVE_PACKETS=1 its bytes are printed (one line per press).</summary>
    static void SendQuestRequest(Ms2.Net.Wire.IOutPacket p)
    {
        if (Ms2Godot.Net.LiveSession.LogPackets)
        {
            var w = new Maple2.PacketLib.Tools.ByteWriter();
            p.Write(w);
            GD.Print($"quest request sent: {p.Op} {Convert.ToHexString(w.Buffer, 0, w.Length)}");
        }
        Ms2Godot.Net.LiveSession.Instance?.SendTalk(p);
    }

    // ---- the dispatch box ----------------------------------------------------------------------------------------------

    QuestDispatchBoxes questDispatch;
    bool questDispatchArmed;
    Action unwatchQuestDispatch;

    /// <summary>
    /// The quest packets that set a story quest's m_7c (DecodeStart, Complete) on the live quest book. The box waits for the
    /// next one-second tick of CQuestManager::UpdateQuests; a timer runs only while one is pending.
    /// </summary>
    void WatchQuestDispatch()
    {
        if (unwatchQuestDispatch != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var tables = hudModel.Tables;
        questDispatch ??= new QuestDispatchBoxes
        {
            Data = id =>
            {
                try { return World.NpcTalk.ClientQuests(assets.Packs).Quest(id); }
                catch (Exception) { return null; }
            },
            Script = tables.QuestDispatchScript,
            MapName = id => tables.MapName(id) ?? "",
            ReplaceValueWords = t => tables.ReservedWords.ReplaceValueWords(t, hudModel.HasLocalPlayer ? hudModel.Player.Name : null),
            PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
            Send = SendQuestRequest,
            AllianceAcceptable = id => AllianceQuestOpen && allianceQuest.IsAcceptableQuest(id),
            AllianceCompletable = id => AllianceQuestOpen && allianceQuest.IsCompletableQuest(id),
        };
        var d = questDispatch;
        var talks = storyTalks = StoryTalksFor(live);
        talks.Reload(live.Quests.All.Select(q => q.Id).OrderBy(id => id));
        var accept = remoteAccept = RemoteAcceptFor(live);
        // OnQuest mode 4 sets m_levelDirty (questmanager_2.cpp:1045) and NotifyChangeMyLevel does (MarkLevelAndAvailableDirty :727-731)
        Action<int> started = id => { d.OnStarted(id); talks.Created(id); ArmQuestDispatch(); },
                    rewarded = id => { d.OnRewarded(id); accept.MarkLevelDirty(); ArmQuestDispatch(); },
                    removed = id => { d.OnRemoved(id); talks.Removed(id); };
        Action<int, int> levelChanged = (_, _) => accept.MarkLevelDirty();
        // OnQuest mode 5 with result 0 is RemoveQuest too (questmanager_2.cpp:1047-1050): the quest's m_7c goes with it
        Action<int, int> result = (id, code) => { if (code == 0) { d.OnRemoved(id); talks.Removed(id); } };
        // a replaced or dropped object (the mode 0x16 list, the daily / weekly drop) loses its m_7c; other quests keep theirs. A replaced
        // one (the list's quest is in the book) is a new object, so its m_78 is 1 again; a dropped one is gone
        Action<int> dropped = id =>
        {
            d.OnRemoved(id);
            if (live.Quests.Get(id) != null) talks.Created(id); else talks.Removed(id);
        };
        live.Quests.Started += started;
        live.Quests.Rewarded += rewarded;
        live.Quests.Removed += removed;
        live.Quests.ResultReceived += result;
        live.Quests.Dropped += dropped;
        live.OwnLevelChanged += levelChanged;
        unwatchQuestDispatch = () =>
        {
            live.OwnLevelChanged -= levelChanged;
            live.Quests.Started -= started;
            live.Quests.Rewarded -= rewarded;
            live.Quests.Removed -= removed;
            live.Quests.ResultReceived -= result;
            live.Quests.Dropped -= dropped;
        };
    }

    void UnwatchQuestDispatch()
    {
        unwatchQuestDispatch?.Invoke();
        unwatchQuestDispatch = null;
        storyTalks = null;
        remoteAccept = null;
    }

    /// <summary>The story quests' remote complete talks (<see cref="StoryQuestTalks"/>) over the live session's quest records.</summary>
    StoryQuestTalks StoryTalksFor(Ms2Godot.Net.LiveSession live)
    {
        Ms2Godot.Net.LiveQuestState state = null;
        return new StoryQuestTalks
        {
            Data = id =>
            {
                try { return World.NpcTalk.ClientQuests(assets.Packs).Quest(id); }
                catch (Exception) { return null; }
            },
            State = () => state ??= new Ms2Godot.Net.LiveQuestState(live.Quests, World.NpcTalk.ClientQuests(assets.Packs), live.GameSession, live.CharacterId,
                                                                    PlayerLevel, live.FieldId, null)
            { LevelSource = () => PlayerLevel, JobSource = () => live.Me.User?.JobCode, SubJobSource = () => live.Me.User?.Job, StampSource = live.HasStamp },
            Inputs = StoryPollInputs,
            HasTalk = (quest, step) => World.NpcTalk.HasQuestTalk(assets.Packs, quest, step),
            // the talk window is NpcTalk's; a refusal (a talk is open, no window) still spends m_78, as FUN_140d73970 does
            BeginTalk = (quest, npc, step) => World.NpcTalk.Current?.BeginTalkWithoutNpc(quest, npc, step) == true,
        };
    }

    /// <summary>The remote accept talk (<see cref="RemoteAcceptTalks"/>) over the live session: the table's kind 1 remote accept list, the
    /// field and the own home of the poll's inputs, the start rules on the session's state at the time of the walk, the accept talk 100.</summary>
    RemoteAcceptTalks RemoteAcceptFor(Ms2Godot.Net.LiveSession live) => new()
    {
        Ids = () => RemoteAcceptTable()?.RemoteAcceptQuestIds,
        Data = id => RemoteAcceptTable()?.Quest(id),
        Inputs = StoryPollInputs,
        // vfunc_1(id, 0): asked only for a quest of this field (or any field), at a fade-in, a level change or a completion
        CanStart = id => live.CanAskQuestStart && live.FieldId is int field && RemoteAcceptTable() is { } table
                         && live.QuestStartState(assets.Packs, table, field).CanStart(id),
        HasTalk = (quest, step) => World.NpcTalk.HasQuestTalk(assets.Packs, quest, step),
        BeginTalk = (quest, npc, step) =>
        {
            bool open = World.NpcTalk.Current?.BeginTalkWithoutNpc(quest, npc, step) == true;
            GD.Print($"quest: remote accept talk {quest} step {step} npc {npc}{(open ? "" : " refused")}");
            return open;
        },
    };

    QuestTable RemoteAcceptTable()
    {
        try { return World.NpcTalk.ClientQuests(assets.Packs); }
        catch (Exception) { return null; }
    }

    void ArmQuestDispatch()
    {
        if (questDispatchArmed || questDispatch is not { Pending: true } || !IsInsideTree()) return;
        questDispatchArmed = true;
        TreeTimers.After(GetTree(), 1.0, QuestDispatchTick);
    }

    void QuestDispatchTick()
    {
        questDispatchArmed = false;
        if (!IsInstanceValid(this) || questDispatch == null) return;
        // the sub-scene 0x620001d check: a field is shown, not its loading (fieldScene is never null after the HUD opens, so
        // the move's load between SwapField and WorldLoadComplete is what keeps m_7c waiting)
        // and no talk, cut scene or beauty shop over it: CStoryQuest::FUN_140d73960 needs GetSubSceneId() == 0x620001d (stringtable.cpp:248-273)
        int shown = questDispatch.Tick(StoryTalkSubScene());
        if (shown > 0) GD.Print($"quest dispatch: {shown} box(es) shown");
        ArmQuestDispatch();
    }
}
