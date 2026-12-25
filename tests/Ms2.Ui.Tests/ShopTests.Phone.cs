using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The shop laid out for fingers (<see cref="PhoneShopWindow"/>) over its real controller, and over the bag's real one while it
/// sells: whatever costs or gives money is sent once and only as it was shown.</summary>
public partial class ShopTests
{
    sealed class Stall
    {
        public PhoneShopWindow W;
        public ShopController C;
        public InventoryController Bag;
        public ItemBook Book;
        public UiModel Model;
        public UiHost Host;
        public PhoneShopHost Shell;
        public readonly List<IOutPacket> Packets = new();
        public readonly List<string> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public double Now;
        public int BagsShut;

        public Stall(ShopProduct[] goods = null, int type = 0, PhoneScreen? on = null, double text = 1, Action<ShopInfo> head = null, UiModel model = null, Func<string, string> words = null)
        {
            Packs();
            Model = model ?? NewModel();
            (Model.Player.Mesos, Model.Player.StarPointEvent) = (1_000_000, true);
            (Model.Tables.ShopBuyConfirmPrice, Model.Tables.ShopSellConfirmPrice) = (1500, 10_000);
            goods ??= Cheap();
            C = new ShopController { Categories = new ShopCategoryTable(Packs()), Npcs = new Ms2.Formats.World.NpcTable(Packs()), Send = Packets.Add };
            (C.SystemNotice, C.ShowBox) = (Notices.Add, Boxes.Add);
            var header = Header();
            (header.ShopType, header.ProductCount) = (type, (ushort)goods.Length);
            head?.Invoke(header);
            C.ReadShopInfo(header);
            Load(Window(on ?? PhonePartsTests.Phone, text), words);
            C.ReadProducts(goods);
            Run();
        }

        PhoneShopWindow Window(PhoneScreen s, double text = 1)
        {
            var w = new PhoneShopWindow(new PhoneKit(new PhoneMetrics(s, PhoneShopWindow.LayoutWidth, text), new PhonePartsTests.Letters()), C) { Clock = () => Now };
            w.OpenBag = () => OpenBag(w);
            w.ShutBag = () => { if (w.Bag is { } b && !b.Controller.IsClosed) { BagsShut++; b.Controller.CloseAtOnce(); } };
            return w;
        }

        void Load(PhoneShopWindow w, Func<string, string> words = null)
        {
            W = w;
            Shell = new PhoneShopHost(C, w);
            w.SearchMoved = Shell.PlaceSearch;
            (Shell.Player.StageW, Shell.Player.StageH) = (1280, 720);
            Shell.Player.Translate = words ?? Words;
            Host = new UiHost(Shell.Player, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", Shell.Player.RT.Errors));
        }

        static string Words(string key) => key.Contains("_ms2godot_") && Ms2.Formats.World.GameStrings.OwnFlashText.TryGetValue(key, out string own) ? own : key.TrimStart('$');

        void OpenBag(PhoneShopWindow w)
        {
            Book ??= NewBook();
            Bag = new InventoryController { View = new InventoryView(Book), Shop = () => C };
            var host = new PhoneShopBagHost(Bag);
            w.ShowBag(host.Bag);
            var bag = Bag;
            Bag.Unloaded += () => { host.Release(); w.BagGone(host.Bag); };
            (host.Player.StageW, host.Player.StageH) = (1280, 720);
            host.Player.Translate = k => k.TrimStart('$');
            Assert.That(new UiHost(host.Player, Bag, Model).Load(), Is.True);
            for (int i = 0; i < 5; i++) { host.Player.Tick(); bag.Process(); }
        }

        /// <summary>The screen changes: the same controller gets a window made for the new one.</summary>
        public void Turn(PhoneScreen to, int times = 1)
        {
            var w = W;
            for (int i = 0; i < times; i++)
            {
                var old = w;
                w = Window(to);
                w.Follow(old);       // more than once: the screen changed again before the window was drawn
            }
            Host.Unload();
            Shell.Release();
            Load(w);
            Run();
        }

        public void Run()
        {
            for (int i = 0; i < 5; i++) { Shell.Player.Tick(); C.Process(); }
            W.Watch(2);
            W.Settle();
            Assert.That(Shell.Player.RT.Errors, Is.Empty);
        }

        public PhonePart Part(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name) ?? area.List?.Parts.FirstOrDefault(q => q.Name == name);
            Assert.That(p, Is.Not.Null, $"{name} in {area.Name}: {string.Join(", ", area.Parts.Concat(area.List?.Parts ?? new()).Select(q => q.Name))}");
            return p;
        }
        public PhonePart Main => Part(W.Details, "main");

