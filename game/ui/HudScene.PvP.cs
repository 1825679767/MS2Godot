using System;
using System.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The field PvP part of the HUD: PlayerKillNotice (CSceneStateGame::OnPlayerKillNotice @0x141733850, scenestategame.cpp:4344)
/// into the kill log dialog <see cref="PvPKillLogController"/> (0x4ea0) and the streak notice, and the own PC's relation for
/// the other players' hostile name tag colour (<see cref="Net.LiveSession.OwnPcRelation"/>); the Pvp arena, ranking and guild
/// battle modes into the arena dialog (0x4ed1), the ranking (0x4e9a) and result (0x4e9b) dialogs, their chat lines and boxes
/// (<see cref="PvpFieldDialogs"/>).
/// </summary>
public partial class HudScene
{
    readonly PkZoneNotice pkZone = new();
    static System.Collections.Generic.Dictionary<int, int> pkZoneShadows;
    MovieDialog killLogMovie;
    PvPKillLogController killLog;
    Action unwatchPvp;
    MovieDialog arenaMovie, rankingMovie, resultMovie, rankDuelMovie, rankDuelResultMovie;
    IndividualPvPDialogController arenaDialog;
    RankPvPDialogController rankDuelDialog;
    PvPRankDuelResultDialogController rankDuelResultDialog;
    Ms2.Formats.World.SeasonDataTable pvpSeasons;
    PvPRankingDialogController rankingDialog;
    PvPResultDialogController resultDialog;
    PvpFieldDialogs pvpDialogs;

    /// <summary>The arena, ranking and result dialogs while they are open, for checks.</summary>
    public IndividualPvPDialogController ArenaDialog => arenaDialog is { IsClosed: false } d ? d : null;
    public PvPRankingDialogController RankingDialog => rankingDialog is { IsClosed: false } d ? d : null;
    public PvPResultDialogController ResultDialog => resultDialog is { IsClosed: false } d ? d : null;
    /// <summary>The rank duel lobby 0x4f04 while it is open, for checks.</summary>
    public RankPvPDialogController RankDuelDialog => rankDuelDialog is { IsClosed: false } d ? d : null;
    /// <summary>The rank duel result dialog 0x4f05 while it is open, for checks.</summary>
    public PvPRankDuelResultDialogController RankDuelResultDialog => rankDuelResultDialog is { IsClosed: false } d ? d : null;
    /// <summary>The Pvp modes' dialog part, for checks.</summary>
    public PvpFieldDialogs PvpDialogs => pvpDialogs;

    /// <summary>The kill log dialog, for checks.</summary>
    public PvPKillLogController KillLog => killLog;
    /// <summary>The pk zone flag the last fade-in left, for checks.</summary>
    public bool InPkZone => pkZone.InPkZone;

    void WatchPvp()
    {
        unwatchPvp?.Invoke();
        if (Net.LiveSession.Instance is not { } live) return;
        Func<Ms2.Ui.Skills.HitCandidate> own = () => OwnPcRelation(live);
        live.OwnPcRelation = own;
        Func<int, bool> item = UseUsableItemSkill;
        live.OwnItemSkillUse = item;
        Action<PlayerKillNotice> on = OnPlayerKillNotice;
        live.PlayerKillNoticeReceived += on;
        Action<PvpKillNotice> onPvp = OnPvpKillNotice;
        live.PvpKillNoticeReceived += onPvp;
        // The HUD model is made after BuildHud watches the session: the strings are looked up when a mode needs one.
        var d = pvpDialogs = new PvpFieldDialogs(live.PvpManager)
        {
            Common = id => hudModel?.Tables?.Common(id) ?? "",
            CommonByKey = key => hudModel?.Tables?.Common(key) ?? "",
            ChatLine = (text, kind) => { if (!string.IsNullOrEmpty(text)) ChatLog.AddSystemLine(text, kind); },
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            ArenaDialog = () => ArenaDialog,
            RankingDialog = open => open && RankingDialog == null ? OpenPvpRanking() : RankingDialog,
            ResultDialog = open => open && ResultDialog == null ? OpenPvpResult() : ResultDialog,
            GuildTargetChanged = () => GuildDialog?.UpdateBelongGuildText(),
            RankDuelDialog = () => RankDuelDialog,
            RankDuelResultDialog = open => open && RankDuelResultDialog == null ? OpenRankDuelResult() : RankDuelResultDialog,
            ObserveFlag = () => GameOptions.Etc.InformRankDuelMatchingObserve,
            EventIntroduce = () => EventIntroduce,
        };
        // CPvpRankDuelComponent's inputs: CSeasonDataTable::GetCurrentID(1) (the PvP seasons), CRankingArenaDataTable, the sends.
        var duel = live.PvpManager.RankDuel;
        duel.CurrentSeasonId = () => (pvpSeasons ??= new Ms2.Formats.World.SeasonDataTable(assets.Packs, "PvP"))
            .Current(GuildServerTime(), Ms2.Net.MsTime.CalcZoneOffset)?.Id ?? 0;
        duel.Grades = () => arenaGrades ??= new Ms2.Formats.World.RankingArenaDataTable(assets.Packs);
        duel.Send = live.SendTalk;
        Action<PvpMessage, int> onArena = d.OnArena;
        live.PvpArenaChanged += onArena;
        Action<PvpMessage, int, int> onRanking = d.OnRanking;
        live.PvpRankingChanged += onRanking;
        Action<PvpMessage> onDialog = m =>
        {
            if (m is PvpTargetGuild) d.OnTargetGuild();
            else if (m is PvpArenaFieldResult r) d.OnArenaFieldResult(r);
            else d.OnRankDuel(m);
        };
        live.PvpDialogMessageReceived += onDialog;
        unwatchPvp = () =>
        {
            live.PlayerKillNoticeReceived -= on;
            live.PvpKillNoticeReceived -= onPvp;
            live.PvpArenaChanged -= onArena;
            live.PvpRankingChanged -= onRanking;
            live.PvpDialogMessageReceived -= onDialog;
            if (live.OwnPcRelation == own) live.OwnPcRelation = null;
            if (live.OwnItemSkillUse == item) live.OwnItemSkillUse = null;
            foreach (var mv in new[] { arenaMovie, rankingMovie, resultMovie, rankDuelMovie, rankDuelResultMovie }) if (mv != null) { mv.Host.Unload(); mv.QueueFree(); }
            arenaMovie = rankingMovie = resultMovie = rankDuelMovie = rankDuelResultMovie = null;
            arenaDialog = null; rankingDialog = null; resultDialog = null; rankDuelDialog = null; rankDuelResultDialog = null;
        };
    }

