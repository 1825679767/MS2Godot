using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// The Premium Club / VIP goods shop window, UIVIPGoodsShopDialog (0x4f1d, movie uivipgoodsshopdialog,
/// <see cref="VipGoodsShopDialogController"/>). Toggled from <see cref="VipDialogController"/> onClickBuyGoods.
/// </summary>
public partial class HudScene
{
    VipGoodsShopDialogController vipGoodsShop;
    MovieDialog vipGoodsShopMovie;

    bool VipGoodsShopOpen => vipGoodsShop != null && !vipGoodsShop.IsClosed && vipGoodsShopMovie != null;
    public bool VipGoodsShopOpenScripted => VipGoodsShopOpen;

    public int ScriptedClickBuyFirstVipGoods()
    {
        if (!VipGoodsShopOpen) return 0;
        long now = Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var visible = vipGoodsShop.VisibleGoods(now);
        if (visible.Count == 0) return 0;
        int id = visible[0].Id;
        vipGoodsShop.OnCallback("onClickBuyGoods", new object[] { id });
        return id;
    }

    partial void ToggleVipGoodsShopHook() => ToggleVipGoodsShop();

    partial void VipGoodsShopTickHook()
    {
        if (VipGoodsShopOpen) vipGoodsShop.Tick(Time.GetTicksMsec());
    }

    public void ToggleVipGoodsShop()
    {
        if (VipGoodsShopOpen) { vipGoodsShop.Close(); return; }
        OpenVipGoodsShop();
    }

    public void OpenVipGoodsShop()
    {
        if (GuideRefusesOpen("VIPGoodsShopDialog")) return;
        WatchVip();
        if (VipGoodsShopOpen) return;
        if (vipGoodsShopMovie != null) { vipGoodsShopMovie.Host.Unload(); vipGoodsShopMovie.QueueFree(); vipGoodsShopMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var tables = hudModel.Tables;
        int periodLimitDays = FeatureElements.Constants(assets.Packs).Int("VIPServicePeriodLimitDay", 0);
        var c = new VipGoodsShopDialogController(ActiveVipState)
        {
            Send = p => live?.SendPremiumClub(p),
            VipEndTime = () => live?.Me.PremiumTime ?? 0,
            ServerTime = () => live?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            VipPeriodLimitDays = () => periodLimitDays,
            FormatPrice = (payType, amount, large) => large   // CVIPGoods::GetPriceText (vipgoods.cpp:73-90): FUN_1418fef90's large icon
                ? Ms2.Ui.Shop.MeratMarketRows.MeratLarge(hudModel, payType, amount)
                : ShopController.FormatCurrencyPrice(tables, hudModel.IsFeatureEnabled(Feature.RedMerat), payType, amount),
            OpenMarketBill = OpenMarketBill,
            ShowBox = text => MessageBoxQueue.ShowMessageBox(text, 0, null, ""),
            ShowLackMeratAsk = () => SmartPushNotices.ShowLackMeratAsk(),
            SystemNotice = SystemNoticeText,
            WornFor = item => inventory?.WornCompare(item),
            ShowPurchasedBox = (title, msg) =>
            {
                var box = MessageBoxQueue.Create(0x10, msg, null, "");
                if (box == null) return;
                box.Title = title;
                box.Sound = VipDialogController.BuySound;
                box.SetSize(480, 300);
                MessageBoxQueue.Show(box);
            },
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (vipGoodsShopMovie == m) { vipGoodsShopMovie = null; vipGoodsShop = null; }
        };
        vipGoodsShop = c;
        vipGoodsShopMovie = m;
        GD.Print($"vip goods shop: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    void CloseVipGoodsShopAtLeave()
    {
        if (vipGoodsShop != null && vipGoodsShopMovie != null) vipGoodsShop.CloseAtOnce();
        if (vipGoodsShopMovie != null) { vipGoodsShopMovie.Host.Unload(); vipGoodsShopMovie.QueueFree(); vipGoodsShopMovie = null; }
        vipGoodsShop = null;
    }
}
