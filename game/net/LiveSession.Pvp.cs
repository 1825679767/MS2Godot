using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The Pvp packet's field part (CSceneStateGame::OnPvp @0x141732350, scenestategame.cpp:4986) and PlayerKillNotice
/// (OnPlayerKillNotice @0x141733850, :4344, shown by the HUD).
/// <para>Applied: 'd' (the PC's point, team and mode), 'e' (the own win / lose pose), 'f' (CPVPManager::Clear) and the
/// field ranking 0x67-0x6a (<see cref="PvpRanking"/>, the 0x69 kill notice through the HUD). Read and held in
/// <see cref="PvpManager"/>: 9, 10, 11 (the arena state and selection), 12 (the wait times) and the rank duel modes 0xe-0x17
/// (state, own record, history); the arena modes then go to <see cref="PvpArenaChanged"/> and the ranking modes to
/// <see cref="PvpRankingChanged"/> (the HUD's arena, ranking and result dialogs, notices and boxes,
/// <see cref="Ms2.Ui.Hud.PvpFieldDialogs"/>). Read and handed to <see cref="PvpDialogMessageReceived"/>: 4 (the HUD's target guild box),
/// 0x11 (the HUD's arena field box), 'r', 'u', the rank duel result and banners, and the team tables 0x6b-0x71; TeamPvp (0x9A) to
/// <see cref="TeamPvpReceived"/>.</para>
/// <para>The team tables (<see cref="Ms2.Ui.Skills.PvpTeamTables"/>) take 0x6c and 0x6d before the HUD's team dialogs; 'f' clears
/// them with the ranking. The KMS fork sends the rank duel own record and history (modes 0x16 and 0x17) at login, which the
/// game menu's arena entry then shows in the lobby; the other modes come only from the pvpmode live step, which drives them through this receive path.</para>
/// </summary>
public partial class LiveSession
{
    /// <summary>A PlayerKillNotice (the kill log dialog, its chat lines and the streak notice).</summary>
    public event System.Action<PlayerKillNotice> PlayerKillNoticeReceived;

    /// <summary>The own PC's CPvPInfo (FieldAddUser's, then Pvp 'd').</summary>
    public Ms2.Ui.Skills.PvpInfo OwnPvp => new(Me.PvpPoint, Me.PvpTeam, Me.PvpMode);

    /// <summary>The local player as a hit candidate (the HUD's: id, party, PvP point and team, buff bits), for the other
    /// players' relation to it (<see cref="RemoteLayer"/>'s name tag colour); null without a HUD.</summary>
    public System.Func<Ms2.Ui.Skills.HitCandidate> OwnPcRelation;

    /// <summary>Pvp 0x69 (Unk_PvpTimer::OnMessage, unit_141017950_pvprankinglist.cpp:179-186): the string id and the name
    /// for FormatStringId; the HUD shows it as a system notice of type 4 and plays System_KillSlayer.</summary>
    public event System.Action<PvpKillNotice> PvpKillNoticeReceived;

    /// <summary>The Pvp modes the manager does not end with: 4 and 0x11 (the HUD's boxes), the rank duel modes, the guild battle
    /// 'r' / 'u' and the team modes 0x6b-0x71 (0x6c / 0x6d after the team tables took them), for the HUD's dialogs.</summary>
    public event System.Action<PvpMessage> PvpDialogMessageReceived;

    /// <summary>Pvp 9, 10, 11 and 12 after <see cref="PvpManager"/> took them, with the arena state before (mode 10's line shows only
    /// when it was 1).</summary>
    public event System.Action<PvpMessage, int> PvpArenaChanged;

    /// <summary>Pvp 0x67 and 0x6a after the ranking took them, with the row's rank before and after; 0x68 with its rank twice.</summary>
    public event System.Action<PvpMessage, int, int> PvpRankingChanged;

    /// <summary>A TeamPvp packet (UIPvPGuildTeamDialog::vfunc_79, uipvpguildteamdialog.cpp:230).</summary>
    public event System.Action<TeamPvpMessage> TeamPvpReceived;

    /// <summary>The last guild a guild battle pointed at (Pvp 4: m_targetGuildId and m_targetGuildName), 0 and null before.</summary>
    public (long Id, string Name) PvpTargetGuild { get; private set; }

    Ms2.Ui.Skills.PvpManager pvpManager;
    /// <summary>CPVPManager (pvpmanager.h:140): the arena state and selection, the wait times, the rank duel and the field ranking.</summary>
    public Ms2.Ui.Skills.PvpManager PvpManager => pvpManager ??= NewPvpManager();