    void UnwatchPvp()
    {
        unwatchPvp?.Invoke();
        unwatchPvp = null;
    }

    /// <summary>
    /// OnPlayerKillNotice: the kill log opens when it is closed (any mode); mode 0 adds the kill (AddKill) and posts
    /// NotifyKillPlayer to StateObserver (scenestategame.cpp:807, stateobserver.cpp:414, :522), mode 1 shows the
    /// StringId text as a system notice of type 4 with the log and plays System_KillSlayer (DAT_143ae7a10).
    /// </summary>
    void OnPlayerKillNotice(PlayerKillNotice n)
    {
        if (killLog == null || killLog.IsClosed) OpenKillLog();
        if (n.Mode == 0)
        {
            killLog.AddKill(n.Killer, n.Victim);
            stateObserver.OnKillPlayer(n.Killer, n.Victim);
        }
        else if (n.Mode == 1)
        {
            string text = n.Text == null ? "" : Notices?.Text(n.Text) ?? n.Text.Text ?? "";
            ChatLog.ShowSystemNotice?.Invoke(text, 4, true);
            FieldAudio.Instance?.PlayUi("System_KillSlayer");
        }
    }

    /// <summary>
    /// Pvp 0x69 (Unk_PvpTimer::OnMessage, unit_141017950_pvprankinglist.cpp:179-186): FormatStringId(string id, name) (the
    /// common string's "{0}" text with the name) shown by ShowSystemNotice(text, 4, 1), and System_KillSlayer. The kill log
    /// dialog does not open for it.
    /// </summary>
    void OnPvpKillNotice(PvpKillNotice n)
    {
        string text = Ms2.Quest.ClientFormat.Format(hudModel.Tables.Common(n.StringId), hudModel.ShownName(n.Name));
        LastPvpKillNotice = text;
        ChatLog.ShowSystemNotice?.Invoke(text, 4, true);
        FieldAudio.Instance?.PlayUi("System_KillSlayer");
    }

    /// <summary>The last Pvp 0x69 notice text, for checks.</summary>
    public string LastPvpKillNotice { get; private set; }

