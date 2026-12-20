using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The uploads the game server takes first (CUgcManager, ugcmanager_4.cpp): SendUGCMode1 (@0x141883170) and
/// SendUGCMode3 (@0x1418832a0) with CUgcUpload::Write (@0x140893780), and the answers OnUgc reads, mode 2
/// (OnUploadAccepted @0x14188dd70) and mode 4 (CheckUploadResponse @0x14188e0d0). The answer bytes are those the server
/// fork's UgcPacket.Upload and UpdatePath write.</summary>
public class UgcUploadPacketTests
{
    static string Hex(IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        Assert.That(p.Op, Is.EqualTo(Outbound.Ugc));
        return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length));
    }

    static ByteReader Reader(string hex) => new(Convert.FromHexString(hex));

    // u8 kind 6, i16 2; user: i32 1, i64 account 0x64, i64 character 0xc8, "" and ""; upload: i64 uid, name, u8 type, u8 0xff, path
    const string GuildHead = "06" + "0200" + "01000000" + "6400000000000000" + "C800000000000000" + "0000" + "0000";

    [Test]
    public void UgcOpcodesMatchBothTables()
    {
        // SendOp / RecvOp Ugc (commonfiles/opcodes.h): 0x38 and 0x6B; GMS2 0x39 and 0x6D
        Assert.That(((ushort)Outbound.Ugc, (ushort)Inbound.Ugc), Is.EqualTo(((ushort)0x38, (ushort)0x6B)));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.Ugc), Is.EqualTo((ushort)0x39));
        Assert.That(ProtocolProfile.Gms2.Number(Inbound.Ugc), Is.EqualTo((ushort)0x6D));
    }

    [Test]
    public void GuildMarkUploadWritesTheHeadThenTheGuildId()
    {
        var head = new UgcUploadHead(6, 1, 0x64, 0xc8, 0, "", 1, "");
        Assert.That(Hex(new UgcUploadRequest(0, head, 0x1234)), Is.EqualTo(
            "01" + "0000000000000000" + GuildHead + "0000000000000000" + "0000" + "01" + "FF" + "0000" + "3412000000000000"));
    }

    [Test]
    public void GuildPosterUploadWritesTheHeadThenTheGuildIdAndPosterIndex()
    {
        // CUgcGuildPosterProxy::Write (@0x140891d20, ugcdef.cpp:1193): i64 guild id, i32 index; the server reads long + int
        var head = new UgcUploadHead(8, 1, 0x64, 0xc8, 0, "", 1, "");
        Assert.That(Hex(new UgcGuildPosterUploadRequest(0, head, 0x1234, 3)), Is.EqualTo(
            "01" + "0000000000000000" + "08" + GuildHead[2..] + "0000000000000000" + "0000" + "01" + "FF" + "0000"
            + "3412000000000000" + "03000000"));
        var gms2 = new ByteWriter();
        new UgcGuildPosterUploadRequest(0, head, 0x1234, 3).Write(gms2, ProtocolProfile.Gms2);
        Assert.That(Convert.ToHexString(gms2.Buffer.AsSpan(0, gms2.Length)), Does.EndWith("01" + "FF" + "3412000000000000" + "03000000"),
            "GMS2: no upload path, the poster proxy after the state");
    }

    [Test]
    public void ConfirmWritesTheHeadWithTheUidAndPath()
    {
        var head = new UgcUploadHead(6, 1, 0x64, 0xc8, 0x2a, "42", 1, "p");
        Assert.That(Hex(new UgcConfirmRequest(head)), Is.EqualTo(
            "03" + GuildHead + "2A00000000000000" + "0200" + "34003200" + "01" + "FF" + "0100" + "7000"));
    }

    [Test]
    public void ModeTwoReadsTheKindUidAndName()
    {
        // UgcPacket.Upload: u8 2, u8 type 6, i64 id 0x2a, unicode "42"
        var r = Reader("02" + "06" + "2A00000000000000" + "0200" + "34003200");
        var m = UgcMessage.Read(r) as UgcUploadAccepted;
        Assert.That(m, Is.Not.Null);
        Assert.That((m.Kind, m.Uid, m.Name), Is.EqualTo(((byte)6, 0x2aL, "42")));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeFourReadsTheKindUidAndPath()
    {
        // UgcPacket.UpdatePath: u8 4, u8 type 6, i64 id 0x2a, unicode path "a/b"
        var r = Reader("04" + "06" + "2A00000000000000" + "0300" + "61002F006200");
        var m = UgcMessage.Read(r) as UgcUploadPath;
        Assert.That(m, Is.Not.Null);
        Assert.That((m.Kind, m.Uid, m.Path), Is.EqualTo(((byte)6, 0x2aL, "a/b")));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ItemUploadRequestWritesItemProxyLayout()
    {
        // SendUGCMode1 (@0x141883170) + CUgcItemProxy::Write (@0x14088ee00, ugcdef.cpp:345)
        var head = new UgcUploadHead(1, 1, 0x64, 0xc8, 0, "", 0, "");
        var pkt = new UgcItemUploadRequest(0, head, 0x55, 11300001, 2, "Hi", 1, 500, true);
        var w = new ByteWriter();
        pkt.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo((byte)1));       // mode 1
        Assert.That(r.ReadLong(), Is.EqualTo(0L));            // m_itemUid
        Assert.That(r.ReadByte(), Is.EqualTo((byte)1));       // head kind
        Assert.That(r.ReadShort(), Is.EqualTo((short)2));     // head m_n1c
        Assert.That(r.ReadInt(), Is.EqualTo(1));              // user type
        Assert.That(r.ReadLong(), Is.EqualTo(0x64L));         // account
        Assert.That(r.ReadLong(), Is.EqualTo(0xc8L));         // character
        Assert.That(r.ReadUnicodeString(), Is.EqualTo(""));
        Assert.That(r.ReadUnicodeString(), Is.EqualTo(""));
        Assert.That(r.ReadLong(), Is.EqualTo(0L));            // upload uid
        Assert.That(r.ReadUnicodeString(), Is.EqualTo(""));   // upload name
        Assert.That(r.ReadByte(), Is.EqualTo((byte)0));       // upload type
        Assert.That(r.ReadByte(), Is.EqualTo((byte)0xff));    // upload state
        Assert.That(r.ReadUnicodeString(), Is.EqualTo(""));   // upload path
        // CUgcItemProxy::Write
        Assert.That(r.ReadLong(), Is.EqualTo(0x55L));         // proxy itemUid
        Assert.That(r.ReadInt(), Is.EqualTo(11300001));       // itemId
        Assert.That(r.ReadInt(), Is.EqualTo(2));              // count
        Assert.That(r.ReadUnicodeString(), Is.EqualTo("Hi")); // name
        Assert.That(r.ReadByte(), Is.EqualTo((byte)1));       // rarity
        Assert.That(r.ReadLong(), Is.EqualTo(500L));          // price
        Assert.That(r.ReadBool(), Is.True);                   // useVoucher
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void BlueprintUploadRequestWritesBlueprintProxyLayout()
    {
        // SendUGCMode1 (@0x141883170) + CUgcBlueprintImageProxy::Write (@0x140892980, ugcdef.cpp:1435)
        var head = new UgcUploadHead(9, 1, 0x64, 0xc8, 0, "", 0, "");
        var pkt = new UgcBlueprintUploadRequest(0x99, head, 0x77, 0x99, 35200000, "Bp");
        var w = new ByteWriter();
        pkt.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo((byte)1));
        Assert.That(r.ReadLong(), Is.EqualTo(0x99L));
        Assert.That(r.ReadByte(), Is.EqualTo((byte)9));
        r.ReadShort(); r.ReadInt(); r.ReadLong(); r.ReadLong();
        r.ReadUnicodeString(); r.ReadUnicodeString();
        r.ReadLong(); r.ReadUnicodeString(); r.ReadByte(); r.ReadByte(); r.ReadUnicodeString();
        Assert.That(r.ReadLong(), Is.EqualTo(0x77L));
        Assert.That(r.ReadLong(), Is.EqualTo(0x99L));
        Assert.That(r.ReadInt(), Is.EqualTo(35200000));
        Assert.That(r.ReadUnicodeString(), Is.EqualTo("Bp"));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeZeroReadsErrorCode()
    {
        var r = Reader("00017C");
        var m = UgcMessage.Read(r) as UgcUploadError;
        Assert.That(m, Is.Not.Null);
        Assert.That((m.Kind, m.Error), Is.EqualTo(((byte)1, (byte)0x7c)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ResponseCube3fReadsBlueprintUploadAccept()
    {
        var w = new ByteWriter();
        w.WriteByte(1);
        w.WriteLong(0x111);
        w.WriteLong(0x222);
        w.WriteInt(63000001);
        w.WriteInt(5);
        w.WriteInt(6);
        w.WriteLong(0);
        w.WriteInt(1);
        w.WriteLong(0x64);
        w.WriteLong(0xc8);
        w.WriteUnicodeString("Home");
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        var m = ResponseCubeBlueprintUpload.Read(r);
        var b = m.Blueprint;
        Assert.That((m.Ok, m.ItemUid, m.BlueprintUid), Is.EqualTo((true, 0x111L, 0x222L)));
        Assert.That((b.Length, b.Width, b.Height, b.CreationTime, b.Type, b.AccountId, b.CharacterId, b.CharacterName),
            Is.EqualTo((63000001, 5, 6, 0L, 1, 0x64L, 0xc8L, "Home")));
    }

    /// <summary>A refused 0x3f is the ok byte alone: no blueprint.</summary>
    [Test]
    public void ResponseCube3fRefusedHasNoBlueprint()
    {
        var r = new ByteReader(new byte[] { 0 });
        var m = ResponseCubeBlueprintUpload.Read(r);
        Assert.That((m.Ok, m.ItemUid, m.Blueprint, m.BlueprintUid), Is.EqualTo((false, 0L, (UgcBlueprint)null, 0L)));
    }

    [Test]
    public void ItemAndBlueprintUploadRequestsOmitHeadPathOnGms2()
    {
        var head = new UgcUploadHead(1, 1, 0x64, 0xc8, 0, "", 0, "kms-only");
        IOutPacket itemPkt = new UgcItemUploadRequest(0, head, 0x55, 11300001, 2, "Hi", 1, 500, true);
        Assert.That(itemPkt, Is.InstanceOf<IProfileOutPacket>(), "UgcItemUploadRequest must implement IProfileOutPacket");

        var wg = new ByteWriter();
        ((IProfileOutPacket)itemPkt).Write(wg, ProtocolProfile.Gms2);
        var rg = new ByteReader(wg.Buffer.AsSpan(0, wg.Length).ToArray());
        Assert.That(rg.ReadByte(), Is.EqualTo((byte)1));       // mode 1
        Assert.That(rg.ReadLong(), Is.EqualTo(0L));            // m_itemUid
        Assert.That(rg.ReadByte(), Is.EqualTo((byte)1));       // head kind
        rg.ReadShort(); rg.ReadInt(); rg.ReadLong(); rg.ReadLong();
        rg.ReadUnicodeString(); rg.ReadUnicodeString();
        rg.ReadLong(); rg.ReadUnicodeString(); rg.ReadByte();
        Assert.That(rg.ReadByte(), Is.EqualTo((byte)0xff));    // upload state — GMS2 stops here (no Path)
        Assert.That(rg.ReadLong(), Is.EqualTo(0x55L));         // proxy itemUid directly after 0xff
        Assert.That(rg.ReadInt(), Is.EqualTo(11300001));       // itemId aligned
        Assert.That(rg.ReadInt(), Is.EqualTo(2));
        Assert.That(rg.ReadUnicodeString(), Is.EqualTo("Hi"));
        Assert.That(rg.ReadByte(), Is.EqualTo((byte)1));
        Assert.That(rg.ReadLong(), Is.EqualTo(500L));
        Assert.That(rg.ReadBool(), Is.True);
        Assert.That(rg.Available, Is.EqualTo(0));

        IOutPacket bpPkt = new UgcBlueprintUploadRequest(0x99, head with { Kind = 9 }, 0x77, 0x99, 35200000, "Bp");
        Assert.That(bpPkt, Is.InstanceOf<IProfileOutPacket>(), "UgcBlueprintUploadRequest must implement IProfileOutPacket");

        var wbp = new ByteWriter();
        ((IProfileOutPacket)bpPkt).Write(wbp, ProtocolProfile.Gms2);
        var rbp = new ByteReader(wbp.Buffer.AsSpan(0, wbp.Length).ToArray());
        Assert.That(rbp.ReadByte(), Is.EqualTo((byte)1));
        Assert.That(rbp.ReadLong(), Is.EqualTo(0x99L));
        Assert.That(rbp.ReadByte(), Is.EqualTo((byte)9));
        rbp.ReadShort(); rbp.ReadInt(); rbp.ReadLong(); rbp.ReadLong();
        rbp.ReadUnicodeString(); rbp.ReadUnicodeString();
        rbp.ReadLong(); rbp.ReadUnicodeString(); rbp.ReadByte();
        Assert.That(rbp.ReadByte(), Is.EqualTo((byte)0xff));   // no Path on GMS2
        Assert.That(rbp.ReadLong(), Is.EqualTo(0x77L));        // blueprintUid aligned
        Assert.That(rbp.ReadLong(), Is.EqualTo(0x99L));        // proxy itemUid
        Assert.That(rbp.ReadInt(), Is.EqualTo(35200000));      // itemId
        Assert.That(rbp.ReadUnicodeString(), Is.EqualTo("Bp"));
        Assert.That(rbp.Available, Is.EqualTo(0));
    }

    [Test]
    public void EveryOutPacketWithProfileAwareMemberImplementsIProfileOutPacket()
    {
        // Whole-list census: any IOutPacket carrying a member whose type defines Write(ByteWriter, ProtocolProfile)
        // must implement IProfileOutPacket so TcpTransport passes the active profile instead of defaulting to KMS.
        var asm = typeof(IOutPacket).Assembly;
        bool HasProfileWrite(Type t)
        {
            if (t == null || typeof(IOutPacket).IsAssignableFrom(t)) return false;
            return t.GetMethod("Write", new[] { typeof(ByteWriter), typeof(ProtocolProfile) }) != null;
        }
        bool UsesProfileType(Type t)
        {
            if (HasProfileWrite(t)) return true;
            if (t.IsArray) return HasProfileWrite(t.GetElementType());
            if (t.IsGenericType) return t.GetGenericArguments().Any(HasProfileWrite);
            return false;
        }
        var missing = new List<string>();
        foreach (var t in asm.GetTypes())
        {
            if (t.IsAbstract || !typeof(IOutPacket).IsAssignableFrom(t) || typeof(IProfileOutPacket).IsAssignableFrom(t)) continue;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            bool carries = t.GetFields(flags).Any(f => UsesProfileType(f.FieldType))
                || t.GetProperties(flags).Any(p => UsesProfileType(p.PropertyType));
            if (carries) missing.Add(t.Name);
        }
        Assert.That(missing, Is.Empty, "IOutPacket types carrying a profile-aware writer must implement IProfileOutPacket");
    }
}
