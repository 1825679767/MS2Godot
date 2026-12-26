using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>What an item id alone tells of the item's body (<see cref="ItemReader.UnlistedExtra"/>, <see cref="ItemReader.UnlistedSlot"/>), held
/// against every item each set of files does have: the rule is only used for the ids a set lacks.</summary>
[DataFixture]
public class UnlistedItemLayoutTests {
    [Test]
    [GameData]
    public void TheRangeOfAnIdTellsTheBodyOfEveryItemInTheFiles() {
        using var packs = new PackSet(DataSets.Dir());
        var items = new ItemDataTable(packs);
        var kinds = new Ms2Godot.Net.ItemKinds(packs, items);
        var slots = new Ms2Godot.Net.ItemModelSlots(packs, items);
        int seen = 0;
        var wrong = new List<string>();
        foreach (int id in items.Ids()) {
            if (kinds.ExtraOf(id) is not { } extra) continue;
            seen++;
            const ItemExtra Ranged = ItemExtra.Gem | ItemExtra.Pet;         // a design block is told by its own bytes
            if ((extra & Ranged) != ItemReader.UnlistedExtra(id)) wrong.Add($"{id}: {extra}, the range says {ItemReader.UnlistedExtra(id)}");
            if (slots.SlotOf(id) != ItemReader.UnlistedSlot(id)) wrong.Add($"{id}: slot {slots.SlotOf(id)}, the range says {ItemReader.UnlistedSlot(id)}");
        }
        TestContext.Out.WriteLine($"{seen} items");
        Assert.That(seen, Is.GreaterThan(20000));
        Assert.That(wrong, Is.Empty);
    }

    [Test]
    [GameData]
    public void AnItemWithoutARowKeepsTheServersAmount() {
        using var packs = new PackSet(DataSets.Dir());
        var kinds = new Ms2Godot.Net.ItemKinds(packs);
        int id = Enumerable.Range(20100900, 1000).First(i => !kinds.Known(i));
        var book = new ItemBook { TabOf = kinds.TabOf, MaxStackOf = kinds.SlotMax, Unlisted = i => !kinds.Known(i) };
        book.Apply(new ItemMessage.Add(new EquipItem { Id = id, Uid = 5, Amount = 3, Rarity = 1, InventorySlot = 0 }));
        book.Apply(new ItemMessage.Amount(5, 40));
        Assert.That(book.Get(5).Amount, Is.EqualTo(40));
    }
}
