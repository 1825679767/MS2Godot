using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The trade laid out for fingers, over the real controllers of the trade and of the bag inside it.</summary>
public partial class TradeWindowTests
{
    sealed class Phone
    {
        public PhonePlayerTradeWindow W;
        public readonly TradeDialogController C;
        public InventoryController Bag;
        public readonly ItemBook Book = new() { TabOf = id => id >= 20000000 ? 3 : 0, BaseSlots = _ => 48 };
        public readonly List<IOutPacket> Out = new();
        public readonly List<MessageBoxData> Boxes = new();
        readonly UiModel model;
        PhoneTradeHost shell;
        double now;

        public const int Gear = 0, Bound = 1;
        public bool Hidden;

        public Phone()
        {
            var packs = TestData.Packs(DataSets.Dir());
            model = new UiModel(new GameTables(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true, StreamerMode = () => Hidden };
            (model.Tables.TradeMinMeso, model.Tables.TradeMaxMeso) = (100, 1_000_000);
            static EquipItem Of(int id, long uid, short slot, int count, int rule) => new() { Id = id, Uid = uid, InventorySlot = slot, Amount = count, Rarity = 1, Transfer = new() { Rule = rule } };
            Book.Apply(new ItemMessage.LoadTab(0, new[] { Of(11300001, 1, Gear, 1, 4), Of(11300001, 2, Bound, 1, 0) }));
            Book.Apply(new ItemMessage.LoadTab(3, new[] { Of(20000028, 3, 0, 7, 4) }));
            C = new TradeDialogController
            {
                Book = new TradeBook { Send = Out.Add, Common = id => $"#{id:x}" }, OwnedMeso = () => 500_000, SummaryEnabled = () => false,
                ShowBox = (_, _) => { }, AskSummary = (_, _) => 0, DropSummaryBox = _ => { },
            };
            C.Book.Dialog = () => C.IsClosed ? null : C;
            Open(PhonePartsTests.Phone);
            Out.Clear();
        }

        void Open(PhoneScreen screen)
        {
            var w = W = new PhonePlayerTradeWindow(new PhoneKit(new PhoneMetrics(screen, PhonePlayerTradeWindow.LayoutWidth), new PhonePartsTests.Letters()), C) { Clock = () => now };
            w.OpenBag = () => OpenBag(w);
            w.ShutBag = () => { if (w.Bag is { } b && !b.Controller.IsClosed) b.Controller.CloseAtOnce(); };
            shell = new PhoneTradeHost(C, w);
            (shell.Player.StageW, shell.Player.StageH) = (1280, 720);
            shell.Player.Translate = k => k.TrimStart('$');
            Assert.That(new UiHost(shell.Player, C, model).Load(), Is.True);
            w.OpenBag();
            w.Settle();
        }

        void OpenBag(PhonePlayerTradeWindow w)
        {
            Bag = new InventoryController { View = new InventoryView(Book), Trade = () => C.IsClosed ? null : C.Book, ShowBox = Boxes.Add };
            var (bag, host) = (Bag, new PhoneShopBagHost(Bag));
            w.ShowBag(host.Bag);
            bag.Unloaded += () => { host.Release(); w.BagGone(host.Bag); };
            (host.Player.StageW, host.Player.StageH) = (1280, 720);
            host.Player.Translate = k => k.TrimStart('$');
            Assert.That(new UiHost(host.Player, bag, model).Load(), Is.True);
            for (int i = 0; i < 5; i++) { host.Player.Tick(); bag.Process(); }
        }

        /// <summary>The window for another screen, as the hud replaces it.</summary>
        public void Turn(PhoneScreen to)
        {
            var was = C.TakeShown();
            shell.Release();
            Open(to);
            C.ShowAgain(was);
            W.Settle();
        }

        public PhonePart Part(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name) ?? area.List?.Parts.FirstOrDefault(q => q.Name == name);
            Assert.That(p, Is.Not.Null, $"{name} in {area.Name}: {string.Join(", ", area.Parts.Select(q => q.Name))}");
            return p;
        }

        public void Tap(PhoneArea area, string name, int times = 1)
        {
            var p = Part(area, name);
            bool still = area.Parts.Contains(p);
            if (!still) area.List.Show(p);
            var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            for (int i = 0; i < times; i++)
            {
                W.MouseDown(b.X + b.W / 2.0, b.Y + b.H / 2.0);
                W.MouseUp(b.X + b.W / 2.0, b.Y + b.H / 2.0, false);
                now += 0.05;
                W.Settle();
            }
            now++;
        }

