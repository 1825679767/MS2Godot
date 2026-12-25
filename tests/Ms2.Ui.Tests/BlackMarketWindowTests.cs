using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The black market drawn by the engine, over its real controller: everything that costs or gives something is asked and sent
/// once, no amount is more than the market takes, and a search asks for what the window shows.</summary>
[NonParallelizable]
[DataFixture]
public partial class BlackMarketWindowTests
{
    sealed partial class Rig
    {
        /// <summary>Common texts that a test needs in a true length.</summary>
        public readonly Dictionary<int, string> Words = new();
        public readonly BlackMarketBook Book = new();
        public readonly MesoMarketBook Meso;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<string> Shown = new();
        public readonly List<Item> Bag = new();
        public readonly HashSet<long> Locked = new();
        public readonly BlackMarketDialogController C;
        public readonly GameTables Tables;
        public readonly ItemData Data;
        public UiHost Host;
        public long Mesos = 1_000_000_000_000, Ms = 100_000, Now = 50;

        public Rig(Action<Rig> before = null)
        {
            var packs = TestData.Packs(DataSets.Dir());
            Tables = GameTables.Shared(packs, "en");
            for (int id = 20000001; id < 20000500 && Data == null; id++) if (Tables.Items.Get(id) is { SlotMax: >= 30 } d) Data = d;
            if (Data == null) Assert.Ignore("no stackable item found");
            Book.Send = Sent.Add;
            Book.Common = id => Words.TryGetValue(id, out var w) ? w : $"#{id:x}";
            Book.CommonKey = k => "$" + k;
            Book.ItemName = id => $"item{id}";
            Book.ItemData = Tables.Items;
            Book.Mesos = () => Mesos;
            Book.FindItem = uid => Bag.Find(i => i.Uid == uid);
            Meso = new MesoMarketBook
            {
                Send = Sent.Add, CommonKey = k => "$" + k, Common = id => Words.TryGetValue(id, out var w) ? w : $"#{id:x}", Mesos = () => Mesos, BasePrice = () => Tables.MesoMarketBasePrice, ServerTime = () => Now,
            };
            Meso.OnMesoMarket(new MesoMarketMessage.Limits(new MesoMarketLimits(0.1f, 0.2f, 500, 3, 2, 4, 2, 50, 100, 1000)));
            C = new BlackMarketDialogController(Book)
            {
                MesoBook = Meso, ShowBox = Boxes.Add, ShowText = t => Shown.Add("box " + t), Notice = t => Shown.Add("notice " + t),
                ShowTerms = (_, _, _, cb) => { Boxes.Add(new MessageBoxData(0) { Msg = "terms", Callback = cb }); return Boxes[^1]; },
                CloseBox = b => Boxes.Remove(b), StaysRegistrable = i => !Locked.Contains(i.Uid),
                AgreeTerms = _ => { }, ServerTime = () => Now, OwnAccountId = () => 77, Table = Tables.BlackMarket, Milliseconds = () => Ms,
                FeatureEnabled = id => id is 0x15 or 0xf3 or 0x2e,
            };
            Book.Dialog = () => C;
            before?.Invoke(this);
            Open();
        }

        public BlackMarketWindow W => (BlackMarketWindow)C.Native;
        public BlackMarketWindowHost Drawn;

        public void Open()
        {
            C.Native = null;
            Drawn = new BlackMarketWindowHost(C);
            (Drawn.Player.StageW, Drawn.Player.StageH) = (1920, 1080);
            Host = new UiHost(Drawn.Player, C, new UiModel(Tables) { HasLocalPlayer = true });
            Assert.That(Host.Load(), Is.True);
            Sent.Clear();
        }

        /// <summary>Time goes by, in frames.</summary>
        public void Pass(int ms) { for (int i = 0; i < ms; i += 100) { Ms += 100; C.Process(); } }

        public BlackMarketProduct Product(long id, int count = 1, long seller = 5, long expire = 100) => new()
        {
            Id = id, Count = count, UnitPrice = 1000, ListedTime = 10, ExpireTime = expire, ItemId = Data.Id, SellerAccountId = seller,
            Item = new EquipItem { Id = Data.Id, Uid = id * 10, Rarity = 1, Amount = count },
        };

