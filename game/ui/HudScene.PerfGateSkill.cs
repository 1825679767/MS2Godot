using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// The perf gate's skill window, open and used. <c>skill_raise</c>: every <see cref="GateRaiseEvery"/> frames a skill goes a level
/// up or down again, as a player trying a build does. <c>skill_rank</c>: every <see cref="GateRankEvery"/> frames the other rank's
/// tree is shown. The calls are the ones the window's buttons make, so both kinds of window do the same work.
/// </summary>
public partial class HudScene
{
    const int GateRaiseEvery = 5, GateRankEvery = 10, GateSkillPicks = 6, GateSkillSettle = 30;
    int? gateSkillAt;             // the frame the window opens in, set when the windows before it are done
    int gateSkillCalls, gateSkillRanks;
    double[] gateSkillIds = [];
    static readonly object[] GateSkillArg = new object[1];

    /// <summary>The skill window's steps, <paramref name="t"/> frames after its opening; true once they are done.</summary>
    bool GateSkillStep(int t)
    {
        const int warm = GateSkillSettle, raise = warm + GateSkillPicks * 4 * GateRaiseEvery + GateSkillSettle, rankWarm = raise + GateIdle, rank = rankWarm + 4 * GateRankEvery + GateSkillSettle;
        if (t == 0)
        {
            OpenSkillBook();
            // a player of the second job rank: the offline one's book is of the first, where the other tree is refused
            if (skillBook is { Jobs: { } jobs })
                jobs.Read(2, jobs.JobGroupId, Ms2.Ui.UiFixture.NewCharacterSkillBook(hudModel.Tables.Skills.Jobs, jobs.JobGroupId).Skills);
        }
        else if (t == warm - 1) GateSkillPick();   // by now the window has its tree, which comes after the opening
        // every call of the windows once before them: they hold a player's later clicks, not the first use of a picture
        else if (t >= warm && t < raise - GateSkillSettle) { if ((t - warm) % GateRaiseEvery == 0) GateSkillRaise((t - warm) / GateRaiseEvery); }
        else if (t == raise - GateQuiet) GateCollect();
        else if (t >= raise && t < rankWarm)
        {
            if (t == raise) GateIdleStart("skill_raise");
            if ((t - raise) % GateRaiseEvery == 0) GateSkillRaise((t - raise) / GateRaiseEvery);
        }
        if (t == rankWarm) GateIdleEnd();
        if (t >= rankWarm && t < rank - GateSkillSettle) { if ((t - rankWarm) % GateRankEvery == 0) GateSkillRank((t - rankWarm) / GateRankEvery); }
        else if (t == rank - GateQuiet) GateCollect();
        else if (t >= rank && t < rank + GateIdle)
        {
            if (t == rank) GateIdleStart("skill_rank");
            if ((t - rank) % GateRankEvery == 0) GateSkillRank((t - rank) / GateRankEvery);
        }
        if (t != rank + GateIdle) return false;
        GateIdleEnd();
        if (gateSkillCalls == 0 || gateSkillRanks == 0) GD.PushError($"perf gate: the skill window took {gateSkillCalls} level and {gateSkillRanks} rank calls");
        skillBook?.Close();
        return true;
    }

    // points to spend in both ranks, and the skills to raise
    void GateSkillPick()
    {
        if (skillBook is not { Simulator: not null } c) return;
        GateSkillRank(1);
        for (int rank = 1; rank <= 2; rank++)
        {
            if (!c.Points.BySource.TryGetValue(0, out var from)) c.Points.BySource[0] = from = new();
            from[rank] = 90;
            c.Points.ByRank[rank] = 90;
        }
        c.OnSkillPointsChanged();
        gateSkillIds = c.Jobs.GetSkills(false, true).Where(s => c.Simulator.CanLevelUp(s.Id)).Take(GateSkillPicks).Select(s => (double)s.Id).ToArray();
    }

    // two levels up, two down, then the next skill
    void GateSkillRaise(int n)
    {
        if (gateSkillIds.Length == 0) return;
        GateSkillArg[0] = gateSkillIds[n / 4 % gateSkillIds.Length];
        if (skillBook.OnCallback(n % 4 < 2 ? "onSkillPointUp" : "onSkillPointDown", GateSkillArg)) gateSkillCalls++;
    }

    void GateSkillRank(int n)
    {
        if (skillBook is not { } c) return;
        int was = c.JobLevel;
        GateSkillArg[0] = n % 2 == 0 ? 1.0 : 0.0;
        c.OnCallback("onChangeSubJob", GateSkillArg);
        if (c.JobLevel != was) gateSkillRanks++;
    }
}