    Ms2.Ui.Skills.PvpManager NewPvpManager()
    {
        var m = new Ms2.Ui.Skills.PvpManager(PvpRanking);
        // AddOrUpdateEntry's FUN_141bd1530: the own PC or another field player, its name, sub job and PvP point
        m.Teams.FieldPc = id => OwnFieldCharacterId == id ? (Me.User.Name ?? "", Me.User.Job, Me.PvpPoint) : remote?.PvpRowOfCharacter(id);
        return m;
    }

    Ms2.Ui.Skills.PvpRankingList pvpRanking;
    /// <summary>CPVPManager's field ranking (Unk_PvpTimer): Pvp 0x67, 0x68 and 0x6a fill it, 'f' empties it.</summary>
    public Ms2.Ui.Skills.PvpRankingList PvpRanking => pvpRanking ??= new Ms2.Ui.Skills.PvpRankingList
    {
        FieldPcName = id => Me.User != null && id == Me.User.CharacterId && selfObject >= 0 ? Me.User.Name : remote?.NameOfCharacter(id),
        OwnMode = () => Me.User != null && selfObject >= 0 ? Me.PvpMode : null,
        OneOrder = () => game?.Profile?.IsGms2 == true,
    };

    /// <summary>WorldService::FUN_141bd1530(character id) then PC::GetSubJob: the own PC's or another field player's job code, null
    /// when the character is not in the field (the ranking and result dialogs' job icons).</summary>
    public int? FieldPcSubJob(long characterId) =>
        Me.User != null && characterId == Me.User.CharacterId && selfObject >= 0 ? Me.User.Job : remote?.SubJobOfCharacter(characterId);

    /// <summary>WorldService::FUN_141bd1530(character id) then FUN_141028be0(id, PC::FUN_1416612e0, 1, ""): the profile picture path
    /// of the own PC or another field player, null when the character is not in the field (the rank duel result's profiles).</summary>
    public string FieldPcProfileUrl(long characterId)
    {
        string picture = Me.User != null && characterId == Me.User.CharacterId && selfObject >= 0 ? Me.User.Picture ?? ""
            : remote?.PictureOfCharacter(characterId);
        return picture == null ? null : ProfileImageService.Images.Path(characterId, picture, true);
    }

    /// <summary>WorldService::FUN_141bd1530(character id) for the observer dialog's fighters (UIPvPObserverDialog::FUN_141a91b40):
    /// the PC's name (vfunc_77), job (GetSubJob), profile path and whether it is hostile to the local player (MyPC::vfunc_122,
    /// false for the own PC); null when the character is not in the field.</summary>
    public Ms2.Ui.Hud.ObserverFighter? PvpObserverFighter(long characterId)
    {
        if (OwnFieldCharacterId == characterId)
            return new(Me.User.Name ?? "", Me.User.Job, FieldPcProfileUrl(characterId) ?? "", false);
        if (remote?.NameOfCharacter(characterId) is not { } name) return null;
        return new(name, remote.SubJobOfCharacter(characterId) ?? 0, FieldPcProfileUrl(characterId) ?? "",
            remote.HostileOfCharacter(characterId) ?? false);
    }

    /// <summary>WorldService::FUN_141bd1530(character id) for the guild battle dialog's slots (UIPvPGuildTeamDialog::ShowRound):
    /// the own PC (its guild is the own guild) or another field player; null when the character is not in the field.</summary>
    public Ms2.Ui.Hud.GuildBattlePc? GuildBattlePc(long characterId)
    {
        if (OwnFieldCharacterId == characterId)
        {
            var hud = Ms2Godot.Ui.StubHudData.Instance.Player;
            return new(characterId, Me.User.Name ?? "", Guilds.GuildName, Me.User.Job, hud.HpCurrent, hud.HpMax);
        }
        return remote?.GuildBattlePcOfCharacter(characterId);
    }

    /// <summary>WorldService::FUN_141bd1420 / FindProxyObjectByName over the other players: the field player of this name, null
    /// when none is here.</summary>
    public UserBlock OtherUserInFieldByName(string name) =>
        remote?.Tracker.Snapshot().FirstOrDefault(a => a.Add?.User?.Name == name)?.Add.User;

