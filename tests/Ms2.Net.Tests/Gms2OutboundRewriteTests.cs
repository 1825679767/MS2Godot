using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using System.IO;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The GMS2 client's recorded client-to-server packets, read back into our request records and written again with the
/// GMS2 profile: each must come out byte for byte. A packet the parse cannot take whole is a layout the request does not cover.
/// Skipped without MS2_SNIFFS.</summary>
public class Gms2OutboundRewriteTests {
    static Vector3 V(ByteReader r) => new(r.ReadFloat(), r.ReadFloat(), r.ReadFloat());

    /// <summary>Counts the recorded packets of an opcode that the parse reads whole and the request writes back unchanged.</summary>
    static (int Total, int Same, string First) Rewrite(ushort opcode, Func<ByteReader, IOutPacket> parse, Func<byte[], bool> take = null) {
        int total = 0, same = 0; string first = null; var diffs = new Dictionary<string, int>();
        foreach (var (file, data) in Gms2Sniffs.Outbound("gms2", opcode)) {
            if (take != null && !take(data)) continue;
            total++;
            try {
                var r = new ByteReader(data);
                var req = parse(r);
                var w = new ByteWriter();
                if (req is IProfileOutPacket pp) pp.Write(w, ProtocolProfile.Gms2); else req.Write(w);
                if (r.Available == 0 && w.ToArray().AsSpan().SequenceEqual(data)) { same++; continue; }
                var o = w.ToArray(); int at = 0; while (at < o.Length && at < data.Length && o[at] == data[at]) at++;
                diffs[$"len {data.Length}->{o.Length} at {at}"] = diffs.GetValueOrDefault($"len {data.Length}->{o.Length} at {at}") + 1;
                first ??= $"{file}: {(r.Available != 0 ? r.Available + " bytes left" : "rewrite differs")} len {data.Length}->{o.Length}, first diff at {at}, in {Convert.ToHexString(data)} out {Convert.ToHexString(o)}";
            } catch (Exception e) { first ??= $"{file}: {e.GetType().Name} {e.Message}"; }
        }
        TestContext.Out.WriteLine($"0x{opcode:X2}: {same}/{total} {first}");
        foreach (var kv in diffs.OrderByDescending(k => k.Value).Take(8)) TestContext.Out.WriteLine($"   {kv.Value}x {kv.Key}");
        return (total, same, first);
    }

    // Skill 0x20: the cast carries the hold-attack tail when the client has feature 174 on, so a cast is tried with and without it
    static IOutPacket SkillCast(ByteReader r, bool hold) {
        r.ReadByte();
        long cast = r.ReadLong(); int tick = r.ReadInt(), skill = r.ReadInt(); short lv = r.ReadShort(); byte motion = r.ReadByte();
        var p = V(r); var d = V(r); var rot = V(r); float dist = r.ReadFloat(); int el = r.ReadInt(); bool flag = r.ReadBool(); long item = r.ReadLong(), key = 0;   // GMS2 casts have no cooldown key
        int att = 0; string node = "";
        if (r.ReadBool()) { att = r.ReadInt(); node = r.ReadUnicodeString(); }
        return new SkillCastRequest(cast, tick, skill, lv, motion, p, d, rot, dist, el, flag, item, key, hold, att, node);
    }

    [Test] public void SkillCastsRewriteByteForByte() {
        var (t, s, f) = Rewrite(0x20, r => SkillCast(r, false), d => d[0] == 0);
        Assert.That(t, Is.GreaterThan(0));
        Assert.That(s, Is.EqualTo(t), f);
    }

    [Test] public void SkillModesTwoAndThreeRewriteByteForByte() {
        var (t, s, f) = Rewrite(0x20, r => { r.ReadByte(); long c = r.ReadLong(); int sk = r.ReadInt(); short lv = r.ReadShort(); byte m = r.ReadByte();
            var p = V(r); var d = V(r); var rot = V(r); var o = V(r); bool ch = r.ReadBool(), lp = r.ReadBool(); return new SkillSyncRequest(c, sk, lv, m, p, d, rot, o, ch, lp, r.ReadFloat()); }, d => d[0] == 2);
        Assert.That(t, Is.GreaterThan(0)); Assert.That(s, Is.EqualTo(t), f);
        (t, s, f) = Rewrite(0x20, r => { r.ReadByte(); return new SkillRoundRequest(r.ReadLong(), r.ReadInt()); }, d => d[0] == 3);
        Assert.That(t, Is.GreaterThan(0)); Assert.That(s, Is.EqualTo(t), f);
    }

