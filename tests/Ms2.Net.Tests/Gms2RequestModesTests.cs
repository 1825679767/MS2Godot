using System.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Requests whose mode numbers differ between the two clients.</summary>
public class Gms2RequestModesTests {
    static byte[] Bytes(IOutPacket p, ProtocolProfile profile) {
        var w = new ByteWriter();
        if (p is IProfileOutPacket own) own.Write(w, profile); else p.Write(w);
        return w.ToArray();
    }

    static readonly object[] DungeonModes = {
        new object[] { new RoomDungeonLeaveRequest(), 1, 1 },
        new object[] { new RoomDungeonEntryRequest(7, false, 0, false), 2, 2 },
        new object[] { new RoomDungeonEnterRequest(0), 3, 3 },
        new object[] { new RoomDungeonUseExtraRewardRequest(7), 8, 8 },
        new object[] { new RoomDungeonPortalRequest(), 9, 0xa },
        new object[] { new RoomDungeonLobbyRequest(4), 4, 4 },
        new object[] { new RoomDungeonLobbyRequest(0xc), 0xc, 0xd },
        new object[] { new RoomDungeonLobbyRequest(0xd), 0xd, 0xe },
        new object[] { new RoomDungeonLobbyRequest(0xe), 0xe, 0xf },
        new object[] { new RoomDungeonFindHelperRequest(7), 0xf, 0x10 },
        new object[] { new RoomDungeonFindMemberRequest(7), 0x10, 0x11 },
        new object[] { new RoomDungeonChangeExpertRequest(7), 0x11, 0x12 },
        new object[] { new RoomDungeonUnitedRewardResetRequest(), 0x15, 0x16 },
        new object[] { new RoomDungeonFavoriteRequest(7, true), 0x18, 0x19 },
    };

    /// <summary>The global client has the expense reward as mode 9, so each later mode is one higher; the fields stay.</summary>
    [TestCaseSource(nameof(DungeonModes))]
    public void RoomDungeonModesFromNineAreOneHigher(IOutPacket packet, int kms, int gms) {
        byte[] k = Bytes(packet, ProtocolProfile.Kms2525), g = Bytes(packet, ProtocolProfile.Gms2);
        Assert.That((k[0], g[0]), Is.EqualTo(((byte) kms, (byte) gms)));
        if (packet is not RoomDungeonUseExtraRewardRequest) Assert.That(g.Skip(1), Is.EqualTo(k.Skip(1)));
    }
}