        public void Tap(PhoneArea area, string name, int times = 1)
        {
            var p = Part(area, name);
            bool still = area.Parts.Contains(p);
            if (!still) area.List.Show(p);
            var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            for (int i = 0; i < times; i++) TapAt(b.X + b.W / 2.0, b.Y + b.H / 2.0, 0.05);
            Now++;
        }
        public void TapAt(double x, double y, double after)
        {
            W.MouseDown(x, y);
            W.MouseUp(x, y, false);
            Now += after;
            W.Settle();
        }

        public void Choose(int serial) => Tap(W.Goods, "goods 0 " + serial);
        public string Sent()
        {
            string s = string.Join(" ", Packets.Select(p => p switch
            {
                ShopBuyRequest b => $"buy {b.Serial}x{b.Quantity}", ShopSellRequest o => $"sell {o.ItemUid}x{o.Count}", ShopRepurchaseRequest r => $"back {r.Serial}",
                ShopResetListRequest r => $"restock {r.ResetPrice}", _ => p.GetType().Name,
            }));
            Packets.Clear();
            return s;
        }
        public void Bought() { C.ReadPurchaseResult(new ShopPurchaseResult(11400003, 1, 100, 1, false)); Run(); }
        /// <summary>The bag loses what was sold.</summary>
        public void Sold(long uid) { Book.Apply(new ItemMessage.Remove(uid)); Run(); }
        public string Question => W.PopupName == "question" ? string.Join("\n", W.Popup.List.Parts.Select(p => p.Texts[0].Text)) : null;
        public IEnumerable<string> Texts(PhoneArea area) { W.Settle(); return area.Parts.Concat(area.List?.Parts ?? new()).SelectMany(p => p.Texts).Select(t => t.Text); }
    }