    [Test] public void SkillModeOneRewritesByteForByte() {
        var (t, s, f) = Rewrite(0x20, r => { r.ReadByte(); r.ReadByte(); long c = r.ReadLong(); byte a = r.ReadByte(); var p = V(r); var d = V(r);
            int n = r.ReadByte(); int sc = r.ReadInt(); var ts = new List<SkillDamageTarget>();
            for (int i = 0; i < n; i++) { long ser = r.ReadLong(); int id = r.ReadInt(); byte h = r.ReadByte(); var ls = new List<SkillDamageLink>();
                while (r.ReadBool()) ls.Add(new(r.ReadLong(), r.ReadInt(), r.ReadByte(), r.ReadByte())); ts.Add(new(ser, id, h, ls)); }
            return new SkillDamageRequest(c, a, p, d, sc, ts); }, d => d[0] == 1 && d[1] == 0);
        Assert.That(t, Is.GreaterThan(0)); Assert.That(s, Is.EqualTo(t), f);
        (t, s, f) = Rewrite(0x20, r => { r.ReadByte(); r.ReadByte(); long c = r.ReadLong(), ser = r.ReadLong(); var st = V(r); var o = V(r); var rot = V(r); byte a = r.ReadByte(); int n = r.ReadByte(); int sc = r.ReadInt();
            var ts = new List<SkillHitTarget>(); for (int i = 0; i < n; i++) ts.Add(new(r.ReadInt(), r.ReadByte())); return new SkillHitRequest(c, ser, st, o, rot, a, sc, ts); }, d => d[0] == 1 && d[1] == 1);
        Assert.That(t, Is.GreaterThan(0)); Assert.That(s, Is.EqualTo(t), f);
        (t, s, f) = Rewrite(0x20, r => { r.ReadByte(); r.ReadByte(); long c = r.ReadLong(); byte a = r.ReadByte(); int sc = r.ReadInt(), h = r.ReadInt(); return new SkillSplashRequest(c, a, sc, h, V(r), V(r)); }, d => d[0] == 1 && d[1] == 2);
        Assert.That(t, Is.GreaterThan(0)); Assert.That(s, Is.EqualTo(t), f);
    }

    [Test] public void SkillStopsRewriteByteForByte() {
        var (t, s, f) = Rewrite(0x20, r => { r.ReadByte(); return new SkillStopRequest(r.ReadLong()); }, d => d[0] == 4);
        Assert.That(t, Is.GreaterThan(0)); Assert.That(s, Is.EqualTo(t), f);
    }

    static void All(ushort op, Func<ByteReader, IOutPacket> parse, Func<byte[], bool> take = null) {
        var (t, s, f) = Rewrite(op, parse, take);
        Assert.That(t, Is.GreaterThan(0)); Assert.That(s, Is.EqualTo(t), f);
    }

    [Test] public void UserSyncRewritesByteForByte() => All(0x12, r => UserSyncOut.Read(r, ProtocolProfile.Gms2));
    [Test] public void RideSyncRewritesByteForByte() => All(0x42, r => { var p = UserSyncOut.Read(r, ProtocolProfile.Gms2); p.Ride = true; return p; });
    [Test] public void ItemEquipRewritesByteForByte() => All(0x16, r => r.ReadByte() switch {
        0 => (IOutPacket) new ItemEquipRequest(r.ReadLong(), (byte) ItemReader.ParseSlotName(r.ReadUnicodeString()), r.ReadByte()),
        1 => new ItemUnequipRequest(r.ReadLong()),
        2 => new ItemSwapEquipRequest(r.ReadLong(), (byte) ItemReader.ParseSlotName(r.ReadUnicodeString())),
        _ => throw new InvalidDataException("unrecorded equip mode") });

