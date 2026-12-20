using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;

namespace Ms2Godot.Net;

// The own mount's and the own construction guide's AdditionalCliLists. Both are PCBase actors of their own: the Ridee the ride
// on makes (PCBase::vfunc_120, pcbase.cpp:3290-3345) and the guide OnGuideObject makes (scenestategame.cpp:12256-12317), each
// registered by its object id (WorldService::OnObjectCreated), so OnBuff finds them by the packet's owner id
// (FUN_141bd1200, scenestategame.cpp:7591-7603) and the buff goes to their own list. Each list's AdditionalCliList::Update
// latches its stun (FUN_1409713b0, additionalcli_2.cpp:786-835), and the owner's own Unk_PCMove gate reads it
// (FUN_141683ef0, unit_141682f80.cpp:509-511): the mount's keys stop while the mount is stunned, the guide's while the guide is.
public partial class LiveSession
{
    AdditionalBuffList ownRideeBuffs, ownGuideBuffs;
    int ownRideeBuffsId, ownGuideBuffsId;

    /// <summary>The own mount's list, null without a mount or before its first buff.</summary>
    public AdditionalBuffList OwnRideeBuffs => ownRideeBuffs;

    /// <summary>The own construction guide's list, null without a guide or before its first buff.</summary>
    public AdditionalBuffList OwnGuideBuffs => ownGuideBuffs;

    /// <summary>The level rows the helper lists read; the shared AdditionalEffect table unless a check sets it.</summary>
    internal System.Func<uint, ushort, AdditionalLevelData> HelperBuffLevelOf;

    /// <summary>The own mount's object id (the ride on's OnRide id, <see cref="RemoteLayer.OwnRideeObjectId"/>), 0 without one.</summary>
    int OwnRideeId => remote?.OwnRideeObjectId ?? 0;

    /// <summary>The own construction guide's object id (OnGuideObject's nGuideId of a guide whose owner is the local pc), 0
    /// without one.</summary>
    int OwnGuideId => CubeCraft.Guide is { } g && CubeCraft.Owner is { IsLocal: true } ? g.Id : 0;

    /// <summary>The own mount's list stun (FUN_1409709b0 of the ridee's list), for <see cref="Ms2.Ui.InputBlock.RideeStunned"/>.</summary>
    public bool OwnRideeStunned => ownRideeBuffs != null && ownRideeBuffsId == OwnRideeId && ownRideeBuffs.IsStunned;

    /// <summary>The own guide's list stun, for <see cref="Ms2.Ui.InputBlock.GuideStunned"/>.</summary>
    public bool OwnGuideStunned => ownGuideBuffs != null && ownGuideBuffsId == OwnGuideId && ownGuideBuffs.IsStunned;

    /// <summary>OnBuff (scenestategame.cpp:7591-7603) whose owner is the own mount or the own guide: its list takes the packet
    /// (Add, Remove or DecodeModifyPacket). False when the owner is neither.</summary>
    bool OwnHelperBuff(BuffPacket b)
    {
        int owner = b.OwnerObjectId;
        if (owner == 0) return false;
        if (owner == OwnRideeId) HelperList(ref ownRideeBuffs, ref ownRideeBuffsId, owner).Apply(b);
        else if (owner == OwnGuideId) HelperList(ref ownGuideBuffs, ref ownGuideBuffsId, owner).Apply(b);
        else return false;
        if (LiveCheck) GD.Print($"live: own {(owner == OwnRideeId ? "mount" : "guide")} buff {b.Describe()}");
        return true;
    }

    /// <summary>The list of the helper with this object id: a new list when the held one was another helper's (that actor is
    /// gone, its list with it: PCBase::vfunc_15's ClearAll, pcbase.cpp:873).</summary>
    AdditionalBuffList HelperList(ref AdditionalBuffList list, ref int listId, int id)
    {
        DropHelperList(ref list, ref listId, id);
        if (list != null) return list;
        var levelOf = HelperBuffLevelOf ??= Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir),
            GameOptions.StringLanguage).Additional.GetLevel;
        return list = new AdditionalBuffList(levelOf) { ServerTick = () => GameSession is { } gs ? unchecked((uint)gs.ServerTick) : 0 };
    }

    /// <summary>Drops a held list whose helper is no longer the one with this id (0 = none).</summary>
    static void DropHelperList(ref AdditionalBuffList list, ref int listId, int id)
    {
        if (listId == id) return;
        list?.ClearAll();
        list = null;
        listId = id;
    }

    /// <summary>
    /// The helpers' AdditionalCliList::Update stun steps (additionalcli_2.cpp:450-452), each frame with the own pc's: a changed
    /// list sums again (clearing its stun), then FUN_1409713b0 keeps the stun of the first enabled stunning effect. Its terms
    /// for the helpers: neither is the portrait pc; the current hp (FUN_141670a00(4)) is the mount's rider's (the ride on
    /// copies the rider's stats and SetCurrentStat passes each change on, pcbase.cpp:3317-3320, :2383-2384) and the guide's
    /// own copy of its owner's at set up (cubecraft_1.cpp:368-373, never passed on after), so a guide's list latches while its
    /// owner lies dead (the gate's own dead term shuts it then, unit_141682f80.cpp:504); their states keep State::vfunc_17's 1
    /// (state.cpp:698, no StateGrabTarget in either, ridee.cpp:365-374); neither is a PC (Ridee and CGuideObject derive from
    /// PCBase, ridee.h:39, cubecraft_1.h:68), so the FUN_141660120 term is not asked. The vfunc_59(0x12) that follows enters
    /// nothing: neither registers StateStun.
    /// </summary>
    void HelperBuffUpdate()
    {
        DropHelperList(ref ownRideeBuffs, ref ownRideeBuffsId, OwnRideeId);
        DropHelperList(ref ownGuideBuffs, ref ownGuideBuffsId, OwnGuideId);
        ownRideeBuffs?.UpdateStun(!Me.Dead, false);
        ownGuideBuffs?.UpdateStun(true, false);
    }
}
