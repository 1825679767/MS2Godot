using System.IO.Compression;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>What a packet says about its own size is checked before anything is made for it.</summary>
public class PacketCountTests {
    const long MostBytes = 1 << 20;

    static byte[] Body(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    [Test]
    public void ADeflatedBlockInflatesNoFurtherThanItsHeaderSays() {
        var zeros = new MemoryStream();
        using (var z = new ZLibStream(zeros, CompressionLevel.SmallestSize, true)) z.Write(new byte[64 << 20]);
        byte[] Block(int says) => Body(w => {
            w.WriteBool(true); w.WriteInt((int) zeros.Length + 4);
            w.WriteByte((byte) (says >> 24)); w.WriteByte((byte) (says >> 16)); w.WriteByte((byte) (says >> 8)); w.WriteByte((byte) says);
            w.WriteBytes(zeros.ToArray());
        });
        foreach (int says in new[] { 100, 64 << 20, -1, int.MaxValue }) {
            var r = new ByteReader(Block(says));
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<PacketLayoutException>(() => r.ReadDeflated(), $"{says}");
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(MostBytes), $"{says}");
        }
    }

    [TestCase(0)] [TestCase(3)] [TestCase(4)]
    public void ADeflatedBlockWithoutAStreamIsRefused(int size) =>
        Assert.Throws<PacketLayoutException>(() => new ByteReader(Body(w => { w.WriteBool(true); w.WriteInt(size); w.WriteBytes(new byte[size]); })).ReadDeflated());

    [Test]
    public void ADeflatedBlockReadsWhole() {
        var data = Enumerable.Range(0, 20000).Select(i => (byte) (i * 7)).ToArray();
        var s = new MemoryStream();
        using (var z = new ZLibStream(s, CompressionLevel.Optimal, true)) z.Write(data);
        var r = new ByteReader(Body(w => {
            w.WriteBool(true); w.WriteInt((int) s.Length + 4);
            w.WriteByte(0); w.WriteByte(0); w.WriteByte((byte) (data.Length >> 8)); w.WriteByte((byte) data.Length);
            w.WriteBytes(s.ToArray()); w.WriteByte(9);
        }));
        var b = r.ReadDeflated();
        Assert.That(b.ReadBytes(b.Available), Is.EqualTo(data));
        Assert.That(r.Available, Is.EqualTo(1));
    }
}
