using System;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The guild battle dialogs: the HUD 0x4ec4 (UIPvPGuildTeamDialog), opened by Pvp 'r' when closed (scenestategame.cpp:5008-5012)
/// and fed by TeamPvp 's'/'t' (vfunc_79) and the PCs' hp (PC::vfunc_74, pc.cpp:1505), and the result 0x4ec7
/// (UIPvPGuildTeamResultDialog), set by Pvp 'u' (scenestategame.cpp:5014-5018) or Guild 0x7a (guildmanager.cpp:2698) and then
/// refreshed when loaded, else opened. The client keeps each dialog object after its close, so each controller is made once
/// and its movie loaded per open.
/// </summary>
public partial class HudScene
{
    PvPGuildTeamDialogController guildTeam;
    PvPGuildTeamResultDialogController guildTeamResult;
    MovieDialog guildTeamMovie, guildTeamResultMovie;
    Action unwatchPvpGuildTeam;

    /// <summary>The guild battle HUD 0x4ec4 while it is open, for checks.</summary>
    public PvPGuildTeamDialogController GuildTeamDialog => guildTeam is { IsClosed: false } && guildTeamMovie != null ? guildTeam : null;
    /// <summary>The guild battle result 0x4ec7 while it is open, for checks.</summary>
    public PvPGuildTeamResultDialogController GuildTeamResultDialog =>
        guildTeamResult is { IsClosed: false } && guildTeamResultMovie != null ? guildTeamResult : null;

    void WatchPvpGuildTeam()
    {
        unwatchPvpGuildTeam?.Invoke();
        unwatchPvpGuildTeam = null;
        if (Net.LiveSession.Instance is not { } live) return;
        Action<PvpMessage> onDialog = m =>
        {
            switch (m)
            {
                case PvpGuildTeams g:
                    OpenGuildTeam(live).SetGuilds(g);
                    break;
                case PvpGuildBattleResult r:
                    var c = GuildTeamResult(live);
                    c.SetGuildBattleResult(r);
                    ShowGuildTeamResult(c);
                    break;
            }
        };
        Action<TeamPvpMessage> onTeam = m => guildTeam?.OnTeamPvp(m);
        Action<long, long, long> onHp = (id, hp, max) => guildTeam?.SetHp(id, hp, max);
        Action<System.Collections.Generic.IReadOnlyList<(long, string, string, int)>> onVsGame = g =>
        {
            var c = GuildTeamResult(live);
            c.SetVsGameResult(g);
            ShowGuildTeamResult(c);
        };
        live.PvpDialogMessageReceived += onDialog;
        live.TeamPvpReceived += onTeam;
        live.FieldPvpHpChanged += onHp;
        live.GuildVsGameResultReceived += onVsGame;
        WireObserving();
        observing.GuildBattleCleared = () => guildTeam?.ClearObservedPlayer();
        Net.ProfileImageService.Marks.Ready += GuildMarkReady;
        unwatchPvpGuildTeam = () =>
        {
            Net.ProfileImageService.Marks.Ready -= GuildMarkReady;
            live.PvpDialogMessageReceived -= onDialog;
            live.TeamPvpReceived -= onTeam;
            live.FieldPvpHpChanged -= onHp;
            live.GuildVsGameResultReceived -= onVsGame;
            observing.GuildBattleCleared = null;
            CloseGuildTeamDialogs();
            if (guildTeamMovie != null) { guildTeamMovie.Host.Unload(); guildTeamMovie.QueueFree(); }
            if (guildTeamResultMovie != null) { guildTeamResultMovie.Host.Unload(); guildTeamResultMovie.QueueFree(); }
            guildTeamMovie = guildTeamResultMovie = null;
            guildTeam = null; guildTeamResult = null;
        };
    }

    void UnwatchPvpGuildTeam()
    {
        unwatchPvpGuildTeam?.Invoke();
        unwatchPvpGuildTeam = null;
    }

