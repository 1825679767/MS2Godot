using Maple2.PacketLib.Crypto;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The extended server dialect (<see cref="ServerDialect.Extended"/>): a GMS2 server whose own client build widens the closing photo value, sends
/// emotes in the KMS2 entry form and adds 0xE000-0xE00E. Each reader keeps the stock form on the stock profiles; these tests never touch
/// <see cref="ServerDialects.Current"/> (other tests read hellos in parallel), the channel's own <see cref="MapleChannel.Dialect"/> stands in.
/// </summary>
public class ServerDialectTests {
    static byte[] Bytes(Action<ByteWriter> write) { var w = new ByteWriter(); write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    // ---- profile and selection

    [Test] public void TheExtendedProfileIsGms2WithTheSameNumbers() {
        var x = ProtocolProfile.Gms2Extended;
        Assert.That((x.IsGms2, x.ExtendedValues, x.Version, x.Family), Is.EqualTo((true, true, 12u, ProtocolProfile.Gms2)));
        for (int n = 0; n <= 0xFFFF; n++) {
            bool g = ProtocolProfile.Gms2.TryInbound((ushort) n, out var gop), e = x.TryInbound((ushort) n, out var eop);
            if (g != e || gop != eop) Assert.Fail($"inbound 0x{n:X4}: {gop} / {eop}");
        }
        foreach (var op in Enum.GetValues<Outbound>())
            Assert.That(x.Has(op) ? x.Number(op) : -1, Is.EqualTo(ProtocolProfile.Gms2.Has(op) ? ProtocolProfile.Gms2.Number(op) : -1), op.ToString());
    }

    [Test] public void StockProfilesStayStock() {
        Assert.That((ProtocolProfile.Gms2.ExtendedValues, ProtocolProfile.Kms2525.ExtendedValues), Is.EqualTo((false, false)));
        Assert.That(ProtocolProfile.Gms2.WithDialect(ServerDialect.Stock), Is.SameAs(ProtocolProfile.Gms2));
        Assert.That(ProtocolProfile.Gms2.WithDialect(ServerDialect.Extended), Is.SameAs(ProtocolProfile.Gms2Extended));
        Assert.That(ProtocolProfile.Kms2525.WithDialect(ServerDialect.Extended), Is.SameAs(ProtocolProfile.Kms2525), "no KMS2 dialect");
        Assert.That(ProtocolProfile.Kms2525.IsGms2, Is.False);
    }

    [Test] public void TheHostTableMatchesTheNameAndItsSubdomainsOnly() {
        string name = ServerDialectHosts.Extended[0];
        Assert.That(ServerDialects.ForHost(name), Is.EqualTo(ServerDialect.Extended));
        Assert.That(ServerDialects.ForHost("play." + name), Is.EqualTo(ServerDialect.Extended));
        Assert.That(ServerDialects.ForHost(" PLAY." + name.ToUpperInvariant() + ". "), Is.EqualTo(ServerDialect.Extended));
        Assert.That(ServerDialects.ForHost("not" + name), Is.EqualTo(ServerDialect.Stock), "a suffix without the dot is another host");
        Assert.That(ServerDialects.ForHost(name + ".example"), Is.EqualTo(ServerDialect.Stock));
        Assert.That(ServerDialects.ForHost("127.0.0.1"), Is.EqualTo(ServerDialect.Stock));
        Assert.That(ServerDialects.ForHost(null), Is.EqualTo(ServerDialect.Stock));
    }

    [Test] public void TheOverrideWinsOverTheHost() {
        string host = "play." + ServerDialectHosts.Extended[0];
        Assert.That(ServerDialects.Select(host, null), Is.EqualTo(ServerDialect.Extended));
        Assert.That(ServerDialects.Select(host, ServerDialect.Stock), Is.EqualTo(ServerDialect.Stock));
        Assert.That(ServerDialects.Select("127.0.0.1", ServerDialect.Extended), Is.EqualTo(ServerDialect.Extended));
        Assert.That((ServerDialects.Parse("Extended"), ServerDialects.Parse("stock"), ServerDialects.Parse("x")), Is.EqualTo(((ServerDialect?) ServerDialect.Extended, (ServerDialect?) ServerDialect.Stock, (ServerDialect?) null)));
    }

    [Test] public void TheTicketCommandLineCarriesTheHostAndTheOverride() {
        string host = "play." + ServerDialectHosts.Extended[0];
        var a = LauncherArgs.Parse(new[] { "4000", "--nxapp=nxsteam", "--stage=" + host, "--ticket=T", "--ip=" + host, "--port=4000", "--title=X" });
        Assert.That((a.Problem, a.Dialect, ServerDialects.Select(a.Host, a.Dialect)), Is.EqualTo(((string) null, (ServerDialect?) null, ServerDialect.Extended)));
        var b = LauncherArgs.Parse(new[] { "--ticket=T", "--ip=" + host, "--port=4000", "--server-dialect=stock" });
        Assert.That((b.Problem, b.Dialect, ServerDialects.Select(b.Host, b.Dialect)), Is.EqualTo(((string) null, (ServerDialect?) ServerDialect.Stock, ServerDialect.Stock)));
        var c = LauncherArgs.Parse(new[] { "--ip=h", "--port=1", "--server-dialect=wide" });
        Assert.That(c.Problem, Does.Contain("--server-dialect").And.Not.Contain("wide"));
    }

    static byte[] Hello(uint version) {
        var send = new MapleCipher.Encryptor(version, 1, 23);
        var w = new ByteWriter();
        w.WriteShort(1); w.WriteInt((int) version); w.WriteInt(2); w.WriteInt(1); w.WriteInt(23); w.WriteByte(2);
        var f = send.WriteHeader(w.Buffer, 0, w.Length);
        return f.Buffer.AsSpan(0, f.Length).ToArray();
    }

    static async Task<ProtocolProfile> HelloProfile(uint version, ServerDialect dialect) {
        var io = new MemoryStream(Hello(version));
        var ch = new MapleChannel(io) { Dialect = dialect };
        await ch.ReadHandshakeAsync();
        return ch.Profile;
    }

    [Test] public async Task TheHelloTakesTheDialect() {
        Assert.That(await HelloProfile(12, ServerDialect.Extended), Is.SameAs(ProtocolProfile.Gms2Extended));
        Assert.That(await HelloProfile(12, ServerDialect.Stock), Is.SameAs(ProtocolProfile.Gms2));
        Assert.That(await HelloProfile(2525, ServerDialect.Extended), Is.SameAs(ProtocolProfile.Kms2525));
    }

    // ---- RoomDungeon closing photo (GMS2 mode 0x0B)

    static byte[] ClosingPhoto(bool wide, long value) => Bytes(w => {
        w.WriteByte(0x0B); w.WriteByte(1); w.WriteInt(1);
        w.WriteLong(0x2C1818C6CC540877L); w.WriteInt(2); w.WriteInt(8);
        if (wide) w.WriteLong(value); else w.WriteInt((int) value);
    });

    [Test] public void TheExtendedClosingPhotoValueIsAnI64() {
        var r = new ByteReader(ClosingPhoto(true, 5_000_000_123L));
        var m = RoomDungeonReply.Read(r, ProtocolProfile.Gms2Extended);
        Assert.That((m.Kind, m.Result), Is.EqualTo((RoomDungeonKind.ClosingPhoto, (byte) 1)));
        Assert.That(m.Closing, Is.EqualTo(new[] { new ClosingPhotoEntry(0x2C1818C6CC540877L, 2, 8, 5_000_000_123L) }));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test] public void TheStockClosingPhotoValueStaysAnI32() {
        var m = RoomDungeonReply.Read(new ByteReader(ClosingPhoto(false, -7)), ProtocolProfile.Gms2);
        Assert.That(m.Closing, Is.EqualTo(new[] { new ClosingPhotoEntry(0x2C1818C6CC540877L, 2, 8, -7) }));
        Assert.Catch(() => RoomDungeonReply.Read(new ByteReader(ClosingPhoto(true, 5)), ProtocolProfile.Gms2), "the stock reader refuses the wide form");
        Assert.Catch(() => RoomDungeonReply.Read(new ByteReader(ClosingPhoto(false, 5)), ProtocolProfile.Gms2Extended), "the wide reader refuses the stock form");
    }

    // ---- Emote (0x1F) list and learn

    static byte[] EmoteListKmsForm() => Bytes(w => {
        w.WriteByte(0); w.WriteInt(2);
        foreach (var (id, exp) in new[] { (90200011, 0L), (90200034, 1_700_000_000L) }) {
            w.WriteInt(id); w.WriteInt(1); w.WriteByte(1); w.WriteLong(exp); w.WriteLong(0x1234); w.WriteByte(1);
        }
    });

    static byte[] EmoteListStock() => Bytes(w => {
        w.WriteByte(0); w.WriteInt(2);
        foreach (var (id, exp) in new[] { (90200011, 0L), (90200034, 1_700_000_000L) }) { w.WriteInt(id); w.WriteInt(1); w.WriteLong(exp); }
    });

    static readonly EmoteEntry[] TwoEmotes = { new(90200011, 1, false, 0, 0, false), new(90200034, 1, false, 1_700_000_000L, 0, false) };

    [Test] public void TheExtendedEmoteListTakesTheKmsEntryForm() {
        var r = new ByteReader(EmoteListKmsForm());
        var m = (EmoteMessage.List) EmoteMessage.Read(r, ProtocolProfile.Gms2Extended);
        Assert.That(m.Entries, Is.EqualTo(TwoEmotes), "id, level and expiry kept; permanent, sort and favorite dropped as the extended client does");
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test] public void TheStockEmoteListReadsTheSameOnBothGms2Profiles() {
        foreach (var p in new[] { ProtocolProfile.Gms2, ProtocolProfile.Gms2Extended }) {
            var r = new ByteReader(EmoteListStock());
            Assert.That(((EmoteMessage.List) EmoteMessage.Read(r, p)).Entries, Is.EqualTo(TwoEmotes), p.Name);
            Assert.That(r.Available, Is.EqualTo(0));
        }
        var empty = new ByteReader(Bytes(w => { w.WriteByte(0); w.WriteInt(0); }));
        Assert.That(((EmoteMessage.List) EmoteMessage.Read(empty, ProtocolProfile.Gms2Extended)).Entries, Is.Empty);
    }

    [Test] public void TheExtendedEmoteLearnDropsTheTrailingSort() {
        byte[] wide = Bytes(w => { w.WriteByte(1); w.WriteInt(90200034); w.WriteInt(1); w.WriteLong(1_700_000_000L); w.WriteLong(0x1234); });
        byte[] stock = Bytes(w => { w.WriteByte(1); w.WriteInt(90200034); w.WriteInt(1); w.WriteLong(1_700_000_000L); });
        var r = new ByteReader(wide);
        Assert.That(((EmoteMessage.Learn) EmoteMessage.Read(r, ProtocolProfile.Gms2Extended)).Entry, Is.EqualTo(TwoEmotes[1]));
        Assert.That(r.Available, Is.EqualTo(0));
        foreach (var p in new[] { ProtocolProfile.Gms2, ProtocolProfile.Gms2Extended }) {
            var s = new ByteReader(stock);
            Assert.That(((EmoteMessage.Learn) EmoteMessage.Read(s, p)).Entry, Is.EqualTo(TwoEmotes[1]), p.Name);
            Assert.That(s.Available, Is.EqualTo(0));
        }
        var st = new ByteReader(wide);
        EmoteMessage.Read(st, ProtocolProfile.Gms2);
        Assert.That(st.Available, Is.EqualTo(8), "the stock profile leaves the wide form's tail unread, as before");
    }

    // ---- 0xE000-0xE00E

    static byte[] Refund(int skill, int count, int floor) => Bytes(w => { w.WriteInt(skill); w.WriteInt(count); w.WriteInt(floor); });

    [Test] public void TheRechargeRefundBodyIsTwelveBytesOrIgnored() {
        Assert.That(RechargeRefund.TryRead(Refund(10200001, 1, 0), out var r), Is.True);
        Assert.That(r, Is.EqualTo(new RechargeRefund(10200001, 1, 0)));
        Assert.That(RechargeRefund.TryRead(Refund(0, 1, 0), out _), Is.False, "skill 0");
        Assert.That(RechargeRefund.TryRead(Refund(1, -1, 0), out _), Is.False, "negative count");
        Assert.That(RechargeRefund.TryRead(Refund(1, 1, -1), out _), Is.False, "negative floor");
        Assert.That(RechargeRefund.TryRead(Refund(1, 1, 0).AsSpan(0, 11), out _), Is.False, "short");
        Assert.That(RechargeRefund.TryRead(Refund(1, 1, 0).Concat(new byte[1]).ToArray(), out _), Is.False, "long");
        Assert.That(RechargeRefund.TryRead(ReadOnlySpan<byte>.Empty, out _), Is.False);
    }

    // KMS 0x139 (scenestategame.cpp:8959-8963): skill, floor, count - not the order of 0xE009
    [Test] public void TheChargesGivenBackReadTheFloorBeforeTheCount() {
        Assert.That(RechargeRefund.TryReadRechargeUses(Refund(10600181, 0, 2), out var r), Is.True);
        Assert.That(r, Is.EqualTo(new RechargeRefund(10600181, Count: 2, Floor: 0)));
        Assert.That(r.UsedAfter(3), Is.EqualTo(1));
        Assert.That(RechargeRefund.TryReadRechargeUses(Refund(10600181, 1, 5), out r) ? r.UsedAfter(3) : -1, Is.EqualTo(1), "not below the floor");
        Assert.That(RechargeRefund.TryReadRechargeUses(Refund(1, 0, 2).Concat(new byte[3]).ToArray(), out _), Is.True, "bytes past the fields are left");
        Assert.That(RechargeRefund.TryReadRechargeUses(Refund(1, 0, 2).AsSpan(0, 11), out _), Is.False, "short");
        Assert.That(RechargeRefund.TryReadRechargeUses(ReadOnlySpan<byte>.Empty, out _), Is.False, "empty");
        Assert.That(RechargeRefund.TryReadRechargeUses(Refund(0, 0, 2), out _), Is.False, "skill 0");
        Assert.That(RechargeRefund.TryReadRechargeUses(Refund(1, -1, 2), out _), Is.False, "negative floor");
        Assert.That(RechargeRefund.TryReadRechargeUses(Refund(1, 0, -1), out _), Is.False, "negative count");
    }

    [Test] public void TheRefundDropsTheUsedCountNotBelowItsFloor() {
        Assert.That(new RechargeRefund(1, 1, 0).UsedAfter(3), Is.EqualTo(2));
        Assert.That(new RechargeRefund(1, 5, 0).UsedAfter(3), Is.EqualTo(0));
        Assert.That(new RechargeRefund(1, 5, 1).UsedAfter(3), Is.EqualTo(1));
        Assert.That(new RechargeRefund(1, 0, 2).UsedAfter(1), Is.EqualTo(2), "the floor raises a lower count, as the extended client does");
        Assert.That(new RechargeRefund(1, 2, 0).UsedAfter(0), Is.EqualTo(0));
    }

    [Test] public void TheExtensionOpcodesHaveNoProfileNameAndTheTrackerSkipsThem() {
        var tracker = new FieldTracker { Profile = ProtocolProfile.Gms2Extended };
        for (int op = DialectExtension.First; op <= DialectExtension.Last; op++) {
            ushort o = (ushort) op;
            Assert.That(DialectExtension.IsExtension(o), Is.True);
            foreach (var p in new[] { ProtocolProfile.Gms2, ProtocolProfile.Gms2Extended, ProtocolProfile.Kms2525 })
                Assert.That(p.TryInbound(o, out _), Is.False, $"{p.Name} 0x{o:X4}");
            foreach (var body in new[] { Array.Empty<byte>(), new byte[] { 1 }, Refund(10200001, 1, 0), new byte[64] })
                Assert.DoesNotThrow(() => tracker.Inbound(new RawPacket(o, body)), $"0x{o:X4}");
        }
        Assert.That((DialectExtension.IsExtension(0xDFFF), DialectExtension.IsExtension(0xE00F)), Is.EqualTo((false, false)));
        Assert.That(tracker.Events.Count, Is.EqualTo(0));
    }
    /// <summary>KeyTable and SkillBookTree mode 0x50 (the extended server's PvP hotbar and PvP skill page, which only its own client
    /// add-on reads; the stock client's switch has no such case) change nothing: the key table keeps its bindings and pages,
    /// the skill book packet carries no tabs, so the normal hotbar and skill book read as before.</summary>
    [Test]
    public void PvpPageModes0x50LeaveTheKeyTableAndSkillBookAsTheyWere() {
        var keys = new[] { new KeyBinding(16, 1, 500001, 0, 0) };
        var pages = new[] { (IReadOnlyList<(int, QuickSlotEntry)>) new[] { (0, new QuickSlotEntry(10200001, 0, 0)) } };
        var t = new ServerKeyTable();
        t.Apply(new ByteReader(ServerKeyTable.Write(0, false, keys, 0, pages)));
        var w = new ByteWriter(); w.WriteByte(0x50); w.WriteShort(1); w.WriteInt(3); w.WriteInt(10200001);
        Assert.That(t.Apply(new ByteReader(w.ToArray())), Is.EqualTo(0x50));
        Assert.That(t.Bindings, Is.EqualTo(keys));
        Assert.That(t.PageCount, Is.EqualTo(1));
        Assert.That(t.CurrentPage, Is.EqualTo(0));
        var b = SkillBookTreePacket.Read(new ByteReader(w.ToArray()));
        Assert.That(b.Mode, Is.EqualTo(0x50));
        Assert.That(b.Tabs, Is.Empty);
    }
}
