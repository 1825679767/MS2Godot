using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// The perf gate's target bar in a fight, the session's last window. <c>target</c>: a boss with <see cref="GateTargetEffects"/>
/// effects is hit every <see cref="GateHitEvery"/> frames, so its fill is moving in every frame and its number changes with every
/// hit. The hits and the effects go in where the server's packets do, so both kinds of bars do the same work.
/// </summary>
public partial class HudScene
{
    const int GateTargetEffects = 6, GateHitEvery = 20, GateHits = 40, GateTargetWarm = GateHits * GateHitEvery, GateTargetId = int.MaxValue - 1;
    const long GateTargetHp = 1_234_567_890;
    int? gateTargetAt;            // the frame the target comes, set when the windows before it are done

    /// <summary>The target's steps, <paramref name="t"/> frames after it came; true once they are done.</summary>
    bool GateTargetStep(int t)
    {
        const int start = GateTargetWarm + GateQuiet;
        if (t == 0) GateTargetCome();
        // the bar once from full to nearly empty before the window, which holds a fight's later hits and not the first use of a digit
        else if (t < start + GateIdle && t % GateHitEvery == 0 && (t <= GateTargetWarm || t >= start)) GateHit(t / GateHitEvery % GateHits);
        if (t == GateTargetWarm + 1) GateCollect();
        else if (t == start)
        {
            if (!TargetBar.BossBarShown || TargetBar.CurrentId != GateTargetId) GD.PushError($"perf gate: the target bar does not show (id {TargetBar.CurrentId}, visible {TargetBar.Shown}, hits taken from {TargetBar.LocalTargetId}, own {data.ObjectId})");
            GateIdleStart("target");
        }
        if (t != start + GateIdle) return false;
        GateIdleEnd();
        return true;
    }

    void GateTargetCome()
    {
        // the buffs of the window before go, so that this one holds the target's alone
        for (int key = gateBuffKey - GateBuffsUp + 1; key <= gateBuffKey; key++)
            ownBuffs.Apply(new BuffPacket(BuffPacket.Remove, data.ObjectId, key, 1, 0, null, null));
        TargetBar.TickMs = () => (uint)gateClockMs;
        TargetBar.LocalTargetId = data.ObjectId;       // whose hits bring a new target up: a server's enter packet sets it, and there is none here
        var a = TargetBar.Track(GateTargetId);
        (a.IsNpc, a.NpcId, a.NpcClass, a.IsBoss, a.Name, a.Level, a.Race) = (true, 21000001, 3, true, "Perf gate", 50, 1);
        (a.MaxHp, a.Hp, a.PrevHp) = (GateTargetHp, GateTargetHp, GateTargetHp);
        GateHit(1);
        var effects = new AdditionalBuffList(hudModel.Tables.Additional.GetLevel)
        {
            OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => TargetBar, UpperTargetId = data.ObjectId, ServerTick = () => (uint)gateClockMs,
        };
        for (int i = 0; i < Math.Min(GateTargetEffects, gateBuffIds.Count); i++)
            effects.Apply(new BuffPacket(BuffPacket.Add, GateTargetId, i + 1, data.ObjectId, 0, new BuffState(0, 0, gateBuffIds[i], 1, 1 + i % 3, 1), 0));
    }

    void GateHit(int n)
    {
        var a = TargetBar.Track(GateTargetId);
        a.PrevHp = a.Hp;
        a.Hp = GateTargetHp / GateHits * (GateHits - n) + n;
        TargetBar.Damaged(GateTargetId, data.ObjectId, data.ObjectId);
    }
}
