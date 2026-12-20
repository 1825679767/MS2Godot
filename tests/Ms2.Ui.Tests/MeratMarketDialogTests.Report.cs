using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MeratMarketDialogTests
{
    /// <summary>A design item reported and banned from a market row: ReportProduct (uimeratmarketcommon.cpp:1223-1236) keeps the
    /// row's productOID as the report's key, FUN_141ab9b80 (uireportdialog.cpp:316-324) holds it as m_key, and OnSelectDesignItem's
    /// ban (:440-444) blocks the item id on list 3 and posts NotifyBlindTarget(3, m_key); the open merat market's OnBlindTarget
    /// (uimeratmarketdialog.cpp:5851) redraws that row blinded (ShowProduct), and the blueprint market's (uiblueprintmarketdialog.cpp:786)
    /// its own (UpdateItem).</summary>
    [Test, GameData]
    public void AReportedDesignItemsRowIsRedrawnBlindedInTheOpenMarkets()
    {
        var (_, model) = Tables();
        var blinded = new HashSet<long>();
        var asked = new List<long>();
        bool IsBlind(long uid) { asked.Add(uid); return blinded.Contains(uid); }
        (MeratKey Key, long Id, string Item, string Seller) reported = default;
        var c = new MeratMarketDialogController
        {
            OpenTab = 4, Send = _ => { }, CloseRegisterDialog = () => { }, IsBlindProduct = IsBlind,
            PlayerName = () => "Hero",
            Report = (key, id, item, seller) => reported = (key, id, item, seller),
        };
        var (host, errs, tick) = Load(c, model);
        c.Held.Registered += c.OnRegisterItem;
        c.Held.Apply(Answer(0x0d, Blueprint(7), Blueprint(8)));
        tick();
        object Row(int i) => host.Get(host.Get(host.Get(c.Page(4), "m_itemList"), "dataProvider"), i.ToString());
        object RowOf(string oid)
        {
            for (int i = 0; i < 2; i++) if (Rt.ToString(host.Get(Row(i), "productOID")) == oid) return Row(i);
            return null;
        }
        Assert.That(Rt.ToBoolean(host.Get(RowOf("U_7"), "isBlind")), Is.False);

        Assert.That(c.OnCallback("onClickReport", new object[] { "U_7", "7", "plan7", "maker" }), Is.True);
        Assert.That(reported, Is.EqualTo((new MeratKey(0, 7), 7L, "plan7", "maker")), "the row's productOID is the report's key");

        var rep = new ReportDialogController { Common = model.Tables.Common, Send = _ => { }, ShowBox = _ => { } };
        rep.TargetBlocked += (kind, id, _) => { if (kind == ReportKind.DesignItem) blinded.Add(id); };
        var notified = new List<MeratKey>();
        rep.DesignItemBlinded += notified.Add;
        rep.DesignItemBlinded += key => c.OnBlindTarget(key);
        Assert.That(UserReportData.TryDesignItem("Hero", reported.Key, reported.Id, reported.Item, reported.Seller, out var data), Is.True);
        Assert.That(rep.ApplyReport(data), Is.True);
        var (rh, rerrs, _) = Load(rep, model);
        asked.Clear();
        Assert.That(rep.OnCallback("onReport", new object[] { "OnSelectDesignItem", 4, "copied design", true, false, false, false, false }), Is.True);
        rep.OnMessageBox(null, 0, "reportAndBan");
        tick();

        Assert.That(blinded, Is.EqualTo(new[] { 7L }), "BlockId(3, m_nItemId)");
        Assert.That(notified, Is.EqualTo(new[] { new MeratKey(0, 7) }), "NotifyBlindTarget(3, m_key)");
        Assert.That(asked, Does.Contain(7L), "ShowProduct redraws the reported row");
        Assert.That(Rt.ToBoolean(host.Get(RowOf("U_7"), "isBlind")), Is.True, "the reported row shows blinded");
        Assert.That(Rt.ToBoolean(host.Get(RowOf("U_8"), "isBlind")), Is.False, "another row is not blinded");
        Assert.That(c.OnBlindTarget(new MeratKey(0, 99)), Is.False, "a product the market does not hold");

        // the blueprint market: FUN_140ec2300 finds the held product, UpdateItem redraws it from the blind list
        var bpAsked = new List<long>();
        var bp = new BlueprintMarketDialogController { Send = _ => { }, IsBlindProduct = uid => { bpAsked.Add(uid); return blinded.Contains(uid); } };
        Assert.That(bp.OnBlindTarget(new MeratKey(0, 7)), Is.False, "a closed market redraws nothing");
        var (_, bperrs, _) = Load(bp, model);
        var browse = new MeretMarketBrowse { Mode = 0x1c, Page = 1, Total = 2, Count = 2, PerPage = 8 };
        browse.Products.Add(Blueprint(7));
        browse.Products.Add(Blueprint(8));
        BlueprintAnswer(bp, browse);
        bpAsked.Clear();
        Assert.That(bp.OnBlindTarget(new MeratKey(0, 7)), Is.True);
        Assert.That(bpAsked, Is.EqualTo(new[] { 7L }), "the row is drawn from the blind list, not forced blinded");
        Assert.That(bp.OnBlindTarget(new MeratKey(0, 99)), Is.False);
        Assert.That(errs, Is.Empty);
        Assert.That(rerrs, Is.Empty);
        Assert.That(bperrs, Is.Empty);
    }

    /// <summary>UIMeratMarketDialog::OpenProduct (@0x1412f07e0, uimeratmarketdialog.cpp:1744-1751): refuses to preview an
    /// already-blinded UGC design item (BlindManager::IsBlockedId(3, m_ugc.m_n20)), while non-blinded UGC items and premium
    /// items still preview normally.</summary>
    [Test, GameData]
    public void PreviewProductRefusesAlreadyBlindedDesignItem()
    {
        var (_, model) = Tables();
        var blind = new BlindList { ServerNow = () => 1000 };
        blind.BlockId(3, 701UL);
        var asked = new List<long>();
        int previewChanges = 0;
        var c = new MeratMarketDialogController
        {
            OpenTab = 4,
            Send = _ => { },
            CloseRegisterDialog = () => { },
            IsBlindProduct = uid => { asked.Add(uid); return blind.IsBlockedId(3, (ulong)uid); },
        };
        c.PreviewChanged += () => previewChanges++;
        var (host, errs, tick) = Load(c, model);

        var blinded = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 701),
            Ugc = new MeratUgcProduct { Uid = 701, ItemId = 11400003, Title = "blinded", SellerName = "maker", State = 2 },
        };
        var allowed = new MeratProduct
        {
            Kind = 1,
            Key = new MeratKey(0, 702),
            Ugc = new MeratUgcProduct { Uid = 702, ItemId = 11400003, Title = "visible", SellerName = "maker", State = 2 },
        };
        var premium = new MeratProduct
        {
            Kind = 0,
            Key = new MeratKey(701, 0),
            Premium = new MeratPremiumProduct { Id = 701, ItemId = 11400003, Grade = 1, Name = "prem" },
        };
        c.Held.Registered += c.OnRegisterItem;
        c.Held.Apply(Answer(0x0d, blinded));
        c.Held.Apply(Answer(0x0d, allowed));
        tick();

        // Direct PreviewProduct and movie callback onSelectItem both refuse the blinded UGC item.
        asked.Clear();
        previewChanges = 0;
        c.PreviewProduct(blinded);
        Assert.That(asked, Is.EqualTo(new[] { 701L }), "IsBlockedId(3, ugcUid) checked");
        Assert.That(c.SelectedProduct, Is.Null, "blinded design item is not selected");
        Assert.That(c.PreviewEquip, Is.Empty, "blinded design item is not equipped on the preview avatar");
        Assert.That(previewChanges, Is.EqualTo(0), "PreviewChanged does not fire for a blinded design item");

        Assert.That(c.OnCallback("onSelectItem", new object[] { host.Obj(("productOID", "U_701")) }), Is.True);
        Assert.That(c.SelectedProduct, Is.Null);
        Assert.That(c.PreviewEquip, Is.Empty);
        Assert.That(previewChanges, Is.EqualTo(0));

        // Non-blinded UGC item previews normally.
        c.PreviewProduct(allowed);
        Assert.That(c.SelectedProduct, Is.SameAs(allowed));
        Assert.That(c.PreviewEquip, Is.Not.Empty);
        Assert.That(previewChanges, Is.EqualTo(1));

        // Premium product with matching numeric id is not blocked by UGC blind list 3.
        asked.Clear();
        c.PreviewProduct(premium);
        Assert.That(asked, Is.Empty, "premium product does not consult UGC blind list 3");
        Assert.That(c.SelectedProduct, Is.SameAs(premium));
        Assert.That(previewChanges, Is.EqualTo(2));
        Assert.That(errs, Is.Empty);
    }

    /// <summary>ReportProduct (@0x140ec1340, uimeratmarketcommon.cpp:1223-1256): reporting one's own listing in either the
    /// merat market or the blueprint market refuses the report and shows system notice 0x8ae instead of silently dropping it.</summary>
    [Test, GameData]
    public void SelfReportShowsNotice0x8aeInBothMarkets()
    {
        var (_, model) = Tables();
        string expected = model.Tables.Common(UserReportData.SelfProductNotice);
        Assert.That(expected, Is.Not.Null.And.Not.Empty, "common string 0x8ae exists on both data sets");

        var meratNotices = new List<string>();
        var meratReports = new List<(MeratKey Key, long Id, string Item, string Seller)>();
        var merat = new MeratMarketDialogController
        {
            OpenTab = 4,
            Send = _ => { },
            CloseRegisterDialog = () => { },
            PlayerName = () => "Hero",
            Notice = meratNotices.Add,
            Report = (k, id, item, seller) => meratReports.Add((k, id, item, seller)),
        };
        var (_, merrs, _) = Load(merat, model);

        Assert.That(merat.OnCallback("onClickReport", new object[] { "U_50", "50", "Coat", "hero" }), Is.True);
        Assert.That(meratReports, Is.Empty, "own-seller report does not open report dialog");
        Assert.That(meratNotices, Is.EqualTo(new[] { expected }), "merat market shows notice 0x8ae on self-report");

        Assert.That(merat.OnCallback("onClickReport", new object[] { "U_51", "51", "Coat", "Other" }), Is.True);
        Assert.That(meratReports, Has.Count.EqualTo(1));
        Assert.That(meratNotices, Has.Count.EqualTo(1));

        var bpNotices = new List<string>();
        var bpReports = new List<(MeratKey Key, long Id, string Item, string Seller)>();
        var bp = new BlueprintMarketDialogController
        {
            Send = _ => { },
            PlayerName = () => "Hero",
            Notice = bpNotices.Add,
            Report = (k, id, item, seller) => bpReports.Add((k, id, item, seller)),
        };
        var (_, bperrs, _) = Load(bp, model);

        var expectedKey = Ms2.Formats.Text.CommonStringIds.Key(UserReportData.SelfProductNotice);
        Assert.That(expectedKey, Is.Not.Null.And.Not.Empty);
        Assert.That(model.Tables.Common(expectedKey), Is.EqualTo(expected));
        Assert.That(bp.OnCallback("onClickReport", new object[] { "U_60", "60", "Villa", "HERO" }), Is.True);
        Assert.That(bpReports, Is.Empty, "own-seller blueprint report does not open report dialog");
        Assert.That(bpNotices, Is.EqualTo(new[] { expectedKey }), "blueprint market emits common key for notice 0x8ae on self-report");

        Assert.That(bp.OnCallback("onClickReport", new object[] { "U_61", "61", "Villa", "Architect" }), Is.True);
        Assert.That(bpReports, Has.Count.EqualTo(1));
        Assert.That(bpNotices, Has.Count.EqualTo(1));

        // No local player (empty PlayerName): ReportProduct (uimeratmarketcommon.cpp:1225) returns early with neither report nor notice.
        merat.PlayerName = () => "";
        bp.PlayerName = () => "";
        Assert.That(merat.OnCallback("onClickReport", new object[] { "U_52", "52", "Coat", "Other" }), Is.True);
        Assert.That(bp.OnCallback("onClickReport", new object[] { "U_62", "62", "Villa", "Other" }), Is.True);
        Assert.That(meratReports, Has.Count.EqualTo(1), "merat market skips report without local player");
        Assert.That(meratNotices, Has.Count.EqualTo(1));
        Assert.That(bpReports, Has.Count.EqualTo(1), "blueprint market skips report without local player");
        Assert.That(bpNotices, Has.Count.EqualTo(1));

        Assert.That(merrs, Is.Empty);
        Assert.That(bperrs, Is.Empty);
    }

    /// <summary>RefreshAfterBuyFailure (@0x140d5f330, meratmarketman.cpp:2693): a failed buy's product is found as
    /// FUN_140d57150 (:1095) finds it (with a bookmark id only in that bookmark; else search, blueprint page, page lists, the
    /// basket (FindBasketProduct @0x140d57f70, :1233), the ads); a ugc product gets state 3 on error 0x6a and is shown again in
    /// both markets, a premium product in the merat market; a shop buy, another ugc error or an unknown key changes nothing.</summary>
    [Test]
    public void AFailedBuyShowsItsProductAgainAndMarksAUgcOn0x6a()
    {
        var h = new MeratHeldProducts();
        var shown = new List<(MeratProduct, bool)>();
        h.BuyFailedRefresh += (p, ugc) => shown.Add((p, ugc));
        static MeratProduct Ugc(long uid) => new() { Kind = 1, Key = new MeratKey(0, uid), Ugc = new MeratUgcProduct { Uid = uid, State = 2 } };
        var basketUgc = Ugc(9001);
        var blueprintUgc = Ugc(9002);
        var ad = new MeratProduct { Kind = 0, Key = new MeratKey(8001, 0), Premium = new MeratPremiumProduct { Id = 8001, JobFlags = 0xfff } };
        Assert.That(h.AddBasketLine(new MeratBasketEntry { Product = basketUgc }), Is.True);
        Assert.That(h.AddAdProduct(ad), Is.True);
        h.Apply(new MeretMarketBrowse { Mode = 0x1c, Page = 1, PerPage = 8, Count = 1, Total = 1, Products = new List<MeratProduct> { blueprintUgc } });
        static MeretMarketBuy Buy(MeratKey k, int shopId = 0, long bookmark = 0) =>
            new() { PremiumId = k.PremiumId, UgcId = k.UgcId, ShopId = shopId, BookmarkId = bookmark };

        h.RefreshAfterBuyFailure(Buy(ad.Key, shopId: 5), 0x9d);
        h.RefreshAfterBuyFailure(Buy(basketUgc.Key), 0x88);
        h.RefreshAfterBuyFailure(Buy(new MeratKey(0, 777)), 0x6a);
        h.RefreshAfterBuyFailure(Buy(basketUgc.Key, bookmark: 42), 0x6a);
        Assert.That(shown, Is.Empty, "a shop buy, another ugc error, an unknown key or a bookmark not held shows nothing");
        Assert.That(basketUgc.Ugc.State, Is.EqualTo(2));
        Assert.That(h.FindProduct(basketUgc.Key), Is.Null, "the click lookup has no basket: the answer's lookup is its own");

        h.RefreshAfterBuyFailure(Buy(basketUgc.Key), 0x6a);
        h.RefreshAfterBuyFailure(Buy(blueprintUgc.Key), 0x6a);
        h.RefreshAfterBuyFailure(Buy(ad.Key), 0x88);
        Assert.That((basketUgc.Ugc.State, blueprintUgc.Ugc.State), Is.EqualTo((3, 3)));
        Assert.That(shown, Is.EqualTo(new[] { (basketUgc, true), (blueprintUgc, true), (ad, false) }));
    }

    /// <summary>OnBlueprintPage (meratmarketman.cpp:2534-2558) fills the manager's m_150 / m_170 whether the blueprint dialog is
    /// open or not, and FindBlueprintProduct (:1132) reads them there: a page past the end (page &gt; 1, no rows) keeps them, a
    /// new page replaces them (AClosedBlueprintMarketSendsNothing: a closed dialog leaves them).</summary>
    [Test]
    public void TheManagerHoldsTheBlueprintPageWithoutTheDialog()
    {
        var h = new MeratHeldProducts();
        static MeratProduct Ugc(long uid) => new() { Kind = 1, Key = new MeratKey(0, uid), Ugc = new MeratUgcProduct { Uid = uid, State = 2 } };
        var a = Ugc(9101);
        var b = Ugc(9102);
        var c = Ugc(9103);
        h.Apply(new MeretMarketBrowse { Mode = 0x1c, Page = 1, PerPage = 8, Count = 2, Total = 2, Products = new List<MeratProduct> { a, b } });
        Assert.That((h.FindBlueprintProduct(a.Key), h.FindBlueprintProduct(b.Key)), Is.EqualTo((a, b)));
        Assert.That(h.FindAnswered(b.Key, 0), Is.SameAs(b), "the buy answer's lookup finds the held page");
        h.Apply(new MeretMarketBrowse { Mode = 0x1c, Page = 2, PerPage = 8, Count = 0, Total = 2 });
        Assert.That(h.FindBlueprintProduct(a.Key), Is.SameAs(a), "a page past the end keeps the held ones");
        h.Apply(new MeretMarketBrowse { Mode = 0x1c, Page = 1, PerPage = 8, Count = 1, Total = 1, Products = new List<MeratProduct> { c } });
        Assert.That((h.FindBlueprintProduct(a.Key), h.FindBlueprintProduct(c.Key)), Is.EqualTo(((MeratProduct)null, c)));
        var d = new BlueprintMarketDialogController { Held = h };
        Assert.That(d.Products, Is.SameAs(h.BlueprintProducts), "the dialog shows the manager's pages");
    }

    /// <summary>CMeratMarketMan::MarkBasketLineBought (@0x140d583d0, meratmarketman.cpp:1281), OnPendingPurchaseResult
    /// (@0x140d58810, :1343-1349) and ClearPendingPurchases (@0x140d595b0, :1457-1477): basket buys (sourceKind 2) mark each
    /// answered basket line bought and drop marked lines in reverse index order when the queue finishes or cancels, notifying
    /// the open market's basket page, while non-basket buys leave the basket untouched.</summary>
    [Test, GameData]
    public void BasketPurchasesMarkAndDropBoughtLinesOnFinishAndCancel()
    {
        var (_, model) = Tables();
        var sentBuys = new List<MeretMarketBuy>();
        var removedIndices = new List<int>();
        MarketBillParam lastBill = null;
        var c = new MeratMarketDialogController
        {
            OpenTab = 6,
            Send = _ => { },
            CloseRegisterDialog = () => { },
            BlueBalance = () => 10_000,
            AccountId = () => 10,
            CharacterId = () => 20,
            OpenMarketBill = p => lastBill = p,
            ItemTab = _ => 0,
            EmptySlotCount = _ => 20,
            Buyer = new MeratBuyer { HasPlayer = () => true, JobGroup = () => 10, Level = () => 30, LevelCap = () => 99, ServerTime = () => 1500 },
        };
        c.Purchases.Send = b => { sentBuys.Add(b); return true; };
        c.Held.BasketAdded += c.OnBasketAdded;
        c.Held.BasketRemoved += (key, idx) => { removedIndices.Add(idx); c.OnBasketRemoved(key, idx); };
        var (host, errs, tick) = Load(c, model);

        static MeratProduct Prem(int id) => new()
        {
            Kind = 0,
            Key = new MeratKey(id, 0),
            Premium = new MeratPremiumProduct { Id = id, Type = 1, ItemId = 11400003, Grade = 1, JobFlags = 0xfff, Currency = 1, Price = 100, SalePrice = 100, Name = "P" + id },
        };

        // Add three items to basket (indices 0, 1, 2).
        var p0 = Prem(8001); var p1 = Prem(8002); var p2 = Prem(8003);
        Assert.That(c.Held.AddBasketLine(new MeratBasketEntry { Product = p0, Currency = 1 }), Is.True);
        Assert.That(c.Held.AddBasketLine(new MeratBasketEntry { Product = p1, Currency = 1 }), Is.True);
        Assert.That(c.Held.AddBasketLine(new MeratBasketEntry { Product = p2, Currency = 1 }), Is.True);
        tick();
        Assert.That(c.Held.Basket, Has.Count.EqualTo(3));

        // 1) Multi-line basket buy of indices 0 and 2 via onClickBuyBasketItemAll:
        //    marks 0 then 2 as answers arrive; on Finish drops 2 then 0 in reverse order, leaving only p1.
        var arr = host.RT.Construct(host.RT.GetClass("Array"), Array.Empty<object>());
        host.Invoke(arr, "push", host.Obj(("index", 0)));
        host.Invoke(arr, "push", host.Obj(("index", 2)));
        Assert.That(c.OnCallback("onClickBuyBasketItemAll", new object[] { arr }), Is.True);
        Assert.That(lastBill, Is.Not.Null);
        Assert.That(lastBill.SourceKind, Is.EqualTo(2));
        lastBill.Buy(lastBill, new Dictionary<int, long>());
        Assert.That(sentBuys, Has.Count.EqualTo(1));
        Assert.That(c.Held.Basket, Has.Count.EqualTo(3), "nothing dropped before answers finish");

        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 0, PremiumId = 8001 } });
        Assert.That(sentBuys, Has.Count.EqualTo(2), "second queued row sent after first answers");
        Assert.That(c.Held.Basket, Has.Count.EqualTo(3), "lines stay until ClearPendingPurchases runs");

        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 1, PremiumId = 8003 } });
        Assert.That(removedIndices, Is.EqualTo(new[] { 2, 0 }), "bought basket lines removed in reverse index order");
        Assert.That(c.Held.Basket.Select(b => b.Product.Key.PremiumId).ToArray(), Is.EqualTo(new[] { 8002 }), "unbought middle line stays");

        // 2) Cancel after partial answer: add p3 (now basket = [p1 (idx 0), p3 (idx 1)]), buy both, answer first, then Cancel.
        var p3 = Prem(8004);
        c.Held.AddBasketLine(new MeratBasketEntry { Product = p3, Currency = 1 });
        removedIndices.Clear();
        sentBuys.Clear();
        var arr2 = host.RT.Construct(host.RT.GetClass("Array"), Array.Empty<object>());
        host.Invoke(arr2, "push", host.Obj(("index", 0)));
        host.Invoke(arr2, "push", host.Obj(("index", 1)));
        Assert.That(c.OnCallback("onClickBuyBasketItemAll", new object[] { arr2 }), Is.True);
        lastBill.Buy(lastBill, new Dictionary<int, long>());
        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 0, PremiumId = 8002 } });
        c.Purchases.Cancel();
        Assert.That(removedIndices, Is.EqualTo(new[] { 0 }), "answered line 0 dropped on cancel while unanswered line 1 remains");
        Assert.That(c.Held.Basket.Select(b => b.Product.Key.PremiumId).ToArray(), Is.EqualTo(new[] { 8004 }));

        // 3) Non-basket buy (sourceKind 1) does not drop remaining basket lines.
        removedIndices.Clear();
        sentBuys.Clear();
        Assert.That(c.OpenBuyBill(new[] { (p3, 0L, 1) }, 1, 1), Is.True);
        lastBill.Buy(lastBill, new Dictionary<int, long>());
        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 0, PremiumId = 8004 } });
        Assert.That(removedIndices, Is.Empty, "non-basket buy never drops basket lines");
        Assert.That(c.Held.Basket, Has.Count.EqualTo(1));

        // 4) Single-item basket buy via onClickBuyBasketItem drops the bought line.
        Assert.That(c.OnCallback("onClickBuyBasketItem", new object[] { host.Obj(("index", 0)) }), Is.True);
        lastBill.Buy(lastBill, new Dictionary<int, long>());
        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 0, PremiumId = 8004 } });
        Assert.That(removedIndices, Is.EqualTo(new[] { 0 }), "single-item basket buy drops index 0");
        Assert.That(c.Held.Basket, Is.Empty);

        // 5) Duplicate product keys in basket: buying index 1 drops only index 1 and keeps copy at index 0.
        removedIndices.Clear();
        c.Held.AddBasketLine(new MeratBasketEntry { Product = p0, Currency = 1 });
        c.Held.AddBasketLine(new MeratBasketEntry { Product = p0, Currency = 1 });
        Assert.That(c.Held.Basket, Has.Count.EqualTo(2));
        Assert.That(c.OnCallback("onClickBuyBasketItem", new object[] { host.Obj(("index", 1)) }), Is.True);
        lastBill.Buy(lastBill, new Dictionary<int, long>());
        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 0, PremiumId = 8001 } });
        Assert.That(removedIndices, Is.EqualTo(new[] { 1 }), "duplicate-key buy drops exact index 1");
        Assert.That(c.Held.Basket.Select(b => b.Product.Key.PremiumId).ToArray(), Is.EqualTo(new[] { 8001 }), "first duplicate copy remains");

        // 6) Post-manual-remove index shift: removing index 0 shifts p1 to index 0; buying shifted index 0 drops it cleanly.
        removedIndices.Clear();
        c.Held.AddBasketLine(new MeratBasketEntry { Product = p1, Currency = 1 });
        Assert.That(c.Held.RemoveBasketLine(0), Is.True);
        Assert.That(removedIndices, Is.EqualTo(new[] { 0 }));
        removedIndices.Clear();
        Assert.That(c.OnCallback("onClickBuyBasketItem", new object[] { host.Obj(("index", 0)) }), Is.True);
        lastBill.Buy(lastBill, new Dictionary<int, long>());
        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 0, PremiumId = 8002 } });
        Assert.That(removedIndices, Is.EqualTo(new[] { 0 }), "shifted basket item dropped cleanly");
        Assert.That(c.Held.Basket, Is.Empty);

        // 7) Closing market mid-buy (MarketClosed) clears answered basket line while keeping unanswered line.
        removedIndices.Clear();
        c.Held.AddBasketLine(new MeratBasketEntry { Product = p0, Currency = 1 });
        c.Held.AddBasketLine(new MeratBasketEntry { Product = p1, Currency = 1 });
        var arr3 = host.RT.Construct(host.RT.GetClass("Array"), Array.Empty<object>());
        host.Invoke(arr3, "push", host.Obj(("index", 0)));
        host.Invoke(arr3, "push", host.Obj(("index", 1)));
        Assert.That(c.OnCallback("onClickBuyBasketItemAll", new object[] { arr3 }), Is.True);
        lastBill.Buy(lastBill, new Dictionary<int, long>());
        c.Purchases.OnAnswer(new MeretMarketPacket { Mode = 0x1e, Buy = new MeretMarketBuy { Index = 0, PremiumId = 8001 } });
        c.Purchases.MarketClosed();
        Assert.That(removedIndices, Is.EqualTo(new[] { 0 }), "MarketClosed drops answered line 0 and keeps unanswered line 1");
        Assert.That(c.Held.Basket.Select(b => b.Product.Key.PremiumId).ToArray(), Is.EqualTo(new[] { 8002 }));
        Assert.That(errs, Is.Empty);
    }
}
