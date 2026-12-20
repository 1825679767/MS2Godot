using System;
using System.Linq;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>
/// HUD wiring for <see cref="AdPushDialogController"/> (0x4f34, uiadpushdialog) and
/// <see cref="AdPushLimitedDialogController"/> (0x4f35, uiadpushlimiteddialog), plus
/// <see cref="BannerAdvertisingDialogController"/> (0x4eca, uibanneradvertisingdialog).
/// Web banner images go through <see cref="Net.BannerImageService"/> and are released on logout.
/// </summary>
public partial class HudScene
{
    AdPushDialogController adPush;
    MovieDialog adPushMovie;
    AdPushLimitedDialogController adPushLimited;
    MovieDialog adPushLimitedMovie;
    BannerAdvertisingDialogController bannerAdvertising;
    MovieDialog bannerAdvertisingMovie;
    AdPushCoordinator adPushFlow;
    AdPushLimitedBuyFlow adPushBuyFlow;
    Action unwatchAdPush;

    static MeratBuyer BuildAdPushBuyer(Net.LiveSession live) => new()
    {
        HasPlayer = () => live?.HasLocalPlayer == true,
        Level = () => live?.Me.User?.Level ?? 0,
        LevelCap = () => live?.Factors.LevelCap ?? 99,
        JobGroup = () => live?.Me.User?.JobCode ?? 0,
        ServerTime = () => live?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        BeforeStartGrade = (id, grade) => live?.Achieves.Find(id) is { } a && a.StartGrade > grade,
    };

    /// <summary>
    /// CMeratMarketMan::HasBuyableAdProduct (@0x140d5b6b0, meratmarketman.cpp:2939-2960): true when any ad product in
    /// <see cref="MeratHeldProducts.AdProducts"/> is buyable by the local player.
    /// </summary>
    bool HasBuyableAdProduct()
    {
        var live = Net.LiveSession.Instance;
        if (live == null || !live.HasLocalPlayer || live.MeratHeld.AdProducts.Count == 0) return false;
        long now = live.ServerTime;
        int jobGroup = live.Me.User?.JobCode ?? 0;
        int level = live.Me.User?.Level ?? 0;
        int levelCap = live.Factors.LevelCap;
        int pcBang = live.Me.User?.PcBangGrade ?? 0;
        return live.MeratHeld.HasBuyableAdProduct(m => MeratProductRules.CheckCanBuyPremium(
            hudModel?.Tables,
            m.JobFlags, m.MinLevel, m.MaxLevel, m.PcCafe,
            m.AchievementId, m.AchievementRank,
            MeratProductRules.IsSoldOut(m), MeratProductRules.IsSelling(m, now), MeratProductRules.IsEventPeriod(m, now),
            jobGroup, level, levelCap, pcBang,
            (id, rank) => live.Achieves.Find(id) is { } a && a.StartGrade > rank,
            (_, _, _) => "",
            (_, _) => "",
            (_, _) => "",
            null));
    }

    /// <summary>GameMenuTable.NewBy / GamePadMenuController.NewBy (gameeventmanagercli.cpp:566): CMeratMarketMan::HasBuyableAdProduct.</summary>
    bool GameMenuNewBy(GameMenuDef def) => def?.NewBy == "CMeratMarketMan::HasBuyableAdProduct" && HasBuyableAdProduct();

    /// <summary>Updates the game menu event badge for buyable ad products (uigamemenudialog.cpp:1076).</summary>
    void RefreshBuyableAdMark() => gameMenu?.SetEventMark(HasBuyableAdProduct());

