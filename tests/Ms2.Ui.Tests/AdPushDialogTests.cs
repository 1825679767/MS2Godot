using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class AdPushDialogTests
{
    static MeratProduct MakeProduct(int id, string name = "Starter Pack", long price = 1000, long salePrice = 500,
        int remainSec = 3665, int limit = 10, int sold = 0, string icon = "") =>
        new()
        {
            Premium = new MeratPremiumProduct
            {
                Id = id,
                Type = 3,
                Name = name,
                Price = price,
                SalePrice = salePrice,
                Currency = 1,
                Value104 = remainSec,
                LimitCount = limit,
                SoldCount = sold,
                Icon = icon,
            },
        };

    [Test]
    public void AdPushDialog_GatesActivationOnAll3FlagsDeduplicatesAndExpiresOnTick()
    {
        long now = 1000;
        var ctrl = new AdPushDialogController { ServerTime = () => now };
        var activated = new List<int>();
        var removed = new List<int>();
        ctrl.BundleActivated += b => activated.Add(b.Product.Premium.Id);
        ctrl.BundleRemoved += b => removed.Add(b.Product.Premium.Id);

        var first = ctrl.AddBundle(MakeProduct(42, remainSec: 5));
        Assert.That(first, Is.Not.Null);
        Assert.That(ctrl.AddBundle(MakeProduct(42, remainSec: 5)), Is.Null, "duplicate product SN suppressed");
        Assert.That(ctrl.Pending, Has.Count.EqualTo(1));
        Assert.That(ctrl.Entities, Is.Empty);

        Assert.That(ctrl.Refresh(AdPushDialogController.FlagLoaded | AdPushDialogController.FlagLocalPc), Is.False);
        Assert.That(activated, Is.Empty);

        Assert.That(ctrl.Refresh(AdPushDialogController.FlagBundlesReady), Is.True);
        Assert.That(activated, Is.EqualTo(new[] { 42 }));
        Assert.That(first.RemainText, Is.EqualTo("00:00:05"));

        // Tick after 1000ms updates remain text; past expiry removes bundle
        now = 1006;
        ctrl.Tick(1000);
        Assert.That(removed, Is.EqualTo(new[] { 42 }));
        Assert.That(ctrl.Entities, Is.Empty);
    }

    [Test]
    public void AdPushDialog_UpdateBundlesDropsSoldOutAndFormatsLongHours()
    {
        Assert.That(AdPushEntityLimitedBundle.FormatRemainTime(3665), Is.EqualTo("01:01:05"));
        Assert.That(AdPushEntityLimitedBundle.FormatRemainTime(100 * 3600 + 61), Is.EqualTo("100:01:01"));

        var ctrl = new AdPushDialogController { ServerTime = () => 100 };
        ctrl.Refresh(AdPushDialogController.AllReadyFlags);
        var b = ctrl.AddBundle(MakeProduct(77, limit: 5, sold: 2));
        Assert.That(b, Is.Not.Null);
        Assert.That(ctrl.Entities, Has.Count.EqualTo(1));

        ctrl.UpdateBundles(MakeProduct(77, limit: 5, sold: 5));
        Assert.That(ctrl.Entities, Is.Empty);
    }

    [Test]
    public void AdPushDialog_CloseClearsActiveAndPendingBundlesAndRaisesRemoved()
    {
        var ctrl = new AdPushDialogController { ServerTime = () => 100 };
        var removed = new List<int>();
        ctrl.BundleRemoved += b => removed.Add(b.Product.Premium.Id);

        ctrl.Refresh(AdPushDialogController.AllReadyFlags);
        ctrl.AddBundle(MakeProduct(81));
        Assert.That(ctrl.Entities, Has.Count.EqualTo(1));

        ctrl.Close();
        Assert.That(ctrl.Entities, Is.Empty);
        Assert.That(ctrl.Pending, Is.Empty);
        Assert.That(removed, Is.EqualTo(new[] { 81 }));
        Assert.That(ctrl.AddBundle(MakeProduct(81)), Is.Not.Null, "product SN dedupe set cleared by Close");
    }

    [Test]
    public void AdPushLimitedDialog_ResolvesTitleFallbackBannerAndCallbacks()
    {
        Assert.That(AdPushLimitedDialogController.ResolveTitle("", 0), Is.EqualTo("$s_adpush_title_free"));
        Assert.That(AdPushLimitedDialogController.ResolveTitle("", 100), Is.EqualTo("$s_adpush_title_default"));
        Assert.That(AdPushLimitedDialogController.ResolveTitle("Bundle", 0), Is.EqualTo("Bundle"));

        var banners = new AdBannerStore();
        banners.Apply(new BannerList(new[]
        {
            new AdBannerData(AdBannerStore.Merat, "limited_bg", "merat", "", "", "https://cdn.example.com/lim.png", -1, 100, 500),
        }));
        var images = new BannerImages();
        var bundle = new AdPushEntityLimitedBundle(1, MakeProduct(99, name: "", salePrice: 0, icon: "limited_bg"));
        var dlg = new AdPushLimitedDialogController();
        dlg.SetOwner(bundle, banners, images, 0, 200);

        Assert.That(dlg.Title, Is.EqualTo("$s_adpush_title_free"));
        Assert.That(dlg.BannerEmpty, Is.True);

        images.Completed(AdPushLimitedDialogController.BannerUgcKind, "https://cdn.example.com/lim.png", true);
        Assert.That(dlg.BannerEmpty, Is.False);
        Assert.That(dlg.BannerImagePath, Does.StartWith(BannerImages.Folder + "/"));

        bool bought = false, minimized = false;
        dlg.BuyRequested += _ => bought = true;
        dlg.MinimizeToggled += (_, m) => minimized = m;
        Assert.That(dlg.OnCallback("onClickBuy", Array.Empty<object>()), Is.True);
        Assert.That(bought, Is.True);
        Assert.That(dlg.OnCallback("onClickMinMax", new object[] { true }), Is.True);
        Assert.That(minimized, Is.True);
        Assert.That(bundle.Minimized, Is.True);
    }

    [Test, GameData]
    public void AdPushAndLimitedMovies_LoadCleanlyOnGameData()
    {
        var m = HudTests.Model();

        bool adListRequested = false;
        var push = new AdPushDialogController { RequestAdList = () => adListRequested = true };
        var pushHost = HudTests.Load(push, m);
        Assert.That(pushHost.RT.Errors, Is.Empty);
        Assert.That(adListRequested, Is.True);
        Assert.That(push.RefreshFlags & AdPushDialogController.FlagLoaded, Is.EqualTo(AdPushDialogController.FlagLoaded));

        var bundle = new AdPushEntityLimitedBundle(1, MakeProduct(55, name: "Promo"));
        var limited = new AdPushLimitedDialogController();
        limited.SetOwner(bundle);
        var limitedHost = HudTests.Load(limited, m);
        Assert.That(limitedHost.RT.Errors, Is.Empty);
        Assert.That(limited.Title, Is.EqualTo("Promo"));
    }

    /// <summary>The two callbacks the movie scan lists as unanswered are shared-class code the client never answers in these
    /// dialogs and these movies cannot raise: UIAdPushDialog (unit_140e3efd0.h:124) has no vfunc_28 override and UIDialog::vfunc_28 (@0x141925a50,
    /// uidialog.cpp:860-905) answers only OnCloseDialog, OnStartDrag, OnStopDrag, OnTopMostLayer and OnEndClose; UIAdPushLimitedDialog::vfunc_28
    /// (uiadpushlimiteddialog.cpp:211-233, @0x140e02890) answers onClickBuy and onClickMinMax only. onClickMinMax in uiadpushdialog
    /// comes from AdPushLimitedDialog.setMinMax, whose m_maxComp the movie never places (the bundle is an AdPushLimitedBundleDialog
    /// badge stack, minimized through the clickMaximize event, AdPushEntityLimitedBundle::SetBadge :889-895). onClickRandomSalePick
    /// in uiadpushlimiteddialog comes from MeratMarketLimitedItemRenderer.m_randomSalePick, a button the movie's limited renderer
    /// symbol does not contain, so the listener is never added and the button is never shown. FindNamed sees the load-time tree; that
    /// the movies' timelines place no later instance was checked in the ABC and the GfxLayout dump (AbcProbe, GfxLayout).</summary>
    [Test, GameData]
    public void UnansweredMovieCallbacks_AreNotRaisableByTheseMovies()
    {
        var m = HudTests.Model();

        var push = new AdPushDialogController();
        var pushHost = HudTests.Load(push, m);
        Assert.That(pushHost.FindNamed("m_limitedBundle"), Is.Not.Null, "the walk finds the bundle stack");
        Assert.That(pushHost.FindNamed("m_maxComp"), Is.Null, "no AdPushLimitedDialog max component, so setMinMax never runs");
        Assert.That(push.OnCallback("onClickMinMax", new object[] { true }), Is.False, "the client answers nothing here");

        var bundle = new AdPushEntityLimitedBundle(1, MakeProduct(55, name: "Promo"));
        var limited = new AdPushLimitedDialogController();
        limited.SetOwner(bundle);
        var limitedHost = HudTests.Load(limited, m);
        Assert.That(limitedHost.FindNamed("m_maxComp"), Is.Not.Null, "the limited movie does place its max component");
        Assert.That(limitedHost.FindNamed("m_limitedRenderer"), Is.Not.Null, "the walk finds the limited renderer");
        Assert.That(limitedHost.FindNamed("m_randomSalePick"), Is.Null, "no random sale button, so the click never fires");
        bool bought = false;
        limited.BuyRequested += _ => bought = true;
        Assert.That(limited.OnCallback("onClickRandomSalePick", new object[] { limitedHost.Obj(("productOID", "P_55")) }), Is.False,
            "the client answers nothing here");
        Assert.That(bought, Is.False);
        Assert.That(bundle.Minimized, Is.False);
    }

    [Test]
    public void AdPushDialog_RejectsNonLimitedBundlesAndDropsBuyLimitSoldOutOnUpdate()
    {
        var ctrl = new AdPushDialogController { ServerTime = () => 100 };
        ctrl.Refresh(AdPushDialogController.AllReadyFlags);

        // UIAdPushDialog::AddBundle (unit_140e3efd0_uiadpushdialog.cpp:439): only Kind == 0, Type == 3 limited bundles.
        var nonLimited = new MeratProduct { Kind = 0, Premium = new MeratPremiumProduct { Id = 10, Type = 1, Name = "Normal" } };
        var ugc = new MeratProduct { Kind = 1, Premium = new MeratPremiumProduct { Id = 11, Type = 3, Name = "Ugc" } };
        Assert.That(ctrl.AddBundle(nonLimited), Is.Null);
        Assert.That(ctrl.AddBundle(ugc), Is.Null);
        Assert.That(ctrl.Entities, Is.Empty);

        // AdPushEntityLimitedBundle::Update (:878): removes when IsSoldOut (including BuyLimit reached with LimitCount == 0).
        var buyLimited = MakeProduct(78, limit: 0, sold: 0);
        buyLimited.Premium.BuyLimit = 1;
        buyLimited.Premium.BuyLimitMax = 2;
        buyLimited.Premium.BuyCount = 1;
        var entity = ctrl.AddBundle(buyLimited);
        Assert.That(entity, Is.Not.Null);
        Assert.That(ctrl.Entities, Has.Count.EqualTo(1));

        var updated = MakeProduct(78, limit: 0, sold: 0);
        updated.Premium.BuyLimit = 1;
        updated.Premium.BuyLimitMax = 2;
        updated.Premium.BuyCount = 2;
        ctrl.UpdateBundles(updated);
        Assert.That(ctrl.Entities, Is.Empty);
    }

    static MeratProduct MakeAdProduct(int id, long salePrice = 500, byte valueF4 = 1, int type = 3,
        short minLevel = 0, short maxLevel = 0, int achieveId = 0, int achieveRank = 0,
        int limit = 10, int sold = 0, int buyLimit = 0, int buyLimitMax = 0, int buyCount = 0) =>
        new()
        {
            Kind = 0,
            Key = new MeratKey(id, 0),
            Premium = new MeratPremiumProduct
            {
                Id = id,
                Type = type,
                Name = $"Bundle {id}",
                Price = salePrice + 100,
                SalePrice = salePrice,
                Currency = 1,
                ValueF4 = valueF4,
                Value104 = 3600,
                MinLevel = minLevel,
                MaxLevel = maxLevel,
                AchievementId = achieveId,
                AchievementRank = achieveRank,
                LimitCount = limit,
                SoldCount = sold,
                BuyLimit = (byte)buyLimit,
                BuyLimitMax = buyLimitMax,
                BuyCount = buyCount,
            },
        };

    [Test]
    public void AdPushCoordinator_Mode67OrdersFreeFirstGatesOnFlag1AndWatchesLevel()
    {
        long now = 1000;
        int level = 10;
        var held = new MeratHeldProducts();
        var buyer = new MeratBuyer { Level = () => level, LevelCap = () => 99, ServerTime = () => now };
        AdPushDialogController dlg = null;
        int ensured = 0;
        var activated = new List<int>();
        var flow = new AdPushCoordinator
        {
            Held = held,
            Buyer = buyer,
            EnsureDialog = () =>
            {
                ensured++;
                if (dlg == null)
                {
                    dlg = new AdPushDialogController
                    {
                        ServerTime = () => now,
                        LocalPlayerReady = () => true,
                        CanPush = p => MeratProductRules.IsPushable(p, buyer),
                    };
                    dlg.Refresh(AdPushDialogController.FlagLoaded);
                    dlg.BundleActivated += b => activated.Add(b.Product.Premium.Id);
                }
                return dlg;
            },
            ActiveDialog = () => dlg,
        };
        held.AdProductsArrived += flags => flow.OnAdProducts(flags);

        // Flag 2 only (UIMeratMarketDialog limited tab): stores products, does not open AdPush or register level watch.
        held.RequestAds(2);
        var browseFlag2 = new MeretMarketBrowse { Mode = 0x67 };
        browseFlag2.Products.Add(MakeAdProduct(100, salePrice: 500));
        held.Apply(browseFlag2);
        Assert.That(ensured, Is.EqualTo(0));
        Assert.That(held.LevelWatchRegistered, Is.False);
        Assert.That(flow.OnMyLevelChanged(), Is.False);

        // Flag 1 with only level-gated product: registers level watch, does not open AdPush yet.
        held.RequestAds(1);
        var browseLevelGated = new MeretMarketBrowse { Mode = 0x67 };
        browseLevelGated.Products.Add(MakeAdProduct(200, salePrice: 300, minLevel: 20, maxLevel: 30));
        held.Apply(browseLevelGated);
        Assert.That(ensured, Is.EqualTo(0));
        Assert.That(held.LevelWatchRegistered, Is.True);

        // Flag 1 with paid then free in same bucket + non-pushable (ValueF4=0) + non-limited (Type=1):
        // free product pushed before paid (meratmarketman.cpp:1545-1548); non-pushable and non-type-3 dropped.
        held.RequestAds(1);
        var browsePush = new MeretMarketBrowse { Mode = 0x67 };
        browsePush.Products.Add(MakeAdProduct(301, salePrice: 500));
        browsePush.Products.Add(MakeAdProduct(302, salePrice: 0));
        browsePush.Products.Add(MakeAdProduct(303, salePrice: 100, valueF4: 0));
        browsePush.Products.Add(MakeAdProduct(304, salePrice: 100, type: 1));
        held.Apply(browsePush);
        Assert.That(ensured, Is.EqualTo(1));
        Assert.That(activated, Is.EqualTo(new[] { 302, 301 }));
        Assert.That(dlg.Entities, Has.Count.EqualTo(2));

        // CloseMarketAndClearAds drops ad list, buckets and level watch.
        held.CloseMarketAndClearAds();
        Assert.That(held.AdProducts, Is.Empty);
        Assert.That(held.AdBuckets, Is.Empty);
        Assert.That(held.LevelWatchRegistered, Is.False);
    }

    [Test]
    public void ABoughtLimitedProductShowsInTheMarketAndABasketUgcTakesItsCounts()
    {
        // CMeratMarketMan::OnBuySucceeded (meratmarketman.cpp:2617-2665): the lookup without a pending row also reads the
        // basket (FUN_140d57150 :1095), a ugc product takes m_n3c/m_n40 (:2637), a limited premium one reaches
        // UIMeratMarketDialog::OnProductSelected (:2648) before the ad dialog, an unlimited one does not.
        var held = new MeratHeldProducts();
        var ugc = new MeratProduct { Kind = 1, Key = new MeratKey(0, 9001), Ugc = new MeratUgcProduct { Uid = 9001, State = 2, Value3c = 1, Value40 = 2 } };
        var limited = MakeAdProduct(8001, limit: 10, sold: 2);
        var plain = MakeAdProduct(8002, limit: 0);
        Assert.That(held.AddBasketLine(new MeratBasketEntry { Product = ugc }), Is.True);
        Assert.That(held.AddBasketLine(new MeratBasketEntry { Product = limited }), Is.True);
        Assert.That(held.AddBasketLine(new MeratBasketEntry { Product = plain }), Is.True);
        var shown = new List<MeratProduct>();
        var flow = new AdPushCoordinator { Held = held, LimitedBought = shown.Add, FindPendingProduct = _ => null };

        var failed = new MeretMarketPacket { Mode = 0x1f, Error = 0x88, Ugc3c = 7, Ugc40 = 8, Buy = new MeretMarketBuy { UgcId = 9001 } };
        Assert.That(flow.OnBuySucceeded(failed), Is.False);
        var unknown = new MeretMarketPacket { Mode = 0x1e, Ugc3c = 7, Ugc40 = 8, Buy = new MeretMarketBuy { UgcId = 9999 } };
        Assert.That(flow.OnBuySucceeded(unknown), Is.False);
        Assert.That((ugc.Ugc.Value3c, ugc.Ugc.Value40), Is.EqualTo((1, 2)), "a failed or unknown answer changes nothing");

        var boughtUgc = new MeretMarketPacket { Mode = 0x1e, Ugc3c = 7, Ugc40 = 8, Buy = new MeretMarketBuy { UgcId = 9001 } };
        Assert.That(flow.OnBuySucceeded(boughtUgc), Is.True);
        Assert.That((ugc.Ugc.Value3c, ugc.Ugc.Value40), Is.EqualTo((7, 8)));

        var boughtPlain = new MeretMarketPacket { Mode = 0x1e, BuyCount = 1, SoldCount = 5, Buy = new MeretMarketBuy { PremiumId = 8002 } };
        Assert.That(flow.OnBuySucceeded(boughtPlain), Is.True);
        Assert.That(shown, Is.Empty, "an unlimited product does not refresh the market dialog");

        var boughtLimited = new MeretMarketPacket { Mode = 0x1e, BuyCount = 1, SoldCount = 3, Buy = new MeretMarketBuy { PremiumId = 8001 } };
        Assert.That(flow.OnBuySucceeded(boughtLimited), Is.True);
        Assert.That(shown, Is.EqualTo(new[] { limited }));
        Assert.That((limited.Premium.BuyCount, limited.Premium.SoldCount), Is.EqualTo((1, 3)));
    }

    [Test]
    public void AdPushCoordinator_LevelAchieveAndBuySucceededPathsFollowClientRules()
    {
        long now = 1000;
        int level = 15;
        bool limitField = true;
        var clearedAchieves = new HashSet<(int, int)>();
        var held = new MeratHeldProducts();
        var buyer = new MeratBuyer
        {
            Level = () => level,
            LevelCap = () => 99,
            ServerTime = () => now,
            BeforeStartGrade = (id, g) => clearedAchieves.Contains((id, g)),
        };
        var dlg = new AdPushDialogController
        {
            ServerTime = () => now,
            LocalPlayerReady = () => true,
            CanPush = p => MeratProductRules.IsPushable(p, buyer),
        };
        dlg.Refresh(AdPushDialogController.FlagLoaded);
        var activated = new List<(int Id, bool Minimized)>();
        var removed = new List<int>();
        dlg.BundleActivated += b => activated.Add((b.Product.Premium.Id, b.Minimized));
        dlg.BundleRemoved += b => removed.Add(b.Product.Premium.Id);

        var flow = new AdPushCoordinator
        {
            Held = held,
            Buyer = buyer,
            FieldLimitsAdPush = () => limitField,
            EnsureDialog = () => dlg,
            ActiveDialog = () => dlg,
        };
        held.AdProductsArrived += flags => flow.OnAdProducts(flags);

        // Load ads: 401 requires level 20 (bucket 0,0); 402 requires achieve (9001, 2) (bucket 9001,2).
        held.RequestAds(1);
        var browse = new MeretMarketBrowse { Mode = 0x67 };
        browse.Products.Add(MakeAdProduct(401, salePrice: 200, minLevel: 20, maxLevel: 30, limit: 3, sold: 2));
        browse.Products.Add(MakeAdProduct(402, salePrice: 400, achieveId: 9001, achieveRank: 2, buyLimit: 1, buyLimitMax: 1, buyCount: 0, limit: 0));
        held.Apply(browse);
        Assert.That(activated, Is.Empty, "neither bundle meets level/achieve yet");

        // Level up to 20 on HasLimitContent(0x80) field -> 401 pushed minimized (meratmarketman.cpp:2991-3009).
        level = 20;
        Assert.That(flow.OnMyLevelChanged(), Is.True);
        Assert.That(activated, Is.EqualTo(new[] { (401, true) }));

        // Achieve (9001, 2) cleared (including Type 8 hidden trophy, achievemanager.cpp:569) on normal field -> 402 pushed maximized.
        limitField = false;
        clearedAchieves.Add((9001, 2));
        var notices = new AchieveNotices(() => null)
        {
            PushAdProducts = (id, grade) => flow.PushAdProducts(id, grade),
        };
        var type8Achieve = new Achieve
        {
            Data = new AchieveData(9001, 8, 0, 1, new Dictionary<int, int>()),
            State = 3,
            CurGrade = 2,
        };
        notices.NotifyClear(type8Achieve);
        Assert.That(activated, Is.EqualTo(new[] { (401, true), (402, false) }));

        // Mode 0x1f (buy failed) leaves active bundles intact.
        var failedBuy = new MeretMarketPacket { Mode = 0x1f, Error = 0x88, Buy = new MeretMarketBuy { PremiumId = 401, Index = 0 } };
        Assert.That(flow.OnBuySucceeded(failedBuy), Is.False);
        Assert.That(dlg.Entities, Has.Count.EqualTo(2));

        // Mode 0x1e (buy succeeded, meratmarketman.cpp:2652) sells out 401 (SoldCount 3 == LimitCount 3) and 402 (BuyCount 1 == BuyLimitMax 1).
        var bought401 = new MeretMarketPacket { Mode = 0x1e, BuyCount = 1, SoldCount = 3, Buy = new MeretMarketBuy { PremiumId = 401, Index = 0 } };
        Assert.That(flow.OnBuySucceeded(bought401), Is.True);
        Assert.That(removed, Is.EqualTo(new[] { 401 }));

        var bought402 = new MeretMarketPacket { Mode = 0x1e, BuyCount = 1, SoldCount = 0, Buy = new MeretMarketBuy { PremiumId = 402, Index = 0 } };
        Assert.That(flow.OnBuySucceeded(bought402), Is.True);
        Assert.That(removed, Is.EqualTo(new[] { 401, 402 }));
        Assert.That(dlg.Entities, Is.Empty);

        // Unknown MeretMarketBrowse mode never throws or alters held state.
        var bad = MeretMarketBrowse.Read(new Maple2.PacketLib.Tools.ByteReader(new byte[] { 0xfe, 0x01, 0x02 }), Ms2.Net.ProtocolProfile.Kms2525);
        Assert.That(bad.Known, Is.False);
        Assert.DoesNotThrow(() => held.Apply(bad));
    }

    /// <summary>Each AdPushEntityLimitedBundle holds its own window (m_dlg, unit_140e3efd0_uiadpushdialog.cpp:983): three offers of
    /// one push show three windows, and minimizing, buying out or expiring one leaves the others.</summary>
    [Test]
    public void EveryOfferOfAPushHasItsOwnWindow()
    {
        var push = new AdPushDialogController { ServerTime = () => 1000 };
        var made = new List<int>();
        var gone = new List<int>();
        var windows = new AdPushLimitedWindows
        {
            Create = b =>
            {
                var w = new AdPushLimitedDialogController();
                w.SetOwner(b);
                made.Add(b.Product.Premium.Id);
                return (w, () => gone.Add(b.Product.Premium.Id));
            },
        };
        windows.Follow(push);
        push.Refresh(AdPushDialogController.AllReadyFlags);
        var a = push.AddBundle(MakeProduct(11), 0, 3);
        var b = push.AddBundle(MakeProduct(12, limit: 5, sold: 2), 1, 3);
        var c = push.AddBundle(MakeProduct(13), 2, 3);
        Assert.That(made, Is.EqualTo(new[] { 11, 12, 13 }));
        Assert.That(gone, Is.Empty, "an offer that opens leaves the earlier ones");
        Assert.That(windows.Count, Is.EqualTo(3));
        Assert.That(new[] { windows.Of(a).Owner, windows.Of(b).Owner, windows.Of(c).Owner }, Is.EqualTo(new[] { a, b, c }));

        a.SetMinimized(true);
        Assert.That(gone, Is.EqualTo(new[] { 11 }), "its own window only");
        a.SetMinimized(false);
        Assert.That(made, Is.EqualTo(new[] { 11, 12, 13, 11 }));
        Assert.That(windows.Count, Is.EqualTo(3));

        push.UpdateBundles(MakeProduct(12, limit: 5, sold: 5));   // sold out: the entity and its window go
        Assert.That(gone, Is.EqualTo(new[] { 11, 12 }));
        Assert.That(windows.Of(b), Is.Null);
        Assert.That(windows.Of(c), Is.Not.Null);

        push.CloseAll();
        Assert.That(windows.Count, Is.Zero);
        Assert.That(gone, Is.EquivalentTo(new[] { 11, 12, 11, 13 }));
        a.SetMinimized(true); a.SetMinimized(false);
        Assert.That(made, Has.Count.EqualTo(4), "a removed bundle opens nothing");
    }

    /// <summary>A bundle pushed minimized has a badge and no window; a window closed by the field unload is not closed again.</summary>
    [Test]
    public void AMinimizedOfferHasNoWindowAndAClosedOneIsForgotten()
    {
        var push = new AdPushDialogController { ServerTime = () => 1000 };
        int unloads = 0;
        var windows = new AdPushLimitedWindows { Create = b => (new AdPushLimitedDialogController(), () => unloads++) };
        windows.Follow(push);
        push.Refresh(AdPushDialogController.AllReadyFlags);
        var mini = push.AddBundle(MakeProduct(21), minimized: true);
        Assert.That(windows.Count, Is.Zero);
        mini.SetMinimized(false);
        var first = windows.Of(mini);
        Assert.That(first, Is.Not.Null);
        windows.Forget(mini, new AdPushLimitedDialogController());
        Assert.That(windows.Of(mini), Is.SameAs(first), "another window's close");
        windows.Forget(mini, first);
        push.CloseAll();
        Assert.That((windows.Count, unloads), Is.EqualTo((0, 0)));
    }

    /// <summary>UIAdPushDialog::vfunc_65 (@0x140e3f340, unit_140e3efd0_uiadpushdialog.cpp:236) asks at each field entry with a
    /// local player: one request per entry, waiting while the own player is not in yet, none without an entry.</summary>
    [Test]
    public void EachFieldEntryAsksOnceWhenTheOwnPlayerIsIn()
    {
        bool player = false;
        int asked = 0;
        var flow = new AdPushCoordinator { Buyer = new MeratBuyer { HasPlayer = () => player }, RequestAds = () => asked++ };
        player = true;
        flow.Tick();
        Assert.That(asked, Is.Zero, "no entry, no request");
        flow.OnFieldEntry();
        Assert.That(asked, Is.EqualTo(1));
        flow.Tick();
        Assert.That(asked, Is.EqualTo(1), "once per entry");
        player = false;
        flow.OnFieldEntry();
        flow.Tick();
        Assert.That(asked, Is.EqualTo(1), "the field is loaded before the own player is in");
        player = true;
        flow.Tick();
        flow.Tick();
        Assert.That(asked, Is.EqualTo(2));
    }

    static MeratProduct MakeLimitedBundle(int id, long salePrice = 500, byte currency = 1, bool flag108 = false,
        int jobFlags = 0xfff, short minLevel = 1, short maxLevel = 99, byte pcCafe = 0,
        int achieveId = 0, int achieveRank = 0, int limitCount = 10, int soldCount = 0,
        bool hasPoint = false, int point = 0, long? price = null, params int[] subItemIds)
    {
        var prem = new MeratPremiumProduct
        {
            Id = id,
            Type = 3,
            Name = $"Limited {id}",
            Price = price ?? (salePrice + 100),
            SalePrice = salePrice,
            Currency = currency,
            Flag108 = flag108,
            ValueF4 = 1,
            Value104 = 3600,
            JobFlags = jobFlags,
            MinLevel = minLevel,
            MaxLevel = maxLevel,
            PcCafe = pcCafe,
            AchievementId = achieveId,
            AchievementRank = achieveRank,
            LimitCount = limitCount,
            SoldCount = soldCount,
            HasPoint = hasPoint,
            Point = point,
        };
        int subSn = 1;
        foreach (int itemId in subItemIds)
        {
            prem.LimitProducts.Add(new MeratPremiumProduct
            {
                Id = id * 100 + subSn++,
                ItemId = itemId,
                Grade = 1,
                Quantity = 1,
                Name = $"Sub {itemId}",
            });
        }
        return new MeratProduct { Kind = 0, Key = new MeratKey(id, 0), Premium = prem };
    }

    [Test, GameData]
    public void AdPushLimitedBuyFlow_PaidBundleRequiresConfirmNoDoubleClickAndMatchesClientBytes()
    {
        var model = HudTests.Model();
        var sent = new List<MeretMarketBuy>();
        var notices = new List<string>();
        var boxes = new List<string>();
        long blue = 1000, red = 0, meso = 0;
        var queue = new MeratPurchaseQueue { Send = b => { sent.Add(b); return true; }, Notice = notices.Add };
        MarketBillParam openedBill = null;
        bool billOpen = false;
        var buyer = new MeratBuyer { HasPlayer = () => true, Level = () => 50, LevelCap = () => 99, JobGroup = () => 10, ServerTime = () => 1000 };
        var flow = new AdPushLimitedBuyFlow
        {
            Model = model,
            Buyer = buyer,
            Purchases = queue,
            BlueBalance = () => blue,
            RedBalance = () => red,
            MesoBalance = () => meso,
            IsStarPointEventActive = () => true,
            OpenMarketBill = p => { openedBill = p; billOpen = true; },
            IsMarketBillOpen = () => billOpen,
            ItemTab = _ => 0,
            EmptySlotCount = _ => 5,
            InventoryTabName = _ => "Equip",
            Notice = notices.Add,
            ShowMessageBox = boxes.Add,
        };

        var product = MakeLimitedBundle(5001, salePrice: 500, currency: 1, hasPoint: true, point: 25, subItemIds: new[] { 11300001, 11300002 });
        var bundle = new AdPushEntityLimitedBundle(1, product);

        // Clicking buy on a paid bundle opens UIMarketBillDialog (0x4f17) and sends NOTHING before confirm.
        Assert.That(flow.OnClickBuy(bundle), Is.True);
        Assert.That(sent, Is.Empty, "paid bundle must not send before bill confirmation");
        Assert.That(openedBill, Is.Not.Null);
        Assert.That(openedBill.Fixed, Is.True);
        Assert.That(openedBill.FixedPrice, Is.EqualTo(500));
        Assert.That(openedBill.Currency, Is.EqualTo(3));
        Assert.That(openedBill.DialogId, Is.EqualTo(AdPushLimitedDialogController.UiId));
        Assert.That(openedBill.SourceKind, Is.EqualTo(1));
        Assert.That(openedBill.Gift, Is.False);
        Assert.That(openedBill.FixedProduct, Is.SameAs(product));
        Assert.That(openedBill.FixedPaybackType, Is.EqualTo(0xf));
        Assert.That(openedBill.FixedPayback, Is.EqualTo(25));
        Assert.That(openedBill.Rows, Has.Count.EqualTo(2));
        model.HasLocalPlayer = true;
        Assert.That(new[] { 0, 1 }.Select(i => openedBill.Tooltip(new object[] { "row", i }, openedBill)), Is.All.InstanceOf<AsTooltip>(), "each row of the bundle has its tooltip");

        // Double-clicking buy while bill is open does not open a second bill or send anything.
        Assert.That(flow.OnClickBuy(bundle), Is.False);
        Assert.That(sent, Is.Empty);

        // Confirm through the loaded uimarketbilldialog movie: sends exactly once; double-click confirm sends no repeat.
        var billCtrl = new MarketBillDialogController { Notice = notices.Add, Text = k => k, TextId = _ => "{0}" };
        billCtrl.SetParam(openedBill);
        var billHost = HudTests.Load(billCtrl, model);
        Assert.That(billHost.RT.Errors, Is.Empty, "uimarketbilldialog must load cleanly with limited-bundle fixed param");
        billCtrl.OnCallback("onClickBuy", Array.Empty<object>());
        billCtrl.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Kind, Is.EqualTo(1));
        Assert.That(sent[0].PremiumId, Is.EqualTo(5001));
        Assert.That(sent[0].UgcId, Is.EqualTo(0));
        Assert.That(sent[0].Quantity, Is.EqualTo(1));
        Assert.That(sent[0].Option, Is.EqualTo(0));
        Assert.That(sent[0].Index, Is.EqualTo(0));
        Assert.That(sent[0].Total, Is.EqualTo(1));
        Assert.That(sent[0].Price, Is.EqualTo(500));
        Assert.That(sent[0].PayType, Is.EqualTo(3));
        Assert.That(sent[0].StarPoint, Is.True);
        Assert.That(sent[0].Gift, Is.EqualTo(0));

        // Double-clicking buy on UIAdPushLimitedDialog while purchase is in-flight sends no repeat,
        // even after uimarketbilldialog finishes its close tween (meratmarketman.cpp:1602-1611).
        for (int i = 0; i < 60; i++) billHost.Player.Tick();
        Assert.That(billCtrl.IsClosed, Is.True);
        Assert.That(queue.Running, Is.True, "bill close tween must not cancel an in-flight purchase");
        billOpen = false;
        Assert.That(flow.OnClickBuy(bundle), Is.False);
        Assert.That(sent, Has.Count.EqualTo(1));

        // 0x1f (buy failed) resets the queue latch without altering bundle counts; retry opens bill and sends cleanly.
        queue.OnAnswer(new MeretMarketPacket { Mode = 0x1f, Error = 0x88, Buy = sent[0] });
        Assert.That(queue.Running, Is.False);
        Assert.That((product.Premium.BuyCount, product.Premium.SoldCount), Is.EqualTo((0, 0)));

        openedBill = null;
        Assert.That(flow.OnClickBuy(bundle), Is.True);
        Assert.That(openedBill, Is.Not.Null);
        var retryBill = new MarketBillDialogController { Notice = notices.Add, Text = k => k, TextId = _ => "{0}" };
        retryBill.SetParam(openedBill);
        var retryHost = HudTests.Load(retryBill, model);
        Assert.That(retryHost.RT.Errors, Is.Empty);
        retryBill.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(queue.Running, Is.True);

        // 0x1e (buy succeeded) resets the queue latch; a second legitimate purchase on a non-sold-out bundle succeeds.
        queue.OnAnswer(new MeretMarketPacket { Mode = 0x1e, BuyCount = 1, SoldCount = 1, Buy = sent[1] });
        Assert.That(queue.Running, Is.False);

        openedBill = null;
        billOpen = false;
        Assert.That(flow.OnClickBuy(bundle), Is.True);
        Assert.That(openedBill, Is.Not.Null);
        var secondBill = new MarketBillDialogController { Notice = notices.Add, Text = k => k, TextId = _ => "{0}" };
        secondBill.SetParam(openedBill);
        var secondHost = HudTests.Load(secondBill, model);
        Assert.That(secondHost.RT.Errors, Is.Empty);
        secondBill.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(sent, Has.Count.EqualTo(3));
    }

    [Test, GameData]
    public void AdPushLimitedBuyFlow_RefusesEveryInvalidCaseAndSendsNothing()
    {
        var model = HudTests.Model();
        var sent = new List<MeretMarketBuy>();
        var notices = new List<string>();
        var boxes = new List<string>();
        long blue = 1000, red = 1000, meso = 1000;
        int emptySlots = 5;
        int playerLevel = 50, playerJob = 10, pcBang = 0;
        bool hasAchieve = false;
        int lackMeratCalls = 0;
        var queue = new MeratPurchaseQueue { Send = b => { sent.Add(b); return true; }, Notice = notices.Add };
        MarketBillParam openedBill = null;
        var buyer = new MeratBuyer { HasPlayer = () => true, Level = () => playerLevel, LevelCap = () => 99, JobGroup = () => playerJob, ServerTime = () => 1000 };
        var flow = new AdPushLimitedBuyFlow
        {
            Model = model,
            Buyer = buyer,
            Purchases = queue,
            BlueBalance = () => blue,
            RedBalance = () => red,
            MesoBalance = () => meso,
            PcBangGrade = () => pcBang,
            HasAchieve = (_, _) => hasAchieve,
            OpenMarketBill = p => openedBill = p,
            ItemTab = _ => 0,
            EmptySlotCount = _ => emptySlots,
            InventoryTabName = _ => "Equip",
            Notice = notices.Add,
            ShowMessageBox = boxes.Add,
            ShowLackMerat = () => lackMeratCalls++,
        };

        // 1. Insufficient server balance before open (blue meret, red meret, meso).
        blue = 499;
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6001, salePrice: 500, currency: 1, subItemIds: 11300001))), Is.False);
        Assert.That(lackMeratCalls, Is.EqualTo(1));
        blue = 1000;
        red = 100;
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6002, salePrice: 500, currency: 2, subItemIds: 11300001))), Is.False);
        red = 1000;
        meso = 100;
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6003, salePrice: 500, currency: 0, subItemIds: 11300001))), Is.False);
        meso = 1000;

        // 2. Invalid currency or negative price or non-type-3 or unknown OID.
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6004, salePrice: 500, currency: 99, subItemIds: 11300001))), Is.False);
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6005, salePrice: -10, currency: 1, subItemIds: 11300001))), Is.False);
        var nonType3 = MakeLimitedBundle(6006, salePrice: 500, subItemIds: 11300001);
        nonType3.Premium.Type = 1;
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, nonType3)), Is.False);
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6007, salePrice: 500, subItemIds: 11300001)), clickedOid: new MeratKey(9999, 0)), Is.False);

        // 3. Buyer restrictions: wrong job, wrong level, PC bang, achievement, sold out.
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6008, jobFlags: 0x004, subItemIds: 11300001))), Is.False);
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6009, minLevel: 60, maxLevel: 70, subItemIds: 11300001))), Is.False);
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6010, pcCafe: 1, subItemIds: 11300001))), Is.False);
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6011, achieveId: 123, achieveRank: 1, subItemIds: 11300001))), Is.False);
        Assert.That(flow.OnClickBuy(new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6012, limitCount: 2, soldCount: 2, subItemIds: 11300001))), Is.False);
        Assert.That(openedBill, Is.Null);
        Assert.That(sent, Is.Empty);

        // 4. Balance drops between bill open and confirm -> confirm refuses and sends NOTHING.
        var okBundle = new AdPushEntityLimitedBundle(1, MakeLimitedBundle(6013, salePrice: 500, currency: 1, subItemIds: new[] { 11300001, 11300002 }));
        Assert.That(flow.OnClickBuy(okBundle), Is.True);
        Assert.That(openedBill, Is.Not.Null);
        blue = 100;
        Assert.That(flow.ConfirmFixedPurchase(openedBill, new Dictionary<int, long> { [3] = 500 }), Is.False);
        Assert.That(sent, Is.Empty);

        // 5. Bag full on confirm -> shows message box 0xa01 and sends NOTHING.
        blue = 1000;
        emptySlots = 1; // needs 2 slots in tab 0
        Assert.That(flow.ConfirmFixedPurchase(openedBill, new Dictionary<int, long> { [3] = 500 }), Is.False);
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(sent, Is.Empty);

        // 6. Empty sub-product rows refused on confirm (uimeratmarketcommon.cpp:551).
        emptySlots = 5;
        openedBill.Rows.Clear();
        Assert.That(flow.ConfirmFixedPurchase(openedBill, new Dictionary<int, long> { [3] = 500 }), Is.False);
        Assert.That(sent, Is.Empty);

        // 7. Hidden bundle with regular Price > 0 discounted to SalePrice == 0 must NOT bypass bill confirm
        // (uiadpushlimiteddialog.cpp:435 checks GetPriceOf(0) == m_nPrice == 0, meratmarketbasketinfo.cpp:1368).
        openedBill = null;
        var discountedHidden = new AdPushEntityLimitedBundle(2, MakeLimitedBundle(6019, salePrice: 0, currency: 1, flag108: true, price: 100, subItemIds: new[] { 11300001 }));
        Assert.That(flow.OnClickBuy(discountedHidden), Is.True);
        Assert.That(openedBill, Is.Not.Null, "regular Price > 0 must still open MarketBillDialog confirm");
        Assert.That(sent, Is.Empty, "discounted hidden bundle must not send directly before confirm");

        // 8. True free hidden bundle (Flag108 && Price == 0 && SalePrice == 0, uiadpushlimiteddialog.cpp:435-456):
        // bag full refuses; valid sends once with Price == 0; double-click while running does not repeat.
        var freeHidden = new AdPushEntityLimitedBundle(3, MakeLimitedBundle(6020, salePrice: 0, currency: 3, flag108: true, price: 0, subItemIds: new[] { 11300001, 11300002 }));
        emptySlots = 1;
        Assert.That(flow.OnClickBuy(freeHidden, clickedPriceType: 2), Is.False);
        Assert.That(sent, Is.Empty);

        emptySlots = 5;
        Assert.That(flow.OnClickBuy(freeHidden, clickedPriceType: 2), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That((sent[0].Kind, sent[0].PremiumId, sent[0].Price, sent[0].PayType), Is.EqualTo((1, 6020, 0L, 9)));

        // Repeat click while running is blocked.
        Assert.That(flow.OnClickBuy(freeHidden, clickedPriceType: 2), Is.False);
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    [Test, GameData]
    public void AdPushLimitedDialog_ClickOutDataReadsBuyBtnDataPriceTypeForRedMeret()
    {
        var model = HudTests.Model();
        var sent = new List<MeretMarketBuy>();
        var queue = new MeratPurchaseQueue { Send = b => { sent.Add(b); return true; } };
        MarketBillParam openedBill = null;
        var buyer = new MeratBuyer { HasPlayer = () => true, Level = () => 50, LevelCap = () => 99, JobGroup = () => 10, ServerTime = () => 1000 };
        var flow = new AdPushLimitedBuyFlow
        {
            Model = model,
            Buyer = buyer,
            Purchases = queue,
            BlueBalance = () => 1000,
            RedBalance = () => 1000,
            OpenMarketBill = p => openedBill = p,
            ItemTab = _ => 0,
            EmptySlotCount = _ => 5,
            InventoryTabName = _ => "Equip",
        };

        var product = MakeLimitedBundle(5001, salePrice: 400, currency: 3, subItemIds: new[] { 11300001 });
        var bundle = new AdPushEntityLimitedBundle(1, product);
        var limited = new AdPushLimitedDialogController();
        limited.SetOwner(bundle);
        limited.BuyClick += (b, oid, pt) => flow.OnClickBuy(b, oid, pt);
        var limitedHost = HudTests.Load(limited, model);
        Assert.That(limitedHost.RT.Errors, Is.Empty);

        // Movie AS3 passes { data: { productOID: "P_5001" }, buyBtnData: { priceType: 2 } } for the Red Meret button.
        var clickOutData = limitedHost.Obj(
            ("data", limitedHost.Obj(("productOID", "P_5001"))),
            ("buyBtnData", limitedHost.Obj(("priceType", 2))));
        Assert.That(limited.OnCallback("onClickBuy", new object[] { clickOutData }), Is.True);
        Assert.That(openedBill, Is.Not.Null);
        Assert.That(openedBill.Currency, Is.EqualTo(9), "buyBtnData.priceType 2 must select Red Meret (payType 9), not Blue Meret (3)");
        Assert.That(sent, Is.Empty, "must still require MarketBillDialog confirm");

        var billCtrl = new MarketBillDialogController { Text = k => k, TextId = _ => "{0}" };
        billCtrl.SetParam(openedBill);
        var billHost = HudTests.Load(billCtrl, model);
        Assert.That(billHost.RT.Errors, Is.Empty);
        billCtrl.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].PayType, Is.EqualTo(9), "confirmed packet must charge Red Meret (payType 9)");
    }

    [Test, GameData]
    public void AdPushDialog_CreatesBadgeOnMinimizeUpdatesRemainHandlesClickMaximizeAndBuildsPackageTooltips()
    {
        var model = HudTests.Model();
        model.HasLocalPlayer = true;
        long now = 2000;
        var push = new AdPushDialogController
        {
            ServerTime = () => now,
            LocalPlayerReady = () => true,
        };
        var invoked = new List<string>();
        var host = HudTests.Load(push, model);
        host.Invoked += (_, method, _) => invoked.Add(method);
        Assert.That(host.RT.Errors, Is.Empty);

        // Synthetic mode 0x67 bundle with a real item sub-product for package tooltip (ASTooltip::FUN_1409e3190).
        int itemId = 11300001;
        var product = MakeLimitedBundle(6001, salePrice: 300, currency: 1, subItemIds: new[] { itemId });
        product.Premium.Value104 = 90;
        var entity = push.AddBundle(product, minimized: true);
        Assert.That(entity, Is.Not.Null);
        push.Refresh(AdPushDialogController.FlagBundlesReady);

        // Minimized activation creates badge via addLimitedBundle and populates m_remainTime.
        Assert.That(invoked, Does.Contain("addLimitedBundle"));
        Assert.That(entity.Badge, Is.Not.Null);
        Assert.That(entity.RemainField, Is.Not.Null);
        Assert.That(Ms2.Avm2.Rt.ToString(host.Get(entity.RemainField, "text")), Is.EqualTo("00:01:30"));

        // Tick updates m_remainTime on the badge.
        now = 2005;
        push.Tick(1000);
        Assert.That(Ms2.Avm2.Rt.ToString(host.Get(entity.RemainField, "text")), Is.EqualTo("00:01:25"));

        // UIAdPushDialog::vfunc_49 (unit_140e3efd0_uiadpushdialog.cpp:385, 1093): badge tooltip with name while minimized.
        var badgeTip = push.GetTooltip(new object[] { entity.Id });
        Assert.That(badgeTip, Is.Not.Null);
        Assert.That(badgeTip["tooltip"], Is.EqualTo("export_common_tooltip_item_package_and_name"));
        Assert.That(badgeTip["itemName"], Is.EqualTo(product.Premium.Name));

        // Clicking maximize on the badge toggles Minimized -> false.
        var evClass = host.RT.GetClass("flash.events.Event");
        host.Invoke(entity.Badge, "dispatchEvent", evClass.Construct("clickMaximize", false, false));
        Assert.That(entity.Minimized, Is.False);

        // UIAdPushDialog::MaximizeAll -> vfunc_11 (:1121) minimizes all open bundles.
        push.MaximizeAll();
        Assert.That(entity.Minimized, Is.True);

        // Expiry removes badge via removeLimitedBundle.
        now = 2100;
        push.Tick(2000);
        Assert.That(invoked, Does.Contain("removeLimitedBundle"));
        Assert.That(push.Entities, Is.Empty);
        Assert.That(host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AdPushLimitedDialog_BuildsFullProductTooltipMinimizesOnCloseAndSavesDragPosition()
    {
        var model = HudTests.Model();
        model.HasLocalPlayer = true;
        int itemId = 11300001;
        var product = MakeLimitedBundle(6002, salePrice: 250, currency: 1, subItemIds: new[] { itemId });
        var bundle = new AdPushEntityLimitedBundle(1, product, minimized: false, index: 1, groupSize: 3);

        var limited = new AdPushLimitedDialogController { ServerTime = () => 1000 };
        limited.SetOwner(bundle);
        bool minimized = false;
        limited.MinimizeToggled += (_, m) => minimized = m;
        var host = HudTests.Load(limited, model);
        Assert.That(host.RT.Errors, Is.Empty);

        // BuildInitData produces full ASMeratMarketLimitedProduct fields (productOID, productUIType=4, title, minimize=false).
        var init = limited.BuildInitData();
        Assert.That(init["productOID"], Is.EqualTo("P_6002"));
        Assert.That(init["productUIType"], Is.EqualTo(4));
        Assert.That(init["minimize"], Is.EqualTo(false));

        // UIAdPushLimitedDialog::vfunc_49 (uiadpushlimiteddialog.cpp:291-303): package tooltip without name (bCompare=false).
        var tip = limited.GetTooltip(Array.Empty<object>());
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["tooltip"], Is.EqualTo("export_common_tooltip_item_package"));

        var ei = host.RT.GetClass("flash.external.ExternalInterface");

        // vfunc_77 (:168-184): OnStopDrag through ExternalInterface saves maximized coordinates on owner.
        host.Invoke(ei, "call", host.Id, "OnStartDrag");
        host.Set(host.Entity, "x", 320.0);
        host.Set(host.Entity, "y", 140.0);
        host.Invoke(ei, "call", host.Id, "OnStopDrag");
        Assert.That((bundle.MaximizeX, bundle.MaximizeY), Is.EqualTo((320f, 140f)));
        Assert.That(limited.IsClosed, Is.False);

        // vfunc_69 (:306-311): onCloseDialog through ExternalInterface minimizes back to the badge stack instead of closing.
        host.Invoke(ei, "call", host.Id, "onCloseDialog");
        Assert.That((minimized, bundle.Minimized), Is.EqualTo((true, true)));
        Assert.That(limited.IsClosed, Is.False);

        // vfunc_43 (:335-355): multi-bundle stagger offset.
        Assert.That(AdPushLimitedDialogController.ComputeStaggerOffset(0, 1, 400, 300), Is.EqualTo((0, 0)));
        Assert.That(AdPushLimitedDialogController.ComputeStaggerOffset(0, 2, 400, 300), Is.EqualTo((0, -150)));
        Assert.That(AdPushLimitedDialogController.ComputeStaggerOffset(1, 2, 400, 300), Is.EqualTo((0, 150)));
        Assert.That(AdPushLimitedDialogController.ComputeStaggerOffset(2, 4, 400, 300), Is.EqualTo((200, -150)));
    }

    [Test, GameData]
    public void AdPushTickIsZeroAllocWhenSteadyAndLimitedLayoutAppliesStaggerAndSavedPos()
    {
        // 1. AdPushDialogController.Tick: zero allocation per steady-state tick and no-op after Close (unit_140e3efd0_uiadpushdialog.cpp:241).
        long now = 2000;
        var push = new AdPushDialogController { ServerTime = () => now, LocalPlayerReady = () => true };
        var product = MakeProduct(7001, remainSec: 0);
        push.AddBundle(product, minimized: false);
        push.Refresh(AdPushDialogController.AllReadyFlags);
        push.Tick(1000); // warm up scratch list capacity
        long least = long.MaxValue;
        long tickMs = 2000;
        for (int run = 0; run < 3; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++) { push.Tick(tickMs); tickMs += 1000; }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0), "steady-state Tick must not allocate a List per second");

        // 2. AdPushLimitedDialogController.Layout (vfunc_43, uiadpushlimiteddialog.cpp:314-362):
        // fresh multi-bundle offer applies ComputeStaggerOffset; re-opening with saved MaximizeX/Y restores it (vfunc_54).
        var model = HudTests.Model();
        model.HasLocalPlayer = true;
        var bundle1 = new AdPushEntityLimitedBundle(1, MakeLimitedBundle(7002, subItemIds: new[] { 11300001 }), minimized: false, index: 0, groupSize: 2);
        var bundle2 = new AdPushEntityLimitedBundle(2, MakeLimitedBundle(7003, subItemIds: new[] { 11300001 }), minimized: false, index: 1, groupSize: 2);
        var dlg1 = new AdPushLimitedDialogController { ServerTime = () => now };
        dlg1.SetOwner(bundle1);
        var host1 = HudTests.Load(dlg1, model);
        dlg1.Layout(1280, 720);
        double y1 = Ms2.Avm2.Rt.ToNumber(host1.Get(host1.Entity, "y"));

        var dlg2 = new AdPushLimitedDialogController { ServerTime = () => now };
        dlg2.SetOwner(bundle2);
        var host2 = HudTests.Load(dlg2, model);
        dlg2.Layout(1280, 720);
        double y2 = Ms2.Avm2.Rt.ToNumber(host2.Get(host2.Entity, "y"));
        Assert.That(y2, Is.GreaterThan(y1), "staggered index 1 must sit below index 0 in a 2-bundle group");

        // Saved MaximizeX/MaximizeY restores on load + Layout when on stage (vfunc_54).
        bundle1.SetMaximizePos(275f, 160f);
        var dlgRestored = new AdPushLimitedDialogController { ServerTime = () => now };
        dlgRestored.SetOwner(bundle1);
        var hostR = HudTests.Load(dlgRestored, model);
        dlgRestored.Layout(1280, 720);
        Assert.That(Ms2.Avm2.Rt.ToNumber(hostR.Get(hostR.Entity, "x")), Is.EqualTo(275.0));
        Assert.That(Ms2.Avm2.Rt.ToNumber(hostR.Get(hostR.Entity, "y")), Is.EqualTo(160.0));

        // 3. AdPushDialogController.Layout -> FixPosition resets m_limitedBundle to DefaultBadgePosition when !PlacedFromFile.
        var pushUi = new AdPushDialogController { ServerTime = () => now, LocalPlayerReady = () => true };
        var pushHost = HudTests.Load(pushUi, model);
        var container = pushHost.Child("m_limitedBundle");
        Assert.That(container, Is.Not.Null);
        pushHost.Set(container, "x", 250.0);
        pushHost.Set(container, "y", 250.0);
        pushUi.Layout(1280, 720);
        var (expectedX, expectedY) = AdPushDialogController.DefaultBadgePosition(1280);
        Assert.That(Ms2.Avm2.Rt.ToNumber(pushHost.Get(container, "x")), Is.EqualTo((double)expectedX).Within(0.5));
        Assert.That(Ms2.Avm2.Rt.ToNumber(pushHost.Get(container, "y")), Is.EqualTo((double)expectedY).Within(0.5));
    }
}