    /// <summary>Guild 0x7a (FUN_1413c4870, guildmanager.cpp:2698): the vs game result's two guilds for
    /// UIPvPGuildTeamResultDialog::SetVsGameResult.</summary>
    public event Action<IReadOnlyList<(long GuildId, string Name, string Mark, int Score)>> GuildVsGameResultReceived;

    internal void RaiseGuildVsGameResult(GuildMessage m)
    {
        if (m.Type == 0x7a) GuildVsGameResultReceived?.Invoke(m.VsGameGuilds);
    }

    /// <summary>The PCBase state flag Pvp 0x13 holds on the local player (AddStateFlags(1)).</summary>
    public const uint RankDuelStateFlag = 1;

    /// <summary>The own character id while the own PC is in the field (WorldService::GetLocalPlayer, then its id), else null.</summary>
    public long? OwnFieldCharacterId => Me.User != null && selfObject >= 0 ? Me.User.CharacterId : null;

    /// <summary>The character id of a field PC by its object id (PC::FUN_141656a80), 0 when the object is no PC here.</summary>
    public long CharacterIdOfObject(int objectId) =>
        objectId == selfObject && Me.User != null ? Me.User.CharacterId : remote?.Tracker.CharacterIdOf(objectId) ?? 0;

    /// <summary>Fills <paramref name="into"/> with observable other-player proxies for StateObserver (0 B allocation).</summary>
    public void FillObservableProxies(System.Collections.Generic.List<Ms2.Ui.Hud.ObservableProxy> into) =>
        remote?.FillObservableProxies(into);

    /// <summary>Client-space position (z up) of another field player by character id (StateObserver::FUN_140ac48e0), null when absent.</summary>
    public System.Numerics.Vector3? PcClientPositionOfCharacter(long characterId) =>
        remote?.ClientPositionOfCharacter(characterId);

    /// <summary>Zero-allocation snapshot of another field player for UIMinimapDialog::RefreshOtherPlayer.</summary>
    public (bool Found, int StateId, Ms2.Ui.Skills.PvpInfo Pvp, bool BuffHidden, bool Dead) MinimapPcInfo(int objectId) =>
        remote?.MinimapPcInfo(objectId) ?? default;

    /// <summary>CPVPManager::SendCancelRequest with the own PC's dead flag and the field (the arena join: the arena dialog's join
    /// button and the matched box's yes).</summary>
    public void SendPvpCancelRequest(Ms2.Formats.World.IndividualArenaTable arenas, System.Action<int> showCommonBox) =>
        PvpManager.SendCancelRequest(Me.User != null && selfObject >= 0 ? Me.Dead : null, FieldId, arenas, showCommonBox, Send);

    /// <summary>CRankViewer's two lists (GetKind0List / GetKind1List) as the last Rank packet left them; null before any.</summary>
    public System.Collections.Generic.IReadOnlyList<Ms2.Net.Packets.RankEntry> RankList0 { get; private set; }
    public System.Collections.Generic.IReadOnlyList<Ms2.Net.Packets.RankEntry> RankList1 { get; private set; }

    /// <summary>Rank (RecvOp 0x8D, CRankViewer::OnPacket): kind 0 replaces the lists it carries (ReadList); the client only keeps them.</summary>
    void OnRank(Ms2.Net.Packets.RankLists m)
    {
        if (m.Has0) RankList0 = m.List0;
        if (m.Has1) RankList1 = m.List1;
    }

    /// <summary>The own PC's hide and seek record (PC::GetHideAndSeekInfo) as the last HideAndSeek mode 0 for it left it; null
    /// before any.</summary>
    public Ms2.Net.Packets.HideAndSeekInfo OwnHideAndSeek { get; private set; }
    /// <summary>HideAndSeek mode 1: ObjectSearchIndex prop ids passed to WorldService::HideEntities.</summary>
    public event System.Action<byte[]> HideAndSeekHidePropsReceived;
    /// <summary>HideAndSeek mode 2 for the own PC: main player info slot/hide mode and UIArcadeLifeBar open.</summary>
    public event System.Action<Ms2.Net.Packets.HideAndSeekLifeBar> HideAndSeekLifeBarReceived;
    /// <summary>HideAndSeek mode 3 for the own PC: the end (the life bar 0x4efc closes and main player info restores).</summary>
    public event System.Action<Ms2.Net.Packets.HideAndSeekEnd> HideAndSeekEndReceived;
    /// <summary>HideAndSeek mode 4 for the own PC: UIArcadeLifeBar::SetLife.</summary>
    public event System.Action<Ms2.Net.Packets.HideAndSeekLife> HideAndSeekLifeReceived;
    /// <summary>HideAndSeek mode 7 for the own PC: the watch dialog's value, show and flag.</summary>
    public event System.Action<Ms2.Net.Packets.HideAndSeekWatch> HideAndSeekWatchReceived;
    /// <summary>HideAndSeek mode 8 for the own PC: the result dialog's round and winner reward.</summary>
    public event System.Action<Ms2.Net.Packets.HideAndSeekResult> HideAndSeekResultReceived;

