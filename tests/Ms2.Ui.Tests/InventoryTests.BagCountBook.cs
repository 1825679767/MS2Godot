using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    // The per frame bag readers (the quick slot item key, the rps ticket, the guide item condition) read the live item book through
    // the ItemBook overloads: the book's struct enumerator, so a call allocates nothing. The same read over book.All as an
    // IEnumerable boxes the enumerator (40 B per call).

    static long AllocatedBy(Action call)
    {
        for (int i = 0; i < 4; i++) call();                       // warm up: JIT, caches
        return Alloc.Least(() => { for (int i = 0; i < 100; i++) call(); }) / 100;
    }

    [Test]
    [GameData]
    public void TheItemBookCountsAllocateNothingAndCountTheSame()
    {
        Packs();
        var table = NewModel().Tables.Items;
        int id = PlainItemId(table);
        var (_, book) = BagOf(7,
            new EquipItem { Id = id, Uid = 72, InventorySlot = 0, Amount = 2, Rarity = 1, ExpiryTime = Now - 10 },
            new EquipItem { Id = id, Uid = 71, InventorySlot = 1, Amount = 3, Rarity = 1 },
            new EquipItem { Id = id, Uid = 73, InventorySlot = 2, Amount = 4, Rarity = 2 });
        Assert.That(InventoryCount.ById(book, table, id, 0, Me, Now), Is.EqualTo(InventoryCount.ById(book.All, table, id, 0, Me, Now)).And.EqualTo(7));
        Assert.That(InventoryCount.ById(book, table, id, 2, Me, Now), Is.EqualTo(4));
        Assert.That(AllocatedBy(() => InventoryCount.ById(book, table, id, 0, Me, Now)), Is.EqualTo(0), "ById over the item book");

        var tags = TagTable(out int tag, out int key);
        var (_, tagged) = BagOf(key / 10000000,
            new EquipItem { Id = key, Uid = 62, InventorySlot = 0, Amount = 2, Rarity = 1, ExpiryTime = Now - 10 },
            new EquipItem { Id = key, Uid = 61, InventorySlot = 1, Amount = 3, Rarity = 1 });
        Assert.That(InventoryCount.ByTag(tagged, tags, tag, 0, Me, Now), Is.EqualTo(3));
        Assert.That(AllocatedBy(() => InventoryCount.ByTag(tagged, tags, tag, 0, Me, Now)), Is.EqualTo(0), "ByTag over the item book");
    }

    /// <summary>FUN_140a5e5c0 (inventory.cpp:671): the first item of the id and exactly the rarity that the character can use.</summary>
    [Test]
    [GameData]
    public void TheFirstItemOfAnIdAndRaritySkipsOneTheCharacterCannotUse()
    {
        Packs();
        var table = NewModel().Tables.Items;
        int id = PlainItemId(table);
        var (_, book) = BagOf(7,
            new EquipItem { Id = id, Uid = 81, InventorySlot = 0, Amount = 9, Rarity = 1, ExpiryTime = Now - 10 },
            new EquipItem { Id = id, Uid = 82, InventorySlot = 1, Amount = 8, Rarity = 1, Transfer = new ItemTransfer { HasBinding = true, BindingId = Other } },
            new EquipItem { Id = id, Uid = 83, InventorySlot = 2, Amount = 7, Rarity = 2 },
            new EquipItem { Id = id, Uid = 84, InventorySlot = 3, Amount = 6, Rarity = 1 });
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, id, 1, Me, Now)?.Uid, Is.EqualTo(84L), "expired and other-bound skipped");
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, id, 2, Me, Now)?.Uid, Is.EqualTo(83L), "exactly the rarity");
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, id, 3, Me, Now), Is.Null);
        Assert.That(InventoryCount.FirstByIdAndRarity(book, table, 0, 1, Me, Now), Is.Null);
    }
}