    [Test] public void ItemEquipKeepsItsKmsBytesAndNamesTheSlotOnGms2() {
        var kms = new ByteWriter(); new ItemEquipRequest(0x1122, (byte) EquipSlot.CP, 1).Write(kms, ProtocolProfile.Kms2525);
        Assert.That(kms.ToArray(), Is.EqualTo(new byte[] { 0, 0x22, 0x11, 0, 0, 0, 0, 0, 0, 6, 1 }));
        var g = new ByteWriter(); new ItemEquipRequest(0x1122, (byte) EquipSlot.CP, 1).Write(g, ProtocolProfile.Gms2);
        Assert.That(g.ToArray(), Is.EqualTo(new byte[] { 0, 0x22, 0x11, 0, 0, 0, 0, 0, 0, 2, 0, 0x43, 0, 0x50, 0, 1 }));
    }

    [Test] public void ItemSwapEquipKeepsItsKmsBytesAndNamesTheSlotOnGms2() {
        var kms = new ByteWriter(); new ItemSwapEquipRequest(0x1122, (byte) EquipSlot.CP).Write(kms, ProtocolProfile.Kms2525);
        Assert.That(kms.ToArray(), Is.EqualTo(new byte[] { 2, 0x22, 0x11, 0, 0, 0, 0, 0, 0, 6 }));
        var g = new ByteWriter(); new ItemSwapEquipRequest(0x1122, (byte) EquipSlot.CP).Write(g, ProtocolProfile.Gms2);
        Assert.That(g.ToArray(), Is.EqualTo(new byte[] { 2, 0x22, 0x11, 0, 0, 0, 0, 0, 0, 2, 0, 0x43, 0, 0x50, 0 }));
    }

    [Test] public void MeretMarketSimpleModesRewriteByteForByte() => All(0x3A, r => { byte m = r.ReadByte(); return m == 0x65 ? new MeretMarketTabRequest(r.ReadByte(), r.ReadByte()) : new MeretMarketModeRequest(m); }, d => d[0] is 0x65 or 0xB or 0xC or 0x16 or 0x66 or 0x67 or 0x6B);

