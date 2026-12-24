using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Inbound HideAndSeek: CSceneStateGame::OnHideAndSeek (scenestategame.cpp:5208), the record HideAndSeek::Info::FUN_14050a320
/// (commonfiles/hideandseek.cpp:120-131) the watch dialog's mode 7 (:5318-5340) and the result dialog's mode 8 (:5349-5365).</summary>
public class HideAndSeekPacketTests {
    static ByteReader R(System.Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    [Test]
    public void HideAndSeekHasItsOpcodeOnBothProfiles() {
        Assert.That((ushort)Inbound.HideAndSeek, Is.EqualTo(0x12B), "commonfiles/opcodes.h:296");
        Assert.That(RcLane.Gms2Inbound(Inbound.HideAndSeek), Is.EqualTo(0x12D), "upstream SendOp HideAndSeek");
    }

    [Test]
    public void ModeZeroReadsTheRecordWithTheHiderValueForTeamOne() {
        var r = R(w => {
            w.WriteByte(0); w.WriteInt(77); w.WriteBool(true); w.WriteBool(true); w.WriteBool(false);
            w.WriteLong(12345); w.WriteInt(3); w.WriteByte(1); w.WriteInt(9);
        });
        var m = HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525);
        Assert.That(m, Is.EqualTo(new HideAndSeekInfo(77, true, true, false, 12345, 3, 1, 9)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeZeroOfAnotherTeamHasNoHiderValue() {
        var r = R(w => {
            w.WriteByte(0); w.WriteInt(5); w.WriteBool(false); w.WriteBool(false); w.WriteBool(true);
            w.WriteLong(-1); w.WriteInt(0); w.WriteByte(2); w.WriteInt(0x7777);
        });
        var m = (HideAndSeekInfo)HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525);
        Assert.That((m.Team, m.HiderValue, m.Flag3, m.Exp), Is.EqualTo(((byte)2, 0, true, -1L)));
        Assert.That(r.Available, Is.EqualTo(4), "the trailing int is not part of the record");
    }

    [Test]
    public void ModeSevenReadsTheWatchDialog() {
        var r = R(w => { w.WriteByte(7); w.WriteInt(42); w.WriteInt(-3); w.WriteBool(true); w.WriteBool(true); });
        Assert.That(HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525), Is.EqualTo(new HideAndSeekWatch(42, -3, true, true)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeEightReadsTheResultDialog() {
        var r = R(w => { w.WriteByte(8); w.WriteInt(42); w.WriteInt(3); w.WriteInt(20300001); w.WriteInt(7); w.WriteInt(5); });
        Assert.That(HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525), Is.EqualTo(new HideAndSeekResult(42, 3, 20300001, 7, 5)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeThreeReadsTheEnd() {
        var r = R(w => { w.WriteByte(3); w.WriteInt(42); });
        Assert.That(HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525), Is.EqualTo(new HideAndSeekEnd(42)), "scenestategame.cpp:5274-5287");
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeOneReadsHiddenPropIds() {
        var r = R(w => { w.WriteByte(1); w.WriteByte(3); w.WriteByte(7); w.WriteByte(12); w.WriteByte(255); });
        var m = (HideAndSeekHideProps)HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525);
        Assert.That(m.PropIds, Is.EqualTo(new byte[] { 7, 12, 255 }), "scenestategame.cpp:5226-5235");
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeTwoReadsLifeBar() {
        var r = R(w => { w.WriteByte(2); w.WriteInt(42); w.WriteShort(2); w.WriteInt(1); w.WriteInt(3); w.WriteInt(5); });
        Assert.That(HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525), Is.EqualTo(new HideAndSeekLifeBar(42, 2, 1, 3, 5)), "scenestategame.cpp:5237-5272");
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModeFourReadsLifeUpdate() {
        var r = R(w => { w.WriteByte(4); w.WriteInt(42); w.WriteInt(2); w.WriteInt(5); });
        Assert.That(HideAndSeekMessage.Read(r, ProtocolProfile.Kms2525), Is.EqualTo(new HideAndSeekLife(42, 2, 5)), "scenestategame.cpp:5289-5300");
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void ModesFiveAndSixReadSkillSets() {
        var r5 = R(w => { w.WriteByte(5); w.WriteInt(42); w.WriteInt(9001); });
        Assert.That(HideAndSeekMessage.Read(r5, ProtocolProfile.Kms2525), Is.EqualTo(new HideAndSeekSkillSet(5, 42, 9001, true)), "scenestategame.cpp:5302-5312");
        Assert.That(r5.Available, Is.EqualTo(0));

        var r6 = R(w => { w.WriteByte(6); w.WriteInt(42); w.WriteInt(9001); });
        Assert.That(HideAndSeekMessage.Read(r6, ProtocolProfile.Kms2525), Is.EqualTo(new HideAndSeekSkillSet(6, 42, 9001, false)), "scenestategame.cpp:5313-5323");
        Assert.That(r6.Available, Is.EqualTo(0));
    }

    /// <summary>The global client (0x140c2c350): no hidden props, so its modes 1-7 are ours 2-8; its watch dialog has no fold flag.</summary>
    [Test]
    public void TheGlobalModesFromOneAreOneLower() {
        HideAndSeekMessage Global(System.Action<ByteWriter> f) {
            var r = R(f);
            var m = HideAndSeekMessage.Read(r, ProtocolProfile.Gms2);
            Assert.That(r.Available, Is.EqualTo(0), m.GetType().Name);
            return m;
        }
        Assert.That(Global(w => { w.WriteByte(0); w.WriteInt(5); w.WriteBool(true); w.WriteBool(false); w.WriteBool(false); w.WriteLong(9); w.WriteInt(1); w.WriteByte(2); }),
            Is.EqualTo(new HideAndSeekInfo(5, true, false, false, 9, 1, 2, 0)));
        Assert.That(Global(w => { w.WriteByte(1); w.WriteInt(42); w.WriteShort(2); w.WriteInt(1); w.WriteInt(3); w.WriteInt(5); }), Is.EqualTo(new HideAndSeekLifeBar(42, 2, 1, 3, 5)));
        Assert.That(Global(w => { w.WriteByte(2); w.WriteInt(42); }), Is.EqualTo(new HideAndSeekEnd(42)));
        Assert.That(Global(w => { w.WriteByte(3); w.WriteInt(42); w.WriteInt(2); w.WriteInt(5); }), Is.EqualTo(new HideAndSeekLife(42, 2, 5)));
        Assert.That(Global(w => { w.WriteByte(4); w.WriteInt(42); w.WriteInt(9001); }), Is.EqualTo(new HideAndSeekSkillSet(5, 42, 9001, true)));
        Assert.That(Global(w => { w.WriteByte(5); w.WriteInt(42); w.WriteInt(9001); }), Is.EqualTo(new HideAndSeekSkillSet(6, 42, 9001, false)));
        Assert.That(Global(w => { w.WriteByte(6); w.WriteInt(42); w.WriteInt(-3); w.WriteBool(true); }), Is.EqualTo(new HideAndSeekWatch(42, -3, true, false)));
        Assert.That(Global(w => { w.WriteByte(7); w.WriteInt(42); w.WriteInt(3); w.WriteInt(20300001); w.WriteInt(7); w.WriteInt(5); }), Is.EqualTo(new HideAndSeekResult(42, 3, 20300001, 7, 5)));
    }

    [Test]
    public void UnknownModesKeepTheirMode() {
        foreach (byte mode in new byte[] { 9, 99 }) {
            var m = HideAndSeekMessage.Read(R(w => { w.WriteByte(mode); w.WriteInt(1); }), ProtocolProfile.Kms2525);
            Assert.That(m, Is.EqualTo(new HideAndSeekOther(mode)), $"mode {mode}");
        }
    }
}
