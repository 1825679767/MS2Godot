using Godot;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The side popup talk (UISidePopupTalk, 0x4f57, uisidepopuptalk_1.cpp): the Trigger type 0x13 packet's popup
/// (CTriggerService::OnSidePopupTalk, triggerservice.cpp:683-705: the text through CServerString's trigger group), whose movie
/// loads with the first popup and stays for the HUD's life. The NpcNotice packet's mode 3 opens the same popup and its mode 0
/// shows a timed system line (CSceneStateGame::OnNpcNotice, scenestategame.cpp:9145-9215), both with the text through
/// CServerString's npc AI group (m_npcAi, stringNpcAi.xml).
/// </summary>
public partial class HudScene
{
    SidePopupTalkController sidePopup;     // kept across relayouts, as the client's object
    MovieDialog sidePopupMovie;
    MovieVideo sidePopupVideo;
    Action unwatchSidePopup;

    void SidePopupPane()
    {
        sidePopup ??= new SidePopupTalkController
        {
            LoadRequested = LoadSidePopup,
            UnloadRequested = UnloadSidePopup,
            ReplaceObjectAndValueWords = SidePopupWords(),
            SoundState = () => (GameOptions.Current.SoundOption.MuteAll, GameOptions.Current.SoundOption.MovieVolume),
            MinimapAndQuestGuideVisible = SetMinimapAndQuestGuideVisible,
            MoviePopupShown = () => sidePopupVideo?.Restart(),
            PlayVoice = voice =>
            {
                // CEffectService::PlayVoiceAt at the local player (pPlayer->vfunc_18, its position)
                if (fieldScene?.GetNodeOrNull<Node3D>("Player") is { } me) World.NpcTalk.PlayVoiceAt(voice, me.GlobalPosition);
                else NotApplied.Print($"side popup: voice {voice} has no player to play at");
                return 0;
            },
            SystemSound = key => { if (FieldAudio.Instance?.PlayUi(key) != true) NotApplied.Print($"side popup: system sound {key} is not played"); },
            ServerTime = () => Net.LiveSession.Instance?.ServerTime ?? 0,
            ToggleWeddingHallList = ToggleWeddingHallList,
            EnterWeddingHall = WeddingEnterHall,
            EnterFieldWar = () => Net.LiveSession.Instance?.SendEnterFieldWar(),
            Table = hudModel.Tables.SidePopupTalk,
            FieldId = () => Net.LiveSession.Instance?.FieldId ?? xblockFieldId,
            Quest = SidePopupQuest,
            ScriptText = hudModel.Tables.SidePopupScript,
            SystemWhisper = (npc, time, type, value) => systemWhisper.Add(npc, time, type, value),
        };
        bossNotice ??= BossNoticeFilter();
        systemWhisper ??= SystemWhisper();
        unwatchSidePopup?.Invoke();
        unwatchSidePopup = null;
        WatchWeddingManager();
        if (Net.LiveSession.Instance is { } live)
        {
            Action<Ms2.Net.Packets.TriggerSidePopup> on = p =>
            {
                string text = hudModel.Tables.ServerText(hudModel.Tables.TriggerStrings, p.Text, hudModel.HasLocalPlayer ? hudModel.Player.Name : null);
                sidePopup.ShowPopup(new SidePopupTalkParam(p.Kind, p.Name, p.Icon, p.NpcOrDuration, p.Sound, p.Script, text));
                LastTriggerSidePopupText = text;
            };
            live.SidePopupReceived += on;
            Action<Ms2.Net.Packets.NpcNotice> notice = NpcNotice;
            live.NpcNoticeReceived += notice;
            Action<Ms2.Net.Packets.SpecialNpcInfo> share = WorldShareInfo;
            live.WorldShareInfoReceived += share;
            // CSceneStateGame::OnFieldWar mode 0: the field war's popup, none without its FieldWarData row
            Action<Ms2.Net.Packets.FieldWarAnnounce> fieldWar = a =>
            {
                if (SidePopupTalkController.FieldWarParam(hudModel.Tables, a.Id, a.Expire) is { } p) sidePopup.ShowPopup(p);
                else if (Net.LiveSession.LiveCheck) GD.Print($"live: field war {a.Id} has no FieldWarData row");
            };
            live.FieldWarReceived += fieldWar;
            // CGuideActionSideNpcTalk::vfunc_3: a guide event's side NPC talk (Table/guide_popuptalk.xml and the like)
            Action<Ms2.Ui.Guide.GuideSideTalk> guideTalk = t => sidePopup.ShowPopup(SidePopupTalkController.GuideParam(t));
            live.GuideSideTalkRequested += guideTalk;
            // UIQuestEventListener slots 1, 3 and 2 (UISidePopupTalk's constructor adds it to the dispatcher)
            Action<int> started = sidePopup.OnQuestStarted, progress = sidePopup.OnQuestProgress, rewarded = sidePopup.OnQuestRewarded;
            live.Quests.Started += started;
            live.Quests.ProgressUpdated += progress;
            live.Quests.Rewarded += rewarded;
            // CQuestManager::OnQuest modes 0x22 / 0x23 (questmanager_2.cpp:1159-1171): the alliance dialog closes and the popup tells it
            Action<bool, int> allianceAll = (complete, alliance) =>
            {
                if (AllianceQuestOpen) allianceQuest.Close();
                sidePopup.ShowPopup(SidePopupTalkController.AllianceAllParam(hudModel.Tables, complete, alliance));
            };
            live.Quests.AllianceAllDone += allianceAll;
            unwatchSidePopup = () =>
            {
                live.SidePopupReceived -= on; live.NpcNoticeReceived -= notice; live.WorldShareInfoReceived -= share; live.FieldWarReceived -= fieldWar; live.GuideSideTalkRequested -= guideTalk;
                live.Quests.Started -= started; live.Quests.ProgressUpdated -= progress; live.Quests.Rewarded -= rewarded;
                live.Quests.AllianceAllDone -= allianceAll;
            };
        }
    }

