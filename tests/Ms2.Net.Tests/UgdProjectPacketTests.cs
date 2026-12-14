using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class UgdProjectPacketTests
{
    static byte[] BytesOf(Ms2.Net.Wire.IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static ByteReader Reader(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    static byte[] Expect(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    [Test]
    public void ReplyOpcode_IsTheForksNumber_AndGms2PlusTwo()
    {
        Assert.That((ushort)Inbound.Ugd, Is.EqualTo((ushort)0x11D));
        Assert.That((ushort)ProtocolProfile.Gms2.Number(Inbound.Ugd), Is.EqualTo((ushort)0x11F));
    }

    [Test]
    public void Requests_WriteTheSubAndTheBodyTheServerReads()
    {
        Assert.That(BytesOf(new UgdListRequest()), Is.EqualTo(Expect(w => w.WriteShort(0x20))));
        Assert.That(BytesOf(new UgdLoadRequest(7)), Is.EqualTo(Expect(w => { w.WriteShort(0x22); w.WriteLong(7); })));
        Assert.That(BytesOf(new UgdStartRequest()), Is.EqualTo(Expect(w => w.WriteShort(0x23))));
        Assert.That(BytesOf(new UgdStopRequest()), Is.EqualTo(Expect(w => w.WriteShort(0x24))));
        Assert.That(BytesOf(new UgdRenameRequest(7, "Hall")), Is.EqualTo(Expect(w => { w.WriteShort(0x25); w.WriteLong(7); w.WriteUnicodeString("Hall"); })));
        Assert.That(BytesOf(new UgdDeleteRequest(7)), Is.EqualTo(Expect(w => { w.WriteShort(0x26); w.WriteLong(7); })));
        Assert.That(((ushort)new UgdListRequest().Op, (ushort)new UgdSaveRequest(0, "").Op), Is.EqualTo(((ushort)0xAE, (ushort)0xAE)));
    }

    [Test]
    public void Save_WithoutAScript_SendsAFalseFlagOnly()
    {
        Assert.That(BytesOf(new UgdSaveRequest(0, "Hall")), Is.EqualTo(Expect(w => { w.WriteShort(0x21); w.WriteLong(0); w.WriteUnicodeString("Hall"); w.WriteBool(false); })));
    }

    [Test]
    public void Save_WithAScript_SendsItAsUtf8WithAByteLength()
    {
        byte[] script = System.Text.Encoding.UTF8.GetBytes("é=1");
        Assert.That(BytesOf(new UgdSaveRequest(3, "", script)), Is.EqualTo(Expect(w =>
        {
            w.WriteShort(0x21); w.WriteLong(3); w.WriteUnicodeString(""); w.WriteBool(true);
            w.WriteShort(4); w.WriteBytes(script);
        })));
        Assert.Throws<InvalidOperationException>(() => BytesOf(new UgdSaveRequest(0, "x", new byte[65536])));
    }

    [Test]
    public void ListReply_ReadsEveryProjectAndTheHeldOne()
    {
        var m = UgdReply.Read(Reader(w =>
        {
            w.WriteShort(0x20); w.WriteByte(0); w.WriteInt(2);
            w.WriteLong(1); w.WriteUnicodeString("Hall"); w.WriteInt(26); w.WriteInt(119); w.WriteInt(2); w.WriteLong(1_800_000_000);
            w.WriteLong(5); w.WriteUnicodeString("Maze"); w.WriteInt(0); w.WriteInt(0); w.WriteInt(1); w.WriteLong(1_800_000_100);
            w.WriteLong(5); w.WriteBool(true);
        }));
        Assert.That(m.Ok, Is.True);
        Assert.That(m.Projects, Is.EqualTo(new[]
        {
            new UgdProjectInfo(1, "Hall", 26, 119, 2, 1_800_000_000), new UgdProjectInfo(5, "Maze", 0, 0, 1, 1_800_000_100),
        }));
        Assert.That((m.HeldId, m.Running), Is.EqualTo((5L, true)));
    }

    [Test]
    public void SaveLoadStartStopRenameDeleteReplies_ReadTheirBodies()
    {
        var save = UgdReply.Read(Reader(w => { w.WriteShort(0x21); w.WriteByte(0); w.WriteLong(4); w.WriteInt(3); }));
        Assert.That((save.Id, save.Version), Is.EqualTo((4L, 3)));
        var load = UgdReply.Read(Reader(w => { w.WriteShort(0x22); w.WriteByte(0); w.WriteLong(4); w.WriteInt(3); }));
        Assert.That((load.Sub, load.Id, load.Version), Is.EqualTo(((short)0x22, 4L, 3)));
        Assert.That(UgdReply.Read(Reader(w => { w.WriteShort(0x23); w.WriteByte(0); w.WriteBool(true); })).Running, Is.True);
        Assert.That(UgdReply.Read(Reader(w => { w.WriteShort(0x24); w.WriteByte(0); w.WriteBool(false); })).Running, Is.False);
        Assert.That(UgdReply.Read(Reader(w => { w.WriteShort(0x25); w.WriteByte(0); w.WriteLong(9); })).Id, Is.EqualTo(9L));
        Assert.That(UgdReply.Read(Reader(w => { w.WriteShort(0x26); w.WriteByte(0); w.WriteLong(9); })).Id, Is.EqualTo(9L));
    }

    [TestCase((byte)1)] [TestCase((byte)2)] [TestCase((byte)3)] [TestCase((byte)4)] [TestCase((byte)5)]
    [TestCase((byte)6)] [TestCase((byte)7)] [TestCase((byte)8)] [TestCase((byte)9)] [TestCase((byte)10)]
    public void ARefusal_HasNoBody_ForEverySub(byte code)
    {
        foreach (short sub in new short[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26 })
        {
            var m = UgdReply.Read(Reader(w => { w.WriteShort(sub); w.WriteByte(code); }));
            Assert.That((m.Sub, m.Code, m.Ok, m.Projects.Count, m.Id), Is.EqualTo((sub, code, false, 0, 0L)));
        }
    }

    [Test]
    public void ABodyAfterARefusal_OrAShortBody_IsAFault()
    {
        Assert.Throws<PacketLayoutException>(() => UgdReply.Read(Reader(w => { w.WriteShort(0x26); w.WriteByte(5); w.WriteLong(9); })));
        Assert.That(() => UgdReply.Read(Reader(w => { w.WriteShort(0x26); w.WriteByte(0); w.WriteInt(9); })), Throws.Exception);
        Assert.Throws<PacketLayoutException>(() => UgdReply.Read(Reader(w => { w.WriteShort(0x23); w.WriteByte(0); w.WriteBool(true); w.WriteByte(1); })));
    }

    [Test]
    public void AHugeListCount_IsRefused()
    {
        Assert.Throws<PacketLayoutException>(() => UgdReply.Read(Reader(w => { w.WriteShort(0x20); w.WriteByte(0); w.WriteInt(1_000_000); })));
        Assert.Throws<PacketLayoutException>(() => UgdReply.Read(Reader(w => { w.WriteShort(0x20); w.WriteByte(0); w.WriteInt(-1); })));
    }
}
