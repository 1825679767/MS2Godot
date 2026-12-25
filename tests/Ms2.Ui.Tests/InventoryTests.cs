using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The inventory (uiinventorydialog) run by its own ActionScript with UIInventoryDialog's C++ side (needs MS2_DATA).</summary>
[NonParallelizable]   // sets process-wide hooks the product reads
[DataFixture]
public partial class InventoryTests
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

    static UiModel NewModel() => new(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };

    /// <summary>A bag in the parsed item packet's shape (ItemInventory mode 8, LoadTab): tab = id / 10000000 here, 48 base slots.</summary>
    static ItemBook Book()
    {
        var b = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        b.Apply(new ItemMessage.LoadTab(0, new[] { new EquipItem { Id = 1, Uid = 1, InventorySlot = 0, Amount = 1 }, new EquipItem { Id = 2, Uid = 2, InventorySlot = 5, Amount = 1 } }));
        b.Apply(new ItemMessage.LoadTab(3, new[] { new EquipItem { Id = 30000001, Uid = 3, InventorySlot = 0, Amount = 7 } }));
        b.Apply(new ItemMessage.ExpandCount(3, 6));
        return b;
    }

    static (UiHost, InventoryController, ItemBook) Load(UiModel model = null, ItemBook book = null)
    {
        model ??= NewModel();
        model.Player.Mesos = 1234567;
        book ??= Book();
        var c = new InventoryController { View = new InventoryView(book) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) { p.Tick(); c.Process(); }
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c, book);
    }

    [Test]
    [GameData]
    public void ShowTabSelectsTheTabsButtonAsAClickDoes()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c, _) = Load(model);
        var (name, tab) = c.Tabs.First(t => t.Name == "material");
        Assert.That(c.ShowTab(tab), Is.True, "the view shows the material tab");
        Assert.That(c.View.Tab, Is.EqualTo(tab));
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_tab"), "selectedIndex")), Is.EqualTo(c.Tabs.ToList().IndexOf((name, tab))), "the bar's button");
        Assert.That(c.ShowTab(999), Is.False, "no such tab");
    }

    [Test]
    [GameData]
    public void SlotsAreBuiltOnTheItemSlotPath()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c, book) = Load(model);
        int material = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Name == "material").i;
        h.Set(h.Child("m_tab"), "selectedIndex", material);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var data = model.Tables.Items.Get(30000001);
        Assert.That(data, Is.Not.Null, "item 30000001 in itemdata");
        var slot = c.GetBinding("InventoryDialog.0");
        Assert.That(slot, Is.Not.Null);
        Assert.That(Rt.ToNumber(h.Get(slot, "itemID")), Is.EqualTo(30000001));
        Assert.That(Rt.ToNumber(h.Get(slot, "index")), Is.EqualTo(0));
        Assert.That(Rt.ToNumber(h.Get(slot, "level")), Is.EqualTo(data.LevelLimit));
        Assert.That(Rt.ToString(h.Get(slot, "itemCount")), Is.EqualTo(data.IsStackable ? "7" : ""));
        Assert.That(Rt.ToBoolean(h.Get(slot, "updateIconSearchOn")), Is.False);
        Assert.That(Rt.IsNullish(h.Get(slot, "itemNew")), Is.True);
        Assert.That(c.GetBinding("InventoryDialog.1"), Is.Null, "an empty cell");
        // the new mark (ItemInventory mode 7 sets IsNew)
        book.Get(3).IsNew = true;
        Assert.That(Rt.ToNumber(h.Get(c.GetBinding("InventoryDialog.0"), "itemNew")), Is.EqualTo(1));
        model.HasLocalPlayer = false;
        Assert.That(c.GetBinding("InventoryDialog.0"), Is.Null, "no local player: vfunc_8 returns 0");
    }

    /// <summary>The slot list: the KMS movie's m_itemBagEx (a TileList), the GMS2 movie's m_itemBag (an ItemBag).</summary>
    static object SlotList(UiHost h) => h.Child("m_itemBagEx") ?? h.Child("m_itemBag");

    static List<object> Items(UiHost h, object dp) =>
        Enumerable.Range(0, (int)Rt.ToNumber(h.Get(dp, "length"))).Select(i => h.Invoke(dp, "requestItemAt", i)).ToList();

    [Test]
    [GameData]
    public void TabsAreTheClientsTabList()
    {
        Packs();
        var (h, c, _) = Load();
        var tabs = Items(h, h.Get(h.Child("m_tab"), "dataProvider"));
        var labels = tabs.Select(t => Rt.ToString(h.Get(t, "label"))).ToList();
        TestContext.WriteLine(string.Join(", ", labels));
        Assert.That(labels.First(), Is.EqualTo("$s_inventory_tab_equip"));
        Assert.That(labels.Last(), Is.EqualTo("$s_inventory_tab_misc"));
        Assert.That(tabs.Select(t => (int)Rt.ToNumber(h.Get(t, "tabIndex"))), Is.EqualTo(c.Tabs.Select(t => t.Tab)));
        Assert.That(Rt.ToString(h.Get(h.Get(tabs[0], "tooltipData"), "id")), Is.EqualTo("$s_tooltip_inven_equip"));
        Assert.That(Rt.ToNumber(h.Get(h.Child("m_tab"), "selectedIndex")), Is.EqualTo(0), "initData selects tab 0's button");
    }

    [Test]
    [GameData]
    public void ShownTabHasItsSlotsLabelAndMesos()
    {
        Packs();
        var (h, c, _) = Load();
        var names = Items(h, h.Get(SlotList(h), "dataProvider")).Select(Rt.ToString).ToList();
        Assert.That(names.Count, Is.EqualTo(48));
        Assert.That(names[0], Is.EqualTo("InventoryDialog.0"));
        Assert.That(Rt.ToString(h.Get(h.Child("m_expand"), "text")), Is.EqualTo("2/48"));
        Assert.That(Rt.ToString(h.Get(h.Child("m_meso"), "text")), Is.EqualTo("1,234,567"));
    }

    [Test]
    [GameData]
    public void ClickingATabShowsThatTabAndSendsNothing()
    {
        Packs();
        var (h, c, _) = Load();
        int sent = 0; c.View.RequestSort = (_, _) => sent++;
        int material = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Name == "material").i;
        h.Set(h.Child("m_tab"), "selectedIndex", material);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(c.View.Tab, Is.EqualTo(3));
        Assert.That(Rt.ToString(h.Get(h.Child("m_expand"), "text")), Is.EqualTo("1/54"));
        Assert.That((int)Rt.ToNumber(h.Get(h.Get(SlotList(h), "dataProvider"), "length")), Is.EqualTo(54));
        Assert.That(sent, Is.Zero);
    }

    [Test]
    [GameData]
    public void OpenLockOrBreakDialogSwitchesTheOtherButtonOff()
    {
        // UpdateButtonState (@0x141999f60): lock open: m_1a4 3, break off; break open: 1, lock off; donation open: 2, lock off
        Packs();
        var (h, c, _) = Load();
        bool Enabled(string n) => Rt.ToBoolean(h.Get(h.Child(n), "enabled"));
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((0, true, true)));
        bool lockOpen = true;
        c.LockDialogOpen = () => lockOpen;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((3, false, true)));
        lockOpen = false;
        c.BreakDialogOpen = () => true;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((1, true, false)));
        c.BreakDialogOpen = () => false;
        c.DonationDialogOpen = () => true;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((2, true, false)));
        c.DonationDialogOpen = () => false;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((0, true, true)));
    }

    [Test]
    [GameData]
    public void AnOpenExtractionScrollDialogSwitchesBreakAndLockOff()
    {
        // UpdateButtonState (@0x141999f60, uiinventorydialog.cpp:1150-1151, 1170-1181): the item extraction scroll dialog (0x4f49)
        // open: m_1a4 4, the pet extraction scroll dialog (0x4f4a) open: 5; either turns bItemBreak and bItemLock off
        Packs();
        var (h, c, _) = Load();
        bool Enabled(string n) => Rt.ToBoolean(h.Get(h.Child(n), "enabled"));
        int open = 0;
        c.IsDialogOpen = id => id == open;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((0, true, true)));
        open = ItemExtractionScrollDialogController.UiId;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((4, false, false)), "item extraction open");
        open = PetExtractionScrollDialogController.UiId;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((5, false, false)), "pet extraction open");
        c.LockDialogOpen = () => true;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((5, false, false)), "the pet extraction is read last");
        open = 0; c.LockDialogOpen = () => false;
        c.UpdateButtonState();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak"), Enabled("m_itemLock")), Is.EqualTo((0, true, true)), "closed again");
    }

    [Test]
    [GameData]
    public void AutoLootButtonIsEnabledOnTheFirstOpenFromTheLevel()
    {
        // UpdateButtonState (@0x141999f60) pushes bAutoPickup = level >= 1 whatever dialogs this HUD has made so far: the client
        // registers the lock, break and extraction dialogs at start (CUIService::CreateAllDialogs), so its early return never
        // fires. Before: a first open with no lock or break controller left the movie's default, m_itemOption (the auto-loot
        // button the tutorial's guide asks for) disabled.
        Packs();
        bool Enabled(UiHost h, string n) => Rt.ToBoolean(h.Get(h.Child(n), "enabled"));
        var model = NewModel();
        model.Player.Level = 1;
        var (h, c, _) = Load(model);
        Assert.That(Enabled(h, "m_itemOption"), Is.True, "level 1: the auto-loot button works on the first open");
        Assert.That(Enabled(h, "m_itemBreak") && Enabled(h, "m_itemLock") && Enabled(h, "m_unlimitedEnchant"), Is.True);
        model.Player.Level = 0;
        c.UpdateButtonState();
        Assert.That(Enabled(h, "m_itemOption"), Is.False, "level 0: bAutoPickup 0");
        model.Player.Level = 1;
        c.UpdateButtonState();
        Assert.That(Enabled(h, "m_itemOption"), Is.True);
    }

    [GameData]
    [Test]
    public void GuideArrowTargetsResolveToTheirOwnSideButtons()
    {
        // the guide's InventoryDialog targets (GetElementPathPosition @0x14195f870: the movie root's place + the child's place + half the
        // child's width): every side button resolves to its own shown control, and the auto-loot step's child (m_itemOption) lands on
        // that button's place, not on the one below it (m_unlimitedEnchant)
        Packs();
        var model = NewModel();
        model.Player.Level = 1;
        var (h, c, _) = Load(model);
        var root = Ms2.Ui.Guide.GuideControllerDialog.Of(c).Root;
        Assert.That(root, Is.Not.Null);
        var (rx, ry, _) = root.Position;
        var shown = new Dictionary<string, (double X, double Y)>();
        foreach (var name in new[] { "m_itemEnchant", "m_itemRemakeOption", "m_itemSocketAndGem", "m_itemMerge", "m_itemBreak", "m_itemLock",
                                     "m_openBank", "m_itemEnchantTransform", "m_slotExpand", "m_range", "m_itemOption", "m_unlimitedEnchant" })
        {
            var node = root.Child(name);
            Assert.That(node, Is.Not.Null, name + " is a child the guide can name");
            if (!node.Visible) continue;
            var (x, y, _) = node.Position;
            double wx = rx + x + node.WidthCeil / 2, wy = ry + y;
            shown[name] = (wx, wy);
            Assert.That(h.Get(h.Child(name), "y"), Is.EqualTo((object)y).Within(0.01), name + " is the node the movie holds");
        }
        Assert.That(shown.ContainsKey("m_itemOption"), "the auto-loot button is shown at level 1");
        Assert.That(shown.ContainsKey("m_unlimitedEnchant"), "the limit break button is shown");
        Assert.That(shown["m_unlimitedEnchant"].Y - shown["m_itemOption"].Y, Is.GreaterThan(30), "the next row is its own control");
        Assert.That(shown.Values.Select(v => (v.X, v.Y)).Distinct().Count(), Is.EqualTo(shown.Count), "no two buttons share a target");
    }

    [GameData]
    [Test]
    public void AutoLootButtonOpensTheAutoLootSettingsWhenClicked()
    {
        // a real click on the enabled button reaches onClickItemOption (uiinventorydialog.cpp:858-866): UIItemGetOptionDialog, mode 1
        Packs();
        var model = NewModel();
        model.Player.Level = 1;
        var (h, c, _) = Load(model);
        var opened = new List<(int Id, int Mode)>();
        c.OpenDialogMode += (id, mode) => opened.Add((id, mode));
        var button = h.Child("m_itemOption");
        var pt = h.Invoke(button, "localToGlobal", h.RT.Construct(h.RT.GetClass("flash.geom.Point"),
            new object[] { Rt.ToNumber(h.Get(button, "width")) / 2, Rt.ToNumber(h.Get(button, "height")) / 2 }));
        int x = (int)Rt.ToNumber(h.Get(pt, "x")), y = (int)Rt.ToNumber(h.Get(pt, "y"));
        h.Player.MouseMove(x, y); h.Player.Click(x, y);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(opened, Is.EqualTo(new[] { (ItemGetOptionDialogController.UiId, 1) }));
    }

    [Test]
    [GameData]
    public void ItemDialogChangedPushesTheButtonsAndFlagsOnlyWhileOpen()
    {
        // the lock / break dialogs' load and unload (uiinventorydialog.cpp:2340-2362): UpdateButtonState then FUN_141999e00
        Packs();
        var (h, c, _) = Load();
        bool Enabled(string n) => Rt.ToBoolean(h.Get(h.Child(n), "enabled"));
        c.LockDialogOpen = () => true;
        c.ItemDialogChanged();
        Assert.That((c.ButtonMode, Enabled("m_itemBreak")), Is.EqualTo((3, false)));
        c.LockDialogOpen = () => false;
        c.Close();
        for (int i = 0; i < 300 && !c.IsClosed; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(c.IsClosed, Is.True);
        c.ItemDialogChanged();
        Assert.That(c.ButtonMode, Is.EqualTo(3), "closed: neither the state nor the mode is touched");
    }

    [Test]
    [GameData]
    public void AddFlagsMakesTheNewMarksExpandLabelAndTabRebuildPendingAgain()
    {
        Packs();
        var (_, c, _) = Load();
        Assert.That(c.View.Pending, Is.Zero);
        c.AddFlags();
        Assert.That(c.View.Pending, Is.EqualTo(7));
    }

    [Test]
    [GameData]
    public void ItemMergeButtonRefusesThenTakesTheTalkRoute()
    {
        Packs();
        var (h, c, _) = Load();
        var notices = new List<string>(); var toggled = new List<int>(); var raised = new List<string>();
        c.NoticeText += notices.Add; c.ToggleDialog += toggled.Add; c.Button += raised.Add;
        bool shut = true, refused = true;
        c.MergeShutdown = () => shut; c.TalkRefused = () => refused;
        Assert.That(c.OnCallback("onClickItemMerge", Array.Empty<object>()), Is.True);
        Assert.That((notices.Count, toggled.Count), Is.EqualTo((1, 0)), "shutdown wins");
        shut = false;
        c.OnCallback("onClickItemMerge", Array.Empty<object>());
        Assert.That((notices.Count, toggled.Count), Is.EqualTo((2, 0)), "battle state refuses");
        Assert.That(notices[1], Is.Not.EqualTo(notices[0]));
        Assert.That(raised, Is.Empty, "a refused click begins no talk");
        refused = false;
        c.OnCallback("onClickItemMerge", Array.Empty<object>());
        // uiinventorydialog.cpp:936-941: the merge smith's talk without the npc, then FUN_141b1eb90("ItemMergeOptionDialog");
        // no ToggleDialog of 0x4e68
        Assert.That(raised, Is.EqualTo(new[] { "onClickItemMerge" }));
        Assert.That(toggled, Is.Empty);
        Assert.That(notices.Count, Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void RevertDialogHeadAnswers17ForTheClickAndAcceptedHintsElseFallsThrough()
    {
        Packs();
        var model = NewModel();
        var (_, c, _) = Load(model);
        var data = new[] { 11300001, 12000001, 11100001, 11200001 }.Select(i => model.Tables.Items.Get(i)).FirstOrDefault(d => d != null && d.Type == 1);
        if (data == null) Assert.Ignore("no known equipment item");
        var item = Item.Create(model.Tables.Items, data.Id, 3);
        c.DialogHead = () => ItemMergeRevertDialogController.UiId;
        int check = ItemMergeRevertDialogController.CheckRank;
        c.RevertCheck = _ => check;
        Assert.That(c.UseMode(item, false), Is.EqualTo(17), "the click");
        Assert.That(c.UseMode(item, true), Is.EqualTo(6), "refused hint: the normal chain (equipment)");
        check = ItemMergeRevertDialogController.CheckOk;
        Assert.That(c.UseMode(item, true), Is.EqualTo(17), "accepted hint");
    }

    [Test]
    [GameData]
    public void SortIsTheClientsAndTheOtherRequestsAreOnlyRaised()
    {
        Packs();
        var (h, c, book) = Load();
        var raised = new List<string>(); var sent = new List<(int, bool)>(); var toggled = new List<int>();
        c.Button += raised.Add; c.ToggleDialog += toggled.Add; c.View.RequestSort = (t, s) => sent.Add((t, s));
        Assert.That(c.OnCallback("OnClickSort", Array.Empty<object>()), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (0, false) }), "no expired item: sent at once");
        Assert.That(c.OnCallback("onClickSlotExpand", new object[] { "Equip" }), Is.True);
        Assert.That(c.OnCallback("onClickItemBreak", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("onClickItemRemakeOption", Array.Empty<object>()), Is.False, "the client returns 0");
        Assert.That(c.OnCallback("onClickOpenBank", Array.Empty<object>()), Is.False, "the client returns 0");
        Assert.That(c.OnCallback("onClickMesoDrop", Array.Empty<object>()), Is.False, "no branch in the client: 0");
        Assert.That(c.OnCallback("OnSelected", new object[] { "Elixir" }), Is.False, "no branch in the client: 0");
        // onClickItemRemakeOption (:945): MyPC::FUN_141528970 begins its talk and opens the Change Attributes window through the
        // talk route (raised, no ToggleDialog of 0x4eeb), the callback still answers 0
        Assert.That(raised, Is.EqualTo(new[] { "onClickItemRemakeOption" }), "the expand and the bank are the dialog's own; the two unhandled ones raise nothing");
        Assert.That(toggled, Is.EqualTo(new[] { 0x4e8d }));
        // onClickItemOption (:858-866): the auto-loot dialog 0x4e6c, SetMode(1) then OpenDialog
        var opened = new List<(int, int)>(); c.OpenDialogMode += (id, mode) => opened.Add((id, mode));
        Assert.That(c.OnCallback("onClickItemOption", Array.Empty<object>()), Is.True);
        Assert.That((opened.Single(), raised.Count), Is.EqualTo(((0x4e6c, 1), 1)), "opened in mode 1, nothing more raised");

        // an expired item: box 0x2a1, the answer sends (0 = stack)
        MessageBoxData shown = null;
        c.ShowBox = b => shown = b;
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 3, Uid = 9, InventorySlot = 7, Amount = 1, ExpiryTime = 1 }));
        c.View.ServerTime = () => 100;
        sent.Clear();
        var before = MessageBoxData.CommonByKey;
        MessageBoxData.CommonByKey = k => k == InventoryController.ExpiredItemsKey ? "remove expired?" : "";
        try
        {
            Assert.That(c.View.ClickSort(), Is.EqualTo(InventoryView.SortClick.Confirm));
            Assert.That(c.OnCallback("OnClickSort", Array.Empty<object>()), Is.True);
        }
        finally { MessageBoxData.CommonByKey = before; }
        Assert.That(sent, Is.Empty);
        Assert.That(shown?.Msg, Is.EqualTo("remove expired?"));
        Assert.That(shown.Type, Is.EqualTo(1)); Assert.That(shown.Modaless, Is.True); Assert.That(shown.EnterAllowed, Is.False);
        shown.Callback(0, shown);
        Assert.That(sent, Is.EqualTo(new[] { (0, true) }));
    }

    [Test]
    [GameData]
    public void TheSortButtonIsOnAgainOneSecondAfterAClick()
    {
        // onClickRange: m_range off, OnClickSort, and a new Timer(1000) (repeat count 0) whose only listener is
        // TIMER_COMPLETE, which stops it and turns m_range back on. The client's Timer sends timerComplete after each timer
        // event (Timer::ExecuteEvent, sfr_as3_14.cpp:864: CurrentCount >= RepeatCount with no check for 0), so the button
        // is back after one second; without that it stayed off for good
        Packs();
        var (h, c, _) = Load();
        var sent = new List<(int, bool)>();
        c.View.RequestSort = (t, s) => sent.Add((t, s));
        var range = h.Child("m_range");
        bool Enabled() => Rt.ToBoolean(h.Get(range, "enabled"));
        Assert.That(Enabled(), Is.True);
        h.Invoke(range, "dispatchEvent", h.RT.Construct(h.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        c.Process();
        Assert.That((sent.Count, Enabled()), Is.EqualTo((1, false)), "sort sent, the button off");
        int second = (int)Math.Ceiling(h.Player.FrameRate);   // the ticks of one second on the frame clock
        for (int i = 0; i < second - 2; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(Enabled(), Is.False, "still off before the second is up");
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        foreach (var e in h.RT.Errors) TestContext.WriteLine("  error: " + e);
        Assert.That(Enabled(), Is.True, "on again after 1 s");
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    [Test]
    [GameData]
    public void AnOwnedItemKeepsItsRecordsLockAndEnchant()
    {
        var model = NewModel();
        var e = new EquipItem { Id = 15000001, Uid = 9, Rarity = 3, Amount = 1, LockState = 1, UnlockTime = 77 };
        e.Enchant.Level = 5; e.LimitBreak.Level = 2;
        var item = InventoryController.ToItem(e, model.Tables.Items);
        Assert.That((item.LockState, item.UnlockTime, item.EnchantLevel, item.UnlimitedEnchantLevel), Is.EqualTo((1, 77L, 5, 2)));
        Assert.That(item.Record, Is.SameAs(e));
    }

    [Test]
    [GameData]
    public void TheWornWeaponMaterialIsTheUsableRightHandItemsAttackMaterial()
    {
        var t = NewModel().Tables;
        EquipItem E(int id, long uid, EquipSlot slot) => new() { Id = id, Uid = uid, Slot = slot, Rarity = 1 };
        Assert.That(t.Items.Get(13000001).AttackMaterial, Is.EqualTo(6), "<material ui=\"6\" attack=\"6\"/>");
        Assert.That(t.Items.Get(14000001).AttackMaterial, Is.Zero, "no attack attribute");
        var worn = WornEquipment.Of(new PcInfo { Equips = new[] { E(13000001, 2, EquipSlot.RH), E(14000001, 3, EquipSlot.LH) } }, t.Items);
        Assert.That(worn.WeaponMaterial(_ => true), Is.EqualTo(6));
        Assert.That(worn.WeaponMaterial(_ => false), Is.Zero, "an unusable weapon");
        var leftOnly = WornEquipment.Of(new PcInfo { Equips = new[] { E(13000001, 3, EquipSlot.LH) } }, t.Items);
        Assert.That(leftOnly.WeaponMaterial(_ => true), Is.Zero, "only the RH slot");
    }

    [Test]
    [GameData]
    public void TheWornItemComparedIsTheClients()
    {
        var model = NewModel(); var t = model.Tables;
        EquipItem E(int id, long uid, EquipSlot slot) => new() { Id = id, Uid = uid, Slot = slot, Rarity = 1 };
        Item Hover(int id) => InventoryController.ToItem(E(id, 999, EquipSlot.Unknown), t.Items);
        var top = new PcInfo { Equips = new[] { E(11400001, 1, EquipSlot.CL), E(13000001, 2, EquipSlot.RH), E(14000001, 3, EquipSlot.LH) } };
        var worn = WornEquipment.Of(top, t.Items);
        Assert.That(worn.ForCompare(Hover(11400001), t.ItemModels, false)?.Uid, Is.EqualTo(1L), "the model's first group, CL");
        Assert.That(worn.ForCompare(Hover(11400021), t.ItemModels, false), Is.Null, "a skin item looks in layer 1");
        Assert.That(worn.ForCompare(Hover(15300001), t.ItemModels, false)?.Uid, Is.EqualTo(2L), "two-handed: RH first");
        Assert.That((worn.ForCompare(Hover(13100001), t.ItemModels, false)?.Uid, worn.ForCompare(Hover(13100001), t.ItemModels, true)?.Uid),
            Is.EqualTo((2L, 3L)), "subtype 0x1f: RH, LH with Shift");
        var leftOnly = WornEquipment.Of(new PcInfo { Equips = new[] { E(14000001, 3, EquipSlot.LH) } }, t.Items);
        Assert.That(leftOnly.ForCompare(Hover(15300001), t.ItemModels, false)?.Uid, Is.EqualTo(3L), "two-handed: then LH");
        Assert.That((worn.Wears(3), worn.Wears(999)), Is.EqualTo((true, false)));
        Assert.That(WornEquipment.Of(new PcInfo(), t.Items), Is.Null, "no equipment lists");
    }

    [Test]
    [GameData]
    public void TheWornAbilitiesSumTheOptionsAndTheLimitBreak()
    {
        var model = NewModel(); var t = model.Tables;
        EquipItem E(int id, EquipSlot slot, int key, int value)
        {
            var e = new EquipItem { Id = id, Uid = id, Slot = slot, Rarity = 1 };
            e.Options.Special[0][key] = value;
            return e;
        }
        var robe = E(11400001, EquipSlot.CL, 0x5b, 3);
        robe.Options.Special[2][0x5b] = 2;
        robe.Options.Special[1][0xcf] = 50;                                  // not below 0xcf
        robe.LimitBreak.Special[0xca] = 7;
        var record = new PcInfo { Level = 100, Equips = new[] { robe, E(14000001, EquipSlot.LH, 0x10, 1), E(15300001, EquipSlot.LH, 0x20, 9) } };
        Assert.That(WornEquipment.Abilities(record, t.Items, t.ItemModels, _ => true),
            Is.EqualTo(new Dictionary<int, int> { [0x5b] = 5, [0xca] = 7, [0x10] = 1 }), "five groups plus the limit break; a two-handed LH item adds nothing");
        Assert.That(WornEquipment.Abilities(record, t.Items, t.ItemModels, it => it.Uid != 11400001),
            Is.EqualTo(new Dictionary<int, int> { [0x10] = 1 }), "an item the wearer cannot use adds nothing");
        Assert.That(WornEquipment.Abilities(record, t.Items, t.ItemModels, _ => true, pvpField: true),
            Is.EqualTo(new Dictionary<int, int> { [0x5b] = 5, [0x10] = 1 }), "in a PvP field the limit break's special option is left out (FUN_14062ff70)");
        record.Level = 0;
        Assert.That(WornEquipment.Abilities(record, t.Items, t.ItemModels, _ => true), Is.Empty, "under the level limit");
        Assert.That(WornEquipment.Abilities(new PcInfo(), t.Items, t.ItemModels, _ => true), Is.Null);
    }

    [Test]
    [GameData]
    public void ASummonedPetAddsItsOptionsAndTheLevelScaledBaseToTheWornAbilities()
    {
        var model = NewModel(); var t = model.Tables;
        var packs = Packs();
        // a real pet item whose pet row has a constant option factor
        ItemData pet = null; PetData row = null;
        foreach (var d in ItemSweep.All(packs, t.Items))
        {
            if (d.PetId == 0 || t.Pets.Find((uint)d.PetId) is not { } r || r.ConstantOptionFactor < 0.01f) continue;
            pet = d; row = r; break;
        }
        Assert.That(pet, Is.Not.Null, "the data has a pet item whose row has a constant option factor");
        EquipItem Item(int level)
        {
            var e = new EquipItem { Id = pet.Id, Uid = 77, Slot = EquipSlot.Unknown, Rarity = 1, PetLevel = level };
            e.Options.Special[0][0x5b] = 100;
            e.Options.Special[2][0x5b] = 2;
            e.Options.Special[1][0xcf] = 50;                                  // not below 0xcf
            e.LimitBreak.Special[0xca] = 7;
            return e;
        }
        var record = new PcInfo { Level = 100, Equips = new List<EquipItem>() };
        Dictionary<int, int> Sum(EquipItem item, int objectId, bool pvp = false) =>
            WornEquipment.Abilities(record, t.Items, t.ItemModels, _ => true, pvpField: pvp, pet: WornEquipment.PetTerm.Of(item, objectId, t.Items, t.Pets));
        int scaled = (int)(100 * (double)row.ConstantOptionFactor + 1e-06);
        Assert.That(scaled, Is.GreaterThan(0));

        Assert.That(Sum(Item(5), 9), Is.EqualTo(new Dictionary<int, int> { [0x5b] = 102 + scaled * 4, [0xca] = 7 }),
            "the five groups and the limit break, plus the first group's base scaled per level above 1");
        Assert.That(Sum(Item(1), 9), Is.EqualTo(new Dictionary<int, int> { [0x5b] = 102, [0xca] = 7 }), "level 1 scales nothing");
        Assert.That(Sum(Item(5), 9, pvp: true), Is.EqualTo(Sum(Item(5), 9)), "the pet term does not depend on the PvP field");
        Assert.That(Sum(Item(5), 0), Is.Empty, "no summoned field pet, no term");
        Assert.That(Sum(null, 9), Is.Empty, "no pet item, no term");
        var unknown = Item(5); unknown.Id = 11400001;
        Assert.That(Sum(unknown, 9), Is.Empty, "an item with no pet row gives no term");
    }

    [Test]
    [GameData]
    public void TheRightClickEquipSlotIsTheClients()
    {
        var model = NewModel(); var t = model.Tables;
        EquipItem E(int id, long uid, EquipSlot slot) => new() { Id = id, Uid = uid, Slot = slot, Rarity = 1 };
        Item Bag(int id) => InventoryController.ToItem(E(id, 999, EquipSlot.Unknown), t.Items);
        WornEquipment Worn(params EquipItem[] e) => WornEquipment.Of(new PcInfo { Equips = e }, t.Items);
        int Slot(WornEquipment w, int id, bool usable = true) => w.EquipSlotFor(Bag(id), t.ItemModels, _ => false, _ => usable);
        var both = Worn(E(13000001, 2, EquipSlot.RH), E(14000001, 3, EquipSlot.LH));
        var rightOnly = Worn(E(13000001, 2, EquipSlot.RH));
        var none = Worn();
        Assert.That(Slot(none, 15300001), Is.EqualTo(5), "two-handed: RH");
        Assert.That((Slot(both, 13100001), Slot(rightOnly, 13100001), Slot(none, 13100001)), Is.EqualTo((5, 4, 5)),
            "subtype 0x1f: both hands RH, only RH then LH, no RH then RH");
        Assert.That(Slot(rightOnly, 13100001, usable: false), Is.EqualTo(5), "an unusable worn item is no item");
        Assert.That(Slot(Worn(E(15300001, 2, EquipSlot.RH)), 13100001), Is.EqualTo(5), "a two-handed RH item");
        Assert.That(Slot(none, 13000001), Is.EqualTo(t.ItemModels.Get(t.Items.Get(13000001).ItemPreset).FirstSlotType), "another weapon: the model's first group");
        Assert.That(Slot(none, 11400001), Is.EqualTo(t.ItemModels.Get(t.Items.Get(11400001).ItemPreset).FirstSlotType), "no weapon: the model's first group");
        Assert.That(both.EquipSlotFor(Bag(13100001), t.ItemModels, f => f == 0xda, _ => true, it => it.Uid == 2 ? 10 : 5), Is.EqualTo(4),
            "feature 0xda: the higher-level RH item is kept, LH");
    }

    [Test]
    [GameData]
    public void TheHoverTooltipIsTheClients()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        model.Keys = new KeyTable(Packs(), "en"); model.Keys.LoadDefaultKeys();
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[] {
            new EquipItem { Id = 15300001, Uid = 11, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = 11400001, Uid = 12, InventorySlot = 1, Amount = 1, Rarity = 1 } }));
        book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20000028, Uid = 21, InventorySlot = 0, Amount = 10, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        var me = new PcInfo { CharacterId = 5, Name = "Solo", Equips = new[] { new EquipItem { Id = 13000001, Uid = 31, Slot = EquipSlot.RH, Rarity = 1 } } };
        c.Wearer = () => me;
        void Show(int tab) { h.Set(h.Child("m_tab"), "selectedIndex", c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == tab).i); for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); } }
        string Common(string key) => model.Tables.Common(key);

        // lv10_tooltip_consumable_red_herb.png: nothing worn to compare; the quick slot hint and the double-click line
        Show(2);
        var herb = c.GetSlotTooltip("InventoryDialog.0");
        Assert.That(herb["tooltip"], Is.EqualTo("export_common_tooltip_kindsItem"));
        Assert.That((herb["enablePuton"], herb["enableUseDbClick"]), Is.EqualTo((Common("s_msg_rclick_puton_qslot"), Common("s_msg_dclick_usable"))));
        var shown = TooltipTests.Draw(herb);
        TestContext.WriteLine("drawn: " + string.Join(" | ", shown));
        // a piece of each line as it is drawn: the Chinese files have no English texts, there the whole line without its tags
        string Piece(string key, string english) => DataSets.Name == "cms2" ? System.Text.RegularExpressions.Regex.Replace(Common(key), "<[^>]*>", "") : english;
        Assert.That(shown, Has.Some.Contains(Piece("s_msg_rclick_puton_qslot", "quick slots")));
        Assert.That(shown, Has.Some.Contains(Piece("s_msg_dclick_usable", "double-clicking")));

        // a two-handed weapon against the worn RH item: the compare tooltip, the worn one on the left
        Show(1);
        var pair = c.GetSlotTooltip("InventoryDialog.0");
        Assert.That(pair["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
        var lhs = (IDictionary<string, object>)pair["lhsTooltip"];
        var rhs = (IDictionary<string, object>)pair["rhsTooltip"];
        Assert.That((lhs["itemName"], rhs["itemName"]), Is.EqualTo((model.Tables.ItemName(13000001), model.Tables.ItemName(15300001))));
        Assert.That((lhs["itemEquip"], lhs["enablePuton"]), Is.EqualTo((Common("s_word_equiped"), "")));
        Assert.That(rhs["enablePuton"], Is.EqualTo(Common("s_msg_rclick_puton_equip")));
        Assert.That((lhs.ContainsKey("enablePreview"), rhs.ContainsKey("enablePreview")), Is.EqualTo((false, true)));
        Assert.That(pair.ContainsKey("enablePuton"), Is.False);
        shown = TooltipTests.Draw(pair);
        TestContext.WriteLine("drawn: " + string.Join(" | ", shown));
        Assert.That(shown, Has.Some.Contains(Piece("s_word_equiped", "Equipped")));

        // a CL item with nothing worn on CL: its own tooltip
        Assert.That(c.GetSlotTooltip("InventoryDialog.1")["tooltip"], Is.EqualTo("export_common_tooltip_kindsItem"));
        // the worn item itself: no tooltip (an empty object); not a bag slot: none
        me.Equips = new[] { new EquipItem { Id = 15300001, Uid = 11, Slot = EquipSlot.RH, Rarity = 1 } };
        Assert.That(c.GetSlotTooltip("InventoryDialog.0"), Is.Empty);
        Assert.That(c.GetSlotTooltip("InventoryDialog.999"), Is.Null);
        Assert.That(c.GetSlotTooltip("Other.0"), Is.Null);
    }

    [Test]
    [GameData]
    public void ADropOnAnotherSlotSendsTheMoveOnly()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c, book) = Load(model);
        int material = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == 3).i;
        h.Set(h.Child("m_tab"), "selectedIndex", material);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<(long, short)>(); c.View.RequestMove = (u, s) => sent.Add((u, s));
        var raised = new List<string>(); c.Button += raised.Add;
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "InventoryDialog.0", "InventoryDialog.4" });
        Assert.That(sent, Is.EqualTo(new[] { (3L, (short)4) }), "mode 3: the dragged item's uid and the target index");
        Assert.That(c.View.ItemAt(c.View.Tab, 0)?.Uid, Is.EqualTo(3L), "nothing moves until the server says so");
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "InventoryDialog.0", "InventoryDialog.0" });
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "InventoryDialog.0" });
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "QuickSlot.1", "InventoryDialog.4" });
        Assert.That(sent, Has.Count.EqualTo(1), "the same slot, one argument or a source that is no drag slot send nothing");
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "InventoryDialog.0", null });
        Assert.That((sent.Count, raised), Is.EqualTo((1, new List<string>())), "a drop off the bag over the UI: the item returns (the drop on the ground is SlotDropUnresolved's)");
    }

    [Test]
    [GameData]
    public void AShiftClickLinksTheSlotItem()
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[] { new EquipItem { Id = 11400001, Uid = 11, InventorySlot = 0, Amount = 1, Rarity = 3 } }));
        var (h, c, _) = Load(model, book);
        int gear = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == 1).i;
        h.Set(h.Child("m_tab"), "selectedIndex", gear);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var linked = new List<Item>(); c.LinkItem = linked.Add;
        var raised = new List<string>(); c.Button += raised.Add;
        // InvenSlot::vfunc_15: the slot's item (FindItemByUid) is linked; an empty cell links nothing
        Assert.That(c.OnCallback("notifySlotShiftClick", new object[] { "InventoryDialog.0" }), Is.True);
        Assert.That(linked.Select(i => (i.Uid, i.Data.Id)), Is.EqualTo(new[] { (11L, 11400001) }));
        c.OnCallback("notifySlotShiftClick", new object[] { "InventoryDialog.1" });
        Assert.That(linked.Count, Is.EqualTo(1));
        // no name: nothing; another slot's name is raised
        c.OnCallback("notifySlotShiftClick", new object[] { Undefined.Value });
        c.OnCallback("notifySlotShiftClick", new object[] { "EquipSlot.3" });
        Assert.That((linked.Count, raised), Is.EqualTo((1, new List<string> { "notifySlotShiftClick" })));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AnEmotionItemAsksFirstAndItsOkSendsTheLearn()
    {
        // InvenSlot::vfunc_13 (invenslot.cpp:873-884): an emotion item (type 24; GMS2 data subtype 14) passes FUN_14140dea0, then box 1 with
        // FormatStringId(0x85a, the skill's name), tag "learn_emotion" and the item uid; nothing is sent until its OK
        // (HandleLearnEmotionButton, uimessagebox.cpp:1451-1466), which runs Unk_Inventory::SendEmotion (inventory.cpp:1615)
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        var data = t.Items.Get(20200001);
        if (data?.IsEmotionItem != true) Assert.Inconclusive("this data has no emotion item 20200001");
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, new[]
        {
            new EquipItem { Id = 20200001, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = 20200001, Uid = 31, InventorySlot = 1, Amount = 1, Rarity = 1, ExpiryTime = 500 },
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        int tab = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == 2).i;
        h.Set(h.Child("m_tab"), "selectedIndex", tab);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var raised = new List<string>(); c.Button += raised.Add;
        var shown = new List<MessageBoxData>(); c.ShowBox = shown.Add;
        var sent = new List<Ms2.Net.Packets.EmoteLearnRequest>(); c.SendEmoteLearn = sent.Add;
        var equips = new List<long>(); c.View.RequestEquip = (u, _, _) => equips.Add(u);

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        var box = shown.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid), Is.EqualTo((1, InventoryController.LearnEmotionTag, 30L)));
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(0x85a), t.SkillName((uint)data.SkillId))));
        Assert.That(t.Common(0x85a), Is.Not.Empty);
        Assert.That((sent.Count, raised.Count, equips.Count), Is.EqualTo((0, 0, 0)), "the box first: nothing sent or raised");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That(shown.Last().Msg, Is.EqualTo(t.Common(InventoryController.ExpiredKey)), "FUN_14140dea0: the expired box, no learn box");

        // the box's OK through the message box layer's tag handler
        var boxes = new MessageBoxController();
        boxes.LearnEmotion = c.ConfirmLearnEmotion;
        boxes.data = box;
        Assert.That(boxes.HandlePlainTag(1, InventoryController.LearnEmotionTag), Is.True);
        Assert.That(sent, Is.Empty, "cancel sends nothing");
        Assert.That(boxes.HandlePlainTag(0, InventoryController.LearnEmotionTag), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new Ms2.Net.Packets.EmoteLearnRequest(30) }));

        // learned already: box 2136, nothing sent; an item the bag no longer has, or no local player: nothing
        c.Emotions = new Ms2.Ui.EmotionList();
        c.Emotions.Apply(new EmoteMessage.List(new[] { new EmoteEntry(data.SkillId, (ushort)data.SkillLevel, true, 0, 0, false) }), 0);
        c.ConfirmLearnEmotion(30);
        Assert.That(shown.Last().Msg, Is.EqualTo(t.Common(Ms2.Ui.EmotionList.AlreadyLearnedString)));
        int boxCount = shown.Count;
        c.ConfirmLearnEmotion(99);
        model.HasLocalPlayer = false;
        c.ConfirmLearnEmotion(30);
        Assert.That((sent.Count, shown.Count), Is.EqualTo((1, boxCount)));
    }

    [Test]
    [GameData]
    public void AGms2SkillBookItemIsCheckedAndItsOkSendsJobMode7()
    {
        // GMS2 InvenSlot::vfunc_13 @0x140ab83e5-0x140ab8820: the job system's check @0x14057d8b0, a box per result; the
        // "learn_skill" box's OK (HandleLearnSkillButton @0x1419fb7b0) sends JobSystemCli::RequestSkill's Job mode 7
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        var data = t.Items.Get(40000013);
        if (data?.IsGms2SkillBook != true) Assert.Inconclusive("this data has no GMS2 skill book item 40000013");
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(4, new[]
        {
            new EquipItem { Id = 40000013, Uid = 40, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = 40000013, Uid = 41, InventorySlot = 1, Amount = 1, Rarity = 1, ExpiryTime = 500 },
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        int tab = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == 4).i;
        h.Set(h.Child("m_tab"), "selectedIndex", tab);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        int job = data.JobLimit.FirstOrDefault(j => j > 1, 10), otherJob = Enumerable.Range(1, 20).Select(n => n * 10).First(j => !data.IsGms2JobAllowed(j) || data.JobLimit.Count == 0);
        var me = new PcInfo { Level = (ushort)Math.Max(1, data.LevelLimit), JobGroup = job, Equips = Array.Empty<EquipItem>() };
        c.Wearer = () => me;
        c.JobGroup = () => job;
        var learned = new HashSet<uint>(); c.SkillLearned = learned.Contains;
        var raised = new List<string>(); c.Button += raised.Add;
        var shown = new List<MessageBoxData>(); c.ShowBox = shown.Add;
        var sent = new List<JobSkillLearnRequest>(); c.SendSkillLearn = sent.Add;
        var emotes = new List<EmoteLearnRequest>(); c.SendEmoteLearn = emotes.Add;
        string Text(string key) => t.Common(key) ?? "";
        void Use(int slot) => c.OnCallback("notifySlotUse", new object[] { "InventoryDialog." + slot });

        Use(0);
        var box = shown.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid), Is.EqualTo((1, InventoryController.LearnSkillTag, 40L)));
        Assert.That(box.Msg, Is.EqualTo(Text("s_msg_skillbook_learn_messagebox")).And.Not.Empty);
        Assert.That((sent.Count, emotes.Count, raised.Count), Is.EqualTo((0, 0, 0)), "the box first: nothing sent or raised");

        // the other results: a type-0 box with the result's text, nothing sent
        Use(1);
        Assert.That((shown.Last().Type, shown.Last().Msg), Is.EqualTo((0, Text("s_msg_skillbook_error_expired"))));
        if (data.LevelLimit > 1)
        {
            me.Level = (ushort)(data.LevelLimit - 1);
            Use(0);
            Assert.That(shown.Last().Msg, Is.EqualTo(Text("s_msg_skillbook_error_level")).And.Not.Empty);
            me.Level = (ushort)data.LevelLimit;
        }
        if (data.JobLimit.Count > 0)
        {
            c.JobGroup = () => otherJob;
            Use(0);
            Assert.That(shown.Last().Msg, Is.EqualTo(Text("s_msg_skillbook_error_job")).And.Not.Empty);
            c.JobGroup = () => job;
        }
        learned.Add((uint)data.SkillId);
        Use(0);
        Assert.That(shown.Last().Msg, Is.EqualTo(Text("s_msg_skillbook_error_master")).And.Not.Empty);
        learned.Clear();
        // no job system: the check has no owner, nothing
        int count = shown.Count;
        c.JobGroup = null;
        Use(0);
        Assert.That(shown.Count, Is.EqualTo(count));
        c.JobGroup = () => job;
        Assert.That((sent.Count, emotes.Count, raised.Count), Is.EqualTo((0, 0, 0)));

        // the box's OK through the message box layer's tag handler
        var boxes = new MessageBoxController();
        boxes.LearnSkill = c.ConfirmLearnSkill;
        boxes.data = box;
        Assert.That(boxes.HandlePlainTag(1, InventoryController.LearnSkillTag), Is.True);
        Assert.That(sent, Is.Empty, "cancel sends nothing");
        Assert.That(boxes.HandlePlainTag(0, InventoryController.LearnSkillTag), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { new JobSkillLearnRequest(job, 40, data.SkillId, (ushort)data.SkillLevel) }));
        // an item the bag no longer has, or no local player: nothing
        c.ConfirmLearnSkill(99);
        model.HasLocalPlayer = false;
        c.ConfirmLearnSkill(40);
        Assert.That(sent.Count, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void EveryGms2SkillBookItemHasASkillAndItsBoxTexts()
    {
        // every subtype 8 item of the GMS2 data is a skill book (IsGms2SkillBook) with a skill the skill tables know, a level, and
        // the box texts its results show
        var p = Packs();
        var index = Ms2.Formats.World.PerItemFiles.Index(p);
        if (index.Count == 0) Assert.Ignore("MS2_DATA has no per-item GMS2 files");
        var model = NewModel();
        var t = model.Tables;
        var books = new List<int>();
        var off = new List<string>();
        var alwaysLearned = new List<int>();
        foreach (var (id, _) in index)
        {
            var d = t.Items.Get(id);
            if (d?.IsGms2SkillBook != true) continue;
            books.Add(id);
            if (d.SkillId <= 0 || d.SkillLevel <= 0) off.Add($"{id}: skill {d.SkillId} level {d.SkillLevel}");
            else if (t.Skills.GetSkillData((uint)d.SkillId) is not { } s) off.Add($"{id}: skill {d.SkillId} has no skill data");
            else if (s.Gms2NotBookKind is not { } notBook) off.Add($"{id}: skill {d.SkillId} has no GMS2 kinds");
            else if (notBook) alwaysLearned.Add(id);
        }
        // the GMS2 learned test (@0x14057cc50) counts a kinds type 3 skill learned, so these books always show box 4
        // (s_msg_skillbook_error_master) in the client: skills 19900031, 19900041 and 19900051 are kinds type 3 subType 5.
        // Book 40000010's skill 20000001 (kinds type 0 subType 6) is not: the KMS main type list would count it learned.
        TestContext.Out.WriteLine($"always learned: {string.Join(" ", alwaysLearned.OrderBy(x => x))}");
        Assert.That(alwaysLearned.OrderBy(x => x), Is.EqualTo(new[] { 40000028, 40000029, 40000030 }));
        // the book check's learned test (IsLearned) of a player with no skills learned answers that, book by book
        var jobs = new Ms2.Ui.Skills.JobSystem(t.Skills);
        foreach (int id in books)
            Assert.That(jobs.IsLearned((uint)t.Items.Get(id).SkillId), Is.EqualTo(alwaysLearned.Contains(id)), $"book {id}");
        TestContext.Out.WriteLine($"skill books {books.Count}: {string.Join(" ", books.OrderBy(x => x))}");
        Assert.That(off, Is.Empty);
        Assert.That(books.Count, Is.EqualTo(28));
        // the use test's score part (@0x14033af8c on) reads only score items (data type 0xc): no book is one, so the check's 9
        // never answers for a book of this data
        Assert.That(books.Where(id => t.Items.Get(id).IsScoreItem), Is.Empty);
        foreach (int r in new[] { 0, 1, 3, 4, 5, 6, 7 })
            Assert.That(t.Common(SkillBookItem.BoxKey(r)), Is.Not.Null.And.Not.Empty, $"result {r}: {SkillBookItem.BoxKey(r)}");
    }

    [Test]
    [GameData]
    public void AnInstrumentItemUsesThroughItsChecksAndOpensTheDialog()
    {
        // OpenInstrument @0x140d23c50 (unit_140d1ae30_itemfunctiondispatch.cpp:1873): the checks first, then the use request, then the state 0x2f
        var packs = Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i)?.FunctionName == "OpenInstrument");
        if (id == 0) Assert.Inconclusive("no OpenInstrument item in this data");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = 52, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var opened = new List<long>(); c.OpenInstrument = it => opened.Add(it.Uid);
        var raised = new List<string>(); c.Button += raised.Add;
        bool allowed = false;
        c.CanOpenInstrument = _ => allowed;
        int sounds = 0;
        c.ItemSound += _ => sounds++;

        var item = c.FindItem(52);
        Assert.That(c.UseItem(item, true), Is.False, "a failed check refuses the use");
        Assert.That((sent.Count, opened.Count, raised.Count), Is.EqualTo((0, 0, 0)));
        allowed = true;
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (52L, "") }));
        Assert.That(opened, Is.EqualTo(new[] { 52L }));
        Assert.That(sounds, Is.EqualTo(0), "its own request (unit_140d1ae30_itemfunctiondispatch.cpp:1961-1970) plays no item sound");
        Assert.That(raised, Is.Empty, "ported: not raised as unported");
    }

    [Test]
    [GameData]
    public void AScoreItemDoubleClickOpensTheScoreEditorInsteadOfRaising()
    {
        // InvenSlot::vfunc_13 (invenslot.cpp:800-850): a music score item (type 0xc) goes to the score dialog, not through the use request
        var packs = Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i)?.IsScoreItem == true);
        if (id == 0) Assert.Inconclusive("no score item in this data");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = 53, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        int tab = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == id / 10000000).i;
        h.Set(h.Child("m_tab"), "selectedIndex", tab);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That(raised, Is.EqualTo(new[] { "notifySlotUse" }), "unwired: raised as unported");

        var opened = new List<long>(); c.OpenMusicScore = it => opened.Add(it.Uid);
        raised.Clear();
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That(opened, Is.EqualTo(new[] { 53L }));
        Assert.That((raised.Count, sent.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    [GameData]
    public void ADoubleClickWhileTheCubeCraftHoldsALiftConfirmsThePlacementAndNothingElse()
    {
        // InvenSlot::vfunc_13 (invenslot.cpp:773-779): FUN_141659690 (pc.cpp:1854, craft mode 2) -> ConfirmPlacement of the active craft, return 1,
        // before the score, cube texture and use branches
        var packs = Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i)?.IsScoreItem == true);
        if (id == 0) Assert.Inconclusive("no score item in this data");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = 53, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        int tab = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == id / 10000000).i;
        h.Set(h.Child("m_tab"), "selectedIndex", tab);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var opened = new List<long>(); c.OpenMusicScore = it => opened.Add(it.Uid);
        int confirmed = 0; bool lift = false;
        c.HoldsCubeLift = () => lift;
        c.ConfirmCubePlacement = () => confirmed++;

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((confirmed, opened.Count), Is.EqualTo((0, 1)), "no lift: the score opens as before");

        lift = true;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((confirmed, opened.Count), Is.EqualTo((1, 1)), "a lift: the placement is confirmed, the score does not open");
    }

    [Test]
    [GameData]
    public void ACubeTextureItemWithoutAUgcIdOpensTheDesignOrTheRenameBox()
    {
        // InvenSlot::vfunc_13 (invenslot.cpp:780-795): a cube texture item without a ugc id whose look is in state 2 asks its name
        // (FUN_141405440); another one opens the item design dialog on it (SetEditItem, OpenDialog(0x4e69))
        var packs = Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i) is { HasCubeTextureMesh: true, IsScoreItem: false });
        if (id == 0) Assert.Inconclusive("no cube texture item in this data");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] {
            new EquipItem { Id = id, Uid = 61, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = id, Uid = 62, InventorySlot = 1, Amount = 1, Rarity = 1, HasUgc = true, Ugc = new UgcLook { Uid = 0, State = 2 } },
            new EquipItem { Id = id, Uid = 63, InventorySlot = 2, Amount = 1, Rarity = 1, HasUgc = true, Ugc = new UgcLook { Uid = 9 } } }));
        var (h, c, _) = Load(model, book);
        int tab = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == id / 10000000).i;
        h.Set(h.Child("m_tab"), "selectedIndex", tab);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;
        var shown = new List<MessageBoxData>(); c.ShowBox = shown.Add;
        c.InventoryClosed = () => false;

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That(raised, Is.EqualTo(new[] { "notifySlotUse" }), "unwired: raised as unported");

        var opened = new List<long>(); c.OpenUgcItemEdit = it => opened.Add(it.Uid);
        raised.Clear();
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That(opened, Is.EqualTo(new[] { 61L }), "no look: the design dialog on the item");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That(opened, Has.Count.EqualTo(1), "a look in state 2 does not open the design dialog");
        Assert.That(shown.Select(b => (b.Type, b.ArgLong(0, 0))), Is.EqualTo(new[] { (10, 62L) }), "it asks the name");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.2" });
        Assert.That(opened, Has.Count.EqualTo(1), "a ugc id: not the design dialog");
        Assert.That(raised, Is.EqualTo(new[] { "notifySlotUse" }), "a ugc id: raised as before");
        Assert.That(sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void AStickerPackItemAsksWithItsPeriodAndItsYesSendsTheUse()
    {
        // ChatEmoticonAdd @0x140d1fba0 (unit_140d1ae30_itemfunctiondispatch.cpp:1027-1064); the yes is UIMessageBox::FUN_1419fc810
        // (uimessagebox.cpp:1527-1567): FindItemByUid, FUN_140a63880(item, "")
        var packs = Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i)?.FunctionName == "ChatEmoticonAdd");
        if (id == 0) Assert.Inconclusive("no ChatEmoticonAdd item in this data");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = 51, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        var shown = new List<MessageBoxData>(); c.ShowBox = shown.Add;
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;

        var item = c.FindItem(51);
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), "the box asks first; not raised as unported");
        var box = shown.Single();
        Assert.That((box.Type, box.ItemUid, box.Extra), Is.EqualTo((0x11, 51L, InventoryController.UseFunctionItemTag)));
        Assert.That(box.ItemEntry?.Item?.ItemId, Is.EqualTo(id), "SetItemById: the item's id and rarity");
        Assert.That(box.ItemEntry.Count, Is.Zero);
        string name = new ItemTooltip(model, 0).Name(item);
        Assert.That(box.Msg, Does.StartWith(Ms2.Quest.ClientFormat.Format(t.Common(InventoryController.ChatEmoticonUseKey), name)));
        Assert.That(box.Msg, Does.EndWith(t.Common(InventoryController.ChatEmoticonWarningKey)));
        Assert.That(t.Common(InventoryController.ChatEmoticonUseKey), Is.Not.Empty);

        var boxes = new MessageBoxController { UseFunctionItem = c.ConfirmUseFunctionItem, data = box };
        Assert.That(boxes.HandlePlainTag(1, InventoryController.UseFunctionItemTag), Is.True);
        Assert.That(sent, Is.Empty, "no sends nothing");
        Assert.That(boxes.HandlePlainTag(0, InventoryController.UseFunctionItemTag), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (51L, "") }));
        box.Append(1);
        Assert.That(boxes.HandlePlainTag(0, InventoryController.UseFunctionItemTag), Is.True);
        c.ConfirmUseFunctionItem(99);
        Assert.That(sent.Count, Is.EqualTo(1), "the ask argument's box (not ported) and an item no longer in the bag send nothing");
    }

    [Test]
    public void TheStickerEndDateIsReadAsTheClientsScan()
    {
        // FUN_14028e280 (commonutil.cpp:922-938) with "%04d-%02d-%02d-%02d-%02d-%02d"
        Assert.That(InventoryController.ParseDate("2021-12-31-23-59-00"), Is.EqualTo(new DateTime(2021, 12, 31, 23, 59, 0)));
        Assert.That(InventoryController.ParseDate(" 2021-1-2-3-4-5"), Is.EqualTo(new DateTime(2021, 1, 2, 3, 4, 5)));
        Assert.That(InventoryController.ParseDate("2021-02-31-00-00-00"), Is.EqualTo(new DateTime(2021, 3, 3)), "mktime carries the day");
        Assert.That(InventoryController.ParseDate("2021-12-31"), Is.EqualTo(new DateTime(2021, 12, 31)), "fields not read stay 0");
        Assert.That(InventoryController.ParseDate("2021-12"), Is.Null, "day 0");
        Assert.That(InventoryController.ParseDate("1899-12-31-00-00-00"), Is.Null);
        Assert.That(InventoryController.ParseDate("2021-13-01-00-00-00"), Is.Null);
        Assert.That(InventoryController.ParseDate("2021-12-31-24-00-00"), Is.Null);
        Assert.That(InventoryController.ParseDate("2021/12/31"), Is.Null, "the dash must match: month 0");
        Assert.That(InventoryController.ParseDate("20211-12-31-00-00-00"), Is.Null, "%04d stops at 4 digits; the next char is no dash");
        Assert.That(InventoryController.ParseDate(""), Is.Null);
    }

    /// <summary>Every ChatEmoticonAdd item's function values: an endDate the client reads, a durationSec, or neither; an
    /// endDate it cannot read ends the use with no box, so those are listed. Its id names a sticker pack (group) of the
    /// emoticon table with stickers in it.</summary>
    static void EveryStickerItemHasItsPeriod(string variable)
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new GameTables(packs, "en");
        int end = 0, duration = 0, neither = 0;
        var bad = new List<int>();
        var noGroup = new List<int>();
        string sample = null;
        var table = t.ChatEmoticonData;
        foreach (int id in EmotionCastTests.ItemIds(packs))
        {
            var d = t.Items.Get(id);
            if (d?.FunctionName != "ChatEmoticonAdd") continue;
            sample ??= d.FunctionParameter;
            if (table.GetEmoticonsByGroup((uint)d.FunctionXmlInt("id")).Count == 0) noGroup.Add(id);
            if (d.HasFunctionXmlKey("endDate")) { if (InventoryController.ParseDate(d.FunctionXmlString("endDate")) == null) bad.Add(id); else end++; }
            else if (d.HasFunctionXmlKey("durationSec")) duration++;
            else neither++;
        }
        TestContext.Out.WriteLine($"{variable}: ChatEmoticonAdd items: {end} endDate, {duration} durationSec, {neither} neither, " +
            $"{bad.Count} unreadable endDate [{string.Join(",", bad)}]; {noGroup.Count} without stickers [{string.Join(",", noGroup)}]; sample {sample}");
        Assert.That(end + duration + neither + bad.Count, Is.GreaterThan(0));
        Assert.That(noGroup, Is.Empty, "each pack item's group has stickers");
    }

    [Test]
    [GameData("kms")]
    public void EveryKmsStickerItemHasItsPeriod() => EveryStickerItemHasItsPeriod("MS2_DATA");

    [Test]
    [GameData("gms2")]
    public void EveryGms2StickerItemHasItsPeriod() => EveryStickerItemHasItsPeriod("MS2_GMS2_DATA");

    [Test]
    [GameData]
    public void ThePutOnSendsTheRightClicksSkinLayer()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[]
        {
            new EquipItem { Id = 11400001, Uid = 11, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = 11400021, Uid = 13, InventorySlot = 1, Amount = 1, Rarity = 1 },                    // a skin item
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = new[] { new EquipItem { Id = 13000001, Uid = 2, Slot = EquipSlot.RH, Rarity = 1 } } };
        int gear = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == 1).i;
        h.Set(h.Child("m_tab"), "selectedIndex", gear);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<(long, byte, byte)>(); c.View.RequestEquip = (u, s, m) => sent.Add((u, s, m));
        Assume.That(model.Tables.Items.Get(11400021)?.HasSkinType, Is.True, "11400021 is a skin item in this data");

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1", 1 });
        Assert.That(sent.Single().Item3, Is.Not.EqualTo((byte)0), "the right click sends a skin item with its skin layer");
        c.PutOn(c.FindItem(13));
        Assert.That(sent.Last(), Is.EqualTo(sent[0]), "the put on sends the right click's bytes for a skin item (layer 1, or 2 with feature 0x8e)");
        c.PutOn(c.FindItem(11));
        Assert.That((sent.Count, sent.Last().Item1, sent.Last().Item3), Is.EqualTo((3, 11L, (byte)0)), "a non-skin item: layer 0");
    }

    [Test]
    [GameData]
    public void ARightClickSendsTheEquipOnly()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[]
        {
            new EquipItem { Id = 13100001, Uid = 10, InventorySlot = 0, Amount = 1, Rarity = 1 },                    // subtype 0x1f
            new EquipItem { Id = 11400001, Uid = 11, InventorySlot = 1, Amount = 1, Rarity = 1 },
            new EquipItem { Id = 11400001, Uid = 12, InventorySlot = 2, Amount = 1, Rarity = 1, ExpiryTime = 500 },
            new EquipItem { Id = 11400021, Uid = 13, InventorySlot = 3, Amount = 1, Rarity = 1 },                    // a skin item
            new EquipItem { Id = 11400001, Uid = 14, InventorySlot = 4, Amount = 1, Rarity = 1, Transfer = { Rule = 8 } }, // binds on equip
            new EquipItem { Id = 11400001, Uid = 15, InventorySlot = 5, Amount = 1, Rarity = 1, ExpiryTime = 1000 },  // expires now
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        var record = new PcInfo { Level = 50, JobGroup = 10, Equips = new[] { new EquipItem { Id = 13000001, Uid = 2, Slot = EquipSlot.RH, Rarity = 1 } } };
        c.Wearer = () => record;
        int gear = c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == 1).i;
        h.Set(h.Child("m_tab"), "selectedIndex", gear);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<(long, byte, byte)>(); c.View.RequestEquip = (u, s, m) => sent.Add((u, s, m));
        var raised = new List<string>(); c.Button += raised.Add;
        var boxes = new List<string>(); var shownBoxes = new List<MessageBoxData>();
        c.ShowBox = b => { boxes.Add(b.Msg); shownBoxes.Add(b); };
        var t = model.Tables;
        Assert.That(t.Common(InventoryController.ExpiredKey), Is.Not.Empty);
        Assert.That(t.Common(InventoryController.LowLevelKey), Is.Not.Empty);

        var notices = new List<string>(); c.SystemNotice += notices.Add;
        var guide = new Ms2.Ui.Guide.GuideManager(new Ms2.Ui.Guide.GuideWorld());
        guide.AddLimit(Ms2.Ui.Guide.GuideLimit.ItemPutOn);
        Ms2.Ui.Guide.GuideManager.Current = guide;
        try { c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0", 1 }); }
        finally { Ms2.Ui.Guide.GuideManager.Current = null; }
        Assert.That((sent.Count, notices.Single()), Is.EqualTo((0, Ms2.Ui.Guide.GuideManager.ItemPutOnOffNotice)),
            "the guide holds putting on: notice 2185, no send (inventory.cpp:1237)");
        notices.Clear();

        Assert.That(c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0", 1 }), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (10L, (byte)4, (byte)0) }), "subtype 0x1f with only RH worn: LH, layer 0");
        Assert.That(c.View.ItemAt(c.View.Tab, 0)?.Uid, Is.EqualTo(10L), "nothing is put on until the server says so");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1", 1 });
        Assert.That(sent.Last(), Is.EqualTo((11L, (byte)t.ItemModels.Get(t.Items.Get(11400001).ItemPreset).FirstSlotType, (byte)0)));
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.3", 1 });
        byte layer = model.IsFeatureEnabled(0x8e) ? (byte)2 : (byte)1;
        Assert.That(sent.Last().Item3, Is.EqualTo(layer == 2 && model.IsFeatureEnabled(142) ? 2 : 1), "a skin item's layer, mapped as FUN_1401fb870");
        int count = sent.Count;

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.2", 1 });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((count, t.Common(InventoryController.ExpiredKey))), "expired: box 225, no send");
        record.Level = 0;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1", 1 });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((count, t.Common(InventoryController.LowLevelKey))), "level: box 224, no send");
        record.Level = 50;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.5", 1 });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((count, t.Common(InventoryController.ExpiredKey))), "IsExpired is expiry <= now");
        model.Player.Name = "Tester";
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.4", 1 });
        Assert.That(sent.Count, Is.EqualTo(count), "binds on equip: the box first, no send");
        var bind = shownBoxes.Last();
        Assert.That((bind.Type, bind.Extra, bind.ItemUid), Is.EqualTo((0x11, InventoryController.BindOnEquipBox, 14L)));
        Assert.That(bind.Args, Is.EqualTo(new[] { "0", "0" }), "the slot asked for (0) and the layer, Append<unsigned>");
        Assert.That(bind.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(InventoryController.BindOnEquipKey), "Tester")));
        Assert.That(t.Common(InventoryController.BindOnEquipKey), Does.Contain("{0}"), "the key is formatted with the name");
        Assert.That(bind.ItemEntry, Is.Not.Null, "SetItemEntry: flag 1");
        Assert.That((bind.Flags & 1, bind.ItemEntry.Count, bind.ItemEntry.Max, bind.ItemEntry.Price, bind.ItemEntry.UnitCount), Is.EqualTo((1, 0, -1, -1, 1)));
        Assert.That(bind.ItemEntry.Name, Does.StartWith($"<FONT color='#{t.Items.TextColor(1):x}'>"), "the name in the rarity's colour");
        var obj = bind.FillObj(false, false, model);
        string bag = "MsgBoxData_" + bind.Id;
        Assert.That((obj["boxType"], obj["bagId"], obj["itemName"], obj["itemCount"], obj["itemMax"], obj["itemUnitCount"]),
            Is.EqualTo(("itemNotify", bag, bind.ItemEntry.Name, 0, -1, 1)));
        Assert.That(obj.ContainsKey("itemPrice"), Is.False, "price -1: no price members");
        Assert.That(model.ItemSlots[bag].Item.Uid, Is.EqualTo(14L), "the bag is bound to the item (CreateItemInfoSlot)");
        bind.ReleaseItems(model);
        Assert.That(model.ItemSlots.ContainsKey(bag), Is.False, "the record's item binding goes with it");
        Assert.That(c.ConfirmBindEquip(14, bind.ArgUInt(0, 0), bind.ArgUInt(1, 0)), Is.EqualTo(1), "sent: RequestEquipItem's 1");
        Assert.That(sent.Last(), Is.EqualTo((14L, (byte)t.ItemModels.Get(t.Items.Get(11400001).ItemPreset).FirstSlotType, (byte)0)),
            "the yes asks again with the binding skip: the slot chosen then, layer 0");
        Assert.That(shownBoxes.Last(), Is.SameAs(bind), "no second box");
        Assert.That(c.ConfirmBindEquip(99, 0, 0), Is.Null, "an item the inventory no longer has: the handler's 0");
        count = sent.Count;
        record.JobGroup = 0;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1", 1 });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((count, t.Common(InventoryController.EquipJobKey))), "job 0 is never allowed: box 232");
        record.JobGroup = 10;
        c.LocalPlayerDead = () => true;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1", 1 });
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.2", 1 });
        Assert.That((sent.Count, boxes.Count(b => b == t.Common(MyInfoController.DeadKey)), boxes.Last()),
            Is.EqualTo((count, 2, t.Common(MyInfoController.DeadKey))), "dead: box 66 before the expiry check, no send (inventory.cpp:1241)");
        c.LocalPlayerDead = () => false;
        c.ActionKeyDown = a => a == 0x49406;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1", 1 });
        c.ActionKeyDown = _ => false;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.9", 1 });
        Assert.That(sent.Count, Is.EqualTo(count), "the preview key, a double click or an empty cell send nothing");
        Assert.That(raised.Count(r => r == "notifySlotUse"), Is.EqualTo(1), "the preview is raised; the double click of an equipment item with no shop open does nothing (invenslot.cpp:886)");
        model.HasLocalPlayer = false;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1", 1 });
        Assert.That(sent.Count, Is.EqualTo(count), "no local player");
    }

    [Test]
    [GameData]
    public void AnEquipmentItemsDoubleClickPutsItOnOnlyWhileTheShopIsOpen()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        // an equipment item (type 1) without a function, a shop id or a pet
        Assert.That(t.Items.Get(11400001)?.Type, Is.EqualTo(1));
        Assert.That(t.Items.Get(11400001).HasFunction, Is.False);
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[] { new EquipItem { Id = 11400001, Uid = 11, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        h.Set(h.Child("m_tab"), "selectedIndex", c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == 1).i);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<(long, byte, byte)>(); c.View.RequestEquip = (u, s, m) => sent.Add((u, s, m));
        var raised = new List<string>(); c.Button += raised.Add;

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0", 0 });
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), "no shop dialog: nothing, not raised (invenslot.cpp:886-893)");
        c.Shop = () => new Ms2.Ui.Shop.ShopController();
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0", 0 });
        Assert.That(sent.Select(x => x.Item1), Is.EqualTo(new[] { 11L }), "the shop dialog is open: put on as by the right click");
        Assert.That(raised.Count, Is.EqualTo(0));
    }

    [Test]
    public void TheShopIdComesFromParam1OfAType20ItemOrTheGms2ShopElement()
    {
        // GetShopId (itemdatastruct.cpp:1181): param1 of a type 0x14 item. The GMS2 item files carry no param1 there: they give the
        // shop as <Shop systemShopID> (item/2/03/20301082.xml: type 20, systemShopID 196).
        var kms = ItemData.Load(1, System.Xml.Linq.XElement.Parse("<e><property type=\"20\" param1=\"196\"/></e>"));
        var gms2 = ItemData.Load(2, System.Xml.Linq.XElement.Parse("<e><property type=\"20\"/><Shop systemShopID=\"196\"/></e>"));
        var none = ItemData.Load(3, System.Xml.Linq.XElement.Parse("<e><property type=\"20\"/></e>"));
        Assert.That((kms.ShopId, gms2.ShopId, none.ShopId), Is.EqualTo((196, 196, 0)));
    }

    [Test]
    [GameData]
    public void AShopItemDoubleClickAsksTheSystemShopAndOpensNothingLocally()
    {
        // InvenSlot::vfunc_13 (invenslot.cpp:859-866): an item without a function whose GetShopId > 0 passes FUN_14140dea0 and the shop
        // dialog's open guard FUN_141adc7f0(0x4e3b), asks the open shop to close (RequestCloseDialog(0x4e3b)), then writes SystemShop
        // (u8 10, u8 1, i32 item id). Nothing opens until the server's answer.
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int shopItem = Enumerable.Range(20000000, 1700000)
            .FirstOrDefault(id => t.Items.Get(id) is { ShopId: > 0, HasFunction: false, HasCubeTextureMesh: false, IsScoreItem: false, LevelLimit: <= 1, GenderLimit: 2, JobLimit.Count: 0 });
        if (shopItem == 0) Assert.Inconclusive("this data has no item with a shop id");
        TestContext.WriteLine($"shop item {shopItem}: shop {t.Items.Get(shopItem).ShopId}");
        int tab = shopItem / 10000000;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(tab, new[]
        {
            new EquipItem { Id = shopItem, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = shopItem, Uid = 31, InventorySlot = 1, Amount = 1, Rarity = 1, ExpiryTime = 500 },
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        int shown = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == tab).i;
        h.Set(h.Child("m_tab"), "selectedIndex", shown);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<Ms2.Net.Packets.SystemShopCoinRequest>(); var raised = new List<string>(); var boxes = new List<string>();
        var order = new List<string>(); bool canOpen = true;
        c.Button += raised.Add;
        c.ShowBox = b => boxes.Add(b.Msg);

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((raised.Count, sent.Count), Is.EqualTo((1, 0)), "unset: raised, nothing sent");
        c.SendItemShop = r => { sent.Add(r); order.Add("send"); };
        c.CanOpenShop = () => canOpen;
        c.CloseShop = () => order.Add("close");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That(sent.Select(x => x.ItemId), Is.EqualTo(new[] { shopItem }));
        Assert.That(order, Is.EqualTo(new[] { "close", "send" }), "the open shop is closed first, then the request");
        Assert.That(raised.Count, Is.EqualTo(1));
        canOpen = false;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That(sent.Count, Is.EqualTo(1), "the dialog's open guard refuses: nothing sent, nothing closed");
        Assert.That(order.Count, Is.EqualTo(2));
        canOpen = true;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((1, t.Common(InventoryController.ExpiredKey))), "FUN_14140dea0 first: the expired box, nothing sent");
    }

    [Test]
    [GameData]
    public void AShopItemDoubleClickIsRefusedByThePcBangVipWeddingAndOwnerBindBoxesAndSendsNothing()
    {
        // FUN_14140dea0 (invenslot.cpp:2080-2132), before the system shop is asked (:859-866): the expired box, PC bang (box 0xe2), VIP
        // (s_item_err_puton_vip), wedding (s_item_err_puton_wedding), level, job, the owner bind (box 0xfe), gender (0x2d), in that order.
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int shopItem = Enumerable.Range(20000000, 1700000)
            .FirstOrDefault(id => t.Items.Get(id) is { ShopId: > 0, HasFunction: false, HasCubeTextureMesh: false, IsScoreItem: false, LevelLimit: <= 1, GenderLimit: 2, JobLimit.Count: 0 });
        if (shopItem == 0) Assert.Inconclusive("this data has no item with a shop id");
        var data = t.Items.Get(shopItem);
        int tab = shopItem / 10000000;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        var gem = new SocketGem { GemId = 11000001, HasBind = true, BindCharacterId = 555 };
        var socketed = new EquipItem { Id = shopItem, Uid = 33, InventorySlot = 3, Amount = 1, Rarity = 1 };
        socketed.Socket.Gems.Add(gem);
        book.Apply(new ItemMessage.LoadTab(tab, new[]
        {
            new EquipItem { Id = shopItem, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = shopItem, Uid = 32, InventorySlot = 2, Amount = 1, Rarity = 1, Transfer = { HasBinding = true, BindingId = 555 } },
            socketed,
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        var pc = new PcItemUse.Pc { CharacterId = 777, ServerTime = () => 1000 };
        c.UsePc = () => pc;
        int shown = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == tab).i;
        h.Set(h.Child("m_tab"), "selectedIndex", shown);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<Ms2.Net.Packets.SystemShopCoinRequest>(); var boxes = new List<string>(); var closed = 0;
        c.SendItemShop = r => sent.Add(r);
        c.CanOpenShop = () => true;
        c.CloseShop = () => closed++;
        c.ShowBox = b => boxes.Add(b.Msg);
        void Click(int slot) => c.OnCallback("notifySlotUse", new object[] { "InventoryDialog." + slot });
        void Refused(int slot, string text, string why)
        {
            int before = boxes.Count;
            Click(slot);
            Assert.That((sent.Count, closed, boxes.Count, boxes.LastOrDefault()), Is.EqualTo((0, 0, before + 1, text)), why);
        }
        try
        {
            Click(0);
            Assert.That(sent.Count, Is.EqualTo(1), "no requirement: the shop is asked");
            sent.Clear(); closed = 0;

            data.PCBang = true;
            Refused(0, t.Common(InventoryController.PcBangBoxId), "a PC bang item without the PC bang grade: box 0xe2");
            pc.PcBangGrade = 1;
            Click(0);
            Assert.That(sent.Count, Is.EqualTo(1), "with the grade the shop is asked"); sent.Clear(); closed = 0;
            data.PCBang = false;

            data.Vip = true;
            Refused(0, t.Common(InventoryController.VipKey), "a VIP item with no premium time: the VIP box");
            pc.PremiumTime = 1000;
            Refused(0, t.Common(InventoryController.VipKey), "premium time that is not ahead of the server time is not VIP (pc.cpp:2209)");
            pc.PremiumTime = 1001;
            Click(0);
            Assert.That(sent.Count, Is.EqualTo(1), "a premium time ahead of the server time: the shop is asked"); sent.Clear(); closed = 0;
            data.Vip = false;

            data.Wedding = true;
            pc.WeddingState = 3;   // the field user's state is not what MyPC asks (mypc.cpp:1409): the manager's is
            foreach (int state in new[] { 0, 1, 5 })
            {
                pc.Manager = PcItemUseTests.Manager(state);
                Refused(0, t.Common(InventoryController.WeddingKey) ?? "", $"wedding state {state}: the wedding box");
            }
            foreach (int state in new[] { 2, 3, 4 })
            {
                pc.Manager = PcItemUseTests.Manager(state); Click(0);
                Assert.That(sent.Count, Is.EqualTo(1), $"wedding state {state}: the shop is asked"); sent.Clear(); closed = 0;
            }
            data.Wedding = false; pc.Manager = null; pc.WeddingState = 0;

            Refused(2, t.Common(InventoryController.OwnerBindBoxId), "an item bound to another character: box 0xfe");
            Refused(3, t.Common(InventoryController.OwnerBindBoxId), "a socketed gem bound to another character: box 0xfe");
            pc.CharacterId = 555;
            Click(2); Click(3);
            Assert.That(sent.Count, Is.EqualTo(2), "bound to this character: the shop is asked"); sent.Clear(); closed = 0;
            pc.CharacterId = 777;

            // the client's order: the PC bang box before the VIP box, the owner bind box before the gender box
            data.PCBang = true; pc.PcBangGrade = 0; data.Vip = true; pc.PremiumTime = 0;
            Refused(0, t.Common(InventoryController.PcBangBoxId), "PC bang is checked before VIP");
            data.PCBang = false; data.Vip = false;
            data.GenderLimit = 1;
            c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Gender = 0, Equips = Array.Empty<EquipItem>() };
            Refused(2, t.Common(InventoryController.OwnerBindBoxId), "the owner bind is checked before the gender");
            Refused(0, t.Common(InventoryController.GenderKey), "then the gender box");
        }
        finally { data.PCBang = false; data.Vip = false; data.Wedding = false; data.GenderLimit = 2; }
    }

    [Test]
    [GameData]
    public void AUseIsRefusedByThePcBangVipWeddingAndOwnerBindBoxesAndSendsNothing()
    {
        // CanUseItem (unit_140d1ae30_itemfunctiondispatch.cpp:430-486): the PC bang, VIP and wedding boxes after the expiry, the owner bind
        // box (0xfe) after the gender box; no use request is sent for a refused item.
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        bool Plain(ItemData d) => d is { HasFunction: true, HasCubeTextureMesh: false, IsScoreItem: false, LevelLimit: <= 1, GenderLimit: 2, JobLimit.Count: 0 }
            && !InventoryController.OwnUseFunctions.Contains(d.FunctionName) && !d.IsPetItem && !d.HasMaidId;
        int plain = Enumerable.Range(20000000, 2000).Concat(Enumerable.Range(20300000, 2000)).FirstOrDefault(id => t.Items.Get(id) is { } d && Plain(d));
        Assert.That(plain, Is.Not.Zero, "an item with a plain use");
        var data = t.Items.Get(plain);
        int tab = plain / 10000000;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(tab, new[]
        {
            new EquipItem { Id = plain, Uid = 20, InventorySlot = 0, Amount = 3, Rarity = 1 },
            new EquipItem { Id = plain, Uid = 21, InventorySlot = 1, Amount = 1, Rarity = 1, Transfer = { HasBinding = true, BindingId = 555 } },
        }));
        var (_, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        var pc = new PcItemUse.Pc { CharacterId = 777, ServerTime = () => 1000 };
        c.UsePc = () => pc;
        var sent = new List<long>(); var boxes = new List<string>();
        c.View.RequestUse = (u, _) => sent.Add(u);
        c.ShowBox = b => boxes.Add(b.Msg);
        try
        {
            Assert.That(c.UseItem(c.FindItem(20), true), Is.True, "no requirement: used");
            sent.Clear();
            data.PCBang = true;
            Assert.That((c.UseItem(c.FindItem(20), true), sent.Count, boxes.Last()), Is.EqualTo((false, 0, t.Common(InventoryController.PcBangBoxId))));
            data.PCBang = false; data.Vip = true;
            Assert.That((c.UseItem(c.FindItem(20), true), sent.Count, boxes.Last()), Is.EqualTo((false, 0, t.Common(InventoryController.VipKey))));
            data.Vip = false; data.Wedding = true;
            Assert.That((c.UseItem(c.FindItem(20), true), sent.Count, boxes.Last()), Is.EqualTo((false, 0, t.Common(InventoryController.WeddingKey) ?? "")));
            data.Wedding = false;
            Assert.That((c.UseItem(c.FindItem(21), true), sent.Count, boxes.Last()), Is.EqualTo((false, 0, t.Common(InventoryController.OwnerBindBoxId))));
            pc.CharacterId = 555;
            Assert.That(c.UseItem(c.FindItem(21), true), Is.True, "bound to this character: used");
        }
        finally { data.PCBang = false; data.Vip = false; data.Wedding = false; }
    }

    [Test]
    [GameData]
    public void TheShopItemsWithEachRequirementFlagAreCountedAndEveryOneIsRefusedWithoutTheState()
    {
        // The whole list (every item with a shop id and a flag): PC bang, VIP and wedding items, per data set. Without the PC state each is
        // refused by PcItemUse's own checks; the counts are in the test output.
        Packs();
        var t = NewModel().Tables;
        var pc = new PcItemUse.Pc { CharacterId = 1, ServerTime = () => 1000 };
        int shop = 0, bang = 0, vip = 0, wedding = 0, any = 0;
        // The millions that hold shop items on every data set (a wider scan would fill the GMS2 per-item cache with misses).
        foreach (int id in new[] { 20, 22, 30, 32, 40 }.SelectMany(m => Enumerable.Range(m * 1000000, 1000000)))
        {
            if (t.Items.Get(id) is not { ShopId: > 0 } d) continue;
            shop++;
            if (d.PCBang) { bang++; Assert.That(PcItemUse.PcBangOk(d, pc), Is.False, $"item {id}"); }
            if (d.Vip) { vip++; Assert.That(PcItemUse.VipOk(d, pc), Is.False, $"item {id}"); }
            if (d.Wedding) { wedding++; Assert.That(PcItemUse.WeddingOk(d, pc), Is.False, $"item {id}"); }
            if (d.PCBang || d.Vip || d.Wedding) any++;
        }
        TestContext.WriteLine($"shop items {shop}: PC bang {bang}, VIP {vip}, wedding {wedding} (any flag {any}); the owner bind is the record's, not the data's");
        // the counts of each data set (11-26 scan of the five millions): GMS2 71, KMS2_DEV and the restored client 96, raw KMS2 115. None of them
        // has a flagged shop item (PC bang, VIP, wedding all 0), so the sweep holds the checks to "no shop item is refused wrongly or let through";
        // the flagged cases are the tests above and PcItemUseTests, on a made item.
        string dir = DataSets.Dir();
        bool raw = string.Equals(new DirectoryInfo(dir).Parent?.Name, "KMS2", StringComparison.OrdinalIgnoreCase);
        int expected = LobbyFeatures.LocaleOf(Packs()) switch { "NA" => 71, "CN" => 103, _ => raw ? 115 : 96 };
        Assert.That((shop, bang, vip, wedding), Is.EqualTo((expected, 0, 0, 0)), $"the shop items and flagged ones of {dir}");
    }

    [Test]
    [GameData]
    public void ARideItemDoubleClickGoesToItsItemSkill()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        int ride = new[] { 50600000, 50200000, 50000000, 50100000, 50300000, 50400000, 50500000 }
            .SelectMany(b => Enumerable.Range(b, 1500))
            .FirstOrDefault(id => t.Items.Get(id) is { IsRideItem: true, HasFunction: false, LevelLimit: <= 1, GenderLimit: 2, JobLimit.Count: 0 });
        Assert.That(ride, Is.Not.Zero, "a ride item without a function");
        TestContext.WriteLine($"ride item {ride}: ridee {t.Items.Get(ride).RideeId}");
        int tab = ride / 10000000;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(tab, new[]
        {
            new EquipItem { Id = ride, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = ride, Uid = 31, InventorySlot = 1, Amount = 1, Rarity = 1, ExpiryTime = 500 },
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        int shown = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == tab).i;
        h.Set(h.Child("m_tab"), "selectedIndex", shown);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var used = new List<long>(); var sent = new List<long>(); var raised = new List<string>(); var boxes = new List<string>();
        c.View.RequestUse = (u, _) => sent.Add(u);
        c.Button += raised.Add;
        c.ShowBox = b => boxes.Add(b.Msg);

        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((raised.Count, sent.Count), Is.EqualTo((1, 0)), "unset: raised, no use request");
        c.UseItemSkill = i => used.Add(i.Uid);
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((used, raised.Count, sent.Count), Is.EqualTo((new List<long> { 30 }, 1, 0)),
            "FUN_140a635f0 with the item, not the use request (invenslot.cpp:894-897)");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That((used.Count, boxes.Last()), Is.EqualTo((1, t.Common(InventoryController.ExpiredKey))), "FUN_14140dea0 first: box 225");
    }

    /// <summary>CanUseItem's first check (unit_140d1ae30_itemfunctiondispatch.cpp:437): an item of the bag whose skill is still
    /// cooling shows box 0x55 and sends no request; with the time gone the use goes through.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AFunctionItemWhoseSkillIsCoolingShowsTheCooldownBox(string dataEnv)
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        // the cooldown check comes before any handler: every function item with a skill takes it, a plain use or its own
        bool Fits(ItemData d) => d is { HasFunction: true, SkillId: > 0, HasCubeTextureMesh: false, IsScoreItem: false, GenderLimit: 2, JobLimit.Count: 0 }
            && !d.IsPetItem && !d.HasMaidId;
        int id = ItemFunctionSweepTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i) is { } d && Fits(d));
        Assert.That(id, Is.Not.Zero, "a function item with a skill");
        TestContext.WriteLine($"function item {id}: {t.Items.Get(id).FunctionName}, skill {t.Items.Get(id).SkillId}");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = 20, InventorySlot = 0, Amount = 3, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        int shown = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == id / 10000000).i;
        h.Set(h.Child("m_tab"), "selectedIndex", shown);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        float left = 4f;
        uint asked = 0;
        c.SlotWorld = () => new Skills.SlotWorld
        {
            Tables = t.Skills, ItemData = t.Items.Get, Level = 99, HasPc = true,
            CooldownRemain = (s, _) => { asked = s; return left; },
        };
        c.Wearer = () => new PcInfo { Level = 99, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;
        var boxes = new List<string>(); c.ShowBox = b => boxes.Add(b.Msg);
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((sent.Count, raised.Count, boxes.LastOrDefault(), asked), Is.EqualTo((0, 0, t.Common(0x55), (uint)t.Items.Get(id).SkillId)),
            "cooling: box 0x55, nothing sent and no handler");
        left = 0;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That(sent.Count + raised.Count, Is.EqualTo(1), "the time gone: the use goes on, to the request or its own handler");
        Assert.That(boxes, Has.Count.EqualTo(1), "no second box");
    }

    /// <summary>UseItem (unit_140d1ae30_itemfunctiondispatch.cpp:500-504): an item id the function shutdown lists shows notice 0x2f7
    /// and is neither sent nor handled; unlisted, the use goes on.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void AShutDownFunctionItemShowsTheShutdownNoticeAndIsNotUsed(string dataEnv)
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        bool Fits(ItemData d) => d is { HasFunction: true, HasCubeTextureMesh: false, IsScoreItem: false, GenderLimit: 2, JobLimit.Count: 0, LevelLimit: <= 1 }
            && !d.IsPetItem && !d.HasMaidId && d.SkillId <= 0 && d.FunctionName != "LevelPotion";
        int id = ItemFunctionSweepTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i) is { } d && Fits(d));
        Assert.That(id, Is.Not.Zero, "a function item");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[]
        {
            new EquipItem { Id = id, Uid = 20, InventorySlot = 0, Amount = 3, Rarity = 1 },
            new EquipItem { Id = id, Uid = 21, InventorySlot = 1, Amount = 3, Rarity = 1, ExpiryTime = 5 },
        }));
        var (h, c, _) = Load(model, book);
        int shown = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == id / 10000000).i;
        h.Set(h.Child("m_tab"), "selectedIndex", shown);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        c.SlotWorld = () => new Skills.SlotWorld { Tables = t.Skills, ItemData = t.Items.Get, Level = 99, HasPc = true };
        c.Wearer = () => new PcInfo { Level = 99, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;
        var notices = new List<string>(); c.NoticeText += notices.Add;
        var boxes = new List<string>(); c.ShowBox = b => boxes.Add(b.Msg);
        bool shut = true;
        c.FunctionShutdown = i => shut && i == id;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((sent.Count, raised.Count, notices.Count > 0 ? notices[^1] : null, boxes.Count), Is.EqualTo((0, 0, t.Common(0x2f7), 0)),
            "shut down: the notice, nothing sent, no handler, no box");
        shut = false;
        c.SurvivalRefused = i => i == id;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((sent.Count, raised.Count, notices.Count, boxes.Count), Is.EqualTo((0, 0, 1, 0)), "a closed survival tab: nothing, not even the bind box");
        c.View.ServerTime = () => 10;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That(boxes, Is.Empty, "the closed tab is asked before the use checks: no box for the expired item");
        c.SurvivalRefused = _ => false;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That((sent.Count + raised.Count, boxes.Count), Is.EqualTo((0, 1)), "the tab is open: the expired item shows its box");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        TestContext.WriteLine($"function item {id}: {t.Items.Get(id).FunctionName}; boxes {string.Join("|", boxes)}");
        Assert.That((sent.Count + raised.Count, notices.Count), Is.EqualTo((1, 1)), "not listed: the use goes on, no second notice");
    }

    [Test]
    [GameData]
    public void ADoubleClickSendsTheUseOnly()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        bool Plain(ItemData d) => d is { HasFunction: true, HasCubeTextureMesh: false, IsScoreItem: false, LevelLimit: <= 1, GenderLimit: 2, JobLimit.Count: 0 }
            && !InventoryController.OwnUseFunctions.Contains(d.FunctionName) && !d.IsPetItem && !d.HasMaidId;
        int plain = Enumerable.Range(20000000, 2000).Concat(Enumerable.Range(20300000, 2000)).FirstOrDefault(id => t.Items.Get(id) is { } d && Plain(d));
        Assert.That(plain, Is.Not.Zero, "an item with a plain use");
        TestContext.WriteLine($"plain use item {plain}: {t.Items.Get(plain).FunctionName}");
        int tab = plain / 10000000;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(tab, new[]
        {
            new EquipItem { Id = plain, Uid = 20, InventorySlot = 0, Amount = 3, Rarity = 1 },
            new EquipItem { Id = plain, Uid = 21, InventorySlot = 1, Amount = 1, Rarity = 1, ExpiryTime = 500 },
            new EquipItem { Id = 20300327, Uid = 22, InventorySlot = 2, Amount = 1, Rarity = 1 },                    // OpenItemBox
            new EquipItem { Id = plain, Uid = 23, InventorySlot = 3, Amount = 1, Rarity = 1, Transfer = { Rule = 8 } }, // binds on use
            new EquipItem { Id = plain, Uid = 24, InventorySlot = 4, Amount = 1, Rarity = 1, ExpiryTime = 1000 },     // expires now
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        var record = new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        c.Wearer = () => record;
        int shown = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == tab).i;
        h.Set(h.Child("m_tab"), "selectedIndex", shown);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;
        var boxes = new List<string>(); var shownBoxes = new List<MessageBoxData>();
        c.ShowBox = b => { boxes.Add(b.Msg); shownBoxes.Add(b); };

        Assert.That(c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" }), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (20L, "") }), "the uid and an empty argument");
        Assert.That(c.View.ItemAt(c.View.Tab, 0)?.Amount, Is.EqualTo(3), "nothing is used up until the server says so");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0", 0 });
        Assert.That(sent, Has.Count.EqualTo(2), "a repeat goes through, as in the client");
        c.ShiftHeld = () => true;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        c.ShiftHeld = () => false;
        Assert.That(sent, Has.Count.EqualTo(2), "Shift held: nothing");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((2, t.Common(InventoryController.ExpiredKey))), "expired: box 225");
        record.JobGroup = 0;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((2, t.Common(InventoryController.DisabledJobKey))), "job 0: s_item_err_disable_job");
        record.JobGroup = 10;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.4" });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((2, t.Common(InventoryController.ExpiredKey))), "IsExpired is expiry <= now");
        model.Player.Name = "Tester";
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.3" });
        Assert.That(sent.Count, Is.EqualTo(2), "binds on use: the box first, no send");
        var bind = shownBoxes.Last();
        Assert.That((bind.Type, bind.Extra, bind.ItemUid, bind.Args.Count), Is.EqualTo((0x11, InventoryController.BindOnUseBox, 23L, 0)));
        Assert.That(bind.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(InventoryController.BindOnUseKey), "Tester")));
        Assert.That(bind.ItemEntry?.Item?.Uid, Is.EqualTo(23L));
        Assert.That(c.ConfirmBindUse(23), Is.True);
        Assert.That(sent.Last(), Is.EqualTo((23L, "")), "the yes uses it with bConfirmed: sent");
        Assert.That(shownBoxes.Last(), Is.SameAs(bind), "no second box");
        Assert.That(c.ConfirmBindUse(99), Is.False, "an item the inventory no longer has: the handler's 0");
        var notices = new List<string>(); c.SystemNotice += notices.Add;
        record.Level = 0;
        Assert.That(c.ConfirmBindUse(23), Is.True);
        record.Level = 50;
        Assert.That((sent.Count, notices.LastOrDefault()), Is.EqualTo((3, InventoryController.UseLevelKey)),
            "CanUseItem again on the yes: its level check is a system notice (unit_140d1ae30:461)");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.2" });
        Assert.That((sent.Count, raised.Last()), Is.EqualTo((3, "notifySlotUse")), "a function with its own handler: raised");
        c.LocalPlayerDead = () => true;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.0" });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((3, t.Common(MyInfoController.DeadKey))), "dead: box 66, no send (inventory.cpp:1211)");
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.1" });
        Assert.That((sent.Count, boxes.Last()), Is.EqualTo((3, t.Common(InventoryController.ExpiredKey))),
            "CanUseItem's expiry (:430) comes before RequestUseItem's dead check");
        int raisedCount = raised.Count;
        c.OnCallback("notifySlotUse", new object[] { "InventoryDialog.2" });
        Assert.That(raised.Count, Is.EqualTo(raisedCount + 1), "dead: an OpenItemBox item still reaches its own handler");
        var box = c.FindItem(c.View.ItemAt(c.View.Tab, 2).Uid);
        Assert.That((c.RequestUseItem(box, "x"), sent.Last()), Is.EqualTo((true, (box.Uid, "x"))),
            "dead: RequestUseItem skips the dead check for an OpenItemBox function (checkState 0)");
        Assert.That(InventoryController.NoStateCheckFunctions, Is.EquivalentTo(new[] { "OpenItemBox", "OpenItemBoxLullu", "OpenItemBoxLulluSimple" }),
            "RequestUseItem's checkState 0 functions (inventory.cpp:1205-1207)");
        c.LocalPlayerDead = () => false;
        // the window closed while the box is up: its yes still uses the item (the client's goes through the global
        // inventory, uimessagebox.cpp:1868; the HUD keeps this controller for it)
        h.Unload();
        Assert.That(c.ConfirmBindUse(23), Is.True);
        Assert.That((sent.Count, sent.Last()), Is.EqualTo((5, (23L, ""))), "the yes after the window closed: sent");
    }

    [Test]
    [GameData]
    public void ThePreviewActionIsOnTheShiftKeys()
    {
        var keys = new KeyTable(Packs(), "en");
        keys.LoadDefaultKeys();
        Assert.That(keys.KeysOfAction(0x49406).OrderBy(k => k), Is.EqualTo(new[] { 42, 54 }), "defaultkey.xml: DIK_LSHIFT, DIK_RSHIFT");
        Assert.That(keys.KeysOfAction(0), Is.Empty);
    }

    /// <summary>
    /// The inventory closed while an item tooltip shows: the dialog's movie leaves the stage on unload (UISwfEntity::Unload,
    /// uiswfentity.cpp:241, unloads the Loader that holds it), and the removedFromStage down its display tree makes the
    /// movie's TooltipManager destroy every tooltip of the removed elements (appendMouseEvent's REMOVED_FROM_STAGE
    /// listener → handleRemovedFromStage → destroyTooltipByOwner), so the run's tooltip movie holds none of them.
    /// </summary>
    [Test]
    [GameData]
    public void ClosingTheWindowDestroysTheItemTooltip()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[] { new EquipItem { Id = 15300001, Uid = 11, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        // the run's tooltip movie (GFxManager::FindMovie(5))
        var tc = new TooltipController();
        var (trt, tp) = src.Open(tc.Movie, r => r.Budget = 20_000_000);
        tp.StageW = 1280; tp.StageH = 720;
        var th = new UiHost(tp, tc, NewModel());
        Assert.That(th.Load(), Is.True, "tooltip movie: " + string.Join("; ", trt.Errors));
        for (int i = 0; i < 5; i++) tp.Tick();
        UiHost.Tooltips = tc;
        try
        {
            var (h, c, _) = Load(model, book);
            h.Set(h.Child("m_tab"), "selectedIndex", c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == 1).i);
            for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
            Assert.That(c.GetSlotTooltip("InventoryDialog.0")["tooltip"], Is.EqualTo("export_common_tooltip_kindsItem"), "the slot has an item tooltip");
            // hover the slot as the HUD's shot does (HudScene.DragStep: SlotPoint finds the display object by its binding)
            AsDisplayObject Slot()
            {
                var queue = new Queue<AsDisplayObject>();
                foreach (var k in (h.Player.Stage as AsContainer).Children) queue.Enqueue(k);
                while (queue.Count > 0)
                {
                    var d = queue.Dequeue();
                    if (d != h.Player.Stage && Rt.ToString(h.Get(d, "binding")) == "InventoryDialog.0") return d;
                    if (d is AsContainer cc) foreach (var k in cc.Children) queue.Enqueue(k);
                }
                return null;
            }
            var slot = Slot();
            Assert.That(slot, Is.Not.Null, "the slot bound InventoryDialog.0");
            var b = slot.GetBounds(null);
            (double, double)? pt = null;
            for (double y = b.Y; y < b.Y + b.H && pt == null; y += 2)
                for (double x = b.X; x < b.X + b.W && pt == null; x += 2)
                    for (var t = (AsDisplayObject)h.Player.MouseTarget(x, y); t != null; t = t.Parent)
                        if (t == slot) { pt = (x, y); break; }
            Assert.That(pt, Is.Not.Null, "a point on the slot");
            h.Player.MouseMove(pt.Value.Item1, pt.Value.Item2);
            for (int i = 0; i < 3; i++) { h.Player.Tick(); tp.Tick(); }
            Assert.That(tc.Open, Is.Not.Empty, "the hovered item's tooltip is shown");
            h.Unload();      // the HUD's close: Host.Unload once the dialog is unloaded
            Assert.That(tc.Open, Is.Empty, "the movie leaving the stage destroyed its tooltips");
        }
        finally { UiHost.Tooltips = null; }
    }

    [Test]
    [GameData]
    public void AWornItemDroppedOnTheBagSwapsOrTakesItOff()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var t = model.Tables;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[]
        {
            new EquipItem { Id = 13000001, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = 11400001, Uid = 31, InventorySlot = 1, Amount = 1, Rarity = 1 },
        }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        var wornRecord = new EquipItem { Id = 13000001, Uid = 2, Slot = EquipSlot.RH, Rarity = 1 };
        var worn = InventoryController.ToItem(wornRecord, t.Items);
        int group = t.ItemModels.Get(worn.Data.ItemPreset).FirstSlotType;
        var equips = new EquipSlots { Worn = n => n == "MyPcInfoDialog.Equip.5" ? (worn, (int)wornRecord.Slot, 0) : null };
        var unequipped = equips.Unequipped;
        h.DragSlots.Add(equips);
        h.DragSlots.Add(new OtherSlots());
        var equipped = new List<(long, byte, byte)>(); c.View.RequestEquip = (u, s, m) => equipped.Add((u, s, m));
        var raised = new List<string>(); c.Button += raised.Add;
        int gear = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == 1).i;
        h.Set(h.Child("m_tab"), "selectedIndex", gear);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }

        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "MyPcInfoDialog.Equip.5", "InventoryDialog.0" });
        Assert.That(equipped, Is.EqualTo(new[] { (30L, (byte)group, (byte)0) }), "the cell's item has the worn item's group: put on at that slot, the bag's kind");
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "MyPcInfoDialog.Equip.5", "InventoryDialog.1" });
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "MyPcInfoDialog.Equip.5", "InventoryDialog.7" });
        Assert.That((equipped.Count, unequipped), Is.EqualTo((1, new List<long> { 2, 2 })), "another item or an empty cell: taken off");
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "MyPcInfoDialog.Equip.4", "InventoryDialog.0" });
        Assert.That((equipped.Count, unequipped.Count, raised.Count), Is.EqualTo((1, 2, 0)), "an empty equip slot: nothing");
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "QuickSlot.1", "InventoryDialog.7" });
        Assert.That((unequipped.Count, raised.Count), Is.EqualTo((2, 0)), "another kind of slot: its own vfunc_10 (invenslot.cpp:1288), nothing raised");
        int other = c.Tabs.Select((x, i) => (x, i)).First(x => x.x.Tab == 3).i;
        h.Set(h.Child("m_tab"), "selectedIndex", other);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "MyPcInfoDialog.Equip.5", "InventoryDialog.0" });
        Assert.That(unequipped.Count, Is.EqualTo(2), "another tab shown: nothing");
    }

    /// <summary>A character window's equip slots, "MyPcInfoDialog.Equip.N", with the worn items given.</summary>
    sealed class EquipSlots : IEquipSlotOwner
    {
        public Func<string, (Item Item, int Slot, int Kind)?> Worn = _ => null;
        public readonly List<long> Unequipped = new();
        public bool IsDragSlot(string name) => IsEquipSlot(name);
        public bool IsEquipSlot(string name) => name.StartsWith("MyPcInfoDialog.Equip.", StringComparison.Ordinal);
        public (Item Item, int Slot, int Kind)? WornSlot(string name) => Worn(name);
        public void RequestUnequip(Item item) => Unequipped.Add(item.Uid);
        public void RefreshSlot(string name) { }
        public void SlotDropUnresolved(string name) { }
    }

    /// <summary>A drag slot of another kind ("QuickSlot.1").</summary>
    sealed class OtherSlots : IDragSlotOwner
    {
        public bool IsDragSlot(string name) => name == "QuickSlot.1";
        public void RefreshSlot(string name) { }
        public void SlotDropUnresolved(string name) { }
    }

    [Test]
    [GameData]
    public void CallAirTaxiOpensTheWorldMapAndRecallPartyDoesNothingNeitherSends()
    {
        // CallAirTaxi (@0x140d24e10): OpenDialog(0x4e42) when closed, 1; RecallParty (@0x140d1df70): 1 and nothing
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var d = model.Tables.Items.Get(20300327);
        var (savedName, savedArgs) = (d.FunctionName, d.FunctionArgs.ToList());
        try
        {
            var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
            book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20300327, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            var (h, c, _) = Load(model, book);
            c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
            var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
            var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
            int maps = 0; c.CallAirTaxi = () => maps++;
            var raised = new List<string>(); c.Button += raised.Add;                // an unported own-use function is raised
            d.FunctionName = "CallAirTaxi";
            Assert.That(c.UseItem(c.FindItem(30), true), Is.True);
            Assert.That((maps, sent.Count, boxes.Count, raised.Count), Is.EqualTo((1, 0, 0, 0)), "the world map opens, nothing sent");
            d.FunctionName = "RecallParty";
            Assert.That(c.UseItem(c.FindItem(30), true), Is.True);
            Assert.That((maps, sent.Count, boxes.Count, raised.Count), Is.EqualTo((1, 0, 0, 0)), "nothing at all, not raised as unported");
        }
        finally { d.FunctionName = savedName; d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(savedArgs); }
    }

    [Test]
    [GameData]
    public void RecallGuildGoesToItsOwnHandlerNotTheUnportedRaise()
    {
        // RecallGuild (@0x140d226b0): its checks and StateRecall; UseItem returns its result. Unset: raised as unported.
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var d = model.Tables.Items.Get(20300327);
        var (savedName, savedArgs) = (d.FunctionName, d.FunctionArgs.ToList());
        try
        {
            var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
            book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20300327, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            var (h, c, _) = Load(model, book);
            c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
            var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
            var raised = new List<string>(); c.Button += raised.Add;
            var recalls = new List<long>(); bool answer = false;
            c.RecallGuild = item => { recalls.Add(item.Uid); return answer; };
            d.FunctionName = "RecallGuild";
            Assert.That(c.UseItem(c.FindItem(30), true), Is.False, "the handler's refusal is UseItem's result");
            answer = true;
            Assert.That(c.UseItem(c.FindItem(30), true), Is.True);
            Assert.That((recalls.Count, recalls[0], sent.Count, raised.Count), Is.EqualTo((2, 30L, 0, 0)), "no plain use, not raised");
            d.FunctionName = "RecallWedding";
            Assert.That(c.UseItem(c.FindItem(30), true), Is.True);
            Assert.That((recalls.Count, sent.Count, raised.Count), Is.EqualTo((2, 0, 1)), "the wedding recall stays raised");
        }
        finally { d.FunctionName = savedName; d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(savedArgs); }
    }

    [Test]
    [GameData]
    public void TheCashCallItemsStopAtTheirRefusalBeforeTheUnportedRaise()
    {
        // CallMedic @0x140d24da0, CallBlackMarket @0x140d24d30, OpenBank @0x140d24cc0: the checks run, a refusal shows its
        // string or starts the call, and the item function returns 1 either way. Neither is raised or sent by the use itself (the call's
        // state sends the use at its end).
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var d = model.Tables.Items.Get(20300327);
        var (savedName, savedArgs) = (d.FunctionName, d.FunctionArgs.ToList());
        try
        {
            var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
            book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20300327, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            var (h, c, _) = Load(model, book);
            c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
            var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
            var raised = new List<string>(); c.Button += raised.Add;
            var asked = new List<string>(); var uids = new List<long>();
            c.CashCallUse = (fn, uid) => { asked.Add(fn); uids.Add(uid); return true; };
            foreach (var fn in new[] { "CallMedic", "CallBlackMarket", "OpenBank" })
            {
                d.FunctionName = fn;
                Assert.That(c.UseItem(c.FindItem(30), true), Is.True, fn + ": the item function returns 1");
                Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), fn + ": the use is not raised or sent");
            }
            Assert.That(asked, Is.EqualTo(new[] { "CallMedic", "CallBlackMarket", "OpenBank" }));
            Assert.That(uids, Is.EqualTo(new long[] { 30, 30, 30 }), "the item's uid goes to the call (m_n30)");
            c.CashCallUse = null; d.FunctionName = "OpenBank";
            c.UseItem(c.FindItem(30), true);
            Assert.That(sent.Count + raised.Count, Is.GreaterThan(0), "without the call wired the use goes on as for any item");
            d.FunctionName = "RecallWedding"; asked.Clear();
            c.UseItem(c.FindItem(30), true);
            Assert.That(asked, Is.Empty, "other items never ask the call check");
        }
        finally { d.FunctionName = savedName; d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(savedArgs); }
    }

    [Test]
    [GameData]
    public void AnOpenItemBoxAsksThenOpensOnlyOnTheServerAnswer()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var d = model.Tables.Items.Get(20300327);
        var saved = d.FunctionArgs.ToList();
        try
        {
            d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(new[] { "0", "0", "0", "0", "1" });
            var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
            book.Apply(new ItemMessage.LoadTab(2, new[]
            {
                new EquipItem { Id = 20300327, Uid = 30, InventorySlot = 0, Amount = 5, Rarity = 1 },
            }));
            var (h, c, _) = Load(model, book);
            var record = new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
            c.Wearer = () => record;
            var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
            var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
            var multi = new List<(int, int, string, int)>(); c.OpenMultiBox = (id, r, a, n) => multi.Add((id, r, a, n));
            var item = c.FindItem(30);

            Assert.That(c.UseItem(item, true), Is.True);
            Assert.That((boxes.Count, boxes[0].Type, sent.Count), Is.EqualTo((1, 0x1a, 0)), "the confirm box, nothing sent yet");
            Assert.That(boxes[0].ItemUid, Is.EqualTo(30L));
            boxes[0].Callback(1, boxes[0]);
            Assert.That((boxes.Count, sent.Count), Is.EqualTo((1, 0)), "the other button does nothing");
            boxes[0].Callback(0, boxes[0]);
            Assert.That((boxes.Count, boxes[1].Type, sent.Count), Is.EqualTo((2, 0x29, 0)), "five in the bag: the count box, still nothing sent");
            boxes[1].ClickedTag = "x,1";
            boxes[1].Callback(0, boxes[1]);
            Assert.That(sent, Is.EqualTo(new[] { (30L, "") }), "a count of 1 is the plain use");
            boxes[1].ClickedTag = "x,3";
            boxes[1].Callback(0, boxes[1]);
            Assert.That((multi, sent.Count), Is.EqualTo((new[] { (20300327, 1, "", 3) }, 1)), "more than one: the multi open window, no send");
            boxes[1].ClickedTag = "x,5000";
            boxes[1].Callback(0, boxes[1]);
            Assert.That(multi.Last().Item4, Is.EqualTo(model.Tables.ItemBoxMultiOpenLimitCount), "the count is clamped to the limit");
            boxes[1].ClickedTag = "3";
            boxes[1].Callback(0, boxes[1]);
            Assert.That(multi.Count, Is.EqualTo(2), "a tag of one field is ignored");

            d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(new[] { "0", "0", "0", "0", "9" });
            int before = boxes.Count;
            Assert.That(c.UseItem(item, true), Is.False);
            Assert.That((boxes.Count, boxes.Last().Type, sent.Count), Is.EqualTo((before + 1, 0, 1)), "more than the bag holds: a notice box, nothing sent");
        }
        finally { d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(saved); }
    }

    /// <summary>OpenItemBoxContents @0x140d1d3f0: the KMS client counts the stacks like the clicked one and starts at all of them, the GMS2
    /// client counts every box of the id and starts at one.</summary>
    [Test]
    [GameData]
    public void TheBoxCountQuestionStartsAsEachClientDoes()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        bool global = model.Tables.Items.Get(20300327).Gms2 != null;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, new[]
        {
            new EquipItem { Id = 20300327, Uid = 30, InventorySlot = 0, Amount = 5, Rarity = 1 },
            new EquipItem { Id = 20300327, Uid = 31, InventorySlot = 1, Amount = 2, Rarity = 1 },
            new EquipItem { Id = 20300327, Uid = 32, InventorySlot = 2, Amount = 3, Rarity = 2 },
        }));
        var (_, c, _) = Load(model, book);
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.OpenItemBoxContents(c.FindItem(31), "");
        Assert.That((boxes.Count, boxes[0].Type), Is.EqualTo((1, 0x29)));
        Assert.That((boxes[0].ItemEntry.Count, boxes[0].ItemEntry.Max), Is.EqualTo(global ? (1, 10) : (4, 4)));
    }

    [Test]
    [GameData]
    public void ASelectItemBoxOpensItsDialogOnce()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        int id = Enumerable.Range(20300000, 3000).FirstOrDefault(i => model.Tables.Items.Get(i)?.FunctionName == "SelectItemBox");
        if (id == 0) Assert.Ignore("no SelectItemBox item in this data");
        book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = id, Uid = 31, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        var opened = new List<long>(); bool open = false;
        c.OpenSelectBox = i => { opened.Add(i.Uid); open = true; };
        c.SelectBoxOpen = () => open;
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        c.UseItem(c.FindItem(31), true);
        c.UseItem(c.FindItem(31), true);
        Assert.That((opened, sent.Count), Is.EqualTo((new[] { 31L }, 0)), "opened once, nothing sent by the open");
    }

    [Test]
    [GameData]
    public void ABlueprintWithAUgcUidAsksBeforeItIsOpened()
    {
        // BlueprintImport @0x140d1f6d0 (unit_140d1ae30_itemfunctiondispatch.cpp:982-1022): a ugc uid != 0 shows box 0x11 answered by FUN_140ee8000; uid 0 with look state 2 opens the item rename box
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        int id = Enumerable.Range(20000000, 40000000).FirstOrDefault(i => model.Tables.Items.Get(i)?.FunctionName == "BlueprintImport");
        if (id == 0) Assert.Ignore("no BlueprintImport item in this data");
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] {
            new EquipItem { Id = id, Uid = 41, InventorySlot = 0, Amount = 1, Rarity = 1, HasUgc = true, Ugc = new UgcLook { Uid = 5 } },
            new EquipItem { Id = id, Uid = 42, InventorySlot = 1, Amount = 1, Rarity = 1, HasUgc = true, Ugc = new UgcLook { Uid = 0 } },
            new EquipItem { Id = id, Uid = 43, InventorySlot = 2, Amount = 1, Rarity = 1, HasUgc = true, Ugc = new UgcLook { Uid = 0, State = 2 } } }));
        var (h, c, _) = Load(model, book);
        var shown = new List<MessageBoxData>(); c.ShowBox = shown.Add;
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;
        c.UseItem(c.FindItem(42), true);
        Assert.That((shown.Count, raised.Count), Is.EqualTo((0, 1)), "uid 0 stays with the own-use list while the bill is not wired");
        var answers = new List<(int, long)>();
        c.BlueprintOpenAnswer = (a, u) => { answers.Add((a, u)); return true; };
        c.UseItem(c.FindItem(42), true);
        Assert.That((shown.Count, raised.Count), Is.EqualTo((0, 2)), "uid 0, state 0: nothing opens while no create dialog is wired");
        Assert.That(c.UseItem(c.FindItem(41), true), Is.True);
        Assert.That(sent, Is.Empty, "the box asks first");
        var box = shown.Single();
        Assert.That((box.Type, box.ItemUid, box.Extra), Is.EqualTo((0x11, 41L, InventoryController.UseFunctionItemTag)));
        Assert.That(box.EnterAllowed, Is.False);   // FUN_141a024a0(0) (:1015)
        box.InvokeCallback(0, box);
        Assert.That(answers, Is.EqualTo(new[] { (0, 41L) }));
        // uid 0 with the look's state 2 (CItemUgc::FUN_1406321d0 → CUgcItemLook::FUN_140893520, ugcdef.cpp:1578): the item rename box (FUN_141405440, :993)
        Assert.That(c.UseItem(c.FindItem(43), true), Is.True);
        var rename = shown.Last();
        Assert.That((shown.Count, raised.Count), Is.EqualTo((2, 2)));
        Assert.That((rename.Type, rename.Msg, rename.ArgLong(0, 0)), Is.EqualTo((10, model.Tables.Common(InventoryController.ItemRenameTextId), 43L)));
        Assert.That(sent, Is.Empty, "the box sends the rename, not a use");
    }

    [Test]
    [GameData]
    public void ABlueprintWithoutAUgcUidOpensTheBlueprintCreateDialog()
    {
        // BlueprintImport @0x140d1f6d0 (unit_140d1ae30_itemfunctiondispatch.cpp:997-1002): uid 0 with look state != 2 opens
        // UIItemBlueprintCreateDialog 0x4f7b through OpenForItem (@0x140c36fe0); state 2 still opens the rename box (:993)
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        int id = Enumerable.Range(20000000, 40000000).FirstOrDefault(i => model.Tables.Items.Get(i)?.FunctionName == "BlueprintImport");
        if (id == 0) Assert.Ignore("no BlueprintImport item in this data");
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] {
            new EquipItem { Id = id, Uid = 42, InventorySlot = 0, Amount = 1, Rarity = 1, HasUgc = true, Ugc = new UgcLook { Uid = 0 } },
            new EquipItem { Id = id, Uid = 43, InventorySlot = 1, Amount = 1, Rarity = 1, HasUgc = true, Ugc = new UgcLook { Uid = 0, State = 2 } } }));
        var (h, c, _) = Load(model, book);
        var shown = new List<MessageBoxData>(); c.ShowBox = shown.Add;
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var raised = new List<string>(); c.Button += raised.Add;
        var opened = new List<long>();
        c.BlueprintOpenAnswer = (a, u) => true;
        c.OpenBlueprintCreate = opened.Add;
        Assert.That(c.UseItem(c.FindItem(42), true), Is.True);
        Assert.That(opened, Is.EqualTo(new[] { 42L }));
        Assert.That((shown.Count, raised.Count, sent.Count), Is.EqualTo((0, 0, 0)), "no box, no slot-use event, no RequestUse");
        Assert.That(c.UseItem(c.FindItem(43), true), Is.True);
        Assert.That(opened, Is.EqualTo(new[] { 42L }), "state 2 renames instead");
        Assert.That(shown.Single().Type, Is.EqualTo(10));
    }

    // ---- the bag expand (vfunc_28 "onClickSlotExpand" :959, RequestExpandSlots :1874) and the answers (OnItemInventory :2973) ----

    [Test]
    [GameData]
    public void ItemErrorX22OpensTheMeretPurchaseDialogAndNothingElse()
    {
        var t = NewModel().Tables;
        var boxes = new List<string>(); var notices = new List<string>(); int purchase = 0;
        string Show(int code) => InventoryController.ShowAnswer(Ms2.Net.Packets.ItemInventoryAnswer.Error(code, 0, 0), t, boxes.Add, notices.Add, () => purchase++);

        // OnItemInventory mode 0xd, error 0x22: CUIService::FUN_141add1f0 (scenestategame.cpp:2989-2991), no text of its own
        Assert.That(Show(0x22), Is.Empty);
        Assert.That((purchase, boxes.Count, notices.Count), Is.EqualTo((1, 0, 0)));
        // the box and notice answers beside it do not open it
        Assert.That(Show(0xc), Is.EqualTo(t.Common(0xeb)));
        Assert.That(Show(0xd), Is.EqualTo(t.Common(0x43)));
        Assert.That((purchase, boxes, notices), Is.EqualTo((1, new[] { t.Common(0xeb) }, new[] { t.Common(0x43) })));
    }

    [Test]
    [GameData]
    public void TheExpandButtonAsksWithThePriceAndSendsOnlyWithTheMerets()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c, book) = Load(model);
        c.BaseSlots = _ => 48; c.MaxSlots = _ => 36;
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var sent = new List<int>(); c.View.RequestExpand = sent.Add;
        int purchase = 0; c.MeretPurchase = () => purchase++;
        var raised = new List<string>(); c.Button += raised.Add;

        Assert.That(c.OnCallback("onClickSlotExpand", new object[] { "Equip" }), Is.True);
        Assert.That(raised, Is.Empty, "the dialog answers it itself");
        var box = boxes.Single();
        Assert.That((box.Type, box.Extra), Is.EqualTo((1, InventoryController.ExpandSlotBox)));
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common(0x266), model.Tables.InventoryExpandPrice1Row, "Equip", 6)));
        Assert.That(box.Msg, Does.Contain(model.Tables.InventoryExpandPrice1Row.ToString()), "the price is in the text");

        box.Callback(1, box);
        Assert.That((sent.Count, purchase), Is.EqualTo((0, 0)), "no: nothing");
        c.MeratBalance = () => model.Tables.InventoryExpandPrice1Row - 1;
        box.Callback(0, box);
        Assert.That((sent.Count, purchase), Is.EqualTo((0, 1)), "too few merets: the purchase dialog, nothing sent");
        c.MeratBalance = () => model.Tables.InventoryExpandPrice1Row;
        box.Callback(0, box);
        Assert.That(sent, Is.EqualTo(new[] { 0 }), "the shown tab");

        // the tab at its most extra slots: box BlockFormat(0x267), no ask
        book.Apply(new ItemMessage.ExpandCount(0, 36));
        boxes.Clear();
        c.OnCallback("onClickSlotExpand", new object[] { "Equip" });
        Assert.That((boxes.Single().Type, boxes.Single().Extra, boxes.Single().Msg), Is.EqualTo((0, "", model.Tables.Common(0x267))));
    }

    [Test]
    [GameData]
    public void TheExpandPriceIsTheConstantsRow()
    {
        Packs();
        var t = NewModel().Tables;
        Assert.That(t.InventoryExpandPrice1Row, Is.GreaterThan(0));
        TestContext.WriteLine($"InventoryExpandPrice1Row {t.InventoryExpandPrice1Row}");
    }

    [Test]
    [GameData]
    public void EveryAnswerHasTheClientsText()
    {
        Packs();
        var t = NewModel().Tables;
        int item = Enumerable.Range(20000000, 100000).First(i => !string.IsNullOrEmpty(t.ItemName(i)));
        foreach (int code in new[] { 0xc, 0xd, 0x1f, 0x23, 0x24, 0x25, 0x26, 0x28, 0x29, 0x2a, 17 })
        {
            var a = ItemInventoryAnswer.Error(code, item, 3);
            string text = InventoryController.AnswerText(a, t);
            TestContext.WriteLine($"0x{code:x}: {a.Kind} {text}");
            if (a.Kind == ItemAnswerKind.BoxKey)
            {
                // GetStringCommonByKey: GMS2's common strings have no s_item_err_Invalid_slot_codi, so its box is empty there
                Assert.That(text, Is.EqualTo(t.Common(a.Key) ?? ""), $"code 0x{code:x}");
                if (text.Length == 0) TestContext.WriteLine($"  this data has no {a.Key}");
                continue;
            }
            Assert.That(text, Is.Not.Empty, $"code 0x{code:x}");
            Assert.That(text, Does.Not.Contain("{"), $"code 0x{code:x} is formatted");
        }
        Assert.That(InventoryController.AnswerText(ItemInventoryAnswer.Error(0x28, item, 3), t), Does.Contain(t.ItemName(item)));
        Assert.That(InventoryController.AnswerText(ItemInventoryAnswer.Error(17, item, 3), t), Does.Contain("17"));
        Assert.That(InventoryController.AnswerText(ItemInventoryAnswer.ExpandDone, t), Is.EqualTo(t.Common(0x2a2)));
        Assert.That(InventoryController.AnswerText(ItemInventoryAnswer.Error(0x22, item, 3), t), Is.Empty, "the purchase dialog has no text");
        Assert.That(InventoryController.AnswerIsBox(ItemInventoryAnswer.Error(0xd, 0, 0)), Is.False);
        Assert.That(InventoryController.AnswerIsBox(ItemInventoryAnswer.Error(0x29, 0, 0)), Is.False);
        Assert.That(InventoryController.AnswerIsBox(ItemInventoryAnswer.Error(0x28, 0, 0)), Is.True);
    }

    // ---- an item dragged off the bag (SlotDragEnd's FUN_1422aeed0(2), InvenSlot::vfunc_17 / vfunc_26, FUN_14140c4d0) ----

    /// <summary>A stackable item of the data that no rule of vfunc_26 other than the transfer refuses, in tab 2.</summary>
    static int Droppable(UiModel model) => Enumerable.Range(20000000, 1000000).FirstOrDefault(i => model.Tables.Items.Get(i) is { } d
        && d.SlotMax > 1 && !d.IsPetItem && !d.IsScoreItem && d.Gms2 is not { DisableDrop: true } && !d.IsPetExp
        && !string.IsNullOrEmpty(model.Tables.ItemName(i)));

    static (UiHost, InventoryController) DragBag(UiModel model, params EquipItem[] items) => DragBag(model, 48, items);

    static (UiHost, InventoryController) DragBag(UiModel model, int slots, params EquipItem[] items)
    {
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => slots };
        book.Apply(new ItemMessage.LoadTab(2, items));
        var (h, c, _) = Load(model, book);
        Assert.That(c.ShowTab(2), Is.True);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        return (h, c);
    }

    /// <summary>A bag item; the drop asks for rule bit 4 in the KMS client and bit 2 in the GMS2 client, so it has both.</summary>
    static EquipItem Bag(int id, long uid, short slot, int amount, int rule = 6) =>
        new() { Id = id, Uid = uid, InventorySlot = slot, Amount = amount, Rarity = 1, Transfer = { Rule = rule } };

    [Test]
    [GameData]
    public void ADragThatEndsOverTheUiReturnsTheItem()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var (h, c) = DragBag(model, Bag(id, 50, 0, 1));
        var drops = new List<(long, int)>(); c.View.RequestDrop = (u, n) => drops.Add((u, n));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.CursorOverUi = () => true;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That((drops.Count, boxes.Count), Is.EqualTo((0, 0)));
        c.CursorOverUi = () => false;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That(drops, Is.EqualTo(new[] { (50L, 1) }), "over the world: one item goes at once");
        Assert.That(boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void AStackDroppedOnTheGroundAsksTheCountAndTheBoxSendsIt()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var (h, c) = DragBag(model, Bag(id, 51, 0, 5));
        var drops = new List<(long, int)>(); c.View.RequestDrop = (u, n) => drops.Add((u, n));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var notices = new List<string>(); c.NoticeText += notices.Add;
        c.CursorOverUi = () => false;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That(drops, Is.Empty, "the box asks first");
        var box = boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.InputType, box.InputDefault), Is.EqualTo((0xd, InventoryController.DropBox, 51L, 1, "5")));
        Assert.That(box.Msg, Is.EqualTo(model.Tables.Common("s_msg_item_drop")));
        Assert.That(box.InputMaxChars, Is.EqualTo(model.Tables.Items.Get(id).SlotMax.ToString().Length), "as many digits as the slot max");

        var mb = new MessageBoxController { DropItem = c.ConfirmDrop, data = box };
        Assert.That(mb.HandleArgTag(0, "drop,3"), Is.True);
        Assert.That(drops, Is.EqualTo(new[] { (51L, 3) }));
        mb.HandleArgTag(0, "drop,9");
        Assert.That(drops.Count, Is.EqualTo(1), "more than the stack: the count notice, nothing sent");
        Assert.That(notices, Has.Count.EqualTo(1));
        mb.HandleArgTag(1, "drop,2");
        Assert.That(drops.Count, Is.EqualTo(1), "the other button: nothing");
        mb.HandlePlainTag(0, "drop");
        Assert.That(drops.Last(), Is.EqualTo((51L, 1)), "the plain tag drops one");
    }

    /// <summary>
    /// The global inventory's equip request (<see cref="InventoryEquip"/>, RequestEquipItem inventory.cpp:1236) with no bag
    /// dialog: 1 when sent or when the bind box is shown, 0 and nothing sent when refused; the bind box's answer
    /// (HandleUseBindEquipItemButton, uimessagebox.cpp:1885) passes on nResult, 0 for the no, for the auto-equip's pending
    /// item.
    /// </summary>
    [Test]
    [GameData]
    public void TheGlobalEquipRequestAsksWithoutTheBagDialog()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        model.Player.Name = "Tester";
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[]
        {
            new EquipItem { Id = 11400001, Uid = 11, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = 11400001, Uid = 14, InventorySlot = 1, Amount = 1, Rarity = 1, Transfer = { Rule = 8 } }, // binds on equip
        }));
        var view = new InventoryView(book) { ServerTime = () => 1000 };
        var sent = new List<(long, byte, byte)>(); view.RequestEquip = (u, s, m) => sent.Add((u, s, m));
        var record = new PcInfo { Level = 50, JobGroup = 10, Equips = new List<EquipItem>() };
        var boxes = new List<MessageBoxData>();
        bool dead = false;
        var eq = new InventoryEquip { Model = () => model, View = () => view, Wearer = () => record, LocalPlayerDead = () => dead, ShowBox = boxes.Add };
        var t = model.Tables;
        Item Bag(long uid) => InventoryController.ToItem(view.FindByUid(uid), t.Items);
        byte slot = (byte)t.ItemModels.Get(t.Items.Get(11400001).ItemPreset).FirstSlotType;

        Assert.That(eq.RequestEquipItem(Bag(11), 0, 0), Is.EqualTo(1), "sent: 1");
        Assert.That(sent, Is.EqualTo(new[] { (11L, slot, (byte)0) }));
        record.Level = 0;
        Assert.That(eq.RequestEquipItem(Bag(11), 0, 0), Is.EqualTo(0), "the level refused: 0");
        Assert.That((sent.Count, boxes.Last().Msg), Is.EqualTo((1, t.Common(InventoryController.LowLevelKey))), "box 224, nothing sent");
        record.Level = 50;
        dead = true;
        Assert.That((eq.RequestEquipItem(Bag(11), 0, 0), sent.Count), Is.EqualTo((0, 1)), "dead: 0, nothing sent");
        dead = false;
        model.HasLocalPlayer = false;
        Assert.That((eq.RequestEquipItem(Bag(11), 0, 0), sent.Count), Is.EqualTo((0, 1)), "no local player: 0, nothing sent");
        model.HasLocalPlayer = true;
        Assert.That((eq.RequestEquipItem(null, 0, 0), sent.Count), Is.EqualTo((0, 1)), "no item: 0");

        Assert.That(eq.RequestEquipItem(Bag(14), 0, 0), Is.EqualTo(1), "the bind box shown: 1 (asked)");
        var bind = boxes.Last();
        Assert.That((sent.Count, bind.Extra, bind.ItemUid), Is.EqualTo((1, InventoryController.BindOnEquipBox, 14L)), "nothing sent before the yes");

        var answered = new List<(long, int)>();
        var mb = new MessageBoxController { UseBindEquipItem = eq.ConfirmBindEquip, BindEquipAnswered = (u, r) => answered.Add((u, r)), data = bind };
        Assert.That(mb.HandlePlainTag(1, InventoryController.BindOnEquipBox), Is.True);
        Assert.That((sent.Count, answered.Single()), Is.EqualTo((1, (14L, 0))), "the no: nothing sent, nResult 0");
        Assert.That(mb.HandlePlainTag(0, InventoryController.BindOnEquipBox), Is.True);
        Assert.That((sent.Last(), answered.Last()), Is.EqualTo(((14L, slot, (byte)0), (14L, 1))), "the yes: sent with the skip, nResult 1");
        record.Level = 0;
        mb.HandlePlainTag(0, InventoryController.BindOnEquipBox);
        Assert.That((sent.Count, answered.Last()), Is.EqualTo((2, (14L, 0))), "a refused yes: nothing sent, nResult 0");
        record.Level = 50;
        var gone = MessageBoxQueue.Create(0x11, "", null, InventoryController.BindOnEquipBox);
        gone.ItemUid = 99;
        var mb2 = new MessageBoxController { UseBindEquipItem = eq.ConfirmBindEquip, BindEquipAnswered = (u, r) => answered.Add((u, r)), data = gone };
        Assert.That(mb2.HandlePlainTag(0, InventoryController.BindOnEquipBox), Is.False, "the bag no longer has it: the handler's 0");
        Assert.That((sent.Count, answered.Count), Is.EqualTo((2, 3)), "and no pending test");
    }

    [Test]
    [GameData]
    public void AnItemThatCannotGoOnTheGroundAsksToDestroyIt()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var bound = Bag(id, 53, 1, 1);
        bound.Transfer.HasBinding = true; bound.Transfer.BindingId = 99; bound.Transfer.BindingName = "Owner";
        var (h, c) = DragBag(model, Bag(id, 52, 0, 2, rule: 0), bound);
        var drops = new List<(long, int)>(); c.View.RequestDrop = (u, n) => drops.Add((u, n));
        var destroyed = new List<long>(); c.View.RequestDestroy = destroyed.Add;
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.CursorOverUi = () => false;

        c.SlotDropUnresolved("InventoryDialog.0");
        var box = boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.EnterAllowed), Is.EqualTo((0x11, InventoryController.DestroyBox, 52L, false)));
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common(0xd8), model.Tables.ItemName(id))), "no other reason: 0xd8 with the name");
        c.SlotDropUnresolved("InventoryDialog.1");
        Assert.That(boxes[1].Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common(0xd9), "Owner")), "bound: 0xd9 with the owner");
        Assert.That(drops, Is.Empty);

        var mb = new MessageBoxController { DestroyItem = c.ConfirmDestroy, data = boxes[1] };
        mb.HandlePlainTag(1, "destroy_item");
        Assert.That(destroyed, Is.Empty, "the other button: nothing");
        Assert.That(mb.HandlePlainTag(0, "destroy_item"), Is.True);
        Assert.That(destroyed, Is.EqualTo(new[] { 53L }));
    }

    /// <summary>
    /// The destroy box (invenslot.cpp:1433-1488) puts the item's high option text (FUN_1409e4950, astooltip.cpp:5272) on a
    /// line before its reason when a random option is a high roll (:1474); an item without one shows the reason alone.
    /// KMS only: the GMS2 variation files have no highStat, so nothing is a high roll there.
    /// </summary>
    [Test]
    [GameData("kms")]
    public void TheDestroyBoxPutsAHighRollOptionLineFirst()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var opts = model.Tables.ItemOptions;
        ItemData chosen = null;
        int special = 0, value = 0;
        foreach (int id in new[] { 11300073, 11400073, 11500073, 11600073, 11700073, 15000073, 13200073, 11800073, 11900073, 12000073, 12100073, 12200073 })
        {
            var d = model.Tables.Items.Get(id);
            if (d == null || d.LevelLimit < 50) continue;
            for (int sp = 1; sp <= 80 && chosen == null; sp++)
            {
                var range = opts.RandomOptionRange(d, 5, -1, sp);
                if (range.Last > 0 && opts.IsHighRoll(d, 5, -1, sp, range.Last)) { chosen = d; special = sp; value = range.Last; }
            }
            if (chosen != null) break;
        }
        if (chosen == null) Assert.Ignore("no level 50+ weapon with a high roll special option in this data");

        EquipItem Weapon(long uid, short slot, int v)
        {
            var e = Bag(chosen.Id, uid, slot, 1, rule: 0);
            e.Rarity = 5;
            if (v != 0) e.Options.Special[2][special] = v;
            return e;
        }
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        int tab = chosen.Id / 10000000;
        book.Apply(new ItemMessage.LoadTab(tab, new[] { Weapon(70, 0, value), Weapon(71, 1, 0) }));
        var (h, c, _) = Load(model, book);
        Assert.That(c.ShowTab(tab), Is.True);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var drops = new List<(long, int)>(); c.View.RequestDrop = (u, n) => drops.Add((u, n));
        c.CursorOverUi = () => false;
        string reason = Ms2.Quest.ClientFormat.Format(model.Tables.Common(0xd8), model.Tables.ItemName(chosen.Id));

        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That((boxes.Count, drops.Count), Is.EqualTo((1, 0)), "the destroy box, no drop");
        var box = boxes[0];
        string high = ItemBreakManager.HighSaOptionText(c.FindItem(70), model);
        Assert.That(high, Is.Not.Null.And.Not.Empty);
        Assert.That((box.Type, box.Extra, box.ItemUid), Is.EqualTo((0x11, InventoryController.DestroyBox, 70L)));
        Assert.That(box.Msg, Is.EqualTo(high + "\n" + reason), "the high roll line, then the reason");

        c.SlotDropUnresolved("InventoryDialog.1");
        Assert.That(boxes[1].Msg, Is.EqualTo(reason), "no high roll: the reason alone");
        Assert.That(drops, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheDragOutRefusalsComeFirstInTheClientsOrder()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var (h, c) = DragBag(model, Bag(id, 54, 0, 1, rule: 0));
        var drops = new List<(long, int)>(); c.View.RequestDrop = (u, n) => drops.Add((u, n));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.CursorOverUi = () => false;
        c.LocalPlayerDead = () => true;
        c.IsSummoned = _ => true;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That(boxes.Single().Msg, Is.EqualTo(model.Tables.Common(0x42)), "dead first");
        c.LocalPlayerDead = () => false;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That(boxes[1].Msg, Is.EqualTo(model.Tables.Common(0x71)), "a summoned item before the destroy box");
        c.IsSummoned = _ => false;
        c.RideMaidUid = () => 54;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That(boxes[2].Msg, Is.EqualTo(model.Tables.Common(0x71)), "the ride's maid");
        c.RideMaidUid = () => 0;
        c.SlotDropUnresolved("InventoryDialog.0");
        Assert.That(boxes[3].Extra, Is.EqualTo(InventoryController.DestroyBox));
        Assert.That(drops, Is.Empty);
    }

    /// <summary>property@disableDrop of a GMS2 item file: refused before everything else, with s_item_err_drop and no destroy box
    /// (@0x140abacc0).</summary>
    [Test]
    [GameData]
    public void AnItemWhoseFileForbidsTheDropStaysInTheBag()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = DragBag(model);
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.CursorOverUi = () => false;
        c.LocalPlayerDead = () => true;
        int Drag(string forbid)
        {
            var env = System.Xml.Linq.XElement.Parse($"<environment><limit transferType=\"0\"/><property {forbid}/></environment>");
            var d = ItemData.Load(1, env, false);
            d.LoadGms2Rules(env, false, false);
            var it = Item.Create(d, 1);
            it.Record = Bag(1, 54, 0, 1);
            return c.CanDragOut(it);
        }
        Assert.That(Drag("disableDrop=\"1\""), Is.Zero);
        Assert.That(boxes.Single().Msg, Is.EqualTo(model.Tables.Common("s_item_err_drop")).And.Not.Empty);
        Assert.That(Drag("disableDrop=\"0\""), Is.Zero);
        Assert.That(boxes[1].Msg, Is.EqualTo(model.Tables.Common(0x42)), "the next refusal, the dead player's");
    }

    /// <summary>An item that gives a pet experience stays in the bag while the pet window is open, where it may be laid in: the KMS client
    /// knows it by its tag, the GMS2 client by its function (@0x140abacc0).</summary>
    [Test]
    [GameData]
    public void APetExperienceItemIsNotThrownAwayWhileThePetWindowIsOpen()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = DragBag(model);
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.LocalPlayerDead = () => false;
        c.FloorBelow = () => true;
        bool open = true;
        c.IsDialogOpen = id => open && id == InventoryController.PetDialogId;
        string refusal = model.Tables.Common("s_err_cannot_destroy_petsystem_opendialog");
        int Drag(bool gms2, string property, string function)
        {
            var env = System.Xml.Linq.XElement.Parse($"<environment><limit transferType=\"0\"/><property {property}/><function name=\"{function}\" parameter=\"100\"/></environment>");
            var d = ItemData.Load(1, env, false);
            if (gms2) d.LoadGms2Rules(env, false, false);
            var it = Item.Create(d, 1);
            it.Record = Bag(1, 54, 0, 1);
            boxes.Clear();
            return c.CanDragOut(it);
        }
        Assert.That(Drag(true, "", "AddPetEXP"), Is.Zero);
        Assert.That(boxes.Single().Msg, Is.EqualTo(refusal).And.Not.Empty);
        Assert.That(Drag(true, "", "Other"), Is.EqualTo(1), "another item of the GMS2 data");
        Assert.That(Drag(false, "", "AddPetEXP"), Is.EqualTo(1), "the KMS client does not look at the function");
        open = false;
        Assert.That(Drag(true, "", "AddPetEXP"), Is.EqualTo(1), "the pet window is closed");
    }

    /// <summary>A GMS2 item that cannot go on the ground asks to be destroyed, but one of the survival mode is refused silently
    /// (@0x140abacc0).</summary>
    [Test]
    [GameData]
    public void ASurvivalItemIsNotDestroyed()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, c) = DragBag(model);
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.LocalPlayerDead = () => false;
        int Drag(int survival)
        {
            var env = System.Xml.Linq.XElement.Parse("<environment><limit transferType=\"0\"/><property/></environment>");
            var d = ItemData.Load(1, env, false);
            d.LoadGms2Rules(env, false, false);
            d.Survival = survival;
            var it = Item.Create(d, 1);
            it.Record = Bag(1, 54, 0, 1);
            it.Record.Transfer = new ItemTransfer { HasBinding = true, BindingId = 7, BindingName = "x" };
            Assert.That(ItemTradeRules.CanDrop(it, id => model.Tables.Items.Get(id), 0), Is.False);
            return c.CanDragOut(it);
        }
        Assert.That(Drag(1), Is.Zero);
        Assert.That(boxes, Is.Empty);
        Assert.That(Drag(0), Is.Zero);
        Assert.That(boxes.Single().Extra, Is.EqualTo(InventoryController.DestroyBox));
    }

    // ---- the item search (OnItemSearch / Enter -> FUN_14199b800 -> FUN_14199c2b0, OnSearchTextChanged) ----

    /// <summary>Items of tab 2 (ids 20000000+) with names of their own, as many as asked; empty when the data has too few.</summary>
    static int[] Named(UiModel model, int n)
    {
        var t = new ItemTooltip(model, 0);
        var seen = new HashSet<string>(); var ids = new List<int>();
        for (int i = 20000000; i < 21000000 && ids.Count < n; i++)
        {
            if (model.Tables.Items.Get(i) is not { } d || d.IsPetItem || d.IsScoreItem) continue;
            string name = model.Tables.ItemName(i);
            if (string.IsNullOrEmpty(name) || name.Contains('?') || !seen.Add(name)) continue;
            ids.Add(i);
        }
        return ids.Count == n ? ids.ToArray() : Array.Empty<int>();
    }

    /// <summary>Every key typed looks at every item of the bag: a key costs what reading them costs, no string per item.</summary>
    [Test]
    [GameData]
    public void AKeyTypedInTheBagSearchMakesNoTextPerItem()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 100);
        if (ids.Length == 0) Assert.Ignore("too few named items in this data");
        const int n = 2000;
        var (_, c) = DragBag(model, n, Enumerable.Range(0, n).Select(i => Bag(ids[i % ids.Length], 1000 + i, (short)i, 1)).ToArray());
        void Read() { for (int i = 0; i < n; i++) ItemTooltip.FormatName(model.Tables, c.FindItem(1000 + i)); }
        const string form = "no such item";
        Assert.That(c.FindMatchingItemNames(form), Is.Empty);
        Read();
        // the shown tab's cells are read once more each, for a move that waits
        long read = Alloc.Least(Read), shown = Alloc.Least(() => { for (int i = 0; i < n; i++) c.ShownUidAt(i); });
        long key = Alloc.Least(() => c.FindMatchingItemNames(form));
        TestContext.WriteLine($"{n} items: read {read} B, shown {shown} B, a key {key} B");
        Assert.That(key - read - shown, Is.LessThan(n * 8), "more than the items' own reads");
    }

    /// <summary>A search draws again the slots whose mark it changes: those that get one and those that lose the last one.</summary>
    [Test]
    [GameData]
    public void ASearchDrawsAgainOnlyTheSlotsWhoseMarkChanges()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 2);
        if (ids.Length == 0) Assert.Ignore("too few named items in this data");
        var (h, c) = DragBag(model, Bag(ids[0], 64, 0, 1), Bag(ids[1], 65, 1, 1), Bag(ids[0], 66, 2, 1));
        c.ShowBox = _ => { };
        var pushed = new List<int>();
        var create = (AsFunction)h.RT.GetProperty(h.RT.GetClass("scaleform.clik.data.DataBinding"), Ms2.Avm2.Name.Public("createBindingImpl"));
        for (int i = 0; i < 8; i++)
        {
            int slot = i;
            create.Call(null, new object[] { InventoryController.SlotName(i), new AsPlainFunction(h.RT, new NativeMethod("seen", (_, _) => { pushed.Add(slot); return null; })), null });
        }
        string first = Name(model, c, 64), second = Name(model, c, 65);
        int[] Search(string text) { pushed.Clear(); c.Search(text); return pushed.Distinct().Order().ToArray(); }
        Assert.That(Search("no such item"), Is.Empty, "no mark, none before");
        Assert.That(Search(first), Is.EqualTo(new[] { 0, 2 }), "the two get their marks");
        Assert.That(Search(first), Is.Empty, "the same search again");
        Assert.That(Search(second), Is.EqualTo(new[] { 0, 1, 2 }), "the last marks go off");
        Assert.That(Search("no such item"), Is.EqualTo(new[] { 1 }), "its mark goes off");
        Assert.That(SearchOn(h, c, 1), Is.False);
    }

    static string Name(UiModel model, InventoryController c, long uid) => new ItemTooltip(model, 0).Name(c.FindItem(uid));

    /// <summary>A-Z of a text upper-cased (what MakeLower undoes).</summary>
    static string AsciiUpper(string s) => new(s.Select(ch => ch >= 'a' && ch <= 'z' ? (char)(ch - 32) : ch).ToArray());

    static bool SearchOn(UiHost h, InventoryController c, int slot) => Rt.ToBoolean(h.Get(c.GetBinding(InventoryController.SlotName(slot)), "updateIconSearchOn"));

    [Test]
    [GameData]
    public void TheSearchButtonScrollsToTheFirstSlotWithTheNameAndMarksEachOne()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 2);
        if (ids.Length == 0) Assert.Ignore("too few named items in this data");
        var (h, c) = DragBag(model, 96, Bag(ids[1], 60, 0, 1), Bag(ids[0], 61, 43, 1), Bag(ids[0], 62, 31, 1));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        string name = Name(model, c, 61);
        Assert.That(c.OnCallback("OnItemSearch", new object[] { AsciiUpper(name) }), Is.True);
        Assert.That(boxes, Is.Empty, "found: no box");
        Assert.That(c.SearchText, Is.EqualTo(Ms2.Formats.Text.JamoSearchText.Of(AsciiUpper(name))), "m_1d8 is the text form");
        Assert.That(Rt.ToNumber(h.Get(SlotList(h), "scrollPosition")), Is.EqualTo(5), "slot 31 is on row 31 / 6");
        Assert.That((SearchOn(h, c, 31), SearchOn(h, c, 43), SearchOn(h, c, 0)), Is.EqualTo((true, true, false)));
        c.ShowTab(0);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(c.SearchText, Is.Empty, "a bag rebuild clears the search");
    }

    [Test]
    [GameData]
    public void ASearchWithNoSlotEmptiesTheInputAndSaysNoItemThenGivesTheFocusBack()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 1);
        if (ids.Length == 0) Assert.Ignore("no named item in this data");
        var (h, c) = DragBag(model, Bag(ids[0], 63, 0, 1));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var input = h.Child("m_inputSearch");
        Assert.That(input, Is.Not.Null);
        h.Set(input, "text", "zzzz");
        c.OnCallback("OnItemSearch", new object[] { "zzzz" });
        var box = boxes.Single();
        Assert.That((box.Type, box.Msg), Is.EqualTo((0, model.Tables.Common(0x937))));
        Assert.That((Rt.ToString(h.Get(input, "text")), Rt.ToNumber(h.Get(input, "focused"))), Is.EqualTo(("", 0.0)));
        Assert.That(SearchOn(h, c, 0), Is.False);
        model.TopLayer = "other";
        box.Callback(0, box);
        Assert.That((model.TopLayer, Rt.ToNumber(h.Get(input, "focused"))), Is.EqualTo((h.Id, 1.0)), "OK: this dialog on top, the input focused");
        c.OnCallback("OnItemSearch", new object[] { "" });
        Assert.That(boxes.Count, Is.EqualTo(2), "an empty search finds no slot either");
    }

    [Test]
    [GameData]
    public void TypingListsTheTabsMatchingNamesOnceAsCandidates()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 2);
        if (ids.Length == 0) Assert.Ignore("too few named items in this data");
        var (h, c) = DragBag(model, Bag(ids[0], 64, 0, 1), Bag(ids[0], 65, 1, 1), Bag(ids[1], 66, 2, 1));
        string name = Name(model, c, 64);
        var input = h.Child("m_inputSearch");
        h.Set(input, "text", name + "  ");
        h.Set(input, "focused", 0);
        c.OnSearchTextChanged();
        Assert.That(Rt.IsNullish(h.Get(input, "m_candidate")), Is.True, "not focused: nothing");
        h.Set(input, "focused", 1);
        var change = h.RT.Construct(h.RT.GetClass("flash.events.Event"), new object[] { "change" });
        h.Invoke(input, "dispatchEvent", change);
        var dp = h.Get(input, "m_candidate");
        Assert.That(Rt.ToNumber(h.Get(dp, "length")), Is.EqualTo(1), "the trailing blanks trimmed; the name once");
        Assert.That(Rt.ToString(h.Get(h.Get(dp, "0"), "label")), Is.EqualTo(name));
        Assert.That((c.CandidateRows, Rt.ToNumber(h.Get(input, "m_rowCount"))), Is.EqualTo((1, 1.0)));
        Assert.That(c.FindMatchingItemNames(Ms2.Formats.Text.JamoSearchText.Of(name.Substring(0, 1))), Does.Contain(name), "a part of the name");
    }

    [Test]
    [GameData]
    public void EnterWithTheInputFocusedSearchesAndTakesTheKey()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 1);
        if (ids.Length == 0) Assert.Ignore("no named item in this data");
        var (h, c) = DragBag(model, Bag(ids[0], 67, 0, 1));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var input = h.Child("m_inputSearch");
        string name = Name(model, c, 67);
        h.Set(input, "text", name);
        h.Set(input, "focused", 0);
        Assert.That(c.EnterKey(), Is.False, "the input not focused: not taken");
        Assert.That(c.SearchText, Is.Empty);
        h.Set(input, "focused", 1);
        Assert.That(c.EnterKey(), Is.True);
        Assert.That((c.SearchText, boxes.Count, Rt.ToNumber(h.Get(input, "focused"))), Is.EqualTo((Ms2.Formats.Text.JamoSearchText.Of(name), 0, 0.0)));
        Assert.That(SearchOn(h, c, 0), Is.True);
    }

    [Test]
    [GameData]
    public void SearchSwitchesToAnotherTabHoldingTheItemInsteadOfShowingNotFound()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 2);
        if (ids.Length == 0) Assert.Ignore("too few named items in this data");
        // Find a named equip item (tab 0, id 11000000+) so tab 0 and tab 2 hold distinct named items.
        string tab2Name = model.Tables.ItemName(ids[0]);
        int equipId = 0;
        for (int i = 11000000; i < 12000000; i++)
        {
            if (model.Tables.Items.Get(i) is not { } d || d.IsPetItem || d.IsScoreItem) continue;
            string n = model.Tables.ItemName(i);
            if (!string.IsNullOrEmpty(n) && !n.Contains('?') && n != tab2Name)
            {
                equipId = i;
                break;
            }
        }
        if (equipId == 0) Assert.Ignore("no named equip item in this data");

        var book = new ItemBook { TabOf = id => id < 20000000 ? 0 : 2, BaseSlots = _ => 96 };
        book.Apply(new ItemMessage.LoadTab(0, new[] { Bag(equipId, 80, 0, 1) }));
        book.Apply(new ItemMessage.LoadTab(2, new[] { Bag(ids[1], 81, 0, 1), Bag(ids[0], 82, 31, 1), Bag(ids[0], 83, 43, 1) }));
        var (h, c, _) = Load(model, book);
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        string targetName = Name(model, c, 82);
        string equipName = Name(model, c, 80);

        // Autocomplete candidates while on tab 0 also include items on tab 2.
        Assert.That(c.FindMatchingItemNames(Ms2.Formats.Text.JamoSearchText.Of(targetName)), Does.Contain(targetName));

        // Searching for an item only on tab 2 switches to tab 2, scrolls to its row, and marks matches without box 0x937.
        Assert.That(c.View.Tab, Is.EqualTo(0));
        Assert.That(c.OnCallback("OnItemSearch", new object[] { AsciiUpper(targetName) }), Is.True);
        Assert.That(boxes, Is.Empty, "cross-tab match must not show not-found box");
        Assert.That(c.View.Tab, Is.EqualTo(2), "bag switches to the tab holding the item");
        Assert.That(c.SearchText, Is.EqualTo(Ms2.Formats.Text.JamoSearchText.Of(AsciiUpper(targetName))));
        Assert.That(Rt.ToNumber(h.Get(SlotList(h), "scrollPosition")), Is.EqualTo(5), "slot 31 is on row 31 / 6");
        Assert.That((SearchOn(h, c, 31), SearchOn(h, c, 43), SearchOn(h, c, 0)), Is.EqualTo((true, true, false)));

        // Searching from tab 2 for an item on tab 0 switches back to tab 0.
        Assert.That(c.OnCallback("OnItemSearch", new object[] { equipName }), Is.True);
        Assert.That(boxes, Is.Empty);
        Assert.That(c.View.Tab, Is.EqualTo(0));
        Assert.That(SearchOn(h, c, 0), Is.True);

        // Manual tab switch still clears the search as in the client.
        c.ShowTab(2);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        Assert.That(c.SearchText, Is.Empty);
    }

    // ---- the item sounds (PlayItemSound: the material sound of GetUiMaterialSound; the destroy's default sound) ----

    [Test]
    [GameData]
    public void TheMaterialSoundIsTheTablesRowElseTheNoMaterialSound()
    {
        var items = NewModel().Tables.Items;
        Assert.That((items.UiMaterialSound(0), items.UiMaterialSound(-7)), Is.EqualTo(("09300001", "09300001")));
        var rows = items.UiMaterialRows;
        TestContext.WriteLine($"uiMaterialSound rows {rows.Count}: {string.Join(" ", rows.Select(r => $"{r.Key}={r.Value}"))}");
        Assert.That(rows, Is.Not.Empty, "Table/uiMaterialSound.xml has rows");
        foreach (var (id, sound) in rows) Assert.That(items.UiMaterialSound(id), Is.EqualTo(sound));
        int withMaterial = Enumerable.Range(20000000, 200000).Count(i => items.Get(i) is { UiMaterial: not 0 });
        TestContext.WriteLine($"items 20000000-20199999 with <material ui>: {withMaterial}");
        Assert.That(withMaterial, Is.GreaterThan(0), "the item files carry <material ui>");
        var d = Enumerable.Range(20000000, 200000).Select(items.Get).First(x => x is { UiMaterial: not 0 });
        Assert.That(items.MaterialSoundEvent(d), Is.EqualTo("ms2sound/sound/item/" + items.UiMaterialSound(d.UiMaterial)));
    }

    [Test]
    [GameData]
    public void ABagMoveAndAUsePlayTheItemsSoundAndADestroyTheDefaultOne()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int id = Droppable(model);
        if (id == 0) Assert.Ignore("no stackable item in this data");
        var (h, c) = DragBag(model, Bag(id, 70, 0, 3));
        var sounds = new List<long>(); c.ItemSound += i => sounds.Add(i.Uid);
        int destroySounds = 0; c.DestroySound += () => destroySounds++;
        c.View.RequestMove = (_, _) => { };
        NotifyDragSlot.SlotDragStart(h.DragSlots, new object[] { "InventoryDialog.1" });
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "InventoryDialog.1", "InventoryDialog.1" });
        Assert.That(sounds, Is.Empty, "an empty cell");
        NotifyDragSlot.SlotDragStart(h.DragSlots, new object[] { "InventoryDialog.0" });
        Assert.That(sounds, Is.EqualTo(new[] { 70L }), "picked up: InvenSlot::vfunc_20 (invenslot.cpp:1299)");
        NotifyDragSlot.SlotDragEnd(h.DragSlots, new object[] { "InventoryDialog.0", "InventoryDialog.4" });
        Assert.That(sounds, Is.EqualTo(new[] { 70L, 70L, 70L }), "the move (PlayItemSoundByUid), then the drag's end (vfunc_21, :1316)");
        sounds.RemoveRange(1, 2);
        var used = new List<long>(); c.View.RequestUse = (u, _) => used.Add(u);
        Assert.That(c.RequestUseItem(c.FindItem(70), ""), Is.True);
        Assert.That((used.Single(), sounds.Count), Is.EqualTo((70L, 2)), "the use: the material sound after the request");
        var destroyed = new List<long>(); c.View.RequestDestroy = destroyed.Add;
        c.ConfirmDestroy(70);
        Assert.That((destroyed.Single(), destroySounds, sounds.Count), Is.EqualTo((70L, 1, 2)), "the destroy: the default sound, not the item's");
    }

    // ---- the use handlers of RegisterItemUseFuncs (InventoryController.UseFunctions) ------------------------------------------

    /// <summary>The bag with the data's item of a function (the item function sweep's first id) at uid 50, slot 0, and the
    /// other items given; ignored when the data's item has another function.</summary>
    static (InventoryController C, UiModel Model, Item Item, List<(long, string)> Sent, List<MessageBoxData> Boxes, List<string> Raised)
        UseSetup(string function, int id, params EquipItem[] more)
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(id)?.FunctionName != function) Assert.Ignore($"item {id} is not {function} in this data");
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        var all = new List<EquipItem> { new() { Id = id, Uid = 50, InventorySlot = 0, Amount = 1, Rarity = 1 } };
        all.AddRange(more);
        foreach (var g in all.GroupBy(e => e.Id / 10000000)) book.Apply(new ItemMessage.LoadTab(g.Key, g.ToArray()));
        var (_, c, _) = Load(model, book);
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var raised = new List<string>(); c.Button += raised.Add;
        return (c, model, c.FindItem(50), sent, boxes, raised);
    }

    [TestCase("EnchantScroll", 31000001, InventoryController.EnchantScrollDialogId, null)]
    [TestCase("ItemRemakeScroll", 30000914, InventoryController.RemakeScrollDialogId, InventoryController.RemakeScrollOpenKey)]
    [TestCase("ItemRePackingScroll", 20300464, InventoryController.RePackingScrollDialogId, InventoryController.RePackingScrollOpenKey)]
    [TestCase("ItemSocketScroll", 31000193, InventoryController.SocketScrollDialogId, InventoryController.SocketScrollOpenKey)]
    [GameData]
    public void AScrollIsUsedUnlessItsWindowIsOpen(string function, int id, int dialog, string openKey)
    {
        // EnchantScroll @0x140d225d0 (box 0xb68), ItemRemakeScroll @0x140d221c0, ItemRePackingScroll @0x140d22090, ItemSocketScroll @0x140d21c30
        var (c, model, item, sent, boxes, raised) = UseSetup(function, id);
        bool open = false;
        c.IsDialogOpen = d => open && d == dialog;
        c.UseItem(item, true);
        Assert.That((sent, raised.Count, boxes.Count), Is.EqualTo((new[] { (50L, "") }, 0, 0)), "closed: the plain use, the server opens the window");
        open = true;
        Assert.That(c.UseItem(item, true), Is.False);
        string text = openKey == null ? model.Tables.Common(0xb68) : model.Tables.Common(openKey);
        Assert.That((sent.Count, boxes.Single().Type, boxes.Single().Msg), Is.EqualTo((1, 0, text)), "open: its box, nothing sent");
    }

    [Test]
    [GameData]
    public void AnInventoryExpandItemAsksNamingTheTabsAtTheirMaximumAndItsYesUsesIt()
    {
        // ExpandInven @0x140d23870, FUN_140a5ce30 (inventory.cpp:469), the box's yes FUN_1419fc810 (uimessagebox.cpp:1527)
        var (c, model, item, sent, boxes, raised) = UseSetup("ExpandInven", 20300247);
        c.MaxSlots = _ => 36;
        Assert.That(c.UseItem(item, true), Is.True);
        var box = boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.EnterAllowed), Is.EqualTo((0x11, InventoryController.UseFunctionItemTag, 50L, false)));
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common(0x29c))));
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), "it asks first");
        var mb = new MessageBoxController { UseFunctionItem = c.ConfirmUseFunctionItem, data = box };
        Assert.That(mb.HandlePlainTag(1, InventoryController.UseFunctionItemTag), Is.True);
        Assert.That(sent, Is.Empty, "the other button: nothing");
        Assert.That(mb.HandlePlainTag(0, InventoryController.UseFunctionItemTag), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (50L, "") }), "the yes is the plain use");
        c.ConfirmUseFunctionItem(99);     // an item no longer in the bag: nothing
        Assert.That(sent.Count, Is.EqualTo(1));

        c.MaxSlots = t => t == 2 ? 0 : 36;
        c.UseItem(item, true);
        Assert.That(boxes.Last().Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common(0x29c))), "two arguments: the plain text even with a tab at its maximum");
        var d = item.Data;
        var saved = d.FunctionArgs.ToList();
        try
        {
            d.FunctionArgs.Clear(); d.FunctionArgs.Add("6");
            c.UseItem(item, true);
            Assert.That(boxes.Last().Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common(0x2a6), model.Tables.Common(0x25c))), "one argument: the tab at its maximum is named");
        }
        finally { d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(saved); }

        c.MaxSlots = _ => 0;
        int before = boxes.Count;
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That((boxes.Count, boxes.Last().Type, boxes.Last().Msg), Is.EqualTo((before + 1, 0, model.Tables.Common(0x2a3))), "every tab at its maximum: box 0x2a3");
        Assert.That(InventoryController.InventoryTabName(model.Tables, 13), Is.EqualTo(model.Tables.Common("s_inventory_tab_lapenshard") ?? ""));
    }

    /// <summary>The extended dialect's instrument and score tabs count in the expand item's check; without the dialect (or on the
    /// KMS2 numbers) the 15 stock tabs decide alone, whatever the other two answer.</summary>
    [Test]
    [GameData]
    public void AnInventoryExpandItemCountsTheInstrumentAndScoreTabsOnlyInTheExtendedDialect()
    {
        var (c, model, item, sent, boxes, raised) = UseSetup("ExpandInven", 20300247);
        string plain = Ms2.Quest.ClientFormat.Format(model.Tables.Common(0x29c)), allMaxed = model.Tables.Common(0x2a3);
        string Named(params int[] tabs) => Ms2.Quest.ClientFormat.Format(model.Tables.Common(0x2a6),
            string.Join(", ", tabs.Select(t => InventoryController.InventoryTabName(model.Tables, t))));
        (bool, int, string) Use(params int[] open)
        {
            c.MaxSlots = t => open.Contains(t) ? 36 : 0;
            int before = boxes.Count;
            bool used = c.UseItem(item, true);
            Assert.That(boxes.Count, Is.EqualTo(before + 1));
            return (used, boxes.Last().Type, boxes.Last().Msg);
        }
        var stock = Enumerable.Range(0, 15).ToArray();
        var d = item.Data;
        var saved = d.FunctionArgs.ToList();
        try
        {
            d.FunctionArgs.Clear(); d.FunctionArgs.Add("6");     // one argument: the tabs at their maximum are named
            c.Gms2TabIds = true; c.ExtendedTabs = () => true;
            Assert.That(Use(ItemBook.InstrumentTab, ItemBook.ScoreTab), Is.EqualTo((true, 0x11, Named(stock))), "both can still grow");
            Assert.That(Use(ItemBook.InstrumentTab), Is.EqualTo((true, 0x11, Named([.. stock, ItemBook.ScoreTab]))));
            Assert.That(Use(ItemBook.ScoreTab), Is.EqualTo((true, 0x11, Named([.. stock, ItemBook.InstrumentTab]))));
            Assert.That(Use(stock), Is.EqualTo((true, 0x11, Named(ItemBook.InstrumentTab, ItemBook.ScoreTab))));
            Assert.That(Use(), Is.EqualTo((false, 0, allMaxed)), "all 17 at their maximum");
            Assert.That(InventoryController.InventoryTabName(model.Tables, ItemBook.InstrumentTab), Is.Not.Empty);
            Assert.That(InventoryController.InventoryTabName(model.Tables, ItemBook.ScoreTab), Is.Not.Empty);

            foreach (var (gms2Ids, extended) in new (bool, Func<bool>)[] { (true, () => false), (true, null), (false, () => true), (false, null) })
            {
                c.Gms2TabIds = gms2Ids; c.ExtendedTabs = extended;
                Assert.That(Use(ItemBook.InstrumentTab, ItemBook.ScoreTab), Is.EqualTo((false, 0, allMaxed)), $"stock, gms2 ids {gms2Ids}: the 15 decide");
                Assert.That(Use(), Is.EqualTo((false, 0, allMaxed)));
                Assert.That(Use(stock), Is.EqualTo((true, 0x11, plain)), "the other two are not named");
            }
        }
        finally { d.FunctionArgs.Clear(); d.FunctionArgs.AddRange(saved); }
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), "nothing is sent before the box's yes");
    }

    [Test]
    [GameData]
    public void AGenderChangeAsksByNameUnlessAGenderedItemIsWornOrAWeddingIsUnderWay()
    {
        // ChangeGender @0x140d22dd0 (itemfunctiondispatch.cpp:1419), MyPC::FUN_14152e7f0 (mypc.cpp:3940), CItem::HasAnyEquipSlotOf
        // (item.cpp:1373)
        var (c, model, item, sent, boxes, raised) = UseSetup("ChangeGender", 20300007);
        model.Player.Name = "Tester";
        var t = model.Tables;
        bool Fixed(ItemData d) => t.ItemModels.Get(d.ItemPreset) is { } m && MyInfoController.FixedPartGroups.Any(m.HasSlotType);
        var ids = ItemFunctionSweepTests.ItemIds(Packs()).Distinct().OrderBy(i => i).Select(t.Items.Get).Where(d => d is { Type: 1 }).ToList();
        var gendered = ids.First(d => d.GenderLimit != 2 && !Fixed(d) && t.ItemModels.Get(d.ItemPreset) is { SlotTypes.Count: > 0 } m && m.SlotTypes[0] is > 0 and < 19);
        var part = ids.First(d => d.GenderLimit != 2 && Fixed(d));
        var worn = new List<EquipItem> { new() { Id = part.Id, Uid = 2, Slot = EquipSlot.FA, Rarity = 1 } };
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = worn };

        Assert.That(c.UseItem(item, true), Is.True);
        var box = boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.EnterAllowed), Is.EqualTo((0x11, InventoryController.UseFunctionItemTag, 50L, false)),
            "a gendered body part does not block: the confirm box, Enter not answering it");
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common(0x2f2), "Tester")));
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), "it asks first");
        var mb = new MessageBoxController { UseFunctionItem = c.ConfirmUseFunctionItem, data = box };
        Assert.That(mb.HandlePlainTag(0, InventoryController.UseFunctionItemTag), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (50L, "") }), "the yes is the plain use");

        worn.Add(new EquipItem { Id = gendered.Id, Uid = 3, Slot = EquipSlot.CL, Rarity = 1 });
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((boxes.Count, boxes[^1].Type, boxes[^1].Msg, sent.Count), Is.EqualTo((2, 0, Ms2.Quest.ClientFormat.Format(t.Common(0x2f3)), 1)),
            $"a worn gendered item ({gendered.Id}): box 0x2f3, nothing sent");
        worn.RemoveAt(1);

        // CEquipment::CollectShownItems (equipment.cpp:850) walks all 6 layers: a gendered outfit in the second layer blocks too
        int sentBefore = sent.Count, boxesBefore = boxes.Count;
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = worn,
            Outfit2 = new List<EquipItem> { new() { Id = gendered.Id, Uid = 4, Slot = EquipSlot.CL, Rarity = 1 } } };
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((boxes.Count, boxes[^1].Type, boxes[^1].Msg, sent.Count),
            Is.EqualTo((boxesBefore + 1, 0, Ms2.Quest.ClientFormat.Format(t.Common(0x2f3)), sentBefore)), "a gendered item in the second layer: box 0x2f3, nothing sent");
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = worn };

        c.WeddingState = () => 2;
        model.FeatureEnabledByName = null;
        model.Features.Remove(0x104);
        c.UseItem(item, true);
        Assert.That(boxes[^1].Type, Is.EqualTo(0x11), "the wedding check needs feature 0x104");
        model.Features.Add(0x104);
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((boxes[^1].Type, boxes[^1].Msg), Is.EqualTo((0, t.Common(InventoryController.ChangeGenderWeddingKey) ?? "")), "a wedding under way (the key is missing in one data set: an empty box)");
        c.WeddingState = () => 5;
        c.UseItem(item, true);
        Assert.That(boxes[^1].Type, Is.EqualTo(0x11), "state 5 (after a divorce) asks");
        Assert.That(sent.Count, Is.EqualTo(1));
    }

    [Test]
    [GameData]
    public void AGenderChangeIgnoresAWornItemTheEquipmentDoesNotShow()
    {
        // MyPC::FUN_14152e7f0 (mypc.cpp:3940) asks CEquipment::CollectShownItems (equipment.cpp:850), which only returns the items
        // whose slot has m_bShown set (equipment.cpp:2191: the first model group's slot). A model whose first group is 0 (type 0 of
        // FUN_141420990: no slot) never reaches a slot, so a worn gendered item of that kind blocks nothing.
        var (c, model, item, sent, boxes, raised) = UseSetup("ChangeGender", 20300007);
        model.Player.Name = "Tester";
        var t = model.Tables;
        bool Fixed(ItemData d) => t.ItemModels.Get(d.ItemPreset) is { } m && MyInfoController.FixedPartGroups.Any(m.HasSlotType);
        var ids = ItemFunctionSweepTests.ItemIds(Packs()).Distinct().OrderBy(i => i).Select(t.Items.Get).Where(d => d is { Type: 1 }).ToList();
        var slotless = ids.FirstOrDefault(d => d.GenderLimit != 2 && !Fixed(d) && t.ItemModels.Get(d.ItemPreset) is { SlotTypes.Count: > 0 } m && m.SlotTypes[0] == 0);
        if (slotless == null) Assert.Ignore("the data has no gendered item whose model has no slot group");
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = new List<EquipItem> { new() { Id = slotless.Id, Uid = 11, Slot = EquipSlot.CL, Rarity = 1 } } };
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That(boxes.Single().Type, Is.EqualTo(0x11), $"item {slotless.Id} has no slot group: not shown, the confirm box (not 0x2f3)");
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    [GameData]
    public void AFestivalItemNeedsItsFieldItsEventAndAFestivalOfItsUseType()
    {
        // FestivalEvent @0x140d1f030 (itemfunctiondispatch.cpp:933)
        var (c, model, item, sent, boxes, raised) = UseSetup("FestivalEvent", 20301855);
        var d = item.Data;
        int field = d.FunctionXmlString("fieldID").Split(',').Select(f => ItemData.Atoi(f.Trim())).First(f => f != 0);
        string ev = d.FunctionXmlString("gameEvent");
        int useType = d.FunctionXmlInt("itemUseType");
        Assert.That(useType, Is.Not.Zero, "the item names a use type");
        var t = model.Tables;
        bool enabled = false;
        var festivals = new List<int>();
        c.CurrentFieldId = () => field + 1;
        c.GameEventEnabled = n => enabled && n == ev;
        c.FestivalUseTypes = () => festivals;

        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That((boxes[^1].Type, boxes[^1].Msg), Is.EqualTo((0, t.Common(InventoryController.FestivalFieldKey))), "another field");
        c.CurrentFieldId = () => field;
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That(boxes[^1].Msg, Is.EqualTo(t.Common(InventoryController.FestivalEventKey)), $"{ev} not running");
        enabled = true;
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That(boxes[^1].Msg, Is.EqualTo(t.Common(InventoryController.FestivalUseTypeKey)), "no festival held");
        festivals.Add(useType + 1);
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That((boxes.Count, boxes[^1].Msg), Is.EqualTo((4, t.Common(InventoryController.FestivalUseTypeKey))), "a festival of another use type");
        Assert.That(sent, Is.Empty);
        festivals.Add(useType);
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((sent, boxes.Count, raised.Count), Is.EqualTo((new[] { (50L, "") }, 4, 0)), "the plain use, no box");

        var saved = d.FunctionParameter;
        try
        {
            festivals.Clear(); festivals.Add(useType + 1);
            d.FunctionParameter = saved.Replace($"itemUseType=\"{useType}\"", "itemUseType=\"0\"");
            Assert.That(d.FunctionXmlInt("itemUseType"), Is.Zero);
            Assert.That(c.UseItem(item, true), Is.True, "use type 0: any running festival");
            festivals.Clear();
            Assert.That(c.UseItem(item, true), Is.False, "use type 0 still needs one festival");
        }
        finally { d.FunctionParameter = saved; }
    }

    [TestCase("SuperWorldChat", 20800001)]
    [TestCase("WeddingChat", 20800040)]
    [GameData]
    public void ASuperChatItemSelectsItselfOnItsOwnRequest(string function, int id)
    {
        // @0x140d20350 (itemfunctiondispatch.cpp:1068; WeddingChat is registered to it, :414): SendOp::SuperWorldChat u8 0 and
        // the item id, no plain use, no box; returns 1
        var (c, model, item, sent, boxes, raised) = UseSetup(function, id);
        var picked = new List<int>();
        c.SelectSuperChat = picked.Add;
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((picked.ToArray(), sent.Count, boxes.Count, raised.Count), Is.EqualTo((new[] { id }, 0, 0, 0)));
    }

    [Test]
    [GameData]
    public void AKeyBoxNeedsItsKeysThenAsks()
    {
        // OpenItemBoxWithKey @0x140d25430: arguments 0 (the key) and 1 (the count)
        var (c, model, item, sent, boxes, raised) = UseSetup("OpenItemBoxWithKey", 20300133);
        int key = item.Data.FunctionArgInt(0, 0), need = item.Data.FunctionArgInt(1, 0);
        string keyName = model.Tables.ItemName(key) ?? "";
        c.UseItem(item, true);
        Assert.That((boxes.Single().Type, boxes.Single().Msg, sent.Count),
            Is.EqualTo((0, Ms2.Quest.ClientFormat.Format(model.Tables.Common(InventoryController.WithKeyNoKeyKey), keyName, 0, need), 0)), "no key: the count box");

        (c, model, item, sent, boxes, raised) = UseSetup("OpenItemBoxWithKey", 20300133,
            new EquipItem { Id = key, Uid = 51, InventorySlot = (short)(key / 10000000 == 2 ? 1 : 0), Amount = need, Rarity = 1 });
        c.UseItem(item, true);
        var box = boxes.Single();
        Assert.That((box.Type, box.Extra, box.Msg, box.EnterAllowed), Is.EqualTo((0x11, InventoryController.UseFunctionItemTag,
            Ms2.Quest.ClientFormat.Format(model.Tables.Common(InventoryController.WithKeyKey), keyName), true)));
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    [GameData]
    public void ALevelPotionChecksTheFieldTheLevelAndDeathBeforeTheUse()
    {
        // LevelPotion @0x140d24900: <v targetLevel="..."/>
        var (c, model, item, sent, boxes, raised) = UseSetup("LevelPotion", 20000476);
        int target = item.Data.FunctionXmlInt("targetLevel");
        Assert.That(target, Is.GreaterThan(1));
        var notices = new List<string>(); c.SystemNotice += notices.Add;
        var record = new PcInfo { Level = (ushort)target, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        c.Wearer = () => record;
        c.FieldIsTutorial = () => true;
        c.UseItem(item, true);
        Assert.That((notices, boxes.Count, sent.Count), Is.EqualTo((new[] { InventoryController.TutorialLevelUpKey }, 0, 0)), "a tutorial field: the notice");
        c.FieldIsTutorial = () => false;
        c.UseItem(item, true);
        Assert.That(boxes.Last().Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(model.Tables.Common(InventoryController.TargetLevelKey), target)), "at the level already");
        record.Level = (ushort)(target - 1);
        bool dead = true;
        c.LocalPlayerDead = () => dead;
        c.UseItem(item, true);
        Assert.That((boxes.Last().Msg, sent.Count), Is.EqualTo((model.Tables.Common(0x54), 0)), "dead: box 0x54");
        dead = false;
        c.UseItem(item, true);
        Assert.That((sent, raised.Count), Is.EqualTo((new[] { (50L, "") }, 0)));
    }

    [Test]
    [GameData]
    public void ALimitedQuantityBoxWaitsItsCooldownUnlessTheGmLevelIsHigh()
    {
        // OpenItemBoxLimitedQuantity @0x140d25c50: <xmlData cooldownTime="3"/>, s_itemUseMap by item id, DAT_143ab2914 < 0x32
        InventoryController.ClearLimitedUses();      // the map is static: no earlier test's use counts
        var (c, model, item, sent, boxes, raised) = UseSetup("OpenItemBoxLimitedQuantity", 20302629);
        int cooldown = item.Data.FunctionXmlInt("cooldownTime");
        Assert.That(cooldown, Is.GreaterThan(0));
        uint now = 7_000_000;
        c.TickCount = () => now;
        c.UseItem(item, true);
        Assert.That(sent.Count, Is.EqualTo(1));
        now += (uint)cooldown * 1000 - 1;
        c.UseItem(item, true);
        Assert.That(sent.Count, Is.EqualTo(1), "sooner than the cooldown: nothing");
        c.GmLevel = () => 0x32;
        c.UseItem(item, true);
        Assert.That(sent.Count, Is.EqualTo(2), "a GM level of 0x32: no cooldown");
        c.GmLevel = () => 0;
        now += 1;
        c.UseItem(item, true);
        Assert.That((sent.Count, raised.Count), Is.EqualTo((3, 0)), "the cooldown passed");
    }

    [Test]
    [GameData]
    public void AnAbilityCoolTimeResetNeedsTheAbilitiesOpenThenAsks()
    {
        // ResetAbilityCoolTime @0x140d22b50: FUN_1401e0800(level) and CharacterAbilityOpenQuestID rewarded, else box 0xc63;
        // then FUN_140d73e40(1, 0xc62, 0, "use_function_item"), FUN_141a024a0(0)
        var (c, model, item, sent, boxes, raised) = UseSetup("ResetAbilityCoolTime", 40100028);
        var record = new PcInfo { Level = CharacterAbilityData.StartLevel, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        c.Wearer = () => record;
        bool rewarded = true;
        var asked = new List<int>();
        c.IsQuestRewarded = q => { asked.Add(q); return rewarded; };
        model.FeatureEnabledByName = null;             // the feature by the set below, not the data's table
        model.Features.Remove(Ms2.Ui.Feature.CharacterAbility);
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That((boxes.Single().Msg, sent.Count), Is.EqualTo((model.Tables.Common(0xc63), 0)), "the feature off: box 0xc63");
        model.Features.Add(Ms2.Ui.Feature.CharacterAbility);
        record.Level = CharacterAbilityData.StartLevel - 1;
        c.UseItem(item, true);
        Assert.That(boxes.Last().Msg, Is.EqualTo(model.Tables.Common(0xc63)), "under the start level");
        record.Level = CharacterAbilityData.StartLevel;
        rewarded = false;
        c.UseItem(item, true);
        Assert.That((boxes.Count, asked.Last()), Is.EqualTo((3, (int)model.Tables.CharacterAbilityOpenQuestID)), "the quest not rewarded");
        rewarded = true;
        Assert.That(c.UseItem(item, true), Is.True);
        var box = boxes.Last();
        Assert.That((box.Type, box.Msg, box.Extra, box.ItemUid, box.EnterAllowed, box.ItemEntry, sent.Count, raised.Count),
            Is.EqualTo((1, model.Tables.Common(0xc62), InventoryController.UseFunctionItemTag, 50L, false, (MessageBoxItem)null, 0, 0)));
        var mb = new MessageBoxController { UseFunctionItem = c.ConfirmUseFunctionItem, data = box };
        mb.HandlePlainTag(0, InventoryController.UseFunctionItemTag);
        Assert.That(sent, Is.EqualTo(new[] { (50L, "") }));
    }

    [Test]
    [GameData]
    public void AGuildNameItemAsksTheMasterForTheNameAndItsYesUsesItWithTheName()
    {
        // ChangeGuildName @0x140d233d0; UIMessageBox::HandleChangeGuildNameButton @0x1419feeb0 ("changeGuildName,<input>")
        var (c, model, item, sent, boxes, raised) = UseSetup("ChangeGuildName", 20300657);
        var notices = new List<string>(); c.NoticeText += notices.Add;
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That((notices, boxes.Count, sent.Count, raised.Count), Is.EqualTo((new[] { model.Tables.Common(0x416) }, 0, 0, 0)), "not the master: notice 0x416");
        c.IsGuildMaster = () => true;
        Assert.That(c.UseItem(item, true), Is.False, "the handler returns 0 with the box shown");
        var box = boxes.Single();
        int max = model.Tables.GuildNameLengthMax;
        Assert.That((box.Type, box.Msg, box.Extra, box.ItemUid, box.InputType, box.InputDefault, box.InputMaxChars),
            Is.EqualTo((10, Ms2.Quest.ClientFormat.Format(model.Tables.Common(InventoryController.GuildNameKey), max), "changeGuildName", 50L, 0, "", max)));
        var refused = new List<string>();
        var mb = new MessageBoxController
        {
            UseGuildNameItem = c.ConfirmGuildName, data = box, SystemNotice = refused.Add,
            CheckGuildName = n => n == "Bad" ? "refused" : null,
        };
        Assert.That(mb.HandleArgTag(0, "changeGuildName,"), Is.False, "an empty name keeps the box");
        Assert.That(mb.HandleArgTag(0, "changeGuildName,Bad"), Is.False, "a refused name keeps the box");
        Assert.That((refused, sent.Count), Is.EqualTo((new[] { "refused" }, 0)));
        Assert.That(mb.HandleArgTag(1, "changeGuildName,Good"), Is.True);
        Assert.That(sent, Is.Empty, "the other button: nothing");
        Assert.That(mb.HandleArgTag(0, "changeGuildName,Good"), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (50L, "Good") }), "the item used with the name");
        Assert.That(c.ConfirmGuildName(51, "Good"), Is.False, "no item of the uid: the box stays");
    }

    [Test]
    [GameData]
    public void ANameChangeItemAsksTheNameChecksItAndItsConfirmUsesItWithTheName()
    {
        // ChangeCharName @0x140d236a0; HandleChangeCharNameButton @0x1419feae0 ("changeCharName,<input>") sends CheckCharName;
        // OnCheckCharNameResult @0x141737db0; HandleConfirmChangeCharNameButton @0x1419fce20
        Packs();
        var tables = NewModel().Tables;
        int id = new[] { 20300006, 20300222, 20300576, 20301429 }.FirstOrDefault(i => tables.Items.Get(i)?.FunctionName == "ChangeCharName");
        if (id == 0) Assert.Ignore("no name change item in this data");
        var (c, model, item, sent, boxes, raised) = UseSetup("ChangeCharName", id);
        Assert.That(c.UseItem(item, true), Is.True);
        var box = boxes.Single();
        Assert.That((box.Type, box.Msg, box.Extra, box.ItemUid, box.InputType, box.InputDefault, box.InputMaxChars, sent.Count, raised.Count),
            Is.EqualTo((10, model.Tables.Common(1), "changeCharName", 50L, 2, "", 12, 0, 0)));

        var checks = new List<(string, long)>();
        var mb = new MessageBoxController { data = box, CheckCharName = (n, u) => checks.Add((n, u)), CharacterNameError = n => n == "Bad" ? "refused" : null };
        Assert.That(mb.HandleArgTag(0, "changeCharName,"), Is.False, "an empty name keeps the box");
        Assert.That(mb.HandleArgTag(0, "changeCharName,Bad"), Is.False, "a refused name keeps the box");
        Assert.That(mb.HandleArgTag(1, "changeCharName,Good"), Is.True, "the other button closes");
        Assert.That(checks, Is.Empty);
        Assert.That(mb.HandleArgTag(0, "changeCharName,Good"), Is.True);
        Assert.That(checks, Is.EqualTo(new[] { ("Good", 50L) }));

        string Common(int i) => model.Tables.Common(i);
        var used = Ms2.Ui.CharNameChange.ResultBox(true, 50, "Good", "Me", Common);
        Assert.That((used.Type, used.Msg, used.Extra), Is.EqualTo((0, Ms2.Quest.ClientFormat.Format(Common(0x2a), "Good"), "")));
        Assert.That(Ms2.Ui.CharNameChange.ResultBox(false, 50, "Good", null, Common), Is.Null, "no local player: nothing");
        var confirm = Ms2.Ui.CharNameChange.ResultBox(false, 50, "Good", "Me", Common);
        Assert.That((confirm.Type, confirm.Msg, confirm.Extra, string.Join(",", confirm.Args)),
            Is.EqualTo((1, Ms2.Quest.ClientFormat.Format(Common(0x28), "Me", "Good"), "confirmChangeCharName", "50,Good")));
        var yes = new MessageBoxController { data = confirm, UseCharNameItem = c.ConfirmCharName };
        Assert.That(yes.HandlePlainTag(1, "confirmChangeCharName"), Is.True);
        Assert.That(sent, Is.Empty, "the no: nothing");
        Assert.That(yes.HandlePlainTag(0, "confirmChangeCharName"), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (50L, "Good") }), "the item used with the name");
        c.ConfirmCharName(51, "Other");
        Assert.That(sent.Count, Is.EqualTo(1), "no item of the uid: nothing");
    }

    [Test]
    [GameData]
    public void AChatEmoticonItemTellsItsPeriodThenAsks()
    {
        // ChatEmoticonAdd @0x140d1fba0: <v id="5" durationSec="2592000"/>; an endDate instead; SetItemById(id, rarity, 0)
        var (c, model, item, sent, boxes, raised) = UseSetup("ChatEmoticonAdd", 21100000);
        var t = model.Tables;
        var d = item.Data;
        string saved = d.FunctionParameter;
        try
        {
            Assert.That(d.HasFunctionXmlKey("durationSec"), Is.True);
            string head = Ms2.Quest.ClientFormat.Format(t.Common(InventoryController.ChatEmoticonUseKey), new ItemTooltip(model, 0).Name(item));
            string warn = t.Common(InventoryController.ChatEmoticonWarningKey);
            Assert.That(c.UseItem(item, true), Is.True);
            var box = boxes.Single();
            string span = BuffTooltip.FormatTimeSpan(t, long.Parse(d.FunctionXmlString("durationSec")), true, true, true, true);
            Assert.That(box.Msg, Is.EqualTo(head + Ms2.Quest.ClientFormat.Format(t.Common(InventoryController.ChatEmoticonDurationKey), span) + warn));
            Assert.That((box.Type, box.Extra, box.ItemUid, box.EnterAllowed, sent.Count, raised.Count),
                Is.EqualTo((0x11, InventoryController.UseFunctionItemTag, 50L, true, 0, 0)));
            Assert.That((box.ItemEntry.Item.ItemId, box.ItemEntry.Item.Rarity, box.ItemEntry.Count, ReferenceEquals(box.ItemEntry.Item, item)),
                Is.EqualTo((21100000, item.Rarity, 0, false)), "a new item of the id and rarity, count 0");
            d.FunctionParameter = "<v id=\"5\" endDate=\"2030-02-30-07-08-09\"/>";
            c.UseItem(item, true);
            Assert.That(boxes.Last().Msg, Is.EqualTo(head + Ms2.Quest.ClientFormat.Format(t.Common(InventoryController.ChatEmoticonEndDateKey), 2030, 3, 2, 7, 8) + warn),
                "the end date, its day carried into the next month");
            d.FunctionParameter = "<v id=\"5\" endDate=\"2030-13-01-00-00-00\"/>";
            Assert.That(c.UseItem(item, true), Is.False);
            d.FunctionParameter = "<v id=\"5\"/>";
            c.UseItem(item, true);
            Assert.That((boxes.Count, boxes.Last().Msg), Is.EqualTo((3, head + warn)), "a bad date: no box; no period: the description and warning");
        }
        finally { d.FunctionParameter = saved; }
    }

    [TestCase("2030-01-31-23-59-59", "2030-01-31 23:59:59")]
    [TestCase("2030-02-31-00-00-00", "2030-03-03 00:00:00")]
    [TestCase("2030-1-5-1-2-3", "2030-01-05 01:02:03")]
    [TestCase("2030-01-05", "2030-01-05 00:00:00")]
    [TestCase("1899-01-01-00-00-00", null)]
    [TestCase("2030-01-01-24-00-00", null)]
    [TestCase("", null)]
    public void TheEmoticonEndDateIsReadAsTheClientsScan(string text, string expected)
    {
        // FUN_14028e280 (commonutil.cpp:922): sscanf "%04d-%02d-%02d-%02d-%02d-%02d", fields it did not reach stay 0
        Assert.That(InventoryController.ParseDate(text)?.ToString("yyyy-MM-dd HH:mm:ss"), Is.EqualTo(expected));
    }

    [Test]
    [GameData]
    public void ARightClickPutsAQuickSlotItemOnTheBarAndAGemOnThroughMyInfo()
    {
        // InvenSlot::vfunc_14 (invenslot.cpp:904): mode 7 FUN_14092fac0, mode 12 EquipGem(item, -1, 0)
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(20000021) is not { IsQuickSlotUsable: true } || model.Tables.Items.Get(70200001) is not { IsGemItem: true })
            Assert.Ignore("no potion 20000021 or gem 70200001 in this data");
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20000021, Uid = 30, InventorySlot = 0, Amount = 3, Rarity = 1 } }));
        book.Apply(new ItemMessage.LoadTab(7, new[] { new EquipItem { Id = 70200001, Uid = 31, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        var raised = new List<string>(); c.Button += raised.Add;
        var bar = new List<long>(); var gems = new List<long>();
        string Slot(int id) { c.ShowTab(id / 10000000); c.Process(); return c.SlotNameOfItem(id); }
        c.OnCallback("notifySlotUse", new object[] { Slot(20000021), 1 });
        c.OnCallback("notifySlotUse", new object[] { Slot(70200001), 1 });
        Assert.That(raised, Is.EqualTo(new[] { "notifySlotUse", "notifySlotUse" }), "without the bar and my info: raised");
        c.AddToQuickSlot = i => bar.Add(i.Uid);
        MyInfoController open = null;
        c.FindMyInfoDialog = () => open;
        c.OnCallback("notifySlotUse", new object[] { Slot(20000021), 1 });
        c.OnCallback("notifySlotUse", new object[] { Slot(70200001), 1 });
        Assert.That((bar, raised.Count), Is.EqualTo((new[] { 30L }, 2)));

        // case 12 (invenslot.cpp:1026): EquipGem only when FindMyInfoDialog(0x2711) finds the dialog
        var view = new InventoryView(book);
        var sent = new List<(long, byte)>(); view.RequestEquipGem = (u, s) => sent.Add((u, s));
        var shown = new List<MessageBoxData>();
        var me = UiFixture.Character();
        var info = new MyInfoController { Inventory = view, ShowBox = shown.Add, Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints };
        var (rt, p) = src.Open(info.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        Assert.That(new UiHost(p, info, model).Load(), Is.True, "my info load: " + string.Join("; ", rt.Errors));
        c.OnCallback("notifySlotUse", new object[] { Slot(70200001), 1 });
        Assert.That((sent.Count, shown.Count, raised.Count), Is.EqualTo((0, 0, 2)), "my info not open: nothing");
        open = info;
        c.OnCallback("notifySlotUse", new object[] { Slot(70200001), 1 });
        Assert.That(sent.Count + shown.Count, Is.EqualTo(1), "my info open: its EquipGem (the request, or its bind box)");
        if (sent.Count == 1) Assert.That(sent[0], Is.EqualTo((31L, (byte)255)), "slot -1");
        else Assert.That(shown[0].ItemUid, Is.EqualTo(31L));
    }

    sealed class GemSlots : IDragSlotOwner, IGemSlotOwner
    {
        public readonly List<(string, long)> Dropped = new();
        public bool IsDragSlot(string name) => name.StartsWith("Gem.", StringComparison.Ordinal);
        public readonly List<string> Refreshed = new();
        public void RefreshSlot(string name) => Refreshed.Add(name);
        public void SlotDropUnresolved(string name) { }
        public bool GemSlotDroppedOnBag(string source, Item mine)
        {
            if (!IsDragSlot(source)) return false;
            Dropped.Add((source, mine?.Uid ?? 0));
            return true;
        }
    }

    [Test]
    [GameData]
    public void AGemSlotDroppedOnTheBagGoesToItsOwnerWithTheBagSlotsItem()
    {
        // InvenSlot::vfunc_18 (invenslot.cpp:1207): the gem slot branch gets this slot's item (FindItemByUid of m_nItemUid)
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(7, new[] { new EquipItem { Id = 70200001, Uid = 31, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
        var (_, c, _) = Load(model, book);
        c.ShowTab(7); c.Process();
        var raised = new List<string>(); c.Button += raised.Add;
        var gems = new GemSlots();
        c.SlotDroppedOn(InventoryController.SlotName(0), "Gem.2", gems);
        c.SlotDroppedOn(InventoryController.SlotName(1), "Gem.4", gems);
        Assert.That(gems.Dropped, Is.EqualTo(new[] { ("Gem.2", 31L), ("Gem.4", 0L) }));
        c.SlotDroppedOn(InventoryController.SlotName(0), "Other.0", gems);
        Assert.That((gems.Dropped.Count, raised.Count, gems.Refreshed.Contains("Other.0")), Is.EqualTo((2, 0, true)), "not a gem slot: the source's vfunc_10 (invenslot.cpp:1288), pushed again");
    }

    [Test]
    [GameData]
    public void ATreasureMapDoesNothingAsAPartyRecall()
    {
        // TreasureMap is registered with RecallParty's handler @0x140d1df70: returns 1, nothing done
        var (c, model, item, sent, boxes, raised) = UseSetup("TreasureMap", 30001025);
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((sent.Count, raised.Count, boxes.Count), Is.EqualTo((0, 0, 0)), "returns 1, nothing done, not raised");
    }

    [Test]
    [GameData]
    public void AnItemBoxOfTheOtherGenderShowsBox0x2d()
    {
        // OpenItemBox @0x140d259d0: PlaySystemSound(s_warningGender), FUN_140d73bc0(0x2d): a message box, not a notice
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var d = model.Tables.Items.Get(20300327);
        int saved = d.GenderLimit;
        try
        {
            d.GenderLimit = 1;
            var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
            book.Apply(new ItemMessage.LoadTab(2, new[] { new EquipItem { Id = 20300327, Uid = 30, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            var (_, c, _) = Load(model, book);
            c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Gender = 0, Equips = Array.Empty<EquipItem>() };
            var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
            var notices = new List<string>(); c.SystemNotice += notices.Add;
            var sounds = new List<string>(); c.WarningSound += sounds.Add;
            if (d.FunctionName != "OpenItemBox") Assert.Ignore("item 20300327 is not OpenItemBox in this data");
            // CanUseItem's gender check comes first with the same box: go past it to the handler's own
            Assert.That(c.OpenItemBox(c.FindItem(30)), Is.False);
            Assert.That((boxes.Single().Type, boxes.Single().Msg, notices.Count, sounds.Single()),
                Is.EqualTo((0, model.Tables.Common(0x2d), 0, InventoryController.GenderWarningSound)));
        }
        finally { d.GenderLimit = saved; }
    }

    /// <summary>The first item of the data set with the function (the item files' order), or ignored when none has it.</summary>
    static int FirstItemOf(string function)
    {
        var model = NewModel();
        foreach (int id in ItemFunctionSweepTests.ItemIds(Packs()))
            if (model.Tables.Items.Get(id)?.FunctionName == function) return id;
        Assert.Ignore($"no {function} item in this data");
        return 0;
    }

    [Test]
    [GameData]
    public void ADungeonBoxAsksUnlessItsRoomsRewardsAreUsedUp()
    {
        // OpenDungeonItemBox @0x140d24e70 (unit_140d1ae30_itemfunctiondispatch.cpp:1596)
        int id = FirstItemOf("OpenDungeonItemBox");
        var (c, model, item, sent, boxes, raised) = UseSetup("OpenDungeonItemBox", id);
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That((raised.Single(), boxes.Count, sent.Count), Is.EqualTo(("notifySlotUse", 0, 0)), "no record hook: raised");
        raised.Clear();
        uint asked = 0;
        (int, int)? count = (0, 2);
        c.DungeonRewardCount = r => { asked = r; return count; };
        Assert.That(c.UseItem(item, true), Is.True);
        Assert.That(asked, Is.EqualTo((uint)(item.Data.FunctionArgInt(0, 0) * 1000 + item.Data.FunctionArgInt(1, 0))), "MakeDungeonRoomId(arg 0, arg 1)");
        var box = boxes.Single();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.EnterAllowed, box.Msg), Is.EqualTo((0x11, InventoryController.UseFunctionItemTag, 50L, true,
            model.Tables.Common(InventoryController.DungeonBoxKey))));
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), "it asks first");
        count = (2, 2);
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That((boxes.Count, boxes[1].Type, boxes[1].Msg), Is.EqualTo((2, 0, model.Tables.Common(InventoryController.DungeonCountKey))), "the count is used up");
        count = null;
        Assert.That(c.UseItem(item, true), Is.False);
        Assert.That((boxes.Count, sent.Count, raised.Count), Is.EqualTo((2, 0, 0)), "no room: nothing");
    }

    [Test]
    [GameData]
    public void ACoupleEffectBoxAsksTheReceiversNameThenConfirmsItBeforeTheUse()
    {
        // OpenCoupleEffectBox @0x140d203f0, UIInventoryDialog::FUN_14199ac30 and OnCoupleEffectSendConfirm @0x14199b100
        int id = FirstItemOf("OpenCoupleEffectBox");
        var (c, model, item, sent, boxes, raised) = UseSetup("OpenCoupleEffectBox", id);
        var errors = new List<string>(); c.UpdateBoxError = errors.Add;
        var notices = new List<string>(); c.NoticeText += notices.Add;
        c.CoupleNameError = n => n == "bad" ? "refused" : null;
        Assert.That(c.UseItem(item, true), Is.True);
        var ask = boxes.Single();
        Assert.That((ask.Type, ask.Msg, ask.InputType, ask.InputMaxChars, ask.ArgLong(0, 0), ask.HasCallback),
            Is.EqualTo((10, model.Tables.Common(InventoryController.CoupleEffectNameKey), 2, 12, 50L, true)));
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)));
        ask.ClickedTag = "";
        Assert.That(ask.InvokeCallback(1, null), Is.True, "not OK closes");
        Assert.That(ask.InvokeCallback(0, null), Is.False, "no name: the box stays");
        Assert.That(errors.Single(), Is.EqualTo(model.Tables.Common(0xd)));
        ask.ClickedTag = "bad,";
        Assert.That(ask.InvokeCallback(0, null), Is.False);
        Assert.That(notices.Single(), Is.EqualTo("refused"), "the check's message");
        ask.ClickedTag = ",Pal,";
        Assert.That(ask.InvokeCallback(0, null), Is.True);
        var confirm = boxes[1];
        Assert.That((confirm.Type, confirm.Msg, confirm.ArgLong(0, 0), confirm.ArgString(1, "")),
            Is.EqualTo((1, Ms2.Quest.ClientFormat.Format(model.Tables.Common(InventoryController.CoupleEffectConfirmKey) ?? "", "Pal"), 50L, "Pal")));
        Assert.That(sent, Is.Empty, "nothing before the confirm");
        Assert.That(confirm.InvokeCallback(1, null), Is.True);
        Assert.That((boxes.Count, boxes[2].Type, sent.Count), Is.EqualTo((3, 10, 0)), "no: the name box again");
        Assert.That(confirm.InvokeCallback(0, null), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (50L, "Pal") }), "yes: the use with the name");
    }

    [Test]
    [GameData]
    public void TheItemRenameBoundsAreTheUgcNameConstants()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var k = FeatureElements.Constants(packs);
        Assert.That(tables.UgcNameLengthMin, Is.EqualTo(k.Int("UgcNameLengthMin", 3)));
        Assert.That(tables.UgcNameLengthMax, Is.EqualTo(k.Int("UgcNameLengthMax", 14)));
        var checker = Ms2.Formats.Text.BanTextChecker.FromPacks(packs, "en");
        string Name(int n) => new string('a', n);
        Assert.That(checker.CheckItemName(Name(tables.UgcNameLengthMin - 1), tables.UgcNameLengthMin, tables.UgcNameLengthMax, out _), Is.Not.EqualTo(0));
        Assert.That(checker.CheckItemName(Name(tables.UgcNameLengthMin), tables.UgcNameLengthMin, tables.UgcNameLengthMax, out _), Is.EqualTo(0));
        Assert.That(checker.CheckItemName(Name(tables.UgcNameLengthMax), tables.UgcNameLengthMin, tables.UgcNameLengthMax, out _), Is.EqualTo(0));
        Assert.That(checker.CheckItemName(Name(tables.UgcNameLengthMax + 1), tables.UgcNameLengthMin, tables.UgcNameLengthMax, out _), Is.Not.EqualTo(0));
    }

    [Test]
    [GameData]
    public void TheItemRenameBoxOpensOnlyWhileTheInventoryIsOpen()
    {
        // FUN_141405440 @0x141405440 (invenslot.cpp:587): the box is shown only when UIDialog::FUN_141924630 (vfunc_55() == 0) holds
        int id = FirstItemOf("OpenCoupleEffectBox");
        var (c, _, item, _, boxes, _) = UseSetup("OpenCoupleEffectBox", id);
        c.InventoryClosed = () => true;
        c.OpenItemRename(item);
        Assert.That(boxes, Is.Empty, "a closed inventory shows no rename box");
        c.InventoryClosed = null;
        Assert.That(c.IsClosed, Is.False);
        c.OpenItemRename(item);
        Assert.That(boxes.Count, Is.EqualTo(1), "the open inventory shows it");
    }

    [Test]
    [GameData]
    public void TheItemRenameBoxSendsNameChangeOnlyForANewValidName()
    {
        // FUN_141405440 @0x141405440 (invenslot.cpp:579) and UIInventoryDialog::FUN_14199b4e0 (uiinventorydialog.cpp:1396-1436)
        int id = FirstItemOf("OpenCoupleEffectBox");
        var (c, model, item, _, boxes, _) = UseSetup("OpenCoupleEffectBox", id);
        var errors = new List<string>(); c.UpdateBoxError = errors.Add;
        var wire = new List<Ms2.Net.Wire.IOutPacket>(); c.SendItemRename = wire.Add;
        c.ItemNameError = n => n == "bad" ? "refused" : null;
        c.OpenItemRename(item);
        var box = boxes.Single();
        Assert.That((box.Type, box.Msg, box.InputType, box.InputMaxChars, box.ArgLong(0, 0), box.HasCallback),
            Is.EqualTo((10, model.Tables.Common(InventoryController.ItemRenameTextId), 2, 12, 50L, true)));
        string old = box.ArgString(1, "");
        box.ClickedTag = "";
        Assert.That(box.InvokeCallback(1, null), Is.True, "not OK closes");
        Assert.That(box.InvokeCallback(0, null), Is.False, "no name: the box stays, no message");
        box.ClickedTag = new string('a', 0x20);
        Assert.That(box.InvokeCallback(0, null), Is.False, "0x20 characters: the box stays");
        Assert.That((errors.Count, wire.Count), Is.EqualTo((0, 0)));
        box.ClickedTag = "bad,";
        Assert.That(box.InvokeCallback(0, null), Is.False);
        Assert.That(errors.Single(), Is.EqualTo("refused"));
        box.ClickedTag = "," + old + ",";
        Assert.That(box.InvokeCallback(0, null), Is.False, "the old name");
        Assert.That(errors[1], Is.EqualTo(model.Tables.Common(InventoryController.ItemRenameSameId)));
        Assert.That(wire, Is.Empty);
        box.ClickedTag = "Spear,";
        Assert.That(box.InvokeCallback(0, null), Is.True);
        var sent = (Ms2.Net.Packets.ItemNameChangeRequest) wire.Single();
        Assert.That((sent.ItemUid, sent.Name), Is.EqualTo((50L, "Spear")));
    }

    /// <summary>The Lullu key lookups: Unk_Inventory::FUN_140a5f7b0 counts every bag item of the tag (inventory.cpp:835),
    /// FindItemByTag finds one (:630); an item of another tag or none adds nothing.</summary>
    [Test]
    [GameData]
    public void TheTagCountAndFindTakeEveryBagItemOfTheTag()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        int tag = ItemTags.ByName("LulluKey");
        int key = model.Tables.Items.TagItemId(tag);
        if (tag == 0 || key == 0) Assert.Ignore("no LulluKey item in this data");
        int other = ItemFunctionSweepTests.ItemIds(packs).First(i => i != key && model.Tables.Items.Get(i) is { } d && ItemTags.ByName(d.StringTag) != tag);
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        var (_, c, _) = Load(model, book);
        Assert.That((c.BagCountOfTag(tag), c.FindFirstByTag(tag)), Is.EqualTo((0, (Item)null)));
        book.Apply(new ItemMessage.LoadTab(key / 10000000, new[]
        {
            new EquipItem { Id = key, Uid = 61, InventorySlot = 0, Amount = 3, Rarity = 1 },
            new EquipItem { Id = key, Uid = 62, InventorySlot = 1, Amount = 2, Rarity = 1 },
        }));
        if (other / 10000000 != key / 10000000)
            book.Apply(new ItemMessage.LoadTab(other / 10000000, new[] { new EquipItem { Id = other, Uid = 63, InventorySlot = 0, Amount = 7, Rarity = 1 } }));
        Assert.That(c.BagCountOfTag(tag), Is.EqualTo(5));
        Assert.That(c.FindFirstByTag(tag)?.ItemId, Is.EqualTo(key));
        Assert.That(c.BagCountOfTag(0), Is.Zero, "tag 0 counts nothing");
    }

    /// <summary>The box item kinds: RegisterItemUseFuncs' box handlers (unit_140d1ae30_itemfunctiondispatch.cpp:373) and any
    /// other function of the data named a box (those go to the plain use request).</summary>
    static readonly string[] BoxFunctions =
    {
        "OpenItemBox", "OpenItemBoxWithKey", "OpenDungeonItemBox", "SelectItemBox", "OpenItemBoxLullu", "OpenItemBoxLulluSimple",
        "OpenPetBox", "OpenCoupleEffectBox", "TreasureMap", "OpenItemBoxLimitedQuantity", "OpenGachaBox",
    };

    static bool IsBoxFunction(string name) => BoxFunctions.Contains(name)
        || name.Contains("Box", StringComparison.OrdinalIgnoreCase) || name == "HongBao";

    /// <summary>
    /// Whole list: every box item of the data set (needs MS2_DATA) used from the bag (UseItem, unit_140d1ae30_itemfunctiondispatch.cpp:491),
    /// counted by what it did: the use request, a box, a dialog, nothing (TreasureMap: RecallParty's handler @0x140d1df70), or
    /// raised as an unported handler. No kind may be raised, and nothing is sent before the server answers for the kinds that ask
    /// or open a dialog first.
    /// </summary>
    [Test]
    [GameData]
    public void EveryBoxItemOfTheDataIsUsedByItsHandler()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        var (_, c, _) = Load(model, book);
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var raised = new List<string>(); c.Button += raised.Add;
        var dialogs = new List<string>();
        c.OpenMultiBox = (_, _, _, _) => dialogs.Add("multi");
        c.OpenSelectBox = _ => dialogs.Add("select");
        c.OpenGachaBox = _ => dialogs.Add("gacha");
        c.OpenLulluBox = _ => dialogs.Add("lullu");
        c.DungeonRewardCount = _ => (0, 1);
        var kinds = new SortedDictionary<string, int[]>(StringComparer.Ordinal);   // items, sent, box, dialog, nothing, raised
        var first = new Dictionary<string, int>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (model.Tables.Items.Get(id) is not { HasFunction: true } d || !IsBoxFunction(d.FunctionName)) continue;
            long uid = 1000 + kinds.Values.Sum(v => v[0]);   // one uid per item
            book.Apply(new ItemMessage.Reset(id / 10000000));   // the tab emptied first: a load does not drop the slot's old item
            book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = uid, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            var item = c.FindItem(uid);
            Assert.That(item?.ItemId, Is.EqualTo(id));
            int s0 = sent.Count, b0 = boxes.Count, d0 = dialogs.Count, r0 = raised.Count;
            c.UseItem(item, true);
            if (!kinds.TryGetValue(d.FunctionName, out var k)) { kinds[d.FunctionName] = k = new int[6]; first[d.FunctionName] = id; }
            k[0]++;
            if (raised.Count > r0) k[5]++;
            else if (dialogs.Count > d0) k[3]++;
            else if (boxes.Count > b0) k[2]++;
            else if (sent.Count > s0) k[1]++;
            else k[4]++;
        }
        foreach (var (name, k) in kinds)
            TestContext.Out.WriteLine($"  {name}: {k[0]} (first {first[name]}): sent {k[1]}, box {k[2]}, dialog {k[3]}, nothing {k[4]}, raised {k[5]}");
        Assert.That(kinds, Is.Not.Empty, "the data has box items");
        Assert.That(kinds.Where(p => p.Value[5] > 0).Select(p => p.Key), Is.Empty, "a box kind whose handler is not ported");
        foreach (var name in new[] { "OpenItemBox", "SelectItemBox", "OpenGachaBox", "OpenItemBoxLullu", "OpenItemBoxLulluSimple", "OpenCoupleEffectBox", "OpenDungeonItemBox", "OpenItemBoxWithKey" })
            if (kinds.TryGetValue(name, out var k)) Assert.That(k[1], Is.Zero, $"{name} asks or opens its dialog first, nothing sent");
        if (kinds.TryGetValue("TreasureMap", out var map)) Assert.That(map[4], Is.EqualTo(map[0]), "TreasureMap: 1, nothing done");
    }

    /// <summary>
    /// Whole list: every PetExtraction scroll of the data set (needs MS2_DATA) used from the bag runs PetExtraction (@0x140d21a10):
    /// without GemPetSkin (feature 0x6c) nothing; with it SetScrollUid and the open of 0x4f4a, nothing when it is already open;
    /// nothing is sent and nothing raised.
    /// </summary>
    [Test]
    [GameData]
    public void EveryPetExtractionScrollOpensItsDialog()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        var (_, c, _) = Load(model, book);
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var raised = new List<string>(); c.Button += raised.Add;
        var opened = new List<long>();
        bool open = false;
        c.OpenPetExtraction = i => opened.Add(i.Uid);
        c.IsDialogOpen = id => id == PetExtractionScrollDialogController.UiId && open;
        int n = 0;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (model.Tables.Items.Get(id) is not { HasFunction: true, FunctionName: "PetExtraction" }) continue;
            long uid = 1000 + n++;
            book.Apply(new ItemMessage.Reset(id / 10000000));
            book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = uid, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            var item = c.FindItem(uid);
            model.FeatureEnabledByName = _ => false;
            open = false;
            c.UseItem(item, true);
            Assert.That(opened, Is.Empty, $"{id}: no GemPetSkin, no dialog");
            model.FeatureEnabledByName = f => f == FeatureTable.Names[PetExtractionScrollDialogController.FeatureId - 1];
            open = true;
            c.UseItem(item, true);
            Assert.That(opened, Is.Empty, $"{id}: already open");
            open = false;
            c.UseItem(item, true);
            Assert.That(opened, Is.EqualTo(new[] { uid }), $"{id}: SetScrollUid and the open");
            opened.Clear();
        }
        TestContext.Out.WriteLine($"PetExtraction scrolls: {n}");
        Assert.That(n, Is.GreaterThan(0), "the data has PetExtraction scrolls");
        Assert.That((sent.Count, boxes.Count, raised.Count), Is.EqualTo((0, 0, 0)));
    }

    /// <summary>Every OpenPetBox item opens the pet box (@0x140d222f0, ItemUseDialog on 0x4f2c: nothing while it is open) and
    /// every PetTraining item the pet training window (@0x140d21f50: open, the s_pet_training_dialog_already_open box).</summary>
    [Test]
    [GameData]
    public void EveryPetBoxAndPetTrainingItemOpensItsDialog()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        var (_, c, _) = Load(model, book);
        var sent = new List<(long, string)>(); c.View.RequestUse = (u, a) => sent.Add((u, a));
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var raised = new List<string>(); c.Button += raised.Add;
        var opened = new List<(string, long)>();
        bool open = false;
        c.OpenPetBox = i => opened.Add(("box", i.Uid));
        c.OpenPetTraining = i => opened.Add(("training", i.Uid));
        c.IsDialogOpen = id => open && (id == ItemPetBoxDialogController.UiId || id == ItemPetTrainingDialogController.UiId);
        int petBoxes = 0, trainings = 0, n = 0;
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (model.Tables.Items.Get(id) is not { HasFunction: true, FunctionName: "OpenPetBox" or "PetTraining" } d) continue;
            bool training = d.FunctionName == "PetTraining";
            if (training) trainings++; else petBoxes++;
            long uid = 1000 + n++;
            book.Apply(new ItemMessage.Reset(id / 10000000));
            book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = uid, InventorySlot = 0, Amount = 1, Rarity = 1 } }));
            var item = c.FindItem(uid);
            open = true;
            c.UseItem(item, true);
            Assert.That(opened, Is.Empty, $"{id}: already open");
            Assert.That(boxes.Count, Is.EqualTo(training ? 1 : 0), $"{id}: the already-open box is the training's only");
            boxes.Clear();
            open = false;
            c.UseItem(item, true);
            Assert.That(opened, Is.EqualTo(new[] { (training ? "training" : "box", uid) }), $"{id}: the open");
            opened.Clear();
        }
        TestContext.Out.WriteLine($"OpenPetBox items: {petBoxes}, PetTraining items: {trainings}");
        if (n == 0) Assert.Ignore("no OpenPetBox or PetTraining item in this data");
        Assert.That((sent.Count, boxes.Count, raised.Count), Is.EqualTo((0, 0, 0)));
    }

    /// <summary>A potion in the bag shows its skill's cooldown: the slot is built with the time left (ASSlot::FUN_1409c3860 ->
    /// FUN_1409c2af0, asitemslot.cpp:1032) and the cooldown events reach its movie (InvenSlot::vfunc_23 / 24, invenslot.cpp:1664),
    /// which call the slot's onCooldownStart(remain, total) / onCooldownEnd.</summary>
    [Test]
    [GameData]
    public void ABagPotionShowsItsSkillsCooldown()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var skills = model.Tables.Skills;
        int id = ItemFunctionSweepTests.ItemIds(packs).First(i => model.Tables.Items.Get(i) is { Type: 2, SkillId: > 0 } d
            && skills.GetSkillData((uint)d.SkillId) is { Condition.UseCoolDownShowUI: true } s && s.GetLevelData(1) is { Cooldown: > 0 });
        uint skill = (uint)model.Tables.Items.Get(id).SkillId;
        float total = skills.GetSkillData(skill).GetLevelData(1).Cooldown;
        float left = total * 0.5f;
        var book = Book();
        book.Apply(new ItemMessage.LoadTab(id / 10000000, new[] { new EquipItem { Id = id, Uid = 77, InventorySlot = 0, Amount = 5, Rarity = 1 } }));
        var calls = new List<string>();
        void Count(string n) { if (n.Contains("onCooldown")) calls.Add(n); }
        var (h, c, _) = Load(model, book);
        c.SlotWorld = () => new Skills.SlotWorld
        {
            Tables = skills, ItemData = model.Tables.Items.Get, Level = 99, HasPc = true, IsRiding = true,   // riding: the level 1 row (invenslot.cpp:505)
            CooldownRemain = (_, _) => left,
        };
        model.ItemSlotSources ??= new();
        model.ItemSlotSources.SkillCooldown = item => Skills.SkillSlotState.ItemSlotCooldown(c.SlotWorld(), (uint)item.Data.SkillId);
        c.ShowTab(id / 10000000);
        for (int i = 0; i < 4; i++) { c.Process(); h.Player.Tick(); }
        var slot = (AsObject)h.ToAs(c.GetBinding(InventoryController.SlotName(0)));
        Assert.That((float)Rt.ToNumber(h.Get(slot, "remainTime")), Is.EqualTo(left).Within(0.001f), "built with the time left");
        Assert.That((float)Rt.ToNumber(h.Get(slot, "totalTime")), Is.EqualTo(total).Within(0.001f));
        Interp.OnCall += Count;
        try
        {
            ulong key = skills.GetSkillData(skill).CooldownKey;
            c.OnCooldownStarted(key);
            Assert.That(calls.Count(n => n.EndsWith("onCooldownStart", StringComparison.Ordinal)), Is.EqualTo(1), string.Join(",", calls));
            c.OnCooldownStarted(key + (3ul << 40));
            Assert.That(calls.Count, Is.EqualTo(1), "another key: no slot takes it");
            left = 0;
            c.OnCooldownEnded(key);
            Assert.That(calls.Count(n => n.EndsWith("onCooldownEnd", StringComparison.Ordinal)), Is.EqualTo(1), string.Join(",", calls));
        }
        finally { Interp.OnCall -= Count; }
    }

    /// <summary>ItemActiveCodiTab @0x140d1dfa0 (unit_140d1ae30_itemfunctiondispatch.cpp:807-869): every ItemActiveCodiTab item
    /// in the data set is swept, and every period state (0 feature off, 2 already limitless, 1 active period + max-day cap +
    /// limitless upgrade, 3 expired, 4 not started) produces the exact refusal or type-0x11 confirm box whose Yes sends UseItem.</summary>
    [Test]
    [GameData]
    public void ItemActiveCodiTabHandlesPeriodStatesRefusalsAndConfirmBox()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var codiIds = ItemFunctionSweepTests.ItemIds(packs)
            .Where(i => model.Tables.Items.Get(i)?.FunctionName == "ItemActiveCodiTab")
            .ToList();
        TestContext.Out.WriteLine($"ItemActiveCodiTab items in data: {codiIds.Count} [{string.Join(", ", codiIds.Take(10))}]");
        if (codiIds.Count == 0) Assert.Ignore("no ItemActiveCodiTab item in this data");

        int periodId = codiIds.FirstOrDefault(i => model.Tables.Items.Get(i).FunctionArgInt(0, 0) > 0);
        int limitlessId = codiIds.FirstOrDefault(i => model.Tables.Items.Get(i).FunctionArgInt(0, 0) == 0);
        Assert.That(periodId, Is.Not.Zero, "data has at least one timed ItemActiveCodiTab item");

        long now = 1_700_000_000;
        var wearer = new PcInfo { Level = 70, JobGroup = 10, Gender = 0, CodiStart = 0, CodiEnd = 0 };
        var extra = limitlessId != 0 ? new[] { new EquipItem { Id = limitlessId, Uid = 51, InventorySlot = 1, Amount = 1, Rarity = 1 } } : Array.Empty<EquipItem>();
        var (c, m, periodItem, sent, boxes, raised) = UseSetup("ItemActiveCodiTab", periodId, extra);
        var t = m.Tables;
        c.View.ServerTime = () => now;
        c.Wearer = () => wearer;
        int nDays = periodItem.Data.FunctionArgInt(0, 0);
        uint maxDays = 999u; // Constants CodiTabMaxDay default (unit_1402ab440_constantsblocks.cpp:1122)

        // 1. State 0 (feature 0x8e disabled): returns false, no box, nothing sent, nothing raised
        m.FeatureEnabledByName = null;
        m.Features.Remove(0x8e);
        Assert.That(c.UseItem(periodItem, true), Is.False);
        Assert.That((boxes.Count, sent.Count, raised.Count), Is.EqualTo((0, 0, 0)));

        // Enable feature 0x8e for remaining states
        m.Features.Add(0x8e);

        // 2. State 4 (never started, CodiStart == 0): type-0x11 confirm box with s_msg_item_active_codi_tab_period
        Assert.That(c.UseItem(periodItem, true), Is.True);
        Assert.That(boxes, Has.Count.EqualTo(1), "state 4 must open a confirm box, not fall through to notifySlotUse");
        var box = boxes.Last();
        Assert.That((box.Type, box.Extra, box.ItemUid, box.EnterAllowed, box.Btn0, box.Btn1),
            Is.EqualTo((0x11, InventoryController.UseFunctionItemTag, 50L, false, MessageBoxData.Common(0x477), MessageBoxData.Common(0x478))));
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(t.Common("s_msg_item_active_codi_tab_period") ?? "", (uint)nDays)));
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)), "nothing sent before confirm");

        // Confirm Yes sends RequestUse(uid, ""); Cancel sends nothing
        var mb = new MessageBoxController { UseFunctionItem = c.ConfirmUseFunctionItem, data = box };
        Assert.That(mb.HandlePlainTag(1, InventoryController.UseFunctionItemTag), Is.True);
        Assert.That(sent, Is.Empty, "cancel sends nothing");
        Assert.That(mb.HandlePlainTag(0, InventoryController.UseFunctionItemTag), Is.True);
        Assert.That(sent, Is.EqualTo(new[] { (50L, "") }), "confirm yes sends plain use");
        sent.Clear();

        // 3. State 3 (expired, now >= CodiEnd): same period confirm box
        wearer.CodiStart = now - 86400 * 60;
        wearer.CodiEnd = now - 10;
        Assert.That(c.UseItem(periodItem, true), Is.True);
        Assert.That((boxes.Last().Type, boxes.Last().Msg),
            Is.EqualTo((0x11, Ms2.Quest.ClientFormat.Format(t.Common("s_msg_item_active_codi_tab_period") ?? "", (uint)nDays))));
        Assert.That(sent, Is.Empty);

        // 4. State 2 (already limitless, CodiStart > 0 && CodiEnd == 0): type-0 refusal box
        wearer.CodiStart = now - 86400;
        wearer.CodiEnd = 0;
        Assert.That(c.UseItem(periodItem, true), Is.True);
        Assert.That((boxes.Last().Type, boxes.Last().Msg),
            Is.EqualTo((0, t.Common("s_msg_item_active_codi_tab_already_limitless") ?? "")));
        Assert.That(sent, Is.Empty);

        // 5. State 1 (active with end) within maxDays: confirm box with s_msg_item_active_codi_tab_add_period
        wearer.CodiStart = now - 86400;
        wearer.CodiEnd = wearer.CodiStart + (long)(maxDays - (uint)nDays) * 86400L; // exact maxDays, 0 remainder seconds -> allowed
        Assert.That(c.UseItem(periodItem, true), Is.True);
        Assert.That((boxes.Last().Type, boxes.Last().Msg),
            Is.EqualTo((0x11, Ms2.Quest.ClientFormat.Format(t.Common("s_msg_item_active_codi_tab_add_period") ?? "", (uint)nDays))));

        // State 1 exact maxDays + 1 second (CTimeSpan::GetSeconds() == 1 > 0): refused with s_msg_item_active_codi_tab_max
        wearer.CodiEnd = wearer.CodiStart + (long)(maxDays - (uint)nDays) * 86400L + 1;
        Assert.That(c.UseItem(periodItem, true), Is.True);
        Assert.That((boxes.Last().Type, boxes.Last().Msg),
            Is.EqualTo((0, Ms2.Quest.ClientFormat.Format(t.Common("s_msg_item_active_codi_tab_max") ?? "", maxDays))));

        // State 1 strictly over maxDays: refused with s_msg_item_active_codi_tab_max
        wearer.CodiEnd = wearer.CodiStart + (long)maxDays * 86400L;
        Assert.That(c.UseItem(periodItem, true), Is.True);
        Assert.That((boxes.Last().Type, boxes.Last().Msg),
            Is.EqualTo((0, Ms2.Quest.ClientFormat.Format(t.Common("s_msg_item_active_codi_tab_max") ?? "", maxDays))));
        Assert.That(sent, Is.Empty);

        // 6. Limitless item (nDays == 0): state 1 -> already_period_use_limitless; state 4 -> limitless
        if (limitlessId != 0)
        {
            var limItem = c.FindItem(51);
            wearer.CodiStart = now - 86400;
            wearer.CodiEnd = now + 86400 * 10;
            Assert.That(c.UseItem(limItem, true), Is.True);
            Assert.That((boxes.Last().Type, boxes.Last().Msg),
                Is.EqualTo((0x11, t.Common("s_msg_item_active_codi_tab_already_period_use_limitless") ?? "")));

            wearer.CodiStart = 0; wearer.CodiEnd = 0;
            Assert.That(c.UseItem(limItem, true), Is.True);
            Assert.That((boxes.Last().Type, boxes.Last().Msg),
                Is.EqualTo((0x11, t.Common("s_msg_item_active_codi_tab_limitless") ?? "")));
        }

        // Sweep every ItemActiveCodiTab item in the data set on an inactive tab: none fall through to notifySlotUse
        wearer.CodiStart = 0; wearer.CodiEnd = 0;
        foreach (int id in codiIds)
        {
            var it = Item.Create(t.Items, id, 1);
            it.Uid = 1000 + id;
            int beforeBoxes = boxes.Count;
            Assert.That(c.UseItem(it, true), Is.True, $"item {id}");
            Assert.That((boxes.Count, boxes.Last().Type), Is.EqualTo((beforeBoxes + 1, 0x11)), $"item {id} shows confirm box");
        }
        Assert.That((sent.Count, raised.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    [GameData]
    public void CreateReactorChecksConditionsFlushesSyncAndSendsPlainUse()
    {
        // CreateReactor @0x140d1ef50 (unit_140d1ae30_itemfunctiondispatch.cpp:922-929): arg 0 is the reactor id,
        // CanCreateReactor (reactor.cpp:532-555) gates the use and shows FUN_140b7b7a0's notice on refusal, then
        // MyPC::FUN_14152e0c0 flushes state sync and FUN_140a63880 sends ItemUse(item, "").
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var reactorItems = ItemFunctionSweepTests.ItemIds(packs)
            .Where(i => model.Tables.Items.Get(i)?.FunctionName == "CreateReactor")
            .ToList();
        var reactors = new FieldReactors(new Ms2.Formats.World.ReactorTable(packs));
        TestContext.Out.WriteLine($"CreateReactor items in {DataSets.Var}: {reactorItems.Count} ({string.Join(", ", reactorItems)})");
        Assert.That(reactorItems, Is.Not.Empty, $"expected CreateReactor items in {DataSets.Var}");
        foreach (int rid in reactorItems)
        {
            int arg0 = model.Tables.Items.Get(rid).FunctionArgInt(0, 0);
            Assert.That(arg0, Is.GreaterThan(0), $"item {rid} reactor arg 0");
            Assert.That(reactors.DataOf(arg0), Is.Not.Null, $"item {rid} reactor {arg0} in reactor table");
        }

        // Verify the full refusal/flush/send sequence on reactorItems[0], then exercise UseItem on every CreateReactor item.
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        var byTab = reactorItems.Select((id, idx) => (Id: id, Uid: 50L + idx, Tab: id / 10000000)).GroupBy(x => x.Tab);
        foreach (var grp in byTab)
            book.Apply(new ItemMessage.LoadTab(grp.Key, grp.Select((x, slot) => new EquipItem { Id = x.Id, Uid = x.Uid, InventorySlot = (short)slot, Amount = 1, Rarity = 1 }).ToArray()));
        var (_, c, _) = Load(model, book);
        var sent = new List<(long, string)>();
        var notices = new List<string>(); c.SystemNotice += notices.Add;
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        var raised = new List<string>(); c.Button += raised.Add;
        var order = new List<string>();
        c.FlushSync = () => order.Add("flush");
        c.View.RequestUse = (u, a) => { order.Add($"use:{u}:{a}"); sent.Add((u, a)); };

        var firstItem = c.FindItem(50);
        int firstExpectedReactorId = model.Tables.Items.Get(reactorItems[0]).FunctionArgInt(0, 0);

        // Unwired: falls through to notifySlotUse and sends nothing
        Assert.That(c.UseItem(firstItem, true), Is.True);
        Assert.That((raised, sent, notices, order), Is.EqualTo((new[] { "notifySlotUse" }, Array.Empty<(long, string)>(), Array.Empty<string>(), Array.Empty<string>())));
        raised.Clear();

        int seenReactorId = 0;
        int checkResult = 0;
        c.CheckCreateReactor = id => { seenReactorId = id; return checkResult; };

        // Refusal codes 1..6 emit matching notice keys and never flush or send
        for (int code = 1; code <= 6; code++)
        {
            checkResult = code;
            Assert.That(c.UseItem(firstItem, true), Is.False);
            Assert.That(seenReactorId, Is.EqualTo(firstExpectedReactorId));
            Assert.That(notices[^1], Is.EqualTo(FieldReactors.CreateErrorKey(code)));
            Assert.That((sent, order, raised, boxes), Is.EqualTo((Array.Empty<(long, string)>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<MessageBoxData>())));
        }

        // Silent refusal (-1, no local player): no notice, no flush, no send
        int noticeCount = notices.Count;
        checkResult = -1;
        Assert.That(c.UseItem(firstItem, true), Is.False);
        Assert.That((notices.Count, sent.Count, order.Count), Is.EqualTo((noticeCount, 0, 0)));

        // Passing check on every CreateReactor item in the dataset: checks its reactor arg0, flushes sync, sends ItemUse(uid, "")
        checkResult = 0;
        for (int i = 0; i < reactorItems.Count; i++)
        {
            long uid = 50L + i;
            int expectedReactorId = model.Tables.Items.Get(reactorItems[i]).FunctionArgInt(0, 0);
            seenReactorId = 0;
            order.Clear();
            sent.Clear();
            Assert.That(c.UseItem(c.FindItem(uid), true), Is.True, $"item {reactorItems[i]}");
            Assert.That(seenReactorId, Is.EqualTo(expectedReactorId), $"item {reactorItems[i]} reactor id");
            Assert.That(order, Is.EqualTo(new[] { "flush", $"use:{uid}:" }), $"item {reactorItems[i]} order");
            Assert.That((sent, notices.Count, raised.Count, boxes.Count), Is.EqualTo((new[] { (uid, "") }, noticeCount, 0, 0)), $"item {reactorItems[i]} send");
        }
    }

    /// <summary>The dagger swap sound (invenslot.cpp:1572-1580): the tooltip of a dagger in the bag plays it with Shift held
    /// and a dagger in the left hand, and not in any other case.</summary>
    [Test, GameData]
    public void ADaggerComparedWithTheLeftHandPlaysItsSwapSound()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        const int dagger = 13100001, sword = 13200001;
        Assert.That(WornEquipment.IsDualWieldWeapon(model.Tables.Items.Get(dagger)), Is.True);
        Assert.That(WornEquipment.IsDualWieldWeapon(model.Tables.Items.Get(sword)), Is.False);
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(1, new[] {
            new EquipItem { Id = dagger, Uid = 10, InventorySlot = 0, Amount = 1, Rarity = 1 },
            new EquipItem { Id = sword, Uid = 11, InventorySlot = 1, Amount = 1, Rarity = 1 } }));
        var (h, c, _) = Load(model, book);
        c.View.ServerTime = () => 1000;
        static EquipItem Worn(int id, long uid, EquipSlot slot) => new() { Id = id, Uid = uid, Slot = slot, Rarity = 1 };
        EquipItem right = Worn(dagger, 1, EquipSlot.RH), left = Worn(dagger, 2, EquipSlot.LH);
        var worn = new[] { right, left };
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = worn };
        bool shift = true;
        c.ShiftHeld = () => shift;
        h.Set(h.Child("m_tab"), "selectedIndex", c.Tabs.Select((t, i) => (t, i)).First(x => x.t.Tab == 1).i);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        var played = new List<string>();
        int Plays(int slot)
        {
            played.Clear();
            c.GetSlotTooltip("InventoryDialog." + slot);
            return played.Count(x => x == InventoryController.ChangeDaggerSound);
        }
        UiSound.Requested = (name, _) => played.Add(name);
        try
        {
            Assert.That(Plays(0), Is.EqualTo(1), "Shift, a dagger in either hand");
            Assert.That(Plays(1), Is.Zero, "not a dagger");
            shift = false;
            Assert.That(Plays(0), Is.Zero, "no Shift: compared with the right hand");
            shift = true;
            worn = new[] { right };
            Assert.That(Plays(0), Is.Zero, "an empty left hand");
        }
        finally { UiSound.Requested = null; }
    }
}
