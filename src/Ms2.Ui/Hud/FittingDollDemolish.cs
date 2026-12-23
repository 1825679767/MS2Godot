using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The home demolish prelude (UIHomeMenuDialog::SendRequestCube, uihomemenudialog.cpp:758-772, calls it before RequestCube 0x1f
/// with feature 0xd4 on): the fitting dolls on the own plot hand back the worn items bound to a character off the account.
/// </summary>
public static class FittingDollDemolish
{
    /// <summary>
    /// MyPC::FUN_14152f3c0 (@0x14152f3c0, mypc.cpp:4127-4147): every fitting doll in the world (FUN_141bd1750, class 0x6200046,
    /// in object id order) whose cube (FUN_1410b8c90: the placed cube of its entity) lies on a plot the own account owns
    /// (GetOwnerId(cube group, floor)) goes to FUN_14152f140 with the cube's item uid, the doll's instance id.
    /// MyPC::FUN_14152f140 (@0x14152f140, mypc.cpp:4096-4122) finds the doll again by that id and repeats the owner test; then
    /// each shown item (CEquipment::CollectShownItems, equipment.cpp:850-862: slot order, then layer) that the own player may not
    /// use with reason 4 or 5 (<see cref="ItemBinding.UsableByOwnPlayer"/>) goes out as FittingDoll mode 9, and mode 10 closes
    /// the doll. Returns the number of packets sent.
    /// STILL-OPEN: the doll's slot shown flags (m_bShown); every worn item counts as shown.
    /// </summary>
    public static int Send(IEnumerable<FittingDollEntity> dolls, CubeCellMap cells, long ownAccount, Func<EquipItem, bool> handBack,
        Action<IOutPacket> send)
    {
        if (dolls == null || cells == null) return 0;
        int sent = 0;
        foreach (var doll in dolls.OrderBy(static d => d.ObjectId))
        {
            if (!cells.TryPlacedCubeOf(doll.InstanceId, out var cube)) continue;
            if (cells.OwnerIdOf(cube.Group, cube.Floor) != ownAccount) continue;
            sent += HandBackWorn(doll, handBack, send);
        }
        return sent;
    }

    /// <summary>
    /// MyPC::FUN_14152f140 (@0x14152f140, mypc.cpp:4096-4122) on its own, as the cube remove runs it with the cube's item uid
    /// (FUN_140ef3840, uiugccubepalettedialog.cpp:2344-2345, and UIMainPlayerInfo::OnMessage "remove", uimainplayerinfo.cpp:552-562):
    /// the doll of that instance id (WorldService FUN_141bd1530), else nothing; its cube on a plot the own account owns, else
    /// nothing; then the worn items as in <see cref="Send"/> and mode 10. Returns the number of packets sent.
    /// </summary>
    public static int Return(long instanceId, IEnumerable<FittingDollEntity> dolls, CubeCellMap cells, long ownAccount,
        Func<EquipItem, bool> handBack, Action<IOutPacket> send)
    {
        if (dolls == null || cells == null) return 0;
        var doll = dolls.FirstOrDefault(d => d.InstanceId == instanceId);
        if (doll == null || !cells.TryPlacedCubeOf(doll.InstanceId, out var cube)) return 0;
        if (cells.OwnerIdOf(cube.Group, cube.Floor) != ownAccount) return 0;
        return HandBackWorn(doll, handBack, send);
    }

    static int HandBackWorn(FittingDollEntity doll, Func<EquipItem, bool> handBack, Action<IOutPacket> send)
    {
        int sent = 0;
        foreach (var (_, item) in doll.Worn.OrderBy(static w => w.Key))
        {
            if (item == null || !handBack(item)) continue;
            send(new FittingDollItemRequest(doll.InstanceId, item.Uid));
            sent++;
        }
        send(new FittingDollPlotRequest(doll.InstanceId));
        return sent + 1;
    }

    /// <summary>What FittingDollSlot::DestroyDollItem (fittingdollslot_2.cpp:329) asks: 0 when the own player may use the item,
    /// else FUN_140a66200's reason with the name of the character it is bound to.</summary>
    public static (int Reason, string OwnerName) DestroyReason(EquipItem item, ItemData data, bool hasPlayer, bool dead, long self,
        bool skinShare, Func<long, bool> accountHasCharacter)
    {
        if (ItemBinding.UsableByOwnPlayer(item, data, hasPlayer, dead, self, skinShare, accountHasCharacter, out int reason)) return (0, "");
        ItemBinding.UsableBy(item, data, self, out _, out _, out string owner);
        return (reason, owner);
    }

    /// <summary>The item test of MyPC::FUN_14152f140 (mypc.cpp:4115-4116): FUN_140a66200 refuses it with reason 4 or 5, a
    /// transfer binding or a gem bound to a character the account does not have.</summary>
    public static bool HandBack(EquipItem item, ItemData data, bool hasPlayer, bool dead, long self, bool skinShare,
        Func<long, bool> accountHasCharacter)
        => !ItemBinding.UsableByOwnPlayer(item, data, hasPlayer, dead, self, skinShare, accountHasCharacter, out int reason)
            && reason is 4 or 5;
}