    /// <summary>Every field PC's hide and seek record by object id (PC::GetHideAndSeekInfo), in the id order of the world's player
    /// map; a record for a PC that is not in the field is dropped as the client's FindPCById returns none.</summary>
    readonly System.Collections.Generic.SortedDictionary<int, Ms2.Net.Packets.HideAndSeekInfo> hideAndSeekRecords = new();

    /// <summary>A PC of the field holds a hide-and-seek record (mode 0), so <see cref="PcTeamOf"/> may give it a side.</summary>
    public bool HasHideAndSeekRecords => hideAndSeekRecords.Count > 0 || OwnHideAndSeek != null;

    /// <summary>UIHideAndSeekResultDialog::FUN_140c1eb20's rows (uihideandseekresultdialog.cpp:100-125): each PC of the field with a
    /// record whose team is not 0, in the player map's order, with its name and job (PC::vfunc_77, GetSubJob).</summary>
    public System.Collections.Generic.List<Ms2.Ui.Hud.HideAndSeekResultRow> HideAndSeekResultRows()
    {
        var rows = new System.Collections.Generic.List<Ms2.Ui.Hud.HideAndSeekResultRow>();
        foreach (var (id, rec) in hideAndSeekRecords)
        {
            if (rec.Team == 0) continue;
            bool mine = id == selfObject && Me.User != null;
            (string Name, int Job)? pc = mine ? (Me.User.Name ?? "", Me.User.Job) : remote?.NameJobOfObject(id);
            if (pc is not { } p) continue;
            rows.Add(new Ms2.Ui.Hud.HideAndSeekResultRow(rec.Team, p.Job, p.Name, rec.Kills, rec.Caught, rec.Exp, mine));
        }
        return rows;
    }

    /// <summary>HideAndSeek (RecvOp 0x12B, CSceneStateGame::OnHideAndSeek @0x14173e5b0, scenestategame.cpp:5210-5368):
    /// mode 0 reads a field PC's record; mode 1 hides ObjectSearchIndex props (WorldService::HideEntities); mode 2 configures
    /// main player info and opens UIArcadeLifeBar (0x4efc); mode 3 ends the mode and closes 0x4efc; mode 4 updates life;
    /// modes 5/6 add/remove and apply skill sets; mode 7 opens/closes the watch dialog (0x4f91); mode 8 opens the result
    /// dialog (0x4f92). Modes 2-8 act on the local PC only (MyPC dynamic cast).</summary>
    void OnHideAndSeek(Ms2.Net.Packets.HideAndSeekMessage m)
    {
        if (LiveCheck) GD.Print($"live: hide and seek {m}");
        switch (m)
        {
            case Ms2.Net.Packets.HideAndSeekInfo i:
                if (ObjectInField(i.ObjectId)) hideAndSeekRecords[i.ObjectId] = i;
                if (i.ObjectId == selfObject) OwnHideAndSeek = i;
                break;
            case Ms2.Net.Packets.HideAndSeekHideProps p:
                triggerFieldOf(this)?.HideEntities(p.PropIds);
                HideAndSeekHidePropsReceived?.Invoke(p.PropIds);
                break;
            case Ms2.Net.Packets.HideAndSeekLifeBar b when b.ObjectId == selfObject:
                HideAndSeekLifeBarReceived?.Invoke(b);
                break;
            case Ms2.Net.Packets.HideAndSeekEnd e when e.ObjectId == selfObject:
                triggerFieldOf(this)?.RestoreHiddenEntities();
                HideAndSeekEndReceived?.Invoke(e);
                break;
            case Ms2.Net.Packets.HideAndSeekLife l when l.ObjectId == selfObject:
                HideAndSeekLifeReceived?.Invoke(l);
                break;
            case Ms2.Net.Packets.HideAndSeekSkillSet s when s.ObjectId == selfObject:
                if (s.Add) OwnSkillSetOn(s.SkillSetId);
                else OwnSkillSetOff(s.SkillSetId);
                break;
            case Ms2.Net.Packets.HideAndSeekWatch w when w.ObjectId == selfObject:
                HideAndSeekWatchReceived?.Invoke(w);
                break;
            case Ms2.Net.Packets.HideAndSeekResult r when r.ObjectId == selfObject:
                HideAndSeekResultReceived?.Invoke(r);
                break;
            case Ms2.Net.Packets.HideAndSeekOther o:
                ReadNotApplied("HideAndSeek", o.Mode);   // OnHideAndSeek (@0x14173e5b0, scenestategame.cpp:5208) has cases 0-8 and no default: nothing is read
                break;
        }
    }

