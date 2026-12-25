using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The item enchant dialog (uiitemenchantdialog, 0x4e92) over the enchant book (needs MS2_DATA): the movie's children,
/// both bags, the setEnchantInfo object of each mode, the count / fee / stat texts, every refusal and confirm box, the callbacks'
/// packets and the close. Texts are not compared, so no language's strings.</summary>
[NonParallelizable]   // a test sets MessageBoxQueue.Layer
[DataFixture]
public partial class ItemEnchantDialogTests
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

    /// <summary>Mode 9 (scenestategame.cpp:6180): the refund is an OK box (FUN_140d73ff0), no notice.</summary>
    [GameData]
    [Test]
    public void TheRefundIsAnOkBox()
    {
        var r = new Rig();
        r.Book.Apply(new ItemEnchantMessage.Refunded());
        Assert.That((r.OkBoxes.Count, r.Notices.Count), Is.EqualTo((1, 0)));
        Assert.That(r.OkBoxes[0], Is.Not.Empty);
    }

    sealed class Rig
    {
        public ItemEnchantDialogController C;
        public ItemEnchantBook Book = new();
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<string> Notices = new(), OkBoxes = new();
        public Dictionary<long, Ms2.Ui.Items.Item> Inv = new();
        public UiModel Model;
        public UiHost Host;
        /// <summary>The window the engine draws, null with the movie.</summary>
        public EnchantWindowHost N;
        /// <summary>The window laid out for a phone, null without one, and the time it reads.</summary>
        public PhoneEnchantHost P;
        public double Now;
        public int Closed;
        /// <summary>The boxes the window took back.</summary>
        public readonly List<MessageBoxData> Taken = new();

        public Rig(byte expMode = 1, Action<Rig> before = null, bool native = false, PhoneScreen? phone = null, Rig after = null)
        {
            if (after != null) (Book, Inv, Sent) = (after.Book, after.Inv, after.Sent);   // the same talk's window, drawn another way
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            Book.SetModeByName(expMode == 2 ? "expMode" : "");
            Book.Find = u => Inv.TryGetValue(u, out var i) ? i : null;
            Book.Send = Sent.Add;
            Book.CanEnchantItem = i => true;
            C = new ItemEnchantDialogController
            {
                TakesOver = after != null,
                Book = Book, ShowData = b => { Boxes.Add(b); Assert.That(b.EnterAllowed, Is.False, "Enter answers box " + b.Type + ": " + b.Msg); },   // every box of this window: FUN_141a024a0(0)
                BagItems = cat => cat == 0 ? Inv.Values.ToList() : Array.Empty<Ms2.Ui.Items.Item>(),
            };
            C.NoticeText += Notices.Add;
            C.CloseBox = Taken.Add;
            C.BoxText += OkBoxes.Add;
            C.Closed += () => Closed++;
            before?.Invoke(this);
            if (after != null) { after.C.HandOver(); after.Host.Unload(); }
            if (native) N = new EnchantWindowHost(C);
            if (phone is { } screen) P = new PhoneEnchantHost(C, new PhoneEnchantWindow(new PhoneKit(new PhoneMetrics(screen, PhoneEnchantWindow.LayoutWidth), new PhonePartsTests.Letters())) { Clock = () => Now });
            var p = P?.Player ?? N?.Player ?? src.Open(C.Movie, r => r.Budget = 20_000_000).Item2;
            var rt = p.RT;
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        int RealId() => new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.FirstOrDefault(i => !string.IsNullOrEmpty(Model.Tables.ItemName(i)));

        public Ms2.Ui.Items.Item Add(long uid, int level = 0, int charge = 0)
        {
            int id = RealId();
            if (id == 0) Assert.Ignore("no known item");
            var item = Ms2.Ui.Items.Item.Create(Model.Tables.Items, id, 1);
            item.Uid = uid; item.EnchantLevel = level;
            item.Record = new EquipItem { Id = id, Uid = uid };
            item.Record.Enchant.Level = level; item.Record.Enchant.Charge = charge; item.Record.Enchant.Version = 1;
            item.Record.Options.Stat[0][1] = 200;
            Inv[uid] = item;
            return item;
        }

        /// <summary>An item of a given id in the bag (a protector), with its data's rank.</summary>
        public Ms2.Ui.Items.Item AddItem(long uid, int itemId)
        {
            var item = Ms2.Ui.Items.Item.Create(Model.Tables.Items, itemId, 1);
            if (item == null) Assert.Ignore($"no item {itemId}");
            item.Uid = uid;
            Inv[uid] = item;
            return item;
        }

        public void Select(long uid, ItemEnchantMessage.Info info)
        {
            Book.Select(uid);
            Book.Apply(info);
            for (int i = 0; i < 3; i++) Host.Player.Tick();
        }

        public ItemEnchantMessage.Info Info(long uid, short exp = 1, EnchantIngredient[] ing = null, int resultId = 0, int resultCount = 1,
            Dictionary<int, int> options = null, EnchantRates rates = default, long p0 = 0, long p1 = 0, byte failMode = 0) =>
            new(exp, uid, ing ?? new EnchantIngredient[0], 0, options ?? new Dictionary<int, int> { [1] = 100 }, rates, p0, p1, failMode,
                resultId == 0 ? RealId() : resultId, 1, resultCount);

        public object Get(object o, string k) => Host.Get(o, k);
    }

    /// <summary>An item given from outside is picked as a click on it in the window's list picks it, before the load and while the
    /// window is open.</summary>
    [GameData]
    [Test]
    public void AnItemItIsOpenedForIsPicked()
    {
        var r = new Rig(before: x => { x.Add(5); x.Add(6); x.C.FirstItem = 5; });
        Assert.That(r.Sent.OfType<ItemEnchantLoadRequest>().Count(), Is.EqualTo(1));
        int first = r.Sent.Count;
        var click = new Rig(before: x => { x.Add(5); x.Add(6); });
        click.Book.Select(5);
        Assert.That(first, Is.EqualTo(click.Sent.Count), "once, and nothing else");
        Assert.That(r.Sent[^1].GetType(), Is.EqualTo(click.Sent[^1].GetType()));
        r.C.Pick(6);
        Assert.That(r.Sent, Has.Count.EqualTo(first + 2), "the item and what the smith says to it");
        Assert.That(r.C.FirstItem, Is.Zero, "it is picked once");
    }

    /// <summary>...and the movie's button enchants it at the first press, its tile alone marked, also after another one was clicked.</summary>
    [GameData]
    [Test]
    public void TheButtonTakesAnItemItIsOpenedForAtOnce()
    {
        var r = new Rig(before: x => { x.Add(5); x.Add(6); x.C.FirstItem = 5; });
        var ani = r.Host.Child("m_enchantAni");
        foreach (long uid in new long[] { 5, 6 })
        {
            if (uid == 6) r.C.Pick(uid);
            r.Book.Apply(r.Info(uid));
            for (int i = 0; i < 40; i++) r.Host.Player.Tick();
            Assert.That(r.Get(ani, "m_step"), Is.EqualTo("try"), $"{uid}");
            var tile = r.Host.Invoke(ani, "getSelectedSlot");
            Assert.That(tile, Is.Not.Null, $"{uid} has no tile");
            Assert.That(r.Host.Invoke(tile, "getSelected"), Is.True, $"{uid}'s tile is not marked");
            int asked = r.Sent.OfType<ItemEnchantSelectRequest>().Count();
            r.Host.Invoke(ani, "onEnchant", (object)null);
            Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>().Count(), Is.EqualTo(asked), $"the button chose {uid} once more");
        }
    }

    /// <summary>An item clicked in the movie before the answer for one from outside: the late answer marks no tile.</summary>
    [GameData]
    [Test]
    public void AClickInTheListTakesTheMarkFromAnItemFromOutside()
    {
        var r = new Rig(before: x => { x.Add(5); x.Add(6); });
        var ani = r.Host.Child("m_enchantAni");
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        r.C.Pick(5);
        r.C.OnCallback("onSelectItem", new object[] { "6" });
        r.Book.Apply(r.Info(5));
        Assert.That(r.Host.Invoke(r.Host.Invoke(ani, "getSelectedSlot"), "getSelected"), Is.False);
    }

    [GameData]
    [Test]
    public void LoadingBindsTheBagAndSendsMode0()
    {
        var r = new Rig();
        Assert.That(r.Book.IsOpen, Is.True);
        Assert.That(r.Sent.OfType<ItemEnchantLoadRequest>().Count(), Is.EqualTo(1));
        Assert.That(r.Host.Child("m_itemBag", r.Host.Child("m_enchantAni")), Is.Not.Null);
        Assert.That(Rt.ToString(r.Host.Get(r.Host.Child("m_itemBag", r.Host.Child("m_enchantAni")), "bagId")), Is.EqualTo(ItemEnchantDialogController.Bag));
        foreach (var n in new[] { "m_compareEnchant", "m_debugEnchantCount" })
            if (r.Host.Child(n, r.Host.Child("m_enchantAni")) is { } c) Assert.That(Rt.ToBoolean(r.Host.Get(c, "visible")), Is.False, n);
    }

    /// <summary>OnEnchantRateEventChanged (uiitemenchantdialog.cpp:1501-1512): a started or ended rate event draws the chances again and
    /// closes the open boxes; an update or another event does nothing.</summary>
    [GameData]
    [Test]
    public void ARateEventRefreshesTheChancesAndClosesTheBoxes()
    {
        var r = new Rig();
        r.Add(5);
        int asked = 0;
        r.C.EventRateBonus = _ => { asked++; return 500; };
        r.Select(5, r.Info(5));
        asked = 0;
        r.C.Step(EnchantStep.AskRefund);
        r.C.OnGameEventChanged("SaleEnchant", 0);
        r.C.OnGameEventChanged("EnchantRate", 2);
        Assert.That((asked, r.Taken.Count), Is.EqualTo((0, 0)));
        r.C.OnGameEventChanged("EnchantRate", 0);
        Assert.That(asked, Is.GreaterThan(0), "the info is built with the new rate");
        Assert.That(r.Taken, Is.EqualTo(r.Boxes).And.Count.EqualTo(1));
        r.C.OnGameEventChanged("EnchantRate", 1);
        Assert.That(r.Taken.Count, Is.EqualTo(1), "each box once");
    }

    /// <summary>UIItemEnchantDialog::vfunc_67 (:490): the window's boxes close with it.</summary>
    /// <summary>The bag's slots and the slots of the chosen item are two things: filling the bag anew leaves the chosen item's.</summary>
    [GameData]
    [Test]
    public void FillingTheBagAnewKeepsTheChosenItemsSlots()
    {
        var r = new Rig();
        r.Add(5); r.C.BindEnchantable();
        int have = 9;
        r.C.CountByTag = _ => have;
        r.Select(5, r.Info(5, ing: new[] { new EnchantIngredient(100, r.Book.IsGms2 ? 0 : 0x60, 3) }));
        string slot = ItemEnchantDialogController.IngredientPrefix + "0";
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.SelectedSlot), Is.True);
        bool material = r.Model.ItemSlots.ContainsKey(slot);
        r.C.BindEnchantable();
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.SelectedSlot), Is.True);
        Assert.That(r.Model.ItemSlots.ContainsKey(slot), Is.EqualTo(material));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.BagName(5)), Is.True);
    }

    /// <summary>What the bag gains or loses while the window is open is in its lists at once; while an enchant is out and its film
    /// runs, only behind it.</summary>
    [GameData]
    [Test]
    public void AChangedBagIsTakenOverButNotBeforeTheResultIsSeen()
    {
        var r = new Rig();
        r.Add(5); r.C.BindEnchantable();
        string[] Bag() => r.C.GetBagSlotBindings(ItemEnchantDialogController.Bag).ToArray();
        string[] Names(params long[] uids) => uids.Select(ItemEnchantDialogController.BagName).ToArray();
        Assert.That(Bag(), Is.EqualTo(Names(5)));
        r.Add(6); r.C.BagChanged();
        Assert.That(Bag(), Is.EqualTo(Names(5, 6)));
        r.Select(5, r.Info(5));
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Book.Waits, Is.EqualTo(EnchantWait.Enchant));
        r.Inv.Remove(6); r.C.BagChanged();
        Assert.That(Bag(), Is.EqualTo(Names(5, 6)), "the enchant is out");
        r.Book.Apply(new ItemEnchantMessage.Success(5, r.Inv[5].Record, new Dictionary<int, int>()));
        Assert.That(Bag(), Is.EqualTo(Names(5, 6)), "the film runs");
        r.C.OnCallback("onComplete", new object[0]);
        Assert.That(Bag(), Is.EqualTo(Names(5)));
        r.Select(5, r.Info(5));
        r.C.OnCallback("onEnchant", new object[0]);
        r.Add(7); r.C.BagChanged();
        r.Book.Apply(new ItemEnchantMessage.Error(3));
        Assert.That(Bag(), Is.EqualTo(Names(5, 7)), "a refused enchant has no film");
    }

    /// <summary>The box names the item and the chance of its moment: a second click asks nothing more, another choice takes it back.</summary>
    [GameData]
    [Test]
    public void OneBoxIsAskedAndAnotherChoiceTakesItBack()
    {
        var r = new Rig();
        r.Add(5, charge: 4000); r.Add(6); r.C.BindEnchantable();
        r.Select(5, r.Info(5));
        var before = MessageBoxQueue.Layer;
        var layer = new MessageBoxController();
        var open = new List<MessageBoxData>();
        r.C.ShowData = b => { open.Add(b); MessageBoxQueue.Show(b); };
        r.C.CloseBox = b => { r.Taken.Add(b); MessageBoxQueue.Withdraw(b); };
        r.Sent.Clear();
        try
        {
            HudTests.Load(layer, HudTests.Model());
            MessageBoxQueue.Layer = layer;
            r.C.OnCallback("onEnchant", new object[0]);
            r.C.OnCallback("onEnchant", new object[0]);
            Assert.That((open.Count, r.Sent.Count), Is.EqualTo((1, 0)));
            r.C.OnCallback("onSelectItem", new object[] { "6" });
            Assert.That(r.Taken, Is.EqualTo(open));
            Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>().Count(), Is.EqualTo(1));
        }
        finally
        {
            MessageBoxQueue.Clear(1);
            MessageBoxQueue.Layer = before;
        }
    }

    [GameData]
    [Test]
    public void ClosingTheWindowClosesItsBoxes()
    {
        var r = new Rig();
        r.C.Step(EnchantStep.AskRefund);
        r.C.Close();
        Assert.That(r.Taken, Is.EqualTo(r.Boxes).And.Count.EqualTo(1));
        r.C.OnGameEventChanged("EnchantRate", 0);
        Assert.That(r.Taken.Count, Is.EqualTo(1), "closed");
    }

    /// <summary>An invitation that came while the window asked stays when the window closes; the window's own box behind it goes.</summary>
    [GameData]
    [Test]
    public void ClosingTheWindowLeavesABoxOfAnotherWindow()
    {
        var before = MessageBoxQueue.Layer;
        var layer = new MessageBoxController();
        try
        {
            HudTests.Load(layer, HudTests.Model());
            MessageBoxQueue.Layer = layer;
            var r = new Rig();
            MessageBoxData own = null;
            r.C.ShowData = b => MessageBoxQueue.Show(own = b);
            r.C.CloseBox = new ItemEnchantDialogController().CloseBox;
            r.C.Step(EnchantStep.AskRefund);
            Assert.That(MessageBoxQueue.Current(), Is.SameAs(own).And.Not.Null);
            var other = MessageBoxQueue.Create(1, "an invitation", null, "");
            MessageBoxQueue.Show(other);
            r.C.Close();
            Assert.That(MessageBoxQueue.Current(), Is.SameAs(other));
            Assert.That(MessageBoxQueue.Contains(own), Is.False);
        }
        finally
        {
            MessageBoxQueue.Clear(1);
            MessageBoxQueue.Layer = before;
        }
    }

    [GameData]
    [Test]
    public void TheEnchantableBagHoldsTheItemsThatPassTheLimit()
    {
        var r = new Rig();
        r.Add(5); r.Add(7);
        r.Book.CanEnchantItem = i => i.Uid != 7;
        var list = r.C.EnchantableItems();
        Assert.That(list.Select(i => i.Uid), Is.EqualTo(new long[] { 5 }));
    }

    /// <summary>The list is filled again after each attempt: the items stay in the bag's order (DragSlotBag's map of slots by index).</summary>
    [GameData]
    [Test]
    public void TheListKeepsItsOrderWhenItIsFilledAgain()
    {
        var r = new Rig();
        for (int uid = 5; uid <= 9; uid++) r.Add(uid);
        var order = Enumerable.Range(5, 5).Select(u => ItemEnchantDialogController.BagName(u)).ToArray();
        for (int time = 1; time <= 3; time++)
        {
            r.C.BindEnchantable();
            Assert.That(r.C.GetBagSlotBindings(ItemEnchantDialogController.Bag), Is.EqualTo(order), "fill " + time);
        }
        r.Inv.Remove(7);
        r.C.BindEnchantable();
        Assert.That(r.C.GetBagSlotBindings(ItemEnchantDialogController.Bag), Is.EqualTo(order.Where(n => n != order[2])), "one item gone");
        Assert.That(r.C.GetBinding(order[2]), Is.Null.Or.Empty, "its slot is gone");
    }

    [GameData]
    [Test]
    public void TheWornItemsOfALayerComeInSlotOrder()
    {
        var r = new Rig();
        var table = r.Model.Tables.Items;
        var (lo, hi) = TwoOneSlotItems(r);
        var (skinLo, skinHi) = TwoOneSlotItems(r, true);
        // the packets' order is not the slots' order
        var worn = new[] { hi, skinHi, skinLo, lo }.Select((x, i) => new EquipItem { Id = x.Id, Uid = 90 + i, Slot = (EquipSlot)x.Slot, Amount = 1 }).ToArray();
        IEnumerable<long> Uids(int layer) => ItemEnchantDialogController.WornLayerItems(worn, table, r.Model.Tables.ItemModels, layer).Select(i => i.Uid);
        Assert.That(Uids(0), Is.EqualTo(new long[] { 93, 90 }), "the gear");
        Assert.That(Uids(1), Is.EqualTo(new long[] { 92, 91 }), "the outfits (the gem window's second worn list, itemsocketsystempagesbase.cpp:1063)");
    }

    [GameData]
    [Test]
    public void AWornItemIsInTheBagFoundByUidAndSelectingItSendsMode1()
    {
        var r = new Rig();
        r.Add(5);
        var (lo, hi) = TwoOneSlotItems(r);
        // worn in this order: the higher slot's item, the lower one's, then a second item at the higher slot (it replaces the first)
        var worn = new[]
        {
            new EquipItem { Id = hi.Id, Uid = 90, Slot = (EquipSlot)hi.Slot, Amount = 1 },
            new EquipItem { Id = lo.Id, Uid = 91, Slot = (EquipSlot)lo.Slot, Amount = 1 },
            new EquipItem { Id = hi.Id, Uid = 92, Slot = (EquipSlot)hi.Slot, Amount = 1 },
        };
        worn[0].Enchant.Version = 1;
        var table = r.Model.Tables.Items;
        r.C.WornItems = () => ItemEnchantDialogController.WornLayerItems(worn, table, r.Model.Tables.ItemModels);
        r.Book.Find = u => ItemEnchantDialogController.FindHeld(u, _ => null, worn, table);
        Assert.That(r.C.EnchantableItems().Select(i => i.Uid), Is.EqualTo(new long[] { 5, 91, 92 }),
            "the bag, then the shown worn items in slot order (CollectShownItemsInLayer, uiitemenchantdialog.cpp:887; equipment.cpp:866-876)");
        Assert.That(ItemEnchantDialogController.WornLayerItems(null, table, r.Model.Tables.ItemModels), Is.Empty);
        r.Sent.Clear();
        Assert.That(r.Book.Select(90), Is.EqualTo(EnchantStep.Sent));
        Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>().Select(x => x.Uid), Is.EqualTo(new long[] { 90 }));
        Assert.That(r.Book.Select(777), Is.EqualTo(EnchantStep.NoItem), "an unknown uid sends nothing");
        Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>().Count(), Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void TheEnchantableBagKeepsAnEnchantedItemAndSkipsLockedAndPlusItems()
    {
        var r = new Rig();
        r.Add(5); r.Add(6, level: 3); r.Add(7).ExpiryTime = 100; r.Add(8).UnlimitedEnchantLevel = 2;
        r.C.Enchantable = _ => true;   // the limit test passes for all
        Assert.That(r.C.EnchantableItems().Select(i => i.Uid), Is.EqualTo(new long[] { 5, 6 }));
    }

    [GameData]
    [Test]
    public void TheInfoObjectOfTheOpheliaCarriesTheItemRateAndStats()
    {
        var r = new Rig();
        r.Add(5);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 5, 2)));
        var o = r.C.BuildInfo();
        Assert.That(Rt.ToString(r.Get(o, "guid")), Is.EqualTo("5"));
        Assert.That(Rt.ToString(r.Get(o, "frame")), Is.EqualTo("Enchant"));
        Assert.That(Rt.ToString(r.Get(o, "prop")), Is.Not.Empty, "the rate text");
        Assert.That(r.C.Chance, Is.EqualTo(47f));
        Assert.That(Rt.ToString(r.Get(o, "enchantItem")), Is.EqualTo(ItemEnchantDialogController.SelectedSlot));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.SelectedSlot), Is.True);
        Assert.That(r.Get(o, "options"), Is.Not.Null);
    }

    /// <summary>FormatFailStackText and FUN_1419c8020 of the global client: without feature 0xe1 the failure names the broken item or the
    /// protector it used up, and the info names the risk; with it, and in the Korean client, the fail stack count.</summary>
    [GameData]
    [Test]
    public void AFailureThatCanBreakTheItemSaysWhatItDid()
    {
        var r = new Rig();
        var it = r.Add(5);
        r.AddItem(6, it.ItemId);
        r.Select(5, r.Info(5) with { Protector0 = 6, InfoFlags = 2 });
        string count = r.C.FailStackText(it, 3);
        Assert.That((count, Rt.ToString(r.Get(r.C.BuildInfo(), "desc"))), Is.EqualTo((Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common("s_itemenchant_fail_get_fail_stack_count"), 3), "")));
        r.C.IsGms2 = true;
        it.Record.Options = ItemOptions.ForGms2();
        Assert.That(r.C.FailStackText(it, 3), Is.EqualTo(Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common("s_itemenchant_fail_protect") ?? "", r.Model.Tables.ItemName(it.ItemId))));
        Assert.That(Rt.ToString(r.Get(r.C.BuildInfo(), "desc")), Is.EqualTo("$s_enchant_fail_desc2"));
        it.Record.Enchant.HistoryItemId = 11;
        Assert.That(r.C.FailStackText(it, 0), Is.EqualTo(r.Model.Tables.Common("s_itemenchant_fail_break") ?? ""));
        r.Model.Features.Add(ItemOptionReader.EnchantReformation);
        Assert.That((r.C.FailStackText(it, 3), Rt.ToString(r.Get(r.C.BuildInfo(), "desc"))), Is.EqualTo((count, "")));
    }

    [GameData]
    [Test]
    public void TheFrameFollowsTheModeAndTheFailStack()
    {
        var r = new Rig();
        r.Add(5);
        r.Select(5, r.Info(5, failMode: 1));
        Assert.That(Rt.ToString(r.Get(r.C.BuildInfo(), "frame")), Is.EqualTo("EnchantFailStack"));
        var p = new Rig(2);
        p.Add(5);
        p.Select(5, p.Info(5, exp: 2));
        Assert.That(Rt.ToString(p.Get(p.C.BuildInfo(), "frame")), Is.EqualTo("EnchantExpGauge"));
        Assert.That(p.Get(p.C.BuildInfo(), "expText"), Is.Not.Null);
        Assert.That(p.Get(p.C.BuildInfo(), "failStack"), Is.Null.Or.EqualTo(Undefined.Value));
    }

    [GameData]
    [Test]
    public void IngredientTextsAndTheFeeFollowHaveAndNeed()
    {
        var r = new Rig();
        Assert.That(r.C.IngredientCountText(1, 3), Is.Not.EqualTo(r.C.IngredientCountText(3, 3)), "lack text vs the plain one");
        r.Add(5);
        int id = r.Inv[5].ItemId;
        r.C.CountByTag = _ => 1;
        r.Select(5, r.Info(5, ing: new[] { new EnchantIngredient(id, 0x60, 4), new EnchantIngredient(id, 1, 1) }));
        var o = r.C.BuildInfo();
        // (4 - 1) * 1000 in s_itemenchant_fee: the KMS strings have it, the GMS2 ones do not (its fee text is empty)
        string feeText = r.Model.Tables.Common("s_itemenchant_fee") ?? "";
        Assert.That(Rt.ToString(r.Get(o, "enchantFee")), Is.EqualTo(r.C.FeeText(1, 4)));
        Assert.That(r.C.FeeText(1, 4), feeText.Length > 0 ? Does.Contain("3,000") : Is.Empty, "the price is grouped as every price");
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.IngredientPrefix + "0"), Is.True);
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.IngredientPrefix + "1"), Is.True);
        r.C.CountByTag = _ => 9;
        Assert.That(Rt.ToString(r.Get(r.C.BuildInfo(), "enchantFee")), Is.Empty);
    }

    // FUN_1419c6cd0 (uiitemenchantdialog.cpp:1600): the fee is assigned in the loop, so the last short 0x60 row wins; a row whose item
    // cannot be made (InitWithCount fails, :1610) adds no list entry and no fee.
    [GameData]
    [Test]
    public void TheFeeIsTheLastShortRowsAndAnUnmakableRowAddsNothing()
    {
        var r = new Rig();
        r.Add(5);
        int id = r.Inv[5].ItemId;
        r.C.CountByTag = _ => 1;
        r.Select(5, r.Info(5, ing: new[] { new EnchantIngredient(id, 0x60, 10), new EnchantIngredient(id, 0x60, 3) }));
        Assert.That(Rt.ToString(r.Get(r.C.BuildInfo(), "enchantFee")), Is.EqualTo(r.C.FeeText(1, 3)), "the last short row, not the sum");
        r.Select(5, r.Info(5, ing: new[] { new EnchantIngredient(2000000999, 0x60, 10), new EnchantIngredient(id, 1, 1) }));
        var o = r.C.BuildInfo();
        Assert.That(Rt.ToString(r.Get(o, "enchantFee")), Is.Empty, "no item, no fee");
        Assert.That(((Ms2.Avm2.AsArray)r.Get(o, "ingredient")).Items, Has.Count.EqualTo(1), "no list entry for the row without an item");
    }

    // CIngredientInfo::GetItemId (@0x14026b500): a cost that names a tag (item id 0) shows the tag's item (GetTagItemId, from
    // table/itemdata.xml's <tag name itemID>) in its slot; the have count is by tag (FUN_1419c6cd0: GetItemCountByTag(m_b), inventory.cpp:835),
    // so several different items sharing the tag all count, and the item id is asked for nothing.
    [GameData]
    [Test]
    public void ATagCostIsTheTagsItemInItsSlotAndCountedByTag()
    {
        var r = new Rig();
        r.Add(5);
        var askedTags = new List<int>();
        int onix = ItemTags.ByName("Onix"), chaos = ItemTags.ByName("ChaosOnix");
        Assert.That(onix, Is.Not.Zero);
        Assert.That(r.Model.Tables.Items.TagItemId(onix), Is.Not.Zero, "the tag has an item in the table");
        Assert.That(r.Model.Tables.Items.TagItemId(chaos), Is.Not.EqualTo(r.Model.Tables.Items.TagItemId(onix)));
        Assert.That(r.Model.Tables.Items.TagItemId(0), Is.Zero);
        r.C.CountByTag = t => { askedTags.Add(t); return t == onix ? 17 : 1; };   // 17 across two different items sharing the Onix tag
        r.Select(5, r.Info(5, ing: new[] { new EnchantIngredient(0, onix, 40), new EnchantIngredient(0, chaos, 2) }));
        askedTags.Clear();   // Select already built the info once
        var o = r.C.BuildInfo();
        Assert.That(askedTags, Is.EquivalentTo(new[] { onix, chaos }));
        var list = ((Ms2.Avm2.AsArray)r.Get(o, "ingredient")).Items;
        Assert.That(Rt.ToString(r.Get(list[0], "countText")), Is.EqualTo(r.C.IngredientCountText(17, 40)));
        Assert.That(Rt.ToString(r.Get(list[1], "countText")), Is.EqualTo(r.C.IngredientCountText(1, 2)));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.IngredientPrefix + "0"), Is.True, "bound with the tag's item");
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.IngredientPrefix + "1"), Is.True);
    }

    [GameData]
    [Test]
    public void AnOldChargeAsksTheRefundBoxFirst()
    {
        var r = new Rig();
        var it = r.Add(5, charge: 7); it.Record.Enchant.Version = 0;
        r.Sent.Clear();
        Assert.That(r.C.OnCallback("onSelectItem", new object[] { "ItemEnchantDialog.5" }), Is.True);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ItemEnchantRefundRequest(5)));
    }

    [GameData]
    [Test]
    public void EnchantAsksTheProtectorBoxWithTheCheckboxAndThenTheWarning()
    {
        var r = new Rig();
        r.Add(5); r.Add(30);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 30));
        r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Type, Is.EqualTo(ItemEnchantDialogController.ProtectorBoxType));
        Assert.That(r.Boxes[0].Check0Selected, Is.False);
        Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(0, r.Boxes[0]);                  // yes, unchecked: the dont-use warning
        Assert.That(r.Boxes, Has.Count.EqualTo(2)); Assert.That(r.Sent, Is.Empty);
        r.Boxes[1].Callback(0, r.Boxes[1]);
        Assert.That(r.Sent[0], Is.EqualTo(new ItemEnchantRequest(5, 0)));
        r.Book.Apply(new ItemEnchantMessage.Error(3));
        r.Sent.Clear(); r.Boxes.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        r.Boxes[0].Check0Selected = true;
        r.Boxes[0].Callback(0, r.Boxes[0]);
        r.Boxes[1].Callback(0, r.Boxes[1]);
        Assert.That(r.Sent[0], Is.EqualTo(new ItemEnchantRequest(5, 30)), "the first protector");
    }

    [GameData]
    [Test]
    public void EnchantWithoutAProtectorAsksAPlainBoxAndWithoutARateSendsAtOnce()
    {
        var r = new Rig();
        r.Add(5);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0)));
        r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Boxes.Single().Type, Is.EqualTo(1));
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent[0], Is.EqualTo(new ItemEnchantRequest(5, 0)));
        var q = new Rig(); q.Add(5); q.Select(5, q.Info(5)); q.Sent.Clear(); q.Boxes.Clear();
        q.C.OnCallback("onEnchant", new object[0]);
        Assert.That(q.Boxes, Is.Empty); Assert.That(q.Sent[0], Is.EqualTo(new ItemEnchantRequest(5, 0)));
    }

    [GameData]
    [Test]
    public void AChargeAsksThePaybackBoxAndPeachyAsksTheBindingBox()
    {
        var r = new Rig();
        r.Add(5, charge: 50);
        r.Select(5, r.Info(5)); r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(1, r.Boxes[0]);                  // no
        Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Single(), Is.EqualTo(new ItemEnchantRequest(5, 0)));
        var p = new Rig(2);
        p.Add(5); p.Book.NeedsBindingBox = _ => true;
        p.Select(5, p.Info(5, exp: 2)); p.Sent.Clear();
        p.C.OnCallback("onEnchant", new object[0]);
        Assert.That(p.Boxes, Has.Count.EqualTo(1)); Assert.That(p.Sent, Is.Empty);
        p.Boxes[0].Callback(0, p.Boxes[0]);
        Assert.That(p.Sent[0], Is.EqualTo(new ItemEnchantExpRequest(5)));
    }

    [GameData]
    [Test]
    public void AnEnchantedIngredientAsksBeforeMode2()
    {
        var r = new Rig();
        r.Add(5); r.Add(8, level: 2);
        r.Select(5, r.Info(5)); r.Sent.Clear();
        r.C.OnCallback("onSelectEquipIngredient", new object[] { "ItemEnchantDialog.equip.8", 1 });
        Assert.That(r.Boxes, Has.Count.EqualTo(1)); Assert.That(r.Sent, Is.Empty);
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ItemEnchantIngredientRequest(8, 1)));
    }

    // GitHub issue #223. WriteEquipIngredient (@0x1419c7140, uiitemenchantdialog.cpp:1627): the catalyst count is the server's
    // selected weight m_2bc over the result count (GetIngredientCountTextWithOverflow, uicommon.cpp:1912), not the bag count, and
    // equipList is m_failStackUids, so EnchantReformationAni.updateEquipList selects only the picked catalysts. Modes 7/8
    // (FUN_1419c3b90 :1122, OnFailStackPacket :1144) only call UpdateEnchantIngredient: no bag rebind that would drop the border.
    [GameData]
    [Test]
    public void TheCatalystCountIsTheSelectedWeightAndOnlyThePickedCatalystsAreSelected()
    {
        var r = new Rig();
        r.Add(5, level: 13);
        foreach (long u in new long[] { 8, 9, 10, 11, 12, 13 }) r.Add(u);
        r.C.CountByTag = _ => 6;   // the bag holds 6 catalysts (GetItemCountByTag); the slot must not show them
        r.Select(5, r.Info(5, resultCount: 3));
        var ani = r.Host.Child("m_enchantAni");
        var bag = r.Get(ani, "m_ingredientBag");
        string Count() => Rt.ToString(r.Get(r.Get(r.C.BuildInfo(), "equipIngredient"), "countText"));
        string[] EquipList() => r.Get(ani, "m_equipList") is AsArray a   // what EnchantReformationAni.isSelectedEquip reads
            ? a.Items.Select(x => Rt.ToString(x)).ToArray() : Array.Empty<string>();
        string[] Selected()
        {
            var on = new List<string>();
            int n = Rt.ToInt32(r.Get(r.Get(bag, "dataProvider"), "length"));
            for (int i = 0; i < n; i++)
                if (r.Host.Invoke(bag, "getRendererAt", i) is { } rr && !Rt.IsNullish(r.Get(rr, "data"))
                    && Rt.ToBoolean(r.Host.Invoke(rr, "getSelected")))
                    on.Add(Rt.ToString(r.Get(r.Get(rr, "data"), "itemGUID")));
            on.Sort(StringComparer.Ordinal);
            return on.ToArray();
        }
        void Server(int weight, params long[] uids)
        {
            r.Book.Apply(new ItemEnchantMessage.FailStackList(weight, uids));
            for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        }

        Assert.That(Rt.ToInt32(r.Get(r.Get(bag, "dataProvider"), "length")), Is.GreaterThanOrEqualTo(6), "the catalysts are in the equip bag");
        Assert.That(Count(), Is.EqualTo(r.C.IngredientCountText(0, 3)), "0/3 with nothing selected, not the bag's 6/3");
        Assert.That(EquipList(), Is.Empty);
        Assert.That(Selected(), Is.Empty, "no slot selected on open");

        Server(2, 8, 9);
        Assert.That(Count(), Is.EqualTo(r.C.IngredientCountText(2, 3)), "2/3 after the server confirms two");
        Assert.That(EquipList(), Is.EqualTo(new[] { "8", "9" }));
        Assert.That(Selected(), Is.EqualTo(new[] { "8", "9" }), "the picked catalysts carry the selection frame");

        Server(3, 8, 9, 10);
        Assert.That(Count(), Is.EqualTo(r.C.IngredientCountText(3, 3)));
        Assert.That(Selected(), Is.EqualTo(new[] { "10", "8", "9" }));

        Server(4, 8, 9, 10, 11);
        string over = r.Model.Tables.Common("s_common_cur_max_ingredient_overflow");
        Assert.That(over, Is.Not.Empty, "the overflow text is in the common strings");
        Assert.That(Count(), Is.EqualTo(Ms2.Quest.ClientFormat.Format(over, 4, 3)), "over the need: the overflow text");

        // mode 16 (UpdateIngredientCounts :1189): nothing for a player account (:1192-1193)
        var slot = r.Model.ItemSlots[ItemEnchantDialogController.EquipIngredientSlot];
        string before = slot.CountText;
        r.Book.Apply(new ItemEnchantMessage.IngredientCounts());
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        Assert.That(slot.CountText, Is.EqualTo(before), "mode 16 is GM only");
        // a GM account: the slot counts by tag again, the bag rebinds and the selection stays
        r.C.GmLevel = () => 0x32;
        r.Book.Apply(new ItemEnchantMessage.IngredientCounts());
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        Assert.That(slot.CountText, Is.EqualTo(r.C.IngredientCountText(6, 3)), "mode 16 writes GetItemCountByTag over the count");
        Assert.That(EquipList(), Is.EqualTo(new[] { "8", "9", "10", "11" }), "mode 16 keeps the movie's equipList");
        // the rebind (FUN_1419bff60) refreshes the list, which sets every renderer's selected to false; only updateEquipList
        // (playEnchant / updateEnchantIngredient / onModifiedExp) draws the frame, so it is back with the next mode 7/8
        Assert.That(Selected(), Is.Empty, "the GM-only rebind drops the frame, as the movie's list refresh does");
        Server(4, 8, 9, 10, 11);
        Assert.That(Selected(), Is.EqualTo(new[] { "10", "11", "8", "9" }), "the next fail stack update draws it again");

        // mode 6 (FUN_1419c3950, :1109-1116): the selection and weight clear and onModifiedExp carries the 0 / 3 catalyst count
        object modified = null;
        r.Host.Invoked += (_, method, a) => { if (method == "onModifiedExp") modified = a[0]; };
        r.Book.Apply(new ItemEnchantMessage.ChargeChanged(5, 1000));
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        Assert.That(modified, Is.Not.Null, "onModifiedExp after the charge packet");
        Assert.That(Rt.ToString(r.Get(r.Get(modified, "equipIngredient"), "countText")), Is.EqualTo(r.C.IngredientCountText(0, 3)));
        Assert.That(Count(), Is.EqualTo(r.C.IngredientCountText(0, 3)));
        Assert.That(EquipList(), Is.Empty, "the charge packet clears the selection");
        Assert.That(Selected(), Is.Empty);

        // a new pick after the charge, then the info packet (target switch / reopen) clears it again
        Server(1, 12);
        Assert.That(Selected(), Is.EqualTo(new[] { "12" }));
        r.Book.Apply(r.Info(5, resultCount: 3));
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        Assert.That(Count(), Is.EqualTo(r.C.IngredientCountText(0, 3)), "the info packet starts at 0 / 3");
        Assert.That(EquipList(), Is.Empty);
        Assert.That(Selected(), Is.Empty, "the info packet clears the selection frame");
    }

    [GameData]
    [Test]
    public void FailStackButtonsRetryAndCompleteSendTheirPackets()
    {
        var r = new Rig();
        r.Add(5); r.Select(5, r.Info(5)); r.Sent.Clear();
        r.Book.Apply(new ItemEnchantMessage.FailStackInfo(4, 0, new long[0], default)); r.Sent.Clear();
        r.C.OnCallback("onClickFailStackUp", new object[0]);
        r.Book.Apply(new ItemEnchantMessage.FailStackInfo(4, 0, new long[0], default));
        r.C.OnCallback("onClickFailStackDown", new object[0]);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new ItemEnchantFailStackRequest(5), new ItemEnchantFailStackRequest(3) }));
        r.Sent.Clear(); r.C.OnCallback("onRetry", new object[0]);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ItemEnchantStepRequest(false, 0, 0, 4)));
        r.Sent.Clear(); r.C.OnCallback("onComplete", new object[0]);
        Assert.That(r.Sent.Single(), Is.EqualTo(new ItemEnchantStepRequest(false, 0, 0, 3)));
        Assert.That(r.C.OnCallback("onUnknown", new object[0]), Is.False);
    }

    [GameData]
    [Test]
    public void ASuccessFillsTheResultAndClosingRestoresAndSendsNothingElse()
    {
        var r = new Rig();
        r.Add(5); r.Select(5, r.Info(5));
        var body = new EquipItem { Id = r.Inv[5].ItemId, Uid = 5 }; body.Enchant.Level = 1;
        r.Book.Apply(new ItemEnchantMessage.Success(5, body, new Dictionary<int, int> { [1] = 100 }));
        Assert.That(r.Book.State, Is.EqualTo(1));
        Assert.That(r.Model.ItemSlots.ContainsKey(ItemEnchantDialogController.ResultSlot), Is.True);
        r.C.Close();
        Assert.That(r.Book.IsOpen, Is.False);
        Assert.That(r.Closed, Is.EqualTo(1));
        Assert.That(r.Model.ItemSlots.Keys.Any(k => k.StartsWith("ItemEnchantDialog")), Is.False, "all slots released");
        r.C.Close();
        Assert.That(r.Closed, Is.EqualTo(1), "closing twice is one close");
    }

    [GameData]
    [Test]
    public void TheInfoOptionsCarryTheValueTextAndAPlainNumberAfter()
    {
        var r = new Rig();
        r.Add(5);   // option 0 stat 1 = 200
        r.Select(5, r.Info(5, options: new Dictionary<int, int> { [1] = 100 }));
        var o = r.C.BuildInfo();
        var opts = r.Get(o, "options");
        Assert.That(Rt.ToUint32(r.Get(opts, "length")), Is.EqualTo(1u));
        // stat 1 is no ratio stat: GetEnchantRatio is 0, so before = ScaleValue(200, 0) = 0 and after = ScaleValue(200, 0.1) = 20,
        // only the number, never a sentence
        Assert.That(Rt.ToString(r.Get(r.Get(opts, "0"), "afterStat")), Is.EqualTo("20"));
        var expected = Ms2.Quest.ClientFormat.Format(r.Model.Tables.ItemOptions.StatValueText(1), 0);
        Assert.That(Rt.ToString(r.Get(r.Get(opts, "0"), "statName")), Is.EqualTo(expected));
        // a base that scales to zero is still the number 0
        r.Select(5, r.Info(5, options: new Dictionary<int, int> { [1] = 1 }));
        opts = r.Get(r.C.BuildInfo(), "options");
        Assert.That(Rt.ToString(r.Get(r.Get(opts, "0"), "afterStat")), Is.EqualTo("0"));
    }

    /// <summary>WriteEnchantOptions (uiitemenchantdialog.cpp:1566): a ratio stat (0x1b) of an item already enchanted 5% shows
    /// before = ScaleValue(base, 0.05) and after = ScaleValue(base, 0.05 + the next rate), not the raw base and the bare rate.</summary>
    [GameData]
    [Test]
    public void ARatioStatShowsTheEnchantBonusBeforeAndAfter()
    {
        var r = new Rig();
        var it = r.Add(5, level: 2);
        it.Record.Options.Stat[0][0x1b] = 1000;
        it.Record.Enchant.Options[0x1b] = 50;                     // 0.05f + 0.05f is exactly 0.1f; 80 + 20 sums to 0.099999994 in float and scales to 99
        r.Select(5, r.Info(5, options: new Dictionary<int, int> { [0x1b] = 50 }));
        var opts = r.Get(r.C.BuildInfo(), "options");
        Assert.That(Rt.ToString(r.Get(r.Get(opts, "0"), "afterStat")), Is.EqualTo("100"));
        var expected = Ms2.Quest.ClientFormat.Format(r.Model.Tables.ItemOptions.StatValueText(0x1b), 50);
        Assert.That(Rt.ToString(r.Get(r.Get(opts, "0"), "statName")), Is.EqualTo(expected));
    }

    [GameData]
    [Test]
    public void ClosingWithABoxUpMakesItsYesSendNothing()
    {
        var r = new Rig();
        r.Add(5, charge: 50);
        r.Select(5, r.Info(5)); r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        r.C.Close(); r.Sent.Clear();
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>(), Is.Empty);
    }

    /// <summary>A protector's count in s_itemenchant_protector_use_warn is GetProtectorCount (uiitemenchantdialog.cpp:1861): the
    /// grade of an EnchantScroll item's scroll; the rank GetProtectorRank (:1844) is that scroll's max rank. The super protector's
    /// are its function arguments 0 and 1. Item 31000003 is scroll 20291003 (grade 3, rank 1), 31000111 scroll 20294003 (grade 3,
    /// ranks 1-4), 31000205 the super protector ("5,9,14") in both regions.</summary>
    [GameData]
    [Test]
    public void TheProtectorUseWarnTakesTheColouredNameAndTheTablesCount()
    {
        var r = new Rig();
        Assert.That((r.C.ProtectorCount(31000003), r.C.ProtectorCount(31000111), r.C.ProtectorCount(31000205)), Is.EqualTo((3, 3, 9)));
        Assert.That((r.C.ProtectorRank(31000003), r.C.ProtectorRank(31000111), r.C.ProtectorRank(31000205)), Is.EqualTo((1, 4, 5)));
        Assert.That((r.C.ProtectorCount(0), r.C.ProtectorRank(0)), Is.EqualTo((0, 0)), "no item data is 0");
        r.Add(5).Rarity = 1; var prot = r.AddItem(9, 31000003);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 5, 2), p0: 9));
        r.C.OnCallback("onEnchant", new object[0]);
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(ItemEnchantDialogController.ProtectorBoxType));
        Assert.That(box.ItemEntry?.Item?.Uid, Is.EqualTo(9));
        box.Check0Selected = true;
        r.Boxes.Clear();
        box.Callback(0, box);
        var warn = r.Boxes.Single().Msg;
        string raw = r.Model.Tables.Common("s_itemenchant_protector_use_warn");
        string expect = Ms2.Quest.ClientFormat.Format(raw, Name(r, prot), 3);
        Assert.That(warn, Is.EqualTo(expect));
        Assert.That(r.Sent.OfType<ItemEnchantRequest>(), Is.Empty);
    }

    /// <summary>Two equipment items (type 1; outfits when <paramref name="skin"/> is set, else no skin type) of the data whose models take one slot each, their own, at two slots
    /// (lo below hi).</summary>
    static ((int Id, int Slot) lo, (int Id, int Slot) hi) TwoOneSlotItems(Rig r, bool skin = false)
    {
        var t = r.Model.Tables;
        var picks = new Dictionary<int, int>();
        foreach (int id in EmotionCastTests.ItemIds(packs).Distinct())
        {
            if (t.Items.Get(id) is not { Type: 1 } x || x.HasSkinType != skin) continue;
            var m = t.ItemModels.Get(x.ItemPreset);
            if (m == null || m.SlotTypes.Count != 1 || m.FirstSlotType <= 0 || m.FirstSlotType >= EquipmentSlots.SlotCount) continue;
            picks.TryAdd(m.FirstSlotType, id);
            if (picks.Count == 2) break;
        }
        if (picks.Count < 2) Assert.Ignore("no two one-slot equipment items");
        var o = picks.OrderBy(k => k.Key).ToArray();
        return ((o[0].Value, o[0].Key), (o[1].Value, o[1].Key));
    }

    /// <summary>The talk dialog (uitalkcinematic, the 0x4e40 the enchant result goes to) loaded with a page shown, on the rig's
    /// model.</summary>
    static (UiHost, TalkCinematicController, Runtime) TalkOn(Rig r)
    {
        var c = new TalkCinematicController
        {
            Talking = true, TalkNpcId = 11000349, Content = new() { Script = "Shall we begin?" }, ButtonSet = 1,
            NpcName = _ => "Ophelia", NpcIllust = _ => "", FileExists = _ => false,
            ClientWidth = 1280, ClientHeight = 720, MovieScale = 1.43,
        };
        var (rt, p) = src.Open(c.Movie, o => o.Budget = 20_000_000);
        p.StageW = 1837; p.StageH = 1034;
        p.Translate = _ => null;
        var h = new UiHost(p, c, r.Model);
        Assert.That(h.Load(), Is.True, "talk load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60 && !c.IsLoaded; i++) p.Tick();
        Assert.That(c.IsLoaded, Is.True, "the talk dialog loaded");
        return (h, c, rt);
    }

    /// <summary>
    /// The result sounds (uiitemenchantdialog.cpp:81-84): Enchant_ItemChoice after the info packet (:1005), Enchant_Progress on
    /// either result (:1058, :1077), and at OnComplete (:764-776) Enchant_SuccessEffect with the talk dialog's firework
    /// (PlayFireworkEffect, uitalkcinematic.cpp:555) after a success, Enchant_FailEffect after a failure.
    /// </summary>
    [GameData]
    [Test]
    public void TheResultPlaysItsSoundsAndASuccessFiresTheTalkFirework()
    {
        var r = new Rig();
        var sounds = new List<string>();
        r.C.PlaySystemSound += sounds.Add;
        var (h, talk, rt) = TalkOn(r);
        var fired = new List<string>();
        var order = new List<string>();
        r.C.PlaySystemSound += order.Add;
        r.C.TalkBranch += st => order.Add($"talk state {st}");
        h.Invoked = (_, name, _) => { if (name == "onFireworkEffect") { fired.Add(name); order.Add(name); } };
        r.C.Talk = () => talk;
        r.Add(5); r.Select(5, r.Info(5));
        Assert.That(sounds, Is.EqualTo(new[] { ItemEnchantDialogController.ItemChoiceSound }));
        var body = new EquipItem { Id = r.Inv[5].ItemId, Uid = 5 }; body.Enchant.Level = 1;
        sounds.Clear();
        r.Book.Apply(new ItemEnchantMessage.Success(5, body, new Dictionary<int, int> { [1] = 100 }));
        Assert.That(sounds, Is.EqualTo(new[] { ItemEnchantDialogController.ProgressSound }));
        order.Clear();
        r.C.OnCallback("oncomplete", new object[0]);
        Assert.That(sounds, Is.EqualTo(new[] { ItemEnchantDialogController.ProgressSound, ItemEnchantDialogController.SuccessSound }));
        Assert.That(fired, Is.EqualTo(new[] { "onFireworkEffect" }), "the talk dialog's firework");
        // OnComplete (uiitemenchantdialog.cpp:764-776): the talk state (UpdateTalkState) after the sound and the firework
        Assert.That(order, Is.EqualTo(new[] { ItemEnchantDialogController.SuccessSound, "onFireworkEffect", "talk state 1" }));
        r.C.OnCallback("oncomplete", new object[0]);
        Assert.That((sounds.Count, fired.Count), Is.EqualTo((2, 1)), "a second oncomplete plays the result again");

        r.Select(5, r.Info(5)); sounds.Clear(); fired.Clear();
        r.Book.Apply(new ItemEnchantMessage.Failure(5, body, 0, 0, 0, 1));
        r.C.OnCallback("oncomplete", new object[0]);
        Assert.That(sounds, Is.EqualTo(new[] { ItemEnchantDialogController.ProgressSound, ItemEnchantDialogController.FailSound }));
        Assert.That(fired, Is.Empty, "no firework after a failure");
        r.C.OnCallback("oncomplete", new object[0]);
        Assert.That(sounds.Count, Is.EqualTo(2), "a second oncomplete plays the failure again");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>OnEnchant's UpdateTalkState (@0x1419c0440, uiitemenchantdialog.cpp:648-705): the talk state after the ophelia send
    /// and behind the protector's and the payback's box; none in the peachy mode, without the item or with a refund to ask.</summary>
    [GameData]
    [Test]
    public void AnAskedEnchantTellsTheTalkStateExceptInThePeachyMode()
    {
        List<int> Ask(byte mode, Action<Rig> setUp)
        {
            var r = new Rig(mode);
            var told = new List<int>();
            r.C.TalkBranch += told.Add;
            setUp(r);
            told.Clear();
            Assert.That(r.C.OnCallback("onenchant", new object[0]), Is.True);
            return told;
        }
        Assert.That(Ask(1, r => { r.Add(5); r.Select(5, r.Info(5)); }), Is.EqualTo(new[] { 0 }), "sent");
        Assert.That(Ask(1, r => { r.Add(5); r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 5, 2))); }), Is.EqualTo(new[] { 0 }), "the protector's box");
        Assert.That(Ask(1, r => { r.Add(5, 1, 3); r.Select(5, r.Info(5)); }), Is.EqualTo(new[] { 0 }), "the payback's box");
        Assert.That(Ask(1, _ => { }), Is.Empty, "no item");
        Assert.That(Ask(1, r => { r.Add(5); r.Select(5, r.Info(5)); var e = r.Inv[5].Record.Enchant; e.Charge = 3; e.Version = 0; }), Is.Empty, "a refund to ask");
        Assert.That(Ask(2, r => { r.Add(5); r.Select(5, r.Info(5)); }), Is.Empty, "the peachy mode");
    }

    /// <summary>
    /// A failure with a reward (FUN_1419c90b0, uiitemenchantdialog.cpp:1943-1956): the item (count clamped) and the merat go to
    /// the talk dialog's reward page (ShowRewardPage, uitalkcinematic.cpp:365: "modifyReward" with title common 0x956, meso 0,
    /// exp 0, merat, reward1 = the slot "TalkCinematic_0"). A failure without a reward shows none.
    /// </summary>
    [GameData]
    [Test]
    public void AFailureRewardShowsTheTalkDialogsRewardPage()
    {
        var r = new Rig();
        var (h, talk, rt) = TalkOn(r);
        var pages = new List<object>();
        h.Invoked = (_, name, args) => { if (name == "modifyReward") pages.Add(args[0]); };
        r.C.Talk = () => talk;
        r.Add(5); r.Select(5, r.Info(5));
        var body = new EquipItem { Id = r.Inv[5].ItemId, Uid = 5 };
        r.Book.Apply(new ItemEnchantMessage.Failure(5, body, 0, 0, 0, 1));
        Assert.That(pages, Is.Empty, "no reward, no page");
        int rewardId = r.Inv[5].ItemId;
        r.Book.Apply(new ItemEnchantMessage.Failure(5, body, rewardId, 3, 250, 1));
        var page = pages.Single();
        Assert.That(Rt.ToString(h.Get(page, "title")), Is.EqualTo(r.Model.Tables.Common(ItemEnchantDialogController.RewardTitleCommon) ?? ""));
        Assert.That((Rt.ToNumber(h.Get(page, "meso")), Rt.ToNumber(h.Get(page, "exp")), Rt.ToNumber(h.Get(page, "merat"))), Is.EqualTo((0.0, 0.0, 250.0)));
        Assert.That(Rt.ToString(h.Get(page, "reward1")), Is.EqualTo("TalkCinematic_0"));
        Assert.That(r.Model.ItemSlots.TryGetValue("TalkCinematic_0", out var slot) ? slot?.Item?.ItemId : (int?)null, Is.EqualTo(rewardId));
        Assert.That(rt.Errors, Is.Empty);
    }

    static string Name(Rig r, Ms2.Ui.Items.Item i) => $"<FONT color='#{r.Model.Tables.Items.TextColor(i.Rarity):x}'>{r.Model.Tables.ItemName(i.ItemId)}</FONT>";

    static string RankName(Rig r, int rank) => $"<FONT color='#{r.Model.Tables.Items.TextColor(rank):x}'>"
        + (rank == 0 ? r.Model.Tables.Common(0x4f9) : r.Model.Tables.Common($"s_word_rank_{rank:00}")) + "</FONT>";

    /// <summary>OnEnchant (uiitemenchantdialog.cpp:678-699): with the super protector (m_220) in the inventory its box comes first;
    /// checked, s_itemenchant_super_protector_use_warn(name) and then mode 4 with the super protector's uid (v 2).</summary>
    [GameData]
    [Test]
    public void TheSuperProtectorIsAskedFirstAndItsYesSendsIt()
    {
        var r = new Rig();
        r.Add(5).Rarity = 1; r.AddItem(30, 31000003); var super = r.AddItem(40, 31000205);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 30, p1: 40));
        r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(ItemEnchantDialogController.ProtectorBoxType));
        Assert.That(box.ItemEntry?.Item?.Uid, Is.EqualTo(40), "the super protector's box");
        box.Check0Selected = true;
        box.Callback(0, box);
        Assert.That(r.Boxes, Has.Count.EqualTo(2)); Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes[1].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common("s_itemenchant_super_protector_use_warn"), Name(r, super))));
        r.Boxes[1].Callback(1, r.Boxes[1]);
        Assert.That(r.Sent, Is.Empty, "no sends nothing");
        r.Boxes[1].Callback(0, r.Boxes[1]);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Single(), Is.EqualTo(new ItemEnchantRequest(5, 40)));
    }

    /// <summary>The super protector box unchecked (FUN_1419c5890's else) goes to the normal protector's box (FUN_1419c4360), whose
    /// unchecked yes is the dont-use warning and then mode 4 with none.</summary>
    [GameData]
    [Test]
    public void AnUncheckedSuperProtectorFallsBackToTheProtectorBox()
    {
        var r = new Rig();
        r.Add(5).Rarity = 1; r.AddItem(30, 31000003); r.AddItem(40, 31000205);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 30, p1: 40));
        r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Boxes, Has.Count.EqualTo(2)); Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes[1].Type, Is.EqualTo(ItemEnchantDialogController.ProtectorBoxType));
        Assert.That(r.Boxes[1].ItemEntry?.Item?.Uid, Is.EqualTo(30), "the normal protector's box");
        r.Boxes[1].Callback(0, r.Boxes[1]);
        Assert.That(r.Boxes, Has.Count.EqualTo(3)); Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes[2].Msg, Is.EqualTo(r.Model.Tables.Common("s_itemenchant_protector_dont_use_warn")));
        r.Boxes[2].Callback(0, r.Boxes[2]);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Single(), Is.EqualTo(new ItemEnchantRequest(5, 0)));
    }

    /// <summary>FUN_1419c4e00 (uiitemenchantdialog.cpp:1281): a protector whose rank (GetProtectorRank) is above the item's rank
    /// asks s_itemenchant_protector_rank_warn(the item's rank, the protector's rank, its name) first; its yes is the use warning
    /// with the count (FUN_1419c4a50), its no sends nothing. A protector rank not above the item's goes straight to the use warning.</summary>
    [GameData]
    [Test]
    public void AProtectorRankAboveTheItemsRankWarnsFirst()
    {
        var r = new Rig();
        r.Add(5).Rarity = 1; var prot = r.AddItem(30, 31000111);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 30));
        r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        r.Boxes[0].Check0Selected = true;
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Boxes, Has.Count.EqualTo(2)); Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes[1].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common("s_itemenchant_protector_rank_warn"),
            RankName(r, 1), RankName(r, 4), Name(r, prot))));
        r.Boxes[1].Callback(1, r.Boxes[1]);
        Assert.That((r.Boxes.Count, r.Sent.Count), Is.EqualTo((2, 0)), "no stops the chain and sends nothing");
        r.Boxes[1].Callback(0, r.Boxes[1]);
        Assert.That(r.Boxes, Has.Count.EqualTo(3)); Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes[2].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common("s_itemenchant_protector_use_warn"), Name(r, prot), 3)));
        r.Boxes[2].Callback(0, r.Boxes[2]);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Single(), Is.EqualTo(new ItemEnchantRequest(5, 30)));

        var q = new Rig();
        q.Add(5).Rarity = 4; q.AddItem(30, 31000111);
        q.Select(5, q.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 30));
        q.C.OnCallback("onEnchant", new object[0]);
        q.Boxes[0].Check0Selected = true;
        q.Boxes[0].Callback(0, q.Boxes[0]);
        Assert.That(q.Boxes[1].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(q.Model.Tables.Common("s_itemenchant_protector_use_warn"), Name(q, q.Inv[30]), 3)),
            "rank 4 is not above rank 4");
    }

    /// <summary>OnEnchantInfoPacket (uiitemenchantdialog.cpp:982-991) keeps a protector uid only when the inventory
    /// (FindItemByUid, not the worn equips) holds it; without one OnEnchant's box is the plain one and mode 4 sends none, and the
    /// result's "protect" flag (:1056, the ids) is off.</summary>
    [GameData]
    [Test]
    public void AProtectorTheInventoryDoesNotHoldIsDropped()
    {
        var r = new Rig();
        r.Add(5);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 99, p1: 98));
        Assert.That((r.Book.Protector0, r.Book.Protector1), Is.EqualTo((0L, 0L)), "unknown uids are not kept");
        r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Boxes.Single().Type, Is.EqualTo(1));
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Single(), Is.EqualTo(new ItemEnchantRequest(5, 0)));
    }

    [GameData]
    [Test]
    public void AWornProtectorIsNotTheInventorys()
    {
        var r = new Rig();
        r.Add(5); r.AddItem(30, 31000003);
        r.Book.FindInInventory = u => u == 30 ? null : r.Book.Find(u);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 30));
        Assert.That((r.Book.Protector0, r.Book.ProtectorId0), Is.EqualTo((0L, 0)));
        r.Book.FindInInventory = null;
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 25, 0, 0), p0: 30, p1: 30));
        Assert.That((r.Book.Protector0, r.Book.ProtectorId0, r.Book.Protector1, r.Book.ProtectorId1), Is.EqualTo((30L, 31000003, 30L, 31000003)));
    }

    /// <summary>OnEnchant tests the protection rate with IsNearlyEqual (commonutil.cpp:668, |a - b| &lt; 1e-6): a rate under that
    /// is none and mode 4 goes at once.</summary>
    [GameData]
    [Test]
    public void ARateNearlyZeroIsNoProtection()
    {
        var r = new Rig();
        r.Add(5);
        r.Select(5, r.Info(5, rates: new EnchantRates(40, 0, 5e-7f, 0, 0)));
        r.Sent.Clear();
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Sent.OfType<ItemEnchantRequest>().Single(), Is.EqualTo(new ItemEnchantRequest(5, 0)));
    }

    /// <summary>The protector text (Common 0x95f) takes (int)m_23c, 100 - (int)m_23c and (int)m_230 (uiitemenchantdialog.cpp:681-686).</summary>
    [GameData]
    [Test]
    public void TheProtectorTextTakesTheRatesAsInts()
    {
        var r = new Rig();
        r.Add(5, level: 2);
        r.Select(5, r.Info(5, rates: new EnchantRates(40.6f, 0, 25.7f, 0, 0)));
        r.C.OnCallback("onEnchant", new object[0]);
        Assert.That(r.Boxes.Single().Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common(0x95f), 3, 40, 60, 25)));
    }

    [GameData]
    [Test]
    public void TheBindingBoxIsFormattedWithThePlayersName()
    {
        var r = new Rig(2);
        r.Model.Player.Name = "Zed";
        r.Add(5); r.Book.NeedsBindingBox = _ => true;
        r.Select(5, r.Info(5, exp: 2));
        r.C.OnCallback("onEnchant", new object[0]);
        string raw = r.Model.Tables.Common("s_itemenchant_binding_character");
        if (!raw.Contains("{0}")) Assert.Ignore("this data's binding text has no name");
        Assert.That(r.Boxes.Single().Msg, Does.Contain("Zed").And.Not.Contain("{0}"));
    }

    [GameData]
    [Test]
    public void AnInfoPacketForAnotherModeClosesTheDialog()
    {
        var r = new Rig();
        r.Add(5);
        r.Book.Apply(r.Info(5, exp: 2));
        Assert.That(r.Closed, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void SlotNamesParseTheUidAfterTheLastDot()
    {
        var r = new Rig();
        r.Add(5); r.Add(6);
        r.C.BindEnchantable();
        r.Sent.Clear();
        r.C.OnCallback("onSelectItem", new object[] { "5" });
        Assert.That(r.Sent.OfType<ItemEnchantSelectRequest>().Single().Uid, Is.EqualTo(5));
        Assert.That(r.C.GetBagSlotBindings(ItemEnchantDialogController.Bag).Count(), Is.EqualTo(2));
    }

    [GameData]
    [Test]
    public void TheDebugButtonsAreHiddenOutsideDebugModeAndSendModes16To18InIt()
    {
        var r = new Rig();
        r.Add(5);
        r.C.GmLevel = () => 0x32;
        var ani = r.Host.Child("m_enchantAni");
        r.Select(5, r.Info(5));
        var list = r.Host.Child("enchantListSelected", ani);
        if (list == null) Assert.Ignore("the movie has no enchantListSelected");
        var names = new[] { "m_debugBtnFillIngredientUnit", "m_debugBtnFillIngredient", "m_debugBtnFillFailStack", "m_debugBtnUseAllFailStack" };
        foreach (var n in names)
            if (r.Host.Child(n, list) is { } b) Assert.That(Rt.ToBoolean(r.Host.Get(b, "visible")), Is.False, n);

        r.C.DebugMode = () => true;
        r.Sent.Clear();
        r.Select(5, r.Info(5));
        r.Select(5, r.Info(5));   // a second info must not double the handler
        r.Sent.Clear();
        foreach (var n in names)
        {
            var b = r.Host.Child(n, list);
            if (b == null) continue;
            Assert.That(Rt.ToBoolean(r.Host.Get(b, "visible")), Is.True, n);
            r.Host.Invoke(b, "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        }
        var sent = r.Sent.OfType<ItemEnchantDebugUidRequest>().Select(x => (x.Mode, x.Uid, x.Extra)).ToList();
        Assert.That(sent, Is.EqualTo(new[] { ((byte)0x10, 5L, 10), ((byte)0x10, 5L, 0), ((byte)0x11, 5L, 0), ((byte)0x12, 5L, 0) }));

        // the uid is the movie's own m_lastGUID (uiitemenchantdialog.cpp:1434-1437), not the picked item: 0 sends nothing
        var fire = () => r.Host.Invoke(r.Host.Child(names[2], list), "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        Assert.That(Rt.ToString(r.Host.Get(ani, "m_lastGUID")), Is.EqualTo("5"));
        r.Host.Set(ani, "m_lastGUID", "9");
        r.Sent.Clear();
        fire();
        Assert.That(r.Sent.OfType<ItemEnchantDebugUidRequest>().Select(x => x.Uid), Is.EqualTo(new[] { 9L }));
        r.Host.Set(ani, "m_lastGUID", "0");
        r.Sent.Clear();
        fire();
        Assert.That(r.Sent, Is.Empty, "a zero m_lastGUID returns without a packet");
        r.Host.Set(ani, "m_lastGUID", "5");

        r.C.GmLevel = () => 0x31;
        r.Sent.Clear();
        r.Host.Invoke(r.Host.Child(names[2], list), "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        Assert.That(r.Sent, Is.Empty, "below admin level 0x32 nothing is sent");
    }

    [GameData]
    [Test]
    public void ForceEnchantSendsModeFifteenOnlyAtAdminLevel()
    {
        var r = new Rig();
        r.Sent.Clear();
        Assert.That(r.C.OnCallback("onForceEnchant", new object[] { 1 }), Is.True);
        Assert.That(r.Sent, Is.Empty);
        r.C.GmLevel = () => 0x32;
        Assert.That(r.C.OnCallback("onForceEnchant", new object[] { 1 }), Is.True);
        Assert.That(r.Sent.OfType<ItemEnchantDebugRequest>().Select(x => x.Mode), Is.EqualTo(new byte[] { 0x0f }));
    }

    /// <summary>
    /// ItemEnchantSlotBag::vfunc_16 (client/ms2/itemcustomizecontroller_2.cpp:170, @0x141414fd0) binds enchant bag slots
    /// with iconType 0x535 (bit 0x100 writes itemGUID, asitemslot.cpp:1361). Clicking a grid tile in m_itemBag runs
    /// EnchantAni.onSelectItem which sends ExternalInterface.call(id, "onSelectItem", l2.data.itemGUID, false).
    /// </summary>
    [GameData]
    [Test]
    public void ClickingABagSlotSendsSelectRequestWithItemGuid()
    {
        var r = new Rig();
        r.Add(55);
        r.C.BindEnchantable();
        for (int i = 0; i < 10; i++) r.Host.Player.Tick();

        var binding = r.C.GetBinding(ItemEnchantDialogController.BagName(55));
        Assert.That(binding, Is.Not.Null);
        Assert.That(Rt.ToString(r.Host.Get(binding, "itemGUID")), Is.EqualTo("55"), "bag slot binding must carry itemGUID (iconType 0x535)");

        var ani = r.Host.Child("m_enchantAni");
        var bag = r.Host.Child("m_itemBag", ani);
        Assert.That(bag, Is.Not.Null);
        object tile = r.Host.Player.Call(bag, "getRendererAt", new object[] { 0 });
        Assert.That(tile, Is.Not.Null, "m_itemBag renders the enchantable item tile");

        r.Sent.Clear();
        var click = r.Host.RT.GetClass("flash.events.MouseEvent").Construct("click", true, false);
        r.Host.Player.Call(tile, "dispatchEvent", new object[] { click });
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        var req = r.Sent.OfType<ItemEnchantSelectRequest>().SingleOrDefault();
        Assert.That(req, Is.Not.Null, "clicking a tile in m_itemBag must send ItemEnchantSelectRequest");
        Assert.That(req!.Uid, Is.EqualTo(55));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [GameData]
    [Test]
    public void SaleDescEventBonusPeachyExpAndFailStackLimitFollowClient()
    {
        // Ophelia: saleDesc, event rate bonus, and failStack maximum = min(item.FailStack, EnchantFailStackUsingMaxCount)
        var r = new Rig();
        var it = r.Add(5, level: 9);
        it.Record.Enchant.FailStack = 14;
        r.C.SaleRate = () => 0.2f;
        r.C.EventRateBonus = lvl => lvl == 10 ? 50u : 0u;
        r.Select(5, r.Info(5, rates: new EnchantRates(20, 0, 0, 5, 0), failMode: 1));
        var info = r.C.BuildInfo();
        Assert.That(Rt.ToString(r.Get(info, "saleDesc")), Is.EqualTo(Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common("s_itemenchant_sale"), 20u)));
        // 20 * 1.5 = 30, + 5 = 35; event line appended
        Assert.That(r.C.Chance, Is.EqualTo(35f).Within(0.01f));
        Assert.That(r.C.RateText(), Does.Contain("\n"));
        var fs = r.Get(info, "failStack");
        Assert.That(Rt.ToInt32(r.Get(fs, "maximum")), Is.EqualTo(Math.Min(14, r.Model.Tables.EnchantFailStackUsingMaxCount)));

        // Peachy: expPercent = charge * 100 / 10000; curExp = charge / divisor, maxExp = (int)(10000 / divisor + 0.5)
        var p = new Rig(expMode: 2);
        var pit = p.Add(6, charge: 5000);
        pit.Record.Enchant.Level = 10; pit.Record.Enchant.Version = 1; // divisor = 3334 -> curExp = 1, maxExp = 3
        p.Select(6, p.Info(6, exp: 2));
        var pinfo = p.C.BuildInfo();
        Assert.That(Rt.ToInt32(p.Get(pinfo, "expPercent")), Is.EqualTo(50));
        Assert.That(Rt.ToString(p.Get(pinfo, "expText")), Is.EqualTo("1 / 3"));
    }

    /// <summary>
    /// GMS2 enchant parity (companion KMS test: <see cref="ATagCostIsTheTagsItemInItsSlotAndCountedByTag"/>):
    /// reads a GMS2 mode-5 Info packet with GMS2 tag indices (101=Onix, 102=ChaosOnix) and BasicOption(Value=0, Rate=0.05f),
    /// and verifies the controller binds Onyx/Chaos Onyx, counts by canonical tag, and previews non-zero stat deltas.
    /// Compiles and fails at runtime on base 9b654d456.
    /// </summary>
    [GameData("gms2")]
    [Test]
    public void Gms2EnchantResolvesShiftedTagsAndFloatStatDeltas()
    {
        var r = new Rig();
        r.C.IsGms2 = true;

        // Base item with Constant + Static Defense = 150 + 50 = 200
        var it = r.Add(5);
        it.Record.Options = ItemOptions.ForGms2();
        it.Record.Options.Stat[0][0x14] = 150;
        it.Record.Options.Stat[1][0x14] = 50;

        var askedTags = new List<int>();
        int canonOnix = ItemTags.ByName("Onix"), canonChaos = ItemTags.ByName("ChaosOnix");
        r.C.CountByTag = tag => { askedTags.Add(tag); return tag == canonOnix ? 200 : tag == canonChaos ? 10 : 0; };

        // Wire GMS2 mode-5 Info packet: Onix (101) x137, ChaosOnix (102) x2, Defense (0x14) BasicOption(0, 0.05f)
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteByte(5); w.WriteShort(1); w.WriteLong(5);
        w.WriteByte(2);
        w.WriteInt(0); w.WriteInt(101); w.WriteInt(137);
        w.WriteInt(0); w.WriteInt(102); w.WriteInt(2);
        w.WriteShort(0);
        w.WriteInt(1); w.WriteShort(0x14); w.WriteInt(0); w.WriteFloat(0.05f);
        for (int i = 0; i < 5; i++) w.WriteFloat(i == 0 ? 100f : 0f);
        w.WriteLong(0); w.WriteLong(0); w.WriteByte(1);
        w.WriteInt(0); w.WriteShort(0); w.WriteInt(0);
        var info = (ItemEnchantMessage.Info)ItemEnchantMessage.Read(
            new Maple2.PacketLib.Tools.ByteReader(w.ToArray()), _ => null, Ms2.Net.ProtocolProfile.Gms2);

        r.Select(5, info);
        askedTags.Clear();
        var obj = r.C.BuildInfo();

        // Ingredients resolve to Onyx Crystal (40100023) and Chaos Onyx Crystal (40100024) and count by canonical tags
        Assert.That(askedTags, Is.EqualTo(new[] { canonOnix, canonChaos }));
        Assert.That(r.Model.ItemSlots[ItemEnchantDialogController.IngredientPrefix + "0"].Item.ItemId, Is.EqualTo(40100023));
        Assert.That(r.Model.ItemSlots[ItemEnchantDialogController.IngredientPrefix + "1"].Item.ItemId, Is.EqualTo(40100024));
        var ingList = ((Ms2.Avm2.AsArray)r.Get(obj, "ingredient")).Items;
        Assert.That(Rt.ToString(r.Get(ingList[0], "countText")), Is.EqualTo(r.C.IngredientCountText(200, 137)));
        Assert.That(Rt.ToString(r.Get(ingList[1], "countText")), Is.EqualTo(r.C.IngredientCountText(10, 2)));

        // Stat delta at +0: 200 * 0 = 0 -> 200 * 0.05 = 10; GMS2 movie reads statName, prevStat, afterStat
        var opts = ((Ms2.Avm2.AsArray)r.Get(obj, "options")).Items;
        Assert.That(opts, Has.Count.EqualTo(1));
        Assert.That(Rt.ToString(r.Get(opts[0], "statName")), Does.Not.Contain("{0}").And.Not.Empty);
        Assert.That(Rt.ToString(r.Get(opts[0], "prevStat")), Is.EqualTo("0"));
        Assert.That(Rt.ToString(r.Get(opts[0], "afterStat")), Is.EqualTo("10"));

        // Stat delta at +1 (existing OptionRates[0x14] = 0.05f): 10 -> 20
        it.Record.Enchant.OptionRates[0x14] = 0.05f;
        var obj2 = r.C.BuildInfo();
        var optsAfter = ((Ms2.Avm2.AsArray)r.Get(obj2, "options")).Items;
        Assert.That(Rt.ToString(r.Get(optsAfter[0], "prevStat")), Is.EqualTo("10"));
        Assert.That(Rt.ToString(r.Get(optsAfter[0], "afterStat")), Is.EqualTo("20"));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// Whole-list GMS2 ItemTags check (GMS2_64 @0x14035a260, 1..218) + Peachy binding tag normalization (103 -> 99).
    /// Companion KMS test: <see cref="ATagCostIsTheTagsItemInItsSlotAndCountedByTag"/>.
    /// </summary>
    [GameData("gms2")]
    [Test]
    public void Gms2ItemTagsWholeListMapsEveryTagByName()
    {
        var r = new Rig();
        r.C.IsGms2 = true;
        r.Book.IsGms2 = true;
        var items = r.Model.Tables.Items;

        for (int t = 1; t <= 218; t++)
        {
            string name = ItemTags.NameOf(t, isGms2: true);
            Assert.That(name, Is.Not.Null.And.Not.Empty, $"GMS2 tag {t}");
            Assert.That(ItemTags.FromWire(t, true), Is.EqualTo(ItemTags.ByName(name)), $"GMS2 tag {t} ({name})");
        }
        Assert.That(ItemTags.NameOf(10, true), Is.EqualTo("DungeonRewardTypeA"));
        Assert.That(ItemTags.NameOf(100, true), Is.EqualTo("CrystalPiece"));
        Assert.That(ItemTags.NameOf(101, true), Is.EqualTo("Onix"));
        Assert.That(ItemTags.NameOf(102, true), Is.EqualTo("ChaosOnix"));
        Assert.That(items.TagItemId(101, isGms2: true), Is.EqualTo(40100023));
        Assert.That(items.TagItemId(102, isGms2: true), Is.EqualTo(40100024));
        Assert.That(items.TagItemId(100, isGms2: true), Is.EqualTo(40100001));
        Assert.That(items.TagItemId(105, isGms2: true), Is.EqualTo(30000859));

        var it = r.Add(5);
        var pInfo = new ItemEnchantMessage.Info(1, 5,
            new[] { new EnchantIngredient(0, 103, 5) },
            0, new Dictionary<int, int>(), new EnchantRates(100, 0, 0, 0, 0), 0, 0, 0, 0, 0, 0);
        r.Book.Apply(pInfo);
        Assert.That(r.Book.NeedsPeachyBindingBox(it, true, 0, t => t == 99 ? 5 : 0, 12345), Is.True);
    }

    /// <summary>
    /// GMS2 FormatEnchantStatText (GMS2_64 @0x140d9d3d4): when (long)(base * (extra + rate)) truncates to 0 on enchant
    /// success, OnResult substitutes s_word_item_stat_zero into StatValueText instead of formatting "0".
    /// Companion KMS test: <see cref="ASuccessFillsTheResultAndClosingRestoresAndSendsNothingElse"/>.
    /// </summary>
    [GameData("gms2")]
    [Test]
    public void Gms2SuccessResultUsesStatZeroTextWhenTruncatedDeltaIsZero()
    {
        var r = new Rig();
        r.C.IsGms2 = true;
        r.Book.IsGms2 = true;
        var it = r.Add(5);
        it.Record.Options = ItemOptions.ForGms2();
        it.Record.Options.Stat[0][0x14] = 10;
        it.Record.Options.Stat[1][0x14] = 0;

        var info = new ItemEnchantMessage.Info(1, 5, Array.Empty<EnchantIngredient>(), 0,
            new Dictionary<int, int> { [0x14] = 0 }, new EnchantRates(100, 0, 0, 0, 0), 0, 0, 0, 0, 0, 0)
        {
            OptionRates = new Dictionary<int, float> { [0x14] = 0.05f },
        };
        r.Select(5, info);

        object resultObj = null;
        r.Host.Invoked = (_, name, args) => { if (name == "setEnchantResult" && args.Length > 0) resultObj = args[0]; };
        var body = new EquipItem { Id = it.ItemId, Uid = 5, Rarity = it.Rarity, Options = ItemOptions.ForGms2() };
        body.Enchant.Level = 1;
        r.Book.Apply(new ItemEnchantMessage.Success(5, body, new Dictionary<int, int> { [0x14] = 0 })
        {
            OptionRates = new Dictionary<int, float> { [0x14] = 0.05f },
        });

        Assert.That(resultObj, Is.Not.Null);
        string zero = r.Model.Tables.Common("s_word_item_stat_zero");
        Assert.That(zero, Is.Not.Empty);
        string expected = Ms2.Quest.ClientFormat.Format(r.Model.Tables.ItemOptions.StatValueText(0x14), zero);
        Assert.That(Rt.ToString(r.Get(resultObj, "enchantStat")), Is.EqualTo(expected));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    /// <summary>UIItemModifyDialogBase::vfunc_43 (@0x1419be8e0, uiitemenchantdialog.cpp:336-352): with uitalkcinematic open
    /// (layer 0x1c over enchant's 0x1b), Layout places uiitemenchantdialog at (illustX - 0x50, lowerCutY - height) via align 5;
    /// without a talk window it aligns top-centre (align 1, y = 0).</summary>
    [GameData]
    [Test]
    public void LayoutPlacesWindowAboveTalkLowerCutAndTopCentreWithoutTalk()
    {
        var r = new Rig();
        var e = r.Host.Entity;
        int h = (int)Math.Ceiling(Rt.ToNumber(r.Host.Get(e, "height")));
        int w = (int)Math.Ceiling(Rt.ToNumber(r.Host.Get(e, "width")));
        Assert.That(h, Is.GreaterThan(0));
        Assert.That(w, Is.GreaterThan(0));

        // Without a talk window: align 1 (top centre, y = 0)
        r.C.Talk = () => null;
        r.C.Layout(1280, 720);
        Assert.That(Rt.ToNumber(r.Host.Get(e, "y")), Is.EqualTo(0), "without talk window, align 1 puts dialog at y = 0");
        Assert.That(Rt.ToNumber(r.Host.Get(e, "x")), Is.EqualTo((int)((1280 - (int)Rt.ToNumber(r.Host.Get(e, "width"))) * 0.5f)));

        // With a real loaded uitalkcinematic at the client's 1280x720 stage scale (1837x1034):
        // align 5 at (illustX - 0x50, lowerCutY - height) puts the dialog above the talk strip and beside the portrait
        var talk = new TalkCinematicController
        {
            Talking = true,
            TalkNpcId = 11000010,
            Content = new TalkCinematicController.TalkContent { Script = "Enchant?" },
            ButtonSet = 3,
            NpcName = _ => "Ophelia",
            NpcIllust = _ => "",
            FileExists = _ => false,
            ClientWidth = 1280,
            ClientHeight = 720,
            MovieScale = 2.1 - 1280.0 / 1920.0,
        };
        var (trt, tp) = src.Open(talk.Movie, rt => rt.Budget = 20_000_000);
        tp.StageW = 1837; tp.StageH = 1034;
        var th = new UiHost(tp, talk, r.Model);
        Assert.That(th.Load(), Is.True, "talk load: " + string.Join("; ", trt.Errors));
        for (int i = 0; i < 60 && !talk.IsLoaded; i++) tp.Tick();
        int lowerCutY = talk.GetLowerCutGlobalY();
        int illustX = talk.GetIllustGlobalX();
        Assert.That(lowerCutY, Is.GreaterThan(0));
        Assert.That(illustX, Is.GreaterThan(0x50));

        r.C.Talk = () => talk;
        r.C.Layout(1837, 1034);
        Assert.That(Rt.ToNumber(r.Host.Get(e, "x")), Is.EqualTo(illustX - 0x50));
        Assert.That(Rt.ToNumber(r.Host.Get(e, "y")), Is.EqualTo(lowerCutY - h));
        Assert.That(Rt.ToNumber(r.Host.Get(e, "y")) + h, Is.EqualTo(lowerCutY), "dialog bottom sits flush on lowerCutY");
        TestContext.Out.WriteLine($"enchant layout beside talk: illustX={illustX}, lowerCutY={lowerCutY}, h={h} -> ({illustX - 0x50}, {lowerCutY - h})");
    }
}
