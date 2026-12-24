using System;
using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>The event bundle's packets and game rule contexts: TaskEvent (CSceneStateGame::FUN_141736240 @0x141736240) and the snowman context.</summary>
public partial class LiveSession
{
    /// <summary>The running snowman event (CGameRule::GetSnowman), kept across fields, cleared with a new game scene.</summary>
    public readonly HeldEventContexts<SnowmanEvent> Snowmen = new(e => e.Id);

    /// <summary>The running bingo event (CGameEventValueBingo, set by GameEventBingoEvent's OnStart and cleared by its vfunc_6), kept across fields.</summary>
    public readonly HeldEventContexts<BingoEvent> Bingos = new(e => e.Id);

    /// <summary>What UIBingoEventDialog reads: the held event, the bag counts of its two marking items, the server time and the packet sender.</summary>
    public Ms2.Ui.BingoBoard BingoBoard => bingoBoard ??= new Ms2.Ui.BingoBoard
    {
        Event = () => Bingos.Current,
        ServerNow = () => ServerTime,
        ItemRank = id => Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).Items.Get(id)?.Rank ?? 0,
        ItemCount = (id, rank) => ItemCount(id, rank),   // GetItemCountByFilter (uibingoeventdialog.cpp:617): the items the character can use
        Send = SendEventBox,
    };
    Ms2.Ui.BingoBoard bingoBoard;

    /// <summary>What UIRouletteDialog keeps between its BonusGame packets (the twelve slots, the spins); the HUD sets <c>DialogOpen</c>.</summary>
    public Ms2.Ui.RouletteBoard Roulette => roulette ??= new Ms2.Ui.RouletteBoard { Send = SendEventBox };
    Ms2.Ui.RouletteBoard roulette;
    /// <summary>RecvOp::BonusGame (UIRouletteDialog::OnRoulettePacket @0x141ac5e70), after it was applied to <see cref="Roulette"/>.</summary>
    public event Action<RouletteMessage, bool> RouletteReceived;

    /// <summary>What UISnowmanEventDialog reads: the held event, its user values and the packet sender.</summary>
    public Ms2.Ui.SnowmanBoard SnowmanBoard => snowmanBoard ??= new Ms2.Ui.SnowmanBoard
    {
        Event = () => Snowmen.Current,
        Values = UserValues,
        ServerNow = () => ServerTime,
        Send = SendEventBox,
    };
    Ms2.Ui.SnowmanBoard snowmanBoard;

    /// <summary>The running item buff events (GameEventItemBuff), kept across fields.</summary>
    public readonly HeldEventContexts<ItemBuffEvent> ItemBuffs = new(e => e.Id);

    /// <summary>The running FinishPayback events (GameEventManagerCli::IsEnabled(L"FinishPayback")), kept across fields.</summary>
    public readonly HeldEventContexts<FinishPaybackEvent> FinishPaybacks = new(e => e.Id);
    /// <summary>GameEventManagerCli's held events per type name (IsEnabled), kept across fields.</summary>
    public GameEventStates EventStates => eventStates ??= NewEventStates();
    GameEventStates eventStates;

    GameEventStates NewEventStates()
    {
        var states = new GameEventStates { GuildChampionshipFeature = ChampionshipFeature };
        // GameEventGuildVsGameOpen::OnStart (gameevent.cpp:4632): CGuildManager::NotifyVsGameCanRegister
        states.GuildVsGameStarted += () => Guilds.NotifyVsGameCanRegister();
        return states;
    }
    /// <summary>CGameEventValueFestival's running festivals (GameEventFestival), kept across fields.</summary>
    public readonly HeldEventContexts<FestivalEvent> Festivals = new(e => e.Id);

    /// <summary>The GM's UgcMapCommendation events by key (CGameRule m_a08); the ranking dialog's home board reads key 1.</summary>
    public readonly UgcMapCommendationEvents UgcCommendations = new();
    /// <summary>CGameEventValueBattlePetSpawn's active battle pet spawn events (GameEventBattlePetSpawn), kept across fields.</summary>
    public readonly BattlePetSpawnEvents BattlePetSpawns = new();

    /// <summary>The running time run event (CGameRule::GetTimeRunEvent, set by TimeRunEvent's OnStart and cleared by its vfunc_6), kept across fields.</summary>
    public readonly HeldEventContexts<TimeRunEvent> TimeRuns = new(e => e.Id);
    /// <summary>The running burning level-up events (GameEventBurningLevelup) and the event the burning widget holds, kept across fields.</summary>
    public readonly Ms2.Ui.BurningLevelupEvents BurningLevelups = new();
    /// <summary>The running field effect events (GameEventFieldEffect) and CGameEventValueFieldEffect's slot, kept across fields;
    /// their start and end swap the current field's area effect (<see cref="WatchFieldEffectEvents"/>).</summary>
    public readonly Ms2.Ui.FieldEffectEvents FieldEffectEvents = new();
    /// <summary>The running game menu popup events (GameEventGameMenuPopup) and the game menu's text map they write (m_menuText),
    /// kept across fields; the HUD's game menu reads it (UpdateEventPopups).</summary>
    public readonly Ms2.Ui.GameMenuPopups GameMenuPopups = new();
    /// <summary>The running housing sale events (GameEventSaleHousing, CGameRule m_ad0); the cube palette asks it for sale prices.</summary>
    public readonly Ms2.Ui.SaleHousings SaleHousings = new();
    /// <summary>The running world map icon events (GameEventWorldmapIcon, WorldMapManager m_c8); the world map tiles read their event tags.</summary>
    public readonly Ms2.Ui.WorldmapEventIcons WorldmapEventIcons = new();
    /// <summary>The running custom trigger string events (GameEventCustomTriggerString); the HUD attaches the trigger string group.</summary>
    public readonly Ms2.Ui.CustomTriggerStrings CustomTriggerStrings = new();
    /// <summary>The string update events (GameEventUpdateString) and the rows they wrote; the HUD attaches its tables.</summary>
    public readonly Ms2.Ui.StringUpdates StringUpdates = new();
    /// <summary>The running on-time events (GameEventOntime) and their notice on the system mail popup.</summary>
    public Ms2.Ui.OntimeNotice Ontime => ontime ??= new Ms2.Ui.OntimeNotice(SystemMailNotify,
        () => UserValues.Has(0, Ms2.Ui.Hud.SystemMailNotifyDialogController.OnTimeValue), () => ServerTime);
    Ms2.Ui.OntimeNotice ontime;

    /// <summary>
    /// GameEventFieldEffect OnStart (@0x1403d37f0, gameevent.cpp:6262): when the event dresses the current field, SetAreaEffectName(its
    /// effect). vfunc_6 (@0x1403d3920, :6274): SetAreaEffectName(""), here the field's own map effect (see <see cref="Ms2.Ui.FieldEffectEvents"/>).
    /// Called once from the constructor.
    /// </summary>
    void WatchFieldEffectEvents()
    {
        FieldEffectEvents.Started += e =>
        {
            if (triggerField == null || !GodotObject.IsInstanceValid(triggerField)) return;
            if (Ms2.Ui.FieldEffectEvents.StartedAreaEffect(e, FieldId ?? 0) is { } effect) triggerField.ApplyAreaEffect(effect);
        };
        FieldEffectEvents.Ended += () =>
        {
            if (triggerField == null || !GodotObject.IsInstanceValid(triggerField)) return;
            triggerField.ApplyAreaEffect(Ms2.Ui.FieldEffectEvents.EndedAreaEffect(triggerField.MapEffectId));
        };
    }
    /// <summary>EventReward 0x0f / 0x11 for the running burning events (GameEventBurningLevelupCli::FUN_140ce7250 @0x140ce7250).</summary>
    public event Action<BurningLevelupReply> BurningLevelupReplied;
    /// <summary>The reward button's EventReward 0x0f (UIBurningEventWidgetDialog vfunc_86 @0x140c5a930).</summary>
    public void SendBurningLevelupReward(int eventId) => Send(new BurningLevelupRewardRequest(eventId));
    /// <summary>The running cash attendance events (GameEventCashAttend, gameeventcontext.cpp:497) the cash attendance dialog shows.</summary>
    public readonly HeldEventContexts<CashAttendEvent> CashAttends = new(e => e.Id);
    /// <summary>The running long term attendance event (CGameRule::GetLongTermAttendGift, GameEventLongTermAttendGift), kept across fields.</summary>
    public readonly HeldEventContexts<LongTermAttendEvent> LongTermAttends = new(e => e.Id);

    /// <summary>The running DTReward events (CUserEventManager::AddDTReward, set by GameEventDTReward's OnStart, removed by its vfunc_6), kept across fields.</summary>
    public readonly HeldEventContexts<DtRewardEvent> DtRewards = new(e => e.Id);

    /// <summary>What UIDTEventDialog reads: the held events, their user values and the server time (the level comes from the HUD).</summary>
    public Ms2.Ui.DtEventBoard DtEventBoard => dtEventBoard ??= new Ms2.Ui.DtEventBoard
    {
        Events = () => DtRewards.All,
        Values = UserValues,
        ServerNow = () => ServerTime,
    };
    Ms2.Ui.DtEventBoard dtEventBoard;

    /// <summary>The running rock paper scissors event (GameEventRpsCli, CGameRule's rps context), kept across fields.</summary>
    public readonly HeldEventContexts<RpsEvent> Rps = new(e => e.Id);

    /// <summary>What UIRpsEventDialog reads: the held event, its user values and the packet sender; the banner minigame hooks stay at their
    /// defaults (not in the game), see RpsEventDialogController's STILL-OPEN.</summary>
    public Ms2.Ui.RpsBoard RpsBoard => rpsBoard ??= new Ms2.Ui.RpsBoard
    {
        Event = () => Rps.Current,
        Values = UserValues,
        Send = SendEventBox,
    };
    Ms2.Ui.RpsBoard rpsBoard;

    /// <summary>The running gallery events (CGameRule::GetGallery), kept across fields.</summary>
    public readonly HeldEventContexts<GalleryEvent> Galleries = new(e => e.Id);
    /// <summary>The running epic restart event (CGameRule m_b30: SetEpicRestart on start, ClearEpicRestart on end); the game menu's restart entry reads it.</summary>
    public readonly HeldEventContexts<EpicRestartEvent> EpicRestarts = new(e => e.Id);

    /// <summary>CGameEventValueArcadeOpen (gameeventvalue.cpp:1771): running ArcadeOpen events, kept across fields.</summary>
    public readonly HeldEventContexts<ArcadeOpenEvent> ArcadeOpens = new(e => e.Id);

    /// <summary>CGameEventValueArcadeOpen::Get (@0x140429930, gameeventvalue.cpp:1771): true while an ArcadeOpen event for arcadeId runs.</summary>
    public bool IsArcadeOpen(int arcadeId)
    {
        foreach (var e in ArcadeOpens.All)
            if (e.ArcadeId == arcadeId) return true;
        return false;
    }

    /// <summary>The running collect item group events (CGameEventValueCollectItemGroup), kept across fields.</summary>
    public readonly HeldEventContexts<CollectItemGroupEvent> CollectItemGroups = new(e => e.Id);

    /// <summary>What UICollectItemGroupEventDialog reads: the held events, the user value 0x898, the bag and the worn equipment and gems.</summary>
    public Ms2.Ui.CollectItemGroupBoard CollectItemGroupBoard => collectItemGroupBoard ??= new Ms2.Ui.CollectItemGroupBoard
    {
        Events = () => CollectItemGroups.All,
        Values = UserValues,
        ItemCount = (id, rarity) => ItemCount(id, rarity),   // GetItemCountByFilter (uicollectitemgroupeventdialog.cpp:297): the items the character can use
        Worn = id => Me?.Equips?.Any(e => e.Id == id) == true || Me?.Gems?.Any(e => e.Id == id) == true,
        BagOnly = GameProfile?.IsGms2 == true,
        Send = SendEventBox,
        Throttle = Ms2.Ui.PacketThrottle.Global,
    };
    Ms2.Ui.CollectItemGroupBoard collectItemGroupBoard;

    /// <summary>PaybackManagerClient (the merat payback state), session-lived; its table loads with the game tables.</summary>
    public PaybackManager Payback => payback ??= MakePayback();
    PaybackManager payback;
    bool? paybackFeature;

    PaybackManager MakePayback()
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        return new PaybackManager
        {
            Table = tables.Payback,
            FeatureEnabled = PaybackFeature,
            EventHeld = () => FinishPaybacks.Current != null,
            ContentShutdown = () => ContentShutdown.IsShutdown(PaybackManager.ShutdownContentId),
            NotifyShutdown = id => SystemNoticeSink?.Invoke(tables.Common(id) ?? ""),
            ServerNow = () => ServerTime,
            Text = key => tables.Common(key) ?? key,
        };
    }

    /// <summary>Feature 0x109 (the merat payback), as UiModel.IsFeatureEnabled reads it.</summary>
    bool PaybackFeature() => paybackFeature ??= FeatureByName(PaybackManager.FeatureId);

    bool? championshipFeature;
    /// <summary>Feature 0x110, the one GameEventGuildChampionship::OnStart tests (gameevent.cpp:3111).</summary>
    bool ChampionshipFeature() => championshipFeature ??= FeatureByName(GameEventStates.GuildChampionshipFeatureId);

    /// <summary>A feature id's switch by its feature table name, as UiModel.IsFeatureEnabled reads it.</summary>
    static bool FeatureByName(int id)
    {
        try { return Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[id - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); return false; }
    }

    /// <summary>The Payback packet (PaybackManagerClient::OnPaybackPacket @0x140a8afb0, networkservice.cpp:717).</summary>
    void OnPayback(PaybackMessage m)
    {
        Payback.OnPacket(m);
        if (LiveCheck) GD.Print($"live: payback kind {m.Kind}: level {Payback.Level} merat {Payback.Merat}, {Payback.Products.Count} products");
    }

    /// <summary>The HUD's TaskEvent lines: the message and the running snowman event's title (null without one).</summary>
    public Action<TaskEventMessage, string> TaskEventSink;

    void OnTaskEvent(TaskEventMessage m)
    {
        string title = Snowmen.Current?.Title;
        TaskEventSink?.Invoke(m, title);
        if (LiveCheck) GD.Print($"live: task event type {m.Type} id {m.Id} rank {m.Rank}: {m.Items.Count} items{(m.Notice ? ", notice" : "")}{(m.Type == TaskEventMessage.Snowman ? $" snowman {title ?? "(none)"}" : "")}");
    }

    /// <summary>The water gun battle records of the field's PCs (PC::GetWaterGunInfo, WaterGunBattleInfo), by object id; cleared
    /// on FieldRemoveUser and field change. Consumed by <see cref="PcTeamOf"/> (PC::vfunc_116, pc.cpp:4501-4505) behind feature 0x10e.</summary>
    public readonly Dictionary<int, (bool Flag, int Value)> WaterGunInfos = new();
    bool? waterGunFeature;

    bool WaterGunFeatureEnabled()
    {
        if (waterGunFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.Skills.PvpInfo.WaterGunFeatureId - 1]); }
        catch (Exception e) { GD.Print($"live: water gun feature table unavailable ({e.Message})"); on = false; }
        waterGunFeature = on;
        return on;
    }

    /// <summary>PC::vfunc_116 (pc.cpp:4490-4507) for a PC in the field: its PvP point when set, else its hide-and-seek side when its
    /// record (HideAndSeek mode 0) is in a game, else its WaterGunBattleInfo team value when feature 0x10e is enabled and its flag
    /// is true, else 1 (<see cref="Ms2.Ui.Skills.PvpInfo.TeamWith"/>).</summary>
    public int PcTeamOf(int objectId, Ms2.Ui.Skills.PvpInfo pvp)
    {
        if (pvp.HasPoint) return pvp.Point;
        var hs = hideAndSeekRecords.Count > 0 && hideAndSeekRecords.TryGetValue(objectId, out var r) ? r
            : objectId == selfObject ? OwnHideAndSeek : null;
        bool wgOn = WaterGunInfos.TryGetValue(objectId, out var wg) && wg.Flag;
        return pvp.TeamWith(wgOn && WaterGunFeatureEnabled(), wgOn, wgOn ? wg.Value : 0, hs?.InGame == true, hs?.Team ?? 0);
    }

    /// <summary>PC::vfunc_116 for the local player.</summary>
    public int OwnPcTeam => PcTeamOf(selfObject, OwnPvp);

    /// <summary>CSceneStateGame::OnWaterGunSkill (@0x14173f280, scenestategame.cpp:6884): mode 0 stores a field PC's record (a missing PC
    /// does nothing), modes 1 and 2 add or remove a skill set of the own PC and apply what is left, as the ridee's skill set does
    /// (<see cref="OwnSkillSetOn"/>, <see cref="OwnSkillSetOff"/>); another PC's skill set does nothing (the MyPC cast fails).</summary>
    void OnWaterGunSkill(WaterGunSkillMessage m)
    {
        switch (m)
        {
            case WaterGunInfo i when PcInField(i.ObjectId):          // FindPCById (scenestategame.cpp:6892)
                WaterGunInfos[i.ObjectId] = (i.Flag, i.Value);
                break;
            case WaterGunSkillSet s when s.ObjectId == selfObject:
                if (s.On) OwnSkillSetOn(s.SkillSetId); else OwnSkillSetOff(s.SkillSetId);
                break;
        }
        if (LiveCheck) GD.Print($"live: water gun skill {m}");
    }
}