    /// <summary>
    /// Subscribes CMeratMarketMan's four server-driven push paths into <see cref="EnsureAdPush"/>:
    /// mode 0x67 (meratmarketman.cpp:2160), mode 0x1e buy update (:2652), achievement clear (:2977, achievemanager.cpp:569),
    /// and level change (:2999, :1569); sends the field-entry mode 0x67 request (flag 1, unit_140e3efd0_uiadpushdialog.cpp:236)
    /// once the local player is ready (uiservice.cpp:776).
    /// </summary>
    void WatchAdPush()
    {
        if (unwatchAdPush != null || Net.LiveSession.Instance is not { } live) return;
        var flow = new AdPushCoordinator
        {
            Held = live.MeratHeld,
            Buyer = BuildAdPushBuyer(live),
            FieldLimitsAdPush = () => live.FieldHasLimitContent(0x80),
            EnsureDialog = EnsureAdPush,
            ActiveDialog = () => adPush,
            LimitedBought = p => MeratMarketDialog?.OnProductSelected(p),
            FindPendingProduct = idx => liveShop?.Purchases is { Items: var items } && idx >= 0 && idx < items.Count ? items[idx].Product : null,
        };
        adPushFlow = flow;
        Action<int> onAdProducts = flags => { flow.OnAdProducts(flags); RefreshBuyableAdMark(); };
        Action<MeretMarketPacket> onBuy = p => { flow.OnBuySucceeded(p); RefreshBuyableAdMark(); };
        Action<int, int> onLevel = (_, _) => { flow.OnMyLevelChanged(); RefreshBuyableAdMark(); };
        Action onOwnPc = () => adPush?.Refresh(AdPushDialogController.FlagLocalPc);
        live.MeratHeld.AdProductsArrived += onAdProducts;
        live.MeretMarketReceived += onBuy;
        live.OwnLevelChanged += onLevel;
        live.OwnPcCreated += onOwnPc;
        unwatchAdPush = () =>
        {
            live.MeratHeld.AdProductsArrived -= onAdProducts;
            live.MeretMarketReceived -= onBuy;
            live.OwnLevelChanged -= onLevel;
            live.OwnPcCreated -= onOwnPc;
            adPushFlow = null;
            unwatchAdPush = null;
        };
        // CUIService::FUN_141ad9e50 (uiservice.cpp:776) + UIAdPushDialog::vfunc_65 (unit_140e3efd0_uiadpushdialog.cpp:236):
        // send SendMeretMarketMode103(1) on field entry once local PC is ready; EnsureAdPush loads the movie on the first pushable bundle.
        HudOpen().Open(() =>
        {
            if (adPushFlow != flow) return;
            live.SendTalk(live.MeratHeld.RequestAds(1));
        });
    }

