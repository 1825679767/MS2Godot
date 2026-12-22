using Godot;
using Ms2.Ui;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The perf gate's item tooltips: the pointer going over a bag of gear. <c>hover_first</c> is the session's first item tooltip,
/// from its call to the end of the third frame after it; the <c>hover</c> window then shows a new one every
/// <see cref="GateHoverEvery"/> frames, each compared with a worn item, and takes the last one away, as a wheel turned over the
/// bag's slots does. What fills them (<see cref="ItemTooltip"/>) is in the window, as it is in a player's.
/// </summary>
public partial class HudScene
{
    const int GateHoverEvery = 3, GateHoverId = 0x4e2d00, GateHoverSettle = 30;
    int? gateHoverAt;             // the frame of the first tooltip, set when the windows before it are done
    int gateHovers;
    bool gateHoverChurn;
    GateMark gateHoverMark;
    List<Item> gateHoverItems;
    readonly Dictionary<string, object> gateHoverSlot = new() { ["x"] = 400.0, ["y"] = 200.0, ["width"] = 40.0, ["height"] = 40.0 };

    /// <summary>The hover steps, <paramref name="t"/> frames after the first tooltip's; true once they are done.</summary>
    bool GateHoverStep(int t)
    {
        if (t == -GateQuiet)
        {
            gateHoverItems = GateHoverGear();
            if (gateHoverItems.Count < 2) GD.PushError("perf gate: no gear for the item tooltips");
            GateCollect();
        }
        else if (t == 0) { gateHoverMark = GateMark.Now(); GateHover(); }
        else if (t == GateOpenFrames)
        {
            gateOut["hover_first"] = GateDelta(gateHoverMark, GateMark.Now());
        }
        // one of each first: the window is a player's later hovers, not the first use of each picture
        else if (t > GateOpenFrames && t <= GateOpenFrames + gateHoverItems.Count) GateHover();
        else if (t == GateOpenFrames + gateHoverItems.Count + GateHoverSettle - GateQuiet) { GateHoverEnd(); GateCollect(); }
        else if (t == GateOpenFrames + gateHoverItems.Count + GateHoverSettle) { GateIdleStart("hover"); gateHoverChurn = true; }
        int w = t - (GateOpenFrames + gateHoverItems.Count + GateHoverSettle);
        if (gateHoverChurn && w % GateHoverEvery == 0 && w < GateIdle) GateHover();
        if (w != GateIdle) return false;
        gateHoverChurn = false;
        GateHoverEnd();
        GateIdleEnd();
        return true;
    }

    void GateHover()
    {
        if (gateHoverItems.Count == 0) return;
        int i = gateHovers % gateHoverItems.Count;
        var tip = new ItemTooltip(hudModel, 0x80) { Localize = k => k };
        if (!tip.FillCompare(gateHoverItems[(i + 1) % gateHoverItems.Count], gateHoverItems[i])) return;
        GateHoverEnd();
        gateHovers++;
        UiHost.Tooltips?.Call("createTooltip", new object[] { GateHoverId + gateHovers, tip.Data, gateHoverSlot });
    }

    void GateHoverEnd()
    {
        if (gateHovers > 0) UiHost.Tooltips?.Call("destroyTooltip", new object[] { GateHoverId + gateHovers });
    }

    /// <summary>Two pieces of gear of each kind.</summary>
    List<Item> GateHoverGear()
    {
        var res = new List<Item>();
        foreach (int kind in new[] { 11200001, 11300001, 11400001, 11500001, 11600001, 11700001, 11800001, 11900001, 12000001, 12100001, 13000001, 13100001 })
            for (int k = 0, n = 0; k < 40 && n < 2; k++)
                if (hudModel.Tables.Items.Get(kind + k) != null && Item.Create(hudModel.Tables.Items, kind + k, 4) is { } item) { res.Add(item); n++; }
        return res;
    }
}
