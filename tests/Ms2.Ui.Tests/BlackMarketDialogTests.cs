using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIBlackMarketDialog and its item pages (BlackMarketDialogController): the buy, cancel and register gates and
/// their sends, run on the movie uiblackmarketdialog (needs MS2_DATA). Texts are ids, so no language's strings.</summary>
[NonParallelizable]
[DataFixture]
public class BlackMarketDialogTests
{
    [Test]
    public void TheHelpersAreTheClients()
    {
        Assert.That(BlackMarketDialogController.SortCode("level", true), Is.EqualTo(0xb));
        Assert.That(BlackMarketDialogController.SortCode("price", false), Is.EqualTo(0x16));
        Assert.That(BlackMarketDialogController.SortCode("x", true), Is.EqualTo(0));
        Assert.That(BlackMarketDialogController.JobMask(30, false), Is.EqualTo(8));
        Assert.That(BlackMarketDialogController.JobMask(200, false), Is.EqualTo(0xfff));
        Assert.That(BlackMarketDialogController.MinorCategory(30000), Is.EqualTo(99999));
        Assert.That(BlackMarketDialogController.MinorCategory(1200), Is.EqualTo(1299));
        Assert.That(BlackMarketDialogController.MinorCategory(1205), Is.EqualTo(1205));
        Assert.That(BlackMarketDialogController.OptionKey(1, true, 7), Is.EqualTo(11007));
        Assert.That(BlackMarketDialogController.OptionKey(2, false, 123), Is.EqualTo(20123));
        Assert.That(BlackMarketDialogController.ParseInt64(" -12x"), Is.EqualTo(-12));
        Assert.That(BlackMarketDialogController.ParseInt64("abc"), Is.EqualTo(0));
        Assert.That(BlackMarketDialogController.StateName(4), Is.EqualTo("soldout"));
    }

    // ---- the movie ----

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static ItemDataTable items { get => itemsBySet.Value; set => itemsBySet.Value = value; }
    static readonly PerDataSet<ItemDataTable> itemsBySet = new();

    sealed class Rig
    {
        public readonly BlackMarketBook Book = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Shown = new();
        public BlackMarketDialogController C;
        public UiHost H;
        public long Mesos = 1_000_000;
        public ItemData Data;

        public readonly MesoMarketBook Meso;

        public Rig(bool meso = false, Func<int, bool> features = null, Func<string, string> commonKey = null,
            Action<BlackMarketBook> book = null)
        {
            if (packs == null)
            {
                var d = DataSets.Dir();
                packs = TestData.Packs(d);
                src = TestData.Movies(packs);
                tables = GameTables.Shared(packs, "en");
                items = new ItemDataTable(packs);
            }
            for (int id = 20000001; id < 20000500 && Data == null; id++)
                if (items.Get(id) is { SlotMax: > 1 } sd) Data = sd;
            if (Data == null) Assert.Ignore("no stackable item found");
            Book.Send = Sent.Add;
            Book.Common = id => $"#{id:x}";
            Book.CommonKey = commonKey ?? (k => "$" + k);
            Book.ItemName = id => $"item{id}";
            Book.ItemData = items;
            Book.Mesos = () => Mesos;
            book?.Invoke(Book);
            if (meso)
            {
                Meso = new MesoMarketBook
                {
                    Send = Sent.Add, CommonKey = k => "$" + k, Common = id => $"#{id:x}", Mesos = () => Mesos,
                    BasePrice = () => tables.MesoMarketBasePrice, ServerTime = () => 50,
                };
                Meso.Box += t => Shown.Add("meso box " + t);
            }
            C = new BlackMarketDialogController(Book)
            {
                MesoBook = Meso,
                ShowBox = Boxes.Add, ShowText = t => Shown.Add("box " + t), Notice = t => Shown.Add("notice " + t),
                ShowTerms = (bit, title, text, cb) => { Boxes.Add(new MessageBoxData(0) { Msg = "terms", Callback = cb }); return Boxes[^1]; },
                AgreeTerms = _ => { }, ServerTime = () => 50, OwnAccountId = () => 77,
                Table = tables.BlackMarket,   // the categories the client has loaded before initData (blackmarkettable.xml)
            };
            if (features != null) { C.FeatureEnabled = features; C.Language = () => 2; }
            Book.Dialog = () => C;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            H = new UiHost(p, C, new UiModel(tables));
            Assert.That(H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
            foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
            Assert.That(rt.Errors, Is.Empty, "the dialog's init logs no AS3 error");
        }

        public BlackMarketProduct Product(long id, int count = 1, long seller = 5, long expire = 100) => new()
        {
            Id = id, Count = count, UnitPrice = 1000, ListedTime = 10, ExpireTime = expire, ItemId = Data.Id,
            SellerAccountId = seller,
            Item = new EquipItem { Id = Data.Id, Uid = id * 10, Rarity = 1, Amount = count },
        };

        public void Search(params BlackMarketProduct[] ps)
        {
            Book.OnBlackMarket(new BlackMarketMessage.SearchResult(ps));
            C.OnCallback("onChangeTab", new object[] { 0 });
        }

        /// <summary>The meso limits: tax 10%, range 20%, market price 500, own limit 3, 2 a day, 4 a month, 2 sale days, 50
        /// a page, the price 100..1000.</summary>
        public void MesoLimits() =>
            Meso.OnMesoMarket(new MesoMarketMessage.Limits(new MesoMarketLimits(0.1f, 0.2f, 500, 3, 2, 4, 2, 50, 100, 1000)));

        public object MesoPage(string name) => H.Child(name);
        public object MesoChild(string page, string name) => H.Child(name, H.Child(page));

        public void Click(object button) =>
            H.Invoke(button, "dispatchEvent", H.RT.Construct(H.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));

        public int ListLength(string page) => Rt.ToInt32(H.Get(H.Get(MesoChild(page, "m_itemList"), "dataProvider"), "length"));

        public void Answer(int index, int result) => Boxes[index].Callback(result, Boxes[index]);
        public IEnumerable<BlackMarketBuyRequest> Buys => Sent.OfType<BlackMarketBuyRequest>();
    }

    /// <summary>UIObject::vfunc_47 (uiblackmarketdialog.cpp:218, :148): the load takes the own pc's move and skill channels, the
    /// close gives them back.</summary>
    [GameData]
    [Test]
    public void TheDialogHoldsTheOwnPcUntilItCloses()
    {
        Assert.That(KeyInput.Shared.MoveHeld, Is.False);
        var r = new Rig();
        Assert.That((r.C.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((true, true, true)));
        r.C.Close();
        Assert.That((r.C.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false, false)));
    }

    [GameData]
    [Test]
    public void AShiftClickLinksTheCurrentPagesProductOrTheBagItem()
    {
        // vfunc_45 OnSlotShiftClick (uiblackmarketdialog.cpp:352): "MarketSN" links the current page's product (vfunc_6) by
        // its number, "ItemGUID" the bag item of the uid; nothing for an unknown number or uid, on a meso page or without a
        // current page; nothing is sent
        var r = new Rig();
        var refs = new List<(long Sn, Item Item)>();
        var linked = new List<Item>();
        r.C.LinkItemRef = (sn, it) => refs.Add((sn, it));
        r.C.LinkItem = linked.Add;
        var bag = Item.Create(items, r.Data.Id, 1);
        bag.Uid = 500;
        r.Book.FindItem = uid => uid == 500 ? bag : null;
        r.Book.OnBlackMarket(new BlackMarketMessage.SearchResult(new[] { r.Product(1) }));
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnList(new[] { r.Product(4, seller: 77) }));
        object[] Sn(string sn) => new object[] { "MarketSN", sn };
        r.C.OnCallback("onChangeTab", new object[] { 0 });
        Assert.That(r.C.GetUserData("OnSlotShiftClick", Sn("1")), Is.Null, "no answer");
        r.C.GetUserData("OnSlotShiftClick", Sn("4"));                // an own product, not on the search page
        r.C.GetUserData("OnSlotShiftClick", Sn("9"));
        Assert.That(refs.Select(x => x.Sn), Is.EqualTo(new[] { 1L }));
        Assert.That(refs[0].Item, Is.SameAs(r.Book.FindSearchProduct(1).Item));

        r.C.OnCallback("onChangeTab", new object[] { 1 });
        r.C.GetUserData("OnSlotShiftClick", Sn("1"));                // a search product, not on the register page
        r.C.GetUserData("OnSlotShiftClick", Sn("4"));
        Assert.That(refs.Select(x => x.Sn), Is.EqualTo(new[] { 1L, 4L }));
        r.C.GetUserData("OnSlotShiftClick", new object[] { "ItemGUID", "500" });
        r.C.GetUserData("OnSlotShiftClick", new object[] { "ItemGUID", "501" });
        Assert.That(linked, Is.EqualTo(new[] { bag }));

        r.C.OnCallback("onChangeTab", new object[] { 2 });            // a meso page: BlackMarketPage::vfunc_6 has none
        r.C.GetUserData("OnSlotShiftClick", Sn("1"));
        r.C.GetUserData("OnSlotShiftClick", new object[] { "ItemGUID", "500" });
        Assert.That(refs, Has.Count.EqualTo(2));
        Assert.That(linked, Has.Count.EqualTo(2), "the bag arm needs no page product");
        Assert.That(r.Sent, Is.Empty);

        r.C.Close();                                                    // no current page: vfunc_45 returns at once
        Assert.That(r.C.CurrentPage, Is.EqualTo(-1));
        r.C.GetUserData("OnSlotShiftClick", Sn("1"));
        r.C.GetUserData("OnSlotShiftClick", new object[] { "ItemGUID", "500" });
        Assert.That(refs, Has.Count.EqualTo(2));
        Assert.That(linked, Has.Count.EqualTo(2));
    }

    [GameData]
    [Test]
    public void ARightClickWithThePreviewHudOffClearsTheRegisterSlotAndOnOpensThePreview()
    {
        // vfunc_45 OnRightClick (uiblackmarketdialog.cpp:326-349): the preview HUD off → clearRegisterPageSlot (the
        // register page's clearSlot, which ends with OnClearSlot); on → OpenPreview(item, 0) of the bag item of that uid
        // ("ItemGUID") or of the current page's product of that number ("MarketSN"), no clear; an id that finds nothing
        // opens nothing; no current page → nothing
        var r = new Rig();
        bool hud = false;
        var previews = new List<Item>();
        r.C.PreviewHudOn = () => hud;
        r.C.OpenPreview = previews.Add;
        var bagItem = Item.Create(items, r.Data.Id, 1);
        r.Book.FindItem = uid => uid == 500 ? bagItem : null;
        r.Search(r.Product(4));
        var product = r.Book.FindSearchProduct(4);
        Assert.That(product?.Item, Is.Not.Null, "the search page's product 4");
        int Clears() => r.H.Calls.Count(c => c == "OnClearSlot");
        int before = Clears();
        Assert.That(r.C.GetUserData("OnRightClick", new object[] { "MarketSN", "4" }), Is.Null, "no answer");
        Assert.That(Clears(), Is.EqualTo(before + 1));
        Assert.That(previews, Is.Empty, "the preview HUD off: no preview");
        hud = true;
        r.C.GetUserData("OnRightClick", new object[] { "ItemGUID", "500" });
        r.C.GetUserData("OnRightClick", new object[] { "MarketSN", "4" });
        r.C.GetUserData("OnRightClick", new object[] { "ItemGUID", "501" });
        r.C.GetUserData("OnRightClick", new object[] { "MarketSN", "9" });
        r.C.GetUserData("OnRightClick", new object[] { "Other", "4" });
        Assert.That(previews, Is.EqualTo(new[] { bagItem, product.Item }), "the bag item, then the product; unknown ids open nothing");
        Assert.That(Clears(), Is.EqualTo(before + 1), "the preview HUD on: no clear");
        r.C.OnCallback("onChangeTab", new object[] { 2 });             // a meso page has no product lookup
        r.C.GetUserData("OnRightClick", new object[] { "MarketSN", "4" });
        Assert.That(previews, Has.Count.EqualTo(2), "a meso page: no product preview");
        hud = false;
        r.C.Close();
        r.C.GetUserData("OnRightClick", new object[] { "MarketSN", "4" });
        Assert.That(Clears(), Is.EqualTo(before + 1), "no current page");
        Assert.That(r.Sent.OfType<BlackMarketBuyRequest>(), Is.Empty);
    }