        public void Search(params BlackMarketProduct[] found)
        {
            Pass(1200);
            W.PickSearch();
            Pass(1200);
            Assert.That(Take().OfType<BlackMarketSearchRequest>().Count(), Is.EqualTo(1), "one search");
            Book.OnBlackMarket(new BlackMarketMessage.SearchResult(found));
            C.ReplyReceived(4);
        }

        public void Own(params BlackMarketProduct[] own) => Book.OnBlackMarket(new BlackMarketMessage.OwnList(own));

        public long LayOut(int count)
        {
            var item = Item.Create(Tables.Items, Data.Id, 1);
            item.SetCountClamped(count);
            item.Uid = 700 + Bag.Count;
            Bag.Add(item);
            W.PickTab(true);
            C.RegisterFromBag(item, null);
            Sent.Clear();
            return item.Uid;
        }

        public void Say(int button) { var b = Boxes[^1]; Boxes.Clear(); b.Callback(button, b); }
        public void Count(int count) { var b = Boxes[^1]; Boxes.Clear(); b.ClickedTag = $"{b.ArgLong(0, 0)},{count}"; b.Callback(0, b); }
        public IOutPacket[] Take() { var s = Sent.ToArray(); Sent.Clear(); return s; }
        public void Type(MarketField f, string text) { W.PickField(f); W.Write(f, W.Typed(f, text)); }
        public void Click((double X, double Y, double W, double H) b) { Down(b); W.MouseUp(b.X + b.W / 2, b.Y + b.H / 2, false); }
        public void Down((double X, double Y, double W, double H) b) => W.MouseDown(b.X + b.W / 2, b.Y + b.H / 2);
        public static (double, double, double, double) RowButton(int row) =>
            (BlackMarketWindow.ListX + BlackMarketWindow.ButtonX, BlackMarketWindow.ListY + row * BlackMarketWindow.RowStep + BlackMarketWindow.ButtonY, BlackMarketWindow.ButtonWidth, BlackMarketWindow.ButtonHeight);
    }

    // ---- buying

