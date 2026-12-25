using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bag as a phone's window: the same controller, but a tap only chooses, and the panel's buttons act.</summary>
public partial class InventoryTests
{
    sealed class Phone
    {
        public PhoneBagHost N;
        public PhoneWornHost Character;
        public InventoryController C;
        public MyInfoController Info;
        public readonly List<(long Uid, short Slot)> Moves = new();
        public readonly List<long> Equips = new();
        public readonly List<(long Uid, int Slot)> TakenOff = new();
        public PhoneBagWindow W => N.Window;
        /// <summary>The window's clock.</summary>
        public double Now;

        /// <summary>A tap in the middle of a part, as the canvas passes it on, a second after the last one.</summary>
        public void Tap(PhoneArea area, string name) { Now += 1; Quick(area, name); }

        public void Quick(PhoneArea area, string name)
        {
            var (x, y) = Middle(area, name);
            W.MouseDown(x, y);
            W.MouseUp(x, y, false);
        }

        public (double X, double Y) Middle(PhoneArea area, string name)
        {
            W.Settle();
            if (area.Parts.FirstOrDefault(p => p.Name == name) is { } p) return (p.Box.X + p.Box.W / 2.0, p.Box.Y + p.Box.H / 2.0);
            var l = area.List;
            p = l?.Parts.FirstOrDefault(p => p.Name == name);
            Assert.That(p, Is.Not.Null, $"{name} in {area.Name}: {string.Join(", ", area.Parts.Concat(l?.Parts ?? new()).Select(p => p.Name))}");
            l.Show(p);
            return (l.View.X + p.Box.X + p.Box.W / 2.0, l.View.Y + p.Box.Y - l.Scroll.Offset + p.Box.H / 2.0);
        }

        public PhonePart Part(PhoneArea area, string name)
        {
            W.Settle();
            return area.Find(name) ?? area.List?.Parts.FirstOrDefault(p => p.Name == name);
        }
    }