    /// <summary>CQuestManager::vfunc_o10_3 for the side popup: the character's quest with its type, IsComplete and counts.</summary>
    SidePopupTalkController.QuestView SidePopupQuest(int id)
    {
        if (Net.LiveSession.Instance?.Quests.Get(id) is not { } q || SessionQuestTable().Quest(id) is not { } data) return null;
        return new SidePopupTalkController.QuestView(data.Type, QuestRules.IsComplete(data, q.State, q.Progress), q.Progress);
    }

    /// <summary>NotifyFadeInComplete: the loading screen is gone, the table's popup of the field shows (OnNotifyFadeInComplete
    /// @0x140e87ec0).</summary>
    public void SidePopupOnFadeIn() => sidePopup?.OnFadeInComplete();

    /// <summary>
    /// The NpcNotice modes the HUD shows (OnNpcNotice, scenestategame.cpp:9145-9215). Mode 0 (:9148-9155): the text through
    /// the npc AI group, shown by UISystemText::ShowTimedMessage as type 0xc for the packet's duration (FUN_141275360) and as a
    /// chat line of kind 0x14 (FUN_1412751b0). Mode 3 (:9176-9213): UISidePopupTalk::ShowPopup with the kind, name, icon, npc
    /// id, the text through the npc AI group, the sound and the script.
    /// </summary>
    void NpcNotice(Ms2.Net.Packets.NpcNotice n)
    {
        var strings = hudModel.Tables.NpcAiStrings;
        if (n.Mode == Ms2.Net.Packets.NpcNotice.Announce)
        {
            string text = hudModel.Tables.ServerText(strings, n.Text, hudModel.HasLocalPlayer ? hudModel.Player.Name : null);
            SystemText?.ShowTimedMessage(text, SystemTextController.AiWarning, n.Duration);
            ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
            LastNpcNoticeShown = $"announce '{text}' for {n.Duration} ms";
        }
        else if (n.Mode == Ms2.Net.Packets.NpcNotice.SidePopup && sidePopup != null)
        {
            string text = hudModel.Tables.ServerText(strings, n.Text, hudModel.HasLocalPlayer ? hudModel.Player.Name : null);
            sidePopup.ShowPopup(new SidePopupTalkParam(n.Kind, n.Name, n.Icon, n.NpcId, n.Sound, n.Script, text));
            LastNpcNoticeShown = $"side popup {n.Kind} illustration '{n.Icon}' '{text}'";
        }
    }

    BossNotice bossNotice;
    SystemWhisperNotice systemWhisper;

    /// <summary>OnWorldShareInfo mode 0 (scenestategame.cpp:9756-9784): the announced npc through the boss notice's checks to
    /// UISidePopupTalk (its BossRegen popup, else the whisper dialog's system whisper).</summary>
    void WorldShareInfo(Ms2.Net.Packets.SpecialNpcInfo n)
    {
        if (sidePopup == null || bossNotice == null) return;
        if (!bossNotice.Accept(n.NpcId, n.FieldId, out int type, out int value, out string rejected))
            LastBossNoticeShown = $"boss {n.NpcId} field {n.FieldId}: not announced ({rejected})";
        else
        {
            sidePopup.NotifyBoss(n.NpcId, n.Unk10, type, value);
            LastBossNoticeShown = $"boss {n.NpcId} field {n.FieldId} type {type} quest {value}: {sidePopup.LastNotify}";
        }
        if (Net.LiveSession.Instance is { } live) live.WorldShareInfoNotice = LastBossNoticeShown;
    }

    /// <summary>What the last boss notice did (the live run's report).</summary>
    internal string LastBossNoticeShown { get; private set; }

