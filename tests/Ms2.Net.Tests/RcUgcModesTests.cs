using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Ugc mode 0x15, the cost table. The three banner lists of mode 0x12 are UgcBannerPacketTests' and mode 0x16 is
/// UgcRecordedTests'. Layouts: the GMS2 packet layout notes §B12.</summary>
public class RcUgcModesTests {
    // gms2 recording: 1-Audience chamber.msb packet 2234, 17 bytes (0x6D)
    static readonly byte[] Mode15 = RcPkt.Hex(
        "150100000000000000000000004B000000");
    // kms2 recording: ApplyingLayoutWithPortals.msb packet 535, 65 bytes (0x6B, extracted with extract.py:
    // 5 rows: (0, 70), (5000, 60), (10000, 50), (100000, 40), (200000, 20))
    static readonly byte[] KmsMode15 = RcPkt.Hex(
        "150500000000000000000000004600000088130000000000003C000000102700000000000032000000A0860100000000",
        "0028000000400D03000000000014000000");

    [Test] public void Gms2Mode15ReadsTheCostTable() {
        var r = new ByteReader(Mode15);
        var p = UgcMessage.Read(r);
        RcPkt.NotType(p, "UgcOther", "UgcCostTable");
        Assert.That(RcPkt.MemberAny<byte>(p, "Mode"), Is.EqualTo((byte) 0x15));
        Assert.That(RcPkt.MemberAny<int>(p, "Count"), Is.EqualTo(1));
        var rows = RcPkt.MemberAny(p, "Entries", "Costs", "Rows");
        var first = RcPkt.Member(rows, "[0]");
        Assert.That(RcPkt.MemberAny<long>(first, "Key", "Band"), Is.EqualTo(0L));
        Assert.That(RcPkt.MemberAny<int>(first, "Percent", "Cost"), Is.EqualTo(75));
        Assert.That(r.Available, Is.EqualTo(0), "the i32 count and the i64/i32 row must be read");
    }

    [Test] public void KmsMode15ReadsTheCostTable() {
        var r = new ByteReader(KmsMode15);
        var p = UgcMessage.Read(r);
        RcPkt.NotType(p, "UgcOther", "UgcCostTable");
        Assert.That(RcPkt.MemberAny<byte>(p, "Mode"), Is.EqualTo((byte) 0x15));
        Assert.That(RcPkt.MemberAny<int>(p, "Count"), Is.EqualTo(5));
        var rows = RcPkt.MemberAny(p, "Entries", "Costs", "Rows");
        var first = RcPkt.Member(rows, "[0]");
        Assert.That(RcPkt.MemberAny<long>(first, "Key", "Band"), Is.EqualTo(0L));
        Assert.That(RcPkt.MemberAny<int>(first, "Percent", "Cost"), Is.EqualTo(70));
        var last = RcPkt.Member(rows, "[4]");
        Assert.That(RcPkt.MemberAny<long>(last, "Key", "Band"), Is.EqualTo(200_000L));
        Assert.That(RcPkt.MemberAny<int>(last, "Percent", "Cost"), Is.EqualTo(20));
        Assert.That(r.Available, Is.EqualTo(0), "the i32 count and all five i64/i32 rows must be read");
    }
}
