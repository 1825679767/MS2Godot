using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// The team PvP's dialog part of Unk_PvpEntryBlock::OnMessage (@0x14101b830, unit_14101b7f0_pvpteammembertables.cpp:71-160), after
/// <see cref="PvpTeamTables.Apply"/> took 0x6c and 0x6d. The host gives the dialogs: the result dialog 0x4ed2 once made, open or
/// closed (CUIService keeps a dialog object after its close; FUN_14101c850 finds it), or with <c>open</c> set opened first when it
/// is closed; the score dialog 0x4ed3 when it is there (FUN_14101c8f0); the flag gauge 0x4ed4 opened when closed (FUN_14101c7b0).
/// </summary>
public sealed class PvpTeamDialogs
{
    /// <summary>The common strings of 0x70 (the kinds 0xb15 / 0xb16, the outcomes 0xb17-0xb19, the line 0xb1a) and 0x71 (0xb1b /
    /// 0xb1c).</summary>
    public const int NoticeKindA = 0xb15, NoticeKindB = 0xb16, NoticeOutcome0 = 0xb17, NoticeLine = 0xb1a,
        FlagNoticeA = 0xb1b, FlagNoticeB = 0xb1c;
    /// <summary>ShowSystemNotice(text, 4, 1).</summary>
    public const int NoticeType = 4;
    /// <summary>The trigger timer dialog 0x4e95 Pvp 0x6e closes with the score dialog.</summary>
    public const int TriggerTimerUiId = 0x4e95;

    /// <summary>GetStringCommon(id).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>The text to draw for a player's name (streamer mode's label, <see cref="UiModel.ShownName"/>).</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>ShowSystemNotice(text, 4, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The result dialog 0x4ed2: the made one (open or closed), opened first with <c>open</c>; null before it was made
    /// without <c>open</c>.</summary>
    public Func<bool, PvPTeamResultDialogController> ResultDialog = _ => null;
    /// <summary>The score dialog 0x4ed3 when it is open.</summary>
    public Func<PvPTeamScoreDialogController> ScoreDialog = () => null;
    /// <summary>CloseDialog(0x4ed3) and CloseDialog(0x4e95).</summary>
    public Action CloseScoreAndTimer = () => { };
    /// <summary>The flag gauge 0x4ed4, opened first when it is closed.</summary>
    public Func<PvPTeamFlagGagueDialogController> FlagGauge = () => null;

    /// <summary>The last 0x70 / 0x71 notice text, for checks.</summary>
    public string LastNotice { get; private set; }

    /// <summary>
    /// 0x6b: a made result dialog resets and takes the own team; 0x6c (scores already held): the score dialog and the result
    /// dialog show them; 0x6d (the row already held): the result dialog's members; 0x6e: the score dialog and the trigger timer
    /// close, a made result dialog takes the result, then it opens when closed; 0x6f: the flag gauge opens when closed and takes the
    /// value / 10; 0x70: kind 1 / 2 and outcome 0-2 make common 0xb1a(kind, outcome) as a type 4 system notice, any other value
    /// nothing; 0x71: kind 1 / 2 makes common 0xb1b / 0xb1c(name) as a type 4 notice.
    /// </summary>
    public void OnTeam(PvpMessage m)
    {
        switch (m)
        {
            case PvpTeamReset:
                if (ResultDialog(false) is { } reset)
                {
                    reset.ResetResult();
                    reset.SetMyTeam();
                }
                break;
            case PvpTeamScores:
                ScoreDialog()?.UpdateScore();
                ResultDialog(false)?.UpdateScore();
                break;
            case PvpTeamMemberRecord:
                ResultDialog(false)?.UpdateTeamMembers();
                break;
            case PvpTeamResult r:
                CloseScoreAndTimer();
                ResultDialog(false)?.SetResult(r.Team, r.Count);
                ResultDialog(true);
                break;
            case PvpTeamFlagGauge g:
                FlagGauge()?.SetRedTeamGaugePercent(g.Value / 10);
                break;
            case PvpTeamNotice n:
            {
                int kind = n.Kind == 1 ? NoticeKindA : n.Kind == 2 ? NoticeKindB : 0;
                if (kind == 0 || n.Outcome is < 0 or > 2) break;
                ShowNotice(ClientFormat.Format(Common(NoticeLine), Common(kind), Common(NoticeOutcome0 + n.Outcome)));
                break;
            }
            case PvpTeamFlagNotice f:
                if (f.Kind == 1) ShowNotice(ClientFormat.Format(Common(FlagNoticeA), ShownName(f.Name) ?? ""));
                else if (f.Kind == 2) ShowNotice(ClientFormat.Format(Common(FlagNoticeB), ShownName(f.Name) ?? ""));
                break;
        }
    }

    void ShowNotice(string text)
    {
        LastNotice = text;
        Notice(text);
    }
}
