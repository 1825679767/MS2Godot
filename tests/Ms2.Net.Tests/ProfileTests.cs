using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class ProfileTests {
    [Test]
    public void UserMoveByPortalDecodes() {
        var w = new ByteWriter();
        w.WriteInt(10000009); w.WriteFloat(150); w.WriteFloat(-300); w.WriteFloat(175); w.WriteFloat(0); w.WriteFloat(0); w.WriteFloat(90); w.WriteBool(false);
        var m = UserMoveByPortal.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(m, Is.EqualTo(new UserMoveByPortal(10000009, new Vector3(150, -300, 175), new Vector3(0, 0, 90), false)));
    }

    [Test]
    public void KmsProfileCarriesTheVersionAndTheEnumNumbers() {
        var p = ProtocolProfile.Kms2525;
        Assert.That(p.Version, Is.EqualTo(2525u));
        Assert.That(p.Number(Outbound.UserSync), Is.EqualTo((ushort) 0x12));
        Assert.That(p.Number(Inbound.UserMoveByPortal), Is.EqualTo((ushort) 0x5F));
        Assert.That(p.TryInbound(0x14, out var op) && op == Inbound.SyncNumber);
    }

    [Test]
    public async Task ChannelSendsThroughTheProfileNumbers() {
        var srv = new FakeServer(1, 2);
        var io = new MemoryStream(); io.Write(srv.HelloFrame); io.Position = 0;
        var ch = new Wire.MapleChannel(io);
        await ch.ReadHandshakeAsync();
        var map = OutboundNumbers.OfEnum();
        map[Outbound.UserSync] = 0x77;
        ch.Profile = new ProtocolProfile("test", 2525, InboundNumbers.OfEnum(), map);
        long start = io.Length;
        await ch.SendAsync(Outbound.UserSync, w => w.WriteByte(1));
        var all = io.ToArray().AsSpan((int) start).ToArray();
        Assert.That(srv.Read(all).op, Is.EqualTo((ushort) 0x77));
    }

    [Test]
    public void Gms2ProfileCarriesVersion12AndTheUpstreamNumbers() {
        var p = ProtocolProfile.Gms2;
        Assert.That(p.Version, Is.EqualTo(12u));
        // upstream SendOp / RecvOp rows
        Assert.That(p.Number(Inbound.RequestVersion), Is.EqualTo((ushort) 0x01));
        Assert.That(p.Number(Inbound.LoginResult), Is.EqualTo((ushort) 0x0A));
        Assert.That(p.Number(Inbound.UserMoveByPortal), Is.EqualTo((ushort) 0x60));
        Assert.That(p.Number(Inbound.FieldAddUser), Is.EqualTo((ushort) 0x17));
        Assert.That(p.Number(Outbound.ResponseLogin), Is.EqualTo((ushort) 0x03));
        Assert.That(p.Number(Outbound.UserSync), Is.EqualTo((ushort) 0x12));
        Assert.That(p.Number(Outbound.KeyTable), Is.EqualTo((ushort) 0x3B));
        Assert.That(p.Number(Inbound.SkillMacro), Is.EqualTo((ushort) 0xD3));
        Assert.That(p.Number(Outbound.SkillMacro), Is.EqualTo((ushort) 0x7C));
        Assert.That(p.Number(Outbound.ChatSticker), Is.EqualTo((ushort) 0xB9));
        Assert.That(p.Number(Outbound.RequestMoveField), Is.EqualTo((ushort) 0x6D));
        Assert.That(p.Number(Inbound.MeretMarket), Is.EqualTo((ushort) 0x6E));
        Assert.That(p.Number(Outbound.MeretMarket), Is.EqualTo((ushort) 0x3A));
        Assert.That(p.Number(Inbound.Reactor), Is.EqualTo((ushort) 0x117));
        Assert.That(p.Number(Outbound.StateReact), Is.EqualTo((ushort) 0xAA));
        Assert.That(p.TryInbound(0x60, out var op) && op == Inbound.UserMoveByPortal);
        Assert.That(p.Number(Inbound.Meret), Is.EqualTo((ushort) 0x3B));
        Assert.That(p.Number(Inbound.CurrencyToken), Is.EqualTo((ushort) 0x3C));
        Assert.That(p.Number(Inbound.MeretUse), Is.EqualTo((ushort) 0x119));
        Assert.That(p.Number(Inbound.UiText), Is.EqualTo((ushort) 0x96));
        Assert.That(p.Number(Inbound.NewsNotification), Is.EqualTo((ushort) 0xA1));
        Assert.That(p.Number(Inbound.PlaySystemSound), Is.EqualTo((ushort) 0xC5));
        Assert.That(p.Number(Inbound.NoticeDialog), Is.EqualTo((ushort) 0xD1));
        Assert.That(p.Number(Inbound.SmartPush), Is.EqualTo((ushort) 0xD9));
        Assert.That(p.Number(Outbound.NewsNotification), Is.EqualTo((ushort) 0x64));
        Assert.That(p.Number(Outbound.SmartPush), Is.EqualTo((ushort) 0x84));
        Assert.That(p.Number(Outbound.Job), Is.EqualTo((ushort) 0x25));
        Assert.That(p.Has(Outbound.Job), Is.True);
        Assert.That(p.Has(Outbound.PersonalInfoAgreement), Is.False);
        Assert.That(p.Number(Inbound.StateConsumeEp), Is.EqualTo((ushort) 0x66));
        Assert.That(p.Number(Inbound.MassiveEvent), Is.EqualTo((ushort) 0x62));   // upstream SendOp MassiveEvent; KMS2 0x60
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.MassiveEvent), Is.EqualTo((ushort) 0x60));
        Assert.That(p.Number(Inbound.RoomTimer), Is.EqualTo((ushort) 0x51));      // upstream SendOp RoomTimer; KMS2 0x50
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.RoomTimer), Is.EqualTo((ushort) 0x50));
        // the server's ban words: KMS 0x124, +2 on GMS2; the version the client sends has one number on both
        Assert.That((p.Number(Inbound.DynamicBanword), p.Number(Outbound.DynamicBanword)), Is.EqualTo(((ushort) 0x126, (ushort) 0x0E)));
        Assert.That(((ushort) Inbound.DynamicBanword, (ushort) Outbound.DynamicBanword), Is.EqualTo(((ushort) 0x124, (ushort) 0x0E)));
        // opcodes-kms2.tsv rows upstream lacks: Payback and WaterGunSkill (both confirmed, +2)
        Assert.That(p.Number(Inbound.Payback), Is.EqualTo((ushort) 0x12F));
        Assert.That(p.Number(Inbound.WaterGunSkill), Is.EqualTo((ushort) 0x131));
        // rows upstream lacks stay unmapped
        Assert.Throws<KeyNotFoundException>(() => p.Number(Inbound.DataPatch));
        // two rows upstream's table lacks but the client reads: 0x1E (recorded, the items of a chat line) and 0x31 (CSceneStateGame's
        // switch sends it to @0x140c089ad: the object id and the two skin colours)
        Assert.That((p.Number(Inbound.UserChatItemLink), p.Number(Inbound.UserSkinColor)), Is.EqualTo(((ushort) 0x1E, (ushort) 0x31)));
        Assert.That(p.Is(0x30, Inbound.UserSkinColor), Is.False, "0x30 is UserBattle");
        // the GMS2 client's CSceneStateGame switch (@0x140c0814f) sends 0x33 to @0x140c0927e: an i32 into the global, game menu dialog 0x4e28 refreshed
        Assert.That(p.Number(Inbound.AdventurerBar), Is.EqualTo((ushort) 0x33));
        Assert.That(p.Is(0x33, Inbound.AdventurerBar), Is.True);
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.AdventurerBar), Is.EqualTo((ushort) 0x32));
        Assert.Throws<KeyNotFoundException>(() => p.Number(Inbound.AdventureProtect));   // KMS 0x131; GMS2 switch ends at 0x131 WaterGunSkill
        Assert.That(p.Is(0x131, Inbound.AdventureProtect), Is.False, "GMS2 0x131 is WaterGunSkill, never AdventureProtect");
        Assert.That(p.Is(0x131, Inbound.WaterGunSkill), Is.True);
        Assert.That(ProtocolProfile.Kms2525.Number(Inbound.AdventureProtect), Is.EqualTo((ushort) 0x131));
        Assert.That(ProtocolProfile.Kms2525.Is(0x131, Inbound.AdventureProtect), Is.True);
        Assert.Throws<KeyNotFoundException>(() => p.Number(Inbound.HomeBlock));   // the GMS2 client's handler switch ends at 0x131
        Assert.Throws<KeyNotFoundException>(() => p.Number(Inbound.SkillRechargeUses));   // KMS 0x139, past the GMS2 switch as well
        Assert.That(ProtocolProfile.Kms2525.Is(0x139, Inbound.SkillRechargeUses), Is.True);
        Assert.That(p.Is(0xAF, Inbound.ShutdownNotice), Is.False, "GMS2 0xAF is Cash");
        Assert.Throws<KeyNotFoundException>(() => p.Number(Outbound.PersonalInfoAgreement));
        // every other member is mapped, and the numbers stay unique per direction
        // (the failure message names the members to add a row for in Gms2Opcodes.cs)
        Assert.That(Enum.GetValues<Inbound>().Where(o => o is not (Inbound.DataPatch or Inbound.NpcSkillSpread or Inbound.TermTag or Inbound.AdventureProtect or Inbound.HomeBlock or Inbound.SkillRechargeUses or Inbound.ShutdownNotice) && !TryNumber(p, o)).Select(o => "Inbound." + o), Is.Empty, "no GMS2 number for");
        Assert.That(Enum.GetValues<Outbound>().Where(o => o is not (Outbound.PersonalInfoAgreement or Outbound.ItemCompare) && !TryNumber(p, o)).Select(o => "Outbound." + o), Is.Empty, "no GMS2 number for");
    }

    [Test]
    public void AdventureProtectDecodesSingleStateByteAndChecksEnd() {
        var r0 = new ByteReader(new byte[] { 0 });
        Assert.That(Ms2.Net.Packets.AdventureProtectPacket.Read(r0).State, Is.EqualTo(0));
        var r7 = new ByteReader(new byte[] { 7 });
        Assert.That(Ms2.Net.Packets.AdventureProtectPacket.Read(r7).State, Is.EqualTo(7));
        var rExtra = new ByteReader(new byte[] { 7, 1 });
        Assert.Throws<PacketLayoutException>(() => Ms2.Net.Packets.AdventureProtectPacket.Read(rExtra));
    }

    [Test]
    public void Gms2NumbersAreUniquePerDirection() {
        var p = ProtocolProfile.Gms2;
        // a number on two members means one row was copied from the KMS value or mistyped; the right numbers are upstream's
        // Maple2.Server.Core/Constants/SendOp.cs (Inbound, server to client) and RecvOp.cs (Outbound, client to server)
        var inDup = Enum.GetValues<Inbound>().Where(o => TryNumber(p, o)).GroupBy(o => p.Number(o)).Where(g => g.Count() > 1)
            .Select(g => $"0x{g.Key:X2}: {string.Join(", ", g)}");
        var outDup = Enum.GetValues<Outbound>().Where(o => TryNumber(p, o)).GroupBy(o => p.Number(o)).Where(g => g.Count() > 1)
            .Select(g => $"0x{g.Key:X2}: {string.Join(", ", g)}");
        Assert.That(inDup, Is.Empty, "Inbound numbers on two members (check SendOp.cs)");
        Assert.That(outDup, Is.Empty, "Outbound numbers on two members (check RecvOp.cs)");
    }

    [Test]
    public void EveryNumberComesBackAsItsOpcode() {
        foreach (var p in new[] { ProtocolProfile.Kms2525, ProtocolProfile.Gms2, ProtocolProfile.Gms2Extended }) {
            var mapped = Enum.GetValues<Inbound>().Where(o => TryNumber(p, o)).ToDictionary(o => p.Number(o));
            var known = Enumerable.Range(0, 0x10000).Where(n => p.TryInbound((ushort) n, out _)).Select(n => (ushort) n).ToArray();
            Assert.That(known, Is.EquivalentTo(mapped.Keys), p.Name);
            foreach (ushort n in known) Assert.That(p.TryInbound(n, out var op) && op == mapped[n] && p.Is(n, op), Is.True, $"{p.Name} 0x{n:X}");
            Assert.That(p.TryInbound(0xFFFF, out var none) || none != default, Is.False);
        }
        foreach (var o in Enum.GetValues<Inbound>()) Assert.That(ProtocolProfile.Kms2525.Number(o), Is.EqualTo((ushort) o));
        foreach (var o in Enum.GetValues<Outbound>()) Assert.That(ProtocolProfile.Kms2525.Number(o), Is.EqualTo((ushort) o));
        Assert.That(ProtocolProfile.Kms2525.Has((Outbound) 0x3FF) || ProtocolProfile.Kms2525.Has((Outbound) 0xE123), Is.False);
    }

    [Test]
    public void TwoOpcodesOfOneNumberAreRefused() {
        var twice = new InboundNumbers { [Inbound.Ping] = 0x500, [Inbound.Extension] = 0x500 };
        Assert.Throws<ArgumentException>(() => new ProtocolProfile("test", 1, twice, OutboundNumbers.OfEnum()));
        var again = new InboundNumbers { [Inbound.Extension] = 1, [Inbound.Ping] = 0x7E01 };
        again[Inbound.Extension] = 0x500;      // the last number stays
        var p = new ProtocolProfile("test", 1, again, OutboundNumbers.OfEnum());
        Assert.That(p.TryInbound(1, out _), Is.False);
        Assert.That(p.TryInbound(0x500, out var op) && op == Inbound.Extension);
        Assert.That(p.TryInbound(0x7E01, out op) && op == Inbound.Ping);
    }

    /// <summary>A generic collection over an opcode enum has no precompiled code: the profiles' tables cost the first window that asked
    /// for one about 70 methods compiled in its frame.</summary>
    [Test]
    public void TheTablesAreNotGenericOverTheOpcodes() {
        foreach (var t in new[] { typeof(ProtocolProfile), typeof(Gms2Opcodes), typeof(OpNumbers) })
            foreach (var f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                Assert.That(f.FieldType.IsGenericType, Is.False, $"{t.Name}.{f.Name}");
    }

    static bool TryNumber(ProtocolProfile p, Inbound o) { try { p.Number(o); return true; } catch (KeyNotFoundException) { return false; } }
    static bool TryNumber(ProtocolProfile p, Outbound o) { try { p.Number(o); return true; } catch (KeyNotFoundException) { return false; } }

    /// <summary>The debug tools' packets the client reads and shows nothing for: known, so the session writes no unknown packet line.</summary>
    [Test]
    public void TheDebugToolPacketsAreKnown() {
        Assert.That(ProtocolProfile.Kms2525.Is(0x101, Inbound.ItemOptionSimulator), Is.True);
        Assert.That(ProtocolProfile.Gms2.Is(0x103, Inbound.ItemOptionSimulator), Is.True);
        Assert.That(ProtocolProfile.Kms2525.Is(0x130, Inbound.NpcSkillSpread), Is.True);
    }
}
