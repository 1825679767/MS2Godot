using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The ride item that comes back by itself: a ride off the pc did not ask for itself (<see cref="RideOffAction.Arg"/> not 0:
/// a ladder or rope, a climb wall, water) keeps the ride-on action, and the first standing or walking frame on land rides
/// the same item again. MyPC::vfunc_121 (@0x14152c670, mypc.cpp:3348-3369) keeps it (m_sp1608, the ride-on action cast to
/// RideOnActionUseItem) and MyPC::FUN_14152dbc0 (@0x14152dbc0, mypc.cpp:4576-4608), called each frame (mypc.cpp:2953) and
/// by StateLand::vfunc_4 (stateland.cpp:97), sends the request. Also the once-only guard of those ride offs.
/// </summary>
public sealed class RideReturn
{
    /// <summary>How long a ride off that got no answer holds the next one back. Ours: the client has no such test and sends
    /// the water ride off again on each state entry; a server that is late (a slow link) would get two for one ride.</summary>
    public const long AnswerWaitMs = 3000;

    /// <summary>StateIdle's sub on water (GetCurSubState 7), where nothing is sent (mypc.cpp:4583).</summary>
    public const int WaterIdleSub = 7;

    long itemUid;
    RideOffAction sent;
    long sentAt;

    /// <summary>A ride item waits to come back (MyPC::FUN_141523c00, mypc.cpp:1635): LiftCubeAction polls and uses nothing.</summary>
    public bool Pending => itemUid != 0;
    /// <summary>The kept item's uid, 0 for none.</summary>
    public long ItemUid => itemUid;

    /// <summary>Whether a ride off of this kind may be sent now: none is waiting for its answer.</summary>
    public bool MaySend(long nowMs) => sent == null || nowMs - sentAt >= AnswerWaitMs;

    /// <summary>A ride off of this kind went out.</summary>
    public void Sent(RideOffAction action, long nowMs) { sent = action; sentAt = nowMs; }

    /// <summary>
    /// The ride off arrived: the action whose follow-up runs. The client runs the answer's own action. A server that answers
    /// every forced ride off as the plain type 0 (the KMS2 emulators before 2026-11 do) would lose the grab of the ladder or
    /// wall, and with the ride item coming back the pc would ride off and on at the ladder for ever: there the action that was
    /// sent is the one that runs.
    /// </summary>
    public RideOffAction Answered(RideOffAction answer)
    {
        var asked = sent;
        sent = null;
        if (asked != null && asked.Type != 0 && answer is { Type: 0 } && answer.Arg != 0) return asked;
        return answer;
    }

    /// <summary>
    /// MyPC::vfunc_121 (mypc.cpp:3366-3369): an action with an argument keeps <paramref name="rideOn"/>, the ride-on action the
    /// pc had before the ride off, when it was a ride item's (type 1), else keeps none. An action without one leaves the kept
    /// item as it is. Without a ride-on action (a second answer for one ride) ours leaves it too.
    /// </summary>
    public void Keep(RideOffAction answer, RideOnAction rideOn)
    {
        if (answer == null || answer.Arg == 0 || rideOn == null) return;
        itemUid = rideOn.Type == 1 ? rideOn.ItemUid : 0;
    }

    /// <summary>The pc sits on a mount: no ride off waits for an answer any more, and an item kept from before is dropped. The
    /// client keeps it: a pc sent off mount A by water that rides a swimming mount B ashore and gets off gets A under it,
    /// unasked. Ours brings back only the mount the last forced ride off took.</summary>
    public void RodeOn() { sent = null; itemUid = 0; }

    /// <summary>The pc chose a mount itself (a summon's request went out, or it boarded another player's): the kept item is
    /// dropped, so no second ride on follows the chosen one.</summary>
    public void Chosen() => itemUid = 0;

    /// <summary>~MyPC, or a new session: nothing is kept and nothing waits.</summary>
    public void Clear() { itemUid = 0; sent = null; }

    /// <summary>Whether FUN_14152dbc0 goes on in this state (mypc.cpp:4580-4584): standing (1) or walking (2), not idle on
    /// water.</summary>
    public static bool StateAllows(int state, int sub) => state is 1 or 2 && sub != WaterIdleSub;

    /// <summary>Whether the server can take the ride on for the kept item: CanUseItem's tests (<see cref="RideItemUse.CanUseItem"/>)
    /// but the cooldown, which a ride that goes on does not wait for. The client asks without them.</summary>
    public static bool ItemAllows(RideItemUse.CanUseFacts f)
    {
        f.Cooling = false;
        return !f.Expired && RideItemUse.CanUseItem(f, out _, out _, out _);
    }

    /// <summary>Takes the kept item for its one request (m_sp1608 = 0, mypc.cpp:4606); what the server answers does not bring it
    /// back.</summary>
    public long Take() { long uid = itemUid; itemUid = 0; return uid; }
}
