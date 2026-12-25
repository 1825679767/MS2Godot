using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The shop's packets wait for the item data they need, and keep their order.</summary>
public class ShopPacketLineTests
{
    readonly HashSet<int> there = new();
    readonly List<(int[] Ids, TaskCompletionSource Done)> reads = new();
    readonly List<ShopPacket> taken = new();
    ShopPacketLine line;

    [SetUp]
    public void Start()
    {
        there.Clear(); reads.Clear(); taken.Clear();
        line = new ShopPacketLine(there.Contains, ids =>
        {
            var done = new TaskCompletionSource();
            reads.Add((ids.ToArray(), done));
            return done.Task;
        }, taken.Add);
    }

    static ShopPacket Goods(params int[] ids) => ShopPacket.Read(new ByteReader(ShopPacket.WriteProducts(ids.Select((id, i) => new ShopProduct { Serial = i + 1, ItemId = id }).ToArray())));
    static ShopPacket Bought(int serial) => ShopPacket.Read(new ByteReader(ShopPacket.WriteProductUpdate(serial, 1)));

    [Test]
    public void APacketThatNeedsNoFileIsTakenAtOnce()
    {
        there.UnionWith([1, 2]);
        var (a, b) = (Goods(1, 2), Bought(1));
        line.Add(a);
        line.Add(b);
        Assert.That((taken, reads.Count, line.Waits), Is.EqualTo((new List<ShopPacket> { a, b }, 0, false)));
    }

    [Test]
    public void LaterPacketsWaitBehindTheOneThatIsRead()
    {
        there.Add(1);
        var (a, b, c) = (Goods(1, 2, 2, 3), Goods(4), Bought(1));
        line.Add(a);
        line.Add(b);
        line.Add(c);
        line.Step();
        Assert.That((taken.Count, line.Waits), Is.EqualTo((0, true)));
        Assert.That(reads.Select(r => string.Join(",", r.Ids)), Is.EqualTo(new[] { "2,3", "4" }), "only what is missing, and all of it at once");
        reads[1].Done.SetResult();
        line.Step();
        Assert.That(taken, Is.Empty, "the second is read first");
        reads[0].Done.SetResult();
        line.Step();
        Assert.That((taken, line.Waits), Is.EqualTo((new List<ShopPacket> { a, b, c }, false)));
    }

    [Test]
    public void NothingComesAfterTheEnd()
    {
        line.Add(Goods(5));
        line.Clear();
        reads[0].Done.SetResult();
        line.Step();
        Assert.That((taken.Count, line.Waits), Is.EqualTo((0, false)));
    }
}
