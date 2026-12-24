using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The Premium Club / VIP membership window, UIVIPDialog (0x4f1b, movie uivipdialog, <see cref="VipDialogController"/>)
/// over the live session's <see cref="VipState"/>. Opened from game menu entry 23 ("vip", feature 0x4a) and dungeon room.
/// </summary>
public partial class HudScene
{
    VipDialogController vipDialog;
    MovieDialog vipMovie;
    bool vipWatched;
    Action unwatchVip;
    readonly VipState offlineVip = new();

    bool VipDialogOpen => vipDialog != null && !vipDialog.IsClosed && vipMovie != null;
    public bool VipDialogOpenScripted => VipDialogOpen;

    public int FirstVipBenefitItemId() => hudModel?.Tables.Vip.BenefitItems.Count > 0 ? hudModel.Tables.Vip.BenefitItems[0].ItemId : 0;

    VipState ActiveVipState => Ms2Godot.Net.LiveSession.Instance?.Vip ?? offlineVip;

    /// <summary>UIVIPDialog::GetClaimableBenefitCount (@0x140fb8680, uivipdialog.cpp:212, uigamemenudialog.cpp:1355).</summary>
    int VipNotifyCount()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        bool isVip = live != null && live.Me.PremiumTime > live.ServerTime;
        return ActiveVipState.GetClaimableBenefitCount(hudModel.Tables.Vip, isVip);
    }

    void WatchVip()
    {
        if (vipWatched) return;
        vipWatched = true;
        var state = ActiveVipState;
        Action dirty = () => gameMenu?.UpdateNotifyCount(VipDialogController.UiId);
        state.ClaimedListChanged += dirty;
        unwatchVip = () =>
        {
            state.ClaimedListChanged -= dirty;
            if (vipDialog != null && vipMovie != null) vipDialog.CloseAtOnce();
            if (vipMovie != null) { vipMovie.Host.Unload(); vipMovie.QueueFree(); vipMovie = null; }
            vipDialog = null;
            CloseVipGoodsShopAtLeave();
            vipWatched = false;
            unwatchVip = null;
        };
    }

    /// <summary>CUIService::ToggleDialog(0x4f1b) (UIGameMenuDialog::FUN_14193bda0, uigamemenudialog.cpp:1902).</summary>
    public void ToggleVip()
    {
        if (VipDialogOpen) { vipDialog.Close(); return; }
        OpenVip();
    }

    public void OpenVip()
    {
        if (GuideRefusesOpen("VIPDialog")) return;
        WatchVip();
        if (VipDialogOpen) return;
        if (vipMovie != null) { vipMovie.Host.Unload(); vipMovie.QueueFree(); vipMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var tables = hudModel.Tables;
        var c = new VipDialogController(ActiveVipState)
        {
            Send = p => live?.SendPremiumClub(p),
            VipEndTime = () => live?.Me.PremiumTime ?? 0,
            ServerTime = () => live?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ShowClaimedBox = benefit => ShowVipClaimedBox(tables, benefit),
            ToggleGoodsShop = ToggleVipGoodsShopHook,
            ItemUsableState = PremiumItemUsableState,
            WornFor = item => inventory?.WornCompare(item),
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (vipMovie == m) { vipMovie = null; vipDialog = null; }
            gameMenu?.OnDialogClosed(0x4f1b);
        };
        vipDialog = c;
        vipMovie = m;
        GD.Print($"vip dialog: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4f1b);
    }

    /// <summary>GetItemUsableState(CItem(id, rank)) for the rows of the VIP and PC bang windows (uivipdialog.cpp:331, uipcbangdialog.cpp:561).</summary>
    int PremiumItemUsableState(Ms2.Ui.Items.ItemData data, int rank) =>
        itemUse != null && Ms2.Ui.Items.Item.Create(data, rank) is { } item ? itemUse.UsableState(item) : 0;

    /// <summary>Hook for UIVIPDialog::vfunc_28 onClickBuyGoods (0x4f1d); wired to ToggleVipGoodsShop in the goods shop commit.</summary>
    partial void ToggleVipGoodsShopHook();

    static void ShowVipClaimedBox(GameTables tables, VipBenefitItem benefit)
    {
        var box = MessageBoxQueue.Create(0x11, tables.Common("s_vip_dialog_get_benefit_item") ?? "", null, "");
        if (box == null) return;
        var item = Ms2.Ui.Items.Item.CreatePlain(tables.Items, benefit.ItemId, benefit.ItemRank);
        if (item == null) return;
        item.Count = (uint)Math.Max(1, benefit.ItemCount);
        box.SetItemEntry(item, tables.ItemName(benefit.ItemId) ?? "", 1, 0, -1, -1, 1, tables.Items.TextColor);
        box.SetButtonLabelIds(0x475, 0, 0);
        box.Sound = VipDialogController.BuySound;
        MessageBoxQueue.Show(box);
    }

    void VipTick()
    {
        if (VipDialogOpen) vipDialog.Tick();
        VipGoodsShopTickHook();
    }

    partial void VipGoodsShopTickHook();
}