    [Test] public void MeretMarketSimpleModesKeepTheirBytes() {
        byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.ToArray(); }
        Assert.That(Bytes(new MeretMarketTabRequest(2, 3)), Is.EqualTo(new byte[] { 0x65, 2, 3 }));
        Assert.That(Bytes(new MeretMarketModeRequest(0x67)), Is.EqualTo(new byte[] { 0x67 }));
    }

    [Test] public void UgcBannersAndProfileImageRewriteByteForByte() => All(0x39, r => { byte m = r.ReadByte(); return m == 0x12 ? new UgcLoadBannersRequest(r.ReadInt()) : new UgcProfileImageRequest(r.ReadUnicodeString()); }, d => d[0] is 0x12 or 0xB);

    [Test] public void PongRewritesByteForByte() => All(0x06, Pong.Read);
    [Test] public void RequestTimeSyncRewritesByteForByte() => All(0x0B, RequestTimeSync.Read);
    [Test] public void StateChangeRewritesByteForByte() => All(0x81, StateChange.Read);
    [Test] public void StateSkillRewritesByteForByte() => All(0x21, r => { r.ReadByte(); return new StateSkillRequest(r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadShort(), r.ReadInt(), r.ReadInt(), r.ReadLong()); }, d => d[0] == 0);
    [Test] public void NpcTalkRewritesByteForByte() => All(0x22, r => {
        byte m = r.ReadByte();
        return m switch { 0 => new NpcTalkEndRequest(), 1 => new NpcTalkBeginRequest(r.ReadInt()), 2 => new NpcTalkNextRequest(r.ReadInt()),
            7 => new NpcTalkQuestRedirectRequest(r.ReadInt(), r.ReadShort()),
            6 => new NpcTalkModifyInTalkRequest(r.ReadInt(), r.ReadInt(), r.ReadShort(), r.Available >= 8 ? r.ReadLong() : null),
            _ => throw new InvalidDataException("mode " + m) }; }, d => d[0] != 8);   // mode 8 (i32, i16; 3 recorded) has no client writer in the KMS client: STILL-OPEN
    [Test] public void RideOnItemRewritesByteForByte() => All(0x41, r => { r.ReadByte(); r.ReadByte(); var id = r.ReadInt(); r.ReadLong(); var f = false; var uid = r.ReadLong(); ItemReader.ReadUgcLook(r); return new RideOnItemRequest(id, uid, f); }, d => d[0] == 0);
    [Test] public void RideOffRewritesByteForByte() => All(0x41, r => { r.ReadByte(); return new RideOffSkillRequest(RideOffAction.Read(r)); }, d => d[0] == 1);
    [Test] public void UserChatRewritesByteForByte() => All(0x11, r => new UserChatRequest(r.ReadInt(), r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadLong()));
    [Test] public void StateFallDamageRewritesByteForByte() => All(0x34, r => new StateFallDamageRequest(r.ReadFloat()));
    [Test] public void QuestRewritesByteForByte() => All(0x29, r => {
        byte m = r.ReadByte();
        return m switch { 2 => (IOutPacket) new QuestAcceptRequest(r.ReadInt(), r.ReadInt()), 4 => new QuestCompleteRequest(r.ReadInt(), r.ReadInt(), r.ReadInt()),
            6 => new QuestAbandonRequest(r.ReadInt()), 8 => new QuestAutoStartRequest(Enumerable.Range(0, r.ReadInt()).Select(_ => r.ReadInt()).ToList()),
            0xC => new QuestGotoNpcRequest(r.ReadInt()), 0xD => new QuestGotoDungeonRequest(r.ReadInt()), 0xE => new QuestSkyFortressRequest(),
            0x12 => new QuestProgressRequest(r.ReadInt()), 0x14 => new QuestDispatchYesRequest(r.ReadInt(), r.ReadShort()), 0x18 => new QuestGuideRewardRequest(r.ReadInt()),
            _ => throw new InvalidDataException("mode " + m) }; });

    [Test] public void QuestPacketsKeepTheirKmsBytes() {
        byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.ToArray(); }
        Assert.That(Bytes(new QuestAbandonRequest(7)), Is.EqualTo(new byte[] { 6, 7, 0, 0, 0 }));
        Assert.That(Bytes(new QuestExpiredRequest(new[] { 1, 2 })), Is.EqualTo(new byte[] { 7, 2, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0 }));
        Assert.That(Bytes(new QuestAutoStartRequest(new[] { 1, 2 })), Is.EqualTo(new byte[] { 8, 2, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0 }));
        Assert.That(Bytes(new QuestSkyFortressRequest()), Is.EqualTo(new byte[] { 0xE }));
        Assert.That(Bytes(new QuestDispatchYesRequest(5, 3)), Is.EqualTo(new byte[] { 0x14, 5, 0, 0, 0, 3, 0 }));
        Assert.That(Bytes(new QuestGotoNpcRequest(9)), Is.EqualTo(new byte[] { 0xC, 9, 0, 0, 0 }));
        Assert.That(Bytes(new QuestTrackingRequest(9, true)), Is.EqualTo(new byte[] { 9, 9, 0, 0, 0, 1 }));
        Assert.That(Bytes(new QuestTrackingRequest(9, false)), Is.EqualTo(new byte[] { 9, 9, 0, 0, 0, 0 }));
        Assert.That(Bytes(new QuestGotoDungeonRequest(9)), Is.EqualTo(new byte[] { 0xD, 9, 0, 0, 0 }));
        // mode 0x1b (UILevelUpPackageDialog::SendQuest @0x140ea52d0): not among the recorded packets, so its bytes are pinned here
        Assert.That(Bytes(new QuestPackageRewardRequest(0x01020304)), Is.EqualTo(new byte[] { 0x1B, 4, 3, 2, 1 }));
        Assert.That(new QuestPackageRewardRequest(1).Op, Is.EqualTo(Outbound.Quest));
    }
    [Test] public void RequestItemPickupRewritesByteForByte() => All(0x1C, r => { int id = r.ReadInt(); return new RequestItemPickup(id, r.ReadBool() ? r.ReadInt() : 0); });
    // RequestItemInventory 0x17: the upstream server's Move 3, Drop 4, DropAll 5 and Sort 10 (with the wire's tab)
    [Test] public void ItemInventoryMoveDropDestroyAndSortRewriteByteForByte() => All(0x17, r => r.ReadByte() switch {
        3 => new ItemInventoryMoveRequest(r.ReadLong(), r.ReadShort()),
        4 => new ItemInventoryDropRequest(r.ReadLong(), r.ReadInt()),
        5 => new ItemInventoryDestroyRequest(r.ReadLong()),
        _ => new ItemInventorySortRequest((byte) Gms2InventoryTab.FromWire(r.ReadByte()), r.ReadBool()),
    }, d => d[0] is 3 or 4 or 5 or 10);
}
