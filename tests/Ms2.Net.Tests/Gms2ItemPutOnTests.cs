using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class Gms2ItemPutOnTests {
    [Test]
    public void EveryRecordedGms2PutOnReadsToTheEnd() {
        var list = Gms2Sniffs.Inbound("gms2", ProtocolProfile.Gms2.Number(Inbound.ItemPutOn));
        Assert.That(list, Is.Not.Empty);
        foreach (var (file, data) in list) {
            var p = ItemPutOn.Read(new ByteReader(data), ProtocolProfile.Gms2);
            Assert.That(p.Item.Id, Is.GreaterThan(0), file);
        }
    }

    /// <summary>ItemPutOnOrOff mode 5 on GMS2 (@0x140c0feb0): the new slot is its name, then the layer byte.</summary>
    [Test]
    public void TheWornItemMoveNamesItsSlot() {
        ItemPutOnOrOff Rd(string slot) {
            var w = new ByteWriter(); w.WriteByte(5); w.WriteInt(9); w.WriteLong(79); w.WriteUnicodeString(slot); w.WriteByte(1);
            var r = new ByteReader(w.ToArray()); var p = ItemPutOnOrOff.Read(r, ProtocolProfile.Gms2);
            Assert.That(r.Available, Is.Zero);
            return p;
        }
        Assert.That(Rd("LH"), Is.EqualTo(new ItemPutOnOrOff.MoveWorn(9, 79, (byte) EquipSlot.LH, 1)));
        Assert.That(Rd("??"), Is.EqualTo(new ItemPutOnOrOff.MoveWorn(9, 79, (byte) EquipSlot.Unknown, 1)), "an unknown name is no slot");
    }

    [Test]
    public void KmsReaderStillReadsKmsRecordings() {
        foreach (var (file, data) in Gms2Sniffs.Inbound("kms2", ProtocolProfile.Kms2525.Number(Inbound.ItemPutOn)))
            Assert.DoesNotThrow(() => ItemPutOn.Read(new ByteReader(data), ProtocolProfile.Kms2525), file);
    }

    /// <summary>Every recorded GMS2 ItemPutOff (0x26) reads to the end (0x20 has no GMS2 recording).</summary>
    [Test]
    public void EveryRecordedGms2PutOffReadsToTheEnd() {
        var list = Gms2Sniffs.Inbound("gms2", ProtocolProfile.Gms2.Number(Inbound.ItemPutOff));
        Assert.That(list, Is.Not.Empty);
        foreach (var (file, data) in list) Assert.DoesNotThrow(() => ItemPutOff.Read(new ByteReader(data)), file);
    }
}