    [GameData]
    [Test]
    public void AShiftClickOnASearchRowGoesThroughTheMovie()
    {
        // BlackMarketItemRenderer.onClick: with the click's shiftKey, getUserData("OnSlotShiftClick", "MarketSN", marketSN)
        var r = new Rig();
        var refs = new List<long>();
        r.C.LinkItemRef = (sn, _) => refs.Add(sn);
        long ms = 10_000;
        r.C.Milliseconds = () => ms;
        r.C.Model.HasLocalPlayer = true;                               // FUN_140f14ce0 fills a row only with a player
        r.Search(r.Product(1));
        ms += 1000;                                                    // past the search page's one-second gate
        r.C.OnCallback("onChangePage", new object[] { 0, 7, new AsObject() });   // the search page asks for its rows
        var h = r.H; var p = h.Player;
        for (int i = 0; i < 4; i++) p.Tick();
        var list = h.Child("m_itemList", h.Child("m_searchPage"));
        var row = h.Invoke(list, "getRendererAt", 0) as AsDisplayObject;
        Assert.That(row, Is.Not.Null, "the search list's first row");
        var data = h.Get(row, "data");
        Assert.That(Rt.ToString(h.Get(data, "marketSN")), Is.EqualTo("1"), "the row's data");
        double now = 1000;
        p.Clock = () => now;
        var (x, y) = row.LocalToGlobal(4, 4);
        p.MouseMove(x, y);
        p.MouseButton(true, Player.LeftButton);
        p.MouseButton(false, Player.LeftButton);
        Assert.That(refs, Is.Empty, "a click without Shift");
        now += Player.DoubleClickMs + 1;
        p.Key(16, 0, true, shift: true);
        p.MouseButton(true, Player.LeftButton);
        p.MouseButton(false, Player.LeftButton);
        p.Key(16, 0, false);
        Assert.That(refs, Is.EqualTo(new[] { 1L }), "shift + click: " + string.Join("; ", h.Calls.Where(c => c.StartsWith("getUserData"))) + " | " + string.Join("; ", p.RT.Errors));
        Assert.That(r.Sent.OfType<BlackMarketBuyRequest>(), Is.Empty);
    }