        /// <summary>A finger goes up over a list: so far in all, told in so many moves, in so many seconds. Gives where the list rests.</summary>
        public int Flick(PhoneArea area, int way, int moves, double time)
        {
            W.Settle();
            var v = area.List.View;
            double x = v.X + v.W / 2.0, y = v.Bottom - 20;
            area.List.Scroll.Jump(0);
            W.MouseDown(x, y);
            for (int i = 1; i <= moves; i++) { now += time / moves; W.MouseMove(x, y - (double)way * i / moves); }
            W.MouseUp(x, y - way, false);
            for (int i = 0; i < 200; i++) W.Advance(0.02);
            now += 10;
            return area.List.Scroll.Offset;
        }

        public void Tab(int kind) { Bag.Native.SelectTab(0); W.Bag.Pick(kind); for (int i = 0; i < 3; i++) Bag.Process(); W.Settle(); }
        public void ShowStack()
        {
            for (int i = 0; i < W.Bag.Tabs.Count; i++)
            {
                Tab(i);
                for (int s = 0; s < W.Bag.Slots; s++) if (Bag.ShownUidAt(s) == 3) { Tap(W.Goods, "slot " + s); return; }
            }
            Assert.Fail("the stack is on no tab");
        }
        public IOutPacket[] Take() { var s = Out.ToArray(); Out.Clear(); return s; }
        public string State(PhoneArea of) => string.Concat(Part(of, "state").Texts.Select(t => t.Text));
        public void Type(string digits) { foreach (char d in digits) Tap(W.Popup, d.ToString()); }
    }

    [Test, GameData]
    public void InStreamerModeThePhoneDrawsNoPartnersName()
    {
        var p = new Phone();
        p.C.Book.Begin(9, "Partner", "");
        p.Turn(PhonePartsTests.Phone);
        string Drawn() { p.W.Settle(); return string.Join("|", p.W.Areas.SelectMany(a => a.Parts).SelectMany(q => q.Texts).Select(t => t.Text)); }
        Assert.That(Drawn(), Does.Contain("Partner"));
        p.Hidden = true;
        p.C.OnStreamerModeChanged();
        Assert.That(Drawn(), Does.Not.Contain("Partner"));
    }

    static readonly PhoneScreen Small = new(2400, 1080, 400, Left: 100);

    /// <summary>The engine tells of a finger once a frame, so a slow one tells of a whole flick in one or two moves.</summary>
    [Test, GameData]
    public void AFlickOverTheKindsGoesAsFarInASlowFrameAsInManyFastOnes()
    {
        var p = new Phone();
        p.W.Settle();
        int row = p.W.Kinds.List.Row, way = row * 2, many = p.Flick(p.W.Kinds, way, 12, 0.12);
        Assert.That((p.W.Kinds.List.Scroll.Max > 5 * row, many % row), Is.EqualTo((true, 0)));
        Assert.That(many, Is.GreaterThanOrEqualTo(3 * row), "it runs on when the finger lets go");
        Assert.That(new[] { 1, 2, 3 }.Select(moves => p.Flick(p.W.Kinds, way, moves, 0.12)), Is.All.EqualTo(many).Within(row).And.All.GreaterThanOrEqualTo(3 * row));
        Assert.That(p.Flick(p.W.Kinds, (int)p.W.M.Swipe - 1, 3, 0.12), Is.Zero, "a tap that trembles moves nothing");
    }

    /// <summary>The bag's search and the scripts turn the bag by its controller: the marked kind and the goods below it stay together.</summary>
    [Test, GameData]
    public void AKindTheBagTurnsToItselfShowsItsOwnGoods()
    {
        var p = new Phone();
        foreach (int tab in new[] { 3, 0 })
        {
            Assert.That((p.Bag.ShowTab(tab), p.Bag.View.Tab), Is.EqualTo((true, tab)));
            Assert.That(p.W.Bag.Tabs[p.W.Bag.Tab].Tab, Is.EqualTo(tab), "the marked kind");
            p.Bag.Process();
            Assert.That(p.Bag.ShownUidAt(0), Is.EqualTo(tab == 3 ? 3 : 1));
        }
    }

