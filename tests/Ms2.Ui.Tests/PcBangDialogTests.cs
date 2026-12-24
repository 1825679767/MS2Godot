using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIPcBangDialog (uipcbangdialog, 0x4ecf, uipcbangdialog.cpp), PcBangBonus packet (KMS 0xA5/0x67, GMS2 0xA7/0x68),
/// and UIUpperHudDialog's PC bang button/badge.
/// </summary>
[DataFixture]
public class PcBangDialogTests
{
    // Runtime failing-before proof: compiles on old code (TryInbound returns false on old code).
    [Test]
    public void PcBangBonusOpcodesResolveOnBothProfiles()
    {
        Assert.That(ProtocolProfile.Kms2525.TryInbound(0xA5, out var kmsIn), Is.True);
        Assert.That(kmsIn.ToString(), Is.EqualTo("PcBangBonus"));
        Assert.That(ProtocolProfile.Gms2.TryInbound(0xA7, out var gmsIn), Is.True);
        Assert.That(gmsIn.ToString(), Is.EqualTo("PcBangBonus"));
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.PcBangBonus), Is.EqualTo((ushort)0x67));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.PcBangBonus), Is.EqualTo((ushort)0x68));
    }

    /// <summary>The global client reads the received boxes as an int count (its 0x140a46260), the Korean one as a byte of bits.</summary>
    [TestCase(0, 0)]
    [TestCase(1, 0x01)]
    [TestCase(3, 0x07)]
    public void TheGlobalPacketCountsTheReceivedBoxes(int count, int bits)
    {
        var w = new ByteWriter();
        w.WriteByte(0);
        w.WriteByte(1);
        w.WriteInt(1000);
        w.WriteInt(120_000);
        w.WriteInt(count);
        w.WriteInt(100000006);
        w.WriteInt(1);
        WriteBonus(w, 20000001, 1, 5, 0, 60_000, 0);
        w.WriteInt(1);
        WriteGift(w, 20000003, 1, 1, 77);
        w.WriteBool(true);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        var info = PcBangBonus.Read(r, ProtocolProfile.Gms2);
        Assert.That((info.ReceivedBits, info.BuffId, info.PlayBonuses.Count, r.Available), Is.EqualTo(((byte)bits, 100000006, 1, 0)));
    }

    [Test]
    public void PcBangBonusReadsAllModesAndWritesAllRequests()
    {
        var w = new ByteWriter();
        w.WriteByte(0); // Info
        w.WriteByte(1); // grade
        w.WriteInt(1000); // startTick
        w.WriteInt(120_000); // playTimeMs
        w.WriteByte(0x01); // receivedBits (row 0 claimed)
        w.WriteInt(100000006); // buffId
        w.WriteInt(2); // 2 play bonuses
        WriteBonus(w, 20000001, 1, 5, 0, 60_000, 0);
        WriteBonus(w, 20000002, 2, 1, 0, 300_000, 0);
        w.WriteInt(1); // 1 gift
        WriteGift(w, 20000003, 1, 1, 77);
        w.WriteBool(true); // show

        var info = PcBangBonus.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()), ProtocolProfile.Kms2525);
        Assert.That(info.Kind, Is.EqualTo(PcBangBonusKind.Info));
        Assert.That(info.Grade, Is.EqualTo((byte)1));
        Assert.That(info.BuffId, Is.EqualTo(100000006));
        Assert.That(info.PlayBonuses.Count, Is.EqualTo(2));
        Assert.That(info.PlayBonuses[0].Minutes, Is.EqualTo(1));
        Assert.That(info.Gifts.Count, Is.EqualTo(1));
        Assert.That(info.Gifts[0].GiftId, Is.EqualTo(77));
        Assert.That(info.Show, Is.True);

        var played = PcBangBonus.Read(new ByteReader(new byte[] { 1, 1, 0x03 }), ProtocolProfile.Kms2525);
        Assert.That(played.Kind, Is.EqualTo(PcBangBonusKind.Played));
        Assert.That(played.PlayedIndex, Is.EqualTo((byte)1));
        Assert.That(played.ReceivedBits, Is.EqualTo((byte)0x03));

        var reward = PcBangBonus.Read(new ByteReader(new byte[] { 2, 77, 0, 0, 0 }), ProtocolProfile.Kms2525);
        Assert.That(reward.Kind, Is.EqualTo(PcBangBonusKind.Reward));
        Assert.That(reward.RewardGiftId, Is.EqualTo(77));

        var status = PcBangBonus.Read(new ByteReader(new byte[] { 3, 1, 0, 0, 0, 0, 0x60, 0xEA, 0, 0, 0x01 }), ProtocolProfile.Kms2525);
        Assert.That(status.Kind, Is.EqualTo(PcBangBonusKind.Status));
        Assert.That(status.PlayTimeMs, Is.EqualTo(60_000));

        var notice = PcBangBonus.Read(new ByteReader(new byte[] { 5, 4 }), ProtocolProfile.Kms2525);
        Assert.That(notice.Kind, Is.EqualTo(PcBangBonusKind.Notice));
        Assert.That(notice.NoticeCode, Is.EqualTo((byte)4));

        static byte[] OutBytes(IOutPacket p)
        {
            var bw = new ByteWriter();
            p.Write(bw);
            return bw.Buffer.AsSpan(0, bw.Length).ToArray();
        }
        Assert.That(OutBytes(PcBangBonusRequest.Request(true)), Is.EqualTo(new byte[] { 0, 1 }));
        Assert.That(OutBytes(PcBangBonusRequest.ClaimPlayBonus(2)), Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(OutBytes(PcBangBonusRequest.ReceiveGift(77)), Is.EqualTo(new byte[] { 2, 77, 0, 0, 0 }));
        Assert.That(OutBytes(PcBangBonusRequest.Load()), Is.EqualTo(new byte[] { 3 }));
    }

    [Test, GameData]
    public void PcBangDialogOpensPopulatesRowsClaimsAndReceivesGifts()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var state = new PcBangState();
        var sent = new List<IOutPacket>();
        var sounds = new List<string>();
        var rewardBoxes = new List<int>();
        var asked = new List<(int, int)>();
        bool openFired = false;
        state.OpenRequested += () => openFired = true;

        int anyItemId = tables.Vip.BenefitItems[0].ItemId;
        var info = new PcBangBonus(
            PcBangBonusKind.Info, 0, 1, 1000, 120_000, 0x00, 0,
            new[]
            {
                new PcBangPlayBonus(anyItemId, 1, 1, 0, 60_000, 0),
                new PcBangPlayBonus(anyItemId, 1, 2, 0, 300_000, 0),
            },
            new[] { new PcBangGiftItem(anyItemId, 1, 1, 42) },
            Show: true, PlayedIndex: 0, RewardGiftId: 0, NoticeCode: 0);

        // With feature off, Info resets and ignores (uipcbangdialog.cpp:287).
        state.Apply(info, featurePcBangEnabled: false, serverTick: 1000);
        Assert.That(state.PcBangGrade, Is.EqualTo(-1));
        Assert.That(openFired, Is.False);

        // With feature on, Info populates state and requests dialog open.
        state.Apply(info, featurePcBangEnabled: true, serverTick: 1000);
        Assert.That(state.PcBangGrade, Is.EqualTo(1));
        Assert.That(state.ReceivableCount, Is.EqualTo(1));
        Assert.That(openFired, Is.True);

        var c = new PcBangDialogController(state)
        {
            Send = p => sent.Add(p),
            ServerTick = () => 1000,
            PlaySound = s => sounds.Add(s),
            ItemUsableState = (d, rank) => { asked.Add((d.Id, rank)); return 3; },
            ShowRewardBox = g => rewardBoxes.Add(g.GiftId),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { PcBangBonusRequest.Load() }));
            Assert.That(asked, Is.Not.Empty.And.All.EqualTo((anyItemId, 1)), "the gift row's lock state (uipcbangdialog.cpp:561)");

            Assert.That(c.OnCallback("onClickReceive", new object[] { 42 }), Is.True);
            Assert.That(sent[^1], Is.EqualTo(PcBangBonusRequest.ReceiveGift(42)));

            state.Apply(new PcBangBonus(PcBangBonusKind.Played, 1, 0, 0, 0, 0x01, 0,
                Array.Empty<PcBangPlayBonus>(), Array.Empty<PcBangGiftItem>(), false, 0, 0, 0), true, 1000);
            Assert.That(state.ReceivableCount, Is.EqualTo(0));
            Assert.That(sounds, Does.Contain("system_pcbang_gift0"));

            state.Apply(new PcBangBonus(PcBangBonusKind.Reward, 2, 0, 0, 0, 0, 0,
                Array.Empty<PcBangPlayBonus>(), Array.Empty<PcBangGiftItem>(), false, 0, 42, 0), true, 1000);
            Assert.That(rewardBoxes, Is.EqualTo(new[] { 42 }));
            Assert.That(sounds, Does.Contain(PcBangDialogController.BuySound));

            Assert.That(c.GetTooltip(new object[] { "giftItem", 42 }), Is.Not.Null);
            Assert.That(c.GetTooltip(new object[] { "playGift", 0 }), Is.Not.Null);

            // uipcbangdialog.cpp:203-218: only the gift stands beside the worn item
            c.WornFor = i => Ms2.Ui.Items.Item.Create(i.Data, 1);
            Assert.That(c.GetTooltip(new object[] { "giftItem", 42 })["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
            Assert.That(c.GetTooltip(new object[] { "playGift", 0 })["tooltip"], Is.EqualTo("export_common_tooltip_kindsItem"));
        }
        finally
        {
            host.Unload();
        }
    }

    [Test]
    public void PcBangReceivableTimerUpdatesWhileDialogIsClosed()
    {
        var state = new PcBangState();
        uint tick = 1000;
        var info = new PcBangBonus(
            PcBangBonusKind.Info, 0, 1, 1000, 0, 0x00, 0,
            new[]
            {
                new PcBangPlayBonus(20000001, 1, 1, 0, 60_000, 0),
                new PcBangPlayBonus(20000002, 1, 1, 0, 120_000, 0),
            },
            Array.Empty<PcBangGiftItem>(),
            Show: false, PlayedIndex: 0, RewardGiftId: 0, NoticeCode: 0);
        state.Apply(info, featurePcBangEnabled: true, serverTick: tick);
        Assert.That(state.ReceivableCount, Is.EqualTo(0));

        // Dialog is not loaded (closed), yet 10s receivable timer still updates ReceivableCount.
        var c = new PcBangDialogController(state) { ServerTick = () => tick };
        tick = 70_000; // 69s elapsed -> row 0 (60s) reached
        c.Tick(10_000);
        Assert.That(state.ReceivableCount, Is.EqualTo(1));
        tick = 130_000; // 129s elapsed -> row 1 (120s) reached
        c.Tick(20_000);
        Assert.That(state.ReceivableCount, Is.EqualTo(2));
    }

    static void WriteBonus(ByteWriter w, int itemId, short rank, int count, int giftId, int reqMs, int extra)
    {
        WriteItem(w, itemId, rank, count);
        w.WriteInt(giftId);
        w.WriteInt(reqMs);
        w.WriteInt(extra);
    }

    static void WriteGift(ByteWriter w, int itemId, short rank, int count, int giftId)
    {
        WriteItem(w, itemId, rank, count);
        w.WriteInt(giftId);
    }

    static void WriteItem(ByteWriter w, int itemId, short rank, int count)
    {
        w.WriteInt(itemId);
        w.WriteShort(rank);
        w.WriteInt(count);
        w.WriteBool(false); w.WriteBool(false); w.WriteBool(false); w.WriteBool(false);
    }

    /// <summary>The global client claims the reached play bonuses itself, one tier after the other (@0x140a488f0).</summary>
    [Test]
    public void TheNextClaimIsTheFirstReachedBonusNotReceived()
    {
        PcBangState With(byte grade, byte received)
        {
            var state = new PcBangState();
            state.Apply(new PcBangBonus(PcBangBonusKind.Info, 0, grade, 1000, 0, received, 0,
                new[] { new PcBangPlayBonus(20000001, 1, 1, 0, 60_000, 0), new PcBangPlayBonus(20000002, 1, 1, 0, 120_000, 0) },
                Array.Empty<PcBangGiftItem>(), Show: false, PlayedIndex: 0, RewardGiftId: 0, NoticeCode: 0), true, 1000);
            return state;
        }
        Assert.That(new PcBangState().NextClaim(500_000), Is.EqualTo(-1), "no information yet");
        Assert.That(With(0, 0).NextClaim(500_000), Is.EqualTo(-1), "no PC bang");
        Assert.That(With(1, 0).NextClaim(60_999), Is.EqualTo(-1), "not reached");
        Assert.That(With(1, 0).NextClaim(61_000), Is.EqualTo(0));
        Assert.That(With(1, 1).NextClaim(61_000), Is.EqualTo(-1), "the second is not reached");
        Assert.That(With(1, 1).NextClaim(121_000), Is.EqualTo(1));
        Assert.That(With(1, 3).NextClaim(500_000), Is.EqualTo(-1), "all received");
    }
}
