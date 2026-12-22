using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// CGameRule's tree watering context (GetTreeWatering): GameEventTreeWatering's OnStart sets it, its vfunc_6 (the event's stop)
/// clears it (gameeventcontext.cpp:1660-1735). GameEventManagerCli::Dispatch runs those as for the reactor events
/// (<see cref="ReactorRule"/>): kinds 0 and 1 add an id not held yet, 2 removes, 3 stops the previous event of the id and starts
/// the new one.
/// </summary>
public sealed class TreeWateringRule
{
    readonly Dictionary<int, TreeWateringEvent> events = new();

    /// <summary>The running tree watering event's context, or null.</summary>
    public TreeWateringEvent Current { get; private set; }

    public void Apply(GameEventMessage m)
    {
        switch (m.Kind)
        {
            case 0:
            case 1:
                foreach (var e in m.TreeWateringEvents)
                {
                    if (events.ContainsKey(e.Id)) continue;
                    Current = e;
                    events[e.Id] = e;
                }
                break;
            case 2:
                foreach (int id in m.RemovedIds)
                {
                    if (!events.Remove(id)) continue;
                    Current = null;
                }
                break;
            case 3:
                foreach (var e in m.TreeWateringEvents)
                {
                    if (events.ContainsKey(e.Id)) Current = null;
                    events[e.Id] = e;
                    Current = e;
                }
                break;
        }
    }

    /// <summary>GameEventManagerCli::Clear, when the game scene is left.</summary>
    public void Clear()
    {
        events.Clear();
        Current = null;
    }
}

/// <summary>What TreeWateringAction reads of the own player and the world.</summary>
public struct TreeWateringFacts
{
    /// <summary>The local player exists, is not dead and its move gate (Unk_PCMove::FUN_141683ef0) passes.</summary>
    public bool Usable;
    /// <summary>GetCurStateId().</summary>
    public int State;
    /// <summary>FindEntityByName(the context's tree name) found the tree; its Position (property 0xfd95ca52).</summary>
    public bool TreeFound;
    public float PlanarDistance;
    /// <summary>The user values list 0's 0x777 (the waterings) and 0x778 (the bonuses) under the context's event id.</summary>
    public int Watered, Bonused;
    /// <summary>FUN_140a5e2e0(water item): the bag holds the water item.</summary>
    public bool HasWaterItem;
    /// <summary>GetServerTime() in seconds, for IsInEmotionDay.</summary>
    public long Now;
}

/// <summary>
/// TreeWateringAction (action key 0x1c, actionkeyobject.cpp:3118-3212). vfunc_1 (@0x1409602c0): with a context, a usable local
/// player not in states 0x3e (StateTreeWatering) or 0x1e, and the context's tree within 400 planar units, it reads the two user
/// values and applies for a watering (fewer than the daily limit and the water item held) or a bonus (an emotion day, fewer
/// than the bonus limit and the daily limit reached). vfunc_2 (@0x1409606a0) starts StateTreeWatering with the water animation
/// and kind 0xa0, or the bonus animation and kind 0xa1. vfunc_6 (@0x140960a10) is the tooltip caption, common 0xd19 or 0xd1a.
/// </summary>
public static class TreeWateringAction
{
    public const int ActionKey = 0x1c;
    public const int StateId = 0x3e;
    public const int KindWater = 0xa0, KindBonus = 0xa1;
    public const int WaterCaptionId = 0xd19, BonusCaptionId = 0xd1a;
    public const int WateredValue = 0x777, BonusedValue = 0x778;
    public const float Range = 400.0f;

    /// <summary>vfunc_1.</summary>
    public static bool Applies(TreeWateringEvent ctx, in TreeWateringFacts f)
    {
        if (ctx == null || !f.Usable) return false;
        if (f.State == StateId || f.State == 0x1e) return false;
        if (!f.TreeFound || !(f.PlanarDistance < Range)) return false;
        if (f.Watered < ctx.DailyLimit && f.HasWaterItem) return true;
        return ctx.IsInEmotionDay(f.Now) && f.Bonused < ctx.BonusLimit && f.Watered >= ctx.DailyLimit;
    }

    /// <summary>vfunc_2: the state kind and its animation, or 0 when neither applies (the values the last vfunc_1 read).</summary>
    public static int Activate(TreeWateringEvent ctx, in TreeWateringFacts f, out string animation)
    {
        animation = null;
        if (ctx == null) return 0;
        if (f.HasWaterItem && f.Watered < ctx.DailyLimit) { animation = ctx.StateWater; return KindWater; }
        if (ctx.IsInEmotionDay(f.Now) && f.Bonused < ctx.BonusLimit && f.Watered >= ctx.DailyLimit)
        {
            animation = ctx.StateBonus;
            return KindBonus;
        }
        return 0;
    }

    /// <summary>vfunc_6: the caption's common id, 0 for "" (the bonus caption does not test the daily limit).</summary>
    public static int CaptionId(TreeWateringEvent ctx, in TreeWateringFacts f)
    {
        if (ctx == null) return 0;
        if (f.Watered < ctx.DailyLimit && f.HasWaterItem) return WaterCaptionId;
        if (ctx.IsInEmotionDay(f.Now) && f.Bonused < ctx.BonusLimit) return BonusCaptionId;
        return 0;
    }
}