    [Test, GameData]
    public void BuyingAsksOnceAndSendsOnce()
    {
        var r = new Rig();
        r.Search(r.Product(1), r.Product(2));
        r.Click(Rig.RowButton(1));
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty, "nothing before the answer");
        var box = r.Boxes[0];
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketBuyRequest(2, 1) }));
        box.Callback(0, box);
        r.Click(Rig.RowButton(0)); r.Click(Rig.RowButton(1));
        Assert.That((r.Sent.Count, r.Boxes.Count, r.W.Waiting, r.W.RowEnabled(0)), Is.EqualTo((0, 0, true, false)), "the answer is out: no other purchase");
        r.C.ReplyReceived(5);
        Assert.That((r.W.Waiting, r.W.RowEnabled(0)), Is.EqualTo((false, true)));
    }

    [Test, GameData]
    public void NoLeavesTheMarketAsItWas()
    {
        var r = new Rig();
        r.Search(r.Product(1));
        r.Click(Rig.RowButton(0));
        r.Say(1);
        Assert.That((r.Sent.Count, r.W.Waiting, r.W.RowCount), Is.EqualTo((0, false, 1)));
        r.Click(Rig.RowButton(0));
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "it can be tried again");
    }

    [Test, GameData]
    public void APileIsBoughtInPart()
    {
        var r = new Rig();
        r.Search(r.Product(1, 40));
        r.Click(Rig.RowButton(0));
        r.Count(7);
        Assert.That(r.Sent, Is.Empty, "the price of seven is asked first");
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketBuyRequest(1, 7) }));
        r.Book.OnBlackMarket(new BlackMarketMessage.Bought(1, 7) { Mode = 5 });
        r.C.ReplyReceived(5);
        Assert.That(r.W.GoodsAt(0).Price, Is.EqualTo("33,000"), "what is left costs less");
        Assert.That(r.W.Waiting, Is.False);
    }

    [Test, GameData]
    public void MesosThatAreSpentBeforeTheYesBuyNothing()
    {
        var r = new Rig();
        r.Search(r.Product(1));
        r.Click(Rig.RowButton(0));
        r.Mesos = 999;
        r.Say(0);
        Assert.That((r.Sent.Count, r.W.Waiting), Is.EqualTo((0, false)));
    }

    [Test, GameData]
    public void OwnSoldAndEndedGoodsAreNotBought()
    {
        var r = new Rig();
        r.Search(r.Product(1, seller: 77), r.Product(2, expire: 10), r.Product(3));
        r.Book.OnBlackMarket(new BlackMarketMessage.Bought(3, 1));
        Assert.That(r.W.GoodsAt(0).Mine, Is.True);
        for (int i = 0; i < 3; i++) r.Click(Rig.RowButton(i));
        Assert.That((r.Sent.Count, r.Boxes.Count), Is.EqualTo((0, 0)));
    }

    [Test, GameData]
    public void APressIsForTheGoodsItBeganOn()
    {
        var r = new Rig();
        r.Own(r.Product(1, seller: 77), r.Product(2, seller: 77));
        r.W.PickTab(true);
        r.Down(Rig.RowButton(1));
        r.Own(r.Product(2, seller: 77));
        var b = Rig.RowButton(1);
        r.W.MouseUp(b.Item1 + 5, b.Item2 + 5, false);
        b = Rig.RowButton(0);
        Assert.That((r.W.GoodsAt(0).Id, r.Boxes.Count, r.Take().OfType<BlackMarketCancelRequest>().Count()), Is.EqualTo((2L, 0, 0)), "other goods came under the mouse");
        r.Click(b);
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "a new press is for them");
    }

    // ---- selling

    [Test, GameData]
    public void TheWholePileNeverCostsMoreThanTheMarketTakes()
    {
        var r = new Rig();
        long uid = r.LayOut(30);
        long most = r.W.Setup.MaxPrice;
        r.Type(MarketField.Price, "99999999999999999999999");
        Assert.That((r.W.PriceEach, r.W.Total), Is.EqualTo((most, most)));
        r.Type(MarketField.Amount, "999");
        Assert.That(r.W.Pieces, Is.EqualTo(30), "no more than the pile holds");
        Assert.That(r.W.Total, Is.LessThanOrEqualTo(most).And.GreaterThan(most - 30));
        Assert.That(r.W.Text(MarketField.Price), Is.EqualTo(BlackMarketWindowState.Grouped(most / 30)));
        r.W.PickRegister(); r.W.PickRegister();
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketRegisterRequest(uid, most / 30, 30) }), "one listing for one yes");
        r.W.PickRegister();
        Assert.That((r.Sent.Count, r.Boxes.Count, r.W.RegisterEnabled), Is.EqualTo((0, 0, false)), "until the answer");
    }

    [Test, GameData]
    public void WhatTheTermsAskedForIsWhatIsSent()
    {
        var r = new Rig();
        long uid = r.LayOut(30);
        r.Type(MarketField.Price, "5000"); r.Type(MarketField.Amount, "3");
        r.W.PickRegister();
        r.Type(MarketField.Price, "1"); r.Type(MarketField.Amount, "30");
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketRegisterRequest(uid, 5000, 3) }));
    }

    [Test, GameData]
    public void ARefusedSaleKeepsWhatWasTyped()
    {
        var r = new Rig();
        r.LayOut(30);
        r.Type(MarketField.Price, "5000"); r.Type(MarketField.Amount, "3");
        r.W.PickRegister();
        r.Say(0);
        r.Book.OnBlackMarket(new BlackMarketMessage.Error(2, 6, 0, 0, 0) { Mode = 0 });
        Assert.That((r.W.Waiting, r.W.PriceEach, r.W.Pieces, r.W.RegisterEnabled), Is.EqualTo((false, 5000L, 3, true)));
    }

    [Test, GameData]
    public void ALowPriceOrNoItemSendsNothing()
    {
        var r = new Rig();
        r.W.PickTab(true);
        Assert.That(r.W.Editable(MarketField.Price), Is.False);
        r.W.PickRegister();
        r.LayOut(30);
        r.W.PickRegister();
        r.Type(MarketField.Price, (r.W.Setup.MinPrice - 1).ToString());
        r.W.PickRegister();
        Assert.That((r.Sent.Count, r.Boxes.Count, r.Shown.Count), Is.EqualTo((0, 0, 2)), "a price of 0, and one under the least");
    }

    [Test, GameData]
    public void TheFieldsHoldOnlyWhatTheyMay()
    {
        var r = new Rig();
        r.LayOut(30);
        r.Type(MarketField.Price, "1,2x3");
        Assert.That(r.W.Text(MarketField.Price), Is.EqualTo("123"));
        r.Type(MarketField.Amount, "");
        r.W.PickField(MarketField.Price);
        Assert.That(r.W.Pieces, Is.EqualTo(1), "an emptied amount is one again");
        r.W.PickTab(false);
        r.Type(MarketField.MinLevel, "250");
        Assert.That(r.W.Text(MarketField.MinLevel), Is.EqualTo(r.W.Setup.LevelCap.ToString()));
        r.Type(MarketField.MaxLevel, "");
        Assert.That(r.W.Query().MaxLevel, Is.Zero, "any");
    }

    [Test, GameData]
    public void OwnGoodsAreTakenBackOnce()
    {
        var r = new Rig();
        r.Own(r.Product(4, seller: 77), r.Product(5, seller: 77));
        r.W.PickTab(true);
        r.Click(Rig.RowButton(0));
        long id = r.W.IdAt(0);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Say(0);
        Assert.That(r.Take(), Is.EqualTo(new[] { new BlackMarketCancelRequest(id) }));
        r.Click(Rig.RowButton(1));
        Assert.That((r.Sent.Count, r.Boxes.Count), Is.EqualTo((0, 0)));
        r.Book.OnBlackMarket(new BlackMarketMessage.OwnRemoved(id, 0) { Mode = 3 });
        r.C.ReplyReceived(3);
        Assert.That((r.W.Waiting, r.W.RowCount, r.W.IdAt(0) != id), Is.EqualTo((false, 1, true)));
    }

    [Test, GameData]
    public void TheRightButtonBuysButTakesNothingBack()
    {
        var r = new Rig();
        r.Search(r.Product(1));
        double x = BlackMarketWindow.ListX + 300, y = BlackMarketWindow.ListY + 10;
        r.W.RightDown(x, y); r.W.RightUp(x, y);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.Say(1);
        r.Own(r.Product(4, seller: 77));
        r.W.PickTab(true);
        r.W.RightDown(x, y); r.W.RightUp(x, y);
        Assert.That(r.Boxes, Is.Empty);
        r.LayOut(3);
        x = BlackMarketWindow.SaleSlotX + 10; y = BlackMarketWindow.SaleSlotY + 10;
        r.W.RightDown(x, y); r.W.RightUp(x, y);
        Assert.That(r.W.Sale, Is.Null, "the item goes off the counter");
    }

    // ---- searching

    [Test, GameData]
    public void ASearchAsksForWhatTheWindowShows()
    {
        var r = new Rig();
        r.Type(MarketField.MinLevel, "60"); r.Type(MarketField.MaxLevel, "20");
        r.W.PickList(MarketList.Rank); r.W.PickRow(3);
        r.W.PickSearch(); r.W.PickSearch();
        r.Pass(1200);
        var c = r.Take().OfType<BlackMarketSearchRequest>().Single().Condition;
        Assert.That((c.MinLevel, c.MaxLevel, c.Rank, (int)c.OptionSearch, c.Page), Is.EqualTo((20, 60, 4, 0, 1)));
        Assert.That((r.W.Loading, r.W.SearchEnabled), Is.EqualTo((true, false)));
        r.Book.OnBlackMarket(new BlackMarketMessage.SearchResult(Array.Empty<BlackMarketProduct>()));
        r.C.ReplyReceived(4);
        Assert.That((r.W.Notice, r.W.SearchEnabled), Is.EqualTo((MarketNotice.Empty, true)));
    }

    [Test, GameData]
    public void TheFurtherConditionsCountOnlyWhileTheyShow()
    {
        var r = new Rig();
        r.W.PickDetails();
        r.W.PickList(MarketList.Option0); r.W.PickRow(2);
        r.Type(MarketField.Least0, "25");
        r.Type(MarketField.EnchantMin, "99"); r.Type(MarketField.EnchantMax, "5");
        var q = r.W.Query();
        Assert.That((q.Details, q.Wishes[0]?.Least, q.EnchantMin, q.EnchantMax), Is.EqualTo((true, (double?)25, 5, BlackMarketWindowState.EnchantCap)));
        Assert.That(r.W.RowTakes(MarketList.Option1, 2), Is.False, "the same stat twice");
        Assert.That(r.W.NameNeeded, Is.True);
        r.W.PickDetails();
        q = r.W.Query();
        Assert.That((q.Details, q.Wishes[0], q.EnchantMin, q.EnchantMax), Is.EqualTo((false, (MarketWish?)null, 0, -1)));
        r.W.PickDetails();
        Assert.That(r.W.Text(MarketField.Least0), Is.EqualTo("25"), "kept");
        r.W.PickReset();
        Assert.That((r.W.StatOf(0), r.W.Text(MarketField.Least0), r.W.Text(MarketField.EnchantMax)), Is.EqualTo(((MarketOption)null, "", "")));
    }

    [Test, GameData]
    public void ThePagesGoThroughTheAnswersAndAskForMore()
    {
        var r = new Rig();
        r.Search(Enumerable.Range(1, 70).Select(i => r.Product(i)).ToArray());
        Assert.That((r.W.PageNumber, r.W.CanGoBack, r.W.CanGoOn), Is.EqualTo((1, false, true)));
        for (int i = 0; i < 9; i++) r.W.PickPage(true);
        Assert.That((r.W.PageNumber, r.Sent.Count, r.W.IdAt(0)), Is.EqualTo((10, 0, 64L)));
        r.W.PickPage(true); r.W.PickPage(true);
        r.Pass(1200);
        Assert.That(r.Take().OfType<BlackMarketSearchRequest>().Single().Condition.Page, Is.EqualTo(11), "the server counts pages of seven");
        r.Book.OnBlackMarket(new BlackMarketMessage.SearchResult(new[] { r.Product(71) }));
        r.C.ReplyReceived(4);
        Assert.That((r.W.PageNumber, r.W.IdAt(0), r.W.CanGoOn), Is.EqualTo((11, 71L, false)));
    }

    [Test, GameData]
    public void EachColumnKeepsItsDirection()
    {
        var r = new Rig();
        r.Search(r.Product(1));
        var asked = new List<string>();
        foreach (string column in new[] { "level", "level", "price", "level", "price" })
        {
            r.W.PickSort(column);
            r.Pass(1200);
            asked.Add(r.Take().OfType<BlackMarketSearchRequest>().Single().Condition.Sort.ToString("x"));
            r.Book.OnBlackMarket(new BlackMarketMessage.SearchResult(new[] { r.Product(1) }));
            r.C.ReplyReceived(4);
        }
        Assert.That(asked, Is.EqualTo(new[] { "b", "c", "16", "b", "15" }));
    }

    // ---- the window

    [Test, GameData]
    public void EscapeClosesAListFirst()
    {
        var r = new Rig();
        r.W.PickList(MarketList.Job);
        Assert.That(r.C.EscapeKey(), Is.True);
        Assert.That((r.W.OpenList, r.C.IsClosed), Is.EqualTo((MarketList.None, false)));
    }

    [Test, GameData]
    public void GoodsThatAreSoldOutSaySoAndSendNothing([Values] bool boughtUpHere)
    {
        var r = new Rig();
        r.Search(r.Product(1, boughtUpHere ? 1 : 0));
        if (boughtUpHere) r.Book.OnBlackMarket(new BlackMarketMessage.Bought(1, 1) { Mode = 5 });
        r.Shown.Clear();
        Assert.That((r.W.GoodsAt(0)!.State, r.W.RowEnabled(0)), Is.EqualTo((4, true)), "the original's button stays");
        r.W.PickButton(0);
        Assert.That((r.Shown.Count, r.Boxes.Count, r.Sent.Count, r.W.Waiting), Is.EqualTo((1, 0, 0, false)));
    }

    [Test, GameData]
    public void TabGoesThroughTheFieldsThatShow()
    {
        var r = new Rig();
        r.W.PickField(MarketField.Name);
        var way = new List<MarketField>();
        for (int i = 0; i < 4; i++) { r.W.Key(false); way.Add(r.W.Focused); }
        Assert.That(way, Is.EqualTo(new[] { MarketField.MinLevel, MarketField.MaxLevel, MarketField.MaxLevel, MarketField.MaxLevel }));
        r.W.PickDetails();
        r.W.PickField(MarketField.MaxLevel);
        r.W.Key(false);
        Assert.That(r.W.Focused, Is.EqualTo(MarketField.Least0), "a value may be typed before its stat is picked");
        for (int i = 0; i < 3; i++) r.W.Key(false);
        Assert.That(r.W.Focused, Is.EqualTo(MarketField.EnchantMin));
    }

    [Test, GameData]
    public void AWindowInThePlaceOfAnotherShowsTheSamePage()
    {
        var r = new Rig();
        r.Own(r.Product(4, seller: 77));
        r.W.PickTab(true);
        r.C.BeforeReplaced();
        r.Open();
        Assert.That((r.W.Page, r.W.RowCount), Is.EqualTo((1, 1)));
    }

    [Test, GameData]
    public void MesosAreBoughtAndTakenBackOnce()
    {
        var r = new Rig();
        MesoMarketProduct P(long id, bool mine) => new() { Id = id, Meso = Tables(r)[0], Price = 40, CreateTime = 10, ExpireTime = 100, Own = mine };
        r.W.PickGoods(true);
        r.Pass(200);
        r.W.PickMesoSearch();
        r.Meso.OnMesoMarket(new MesoMarketMessage.MarketList(new[] { P(1, false), P(2, false) }) { Mode = 7 });
        r.Take();
        r.W.PickButton(1); r.W.PickButton(1);
        var box = r.Boxes[^1];
        Assert.That(r.Sent, Is.Empty);
        r.Boxes.Clear();
        box.Callback(0, box); box.Callback(0, box);
        Assert.That(r.Take(), Has.Length.EqualTo(1));
        r.W.PickButton(0);
        Assert.That(r.Boxes, Is.Empty, "until the answer");

        static IReadOnlyList<long> Tables(Rig r) => r.Tables.MesoMarketProductUnit.Select(u => (long)u).ToList();
    }

    [Test, GameData]
    public void AWindowInThePlaceOfAnotherKeepsWhatWasFilledIn()
    {
        var r = new Rig();
        r.W.PickList(MarketList.Kind); r.W.PickRow(1);
        r.W.PickDetails();
        r.W.PickList(MarketList.Option0); r.W.PickRow(2);
        r.Type(MarketField.MinLevel, "20");
        r.Type(MarketField.Least0, "7");
        r.Search();
        var kept = r.W.Fill;
        r.C.BeforeReplaced();
        r.Open();
        Assert.That(r.W.Text(MarketField.MinLevel), Is.Not.EqualTo("20"));
        r.W.Fill = kept;
        Assert.That((r.W.Text(MarketField.MinLevel), r.W.Text(MarketField.Least0), r.W.PickedIn(MarketList.Kind), r.W.PickedIn(MarketList.Option0), r.W.Details), Is.EqualTo(("20", "7", 1, 2, true)));
    }

    /// <summary>The words of an amount from a billion on: their unit "{3}B" has its number.</summary>
    [Test]
    public void ABillionHasItsNumberInWords() =>
        Assert.That(NumberText.NumberString("5000000000", static key => key + " {3}B", 2), Is.EqualTo("s_number_string_1000 5B"));
}
