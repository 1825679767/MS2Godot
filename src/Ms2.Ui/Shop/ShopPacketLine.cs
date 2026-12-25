using Ms2.Net.Packets;

namespace Ms2.Ui.Shop;

/// <summary>
/// The shop's packets in the order they came, each held until the item data it needs is read. The client reads an item's data where
/// it makes the item; with our item files (some megabytes each) that stopped the frame that opens the shop. Here a worker reads them,
/// and the shop sees the packet some frames later, as if it had come later. A packet that needs no file, with none before it, is
/// taken at once.
/// Main thread.
/// </summary>
/// <param name="loaded">Whether an item's data is there without reading a file (ItemDataTable.HasLoaded).</param>
/// <param name="read">Reads the data of these items on a worker, and never fails (GameTables.PrefetchItems).</param>
/// <param name="take">What the shop does with a packet.</param>
public sealed class ShopPacketLine(Func<int, bool> loaded, Func<IReadOnlyList<int>, Task> read, Action<ShopPacket> take)
{
    readonly Queue<(ShopPacket Packet, Task Read)> held = new();

    /// <summary>Whether a packet waits.</summary>
    public bool Waits => held.Count > 0;

    public void Add(ShopPacket p)
    {
        var missing = new List<int>();
        foreach (int id in Items(p)) if (!loaded(id)) missing.Add(id);
        if (missing.Count == 0 && held.Count == 0) { take(p); return; }
        held.Enqueue((p, missing.Count == 0 ? Task.CompletedTask : read(missing)));
    }

    /// <summary>Each frame: the shop takes what is ready.</summary>
    public void Step()
    {
        while (held.Count > 0 && held.Peek().Read.IsCompleted) take(held.Dequeue().Packet);
    }

    /// <summary>Nobody takes the rest any more.</summary>
    public void Clear() => held.Clear();

    static IEnumerable<int> Items(ShopPacket p) =>
        (p.Products?.Select(i => i.ItemId) ?? []).Concat(p.NewProducts?.Select(i => i.ItemId) ?? []).Distinct();
}
