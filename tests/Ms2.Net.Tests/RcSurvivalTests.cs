using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Survival (KMS 0x119, GMS2 0x11B): the restored client's CMapleSurvivalManager::OnPacket modes; the GMS2 sample packets hold
/// modes 0x16, 0x17 and 0x1E. MapleSurvival (KMS 0xC2, GMS2 0xAC): the manager's requests.</summary>
public class RcSurvivalTests {
    static ByteReader Hex(string s) => new(RcPkt.Hex(s.Replace(" ", "")));
    static ByteReader R(Action<ByteWriter> f) { var w = new ByteWriter(); f(w); return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    // recorded: 695 packets, 42 bytes
    [Test] public void StatsAreAccountPassExpAndLevels() {
        var m = SurvivalPacket.Read(Hex("17 846BB6305D93172C 00000000 00 0000000000000000 01000000 00000000 00000000 0000000000000000"));
        Assert.That(m.AccountId, Is.EqualTo(0x2C17935D30B66B84L));
        Assert.That((m.GoldPass, m.Exp, m.Level, m.SilverClaimed, m.GoldClaimed, m.ExpGained), Is.EqualTo((false, 0L, 1, 0, 0, 0L)));
    }

    [Test] public void StatsFieldsKeepTheirOrder() {
        var m = SurvivalPacket.Read(R(w => { w.WriteByte(0x17); w.WriteLong(5); w.WriteInt(9); w.WriteBool(true); w.WriteLong(1234); w.WriteInt(7); w.WriteInt(3); w.WriteInt(2); w.WriteLong(88); }));
        Assert.That((m.AccountId, m.Unknown, m.GoldPass, m.Exp, m.Level, m.SilverClaimed, m.GoldClaimed, m.ExpGained), Is.EqualTo((5L, 9, true, 1234L, 7, 3, 2, 88L)));
    }

    // recorded: 675 packets, 26 bytes, three empty types
    [Test] public void EmptyMedalList() {
        var m = SurvivalPacket.Read(Hex("1E 03 00000000 00000000 00000000 00000000 00000000 00000000"));
        Assert.That(m.Medals.Count, Is.EqualTo(3));
        Assert.That(m.Medals.All(t => t.Medals.Count == 0), Is.True);
    }

    // recorded: 2 packets, 62 bytes
    [Test] public void MedalListHoldsEquippedIdAndMedals() {
        var m = SurvivalPacket.Read(R(w => {
            w.WriteByte(0x1E); w.WriteByte(2);
            w.WriteInt(100); w.WriteInt(2); w.WriteInt(100); w.WriteLong(long.MaxValue); w.WriteInt(101); w.WriteLong(5);
            w.WriteInt(0); w.WriteInt(0);
        }));
        Assert.That(m.Medals[0].EquippedId, Is.EqualTo(100));
        Assert.That(m.Medals[0].Medals, Is.EqualTo(new[] { new SurvivalMedal(100, long.MaxValue), new SurvivalMedal(101, 5) }));
        Assert.That(m.Medals[1].Medals, Is.Empty);
    }

    // GMS2 sample: 1362 packets, 47 bytes: season 0, active 4, no name
    [Test] public void SeasonIsIdActiveTimeNameValueAndSixMore() {
        var m = SurvivalPacket.Read(Hex("16 00000000 04" + new string('0', 82)));
        Assert.That((m.Season.Id, m.Season.Active, m.Season.Time, m.Season.Name, m.Season.Value), Is.EqualTo((0, 4, 0L, "", 0)));
        Assert.That(m.Season.Extra, Is.EqualTo(new int[6]));
        var n = SurvivalPacket.Read(R(w => { w.WriteByte(0x16); w.WriteInt(3); w.WriteInt(1); w.WriteLong(99); w.WriteUnicodeString("S3"); w.WriteInt(1500); for (int i = 1; i <= 6; i++) w.WriteInt(i); }));
        Assert.That((n.Season.Id, n.Season.Active, n.Season.Time, n.Season.Name, n.Season.Value), Is.EqualTo((3, 1, 99L, "S3", 1500)));
        Assert.That(n.Season.Extra, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }));
    }

    /// <summary>Each mode OnPacket handles (maplesurvival.cpp:465-716), one body each, in the client's order of reads.</summary>
    static IEnumerable<(byte Mode, Action<ByteWriter> Body)> ClientModes() {
        foreach (byte m in new byte[] { 0x00, 0x01, 0x03, 0x13, 0x18, 0x1D }) yield return (m, _ => { });
        yield return (0x02, w => { w.WriteLong(77); w.WriteBool(true); });
        yield return (0x06, w => { w.WriteLong(78); w.WriteBool(false); });
        yield return (0x11, w => { for (int i = 0; i < 16; i++) w.WriteInt(i + 1); for (int i = 0; i < 4; i++) w.WriteFloat(i + 0.5f);
            w.WriteByte(2); for (int k = 0; k < 2; k++) { w.WriteInt(20000000 + k); w.WriteShort((short)(k + 1)); w.WriteInt(3 + k); for (int j = 0; j < 4; j++) w.WriteBool(j == k); } });
        yield return (0x12, w => w.WriteInt(4));
        yield return (0x14, w => { w.WriteBool(true); w.WriteInt(2); w.WriteLong(11); w.WriteLong(12); });
        yield return (0x15, w => { w.WriteLong(500); w.WriteInt(6); w.WriteInt(5); });
        yield return (0x16, w => { w.WriteInt(1); w.WriteInt(1); w.WriteLong(5); w.WriteUnicodeString("s"); w.WriteInt(2); for (int i = 0; i < 6; i++) w.WriteInt(0); });
        yield return (0x17, w => { w.WriteLong(5); w.WriteInt(9); w.WriteBool(true); w.WriteLong(1); w.WriteInt(1); w.WriteInt(1); w.WriteInt(1); w.WriteLong(1); });
        yield return (0x19, w => { w.WriteByte(1); w.WriteInt(3); w.WriteUnicodeString("fell"); });
        yield return (0x19, w => { w.WriteByte(0); w.WriteUnicodeString("a"); w.WriteUnicodeString("b"); w.WriteByte(2); w.WriteInt(7); });
        yield return (0x1A, w => w.WriteInt(19));
        yield return (0x1B, w => { w.WriteInt(3); w.WriteInt(4); w.WriteByte(1); });
        yield return (0x1E, w => { w.WriteByte(1); w.WriteInt(5); w.WriteInt(1); w.WriteInt(5); w.WriteLong(6); });
        yield return (0x1F, w => { w.WriteByte(1); w.WriteInt(5); w.WriteLong(6); });
        yield return (0x20, w => { w.WriteByte(2); w.WriteInt(5); });
        yield return (0x21, w => { w.WriteByte(0); w.WriteInt(5); });
        yield return (0x23, w => { w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); });
        yield return (0x24, w => { w.WriteInt(1234); w.WriteShort(3); });
    }

    [Test] public void EveryModeTheClientHandlesReadsToTheEnd() {
        foreach (var (mode, body) in ClientModes()) {
            var r = R(w => { w.WriteByte(mode); body(w); });
            Assert.That(SurvivalPacket.Read(r).Mode, Is.EqualTo(mode));
            Assert.That(r.Available, Is.EqualTo(0), $"mode 0x{mode:x2}");
        }
    }

    [Test] public void MatchedAndReinviteAreCharacterAndShortTimer() {
        var m = SurvivalPacket.Read(R(w => { w.WriteByte(0x02); w.WriteLong(77); w.WriteBool(true); }));
        Assert.That((m.CharacterId, m.Short), Is.EqualTo((77L, true)));
        var re = SurvivalPacket.Read(R(w => { w.WriteByte(0x06); w.WriteLong(78); w.WriteBool(false); }));
        Assert.That((re.CharacterId, re.Short), Is.EqualTo((78L, false)));
    }

    [Test] public void ResultIsSixteenValuesFourFloatsAndItems() {
        var (_, body) = ClientModes().First(x => x.Mode == 0x11);
        var m = SurvivalPacket.Read(R(w => { w.WriteByte(0x11); body(w); }));
        Assert.That(m.ResultValues, Is.EqualTo(Enumerable.Range(1, 16).ToArray()));
        Assert.That(m.ResultFloats, Is.EqualTo(new[] { 0.5f, 1.5f, 2.5f, 3.5f }));
        Assert.That(m.ResultItems.Count, Is.EqualTo(2));
        Assert.That((m.ResultItems[1].Id, m.ResultItems[1].Rarity, m.ResultItems[1].Count), Is.EqualTo((20000001, (short)2, 4)));
        Assert.That(m.ResultItems[1].Flags, Is.EqualTo(new[] { false, true, false, false }));
    }

    [Test] public void FinishProgressSurvivorsAndKillCounts() {
        var f = SurvivalPacket.Read(R(w => { w.WriteByte(0x14); w.WriteBool(true); w.WriteInt(2); w.WriteLong(11); w.WriteLong(12); }));
        Assert.That((f.End, f.Finished.ToArray()), Is.EqualTo((true, new long[] { 11, 12 })));
        var p = SurvivalPacket.Read(R(w => { w.WriteByte(0x15); w.WriteLong(500); w.WriteInt(6); w.WriteInt(5); }));
        Assert.That((p.Exp, p.Level, p.RewardLevel), Is.EqualTo((500L, 6, 5)));
        Assert.That(SurvivalPacket.Read(R(w => { w.WriteByte(0x1A); w.WriteInt(19); })).OwnKills, Is.EqualTo(19));
        var k = SurvivalPacket.Read(R(w => { w.WriteByte(0x1B); w.WriteInt(3); w.WriteInt(4); w.WriteByte(2); }));
        Assert.That((k.Alive, k.Participants, k.AliveFlag), Is.EqualTo((3, 4, false)));
        Assert.That(SurvivalPacket.Read(R(w => { w.WriteByte(0x12); w.WriteInt(4); })).RewardLevel, Is.EqualTo(4));
        Assert.Throws<InvalidDataException>(() => SurvivalPacket.Read(R(w => { w.WriteByte(0x14); w.WriteBool(false); w.WriteInt(3); w.WriteLong(1); })));
    }

    [Test] public void KillFeedTypeOneIsValueAndVictimElseKillerVictimWeaponValue() {
        var fall = SurvivalPacket.Read(R(w => { w.WriteByte(0x19); w.WriteByte(1); w.WriteInt(3); w.WriteUnicodeString("fell"); })).Kill;
        Assert.That(fall, Is.EqualTo(new SurvivalKill(1, "", "fell", 0, 3)));
        var kill = SurvivalPacket.Read(R(w => { w.WriteByte(0x19); w.WriteByte(0); w.WriteUnicodeString("a"); w.WriteUnicodeString("b"); w.WriteByte(2); w.WriteInt(7); })).Kill;
        Assert.That(kill, Is.EqualTo(new SurvivalKill(0, "a", "b", 2, 7)));
    }

    [Test] public void MedalSlotAboveTwoStopsWithTheBodyUnread() {
        var r = R(w => { w.WriteByte(0x1F); w.WriteByte(3); w.WriteInt(5); w.WriteLong(6); });
        var m = SurvivalPacket.Read(r);
        Assert.That((m.Slot, m.MedalId, r.Available), Is.EqualTo(((byte)3, 0, 12)));
        var added = SurvivalPacket.Read(R(w => { w.WriteByte(0x1F); w.WriteByte(2); w.WriteInt(5); w.WriteLong(6); }));
        Assert.That((added.Slot, added.MedalId, added.Expiry), Is.EqualTo(((byte)2, 5, 6L)));
        var eq = SurvivalPacket.Read(R(w => { w.WriteByte(0x20); w.WriteByte(1); w.WriteInt(9); }));
        Assert.That((eq.Slot, eq.MedalId), Is.EqualTo(((byte)1, 9)));
    }

    [Test] public void PassGainAndNameSymbol() {
        Assert.That(SurvivalPacket.Read(R(w => { w.WriteByte(0x23); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteInt(4); })).PassGain, Is.EqualTo(new[] { 1, 2, 3, 4 }));
        var s = SurvivalPacket.Read(R(w => { w.WriteByte(0x24); w.WriteInt(1234); w.WriteShort(3); }));
        Assert.That((s.ObjectId, s.Symbol), Is.EqualTo((1234, (short)3)));
    }

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    /// <summary>The manager's sends (maplesurvival.cpp:100-460): u8 mode, the refusal a u8 reason more.</summary>
    [Test] public void RequestsAreTheModeByte() {
        foreach (byte m in new byte[] { 0, 1, 2, 5, 6, 0x12 }) {
            var p = new MapleSurvivalRequest(m);
            Assert.That(p.Op, Is.EqualTo(Outbound.MapleSurvival));
            Assert.That(Bytes(p), Is.EqualTo(new[] { m }));
        }
        Assert.That(Bytes(new MapleSurvivalRefuse(4)), Is.EqualTo(new byte[] { 3, 4 }));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.MapleSurvival), Is.EqualTo((ushort) 0xC2));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.MapleSurvival), Is.EqualTo((ushort) 0xAC));
    }

    static byte[] Bytes(IOutPacket p, ProtocolProfile profile) {
        var w = new ByteWriter();
        if (p is IProfileOutPacket byProfile) byProfile.Write(w, profile); else p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    /// <summary>Every request's number on both wires. The global x64 client writes 1 to leave the queue (@0x140581d8d), 2 to accept the
    /// match (@0x140581e94) and 5 to leave as a squad (@0x140582325); the Korean version 2, 1 and 2. The other numbers are shared.</summary>
    [Test] public void RequestNumbersFollowTheProtocolOfTheSession() {
        var kms = ProtocolProfile.Kms2525; var gms = ProtocolProfile.Gms2;
        (byte Mode, byte Korean, byte Global)[] table = {
            (MapleSurvivalRequest.Match, 0, 0), (MapleSurvivalRequest.Accept, 1, 2), (MapleSurvivalRequest.Cancel, 2, 1),
            (MapleSurvivalRequest.SquadMatch, 4, 4), (MapleSurvivalRequest.Rejoin, 6, 6), (MapleSurvivalRequest.Refresh, 0x12, 0x12),
        };
        Assert.Multiple(() => {
            foreach (var (mode, korean, global) in table) {
                Assert.That(Bytes(new MapleSurvivalRequest(mode), kms), Is.EqualTo(new[] { korean }), $"Korean {mode}");
                Assert.That(Bytes(new MapleSurvivalRequest(mode), gms), Is.EqualTo(new[] { global }), $"global {mode}");
            }
            Assert.That(Bytes(new MapleSurvivalSquadCancel(), kms), Is.EqualTo(new byte[] { 2 }));
            Assert.That(Bytes(new MapleSurvivalSquadCancel(), gms), Is.EqualTo(new byte[] { 5 }));
            Assert.That(Bytes(new MapleSurvivalRefuse(0), gms), Is.EqualTo(new byte[] { 3, 0 }));
        });
        // 5 is the global client's squad cancel, so the Korean version's season record request never goes there
        IProfileOutPacket record = new MapleSurvivalRequest(MapleSurvivalRequest.SeasonRecord);
        Assert.That((record.SentOn(kms), record.SentOn(gms)), Is.EqualTo((true, false)));
        Assert.That(Bytes(new MapleSurvivalRequest(MapleSurvivalRequest.SeasonRecord), kms), Is.EqualTo(new byte[] { 5 }));
    }

    /// <summary>The pass window's box buys with the flag off on the global client (@0x140698958) and on in the Korean version; the bundle
    /// window's two buttons are the same in both.</summary>
    [Test] public void ThePassBuyFlagFollowsTheProtocolOfTheSession() {
        byte Flag(MapleSurvivalBuyPass p, ProtocolProfile profile) { var b = Bytes(p, profile); Assert.That((b.Length, b[0], b[2]), Is.EqualTo((10, (byte)0x22, (byte)80))); return b[1]; }
        var box = new MapleSurvivalBuyPass(true, 80) { PassBox = true };
        Assert.That((Flag(box, ProtocolProfile.Kms2525), Flag(box, ProtocolProfile.Gms2)), Is.EqualTo(((byte)1, (byte)0)));
        foreach (bool bundle in new[] { false, true })
            Assert.That((Flag(new(bundle, 80), ProtocolProfile.Kms2525), Flag(new(bundle, 80), ProtocolProfile.Gms2)), Is.EqualTo(((byte)(bundle ? 1 : 0), (byte)(bundle ? 1 : 0))));
    }

    [Test] public void UnknownModeReadsNothingMore() =>
        Assert.That(SurvivalPacket.Read(Hex("63 0102")).Mode, Is.EqualTo(0x63));

    [Test] public void TrailingBytesAndImpossibleCountsAreRefused() {
        Assert.Throws<PacketLayoutException>(() => SurvivalPacket.Read(R(w => { w.WriteByte(0x17); w.WriteLong(5); w.WriteInt(9); w.WriteBool(true); w.WriteLong(1); w.WriteInt(1); w.WriteInt(1); w.WriteInt(1); w.WriteLong(1); w.WriteByte(0); })));
        Assert.Throws<InvalidDataException>(() => SurvivalPacket.Read(R(w => { w.WriteByte(0x1E); w.WriteByte(1); w.WriteInt(1); w.WriteInt(1000); })));
        Assert.Throws<PacketLayoutException>(() => SurvivalPacket.Read(Hex("1E 00 00")));
    }

    [Test] public void EveryRecordedGms2PacketReadsToTheEnd() {
        var all = Gms2Sniffs.Inbound("gms2", ProtocolProfile.Gms2.Number(Inbound.Survival));
        Assert.That(all, Is.Not.Empty);
        var kinds = new HashSet<byte>();
        int medals = 0;
        foreach (var (file, data) in all) {
            var r = new ByteReader(data);
            var m = SurvivalPacket.Read(r);
            kinds.Add(m.Mode);
            medals += m.Medals.Sum(t => t.Medals.Count);
            Assert.That(r.Available, Is.EqualTo(0), file);
        }
        Assert.That(kinds, Is.EquivalentTo(new byte[] { 0x16, 0x17, 0x1E }));
        Assert.That(medals, Is.EqualTo(4 * 8 + 2 * 3));
    }

    [Test] public void NumberOnBothProfiles() {
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.Survival), Is.EqualTo((ushort) 0x119));
        Assert.That(ProtocolProfile.Gms2.Number(Inbound.Survival), Is.EqualTo((ushort) 0x11B));
    }
}