    void OpenKillLog()
    {
        if (killLogMovie != null) { killLogMovie.Host.Unload(); killLogMovie.QueueFree(); killLogMovie = null; }
        var t = hudModel.Tables;
        var c = killLog = new PvPKillLogController
        {
            ChatLine = (text, kind) => { if (!string.IsNullOrEmpty(text)) ChatLog.AddSystemLine(text, kind); },
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            ReplaceValueWords = s => t.ReservedWords.ReplaceValueWords(s, hudModel.ShownSelfName),
            Common = id => t.Common(id),
            MyName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null,
        };
        var m = killLogMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (killLogMovie == m) killLogMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>A PvP dialog's movie hosted on the HUD's UI root; its close drops it. The close handler removes itself: the team and
    /// guild dialogs keep one controller across opens, so a handler left behind would free the earlier, already freed movie on the
    /// next close and the dialog could not open again.</summary>
    MovieDialog HostPvpDialog(UiController c, Action<MovieDialog> dropped)
    {
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        Action closed = null;
        closed = () =>
        {
            c.Unloaded -= closed;
            m.Host.Unload();
            m.QueueFree();
            dropped(m);
        };
        c.Unloaded += closed;
        uiRoot.AddChild(m);
        return m;
    }

    /// <summary>OpenDialog(0x4ed1): the individual arena dialog. The client has no opener of the id (see
    /// <see cref="IndividualPvPDialogController"/>): the game menu's "individualbattle" entry opens the rank duel lobby 0x4f04 instead
    /// (<see cref="OpenRankDuelDialog"/>). This opens it for the Pvp 9, 10, 11 and 12 refreshes to have a dialog to act on, as the
    /// live pvpmode step does.</summary>
    public IndividualPvPDialogController OpenArenaDialog()
    {
        if (ArenaDialog is { } open) return open;
        if (Net.LiveSession.Instance is not { } live) return null;
        if (arenaMovie != null) { arenaMovie.Host.Unload(); arenaMovie.QueueFree(); arenaMovie = null; }
        var t = hudModel.Tables;
        var c = arenaDialog = new IndividualPvPDialogController(live.PvpManager)
        {
            Common = t.Common,
            Send = live.SendTalk,
            HasOwnPc = () => live.OwnFieldCharacterId != null,
            HasPenaltyBuff = () => ownBuffs?.Buffs.Any(b => b.Id == IndividualPvPDialogController.PenaltyBuffId) == true,
            OwnLevel = () => live.Me.User?.Level ?? 0,
            OwnDead = () => live.OwnFieldCharacterId != null ? live.Me.Dead : null,
            FieldId = () => live.FieldId,
        };
        arenaMovie = HostPvpDialog(c, m => { if (arenaMovie == m) arenaMovie = null; });
        return c;
    }

    /// <summary>OpenDialog(0x4f04): the rank duel lobby. Its grade button's ranking dialog 0x4f24 is not in this HUD (logged);
    /// the PvP rank page goes to the web browser.</summary>
    public RankPvPDialogController OpenRankDuelDialog()
    {
        if (RankDuelDialog is { } open) return open;
        if (Net.LiveSession.Instance is not { } live) return null;
        if (GuideRefusesOpen(RankPvPDialogController.Name)) return null;   // UIDialog::vfunc_73 (UIRankPvPDialog has no own)
        if (rankDuelMovie != null) { rankDuelMovie.Host.Unload(); rankDuelMovie.QueueFree(); rankDuelMovie = null; }
        var t = hudModel.Tables;
        var c = rankDuelDialog = new RankPvPDialogController(live.PvpManager)
        {
            Common = t.Common,
            CommonByKey = t.Common,
            Notice = text => ChatLog.ShowSystemNotice?.Invoke(text, 1, true),   // ShowSystemNotice(text, 1, 1)
            HasOwnPc = () => live.OwnFieldCharacterId != null,
            HasPenaltyBuff = () => ownBuffs?.Buffs.Any(b => b.Id == IndividualPvPDialogController.PenaltyBuffId) == true,
            OwnLevel = () => live.Me.User?.Level ?? 0,
            OwnDead = () => live.OwnFieldCharacterId != null ? live.Me.Dead : null,
            FeatureEnabled = hudModel.IsFeatureEnabled,
            Locale = () => t.Locale,
            ObserveFlag = () => GameOptions.Etc.InformRankDuelMatchingObserve,
            SetObserveFlag = on => { GameOptions.Etc.InformRankDuelMatchingObserve = on; GameOptions.SaveCharacterSettings(); },   // uirankpvpdialog.cpp:503-504
            ToggleShopTab = tab => ToggleShopTab(tab),
            OpenRanking = category => OpenGameRanking(category),   // SelectCategory(category, 0) then OpenDialog(0x4f24)
            NavigateWeb = url => WebBrowser.Navigate(url),
        };
        rankDuelMovie = HostPvpDialog(c, m => { if (rankDuelMovie == m) rankDuelMovie = null; });
        return c;
    }

    /// <summary>CUIService::ToggleDialog(0x4f04): an open lobby closes (vfunc_67), a closed one opens.</summary>
    void ToggleRankDuel()
    {
        if (RankDuelDialog is { } open) { open.Close(); return; }
        OpenRankDuelDialog();
    }

    /// <summary>The game menu's individualbattle entry (FUN_14193b670, uigamemenudialog.cpp:1821-1827): ToggleDialog(0x4f04) while
    /// feature 0x4e is on, else the s_pvp_arena_close_test_season_msg box.</summary>
    void ToggleArenaEntry()
    {
        if (GameMenuBindings.ArenaOpens(hudModel.IsFeatureEnabled)) ToggleRankDuel();
        else ShowArenaClosedBox();
    }

    /// <summary>ShowMessageBox(GetStringByKey("s_pvp_arena_close_test_season_msg"), 0, 0, "") (keytable.cpp:817, uigamemenudialog.cpp:1826).</summary>
    void ShowArenaClosedBox() =>
        MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(FieldShortcuts.PvpArenaClosedKey), 0, null, "");

