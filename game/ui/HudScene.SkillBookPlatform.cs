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
        var use = new Ms2.Ui.Hud.PcItemUse.Pc { ServerTime = () => live.ServerTime };
        use.PcBangGrade = live.Me.User?.PcBangGrade ?? 0; use.PremiumTime = live.Me.PremiumTime;
        use.Manager = live.Wedding; use.CharacterId = live.CharacterId;
        return Ms2.Ui.Items.InventoryCount.HasItemWithTag(live.Items.All, hudModel.Tables.Items, tag,
            (item, data) => Ms2.Ui.Hud.PcItemUse.CanUseItem(item, data, use));
    }

    /// <summary>CUIService::FUN_141add1f0 = ShowLackMeratAsk (uiservice.cpp:1101): the box that tells the merat is short.</summary>
    void OpenSkillTabPayment() => SmartPushNotices.ShowLackMeratAsk();
}