    /// <summary>The inbound WorldChampion messages, for the world champion reward dialog (its handler reads while the dialog is
    /// closed).</summary>
    public event System.Action<Ms2.Net.Packets.WorldChampionMessage> WorldChampionReceived;
    /// <summary>HomeAction kind 10's stage (0xd-0xf), for the prize money dialog.</summary>
    public event System.Action<Ms2.Net.Packets.UgcOxStage> UgcOxStageReceived;
    /// <summary>HomeAction kind 10's other sub types (FUN_140dff600: 0 fees, 1 promote, 2 create confirm, 4 created, 5 move,
    /// 0xc host state), for the quiz event dialogs.</summary>
    public event System.Action<Ms2.Net.Packets.HomeActionMessage> UgcOxReceived;
    /// <summary>QuizEvent (RecvOp 0xC2): the question and answer card (UIQuizDialog::OnQuizPacket).</summary>
    public event System.Action<Ms2.Net.Packets.QuizEventMessage> QuizEventReceived;

    /// <summary>The quiz event dialogs' HomeAction kind 10 sends.</summary>
    public void SendUgcOx(Ms2.Net.Packets.UgcOxRequest p)
    {
        if (LiveCheck) GD.Print($"live: sent ugc ox {p}");
        Send(p);
    }

    /// <summary>MyPC::SendRequestMoveFieldMode0 (mypc.cpp): flushes guide states (FUN_141529ae0 :3075 -> SendFunctionCube :2835), then sends the move to a map and portal.</summary>
    public void SendRequestMoveFieldMode0(int mapId, int portalId)
    {
        SendChannelFunctionCube();
        if (LiveCheck) GD.Print($"live: sent move field {mapId} portal {portalId}");
        Send(new Ms2.Net.Packets.RequestMoveFieldPortal(mapId, portalId));
    }

    /// <summary>QuizEvent (RecvOp 0xC2): CSceneStateGame::OnQuizEvent (scenestategame.cpp:4379).</summary>
    void OnQuizEvent(Ms2.Net.Packets.QuizEventMessage m)
    {
        if (LiveCheck) GD.Print($"live: quiz event {m}");
        QuizEventReceived?.Invoke(m);
    }

    /// <summary>Microgame (RecvOp 0x114): the rock paper scissors and couple dance micro games (OnMicrogamePacket @0x140b73cc0).</summary>
    public event System.Action<Ms2.Net.Packets.MicrogameMessage> MicrogameReceived;

    /// <summary>OnMicrogamePacket's reader (microgamemanagercli.cpp): the couple dance's sub types read the stage count of the running
    /// event (CGameEventValueCoupleDance, GetCoupleDance()->Get()), none without one.</summary>
    void OnMicrogame(Ms2.Net.Packets.MicrogameMessage m)
    {
        if (LiveCheck) GD.Print($"live: microgame {m}");
        MicrogameReceived?.Invoke(m);
    }

    /// <summary>SendMicrogame (SendOp 0xA8): a micro game request or answer.</summary>
    public void SendMicrogame(Ms2.Net.Packets.MicrogameSend p)
    {
        if (LiveCheck) GD.Print($"live: sent microgame {p}");
        Send(p);
    }

    /// <summary>WorldService::FUN_141bd1530(character id) then vfunc_77: the name of the own PC or of another field player by its
    /// character id (the micro game packets' ids), null when that character is not in the field.</summary>
    public string FieldPcNameOfCharacter(long characterId) =>
        OwnFieldCharacterId == characterId ? Me.User.Name ?? "" : remote?.NameOfCharacter(characterId);

