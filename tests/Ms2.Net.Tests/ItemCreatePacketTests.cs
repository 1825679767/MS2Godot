using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The item create, compare, repeat and rename requests (CCCreateItemPacket::vfunc_0 @0x1401fac20, CCCompareItemPacket::vfunc_0
/// @0x1401fb6b0, UIInventoryDialog::FUN_14199b4e0) and the pet options send (UIItemAutoUseOptionDialog::OnClickOk).</summary>
public class ItemCreatePacketTests {
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    static ItemCreateBody Body() {
        var b = new ItemCreateBody(11300001, 2, 4, 0, 7, 9);
        b.StatOptions[1][20] = 300; b.StatOptions[1][10] = 100;
        b.AbilityOptions[4][5] = 6;
        return b;
    }

    [Test] public void TheCreateBodyIsTheClientsOrder() {
        var w = new ByteWriter(); new ItemCreateRequest(Body()).Write(w);
        var r = Reader(w);
        Assert.That((r.ReadInt(), r.ReadInt(), r.ReadByte(), r.ReadInt(), r.ReadInt(), r.ReadInt()), Is.EqualTo((11300001, 2, (byte) 4, 0, 7, 9)));
        Assert.That((r.ReadByte(), r.ReadByte()), Is.EqualTo(((byte) 0, (byte) 0)), "g -1: flag 0 and byte 0");
        Assert.That((r.ReadInt(), r.ReadInt(), r.ReadInt()), Is.EqualTo((-1, -1, 0)));
        for (int g = 0; g < 5; g++) {
            int stats = r.ReadByte();
            Assert.That(stats, Is.EqualTo(g == 1 ? 2 : 0));
            if (g == 1) { Assert.That((r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt()), Is.EqualTo((10, 100, 20, 300)), "keys ascend"); }
            int abilities = r.ReadByte();
            Assert.That(abilities, Is.EqualTo(g == 4 ? 1 : 0));
            if (g == 4) Assert.That((r.ReadInt(), r.ReadInt()), Is.EqualTo((5, 6)));
        }
        r.ExpectEnd("t");
    }

    [Test] public void AGivenSlotIsWrittenAsFlagAndByte() {
        Ms2.Net.Wire.IProfileOutPacket request = new ItemCreateRequest(new ItemCreateBody(1, 1, 0, 0, 0, 0, G: 3));
        Assert.That((request.SentOn(Ms2.Net.ProtocolProfile.Kms2525), request.SentOn(Ms2.Net.ProtocolProfile.Gms2)), Is.EqualTo((true, false)), "the GMS2 client has no such send");
        var w = new ByteWriter(); request.Write(w);
        var r = Reader(w);
        r.ReadInt(); r.ReadInt(); r.ReadByte(); r.ReadInt(); r.ReadInt(); r.ReadInt();
        Assert.That((r.ReadByte(), r.ReadByte()), Is.EqualTo(((byte) 1, (byte) 3)));
    }

    [Test] public void CompareAndRepeatSendCountOneAndAppendTheValue() {
        foreach (IOutPacketLike p in new IOutPacketLike[] { new(new ItemCompareRequest(Body(), 42), Outbound.ItemCompare), new(new ItemRepeatRequest(Body(), 42), Outbound.ItemRepeat) }) {
            var w = new ByteWriter(); p.Packet.Write(w);
            var create = new ByteWriter(); new ItemCreateRequest(Body()).Write(create);
            Assert.That(w.Length, Is.EqualTo(create.Length + 4));
            Assert.That(p.Packet.Op, Is.EqualTo(p.Op));
            var r = Reader(w);
            var c = Reader(create);
            Assert.That(r.ReadInt(), Is.EqualTo(c.ReadInt()), "item id");
            Assert.That(r.ReadInt(), Is.EqualTo(1), "the client sets the count to 1 (packet.b = 1)");
            c.ReadInt();
            for (int i = 8; i < create.Length; i++) Assert.That(r.ReadByte(), Is.EqualTo(c.ReadByte()), $"byte {i}");
            Assert.That(r.ReadInt(), Is.EqualTo(42));
            r.ExpectEnd("t");
        }
    }

    record IOutPacketLike(Ms2.Net.Wire.IOutPacket Packet, Outbound Op);

    [Test] public void TheRenameIsUidThenName() {
        var w = new ByteWriter(); new ItemNameChangeRequest(5000000001L, "Spear").Write(w);
        var r = Reader(w);
        Assert.That((r.ReadLong(), r.ReadUnicodeString()), Is.EqualTo((5000000001L, "Spear")));
        r.ExpectEnd("t");
    }

    [Test] public void ThePetOptionsAreModeFiveAndTheList() {
        var w = new ByteWriter(); new PetOptionsRequest(new[] { new PetOption(2, 50f, 20300001), new PetOption(9, 0f, 0) }).Write(w);
        var r = Reader(w);
        Assert.That((r.ReadByte(), r.ReadByte()), Is.EqualTo(((byte) 5, (byte) 2)));
        Assert.That((r.ReadInt(), r.ReadFloat(), r.ReadInt()), Is.EqualTo((2, 50f, 20300001)));
        Assert.That((r.ReadInt(), r.ReadFloat(), r.ReadInt()), Is.EqualTo((9, 0f, 0)));
        r.ExpectEnd("t");
        // the reader of the pet's own options reads what the request wrote
        var again = PetOptionsReader.Read(new ByteReader(w.Buffer.AsSpan(1, w.Length - 1).ToArray()));
        Assert.That(again.Count, Is.EqualTo(2));
    }

    [Test] public void TheNumbersFollowTheProfiles() {
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.RequestItemCreate), Is.EqualTo(0x15));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.ItemCompare), Is.EqualTo(0x8F));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.NameChange), Is.EqualTo(0x98));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.ItemRepeat), Is.EqualTo(0x9A));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.RequestItemCreate), Is.EqualTo(0x15));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.NameChange), Is.EqualTo(0x99));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.ItemRepeat), Is.EqualTo(0x9B));
        Assert.That(ProtocolProfile.Gms2.Has(Outbound.ItemCompare), Is.False, "GMS2 has no ItemCompare");
    }
}
