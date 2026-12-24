namespace Ms2.Ui.Hud;

/// <summary>
/// One popup's parameters (SidePopupTalkParam, placeholder/sidepopuptalkparam.h): the Trigger type 0x13 packet fills kind,
/// movie name, illust, the duration (m_nNpcId), voice, sound and the text (OnSidePopupTalk, triggerservice.cpp:683).
/// </summary>
public sealed record SidePopupTalkParam(int Kind, string Name, string Icon, int Duration, string Sound, string Script, string Text)
{
    /// <summary>m_str68 / m_str70 / m_str78 / m_strUserValue: the table popups' map tile, map name, expire and user value
    /// (none from a trigger).</summary>
    public string MapTile { get; init; } = "";
    public string MapName { get; init; } = "";
    public string Expire { get; init; } = "";
    public string UserValue { get; init; } = "";
    /// <summary>m_script: a table popup's string ids (stringSidePopupScript); AddPopup shows one picked at random instead of
    /// the text.</summary>
    public IReadOnlyList<int> Scripts { get; init; } = Array.Empty<int>();
    /// <summary>m_extra: named text values the popup movie reads (the wedding hall popup's groom, bride, hall, date, npc and weddingType).</summary>
    public IReadOnlyList<(string Key, string Value)> Extra { get; init; } = Array.Empty<(string, string)>();
}

/// <summary>
/// UISidePopupTalk (client/ms2/uisidepopuptalk_1.cpp, "SidePopupTalk", UI id 0x4f57, movie uisidepopuptalk on movie layer
/// 0x1a): the NPC speech popups at the screen side. A popup shown before the movie is loaded waits, and the load is asked
/// for (<see cref="LoadRequested"/>); the load complete adds the waiting ones (<see cref="ShowPopup"/>). A kind 1 popup
/// hides the minimap (0x4e29) and the quest guide (0x4e43) until the movie's onHideComplete of kind 1.
/// The world share info's boss notice (<see cref="NotifyBoss"/>) shows the table's boss regen popup, else the system whisper.
/// The quest events (UIQuestEventListener slots 1, 2 and 3: <see cref="OnQuestStarted"/>, <see cref="OnQuestRewarded"/>,
/// <see cref="OnQuestProgress"/>) and the field's fade-in (<see cref="OnFadeInComplete"/>, the table's map entry popup) show the
/// table's popups too.
/// The field war announce (<see cref="FieldWarParam"/>) is a kind 4 popup whose onEnterFieldWar sends SidePopup 1
/// (<see cref="EnterFieldWar"/>).
/// The wedding ticket popup's onEnterWeddingHall opens the hall list (0x4f96) for number 0, else sends the invitation
/// (<see cref="ToggleWeddingHallList"/>, <see cref="EnterWeddingHall"/>).
/// </summary>
public sealed class SidePopupTalkController : UiController
{
    /// <summary>The CQuest a quest event carries: its quest type (CQuest::GetQuestType), IsComplete and the progress counts
    /// (GetProgress(i), 0 past the counts it holds).</summary>
    public sealed record QuestView(int Type, bool Complete, IReadOnlyList<long> Progress)
    {
        public long ProgressAt(int i) => Progress != null && i >= 0 && i < Progress.Count ? Progress[i] : 0;
    }

    public const int UiId = 0x4f57;

    public override string Movie => "uisidepopuptalk";
    protected override string EntityMethod => "addPopup";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.PopupDialog;   // m_2c = 0x1a (uisidepopuptalk_1.cpp:63)
    public override string TypeName => "SidePopupTalk";      // GetTypeName (@0x140e87260)

    /// <summary>vfunc_2 (UIHeadUpDisplay's): the host loads the movie.</summary>
    public Action LoadRequested;
    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords.</summary>
    public Func<string, string> ReplaceObjectAndValueWords = s => s;
    /// <summary>CGameOption FUN_140d13c70: the sound state's mute flag and movie volume; null leaves "volume" unset.</summary>
    public Func<(bool Mute, float MovieVolume)?> SoundState;
    /// <summary>SetMinimapAndQuestGuideVisible (@0x140e886f0): the minimap and the quest guide shown or hidden.</summary>
    public Action<bool> MinimapAndQuestGuideVisible;

