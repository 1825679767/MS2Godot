using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The event list of a GameEvent packet (Packet0/Packet1, gameeventmanagercli.cpp:131-170) against the class set of each client.
/// The GMS2 client registers classes the KMS client does not (LuckyChance, LimitedQuantity, the Survival* events and others) and lacks
/// four KMS ones; the old reader knew only the KMS set, so a GMS2 server's list stopped at the first GMS2-only name and the
/// "Go to Event Map", "Reward" and timed attendance events after it were never opened. A body that does not read threw the whole
/// packet away, where the client keeps the events it Added before the decode error.</summary>
public class GameEventClassSetTests
{
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    /// <summary>The three events of the issue's row: EventFieldPopup (id, field), DTReward (id, 4 texts) and AttendGift with play time.</summary>
    static void WidgetEvents(ByteWriter w)
    {
        w.WriteUnicodeString("EventFieldPopup"); w.WriteInt(150017); w.WriteInt(63000060);
        w.WriteUnicodeString("DTReward"); w.WriteInt(12);
        w.WriteUnicodeString("0,3600,0,20000004,2,1,0,0,0"); w.WriteUnicodeString("1,20"); w.WriteUnicodeString("1"); w.WriteUnicodeString("0");
        w.WriteUnicodeString("AttendGift"); w.WriteInt(170042); w.WriteLong(1644447600); w.WriteLong(1647471600);
        w.WriteUnicodeString("Attend"); w.WriteString("desc");
        w.WriteBool(false); w.WriteBool(true); w.WriteInt(1800); w.WriteByte(2); w.WriteInt(55); w.WriteByte(0);
        w.WriteInt(0);
    }

    static void AssertWidgetEvents(GameEventMessage m)
    {
        Assert.That(m.EventFieldPopupEvents, Is.EqualTo(new[] { new EventFieldPopupEvent(150017, 63000060) }));
        Assert.That(m.EventContexts.OfType<DtRewardEvent>().Single().Id, Is.EqualTo(12));
        Assert.That(m.AttendGiftEvents.Single().PopupLimit, Is.EqualTo(1800));
    }

    static ByteWriter Gms2OnlyThenWidgets()
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(10);
        w.WriteUnicodeString("LuckyChance"); w.WriteInt(1);
        w.WriteUnicodeString("IDIP"); w.WriteInt(2); w.WriteInt(5);
        w.WriteUnicodeString("MeratMarketRecommendSwap"); w.WriteInt(3); w.WriteInt(1); w.WriteInt(2); w.WriteInt(3);
        w.WriteUnicodeString("LimitedQuantity"); w.WriteInt(4); w.WriteInt(7); w.WriteInt(8);
        w.WriteInt(2); w.WriteInt(10); w.WriteInt(11); w.WriteInt(12); w.WriteInt(13);
        w.WriteUnicodeString("SurvivalHotTime"); w.WriteInt(5);
        for (int i = 0; i < 3; i++) { w.WriteInt(i); for (int j = 0; j < i; j++) w.WriteInt(100 + j); }
        w.WriteInt(9);
        w.WriteUnicodeString("SurvivalBox"); w.WriteInt(6);
        for (int i = 0; i < 4; i++) { w.WriteInt(1); w.WriteInt(200 + i); }
        w.WriteUnicodeString("survivalkillexp"); w.WriteInt(7); w.WriteInt(50);
        WidgetEvents(w);
        return w;
    }

    [Test] public void AGms2ServersListReadsPastTheGms2OnlyClassesToTheWidgetEvents()
    {
        var m = GameEventMessage.Read(Reader(Gms2OnlyThenWidgets()), gms2: true);
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.Names.Select(n => n.Id), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 150017, 12, 170042 }));
        Assert.That(m.Names[6].Name, Is.EqualTo("survivalkillexp"), "the name is kept as sent");
        AssertWidgetEvents(m);
    }

    [Test] public void TheKmsClientHasNoGms2OnlyClassAndEndsTheListThere()
    {
        var m = GameEventMessage.Read(Reader(Gms2OnlyThenWidgets()));
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.Names, Is.Empty);
    }

    [Test] public void TheGms2ClientHasNoKmsOnlyClassAndEndsTheListThere()
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(43);
        w.WriteUnicodeString("GuildEventFund"); w.WriteInt(44);
        var gms2 = GameEventMessage.Read(Reader(w), gms2: true);
        Assert.That(gms2.Truncated, Is.True);
        Assert.That(gms2.Names, Is.EqualTo(new[] { (43, "FinishPayback") }));
        var kms = GameEventMessage.Read(Reader(w));
        Assert.That(kms.Truncated, Is.False);
        Assert.That(kms.Names.Select(n => n.Id), Is.EqualTo(new[] { 43, 44 }));
    }

    /// <summary>A LoginNotice written as the name alone, with no id: its GameEvent::vfunc_4 runs past the packet. The events Added before it
    /// stay; the old reader threw and lost the whole list.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void ABodyThatRunsPastThePacketKeepsTheEventsBeforeIt(bool gms2)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(4);
        WidgetEvents(w);
        w.WriteUnicodeString("LoginNotice");
        var m = GameEventMessage.Read(Reader(w), gms2);
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.Names.Select(n => n.Name), Is.EqualTo(new[] { "EventFieldPopup", "DTReward", "AttendGift" }));
        AssertWidgetEvents(m);
    }

    /// <summary>An AttendGift cut inside its gift list: nothing of it is kept, the event before it is.</summary>
    [Test] public void ABodyCutPartWayKeepsNothingOfIt()
    {
        var w = new ByteWriter();
        w.WriteByte(1); w.WriteInt(2);
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(43);
        w.WriteUnicodeString("AttendGift"); w.WriteInt(7); w.WriteLong(1); w.WriteLong(2); w.WriteUnicodeString("n"); w.WriteString("");
        w.WriteBool(true); w.WriteBool(false); w.WriteInt(0); w.WriteByte(0); w.WriteInt(0); w.WriteByte(0);
        w.WriteInt(3);
        var m = GameEventMessage.Read(Reader(w));
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.Names, Is.EqualTo(new[] { (43, "FinishPayback") }));
        Assert.That(m.AttendGiftEvents, Is.Empty);
        Assert.That(m.EventContexts, Is.EqualTo(new object[] { new FinishPaybackEvent(43) }));
    }

    /// <summary>A name whose length runs past the packet: the client reads the name before Create (gameeventmanagercli.cpp:136), the read
    /// throws to CNetworkService::ProcessPacket's catch and the events Added before it stay.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void ANameCutByThePacketEndKeepsTheEventsBeforeIt(bool gms2)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(4);
        WidgetEvents(w);
        w.WriteShort(50); w.WriteShort(68); w.WriteShort(84);   // 50 chars announced, "DT" written
        var m = GameEventMessage.Read(Reader(w), gms2);
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.Names.Select(n => n.Name), Is.EqualTo(new[] { "EventFieldPopup", "DTReward", "AttendGift" }));
        AssertWidgetEvents(m);
    }

    /// <summary>Packet2 (gameeventmanagercli.cpp:176-189) removes each id as it reads it: a list that ends early keeps the ids before the cut.</summary>
    [Test] public void ARemovalListCutShortKeepsTheIdsReadBeforeTheCut()
    {
        var w = new ByteWriter();
        w.WriteByte(2); w.WriteInt(3); w.WriteInt(11); w.WriteInt(12); w.WriteShort(1);
        var m = GameEventMessage.Read(Reader(w));
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.RemovedIds, Is.EqualTo(new[] { 11, 12 }));
    }
}
