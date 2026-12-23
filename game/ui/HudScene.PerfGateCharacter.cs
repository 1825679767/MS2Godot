using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// The perf gate's character window, open and used. <c>char_tab</c>: every <see cref="GateCharEvery"/> frames the next of the first
/// three tabs (equipment, outfit, gemstones) is picked. <c>char_stats</c>: as often a stat of the player changes, as gear or a buff
/// changes it, and the window takes the record again (its profile and its stat list). Both kinds of window do the same work.
/// </summary>
public partial class HudScene
{
    const int GateCharEvery = 10, GateCharSettle = 30, GateCharTabs = 3, GateCharWarm = GateCharSettle + 2 * GateCharTabs * GateCharEvery;
    int? gateCharAt;              // the frame the window opens in, set when the windows before it are done
    int gateCharTabs, gateCharStats;
    static readonly object[] GateCharArg = new object[1];

    /// <summary>The character window's steps, <paramref name="t"/> frames after its opening; true once they are done.</summary>
    bool GateCharacterStep(int t)
    {
        const int tab = GateCharWarm + GateCharSettle, statWarm = tab + GateIdle, stat = statWarm + 2 * GateCharTabs * GateCharEvery + GateCharSettle;
        if (t == 0) ToggleMyInfo();
        // every call of the windows once or more before them: they hold a player's later clicks, not the first use of a picture
        else if (t >= GateCharSettle && t < GateCharWarm) { if ((t - GateCharSettle) % GateCharEvery == 0) GateCharTab((t - GateCharSettle) / GateCharEvery); }
        else if (t == tab - GateQuiet) GateCollect();
        else if (t >= tab && t < statWarm)
        {
            if (t == tab) { GateIdleStart("char_tab"); gateCharTabs = 0; }
            if ((t - tab) % GateCharEvery == 0) GateCharTab((t - tab) / GateCharEvery);
        }
        if (t == statWarm) { GateIdleEnd(); int done = gateCharTabs; GateCharTab(0); gateCharTabs = done; }  // back to the first tab, not one of the counted ones
        if (t >= statWarm && t < stat - GateCharSettle) { if ((t - statWarm) % GateCharEvery == 0) GateCharStat(); }
        else if (t == stat - GateQuiet) GateCollect();
        else if (t >= stat && t < stat + GateIdle)
        {
            if (t == stat) { GateIdleStart("char_stats"); gateCharStats = 0; }
            if ((t - stat) % GateCharEvery == 0) GateCharStat();
        }
        if (t != stat + GateIdle) return false;
        GateIdleEnd();
        const int calls = GateIdle / GateCharEvery;
        if (gateCharTabs != calls || gateCharStats != calls) GD.PushError($"perf gate: the character window took {gateCharTabs} tab and {gateCharStats} stat changes, not {calls}");
        myInfo?.Close();
        return true;
    }

    void GateCharTab(int n)
    {
        if (myInfo is not { IsClosed: false } c) return;
        GateCharArg[0] = (double)(n % GateCharTabs);
        c.OnCallback("onChangeTab", GateCharArg);
        if (c.ShownBag == (n % GateCharTabs == 2 ? c.GemBagName : c.EquipBagName)) gateCharTabs++;
    }

    // the record's timer is wall time: a due time in the past makes both rebuilds fall into the next frame, on every machine
    void GateCharStat()
    {
        if (myInfo is not { IsClosed: false } c) return;
        OfflineMe().Stats2[0] += 1;
        c.MarkChanged(0);
        gateCharStats++;
    }
}
