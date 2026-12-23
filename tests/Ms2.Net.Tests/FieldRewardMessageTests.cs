using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The extended dialect's field rewards packet (0xE004, <see cref="FieldRewardMessage"/>): its three kinds and the bodies that
/// are ignored whole.</summary>
public class FieldRewardMessageTests {
    static byte[] Bytes(Action<ByteWriter> write) { var w = new ByteWriter(); write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    static byte[] Snapshot(int nextRefill = 60, byte refills = 3, byte refilled = 2, short? count = null, params (int Map, int Drops, (int Id, int Rarity, int Amount, int Trade)[] Items)[] fields) =>
        Bytes(w => {
            w.WriteByte(0); w.WriteInt(7); w.WriteInt(3600); w.WriteInt(nextRefill); w.WriteByte(refills); w.WriteByte(refilled);
            w.WriteShort(count ?? (short) fields.Length);
            foreach (var f in fields) {
                w.WriteInt(f.Map); w.WriteInt(f.Drops); w.WriteByte((byte) f.Items.Length);
                foreach (var i in f.Items) { w.WriteInt(i.Id); w.WriteInt(i.Rarity); w.WriteInt(i.Amount); w.WriteInt(i.Trade); }
            }
        });

    static readonly (int, int, (int, int, int, int)[]) FieldA = (2000023, 40, new[] { (20000001, 1, 5, 0), (20000002, 4, 1, 3) });
    static readonly (int, int, (int, int, int, int)[]) FieldB = (2000051, 0, Array.Empty<(int, int, int, int)>());

    static bool Reads(byte[] body) => FieldRewardMessage.TryRead(body, out _);

    [Test] public void ASnapshotHasItsFieldsAndTheirItems() {
        Assert.That(FieldRewardMessage.TryRead(Snapshot(fields: new[] { FieldA, FieldB }), out var m), Is.True);
        Assert.That((m.Kind, m.Rotation, m.SecondsLeft, m.NextRefillSeconds, m.Refills, m.Refilled), Is.EqualTo((FieldRewardMessage.Snapshot, 7, 3600, 60, 3, 2)));
        Assert.That(m.Fields.Select(f => (f.MapId, f.DropsLeft, f.Items.Count)), Is.EqualTo(new[] { (2000023, 40, 2), (2000051, 0, 0) }));
        Assert.That(m.Fields[0].Items, Is.EqualTo(new[] { new FieldRewardItem(20000001, 1, 5, 0), new FieldRewardItem(20000002, 4, 1, 3) }));
        Assert.That(FieldRewardMessage.TryRead(Snapshot(), out var none), Is.True, "no field");
        Assert.That(none.Fields, Is.Empty);
    }

    [Test] public void AnUpdateAndAClear() {
        var update = Bytes(w => { w.WriteByte(1); w.WriteInt(7); w.WriteInt(2000023); w.WriteInt(20000001); w.WriteInt(4); w.WriteInt(39); });
        Assert.That(FieldRewardMessage.TryRead(update, out var m), Is.True);
        Assert.That((m.Kind, m.Rotation, m.MapId, m.ItemId, m.Amount, m.DropsLeft), Is.EqualTo((FieldRewardMessage.Update, 7, 2000023, 20000001, 4, 39)));
        Assert.That(FieldRewardMessage.TryRead(new byte[] { 2 }, out var clear), Is.True);
        Assert.That(clear.Kind, Is.EqualTo(FieldRewardMessage.Clear));
        Assert.That(Reads(update[..^1]), Is.False, "short update");
        Assert.That(Reads(new byte[] { 2, 0 }), Is.False, "a clear with a byte left over");
    }

    [Test] public void AMalformedBodyIsIgnored() {
        var good = Snapshot(fields: new[] { FieldA, FieldB });
        for (int n = 0; n < good.Length; n++) Assert.That(Reads(good[..n]), Is.False, $"cut to {n} bytes");
        Assert.That(Reads(good.Append((byte) 0).ToArray()), Is.False, "a byte left over");
        Assert.That(Reads(new byte[] { 3 }), Is.False, "an unknown kind");
        Assert.That(Reads(Snapshot(nextRefill: -1)), Is.False, "a negative refill time");
        Assert.That(Reads(Snapshot(refills: 0)), Is.False, "no refills");
        Assert.That(Reads(Snapshot(refilled: 0)), Is.False, "refill 0");
        Assert.That(Reads(Snapshot(refills: 3, refilled: 4)), Is.False, "more refills than there are");
        Assert.That(Reads(Snapshot(count: -1)), Is.False, "a negative field count");
        Assert.That(Reads(Snapshot(count: 2, fields: new[] { FieldA })), Is.False, "fewer fields than counted");
        Assert.That(Reads(Snapshot(fields: new[] { FieldA, FieldA })), Is.False, "a map twice");
        Assert.That(Reads(Snapshot(fields: new[] { (1, 1, new[] { (5, 1, 1, 0), (5, 2, 1, 0) }) })), Is.False, "an item twice");
        Assert.That(Reads(Snapshot(fields: new[] { (1, 1, new[] { (5, 1, 1, -1) }) })), Is.False, "a negative trade count");
    }

    [Test] public void AFieldKeepsTheWindowsEighteenItems() {
        var many = Enumerable.Range(1, 25).Select(i => (i, 1, i, 0)).ToArray();
        Assert.That(FieldRewardMessage.TryRead(Snapshot(fields: new[] { (1, 1, many), FieldB }), out var m), Is.True);
        Assert.That(m.Fields[0].Items.Select(i => i.ItemId), Is.EqualTo(Enumerable.Range(1, FieldRewardField.MaxItems)));
        Assert.That(m.Fields[1].MapId, Is.EqualTo(2000051), "the rest of the body is still read");
    }

    [Test] public void AFieldHoldsMemoryForItsWindowOnly() {
        var many = Enumerable.Range(1, 255).Select(i => (i, 1, i, 0)).ToArray();
        Assert.That(FieldRewardMessage.TryRead(Snapshot(fields: new[] { (1, 1, many) }), out var m), Is.True);
        Assert.That(m.Fields[0].Items.Capacity, Is.LessThan(64), "255 items are read, 18 kept");
        many[254].Item1 = 200;
        Assert.That(Reads(Snapshot(fields: new[] { (1, 1, many) })), Is.False, "an item twice, after the ones the window shows");
    }

    [Test] public void AnAmountOrDropsBelowZeroAreZero() {
        Assert.That(FieldRewardMessage.TryRead(Snapshot(fields: new[] { (1, -3, new[] { (5, 1, -7, 0) }) }), out var m), Is.True);
        Assert.That((m.Fields[0].DropsLeft, m.Fields[0].Items[0].Amount), Is.EqualTo((0, 0)));
        var update = Bytes(w => { w.WriteByte(1); w.WriteInt(7); w.WriteInt(1); w.WriteInt(5); w.WriteInt(int.MinValue); w.WriteInt(-1); });
        Assert.That(FieldRewardMessage.TryRead(update, out var u), Is.True);
        Assert.That((u.Amount, u.DropsLeft), Is.EqualTo((0, 0)));
    }

    /// <summary>The most fields a count can name, each map once: reading them must not compare each with all before it (that is
    /// 537 million compares, seconds of a stopped game). The bound is far above the linear read's few ms.</summary>
    [Test] public void TheLargestSnapshotIsReadInLinearTime() {
        var fields = Enumerable.Range(1, short.MaxValue).Select(i => (i, 1, Array.Empty<(int, int, int, int)>())).ToArray();
        byte[] body = Snapshot(fields: fields);
        double best = double.MaxValue;      // of a few reads: a busy machine stops one, not all
        for (int i = 0; i < 5; i++) {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.That(FieldRewardMessage.TryRead(body, out var m), Is.True);
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
            Assert.That(m.Fields, Has.Count.EqualTo(short.MaxValue));
        }
        TestContext.Out.WriteLine($"{body.Length} bytes in {best:0.0} ms");
        Assert.That(best, Is.LessThan(150));
    }

    [Test] public void ACountTheBodyCannotHoldCostsNothing() {
        byte[] body = Snapshot(count: short.MaxValue, fields: Enumerable.Range(1, 3000).Select(i => (i, 1, Array.Empty<(int, int, int, int)>())).ToArray());
        Reads(body);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.That(FieldRewardMessage.TryRead(body, out _), Is.False);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(20_000), "no field is made for it");
    }

    [Test] public void TheOpcodeIsOneOfTheExtendedRange() =>
        Assert.That(DialectExtension.IsExtension(DialectExtension.FieldRewardsOp), Is.True);
}
