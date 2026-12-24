using System;
using System.Collections.Generic;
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

    /// <summary>What the global client sent: the way out of a dungeon is mode 10, the entry has our fields.</summary>
    [Test]
    public void TheRecordedDungeonRequestsAreOurs() {
        var all = Gms2Sniffs.Outbound("gms2", ProtocolProfile.Gms2.Number(Outbound.RoomDungeon));
        var portal = all.Where(p => p.Data.Length == 1).ToList();
        Assert.That(portal, Is.Not.Empty);
        foreach (var (file, data) in portal) Assert.That(data, Is.EqualTo(Bytes(new RoomDungeonPortalRequest(), ProtocolProfile.Gms2)), file);
        var entry = all.Where(p => p.Data[0] == 2).ToList();
        Assert.That(entry, Is.Not.Empty);
        foreach (var (file, data) in entry)
            Assert.That(data, Is.EqualTo(Bytes(new RoomDungeonEntryRequest(BitConverter.ToUInt32(data, 1), data[5] != 0, BitConverter.ToUInt32(data, 6), data[10] != 0), ProtocolProfile.Gms2)), file);
        Assert.That(portal.Count + entry.Count, Is.EqualTo(all.Count));
    }

    /// <summary>Every recorded PC bang packet reads to its end with the i32 count (with the Korean byte three are left over).</summary>
    [Test]
    public void TheRecordedPcBangPacketsReadToTheEnd() {
        var all = Gms2Sniffs.Inbound("gms2", ProtocolProfile.Gms2.Number(Inbound.PcBangBonus));
        Assert.That(all, Is.Not.Empty);
        var kinds = all.Select(p => PcBangBonus.Read(new ByteReader(p.Data), ProtocolProfile.Gms2).Kind).ToHashSet();
        Assert.That(kinds, Is.EquivalentTo(new[] { PcBangBonusKind.Info, PcBangBonusKind.Status }));
    }

    /// <summary>The contents the global server had closed: 0x15, the word filter (0x3c, ours 0x3a) and 0x60. 0x15 and 0x60 are the
    /// two its platform's cash shop asks for (0x1407ccff0); 0x60 is none of ours.</summary>
    [Test]
    public void TheRecordedClosedContentsAreReadAsOurs() {
        var closed = new HashSet<int>();
        foreach (var (_, data) in Gms2Sniffs.Inbound("gms2", ProtocolProfile.Gms2.Number(Inbound.Gvg)))
            foreach (var e in GvgOptions.ReadAll(new ByteReader(data)).OfType<GvgEntry.ContentShutdown>()) {
                var state = new Ms2.Ui.ContentShutdownState();
                state.Apply(e.DisabledContents, gms2: true);
                closed.UnionWith(Enumerable.Range(1, Ms2.Ui.ContentShutdownState.End - 1).Where(state.IsShutdown));
            }
        Assert.That(closed, Is.EquivalentTo(new[] { 0x15, 0x3a }));
    }
}
