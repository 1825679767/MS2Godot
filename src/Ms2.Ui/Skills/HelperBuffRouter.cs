using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// OnBuff's owner routing for the own pc and its two helper actors, and the helpers' own AdditionalCliLists. OnBuff
/// (FUN_141bd1200, scenestategame.cpp:7591-7603) finds the actor by the packet's owner object id and hands the packet to that
/// actor's list: the own MyPC's, the own mount's (the Ridee the ride on makes, PCBase::vfunc_120, pcbase.cpp:3290-3345) or the
/// own construction guide's (the CGuideObject OnGuideObject makes, scenestategame.cpp:12256-12317). Ridee and CGuideObject
/// derive from PCBase (ridee.h:39, cubecraft_1.h:68), so each runs the whole AdditionalCliList::Update of its own list from
/// PCBase::vfunc_53 (pcbase.cpp:3727-3743; Ridee::vfunc_53 ridee.cpp:1147 and CGuideObject::vfunc_53 cubecraft_1.cpp:495 call
/// it first). A helper's list lives and dies with its actor: a new mount or guide starts with an empty list (PCBase::vfunc_15's
/// ClearAll, pcbase.cpp:873, when the old actor goes).
/// </summary>
public sealed class HelperBuffRouter
{
    /// <summary>Whose list an OnBuff packet goes to.</summary>
    public enum Owner { Other, Own, Ridee, Guide }

    /// <summary>
    /// The actor of a packet's owner id: the own pc first (its id is tested before any other, as the session's own list
    /// always took it), then the own mount, then the own guide; 0 or any other id is another actor's (<see cref="Owner.Other"/>).
    /// </summary>
    public static Owner Route(int owner, int selfId, int rideeId, int guideId)
    {
        if (owner == selfId) return Owner.Own;
        if (owner == 0) return Owner.Other;
        if (owner == rideeId) return Owner.Ridee;
        if (owner == guideId) return Owner.Guide;
        return Owner.Other;
    }

    /// <summary>Makes a helper's new list (the session gives it its level rows, server tick, effect service and body), by the
    /// helper kind and its object id.</summary>
    public Func<Owner, int, AdditionalBuffList> NewList;

    AdditionalBuffList ridee, guide;
    int rideeId, guideId;

    /// <summary>The own mount's list, null without a mount or before its first buff.</summary>
    public AdditionalBuffList Ridee => ridee;
    /// <summary>The own construction guide's list, null without a guide or before its first buff.</summary>
    public AdditionalBuffList Guide => guide;
    /// <summary>The object id of the mount whose list is held, 0 without one.</summary>
    public int RideeId => ridee != null ? rideeId : 0;
    /// <summary>The object id of the guide whose list is held, 0 without one.</summary>
    public int GuideId => guide != null ? guideId : 0;

    /// <summary>A helper packet (<see cref="Owner.Ridee"/> or <see cref="Owner.Guide"/>) to its list (Add, Remove or
    /// DecodeModifyPacket); a held list of another actor goes first. The list it went to, null for any other kind.</summary>
    public AdditionalBuffList Apply(Owner kind, BuffPacket b)
    {
        var list = kind switch
        {
            Owner.Ridee => Take(ref ridee, ref rideeId, kind, b.OwnerObjectId),
            Owner.Guide => Take(ref guide, ref guideId, kind, b.OwnerObjectId),
            _ => null,
        };
        list?.Apply(b);
        return list;
    }

    AdditionalBuffList Take(ref AdditionalBuffList list, ref int listId, Owner kind, int id)
    {
        if (list != null && listId != id) Drop(ref list);
        if (list != null) return list;
        listId = id;
        return list = NewList?.Invoke(kind, id) ?? throw new InvalidOperationException("HelperBuffRouter.NewList is not set");
    }

    static void Drop(ref AdditionalBuffList list)
    {
        list?.ClearAll();
        list = null;
    }

    /// <summary>The mount went or another came (the ride off, a new ride on, a swap): its list goes with it.</summary>
    public void DropRidee() => Drop(ref ridee);
    /// <summary>The guide went: its list goes with it.</summary>
    public void DropGuide() => Drop(ref guide);
    /// <summary>Both helpers went (a field change, a new MyPC).</summary>
    public void DropAll() { Drop(ref ridee); Drop(ref guide); }

    /// <summary>The frame's backstop: a held list whose actor is no longer the current mount or guide goes (two int compares
    /// while no list is held).</summary>
    public void Sync(int currentRideeId, int currentGuideId)
    {
        if (ridee != null && rideeId != currentRideeId) Drop(ref ridee);
        if (guide != null && guideId != currentGuideId) Drop(ref guide);
    }

    /// <summary>The current mount's list stun (FUN_1409709b0 of the ridee's list).</summary>
    public bool RideeStunned(int currentRideeId) => ridee != null && rideeId == currentRideeId && ridee.IsStunned;
    /// <summary>The current guide's list stun.</summary>
    public bool GuideStunned(int currentGuideId) => guide != null && guideId == currentGuideId && guide.IsStunned;

    /// <summary>
    /// AdditionalCliList::Update @0x140970420 (additionalcli_2.cpp:448-453) of each held helper list, in its order: UpdateEffects
    /// (@0x1409728b0: the keep effects on the helper's node, the battle mount suspension), the sum of a changed list
    /// (:450-451), the stun latch FUN_1409713b0 (:786-835) and the alpha step FUN_140972770 (:1019-1041: alpha 0 adds hide
    /// reason 3, any other sets the helper's alpha; neither helper is a PC nor the MyPC, so a dead owner does not skip it), with
    /// PCBase::vfunc_52's scale (pcbase.cpp:1060-1065) beside it. The latch's terms: the mount's current hp is its rider's
    /// (<paramref name="rideeMayEnter"/>: the ride on copies the rider's stats and SetCurrentStat passes each change on,
    /// pcbase.cpp:3317-3320, :2383-2384); the guide's is its own copy of its owner's at set up (cubecraft_1.cpp:368-373, never
    /// passed on), so it always may enter. Neither is in StateGrabTarget (no such state registered, ridee.cpp:365-374) nor a PC,
    /// and the vfunc_59(0x12) that follows enters nothing: neither registers StateStun. Nothing runs while no list is held.
    /// </summary>
    public void Update(bool rideeMayEnter, float dt)
    {
        if (ridee is { } r)
        {
            r.UpdateEffects();
            r.UpdateStun(rideeMayEnter, false);
            r.UpdateBody(dt);
        }
        if (guide is { } g)
        {
            g.UpdateEffects();
            g.UpdateStun(true, false);
            g.UpdateBody(dt);
        }
    }
}
