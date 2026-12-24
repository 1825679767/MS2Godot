using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bank dialog (uistoredialog) shown and filled from the store (needs MS2_DATA): initData's meso, the bag's slot
/// bindings by capacity, the "m_expand" count text, the item events, the name search and the idle per-frame cost. Texts
/// are not compared, so no language's strings.</summary>
[DataFixture]
public class StoreDialogTests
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
        var m = new UiModel(GameTables.Shared(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };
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

    static EquipItem Item(int id, long uid, short slot, int amount = 1) => new() { Id = id, Uid = uid, InventorySlot = slot, Amount = amount };

    static StorageBook NewBook(long meso = 0)
    {
        var b = new StorageBook();
        b.Apply(new StorageMessage.Begin(0, 0));
        b.Apply(new StorageMessage.Currency(meso));
        return b;
    }

    static int RealId(UiModel model)
    {
        int id = new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.FirstOrDefault(i => !string.IsNullOrEmpty(model.Tables.ItemName(i)));
        if (id == 0) Assert.Ignore("no known item");
        return id;
    }

    static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());

    [Test]
    [GameData]
    public void TheMovieIsFilledFromTheStore()
    {
        Packs();
        var book = NewBook(1234567);
        book.Apply(new StorageMessage.Add(0, Item(20000001, 1, 0)));
        book.Apply(new StorageMessage.Add(0, Item(20000002, 2, 5)));
        var c = new StoreDialogController { Book = book };
        var h = Load(c, NewModel());
        c.Process();
        Assert.That(Digits(Rt.ToString(h.Get(h.Child("m_meso"), "text"))), Is.EqualTo("1234567"), "initData's meso");
        Assert.That(Rt.ToString(h.Get(h.Child("m_expand"), "text")), Is.EqualTo("2/36"), "count/capacity");
        Assert.That(c.Pending, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TheBagHasOneSlotPerCapacityAndOnlyFilledSlotsBind()
    {
        Packs();
        var book = NewBook();
        var model = NewModel();
        book.Apply(new StorageMessage.Add(0, Item(RealId(model), 1, 3)));
        var c = new StoreDialogController { Book = book };
        Load(c, model);
        Assert.That(c.GetBagSlotBindings(StoreDialogController.Bag).Count(), Is.EqualTo(36));
        Assert.That(c.GetBinding(StoreDialogController.SlotName(3)), Is.Not.Null);
        Assert.That(c.GetBinding(StoreDialogController.SlotName(4)), Is.Null);
        book.Apply(new StorageMessage.Extend(6));
        Assert.That(c.GetBagSlotBindings(StoreDialogController.Bag).Count(), Is.EqualTo(42));
        Assert.That(c.Pending & StoreDialogController.PendingBag, Is.Not.EqualTo(0), "an expansion rebuilds the bag");
        c.Process();
        var h = c.Host;
        Assert.That(Rt.ToString(h.Get(h.Child("m_expand"), "text")), Is.EqualTo("1/42"));
    }

    /// <summary>UIStoreDialog's Level (vfunc_oa0_9 @0x141b10780, uistatuseventlistener.cpp:846) and Job (vfunc_oa0_7
    /// @0x141b107e0, :858) listeners re-push every StoreSlotBag slot, so its lock / disable marks follow a level-up or job
    /// change while the window is open; the object store does the same (uiobjectstoredialog.cpp:232/242).</summary>
    [Test]
    [GameData]
    public void ALevelOrJobChangeRedrawsEveryStoreSlot()
    {
        Packs();
        var book = NewBook();
        var c = new StoreDialogController { Book = book };
        var model = NewModel();
        Load(c, model);
        book.Apply(new StorageMessage.Add(0, Item(20000001, 1, 0, 6)));
        var pushed = new List<string>();
        c.SlotPushed += pushed.Add;
        model.Notify(StatusEvent.Hp);
        Assert.That(pushed, Is.Empty, "an hp change redraws nothing");
        foreach (var e in new[] { StatusEvent.Level, StatusEvent.Job })
        {
            pushed.Clear();
            model.Notify(e);
            Assert.That(pushed, Does.Contain(StoreDialogController.SlotName(0)), $"{e}: the held item's slot");
            Assert.That(pushed, Has.Count.EqualTo(book.Capacity), $"{e}: every slot of the bag");
        }
        c.Close();
        pushed.Clear();
        model.Notify(StatusEvent.Level);
        Assert.That(pushed, Is.Empty, "a closed window is not redrawn");
    }

    /// <summary>StoreSlot's UIQuestEventListener slots 1, 2 and 5 (storeslot.cpp:556-571) refresh a slot only when
    /// IsItemUsedByQuest says a quest uses its item (FUN_14180ade0, :575).</summary>
    [Test]
    [GameData]
    public void AQuestChangeRedrawsOnlyTheSlotsOfQuestItems()
    {
        Packs();
        var book = NewBook();
        var c = new StoreDialogController { Book = book };
        var model = NewModel();
        Load(c, model);
        int usedId = 20300327, otherId = 20300328;
        Assert.That(model.Tables.Items.Get(usedId) != null && model.Tables.Items.Get(otherId) != null, Is.True, "two known items");
        book.Apply(new StorageMessage.Add(0, Item(usedId, 1, 0, 6)));
        book.Apply(new StorageMessage.Add(1, Item(otherId, 2, 1, 7)));
        var pushed = new List<string>();
        c.SlotPushed += pushed.Add;
        c.OnQuestChanged();
        Assert.That(pushed, Is.Empty, "no quest uses an item: nothing is redrawn");
        model.QuestItemLinks = it => it.ItemId == usedId ? new[] { new QuestItemLink(1, 0, 0) } : null;
        c.OnQuestChanged();
        Assert.That(pushed, Is.EqualTo(new[] { StoreDialogController.SlotName(0) }), "only the quest item's slot");
        c.Close();
        pushed.Clear();
        c.OnQuestChanged();
        Assert.That(pushed, Is.Empty, "a closed window is not redrawn");
    }

    [Test]
    [GameData]
    public void ASwapPushesTheSlotItLeftAsWellAsTheOneItReached()
    {
        Packs();
        var book = NewBook();
        var c = new StoreDialogController { Book = book };
        Load(c, NewModel());
        book.Apply(new StorageMessage.Add(0, Item(20000001, 1, 0, 6)));
        var pushed = new List<string>();
        c.SlotPushed += pushed.Add;
        book.Apply(new StorageMessage.Swap(0, 1, 1, 0, 0));
        Assert.That(pushed, Does.Contain(StoreDialogController.SlotName(1)));
        Assert.That(pushed, Does.Contain(StoreDialogController.SlotName(0)), "the emptied slot is drawn again");
        pushed.Clear();
        book.Apply(new StorageMessage.Remove(0, 1));
        Assert.That(pushed, Does.Contain(StoreDialogController.SlotName(1)));
    }

    [Test]
    [GameData]
    public void ItemEventsRefreshTheCountText()
    {
        Packs();
        var book = NewBook();
        var c = new StoreDialogController { Book = book };
        var h = Load(c, NewModel());
        c.Process();
        book.Apply(new StorageMessage.Add(0, Item(20000001, 1, 0)));
        Assert.That(c.Pending, Is.EqualTo(StoreDialogController.PendingText));
        c.Process();
        Assert.That(Rt.ToString(h.Get(h.Child("m_expand"), "text")), Is.EqualTo("1/36"));
        book.Apply(new StorageMessage.Remove(0, 1));
        c.Process();
        Assert.That(Rt.ToString(h.Get(h.Child("m_expand"), "text")), Is.EqualTo("0/36"));
        book.Apply(new StorageMessage.Currency(77));
        Assert.That(Digits(Rt.ToString(h.Get(h.Child("m_meso"), "text"))), Is.EqualTo("77"));
    }

    [Test]
    [GameData]
    public void BuyingSlotsExtendsThenPlaysTheExpandEffectAndKeepsTheDialogOpen()
    {
        var w = Rig();
        Load(w.C, w.Model);
        int closed = 0, effects = 0;
        w.C.Closed += () => closed++;
        w.C.ExpandEffect += () => effects++;
        w.Sent.Clear();
        w.Book.Apply(new StorageMessage.Extend(6));      // OnExtend: only the size changes, no dialog event
        Assert.That(effects, Is.EqualTo(0));
        w.Book.Apply(new StorageMessage.Close());        // type 7: the expand effect, not a close
        Assert.That(effects, Is.EqualTo(1));
        Assert.That(closed, Is.EqualTo(0), "the server's slot-purchase confirmation does not close the bank");
        Assert.That(w.Sent, Is.Empty, "and sends nothing (no sort)");
    }

    /// <summary>A bank with two items of different names (slot 20 and 3) and one more of the first name (slot 25).</summary>
    static (Wire W, UiHost H, string Name, string Other) SearchRig()
    {
        var w = Rig();
        int id = RealId(w.Model);
        string name = w.Model.Tables.ItemName(id);
        int other = new[] { 20000002, 30000001, 11300001, 12000001, 15000001 }.First(i => i != id
            && w.Model.Tables.ItemName(i) is { Length: > 0 } n && n != name && w.Model.Tables.Items.Get(i) != null);
        w.Book.Apply(new StorageMessage.Add(0, Item(id, 1, 20)));
        w.Book.Apply(new StorageMessage.Add(0, Item(other, 2, 3)));
        w.Book.Apply(new StorageMessage.Add(0, Item(id, 3, 25)));
        return (w, Load(w.C, w.Model), name, w.Model.Tables.ItemName(other));
    }

    static bool SearchMark(UiHost h, StoreDialogController c, int slot) =>
        h.Get(c.GetBinding(StoreDialogController.SlotName(slot)), "updateIconSearchOn") is true;

    /// <summary>The names are compared in their text form (FUN_1413fa9b0), so Hangul typed in parts finds its item too.</summary>
    [Test]
    [GameData]
    public void TheSearchScrollsToTheFirstSlotOfTheNameAndMarksOnlyItsSlots()
    {
        var (w, h, name, other) = SearchRig();
        var c = w.C;
        Assert.That(c.FindSlotIndexByItemName(Ms2.Formats.Text.JamoSearchText.Of(name)), Is.EqualTo(20));
        Assert.That(c.FindSlotIndexByItemName(""), Is.EqualTo(-1));
        var pushed = new List<string>();
        c.SlotPushed += pushed.Add;
        c.OnCallback("OnItemSearch", new object[] { name.ToUpperInvariant() });
        Assert.That(w.Boxes, Is.Empty, "found");
        Assert.That((SearchMark(h, c, 20), SearchMark(h, c, 25), SearchMark(h, c, 3)), Is.EqualTo((true, true, false)));
        pushed.Clear();
        c.OnCallback("OnSelected", new object[] { other });
        Assert.That(w.Boxes, Is.Empty, "found");
        Assert.That((SearchMark(h, c, 20), SearchMark(h, c, 25), SearchMark(h, c, 3)), Is.EqualTo((false, false, true)));
        Assert.That(pushed, Is.EquivalentTo(new[] { 3, 20, 25 }.Select(StoreDialogController.SlotName)), "the last search's marks go off");
        pushed.Clear();
        c.OnCallback("OnSelected", new object[] { other });
        Assert.That(pushed, Is.Empty, "the same search again changes no mark");
        c.OnCallback("OnItemSearch", Array.Empty<object>());
        Assert.That(w.Boxes, Is.Empty, "no argument: nothing");
        Assert.That(w.Sent, Is.Empty);
    }

    /// <summary>ScrollToItem without a slot: the field empty and without the focus, box 0x937, and its OK gives both back.</summary>
    [Test]
    [GameData]
    public void ASearchWithoutAnItemEmptiesTheFieldAndTheBoxGivesTheFocusBack()
    {
        var (w, h, _, _) = SearchRig();
        var input = h.Child("m_inputSearch");
        h.Set(input, "text", "no such item"); h.Set(input, "focused", 1);
        w.C.OnCallback("OnItemSearch", new object[] { "no such item" });
        var box = w.Boxes.Single();
        Assert.That((box.Type, box.Msg), Is.EqualTo((0, w.Model.Tables.Common(0x937))));
        Assert.That((Rt.ToString(h.Get(input, "text")), Rt.ToNumber(h.Get(input, "focused"))), Is.EqualTo(("", 0d)));
        w.Model.TopLayer = null;
        box.Callback(0, box);
        Assert.That((w.Model.TopLayer, Rt.ToNumber(h.Get(input, "focused"))), Is.EqualTo((h.Id, 1d)));
    }

    /// <summary>UpdateSearchCandidates (uistatuseventlistener.cpp:946): the names of the whole bank under the focused field.</summary>
    [Test]
    [GameData]
    public void TypingInTheSearchOffersTheMatchingNamesOnce()
    {
        var (w, h, name, _) = SearchRig();
        var input = h.Child("m_inputSearch");
        void Type(string text) { h.Set(input, "text", text); h.Invoke(input, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" })); }
        double Offered() => h.Get(input, "m_candidate") is { } l ? Rt.ToNumber(h.Get(l, "length")) : 0;
        h.Set(input, "focused", 0);
        Type(name);
        Assert.That(Offered(), Is.EqualTo(0), "not focused");
        h.Set(input, "focused", 1);
        Type(name.ToUpperInvariant() + "  ");
        Assert.That((Offered(), Rt.ToNumber(h.Get(input, "m_rowCount"))), Is.EqualTo((1d, 1d)), "two stacks of the name: one row");
        Type("no such item");
        Assert.That(Offered(), Is.EqualTo(0));
        w.C.Close();
        Assert.That(() => w.C.OnSearchTextChanged(), Throws.Nothing);
    }

    /// <summary>vfunc_13 (uistatuseventlistener.cpp:774-808): the movie sends nothing on Enter by itself.</summary>
    [Test]
    [GameData]
    public void EnterRunsTheSearchOnlyWhileTheBankIsTheTopDialog()
    {
        var (w, h, name, _) = SearchRig();
        var input = h.Child("m_inputSearch");
        h.Set(input, "text", name); h.Set(input, "focused", 1);
        w.Model.TopLayer = "another";
        Assert.That(w.C.EnterKey(), Is.False, "another dialog is the top one");
        Assert.That(SearchMark(h, w.C, 20), Is.False);
        w.Model.TopLayer = h.Id;
        Assert.That(w.C.EnterKey(), Is.True);
        Assert.That(SearchMark(h, w.C, 20), Is.True, "searched");
        Assert.That(Rt.ToNumber(h.Get(input, "focused")), Is.EqualTo(0), "the dialog took the focus");
        Assert.That(w.C.EnterKey(), Is.True, "taken without the focus too");
        Assert.That((w.Sent.Count, w.Boxes.Count), Is.EqualTo((0, 0)));
        w.C.Close();
        Assert.That(w.C.EnterKey(), Is.False, "closed");
    }

    [Test]
    [GameData]
    public void IdleProcessAllocatesNothing()
    {
        Packs();
        var c = new StoreDialogController { Book = NewBook() };
        Load(c, NewModel());
        for (int i = 0; i < 5000; i++) c.Process();     // past the tiered JIT's call counting
        // 100000 calls: one allocating call would cost 2.4 MB at the least; the least of up to 5 windows (Alloc.Least)
        // leaves out the runtime's one-time charge to the thread in a long loop, so the bound is a few hundred bytes
        long window = Alloc.Least(() => { for (int i = 0; i < 100_000; i++) c.Process(); });
        Assert.That(window, Is.LessThan(256), "Process allocates per call");
    }

    /// <summary>A record of a pet the player named: the pet's own name is what the search compares.</summary>
    static EquipItem Pet(int id, long uid, short slot, string name) { var e = Item(id, uid, slot); e.PetName = name; return e; }

    /// <summary>Names of one length in a language the client's code page lacks were all equal ("??"), so a search marked
    /// every one of them.</summary>
    [Test]
    [GameData]
    public void ASearchInAnyLanguageMarksOnlyTheItemOfThatName()
    {
        var w = Rig();
        int pet = Enumerable.Range(60000001, 400).FirstOrDefault(i => w.Model.Tables.Items.Get(i) is { IsPetItem: true });
        if (pet == 0) Assert.Ignore("no pet item in this data");
        string[] names = { "\u0e14\u0e32\u0e1a", "\u0e42\u0e25\u0e48", "\u5251\u76fe", "\u5200\u67aa", "\u00c9p\u00e9e", "\u00c8p\u00e8e" };
        for (int i = 0; i < names.Length; i++) w.Book.Apply(new StorageMessage.Add(0, Pet(pet, i + 1, (short)i, names[i])));
        var h = Load(w.C, w.Model);
        for (int i = 0; i < names.Length; i++)
        {
            string shown = ItemTooltip.FormatName(w.Model.Tables, InventoryController.ToItem(w.Book.Slot(i), w.Model.Tables.Items));
            Assert.That(shown, Does.Contain(names[i]));
            Assert.That(w.C.FindMatchingItemNames(Ms2.Formats.Text.JamoSearchText.Of(names[i])), Is.EqualTo(new[] { shown }), "offered");
            w.C.OnCallback("OnItemSearch", new object[] { shown.ToUpperInvariant() });
            Assert.That(Enumerable.Range(0, names.Length).Where(s => SearchMark(h, w.C, s)), Is.EqualTo(new[] { i }), "marked");
        }
        Assert.That(w.Boxes, Is.Empty);
    }

    /// <summary>A bank of <paramref name="n"/> items, their names as different as the data allows.</summary>
    static Wire FullBank(int n)
    {
        var w = Rig();
        var ids = new List<int>();
        var seen = new HashSet<string>();
        for (int i = 20000000; i < 21000000 && ids.Count < n; i++)
            if (w.Model.Tables.ItemName(i) is { Length: > 0 } name && w.Model.Tables.Items.Get(i) is { IsPetItem: false, IsScoreItem: false } && seen.Add(name)) ids.Add(i);
        if (ids.Count == 0) Assert.Ignore("no named items in this data");
        w.Book.Apply(new StorageMessage.Extend(n));
        w.Book.Apply(new StorageMessage.ListLoad(0, Enumerable.Range(0, n).Select(i => Item(ids[i % ids.Count], i + 1, (short)i)).ToList()));
        Assert.That(w.Book.All.Count(), Is.EqualTo(n));
        return w;
    }

    /// <summary>Every key typed looks at every stored item. The text form of a name is made once, so a key costs what reading
    /// the items costs and no string per item.</summary>
    [Test]
    [GameData]
    public void AKeyTypedInTheSearchMakesNoTextPerItem()
    {
        const int n = 2000;
        var w = FullBank(n);
        var tables = w.Model.Tables;
        void Read() { foreach (var e in w.Book.All) ItemTooltip.FormatName(tables, InventoryController.ToItem(e, tables.Items)); }
        const string form = "no such item";
        Load(w.C, w.Model);
        Assert.That(w.C.FindMatchingItemNames(form), Is.Empty);
        Read();
        long read = Alloc.Least(Read), key = Alloc.Least(() => w.C.FindMatchingItemNames(form));
        TestContext.WriteLine($"{n} items: read {read} B, a key {key} B");
        Assert.That(key - read, Is.LessThan(n * 8), "more than the items' own reads");
    }

    /// <summary>The client's search only sets every slot's mark. A search that changes no mark draws no slot again: it costs what
    /// reading the items costs, and the box.</summary>
    [Test]
    [GameData]
    public void ASearchWithoutAMatchDrawsNoSlotAgain()
    {
        const int n = 2000;
        var w = FullBank(n);
        var tables = w.Model.Tables;
        void Read() { foreach (var e in w.Book.All) ItemTooltip.FormatName(tables, InventoryController.ToItem(e, tables.Items)); }
        Load(w.C, w.Model);
        var pushed = new List<string>();
        w.C.SlotPushed += pushed.Add;
        w.C.Search("no such item");
        Assert.That((pushed.Count, w.Boxes.Count), Is.EqualTo((0, 1)), "no slot, one box");
        long read = Alloc.Least(Read), search = Alloc.Least(() => w.C.Search("no such item"));
        TestContext.WriteLine($"{n} items: read {read} B, a search {search} B");
        Assert.That(search - read, Is.LessThan(n * 200), "more than the items' own reads");
    }

    // ---- the sends -------------------------------------------------------------------------------------------------

    sealed class Wire
    {
        public readonly List<Ms2.Net.Wire.IOutPacket> Sent = new();
        public readonly List<string> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public StoreDialogController C;
        public StorageSender Sender;
        public StorageBook Book;
        public UiModel Model;
        public long InvMeso = 1000;
        public EquipItem InvItem;
    }

    static Wire Rig(long meso = 0, bool ready = true)
    {
        Packs();
        var w = new Wire { Model = NewModel() };
        w.Book = ready ? NewBook(meso) : new StorageBook();
        w.Book.MaxStackOf = _ => 99;
        w.Sender = new StorageSender(w.Book) { Send = w.Sent.Add, InventoryMeso = () => w.InvMeso, DepositMax = () => 100000, WithdrawMax = () => 100000,
            FindInventoryItem = u => w.InvItem != null && w.InvItem.Uid == u ? w.InvItem : null };
        w.C = new StoreDialogController { Book = w.Book, Sender = w.Sender, ShowData = w.Boxes.Add };
        w.C.NoticeText += w.Notices.Add;
        return w;
    }

    [Test]
    [GameData]
    public void LoadingASlowStoreAsksForItAndSortOnCloseAndTheSortButtonAreSent()
    {
        var w = Rig(ready: false);
        Load(w.C, w.Model);
        Assert.That(w.Sent.Select(p => p.GetType()), Is.EqualTo(new[] { typeof(StorageLoadRequest) }), "OnLoadInit: RequestLoad");
        w.Sent.Clear();
        w.C.OnCallback("onClickSort", new object[0]);
        Assert.That(w.Sent.Single(), Is.InstanceOf<StorageCloseRequest>(), "the sort button is CStore::RequestClose");
        w.Sent.Clear();
        w.C.Close();
        Assert.That(w.Sent.Single(), Is.InstanceOf<StorageSortRequest>(), "closing the dialog asks the server to sort the bank");
    }

    /// <summary>UIObject::vfunc_47 (uistatuseventlistener.cpp:598 and :549): the bank holds the own pc's move and skill
    /// channels from its load to its close, and with the skill channel the mouse wheel.</summary>
    [Test]
    [GameData]
    public void TheBankHoldsTheMoveKeyAndTheWheelUntilItCloses()
    {
        var w = Rig();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false)));
        Load(w.C, w.Model);
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.WheelHeld, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true, false)));
        w.C.Close();
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.WheelHeld), Is.EqualTo((false, false)));
    }

    [Test]
    [GameData]
    public void ClosingAnNpcOpenedBankEndsTheTalkBeforeTheSort()
    {
        var w = Rig();
        var order = new List<string>();
        w.C.IsTalking = () => true;
        w.C.EndTalk = () => order.Add("talk0");
        w.Sender.Send = p => order.Add(p.GetType().Name);
        Load(w.C, w.Model);
        w.Sent.Clear();
        w.C.Close();
        Assert.That(order, Is.EqualTo(new[] { "talk0", nameof(StorageSortRequest) }));
    }

    [Test]
    [GameData]
    public void ClosingABankOpenedWithoutATalkSendsNoTalkEnd()
    {
        var w = Rig();
        int ends = 0;
        w.C.IsTalking = () => false;
        w.C.EndTalk = () => ends++;
        Load(w.C, w.Model);
        w.Sent.Clear();
        w.C.Close();
        Assert.That(ends, Is.EqualTo(0));
        Assert.That(w.Sent.Single(), Is.InstanceOf<StorageSortRequest>());
    }

    // UIStoreDialog::vfunc_71 (@0x141b0f2b0): with no npc talk the close button and Esc ask first (type 1, tag askClose);
    // answer 0 closes (OnMessage :636-645), any other answer keeps the bank.
    [Test]
    [GameData]
    public void ABankClosedWithoutATalkAsksFirstAndOnlyAnswerZeroCloses()
    {
        var w = Rig();
        w.C.IsTalking = () => false;
        var host = Load(w.C, w.Model);
        int closes = 0;
        w.C.Closed += () => closes++;
        w.Sent.Clear();
        var ei = host.RT.GetClass("flash.external.ExternalInterface");
        host.Invoke(ei, "call", host.Id, "onCloseDialog");
        Assert.That(closes, Is.EqualTo(0), "the close button asks, it does not close");
        var box = w.Boxes.Single();
        Assert.That((box.Type, box.Extra, box.Msg), Is.EqualTo((1, StoreDialogController.AskCloseTag,
            w.Model.Tables.Common(StoreDialogController.AskCloseText) ?? "")));
        Assert.That(box.Callback(1, box), Is.True, "any other answer closes the box");
        Assert.That(closes, Is.EqualTo(0));
        Assert.That(w.Sent, Is.Empty);

        Assert.That(w.C.EscapeKey(), Is.True, "Esc asks the same");
        Assert.That((closes, w.Boxes.Count), Is.EqualTo((0, 2)));
        box = w.Boxes.Last();
        Assert.That(box.Extra, Is.EqualTo(StoreDialogController.AskCloseTag));
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(closes, Is.EqualTo(1), "answer 0 closes the bank");
        Assert.That(w.Sent.Single(), Is.InstanceOf<StorageSortRequest>());
    }

    [Test]
    [GameData]
    public void TheHomeBankAsksWithItsOwnTextUntilTheClose()
    {
        var w = Rig();
        w.C.IsTalking = () => false;
        Load(w.C, w.Model);
        w.C.SetHomeBank();     // OnHomeBank's FUN_141b10ba0(1)
        Assert.That(w.C.HomeBank, Is.True);
        w.C.EscapeClose();
        Assert.That(w.Boxes.Single().Msg, Is.EqualTo(w.Model.Tables.Common(StoreDialogController.AskCloseHomeBankText) ?? ""));
        w.C.Close();
        Assert.That(w.C.HomeBank, Is.False, "vfunc_67 clears m_190");
    }

    [Test]
    [GameData]
    public void ANpcTalkBankClosesWithoutAsking()
    {
        var w = Rig();
        w.C.IsTalking = () => true;
        var host = Load(w.C, w.Model);
        int closes = 0;
        w.C.Closed += () => closes++;
        var ei = host.RT.GetClass("flash.external.ExternalInterface");
        host.Invoke(ei, "call", host.Id, "onCloseDialog");
        Assert.That(closes, Is.EqualTo(1), "CanUse is false while talking: vfunc_67 at once");
        Assert.That(w.Boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheObjectStoreWindowNeverAsks()
    {
        var boxes = new List<MessageBoxData>();
        var c = new ObjectStoreDialogController { ShowData = boxes.Add, IsTalking = () => false };
        Assert.That(c.AskClose(), Is.False, "UIObjectStoreDialog is a UIDialog: its vfunc_71 is 0");
        Assert.That(boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void ARealStoreIsNotAskedForAgain()
    {
        var w = Rig();
        Load(w.C, w.Model);
        Assert.That(w.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMesoButtonsAskInAnInputBoxAndItsAnswerIsChecked()
    {
        var w = Rig(meso: 500);
        Load(w.C, w.Model);
        w.C.OnCallback("onClickDeposit", new object[0]);
        var box = w.Boxes.Single();
        Assert.That(box.Callback(0, box), Is.True);       // no typed text: nothing, the box closes
        Assert.That(w.Sent, Is.Empty);
        box.ClickedTag = "deposit,300";
        Assert.That(box.Callback(1, box), Is.True, "the no button");
        Assert.That(w.Sent, Is.Empty);
        Assert.That(box.Callback(0, box), Is.True);
        var req = (StorageMesoRequest)w.Sent.Single();
        Assert.That((req.Action, req.Amount), Is.EqualTo(((byte)1, 300L)));
        w.Sent.Clear();
        box.ClickedTag = "deposit,5000";                   // more than the bag holds: refused, the box stays
        Assert.That(box.Callback(0, box), Is.False);
        Assert.That(w.Sent, Is.Empty);
        w.C.OnCallback("onClickWithDraw", new object[0]);
        var box2 = w.Boxes[1];
        box2.ClickedTag = "withdraw,200";
        Assert.That(box2.Callback(0, box2), Is.True);
        var out2 = (StorageMesoRequest)w.Sent.Single();
        Assert.That((out2.Action, out2.Amount), Is.EqualTo(((byte)0, 200L)));
        w.Sent.Clear();
        box2.ClickedTag = "withdraw,501";
        Assert.That(box2.Callback(0, box2), Is.False, "more than the bank holds");
        Assert.That(w.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMesoButtonsAreRefusedWithADeadPlayer()
    {
        var w = Rig(meso: 500);
        w.Sender.PlayerAlive = () => false;
        var shown = new List<StorageErrorText>();
        w.Sender.Notify = shown.Add;
        Load(w.C, w.Model);
        w.C.OnCallback("onClickDeposit", new object[0]);
        w.C.OnCallback("onClickWithDraw", new object[0]);
        Assert.That(w.Boxes, Is.Empty);
        Assert.That(shown, Is.EqualTo(new[] { new StorageErrorText(StorageErrorKind.Notice, 0x42, null), new StorageErrorText(StorageErrorKind.Notice, 0x42, null) }));
    }

    [Test]
    [GameData]
    public void TheExpandButtonConfirmsThenSendsOnYes()
    {
        var w = Rig();
        w.Book.MaxExtended = () => 100;                          // room to grow: the confirm box is offered
        w.C.ExpandPrice = () => 1000;
        Load(w.C, w.Model);
        w.C.OnCallback("onClickExpandSlot", new object[0]);
        var box = w.Boxes.Single();
        // UIStoreDialog::vfunc_28 (@0x141b0fa40, uistatuseventlistener.cpp:720): Common 0x2a8 formatted with price and slot step 6
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(w.Model.Tables.Common(0x2a8), "1,000", 6)));
        Assert.That(box.Msg, Does.Not.Contain("{0}").And.Not.Contain("{1}"));
        Assert.That(box.Callback(1, box), Is.True);
        Assert.That(w.Sent, Is.Empty, "the no button");
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(w.Sent.Single(), Is.InstanceOf<StorageExtendRequest>());
    }

    [Test]
    [GameData]
    public void ADropBetweenBankSlotsMovesAndOntoItselfDoesNot()
    {
        var w = Rig();
        w.Book.Apply(new StorageMessage.Add(0, Item(20000001, 7, 2)));
        Load(w.C, w.Model);
        var from = StoreDialogController.SlotName(2);
        w.C.SlotDroppedOn(from, from, w.C);
        Assert.That(w.Sent, Is.Empty);
        w.C.SlotDroppedOn(StoreDialogController.SlotName(9), from, w.C);
        var move = (StorageMoveRequest)w.Sent.Single();
        Assert.That((move.Uid, move.ToSlot), Is.EqualTo((7L, (short)9)));
    }

    /// <summary>StoreSlot::vfunc_20 / vfunc_21 (storeslot.cpp:391-411), the move's own sound (:368-375) and the right clicks' (FUN_140de31f0 /
    /// FUN_140de2dc0 given the item's data); a bag item dropped on the bank and a refused or asked send play nothing.</summary>
    [Test]
    [GameData]
    public void ABankItemSoundsWhenPickedUpPutDownMovedAndRightClicked()
    {
        var (bag, _) = BagWith();
        var w = BankedRig(Item(RealId(Rig().Model), 50, 2, 1), bag);
        var sounds = new List<long>();
        w.C.ItemSound = it => sounds.Add(it.Uid);
        var slots = w.C.Host.DragSlots;
        string from = StoreDialogController.SlotName(2), empty = StoreDialogController.SlotName(9);
        NotifyDragSlot.SlotDragStart(slots, new object[] { empty });
        Assert.That(sounds, Is.Empty, "an empty slot");
        NotifyDragSlot.SlotDragStart(slots, new object[] { from });
        Assert.That(sounds, Is.EqualTo(new[] { 50L }), "picked up");
        NotifyDragSlot.SlotDragEnd(slots, new object[] { from, from });
        Assert.That((sounds.Count, w.Sent.Count), Is.EqualTo((2, 0)), "put back: the sound, nothing sent");
        sounds.Clear();
        NotifyDragSlot.SlotDragEnd(slots, new object[] { from, empty });
        Assert.That((sounds.Count, w.Sent.Count), Is.EqualTo((2, 1)), "moved: the send's sound and the drag end's");

        sounds.Clear(); w.Sent.Clear();
        w.C.OnCallback("notifySlotUse", new object[] { from, 1 });
        Assert.That((sounds.Count, w.Sent.Count), Is.EqualTo((1, 1)), "a right click withdraws with the sound");
        w.Sender.CanMove = _ => false;
        w.C.OnCallback("notifySlotUse", new object[] { from, 1 });
        w.C.UseStoreOut(50, 1);
        Assert.That((sounds.Count, w.Sent.Count), Is.EqualTo((1, 1)), "a refused withdraw is silent");
        w.Sender.CanMove = _ => true;
        w.C.UseStoreOut(50, 1);
        Assert.That((sounds.Count, w.Sent.Count), Is.EqualTo((1, 2)), "the count box's answer sends without a sound");

        sounds.Clear(); w.Sent.Clear();
        var item = Bagged(w.Model, 12, 1, null);
        w.InvItem = item.Record = new EquipItem { Id = item.Data.Id, Uid = 12, Amount = 1 };
        w.C.DepositFromInventory(item);
        Assert.That((sounds.Single(), w.Sent.Count), Is.EqualTo((12L, 1)), "a right click in the bag deposits with the sound");
        w.C.SlotDroppedOn(empty, "InventoryDialog.0", new Bag { Uid = 12, Found = item });
        Assert.That((sounds.Count, w.Sent.Count), Is.EqualTo((1, 2)), "a drop from the bag: the bag slot's own sounds only");
        w.InvItem = null;
        w.C.DepositFromInventory(item);
        Assert.That((sounds.Count, w.Sent.Count), Is.EqualTo((1, 2)), "a deposit that is not sent is silent");
    }

    sealed class Bag : IInvenSlotOwner
    {
        public long? Uid; public Ms2.Ui.Items.Item Found;
        public long? InvenSlotUid(string name) => Uid;
        public Ms2.Ui.Items.Item FindItem(long uid) => Found;
        public bool CanEquipItem(Ms2.Ui.Items.Item item, int slot, int layer) => false;
        public void RequestEquipItem(Ms2.Ui.Items.Item item, int slot, int layer) { }
        public bool IsDragSlot(string name) => true;
        public void RefreshSlot(string name) { Refreshed++; }
        public int Refreshed;
        public void SlotDropUnresolved(string name) { }
    }

    static Ms2.Ui.Items.Item Bagged(UiModel model, long uid, int count, EquipItem record)
    {
        var item = Ms2.Ui.Items.Item.Create(model.Tables.Items, RealId(model), 1);
        if (item == null) Assert.Ignore("no item data");
        item.Uid = uid; item.Count = (uint)count; item.Record = record;
        return item;
    }

    [Test]
    [GameData]
    public void ADropFromTheBagDepositsAndARefusedOneSendsNothing()
    {
        var w = Rig();
        Load(w.C, w.Model);
        var item = Bagged(w.Model, 11, 1, null);
        w.InvItem = new EquipItem { Id = item.Data.Id, Uid = 11, Amount = 1 };
        item.Record = w.InvItem;
        var bag = new Bag { Uid = 11, Found = item };
        w.C.SlotDroppedOn(StoreDialogController.SlotName(4), "InventoryDialog.0", bag);
        var dep = (StorageDepositRequest)w.Sent.Single();
        Assert.That((dep.Uid, dep.Slot, dep.Count), Is.EqualTo((11L, (short)4, 1)));
        Assert.That(bag.Refreshed, Is.EqualTo(1), "the source is pushed again, nothing moves before the server answers");
        w.Sent.Clear();
        w.Book.Allowed = _ => false;
        w.C.SlotDroppedOn(StoreDialogController.SlotName(4), "InventoryDialog.0", bag);
        Assert.That(w.Sent, Is.Empty, "an item the bank refuses");
        Assert.That(w.Notices.Count, Is.EqualTo(1));
        w.Book.Allowed = null;
        bag.Found = null;                                  // gone from the bag
        w.C.SlotDroppedOn(StoreDialogController.SlotName(4), "InventoryDialog.0", bag);
        Assert.That(w.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void ADropOfAStackThatAsksACountOpensTheSwapBoxAndItsYesDepositsIntoTheDroppedSlot()
    {
        var w = Rig();
        Load(w.C, w.Model);
        var item = Bagged(w.Model, 13, 5, null);
        w.InvItem = new EquipItem { Id = item.Data.Id, Uid = 13, Amount = 5 };
        item.Record = w.InvItem;
        Assert.That(Ms2.Ui.Items.ItemTradeRules.AsksCount(item, 0), Is.True, "the test item is a stack that asks a count");
        var bag = new Bag { Uid = 13, Found = item };
        w.C.SlotDroppedOn(StoreDialogController.SlotName(6), "InventoryDialog.0", bag);
        Assert.That(w.Sent, Is.Empty, "nothing goes out before the box is answered");
        var box = w.Boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.InventorySlot, box.InputDefault), Is.EqualTo((5, StoreDialogController.SwapStoreInBox, 13L, 6, "5")));
        w.C.SwapStoreIn(13, 6, 3);
        var dep = (StorageDepositRequest)w.Sent.Single();
        Assert.That((dep.Uid, dep.Slot, dep.Count), Is.EqualTo((13L, (short)6, 3)));
    }

    [Test]
    public void TheCountBoxTagsGoToTheirOwnAnswers()
    {
        var c = new MessageBoxController();
        var got = new List<string>();
        c.UseStoreIn = (u, n) => got.Add($"in {u} {n}");
        c.UseStoreOut = (u, n) => got.Add($"out {u} {n}");
        c.SwapStoreIn = (u, s, n) => got.Add($"swap {u} {s} {n}");
        c.data = new MessageBoxData(5) { ItemUid = 41, InventorySlot = 6 };
        Assert.That(c.HandleArgTag(0, "usestorein,3"), Is.True);
        Assert.That(c.HandleArgTag(0, "usestoreout,4"), Is.True);
        Assert.That(c.HandleArgTag(0, "swapstorein,5"), Is.True);
        Assert.That(c.HandleArgTag(1, "swapstorein,9"), Is.True, "the no button answers nothing");
        Assert.That(got, Is.EqualTo(new[] { "in 41 3", "out 41 4", "swap 41 6 5" }));
    }

    [Test]
    [GameData]
    public void ARightClickWithdrawOfAStackAsksTheCountWithTheBankSlot()
    {
        var banked = Item(RealId(Rig().Model), 50, 2, 30);
        var (bag, _) = BagWith(Item(20000002, 61, 1, 1));
        var w = BankedRig(banked, bag);
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 1 });
        Assert.That(w.Sent, Is.Empty, "the stack asks a count");
        Assert.That(w.Boxes.Single().InventorySlot, Is.EqualTo(2), "m_nIndex, not the bag slot");
    }

    [Test]
    [GameData]
    public void AWithdrawAnswerBoundToAnotherCharacterIsRefusedWithoutABox()
    {
        var bound = Item(20000001, 50, 2, 3); bound.BindingId = 99;
        var (bag, _) = BagWith();
        var w = BankedRig(bound, bag);
        int boxes = 0;
        w.C.ShowBox = (_, _) => boxes++;
        w.C.UseStoreOut(50, 1);
        Assert.That(w.Sent, Is.Empty);
        Assert.That(boxes, Is.EqualTo(0), "FUN_140de31f0 returns silently (store.cpp:633)");
    }

    [Test]
    [GameData]
    public void ARightClickInTheBagDepositsTheStackIntoTheFirstFreeSlot()
    {
        var w = Rig();
        w.Book.Apply(new StorageMessage.Add(0, Item(20000001, 7, 0)));
        Load(w.C, w.Model);
        var item = Bagged(w.Model, 12, 1, null);
        w.InvItem = new EquipItem { Id = item.Data.Id, Uid = 12, Amount = 1 };
        item.Record = w.InvItem;
        w.C.DepositFromInventory(item);
        var dep = (StorageDepositRequest)w.Sent.Single();
        Assert.That((dep.Uid, dep.Slot), Is.EqualTo((12L, (short)1)), "AvailableSlot: the first empty slot");
    }

    static (InventoryView Bag, ItemBook Book) BagWith(params EquipItem[] items)
    {
        var b = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 4, MaxStackOf = _ => 99 };
        foreach (var it in items) b.TryAdd(it);
        return (new InventoryView(b), b);
    }

    static Wire BankedRig(EquipItem banked, InventoryView bag, long self = 7)
    {
        var w = Rig();
        w.Book.Apply(new StorageMessage.Add(0, banked));
        w.Sender.CanMove = it => StorageSender.BindingAllows(it, self);
        w.C.InventoryBag = () => bag;
        w.C.SelfId = () => self;
        w.C.TabName = t => "tab" + t;
        w.C.OpenInventory = () => w.C;                     // any open window
        Load(w.C, w.Model);
        w.Sent.Clear();
        return w;
    }

    [Test]
    [GameData]
    public void ARightClickInTheBankWithdrawsTheStackIntoTheFirstFreeBagSlot()
    {
        var banked = Item(20000001, 50, 2, 1);
        var (bag, _) = BagWith(Item(20000002, 60, 0, 1));
        var w = BankedRig(banked, bag);
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 1 });
        var wd = (StorageWithdrawRequest)w.Sent.Single();
        Assert.That((wd.Uid, wd.Slot, wd.Count), Is.EqualTo((50L, (short)1, 1)), "FindEmptySlot: the first empty cell of the item's tab");
        w.Sent.Clear();
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 0 });
        Assert.That(w.Sent.Single(), Is.InstanceOf<StorageWithdrawRequest>(), "the double click is the same withdraw");
        w.Sent.Clear();
        w.C.ShiftHeld = () => true;
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 0 });
        Assert.That(w.Sent, Is.Empty, "a double click with Shift does nothing");
    }

    [Test]
    [GameData]
    public void AStackableWithdrawGoesToSlotZeroWhenTheBagStacksHaveRoom()
    {
        var banked = Item(20000001, 50, 2, 1);
        var (bag, _) = BagWith(Item(20000001, 60, 0, 90), Item(20000002, 61, 1, 1));
        var w = BankedRig(banked, bag);
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 1 });
        Assert.That(((StorageWithdrawRequest)w.Sent.Single()).Slot, Is.EqualTo((short)0), "FUN_140a612b0: room in a stack");
    }

    [Test]
    [GameData]
    public void AClosedSurvivalTabRefusesTheBankMovesBeforeTheirBoxes()
    {
        var bound = Item(20000001, 50, 2, 1); bound.BindingId = 99;
        var (bag, _) = BagWith(Item(20000002, 60, 0, 1));
        var w = BankedRig(bound, bag);
        int boxes = 0;
        w.C.ShowBox = (_, _) => boxes++;
        var asked = new List<int>();
        w.C.SurvivalRefused = id => { asked.Add(id); return true; };
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 1 });
        w.C.DropToInventory(StoreDialogController.SlotName(2), 1, bag, null);
        var inBag = Bagged(w.Model, 60, 1, null);
        inBag.Record = new EquipItem { Id = inBag.Data.Id, Uid = 60, Amount = 1 };
        w.C.DepositFromInventory(inBag);
        Assert.That(asked, Is.EqualTo(new[] { 20000001, 20000001, inBag.Data.Id }), "the use, the drop and the deposit ask");
        Assert.That((w.Sent.Count, boxes, w.Boxes.Count), Is.EqualTo((0, 0, 0)), "nothing sent, and not the other character's box");
    }

    [Test]
    [GameData]
    public void AWithdrawWithNoBagRoomOrAForeignBindingOrNoInventorySendsNothing()
    {
        var banked = Item(20000001, 50, 2, 1);
        var (full, _) = BagWith(Item(20000002, 1, 0), Item(20000002, 2, 1), Item(20000002, 3, 2), Item(20000002, 4, 3));
        var w = BankedRig(banked, full);
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 1 });
        Assert.That(w.Sent, Is.Empty, "no free slot in the tab");
        Assert.That(w.Notices.Count, Is.EqualTo(1), "notice 0x44");
        var (bag, _) = BagWith();
        var bound = Item(20000001, 51, 3, 1); bound.BindingId = 99;
        w = BankedRig(bound, bag);
        int boxes = 0;
        w.C.ShowBox = (_, _) => boxes++;
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(3), 1 });
        Assert.That(w.Sent, Is.Empty, "bound to another character");
        Assert.That(boxes, Is.EqualTo(1));
        w = BankedRig(banked, bag);
        w.C.OpenInventory = () => null;
        w.C.OnCallback("notifySlotUse", new object[] { StoreDialogController.SlotName(2), 1 });
        Assert.That(w.Sent, Is.Empty, "the inventory window is not open");
    }

    /// <summary>UIStoreDialog::vfunc_66 (uistatuseventlistener.cpp:510-531) with the inventory closed sends "openWindowPos" once;
    /// the inventory's answer (uiinventorydialog.cpp:813-824, :1569-1579) places it beside the store and never asks the store
    /// again, so an inventory that does not open (the guide refuses it, no bag yet) leaves the store where it is.</summary>
    [Test]
    [GameData]
    public void TheInventoryAnswerThatDidNotOpenTheInventoryDoesNotAskAgain()
    {
        var w = Rig();
        w.C.OpenInventory = () => null;
        Load(w.C, w.Model);
        int asks = 0;
        w.C.InventoryWindowPos += _ => { asks++; if (asks < 3) w.C.PlaceBesideOpenedInventory(); };
        w.C.PlaceBesideInventory();
        Assert.That(asks, Is.EqualTo(1), "one openWindowPos, the refused inventory's answer does not ask again");
    }

    [Test]
    [GameData]
    public void TheStoreCountBoxCarriesTheItemTheSlotAndADigitLimitedInput()
    {
        var w = Rig();
        Load(w.C, w.Model);
        w.C.ShowUseStoreCountInput(50, 20, 100, true, 3);
        w.C.ShowUseStoreCountInput(51, 7, 99, false, 4);
        Assert.That(w.Boxes.Select(b => (b.Type, b.Extra, b.ItemUid, b.InventorySlot, b.InputDefault)),
            Is.EqualTo(new[] { (5, StoreDialogController.UseStoreOutBox, 50L, 3, "20"), (5, StoreDialogController.UseStoreInBox, 51L, 4, "7") }));
        Assert.That(w.Boxes[0].InputMaxChars, Is.EqualTo(3), "the digits of the slot max");
    }

    [Test]
    [GameData]
    public void TheCountBoxAnswersCheckTheCountThenSendTheMove()
    {
        var banked = Item(20000001, 50, 2, 30);
        var (bag, _) = BagWith(Item(20000002, 60, 0, 8), Item(20000001, 61, 1, 90));
        var w = BankedRig(banked, bag);
        w.C.UseStoreOut(50, 31);
        w.C.UseStoreOut(50, 0);
        Assert.That(w.Sent, Is.Empty, "above the stack and zero are refused");
        Assert.That(w.Notices.Count, Is.EqualTo(2));
        w.C.UseStoreOut(50, 12);
        var wd = (StorageWithdrawRequest)w.Sent.Single();
        Assert.That((wd.Uid, wd.Slot, wd.Count), Is.EqualTo((50L, (short)2, 12)), "stack 61 holds 90 of 99: only 9 fit, so the first empty cell");
        w.Sent.Clear();
        w.InvItem = Item(20000002, 60, 0, 8);
        w.C.UseStoreIn(60, 9);
        w.C.UseStoreIn(60, 5);
        var dep = (StorageDepositRequest)w.Sent.Single();
        Assert.That((dep.Uid, dep.Slot, dep.Count), Is.EqualTo((60L, (short)0, 5)), "9 is more than the 8 held");
    }

    sealed class DollStub : IFittingDollSlotOwner
    {
        public readonly List<string> Destroyed = new();
        public int Refreshed;
        public bool IsDragSlot(string name) => name == "FittingDoll.0";
        public void RefreshSlot(string name) => Refreshed++;
        public void SlotDropUnresolved(string name) { }
        public void FittingDollDroppedOnBag(string source) => Destroyed.Add(source);
    }

    sealed class PetEquipStub : IPetEquipSlotOwner
    {
        public (Ms2.Ui.Items.Item Pet, long PetUid)? Entry;
        public readonly List<long> Unequipped = new();
        public int Refreshed;
        public bool IsDragSlot(string name) => name == "PetInfoBasic.EQUIP0";
        public void RefreshSlot(string name) => Refreshed++;
        public void SlotDropUnresolved(string name) { }
        public (Ms2.Ui.Items.Item Pet, long PetUid)? PetEquipSlot(string source) => source == "PetInfoBasic.EQUIP0" ? Entry : null;
        public void UnequipPetFromSlot(long petUid) => Unequipped.Add(petUid);
    }

    sealed class ScrollStub : IItemScrollSlotOwner
    {
        public readonly List<string> Removed = new();
        public bool IsDragSlot(string name) => name == "Scroll.0";
        public void RefreshSlot(string name) { }
        public void SlotDropUnresolved(string name) { }
        public bool ScrollSlotDroppedOnBag(string source) { if (!IsDragSlot(source)) return false; Removed.Add(source); return true; }
    }

    [Test]
    [GameData]
    public void StoreSlotDroppedOnInventoryOpensSwapStoreOutAndAnswersWithdraw()
    {
        var itemId = RealId(Rig().Model);
        var bankedSingle = Item(itemId, 71, 0, 1);
        var bankedStack = Item(itemId, 72, 1, 5);
        var (bag, _) = BagWith();
        var w = BankedRig(bankedSingle, bag);
        w.Book.Apply(new StorageMessage.Add(0, bankedStack));
        var inv = new InventoryController { View = bag };
        var invHost = new UiHost(TestData.Movies(new Ms2.Formats.Pack.PackSet(DataSets.Dir())).Open(inv.Movie, r => r.Budget = 20_000_000).Player, inv, w.Model);
        invHost.Player.StageW = 1280; invHost.Player.StageH = 720; invHost.Player.Translate = k => k.TrimStart('$');
        Assert.That(invHost.Load(), Is.True);
        inv.Process();

        // Single item dropped on inventory slot 1 sends Withdraw directly to slot 1
        inv.SlotDroppedOn(InventoryController.SlotName(1), StoreDialogController.SlotName(0), w.C);
        var wd1 = (StorageWithdrawRequest)w.Sent.Single();
        Assert.That((wd1.Uid, wd1.Slot, wd1.Count), Is.EqualTo((71L, (short)1, 1)));
        w.Sent.Clear();

        // A withdraw the sender refuses is silent
        var sounds = new List<long>();
        inv.ItemSound += i => sounds.Add(i.Uid);
        var allows = w.Sender.CanMove;
        w.Sender.CanMove = _ => false;
        inv.SlotDroppedOn(InventoryController.SlotName(1), StoreDialogController.SlotName(0), w.C);
        Assert.That((w.Sent.Count, sounds.Count), Is.EqualTo((0, 0)), "refused: nothing sent, no sound");
        w.Sender.CanMove = allows;
        inv.SlotDroppedOn(InventoryController.SlotName(1), StoreDialogController.SlotName(0), w.C);
        Assert.That((w.Sent.Count, sounds.Single()), Is.EqualTo((1, 71L)), "sent: one sound");
        w.Sent.Clear();

        // Stack dropped on inventory slot 2 opens swapstoreout- box, sends nothing until confirmed
        inv.SlotDroppedOn(InventoryController.SlotName(2), StoreDialogController.SlotName(1), w.C);
        Assert.That(w.Sent, Is.Empty, "swapstoreout- waits for count box answer");
        var box = w.Boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.InventorySlot, box.InputDefault),
            Is.EqualTo((5, StoreDialogController.SwapStoreOutBox, 72L, 2, "5")));

        // MessageBoxController routes "swapstoreout-,3" to SwapStoreOut -> Withdraw(72, slot 2, count 3)
        var mb = new MessageBoxController { SwapStoreOut = w.C.SwapStoreOut };
        mb.data = box;
        Assert.That(mb.HandleArgTag(1, StoreDialogController.SwapStoreOutBox + ",3"), Is.True);
        Assert.That(w.Sent, Is.Empty, "cancel sends nothing");
        Assert.That(mb.HandleArgTag(0, StoreDialogController.SwapStoreOutBox + ",3"), Is.True);
        var wd2 = (StorageWithdrawRequest)w.Sent.Single();
        Assert.That((wd2.Uid, wd2.Slot, wd2.Count), Is.EqualTo((72L, (short)2, 3)));
    }

    [Test]
    [GameData]
    public void StoreShiftClickLinksAndTransferBindingShowsDestroyBoxForDeletedOwner()
    {
        var itemId = RealId(Rig().Model);
        var rec = Item(itemId, 88, 0, 1);
        rec.Transfer.HasBinding = true;
        rec.Transfer.BindingId = 999;
        rec.Transfer.BindingName = "OldAlt";
        var (bag, _) = BagWith();
        var w = BankedRig(rec, bag);
        w.Model.HasLocalPlayer = true;
        w.C.SelfId = () => 1;
        var plainBoxes = new List<string>();
        w.C.ShowBox = (m, _) => plainBoxes.Add(m);
        var linked = new List<long>();
        w.C.LinkItem = it => linked.Add(it.Uid);
        int destroyedSound = 0;
        w.C.DestroySound = () => destroyedSound++;

        // Shift+click links the stored item into chat (StoreSlot::vfunc_15, storeslot.cpp:284)
        Assert.That(w.C.OnCallback("notifySlotShiftClick", new object[] { StoreDialogController.SlotName(0) }), Is.True);
        Assert.That(linked, Is.EqualTo(new[] { 88L }));

        // Living alt in account (DAT_143ab2a30): shows box 0xfc and sends nothing
        w.C.AccountHasCharacter = id => id is 1 or 999;
        Assert.That(w.C.WithdrawSlot(0), Is.True);
        Assert.That(w.Sent, Is.Empty, "bound to living alt: never withdraws");
        Assert.That(plainBoxes.Last(), Is.EqualTo(w.Model.Tables.Common(0xfc)));

        // Deleted alt (not in DAT_143ab2a30): opens destroy_store_item box (mustCheck=true, type 0x1a)
        w.Boxes.Clear();
        w.C.AccountHasCharacter = id => id == 1;
        Assert.That(w.C.WithdrawSlot(0), Is.True);
        Assert.That(w.Sent, Is.Empty, "destroy confirm sends nothing before checked yes");
        var delBox = w.Boxes.Single();
        Assert.That((delBox.Type, delBox.Extra, delBox.ItemUid, delBox.MustCheck),
            Is.EqualTo((0x1a, StoreDialogController.DestroyStoreItemBox, 88L, true)));

        // MessageBoxController routes destroy_store_item: unchecked sends nothing, checked yes sends mode 10
        var mb = new MessageBoxController { DestroyStoreItem = uid => w.C.ConfirmDestroyStoreItem(uid) };
        mb.data = delBox;
        Assert.That(mb.HandleArgTag(0, StoreDialogController.DestroyStoreItemBox + ",false"), Is.True);
        Assert.That(w.Sent, Is.Empty, "unchecked destroy_store_item sends nothing");
        Assert.That(mb.HandleArgTag(0, StoreDialogController.DestroyStoreItemBox + ",true"), Is.True);
        var del = (StorageDeleteRequest)w.Sent.Single();
        Assert.That((del.Uid, destroyedSound), Is.EqualTo((88L, 1)));
    }

    /// <summary>A bank with a deleted character's item (uid 88, slot 0) and an answer to its destroy question.</summary>
    sealed class DestroyRig
    {
        public readonly Wire W;
        public int Sounds;
        readonly MessageBoxController mb;

        public DestroyRig()
        {
            var rec = Item(RealId(Rig().Model), 88, 0, 1);
            rec.Transfer.HasBinding = true;
            rec.Transfer.BindingId = 999;
            rec.Transfer.BindingName = "OldAlt";
            W = BankedRig(rec, BagWith().Bag, self: 1);
            W.C.ShowBox = (_, _) => { };
            W.C.CursorOverUi = () => false;
            W.C.AccountHasCharacter = id => id == 1;
            W.C.DestroySound = () => Sounds++;
            mb = new MessageBoxController { DestroyStoreItem = uid => W.C.ConfirmDestroyStoreItem(uid) };
        }

        public MessageBoxData Ask(int slot = 0)
        {
            W.Boxes.Clear();
            NotifyDragSlot.SlotDragEnd(W.C.Host.DragSlots, new object[] { StoreDialogController.SlotName(slot), "" });
            return W.Boxes.Single();
        }

        public void Yes(MessageBoxData box) { mb.data = box; mb.HandleArgTag(0, StoreDialogController.DestroyStoreItemBox + ",true"); }

        /// <summary>The uids deleted; nothing else was sent.</summary>
        public long[] Deleted => W.Sent.Select(p => ((StorageDeleteRequest)p).Uid).ToArray();
    }

    /// <summary>What the question was asked about may be gone or changed when the checked yes comes: then nothing is sent.</summary>
    [TestCase("the bank closed")]
    [TestCase("the window taken down")]
    [TestCase("the character is there after all")]
    [TestCase("the characters are unknown")]
    [TestCase("the binding is gone")]
    [TestCase("the player's own")]
    [TestCase("another bank's list")]
    [GameData]
    public void ADestroyYesSendsNothingWhenItsQuestionNoLongerHolds(string change)
    {
        var r = new DestroyRig();
        var c = r.W.C;
        var box = r.Ask();
        switch (change)
        {
            case "the bank closed": c.Close(); break;
            case "the window taken down": c.Host.Unload(); break;
            case "the character is there after all": c.AccountHasCharacter = id => id is 1 or 999; break;
            case "the characters are unknown": c.AccountHasCharacter = null; break;
            case "the binding is gone": r.W.Book.Slot(0).Transfer.HasBinding = false; break;
            case "the player's own": c.SelfId = () => 999; break;
            case "another bank's list": r.W.Book.Clear(); break;
        }
        r.W.Sent.Clear();     // a closing bank asks for its sort
        r.Yes(box);
        Assert.That((r.Deleted.Length, r.Sounds), Is.EqualTo((0, 0)), change);
    }

    /// <summary>Two drops give two questions; both answered yes before the server's answer delete once.</summary>
    [Test]
    [GameData]
    public void TwoDestroyQuestionsForOneItemDeleteItOnce()
    {
        var r = new DestroyRig();
        MessageBoxData first = r.Ask(), second = r.Ask();
        r.Yes(first);
        r.Yes(second);
        Assert.That((r.Deleted, r.Sounds), Is.EqualTo((new[] { 88L }, 1)));
        r.Yes(r.Ask());
        Assert.That((r.Deleted, r.Sounds), Is.EqualTo((new[] { 88L }, 1)), "asked again before the answer");

        r.W.Book.Apply(new StorageMessage.Error(1));
        r.Yes(r.Ask());
        Assert.That((r.Deleted, r.Sounds), Is.EqualTo((new[] { 88L, 88L }, 2)), "refused by the server: it may be asked again");
    }

    /// <summary>The question is about the item, not the slot: moved meanwhile it is still the one deleted, never what lies there now.</summary>
    [Test]
    [GameData]
    public void AnItemMovedWhileTheDestroyQuestionIsOpenIsStillTheOneDeleted()
    {
        var r = new DestroyRig();
        r.W.Book.Apply(new StorageMessage.Add(0, Item(r.W.Book.Slot(0).Id, 90, 4)));
        var box = r.Ask();
        r.W.Book.Apply(new StorageMessage.Swap(0, 90, 0, 88, 4));
        Assert.That((r.W.Book.Slot(0).Uid, r.W.Book.Slot(4).Uid), Is.EqualTo((90L, 88L)));
        r.Yes(box);
        Assert.That(r.Deleted, Is.EqualTo(new[] { 88L }));
    }

    /// <summary>StoreSlot::vfunc_17 (storeslot.cpp:293-311): every answer by what it sends. Only the checked yes for an item of a
    /// deleted character deletes, once.</summary>
    [Test]
    [GameData]
    public void AStoredItemDroppedOnTheWorldAsksToDestroyOnlyADeletedCharactersItem()
    {
        var rec = Item(RealId(Rig().Model), 88, 0, 1);
        rec.Transfer.HasBinding = true;
        rec.Transfer.BindingId = 999;
        rec.Transfer.BindingName = "OldAlt";
        var (bag, _) = BagWith();
        var w = BankedRig(rec, bag, self: 1);
        var plain = new List<string>();
        w.C.ShowBox = (m, _) => plain.Add(m);
        var slots = w.C.Host.DragSlots;
        string slot = StoreDialogController.SlotName(0);
        void DropOnTheWorld(string name) => NotifyDragSlot.SlotDragEnd(slots, new object[] { name, "" });
        MessageBoxData Ask() { w.Boxes.Clear(); DropOnTheWorld(slot); return w.Boxes.Single(); }
        var mb = new MessageBoxController { DestroyStoreItem = uid => w.C.ConfirmDestroyStoreItem(uid) };
        void Answer(MessageBoxData box, int button, bool check)
        {
            mb.data = box;
            mb.HandleArgTag(button, StoreDialogController.DestroyStoreItemBox + (check ? ",true" : ",false"));
        }

        w.C.AccountHasCharacter = id => id == 1;
        DropOnTheWorld(slot);
        Assert.That((w.Boxes.Count, plain.Count, w.Sent.Count), Is.EqualTo((0, 0, 0)), "over a window (the hook's default): nothing");

        w.C.CursorOverUi = () => false;
        DropOnTheWorld(StoreDialogController.SlotName(5));
        Assert.That((w.Boxes.Count, plain.Count, w.Sent.Count), Is.EqualTo((0, 0, 0)), "an empty slot: nothing");

        w.C.AccountHasCharacter = null;
        DropOnTheWorld(slot);
        Assert.That((w.Boxes.Count, plain.Single(), w.Sent.Count), Is.EqualTo((0, w.Model.Tables.Common(0xfc), 0)), "unknown characters: never the destroy box");
        plain.Clear();
        w.C.AccountHasCharacter = id => id is 1 or 999;
        DropOnTheWorld(slot);
        Assert.That((w.Boxes.Count, plain.Single(), w.Sent.Count), Is.EqualTo((0, w.Model.Tables.Common(0xfc), 0)), "a living character's: box 0xfc");
        plain.Clear();

        w.C.AccountHasCharacter = id => id == 1;
        var box = Ask();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.MustCheck), Is.EqualTo((0x1a, StoreDialogController.DestroyStoreItemBox, 88L, true)));
        Assert.That(w.Sent, Is.Empty, "asked, not sent");
        Answer(box, 0, false);
        Assert.That(w.Sent, Is.Empty, "yes without the check");
        Answer(Ask(), 1, true);
        Assert.That(w.Sent, Is.Empty, "no with the check");
        Answer(Ask(), 0, true);
        Assert.That(((StorageDeleteRequest)w.Sent.Single()).Uid, Is.EqualTo(88), "the checked yes");
        w.Sent.Clear();

        box = Ask();
        w.Book.Apply(new StorageMessage.Remove(0, 88));
        Answer(box, 0, true);
        Assert.That(w.Sent, Is.Empty, "the item is gone by the answer");

        var foreign = Item(rec.Id, 89, 1, 1);
        foreign.BindingId = 999;
        w.C.AccountHasCharacter = id => id is 1 or 999;
        w.Book.Apply(new StorageMessage.Add(0, foreign));
        w.Boxes.Clear();
        DropOnTheWorld(StoreDialogController.SlotName(1));
        Assert.That((w.Boxes.Count, plain.Single(), w.Sent.Count), Is.EqualTo((0, w.Model.Tables.Common(0xff), 0)), "bound to another character: box 0xff");
        plain.Clear();
        w.Book.Apply(new StorageMessage.Add(0, Item(rec.Id, 90, 2, 1)));
        DropOnTheWorld(StoreDialogController.SlotName(2));
        Assert.That((w.Boxes.Count, plain.Count, w.Sent.Count), Is.EqualTo((0, 0, 0)), "a free item goes back to its slot");
    }

    [Test]
    [GameData]
    public void InventorySlotDropDispatchesFittingDollPetEquipAndScrollOwners()
    {
        var w = Rig();
        var (bag, _) = BagWith();
        bag.SelectTab(2);
        var inv = new InventoryController { View = bag };
        var invHost = new UiHost(TestData.Movies(new Ms2.Formats.Pack.PackSet(DataSets.Dir())).Open(inv.Movie, r => r.Budget = 20_000_000).Player, inv, w.Model);
        invHost.Player.StageW = 1280; invHost.Player.StageH = 720; invHost.Player.Translate = k => k.TrimStart('$');
        Assert.That(invHost.Load(), Is.True);
        inv.Process();

        var doll = new DollStub();
        inv.SlotDroppedOn(InventoryController.SlotName(0), "FittingDoll.0", doll);
        Assert.That((doll.Destroyed, doll.Refreshed), Is.EqualTo((new[] { "FittingDoll.0" }, 1)));

        var petItem = Ms2.Ui.Items.Item.Create(w.Model.Tables.Items, RealId(w.Model), 1);
        var petEq = new PetEquipStub { Entry = (petItem, 555L) };
        // Mismatching tab (bag tab 2 vs TabOfItem = 2 in BagWith? Select tab 1 first so mismatch is tested!)
        bag.SelectTab(1);
        inv.SlotDroppedOn(InventoryController.SlotName(0), "PetInfoBasic.EQUIP0", petEq);
        Assert.That((petEq.Unequipped.Count, petEq.Refreshed), Is.EqualTo((0, 1)), "wrong bag tab does not unsummon pet");
        bag.SelectTab(bag.TabOfItem(petItem.ItemId));
        inv.SlotDroppedOn(InventoryController.SlotName(0), "PetInfoBasic.EQUIP0", petEq);
        Assert.That(petEq.Unequipped, Is.EqualTo(new[] { 555L }), "matching bag tab unsummons pet");

        var scroll = new ScrollStub();
        inv.SlotDroppedOn(InventoryController.SlotName(0), "Scroll.0", scroll);
        Assert.That(scroll.Removed, Is.EqualTo(new[] { "Scroll.0" }));

        // SystemShopController bait slot implements IItemScrollSlotOwner (uisystemshopdialog.h:39)
        var sysShop = new Ms2.Ui.Shop.SystemShopController();
        int baitId = 42;
        sysShop.CanUseBait = _ => true;
        sysShop.SetBaitId = id => baitId = id;
        var lureData = ItemSweep.All(new Ms2.Formats.Pack.PackSet(DataSets.Dir()), w.Model.Tables.Items)
            .First(d => Ms2.Ui.Items.ItemTags.ByName(d.StringTag) == 100);
        var baitItem = Ms2.Ui.Items.Item.Create(w.Model.Tables.Items, lureData.Id, 1);
        Assert.That(sysShop.OnBaitDropped(baitItem), Is.True);
        Assert.That(sysShop.IsDragSlot(sysShop.TypeName), Is.True);
        inv.SlotDroppedOn(InventoryController.SlotName(0), sysShop.TypeName, sysShop);
        Assert.That(sysShop.BaitItem, Is.Null, "dropping bait slot onto bag removes bait");
        Assert.That(baitId, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void UnwiredAccountHasCharacterNeverOffersDeleteForOtherCharacter()
    {
        var itemId = RealId(Rig().Model);
        var rec = Item(itemId, 89, 0, 1);
        rec.Transfer.HasBinding = true;
        rec.Transfer.BindingId = 999;
        rec.Transfer.BindingName = "LivingAlt";
        var (bag, _) = BagWith();
        var w = BankedRig(rec, bag);
        w.Model.HasLocalPlayer = true;
        w.C.SelfId = () => 1;
        w.C.AccountHasCharacter = null;   // unwired default must assume character exists, never offer mode-10 delete
        var plainBoxes = new List<string>();
        w.C.ShowBox = (m, _) => plainBoxes.Add(m);

        Assert.That(w.C.WithdrawSlot(0), Is.True);
        Assert.That(w.Sent, Is.Empty, "bound to other character never withdraws");
        Assert.That(w.Boxes, Is.Empty, "unwired AccountHasCharacter must never open destroy_store_item");
        Assert.That(plainBoxes, Is.EqualTo(new[] { w.Model.Tables.Common(0xfc) }), "shows bound-to-alt box 0xfc");
    }

    /// <summary>CStore::OnError code 0xf (store.cpp:895-897) invokes CUIService::FUN_141add1f0 (ShowLackMeratAsk, uiservice.cpp:1101)
    /// without emitting a notice or fallback box; code 0xc suppresses chat log while other notices log.</summary>
    [Test]
    public void StorageErrorCode0xFDispatchesLackMeratAsk()
    {
        var notices = new List<(string Text, bool Log)>();
        var boxes = new List<string>();
        int lackMerat = 0;
        StoreDialogController.DispatchError(
            StorageBook.ErrorText(0xf),
            id => $"#{id:x}",
            (msg, log) => notices.Add((msg, log)),
            boxes.Add,
            () => lackMerat++);
        Assert.That(lackMerat, Is.EqualTo(1));
        Assert.That(notices, Is.Empty);
        Assert.That(boxes, Is.Empty);

        StoreDialogController.DispatchError(
            StorageBook.ErrorText(0xc),
            id => $"#{id:x}",
            (msg, log) => notices.Add((msg, log)),
            boxes.Add,
            () => lackMerat++);
        Assert.That(notices, Is.EqualTo(new[] { ("#f1", false) }));
        Assert.That(lackMerat, Is.EqualTo(1));
    }
}