    /// <summary>A popup of kind 1 (a movie) was added: popupTalk stops the movie player and plays the movie again in the same call, so
    /// a movie shown again starts from its beginning (the host restarts its player).</summary>
    public Action MoviePopupShown;
    /// <summary>CEffectService::PlayVoiceAt at the local player: the effect id, 0 for none.</summary>
    public Func<string, int> PlayVoice;
    /// <summary>CEffectService FUN_1411a6060.</summary>
    public Action<int> StopEffect;
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> SystemSound;
    /// <summary>GetServerTime, in seconds.</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>vfunc_28 "onEnterFieldWar" (uisidepopuptalk_1.cpp:157): COutPacket SidePopup, Encode1(1), sent.</summary>
    public Action EnterFieldWar;

    /// <summary>m_table: Table/SidePopupTalk.xml.</summary>
    public SidePopupTalkTable Table = SidePopupTalkTable.Empty;
    /// <summary>WorldService::GetFieldId, the table popups' map check.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>CQuestManager::vfunc_o10_3: the quest the character has, null when none.</summary>
    public Func<int, QuestView> Quest = _ => null;
    /// <summary>GetTickCountMs2, in ms.</summary>
    public Func<long> Ticks = () => Environment.TickCount64;
    /// <summary>CStringTable::FUN_141811980(0x44, id): stringSidePopupScript's text.</summary>
    public Func<int, string> ScriptText = _ => "";
    /// <summary>GetRandomRange(count, 0): an index below the count.</summary>
    public Func<int, int> RandomIndex = n => Random.Shared.Next(n);
    /// <summary>UIWhisperNotifyDialog (0x4e5e) AddSystemWhisper(info, type, value): the npc, the notice's time, the type and
    /// value of the option check (<see cref="BossNotice.Check"/>).</summary>
    public Action<int, long, int, int> SystemWhisper;

    readonly Dictionary<int, long> lastTick = new();
    /// <summary>What the last <see cref="NotifyBoss"/> did: "throttled", "popup" or "system whisper".</summary>
    public string LastNotify { get; private set; }       // m_lastTick: per npc, the tick of its last notice
    readonly List<SidePopupTalkParam> pending = new();      // m_pending
    readonly Dictionary<int, int> voices = new();           // m_voices: the voice key's effect

    /// <summary>The members of the last addPopup, for checks.</summary>
    public IReadOnlyDictionary<string, object> LastPopup { get; private set; }
    public int Pending => pending.Count;
    /// <summary>m_pending: the popups that wait for the movie.</summary>
    public IReadOnlyList<SidePopupTalkParam> PendingPopups => pending;