/// <summary>What StateTreeWatering does to the world through its owner, the local player.</summary>
public interface ITreeWateringHost
{
    void Send(IOutPacket packet);
    string Common(int id);
    /// <summary>The casting bar 0x4e72: StartCastingText(listener, text, ms, false, true, "") and FUN_1418e1390 (stop).</summary>
    void StartCasting(ICastingEventListener listener, string text, int durationMs);
    void CancelCasting();
    /// <summary>PlayAnimation(name, speed, false, false) and the idle state's animation.</summary>
    void PlayAnimation(string name);
    void PlayIdle();
    /// <summary>A held item goes with PC::SendRequestCube (<see cref="HeldItemState.TreeWatering"/>).</summary>
    void ReleaseHeldItem();
}

/// <summary>
/// StateTreeWatering (actor state 0x3e, unit_140ad5280_statetreewateringcontext.cpp) for the local player. vfunc_4 (@0x140ad5510)
/// clears the finished flag, releases a held item and starts the casting bar with this state as its listener: common 0xd1b for
/// SummonRideeDuration ms (kind 0xa0) or 0xd1c for TreewateringEmotion ms (kind 0xa1); vfunc_9 plays the data's animation.
/// OnCastingFinished (@0x140ad5c30) sets the flag; the next vfunc_8 (@0x140ad58a0) sends TreeWatering (0 for 0xa0, 1 for 0xa1)
/// and returns to idle. A move input in vfunc_8 sends the owner to the walk state, which leaves this one; a hit returns to idle
/// (vfunc_6); leaving stops the bar (vfunc_5).
/// </summary>
public sealed class TreeWateringState : ICastingEventListener
{
    public const int WaterLabelId = 0xd1b, BonusLabelId = 0xd1c;

    readonly ITreeWateringHost host;

    public TreeWateringState(ITreeWateringHost host) { this.host = host; }

    public int Kind { get; private set; }
    /// <summary>StateTreeWateringData's animation, which its vfunc_1 writes as the record's m_str70.</summary>
    public string Animation { get; private set; } = "";
    /// <summary>m_n48: the bar finished.</summary>
    public bool CastDone { get; private set; }
    public bool Finished { get; private set; } = true;
    public bool Sent { get; private set; }
    public bool Running => !Finished;

    /// <summary>vfunc_4's duration: SummonRideeDuration (default 5000) for any kind but 0xa1, TreewateringEmotion (default 3000)
    /// for 0xa1 (constantsblocks.cpp).</summary>
    public static int Duration(int kind, Func<string, int, int> constant) =>
        kind == TreeWateringAction.KindBonus ? constant("TreewateringEmotion", 3000) : constant("SummonRideeDuration", 5000);

    /// <summary>vfunc_4's text: 0xd1b for 0xa0, 0xd1c for 0xa1, common 0 otherwise.</summary>
    public static int LabelId(int kind) => kind switch
    {
        TreeWateringAction.KindWater => WaterLabelId,
        TreeWateringAction.KindBonus => BonusLabelId,
        _ => 0,
    };

    /// <summary>vfunc_4 then vfunc_9 for the local player with StateTreeWateringData(animation).</summary>
    public void Begin(int kind, int durationMs, string animation)
    {
        Kind = kind;
        Animation = animation ?? "";
        CastDone = false;
        Sent = false;
        Finished = false;
        host.ReleaseHeldItem();
        host.StartCasting(this, host.Common(LabelId(kind)) ?? "", durationMs);
        if (kind == TreeWateringAction.KindWater || kind == TreeWateringAction.KindBonus) host.PlayAnimation(animation ?? "");
    }

    /// <summary>vfunc_8: after the bar finished the request goes and the state returns to idle; else a move input leaves the
    /// state for the walk state. True: the state holds the body this frame.</summary>
    public bool Update(bool moveInput)
    {
        if (Finished) return false;
        if (CastDone)
        {
            if (Kind == TreeWateringAction.KindWater) host.Send(new TreeWateringRequest(TreeWateringRequest.Water));
            if (Kind == TreeWateringAction.KindBonus) host.Send(new TreeWateringRequest(TreeWateringRequest.Bonus));
            Sent = true;
            host.PlayIdle();
            LeaveState();
            return false;
        }
        if (moveInput) { host.PlayIdle(); LeaveState(); return false; }
        return true;
    }

    /// <summary>vfunc_6: a hit returns to idle.</summary>
    public void Hit()
    {
        if (Finished) return;
        host.PlayIdle();
        LeaveState();
    }

    /// <summary>vfunc_5: the bar stops.</summary>
    public void LeaveState()
    {
        if (Finished) return;
        Finished = true;
        host.CancelCasting();
    }

    /// <summary>OnCastingFinished (@0x140ad5c30): m_n48 = 1.</summary>
    public void OnCastingFinished() { if (!Finished) CastDone = true; }

    /// <summary>The bar's slot 1: StateTreeWatering does not override it.</summary>
    public void OnCastingCancelled() { }
}
