using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// The perf gate's own buffs in a fight, the session's last window. <c>buffs</c>: <see cref="GateBuffsUp"/> buffs run beside the quick
/// bar while every <see cref="GateBuffEvery"/> frames the oldest one ends and another comes. They go in as the server's packets do, so
/// both kinds of icons do the same work.
/// </summary>
public partial class HudScene
{
    const int GateBuffsUp = 12, GateBuffEvery = 20, GateBuffKinds = 20, GateBuffWarm = GateBuffKinds * GateBuffEvery;
    int? gateBuffsAt;             // the frame the buffs come in, set when the windows before them are done
    int gateBuffKey;
    readonly List<uint> gateBuffIds = new();

    /// <summary>The buffs' steps, <paramref name="t"/> frames after the first ones came; true once they are done.</summary>
    bool GateBuffStep(int t)
    {
        const int start = GateBuffWarm + GateQuiet;
        if (t == 0)
        {
            ownBuffs.ServerTick = () => (uint)gateClockMs;
            playerInfo.TickMs = () => (uint)gateClockMs;
            // the first buffs of the player's data with an icon beside the bar
            for (uint id = 10000000; id < 72000000 && gateBuffIds.Count < GateBuffKinds; id += id % 1000 == 999 ? 9001u : 1u)
                if (hudModel.Tables.Additional.GetLevel(id, 1) is { } l && l.ShowIcon(true) && !l.IsHideBuffIcon) gateBuffIds.Add(id);
            if (gateBuffIds.Count < GateBuffKinds) GD.PushError($"perf gate: {gateBuffIds.Count} buffs with an icon in the data");
            for (int i = 0; i < GateBuffsUp; i++) GateBuffCome();
        }
        // every buff once before the window, which holds a fight's later buffs and not the first use of a picture
        else if (t < start + GateIdle && t % GateBuffEvery == 0 && (t <= GateBuffWarm || t >= start))
        {
            ownBuffs.Apply(new BuffPacket(BuffPacket.Remove, data.ObjectId, gateBuffKey - GateBuffsUp + 1, 1, 0, null, null));
            GateBuffCome();
        }
        if (t == GateBuffWarm + 1) GateCollect();
        else if (t == start) GateIdleStart("buffs");
        if (t != start + GateIdle) return false;
        GateIdleEnd();
        return true;
    }

    // 20 to 39 seconds each, so the numbers under the icons run and none ends by itself
    void GateBuffCome()
    {
        if (gateBuffIds.Count == 0) return;
        int key = ++gateBuffKey;
        uint now = (uint)gateClockMs;
        ownBuffs.Apply(new BuffPacket(BuffPacket.Add, data.ObjectId, key, 1, 0,
            new BuffState(now, now + 20000 + (uint)(key % 20) * 1000, gateBuffIds[key % gateBuffIds.Count], 1, 1 + key % 4, 1), null));
    }
}