    /// <summary>HomeAction kind 5, the survey (UISurveyDialog::HandlePacket): the HUD's survey state takes it.</summary>
    public event System.Action<Ms2.Net.Packets.SurveyMessage> SurveyReceived;
    /// <summary>The survey vote (UISurveyDialog::SendVote).</summary>
    public void SendSurveyVote(Ms2.Net.Wire.IOutPacket packet) => Send(packet);

    /// <summary>The world champion reward dialog's WorldChampion requests (u8 8 the season, u8 9 the move).</summary>
    public void SendWorldChampion(Ms2.Net.Packets.WorldChampionRequest p)
    {
        if (LiveCheck) GD.Print($"live: sent world champion {p.Mode}");
        Send(p);
    }

    /// <summary>The inbound FieldWar announces (mode 0), for the side popup pane.</summary>
    public event System.Action<Ms2.Net.Packets.FieldWarAnnounce> FieldWarReceived;

    /// <summary>FieldWar (RecvOp 0x11F): CSceneStateGame::OnFieldWar; only mode 0 is read, the rest is dropped.</summary>
    void OnFieldWar(Ms2.Net.Packets.FieldWarMessage m)
    {
        if (LiveCheck) GD.Print($"live: field war {m}");
        if (m is Ms2.Net.Packets.FieldWarAnnounce a) FieldWarReceived?.Invoke(a);
    }

    /// <summary>The side popup's onEnterFieldWar: SidePopup u8 1.</summary>
    public void SendEnterFieldWar()
    {
        if (LiveCheck) GD.Print("live: sent side popup enter field war");
        Send(new Ms2.Net.Packets.SidePopupRequest(Ms2.Net.Packets.SidePopupRequest.EnterFieldWar));
    }

    /// <summary>WorldChampion (RecvOp 0x11E): UIWorldChampionRewardDialog::OnPacket.</summary>
    void OnWorldChampion(Ms2.Net.Packets.WorldChampionMessage m)
    {
        if (LiveCheck) GD.Print($"live: world champion {m}");
        WorldChampionReceived?.Invoke(m);
    }

    /// <summary>HomeAction (RecvOp 0xEA, CSceneStateGame::OnHomeAction): kind 10 is the UGC OX quiz event (FUN_140dff600), its
    /// stage sub types (FUN_140e00b40) and the other sub types (HudScene.Quiz) drive the quiz event dialogs and host quick slots.
    /// STILL-OPEN: the kinds 4 (alarm), 6 (portal cube), 7 (ball),
    /// 8 (the formatted system message, FUN_141739220), 11 (roll), 12 (notice cube) and the kind 14 sub types after 0 (PvP control). Each kind not read is logged once.</summary>
    void OnHomeAction(Ms2.Net.Packets.HomeActionMessage m)
    {
        if (LiveCheck) GD.Print($"live: home action {m}");
        if (m is Ms2.Net.Packets.UgcOxStage s) { UgcOxStageReceived?.Invoke(s); return; }
        if (m is Ms2.Net.Packets.UgcPvpControl pvp) { UgcPvpControlReceived?.Invoke(pvp); return; }
        if (m.Kind == Ms2.Net.Packets.HomeActionMessage.UgcOxKind && m is not Ms2.Net.Packets.HomeActionOther) { UgcOxReceived?.Invoke(m); return; }
        if (m is Ms2.Net.Packets.SurveyMessage sv) { SurveyReceived?.Invoke(sv); return; }
        if (m is Ms2.Net.Packets.HomeActionOther o && homeActionLogged.Add((o.OtherKind << 8) | o.Sub))
            GD.Print($"HomeAction kind {o.OtherKind} sub {o.Sub} not ported");
    }
    readonly System.Collections.Generic.HashSet<int> homeActionLogged = new();
    /// <summary>HomeAction kind 14 sub 0 (ReadPvpControl @0x140fb5650): the UGC PvP control panel's flags.</summary>
    public event Action<Ms2.Net.Packets.UgcPvpControl> UgcPvpControlReceived;

    /// <summary>TeamPvp (RecvOp 0x9A): the round state and result of the guild battle HUD (HudScene.PvpGuildTeam).</summary>
    void OnTeamPvp(TeamPvpMessage m)
    {
        if (LiveCheck) GD.Print($"live: team pvp {(char)m.Type} {m.GetType().Name}");
        TeamPvpReceived?.Invoke(m);
    }

    /// <summary>The live run's count of the Pvp 'e' poses entered, and the last result asked (0x68's rank).</summary>
    internal int PvpWinLosesEntered;
    internal int PvpLastRank;

