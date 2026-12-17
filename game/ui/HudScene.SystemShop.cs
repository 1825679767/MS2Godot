using Godot;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// The system shop tabs: the HUD side of ToggleShopTab (@0x1413499b0, unit_141347b10.cpp:468) for the dialogs that call it
/// (the game menu's shop entry, FUN_14193d5c0 uishopdialog tab 9, uigamemenudialog.cpp:2209, and the fishing pane's shop button, tab 4, uisystemshopdialog.cpp:257). The open request goes out
/// as Outbound 0x65; the answer (Inbound 0xA1) opens the shop through <see cref="WatchShop"/>.
/// </summary>
public partial class HudScene
{
    /// <summary>ToggleShopTab(tab): same tab open closes it, otherwise closes the shop and the inventory and asks for the tab.
    /// The guard matches FUN_141adc7f0 / UIDialog::vfunc_73 on dialog 0x4e3b (uidialog.cpp:666-679): <see cref="GuideRefusesOpen"/>
    /// checks both the guide dialog limit and <see cref="FieldHasTutorial"/> (refusing with notice 2187), and UIShopDialog inherits
    /// the base vfunc_75 (always true).</summary>
    int ToggleShopTab(int tab)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return 0;
        liveShop ??= CreateShopController(live);
        return SystemShopFlow.ToggleShopTab(tab, liveShop, ShopOpen, () => shop.CloseShop(),
            () => { if (inventory?.IsClosed == false) inventory.Close(); },
            live.SendShop, key => FieldAudio.Instance?.PlayUi(key),
            () => !GuideRefusesOpen("ShopDialog"));
    }

    /// <summary>The live harness's route into the game menu's system shop entry: <see cref="ToggleShopTab"/> on the tab (1 sent, 0 closed or refused).</summary>
    public int SystemShopToggleScripted(int tab) => ToggleShopTab(tab);
}
