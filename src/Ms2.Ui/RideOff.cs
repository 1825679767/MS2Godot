using System;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>The own pc's ride-off request (MyPC::SendRequestRideMode1 @0x14152c280, mypc.cpp:3566).</summary>
public static class RideOff
{
    /// <summary>CRideeData m_basic.m_nType (RidingTable basic type, FUN_140785190 @0x140785190).</summary>
    public const int TypeDefault = 0, TypeBattle = 1, TypeObject = 2;
    /// <summary>The notice FUN_141275260(0x655, 1, 0) shows: s_action_cant_ride.</summary>
    public const int CantRideNoticeId = 0x655;
    /// <summary>RideOffAction m_nType 0xf: the action that needs the mount's enableRideOffUI.</summary>
    public const int ActionTypeUi = 0xf;

    public enum Outcome
    {
        /// <summary>Not riding, or no ridee data: returns 1 without a send.</summary>
        NotRiding,
        /// <summary>A battle or object mount refuses an action whose m_n20 is 0: the s_action_cant_ride notice, returns 0.</summary>
        CantRide,
        /// <summary>Action type 0xf on a mount without enableRideOffUI: returns 0.</summary>
        Refused,
        /// <summary>RequestRide mode 1 is sent: returns 1.</summary>
        Sent,
    }

    /// <summary>FUN_140785190 (@0x140785190, unit_140781d80_ridingtable.cpp:214): basic type "default" 0, "battle" 1,
    /// "object" 2 (case-insensitive), anything else 0.</summary>
    public static int TypeOf(string basicType)
    {
        if (string.Equals(basicType, "battle", StringComparison.OrdinalIgnoreCase)) return TypeBattle;
        if (string.Equals(basicType, "object", StringComparison.OrdinalIgnoreCase)) return TypeObject;
        return TypeDefault;
    }

    /// <summary>
    /// SendRequestRideMode1: no ride or no ridee data returns without a send; a battle or object mount (type 1 or 2) refuses an
    /// action whose m_n20 is 0 with the s_action_cant_ride notice; action type 0xf needs the mount's enableRideOffUI; else
    /// <paramref name="request"/> (u8 1 and the action) is sent.
    /// </summary>
    public static Outcome Request(bool riding, bool hasRideeData, int rideeType, bool enableRideOffUI, int actionType,
        bool allowsBattleMount, IOutPacket request, Action<IOutPacket> send)
    {
        if (!riding || !hasRideeData) return Outcome.NotRiding;
        if ((rideeType == TypeBattle || rideeType == TypeObject) && !allowsBattleMount) return Outcome.CantRide;
        if (actionType == ActionTypeUi && !enableRideOffUI) return Outcome.Refused;
        send(request);
        return Outcome.Sent;
    }

    /// <summary>
    /// UIMainPlayerInfo::OnRideOff (@0x1419f3370, uimainplayerinfo.cpp:1446-1452), the dismount button of a mount with its own
    /// bar: SendRequestRideMode1 with RideOffActionRidingUI(0) (rideonaction.cpp:627-632: m_nType 15, m_n20 1, so a battle or
    /// object mount does not refuse it): u8 1, u8 15, u8 0. No follow-up runs after the answer (MyPC::vfunc_121 has no case 15).
    /// </summary>
    public static Outcome RequestFromUi(bool riding, bool hasRideeData, int rideeType, bool enableRideOffUI, Action<IOutPacket> send) =>
        Request(riding, hasRideeData, rideeType, enableRideOffUI, ActionTypeUi, allowsBattleMount: true,
            new Ms2.Net.Packets.RideOffSkillRequest(new Ms2.Net.Packets.RideOffAction(ActionTypeUi, 0)), send);

    /// <summary>
    /// Ours: the client sends the button's request on every click until the answer takes the mount away, so a double click asks
    /// twice, and the second one can reach a server that has the player on foot, or on the next mount. A click on a mount
    /// already asked for is dropped for <see cref="WaitMs"/>; after that the request counts as unanswered and may go again.
    /// </summary>
    public sealed class UiButtonGate
    {
        public const long WaitMs = 2000;
        object asked;
        long askedAt;

        /// <summary>Whether a click may ask for <paramref name="mount"/> (the ride's own object: the next ride has another).</summary>
        public bool MayAsk(object mount, long nowMs) => mount == null || !ReferenceEquals(mount, asked) || nowMs - askedAt >= WaitMs;

        public void Asked(object mount, long nowMs) { asked = mount; askedAt = nowMs; }

        public void Clear() { asked = null; askedAt = 0; }
    }

    /// <summary>MyPC::TryUseChairOrBed (@0x1415248d0, mypc.cpp:1734-1759) type constants for ladder and rope (RideOffTakeLR m_n2c).</summary>
    public const int LadderType = unchecked((int)0xbadf0a13), RopeType = unchecked((int)0xc13e30c8);
    /// <summary>RideOffActionAutoClimb m_nType (0x12 = 18, commonfiles/rideonaction.cpp:470, mypc.cpp:3522-3528).</summary>
    public const byte AutoClimbActionType = 18;

    /// <summary>
    /// MyPC::vfunc_121 (@0x141529f80, mypc.cpp:3370-3528) follow-up dispatch for cases 1 (RideOffUseSkill),
    /// 0x19 (RideOffUseGlideItem), 6 (RideOffTakeLR) and 0x12 (RideOffActionAutoClimb): runs only when the action carries
    /// its non-zero target (m_n28 != 0 for skill/glide, m_n2c != 0 for ladder/rope). Zero allocations.
    /// </summary>
    public static bool DispatchFollowUp(Ms2.Net.Packets.RideOffAction action,
        Action<Ms2.Net.Packets.RideOffUseSkill> onSkill,
        Action<Ms2.Net.Packets.RideOffUseGlideItem> onGlide,
        Action<Ms2.Net.Packets.RideOffTakeLR> onTakeLr,
        Action onAutoClimb = null)
    {
        switch (action)
        {
            case Ms2.Net.Packets.RideOffUseSkill s when s.Value28 != 0:
                onSkill?.Invoke(s);
                return onSkill != null;
            case Ms2.Net.Packets.RideOffUseGlideItem g when g.Value28 != 0:
                onGlide?.Invoke(g);
                return onGlide != null;
            case Ms2.Net.Packets.RideOffTakeLR lr when lr.Value2C != 0:
                onTakeLr?.Invoke(lr);
                return onTakeLr != null;
            case { Type: AutoClimbActionType }:
                onAutoClimb?.Invoke();
                return onAutoClimb != null;
            default:
                return false;
        }
    }
}
