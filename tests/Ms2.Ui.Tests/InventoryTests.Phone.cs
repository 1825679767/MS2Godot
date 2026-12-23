using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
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

    static Phone LoadPhone(ItemBook book = null, UiModel model = null, double text = 1, Action<InventoryController> setup = null, PhoneScreen? screen = null)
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
        p.N.Player.Translate = k => k.TrimStart('$');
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
        var before = At();
        dialog.PlaceBesideOpenedInventory();
        dialog.PlaceBesideInventory();
        Assert.That(At(), Is.EqualTo(before));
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
}