    /// <summary>
    /// The guild dialogs' turn in CUIService::CloseClosableDialogs (@0x141adc050, uiservice.cpp:1496-1510): neither has flag 2 (the HUD
    /// sets flag 0, UIPvPGuildTeamDialog ctor, uipvpguildteamdialog.cpp:148; the result flag 1, UIPvPGuildTeamResultDialog ctor
    /// @0x1413409a0), so both close at once (vfunc_68) and the result's unload (vfunc_26 @0x141340bb0) sends Pvp 0x68 for a guild
    /// battle. The game scene's leave (CSceneStateGame::OnLeave, scenestategame.cpp:1318, and UISceneGame::vfunc_49, uiscenegame.cpp:218)
    /// and the field unload (UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150) reach them here before the registry's turn, and the HUD's
    /// end only here. A closed dialog is left.
    /// </summary>
    void CloseGuildTeamDialogs()
    {
        if (guildTeamMovie != null) guildTeam?.CloseAtSceneLeave();
        if (guildTeamResultMovie != null) guildTeamResult?.CloseAtSceneLeave();
    }

    /// <summary>
    /// CUgcDownloadGuildMark::ProcessResult (@0x1418720c0, ugcmanager_2.cpp:894) for a downloaded mark, each dialog only while it is
    /// open: the guild window's OnGuildMarkReceived, then the guild battle HUD's and result's SetGuildMark.
    /// </summary>
    void GuildMarkReady(long guildId, string key)
    {
        GuildDialog?.OnGuildMarkReceived(guildId, key);
        GuildTeamDialog?.SetGuildMark(guildId, key);
        GuildTeamResultDialog?.SetGuildMark(guildId, key);
    }

    /// <summary>OpenDialog(0x4ec4) when it is closed.</summary>
    PvPGuildTeamDialogController OpenGuildTeam(Net.LiveSession live)
    {
        guildTeam ??= new PvPGuildTeamDialogController
        {
            OwnGuildId = () => live.Guilds.GuildId,
            OwnGuildName = () => live.Guilds.GuildName,
            OwnCharacterId = () => player != null ? live.OwnFieldCharacterId : null,
            FieldPc = live.GuildBattlePc,
            ServerTick = () => (uint)live.ServerTick,
            StartObserving = name =>
            {
                // WorldService::FUN_141bd1420: the field's PC of that name, then MyPC::StartObserving
                if (live.OtherUserInFieldByName(name) is not { } u || live.PcOfCharacter(u.CharacterId) is not { } target) return false;
                WireObserving();
                observing.Start(target);
                return true;
            },
            StopObservingPc = () => { WireObserving(); observing.Stop(); },
            MassivePanel = (type, text, ms) =>
            {
                MassiveEventPane();
                if (massiveEvent == null) return false;
                massiveEvent.SetPanel(type, text, ms);
                return true;
            },
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            MemberPopup = (x, y, name) => EnsurePopupMenu().OpenForFieldPlayerByName(x, y, name, hudModel.HasLocalPlayer ? hudModel.Player : null),
            GuildMarkPath = Net.ProfileImageService.Marks.Path,
        };
        if (guildTeamMovie == null) guildTeamMovie = HostPvpDialog(guildTeam, m => { if (guildTeamMovie == m) guildTeamMovie = null; });
        return guildTeam;
    }

    /// <summary>CUIService::FindObject(0x4ec7): the result dialog object, made once.</summary>
    PvPGuildTeamResultDialogController GuildTeamResult(Net.LiveSession live) =>
        guildTeamResult ??= new PvPGuildTeamResultDialogController
        {
            Tables = hudModel.Tables,
            OwnGuildId = () => live.Guilds.GuildId,
            Send = live.SendTalk,
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            GuildMarkPath = Net.ProfileImageService.Marks.Path,
        };

    /// <summary>FUN_141924630 then FUN_1413418a0 or FUN_141924680: a loaded result refreshes, else it opens (and shows at its
    /// load).</summary>
    void ShowGuildTeamResult(PvPGuildTeamResultDialogController c)
    {
        if (GuildTeamResultDialog != null) { c.Show(); return; }
        if (guildTeamResultMovie == null)
            guildTeamResultMovie = HostPvpDialog(c, m => { if (guildTeamResultMovie == m) guildTeamResultMovie = null; });
    }

    /// <summary>UIPvPGuildTeamDialog::vfunc_72 each frame while it is loaded: the time text.</summary>
    void GuildTeamTick()
    {
        if (guildTeamMovie != null) guildTeam?.Update();
    }
}
