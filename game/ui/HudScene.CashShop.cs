using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The cash shop window, UICashShopDialog (0x4ebc, movie uicashshopdialog, <see cref="CashShopDialogController"/>)
/// over the live session's <see cref="CashMarketState"/>. Opened from game menu entry 16 ("cashshop",
/// UIGameMenuDialog::FUN_14193b5b0, uigamemenudialog.cpp:1805). External real-money charge/unlock flows stay no-ops.
/// </summary>
public partial class HudScene
{
    CashShopDialogController cashShop;
    MovieDialog cashShopMovie;
    bool cashShopWatched;
    Action unwatchCashShop;
    readonly CashMarketState offlineCashMarket = new();

    bool CashShopOpen => cashShop != null && !cashShop.IsClosed && cashShopMovie != null;
    public bool CashShopOpenScripted => CashShopOpen;

    CashMarketState ActiveCashMarket => Ms2Godot.Net.LiveSession.Instance?.CashMarket ?? offlineCashMarket;

    void WatchCashShop()
    {
        if (cashShopWatched) return;
        cashShopWatched = true;
        var state = ActiveCashMarket;
        Action<int> onBox = id =>
        {
            var (type, tag) = CashMarketState.BoxShape(id);
            MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(id) ?? "", type, null, tag);
        };
        Action<int, int[]> onNotice = (id, numbers) => SystemNoticeText(
            Ms2.Quest.ClientFormat.Format(hudModel.Tables.Common(id) ?? "", System.Array.ConvertAll(numbers, n => (object)n)));
        // CCashMarketMan::FUN_140b07cb0 (cashinventorybag.cpp:740-746): the gift's box FormatStringId(0xa63, name) whose
        // answer (FUN_140b08fe0, :964) closes the bill dialog the cash shop opened.
        Action<string> onGift = name => MessageBoxQueue.ShowWithCallback(
            Ms2.Quest.ClientFormat.Format(hudModel.Tables.Common(0xa63) ?? "", hudModel.ShownName(name)), 0, (_, _) =>
            {
                if (MarketBillOpen && marketBill.Param?.DialogId == CashShopDialogController.UiId) marketBill.Close();
                return true;
            });
        Action<string> onSound = name => Ms2.Ui.UiSound.PlayName(name);
        Action<string> onUrl = url => { if (Ms2.Ui.Shop.BannerImages.IsAllowedUrl(url)) WebBrowser.OpenExternal(url); };
        string figureAddressUrl = FeatureElements.Constants(assets.Packs).String("CashshopFigureAddressPage", CashMarketState.DefaultFigureAddressUrl);
        state.ItemHasStringTag0x13 = id =>
            hudModel.Tables.Items.Get(id) is { } d && Ms2.Ui.Items.ItemTags.ByName(d.StringTag) == CashMarketState.FigureAddressStringTag;
        state.FigureAddressPageUrl = () => figureAddressUrl;
        state.ErrorBoxId += onBox;
        state.ErrorNotice += onNotice;
        state.ResultBoxId += onBox;
        state.GiftSent += onGift;
        state.PlaySound += onSound;
        state.OpenUrl += onUrl;
        unwatchCashShop = () =>
        {
            state.ErrorBoxId -= onBox;
            state.ErrorNotice -= onNotice;
            state.ResultBoxId -= onBox;
            state.GiftSent -= onGift;
            state.PlaySound -= onSound;
            state.OpenUrl -= onUrl;
            state.ItemHasStringTag0x13 = _ => false;
            state.FigureAddressPageUrl = () => CashMarketState.DefaultFigureAddressUrl;
            if (cashShop != null && cashShopMovie != null) cashShop.CloseAtOnce();
            if (cashShopMovie != null) { cashShopMovie.Host.Unload(); cashShopMovie.QueueFree(); cashShopMovie = null; }
            cashShop = null;
            cashShopWatched = false;
            unwatchCashShop = null;
        };
    }

    /// <summary>UIGameMenuDialog::FUN_14193b5b0 (@0x14193b5b0, uigamemenudialog.cpp:1805).</summary>
    public void ToggleCashShop()
    {
        if (!ActiveCashMarket.Enabled)
        {
            MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(CashShopDialogController.ClosedBoxStringId) ?? "", 0, null, "");
            return;
        }
        if (CashShopOpen) { cashShop.Close(); return; }
        OpenCashShop();
    }

    /// <summary>
    /// UIMessenger::FUN_141a16bb0 (@0x141a16bb0, uimessenger.cpp:2338), a chat 'billDialog' link: UICashShopDialog::OpenBillDialog
    /// ("OnUserBillDialog", {product}, false). The client's cash shop object always exists; here its controller exists while
    /// the shop is open, so a closed shop is opened first (nothing while the cash shop is off).
    /// </summary>
    void OpenChatCashBill(int productId)
    {
        if (!CashShopOpen)
        {
            if (!ActiveCashMarket.Enabled) return;
            OpenCashShop();
        }
        cashShop?.OpenProductBill(productId);
    }

    public void OpenCashShop()
    {
        if (GuideRefusesOpen("CashShopDialog")) return;
        WatchCashShop();
        if (CashShopOpen) return;
        if (cashShopMovie != null) { cashShopMovie.Host.Unload(); cashShopMovie.QueueFree(); cashShopMovie = null; }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var baseSlots = Ms2Godot.Net.BagSlotTable.Load(assets.Packs);
        var maxSlots = Ms2Godot.Net.BagSlotTable.LoadMax(assets.Packs);
        var c = new CashShopDialogController(ActiveCashMarket)
        {
            Send = p => live?.SendCash(p),
            ShowBoxId = id => MessageBoxQueue.ShowMessageBox(hudModel.Tables.Common(id) ?? "", 0, null, ""),
            ServerTime = () => live?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            TextId = id => hudModel.Tables.Common(id) ?? "",
            TextKey = key => hudModel.Tables.Common(key) ?? "",
            TabName = tab => InventoryController.InventoryTabName(hudModel.Tables, tab),
            ReceiveBlock = itemId => CashShopDialogController.CanReceiveItem(
                hudModel.Tables.Items.Get(itemId),
                tab => live?.Inventory != null && live.Inventory.Capacity(tab) - baseSlots(tab) >= maxSlots(tab),
                live?.CharacterLimit ?? 0,
                live?.CharacterRows ?? 0),
            OpenMarketBill = OpenMarketBill,
            OpenUrl = WebBrowser.OpenExternal,
            PostLink = ChatLog.AppendToInput,
            CashBanners = () => live?.AdBanners is { } ads
                ? ads.Running(Ms2.Ui.Shop.AdBannerStore.Cash, ClientLanguageIndex(), live.ServerTime)
                : Array.Empty<Ms2.Net.Packets.AdBannerData>(),
            Images = Net.BannerImageService.Images,
            FeatureEnabled = hudModel.IsFeatureEnabled,
            AccountState = () => live != null ? live.AccountState : Ms2.Net.Packets.AdventureProtectPacket.VerifiedState,
            Region = () => GameOptions.RegionIndex,
            ShiftHeld = () => Input.IsKeyPressed(Key.Shift),
            ActionKeyDown = ActionKeyDown,
            PreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
            BanText = t => MarketChecker().CheckInviteMessage(t, out var msg) == 0 ? null : (msg ?? ""),
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (cashShopMovie == m) { cashShopMovie = null; cashShop = null; }
            gameMenu?.OnDialogClosed(0x4ebc);
        };
        cashShop = c;
        cashShopMovie = m;
        GD.Print($"cash shop: load={m.Loaded}");
        uiRoot.AddChild(m);
        gameMenu?.OnDialogOpened(0x4ebc);
    }
}
