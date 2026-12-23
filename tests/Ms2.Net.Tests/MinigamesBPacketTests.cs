using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class MinigamesBPacketTests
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

    [Test]
    public void OpcodesMatchTheClientAndUpstreamTables()
    {
        Assert.That(((ushort)Inbound.PlayArcade, (ushort)Inbound.CardReverseGame, (ushort)Inbound.Mapleopoly, (ushort)Inbound.SpectateMushtopia, (ushort)Inbound.BonusGame),
            Is.EqualTo(((ushort)0xD8, (ushort)0xDA, (ushort)0xE5, (ushort)0x11A, (ushort)0x7C)));
        Assert.That(((ushort)Outbound.PlayArcade, (ushort)Outbound.CardReverseGame, (ushort)Outbound.Mapleopoly, (ushort)Outbound.SpectateMushtopia, (ushort)Outbound.BonusGame, (ushort)Outbound.Ugd),
            Is.EqualTo(((ushort)0x84, (ushort)0x86, (ushort)0x8D, (ushort)0xAB, (ushort)0x43, (ushort)0xAE)));
        var g = ProtocolProfile.Gms2;
        Assert.That(((ushort)g.Number(Inbound.PlayArcade), (ushort)g.Number(Inbound.CardReverseGame), (ushort)g.Number(Inbound.Mapleopoly), (ushort)g.Number(Inbound.SpectateMushtopia), (ushort)g.Number(Inbound.BonusGame)),
            Is.EqualTo(((ushort)0xDA, (ushort)0xDC, (ushort)0xE7, (ushort)0x11C, (ushort)0x7E)));
        Assert.That(((ushort)g.Number(Outbound.PlayArcade), (ushort)g.Number(Outbound.CardReverseGame), (ushort)g.Number(Outbound.Mapleopoly), (ushort)g.Number(Outbound.SpectateMushtopia), (ushort)g.Number(Outbound.BonusGame), (ushort)g.Number(Outbound.Ugd)),
            Is.EqualTo(((ushort)0x85, (ushort)0x87, (ushort)0x8E, (ushort)0xAD, (ushort)0x44, (ushort)0xB0)));
    }

    [Test]
    public void PlayArcadeReadsEveryModeToTheEnd()
    {
        var r = Reader(w => { w.WriteByte(0); w.WriteInt(3); });
        Assert.That(PlayArcadeMessage.Read(r).Type, Is.EqualTo(3)); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(1); w.WriteInt(1234); });
        Assert.That(PlayArcadeMessage.Read(r).Score, Is.EqualTo(1234)); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(5); w.WriteInt(1); w.WriteInt(7); w.WriteInt(9); });
        var life = PlayArcadeMessage.Read(r);
        Assert.That((life.Init, life.Life, life.MaxLife), Is.EqualTo((1, 7, 9))); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(6); w.WriteInt(4); w.WriteInt(9); });
        life = PlayArcadeMessage.Read(r);
        Assert.That((life.Life, life.MaxLife), Is.EqualTo((4, 9))); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(8); w.WriteByte(0); w.WriteInt(5); });
        Assert.That(PlayArcadeMessage.Read(r).Count, Is.EqualTo(5)); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(8); w.WriteByte(1); });
        Assert.That(PlayArcadeMessage.Read(r).Flag, Is.EqualTo(1)); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(9); w.WriteInt(2); w.WriteInt(2); w.WriteInt(1); w.WriteInt(100); w.WriteInt(3); w.WriteInt(250); });
        var rank = PlayArcadeMessage.Read(r);
        Assert.That(rank.Region, Is.EqualTo(2));
        Assert.That(rank.Scores, Is.EqualTo(new[] { new ArcadeScore(1, 100), new ArcadeScore(3, 250) })); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(12); w.WriteByte(2); });
        Assert.That(PlayArcadeMessage.Read(r).Align, Is.EqualTo(2)); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(14); w.WriteBool(true); });
        Assert.That(PlayArcadeMessage.Read(r).On, Is.True); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => w.WriteByte(13));
        Assert.That(PlayArcadeMessage.Read(r).Mode, Is.EqualTo(13)); Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void PlayArcadeResultReadsFiveValuesAndItsItems()
    {
        var r = Reader(w =>
        {
            w.WriteByte(2);
            for (int i = 1; i <= 5; i++) w.WriteInt(i * 10);
            w.WriteByte(2);
            w.WriteInt(20300001); w.WriteShort(3); w.WriteInt(4); w.WriteBool(true); w.WriteBool(false); w.WriteBool(false); w.WriteBool(true);
            w.WriteInt(20300002); w.WriteShort(1); w.WriteInt(1); w.WriteBool(false); w.WriteBool(false); w.WriteBool(false); w.WriteBool(false);
        });
        var m = PlayArcadeMessage.Read(r);
        Assert.That((m.Result.Value0, m.Result.Value4), Is.EqualTo((10, 50)));
        Assert.That(m.Result.Items, Has.Count.EqualTo(2));
        Assert.That(m.Result.Items[0], Is.EqualTo(new GuildStorageItem(20300001, 3, 4, true, false, false, true)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    /// <summary>Mode 7, UIMicroGameCoupleDance::OnCoupleEvent (@0x140e647c0): bool show, then the countdown only when shown.</summary>
    [Test]
    public void PlayArcadeButtonsReadTheCountdownOnlyWhenShown()
    {
        var r = Reader(w => { w.WriteByte(7); w.WriteBool(true); w.WriteInt(7); });
        var m = PlayArcadeMessage.Read(r);
        Assert.That((m.Mode, m.On, m.Time), Is.EqualTo((PlayArcadeMessage.Buttons, true, 7)));
        Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(7); w.WriteBool(false); });
        m = PlayArcadeMessage.Read(r);
        Assert.That((m.On, m.Time), Is.EqualTo((false, 0)));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void PlayArcadeRequestsWriteTheClientsBytes()
    {
        Assert.That(BytesOf(new PlayArcadeDanceRequest(3)), Is.EqualTo(new byte[] { 0xb, 3, 0, 0, 0 }), "SendPlayArcade @0x140e64a90");
        Assert.That(BytesOf(new PlayArcadeEnterRequest(5)), Is.EqualTo(new byte[] { 10, 5, 0, 0, 0 }));
        Assert.That(BytesOf(new PlayArcadeRegionRequest()), Is.EqualTo(new byte[] { 9, 0, 0, 0 }));
        Assert.That(new PlayArcadeEnterRequest(1).Op, Is.EqualTo(Outbound.PlayArcade));
    }

    [Test]
    public void MapleopolyReadsEveryKindToTheEnd()
    {
        var r = Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(5); w.WriteInt(2); w.WriteInt(30000001); w.WriteInt(1); w.WriteInt(2);
            w.WriteShort(0); w.WriteInt(0); w.WriteInt(0);
            w.WriteShort(10); w.WriteInt(20000001); w.WriteInt(3);
        });
        var load = MapleopolyMessage.Read(r);
        Assert.That((load.Position, load.FreeDice, load.ConsumeItemId, load.ConsumeItemCount), Is.EqualTo((5, 2, 30000001, 1)));
        Assert.That(load.Cells, Is.EqualTo(new[] { new MapleopolyCell(0, 0, 0), new MapleopolyCell(10, 20000001, 3) }));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Reader(w => { w.WriteByte(2); w.WriteByte(1); w.WriteInt(9); w.WriteInt(3); w.WriteInt(4); w.WriteInt(1); });
        var roll = MapleopolyMessage.Read(r);
        Assert.That((roll.Action, roll.Position, roll.Dice1, roll.Dice2, roll.FreeDice), Is.EqualTo((1, 9, 3, 4, 1)));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Reader(w => { w.WriteByte(4); w.WriteShort(9); w.WriteInt(12); w.WriteInt(0); w.WriteInt(7); w.WriteInt(8); });
        var res = MapleopolyMessage.Read(r);
        Assert.That((res.Action, res.Position, res.FreeDice, res.Arg, res.Arg2), Is.EqualTo((9, 12, 0, 7, 8)));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Reader(w => { w.WriteByte(6); w.WriteByte(4); });
        Assert.That(MapleopolyMessage.Read(r).Result, Is.EqualTo(4));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    /// <summary>GMS2 (@0x140836760, @0x14083603d): a cell and a result carry their reward apart from the kind, with its rarity; the
    /// result has its arg before the position.</summary>
    [Test]
    public void MapleopolyReadsTheGms2Rewards()
    {
        var r = Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(5); w.WriteInt(2); w.WriteInt(30000001); w.WriteInt(1); w.WriteInt(3);
            w.WriteShort(0); w.WriteInt(0); w.WriteInt(20000001); w.WriteByte(3); w.WriteInt(7);
            w.WriteShort(3); w.WriteInt(5); w.WriteInt(0); w.WriteByte(0); w.WriteInt(0);
            w.WriteShort(9); w.WriteInt(0); w.WriteInt(20000028); w.WriteByte(4); w.WriteInt(1);
        });
        var load = MapleopolyMessage.Read(r, ProtocolProfile.Gms2);
        Assert.That(load.Cells, Is.EqualTo(new[] { new MapleopolyCell(0, 0, 7, 20000001, 3), new MapleopolyCell(3, 5, 0), new MapleopolyCell(9, 0, 1, 20000028, 4) }));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Reader(w => { w.WriteByte(4); w.WriteShort(3); w.WriteInt(5); w.WriteInt(12); w.WriteInt(1); w.WriteInt(20000001); w.WriteByte(3); w.WriteInt(7); });
        var res = MapleopolyMessage.Read(r, ProtocolProfile.Gms2);
        Assert.That((res.Action, res.Position, res.FreeDice, res.Arg, res.ItemId, res.Rarity, res.ItemCount), Is.EqualTo((3, 12, 1, 5, 20000001, (byte)3, 7)));
        Assert.That(r.Available, Is.EqualTo(0));

        r = Reader(w => { w.WriteByte(2); w.WriteByte(1); w.WriteInt(9); w.WriteInt(3); w.WriteInt(4); w.WriteInt(1); });
        Assert.That(MapleopolyMessage.Read(r, ProtocolProfile.Gms2).Position, Is.EqualTo(9));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    /// <summary>A server on GMS2 data that writes the KMS layout: both of its messages are read to their end, no field shifted.</summary>
    [TestCase(1)]
    [TestCase(28)]
    public void MapleopolyReadsTheShortLayoutUnderGms2(int count)
    {
        var r = Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(5); w.WriteInt(2); w.WriteInt(30000001); w.WriteInt(1); w.WriteInt(count);
            for (int i = 0; i < count; i++) { w.WriteShort(10); w.WriteInt(20000001 + i); w.WriteInt(3); }
        });
        var load = MapleopolyMessage.Read(r, ProtocolProfile.Gms2);
        Assert.That((load.Position, load.FreeDice, load.ConsumeItemId, load.ConsumeItemCount), Is.EqualTo((5, 2, 30000001, 1)));
        Assert.That(load.Cells, Is.EqualTo(Enumerable.Range(0, count).Select(i => new MapleopolyCell(10, 20000001 + i, 3))));
        Assert.That(r.Available, Is.EqualTo(0));

        foreach (var (action, item) in new[] { (10, 20000001), (9, 20000001), (3, 0) })
        {
            r = Reader(w => { w.WriteByte(4); w.WriteShort((short)action); w.WriteInt(12); w.WriteInt(1); w.WriteInt(20000001); w.WriteInt(8); });
            var res = MapleopolyMessage.Read(r, ProtocolProfile.Gms2);
            Assert.That((res.Action, res.Position, res.FreeDice, res.Arg, res.Arg2, res.ItemId), Is.EqualTo((action, 12, 1, 20000001, 8, item)));
            Assert.That(r.Available, Is.EqualTo(0));
        }
    }

    /// <summary>A GMS2 board without cells is read the same in both layouts.</summary>
    [Test]
    public void MapleopolyReadsAnEmptyBoard()
    {
        foreach (var profile in new[] { ProtocolProfile.Kms2525, ProtocolProfile.Gms2 })
        {
            var r = Reader(w => { w.WriteByte(0); w.WriteInt(5); w.WriteInt(2); w.WriteInt(30000001); w.WriteInt(1); w.WriteInt(0); });
            Assert.That(MapleopolyMessage.Read(r, profile).Cells, Is.Empty);
            Assert.That(r.Available, Is.EqualTo(0));
        }
    }

    [Test]
    public void MapleopolyRequestsWriteTheClientsBytes()
    {
        Assert.That(BytesOf(new MapleopolyRequest(MapleopolyRequest.LoadCommand)), Is.EqualTo(new byte[] { 0 }));
        Assert.That(BytesOf(new MapleopolyRequest(MapleopolyRequest.RollCommand)), Is.EqualTo(new byte[] { 1 }));
        Assert.That(BytesOf(new MapleopolyRequest(MapleopolyRequest.ShownCommand)), Is.EqualTo(new byte[] { 3 }));
        Assert.That(BytesOf(new MapleopolyRequest(MapleopolyRequest.DebugRollCommand, 2, 6)), Is.EqualTo(new byte[] { 5, 2, 0, 0, 0, 6, 0, 0, 0 }));
    }

    [Test]
    public void CardReverseReadsEveryModeToTheEnd()
    {
        var r = Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(1); w.WriteInt(2); w.WriteInt(2);
            w.WriteInt(20000001); w.WriteByte(3); w.WriteInt(5);
            w.WriteInt(20000002); w.WriteByte(1); w.WriteInt(1);
        });
        var deck = CardReverseMessage.Read(r);
        Assert.That((deck.Value1, deck.Value2), Is.EqualTo((1, 2)));
        Assert.That(deck.Cards, Is.EqualTo(new[] { new CardReverseCard(20000001, 3, 5), new CardReverseCard(20000002, 1, 1) }));
        Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => w.WriteByte(1));
        Assert.That(CardReverseMessage.Read(r).Mode, Is.EqualTo(1)); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(2); w.WriteInt(4); });
        Assert.That(CardReverseMessage.Read(r).Index, Is.EqualTo(4)); Assert.That(r.Available, Is.EqualTo(0));
        r = Reader(w => { w.WriteByte(3); w.WriteByte(0); });
        Assert.That(CardReverseMessage.Read(r).Result, Is.EqualTo(0)); Assert.That(r.Available, Is.EqualTo(0));
        Assert.That(BytesOf(new CardReverseRequest(CardReverseRequest.CardClick)), Is.EqualTo(new byte[] { 2 }));
        Assert.That(BytesOf(new CardReverseRequest(CardReverseRequest.Load)), Is.EqualTo(new byte[] { 0 }));
    }

    [Test]
    public void SpectateMushtopiaReadsAndWritesTheClientsBytes()
    {
        var r = Reader(w => { w.WriteByte(1); w.WriteLong(0x0102030405060708L); });
        Assert.That(SpectateMushtopiaMessage.Read(r), Is.EqualTo(new SpectateMushtopiaMessage(1, 0x0102030405060708L)));
        Assert.That(r.Available, Is.EqualTo(0));
        Assert.That(BytesOf(new SpectateMushtopiaRequest(7)), Is.EqualTo(new byte[] { 2, 7, 0, 0, 0, 0, 0, 0, 0 }));
    }

    [Test]
    public void BonusGameUgdAndPvpControlWriteTheClientsBytes()
    {
        Assert.That(BytesOf(new BonusGameRequest(BonusGameRequest.LoadCommand, 77)), Is.EqualTo(new byte[] { 0, 77, 0, 0, 0 }));
        Assert.That(BytesOf(new BonusGameRequest(BonusGameRequest.SpinCommand)), Is.EqualTo(new byte[] { 2 }));
        Assert.That(BytesOf(new UgdScriptRequest("ab")), Is.EqualTo(new byte[] { 0x1e, 0, 2, 0, (byte)'a', (byte)'b' }));
        Assert.That(BytesOf(new HomeActionPvpControlRequest(1, 0, 1, 0, 1, 0)), Is.EqualTo(new byte[] { 0xe, 1, 1, 0, 1, 0, 1, 0 }));
        Assert.That(new HomeActionPvpControlRequest(0, 0, 0, 0, 0, 0).Op, Is.EqualTo(Outbound.HomeAction));
    }

    [Test]
    public void HomeActionKind14ReadsThePvpControlFlags()
    {
        var r = Reader(w => { w.WriteByte(14); w.WriteByte(0); for (byte i = 1; i <= 6; i++) w.WriteByte(i); });
        Assert.That(HomeActionMessage.Read(r), Is.EqualTo(new UgcPvpControl(1, 2, 3, 4, 5, 6)));
        Assert.That(r.Available, Is.EqualTo(0));
        Assert.That(HomeActionMessage.Read(Reader(w => { w.WriteByte(14); w.WriteByte(1); })), Is.EqualTo(new HomeActionOther(14, 1)));
    }

    [Test]
    public void TheSessionsHomeActionReaderKeepsThePvpControlFlags()
    {
        // The session reads HomeAction with HomeActionPacket.Read: kind 14 sub 0 must reach the PvP control panel, not Other.
        var r = Reader(w => { w.WriteByte(14); w.WriteByte(0); for (byte i = 1; i <= 6; i++) w.WriteByte(i); });
        Assert.That(HomeActionPacket.Read(r), Is.EqualTo(new HomeActionPacket.UgcPvp(new UgcPvpControl(1, 2, 3, 4, 5, 6))));
        Assert.That(r.Available, Is.EqualTo(0));
        Assert.That(HomeActionPacket.Read(Reader(w => { w.WriteByte(14); w.WriteByte(3); })), Is.EqualTo(new HomeActionPacket.Other(14, 3)));
    }
}
