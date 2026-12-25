using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>
/// Whether the own bag takes everything the other side of a trade offers. A server may end a trade without that check, and what
/// finds no slot is then gone, so the question before the final confirm (<see cref="TradeSummary"/>) says it. What the player laid
/// in has left the bag already, so its slots count as free.
/// </summary>
public static class TradeBagRoom
{
    public static bool Takes(InventoryView bag, Func<int, uint> maxStackOf, IEnumerable<Item> offered)
    {
        if (bag == null) return true;
        var free = new Dictionary<int, int>();
        var stacks = new Dictionary<(int Id, int Rarity), long>();
        foreach (var item in offered)
        {
            if (item == null || NeedsNoSlot(item.ItemId)) continue;
            int tab = bag.TabOfItem(item.ItemId);
            var key = (item.ItemId, item.Rarity);
            if (!stacks.TryGetValue(key, out long room)) room = StackRoom(bag, tab, key, maxStackOf(item.ItemId));
            if (item.Count <= room) { stacks[key] = room - item.Count; continue; }
            stacks[key] = room;
            if (!free.TryGetValue(tab, out int slots)) slots = bag.Capacity(tab) - bag.Used(tab);
            if (slots <= 0) return false;
            free[tab] = slots - 1;
        }
        return true;
    }

    /// <summary>Currency and orbs are counted, not kept; medals and furnishings have a store of their own.</summary>
    static bool NeedsNoSlot(int id) =>
        DropPickup.IsCurrencyId(id) || DropPickup.IsSpecialId(id) || id / 100000 is 209 or (>= 501 and <= 504) or (>= 507 and <= 509);

    /// <summary>What the stacks of the same item and rarity still take.</summary>
    static long StackRoom(InventoryView bag, int tab, (int Id, int Rarity) key, uint max)
    {
        long room = 0;
        if (max <= 1) return 0;
        for (int i = 0; i < bag.Cells(tab).Count; i++)
            if (bag.ItemAt(tab, i) is { } held && held.Id == key.Id && held.Rarity == key.Rarity) room += Math.Max(0, (long)max - held.Amount);
        return room;
    }
}
