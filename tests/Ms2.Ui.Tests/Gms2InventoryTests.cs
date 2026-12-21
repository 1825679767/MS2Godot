using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The GMS2 uiinventorydialog (m_itemBag, an ItemBag asked for its slot names by bagId) run by its own ActionScript
/// with the same C++ side as the KMS movie. Needs MS2_GMS2_DATA.</summary>
[NonParallelizable]
[DataFixture]
public class Gms2InventoryTests
{
    [Test]
    [GameData("gms2")]
    public void TheItemBagIsGivenItsBagIdAndAsksForTheSlotNames()
    {
        var d = DataSets.Dir();
        var packs = new PackSet(d);
        var src = TestData.Movies(packs);
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        model.Player.Mesos = 1234567;
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(0, new[] { new EquipItem { Id = 1, Uid = 1, InventorySlot = 0, Amount = 1 } }));
        var c = new InventoryController { View = new InventoryView(book) };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) { p.Tick(); c.Process(); }
        Assert.That(h.Child("m_itemBagEx"), Is.Null);
        var bag = h.Child("m_itemBag");
        Assert.That(bag, Is.Not.Null);
        Assert.That(Rt.ToString(h.Get(bag, "bagId")), Is.EqualTo(InventoryController.BagName));
        Assert.That(c.GetBagSlotBindings(InventoryController.BagName).Count(), Is.EqualTo(48));
        Assert.That(Rt.ToNumber(h.Get(h.Get(bag, "dataProvider"), "length")), Is.EqualTo(48));
    }

    /// <summary>The GMS2 tab list (@0x140d87010): on a survival field (mapType 15/16) survival is the first button and the selected
    /// tab, with its item; on any other field it has no button and a selected survival tab goes back to equip. The KMS2 list
    /// (no hook) never has it. No list has the pet equipment tab (wire 8).</summary>
    [Test]
    [GameData("gms2")]
    public void TheSurvivalTabIsFirstAndSelectedOnlyOnASurvivalField()
    {
        var d = DataSets.Dir();
        var packs = new PackSet(d);
        var src = TestData.Movies(packs);
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        Assert.That(model.Tables.Common("s_inventory_tab_survival"), Is.Not.Null.And.Not.Empty, "the GMS2 strings name the tab");
        // 30001102 has property@survival 1 in the GMS2 data (the tab rule @0x140344be0 files it in wire 14)
        var book = new ItemBook { TabOf = id => id == 30001102 ? ItemBook.SurvivalTab : 7, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 30001102, Uid = 1, InventorySlot = 2, Amount = 1 }));
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 20210002, Uid = 2, InventorySlot = 0, Amount = 1 }));
        var view = new InventoryView(book);
        (UiHost, InventoryController) Open(Func<bool> survivalField)
        {
            var c = new InventoryController { View = view, Gms2SurvivalField = survivalField };
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            var h = new UiHost(p, c, model);
            Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) { p.Tick(); c.Process(); }
            return (h, c);
        }

        var (h1, c1) = Open(() => true);
        Assert.That(c1.Tabs[0], Is.EqualTo(("survival", ItemBook.SurvivalTab)));
        Assert.That(c1.Tabs.Select(t => t.Name), Does.Not.Contain("petequip"));
        Assert.That(view.Tab, Is.EqualTo(ItemBook.SurvivalTab), "m_194 = 14 on a survival field");
        Assert.That(Rt.ToNumber(h1.Get(h1.Child("m_tab"), "selectedIndex")), Is.EqualTo(0), "the bar's first button");
        Assert.That(view.Cells(ItemBook.SurvivalTab)[2].Uid, Is.EqualTo(1L), "the survival item in its cell");
        Assert.That(view.Used(ItemBook.SurvivalTab), Is.EqualTo(1));
        c1.Close(); h1.Unload();

        var (h2, c2) = Open(() => false);
        Assert.That(c2.Tabs.Select(t => t.Tab), Does.Not.Contain(ItemBook.SurvivalTab));
        Assert.That(view.Tab, Is.EqualTo(0), "a selected survival tab goes back to equip off a survival field");
        c2.Close(); h2.Unload();

        var (h3, c3) = Open(null);
        Assert.That(c3.Tabs.Select(t => t.Tab), Does.Not.Contain(ItemBook.SurvivalTab), "the KMS2 list has no survival tab");
        Assert.That(c3.Tabs.Select(t => t.Name), Is.EqualTo(c2.Tabs.Select(t => t.Name)));
        h3.Unload();
    }
    /// <summary>The instrument and score tabs show a plain label when the string data has no key for them; other tabs, and data
    /// with the keys, keep the key the movie translates.</summary>
    [Test]
    public void TheExtendedTabsShowAPlainLabelWithoutTheirKeys()
    {
        Func<string, string> none = k => k, stripped = k => k.TrimStart('$'), missing = _ => null;
        Func<string, string> own = k => k.EndsWith("instrument") ? "Instruments" : k.EndsWith("score") ? "Music Scores" : k;
        foreach (var t in new[] { none, stripped, missing })
            Assert.That((InventoryController.TabLabel("instrument", t), InventoryController.TabLabel("score", t)), Is.EqualTo(("Instruments", "Music Scores")));
        Assert.That(InventoryController.TabLabel("instrument", own), Is.EqualTo("$s_inventory_tab_instrument"));
        Assert.That(InventoryController.TabLabel("life", none), Is.EqualTo("$s_inventory_tab_life"));
    }

    /// <summary>The extended dialect's tab list: instrument and score right after life, each holding its items in the movie's bag;
    /// without the dialect (or on the KMS2 numbers) the stock list, with neither.</summary>
    [Test]
    [GameData("gms2")]
    public void TheExtendedDialectAddsTheInstrumentAndScoreTabsAfterLife()
    {
        var d = DataSets.Dir();
        var packs = new PackSet(d);
        var src = TestData.Movies(packs);
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var book = new ItemBook { TabOf = id => id switch { 34000001 => ItemBook.InstrumentTab, 35000001 => ItemBook.ScoreTab, _ => 7 }, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 34000001, Uid = 1, InventorySlot = 3, Amount = 1 }));
        book.Apply(new ItemMessage.Add(new EquipItem { Id = 35000001, Uid = 2, InventorySlot = 0, Amount = 1 }));
        var view = new InventoryView(book);
        (UiHost, InventoryController) Open(bool gms2Ids, Func<bool> extended)
        {
            var c = new InventoryController { View = view, Gms2TabIds = gms2Ids, ExtendedTabs = extended };
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            var h = new UiHost(p, c, model);
            Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) { p.Tick(); c.Process(); }
            return (h, c);
        }

        var (h1, c1) = Open(true, () => true);
        var names = c1.Tabs.Select(t => t.Name).ToList();
        int life = names.IndexOf("life");
        Assert.That(names.Skip(life).Take(3), Is.EqualTo(new[] { "life", "instrument", "score" }));
        Assert.That(c1.Tabs[life + 1].Tab, Is.EqualTo(ItemBook.InstrumentTab));
        Assert.That(c1.Tabs[life + 2].Tab, Is.EqualTo(ItemBook.ScoreTab));
        Assert.That(view.TabButtons[ItemBook.InstrumentTab], Is.EqualTo(life + 1));
        Assert.That(view.TabButtons[ItemBook.ScoreTab], Is.EqualTo(life + 2));
        view.SelectTab(ItemBook.InstrumentTab);
        Assert.That(c1.SelectedTab, Is.EqualTo(17), "the client's own number");
        Assert.That(view.Cells(ItemBook.InstrumentTab)[3].Uid, Is.EqualTo(1L));
        Assert.That(view.Cells(ItemBook.ScoreTab)[0].Uid, Is.EqualTo(2L));
        Assert.That(view.Capacity(ItemBook.ScoreTab), Is.EqualTo(48));
        view.SelectTab(0);
        c1.Close(); h1.Unload();

        foreach (var (gms2Ids, extended) in new (bool, Func<bool>)[] { (true, () => false), (true, null), (false, () => true) })
        {
            var (h, c) = Open(gms2Ids, extended);
            Assert.That(c.Tabs.Select(t => t.Name), Is.EqualTo(names.Where(n => n is not ("instrument" or "score"))), $"gms2 ids {gms2Ids}");
            Assert.That(view.TabButtons[ItemBook.InstrumentTab], Is.EqualTo(-1));
            c.Close(); h.Unload();
        }
    }
}