    [Test, GameData]
    public void ATapOnAnItemOfTheBagOnlyShowsItAndItsButtonPutsItInOnce()
    {
        var p = new Phone();
        p.Tap(p.W.Goods, "slot " + Phone.Gear);
        Assert.That((p.W.PopupName, p.Out.Count), Is.EqualTo(("item", 0)));
        p.Tap(p.W.Popup, "put in", 3);
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.AddItem(1, 1, 0) }));
        p.Tap(p.W.Goods, "slot " + Phone.Gear);
        Assert.That(p.Part(p.W.Popup, "put in").Why, Is.Not.Null, "the next one waits for the answer");
        p.Tap(p.W.Popup, "put in");
        Assert.That(p.Take(), Is.EqualTo(Nothing));
        p.C.RequestFailed(1);
        p.Tap(p.W.Popup, "put in");
        Assert.That(p.Take(), Has.Length.EqualTo(1), "refused: it can be put in again");
    }

    [Test, GameData]
    public void WhatCannotBeTradedOrIsInAlreadyHasNoButtonThatSends()
    {
        var p = new Phone();
        p.Tap(p.W.Goods, "slot " + Phone.Bound);
        Assert.That(p.Part(p.W.Popup, "put in").Why, Is.Not.Null.And.Not.Empty, "bound");
        p.Tap(p.W.Popup, "put in");
        p.W.Trade.StepBack();
        void Laid(int slot, long uid)
        {
            var item = Offered(uid);
            item.Slot = slot;
            p.C.Book.Items.AddItem(item);
            p.C.SetTradeSlotItem(true, slot, item);
        }
        for (int i = 0; i < TradeState.Slots; i++) Laid(i, 100 + i);
        p.Tap(p.W.Goods, "slot " + Phone.Gear);
        Assert.That(p.Part(p.W.Popup, "put in").Why, Is.Not.Null.And.Not.Empty, "no free place");
        p.Tap(p.W.Popup, "put in");
        foreach (int free in new[] { 1, 2 })
        {
            p.C.Book.Items.RemoveItem(100 + free);
            p.C.ClearTradeSlot(true, free);
        }
        Laid(1, 1);
        Assert.That(p.Part(p.W.Popup, "put in").Why, Does.Contain("is_in"));
        p.Tap(p.W.Popup, "put in");
        Assert.That(p.Take(), Is.EqualTo(Nothing));
    }

    [Test, GameData]
    public void APartOfAStackIsAskedForAndSentOnce()
    {
        var p = new Phone();
        p.ShowStack();
        p.Tap(p.W.Popup, "put in");
        Assert.That((p.W.PopupName, p.Out.Count), Is.EqualTo(("number", 0)));
        p.Tap(p.W.Popup, "no");
        Assert.That(p.Take(), Is.EqualTo(Nothing), "no");
        p.ShowStack();
        p.Tap(p.W.Popup, "put in");
        p.Type("9");
        p.Tap(p.W.Popup, "yes", 2);
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.AddItem(3, 7, 0) }), "no more than there are");
        p.C.RequestFailed(1);
        p.ShowStack();
        p.Tap(p.W.Popup, "put in");
        p.Type("4");
        p.C.SetLatch(true, true);
        if (p.W.PopupName == "number") p.Tap(p.W.Popup, "yes");
        Assert.That(p.Take(), Is.EqualTo(Nothing), "locked while the number was asked");
        p.C.SetLatch(true, false);
        p.ShowStack();
        p.Tap(p.W.Popup, "put in");
        p.Type("4");
        p.Tap(p.W.Popup, "yes");
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.AddItem(3, 4, 0) }));
    }

    [Test, GameData]
    public void MyItemComesBackByItsButtonOnlyAndNotWhileLocked()
    {
        var p = new Phone();
        p.C.SetTradeSlotItem(true, 2, Offered(11, 5));
        p.C.SetTradeSlotItem(false, 0, Offered(12));
        p.Tap(p.W.Theirs, "item 0");
        Assert.That(p.W.Popup.Find("take back"), Is.Null, "theirs is only looked at");
        p.Tap(p.W.Popup, "item ok");
        p.Tap(p.W.Mine, "item 2");
        Assert.That(p.Take(), Is.EqualTo(Nothing));
        p.Tap(p.W.Popup, "take back", 2);
        Assert.That(p.Take(), Has.Length.EqualTo(1));
        p.C.RequestFailed(1);
        p.C.SetLatch(true, true);
        p.Tap(p.W.Mine, "item 2");
        Assert.That(p.Part(p.W.Popup, "take back").Why, Is.Not.Null);
        p.Tap(p.W.Popup, "take back");
        Assert.That(p.Take(), Is.EqualTo(Nothing));
    }

    [Test, GameData]
    public void TheDetailsOfAnItemCloseWhenItLeaves()
    {
        var p = new Phone();
        p.C.SetTradeSlotItem(false, 0, Offered(12));
        p.Tap(p.W.Theirs, "item 0");
        p.C.ClearTradeSlot(false, 0);
        p.W.Settle();
        Assert.That(p.W.PopupName, Is.Null, "the partner took it back");
        p.Tap(p.W.Goods, "slot " + Phone.Gear);
        p.Book.Apply(new ItemMessage.Remove(1));
        for (int i = 0; i < 3; i++) p.Bag.Process();
        p.W.Settle();
        Assert.That(p.W.PopupName, Is.Null, "it left the bag");
    }

    [Test, GameData]
    public void MesosAreAskedForWithinTheLimitsAndSentOnce()
    {
        var p = new Phone();
        p.Tap(p.W.Mine, "mesos");
        p.Type("900000");
        p.Tap(p.W.Popup, "yes", 2);
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.SetMeso(500_000) }), "no more than is owned");
        p.Tap(p.W.Mine, "mesos");
        p.Tap(p.W.Popup, "no");
        Assert.That((p.Take(), p.W.Trade.MesoText), Is.EqualTo((Nothing, "500,000")));
        p.C.SetLatch(true, true);
        p.Tap(p.W.Mine, "mesos");
        Assert.That(p.W.PopupName, Is.Null, "locked");
    }

    [Test, GameData]
    public void TheLocksAreReadInWordsAndTheButtonsSendOnce()
    {
        var p = new Phone();
        string open = p.State(p.W.Mine), waits = p.State(p.W.Theirs);
        p.Tap(p.W.Mine, "confirm", 2);
        Assert.That(p.Take(), Is.EqualTo(Nothing), "nobody has locked");
        p.Tap(p.W.Mine, "lock", 3);
        Assert.That(p.Take().Count(o => o.Equals(TradeRequest.Lock())), Is.EqualTo(1));
        p.C.SetLatch(true, true);
        p.Tap(p.W.Mine, "confirm");
        Assert.That(p.Take(), Is.EqualTo(Nothing), "the partner has not");
        p.C.SetLatch(false, true);
        Assert.That((p.State(p.W.Mine), p.State(p.W.Theirs)), Is.Not.EqualTo((open, waits)));
        foreach (var a in new[] { p.W.Mine, p.W.Theirs }) Assert.That(p.Part(a, "state").Icons, Has.Count.EqualTo(1), "a sign beside the words");
        p.Tap(p.W.Mine, "confirm", 3);
        p.Tap(p.W.Mine, "cancel");
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Confirm() }));
        // the partner changes something: both locks fall, and it is said and marked
        p.C.SetLatch(true, false); p.C.SetLatch(false, false);
        p.C.SetTradeSlotItem(false, 3, Offered(12));
        Assert.That(p.W.Note.Hidden, Is.False);
        Assert.That((p.Part(p.W.Theirs, "item 3").Marked, p.Part(p.W.Theirs, "item 2").Marked), Is.EqualTo((true, false)));
        Assert.That(p.State(p.W.Theirs), Is.Not.EqualTo(waits));
        p.Tap(p.W.Mine, "confirm");
        Assert.That(p.Take(), Is.EqualTo(Nothing));
        p.C.SetLatch(true, true);
        Assert.That(p.Part(p.W.Theirs, "item 3").Marked, Is.False, "locked again: seen");
    }

    [Test, GameData]
    public void TheBackKeyClosesTheInnermostFirstAndThenLeavesTheTradeOnce()
    {
        var p = new Phone();
        p.Tap(p.W.Goods, "slot " + Phone.Gear);
        Assert.That(p.W.Trade.StepBack(), Is.True);
        Assert.That((p.W.PopupName, p.W.Trade.StepBack()), Is.EqualTo(((string)null, false)));
        Assert.That(p.Take(), Is.EqualTo(Nothing));
        p.Tap(p.W.Bar, "close", 2);
        Assert.That(p.Take(), Has.Length.EqualTo(1));
    }

    /// <summary>The key of the bag closes it: its slots go at once, and a button brings them back.</summary>
    [Test, GameData]
    public void TheBagInsideClosesWithoutWaitingForAPictureThatFades()
    {
        var p = new Phone();
        p.Bag.Close();
        p.W.Settle();
        Assert.That((p.Bag.IsClosed, p.W.Bag), Is.EqualTo((true, (PhoneShopBag)null)));
        p.Tap(p.W.Goods, "open bag");
        Assert.That(p.W.Bag, Is.Not.Null);
        Assert.That(p.Take(), Is.EqualTo(Nothing));
    }

    [Test, GameData]
    public void ATurnedScreenKeepsTheTrade()
    {
        var p = new Phone();
        p.C.SetTradeSlotItem(true, 1, Offered(11, 5));
        p.C.SetTradeSlotItem(false, 4, Offered(12));
        p.C.SetSideMeso(0, 2000); p.C.SetSideMeso(1, 1500);
        p.C.SetLatch(true, true); p.C.SetLatch(false, true);
        p.Out.Clear();
        p.Turn(Small);
        p.Turn(PhonePartsTests.Phone);
        Assert.That(p.Take(), Is.EqualTo(Nothing));
        var t = p.W.Trade;
        Assert.That((t.BothLatched, t.CanConfirm, t.MesoText, t.PartnerMeso, t.ItemIn(TradeState.Numbered(true, 1)), t.ItemIn(4)), Is.EqualTo((true, true, "1,500", "2,000", 11L, 12L)));
        p.Tap(p.W.Mine, "confirm", 2);
        Assert.That(p.Take(), Is.EqualTo(new IOutPacket[] { TradeRequest.Confirm() }));
    }
}