    /// <summary>The boss notice's game state: the npc table, the world map tiles, the visited fields, the field entry's
    /// type, the option, the quest log and the player's level.</summary>
    BossNotice BossNoticeFilter()
    {
        var npcs = World.FieldContents.Npcs(assets.Packs);
        return new BossNotice
        {
            BossNotify = id => npcs.Find(id) is { BossNotify: true },
            TilePublic = TileLoaded,
            Visited = id => IsVisitedField(id),
            SpecialField = () => (Net.LiveSession.Instance?.CurrentEntry?.FieldType ?? 0) != 0,
            DisplayOption = () => GameOptions.Current.StatusOption.DisplayBossMonsterNotify,
            TargetQuest = id => QuestLogSource() is { } log ? QuestCommon.NpcTargetQuest(log.Table, log.State, id) : 0,
            PlayerLevel = () => hudModel.HasLocalPlayer ? hudModel.Player.Level : null,
            NpcLevel = id => npcs.Find(id)?.Level,
            AbsLevel = hudModel.Tables.BossNotifyAbsLevel,
        };
    }

    /// <summary>The whisper dialog's (0x4e5e) system whisper: nothing while its movie is not loaded (FUN_1422dc2d0), else
    /// the movie's addSystemWhisper and the chat line.</summary>
    SystemWhisperNotice SystemWhisper()
    {
        var npcs = World.FieldContents.Npcs(assets.Packs);
        var words = hudModel.Tables.ReservedWords;
        return new SystemWhisperNotice
        {
            NpcDisplayName = words.NpcDisplayName,
            Portrait = id => npcs.Find(id) is { } row ? row.Portrait ?? "" : null,
            QuestTitle = id => QuestLogSource()?.Table is { } t && t.Quest(id) != null ? t.QuestTitle(id, true) : null,
            ReplaceValueWords = t => words.ReplaceValueWords(t, hudModel.HasLocalPlayer ? hudModel.Player.Name : null),
            Common = hudModel.Tables.Common,
            Loaded = () => whisperNotify is { Loaded: true },
            AddSystemWhisper = (id, portrait, text) => whisperNotify?.AddSystemWhisper(id, portrait, text),
            ChatLine = line => ChatLog.AddSystemLine(line, TalkKind.SystemNotice),
        };
    }

    /// <summary>What the last npc notice showed (the live run's report).</summary>
    internal string LastNpcNoticeShown { get; private set; }
    /// <summary>The text the last trigger side popup talk showed (the "$key$" through the trigger string group).</summary>
    internal string LastTriggerSidePopupText { get; private set; }

    /// <summary>The symbol the own name tag shows (the live run's report).</summary>
    internal ushort OwnTagSymbolScripted() => playerNameTag?.ShownSymbol ?? 0;

    /// <summary>CReservedWordTable::ReplaceObjectAndValueWords over the quest table's object words and the local player's name.</summary>
    Func<string, string> SidePopupWords()
    {
        var words = SessionQuestTable().Words;
        var reserved = hudModel.Tables.ReservedWords;
        return t => reserved.ReplaceValueWords(words.ReplaceObjectWords(t), hudModel.HasLocalPlayer ? hudModel.Player.Name : null);
    }

    /// <summary>UIHeadUpDisplay::vfunc_2: the movie loaded (its load complete adds the waiting popups).</summary>
    void LoadSidePopup()
    {
        if (sidePopupMovie != null) return;
        sidePopupMovie = new MovieDialog(assets, sidePopup, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(sidePopupMovie);
        sidePopupMovie.AddChild(sidePopupVideo = MovieVideo.ForSidePopup(sidePopupMovie, assets.Packs));
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 (@0x140e878f0, uisidepopuptalk_1.cpp:189): unload the movie on field leave (uiservice.cpp:890).</summary>
    void UnloadSidePopup()
    {
        if (sidePopupMovie == null) return;
        var m = sidePopupMovie;
        sidePopupMovie = null;
        sidePopupVideo = null;
        if (!IsInstanceValid(m)) return;
        m.Host.Unload();
        m.GetParent()?.RemoveChild(m);
        m.QueueFree();
    }

    /// <summary>SetMinimapAndQuestGuideVisible (@0x140e886f0): the minimap (0x4e29) and quest guide (0x4e43) entities' visible
    /// (UISwfEntity::vfunc_8), each set only when it differs.</summary>
    void SetMinimapAndQuestGuideVisible(bool visible)
    {
        foreach (var m in new[] { minimap, questGuide })
        {
            if (m == null || !IsInstanceValid(m) || m.Host.Entity == null) continue;
            if (Ms2.Avm2.Rt.ToBoolean(m.Host.Get(m.Host.Entity, "visible")) != visible) m.Host.SetVisible(m.Host.Entity, visible);
        }
    }

    void SidePopupUnwatch()
    {
        unwatchSidePopup?.Invoke();
        unwatchSidePopup = null;
        sidePopup?.Unload();
    }
}