    [GameData]
    [Test]
    public void ABuyIsSentOnceAndTheDialogStaysLockedUntilTheAnswer()
    {
        var r = new Rig();
        r.Search(r.Product(1));
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "one listed: the confirm at once");
        r.Answer(0, 0);
        Assert.That(r.Buys.Select(b => (b.Id, b.Count)), Is.EqualTo(new[] { (1L, 1) }));
        Assert.That(r.C.Locked, Is.True, "BuyProduct locks the root");
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });            // the double click's second
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "locked: a second click on Buy shows no confirm");
        Assert.That(r.Buys.Count(), Is.EqualTo(1));
        r.C.ReplyReceived(5);
        Assert.That(r.C.Locked, Is.False, "the answer of mode 5 unlocks");
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });
        Assert.That(r.Boxes, Has.Count.EqualTo(2), "unlocked: Buy takes clicks again");
        Assert.That(r.Book.SearchProducts[0].Item.Count, Is.EqualTo(1u), "nothing local changes before the answer");
    }

    [GameData]
    [Test]
    public void RejectedBuysSendNothing()
    {
        var r = new Rig();
        r.Search(r.Product(1), r.Product(2, seller: 77), r.Product(3, expire: 10));
        r.C.OnCallback("OnClickBuy", new object[] { "2", "sale" });           // own product
        r.C.OnCallback("OnClickBuy", new object[] { "3", "sale" });           // expired
        r.C.OnCallback("OnClickBuy", new object[] { "9", "sale" });           // unknown
        r.Mesos = 999;
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });           // a unit costs 1000
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Shown, Has.Some.EqualTo("notice #34"));
        r.Mesos = 1000;
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });
        r.Mesos = 999;                                                         // spent before the yes: BuyProduct's re-check
        r.Answer(0, 0);
        r.Mesos = 1000;
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });
        r.Answer(1, 1);                                                        // no
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.Locked, Is.False, "a rejected buy does not lock");
        r.Book.ActionBlocked = _ => true;
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });
        Assert.That(r.Boxes, Has.Count.EqualTo(2), "a blocked action shows no box");
    }

    [GameData]
    [Test]
    public void ATradeLimitedProductsBuyConfirmNamesItsTradeCount()
    {
        // FUN_140f10d90 (uiblackmarketpage.cpp:1077-1085): an item with a trade count left and no bind (FUN_140633a90) asks
        // with s_msg_blackmarket_ask_buy_limit_tradecount (the price, the count, the count after this trade, the default
        // text); any other item with 0x947 (the price, the default text)
        var r = new Rig(commonKey: k => k == "s_msg_blackmarket_ask_buy_limit_tradecount" ? "tc {1} {2} {3}" : "$" + k);
        BlackMarketProduct With(long id, int rule, int count, bool bound = false)
        {
            var p = r.Product(id);
            p.Item.Transfer.Rule = rule; p.Item.Transfer.Count = count; p.Item.Transfer.HasBinding = bound;
            return p;
        }
        r.Search(With(1, 0x10, 3), With(2, 0x10, 3, bound: true), With(3, 0x10, 0), With(4, 4, 3), With(5, 0x18, 1));
        for (int i = 0; i < 5; i++)
        {
            r.C.OnCallback("OnClickBuy", new object[] { (i + 1).ToString(), "sale" });
            r.Answer(i, 1);                                                    // no
        }
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[]
        {
            "tc 3 2 $s_msg_blackmarket_ask_buy_text_default", "#947", "#947", "#947", "tc 1 0 $s_msg_blackmarket_ask_buy_text_default",
        }));
        Assert.That(r.Sent, Is.Empty, "a no sends nothing");
        Assert.That(r.C.Locked, Is.False);
    }

    /// <summary>The whole item list: every item whose transfer type gives the count rule (ComputeRule 0x10: types 3 and 5,
    /// as the item table reads it for the data set) can reach the trade-count buy text, and that text and the plain one
    /// exist with their arguments on each data set.</summary>
    [GameData]
    [Test]
    public void EveryTradeCountItemHasTheTradeCountBuyText()
    {
        var d = DataSets.Dir();
        var p = TestData.Packs(d);
        var t = GameTables.Shared(p, "en");
        var table = new ItemDataTable(p);
        var ids = new List<int>(Ms2.Formats.World.PerItemFiles.Index(p).Keys);   // the per-item files (GMS2)
        foreach (var name in p.List("Xml"))                                     // else the itemdata files' item rows (KMS)
        {
            string n = name.Replace('\\', '/');
            if (!n.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase) || !n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            var doc = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(p.Read("Xml", n)));
            foreach (var e in doc.Root?.Elements("item") ?? [])
                if (int.TryParse((string)e.Attribute("id"), out int id)) ids.Add(id);
        }
        int all = 0, counted = 0;
        foreach (int id in ids)
        {
            if (table.Get(id) is not { } item) continue;
            all++;
            if ((ItemTradeRules.ComputeRule(item.TransferType) & 0x10) != 0) counted++;   // types 3 and 5
        }
        string text = t.Common("s_msg_blackmarket_ask_buy_limit_tradecount") ?? "", plain = t.Common(0x947);
        TestContext.Progress.WriteLine($"{d}: items {all}, with the trade count rule {counted}; " +
            $"trade-count text '{text}', 0x947 '{plain}'");
        Assert.That(counted, Is.GreaterThan(0), "trade-count items exist");
        Assert.That(text, Does.Contain("{0}").And.Contain("{1}").And.Contain("{2}"), "the price and both counts");
        Assert.That(plain, Does.Contain("{0}"));
        Assert.That(t.Common("s_msg_blackmarket_ask_buy_text_default"), Is.Not.Empty);
    }

    [GameData]
    [Test]
    public void ACountBoxBuysTheCountOfItsTag()
    {
        var r = new Rig();
        r.Search(r.Product(1, count: 5));
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });
        Assert.That(r.Boxes.Single().ArgLong(0, 0), Is.EqualTo(1L));
        r.Boxes[0].ClickedTag = "0,3";
        r.Answer(0, 0);
        r.Answer(1, 0);
        Assert.That(r.Buys.Select(b => (b.Id, b.Count)), Is.EqualTo(new[] { (1L, 3) }));
    }

    [GameData]
    [Test]
    public void AnErrorAnswerUnlocksThroughItsType()
    {
        // vfunc_79 @0x1418cf920 takes the error's type (mode 0) as the action the pages wait for.
        var r = new Rig();
        r.Search(r.Product(1));
        r.C.OnCallback("OnClickBuy", new object[] { "1", "sale" });
        r.Answer(0, 0);
        Assert.That(r.C.Locked, Is.True);
        r.Book.OnBlackMarket(new BlackMarketMessage.Error(3, 5, 0, 0, 0));
        Assert.That(r.C.Locked, Is.True, "an error of the cancel's type does not answer the buy");
        r.Book.OnBlackMarket(new BlackMarketMessage.Error(5, 5, 0, 0, 0));
        Assert.That(r.C.Locked, Is.False, "an error of type 5 answers the buy");
        Assert.That(r.Book.SearchProducts[0].Item.Count, Is.EqualTo(1u), "an error changes nothing local");

        r.Book.OnBlackMarket(new BlackMarketMessage.OwnList(new[] { r.Product(4, seller: 77) }));
        r.C.OnCallback("onChangeTab", new object[] { 1 });
        r.C.OnCallback("OnClickCancelSell", new object[] { "4" });
        r.Answer(r.Boxes.Count - 1, 0);
        Assert.That(r.C.Locked, Is.True);
        r.Book.OnBlackMarket(new BlackMarketMessage.Error(3, 5, 0, 0, 0));
        Assert.That(r.C.Locked, Is.False, "an error of type 3 answers the cancel");
        Assert.That(r.Book.OwnProducts, Has.Count.EqualTo(1), "an error removes nothing");
    }

    [GameData]
    [Test]
    public void CancelSendsOnlyOnYes()
    {
        var r = new Rig();
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnList(new[] { r.Product(4, seller: 77) }));
        r.C.OnCallback("onChangeTab", new object[] { 1 });
        r.C.OnCallback("OnClickCancelSell", new object[] { "4" });
        r.Answer(0, 1);
        Assert.That(r.Sent, Is.Empty);
        r.C.OnCallback("OnClickCancelSell", new object[] { "4" });
        r.Answer(1, 0);
        Assert.That(r.Sent.OfType<BlackMarketCancelRequest>().Select(p => p.Id), Is.EqualTo(new[] { 4L }));
        Assert.That(r.Book.OwnProducts, Has.Count.EqualTo(1), "removed only on the answer");
        Assert.That(r.C.Locked, Is.True);
        r.C.ReplyReceived(3);
        Assert.That(r.C.Locked, Is.False);
    }

    [GameData]
    [Test]
    public void RegisterSendsAfterTheTermsYesOnly()
    {
        var r = new Rig();
        var item = Item.Create(items, r.Data.Id, 1);
        item.Uid = 500;
        item.Count = 4;
        r.Book.FindItem = uid => uid == 500 ? item : null;
        r.C.OnCallback("onChangeTab", new object[] { 1 });
        r.C.OnCallback("OnClickRegister", new object[] { "501", "100", 1 });   // no item
        r.C.OnCallback("OnClickRegister", new object[] { "500", "100", 5 });   // lacks count
        r.C.OnCallback("OnClickRegister", new object[] { "500", "1", 1 });     // below the min price
        Assert.That(r.Shown.Take(2), Is.EqualTo(new[] { "box #935", "box #931" }));
        Assert.That(r.Shown[2], Does.StartWith("box #930"), "below the min price");
        Assert.That(r.Boxes, Is.Empty);
        r.C.OnCallback("OnClickRegister", new object[] { "500", "100", 2 });
        r.Answer(0, 1);
        Assert.That(r.Sent, Is.Empty, "no on the terms");
        r.C.OnCallback("OnClickRegister", new object[] { "500", "100", 2 });
        r.Answer(1, 0);
        Assert.That(r.Sent.OfType<BlackMarketRegisterRequest>().Select(p => (p.ItemUid, p.Price, p.Count)),
            Is.EqualTo(new[] { (500L, 100L, 2) }));
        Assert.That(item.Count, Is.EqualTo(4u), "nothing local changes before the answer");
    }

    /// <summary>FUN_140f13a10 (@0x140f13a10): with a fee discount the terms yes shows box 0x949 with the event's begin and end dates
    /// (FUN_14083bab0 with "/") and FormatPercent(rate, true); its close sends the register.</summary>
    [GameData]
    [Test]
    public void TheFeeDiscountNoticeShowsTheEventDatesAndPercent()
    {
        var r = new Rig();
        var item = Item.Create(items, r.Data.Id, 1);
        item.Uid = 500;
        item.Count = 4;
        r.Book.FindItem = uid => uid == 500 ? item : null;
        r.Book.Common = id => id == 0x949 ? "{0}~{1} {2}" : $"#{id:x}";
        r.Book.CommonKey = k => k == "s_common_percent" ? "{0}%" : "$" + k;
        r.C.Language = () => 0;
        long begin = 1_700_000_000, end = 1_700_864_000;
        r.Book.FeeDiscountRate = () => 250;
        r.Book.FeeDiscountBegin = () => begin;
        r.Book.FeeDiscountEnd = () => end;
        r.C.OnCallback("onChangeTab", new object[] { 1 });
        r.C.OnCallback("OnClickRegister", new object[] { "500", "100", 2 });
        r.Answer(0, 0);
        Assert.That(r.Sent, Is.Empty, "the notice comes before the send");
        static string Day(long t) { var d = Ms2.Net.MsTime.LocalTm(t); return $"{d.Year:D4}/{d.Month:D2}/{d.Day:D2}"; }
        Assert.That(r.Boxes[1].Msg, Is.EqualTo($"{Day(begin)}~{Day(end)} 2.50%"));
        r.Answer(1, 0);
        Assert.That(r.Sent.OfType<BlackMarketRegisterRequest>(), Has.Exactly(1).Items, "the notice's close sends");
        r.Boxes.Clear();
        r.Book.FeeDiscountRate = () => 300;
        r.C.OnCallback("OnClickRegister", new object[] { "500", "100", 2 });
        r.Answer(0, 0);
        Assert.That(r.Boxes[1].Msg.EndsWith(" 3%"), Is.True, "a whole percent has no fraction");
    }

    /// <summary>OnClickRegister (uiblackmarketpage.cpp:1597-1606): the terms text 0x9d9 takes the sale days, the deposit percent,
    /// the deposit max grouped, FormatPercent of the cost rate, the mail expiry days and CMesoMarketMan's limits (sale days, tax
    /// and range percents, daily register and monthly buy limits), which stay zero before the limits packet.</summary>
    [GameData]
    [Test]
    public void TheTermsTextCarriesTheSaleTermsAndTheMesoLimits()
    {
        foreach (bool limits in new[] { true, false })
        {
            var r = new Rig(meso: limits);
            // distinct values (6 sale days, 2 a day, 4 a month), so a swapped limit argument shows
            if (limits) r.Meso.OnMesoMarket(new MesoMarketMessage.Limits(new MesoMarketLimits(0.1f, 0.2f, 500, 3, 2, 4, 6, 50, 100, 1000)));
            var item = Item.Create(items, r.Data.Id, 1);
            item.Uid = 500;
            item.Count = 4;
            r.Book.FindItem = uid => uid == 500 ? item : null;
            r.Book.Common = id => id switch
            {
                0x9d8 => "title {0}",
                0x9d9 => "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}",
                _ => $"#{id:x}",
            };
            var terms = new List<(int Bit, string Title, string Text)>();
            r.C.ShowTerms = (bit, title, text, cb) =>
            {
                terms.Add((bit, title, text));
                r.Boxes.Add(new MessageBoxData(0) { Msg = "terms", Callback = cb });
                return r.Boxes[^1];
            };
            r.C.OnCallback("onChangeTab", new object[] { 1 });
            r.C.OnCallback("OnClickRegister", new object[] { "500", "100", 2 });
            int mail = tables.MailExpiryDays;
            Assert.That(terms, Has.Count.EqualTo(1));
            Assert.That(terms[0].Bit, Is.EqualTo(6));
            Assert.That(terms[0].Text, Is.EqualTo(limits ? $"7|1|100,000|5|{mail}|6|10|20|2|4" : $"7|1|100,000|5|{mail}|0|0|0|0|0"),
                limits ? "with the limits packet" : "before any limits packet");
            Assert.That(r.Sent, Is.Empty, "the terms box sends nothing");
        }
    }

    /// <summary>FUN_140f14900 (uiblackmarketpage.cpp:1643-1654): the fee notice 0x92a shows the cost rate through FormatPercent
    /// (2.5% as "2.50") and the deposit max grouped, or with feature 0xc5 as its number words.</summary>
    [GameData]
    [Test]
    public void TheFeeNoticeUsesTheClientsPercentAndNumberTexts()
    {
        void Discount(BlackMarketBook b)
        {
            b.FeeDiscountRate = () => 250;
            b.Common = id => id == 0x92a ? "{0}|{1}|{2}|{3}" : $"#{id:x}";
        }
        string Notice(Rig r)
        {
            var page = r.H.Child("m_registerPage");
            var fee = r.H.Child("m_noticeFee", r.H.Child("m_registerControl", page));   // the page's setNoticeFee target
            Assert.That(fee, Is.Not.Null);
            return Rt.ToString(r.H.Get(fee, "text"));
        }
        var off = new Rig(features: _ => false, book: Discount);
        Assert.That(Notice(off), Is.EqualTo("7|2.50|1|100,000"));
        // GetNumberText of 100000 (language 2, groups of three): the pattern key of its nonzero groups, s_number_string_0010.
        var on = new Rig(features: id => id == 0xc5, book: Discount,
            commonKey: k => k == "s_number_string_0010" ? "[{2}m {1}k {0}]" : NumberKey(k));
        Assert.That(Notice(on), Is.EqualTo("7|2.50|1|[0m 100k 0]"));
        Assert.That(off.Sent.Concat(on.Sent), Is.Empty);
    }

    /// <summary>OnClickCancelSell (uiblackmarketpage.cpp:1318-1342): the hidden (5), expired (3) and on-sale texts are each
    /// formatted with the remaining price grouped.</summary>
    [GameData]
    [Test]
    public void TheStopSaleTextsShowTheRemainingPrice()
    {
        var r = new Rig(commonKey: k => k + " {0}");
        var hidden = r.Product(4, count: 3, seller: 77);
        hidden.StateB = 1;
        var expired = r.Product(5, count: 3, seller: 77, expire: 10);
        var onSale = r.Product(6, count: 3, seller: 77);
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnList(new[] { hidden, expired, onSale }));
        r.C.OnCallback("onChangeTab", new object[] { 1 });
        foreach (string id in new[] { "4", "5", "6" }) r.C.OnCallback("OnClickCancelSell", new object[] { id });
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[]
        {
            "s_msg_blackmarket_ask_stopsale_hide 3,000",
            "s_msg_blackmarket_ask_stopsale_expired 3,000",
            "s_msg_blackmarket_ask_stopsale 3,000",
        }));
        Assert.That(r.Sent, Is.Empty, "the confirms send nothing before a yes");
    }

    /// <summary>FUN_140f12d40 (uiblackmarketpage.cpp:1380-1396): a new own product plays the ready sound even when its row data
    /// does not build (no item), and shows the item message 0x943 only with an item.</summary>
    [GameData]
    [Test]
    public void ANewOwnProductPlaysTheReadySoundEvenWithoutItsRow()
    {
        var r = new Rig();
        var sounds = new List<string>();
        var messages = new List<string>();
        r.C.Sound = sounds.Add;
        r.C.ItemMessage = (_, m) => messages.Add(m);
        r.C.OnCallback("onChangeTab", new object[] { 1 });
        var bare = r.Product(4, seller: 77);
        bare.Item = null;
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnAdded(bare));
        Assert.That((sounds.ToArray(), messages.Count), Is.EqualTo((new[] { "BlackMarket_Ready" }, 0)), "no row, no item: the sound only");
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnAdded(r.Product(5, seller: 77)));
        Assert.That((sounds.Count, messages.ToArray()), Is.EqualTo((2, new[] { "#943" })));
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void ASlotDropAsksForItsReferencePriceOnce()
    {
        var r = new Rig();
        var item = Item.Create(items, r.Data.Id, 2);
        item.Uid = 600;
        r.Book.FindItem = uid => uid == 600 ? item : null;
        r.C.SlotItemUid = s => s == "slot" ? 600 : 0;
        r.C.CanRegister = _ => true;
        r.C.OnCallback("onChangeTab", new object[] { 1 });
        var ret = r.H.Obj();
        r.C.OnCallback("OnEnableRegister", new object[] { "slot", ret });
        r.C.OnCallback("OnEnableRegister", new object[] { "slot", r.H.Obj() });
        Assert.That(Rt.ToBoolean(r.H.Get(ret, "success")), Is.True);
        Assert.That(r.Sent.OfType<BlackMarketReferencePriceRequest>().Select(p => (p.ItemId, p.Rarity)),
            Is.EqualTo(new[] { (r.Data.Id, item.Rarity) }), "SelectItem sends mode 8 for a new item only");
        r.C.CanRegister = _ => false;
        r.C.OnCallback("OnClearSlot", Array.Empty<object>());
        r.C.OnCallback("OnEnableRegister", new object[] { "slot", r.H.Obj() });
        Assert.That(r.Sent, Has.Count.EqualTo(1), "a slot the client refuses sends nothing");
    }

    /// <summary>FUN_1418d0fc0 -> FUN_140f13420 (the bag's right click, invenslot.cpp:1016-1029): only on the register page; the movie's
    /// setRegisterItem takes the bag slot's data and the register slot shows the item, then SelectItem asks for the reference price once.</summary>
    [GameData]
    [Test]
    public void ABagRightClickFillsTheRegisterSlotOnlyOnTheRegisterPage()
    {
        var r = new Rig();
        var item = Item.Create(items, r.Data.Id, 2);
        item.Uid = 700;
        var data = r.H.Obj(("itemID", r.Data.Id), ("count", 2));
        void Tab(int index)
        {
            r.H.Set(r.H.Child("m_buttonBar"), "selectedIndex", index);   // INDEX_CHANGE -> onChangeTab -> the page switch
        }
        Tab(0);
        Assert.That(r.C.IsRegisterPageSelected, Is.False);
        r.C.RegisterFromBag(item, data);
        Assert.That(r.Sent, Is.Empty, "the search page: nothing");

        Tab(1);
        Assert.That(r.C.IsRegisterPageSelected, Is.True);
        r.C.RegisterFromBag(item, data);
        r.C.RegisterFromBag(item, data);
        Assert.That(r.Sent.OfType<BlackMarketReferencePriceRequest>().Select(p => (p.ItemId, p.Rarity)),
            Is.EqualTo(new[] { (r.Data.Id, item.Rarity) }), "SelectItem sends mode 8 for a new item only");
        var name = r.H.Invoke(r.H.Child("m_registerPage"), "getName");
        Assert.That(Convert.ToString(r.H.Get(name, "htmlText")), Does.Contain($"item{r.Data.Id}"), "setRegisterItem filled the slot");
        foreach (var e in r.H.RT.Errors) TestContext.WriteLine("  error: " + e);
        Assert.That(r.H.RT.Errors, Is.Empty);

        r.C.Close();
        r.C.RegisterFromBag(item, data);                      // down: vfunc_55
        Assert.That(r.Sent, Has.Count.EqualTo(1));
    }

    // ---- the meso pages (uiblackmarketpagemeso.cpp) ----

    static MesoMarketProduct MesoProduct(long id, long meso, bool own = false, long expires = 2000) =>
        new() { Id = id, Meso = meso, Price = 900, CreateTime = 1, ExpireTime = expires, Own = own };

    [Test]
    [GameData]
    public void TheMesoSearchPageListsTheResultAndBuysOnlyOnYes()
    {
        var r = new Rig(meso: true);
        if (tables.MesoMarketProductUnit.Count == 0) Assert.Ignore("this data has no meso market units");
        Assert.That(r.MesoPage("m_mesoSearchPage"), Is.Not.Null, "the movie has the meso search page");
        r.MesoLimits();
        r.C.OnCallback("onChangeTab", new object[] { 2 });
        Assert.That(r.C.CurrentPage, Is.EqualTo(2));
        long unit = tables.MesoMarketProductUnit[0];
        r.Meso.OnMesoMarket(new MesoMarketMessage.MarketList(new[] { MesoProduct(7, unit), MesoProduct(8, unit, own: true) }));
        Assert.That(r.ListLength("m_mesoSearchPage"), Is.EqualTo(2), "UpdateMarketList filled the list on packet 7");

        r.C.OnCallback("OnClickListItem", new object[] { "8" });           // an own listing: CanBuy's 0xb message, no box
        Assert.That(r.Boxes, Is.Empty);
        r.C.OnCallback("OnClickListItem", new object[] { "7" });
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "the buy yes/no box");
        // uiblackmarketpagemeso.cpp:186 ShowYesNoMessageBox -> type 1 (Yes/No box, not 0x11 itemNotify)
        Assert.That(r.Boxes[0].Type, Is.EqualTo(1), "meso market buy confirm uses type 1 Yes/No box");
        r.Answer(0, 1);
        Assert.That(r.Sent.OfType<MesoMarketBuyRequest>(), Is.Empty, "no on the box sends nothing");
        r.C.OnCallback("OnClickListItem", new object[] { "7" });
        r.Answer(1, 0);
        Assert.That(r.Sent.OfType<MesoMarketBuyRequest>().Select(b => b.Id), Is.EqualTo(new long[] { 7 }));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMesoSearchButtonSendsTheDropdownRange()
    {
        var r = new Rig(meso: true);
        var units = tables.MesoMarketProductUnit;
        if (units.Count == 0) Assert.Ignore("this data has no meso market units");
        r.MesoLimits();
        r.C.OnCallback("onChangeTab", new object[] { 2 });
        var button = r.MesoChild("m_mesoSearchPage", "m_searchButton");
        Assert.That(button, Is.Not.Null);
        r.Click(button);
        var sent = r.Sent.OfType<MesoMarketSearchRequest>().ToList();
        Assert.That(sent, Has.Count.EqualTo(1), "the search sends the begin (first unit) .. end (last unit)");
        Assert.That((sent[0].MinMeso, sent[0].MaxMeso), Is.EqualTo((units[0], units[^1])));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMesoRegisterPageCancelsAnOwnListingOnYes()
    {
        var r = new Rig(meso: true);
        if (tables.MesoMarketProductUnit.Count == 0) Assert.Ignore("this data has no meso market units");
        r.MesoLimits();
        r.C.OnCallback("onChangeTab", new object[] { 3 });
        long unit = tables.MesoMarketProductUnit[0];
        r.Meso.OnMesoMarket(new MesoMarketMessage.OwnList(new (long, MesoMarketProduct)[] { (4, MesoProduct(4, unit, own: true)) }));
        Assert.That(r.ListLength("m_mesoRegisterPage"), Is.EqualTo(1), "UpdateOwnList filled the list on packet 4");
        r.C.OnCallback("OnClickListItem", new object[] { "5" });           // not own: nothing
        Assert.That(r.Boxes, Is.Empty);
        r.C.OnCallback("OnClickListItem", new object[] { "4" });
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        // uiblackmarketpagemeso.cpp:511 ShowYesNoMessageBox -> type 1 (Yes/No box, not 0x11 itemNotify)
        Assert.That(r.Boxes[0].Type, Is.EqualTo(1), "meso market cancel confirm uses type 1 Yes/No box");
        r.Answer(0, 1);
        Assert.That(r.Sent.OfType<MesoMarketCancelRequest>(), Is.Empty);
        r.C.OnCallback("OnClickListItem", new object[] { "4" });
        r.Answer(1, 0);
        Assert.That(r.Sent.OfType<MesoMarketCancelRequest>().Select(c => c.Id), Is.EqualTo(new long[] { 4 }));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMesoRegisterButtonSendsAfterTheTermsYesOnly()
    {
        var r = new Rig(meso: true);
        var units = tables.MesoMarketProductUnit;
        if (units.Count == 0) Assert.Ignore("this data has no meso market units");
        r.Mesos = long.MaxValue / 4;
        r.MesoLimits();
        r.C.OnCallback("onChangeTab", new object[] { 3 });
        var price = r.MesoChild("m_mesoRegisterPage", "m_buyMerat");
        var button = r.MesoChild("m_mesoRegisterPage", "m_register");
        Assert.That(price, Is.Not.Null);
        Assert.That(button, Is.Not.Null);
        r.H.Set(price, "text", "500");                                      // inside MinPrice..MaxPrice (400..600)
        r.Click(button);
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "the terms box");
        r.Answer(0, 1);
        Assert.That(r.Sent.OfType<MesoMarketRegisterRequest>(), Is.Empty);
        r.Click(button);
        r.Answer(1, 0);
        var sent = r.Sent.OfType<MesoMarketRegisterRequest>().ToList();
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Meso, Is.EqualTo(units[0]));
        Assert.That(sent[0].Price, Is.EqualTo(r.Meso.TotalPrice(units[0], 500)));
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test]
    public void FormatPercentIsTheClients()
    {
        Assert.That(BlackMarketDialogController.FormatPercent(500), Is.EqualTo("5"));
        Assert.That(BlackMarketDialogController.FormatPercent(550), Is.EqualTo("5.50"));
        Assert.That(BlackMarketDialogController.FormatPercent(505), Is.EqualTo("5.50"));   // "5.5" parsed: the client drops the 0
        Assert.That(BlackMarketDialogController.FormatPercent(0), Is.EqualTo("0"));
    }

    [Test]
    [GameData]
    public void TotalPriceNumberStringGroupsByTheNumberTableLanguage()
    {
        // The total under the buy box (s_number_string_meso of FUN_141275790): the game reads the region's own string folder
        // (GameOptions.StringLanguage on a fresh pick). With the English templates ("{1},{0}") the digits are grouped by 3,
        // as the GMS2 client (EN, GetDigitGroupSize localepath.cpp:406) groups them, and the groups below the top one keep their
        // zeros: 37035 is "37,035" (the client's "%I64d" groups give "37,35").
        new Rig();
        string folder = Ms2.Formats.Options.GameOptionLocale.StringDirectory(LobbyFeatures.RegionOf(packs));
        var t = GameTables.Shared(packs, folder);
        Func<string, string> key = k => t.Common(k) ?? "";
        if (key("s_number_string_0011") != "{1},{0}") Assert.Ignore("this data's " + folder + " number table is not the English one");
        Assert.That(t.NumberLanguage, Is.EqualTo(NumberText.EnglishLanguage), folder + " folder with the English number table");
        Assert.That(NumberText.NumberString("1234567", key, t.NumberLanguage), Is.EqualTo("1,234,567"));
        Assert.That(NumberText.NumberString("37035", key, t.NumberLanguage), Is.EqualTo("37,035"));
        Assert.That(NumberText.NumberString("1000005", key, t.NumberLanguage), Is.EqualTo("1,000,005"));
        Assert.That(NumberText.NumberString("5000", key, t.NumberLanguage), Is.EqualTo("5K"));
    }

    [Test]
    public void KoreanNumberTableKeepsItsLanguage()
    {
        // The original KMS table words the 4-digit groups (s_number_string_0011 "{1}\uB9CC {0}"): not the English table, so
        // the language (KR, 4-digit groups) stays.
        Func<string, string> en = k => k switch
        {
            "s_number_string_0011" => "{1},{0}",
            "s_number_string_0010" => "{1}K",
            _ => "{0}",
        };
        Func<string, string> kr = k => k switch
        {
            "s_number_string_0011" => "{1}\uB9CC {0}",
            "s_number_string_0010" => "{1}\uB9CC",
            _ => "{0}",
        };
        Assert.That(GameTables.IsEnglishNumberTable(kr, en), Is.False);
        Assert.That(GameTables.IsEnglishNumberTable(en, en), Is.True);
        Assert.That(GameTables.IsEnglishNumberTable(en, _ => null), Is.False, "no English table to compare");
    }

    [Test]
    [GameData]
    public void MesoMarketNumberWordUsesActiveLanguageGrouping()
    {
        // localepath.cpp:406 GetDigitGroupSize (4 digits for KR/JP/CN, 3 for EN/NA) + uihelpers.cpp:447 GetNumberText.
        // 10,000,000 under KR (lang 0) maps to group 1 ("1,000" in s_number_string_0010), not group 2 ("10" in s_number_string_0100).
        var r = new Rig(meso: true);
        if (tables.MesoMarketProductUnit.Count == 0) Assert.Ignore("this data has no meso market units");
        long baseUnit = tables.MesoMarketBasePrice;
        Assert.That(baseUnit, Is.GreaterThanOrEqualTo(1_000_000L));

        string expectedDefault = NumberText.GetNumberText(baseUnit, k => tables.Common(k) ?? "", tables.NumberLanguage);
        string krWord = NumberText.GetNumberText(baseUnit, k => tables.Common(k) ?? "", 0);
        string enWord = NumberText.GetNumberText(baseUnit, k => tables.Common(k) ?? "", 2);
        Assert.That(krWord, Is.Not.EqualTo(enWord), "KR 4-digit and EN 3-digit groupings differ for >= 1,000,000");

        string RowMesoText(Rig rig, long meso)
        {
            rig.Book.CommonKey = k => tables.Common(k) ?? "";
            rig.C.OnCallback("onChangeTab", new object[] { 2 });
            rig.MesoLimits();
            rig.Meso.OnMesoMarket(new MesoMarketMessage.MarketList(new[] { MesoProduct(21, meso) }));
            var list = rig.MesoChild("m_mesoSearchPage", "m_itemList");
            var dp = rig.H.Get(list, "dataProvider");
            var row = rig.H.Invoke(dp, "requestItemAt", 0);
            return Rt.ToString(rig.H.Get(row, "sellMesoText")) ?? "";
        }

        // Default (tables.NumberLanguage): the original KR table groups by 4; an English table (GMS2, or KMS data with the English text) by 3
        Assert.That(RowMesoText(r, baseUnit), Does.Contain(expectedDefault), "listing row sellMesoText uses tables.NumberLanguage grouping");

        // Explicit Language hook KR (0), as the game passes for the "kr" folder, vs EN (2): the KR id groups by 4 only with
        // the KR templates; with the English table it takes the English grouping (else 37035 reads "3,7,035")
        var rKr = new Rig(meso: true);
        rKr.C.Language = () => 0;
        bool englishTable = tables.NumberLanguageFor(0) == NumberText.EnglishLanguage;
        Assert.That(RowMesoText(rKr, baseUnit), Does.Contain(englishTable ? enWord : krWord),
            englishTable ? "KR language id with the English table uses 3-digit grouping" : "KR language uses 4-digit grouping");
        if (englishTable)
        {
            var rKr2 = new Rig(meso: true);
            rKr2.C.Language = () => 0;
            Assert.That(RowMesoText(rKr2, 37035), Does.Contain("37,035"), "the English table keeps the zeros of the 3-digit groups");
            Assert.That(GameTables.NumberLanguageOf(tables, () => 0), Is.EqualTo(NumberText.EnglishLanguage), "the trade dialog's hook path");
        }

        var rEn = new Rig(meso: true);
        rEn.C.Language = () => 2;
        Assert.That(RowMesoText(rEn, baseUnit), Does.Contain(enWord), "EN language uses 3-digit grouping");
    }

    /// <summary>The trade dialog's meso number texts (SetMesoText @0x141b28d10, feature 0xc5, FUN_141275860) take the same
    /// number language as the black market: the game's hook gives the "kr" folder's id 0, and with the English templates the
    /// digits are grouped by 3 (37035 is "37,035", not "3,7,035").</summary>
    [Test]
    [GameData]
    public void TradeMesoTextGroupsByTheNumberTableWithTheKoreanLanguageHook()
    {
        new Rig();
        if (tables.NumberLanguageFor(0) != NumberText.EnglishLanguage) Assert.Ignore("this data's number table is not the English one");
        var book = new TradeBook { Send = _ => { }, Common = id => $"#{id:x}" };
        var c = new TradeDialogController { Book = book, Language = () => 0, OwnedMeso = () => 0 };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1280; p.StageH = 720;
        var m = new UiModel(tables) { HasLocalPlayer = true };
        m.Features.Add(0xc5);
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 6; i++) p.Tick();
        c.SetSideMeso(1, 37035);
        c.SetSideMeso(2, 10_000_000);
        string Text(string name) => Rt.ToString(h.Get(h.Child(name), "htmlText")) ?? "";
        Assert.That(Text("m_myMesoNumberString"), Does.Contain("37,035"), "my side: 3-digit groups with the zeros");
        Assert.That(Text("m_myMesoNumberString"), Does.Not.Contain("3,7,035"));
        Assert.That(Text("m_targetMesoNumberString"), Does.Contain(NumberText.GetNumberText(10_000_000, k => tables.Common(k) ?? "", NumberText.EnglishLanguage)),
            "the partner's side: the English word for 10,000,000");
    }

    [Test]
    [GameData]
    public void AdventureProtectNonVerifiedStateBlocksMesoMarketBuyBeforeConfirmBox()
    {
        // scenestategame.cpp:5371 (KMS 0x131) -> uiblackmarketpagemeso.cpp:180 (feature 0x111 && state != 7 -> 0xd56, nothing sent)
        var r = new Rig(meso: true);
        if (tables.MesoMarketProductUnit.Count == 0) Assert.Ignore("this data has no meso market units");
        byte decodedState = AdventureProtectPacket.Read(new Maple2.PacketLib.Tools.ByteReader(new byte[] { 0 })).State;
        r.C.FeatureEnabled = id => id == 0x111;
        r.C.AccountState = () => decodedState;
        r.MesoLimits();
        r.C.OnCallback("onChangeTab", new object[] { 2 });
        long unit = tables.MesoMarketProductUnit[0];
        r.Meso.OnMesoMarket(new MesoMarketMessage.MarketList(new[] { MesoProduct(9, unit) }));

        r.C.OnCallback("OnClickListItem", new object[] { "9" });
        Assert.That(r.Boxes, Is.Empty, "unverified account state must not open the buy confirm box");
        Assert.That(r.Shown, Has.Member("box #d56"), "shows common 0xd56 adventure protect refusal");
        Assert.That(r.Sent.OfType<MesoMarketBuyRequest>(), Is.Empty, "refusal sends nothing");

        // Verified state (7) proceeds to the confirm box
        decodedState = AdventureProtectPacket.Read(new Maple2.PacketLib.Tools.ByteReader(new byte[] { AdventureProtectPacket.VerifiedState })).State;
        r.C.OnCallback("OnClickListItem", new object[] { "9" });
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "verified state 7 opens the Yes/No buy confirm box");
    }

    sealed class RecordingTooltips : ITooltipMovie
    {
        public readonly List<(string Method, int Id, object Data)> Calls = new();
        public readonly HashSet<int> Open = new();
        public void Call(string method, object[] args)
        {
            int id = args.Length > 0 ? (int)Rt.ToInt32(args[0]) : 0;
            object data = args.Length > 1 ? args[1] : null;
            Calls.Add((method, id, data));
            if (method == "createTooltip" && id > 0) Open.Add(id);
            else if (method == "destroyTooltip") Open.Remove(id);
        }
    }

    static List<ItemData> FindDualWieldWeapons(ItemDataTable table, int need)
    {
        var found = new List<ItemData>();
        for (int id = 13100001; id <= 13100500 && found.Count < need; id++)
            if (table.Get(id) is { EquipSubtype: 0x1f or 0x22, HasSkinType: false } d) found.Add(d);
        return found;
    }

    /// <summary>FUN_141349210 (unit_141347b10.cpp:401): a listed skill book of the global data shows the skill it teaches beside it,
    /// never the worn gear; the buy line is on the item, and only on the search page.</summary>
    [Test, GameData("gms2")]
    public void AListedSkillBookShowsItsSkill()
    {
        var r = new Rig();
        int id = Gms2SkillBookTooltipTests.Book;
        r.C.Model.HasLocalPlayer = true;
        Gms2SkillBookTooltipTests.SetPlayer(r.C.Model);
        r.Search(new BlackMarketProduct
        {
            Id = 501, Count = 1, UnitPrice = 5000, ListedTime = 10, ExpireTime = 200, ItemId = id, SellerAccountId = 5,
            Item = new EquipItem { Id = id, Uid = 5010, Rarity = 1, Amount = 1 },
        });
        for (int i = 0; i < 6; i++) r.H.Player.Tick();
        Gms2SkillBookTooltipTests.IsBook(r.C.GetUserData("getEquipmentItemTooltip", new object[] { "501" }), r.C.Model, id, "#758");
    }

    /// <summary>
    /// UIBlackMarketDialog::vfunc_45 (@0x1418d0270, uiblackmarketdialog.cpp:299-325) and FUN_1413490b0 / FUN_141349210
    /// (@0x1413490b0, unit_141347b10.cpp:379-457): getEquipmentItemTooltip returns an equipped-gear compare tooltip
    /// (with Shift toggling RH/LH on dual-wield weapons, right-click buy caption 0x758 on search page only, and preview hint),
    /// getRegisterItemTooltip returns the bag item's tooltip, and hovering in/out of both search rows and the register slot
    /// opens and cleanly closes tooltips via TooltipManager.
    /// </summary>
    [Test]
    [GameData]
    public void HoverTooltipsBuildCompareLayoutAndCloseCleanlyOnHoverOut()
    {
        var r = new Rig();
        long ms = 10_000;
        r.C.Milliseconds = () => ms;
        r.C.Model.HasLocalPlayer = true;
        var weapons = FindDualWieldWeapons(items, 3);
        Assert.That(weapons, Has.Count.EqualTo(3), "three dual-wield weapons in item table");
        var listed = weapons[0];
        var wornRh = weapons[1];
        var wornLh = weapons[2];

        bool shift = false;
        PcInfo wearer = null;
        r.C.Wearer = () => wearer;
        r.C.ShiftHeld = () => shift;

        var searchProduct = new BlackMarketProduct
        {
            Id = 501, Count = 1, UnitPrice = 5000, ListedTime = 10, ExpireTime = 200, ItemId = listed.Id, SellerAccountId = 5,
            Item = new EquipItem { Id = listed.Id, Uid = 5010, Rarity = 3, Amount = 1 },
        };
        r.Search(searchProduct);
        for (int i = 0; i < 6; i++) r.H.Player.Tick();

        // Without worn gear: single item tooltip with search-page buy caption (#758)
        var single = r.C.GetUserData("getEquipmentItemTooltip", new object[] { "501" });
        Assert.That(single, Is.Not.Null);
        Assert.That(single["tooltip"], Is.Not.EqualTo("export_common_tooltip_tooltipCompare"));
        Assert.That(single["enablePuton"], Is.EqualTo("#758"));

        // With worn RH + LH weapons: compare tooltip with lhsTooltip = worn RH and rhsTooltip = listing
        wearer = new PcInfo
        {
            IsLocal = true, CharacterId = 42, Name = "Hero", Level = 50,
            Equips = new[]
            {
                new EquipItem { Id = wornRh.Id, Uid = 9001, Rarity = 2, Amount = 1, Slot = EquipSlot.RH },
                new EquipItem { Id = wornLh.Id, Uid = 9002, Rarity = 4, Amount = 1, Slot = EquipSlot.LH },
            },
        };
        var cmpRh = r.C.GetUserData("getEquipmentItemTooltip", new object[] { "501" });
        Assert.That(cmpRh, Is.Not.Null);
        Assert.That(cmpRh["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
        var lhsRh = cmpRh["lhsTooltip"] as IDictionary<string, object>;
        var rhsRh = cmpRh["rhsTooltip"] as IDictionary<string, object>;
        Assert.That(lhsRh, Is.Not.Null, "lhsTooltip (worn RH)");
        Assert.That(rhsRh, Is.Not.Null, "rhsTooltip (listing)");
        Assert.That(lhsRh["itemGrade"], Is.EqualTo(2));
        Assert.That(rhsRh["itemGrade"], Is.EqualTo(3));
        Assert.That(lhsRh["enablePuton"], Is.EqualTo(""));
        Assert.That(rhsRh["enablePuton"], Is.EqualTo("#758"), "search page sets right-click buy caption 0x758");

        // Shift switches dual-wield comparison to LH
        shift = true;
        var cmpLh = r.C.GetUserData("getEquipmentItemTooltip", new object[] { "501" });
        var lhsLh = cmpLh?["lhsTooltip"] as IDictionary<string, object>;
        Assert.That(lhsLh?["itemGrade"], Is.EqualTo(4), "Shift compares left-hand weapon");
        shift = false;

        // Multi-slot compare (CEquipment::PutOn via WornEquipment.Of(..., ItemModels)):
        // wearing a 2-handed weapon on RH (covering RH+LH) compares against a listed off-hand (LH) item
        ItemData twoHand = null, offHand = null, nonEquip = null, exchangeScroll = null;
        for (int id = 15000001; id <= 15600500 && twoHand == null; id++)
            if (items.Get(id) is { HasSkinType: false } d && WornEquipment.IsTwoHanded(d, tables.ItemModels)
                && tables.ItemModels.Get(d.ItemPreset)?.SlotTypes is { Count: > 1 } st && st.Contains(4) && st.Contains(5))
                twoHand = d;
        for (int id = 14000001; id <= 14100500 && offHand == null; id++)
            if (items.Get(id) is { HasSkinType: false } d && tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType == 4
                && !WornEquipment.IsTwoHanded(d, tables.ItemModels))
                offHand = d;
        for (int id = 20000001; id <= 20000600 && (nonEquip == null || exchangeScroll == null); id++)
        {
            if (items.Get(id) is not { } d) continue;
            if (nonEquip == null && d.Type != 1 && d.FunctionName != "ItemExchangeScroll"
                && (tables.ItemModels.Get(d.ItemPreset)?.FirstSlotType ?? 0) == 0)
                nonEquip = d;
            if (exchangeScroll == null && d.FunctionName == "ItemExchangeScroll" && tables.ExchangeScroll(id) != null)
                exchangeScroll = d;
        }
        Assert.That(twoHand, Is.Not.Null, "2H weapon covering RH+LH in item/model tables");
        Assert.That(offHand, Is.Not.Null, "off-hand LH item in item/model tables");
        Assert.That(nonEquip, Is.Not.Null, "non-equipment consumable in item table");
        Assert.That(exchangeScroll, Is.Not.Null, "ItemExchangeScroll item in item/exchange tables");

        var savedWearer = wearer;
        wearer = new PcInfo
        {
            IsLocal = true, CharacterId = 42, Name = "Hero", Level = 50,
            Equips = new[] { new EquipItem { Id = twoHand.Id, Uid = 9101, Rarity = 5, Amount = 1, Slot = EquipSlot.RH } },
        };
        var extraProducts = new[]
        {
            searchProduct,
            new BlackMarketProduct
            {
                Id = 502, Count = 1, UnitPrice = 6000, ListedTime = 10, ExpireTime = 200, ItemId = offHand.Id, SellerAccountId = 5,
                Item = new EquipItem { Id = offHand.Id, Uid = 5020, Rarity = 3, Amount = 1 },
            },
            new BlackMarketProduct
            {
                Id = 503, Count = 10, UnitPrice = 200, ListedTime = 10, ExpireTime = 200, ItemId = nonEquip.Id, SellerAccountId = 5,
                Item = new EquipItem { Id = nonEquip.Id, Uid = 5030, Rarity = 1, Amount = 10 },
            },
            new BlackMarketProduct
            {
                Id = 504, Count = 1, UnitPrice = 8000, ListedTime = 10, ExpireTime = 200, ItemId = exchangeScroll.Id, SellerAccountId = 5,
                Item = new EquipItem { Id = exchangeScroll.Id, Uid = 5040, Rarity = 1, Amount = 1 },
            },
        };
        r.Search(extraProducts);
        for (int i = 0; i < 4; i++) r.H.Player.Tick();

        var twoHandCmp = r.C.GetUserData("getEquipmentItemTooltip", new object[] { "502" });
        Assert.That(twoHandCmp?["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"),
            "worn 2H weapon (RH) compares against listed off-hand (LH) via ItemModels multi-slot coverage");
        Assert.That((twoHandCmp["lhsTooltip"] as IDictionary<string, object>)?["itemGrade"], Is.EqualTo(5));
        Assert.That((twoHandCmp["rhsTooltip"] as IDictionary<string, object>)?["enablePuton"], Is.EqualTo("#758"));

        var nonEquipTip = r.C.GetUserData("getEquipmentItemTooltip", new object[] { "503" });
        Assert.That(nonEquipTip, Is.Not.Null);
        Assert.That(nonEquipTip["tooltip"], Is.Not.EqualTo("export_common_tooltip_tooltipCompare"),
            "non-equipment listing produces a single tooltip even while wearing gear");
        Assert.That(nonEquipTip["enablePuton"], Is.EqualTo("#758"), "non-equipment search listing carries buy caption #758");

        var scrollTip = r.C.GetUserData("getEquipmentItemTooltip", new object[] { "504" });
        Assert.That(scrollTip?["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"),
            "ItemExchangeScroll listing builds result-vs-scroll compare tooltip");
        var scrollLhs = scrollTip["lhsTooltip"] as IDictionary<string, object>;
        var scrollRhs = scrollTip["rhsTooltip"] as IDictionary<string, object>;
        Assert.That(scrollLhs?["itemName"], Is.EqualTo(tables.ItemName(tables.ExchangeScroll(exchangeScroll.Id).Exchange.Id)));
        Assert.That(scrollRhs?["itemName"], Is.EqualTo(tables.ItemName(exchangeScroll.Id)));
        Assert.That(scrollLhs?["itemEquip"], Is.EqualTo(tables.Common("s_word_compose_result") ?? ""));
        Assert.That(scrollRhs?["enablePuton"], Is.EqualTo("#758"), "exchange scroll on search page carries buy caption #758");
        wearer = savedWearer;

        // Register/manage page (curPage 1): own listing compare omits search buy caption (bCaption = false), and getRegisterItemTooltip reads bag item
        var bagItem = Item.Create(items, listed.Id, 3);
        bagItem.Uid = 7777;
        r.Book.FindItem = uid => uid == 7777 ? bagItem : null;
        var ownProduct = new BlackMarketProduct
        {
            Id = 601, Count = 1, UnitPrice = 9000, ListedTime = 10, ExpireTime = 200, ItemId = listed.Id, SellerAccountId = 77,
            Item = new EquipItem { Id = listed.Id, Uid = 6010, Rarity = 3, Amount = 1 },
        };
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnList(new[] { ownProduct }));
        r.H.Set(r.H.Child("m_buttonBar"), "selectedIndex", 1);
        for (int i = 0; i < 6; i++) r.H.Player.Tick();

        var ownTip = r.C.GetUserData("getEquipmentItemTooltip", new object[] { "601" });
        Assert.That(ownTip?["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
        var ownRhs = ownTip?["rhsTooltip"] as IDictionary<string, object>;
        Assert.That(ownRhs?.TryGetValue("enablePuton", out var puton) == true ? puton : null, Is.Not.EqualTo("#758"),
            "register/manage page omits search buy caption");
        var regTip = r.C.GetUserData("getRegisterItemTooltip", new object[] { "7777" });
        Assert.That(regTip, Is.Not.Null);
        Assert.That(regTip["itemGrade"], Is.EqualTo(3));
        Assert.That(r.C.GetUserData("getRegisterItemTooltip", new object[] { "999999" }), Is.Null);

        // Movie hover-in / hover-out end-to-end: search row slot and register slot open and destroy tooltips cleanly
        var tips = new RecordingTooltips();
        UiHost.Tooltips = tips;
        try
        {
            r.H.Set(r.H.Child("m_buttonBar"), "selectedIndex", 0);
            for (int i = 0; i < 4; i++) r.H.Player.Tick();
            ms += 1000;
            r.C.OnCallback("onChangePage", new object[] { 0, 7, new AsObject() });
            for (int i = 0; i < 4; i++) r.H.Player.Tick();
            var list = r.H.Child("m_itemList", r.H.Child("m_searchPage"));
            var row = r.H.Invoke(list, "getRendererAt", 0) as AsDisplayObject;
            Assert.That(row, Is.Not.Null, "visible search row renderer");
            var rowSlot = r.H.Get(row, "m_slot") as AsDisplayObject;
            Assert.That(rowSlot, Is.Not.Null, "row m_slot");
            var b = rowSlot.GetBounds(null);
            r.H.Player.MouseMove(b.X + b.W * 0.5, b.Y + b.H * 0.5);
            for (int i = 0; i < 4; i++) r.H.Player.Tick();
            Assert.That(tips.Open, Has.Count.EqualTo(1), "hovering search listing slot opens one tooltip");
            var created = tips.Calls.Last(c => c.Method == "createTooltip").Data as IDictionary<string, object>;
            Assert.That(created, Is.Not.Null);
            Assert.That(created["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
            Assert.That(created.ContainsKey("lhsTooltip"), Is.True);
            Assert.That(created.ContainsKey("rhsTooltip"), Is.True);

            // Hover-out destroys the tooltip cleanly
            r.H.Player.MouseMove(2, 2);
            for (int i = 0; i < 4; i++) r.H.Player.Tick();
            Assert.That(tips.Open, Is.Empty, "hovering out of search listing slot closes tooltip cleanly");

            // Register page slot hover-in / hover-out
            r.H.Set(r.H.Child("m_buttonBar"), "selectedIndex", 1);
            for (int i = 0; i < 6; i++) r.H.Player.Tick();
            r.C.RegisterFromBag(bagItem, "InventoryDialog.1");
            for (int i = 0; i < 4; i++) r.H.Player.Tick();
            var regSlot = r.H.Invoke(r.H.Child("m_registerPage"), "getSlot") as AsDisplayObject;
            Assert.That(regSlot, Is.Not.Null, "register m_slot");
            var rb = regSlot.GetBounds(null);
            r.H.Player.MouseMove(rb.X + rb.W * 0.5, rb.Y + rb.H * 0.5);
            for (int i = 0; i < 4; i++) r.H.Player.Tick();
            Assert.That(tips.Open, Has.Count.EqualTo(1), "hovering register slot opens one tooltip");
            r.H.Player.MouseMove(2, 2);
            for (int i = 0; i < 4; i++) r.H.Player.Tick();
            Assert.That(tips.Open, Is.Empty, "hovering out of register slot closes tooltip cleanly");
            Assert.That(r.H.RT.Errors, Is.Empty, "no AS3 errors during hover-in/hover-out");
        }
        finally { UiHost.Tooltips = null; }
    }

    // ---- the item search's name candidates and the register page's total price number ----

    static readonly System.Xml.Linq.XDocument SearchableXml = System.Xml.Linq.XDocument.Parse(
        "<ms2><v id=\"1\"/><v id=\"2\"/><v id=\"3\"/><v id=\"4\"/><v id=\"5\"/><v id=\"6\"/><v/></ms2>");

    static string SearchableName(int id) => id switch
    {
        1 => "Sword", 2 => "apple", 3 => "", 4 => "SWORD", 5 => "Banana", 6 => "\uac80\uc740 Cap", _ => "",
    };

    /// <summary>LoadBlackMarketSearchable (itemdatatable.cpp:499): a nameless id is skipped; the CRBMap's case blind key keeps
    /// the first spelling and takes the later id, in _wcsicmp order. UpdateNameCandidates' match (uiblackmarketpage.cpp:557):
    /// the trimmed text's search form found in the name's, case sensitive; a Hangul syllable matches by its jamo.</summary>
    [Test]
    public void TheSearchableNamesAreTheClientsCaseBlindMap()
    {
        var t = new BlackMarketSearchable(SearchableXml, SearchableName);
        Assert.That(t.Entries.Select(e => (e.Name, e.Id)), Is.EqualTo(new[] { ("apple", 2), ("Banana", 5), ("Sword", 4), ("\uac80\uc740 Cap", 6) }));
        List<string> Match(string typed)
        {
            var into = new List<BlackMarketSearchable.Entry>();
            t.Match(typed, into);
            return into.Select(e => e.Name).ToList();
        }
        Assert.That(Match("an"), Is.EqualTo(new[] { "Banana" }));
        Assert.That(Match("Sw  "), Is.EqualTo(new[] { "Sword" }), "the trailing blanks are trimmed");
        Assert.That(Match("sword"), Is.Empty, "CStringW::Find is case sensitive");
        Assert.That(Match("a"), Is.EqualTo(new[] { "apple", "Banana", "\uac80\uc740 Cap" }));
        Assert.That(Match("\u3131\u3153"), Is.EqualTo(new[] { "\uac80\uc740 Cap" }), "a syllable's leading jamo match");
        Assert.That(Match("   "), Is.Empty);
        Assert.That(new BlackMarketSearchable(System.Xml.Linq.XDocument.Parse("<root><v id=\"1\"/></root>"), SearchableName).Entries, Is.Empty,
            "no <ms2> root, no names");
    }

    /// <summary>Table/blackMarketSearchableItemID.xml loads with item names where the data has it, and the search tabs that ask
    /// for the name candidates (autoCompleteName), on every data set.</summary>
    [GameData]
    [Test]
    public void TheSearchableTableAndTheAutoCompleteTabsLoad()
    {
        _ = new Rig();
        var list = tables.BlackMarketSearchable;
        string entry = TablePath.Resolve(packs, "blackMarketSearchableItemID.xml");
        // no table: the names are collected from the item files in the background (BlackMarketNamesTests)
        if (entry == null) Assert.That(() => list.Entries, Is.Not.Empty.After(180000, 50), "the collected names");
        var names = list.Entries;
        int tabs = AllTabs(tables.BlackMarket.Tabs).Count(x => x.AutoCompleteName);
        TestContext.WriteLine($"{DataSets.Name}: {entry ?? "no table file"}, {names.Count} searchable names, {tabs} autoCompleteName tabs");
        foreach (var typed in new[] { "a", "e", "Sword" })
        {
            var into = new List<BlackMarketSearchable.Entry>();
            list.Match(typed, into);
            TestContext.WriteLine($"  \"{typed}\": {into.Count} names");
        }
        Assert.That(names, Is.Not.Empty);
        Assert.That(names.All(e => e.Name.Length > 0 && e.Id > 0), Is.True);
        Assert.That(tabs, Is.GreaterThan(0));
    }

    static IEnumerable<BlackMarketTable.Tab> AllTabs(IEnumerable<BlackMarketTable.Tab> tabs)
    {
        foreach (var t in tabs)
        {
            yield return t;
            foreach (var c in AllTabs(t.Children)) yield return c;
        }
    }

    /// <summary>The search page driven through the movie, with its one-second gate on a clock of the test.</summary>
    sealed class SearchRig
    {
        public readonly Rig R = new();
        public readonly object Page;
        readonly object category, low;
        long ms = 10_000;

        public SearchRig()
        {
            R.C.Milliseconds = () => ms;
            R.C.Model.HasLocalPlayer = true;                            // FUN_140f14ce0 fills a row only with a player
            R.C.OnCallback("onChangeTab", new object[] { 0 });
            Page = R.H.Child("m_searchPage");
            category = R.H.Get(Page, "m_category");
            low = R.H.Get(Page, "m_lowCategory");
            R.H.Set(Page, "visible", true);
            Settle();
        }

        public UiHost H => R.H;
        public void Settle() { for (int i = 0; i < 3; i++) H.Player.Tick(); }
        /// <summary>A second passes: the page's own gate, and the buttons' ButtonDelayTimer, which drops a quicker second click.</summary>
        public void Wait() { ms += 1000; for (int i = 0; i < 40; i++) H.Player.Tick(); }

        List<int> Ids(object menu)
        {
            var dp = H.Get(menu, "dataProvider");
            return Enumerable.Range(0, Rt.ToInt32(H.Get(dp, "length"))).Select(i => Rt.ToInt32(H.Get(H.Invoke(dp, "requestItemAt", i), "id"))).ToList();
        }
        public List<int> Main => Ids(category);
        public List<int> Low => Ids(low);
        public bool LowOn => Rt.ToBoolean(H.Get(low, "enabled"));
        public int LowIndex => Rt.ToInt32(H.Get(low, "selectedIndex"));
        public void PickMain(int i) => Pick(category, i);
        public void PickLow(int i) => Pick(low, i);

        /// <summary>An entry picked in an open list: the index and, when it is another one, the INDEX_CHANGE event with its item.</summary>
        void Pick(object menu, int i)
        {
            if (Rt.ToInt32(H.Get(menu, "selectedIndex")) == i) return;
            H.Set(menu, "selectedIndex", i);
            H.Invoke(menu, "dispatchEvent", H.RT.Construct(H.RT.GetClass("scaleform.clik.events.ListEvent"),
                new object[] { "listIndexChange", true, false, i, -1, -1, null, H.Invoke(H.Get(menu, "dataProvider"), "requestItemAt", i) }));
        }

        /// <summary>The search button: the requests it sent, after the gate.</summary>
        public List<BlackMarketSearch> PressSearch()
        {
            int n = R.Sent.Count;
            Wait();
            H.Invoke(Page, "onClickSearch", new object[] { null });
            R.C.Process();
            return Requests(n);
        }
        public List<BlackMarketSearch> Requests(int from) => R.Sent.Skip(from).OfType<BlackMarketSearchRequest>().Select(q => q.Condition).ToList();
        public int PageNo => Rt.ToInt32(H.Get(Page, "m_curPage"));
        public string PageText => (string)H.Get(H.Get(Page, "m_page"), "text");
        public bool Can(string button) => Rt.ToBoolean(H.Get(H.Get(Page, button), "enabled"));

        /// <summary>A click on m_nextPage or m_prevPage, refused by a button that is off; the requests it sent.</summary>
        public List<BlackMarketSearch> Turn(string button)
        {
            Assert.That(Can(button), Is.True, $"{button} is off on page {PageText}");
            int n = R.Sent.Count;
            Wait();
            H.Invoke(H.Get(Page, button), "dispatchEvent",
                H.RT.Construct(H.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
            Settle();
            R.C.Process();
            return Requests(n);
        }

        /// <summary>The market ids of the rows on screen.</summary>
        public List<long> Shown()
        {
            var list = H.Get(Page, "m_itemList");
            var ids = new List<long>();
            for (int i = 0; i < Rt.ToInt32(H.Invoke(list, "getRendererCount")); i++)
                if (H.Get(H.Invoke(list, "getRendererAt", i), "data") is { } data && H.Get(data, "marketSN") is string sn)
                    ids.Add(long.Parse(sn, System.Globalization.CultureInfo.InvariantCulture));
            return ids;
        }

        /// <summary>The row's data on screen.</summary>
        public object RowData(int i) => H.Get(H.Invoke(H.Get(Page, "m_itemList"), "getRendererAt", i), "data");
        /// <summary>The buy button of the row on screen, with what the movie sends for it.</summary>
        public void ClickBuy(int i)
        {
            var data = RowData(i);
            R.C.OnCallback("OnClickBuy", new[] { H.Get(data, "marketSN"), H.Get(data, "saleState") });
        }
        public void Bought(long id, int count)
        {
            R.Book.OnBlackMarket(new BlackMarketMessage.Bought(id, count));
            R.C.ReplyReceived(5);
            Settle();
        }

        /// <summary>One batch of a search with <paramref name="total"/> results, as the server cuts it: 70 rows from the page asked.</summary>
        public BlackMarketProduct[] Batch(int page, int total, long idBase = 0) =>
            Enumerable.Range((page - 1) * 7, 70).Where(i => i < total).Select(i => R.Product(idBase + i + 1)).ToArray();

        public void Answer(params BlackMarketProduct[] rows)
        {
            Wait();
            R.Book.OnBlackMarket(new BlackMarketMessage.SearchResult(rows));
            Settle();
        }
    }

    /// <summary>
    /// Every main tab and every entry of its second list, picked in the movie and searched. FillSubTabArray (@0x140f0efe0)
    /// always answers a list, and its AppendTabs puts the entries, with the children they show, into m_tabs, where
    /// ReadSearchCondition (@0x140f0f310) looks the picked id up. The major category is that id, the minor one @0x1401bd010.
    /// </summary>
    [GameData]
    [Test]
    public void EveryEntryOfTheSecondCategoryListSearches()
    {
        var s = new SearchRig();
        static List<BlackMarketTable.Tab> Shown(IEnumerable<BlackMarketTable.Tab> from) =>
            from.SelectMany(t => t.ShowIncludeLowTab ? Shown(t.Children).Prepend(t) : new[] { t }.AsEnumerable()).ToList();
        var main = Shown(tables.BlackMarket.Tabs);
        Assert.That(s.Main, Is.EqualTo(main.Select(t => t.Id)), "the first list");
        var searched = new HashSet<int>();
        var wrong = new List<string>();
        int entries = 0, lists = 0;
        void Search(BlackMarketTable.Tab t, string at)
        {
            entries++;
            var q = s.PressSearch();
            int minor = t.Id == 30000 ? 99999 : t.Id % 100 == 0 ? t.Id + 99 : t.Id;
            if (q.Count != 1 || (q[0].MajorCategory, q[0].MinorCategory, q[0].Page) != (t.Id, minor, 1))
                wrong.Add($"{at}: " + (q.Count == 0 ? "nothing sent" : string.Join(", ", q.Select(c => $"{c.MajorCategory}..{c.MinorCategory} page {c.Page}"))));
            searched.Add(t.Id);
            s.Answer();
        }
        // twice, the second time backwards: a tab without a second list follows one that has it, and an entry picked again
        for (int pass = 0; pass < 2; pass++)
            for (int k = 0; k < main.Count; k++)
            {
                int i = pass == 0 ? k : main.Count - 1 - k;
                var tab = main[i];
                s.PickMain(i);
                var low = tab.ShowIncludeLowTab ? new() : Shown(tab.Children);
                if (!s.Low.SequenceEqual(low.Select(t => t.Id)) || s.LowOn != low.Count > 0)
                    wrong.Add($"tab {tab.Id}: second list {string.Join(",", s.Low)} on {s.LowOn}, expected {string.Join(",", low.Select(t => t.Id))}");
                if (low.Count == 0) { Search(tab, $"tab {tab.Id}"); continue; }
                lists++;
                if (s.LowIndex != 0) wrong.Add($"tab {tab.Id}: second list at {s.LowIndex}");
                for (int j = 0; j < low.Count; j++)
                {
                    s.PickLow(j);
                    Search(low[j], $"tab {tab.Id} entry {j} ({low[j].Id})");
                }
            }
        var tables_ = AllTabs(tables.BlackMarket.Tabs).Select(t => t.Id).ToHashSet();
        TestContext.WriteLine($"{DataSets.Name}: {main.Count} main tabs, {lists / 2} with a second list, {entries / 2} searches, {tables_.Count} tabs in the table, third level in second lists: "
            + main.Where(t => !t.ShowIncludeLowTab).Sum(t => Shown(t.Children).Count - t.Children.Count));
        TestContext.WriteLine("not reachable: " + string.Join(",", tables_.Except(searched).Order()));
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(40)));
        Assert.That(lists, Is.GreaterThan(0));
        Assert.That(s.H.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// The pages of a search, turned with the movie's own buttons to the last one and back: every result is shown once and in order,
    /// the next batch is asked for after the pages 10, 20, ... and only then. The movie makes its page count from the total that
    /// buildItemList and buildPage get (@0x140f0d990 and @0x140f0f0f0: the length of the whole list).
    /// </summary>
    [GameData]
    [TestCase(0), TestCase(1), TestCase(7), TestCase(8), TestCase(14), TestCase(69), TestCase(70), TestCase(71), TestCase(140), TestCase(200)]
    public void TheSearchPagesShowEveryResult(int total)
    {
        var s = new SearchRig();
        Assert.That(s.PressSearch().Select(q => q.Page), Is.EqualTo(new[] { 1 }));
        s.Answer(s.Batch(1, total));
        int last = Math.Max(1, (total + 6) / 7);
        List<long> Expected(int page) => Enumerable.Range((page - 1) * 7 + 1, 7).Where(i => i <= total).Select(i => (long)i).ToList();
        void Check(int page, string how)
        {
            Assert.That((s.PageNo, s.PageText), Is.EqualTo((page, page.ToString())), $"{how}: page number");
            Assert.That(s.Shown(), Is.EqualTo(Expected(page)), $"{how}: rows of page {page}");
            Assert.That(s.Can("m_prevPage"), Is.EqualTo(page > 1), $"{how}: previous on page {page}");
        }
        Check(1, "search");
        for (int page = 2; page <= last; page++)
        {
            var asked = s.Turn("m_nextPage");
            bool batch = page % 10 == 1;
            Assert.That(asked.Select(q => q.Page), Is.EqualTo(batch ? new[] { page } : Array.Empty<int>()), $"asked when page {page} opens");
            if (batch) s.Answer(s.Batch(page, total));
            Check(page, "next");
        }
        // results that end exactly with a batch: the movie cannot know, asks once more, and stays on the last page
        bool full = total > 0 && total % 70 == 0;
        Assert.That(s.Can("m_nextPage"), Is.EqualTo(full), "next on the last page");
        if (full)
        {
            Assert.That(s.Turn("m_nextPage").Select(q => q.Page), Is.EqualTo(new[] { last + 1 }));
            s.Answer();
            Check(last, "empty batch");
            Assert.That(s.Can("m_nextPage"), Is.False, "next after the empty batch");
        }
        for (int page = last - 1; page >= 1; page--)
        {
            Assert.That(s.Turn("m_prevPage"), Is.Empty);
            Check(page, "previous");
        }
        if (last > 1)
        {
            Assert.That(s.Turn("m_nextPage"), Is.Empty);
            Check(2, "next again");
        }
        Assert.That(s.H.RT.Errors, Is.Empty);
    }

    /// <summary>A new search on page 3 starts at page 1 with its own rows and its own page count.</summary>
    [GameData]
    [Test]
    public void ANewSearchOnALaterPageStartsAtTheFirst()
    {
        var s = new SearchRig();
        s.PressSearch();
        s.Answer(s.Batch(1, 21));
        s.Turn("m_nextPage");
        s.Turn("m_nextPage");
        Assert.That((s.PageText, s.Can("m_nextPage")), Is.EqualTo(("3", false)));
        Assert.That(s.PressSearch().Select(q => q.Page), Is.EqualTo(new[] { 1 }));
        s.Answer(s.Batch(1, 9, idBase: 100));
        Assert.That(s.PageText, Is.EqualTo("1"));
        Assert.That(s.Shown(), Is.EqualTo(Enumerable.Range(101, 7).Select(i => (long)i)));
        Assert.That(s.Turn("m_nextPage"), Is.Empty);
        Assert.That(s.Shown(), Is.EqualTo(new[] { 108L, 109L }));
        Assert.That(s.Can("m_nextPage"), Is.False);
    }

    /// <summary>
    /// The buy button of a row on page 2 buys that row: the box names its listing and the packet carries its id. The row bought
    /// on the last page stays, marked sold, and the pages stay as they were.
    /// </summary>
    [GameData]
    [Test]
    public void BuyingFromALaterPageBuysTheRowShown()
    {
        var s = new SearchRig();
        s.PressSearch();
        s.Answer(s.Batch(1, 10));
        s.Turn("m_nextPage");
        Assert.That(s.Shown(), Is.EqualTo(new[] { 8L, 9L, 10L }));
        var list = s.H.Get(s.Page, "m_itemList");
        for (int i = 0; i < 3; i++)
        {
            var data = s.H.Get(s.H.Invoke(list, "getRendererAt", i), "data");
            s.R.C.OnCallback("OnClickBuy", new[] { s.H.Get(data, "marketSN"), s.H.Get(data, "saleState") });
            Assert.That(s.R.Boxes, Has.Count.EqualTo(i + 1));
            s.R.Answer(i, 0);
            Assert.That(s.R.Buys.Select(b => (b.Id, b.Count)).Last(), Is.EqualTo((8L + i, 1)), $"row {i} of page 2");
            s.Bought(8 + i, 1);
            s.Wait();
        }
        Assert.That(s.R.Buys.Count(), Is.EqualTo(3));
        Assert.That((s.PageText, s.Can("m_nextPage"), s.Can("m_prevPage")), Is.EqualTo(("2", false, true)));
        Assert.That(s.Shown(), Is.EqualTo(new[] { 8L, 9L, 10L }));
        Assert.That(s.Turn("m_prevPage"), Is.Empty);
        Assert.That(s.Shown(), Is.EqualTo(Enumerable.Range(1, 7).Select(i => (long)i)));
    }

    /// <summary>
    /// The answer to a buy that arrives while the next batch is still on its way: the batch's own answer brings its rows. (The
    /// client builds the list at the buy's answer, which takes the place of the batch's.)
    /// </summary>
    [GameData]
    [Test]
    public void ABuyAnsweredBeforeTheNextBatchKeepsItsRows()
    {
        var s = new SearchRig();
        s.PressSearch();
        s.Answer(s.Batch(1, 75));
        for (int page = 2; page <= 10; page++) Assert.That(s.Turn("m_nextPage"), Is.Empty);
        s.ClickBuy(0);
        s.R.Answer(0, 0);
        Assert.That(s.R.Buys.Select(b => (b.Id, b.Count)), Is.EqualTo(new[] { (64L, 1) }));
        Assert.That(s.Turn("m_nextPage").Select(q => q.Page), Is.EqualTo(new[] { 11 }));
        s.Bought(64, 1);
        s.Answer(s.Batch(11, 75));
        Assert.That((s.PageText, s.Shown()), Is.EqualTo(("11", new List<long> { 71, 72, 73, 74, 75 })));
        s.ClickBuy(1);
        s.R.Answer(1, 0);
        Assert.That(s.R.Buys.Last().Id, Is.EqualTo(72));
        Assert.That(s.H.RT.Errors, Is.Empty);
    }

    /// <summary>The answer to a buy that arrives while a new search is on its way: the new search shows its rows.</summary>
    [GameData]
    [Test]
    public void ABuyAnsweredDuringANewSearchKeepsItsRows()
    {
        var s = new SearchRig();
        s.PressSearch();
        s.Answer(s.Batch(1, 3));
        s.ClickBuy(1);
        s.R.Answer(0, 0);
        Assert.That(s.PressSearch(), Has.Count.EqualTo(1));
        s.Bought(2, 1);
        s.Answer(s.Batch(1, 4, idBase: 100));
        Assert.That(s.Shown(), Is.EqualTo(new[] { 101L, 102L, 103L, 104L }));
        Assert.That(s.H.RT.Errors, Is.Empty);
    }

    /// <summary>A buy box still open when a new search brought other listings: its listing is gone, nothing is bought, least of all
    /// the row now in its place.</summary>
    [GameData]
    [Test]
    public void ABuyBoxOlderThanTheListBuysNothing()
    {
        var s = new SearchRig();
        s.PressSearch();
        s.Answer(s.Batch(1, 3));
        s.ClickBuy(1);
        s.PressSearch();
        s.Answer(s.Batch(1, 4, idBase: 100));
        s.R.Answer(0, 0);
        Assert.That(s.R.Buys, Is.Empty);
        s.ClickBuy(1);
        s.R.Answer(s.R.Boxes.Count - 1, 0);
        Assert.That(s.R.Buys.Select(b => (b.Id, b.Count)), Is.EqualTo(new[] { (102L, 1) }));
    }

    /// <summary>A stack of the second page, bought with a chosen count: the packet has that row's listing and that count, and the
    /// row then holds what remains.</summary>
    [GameData]
    [Test]
    public void AStackOnALaterPageBuysTheCountChosen()
    {
        var s = new SearchRig();
        s.PressSearch();
        s.Answer(Enumerable.Range(1, 10).Select(i => s.R.Product(i, count: 5)).ToArray());
        s.Turn("m_nextPage");
        s.ClickBuy(1);
        s.R.Boxes[0].ClickedTag = "0,3";
        s.R.Answer(0, 0);
        s.R.Answer(1, 0);
        Assert.That(s.R.Buys.Select(b => (b.Id, b.Count)), Is.EqualTo(new[] { (9L, 3) }));
        s.Bought(9, 3);
        Assert.That(s.R.Book.FindSearchProduct(9).Remain, Is.EqualTo(2));
        Assert.That(s.Shown(), Is.EqualTo(new[] { 8L, 9L, 10L }));
        Assert.That(s.H.Get(s.RowData(1), "saleState"), Is.EqualTo("sale"));
    }

    /// <summary>The only row of the last page bought: the row and the page stay, the row sold, and it cannot be bought again.</summary>
    [GameData]
    [Test]
    public void ALastPageEmptiedByBuyingStays()
    {
        var s = new SearchRig();
        s.PressSearch();
        s.Answer(s.Batch(1, 8));
        s.Turn("m_nextPage");
        s.ClickBuy(0);
        s.R.Answer(0, 0);
        s.Bought(8, 1);
        s.Wait();
        Assert.That((s.PageText, s.Shown(), s.Can("m_nextPage")), Is.EqualTo(("2", new List<long> { 8 }, false)));
        Assert.That(s.H.Get(s.RowData(0), "saleState"), Is.EqualTo("soldout"));
        int boxes = s.R.Boxes.Count;
        s.ClickBuy(0);
        Assert.That((s.R.Boxes.Count, s.R.Buys.Count()), Is.EqualTo((boxes, 1)));
        Assert.That(s.Turn("m_prevPage"), Is.Empty);
        Assert.That(s.Shown(), Has.Count.EqualTo(7));
    }

    /// <summary>A name searched together with an entry of both lists: one request carries all three.</summary>
    [GameData]
    [Test]
    public void ANameSearchKeepsThePickedLists()
    {
        var s = new SearchRig();
        int main = Enumerable.Range(0, s.Main.Count).First(i => { s.PickMain(i); return s.Low.Count > 1; });
        s.PickLow(1);
        int id = s.Low[1];
        s.H.Set(s.H.Child("m_inputName", s.Page), "text", "Banana");
        var q = s.PressSearch();
        Assert.That(q.Select(c => (c.MajorCategory, c.Name, c.Page)), Is.EqualTo(new[] { (id, "Banana", 1) }), "main entry " + main);
        s.Answer(s.Batch(1, 80));
        for (int page = 2; page <= 10; page++) s.Turn("m_nextPage");
        q = s.Turn("m_nextPage");
        Assert.That(q.Select(c => (c.MajorCategory, c.Name, c.Page)), Is.EqualTo(new[] { (id, "Banana", 11) }), "the next batch asks the same");
    }

    /// <summary>vfunc_74 -> UpdateNameCandidates (@0x140f0d630): on an autoCompleteName tab (every tab of the data is one)
    /// m_inputName.setCandidates gets {label, id} of the matching names, an empty list for an empty text; nothing changes
    /// without the input's focus. Nothing is sent.</summary>
    [GameData]
    [Test]
    public void TheNameCandidatesFollowTheTypedText()
    {
        var r = new Rig();
        r.C.Searchable = new BlackMarketSearchable(SearchableXml, SearchableName);
        var input = r.H.Child("m_inputName", r.H.Child("m_searchPage"));
        Assert.That(input, Is.Not.Null);
        object Candidates() => r.H.Get(input, "m_candidate");
        List<(string, uint)> Rows()
        {
            var dp = Candidates();
            int n = Rt.ToInt32(r.H.Get(dp, "length"));
            var rows = new List<(string, uint)>();
            for (int i = 0; i < n; i++)
            {
                var row = r.H.Invoke(dp, "requestItemAt", i);
                rows.Add((Rt.ToString(r.H.Get(row, "label")), (uint)Rt.ToNumber(r.H.Get(row, "id"))));
            }
            return rows;
        }
        r.Search();
        var tab = AllTabs(tables.BlackMarket.Tabs).FirstOrDefault(x => x.AutoCompleteName);
        if (tab == null) Assert.Ignore("no autoCompleteName tab");
        var ret = r.H.Obj();
        r.C.OnCallback("onChangeLowCategory", new object[] { tab.Id, ret });
        Assert.That(Rt.ToBoolean(r.H.Get(ret, "autoCompleteName")), Is.True);
        r.H.Set(input, "focused", true);
        r.H.Set(input, "text", "an");
        r.C.UpdateNameCandidates();
        Assert.That(Rows(), Is.EqualTo(new[] { ("Banana", 5u) }));
        r.H.Set(input, "text", "a ");
        r.C.UpdateNameCandidates();
        Assert.That(Rows(), Is.EqualTo(new[] { ("apple", 2u), ("Banana", 5u), ("\uac80\uc740 Cap", 6u) }));
        r.H.Set(input, "text", "");
        r.C.UpdateNameCandidates();
        Assert.That(Rows(), Is.Empty, "an empty text clears the candidates");
        var kept = Candidates();
        r.H.Set(input, "focused", false);
        r.H.Set(input, "text", "an");
        r.C.UpdateNameCandidates();
        Assert.That(Candidates(), Is.SameAs(kept), "without the focus nothing changes");
        // names still being collected (data without the table): the typed text gets them as they arrive, not at the next key
        using (var go = new ManualResetEventSlim())
        using (var ended = new ManualResetEventSlim())
        {
            r.C.Searchable = BlackMarketSearchable.Collect(() => { go.Wait(); return new[] { 2, 5, 6 }; }, SearchableName, (_, _) => ended.Set());
            r.H.Set(input, "focused", true);
            r.C.UpdateNameCandidates();
            Assert.That(Rows(), Is.Empty);
            r.C.Process();
            go.Set();
            Assert.That(ended.Wait(10000), Is.True);
            r.C.Process();
            Assert.That(Rows(), Is.EqualTo(new[] { ("Banana", 5u) }));
            kept = Candidates();
            r.C.Process();
            Assert.That(Candidates(), Is.SameAs(kept), "once");
        }
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    static string NumberKey(string k) => k switch
    {
        "s_number_string_meso" => "{0} M",
        "s_blackmarket_totalprice_numberstring" => "[{0}]",
        "s_number_string_0111" => "{2}m {1}k {0}",
        _ => "$" + k,
    };

    /// <summary>OnInit (uiblackmarketpage.cpp:1219-1244) and UpdateTotalPriceNumber (@0x140f13610): with feature 0xc5 the
    /// number text starts at the meso word of 0 and follows the page's changeTotalPrice with the total's number words;
    /// without it the number text is hidden, the max price takes its y and the total changes leave it alone.</summary>
    [GameData]
    [Test]
    public void TheTotalPriceNumberFollowsTheRegisterTotal()
    {
        var r = new Rig(features: id => id == 0xc5, commonKey: NumberKey);
        var page = r.H.Child("m_registerPage");
        var ctl = r.H.Child("m_registerControl", page);
        var number = r.H.Child("m_totalpriceNumberString", ctl);
        Assert.That(number, Is.Not.Null);
        string Text() => Rt.ToString(r.H.Get(number, "text"));
        Assert.That((Rt.ToBoolean(r.H.Get(number, "visible")), Text()), Is.EqualTo((true, "0 M")));
        r.H.Invoke(page, "updateTotalPrice", 12345.0, 100);
        Assert.That(Text(), Is.EqualTo("[1m 234k 500 M]"));
        r.H.Invoke(page, "updateTotalPrice", 100.0, 3);
        Assert.That(Text(), Is.EqualTo("[300 M]"));
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.H.RT.Errors, Is.Empty);

        var off = new Rig(features: _ => false, commonKey: NumberKey);
        var offPage = off.H.Child("m_registerPage");
        var offCtl = off.H.Child("m_registerControl", offPage);
        var offNumber = off.H.Child("m_totalpriceNumberString", offCtl);
        Assert.That(Rt.ToBoolean(off.H.Get(offNumber, "visible")), Is.False);
        Assert.That(Rt.ToBoolean(off.H.Get(off.H.Child("m_totalprice", offCtl), "visible")), Is.True, "the total itself stays");
        Assert.That(Rt.ToNumber(off.H.Get(off.H.Child("m_maxPrice", offCtl), "y")), Is.EqualTo(Rt.ToNumber(off.H.Get(offNumber, "y"))));
        string before = Rt.ToString(off.H.Get(offNumber, "text"));
        off.H.Invoke(offPage, "updateTotalPrice", 12345.0, 100);
        Assert.That(Rt.ToString(off.H.Get(offNumber, "text")), Is.EqualTo(before));
        Assert.That(off.H.RT.Errors, Is.Empty);
    }

    /// <summary>UIBlackMarketDialog::vfunc_72 runs each frame: a player who dies with the window open loses it, with one notice.</summary>
    [Test]
    [GameData]
    public void TheWindowClosesWhenThePlayerDies()
    {
        var r = new Rig();
        bool dead = false;
        r.C.IsDead = () => dead;
        r.C.Process();
        Assert.That(r.C.CloseAsked, Is.False);
        dead = true;
        r.C.Process();
        r.C.Process();
        Assert.That(r.C.CloseAsked, Is.True);
        Assert.That(r.Shown.FindAll(s => s.StartsWith("notice ")), Has.Count.EqualTo(1));
    }
}