    static ShopProduct[] Cheap() =>
    [
        new() { Serial = 11, ItemId = 11400003, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CL" },
        new() { Serial = 12, ItemId = 11400012, Rarity = 1, Price = 5000, OriginalPrice = 9000, Count = 1, Categories = "CL" },
        StackableProduct() with { Serial = 13, Categories = "CP" },
        new() { Serial = 14, ItemId = 11400014, Rarity = 1, Price = 100, OriginalPrice = 100, Count = 1, Categories = "CL", Limit = 2, Bought = 2 },
        new() { Serial = 15, ItemId = 11500006, Rarity = 1, Price = 90_000_000, OriginalPrice = 90_000_000, Count = 1, Categories = "CL" },
        new() { Serial = 16, ItemId = 11600002, Rarity = 1, Currency = 1, CurrencyItemId = 30000001, IconTag = "honor", Price = 3, OriginalPrice = 3, Count = 1, Categories = "CL" },
        new() { Serial = 17, ItemId = 11700027, Rarity = 1, Currency = 3, Price = 30, OriginalPrice = 30, Count = 1, Categories = "CL" },
    ];

    // a plain thing, a rare one and a stack
    static ItemBook NewBook()
    {
        var b = new ItemBook { TabOf = id => id >= 20000000 ? 3 : 0, BaseSlots = _ => 48 };
        b.Apply(new ItemMessage.LoadTab(0, new[]
        {
            new EquipItem { Id = 11300001, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 }, new EquipItem { Id = 13000003, Uid = 2, InventorySlot = 5, Amount = 1, Rarity = 4 },
        }));
        b.Apply(new ItemMessage.LoadTab(3, new[] { new EquipItem { Id = 20000028, Uid = 3, InventorySlot = 0, Amount = 7, Rarity = 1 } }));
        return b;
    }

    [Test, GameData]
    public void APhonesShopBuysOnceWithItsButtonOnly()
    {
        var s = new Stall();
        s.Choose(11);
        s.Tap(s.W.Goods, "goods slot " + s.W.ChosenRow, 2);
        Assert.That(s.Sent(), Is.Empty, "a tap on the goods chooses");
        Assert.That(s.Main.Why, Is.Null);
        s.Tap(s.W.Details, "main", 3);
        Assert.That(s.Sent(), Is.EqualTo("buy 11x1"), "three taps");
        Assert.That(s.Main.Why, Is.Not.Null, "the button waits for the answer");
        s.Tap(s.W.Goods, "tab 1");
        s.Choose(12);
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.Empty, "nothing goes out before the answer");
        Assert.That(s.W.PopupName, Is.Null);
        s.Bought();
        Assert.That(s.Main.Why, Is.Null);
        s.Choose(11);
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.EqualTo("buy 11x1"));
        s.C.ReadShopError(new ShopError(15, 4, 0));
        s.Run();
        Assert.That(s.Notices, Has.Count.EqualTo(1), "the refusal is told once");
        Assert.That(s.Main.Why, Is.Null, "and the button takes another try");
        Assert.That(s.Boxes, Is.Empty, "no box of the desktop's");
    }

    [Test, GameData]
    public void APhonesShopAsksBeforeMuchMoneyAndSendsOnlyOnYes()
    {
        var s = new Stall();
        s.Choose(12);
        s.Tap(s.W.Details, "main", 2);
        Assert.That(s.Question, Does.Contain("5,000"), "the question names the price");
        Assert.That(s.Sent(), Is.Empty);
        s.Tap(s.W.Popup, "no");
        Assert.That((s.W.PopupName, s.Sent()), Is.EqualTo(((string)null, "")));
        s.Tap(s.W.Details, "main");
        Assert.That(s.C.EscapeKey(), Is.True);
        Assert.That((s.W.PopupName, s.C.IsClosed, s.Sent()), Is.EqualTo(((string)null, false, "")), "back closes the question alone");
        s.Tap(s.W.Details, "main");
        Assert.That(s.C.OnEnterKey(), Is.False, "the Enter key answers nothing");
        Assert.That((s.W.PopupName, s.Sent()), Is.EqualTo(("question", "")));
        s.Tap(s.W.Popup, "yes", 3);
        Assert.That(s.Sent(), Is.EqualTo("buy 12x1"));
        Assert.That(s.W.PopupName, Is.Null);
    }

    [Test, GameData]
    public void AQuestionOfThePhonesShopGoesOnlyThroughAsItWasAsked()
    {
        var s = new Stall();
        void Ask(int serial) { s.Choose(11); s.Choose(serial); s.Tap(s.W.Details, "main"); Assert.That(s.Question, Is.Not.Null); }
        Ask(12);
        s.Model.Player.Mesos = 10;
        s.Tap(s.W.Popup, "yes");
        Assert.That(s.Sent(), Is.Empty, "the money went while it was asked");
        s.Run();
        Assert.That(s.Main.Why, Is.Not.Null);
        s.Model.Player.Mesos = 1_000_000;
        s.Run();
        Assert.That(s.Main.Why, Is.Null, "the money is back");
        Ask(12);
        s.C.Products(0)[12].Record.Price = 6000;
        s.Tap(s.W.Popup, "yes");
        Assert.That(s.Sent(), Is.Empty, "the price is another one");
        s.C.Products(0)[12].Record.Price = 5000;
        s.Run();
        Ask(12);
        s.C.ReadShopInfo(Header() with { ProductCount = 1 });
        s.C.ReadProducts([Cheap()[0]]);
        s.Tap(s.W.Popup, "yes");
        Assert.That(s.Sent(), Is.Empty, "it is not sold any more");
    }

    [Test, GameData]
    public void WhatCannotBeBoughtHasAGreyButtonWithTheReasonAndARedPrice()
    {
        var s = new Stall();
        foreach (var (serial, money) in new[] { (14, false), (15, true), (16, true), (17, true) })
        {
            s.Choose(serial);
            var main = s.Main;
            Assert.That(main.Why, Is.Not.Null.And.Not.Empty.And.Not.Contain("<"), "why not " + serial);
            uint color = s.Part(s.W.Details, "price").Texts.First(t => t.Text.Any(char.IsDigit)).Color;
            Assert.That(color, Is.EqualTo(money ? PhoneKit.Bad : PhoneKit.White), "the price of " + serial);
            s.Tap(s.W.Details, "main");
            Assert.That((s.Sent(), s.W.PopupName, s.Boxes.Count, s.Notices.Count), Is.EqualTo(("", (string)null, 0, 0)), "a tap on " + serial);
        }
    }

    [Test, GameData]
    public void ThePhonesShopBuysTheAmountThatIsShownWithItsTotal()
    {
        var s = new Stall();
        s.Choose(13);
        string Total() => s.Part(s.W.Details, "price").Texts.First(t => t.Text.Any(char.IsDigit)).Text;
        Assert.That(Total(), Is.EqualTo("100"));
        s.Tap(s.W.Details, "fewer");
        Assert.That(s.W.Count, Is.EqualTo(1));
        s.Tap(s.W.Details, "one more", 3);
        Assert.That((s.W.Count, Total()), Is.EqualTo((4, "400")));
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.EqualTo("buy 13x4"));
        s.Bought();
        // the largest amount the money reaches, and the question for its total
        s.Model.Player.Mesos = 2550;
        s.Run();
        s.Tap(s.W.Details, "most");
        Assert.That((s.W.Count, Total()), Is.EqualTo((25, "2,500")));
        s.Tap(s.W.Details, "one more");
        Assert.That(s.Main.Why, Is.Not.Null, "one more than the money reaches");
        s.Tap(s.W.Details, "main");
        s.Tap(s.W.Details, "fewer");
        s.Tap(s.W.Details, "main");
        Assert.That(s.Question, Does.Contain("2,500"));
        s.Tap(s.W.Popup, "yes", 2);
        Assert.That(s.Sent(), Is.EqualTo("buy 13x25"));
        s.Bought();
        // the number asked for with digits: no takes nothing over, yes does
        s.Tap(s.W.Details, "amount");
        s.Tap(s.W.Popup, "7");
        s.Tap(s.W.Popup, "no");
        Assert.That(s.W.Count, Is.EqualTo(25));
        s.Tap(s.W.Details, "amount");
        s.Tap(s.W.Popup, "7");
        s.Tap(s.W.Popup, "yes");
        Assert.That((s.W.Count, Total(), s.Sent()), Is.EqualTo((7, "700", "")));
        s.Choose(11);
        s.Choose(13);
        Assert.That(s.W.Count, Is.EqualTo(1), "another thing begins with one");
    }

    [Test, GameData]
    public void ThePhonesShopBuysBackOnceAndRestocksOnlyOnYes()
    {
        var s = new Stall();
        s.C.ReadRepurchaseStart(2);
        s.C.ReadRepurchaseAdd([Cheap()[0] with { Serial = 501 }, Cheap()[1] with { Serial = 502 }]);
        s.Run();
        ((IShopWindow)s.W.Shop).SetNew(1, true);
        Assert.That(s.Part(s.W.Goods, "tab 1").Dot, Is.True);
        s.Tap(s.W.Goods, "tab 1");
        Assert.That(s.Part(s.W.Goods, "tab 1").Dot, Is.False, "it is looked at");
        Assert.That(s.W.Group, Is.EqualTo(1));
        Assert.That(s.W.SearchBox.Empty, Is.True, "nothing to search");
        s.Choose(502);
        s.Tap(s.W.Details, "main", 2);
        Assert.That(s.Sent(), Is.EqualTo("back 502"));
        s.C.ReadRepurchaseRemoval(502);
        s.Bought();
        Assert.That(s.W.ChosenRow, Is.EqualTo(-1), "what was bought back is not chosen any more");
        Assert.That(s.W.Details.Find("main"), Is.Null);
        s.Tap(s.W.Goods, "tab 0");
        Assert.That(s.Part(s.W.Goods, "restock").Label, Does.StartWith("1,000"), "the price stands on the button");
        s.Tap(s.W.Goods, "restock", 2);
        Assert.That(s.Question, Does.Contain("1,000"));
        s.Tap(s.W.Popup, "no");
        Assert.That(s.Sent(), Is.Empty);
        s.Tap(s.W.Goods, "restock");
        Assert.That(s.C.EscapeKey(), Is.True);
        Assert.That(s.Sent(), Is.Empty);
        s.Tap(s.W.Goods, "restock");
        s.Tap(s.W.Popup, "yes", 2);
        Assert.That(s.Sent(), Is.EqualTo("restock 1000"));
        Assert.That(s.Part(s.W.Goods, "restock").Why, Is.Not.Null, "it waits for the new goods");
        s.C.ReadResetResult(new ShopResetResult(true, 0, 0));
        s.C.ReadShopInfo(Header());
        s.C.ReadProducts(Products());
        s.C.ReadPurchaseResult(new ShopPurchaseResult(0, 0, 0, 1, false));
        s.Model.Player.Mesos = 999;
        s.Run();
        Assert.That(s.Part(s.W.Goods, "restock").Why, Is.Not.Null, "the money is short");
        s.Tap(s.W.Goods, "restock");
        Assert.That((s.W.PopupName, s.Sent()), Is.EqualTo(((string)null, "")));
    }

    [Test, GameData]
    public void ThePhonesShopSellsFromTheBagInsideIt()
    {
        var s = new Stall();
        s.Tap(s.W.Goods, "tab sell");
        Assert.That(s.W.Selling, Is.True);
        Assert.That(s.W.Bag.Slots, Is.EqualTo(48));
        s.Tap(s.W.Goods, "slot 0", 2);
        Assert.That(s.Sent(), Is.Empty, "a tap on a slot chooses");
        s.Tap(s.W.Details, "main", 3);
        Assert.That(s.Sent(), Is.EqualTo("sell 1x1"), "three taps");
        Assert.That(s.Main.Why, Is.Not.Null, "it waits for the bag");
        s.Sold(1);
        Assert.That(s.W.ChosenSlot, Is.EqualTo(-1));
        Assert.That(s.W.Details.Find("main"), Is.Null);
        // the stack: all of it, or less
        int tab = Enumerable.Range(0, s.W.Bag.Tabs.Count).First(i => s.W.Bag.Tabs[i].Tab == 3);
        s.Tap(s.W.Kinds, "category " + tab);
        Assert.That((s.W.Bag.Tab, s.W.Kinds.Find("category " + tab).Look), Is.EqualTo((tab, PhoneLook.CellOn)), "the category picked is the yellow one");
        s.Tap(s.W.Kinds, "category 0");
        Assert.That((s.W.Bag.Tab, s.Bag.View.Tab), Is.EqualTo((0, 0)), "and back again");
        s.Tap(s.W.Kinds, "category " + tab);
        s.Tap(s.W.Goods, "slot 0");
        Assert.That(s.W.Count, Is.EqualTo(7));
        s.Tap(s.W.Details, "fewer", 2);
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.EqualTo("sell 3x5"));
        // no answer: the button comes back after a while
        s.Now += 10;
        s.Run();
        Assert.That(s.Main.Why, Is.Null);
        s.Tap(s.W.Goods, "tab 0");
        Assert.That((s.W.Selling, s.W.Bag, s.BagsShut), Is.EqualTo((false, (PhoneShopBag)null, 1)), "the bag goes with its tab");
        Assert.That(s.Bag.IsClosed, Is.True);
        Assert.That(s.W.Shop.Rows, Is.Not.Empty);
    }

    [Test, GameData]
    public void ThePhonesShopAsksBeforeItSellsSomethingRare()
    {
        var s = new Stall(words: k => k == "$s_meratmarket_text_register_sellprice" ? "Sale Price :" : k.TrimStart('$'));
        s.Tap(s.W.Goods, "tab sell");
        s.Tap(s.W.Goods, "slot 5");
        s.Tap(s.W.Details, "main", 2);
        Assert.That(s.Question, Is.Not.Null.And.Not.Contain("<"));
        Assert.That(s.Question, Does.Contain("Sale Price: ").And.Not.Contain("Sale Price :"), "the client's own word, whose text ends in a colon in some languages");
        s.Tap(s.W.Popup, "no");
        s.Tap(s.W.Details, "main");
        Assert.That(s.C.EscapeKey(), Is.True);
        Assert.That((s.Sent(), s.W.Selling, s.C.IsClosed), Is.EqualTo(("", true, false)));
        s.Tap(s.W.Details, "main");
        s.Tap(s.W.Popup, "yes", 2);
        Assert.That(s.Sent(), Is.EqualTo("sell 2x1"));
        s.Now += 10;
        s.Run();
        s.Tap(s.W.Details, "main");
        s.Sold(2);
        if (s.W.PopupName != null) s.Tap(s.W.Popup, "yes");
        Assert.That(s.Sent(), Is.Empty, "it went while it was asked");
    }

    [Test, GameData]
    public void TheWornThingsTabShowsItsOwnPicture()
    {
        var s = new Stall();
        s.C.Wearer = () => new Ms2.Net.Packets.PcInfo { IsLocal = true, JobGroup = 10, Level = 50, Equips = new List<EquipItem> { new() { Id = 11400012, Uid = 91, Rarity = 1, Amount = 1, Slot = EquipSlot.CL } } };
        string Picture(string of)
        {
            Assert.That(s.Part(s.W.Details, "details picture").Binding, Is.EqualTo(of));
            var members = new List<(string, object)>();
            var look = new BagSlotLook();
            look.Read(of == PhoneShopWindow.EquippedKey && s.W.WornMembers(members) ? members : of == PhoneShopWindow.ChosenKey ? s.W.Shop.Rows[s.W.ChosenRow].Members : null);
            return look.Icon;
        }
        s.Choose(11);
        string own = Picture(PhoneShopWindow.ChosenKey);
        s.Tap(s.W.Details, "equipped");
        string worn = Picture(PhoneShopWindow.EquippedKey);
        Assert.That(worn, Is.Not.Null.And.Not.EqualTo(own));
        s.Choose(12);
        Assert.That(Picture(PhoneShopWindow.ChosenKey), Is.EqualTo(worn), "the one worn is sold here too");
    }

    [Test, GameData]
    public void TheMoneyOfThePhonesShopStaysInItsPlace()
    {
        var s = new Stall(new[] { Products()[0], new ShopProduct { Serial = 17, ItemId = 11700027, Rarity = 1, Currency = 3, Price = 30, OriginalPrice = 30, Count = 1, Categories = "CL" } });
        string Shown() => string.Join(" ", s.W.Bar.Parts.Where(p => p.Name.StartsWith("money")).SelectMany(p => p.Texts).Select(t => t.Text));
        s.W.Settle();
        string before = Shown();
        Assert.That(before, Is.Not.Empty);
        foreach (var row in s.W.Shop.Rows.ToArray()) { s.Choose(row.Serial); s.Run(); Assert.That(Shown(), Is.EqualTo(before)); }
    }

    [Test, GameData]
    public void AShopThatOnlySellsHasNoSellTabOnAPhone()
    {
        var s = new Stall(head: h => h.SellOnly = true);
        s.W.Settle();
        Assert.That(s.W.Goods.Find("tab sell"), Is.Null);
        s.W.Sell();
        Assert.That((s.W.Selling, s.Bag), Is.EqualTo((false, (InventoryController)null)));
    }

    /// <summary>Every form in each of the phone sizes and text sizes, with all its goods: chosen one after another, nothing fails, no text is a key.</summary>
    [Test, GameData]
    public void EveryFormOfTheShopOpensOnAPhone([Values(0, 1, 2, 3, 4)] int type, [Values(100, 150)] int text)
    {
        foreach (var screen in new[] { PhonePartsTests.Phone, new PhoneScreen(2400, 1080, 393, Left: 80), new PhoneScreen(1280, 720, 267) })
        {
            var s = new Stall(ThirtyTwo(), type, screen, text / 100.0, words: _ => "word");
            Assert.That(s.W.Capsules, Is.EqualTo(type == 4));
            Assert.That(s.W.Shop.Rows, Is.Not.Empty);
            foreach (var r in s.W.Shop.Rows.ToArray())
            {
                s.W.Choose(r.Kind, r.Serial);
                foreach (var a in new[] { s.W.Details, s.W.Goods, s.W.Kinds })
                    foreach (string t in s.Texts(a)) Assert.That(t, Does.Not.Contain("s_").And.Not.Contain("<"), a.Name);
                foreach (var p in s.W.Details.Parts.Where(p => p.Tap != null))
                    Assert.That(Math.Min(p.Box.W, p.Box.H), Is.AtLeast((int)(7 * screen.Dpi / 25.4)), p.Name);
            }
        }
    }

    [Test, GameData]
    public void ThePhonesShopKeepsItsPlaceOnAChangedScreen()
    {
        var s = new Stall();
        s.Choose(13);
        s.Tap(s.W.Details, "one more", 2);
        s.Turn(new PhoneScreen(1280, 720, 267));
        Assert.That((s.W.ChosenRow >= 0, s.W.Count, s.W.Shop.Rows.Count), Is.EqualTo((true, 3, Cheap().Length)));
        s.Tap(s.W.Details, "main");
        Assert.That(s.Sent(), Is.EqualTo("buy 13x3"));
        s.Bought();
        s.Tap(s.W.Goods, "tab sell");
        s.Turn(PhonePartsTests.Phone);
        Assert.That(s.W.Selling, Is.True);
        Assert.That(s.W.Bag.Slots, Is.EqualTo(48));
        Assert.That(s.Bag.IsClosed, Is.False);
    }

    [Test, GameData]
    public void TheSearchOfThePhonesShopGoesOnWhereItWasOnAChangedScreen()
    {
        var s = new Stall();
        s.W.Shop.SearchChanged("boots");
        s.Turn(new PhoneScreen(1280, 720, 267));
        Assert.That((s.W.Shop.SearchText, s.Shell.Search.text, s.Shell.Search.caretIndex), Is.EqualTo(("boots", "boots", 5)));
    }

    [Test, GameData]
    public void AScreenThatChangesTwiceAtOnceLosesNothing()
    {
        var s = new Stall();
        s.W.Shop.SearchChanged("boots");
        s.Turn(new PhoneScreen(1280, 720, 267), 2);
        Assert.That((s.W.Shop.SearchText, s.Shell.Search.text), Is.EqualTo(("boots", "boots")));
        s = new Stall();
        s.Tap(s.W.Goods, "tab sell");
        s.Turn(new PhoneScreen(1280, 720, 267), 2);
        Assert.That(s.W.Selling, Is.True);
    }

    [Test, GameData]
    public void AReleasedPhoneShopLeavesNoWindowInItsControllers()
    {
        var s = new Stall();
        s.Tap(s.W.Goods, "tab sell");
        s.Host.Unload();
        s.Shell.Release();
        Assert.That(s.C.Native, Is.Null);
        Assert.That(s.Bag.IsClosed, Is.True);
        Assert.That(s.Bag.Native, Is.Null);
    }

    [Test, GameData]
    public void AStillPhoneShopAllocatesNothing()
    {
        var s = new Stall();
        s.Choose(13);
        s.Run();
        for (int i = 0; i < 200; i++) { s.W.Watch(0.01); s.W.Settle(); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++) { s.W.Watch(0.001); s.W.Settle(); }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(200));
        // a second of it, with its looks at the money and the reasons
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) { s.W.Watch(0.01); s.W.Settle(); }
        TestContext.WriteLine("one second: " + (GC.GetAllocatedBytesForCurrentThread() - before) + " bytes");
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(4096));
    }
}
