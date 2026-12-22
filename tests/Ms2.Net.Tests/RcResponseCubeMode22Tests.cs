using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>ResponseCube: mode 0x12 is the release and 0x22 the map the leave home box names, a u8 mode and an i32 map id
/// (<see cref="ResponseCubeReturnMap"/>). Layouts: the GMS2 packet layout notes §B14.</summary>
public class RcResponseCubeMode22Tests {
    // gms2 recording: packet 5942, 6 bytes (0x6B)
    static readonly byte[] Mode12 = RcPkt.Hex(
        "120099C10600");
    // gms2 recording: 1-Audience chamber.msb packet 2307, 5 bytes (0x6B)
    static readonly byte[] Mode22 = RcPkt.Hex(
        "22D4841E00");
    // kms2 recording: ApplyingLayoutWithPortals.msb packet 589, 5 bytes (0x69, extracted with extract.py)
    static readonly byte[] KmsMode22 = RcPkt.Hex(
        "2292AB1E00");

    [Test] public void Mode12ReadsTheRelease() {
        var r = new ByteReader(Mode12);
        var m = ResponseCubeHeldItem.Read(r);
        Assert.That(m, Is.Not.Null);
        Assert.That((m.Mode, m.Error, m.Id), Is.EqualTo((ResponseCubeHeldItem.ModeRelease, (byte) 0, 442777)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    // both recorded sizes: the i32 map id ends the packet (scenestategame.cpp:10395-10404)
    [Test] public void Mode22ReadsTheReturnMap() {
        foreach (var (packet, map) in new[] { (Mode22, 2000084), (KmsMode22, 2010002) }) {
            var r = new ByteReader(packet);
            Assert.That(r.ReadByte(), Is.EqualTo(ResponseCubeReturnMap.Mode));
            Assert.That(ResponseCubeReturnMap.Read(r).MapId, Is.EqualTo(map));
            Assert.That(r.Available, Is.EqualTo(0), "the i32 map id must be read");
        }
    }
}
