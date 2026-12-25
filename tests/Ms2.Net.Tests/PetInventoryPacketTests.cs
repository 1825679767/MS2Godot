using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Inbound 0xCE: CSceneStateGame::OnPetInventory (scenestategame.cpp:2615-2727, @0x1417132b0); outbound
/// RequestPetInventory: CPetInventory::SendRequestPetInventoryMode0/1/3 (petmanager.cpp:487-544).</summary>
public class PetInventoryPacketTests {
    static int BodyLen(ProtocolProfile p) { var r = new ByteReader(new byte[400]); ItemReader.ReadInventory(r, p, false); return r.Position - 18; }

    static void Item(ByteWriter w, ProtocolProfile p, int id, long uid, short slot, int amount, bool slotName = false) {
        w.WriteInt(id); w.WriteLong(uid); w.WriteShort(slot); w.WriteInt(1);
        if (slotName) w.WriteUnicodeString("");
        var body = new byte[BodyLen(p)]; System.BitConverter.GetBytes(amount).CopyTo(body, 0); w.WriteBytes(body);
    }

    static PetInventoryMessage Read(System.Action<ByteWriter> f, ProtocolProfile p = null) {
        var w = new ByteWriter(); f(w);
        return PetInventoryMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()), p ?? ProtocolProfile.Kms2525);
    }

    static string Hex(IOutPacket p) {
        var w = new ByteWriter(); p.Write(w);
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestPetInventory));
        return System.Convert.ToHexString(w.Buffer.AsSpan(0, w.Length));
    }

    [Test]
    public void OpcodesMatchBothTables() {
        // commonfiles/opcodes.h RecvOp PetInventory = 0xCE, SendOp RequestPetInventory = 0x79; upstream 0xD0 / 0x7A
        Assert.That((ushort)Inbound.PetInventory, Is.EqualTo(0xCE));
        Assert.That((ushort)Outbound.RequestPetInventory, Is.EqualTo(0x79));
        Assert.That(ProtocolProfile.Gms2.Number(Inbound.PetInventory), Is.EqualTo((ushort)0xD0));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.RequestPetInventory), Is.EqualTo((ushort)0x7A));
    }

    [Test]
    public void ResetRemoveUpdateAndMoveReadTheirFields() {
        Assert.That(Read(w => w.WriteByte(6)), Is.InstanceOf<PetInventoryMessage.Reset>());
        Assert.That(Read(w => { w.WriteByte(1); w.WriteLong(77); }), Is.EqualTo(new PetInventoryMessage.Remove(77)));
        Assert.That(Read(w => { w.WriteByte(2); w.WriteLong(77); w.WriteInt(12); }), Is.EqualTo(new PetInventoryMessage.Update(77, 12)));
        Assert.That(Read(w => { w.WriteByte(3); w.WriteLong(0); w.WriteShort(2); w.WriteLong(77); w.WriteShort(5); }),
            Is.EqualTo(new PetInventoryMessage.Move(0, 2, 77, 5)));
        Assert.That(Read(w => w.WriteByte(9)), Is.EqualTo(new PetInventoryMessage.Other(9)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LoadAndAddReadTheItemRecords(bool gms2) {
        var p = gms2 ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var load = (PetInventoryMessage.Load)Read(w => { w.WriteByte(4); w.WriteShort(2); Item(w, p, 20000001, 11, 0, 3); Item(w, p, 20000002, 12, 4, 1); }, p);
        Assert.That(load.Items.Select(i => (i.Id, i.Uid, i.InventorySlot)), Is.EqualTo(new[] { (20000001, 11L, (short)0), (20000002, 12L, (short)4) }));
        // The upstream GMS2 add carries the equip slot string after the rarity; the KMS add does not.
        var add = (PetInventoryMessage.Add)Read(w => { w.WriteByte(0); Item(w, p, 20000003, 13, 7, 5, slotName: gms2); }, p);
        Assert.That((add.Item.Id, add.Item.Uid, add.Item.InventorySlot), Is.EqualTo((20000003, 13L, (short)7)));
    }

    [Test]
    public void TrailingBytesAreAnError() {
        Assert.Throws(Is.InstanceOf<System.Exception>(), () => Read(w => { w.WriteByte(1); w.WriteLong(77); w.WriteByte(0); }));
    }

    [Test, NonParallelizable]
    public void AnItemWithoutDataHidesNothing() {
        var was = ItemReader.Known;
        try {
            ItemReader.Known = id => id != 5;
            var p = ProtocolProfile.Kms2525;
            var load = (PetInventoryMessage.Load)Read(w => { w.WriteByte(4); w.WriteShort(3); Item(w, p, 20000001, 11, 0, 3); Item(w, p, 5, 12, 1, 1); Item(w, p, 20000002, 13, 2, 1); });
            Assert.That(load.Items.Select(i => i.Uid), Is.EqualTo(new[] { 11L, 12L, 13L }));
            Assert.That(((PetInventoryMessage.Add)Read(w => { w.WriteByte(0); Item(w, p, 5, 12, 1, 1); })).Item.Uid, Is.EqualTo(12L));
        } finally { ItemReader.Known = was; }
    }

    [Test]
    public void PutTakeAndMoveBytes() {
        Assert.That(Hex(new PetInventoryPutRequest(0x0102030405060708, 3, 20)), Is.EqualTo("00" + "0807060504030201" + "0300" + "14000000"));
        Assert.That(Hex(new PetInventoryTakeRequest(0x0102030405060708, -1, 1)), Is.EqualTo("01" + "0807060504030201" + "FFFF" + "01000000"));
        Assert.That(Hex(new PetInventoryMoveRequest(0x0102030405060708, 9)), Is.EqualTo("03" + "0807060504030201" + "0900"));
    }
}
