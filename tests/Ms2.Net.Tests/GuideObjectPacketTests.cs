using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The guide object packets of the build mode: the inbound GuideObject (CSceneStateGame::OnGuideObject
/// @0x14172C170, scenestategame.cpp:12256), the outbound GuideObjectSync (StatePcGuideObjectController::vfunc_0
/// @0x1417b7a00, state.cpp:517-531), RequestMoveField modes 3-5 (mypc.cpp:3098-3140) and ResponseCube modes 0 and 1
/// (scenestategame.cpp:9885-9915).</summary>
public class GuideObjectPacketTests
{
    static ByteReader Reader(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    static byte[] Bytes(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static void Vec(ByteWriter w, float x, float y, float z) { w.WriteFloat(x); w.WriteFloat(y); w.WriteFloat(z); }

    static StateSync Record() => new()
    {
        State = 0x24, Position = new Vector3S(100, -200, 300), Rotation = 900, SyncNumber = 7,
    };

    [Test]
    public void OpcodesMatchTheClientTables()
    {
        // commonfiles/opcodes.h: RecvOp::GuideObject = 0x006E (KMS2), SendOp::GuideObjectSync = 0x0035
        Assert.That((ushort)Inbound.GuideObject, Is.EqualTo(0x006E));
        Assert.That((ushort)Outbound.GuideObjectSync, Is.EqualTo(0x0035));
        Assert.That(ProtocolProfile.Gms2.Number(Inbound.GuideObject), Is.EqualTo((ushort)0x0070));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.GuideObjectSync), Is.EqualTo((ushort)0x0035));
    }

    [Test]
    public void ConstructionGuideCreateReadsTheTypeIdOwnerPositionDirectionAndItem()
    {
        // OnGuideObject mode 0 (:12259-12270, :12276-12281): u16 type, i32 id, i64 owner, vec3, vec3; type 0: i64 (cast to int)
        var m = (GuideObjectMessage.Create)GuideObjectMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteShort(0); w.WriteInt(55); w.WriteLong(0x1234567890L);
            Vec(w, 1, 2, 3); Vec(w, 0, 0, 90); w.WriteLong(50400001);
        }), ProtocolProfile.Kms2525);
        Assert.That((m.Type, m.GuideId, m.OwnerUid, m.Position, m.Direction, m.ItemId),
            Is.EqualTo(((ushort)0, 55, 0x1234567890L, new Vector3(1, 2, 3), new Vector3(0, 0, 90), 50400001)));
    }

    [Test]
    public void FishingGuideCreateHasNothingAfterTheDirection()
    {
        // type 1 (:12282-12287) hands the guide its id, position, direction and owner only
        var m = (GuideObjectMessage.Create)GuideObjectMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteShort(1); w.WriteInt(9); w.WriteLong(3); Vec(w, 0, 0, 0); Vec(w, 0, 0, 0);
        }), ProtocolProfile.Gms2);
        Assert.That(m.Type, Is.EqualTo((ushort)1));
    }

    [Test]
    public void SkillMagicGuideCreateReadsItsTagsAfterTheDirection()
    {
        // type 2 (:12288-12313): i64 tag id, i32 skill, i16 level, u8 source level, u8 source index, u8 count, count x (i64, u8)
        var m = (GuideObjectMessage.Create)GuideObjectMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteShort(2); w.WriteInt(9); w.WriteLong(3); Vec(w, 0, 0, 0); Vec(w, 0, 0, 0);
            w.WriteLong(11); w.WriteInt(20000001); w.WriteShort(4); w.WriteByte(1); w.WriteByte(2); w.WriteByte(2);
            w.WriteLong(31); w.WriteByte(1); w.WriteLong(32); w.WriteByte(0);
        }), ProtocolProfile.Kms2525);
        Assert.That(m.Type, Is.EqualTo((ushort)2));
        Assert.That((m.Magic.TagId, m.Magic.SkillId, m.Magic.Level, m.Magic.SrcLevel, m.Magic.SrcIndex), Is.EqualTo((11L, 20000001, (short)4, (byte)1, (byte)2)));
        Assert.That(m.Magic.Tags, Is.EqualTo(new[] { (31L, (byte)1), (32L, (byte)0) }));
    }

    [Test]
    public void ARemoveReadsTheIdAndTheOwner()
    {
        // mode 1 (:12317-12320)
        var m = (GuideObjectMessage.Remove)GuideObjectMessage.Read(Reader(w => { w.WriteByte(1); w.WriteInt(55); w.WriteLong(77); }), ProtocolProfile.Kms2525);
        Assert.That((m.GuideId, m.OwnerUid), Is.EqualTo((55, 77L)));
    }

    [Test]
    public void AReleaseReadsTheIdAndTheOwner()
    {
        // mode 3 (:12353-12356)
        var m = (GuideObjectMessage.Release)GuideObjectMessage.Read(Reader(w => { w.WriteByte(3); w.WriteInt(55); w.WriteLong(77); }), ProtocolProfile.Gms2);
        Assert.That((m.GuideId, m.OwnerUid), Is.EqualTo((55, 77L)));
    }

    [Test]
    public void ASyncReadsTheIdAndTheRecordsOfTheProfile()
    {
        // mode 2 (:12337-12345, CGuideObject::vfunc_129 @0x1410a1830): i32 id, u8 count, count x record (the state byte first)
        var kms = (GuideObjectMessage.Sync)GuideObjectMessage.Read(Reader(w =>
        {
            w.WriteByte(2); w.WriteInt(55); w.WriteByte(1); Record().Write(w);
        }), ProtocolProfile.Kms2525);
        Assert.That(kms.GuideId, Is.EqualTo(55));
        Assert.That(kms.Records, Has.Count.EqualTo(1));
        Assert.That((kms.Records[0].State, kms.Records[0].Position, kms.Records[0].Rotation, kms.Records[0].SyncNumber),
            Is.EqualTo(((byte)0x24, new Vector3S(100, -200, 300), (short)900, 7)));

        var gms = (GuideObjectMessage.Sync)GuideObjectMessage.Read(Reader(w =>
        {
            w.WriteByte(2); w.WriteInt(55); w.WriteByte(2); Record().WriteGms2(w); Record().WriteGms2(w);
        }), ProtocolProfile.Gms2);
        Assert.That(gms.Records, Has.Count.EqualTo(2));
        Assert.That(gms.Records[1].Position, Is.EqualTo(new Vector3S(100, -200, 300)));
    }

    /// <summary>GMS2 (@0x140c1ef70): the skill magic guide has an i32 start tick between the source index and the tags.</summary>
    [Test]
    public void TheGms2SkillMagicGuideHasAStartTick()
    {
        var m = (GuideObjectMessage.Create)GuideObjectMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteShort(2); w.WriteInt(55); w.WriteLong(77);
            for (int i = 0; i < 6; i++) w.WriteFloat(i);
            w.WriteLong(9); w.WriteInt(10500001); w.WriteShort(3); w.WriteByte(1); w.WriteByte(2); w.WriteInt(123456);
            w.WriteByte(1); w.WriteLong(0x44); w.WriteByte(6);
        }), ProtocolProfile.Gms2);
        Assert.That((m.Magic.SkillId, m.Magic.Level, m.Magic.SrcLevel, m.Magic.SrcIndex), Is.EqualTo((10500001, (short)3, (byte)1, (byte)2)));
        Assert.That(m.Magic.Tags, Is.EqualTo(new[] { (0x44L, (byte)6) }));
    }

    [Test]
    public void AnUnknownModeReadsToNull()
    {
        // the switch has no default (:12257-12358)
        Assert.That(GuideObjectMessage.Read(Reader(w => w.WriteByte(4)), ProtocolProfile.Kms2525), Is.Null);
    }

    [Test]
    public void TheSyncSendIsTheKindThenTheCountThenEachRecordAndItsTick()
    {
        // state.cpp:517-531: i16 kind, u8 count, per record FUN_1408356c0 and the trailer FUN_140710590 writes (the client tick)
        var p = new GuideObjectSyncOut { Kind = 0 };
        p.Records.Add((Record(), 4000));
        var kms = new ByteWriter();
        p.Write(kms, ProtocolProfile.Kms2525);
        byte[] want = Bytes(w => { w.WriteShort(0); w.WriteByte(1); Record().Write(w); w.WriteInt(4000); });
        Assert.That(kms.Buffer.AsSpan(0, kms.Length).ToArray(), Is.EqualTo(want));
        Assert.That(p.Op, Is.EqualTo(Outbound.GuideObjectSync));

        var back = GuideObjectSyncOut.Read(new ByteReader(want), ProtocolProfile.Kms2525);
        Assert.That((back.Kind, back.Records.Count, back.Records[0].Tick), Is.EqualTo(((short)0, 1, 4000)));
    }

    [Test]
    public void TheGms2SyncSendUsesTheGms2RecordAndBothTicks()
    {
        var p = new GuideObjectSyncOut { Kind = 0 };
        var rec = Record();
        rec.Gms2ServerTick = 5000;
        p.Records.Add((rec, 4000));
        var w = new ByteWriter();
        p.Write(w, ProtocolProfile.Gms2);
        byte[] got = w.Buffer.AsSpan(0, w.Length).ToArray();
        byte[] want = Bytes(x => { x.WriteShort(0); x.WriteByte(1); rec.WriteGms2(x); x.WriteInt(4000); x.WriteInt(5000); });
        Assert.That(got, Is.EqualTo(want));
        var back = GuideObjectSyncOut.Read(new ByteReader(got), ProtocolProfile.Gms2);
        Assert.That((back.Records[0].Tick, back.Records[0].Record.Gms2ServerTick), Is.EqualTo((4000, (int?)5000)));
    }

    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void MoveFieldModesThreeToFiveSendTheModeByteOnly(int mode)
    {
        // MyPC::SendRequestMoveFieldMode3/4/5 (mypc.cpp:3098-3140): Encode1(mode) and nothing else
        var p = new RequestMoveFieldMode((byte)mode);
        Assert.That(p.Op, Is.EqualTo(Outbound.RequestMoveField));
        Assert.That(Bytes(p.Write), Is.EqualTo(new[] { (byte)mode }));
    }

    [Test]
    public void ResponseCubeMode0ReadsThePcAndTheCraftMode()
    {
        // :9885-9897: i32 pc id, i32 mode
        var m = ResponseCubeCraft.Read(Reader(w => { w.WriteByte(0); w.WriteInt(41); w.WriteInt(2); }));
        Assert.That(m, Is.EqualTo(new ResponseCubeCraft(0, 41, 2, null)));
        Assert.That(ResponseCubeCraft.Read(Reader(w => { w.WriteByte(0x12); w.WriteByte(0); w.WriteInt(1); })), Is.Null);
    }

    [Test]
    public void ResponseCubeMode1ReadsThePcAndTheCubeItem()
    {
        // :9898-9915: i32 pc id, CubeItemInfo(packet)
        var m = ResponseCubeCraft.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(41);
            w.WriteInt(50400001); w.WriteLong(77); w.WriteLong(1); w.WriteByte(0);
        }));
        Assert.That((m.Mode, m.PcId, m.Item.ItemId, m.Item.InstanceId), Is.EqualTo(((byte)1, 41, 50400001, 77L)));
    }
}
