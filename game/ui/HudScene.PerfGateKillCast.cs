using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The perf gate's kill counter and cast bar in a fight, the session's last window. <c>killcast</c>: a kill every
/// <see cref="GateKillEvery"/> frames takes the combo from 12 to 27, past the step to the next grade, while casts of the bar's three
/// ways follow each other, the last of them broken off half way. Both go in through their controllers, so both kinds of drawing do the
/// same work.
/// </summary>
public partial class HudScene
{
    const int GateKillEvery = 20, GateCastEvery = 100, GateCastMs = 1500, GateKillRound = 60, GateKillBefore = 12, GateKillWarmEvery = 10;
    const int GateKillAgain = GateKillRound * GateKillWarmEvery, GateKillCastWarm = GateKillAgain + GateKillBefore * GateKillWarmEvery;
    int? gateKillCastAt;          // the frame the first kill comes, set when the windows before it are done
    long gateKillSkipMs;          // the first round's combo is long over when the window's begins

    /// <summary>The kills' and casts' steps, <paramref name="t"/> frames after the first one; true once they are done.</summary>
    bool GateKillCastStep(int t)
    {
        const int start = GateKillCastWarm + GateQuiet;
        if (t == 0)
        {
            KillCount.TickMs = () => (uint)(gateClockMs + gateKillSkipMs);
            CastingBar.NowMs = () => gateClockMs;
        }
        // every grade and every way once before the window, which holds a fight's later kills and casts and not the first use of a picture
        if (t < GateKillCastWarm)
        {
            if (t == GateKillAgain) { gateKillSkipMs = 60_000; KillCount.Hide(); }
            if (t % GateKillWarmEvery == 0) GateKill();
            GateCast(t);
        }
        else if (t == GateKillCastWarm + 1) GateCollect();
        else if (t == start) GateIdleStart("killcast");
        if (t >= start && t < start + GateIdle)
        {
            if ((t - start) % GateKillEvery == 0) GateKill();
            GateCast(t - start);
        }
        if (t == start + 50 && (KillCount.Shown < GateKillBefore || !CastingBar.IsCasting)) GD.PushError("perf gate: the kill counter or the cast bar does not show");
        if (t != start + GateIdle) return false;
        GateIdleEnd();
        return true;
    }

    void GateKill() => KillCount.OnNpcKilled(true, 1, 0, false, 50, 50);

    void GateCast(int t)
    {
        int way = t / GateCastEvery % 3;
        if (t % GateCastEvery == 0)
            CastingBar.StartCasting(null, new CastingParam
            {
                Duration = GateCastMs, ShowTime = way != 1, Text = "Perf gate", End = "Done", N10 = way == 2 ? 1 : 0,
                Str18 = way switch { 1 => "showBlue", 2 => "showchargingred_start", _ => "show" }, Str20 = way switch { 1 => "blue", 2 => "red2", _ => "yellow" },
            });
        else if (way == 2 && t % GateCastEvery == GateCastEvery / 2) CastingBar.Cancel();
    }
}