    static Phone LoadPhone(ItemBook book = null, UiModel model = null, double text = 1, Action<InventoryController> setup = null, PhoneScreen? screen = null,
        Func<string, string> words = null)
    {
        if (model == null) { model = NewModel(); model.HasLocalPlayer = true; }
        model.Player.Mesos = 1234567;
        var p = new Phone();
        var kit = new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneBagWindow.LayoutWidth, text), new PhonePartsTests.Letters());
        var me = UiFixture.Character();
        var worn = new PhoneWorn();
        p.Info = new MyInfoController { Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints };
        p.Character = new PhoneWornHost(p.Info, worn);
        p.Character.Player.StageW = 1280; p.Character.Player.StageH = 720;
        p.Character.Player.Translate = k => k.TrimStart('$');
        Assert.That(new UiHost(p.Character.Player, p.Info, model).Load(), Is.True);
        p.C = new InventoryController
        {
            View = new InventoryView(book ?? NativeBook())
            {
                RequestMove = (uid, slot) => p.Moves.Add((uid, slot)),
                RequestEquip = (uid, slot, kind) => p.Equips.Add(uid),
            },
        };
        setup?.Invoke(p.C);
        p.N = new PhoneBagHost(p.C, new PhoneBagWindow(kit, p.C, worn) { Clock = () => p.Now });
        p.N.Player.StageW = 1280; p.N.Player.StageH = 720;
        p.N.Player.Translate = words ?? (k => k.TrimStart('$'));
        Assert.That(new UiHost(p.N.Player, p.C, model).Load(), Is.True);
        for (int i = 0; i < 10; i++) { p.N.Player.Tick(); p.C.Process(); p.Character.Player.Tick(); p.Info.Process(i * 16); }
        p.W.Settle();
        Assert.That(p.N.Player.RT.Errors.Concat(p.Character.Player.RT.Errors), Is.Empty);
        return p;
    }

    [Test, GameData]
    public void ATapOnThePhonesBagOnlyChoosesTheItem()
    {
        Packs();
        var p = LoadPhone();
        for (int i = 0; i < 3; i++) p.Tap(p.W.Grid, "slot 0");
        Assert.That(p.W.ChosenSlot, Is.Zero);
        Assert.That(p.Equips, Is.Empty);
        Assert.That(p.Moves, Is.Empty);
        p.Tap(p.W.Details, "main");
        Assert.That(p.Equips, Is.EqualTo(new long[] { 1 }), "the panel's button equips");
    }

    [Test, GameData]
    public void AWornItemOfThePhonesBagIsChosenByATapToo()
    {
        Packs();
        var p = LoadPhone();
        var slot = p.W.Middle.Parts.First(q => q.Tap != null && q.Binding is { } b && p.Info.ItemIn(b) != 0);
        p.Tap(p.W.Middle, slot.Name);
        Assert.That(p.W.ChosenWorn, Is.EqualTo(slot.Binding));
        Assert.That(p.W.ChosenSlot, Is.LessThan(0));
        Assert.That(p.Part(p.W.Details, "take off"), Is.Not.Null, "it can be taken off");
    }

    [Test, GameData]
    public void ALongPressThenATapMovesAnItem()
    {
        Packs();
        var p = LoadPhone();
        var (x, y) = p.Middle(p.W.Grid, "slot 0");
        p.W.MouseDown(x, y);
        p.Now += 1; p.W.Advance(1);
        p.W.MouseUp(x, y, false);
        Assert.That(p.W.IsPlacing, Is.True);
        Assert.That(p.Moves, Is.Empty);
        p.Tap(p.W.Grid, "slot 9");
        Assert.That(p.W.IsPlacing, Is.False);
        Assert.That(p.Moves, Is.EqualTo(new[] { (1L, (short)9) }));
    }

    /// <summary>The held plus counts points as the original's does and sends them together when the finger leaves; a tap adds one.</summary>
    [Test, GameData]
    public void AHeldPlusOfThePhonesCharacterPageAddsPoints()
    {
        Packs();
        var p = LoadPhone();
        var sent = new List<object>();
        p.Info.Send = m => { sent.Add(m); return true; };
        p.Info.FieldKnown = () => true;
        p.Info.StatPoints.Apply(new AttributePointMessage.Stats(9, new[] { ((byte)0, 0) }));
        p.Info.Process(1000);
        p.Tap(p.W.Middle, "character");
        Assert.That(p.W.ShowsCharacter, Is.True);
        p.Tap(p.W.Details, "add 0");
        Assert.That(sent, Is.EqualTo(new[] { new AttributePointAddRequest(0, 1) }), "a tap");
        var (x, y) = p.Middle(p.W.Details, "add 0");
        string before = p.Part(p.W.Details, "point 0").Texts[0].Text;
        p.Now += 1;
        p.W.MouseDown(x, y);
        for (int i = 0; i < 83; i++) { p.Now += 0.01; p.W.Advance(0.01); }
        Assert.That(sent, Has.Count.EqualTo(1), "nothing goes out while it is held");
        Assert.That(p.Part(p.W.Details, "point 0").Texts[0].Text, Is.Not.EqualTo(before), "the row counts them");
        p.W.MouseUp(x, y, false);
        Assert.That(sent, Has.Count.EqualTo(2), "one message for all");
        Assert.That(sent[1], Is.AnyOf(new AttributePointAddRequest(0, 2), new AttributePointAddRequest(0, 3), new AttributePointAddRequest(0, 4)));
    }

    [Test, GameData]
    public void ThePhonesBagSaysWhyAButtonDoesNothing()
    {
        Packs();
        var p = LoadPhone();
        p.W.ChooseSlot(0);
        foreach (var area in new[] { p.W.Details, p.W.Grid, p.W.Middle })
            foreach (var part in area.Parts.Where(q => q.Look == PhoneLook.Off))
                Assert.That(part.Why, Is.Not.Null.And.Not.Empty, area.Name + " / " + part.Name);
    }

    /// <summary>Nothing of the character's half moves on the screen, so no motion may hold up its end.</summary>
    [Test, GameData]
    public void TheCharactersHalfOfThePhonesBagClosesAtOnce()
    {
        Packs();
        var p = LoadPhone();
        int unloaded = 0;
        p.Info.Unloaded += () => unloaded++;
        Assert.That(p.Info.IsClosed, Is.False);
        p.Info.Close();
        Assert.That(p.Info.IsClosed, Is.True);
        Assert.That(unloaded, Is.EqualTo(1));
    }

    [Test, GameData]
    public void ThePhonesBagSaysWhatTheCharacterLacksForAnItem()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var me = UiFixture.Character().ToPcInfo(0);
        me.Level = 1;
        var items = model.Tables.Items;
        var high = items.Ids().Select(items.Get).First(d => d is { Type: 1, HasSkinType: false } && d.IsGenderAllowed(me.Gender) && d.IsJobAllowed(me.JobGroup) && !d.IsLevelAllowed(1) && d.IsLevelAllowed(60));
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new[] { new EquipItem { Id = high.Id, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var p = LoadPhone(book, model, setup: c => c.Wearer = () => me);
        p.W.ChooseSlot(0);
        Assert.That(p.Part(p.W.Details, "main").Why, Is.EqualTo(model.Tables.Common(InventoryController.LowLevelKey)).And.Not.Empty);
        p.Tap(p.W.Details, "main");
        Assert.That(p.Equips, Is.Empty);
        me.Level = 60;
        ((ICharacterWindow)p.W.Worn).SetLevel(60);      // the panel stays open
        Assert.That(p.Part(p.W.Details, "main").Why, Is.Null);
    }

    /// <summary>A skill book of the global data has a tooltip of two sides (invenslot.cpp:1751); the phone's sheet shows the item's,
    /// with its lines, as it does for any other item.</summary>
    [Test, GameData("gms2")]
    public void ASkillBooksSheetOfThePhonesBagIsTheItems()
    {
        Packs();
        int id = Gms2SkillBookTooltipTests.Book;
        var model = NewModel();
        model.HasLocalPlayer = true;
        Gms2SkillBookTooltipTests.SetPlayer(model);
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new[] { new EquipItem { Id = id, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var p = LoadPhone(book, model);
        p.W.ChooseSlot(0);
        p.W.Settle();
        Gms2SkillBookTooltipTests.IsBook(p.C.GetSlotTooltip("InventoryDialog.0"), model, id);
        var item = new PhoneSheet();
        var tip = new ItemTooltip(model, 0x80);
        Assert.That(tip.Fill(p.C.SlotItem(0)), Is.True);
        ItemSheet.Fill(item, (IReadOnlyDictionary<string, object>)tip.Data, "", "");
        Assert.That(item.Lines, Is.Not.Empty);
        Assert.That(p.W.Sheet.Lines.Select(Text), Is.EqualTo(item.Lines.Select(Text)));
        Assert.That(p.W.Sheet.Name, Is.EqualTo(item.Name).And.Not.Empty);

        static string Text(PhoneLine l) => string.Concat(l.Runs.Select(r => r.Text)) + "|" + l.Right;
    }

    [Test, GameData]
    public void TwoQuickTapsOnThePhonesMainButtonAskOnce()
    {
        Packs();
        var p = LoadPhone();
        p.W.ChooseSlot(0);
        p.Tap(p.W.Details, "main");
        p.Quick(p.W.Details, "main");
        Assert.That(p.Equips, Is.EqualTo(new long[] { 1 }));
    }

    /// <summary>A shop that opens between the picture and the tap makes the button another one: it is drawn anew and does nothing.</summary>
    [Test, GameData]
    public void ThePhonesMainButtonDoesOnlyWhatItSays()
    {
        Packs();
        int head = 0;
        var p = LoadPhone(setup: c => c.DialogHead = () => head);
        p.W.ChooseSlot(0);
        string equip = p.Part(p.W.Details, "main").Label;
        head = Ms2.Ui.Shop.ShopController.UiId;
        p.Tap(p.W.Details, "main");
        Assert.That(p.Equips, Is.Empty);
        Assert.That(p.Part(p.W.Details, "main")?.Label, Is.Not.EqualTo(equip));
        head = 0;
        p.Tap(p.W.Details, "main");
        Assert.That(p.Equips, Is.Empty, "and the same the other way round");
        p.Tap(p.W.Details, "main");
        Assert.That(p.Equips, Is.EqualTo(new long[] { 1 }));
    }

    /// <summary>The window that the items go to is watched on every frame, also on one where the merets changed.</summary>
    [Test, GameData]
    public void ThePhonesMainButtonFollowsAShopThatOpensWithANewBalance()
    {
        Packs();
        int head = 0;
        var p = LoadPhone(setup: c => c.DialogHead = () => head);
        p.W.ChooseSlot(0);
        var pc = p.C.Pc;
        p.W.Watch(pc);
        string equip = p.Part(p.W.Details, "main").Label;
        head = Ms2.Ui.Shop.ShopController.UiId;
        pc.RedMerat += 5;
        p.W.Watch(pc);
        Assert.That(p.Part(p.W.Details, "main")?.Label, Is.Not.EqualTo(equip));
    }

    [Test, GameData]
    public void ThePhonesBagTakesOffOnlyTheItemThatItShows()
    {
        Packs();
        var p = LoadPhone();
        var asked = new List<string>();
        p.W.Worn.Report = (name, _) => asked.Add(name);
        var slot = p.W.Middle.Parts.First(q => q.Tap != null && q.Binding is { } b && p.Info.ItemIn(b) != 0);
        p.Tap(p.W.Middle, slot.Name);
        p.W.Settle();
        var real = p.W.Worn.ItemAt;
        p.W.Worn.ItemAt = _ => 99;
        p.Tap(p.W.Details, "take off");
        Assert.That(asked, Is.Empty, "another item is there now");
        p.W.Worn.ItemAt = real;
        p.Tap(p.W.Details, "take off");
        Assert.That(asked, Is.EqualTo(new[] { "notifySlotUse" }));
    }

    /// <summary>On the desktop an item is dragged out; two taps are less than that, so the phone asks before one is gone.</summary>
    [Test, GameData]
    public void ThePhonesBagAsksBeforeItDropsASingleItem()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new[] { Bag(id, 54, 0, 1), Bag(id, 55, 1, 3) }));
        var boxes = new List<MessageBoxData>();
        var p = LoadPhone(book, model, setup: c => c.ShowBox = boxes.Add);
        var drops = new List<(long, int)>();
        p.C.View.RequestDrop = (u, n) => drops.Add((u, n));
        void Drop(int slot) { p.W.ChooseSlot(slot); p.Tap(p.W.Details, "more"); p.Tap(p.W.Popup, "drop"); }
        Drop(0);
        Assert.That((drops.Count, p.W.Popup.Hidden), Is.EqualTo((0, false)), "it asks");
        Assert.That(p.Part(p.W.Popup, "yes").Label, Is.Not.EqualTo(p.Part(p.W.Popup, "no").Label).And.Not.Empty);
        p.Tap(p.W.Popup, "no");
        Assert.That((drops.Count, p.W.Popup.Hidden), Is.EqualTo((0, true)));
        Drop(0);
        p.Tap(p.W.Popup, "yes");
        Assert.That(drops, Is.EqualTo(new[] { (54L, 1) }));
        Drop(1);
        Assert.That((drops.Count, boxes.Count, p.W.Popup.Hidden), Is.EqualTo((1, 1, true)), "a stack has the game's own box, and no second question");
        // an item that cannot be dropped says so and asks nothing
        p.C.LocalPlayerDead = () => true;
        Drop(0);
        Assert.That((drops.Count, boxes.Count, p.W.Popup.Hidden), Is.EqualTo((1, 2, true)));
    }

    [Test, GameData]
    public void ThePhonesBagSaysThatAnItemsTimeIsOver()
    {
        Packs();
        var book = new ItemBook { TabOf = _ => 0, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new[] { new EquipItem { Id = 11400001, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1, ExpiryTime = 500 }, new EquipItem { Id = 11400001, Uid = 2, InventorySlot = 1, Amount = 1, Rarity = 1, ExpiryTime = 5000 } }));
        var p = LoadPhone(book, setup: c => c.View.ServerTime = () => 1000);
        p.W.ChooseSlot(0);
        Assert.That(p.Part(p.W.Details, "main").Why, Is.EqualTo(p.C.Host.Model.Tables.Common(InventoryController.ExpiredKey)).And.Not.Empty);
        p.Tap(p.W.Details, "main");
        Assert.That(p.Equips, Is.Empty);
        p.W.ChooseSlot(1);
        Assert.That(p.Part(p.W.Details, "main").Why, Is.Null);
    }

    /// <summary>The bag opens over a shop: its items go to the shop all the same, and the character's half does not come between.</summary>
    [Test, GameData]
    public void AShopThatWasOpenFirstKeepsTheItemsOfThePhonesBag()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        model.ListOpenDialog(Ms2.Ui.Shop.ShopController.UiId);
        var p = LoadPhone(model: model);
        Assert.That(p.C.HeadDialog(), Is.EqualTo(Ms2.Ui.Shop.ShopController.UiId));
        Assert.That(p.C.ItemsGoTo, Is.EqualTo(Ms2.Ui.Shop.ShopController.UiId));
        p.Info.BringToFront();
        Assert.That(p.C.HeadDialog(), Is.EqualTo(Ms2.Ui.Shop.ShopController.UiId), "also after a press");
        Assert.That(LoadPhone().C.ItemsGoTo, Is.Zero, "with no window beside the bag they go nowhere");
    }

    /// <summary>Nothing stands beside a window over the whole screen: a dialog that asks for the bag beside it keeps its place.</summary>
    [Test, GameData]
    public void ADialogKeepsItsPlaceWhenThePhonesBagOpensForIt()
    {
        Packs();
        var p = LoadPhone();
        var dialog = new ItemLockDialogController { Book = new ItemLockBook { Send = _ => { } }, OpenInventory = () => p.C };
        var (rt, player) = src.Open(dialog.Movie, r => r.Budget = 20_000_000);
        player.StageW = 1280; player.StageH = 720;
        player.Translate = k => k.TrimStart('$');
        var h = new UiHost(player, dialog, p.C.Host.Model);
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) player.Tick();
        (object, object) At() => (h.Get(h.Entity, "x"), h.Get(h.Entity, "y"));
        player.StageW = 500;       // the two do not fit beside each other, so a dialog that is placed would move
        var before = At();
        dialog.PlaceBesideOpenedInventory();
        dialog.PlaceBesideInventory();
        Assert.That(At(), Is.EqualTo(before));
    }

    [Test, GameData]
    public void AChangeOfThePhonesBagIsForTheItemThatItShows()
    {
        Packs();
        var p = LoadPhone();
        long during = -1;
        p.C.WithItem(7, () => during = p.C.ChangeItem);
        Assert.That((during, p.C.ChangeItem), Is.EqualTo((7L, 0L)));
        Assert.Throws<InvalidOperationException>(() => p.C.WithItem(7, () => throw new InvalidOperationException()));
        Assert.That(p.C.ChangeItem, Is.Zero, "the next press is for none");
        var uids = new List<long>();
        p.C.ToggleDialog += _ => uids.Add(p.C.ChangeItem);
        p.W.ChooseSlot(0);
        Assert.That(p.Part(p.W.Details, "lock"), Is.Not.Null);
        p.Tap(p.W.Details, "lock");
        Assert.That(uids, Is.EqualTo(new long[] { 1 }));
    }

    [Test, GameData]
    public void ATitleIsChosenByWhatItIsAndNotByItsRow()
    {
        Packs();
        var p = LoadPhone();
        var asked = new List<object>();
        p.W.Worn.Report = (name, args) => { if (name == "onTitleChange") asked.Add(args[0]); };
        ICharacterWindow half = p.W.Worn;
        half.SetTitles(new CharacterTitle[] { new(0, "None"), new(5, "Five"), new(9, "Nine") }, 0, 3, true);
        p.Tap(p.W.Middle, "character");
        p.Tap(p.W.Details, "character more");
        p.Tap(p.W.Popup, "titles");
        half.SetTitles(new CharacterTitle[] { new(0, "None"), new(3, "Three"), new(5, "Five"), new(9, "Nine") }, 0, 4, true);
        p.Tap(p.W.Popup, "title 1");
        Assert.That(asked, Is.EqualTo(new object[] { 5u }));
    }

    [Test, GameData]
    public void TheChosenItemLeavesThePanelWithItsSlot()
    {
        Packs();
        var book = NativeBook();
        var p = LoadPhone(book);
        p.W.ChooseSlot(0);
        Assert.That(p.Part(p.W.Details, "main"), Is.Not.Null);
        book.Apply(new ItemMessage.Remove(1));
        p.C.Process(); p.N.Player.Tick(); p.W.Settle();
        Assert.That(p.Part(p.W.Details, "main"), Is.Null, "no button for an item that is gone");
    }

    [Test, GameData]
    public void AnotherTabOfThePhonesBagForgetsTheChosenItem()
    {
        Packs();
        var p = LoadPhone();
        p.W.ChooseSlot(0);
        p.Tap(p.W.Kinds, p.W.Kinds.List.Parts.Last(q => q.Tap != null).Name);
        Assert.That(p.W.ChosenSlot, Is.LessThan(0));
    }

    /// <summary>Four buttons under three columns could only be read with a magnifier: "Dismantle" goes into the menu there.</summary>
    [TestCase(3120, 1440, 512, true), TestCase(2560, 1600, 276, false)]
    [GameData]
    public void TheButtonsUnderTheSlotsCanBeRead(int width, int height, int dpi, bool four)
    {
        Packs();
        string Words(string key) => key.EndsWith("item_break") ? "Destroy" : key.EndsWith("range") ? "Sort" : key.EndsWith("more") ? "More" : key.TrimStart('$');
        var p = LoadPhone(screen: new PhoneScreen(width, height, dpi), words: Words);
        Assert.That(p.W.Grid.Parts.Where(q => q.Row == "bag foot").Select(q => q.Label), Has.Exactly(four ? 1 : 0).EqualTo("Destroy"));
        foreach (var q in p.W.Grid.Parts.Where(q => q.Row == "bag foot")) Assert.That(q.LabelSize, Is.GreaterThanOrEqualTo(p.W.M.Least), q.Name);
        p.Tap(p.W.Grid, "bag more");
        p.W.Settle();
        Assert.That(p.W.Popup.Parts.Concat(p.W.Popup.List?.Parts ?? new()).Count(q => q.Label == "Destroy"), Is.EqualTo(four ? 0 : 1));
    }

    [Test, GameData]
    public void BackClosesTheMenuBeforeTheWindow()
    {
        Packs();
        var p = LoadPhone();
        p.Tap(p.W.Grid, "bag more");
        Assert.That(p.W.Popup.Hidden, Is.False);
        p.W.Back();
        Assert.That(p.W.Popup.Hidden, Is.True);
        bool closed = false;
        p.W.CloseAsked = () => closed = true;
        p.W.Back();
        Assert.That(closed, Is.True);
    }

    [Test, GameData]
    public void AReleasedPhoneBagLeavesNoWindowInItsControllers()
    {
        Packs();
        var p = LoadPhone();
        p.N.Release(); p.Character.Release();
        Assert.That(p.C.Native, Is.Null);
        Assert.That(p.Info.Native, Is.Null);
        Assert.DoesNotThrow(() => p.C.Process());
    }

    [Test, GameData]
    public void AStillPhoneBagAndASwipeAllocateNothing()
    {
        Packs();
        var p = LoadPhone();
        var w = p.W;
        var l = w.Grid.List;
        Assert.That(l.Scroll.Max, Is.GreaterThan(100), "a bag to swipe");
        double x = l.View.X + l.View.W / 2.0, y = l.View.Y + l.View.H * 0.8;
        void Swipe()
        {
            p.Now += 1;
            w.MouseDown(x, y);
            for (int i = 1; i <= 40; i++) { p.Now += 0.016; w.MouseMove(x, y - i * 8); w.Advance(0.016); w.Settle(); }
            w.MouseUp(x, y - 320, false);
            for (int i = 0; i < 200; i++) { w.Advance(0.016); w.Settle(); }
            l.Scroll.Jump(0);
        }
        for (int i = 0; i < 40; i++) Swipe();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Swipe();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test, GameData]
    public void EveryButtonOfThePhonesBagIsATapWide([Values(1, 1.5)] double text)
    {
        Packs();
        var p = LoadPhone(text: text);
        void Sizes(string state)
        {
            p.W.Settle();
            foreach (var a in p.W.Areas)
                foreach (var part in a.Parts.Concat(a.List?.Parts ?? new()).Where(q => q.Tap != null))
                    Assert.That(Math.Min(part.Box.W, part.Box.H), Is.GreaterThanOrEqualTo(p.W.M.Tap), $"{state}: {a.Name} / {part.Name}");
        }
        Sizes("open");
        p.W.ChooseSlot(0); Sizes("item chosen");
        p.Tap(p.W.Middle, "character"); Sizes("character");
    }

    sealed class KeptFiles : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    [Test, GameData]
    public void ThePhonesBagStaysAtTheCornerAndLeavesTheDesktopsPlaceAlone()
    {
        Packs();
        var p = LoadPhone();
        foreach (UiController c in new UiController[] { p.C, p.Info })
        {
            var kept = new KeptFiles();
            string file = c.TypeName + ".xml";
            var s = new DialogSettings(c.TypeName);
            DialogTransform.Write(s, 300, 200, false, 1920, 1080);
            string saved = kept.Files[file] = s.ToString();
            c.Host.Folder = kept;
            (c.Host.ClientStageW, c.Host.ClientStageH) = (1920, 1080);
            c.LoadTransform();
            c.Layout(1920, 1080);
            Assert.That((c.Host.Get(c.Host.Entity, "x"), c.Host.Get(c.Host.Entity, "y")), Is.EqualTo(((object)0.0, (object)0.0)), c.TypeName);
            c.SaveTransform();
            Assert.That(kept.Files[file], Is.EqualTo(saved), c.TypeName);
        }
    }

    /// <summary>The figure keeps the room for its hands between the places at its sides, on every shape of screen, and the details keep theirs.</summary>
    [Test, GameData]
    public void TheFigureOfThePhonesBagIsNotCutOffAtItsSides()
    {
        Packs();
        foreach (var screen in new[] { PhonePartsTests.Phone, new PhoneScreen(1280, 720, 210, Left: 60), new PhoneScreen(2560, 1600, 276), new PhoneScreen(2048, 1536, 264), new PhoneScreen(2400, 1080, 400, Left: 100) })
        {
            var w = LoadPhone(screen: screen).W;
            var f = w.Figure;
            Assert.That(f.W, Is.GreaterThanOrEqualTo((int)(f.H * 0.55)), $"{screen}: {f}");
            Assert.That(f.H, Is.GreaterThan(f.W), $"{screen}: {f}");
            Assert.That(w.Details.Box.W, Is.GreaterThanOrEqualTo(w.M.S(840) - 1), $"{screen}: {w.Details.Box}");
        }
    }

    /// <summary>The character's half gives the two scores' names as keys, whose texts have the desktop's colour in them.</summary>
    [Test, GameData]
    public void TheScoresOfThePhonesCharacterPageHaveTheirNamesInWords()
    {
        Packs();
        var p = LoadPhone();
        p.W.Translate = k => k.StartsWith("$s_myInfo_label_") ? "<font color=\"#ffcc00\">" + k["$s_myInfo_label_".Length..] + "</font>" : k.Replace("$s_", "");
        ICharacterWindow half = p.W.Worn;
        half.SetScore(true, "10", "$s_myInfo_label_attackScore", null);
        half.SetScore(false, "20", "$s_myInfo_label_defenseScore", null);
        p.Tap(p.W.Middle, "character");
        p.W.Settle();
        var texts = p.W.Details.List.Parts.SelectMany(q => q.Texts).Select(t => t.Text).ToList();
        Assert.That(texts, Does.Contain("attackScore").And.Contain("defenseScore"));
        Assert.That(texts.Where(t => t.Contains("$s_") || t.Contains('<')), Is.Empty);
    }

    [Test, GameData]
    public void EveryCategoryOfThePhonesBagHasAPictureThatIsLoadedBeforeItOpens()
    {
        Packs();
        var p = LoadPhone();
        var parts = p.W.Kinds.List.Parts.Where(q => q.Tap != null).ToList();
        Assert.That(parts, Is.Not.Empty);
        Assert.That(parts.Where(q => q.Icons.Count == 0).Select(q => q.Label), Is.Empty);
        Assert.That(parts.SelectMany(q => q.Icons).Select(i => i.Name).Except(PhoneBagWindow.Pictures), Is.Empty);
    }

    /// <summary>A place for a kind of badge the game's version does not have shows the lock, as on the desktop, not its kind.</summary>
    [Test, GameData]
    public void AClosedPlaceForABadgeShowsTheLockOnThePhone()
    {
        Packs();
        var p = LoadPhone();
        var worn = p.W.Worn;
        worn.SelectTab(worn.Tabs.ToList().FindIndex(t => t.Badges));
        worn.SlotMembers = (_, _) => false;
        p.W.MarkAll(); p.W.Settle();
        var (place, kind) = worn.Slots[^1];
        string Picture() => p.W.Middle.Find("worn " + place).Icons.Single().Name;
        Assert.That(Picture(), Is.EqualTo(PhoneBagWindow.KindPicture(kind)));
        worn.SlotMembers = (b, members) => { members.Add(("lock", b == place)); return true; };
        p.W.MarkAll(); p.W.Settle();
        Assert.That(Picture(), Is.EqualTo(PhoneBagWindow.ClosedPicture));
        Assert.That(PhoneBagWindow.Pictures, Does.Contain(PhoneBagWindow.ClosedPicture));
        Assert.That(p.W.Middle.Find("worn " + worn.Slots[0].Binding).Icons.Single().Name, Is.EqualTo(PhoneBagWindow.KindPicture(worn.Slots[0].Kind)));
    }

    /// <summary>The phone's bag is made for a finger: a finger is the mouse on it, never led to the nearest part.</summary>
    [Test, GameData]
    public void AFingerIsTheMouseOnThePhonesBag()
    {
        Packs();
        var p = LoadPhone();
        var (x, y) = p.Middle(p.W.Grid, "slot 0");
        Assert.That(p.N.Look(x, y).Spot, Is.EqualTo(FingerSpot.Raw));
        Assert.That(p.N.Look(x, y).Hit, Is.EqualTo(FingerHit.None));
    }

    /// <summary>The window is laid out again when the screen changes, as when the device is turned: everything stays where it was.</summary>
    [TestCase("", true), TestCase("", false), TestCase("ab", true), TestCase("ab", false), GameData]
    public void ThePhonesBagLaidOutAgainKeepsItsPlace(string text, bool typing)
    {
        Packs();
        var (p, next) = (LoadPhone(), LoadPhone(screen: PhonePartsTests.Phone with { Left = 300 }));
        p.Tap(p.W.Kinds, p.W.Kinds.List.Parts[1].Name);
        p.Tap(p.W.Kinds, p.W.Kinds.List.Parts[0].Name);
        p.W.ChooseSlot(0);
        p.W.Grid.List.Scroll.Jump(p.W.Grid.List.Scroll.Max);
        p.W.SearchFocus(true);
        if (text.Length > 0) p.N.Player.TypeText(text);
        if (!typing) p.W.SearchFocus(false);
        Assert.That(p.W.ChosenSlot, Is.Zero, "a place with an item");
        next.W.State = p.W.State;
        next.W.Settle();
        Assert.That((next.W.Tab, next.W.ChosenSlot), Is.EqualTo((p.W.Tab, 0)));
        Assert.That(next.W.Grid.List.Scroll.Offset, Is.EqualTo(next.W.Grid.List.Scroll.Max), "at the end of the list");
        Assert.That((next.W.State.Search, next.N.Player.Focus == next.N.Search), Is.EqualTo((text, typing)));
        if (!typing) return;
        next.N.Player.TypeText("c");
        Assert.That(next.W.State.Search, Is.EqualTo(text + "c"), "the next letter goes behind the text");
    }

    /// <summary>The press goes through the player here: it takes the focus from the field before the window hears of it.</summary>
    [TestCase(true), TestCase(false), GameData]
    public void ATapOnANameTheSearchFoundGoesToItsItem(bool onName)
    {
        Packs();
        var p = LoadPhone();
        p.W.SearchFocus(true);
        // a letter some name in the bag has: the Chinese names have no "a"
        string letter = DataSets.Name == "cms2" ? p.C.Model.Tables.ItemName(11400001).First(char.IsLetter).ToString() : "a";
        p.N.Player.TypeText(letter);
        p.W.Settle();
        Assert.That(p.W.PopupName, Is.EqualTo("found"));
        string name = p.W.Popup.List.Parts[0].Texts[0].Text;
        // beside the names is a tap that closes them
        var (x, y) = onName ? p.Middle(p.W.Popup, "found 0") : (p.W.Popup.Box.X / 2.0, p.W.Popup.Box.Y + 5.0);
        // the stage is smaller than the phone: its corner of the window would end before the names
        double scale = Math.Max(PhonePartsTests.Phone.Width / p.N.Player.StageW, PhonePartsTests.Phone.Height / p.N.Player.StageH);
        p.N.Place(0, 0, scale);
        (double sx, double sy) = ((AsDisplayObject)p.N.Entity).LocalToGlobal(x / scale, y / scale);
        p.Now += 1;
        p.N.Player.MouseMove(sx, sy);
        p.N.Player.MouseButton(true);
        p.N.Player.MouseButton(false);
        Assert.That(p.W.PopupName, Is.Null, $"the search is \"{p.W.State.Search}\"");
        Assert.That((p.W.State.Search, p.N.Player.Focus == p.N.Search), Is.EqualTo((onName ? name : letter, false)));
    }

    [Test, GameData]
    public void ThePhonesBagLaidOutAgainKeepsItsTabAndPage()
    {
        Packs();
        var (p, next) = (LoadPhone(), LoadPhone());
        p.Tap(p.W.Kinds, p.W.Kinds.List.Parts[2].Name);
        p.Tap(p.W.Middle, "character");
        next.W.State = p.W.State;
        Assert.That((next.W.Tab, next.W.ShowsCharacter), Is.EqualTo((2, true)));
        var place = p.Info;
        p.Tap(p.W.Middle, p.W.Middle.Parts.First(q => q.Tap != null && q.Binding is { } b && place.ItemIn(b) != 0).Name);
        next.W.State = p.W.State;
        Assert.That(next.W.ChosenWorn, Is.EqualTo(p.W.ChosenWorn).And.Not.Null);
    }

    /// <summary>A bag that opens on a category far down its list shows that category, as one that was chosen there does.</summary>
    [Test, GameData]
    public void ThePhonesBagOpensWithItsCategoryInView([Values] bool first)
    {
        Packs();
        var p = LoadPhone();
        int last = p.W.Tabs.Count - 1;
        if (first)
        {
            // the bag's first open: the category is chosen before anything was laid out
            var fresh = new PhoneBagWindow(new PhoneKit(new PhoneMetrics(PhonePartsTests.Phone, PhoneBagWindow.LayoutWidth, 1), new PhonePartsTests.Letters()), p.C, new PhoneWorn());
            ((IBagWindow)fresh).SetTabs(p.W.Tabs);
            ((IBagWindow)fresh).Start(last, false);
            Shows(fresh);
        }
        else
        {
            ((IBagWindow)p.W).SelectTab(last);
            Shows(p.W);
        }

        void Shows(PhoneBagWindow w)
        {
            w.Settle();
            var (l, cell) = (w.Kinds.List, w.Kinds.List.Parts[last]);
            Assert.That(cell.Box.Bottom, Is.GreaterThan(l.View.H), "the last category lies below the first page");
            Assert.That((cell.Box.Y >= l.Scroll.Offset, cell.Box.Bottom <= l.Scroll.Offset + l.View.H), Is.EqualTo((true, true)));
        }
    }

    /// <summary>The field covers its place in the title bar at any scale of the stage; the window's text size has the player's one in it.</summary>
    [TestCase(0.75), TestCase(1.0), TestCase(1.5), GameData]
    public void ThePhoneBagsSearchFieldFillsItsPlace(double scale)
    {
        Packs();
        var p = LoadPhone(text: 1.5);
        p.N.Place(30, 0, scale);
        var (f, box) = (p.N.Search, p.W.SearchTextBox);
        Assert.That((f.x + 2 / scale) * scale + 30, Is.EqualTo(box.X).Within(3), "where the text begins");
        Assert.That(f.width * scale, Is.EqualTo(box.W).Within(0.1), "as wide as its place");
        Assert.That((f.y + f.height / 2) * scale, Is.EqualTo(box.Y + box.H / 2.0).Within(p.W.SearchTextSize * 0.2), "about halfway down");
        Assert.That(f.height * scale, Is.GreaterThan(p.W.SearchTextSize * 1.2), "as high as a line");
        Assert.That(f.HasChosenSize, Is.True);
    }
}
