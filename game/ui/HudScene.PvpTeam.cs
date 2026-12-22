using System;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The team PvP dialogs: the score dialog 0x4ed3 (UIPvPTeamScoreDialog), the result dialog 0x4ed2 (UIPvPTeamResultDialog) and the
/// flag gauge 0x4ed4 (UIPvPTeamFlagGagueDialog), fed by Pvp 0x6b-0x71 (Unk_PvpEntryBlock::OnMessage @0x14101b830,
/// unit_14101b7f0_pvpteammembertables.cpp:62-176, through <see cref="PvpTeamDialogs"/>) and opened by trigger Dialog kind 4
/// (CTriggerService::FUN_141862110, triggerservice.cpp:620-629: the trigger timer 0x4e95, then 0x4ed3). The client keeps each
/// dialog object after its close (CUIService's dialog map), so each controller is made once and its movie loaded per open.
/// </summary>
public partial class HudScene
{
    PvPTeamScoreDialogController teamScore;
    PvPTeamResultDialogController teamResult;
    PvPTeamFlagGagueDialogController teamFlagGauge;
    MovieDialog teamScoreMovie, teamResultMovie, teamFlagGaugeMovie;
    PvpTeamDialogs pvpTeamDialogs;
    Action unwatchPvpTeam;

    /// <summary>The team score dialog 0x4ed3 while it is open, for checks.</summary>
    public PvPTeamScoreDialogController TeamScoreDialog => teamScore is { IsClosed: false } && teamScoreMovie != null ? teamScore : null;
    /// <summary>The team result dialog 0x4ed2 while it is open, for checks.</summary>
    public PvPTeamResultDialogController TeamResultDialog => teamResult is { IsClosed: false } && teamResultMovie != null ? teamResult : null;
    /// <summary>The flag gauge 0x4ed4 while it is open, for checks.</summary>
    public PvPTeamFlagGagueDialogController TeamFlagGauge => teamFlagGauge is { IsClosed: false } && teamFlagGaugeMovie != null ? teamFlagGauge : null;
    /// <summary>The team PvP messages' dialog part, for checks.</summary>
    public PvpTeamDialogs PvpTeamDialogs => pvpTeamDialogs;

    void WatchPvpTeam()
    {
        unwatchPvpTeam?.Invoke();
        unwatchPvpTeam = null;
        if (Net.LiveSession.Instance is not { } live) return;
        pvpTeamDialogs = new PvpTeamDialogs
        {
            ShownName = name => hudModel.ShownName(name),
            Common = id => hudModel?.Tables?.Common(id) ?? "",
            Notice = text => ChatLog.ShowSystemNotice?.Invoke(text, PvpTeamDialogs.NoticeType, true),
            // GetDialog(0x4ed2) is the made dialog, open or not; OpenDialog(0x4ed2) loads it when it is not open
            ResultDialog = open => open ? OpenTeamResult(live) : teamResult,
            ScoreDialog = () => TeamScoreDialog,
            CloseScoreAndTimer = () => { CloseTeamScore(); CloseTriggerTimer(); },
            FlagGauge = () => OpenTeamFlagGauge(),
        };
        var d = pvpTeamDialogs;
        Action<PvpMessage> onDialog = m =>
        {
            if (m is PvpTeamReset or PvpTeamScores or PvpTeamMemberRecord or PvpTeamResult or PvpTeamFlagGauge or PvpTeamNotice
                or PvpTeamFlagNotice) d.OnTeam(m);
        };
        live.PvpDialogMessageReceived += onDialog;
        Action<TriggerDialogCommand> onTrigger = c => OnPvpTeamTimer(live, c);
        live.PvpTeamTimerReceived += onTrigger;
        unwatchPvpTeam = () =>
        {
            live.PvpDialogMessageReceived -= onDialog;
            live.PvpTeamTimerReceived -= onTrigger;
            foreach (var mv in new[] { teamScoreMovie, teamResultMovie, teamFlagGaugeMovie }) if (mv != null) { mv.Host.Unload(); mv.QueueFree(); }
            teamScoreMovie = teamResultMovie = teamFlagGaugeMovie = null;
            teamScore = null; teamResult = null; teamFlagGauge = null;
        };
    }

    void UnwatchPvpTeam()
    {
        unwatchPvpTeam?.Invoke();
        unwatchPvpTeam = null;
    }

    /// <summary>Trigger Dialog kind 4 after the field timer was set: a duration above 0 (unsigned) opens 0x4e95, then 0x4ed3; the
    /// client does nothing else for it (no offset, align or close).</summary>
    void OnPvpTeamTimer(Net.LiveSession live, TriggerDialogCommand c)
    {
        if ((uint)c.Duration == 0) return;
        OpenTriggerTimer(live);
        OpenTeamScore(live);
    }

    /// <summary>OpenDialog(0x4ed3).</summary>
    PvPTeamScoreDialogController OpenTeamScore(Net.LiveSession live)
    {
        teamScore ??= new PvPTeamScoreDialogController(live.PvpManager.Teams)
        {
            // OnShowResult: the result dialog 0x4ed2 opens when closed and closes when open (UIPvPTeamScoreDialog::OnCallback)
            ToggleResult = () => { if (TeamResultDialog is { } r) r.Close(); else OpenTeamResult(live); },
        };
        if (teamScoreMovie == null) teamScoreMovie = HostPvpDialog(teamScore, m => { if (teamScoreMovie == m) teamScoreMovie = null; });
        return teamScore;
    }

    /// <summary>CloseDialog(0x4ed3).</summary>
    void CloseTeamScore()
    {
        if (TeamScoreDialog is { } s) s.Close();
    }

    /// <summary>OpenDialog(0x4ed2): the made dialog, its movie loaded when it is not open.</summary>
    PvPTeamResultDialogController OpenTeamResult(Net.LiveSession live)
    {
        teamResult ??= new PvPTeamResultDialogController(live.PvpManager.Teams, hudModel.Tables)
        {
            OwnCharacterId = () => live.OwnFieldCharacterId,
            OwnPvpPoint = () => live.OwnFieldCharacterId != null ? live.Me.PvpPoint : null,
            Send = live.SendTalk,
            Sound = key => FieldAudio.Instance?.PlayUi(key),
        };
        if (teamResultMovie == null) teamResultMovie = HostPvpDialog(teamResult, m => { if (teamResultMovie == m) teamResultMovie = null; });
        return teamResult;
    }

    /// <summary>OpenDialog(0x4ed4) when it is closed (Unk_PvpEntryBlock::OnMessage 0x6f).</summary>
    PvPTeamFlagGagueDialogController OpenTeamFlagGauge()
    {
        teamFlagGauge ??= new PvPTeamFlagGagueDialogController { NowMs = () => (uint)Godot.Time.GetTicksMsec() };
        if (teamFlagGaugeMovie == null) teamFlagGaugeMovie = HostPvpDialog(teamFlagGauge, m => { if (teamFlagGaugeMovie == m) teamFlagGaugeMovie = null; });
        return teamFlagGauge;
    }

    /// <summary>UIPvPTeamFlagGagueDialog::vfunc_72 each frame while it is loaded: the hide after two seconds.</summary>
    void TeamFlagGaugeTick()
    {
        if (teamFlagGaugeMovie != null) teamFlagGauge?.Update();
    }
}
