using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// A list count is checked against the bytes behind it before a list of that size is made: a short packet that claims two
/// billion entries, or a negative count, ends as any cut-off packet does and takes no memory.
/// </summary>
public class PacketCountBoundsTests {
    static IEnumerable<TestCaseData> Lists() {
        TestCaseData Case(string name, Action<ByteWriter> head, Action<ByteReader> read) => new TestCaseData(head, read).SetArgDisplayNames(name);
        yield return Case("quest talk", w => { w.WriteByte(1); w.WriteInt(5); }, r => QuestMessage.Read(r));
        yield return Case("quest expired", w => w.WriteByte(7), r => QuestMessage.Read(r));
        yield return Case("quest pinned", w => w.WriteByte(0x17), r => QuestMessage.Read(r));
        yield return Case("quest counts 1f", w => { w.WriteByte(0x1f); w.WriteBool(true); }, r => QuestMessage.Read(r));
        yield return Case("quest counts 20", w => { w.WriteByte(0x20); w.WriteBool(true); }, r => QuestMessage.Read(r));
        yield return Case("npc talk items", w => { w.WriteByte(3); w.WriteByte(5); }, r => NpcTalkMessage.Read(r));
        yield return Case("game options", _ => { }, r => GvgOptions.ReadAll(r));
        yield return Case("field banners", w => w.WriteByte(0), r => FieldBannerPacket.Read(r));
        yield return Case("banner reserve", w => w.WriteLong(1), r => UgcBannerPreReserve.Read(r));
    }

    [TestCaseSource(nameof(Lists))]
    public void ACountPastThePacketTakesNoMemory(Action<ByteWriter> head, Action<ByteReader> read) {
        foreach (int count in new[] { int.MaxValue, 0x20000000, 50_000_000 }) {
            var r = Packet(head, count);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var e = Assert.Catch(() => read(r), $"{count} entries and no bytes");
            Assert.That(e, Is.Not.InstanceOf<OutOfMemoryException>().And.Not.InstanceOf<ArgumentOutOfRangeException>(), $"{count}: {e}");
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1 << 20), $"{count}");
        }
    }

    /// <summary>The client's loops run while i &lt; count on a signed or unsigned int; a negative one gives no list here.</summary>
    [TestCaseSource(nameof(Lists))]
    public void ANegativeCountDoesNotFailAsAListSize(Action<ByteWriter> head, Action<ByteReader> read) {
        Exception e = null;
        try { read(Packet(head, -1)); } catch (Exception x) { e = x; }
        Assert.That(e, Is.Not.InstanceOf<ArgumentOutOfRangeException>());
    }

    static ByteReader Packet(Action<ByteWriter> head, int count) {
        var w = new ByteWriter();
        head(w);
        w.WriteInt(count);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }
}