    void OnPvp(PvpMessage m)
    {
        switch (m)
        {
            case PvpPointInfo d:
                // 'd': WorldService::FindPCById (the own PC or another player of the field), nothing when it is none (:4995-4997)
                if (d.ObjectId == selfObject) { Me.PvpPoint = d.Point; Me.PvpTeam = d.Team; Me.PvpMode = d.PvpMode; }
                else remote?.SetPvpInfo(d.ObjectId, new Ms2.Ui.Skills.PvpInfo(d.Point, d.Team, d.PvpMode));
                if (LiveCheck) GD.Print($"live: pvp point {d.ObjectId} {d.Point} team {d.Team} mode {d.PvpMode}");
                break;
            case PvpWinLose e:
                EnterOwnPvpWinLose(e.Win);
                break;
            case PvpClear:
                // 'f': CPVPManager::Clear (@0x141280c60): the ranking (Unk_PvpTimer::Clear) and the team tables
                // (Unk_PvpEntryBlock::Clear); no PC's CPvPInfo, relation or name tag colour is touched (those follow 'd')
                PvpManager.Clear();
                if (LiveCheck) GD.Print("live: pvp clear");
                break;
            case PvpArenaRegistered or PvpArenaCancelled or PvpArenaMatched or PvpWaitTimes:
            {
                int before = PvpManager.State;   // 9, 10, 11, 12 (scenestategame.cpp:5022-5062)
                PvpManager.Apply(m);
                if (LiveCheck) GD.Print($"live: pvp mode {m.Mode} state {before} -> {PvpManager.State}, selection {PvpManager.Selection}, wait times {PvpManager.WaitTimes.Count}");
                PvpArenaChanged?.Invoke(m, before);
                break;
            }
            case PvpRankDuelRegistered or PvpRankDuelUnregistered or PvpRankDuelMatch or PvpRankDuelOwnRecord or PvpRankDuelRecords:
                PvpManager.Apply(m);
                if (LiveCheck) GD.Print($"live: pvp rank duel mode {m.Mode} state {PvpManager.RankDuel.State}, rating {PvpManager.RankDuel.Rating}, history {PvpManager.RankDuel.Records.Count}");
                PvpDialogMessageReceived?.Invoke(m);
                break;
            case PvpTargetGuild g:
                PvpTargetGuild = (g.GuildId, g.Name);
                if (LiveCheck) GD.Print($"live: pvp target guild {g.GuildId} {g.Name}");
                PvpDialogMessageReceived?.Invoke(m);
                break;
            case PvpRankDuelRelease release:
                // CPvpRankDuelComponent::OnMessage 0x13 (pvprankduelcomponent.cpp:288-301): needs the local player; true removes its
                // state flag 1, false puts it at DAT_143b01a60 (efd::Point3::ZERO) and adds the flag (the move gate closes).
                if (LiveCheck) GD.Print($"live: pvp rank duel release {release.Release}");
                if (player == null || !GodotObject.IsInstanceValid(player)) break;
                if (release.Release) player.RemoveStateFlags(RankDuelStateFlag);
                else { player.GlobalPosition = FieldBuilder.ToGodotPoint(default); player.AddStateFlags(RankDuelStateFlag); }
                break;
            case PvpTeamScores or PvpTeamMemberRecord:
            {
                // Unk_PvpEntryBlock::OnMessage 0x6c / 0x6d (unit_14101b7f0_pvpteammembertables.cpp:79-110): the tables first, then
                // the dialogs; a 0x6d whose PC is not in the field ends there
                bool changed = PvpManager.Teams.Apply(m);
                var (red, blue) = PvpManager.Teams.Scores;
                if (LiveCheck) GD.Print($"live: pvp team mode {m.Mode} {(changed ? "applied" : "no field pc")}, scores {red}:{blue}, rows {PvpManager.Teams.Rows(Ms2.Ui.Skills.PvpTeamTables.RedTeam).Count}+{PvpManager.Teams.Rows(Ms2.Ui.Skills.PvpTeamTables.BlueTeam).Count}");
                if (changed) PvpDialogMessageReceived?.Invoke(m);
                break;
            }
            case PvpArenaFieldResult or PvpGuildTeams or PvpGuildBattleResult or PvpRankDuelResult or PvpRankDuelObserve
                or PvpRankDuelRound or PvpRankDuelBanner or PvpTeamReset or PvpTeamResult
                or PvpTeamFlagGauge or PvpTeamNotice or PvpTeamFlagNotice:
                if (LiveCheck) GD.Print($"live: pvp mode {m.Mode} {m.GetType().Name}");
                PvpDialogMessageReceived?.Invoke(m);
                break;
            case PvpRankRow row:
            {
                var (from, to) = PvpRanking.SetScore(row.CharacterId, row.Score, row.Kill, row.Death, row.N1c);
                if (LiveCheck) GD.Print($"live: pvp rank row {row.CharacterId} score {row.Score} kill {row.Kill} death {row.Death} rank {from} -> {to}");
                PvpRankingChanged?.Invoke(m, from, to);
                break;
            }
            case PvpLastRank last:
                PvpRanking.RefreshFirst();
                PvpLastRank = last.Rank;
                if (LiveCheck) GD.Print($"live: pvp last rank {last.Rank}");
                PvpRankingChanged?.Invoke(m, last.Rank, last.Rank);
                break;
            case PvpKillNotice k:
                if (LiveCheck) GD.Print($"live: pvp kill notice {k.StringId} {k.Name}");
                PvpKillNoticeReceived?.Invoke(k);
                break;
            case PvpTailCount tail:
                OnTailCount(tail);
                break;
            case PvpDamage dmg:
            {
                var (from, to) = PvpRanking.SetDamage(dmg.CharacterId, dmg.Damage);
                if (LiveCheck) GD.Print($"live: pvp damage {dmg.CharacterId} {dmg.Damage} rank {from} -> {to}");
                PvpRankingChanged?.Invoke(m, from, to);
                break;
            }
        }
    }

