using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Whether the bag takes what a trade brings: free slots per tab, and what the stacks still hold.</summary>
public class TradeBagRoomTests
{
    const int Gear = 11400001, Potion = 20000001, Chair = 50100001, Mesos = 0x55d4a81;

    static Item Get(int id, uint count = 1, int rarity = 1)
    {
        var item = Item.Create(new ItemData { Id = id, SlotMax = 99 }, rarity);
        item.Count = count;
        return item;
    }

    /// <summary>Gear in tab 0 with one slot free of three, potions in tab 7 full with 90 + 99 of 99.</summary>
    static bool Takes(params Item[] offered)
    {
        var book = new ItemBook { TabOf = id => id / 10000000 == 1 ? 0 : 7, BaseSlots = tab => tab == 0 ? 3 : 2, MaxStackOf = MaxOf };
        EquipItem Held(int id, long uid, int slot, int amount) => new() { Id = id, Uid = uid, Rarity = 1, InventorySlot = (short)slot, Amount = amount };
        book.Apply(new ItemMessage.LoadTab(0, new[] { Held(Gear, 1, 0, 1), Held(Gear, 2, 2, 1) }));
        book.Apply(new ItemMessage.LoadTab(7, new[] { Held(Potion, 3, 0, 90), Held(Potion, 4, 1, 99) }));
        return TradeBagRoom.Takes(new InventoryView(book), MaxOf, offered);
    }

    static uint MaxOf(int id) => id == Potion ? 99u : 1u;

    [Test]
    public void SlotsAreCountedPerTab()
    {
        Assert.That(Takes(), Is.True);
        Assert.That(Takes(null, Get(Gear), null), Is.True, "the one free slot, in the middle");
        Assert.That(Takes(Get(Gear), Get(Gear)), Is.False, "two for one slot");
    }

    [Test]
    public void StacksTakeWhatTheyHaveRoomForOnce()
    {
        Assert.That(Takes(Get(Potion, 9)), Is.True);
        Assert.That(Takes(Get(Potion, 10)), Is.False);
        Assert.That(Takes(Get(Potion, 5), Get(Potion, 4)), Is.True);
        Assert.That(Takes(Get(Potion, 5), Get(Potion, 5)), Is.False, "the same room is not counted twice");
        Assert.That(Takes(Get(Potion, 1, rarity: 2)), Is.False, "another rarity is another stack");
    }

    [Test]
    public void WhatIsNotKeptInTheBagNeedsNoSlot() =>
        Assert.That(Takes(Get(Chair), Get(Chair), Get(Mesos, 500), Get(Gear)), Is.True);
}