    /// <summary>OnLoadComplete (@0x140e872b0): UIHeadUpDisplay's, the voices forgotten, then the waiting popups added.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        voices.Clear();
        foreach (var p in pending) AddPopup(p);
        pending.Clear();
    }

    /// <summary>vfunc_43 (@0x140e87370): UIHeadUpDisplay's, then the entity at align (5, 0, 0).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host.Entity != null) Host.Align(Host.Entity, 5, 0, 0);
    }

    /// <summary>onEnterWeddingHall with no wedding number (CUIService::ToggleDialog(0x4f96)) and with one (WeddingManager::SendInvitation).</summary>
    public Action ToggleWeddingHallList;
    public Action<ulong> EnterWeddingHall;

    /// <summary>
    /// WeddingManager::RefreshTickets (@0x141b89... weddingmanager.cpp:927): no ticket in sight shows nothing; kind 5 with 30000 in the npc slot and
    /// the field war script as sound. One ticket: its package and hall must be known; the expire text is the start time (ticket time plus
    /// 15 minutes), the user value the wedding number, the extras groom, bride, hall (map name of the day or night field), date, npc (the hall's
    /// planner picture) and weddingType 1. Several tickets: npc "Chloris" and weddingType 2.
    /// </summary>
    public static SidePopupTalkParam WeddingParam(IReadOnlyList<KeyValuePair<ulong, Ms2.Net.Packets.WeddingHallTicket>> tickets, WeddingHallTable halls,
        Func<int, string> hallName, Func<long, string> date)
    {
        if (tickets.Count == 0) return null;
        const int Npc = 30000;
        if (tickets.Count > 1)
            return new SidePopupTalkParam(WeddingKind, "", "", Npc, "", FieldWarScript, "") { Extra = new[] { ("npc", "Chloris"), ("weddingType", "2") } };
        var (id, t) = (tickets[0].Key, tickets[0].Value);
        if (halls.Find(t.PackageId, t.HallId) is not { } hall) return null;
        return new SidePopupTalkParam(WeddingKind, "", "", Npc, "", FieldWarScript, "")
        {
            Expire = (t.Time + 15 * 60).ToString(System.Globalization.CultureInfo.InvariantCulture),
            UserValue = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Extra = new[]
            {
                ("groom", t.Groom), ("bride", t.Bride), ("hall", hallName(halls.FieldId(t.PackageId, t.HallId, WeddingHallTable.IsNight(t.Time)))),
                ("date", date(t.Time)), ("npc", hall.Illust ?? ""), ("weddingType", "1"),
            },
        };
    }

    /// <summary>The script CSceneStateGame::OnFieldWar sets (DAT_143ae7a20) and its icon, kind and npc slot.</summary>
    public const string FieldWarScript = "System_FieldWar", FieldWarIcon = "Neirin_normal";
    public const int FieldWarKind = 4, WeddingKind = 5, FieldWarDuration = 30000;

    /// <summary>
    /// CGuideActionSideNpcTalk::vfunc_3 (@0x141386360, guideaction.cpp:1379-1393): a guide event's side NPC talk as a popup of
    /// its ui type, usm movie, the one script id (picked by AddPopup from stringSidePopupScript), illust, duration (3000 by
    /// default), voice and sound; the action's npcID is not read (vfunc_2 @0x141386250).
    /// </summary>
    public static SidePopupTalkParam GuideParam(Ms2.Ui.Guide.GuideSideTalk talk) =>
        new(talk.Kind, talk.Usm ?? "", talk.Illust ?? "", (int)talk.Duration, talk.Voice ?? "", talk.Sound ?? "", "")
        { Scripts = talk.ScriptIds ?? Array.Empty<int>() };

    /// <summary>
    /// CSceneStateGame::OnFieldWar mode 0 (@0x14173dfd0, scenestategame.cpp:9102-9124): the field war's FieldWarData row (none:
    /// no popup, null), then kind 4, icon "Neirin_normal", 30000 in the npc slot, script "System_FieldWar", the text
    /// s_fieldwar_sidepopup_script with the map name of the row's uiFieldID (CStringTable 3), that map name, the map tile
    /// "{WORLDMAP_TILE_PATH}{uiFieldID:08d}.png" (CommonResource +0xd0) and the expire time (server unix seconds; getExpireDuration subtracts the server time) as the
    /// expire text.
    /// </summary>
    public static SidePopupTalkParam FieldWarParam(GameTables tables, int fieldWarId, long expire)
    {
        if (tables?.FieldWars.Get(fieldWarId) is not { } row) return null;
        string map = tables.MapName(row.UiFieldId) ?? "";
        string text = Ms2.Quest.ClientFormat.Format(tables.Common("s_fieldwar_sidepopup_script") ?? "", map);
        return new SidePopupTalkParam(FieldWarKind, "", FieldWarIcon, FieldWarDuration, "", FieldWarScript, text)
        {
            MapName = map,
            MapTile = tables.CommonResource("WORLDMAP_TILE_PATH") + row.UiFieldId.ToString("D8", System.Globalization.CultureInfo.InvariantCulture) + ".png",
            Expire = expire.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// CQuestManager::OnQuest modes 0x22 and 0x23 (@0x1416cbd90, questmanager_2.cpp:1159-1171): kind 0, the alliance's picture
    /// (CommonResource +0x5b8, commonresource.cpp:255; "allinace" is the client's spelling), 3000 in the npc slot and the common
    /// string s_quest_alliance_accept_all_{name} or s_quest_alliance_complete_all_{name}.
    /// </summary>
    public static SidePopupTalkParam AllianceAllParam(GameTables tables, bool complete, int alliance)
    {
        string name = FameTable.AllianceName(alliance);
        return new SidePopupTalkParam(0, "", tables.CommonResource("allinace_sidepopup_illust_" + name) ?? "", 3000, "", "",
            tables.Common((complete ? "s_quest_alliance_complete_all_" : "s_quest_alliance_accept_all_") + name) ?? "");
    }

    /// <summary>ShowPopup (@0x140e879a0): without the movie the popup waits and the load is asked for, else it is added.</summary>
    public void ShowPopup(SidePopupTalkParam p)
    {
        if (away && p.Kind is FieldWarKind or WeddingKind)
        {
            waiting.RemoveAll(w => w.Kind == p.Kind);
            waiting.Add(p);
            return;
        }
        if (Host?.Entity == null)
        {
            pending.Add(p);
            LoadRequested?.Invoke();
        }
        else AddPopup(p);
    }

    /// <summary>
    /// vfunc_1 (@0x140e87da0), the UIWorldShareInfoEventListener: a notice of an npc noticed in the last 60 s
    /// (FUN_140e88690 @0x140e88690) is dropped, else the tick is kept and the table's BossRegen popup of the npc
    /// (<see cref="SidePopupTalkTable.Find"/>) is shown, else the whisper dialog's system whisper.
    /// </summary>
    public void NotifyBoss(int npcId, long time, int type, int value)
    {
        long now = Ticks();
        if (lastTick.TryGetValue(npcId, out long tick) && unchecked((uint)(now - tick)) <= 60000)
        {
            LastNotify = "throttled";
            return;
        }
        lastTick[npcId] = now;
        if (Table.Find(SidePopupTalkTable.BossRegen, unchecked((uint)npcId), FieldId()) is { } row)
        {
            LastNotify = "popup";
            ShowPopup(row.Param);
        }
        else
        {
            LastNotify = "system whisper";
            SystemWhisper?.Invoke(npcId, time, type, value);
        }
    }

    /// <summary>The quest slots UIQuestEventDispatcher::vfunc_1/2/3 (@0x141aa88e0, @0x141aa8a30, @0x141aa8b70) call this
    /// listener's: the quest types 3, 4, 5, 7 and 10 go to their own slots (8, 9, 10, 11, 12) instead.</summary>
    static bool TakesQuestSlot(int type) => type is not (3 or 4 or 5 or 7 or 10);

    /// <summary>The table's QuestProgress condition (FUN_140e8dea0 @0x140e8dea0): the quest exists and each of its counts
    /// equals the arg at the same index.</summary>
    bool ProgressMatches(uint key, IReadOnlyList<int> args)
    {
        if (Quest((int)key) is not { } q) return false;
        for (int i = 0; i < args.Count; i++)
            if (q.ProgressAt(i) != args[i]) return false;
        return true;
    }

    /// <summary>CQuest::IsComplete of the quest the QuestSatisfied condition names (@0x140e8da80); false when the character
    /// has none.</summary>
    bool QuestComplete(uint key) => Quest((int)key) is { Complete: true };

    /// <summary>The kind's popup of the quest, shown when the table has one.</summary>
    void ShowQuestPopup(int kind, int quest)
    {
        if (Table.Find(kind, unchecked((uint)quest), FieldId(), ProgressMatches) is { } row) ShowPopup(row.Param);
    }

    /// <summary>vfunc_o178_1 (@0x140e87a40), a quest the server started: its QuestAccept popup, then its QuestSatisfied one
    /// when the quest is complete already.</summary>
    public void OnQuestStarted(int quest) => OnQuestAcceptedOrProgress(quest, SidePopupTalkTable.QuestAccept);

    /// <summary>vfunc_o178_3 (@0x140e87ba0), a quest's progress: its QuestProgress popup, then its QuestSatisfied one when
    /// the quest is complete.</summary>
    public void OnQuestProgress(int quest) => OnQuestAcceptedOrProgress(quest, SidePopupTalkTable.QuestProgress);

    void OnQuestAcceptedOrProgress(int quest, int kind)
    {
        if (Quest(quest) is not { } q || !TakesQuestSlot(q.Type)) return;
        ShowQuestPopup(kind, quest);
        if (q.Complete) ShowQuestPopup(SidePopupTalkTable.QuestSatisfied, quest);
    }

    /// <summary>vfunc_o178_2 (@0x140e87d00), a quest rewarded: its QuestComplete popup.</summary>
    public void OnQuestRewarded(int quest)
    {
        if (Quest(quest) is not { } q || !TakesQuestSlot(q.Type)) return;
        ShowQuestPopup(SidePopupTalkTable.QuestComplete, quest);
    }

    /// <summary>OnNotifyFadeInComplete (@0x140e87ec0): the field's loading screen is gone; the table's popup of the field
    /// (FindByMap) is shown.</summary>
    public void OnFadeInComplete()
    {
        if (Table.FindByMap(FieldId(), ProgressMatches, QuestComplete) is { } row) ShowPopup(row.Param);
    }

    /// <summary>
    /// AddPopup (@0x140e88010): a table popup's text is one of its scripts at random (GetRandomRange, CStringTable 0x44),
    /// a trigger's (no scripts) its own; the text through ReplaceObjectAndValueWords, then addPopup with
    /// type, movie, msg, illust, duration, voice, sound, mapTile, mapName, expire, userValue and the volume (0 when muted);
    /// kind 1 hides the minimap and the quest guide.
    /// </summary>
    void AddPopup(SidePopupTalkParam p)
    {
        string text = p.Scripts.Count > 0 ? ScriptText(p.Scripts[RandomIndex(p.Scripts.Count)]) ?? "" : p.Text;
        string msg = ReplaceObjectAndValueWords(text ?? "") ?? "";
        var members = new Dictionary<string, object>
        {
            ["type"] = p.Kind,
            ["movie"] = p.Name ?? "",
            ["msg"] = msg,
            ["illust"] = p.Icon ?? "",
            ["duration"] = p.Duration,
            ["voice"] = p.Sound ?? "",
            ["sound"] = p.Script ?? "",
            ["mapTile"] = p.MapTile,
            ["mapName"] = p.MapName,
            ["expire"] = p.Expire,
            ["userValue"] = p.UserValue,
        };
        foreach (var (k, v) in p.Extra) members[k] = k is "groom" or "bride" ? ShownName(v) : v;        // m_extra, after the fixed members
        if (SoundState?.Invoke() is { } s) members["volume"] = (double)(s.Mute ? 0f : s.MovieVolume);
        LastPopup = members;
        var obj = Host.Obj(members.Select(kv => (kv.Key, kv.Value)).ToArray());
        Host.Invoke(Host.Entity, "addPopup", obj);
        if (p.Kind == 1) { MoviePopupShown?.Invoke(); MinimapAndQuestGuideVisible?.Invoke(false); }
    }

    /// <summary>vfunc_28 (@0x140e87420): onHideComplete, onPlayVoice, onPlaySound and the two enter buttons.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onHideComplete", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 0 && Arg.Int(args, 0) == 1) MinimapAndQuestGuideVisible?.Invoke(true);
            return true;
        }
        if (name.Equals("onPlayVoice", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 0)
            {
                int key = Arg.Int(args, 0);
                if (voices.TryGetValue(key, out int effect))
                {
                    StopEffect?.Invoke(effect);
                    voices[key] = 0;
                }
                string voice = Arg.Str(args, 1);
                if (voice.Length != 0 && PlayVoice != null) voices[key] = PlayVoice(voice);
            }
            return true;
        }
        if (name.Equals("onPlaySound", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 0) SystemSound?.Invoke(Arg.Str(args, 1));
            return false;          // the client's branch falls through to return 0
        }
        if (name.Equals("onEnterFieldWar", StringComparison.OrdinalIgnoreCase))
        {
            EnterFieldWar?.Invoke();
            return false;          // the client's branch falls through to return 0
        }
        if (name.Equals("onEnterWeddingHall", StringComparison.OrdinalIgnoreCase))
        {
            // @0x140e87420: the number as text; 0 toggles the hall list dialog (0x4f96), else WeddingManager::SendInvitation(number).
            if (args.Length > 0)
            {
                ulong.TryParse(Convert.ToString(args[0], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out ulong id);
                if (id == 0) ToggleWeddingHallList?.Invoke(); else EnterWeddingHall?.Invoke(id);
            }
            return false;
        }
        return false;
    }

    /// <summary>vfunc_45 (@0x140e87f50): getExpireDuration, the expire time (a number text) less the server time.</summary>
    public override object GetUserValue(string name, object[] args)
    {
        if (name != "getExpireDuration") return null;
        long.TryParse(Arg.Str(args, 0), out long expire);
        return (int)(expire - ServerTime());
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 (@0x140e878f0, uisidepopuptalk_1.cpp:189): the host unloads the movie on field leave (uiservice.cpp:890).</summary>
    public Action UnloadRequested;

    bool away;
    readonly List<SidePopupTalkParam> waiting = new();

    /// <summary>Port extension: a phone put the movie away, for its menu, map or open chat. The popups run on unseen, but one with an
    /// entry button that comes meanwhile waits: the newest of its kind shows when the movie is back, unless its time is over.</summary>
    public bool Away
    {
        get => away;
        set
        {
            if (away == value) return;
            away = value;
            if (away || waiting.Count == 0) return;
            var back = waiting.ToArray();
            waiting.Clear();
            foreach (var p in back) if (!long.TryParse(p.Expire, out long expire) || expire > ServerTime()) ShowPopup(p);
        }
    }

    /// <summary>vfunc_3 (@0x140e878f0): UIHeadUpDisplay's unload, the minimap and quest guide shown, every voice stopped.</summary>
    public void Unload()
    {
        pending.Clear();
        waiting.Clear();
        UnloadRequested?.Invoke();
        MinimapAndQuestGuideVisible?.Invoke(true);
        foreach (var e in voices.Values) StopEffect?.Invoke(e);
        voices.Clear();
    }

    static class Arg
    {
        public static int Int(object[] a, int i) => i < a.Length ? (int)Avm2.Rt.ToNumber(a[i]) : 0;
        public static string Str(object[] a, int i) => i < a.Length && a[i] != null ? Avm2.Rt.ToString(a[i]) : "";
    }
}
