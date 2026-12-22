using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>HomeCommand mode 1, the architect score. Modes 0 and 2, the account and its vote time, are
/// HomeInfoPacketTests' (<see cref="HomeCommandVoteTime"/>). Layouts: the GMS2 packet layout notes §B13.</summary>
public class RcHomeCommandTests {
    // kms2 recording: upvoting receiver.msb packet 1105, 21 bytes (0xB7)
    static readonly byte[] Mode1 = RcPkt.Hex(
        "0139FB6000F991EB60000000000100000001000000");

    [Test] public void Mode1ReadsTheArchitectScore() {
        var r = new ByteReader(Mode1);
        var m = HomeCommend.Read(r);
        Assert.That(m, Is.Not.Null);
        Assert.That((m.ObjectId, m.MonthBase, m.MonthlyCount, m.Point), Is.EqualTo((6355769, 1626051065L, 1, 1)));
        Assert.That(r.Available, Is.EqualTo(0));
    }
}