    /// <summary>OpenDialog(0x4f05): the rank duel result dialog.</summary>
    PvPRankDuelResultDialogController OpenRankDuelResult()
    {
        if (Net.LiveSession.Instance is not { } live) return null;
        if (rankDuelResultMovie != null) { rankDuelResultMovie.Host.Unload(); rankDuelResultMovie.QueueFree(); rankDuelResultMovie = null; }
        var c = rankDuelResultDialog = new PvPRankDuelResultDialogController(hudModel.Tables)
        {
            OwnCharacterId = () => live.OwnFieldCharacterId,
            ProfileUrl = live.FieldPcProfileUrl,
            Send = live.SendTalk,
            Sound = key => FieldAudio.Instance?.PlayUi(key),
        };
        rankDuelResultMovie = HostPvpDialog(c, m => { if (rankDuelResultMovie == m) rankDuelResultMovie = null; });
        return c;
    }

    /// <summary>OpenDialog(0x4e9a): the ranking dialog; its result button opens the result dialog when it is closed
    /// (uipvprankingdialog.cpp:186-190).</summary>
    PvPRankingDialogController OpenPvpRanking()
    {
        if (Net.LiveSession.Instance is not { } live) return null;
        if (rankingMovie != null) { rankingMovie.Host.Unload(); rankingMovie.QueueFree(); rankingMovie = null; }
        var c = rankingDialog = new PvPRankingDialogController(live.PvpRanking)
        {
            OwnCharacterId = () => live.OwnFieldCharacterId,
            FieldPcSubJob = live.FieldPcSubJob,
            ShowResult = () => { if (ResultDialog == null) OpenPvpResult(); },
        };
        rankingMovie = HostPvpDialog(c, m => { if (rankingMovie == m) rankingMovie = null; });
        return c;
    }

    /// <summary>OpenDialog(0x4e9b): the result dialog.</summary>
    PvPResultDialogController OpenPvpResult()
    {
        if (Net.LiveSession.Instance is not { } live) return null;
        if (resultMovie != null) { resultMovie.Host.Unload(); resultMovie.QueueFree(); resultMovie = null; }
        var c = resultDialog = new PvPResultDialogController(live.PvpRanking, hudModel.Tables)
        {
            OwnCharacterId = () => live.OwnFieldCharacterId,
            FieldPcSubJob = live.FieldPcSubJob,
            OwnPvpMode = () => live.OwnFieldCharacterId != null ? live.Me.PvpMode : null,
            Send = live.SendTalk,
        };
        resultMovie = HostPvpDialog(c, m => { if (resultMovie == m) resultMovie = null; });
        return c;
    }

    /// <summary>UISceneGamePlay::vfunc_58's pk zone part (<see cref="PkZoneNotice"/>), at the field's fade-in complete: the
    /// notice (FUN_141275260(id, 4, 0)), the chat line of kind 0x14 and System_KillSlayer.</summary>
    public void PkZoneOnFadeIn()
    {
        Ms2.Formats.World.FieldData field = null;
        int shadow = 0;
        try
        {
            if (Net.LiveSession.Instance?.FieldId is int id && (field = Ms2.Formats.World.FieldData.FindById(assets.Packs, id)) != null)
            {
                pkZoneShadows ??= PortalAction.ContinentShadows(assets.Packs);
                pkZoneShadows.TryGetValue(field.ContinentCode, out shadow);
            }
        }
        catch (Exception ex) { Godot.GD.PushWarning($"pk zone notice: {ex.Message}"); }
        if (pkZone.OnFadeInComplete(field != null, shadow, field?.PkMode ?? 0) is not var (notice, chat)) return;
        var t = hudModel.Tables;
        ChatLog.ShowSystemNotice?.Invoke(t.Common(notice), PkZoneNotice.NoticeType, false);
        string line = t.Common(chat);
        if (!string.IsNullOrEmpty(line)) ChatLog.AddSystemLine(line, PkZoneNotice.ChatKind);
        FieldAudio.Instance?.PlayUi(PkZoneNotice.Sound);
    }
}
