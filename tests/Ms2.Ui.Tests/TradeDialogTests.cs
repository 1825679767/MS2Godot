using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The trade dialog (uitradedialogex) and the inventory's trade adds, run with their movies (needs MS2_DATA): the
/// lock's meso check (ValidateMeso), InvenSlot::TryAddToTrade and the count box's answer (TradeIn). Texts are not
/// compared, so no language's strings.</summary>
[DataFixture]
public class TradeDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    static UiModel NewModel()
    {
        var m = new UiModel(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };
        m.Tables.TradeMinMeso = 100;
        m.Tables.TradeMaxMeso = 1_000_000;
        m.HasLocalPlayer = true;
        return m;
    }

    static UiHost Load(UiController c, UiModel model)
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return h;
    }

    static (TradeBook, List<IOutPacket>) NewBook()
    {
        var sent = new List<IOutPacket>();
        return (new TradeBook { Send = sent.Add, Common = id => $"#{id:x}" }, sent);
    }

    [Test]
    [GameData]
    public void TheLockSendsItOnlyForMesosInRangeAndOwned()
    {
        Packs();
        var (book, sent) = NewBook();
        var boxes = new List<int>();
        var c = new TradeDialogController { Book = book, OwnedMeso = () => 5000 };
        c.ShowBox = (_, type) => boxes.Add(type);
        var h = Load(c, NewModel());
        string Input() => Rt.ToString(h.Get(h.Child("m_myInputMeso"), "text"));
        Assert.That(c.OnCallback("onLock", new object[] { "1000" }), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { TradeRequest.SetMeso(1000), TradeRequest.Lock() }));
        Assert.That(boxes, Is.Empty);
        foreach (var (text, why) in new[] { ("50", "below the least"), ("2000000", "above the most"), ("6000", "more than owned") })
        {
            sent.Clear(); boxes.Clear();
            c.OnCallback("onLock", new object[] { "1000" });     // a nonzero amount sent last, so the 0 below is sent
            sent.Clear();
            c.OnCallback("onLock", new object[] { text });
            Assert.That(sent, Is.EqualTo(new[] { TradeRequest.SetMeso(0) }), why + ": mode 10 with 0, no lock");
            Assert.That((boxes.Count, boxes[0], Input()), Is.EqualTo((1, 0, "0")), why + ": one box, the input reset");
        }
    }

    /// <summary>vfunc_66 (@0x141b273b0, uitradedialogex.cpp:185) with the inventory closed sends "openWindowPos" once; the
    /// inventory's answer (uiinventorydialog.cpp:813-824, :1569-1579) never asks the trade again, so an inventory that does not
    /// open leaves the trade where it is.</summary>
    [Test]
    [GameData]
    public void TheInventoryAnswerThatDidNotOpenTheInventoryDoesNotAskAgain()
    {
        Packs();
        var (book, _) = NewBook();
        var c = new TradeDialogController { Book = book, OwnedMeso = () => 5000, OpenInventory = () => null };
        Load(c, NewModel());
        int asks = 0;
        c.InventoryWindowPos += id => { asks++; Assert.That(id, Is.EqualTo(TradeDialogController.UiId)); if (asks < 3) c.PlaceBesideOpenedInventory(); };
        c.PlaceBesideInventory();
        Assert.That(asks, Is.EqualTo(1), "one openWindowPos, the refused inventory's answer does not ask again");
        c.Close();
    }

    /// <summary>UIObject::vfunc_47 (uitradedialogex.cpp:240, :163): the load takes the own pc's move and skill channels, the close gives
    /// them back.</summary>
    [Test]
    [GameData]
    public void TheTradeHoldsTheOwnPcUntilItCloses()
    {
        Packs();
        var (_, book, _, _) = LoadInventory();
        var trade = new TradeDialogController { Book = book, OwnedMeso = () => 5000 };
        Assert.That(KeyInput.Shared.MoveHeld, Is.False);
        Load(trade, NewModel());
        Assert.That((trade.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((true, true, true)));
        trade.Close();
        Assert.That((trade.KeysHeld, KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false, false)));
    }

    /// <summary>InvenSlot::vfunc_18's trade slot branch (invenslot.cpp:1202): a trade slot dropped on a bag slot plays the
    /// item's sound and, on my side only, sends the remove (TradeSlot::SendRemoveItem, mode 9 with the uid and the index);
    /// the trade slot is pushed again either way.</summary>
    [Test]
    [GameData]
    public void ATradeSlotDroppedOnTheBagTakesMyItemOut()
    {
        Packs();
        var (inv, book, sent, _) = LoadInventory();
        inv.ShowTab(3); inv.Process();
        var trade = new TradeDialogController { Book = book, OwnedMeso = () => 5000 };
        var sounds = new List<long>();
        trade.ItemSound += i => sounds.Add(i.Uid);
        Load(trade, NewModel());
        trade.SetTradeSlotItem(true, 2, Tradeable(11, 1, 1));
        trade.SetTradeSlotItem(false, 1, Tradeable(12, 1, 1));

        inv.SlotDroppedOn(InventoryController.SlotName(5), TradeDialogController.SlotName(true, 2), trade);
        Assert.That((sent.Single(), sounds.Single()), Is.EqualTo((TradeRequest.RemoveItem(11, 2), 11L)));
        // the partner's slot: the sound only
        inv.SlotDroppedOn(InventoryController.SlotName(5), TradeDialogController.SlotName(false, 1), trade);
        Assert.That((sent.Count, sounds.Last()), Is.EqualTo((1, 12L)));
        // my empty slot: no sound, the remove with uid 0
        inv.SlotDroppedOn(InventoryController.SlotName(5), TradeDialogController.SlotName(true, 0), trade);
        Assert.That((sent.Last(), sounds.Count), Is.EqualTo((TradeRequest.RemoveItem(0, 0), 2)));
        Assert.That(trade.TradeSlotDroppedOnBag("InventoryDialog.0"), Is.False, "no trade slot");
    }

    static Item Tradeable(long uid, uint count, uint slotMax)
    {
        var i = Item.Create(new ItemData { Id = 1, SlotMax = slotMax }, 1);
        i.Uid = uid;
        i.Count = count;
        i.Record = new EquipItem();
        i.Record.Transfer.Rule = 4;
        return i;
    }

    static (InventoryController, TradeBook, List<IOutPacket>, List<MessageBoxData>) LoadInventory()
    {
        var bag = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        bag.Apply(new ItemMessage.LoadTab(3, new[] { new EquipItem { Id = 30000001, Uid = 3, InventorySlot = 0, Amount = 7 } }));
        var c = new InventoryController { View = new InventoryView(bag) };
        var boxes = new List<MessageBoxData>();
        c.ShowBox = boxes.Add;
        Load(c, NewModel());
        var (book, sent) = NewBook();
        return (c, book, sent, boxes);
    }

    static void Fill(TradeBook book)
    {
        for (long u = 100; u < 100 + 5; u++) Assert.That(book.Items.AddItem(Tradeable(u, 1, 1)), Is.True);
        Assert.That(book.Items.FindFreeSlot(), Is.EqualTo(-1));
    }

    [Test]
    [GameData]
    public void TryAddToTradeSendsTheStackOrAsksTheCount()
    {
        Packs();
        var (c, book, sent, boxes) = LoadInventory();
        int sounds = 0;
        c.ItemSound += _ => sounds++;
        Assert.That(c.TryAddToTrade(Tradeable(9, 1, 1)), Is.EqualTo(1));
        Assert.That((sent.Count, boxes.Count, sounds), Is.EqualTo((0, 0, 0)), "no trade dialog: nothing more");
        c.Trade = () => book;
        Assert.That(c.TryAddToTrade(Tradeable(9, 1, 1)), Is.EqualTo(1));
        Assert.That((sent.Single(), sounds), Is.EqualTo((TradeRequest.AddItem(9, 1, 0), 1)), "a single item: added whole");
        sent.Clear();
        Assert.That(c.TryAddToTrade(Tradeable(8, 5, 100)), Is.EqualTo(1));
        var box = boxes.Single();
        Assert.That((sent.Count, box.Type, box.Extra, box.ItemUid, box.InputType, box.InputDefault, box.InputMaxChars),
            Is.EqualTo((0, 5, InventoryController.TradeInBox, 8L, 1, "5", 3)), "a stack: the count box, digits of the slot max");
        c.ShiftHeld = () => true;
        Assert.That(c.TryAddToTrade(Tradeable(8, 5, 100)), Is.EqualTo(1));
        Assert.That(sent.Single(), Is.EqualTo(TradeRequest.AddItem(8, 5, 0)), "Shift: the whole stack");
        sent.Clear(); boxes.Clear();
        Fill(book);
        Assert.That(c.TryAddToTrade(Tradeable(7, 1, 1)), Is.EqualTo(0));
        Assert.That((sent.Count, boxes.Single().Type), Is.EqualTo((0, 0)), "a full table: a box, nothing sent");
    }

    [Test]
    [GameData]
    public void TradeInChecksTheCountThenNeedsTheDialogAndAFreeSlot()
    {
        Packs();
        var (c, book, sent, _) = LoadInventory();
        int notices = 0, sounds = 0;
        c.NoticeText += _ => notices++;
        c.ItemSound += _ => sounds++;
        c.Trade = () => book;
        c.TradeIn(3, 0);
        c.TradeIn(3, 8);
        Assert.That((notices, sent.Count), Is.EqualTo((2, 0)), "0 and more than the stack of 7: a notice each");
        c.Trade = () => null;
        c.TradeIn(3, 7);
        Assert.That((notices, sent.Count), Is.EqualTo((2, 0)), "no trade dialog: nothing");
        c.Trade = () => book;
        c.TradeIn(3, 7);
        Assert.That((sent.Single(), sounds), Is.EqualTo((TradeRequest.AddItem(3, 7, 0), 1)));
        sent.Clear();
        Fill(book);
        c.TradeIn(3, 1);
        Assert.That((notices, sent.Count), Is.EqualTo((2, 0)), "a full table: nothing");
    }
    // ---- the trade summary box (this port's own feature) -----------------------------------------------------------

    /// <summary>A loaded trade with both sides locked and the summary box hooks recorded: the box texts shown, their
    /// answers and the boxes taken down unanswered.</summary>
    sealed class SummaryRun
    {
        public TradeDialogController C;
        public UiHost H;
        public List<IOutPacket> Sent;
        public readonly List<string> Shown = new();
        public readonly List<Action<bool>> Answers = new();
        public readonly List<object> Dropped = new();
        public bool Enabled = true;

        public bool Button(string name) => Rt.ToBoolean(H.Get(H.Child(name), "enabled"));

        /// <summary>A click on the movie's Confirm (its CLICK listener onConfirm), a second after the last one: the button's
        /// ButtonDelayTimer drops a click within 500 ms of the one before (ButtonDelayTimer.onClickButton).</summary>
        public void Confirm()
        {
            for (int i = 0; i < H.Player.FrameRate; i++) H.Player.Tick();
            H.Invoke(H.Child("m_btnConfirm"), "dispatchEvent", H.RT.Construct(H.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        }
    }

    static SummaryRun LockedTrade()
    {
        Packs();
        var (book, sent) = NewBook();
        var r = new SummaryRun { Sent = sent };
        r.C = new TradeDialogController { Book = book, OwnedMeso = () => 5000 };
        r.C.SummaryEnabled = () => r.Enabled;
        r.C.AskSummary = (text, answer) => { r.Shown.Add(text); r.Answers.Add(answer); return r.Answers.Count; };
        r.C.DropSummaryBox = box => r.Dropped.Add(box);
        r.H = Load(r.C, NewModel());
        r.C.SetLatch(true, true);
        r.C.SetLatch(false, true);
        return r;
    }

    static Item Offered(long uid, int id, uint count, int enchant = 0, int limitBreak = 0)
    {
        var o = Item.Create(new ItemData { Id = id, SlotMax = 99 }, 1);
        o.Uid = uid;
        o.Count = count;
        o.EnchantLevel = enchant;
        o.UnlimitedEnchantLevel = limitBreak;
        return o;
    }

    /// <summary>The movie's Confirm click (onConfirm: OnConfirm, then both buttons off) shows the box and sends nothing; its OK
    /// sends the client's confirm (SendTradeMode13) once.</summary>
    [Test]
    [GameData]
    public void TheConfirmIsSentOnlyAfterTheSummaryBoxOk()
    {
        var r = LockedTrade();
        Assert.That(r.Button("m_btnConfirm"), Is.True, "both locked: Confirm is on");
        r.Confirm();
        Assert.That((r.Shown.Count, r.Sent.Count), Is.EqualTo((1, 0)), "the box, no confirm yet");
        Assert.That((r.Button("m_btnConfirm"), r.Button("m_btnCancel")), Is.EqualTo((false, false)), "the movie's onConfirm");
        Assert.That(r.C.SummaryShown, Is.True);
        r.Answers[0](true);
        Assert.That(r.Sent, Is.EqualTo(new[] { TradeRequest.Confirm() }));
        Assert.That(r.C.SummaryShown, Is.False);
        r.Answers[0](true);
        Assert.That(r.Sent.Count, Is.EqualTo(1), "a second answer of the same box sends nothing");
    }

    /// <summary>The box's Cancel (or Esc) sends nothing and gives the trade window back as it was: Confirm and Cancel on.</summary>
    [Test]
    [GameData]
    public void TheSummaryBoxCancelSendsNothingAndGivesTheButtonsBack()
    {
        var r = LockedTrade();
        r.Confirm();
        r.Answers[0](false);
        Assert.That(r.Sent, Is.Empty);
        Assert.That((r.Button("m_btnConfirm"), r.Button("m_btnCancel")), Is.EqualTo((true, true)));
        Assert.That((r.C.MineLatched, r.C.PartnerLatched), Is.EqualTo((true, true)), "still locked");
        r.Confirm();
        Assert.That((r.Shown.Count, r.Sent.Count), Is.EqualTo((2, 0)), "Confirm again: the box again");
    }

    /// <summary>The box adds no per-frame work: idle frames with the box closed (after its Cancel, after its OK) allocate
    /// no more than the movie's own idle frames before it. The movie's tick alone moves between runs, so the least of the
    /// runs after the box is held against the most of the runs before.</summary>
    [Test]
    [GameData]
    public void AClosedSummaryBoxAddsNoPerFrameAllocation()
    {
        var r = LockedTrade();
        (long Least, long Most) Idle()
        {
            for (int i = 0; i < 120; i++) r.H.Player.Tick();
            long least = long.MaxValue, most = 0;
            for (int run = 0; run < 4; run++)
            {
                // alloc-window: the least and the most of 4 runs of the movie's own tick, held against each other (a comparison, not a limit)
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 60; i++) r.H.Player.Tick();
                long n = GC.GetAllocatedBytesForCurrentThread() - before;
                least = Math.Min(least, n);
                most = Math.Max(most, n);
            }
            return (least, most);
        }
        long baseline = Idle().Most;
        r.Confirm();
        r.Answers[0](false);
        long afterCancel = Idle().Least;
        r.Confirm();
        r.Answers[1](true);
        long afterOk = Idle().Least;
        Assert.That(r.Sent, Is.EqualTo(new[] { TradeRequest.Confirm() }), "the OK sent the confirm");
        Assert.That(afterCancel, Is.LessThanOrEqualTo(baseline), "60 idle frames after the box's Cancel");
        Assert.That(afterOk, Is.LessThanOrEqualTo(baseline), "60 idle frames after the box's OK");
    }

    /// <summary>The option off: the client's OnConfirm, the confirm at once and no box.</summary>
    [Test]
    [GameData]
    public void WithTheSummaryOffTheConfirmIsSentAtOnce()
    {
        var r = LockedTrade();
        r.Enabled = false;
        r.Confirm();
        Assert.That((r.Shown.Count, r.Sent.Single()), Is.EqualTo((0, TradeRequest.Confirm())));
    }

    /// <summary>A change to the offer while the box is up takes it down unanswered: its late OK sends nothing, the buttons
    /// come back (Confirm only while both still lock), and the next Confirm shows the new offer.</summary>
    [Test]
    [GameData]
    public void AnOfferChangeWhileTheBoxIsUpTakesItDown()
    {
        var r = LockedTrade();
        r.C.SetTradeSlotItem(false, 0, Offered(21, 2, 5));
        r.Confirm();
        r.C.SetTradeSlotItem(false, 1, Offered(22, 2, 1));
        Assert.That((r.Dropped.Single(), r.C.SummaryShown), Is.EqualTo(((object)1, false)));
        Assert.That((r.Button("m_btnConfirm"), r.Button("m_btnCancel")), Is.EqualTo((true, true)));
        r.Answers[0](true);
        Assert.That(r.Sent, Is.Empty, "the dropped box's late OK");

        r.Confirm();
        r.C.SetLatch(false, false);
        Assert.That(r.Dropped.Count, Is.EqualTo(2), "the partner's unlock takes the box down");
        Assert.That((r.Button("m_btnConfirm"), r.Button("m_btnCancel")), Is.EqualTo((false, true)), "not both locked: no Confirm");
        r.Confirm();
        r.C.SetSideMeso(0, 0);
        Assert.That(r.Dropped.Count, Is.EqualTo(2), "the same mesos again are no change");
        r.C.SetSideMeso(0, 700);
        Assert.That(r.Dropped.Count, Is.EqualTo(3));
        r.C.Close();
        Assert.That((r.Dropped.Count, r.Sent.Any(p => p.Equals(TradeRequest.Confirm()))), Is.EqualTo((3, false)), "no box up at the close");
    }

    /// <summary>The box text comes from the trade state: my slots and mode-10 mesos, the partner's slots, mesos and fee, the
    /// change line against the partner's offer at my first lock, and the nothing line.</summary>
    [Test]
    [GameData]
    public void TheSummaryTextComesFromTheTradeState()
    {
        var r = LockedTrade();      // my first lock: the partner's offer is empty
        Assert.That(r.C.SummaryText(), Does.Contain(TradeSummary.GetNothingWarning).And.Not.Contain(TradeSummary.ChangedWarning));

        r = new SummaryRun();
        Packs();
        var (book, sent) = NewBook();
        r.Sent = sent;
        r.C = new TradeDialogController { Book = book, OwnedMeso = () => 5000 };
        var model = NewModel();
        model.Tables.TradeFeePercent = 10;
        r.H = Load(r.C, model);
        r.C.SetTradeSlotItem(true, 0, Offered(11, 1, 1, enchant: 12, limitBreak: 2));
        r.C.SetSideMeso(1, 1200);
        r.C.SetTradeSlotItem(false, 3, Offered(21, 2, 5));
        r.C.SetSideMeso(0, 1000);
        r.C.SetLatch(true, true);
        string text = r.C.SummaryText();
        Assert.That(text, Does.Contain(" x1 +12, limit break 2").And.Contain("1,200 mesos").And.Contain(" x5").And.Contain("1,000 mesos"));
        Assert.That(text, Does.Not.Contain(TradeSummary.ChangedWarning).And.Not.Contain(TradeSummary.GetNothingWarning));
        Assert.That(text.IndexOf("1,200 mesos", StringComparison.Ordinal), Is.LessThan(text.IndexOf(TradeSummary.GetHeader, StringComparison.Ordinal)),
            "my mesos on the give side");
        Assert.That(text, Does.Contain("1,000 mesos (fee 100)"), "the fee the window shows on the partner's mesos");
        r.C.FeeReduceRate = () => 0.5f;     // my reduce_meso_trade_fee (500): the server takes half the fee, so does the box
        Assert.That(r.C.SummaryText(), Does.Contain("1,000 mesos (fee 50)"));
        // the window's UpdateFee adds s_vip_reduce_fee for a VIP; the box's fee line carries the same note, and only then
        string vipNote = model.Tables.Common("s_vip_reduce_fee");
        Assert.That(vipNote, Is.Not.Null.And.Not.Empty, "the data has the premium note");
        Assert.That(r.C.SummaryText(), Does.Not.Contain(vipNote), "no premium note without the premium state");
        r.C.IsVip = () => true;
        Assert.That(r.C.SummaryText(), Does.Contain("1,000 mesos (fee 50) " + vipNote), "the premium note after the fee, as the window");
        r.C.IsVip = () => false;

        // the server unlocks both on a change; the partner swaps the stack and I lock again: still against my first lock
        r.C.SetLatch(true, false);
        r.C.ClearTradeSlot(false, 3);
        r.C.SetTradeSlotItem(false, 3, Offered(21, 2, 1));
        r.C.SetLatch(true, true);
        Assert.That(r.C.SummaryText(), Does.Contain(TradeSummary.ChangedWarning).And.Contain(TradeSummary.RemovedHeader));
    }

    sealed class Dialog : ITradeDialog
    {
        public string Partner { get; set; } = "";
        public bool Closed;
        public readonly List<string> Calls = new();
        public void Close() => Closed = true;
        public void SetTradeSlotItem(bool mine, int slot, Item item) => Calls.Add($"set {mine} {slot} {item?.Uid} {item?.Slot} {item?.Count}");
        public void ClearTradeSlot(bool mine, int slot) => Calls.Add($"clear {mine} {slot}");
        public void SetSideMeso(int side, long meso) { }
        public void SetLatch(bool mine, bool on) { }
        public void RequestFailed(int result) { }
    }

    [Test]
    [GameData]
    public void AnAddedItemGoesToTheSlotAndMineAlsoToTheTable()
    {
        Packs();
        var (book, _) = NewBook();
        book.ItemData = new ItemDataTable(Packs());
        var dlg = new Dialog();
        book.Dialog = () => dlg;
        var events = new List<(long, bool)>();
        book.ItemEvent += (it, added) => events.Add((it.Uid, added));
        TradeMessage Added(byte mine, long uid, int id, int slot) =>
            new(8) { Flag = mine, Id = uid, TradeSlot = slot, Item = new EquipItem { Id = id, Uid = uid, Rarity = 1, Amount = 3, InventorySlot = (short)slot } };
        book.OnTrade(Added(1, 11, 30000001, 2));
        uint count = book.Items.Find(11)?.Count ?? 0;
        Assert.That(count, Is.InRange(1u, 3u), "the count clamped to the slot max");
        Assert.That((events.Single(), book.Items.Find(11).Slot, dlg.Calls.Single()), Is.EqualTo(((11L, true), 2, $"set True 2 11 2 {count}")));
        book.OnTrade(Added(0, 12, 30000001, 1));
        Assert.That((events.Count, book.Items.Find(12), dlg.Calls.Last()), Is.EqualTo((1, (Item)null, $"set False 1 12 1 {count}")),
            "the partner's: the slot only");
        Assert.That(dlg.Closed, Is.False);
        int missing = UiDataRows.MissingItemId(book.ItemData);
        if (UiDataRows.IsKr(Packs())) Assert.That(missing, Is.EqualTo(1));
        book.OnTrade(Added(1, 13, missing, 3));
        Assert.That((dlg.Closed, dlg.Calls.Count, events.Count, book.Items.Find(13)), Is.EqualTo((true, 2, 1, (Item)null)),
            "an item the data does not know closes the dialog");
        dlg.Closed = false;
        book.OnTrade(new TradeMessage(8) { Flag = 1, Id = 14, TradeSlot = 3 });
        Assert.That(dlg.Closed, Is.True, "an item left unread (no item) closes it too");

        // code 9
        dlg.Calls.Clear();
        book.OnTrade(new TradeMessage(9) { Flag = 1, Id = 99, TradeSlot = 2 });
        Assert.That((dlg.Calls.Count, events.Count), Is.EqualTo((0, 1)), "mine with a uid not in the table: nothing");
        book.OnTrade(new TradeMessage(9) { Flag = 1, Id = 11, TradeSlot = 2 });
        Assert.That((events.Last(), book.Items.Find(11), dlg.Calls.Single()), Is.EqualTo(((11L, false), (Item)null, "clear True 2")));
        book.OnTrade(new TradeMessage(9) { Flag = 0, Id = 12, TradeSlot = 1 });
        Assert.That((events.Count, dlg.Calls.Last()), Is.EqualTo((2, "clear False 1")), "the partner's: the slot only");
    }
}
