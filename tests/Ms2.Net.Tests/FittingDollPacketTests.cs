using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

[DataFixture, NonParallelizable]
public class FittingDollPacketTests
{
    static byte[] BytesOf(Ms2.Net.Wire.IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static byte[] Bytes(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    // the item body of an empty item, as many bytes as the profile's reader takes
    static int BodyLen(ProtocolProfile profile)
    {
        var r = new ByteReader(new byte[600]);
        ItemReader.ReadItem(r, 11300001, 1, profile);
        return r.Position;
    }

    static ByteReader Reader(ProtocolProfile profile, Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        for (int i = BodyLen(profile); i > 0; i--) w.WriteByte(0); // the one item body every message with an item ends in
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    static ByteReader Plain(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    // the global client's slot is a name
    static void Slot(ByteWriter w, bool gms2, byte slot)
    {
        if (gms2) w.WriteUnicodeString(((EquipSlot)slot).ToString());
        else w.WriteByte(slot);
    }

    [Test]
    public void TheGlobalSlotIsANameInTheTakeOffAndInThePutOnRequest()
    {
        var r = Plain(w => { w.WriteByte(7); w.WriteLong(9001); Slot(w, true, 9); });
        Assert.That(FittingDollMessage.Read(r, ProtocolProfile.Gms2, true), Is.EqualTo(new FittingDollMessage.Unequip(9001, 9)));
        Assert.That(r.Available, Is.EqualTo(0));

        var sent = new ByteWriter();
        new FittingDollEquipRequest(9001, 777, 5).Write(sent, ProtocolProfile.Gms2);
        Assert.That(sent.Buffer.AsSpan(0, sent.Length).ToArray(),
            Is.EqualTo(Bytes(w => { w.WriteByte(2); w.WriteLong(9001); w.WriteLong(777); Slot(w, true, 5); })));
    }

    [Test]
    public void OpcodesMatchTheClientAndUpstreamTables()
    {
        // commonfiles/opcodes.h:131 RecvOp::FittingDoll = 0x007B, :371 SendOp::FittingDoll = 0x0042;
        // GMS2 server (MapleServer2) SendOp.FittingDoll = 0x007D, RecvOp.FittingDoll = 0x0043
        Assert.That((ushort)Inbound.FittingDoll, Is.EqualTo(0x007B));
        Assert.That((ushort)Outbound.FittingDoll, Is.EqualTo(0x0042));
        Assert.That(ProtocolProfile.Gms2.Number(Inbound.FittingDoll), Is.EqualTo((ushort)0x007D));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.FittingDoll), Is.EqualTo((ushort)0x0043));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ASpawnReadsTheDollAndItsItems(bool gms2)
    {
        var profile = gms2 ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var r = Reader(profile, w =>
        {
            w.WriteByte(0); w.WriteInt(501); w.WriteLong(9001); w.WriteInt(7);
            w.WriteFloat(1f); w.WriteFloat(2f); w.WriteFloat(3f); w.WriteFloat(0f); w.WriteFloat(0f); w.WriteFloat(90f);
            w.WriteByte(1); w.WriteInt(1);
            w.WriteInt(11300001); w.WriteLong(777); Slot(w, gms2, 4); w.WriteInt(1);
        });
        var m = (FittingDollMessage.Spawn)FittingDollMessage.Read(r, profile, true);
        Assert.That(m.Kind, Is.EqualTo(501));
        Assert.That(m.InstanceId, Is.EqualTo(9001));
        Assert.That(m.Field28, Is.EqualTo(7));
        Assert.That(m.Position, Is.EqualTo(new Vector3(1, 2, 3)));
        Assert.That(m.Rotation, Is.EqualTo(new Vector3(0, 0, 90)));
        Assert.That(m.Items, Has.Count.EqualTo(1));
        Assert.That(m.Items[0].Uid, Is.EqualTo(777));
        Assert.That(m.Items[0].Slot, Is.EqualTo(4));
        Assert.That(m.Items[0].Item.Id, Is.EqualTo(11300001));
        Assert.That(m.Items[0].Item.Uid, Is.EqualTo(777));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ASpawnWithoutTheFlagHasNoItemList()
    {
        var r = Plain(w =>
        {
            w.WriteByte(0); w.WriteInt(501); w.WriteLong(9001); w.WriteInt(7);
            for (int i = 0; i < 6; i++) w.WriteFloat(0f);
            w.WriteByte(0);
        });
        var m = (FittingDollMessage.Spawn)FittingDollMessage.Read(r);
        Assert.That(m.HasItems, Is.False);
        Assert.That(m.Items, Is.Empty);
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AnEquipReadsTheOwnerThenTheItem(bool gms2)
    {
        var profile = gms2 ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var r = Reader(profile, w =>
        {
            w.WriteByte(6); w.WriteLong(9001); w.WriteInt(11300001); w.WriteLong(778); Slot(w, gms2, 5); w.WriteInt(2);
        });
        var m = (FittingDollMessage.Equip)FittingDollMessage.Read(r, profile, true);
        Assert.That(m.DollUid, Is.EqualTo(9001));
        Assert.That(m.Item.Uid, Is.EqualTo(778));
        Assert.That(m.Item.Slot, Is.EqualTo(5));
        Assert.That(m.Item.Item.Rarity, Is.EqualTo(2));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void TheShortModesReadTheirFieldsAndNothingElse()
    {
        var r = Plain(w => { w.WriteByte(1); w.WriteInt(501); });
        Assert.That(FittingDollMessage.Read(r), Is.EqualTo(new FittingDollMessage.Remove(501)));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Plain(w => { w.WriteByte(7); w.WriteLong(9001); w.WriteByte(4); });
        Assert.That(FittingDollMessage.Read(r), Is.EqualTo(new FittingDollMessage.Unequip(9001, 4)));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Plain(w => { w.WriteByte(8); w.WriteLong(9001); w.WriteInt(0x19); });
        Assert.That(FittingDollMessage.Read(r), Is.EqualTo(new FittingDollMessage.Pose(9001, 0x19)));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Plain(w => { w.WriteByte(0xb); w.WriteInt(22); });
        Assert.That(FittingDollMessage.Read(r), Is.EqualTo(new FittingDollMessage.Notice(22)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ThePoseAnswerIsLeftUnreadWhileTheFeatureIsOff()
    {
        // scenestategame.cpp:12206: the whole body sits inside the feature 0xd4 test
        var r = Plain(w => { w.WriteByte(8); w.WriteLong(9001); w.WriteInt(0x17); });
        Assert.That(FittingDollMessage.Read(r, ProtocolProfile.Kms2525, false), Is.Null);
        Assert.That(r.Available, Is.EqualTo(12));
    }

    [TestCase(4)]
    [TestCase(5)]
    [TestCase(2)]
    public void ModesTheClientReturnsFromAreNothing(int mode)
    {
        var r = Plain(w => { w.WriteByte((byte)mode); w.WriteInt(1); });
        Assert.That(FittingDollMessage.Read(r), Is.Null);
        Assert.That(r.Available, Is.EqualTo(4));
    }

    [Test]
    public void TheRequestsWriteTheClientsBytes()
    {
        Assert.That(BytesOf(new FittingDollEquipRequest(9001, 777, 5)),
            Is.EqualTo(Bytes(w => { w.WriteByte(2); w.WriteLong(9001); w.WriteLong(777); w.WriteByte(5); })));
        Assert.That(BytesOf(new FittingDollTransformRequest(9001)),
            Is.EqualTo(Bytes(w => { w.WriteByte(3); w.WriteLong(9001); })));
        Assert.That(BytesOf(new FittingDollUnequipRequest(9001, 4)),
            Is.EqualTo(Bytes(w => { w.WriteByte(7); w.WriteLong(9001); w.WriteByte(4); })));
        Assert.That(BytesOf(new FittingDollItemRequest(3, 777)),
            Is.EqualTo(Bytes(w => { w.WriteByte(9); w.WriteLong(3); w.WriteLong(777); })));
        Assert.That(BytesOf(new FittingDollPlotRequest(5005)),
            Is.EqualTo(Bytes(w => { w.WriteByte(10); w.WriteLong(5005); })));
        Assert.That(new FittingDollTransformRequest(1).Op, Is.EqualTo(Outbound.FittingDoll));
    }

    /// <summary>The recorded global dolls: each appearing doll is read to its end, with the clothes it wears.</summary>
    [Test, GameData("gms2")]
    public void TheRecordedDollsAreReadToTheirEnd()
    {
        var dolls = Gms2Sniffs.Inbound("gms2", 0x7D).Where(p => p.Data[0] == 0).ToList();
        Assert.That(dolls, Is.Not.Empty);
        Gms2Sniffs.WithGms2ItemData(() =>
        {
            int items = 0;
            foreach (var (file, data) in dolls)
            {
                var r = new ByteReader(data);
                var m = (FittingDollMessage.Spawn)FittingDollMessage.Read(r, ProtocolProfile.Gms2, true);
                Assert.That(r.Available, Is.EqualTo(0), file);
                foreach (var i in m.Items) Assert.That((EquipSlot)i.Slot, Is.Not.EqualTo(default(EquipSlot)), file);
                items += m.Items.Count;
            }
            Assert.That(items, Is.GreaterThan(0));
        });
    }
}
