using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The quiz packets: the inbound QuizEvent (CSceneStateGame::OnQuizEvent, scenestategame.cpp:4379; UIQuizDialog::OnQuizPacket,
/// uiquizdialog.cpp:128-154), the UGC OX quiz event's inbound HomeAction sub types (CSceneStateGame::OnHomeAction, scenestategame.cpp:8321;
/// unit_140dfef30_ugcoxevent.cpp:244-533) and the quiz dialogs' HomeAction sends (kind 10).</summary>
public class QuizEventPacketTests
{
    static ByteReader R(System.Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }
    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.ToArray(); }

    [Test]
    public void TheOpcodesMatchTheClientAndTheGms2Table()
    {
        // opcodes.h: RecvOp::QuizEvent 0xC2, SendOp::HomeAction 0x90; GMS2: upstream SendOp QuizEvent 0xC4 (+2 from KMS)
        Assert.That((ushort)Inbound.QuizEvent, Is.EqualTo(0xC2));
        Assert.That(RcLane.Gms2Inbound(Inbound.QuizEvent), Is.EqualTo(0xC4));
        Assert.That(new UgcOxRequest(1).Op, Is.EqualTo(Outbound.HomeAction));
    }

    [Test]
    public void ModeZeroReadsTheQuestion()
    {
        var r = R(w => { w.WriteByte(0); w.WriteUnicodeString("cat"); w.WriteUnicodeString("q\\nline"); w.WriteUnicodeString("extra"); w.WriteInt(15); });
        Assert.That(QuizEventMessage.Read(r), Is.EqualTo(new QuizQuestion("cat", "q\\nline", "extra", 15)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeOneReadsTheAnswer()
    {
        var r = R(w => { w.WriteByte(1); w.WriteBool(true); w.WriteUnicodeString("yes"); w.WriteInt(7); });
        Assert.That(QuizEventMessage.Read(r), Is.EqualTo(new QuizAnswer(true, "yes", 7)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void AnotherModeReadsNothing()
    {
        var r = R(w => { w.WriteByte(2); w.WriteInt(1); });
        Assert.That(QuizEventMessage.Read(r), Is.EqualTo(new QuizOther(2)));
    }

    [Test]
    public void SubZeroReadsTheFees()
    {
        var r = R(w => { w.WriteByte(10); w.WriteByte(0); w.WriteByte(3); w.WriteInt(100); w.WriteInt(500); w.WriteInt(1000); });
        var m = (UgcOxFees)HomeActionMessage.Read(r);
        Assert.That(m.Fees, Is.EqualTo(new[] { 100, 500, 1000 }));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void SubFourReadsTheCreatedEvent()
    {
        var r = R(w => { w.WriteByte(10); w.WriteByte(4); w.WriteLong(500); w.WriteInt(1); w.WriteInt(30000); w.WriteInt(5); w.WriteInt(60000); });
        Assert.That(HomeActionMessage.Read(r), Is.EqualTo(new UgcOxCreated(500, new UgcOxPromoteState(1, 30000, 5, 60000))));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void SubOneReadsThePromoteState()
    {
        var r = R(w => { w.WriteByte(10); w.WriteByte(1); w.WriteByte(9); w.WriteInt(2); w.WriteInt(1000); w.WriteInt(5); w.WriteInt(2000); });
        Assert.That(HomeActionMessage.Read(r), Is.EqualTo(new UgcOxPromote(9, new UgcOxPromoteState(2, 1000, 5, 2000))));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void SubTwoReadsTheCreateConfirmation()
    {
        var r = R(w => { w.WriteByte(10); w.WriteByte(2); w.WriteUnicodeString("host"); w.WriteLong(500); w.WriteInt(30); w.WriteInt(40); });
        Assert.That(HomeActionMessage.Read(r), Is.EqualTo(new UgcOxCreateConfirm(new UgcOxRules("host", 500, 30, 40))));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void SubFiveReadsTheMoveToAnEvent()
    {
        var r = R(w =>
        {
            w.WriteByte(10); w.WriteByte(5); w.WriteInt(2000083); w.WriteInt(7); w.WriteLong(1234567890123L);
            w.WriteUnicodeString("host"); w.WriteLong(500); w.WriteInt(30); w.WriteInt(40);
        });
        Assert.That(HomeActionMessage.Read(r), Is.EqualTo(new UgcOxMove(2000083, 7, 1234567890123L, new UgcOxRules("host", 500, 30, 40))));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    /// <summary>The bodies FUN_140dff600 reads per sub type (unit_140dfef30_ugcoxevent.cpp:243-530), written as the server writes
    /// them; the known ones end the packet, a byte more is a layout error, an unknown sub type is left unread.</summary>
    static readonly (byte Sub, System.Action<ByteWriter> Body)[] UgcOxBodies =
    {
        (0, w => { w.WriteByte(2); w.WriteInt(100); w.WriteInt(500); }),
        (1, w => { w.WriteByte(0); w.WriteInt(2); w.WriteInt(1000); w.WriteInt(5); w.WriteInt(2000); }),
        (2, w => { w.WriteUnicodeString("host"); w.WriteLong(500); w.WriteInt(30); w.WriteInt(40); }),
        (4, w => { w.WriteLong(500); w.WriteInt(1); w.WriteInt(30000); w.WriteInt(5); w.WriteInt(60000); }),
        (5, w => { w.WriteInt(2000083); w.WriteInt(7); w.WriteLong(99); w.WriteUnicodeString("host"); w.WriteLong(500); w.WriteInt(30); w.WriteInt(40); }),
        (0xc, w => { w.WriteByte(1); w.WriteByte(2); }),
        (0xd, w => { w.WriteLong(55); w.WriteByte(10); w.WriteByte(1); w.WriteLong(1000); w.WriteLong(250); }),
        (0xe, w => { w.WriteLong(55); w.WriteByte(11); w.WriteByte(2); w.WriteLong(1000); w.WriteLong(250); }),
        (0xf, w => { w.WriteLong(55); w.WriteByte(0); w.WriteByte(3); w.WriteLong(1000); w.WriteLong(250); }),
    };

    [Test]
    public void EveryKnownSubTypeEndsThePacket()
    {
        foreach (var (sub, body) in UgcOxBodies)
        {
            var r = R(w => { w.WriteByte(10); w.WriteByte(sub); body(w); });
            Assert.That(HomeActionMessage.Read(r), Is.Not.InstanceOf<HomeActionOther>(), $"sub {sub}");
            Assert.That(r.Available, Is.EqualTo(0), $"sub {sub}");
            Assert.That(() => HomeActionMessage.Read(R(w => { w.WriteByte(10); w.WriteByte(sub); body(w); w.WriteByte(0); })),
                Throws.Exception, $"sub {sub} with a byte more");
        }
        var other = R(w => { w.WriteByte(10); w.WriteByte(3); w.WriteInt(1); });
        Assert.That(HomeActionMessage.Read(other), Is.EqualTo(new HomeActionOther(10, 3)));
    }

    [Test]
    public void SubTwelveReadsTheHostState()
    {
        var r = R(w => { w.WriteByte(10); w.WriteByte(0xc); w.WriteByte(3); w.WriteByte(8); });
        Assert.That(HomeActionMessage.Read(r), Is.EqualTo(new UgcOxHostState(3, 8)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void TheSendsWriteKindTenAndTheirSub()
    {
        Assert.That(Bytes(new UgcOxRequest(UgcOxRequest.SubPromote)), Is.EqualTo(new byte[] { 10, 1 }));
        Assert.That(Bytes(new UgcOxRequest(UgcOxRequest.SubStart)), Is.EqualTo(new byte[] { 10, 7 }));
        Assert.That(Bytes(new UgcOxRequest(UgcOxRequest.SubFinish)), Is.EqualTo(new byte[] { 10, 8 }));
        Assert.That(Bytes(new UgcOxRequest(UgcOxRequest.SubNext)), Is.EqualTo(new byte[] { 10, 0x10 }));
        Assert.That(Bytes(new UgcOxRequest(UgcOxRequest.SubRemoveWall)), Is.EqualTo(new byte[] { 10, 0x11 }));
        Assert.That(Bytes(new UgcOxRequest(UgcOxRequest.SubResurrect)), Is.EqualTo(new byte[] { 10, 0x12 }));
        Assert.That(Bytes(new UgcOxAnswer(0)), Is.EqualTo(new byte[] { 10, 0xb, 0 }));
        Assert.That(Bytes(new UgcOxAnswer(1)), Is.EqualTo(new byte[] { 10, 0xb, 1 }));
        Assert.That(Bytes(new UgcOxMoveRequest(1, 2)), Is.EqualTo(new byte[] { 10, 5, 1, 0, 0, 0, 2, 0, 0, 0 }));
        Assert.That(Bytes(new UgcOxCreateRequest(0x0102, 3, 4)), Is.EqualTo(new byte[] { 10, 0, 2, 1, 0, 0, 0, 0, 0, 0, 3, 0, 0, 0, 4, 0, 0, 0 }));
        var q = Bytes(new UgcOxQuestion("ab"));
        Assert.That(q[..2], Is.EqualTo(new byte[] { 10, 10 }));
        Assert.That(q.Length, Is.EqualTo(2 + 2 + 4), "u16 length and two UTF-16 characters");
    }
}
