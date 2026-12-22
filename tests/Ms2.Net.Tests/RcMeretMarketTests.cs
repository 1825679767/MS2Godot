using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>MeretMarket: mode 0x1E is the buy answer; 0xC9 is a mode the client never handles. Layouts: the GMS2 packet layout notes §B11.</summary>
public class RcMeretMarketTests {
    // gms2 recording: packet 663, 73 bytes
    static readonly byte[] Mode1E = RcPkt.Hex(
        "1E014DCF5C08000000000000000001000000000000000000000000000000000000000100000000000000000000000005",
        "00000000000000000300000000000000000000000000000000");
    // gms2 recording: 1-Audience chamber.msb packet 2215, 5 bytes (0x6E)
    static readonly byte[] ModeC9 = RcPkt.Hex(
        "C900000000");
    // kms2 recording: ApplyingLayoutWithPortals.msb packet 514, 5 bytes (0x6C, extracted with extract.py)
    static readonly byte[] KmsModeC9 = RcPkt.Hex(
        "C900000000");

    [Test] public void Mode1EReadsTheBuyAnswer() {
        var r = new ByteReader(Mode1E);
        var p = MeretMarketPacket.Read(r, ProtocolProfile.Gms2);
        Assert.That(p, Is.Not.Null);
        Assert.That((p.Mode, p.Succeeded), Is.EqualTo(((byte) 0x1E, true)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    // the client only sends 0xC9 (usercommandcli.cpp:952); its answer dispatcher has no handler for it, so the body stays unread
    [Test] public void AnAnswerOfModeC9IsNotTheClients() {
        foreach (var (packet, profile) in new[] { (ModeC9, ProtocolProfile.Gms2), (KmsModeC9, ProtocolProfile.Kms2525) }) {
            var p = MeretMarketBrowse.Read(new ByteReader(packet), profile);
            Assert.That((p.Mode, p.Known), Is.EqualTo(((byte) 0xC9, false)));
        }
    }
}
