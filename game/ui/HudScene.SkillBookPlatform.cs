using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// The skill window's platform inputs: the tab coupon the bag holds (Unk_Inventory::FindItemByTag(0x76)) and the payment box for
/// a short merat balance (CUIService::FUN_141add1f0). The window only displays and requests; the server takes the merat or the
/// coupon.
/// </summary>
public partial class HudScene
{
    /// <summary>The item tag SkillBookTreeAddTabCoupon (0x76).</summary>
    const int SkillTabCouponTag = 0x76;

    /// <summary>FindItemByTag(tag) != null over the live bag: an item with the tag that the player can use (PC::CanUseItem).</summary>
    bool BagHasUsableTag(int tag)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return false;
        var use = BagUser(live);
        return Ms2.Ui.Items.InventoryCount.HasItemWithTag(live.Items.All, hudModel.Tables.Items, tag,
            (item, data) => Ms2.Ui.Hud.PcItemUse.CanUseItem(item, data, use));
    }

    /// <summary>What PC::CanUseItem reads of the local player.</summary>
    static Ms2.Ui.Hud.PcItemUse.Pc BagUser(Ms2Godot.Net.LiveSession live)
    {
        var use = new Ms2.Ui.Hud.PcItemUse.Pc { ServerTime = () => live.ServerTime };
        use.PcBangGrade = live.Me.User?.PcBangGrade ?? 0; use.PremiumTime = live.Me.PremiumTime;
        use.Manager = live.Wedding; use.CharacterId = live.CharacterId;
        return use;
    }

    /// <summary>FindItemByTag(tag) over the live bag (the item that expires first): its uid and shown name (CItem::FUN_140527b10).</summary>
    (long Uid, string Name)? BagItemByTag(int tag)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        var items = hudModel.Tables.Items;
        if (live == null || Ms2.Ui.Items.InventoryCount.FirstByTag(live.Items.All, items, tag, live.CharacterId, live.ServerTime, BagUser(live)) is not { } e) return null;
        return (e.Uid, Ms2.Ui.Items.ItemTooltip.FormatName(hudModel.Tables, Ms2.Ui.Hud.InventoryController.ToItem(e, items)));
    }

    /// <summary>FUN_141add1f0 opens the platform's merat purchase dialog, which is not ported.</summary>
    static void OpenSkillTabPayment() => NotApplied.Print("skill book: the merat purchase dialog (CUIService::FUN_141add1f0) is not ported");
}