    /// <summary>
    /// Pvp 'e' (scenestategame.cpp:5006-5013): with a local PC, MyPC::vfunc_59(0x28, 0, win ? 0x73 : 0x74, 0) (mypc.cpp:1238).
    /// PC::vfunc_124 refuses it while dead, ChangeState keeps a running StatePvPWinLose (only its sub changes, nothing
    /// replays); else StatePvPWinLose's enter plays the team's MODEPVP_WIN / MODEPVP_DEAD entry and its end enters StateIdle
    /// (<see cref="Ms2.Ui.OwnStateExit.EnterPvpWinLose"/>). MyPC's NotifyStatusChanged(9, 0) after it reaches only the base
    /// UIStatusEventListener::vfunc_oa0_12, which is empty (unit_140a93d00_chromasdkclasses.cpp:2532).
    /// A riding player hands the change to its mount there (PCBase::vfunc_59, pcbase.cpp:1107-1110), whose ChangeState takes
    /// no 0x28 (Ridee's registered ids, ridee.cpp:365-374): nothing changes, as <see cref="Ms2.Net.Packets.CharacterInfo.EnterOwnState"/>
    /// returns (<see cref="Ms2.Net.Replay.RideeState"/>). The queue of a not-loaded body (m_unk_b4 0, m_unk_c48 entered by
    /// FUN_1416795e0 at the load, pcbase.cpp:3557-3567) only delays the same change; the own body here has its states from the
    /// bind, so the change is entered at once.
    /// </summary>
    void EnterOwnPvpWinLose(bool win)
    {
        if (Me.User == null || selfObject < 0) return;
        if (Me.State == 0x28) { if (LiveCheck) GD.Print("live: pvp win/lose kept the running pose"); return; }
        ownStunEntry = true;
        bool entered;
        try { entered = Me.EnterOwnState(0x28); }
        finally { ownStunEntry = false; }
        if (!entered) { if (LiveCheck) GD.Print("live: pvp win/lose refused (dead, or riding: the ridee has no 0x28)"); return; }
        int sub = win ? Ms2.Ui.OwnStateExit.PvpWinSub : Ms2.Ui.OwnStateExit.PvpLoseSub;
        ownStateExit.EnterPvpWinLose(sub, Me.PvpTeam);
        OwnStateEnterPlayed = ownStateExit.Played;
        PvpWinLosesEntered++;
        if (player != null && IsInstanceValid(player)) player.EnterServerState(Ms2.Ui.BodyEntry.Idle);
        if (LiveCheck) GD.Print($"live: pvp {(win ? "win" : "lose")} pose, team {Me.PvpTeam}, plays {ownStateExit.Played ?? "nothing"}, {(ownStateExit.Left < 0 ? "no end" : $"{ownStateExit.Left:0.###} s")}");
    }
}
