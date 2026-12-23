using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The merat bill dialog (uimarketbilldialog, UI 0x4f17; needs MS2_DATA): the movie loads with the rows, the sums are
/// the rows' prices, onClickBuy calls the buy callback once and closes, onClickGiftOk's refusals.</summary>
[DataFixture]
public class MarketBillDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
    }

    sealed class Rig
    {
        public MarketBillDialogController C = new();
        public MarketBillParam Param = new() { Type = 3, DialogId = 0x4e3b, Currency = 3, ShopId = 5, SourceKind = 4 };
        public int Bought;
        public List<string> Gifts = new();
        public List<MessageBoxData> Boxes = new();
        public UiHost Host;
        public Player P;
        public Runtime Rt;
        public void Settle() { for (int i = 0; i < 60; i++) P.Tick(); }

        public Rig(int rows = 2, Action<MarketBillParam> configure = null, Action<MarketBillDialogController> setup = null)
        {
            Packs();
            var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            for (int i = 0; i < rows; i++)
                Param.Rows.Add(new MarketBillRow { ItemId = 11300001, Name = "row" + i, Price = 100 * (i + 1), PayType = 3, SerialId = 7000 + i, Icon = new() });
            configure?.Invoke(Param);
            Param.Buy = (_, _) => Bought++;
            Param.GiftBuy = (_, _, n, m) => Gifts.Add(n + "|" + m);
            C.Text = k => k;
            C.TextId = id => id is 0xa6d or 0xa6e ? "s" + id : "{0}";
            C.PlayerName = () => "Me";
            C.ShowBox = Boxes.Add;
            setup?.Invoke(C);
            C.SetParam(Param);
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            P = p;
            Rt = rt;
            Host = new UiHost(p, C, model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }
    }

    [GameData]
    [Test]
    public void TheMovieLoadsWithTheRowsAndTheSumsAreTheirPrices()
    {
        var r = new Rig();
        Assert.That(r.C.IsClosed, Is.False);
        Assert.That(r.C.Total, Is.EqualTo(300));
        Assert.That(r.C.Prices[3], Is.EqualTo(300));
        Assert.That(r.Host.Child("m_totalFee"), Is.Not.Null);
    }

    [GameData]
    [Test]
    public void ClickBuyCallsTheBuyCallbackOnceAndCloses()
    {
        var r = new Rig();
        r.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(r.Bought, Is.EqualTo(1));
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
    }

    [GameData]
    [Test]
    public void DoubleClickBuyDuringCloseTweenCallsBuyOnce()
    {
        var r = new Rig();
        r.C.OnCallback("onClickBuy", Array.Empty<object>());
        r.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(r.Bought, Is.EqualTo(1), "second click during close tween must not invoke Buy again");
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
    }

    [GameData]
    [Test]
    public void ABlockedBuyShowsTheBlockBoxAndStaysOpen()
    {
        var r = new Rig();
        int shown = 0;
        r.C.BuyBlocked = () => { shown++; return true; };
        r.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That((r.Bought, shown, r.Boxes.Count, r.C.IsClosed), Is.EqualTo((0, 1, 0, false)));
    }

    [GameData]
    [Test]
    public void GiftNeedsAnotherPlayersName()
    {
        var r = new Rig();
        r.C.OnCallback("onClickGiftOk", new object[] { "", "hi" });
        r.C.OnCallback("onClickGiftOk", new object[] { "me", "hi" });
        Assert.That((r.Gifts.Count, r.C.IsClosed), Is.EqualTo((0, false)));
        Assert.That(r.Boxes.Select(b => (b.Type, b.Msg)), Is.EqualTo(new[] { (0, "s2669"), (0, "s2670") }), "FUN_140d73bc0(0xa6d / 0xa6e)");
        r.C.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        Assert.That(r.Gifts, Is.EqualTo(new[] { "Friend|hi" }));
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
    }

    // OnClickGiftOk (uimarketbilldialog.cpp:906-913): a name the buddy list blocks is refused with a box outside the cash shop
    [GameData]
    [Test]
    public void AGiftToABlockedNameIsRefusedOutsideTheCashShop()
    {
        var r = new Rig();
        r.C.BlockedBuddy = n => n == "Foe";
        r.C.OnCallback("onClickGiftOk", new object[] { "Foe", "hi" });
        Assert.That((r.Gifts.Count, r.Boxes.Count, r.C.IsClosed, r.C.Total), Is.EqualTo((0, 1, false, 300L)));
        Assert.That(r.Boxes[0].Msg, Is.EqualTo("s_cashshop_err_fail_gift_block"));
        Assert.That(r.Boxes[0].Type, Is.EqualTo(0));

        var cash = new Rig(configure: p => p.DialogId = 0x4ebc);
        cash.C.BlockedBuddy = n => n == "Foe";
        cash.C.OnCallback("onClickGiftOk", new object[] { "Foe", "hi" });
        Assert.That((cash.Gifts, cash.Boxes.Count), Is.EqualTo((new List<string> { "Foe|hi" }, 0)));
    }

    // OnClickGiftOk (uimarketbilldialog.cpp:896-914): the own-name and blocked-name checks run only with a local player
    [GameData]
    [Test]
    public void WithoutALocalPlayerTheGiftSkipsTheOwnAndBlockedNameChecks()
    {
        var r = new Rig();
        r.C.BlockedBuddy = n => n == "Foe";
        r.Host.Model.HasLocalPlayer = false;
        r.C.OnCallback("onClickGiftOk", new object[] { "Foe", "hi" });
        Assert.That((r.Gifts, r.Boxes.Count), Is.EqualTo((new List<string> { "Foe|hi" }, 0)));

        var me = new Rig();
        me.Host.Model.HasLocalPlayer = false;
        me.C.OnCallback("onClickGiftOk", new object[] { "Me", "hi" });
        Assert.That((me.Gifts, me.Boxes.Count), Is.EqualTo((new List<string> { "Me|hi" }, 0)));

        var own = new Rig();
        own.C.OnCallback("onClickGiftOk", new object[] { "me", "hi" });
        Assert.That((own.Gifts.Count, own.Boxes.Count, own.C.IsClosed), Is.EqualTo((0, 1, false)), "with a player the own name is refused");
    }

    // RebuildSums (uimarketbilldialog.cpp:969): the gift page counts the rows that can be gifted (IsChecked @0x140eacf60), the buy page every row
    [GameData]
    [Test]
    public void TheGiftPageSumsOnlyTheRowsThatCanBeGifted()
    {
        var r = new Rig(3, p => { p.Gift = true; p.Rows[1].EnableGift = true; });
        Assert.That(r.C.Total, Is.EqualTo(600));
        r.C.OnCallback("onChangeMode", new object[] { true });
        Assert.That((r.C.Total, r.C.Prices[3]), Is.EqualTo((200L, 200L)));
        r.C.OnCallback("onChangeMode", new object[] { false });
        Assert.That((r.C.Total, r.C.Prices[3]), Is.EqualTo((600L, 600L)));
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    // FUN_140eab330 (uimarketbilldialog.cpp:1078): the merat market's gift asks first; no sends nothing, yes gifts once
    [GameData]
    [Test]
    public void AMeratMarketGiftAsksFirstAndOnlyTheYesGifts()
    {
        var r = new Rig(configure: p => p.DialogId = 0x4ec1);
        r.C.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        Assert.That((r.Gifts.Count, r.Boxes.Count, r.C.IsClosed), Is.EqualTo((0, 1, false)));
        var box = r.Boxes[0];
        Assert.That((box.Type, box.Msg, box.Args), Is.EqualTo((1, "s_meratmarket_gift_ask_confirm", new List<string> { "Friend", "hi" })));
        box.InvokeCallback(1, null);
        Assert.That((r.Gifts.Count, r.C.IsClosed, r.C.Total), Is.EqualTo((0, false, 300L)));
        box.InvokeCallback(0, null);
        box.InvokeCallback(0, null);
        Assert.That(r.Gifts, Is.EqualTo(new[] { "Friend|hi" }));
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
    }

    // FUN_140eab330: a blueprint row (item type 0x16) asks with the blueprint text when feature 0xec is on, in any bill
    [GameData]
    [Test]
    public void ABlueprintRowAsksTheBlueprintGiftQuestionWithItsFeature()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        int blueprint = ItemPreviewCameraTests.AllItems(TestData.Packs(DataSets.Dir()), tables).First(d => d.Type == 0x16).Id;
        foreach (var key in new[] { "s_meratmarket_gift_ask_confirm", "s_meratmarket_gift_ask_confirm_blueprint", "s_cashshop_err_fail_gift_block" })
            Assert.That(tables.Common(key), Is.Not.Null.And.Not.Empty, key);
        var r = new Rig(configure: p => p.Rows[1].ItemId = blueprint);
        Assert.That(r.C.HasItemType(0x16), Is.True);
        r.C.FeatureOn = id => id == 0xec;
        r.C.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        Assert.That((r.Gifts.Count, r.Boxes.Count), Is.EqualTo((0, 1)));
        Assert.That(r.Boxes[0].Msg, Is.EqualTo("s_meratmarket_gift_ask_confirm_blueprint"));

        var off = new Rig(configure: p => p.Rows[1].ItemId = blueprint);
        off.C.FeatureOn = _ => false;
        off.C.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        Assert.That((off.Gifts.Count, off.Boxes.Count), Is.EqualTo((1, 0)));
    }

    static int ItemOfType(int type) =>
        ItemPreviewCameraTests.AllItems(TestData.Packs(DataSets.Dir()), GameTables.Shared(TestData.Packs(DataSets.Dir()), "en")).First(d => d.Type == type).Id;
    static int UgcPackageItem() =>
        ItemPreviewCameraTests.AllItems(TestData.Packs(DataSets.Dir()), GameTables.Shared(TestData.Packs(DataSets.Dir()), "en")).First(d => d.FunctionName == "UGCMapPackage").Id;

    // FUN_140eaad30: a blueprint row with feature 0xec asks before the buy; the bill stays open and only the yes buys (once).
    [GameData]
    [Test]
    public void ABlueprintRowAsksBeforeTheBuyAndOnlyTheYesBuys()
    {
        int blueprint = ItemOfType(0x16);
        var r = new Rig(configure: p => p.Rows[1].ItemId = blueprint);
        r.C.FeatureOn = id => id == 0xec;
        r.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That((r.Bought, r.Boxes.Count, r.C.IsClosed), Is.EqualTo((0, 1, false)));
        Assert.That((r.Boxes[0].Type, r.Boxes[0].Msg), Is.EqualTo((1, "s_meratmarket_buy_notice_blueprint")));
        r.Boxes[0].InvokeCallback(1, null);
        Assert.That((r.Bought, r.C.IsClosed), Is.EqualTo((0, false)), "the no leaves the bill as it was");
        r.Boxes[0].InvokeCallback(0, null);
        r.Boxes[0].InvokeCallback(0, null);
        Assert.That(r.Bought, Is.EqualTo(1));
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);

        var off = new Rig(configure: p => p.Rows[1].ItemId = blueprint);
        off.C.FeatureOn = _ => false;
        off.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That((off.Bought, off.Boxes.Count), Is.EqualTo((1, 0)), "without feature 0xec the buy goes at once");
    }

    // FUN_140eaad30 :1038-1063: no home + a UGCMapPackage row -> box 0x6eb; the bill closes, the yes buys.
    [GameData]
    [Test]
    public void AUgcPackageWithoutAHomeAsksTheNoHomeBoxAndTheYesBuys()
    {
        int package = UgcPackageItem();
        var r = new Rig(configure: p => p.Rows[1].ItemId = package);
        r.C.TextId = id => "c" + id.ToString("x");
        r.C.UgcHome = () => new ShopController.UgcHomeState(true, 0, null, true);
        r.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That((r.Bought, r.Boxes.Count), Is.EqualTo((0, 1)));
        var box = r.Boxes[0];
        Assert.That((box.Type, box.Msg, box.Check0, box.Width, box.Height), Is.EqualTo((0x1f, "c6eb", "c9d1", 0x1c0, 400)));
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True, "bClose stays true: the bill closes behind the box");
        box.InvokeCallback(1, null);
        Assert.That(r.Bought, Is.EqualTo(0));
        box.InvokeCallback(0, null);
        box.InvokeCallback(0, null);
        Assert.That(r.Bought, Is.EqualTo(1));

        var plain = new Rig();                          // no UGC row: the buy goes at once
        plain.C.UgcHome = () => new ShopController.UgcHomeState(true, 0, null, true);
        plain.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That((plain.Bought, plain.Boxes.Count), Is.EqualTo((1, 0)));
    }

    // FUN_140ea9df0 over FUN_1418ffba0: with a home, a package that does not fit the plot (or a home without a plot) asks 0x6ec.
    [GameData]
    [Test]
    public void AUgcPackageThatDoesNotFitTheHomeAsksTheLockedBox()
    {
        int package = UgcPackageItem();
        void Row(MarketBillParam p) => p.Rows[0].ItemId = package;
        Rig Make(ShopController.UgcHomeState home, string packageSize)
        {
            var r = new Rig(configure: Row);
            r.C.TextId = id => "c" + id.ToString("x");
            r.C.UgcHome = () => home;
            r.C.PackageIndoorSize = _ => packageSize;
            r.C.OnCallback("onClickBuy", Array.Empty<object>());
            return r;
        }
        var mismatch = Make(new ShopController.UgcHomeState(true, 7, "small", false), "large");
        Assert.That((mismatch.Bought, mismatch.Boxes.Count, mismatch.Boxes[0].Msg), Is.EqualTo((0, 1, "c6ec")));
        var noPlot = Make(new ShopController.UgcHomeState(true, 0, null, false), "large");
        Assert.That((noPlot.Bought, noPlot.Boxes.Count, noPlot.Boxes[0].Msg), Is.EqualTo((0, 1, "c6ec")));
        var fits = Make(new ShopController.UgcHomeState(true, 7, "large", false), "large");
        Assert.That((fits.Bought, fits.Boxes.Count), Is.EqualTo((1, 0)), "a package that fits buys at once");
        var unknown = Make(new ShopController.UgcHomeState(false, 0, null, false), "large");
        Assert.That((unknown.Bought, unknown.Boxes.Count), Is.EqualTo((1, 0)), "no map info: FUN_1418ffba0 is 0");
        mismatch.Boxes[0].InvokeCallback(0, null);
        Assert.That(mismatch.Bought, Is.EqualTo(1));
    }

    // The whole list: every blueprint and every UGC package item of the data set asks its box; the counts go to the log.
    [GameData]
    [Test]
    public void EveryBlueprintAndUgcPackageItemOfTheDataSetAsksItsBox()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var all = ItemPreviewCameraTests.AllItems(TestData.Packs(DataSets.Dir()), tables);
        var blueprints = all.Where(d => d.Type == 0x16).ToList();
        var packages = all.Where(d => d.FunctionName == "UGCMapPackage").ToList();
        TestContext.Out.WriteLine($"{DataSets.Dir()}: {all.Count} items, {blueprints.Count} blueprints (type 0x16), {packages.Count} UGCMapPackage");
        Assert.That(blueprints.Count + packages.Count, Is.GreaterThan(0));
        foreach (var d in blueprints)
        {
            var r = new Rig(1, p => p.Rows[0].ItemId = d.Id);
            r.C.FeatureOn = _ => true;
            r.C.OnCallback("onClickBuy", Array.Empty<object>());
            Assert.That((r.Bought, r.Boxes.Count), Is.EqualTo((0, 1)), "blueprint " + d.Id);
        }
        foreach (var d in packages)
        {
            var r = new Rig(1, p => p.Rows[0].ItemId = d.Id);
            r.C.UgcHome = () => new ShopController.UgcHomeState(true, 0, null, true);
            r.C.OnCallback("onClickBuy", Array.Empty<object>());
            Assert.That((r.Bought, r.Boxes.Count), Is.EqualTo((0, 1)), "package " + d.Id);
        }
    }

    // vfunc_13 (@0x140ea7270): Tab invokes the movie's onTabKey and takes the key while the bill is open.
    [GameData]
    [Test]
    public void TabInvokesTheMoviesOnTabKeyWhileTheBillIsOpen()
    {
        var r = new Rig();
        var invoked = new List<string>();
        r.Host.Invoked += (_, method, _) => invoked.Add(method);
        Assert.That(r.C.TabKey(), Is.True);
        Assert.That(invoked, Is.EqualTo(new[] { "onTabKey" }));
        r.C.OnCallback("onClickBuy", Array.Empty<object>());
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
        invoked.Clear();
        Assert.That((r.C.TabKey(), invoked), Is.EqualTo((false, new List<string>())), "a closed bill does not take the key");
    }

    // Esc is not the bill's own key line: the dialog walk asks it (UIDialog::vfunc_13) and closes the bill.
    [GameData]
    [Test]
    public void EscClosesTheBillThroughTheDialogWalk()
    {
        var r = new Rig();
        UiController[] registry = { r.C };
        Assert.That(r.C.EntityShown, Is.True, "shown");
        Assert.That(Ms2.Ui.Hud.DialogGates.EscapeKey(registry), Is.True, "the walk takes Esc");
        r.Settle();
        Assert.That((r.C.IsClosed, r.Bought), Is.EqualTo((true, 0)), "closed, nothing bought");
    }

    [GameData]
    [Test]
    public void ChangingAnOptionMovesTheSums()
    {
        var r = new Rig();
        r.Param.Rows[0].PrevPrice = 100; r.Param.Rows[0].Price = 150;
        r.C.UpdateTotalPrice(0);
        Assert.That(r.C.Prices[3], Is.EqualTo(350));
    }

    [GameData]
    [Test]
    public void InitDataPassesDataProviderAndRespectsGiftButtonVisibility()
    {
        var noGift = new Rig(1, p => { p.Type = 1; p.DialogId = 0x4ec1; p.Gift = false; p.HasUgc = false; });
        Assert.That(noGift.Rt.Errors, Is.Empty, "initData must not throw AS3 TypeError on dp");
        Assert.That(noGift.Host.Child("m_btnGift"), Is.Not.Null);
        Assert.That(Ms2.Avm2.Rt.ToBoolean(noGift.Host.Get(noGift.Host.Child("m_btnGift"), "visible")), Is.False,
            "Gift button must be hidden when Param.Gift is false");

        var withGift = new Rig(1, p => { p.Type = 1; p.DialogId = 0x4ec1; p.Gift = true; p.HasUgc = true; });
        Assert.That(withGift.Rt.Errors, Is.Empty);
        Assert.That(Ms2.Avm2.Rt.ToBoolean(withGift.Host.Get(withGift.Host.Child("m_btnGift"), "visible")), Is.True,
            "Gift button must be visible when Param.Gift is true");
    }

    [GameData]
    [Test]
    public void DoubleClickOnBuyOrGiftSendsOnlyOnce()
    {
        var buyRig = new Rig();
        buyRig.C.OnCallback("onClickBuy", Array.Empty<object>());
        buyRig.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(buyRig.Bought, Is.EqualTo(1), "second buy click during close tween must not repeat");

        var giftRig = new Rig();
        giftRig.C.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        giftRig.C.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        Assert.That(giftRig.Gifts, Is.EqualTo(new[] { "Friend|hi" }), "second gift click during close tween must not repeat");
    }

    [GameData]
    [Test]
    public void ClicksDuringExternalCloseTweenAreIgnored()
    {
        var buyRig = new Rig();
        buyRig.C.Close();
        Assert.That(buyRig.C.IsClosed, Is.False);
        buyRig.C.OnCallback("onClickBuy", Array.Empty<object>());
        buyRig.C.OnCallback("onClickGiftOk", new object[] { "Friend", "hi" });
        Assert.That(buyRig.Bought, Is.EqualTo(0), "buy click during external close tween must not send");
        Assert.That(buyRig.Gifts, Is.Empty, "gift click during external close tween must not send");

        int cancelled = 0;
        var cancelRig = new Rig(1, p => { p.Type = 4; p.Cancel = _ => cancelled++; });
        cancelRig.C.Close();
        Assert.That(cancelRig.C.IsClosed, Is.False);
        cancelRig.C.OnCallback("onClickBuy", Array.Empty<object>());
        Assert.That(cancelled, Is.EqualTo(0), "basket cancel click during external close tween must not fire");
    }

    [GameData]
    [Test]
    public void FixedParamClearsStalePaybacksAndIgnoresZeroPaybackType()
    {
        var r = new Rig(1, p =>
        {
            p.DialogId = AdPushLimitedDialogController.UiId;
            p.Fixed = true;
            p.FixedPrice = 500;
            p.Currency = 3;
            p.FixedPaybackType = 0xf;
            p.FixedPayback = 50;
        });
        Assert.That(r.C.Paybacks.ContainsKey(0xf), Is.True);
        Assert.That(r.C.Paybacks[0xf], Is.EqualTo(50));

        // Setting a second fixed param with no star point payback clears prior Paybacks and inserts no bogus key 0.
        r.C.SetParam(new MarketBillParam { Fixed = true, FixedPrice = 250, Currency = 3 });
        Assert.That(r.C.Total, Is.EqualTo(250));
        Assert.That(r.C.Prices[3], Is.EqualTo(250));
        Assert.That(r.C.Paybacks, Is.Empty);
    }

    [GameData]
    [Test]
    public void FillTextsGrowsDialogSoBuyButtonAndNoticeClearTotalFee()
    {
        // uimarketbilldialog.cpp:457-488, :605-610: FillFeeTexts grows m_90 height by m_totalFee's height delta and
        // calls validateNow (vfunc_24(true)) so Constraints.BOTTOM moves m_btnBuy and m_notice below the Total line.
        Packs();
        var tables = GameTables.Shared(packs, "en");
        foreach (bool hasUgc in new[] { false, true })
        {
            var model = new UiModel(tables) { HasLocalPlayer = true };
            var param = new MarketBillParam
            {
                DialogId = MeratMarketDialogController.UiId,
                Type = 1,
                Gift = true,
                HasUgc = hasUgc,
                Currency = 3,
                ShopId = 5,
                SourceKind = 4,
            };
            param.Rows.Add(new MarketBillRow { ItemId = 11300001, Name = "row0", Price = 100, PayType = 3, SerialId = 7000, Icon = new() });
            var c = new MarketBillDialogController
            {
                Text = k => tables.Common(k) ?? k,
                TextId = id => tables.Common(id) ?? "",
                PriceText = (kind, amount) => ShopController.FormatCurrencyPrice(tables, false, kind, amount),
                CurrencyName = kind => ShopController.FormatCurrencyName(tables, kind),
                PlayerName = () => "Me",
            };
            c.SetParam(param);
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.StartsWith('$') ? (tables.Common(k.Substring(1)) ?? k) : k;
            var host = new UiHost(p, c, model);
            Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();

            var fee = host.Child("m_totalFee");
            var feeText = host.Child("m_totalFeeText");
            var btnBuy = host.Child("m_btnBuy");
            var notice = host.Child("m_notice");
            Assert.That(fee, Is.Not.Null);
            Assert.That(btnBuy, Is.Not.Null);
            double feeY = Rt.ToNumber(host.Get(fee, "y"));
            double feeH = Rt.ToNumber(host.Get(fee, "height"));
            double feeBottom = feeY + feeH;
            double buyY = Rt.ToNumber(host.Get(btnBuy, "y"));
            Assert.That(feeH, Is.GreaterThan(30.0), $"multi-line Total fee text grew height={feeH}");
            Assert.That(buyY, Is.GreaterThanOrEqualTo(feeBottom - 1.0), $"m_btnBuy (y={buyY}) must sit below m_totalFee (bottom={feeBottom}) hasUgc={hasUgc}");
            if (notice != null && Rt.ToBoolean(host.Get(notice, "visible")))
            {
                double noticeY = Rt.ToNumber(host.Get(notice, "y"));
                Assert.That(noticeY, Is.GreaterThanOrEqualTo(feeBottom - 1.0), $"m_notice (y={noticeY}) must sit below m_totalFee (bottom={feeBottom}) hasUgc={hasUgc}");
            }
            Assert.That(Rt.ToNumber(host.Get(feeText, "x")), Is.EqualTo(Rt.ToNumber(host.Get(fee, "x"))).Within(0.5));
            Assert.That(rt.Errors, Is.Empty);
        }
    }

    // The fee texts, with the common strings shown as their ids: names 0x998, amounts 0x999, a pool row's name 0x98a + kind, amount 0x987.
    static string FeeId(int id) => id switch
    {
        0x998 => "N[{0}]", 0x999 => "A[{0}|{1}]", 0x987 => "{0}m", >= 0x98a and <= 0x98d => "pool" + (id - 0x98a), _ => "{0}",
    };
    static string RawHtml(Rig r, string child) => System.Text.RegularExpressions.Regex.Replace(
        System.Text.RegularExpressions.Regex.Replace((string)r.Host.Get(r.Host.Child(child), "htmlText"), "</P>", "\n"), "<[^>]+>", "");
    static string Html(Rig r, string child) => RawHtml(r, child).TrimEnd('\n');

    // FUN_140eabc00 (uimarketbilldialog.cpp:143): the pay type 3 line is the wallet's pool rows (kinds 3, 2, the rest on 1), one per line,
    // and the total keeps the plain price.
    [GameData]
    [Test]
    public void ThePayTypeThreeFeeLineListsThePoolRowsOfTheWallet()
    {
        var r = new Rig(setup: c => { c.TextId = FeeId; c.Wallet = () => new long[] { 0, 0, 120, 100 }; });
        Assert.That(r.C.Blueprint, Is.False);
        Assert.That(Html(r, "m_totalFeeText"), Does.Contain("N[pool3\npool2\npool1]"));
        Assert.That(Html(r, "m_totalFee"), Does.Contain("A[100m\n120m\n80m|300]"));
    }

    // m_bBlueprint (:686: CItemData::IsScoreItem, item type 0xc) + FillFeeTexts :500: a pay type 3 row whose item is such a score splits (7, value) over the wallet through
    // FUN_140930750 - the cash-like kinds only (2, then the rest on 1), never kind 3 - and the rows come in kind order.
    [GameData]
    [Test]
    public void ABlueprintBillSplitsThePayTypeThreeFeeOverTheMaskedWallet()
    {
        int blueprint = ItemOfType(0xc);
        var r = new Rig(configure: p => p.Rows[1].ItemId = blueprint, setup: c => { c.TextId = FeeId; c.Wallet = () => new long[] { 0, 0, 120, 1000 }; });
        Assert.That(r.C.Blueprint, Is.True);
        Assert.That(Html(r, "m_totalFeeText"), Does.Contain("N[pool1\npool2]"));
        Assert.That(Html(r, "m_totalFee"), Does.Contain("A[180m\n120m|300]"));
        var plain = new Rig(setup: c => { c.TextId = FeeId; c.Wallet = () => new long[] { 0, 0, 120, 1000 }; });
        Assert.That(Html(plain, "m_totalFeeText"), Does.Contain("N[pool3]"), "no blueprint row: the plain pool");
    }

    // FillFeeTexts :569: nLines counts every pay type once, so a pool of several rows adds no name-line padding of its own.
    [GameData]
    [Test]
    public void ThePayTypesOfTheSumsComeInTheClientsMapOrder()
    {
        // the rows pay type 3 first, then 1: the client's CAtlMap walks bin key % 17 ascending, so the pay type 1 line comes first
        var r = new Rig(configure: p => { p.Rows[0].PayType = 3; p.Rows[1].PayType = 1; }, setup: c => { c.TextId = FeeId; c.Wallet = () => new long[] { 0, 0, 120, 100 }; });
        Assert.That(Html(r, "m_totalFeeText"), Is.EqualTo("N[1pool3]"), "the pay type 1 name, then the pool rows (no separator before a pool)");
        Assert.That(Html(r, "m_totalFee"), Does.Contain("200\n100"), "the totals in the same order");
        Assert.That(MarketBillDialogController.AtlOrder(new Dictionary<int, long> { [3] = 1, [1] = 2, [20] = 3, [17] = 4, [0] = 5 }).Select(kv => kv.Key),
            Is.EqualTo(new[] { 0, 17, 1, 20, 3 }), "bin 0 holds 17 then 0 inserted (newest first), bin 1 holds 1, bin 3 holds 3 then 20 inserted (newest first)");
    }

    // FillFeeTexts :540-570 pads the name text with nLines - 1 newlines, a pay type counted once however many pool rows it prints.
    [GameData]
    [Test]
    public void APoolLineCountsOnceForThePaddingNewlines()
    {
        var r = new Rig(configure: p => { p.Rows[0].PayType = 1; p.Rows[1].PayType = 3; }, setup: c => { c.TextId = FeeId; c.Wallet = () => new long[] { 0, 0, 120, 100 }; });
        string names = RawHtml(r, "m_totalFeeText");
        // two pay types (lines = 2): the pool rows' own separator, then exactly one padding newline after the name block
        Assert.That(names.TrimEnd('\n'), Is.EqualTo("N[1pool3\npool2]"));
        Assert.That(names.Length - names.TrimEnd('\n').Length, Is.EqualTo(1), "lines - 1 padding newlines, the two pool rows count once");
    }
}
