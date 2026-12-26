using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An item the server has and the player's files do not (hundreds of items of the Korean files have an empty row in the Chinese ones): the client
/// shows nothing for it. Ours shows it under its number with a neutral icon, on every set of files.
/// </summary>
[DataFixture]
public class UnlistedItemTests
{
    static readonly PerDataSet<PackSet> packs = new();
    static PackSet Packs() => packs.Value ??= TestData.Packs(DataSets.Dir());

    static UiModel NewModel() => new(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };

    static int Missing(ItemDataTable items, int from) => Enumerable.Range(from, 1000).First(id => items.Get(id) == null);

    static EquipItem Record(int id, int amount) => new() { Id = id, Uid = 77, Rarity = 3, Amount = amount, InventorySlot = 4 };

    [Test]
    [GameData]
    public void AnItemTheServerNamedIsShownUnderItsNumber()
    {
        var m = NewModel();
        int id = Missing(m.Tables.Items, 20100900);
        Assert.That((InventoryController.ToItem(Record(id, 12), m.Tables.Items), m.Tables.ItemName(id)), Is.EqualTo(((Item)null, "")), "nobody named it: as the client");
        m.Tables.Items.NoteFromServer(id);
        var item = InventoryController.ToItem(Record(id, 12), m.Tables.Items);
        Assert.That((item?.ItemId, item?.Count, item?.Rarity, item?.Slot), Is.EqualTo(((int?)id, (uint?)12, (int?)3, (int?)4)));
        Assert.That(m.Tables.ItemName(id), Is.EqualTo(id.ToString()));
        string icon = item.GetIconPath(m.Tables);
        Assert.That(icon, Is.EqualTo("./Data/Resource/Image/item/icon/default_market.png"));
        Assert.That(Packs().Exists("Resource/Image", "item/icon/default_market.png"), Is.True, "every set of files has the neutral icon");
        var slot = new List<(string, object)>();
        Assert.That(ItemSlot.Build(slot, item, true, InventoryController.SlotFlags, m), Is.True);
        Assert.That(slot, Does.Contain(("itemCount", (object)"12")));
        Assert.That(ItemSlot.BuildById(new List<(string, object)>(), id, 3, 1, m), Is.True);
        Assert.That((m.Tables.Items.Listed(id), m.Tables.Items.WornLayer(id)), Is.EqualTo((false, (int?)0)));
        Assert.That(ItemTradeRules.CanSellToShop(item, m.Tables.Items.Get, 0), Is.True, "the server decides on the sale");
    }

    /// <summary>Items with data and no name: the Chinese files have some 900 that the Korean ones name. The Korean and the global
    /// files keep the client's empty name; no list of what the files know takes the number for a name.</summary>
    [Test]
    [GameData]
    public void AnItemWithoutANameIsCalledByItsNumberInTheChineseFiles()
    {
        var t = NewModel().Tables;
        var unnamed = t.Items.Ids().Where(id => t.Items.Get(id) != null && t.ItemNameInFiles(id).Length == 0).Take(200).ToList();
        Assert.That(unnamed, Has.Count.EqualTo(200));
        Assert.That(unnamed.Select(t.ItemName), Is.EqualTo(unnamed.Select(id => DataSets.Name == "cms2" ? id.ToString() : "")));
        if (DataSets.Name == "cms2") Assert.That(t.ItemName(11500885), Is.EqualTo("11500885"), "boots with a name in the Korean files");
    }

    [Test]
    [GameData]
    public void ItsTooltipIsBuiltFromWhatTheServerSaid()
    {
        var m = NewModel();
        foreach (int from in new[] { 11400900, 20100900, 30000900, 50200900, 70100900 })
        {
            int id = Missing(m.Tables.Items, from);
            string name = m.Tables.ItemName(id);        // some ids without a row still have a name in the texts
            m.Tables.Items.NoteFromServer(id);
            var item = InventoryController.ToItem(Record(id, 1), m.Tables.Items);
            var tip = new ItemTooltip(m, 0x80);
            Assert.That(tip.Fill(item), Is.True, id.ToString());
            Assert.That(tip.Name(item), Does.Contain(name.Length > 0 ? name : id.ToString()));
            Assert.That(tip.Data.ContainsKey("itemSellPrice"), Is.False, "no made-up price");
        }
    }

    [Test]
    [GameData]
    public void AnItemWithARowIsNeverReplaced()
    {
        var items = NewModel().Tables.Items;
        foreach (int id in items.Ids().Where(id => items.Get(id) != null).Take(2000))
        {
            var row = items.Get(id);
            items.NoteFromServer(id);
            Assert.That(items.Get(id), Is.SameAs(row));
            Assert.That(row.StandIn, Is.False);
        }
    }
}