    /// <summary>
    /// Opens or refreshes the floating ad-push badge stack (UIAdPushDialog 0x4f34), driven by
    /// <see cref="WatchAdPush"/> (meratmarketman.cpp:2160, 2652, 2977, 2999).
    /// </summary>
    internal AdPushDialogController EnsureAdPush()
    {
        if (adPush != null) return adPush;
        menuModel ??= NewModel();
        var live = Net.LiveSession.Instance;
        var buyer = adPushFlow?.Buyer ?? (live != null ? BuildAdPushBuyer(live) : null);
        var c = new AdPushDialogController
        {
            ServerTime = () => live?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            LocalPlayerReady = () => live == null || live.SelfObjectId >= 0,
            CanPush = buyer != null ? p => MeratProductRules.IsPushable(p, buyer) : null,
        };
        c.BundleActivated += bundle =>
        {
            bundle.MinimizedChanged += OnAdPushBundleMinimizedChanged;
            if (!bundle.Minimized) OpenAdPushLimited(bundle);
        };
        c.BundleRemoved += bundle =>
        {
            bundle.MinimizedChanged -= OnAdPushBundleMinimizedChanged;
            if (adPushLimited?.Owner == bundle) CloseAdPushLimited();
        };
        adPush = c;
        if (uiRoot != null)
        {
            adPushMovie = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()));
            uiRoot.AddChild(adPushMovie);
        }
        return c;
    }

    AdPushLimitedBuyFlow EnsureAdPushBuyFlow(Net.LiveSession live)
    {
        if (live == null) return null;
        WatchShop();
        if (liveShop == null) return null;
        return adPushBuyFlow ??= new AdPushLimitedBuyFlow
        {
            Model = hudModel,
            Buyer = adPushFlow?.Buyer ?? BuildAdPushBuyer(live),
            Purchases = liveShop.Purchases,
            FindAdProduct = live.MeratHeld.FindAdProduct,
            SalePrice = live.SaleEvents.SalePrice,
            OpenMarketBill = OpenMarketBill,
            IsMarketBillOpen = () => MarketBillOpen,
            BlueBalance = () => CurrencyWallet.Merat(hudModel.Player),
            RedBalance = () => hudModel.Player.RedMerat,
            MesoBalance = () => hudModel.Player.Mesos,
            PcBangGrade = () => live.Me.User?.PcBangGrade ?? 0,
            HasAchieve = (id, rank) => live.Achieves.Find(id) is { } a && a.StartGrade > rank,
            TaggedAchieveTitle = (id, grade, fmt) => AchieveTextsFor(live.Achieves).TaggedTitle(id, grade, fmt),
            IsStarPointEventActive = () => hudModel.Player.StarPointEvent,
            EmptySlotCount = bag => live.Inventory?.Cells(bag).Count(cell => cell.Empty) ?? 0,
            ItemTab = id => live.Inventory?.TabOfItem(id) ?? -1,
            InventoryTabName = bag => inventory?.Tabs.FirstOrDefault(x => x.Tab == bag).Name is { } n ? hudModel.Tables.Common("s_inventory_tab_" + n) ?? "" : "",
            Notice = SystemNoticeText,
            ShowMessageBox = text => MessageBoxQueue.Show(MessageBoxQueue.Create(0, text, null, "")),
            ShowLackMerat = () => SmartPushNotices.ShowLackMeratAsk(),
        };
    }

    /// <summary>
    /// Opens the maximized limited bundle window (UIAdPushLimitedDialog 0x4f35) for <paramref name="bundle"/>, wiring
    /// <see cref="AdPushLimitedDialogController.BuyClick"/> (UIAdPushLimitedDialog::OnClickBuy,
    /// uiadpushlimiteddialog.cpp:416-487) into <see cref="AdPushLimitedBuyFlow"/> when live (offline stays fail-safe).
    /// </summary>
    internal void OpenAdPushLimited(AdPushEntityLimitedBundle bundle)
    {
        if (bundle == null || uiRoot == null) return;
        CloseAdPushLimited();
        menuModel ??= NewModel();
        var live = Net.LiveSession.Instance;
        var c = new AdPushLimitedDialogController
        {
            ServerTime = () => live?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            SalePrice = live != null ? live.SaleEvents.SalePrice : null,
        };
        c.SetOwner(bundle, live?.AdBanners, Net.BannerImageService.Images, ClientLanguageIndex(),
            live?.ServerTime ?? System.DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        c.MinimizeToggled += (_, minimized) => { if (minimized) CloseAdPushLimited(); };
        if (live != null)
            c.BuyClick += (b, oid, priceType) => EnsureAdPushBuyFlow(live)?.OnClickBuy(b, oid, priceType);
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (adPushLimitedMovie == m) { adPushLimitedMovie = null; adPushLimited = null; }
        };
        adPushLimited = c;
        adPushLimitedMovie = m;
        uiRoot.AddChild(m);
    }

    void OnAdPushBundleMinimizedChanged(AdPushEntityLimitedBundle bundle, bool minimized)
    {
        if (bundle == null || bundle.Removed) return;
        if (minimized)
        {
            if (adPushLimited?.Owner == bundle) CloseAdPushLimited();
        }
        else OpenAdPushLimited(bundle);
    }

    void CloseAdPushLimited()
    {
        if (adPushLimited != null && !adPushLimited.IsClosed) adPushLimited.Close();
        if (adPushLimitedMovie != null)
        {
            adPushLimitedMovie.Host.Unload();
            adPushLimitedMovie.QueueFree();
            adPushLimitedMovie = null;
        }
        adPushLimited = null;
    }

    /// <summary>
    /// Opens the ref-counted title banner advertising dialog (UIBannerAdvertisingDialog 0x4eca).
    /// UIMessageBox ("gameexit" tag, uimessagebox.cpp:747, 775) and UIServerListDialog (uiserverlistdialog.cpp:355, 446)
    /// are wired through <see cref="MessageBoxLayer"/>; delegates to <see cref="MessageBoxLayer.OpenBannerAdvertising"/>
    /// when present so one ref-counted dialog is shared.
    /// </summary>
    internal BannerAdvertisingDialogController OpenBannerAdvertising()
    {
        if (MessageBoxLayer.Instance is { } layer) return layer.OpenBannerAdvertising();
        if (bannerAdvertising == null)
        {
            var live = Net.LiveSession.Instance;
            bannerAdvertising = new BannerAdvertisingDialogController
            {
                Store = live?.AdBanners,
                Images = Net.BannerImageService.Images,
                Language = ClientLanguageIndex,
                ServerTime = () => live?.ServerTime ?? System.DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                OpenLink = WebBrowser.OpenExternal,   // FUN_1418fe1c0: ShellExecute, no prefix expanded
                ShowRequested = ShowBannerAdvertisingMovie,
                HideRequested = CloseBannerAdvertisingMovie,
            };
        }
        bannerAdvertising.AddRefShow();
        return bannerAdvertising;
    }

    void ShowBannerAdvertisingMovie()
    {
        if (bannerAdvertisingMovie != null || bannerAdvertising == null || uiRoot == null) return;
        menuModel ??= NewModel();
        bannerAdvertisingMovie = new MovieDialog(assets, bannerAdvertising, menuModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(bannerAdvertisingMovie);
    }

    void CloseBannerAdvertisingMovie()
    {
        if (bannerAdvertisingMovie == null) return;
        bannerAdvertisingMovie.Host.Unload();
        bannerAdvertisingMovie.QueueFree();
        bannerAdvertisingMovie = null;
    }

    void TickAdPush() => adPush?.Tick((long)Time.GetTicksMsec());

    void CleanupAdPush()
    {
        unwatchAdPush?.Invoke();
        adPushBuyFlow = null;
        CloseAdPushLimited();
        bannerAdvertising?.Close();
        CloseBannerAdvertisingMovie();
        if (adPush != null)
        {
            if (!adPush.IsClosed) adPush.Close();
            else adPush.CloseAll();
        }
        if (adPushMovie != null)
        {
            adPushMovie.Host.Unload();
            adPushMovie.QueueFree();
            adPushMovie = null;
        }
        adPush = null;
        bannerAdvertising = null;
    }
}
