using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

public class GameEventPacketTests
{
    static ByteReader Reader(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
    }

    static void Shutdown(ByteWriter w, int id, params (int Field, int Obj)[] pairs)
    {
        // GameEventManagerCli::Packet0 (gameeventmanagercli.cpp:129): ReadUnicodeString name, then the type's vfunc_4;
        // GameEvent::vfunc_4 i32 id, GameEventShutdownInteractObjectId::vfunc_4 (gameevent.cpp:4306-4317) i32 count,
        // each u32 field id, i32 object id
        w.WriteUnicodeString(GameEventMessage.ShutdownInteractObjectName);
        w.WriteInt(id);
        w.WriteInt(pairs.Length);
        foreach (var (f, o) in pairs) { w.WriteInt(f); w.WriteInt(o); }
    }

    [Test]
    public void OpcodeMatchesClientTable()
    {
        // commonfiles/opcodes.h:185 RecvOp::GameEvent = 0x00B2
        Assert.That((ushort)Inbound.GameEvent, Is.EqualTo(0x00B2));
    }

    [Test]
    public void ListReadsShutdownEvents()
    {
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            Shutdown(w, 7, (2000001, 10), (2000001, 11));
            Shutdown(w, 8, (2000002, 5));
        }));
        Assert.That(m.Kind, Is.EqualTo(0));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.Shutdowns.Count, Is.EqualTo(2));
        Assert.That(m.Shutdowns[0].Id, Is.EqualTo(7));
        Assert.That(m.Shutdowns[0].Objects, Is.EqualTo(new[] { (2000001u, 10), (2000001u, 11) }));
        Assert.That(m.Shutdowns[1].Objects, Is.EqualTo(new[] { (2000002u, 5) }));
    }

    [Test]
    public void RemovedReadsIds()
    {
        // Packet2 (:171-185): i32 count, each i32 id
        var m = GameEventMessage.Read(Reader(w => { w.WriteByte(2); w.WriteInt(2); w.WriteInt(7); w.WriteInt(9); }));
        Assert.That(m.RemovedIds, Is.EqualTo(new[] { 7, 9 }));
        Assert.That(m.Shutdowns, Is.Empty);
    }

    static void Item(ByteWriter w, int id)
    {
        // ItemEntity::Read (commonstruct_wa.cpp:94-102): i32 id, i16 rank, i32 count, 4 bools
        w.WriteInt(id); w.WriteShort(1); w.WriteInt(1);
        w.WriteBool(false); w.WriteBool(false); w.WriteBool(false); w.WriteBool(false);
    }

    [Test]
    public void LevelUpPackageEventKeepsItsPackageAndQuestIds()
    {
        // GameEventLevelUpPackage::vfunc_4 (@0x1403c4350, gameevent.cpp:2577-2582): id, i32 package, W quest ids; the event
        // used to be skipped, so CGameRule's package never reached the level up package dialog
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("LevelUpPackage"); w.WriteInt(21); w.WriteInt(3); w.WriteUnicodeString("90000001,90000002,90000003");
            Shutdown(w, 8, (2000006, 1));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.LevelUpPackageEvents, Is.EqualTo(new[] { new LevelUpPackageEvent(21, 3, "90000001,90000002,90000003") }));
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 8 }), "the entry after it is still read");
    }

    [Test]
    public void SaleItemsRestrictedKeepsItsItemIds()
    {
        // vfunc_4 (@0x1403c9630, gameevent.cpp:3872-3877): id, i32 count, count x i32; the ids used to be read and thrown away
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(3);
            w.WriteUnicodeString("SaleItemsRestricted"); w.WriteInt(31); w.WriteInt(2); w.WriteInt(20000001); w.WriteInt(20000002);
            w.WriteUnicodeString("SaleItemsRestricted"); w.WriteInt(32); w.WriteInt(0);
            Shutdown(w, 8, (2000006, 1));
        }));
        Assert.That(m.Truncated, Is.False);
        var events = m.EventContexts.OfType<SaleItemsRestrictedEvent>().ToList();
        Assert.That(events.Select(e => e.Id), Is.EqualTo(new[] { 31, 32 }));
        Assert.That(events[0].ItemIds, Is.EqualTo(new[] { 20000001, 20000002 }));
        Assert.That(events[1].ItemIds, Is.Empty);
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 8 }), "the entry after them is still read");
    }

    [Test]
    public void OtherTypesBeforeTheShutdownAreRead()
    {
        // the client reads every entry with its type's vfunc_4 (Packet1, gameeventmanagercli.cpp:131-170)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(6);
            Shutdown(w, 4, (2000003, 1));
            // GameEventStringBoard (gameeventstringboard.cpp:70): id, i32, unicode
            w.WriteUnicodeString("StringBoard"); w.WriteInt(3); w.WriteInt(1); w.WriteUnicodeString("x");
            // GameEventSaleChat (gameevent.cpp:618): id, i32, i32
            w.WriteUnicodeString("SaleChat"); w.WriteInt(9); w.WriteInt(2); w.WriteInt(3);
            // GameEventStampEvent (gameevent.cpp:2733), StampEventContext::Read (gameeventcontext.cpp:658-683)
            w.WriteUnicodeString("StampEvent"); w.WriteInt(10);
            w.WriteUnicodeString("t"); w.WriteLong(5); w.WriteInt(2); w.WriteInt(0); w.WriteBool(true);
            for (int i = 0; i < 2; i++) { w.WriteInt(i); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0); }
            w.WriteInt(1); w.WriteInt(1); w.WriteByte(0); Item(w, 20000001); Item(w, 20000002);
            Item(w, 20000003);
            // GameEventTreeWatering (gameevent.cpp:5651), TreeWateringContext::Read: ASCII strings (ReadString)
            w.WriteUnicodeString("TreeWatering"); w.WriteInt(11); w.WriteInt(11);
            w.WriteInt(1); w.WriteInt(1); w.WriteLong(0); w.WriteLong(0);
            w.WriteInt(0);
            w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteInt(0);
            w.WriteInt(1); w.WriteInt(1); w.WriteString("res");
            w.WriteInt(0); w.WriteString("a"); w.WriteInt(0); w.WriteString("b"); w.WriteString("c"); w.WriteString("d");
            Shutdown(w, 5, (2000003, 2));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 4, 5 }));
        Assert.That(m.Shutdowns[1].Objects, Is.EqualTo(new[] { (2000003u, 2) }));
    }

    [Test]
    public void ContextTypeBeforeTheShutdownIsRead()
    {
        // GameEventBurningLevelup (gameevent.cpp:6042), BurningLevelupContext::Read: the jumping item block only when its
        // bool is set
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("BurningLevelup"); w.WriteInt(12);
            w.WriteInt(12); w.WriteLong(0); w.WriteInt(1); w.WriteInt(50); w.WriteInt(0); w.WriteInt(0);
            w.WriteUnicodeString("a"); w.WriteUnicodeString("b"); w.WriteUnicodeString("c"); w.WriteUnicodeString("d");
            w.WriteShort(0); w.WriteShort(1); w.WriteInt(7); w.WriteInt(1); Item(w, 20000004);
            w.WriteBool(true); Item(w, 20000005); w.WriteInt(1); w.WriteInt(2000001);
            w.WriteUnicodeString("e"); w.WriteUnicodeString("f"); w.WriteUnicodeString("g");
            Shutdown(w, 6, (2000004, 3));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 6 }));
    }

    [Test]
    public void ConstructShowItemReadsItsShortBeforeTheCount()
    {
        // GameEventConstructShowItem::vfunc_4 (gameevent.cpp:3754-3766): id, i32, unicode, i16, i16 count, count x i32
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("ConstructShowItem"); w.WriteInt(13);
            w.WriteInt(1); w.WriteUnicodeString(""); w.WriteShort(1); w.WriteShort(3);
            w.WriteInt(50000001); w.WriteInt(50000002); w.WriteInt(50000003);
            Shutdown(w, 7, (2000005, 4));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 7 }));
        Assert.That(m.Shutdowns[0].Objects, Is.EqualTo(new[] { (2000005u, 4) }));
    }

    [Test]
    public void SnowmanReadsItsStringAfterTheContext()
    {
        // GameEventSnowman::vfunc_4 (gameevent.cpp:5068-5075): id, SnowmanContext::Read (gameeventcontext.cpp:1160-1185:
        // i32, unicode, u16 count of i32 x3 + two u16-counted item lists, i64), then a unicode string
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("Snowman"); w.WriteInt(14);
            w.WriteInt(14); w.WriteUnicodeString("t"); w.WriteShort(1);
            w.WriteInt(1); w.WriteInt(2); w.WriteInt(3); w.WriteShort(1); Item(w, 20000006); w.WriteShort(0);
            w.WriteLong(0); w.WriteUnicodeString("tail");
            Shutdown(w, 8, (2000006, 5));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 8 }));
        Assert.That(m.Shutdowns[0].Objects, Is.EqualTo(new[] { (2000006u, 5) }));
    }

    [Test]
    public void ReadingStopsAtANameNoClassIsRegisteredUnder()
    {
        // Create fails: the client asserts and returns, the rest unread (gameeventmanagercli.cpp:144-147)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            Shutdown(w, 4, (2000003, 1));
            w.WriteUnicodeString("NoSuchEvent"); w.WriteInt(3);
            Shutdown(w, 5, (2000003, 2));
        }));
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 4 }));
    }

    [Test]
    public void SpecialAbilityHotTimesKeepTheirIdsAndValues()
    {
        // GameEventSAHotTime::vfunc_4 (gameevent.cpp:701-710): id, then 4 unicode strings, the ids and values first;
        // GameEventPCBangSAHotTime the same with m_e8 = 1; DTReward (gameeventdtreward.cpp:82) is read past
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(4);
            w.WriteUnicodeString("SAHotTime"); w.WriteInt(7);
            w.WriteUnicodeString("35,4"); w.WriteUnicodeString("0.1,3"); w.WriteUnicodeString("a"); w.WriteUnicodeString("b");
            w.WriteUnicodeString("DTReward"); w.WriteInt(8);
            for (int i = 0; i < 4; i++) w.WriteUnicodeString("x");
            w.WriteUnicodeString("PCBangSAHotTime"); w.WriteInt(9);
            w.WriteUnicodeString("35"); w.WriteUnicodeString("0.2"); w.WriteUnicodeString(""); w.WriteUnicodeString("");
            Shutdown(w, 4, (2000003, 1));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.HotTimes, Is.EqualTo(new[]
        {
            new SpecialAbilityHotTimeEvent(7, false, "35,4", "0.1,3", "b"),   // m_80, the fourth string
            new SpecialAbilityHotTimeEvent(9, true, "35", "0.2"),
        }));
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 4 }));
    }

    /// <summary>GameEventSaleChat::vfunc_4 (@0x1403bb700, gameevent.cpp:618-622) reads m_d4 (world) and m_d8 (channel); m_d0, the super
    /// chat rate, keeps the constructor's 10000 (:584-586), so the event is kept with the three rates OnStart hands to SetChatMeratRates.</summary>
    [Test]
    public void SaleChatEventKeepsItsThreeRates()
    {
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("SaleChat"); w.WriteInt(9); w.WriteInt(2500); w.WriteInt(4000);
            w.WriteUnicodeString("SaleChat"); w.WriteInt(10); w.WriteInt(0); w.WriteInt(10000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[]
        {
            new GameRuleSaleEvent(GameRuleSaleKind.SuperChat, 9, 10000, WorldRate: 2500, ChannelRate: 4000),
            new GameRuleSaleEvent(GameRuleSaleKind.SuperChat, 10, 10000, WorldRate: 0, ChannelRate: 10000),
        }));
    }

    /// <summary>GameEventSaleAutoFishing (vfunc_4 @0x1403bf8d0, gameevent.cpp:1580) and GameEventSaleAutoPlayInstrument (@0x1403bfc60, :1639)
    /// read the id, the sale m_d0 and the package name m_d8; OnStart hands them to CGameRule, so the events are kept with both.</summary>
    [Test]
    public void SaleAutoFishingAndInstrumentEventsKeepTheirSaleAndPackageName()
    {
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("SaleAutoFishing"); w.WriteInt(22); w.WriteInt(2000); w.WriteUnicodeString("AutoFishingEvent");
            w.WriteUnicodeString("SaleAutoPlayInstrument"); w.WriteInt(23); w.WriteInt(500); w.WriteUnicodeString("");
            w.WriteUnicodeString("UpdateString"); w.WriteInt(24); w.WriteUnicodeString("no");
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[]
        {
            new GameRuleSaleEvent(GameRuleSaleKind.AutoFishing, 22, 2000, Name: "AutoFishingEvent"),
            new GameRuleSaleEvent(GameRuleSaleKind.AutoPlayInstrument, 23, 500, Name: ""),
        }));
    }

    /// <summary>GameEventMasteryReward::vfunc_4 (@0x1403c7dc0, gameevent.cpp:3467) reads the id, the mastery type m_d0 and the field list xml m_d8;
    /// GameEventMeratMarketOpenTab::vfunc_4 (@0x1403c8060) the id and the tab name m_d0. OnStart hands them to the value manager, so both are kept.</summary>
    [Test]
    public void MasteryRewardAndMeratMarketOpenTabEventsKeepTheirValues()
    {
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("MasteryReward"); w.WriteInt(31); w.WriteInt(2); w.WriteUnicodeString("<ms2><v fieldID=\"2000001\" rate=\"500\"/></ms2>");
            w.WriteUnicodeString("MeratMarketOpenTab"); w.WriteInt(32); w.WriteUnicodeString("limited");
            w.WriteUnicodeString("UpdateString"); w.WriteInt(33); w.WriteUnicodeString("no");
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[]
        {
            new GameRuleSaleEvent(GameRuleSaleKind.MasteryReward, 31, 2, Name: "<ms2><v fieldID=\"2000001\" rate=\"500\"/></ms2>"),
            new GameRuleSaleEvent(GameRuleSaleKind.MeratMarketOpenTab, 32, 0, Name: "limited"),
        }));
    }

    [Test]
    public void StringBoardAndLinkEventsKeepTheirTextAndAddress()
    {
        // GameEventStringBoard (gameeventstringboard.cpp:70): id, I string id, W text; StringBoardLink (:109): id, W address.
        // The same-shaped event RankDuel (id, W) is read past, not kept.
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("StringBoard"); w.WriteInt(21); w.WriteInt(0); w.WriteUnicodeString("Welcome to the server");
            w.WriteUnicodeString("StringBoardLink"); w.WriteInt(23); w.WriteUnicodeString("https://example.invalid/news");
            w.WriteUnicodeString("RankDuel"); w.WriteInt(24); w.WriteUnicodeString("no");
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts.OfType<StringBoardEvent>(), Is.EqualTo(new[] { new StringBoardEvent(21, 0, "Welcome to the server") }));
        Assert.That(m.EventContexts.OfType<StringBoardLinkEvent>(), Is.EqualTo(new[] { new StringBoardLinkEvent(23, "https://example.invalid/news") }));
    }

    /// <summary>GameEventOntime (gameevent.cpp:1131): id, L the end; GameEventUpdateString (:2625): id, W the rows' xml. The events behind them
    /// are still read at the right place.</summary>
    [Test]
    public void OntimeAndUpdateStringEventsKeepTheirEndAndTheirRows()
    {
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(4);
            w.WriteUnicodeString("Ontime"); w.WriteInt(51); w.WriteLong(1_700_000_600);
            w.WriteUnicodeString("UpdateString"); w.WriteInt(52); w.WriteUnicodeString("<ms2/>");
            w.WriteUnicodeString("ShutdownDummy"); w.WriteInt(53); w.WriteLong(7);
            w.WriteUnicodeString("StringBoardLink"); w.WriteInt(54); w.WriteUnicodeString("https://example.invalid/news");
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Is.EqualTo(new object[]
        {
            new OntimeEvent(51, 1_700_000_600), new UpdateStringEvent(52, "<ms2/>"), new StringBoardLinkEvent(54, "https://example.invalid/news"),
        }));
    }

    [Test]
    public void PremiumMarketSaleEventsKeepRateIdsAndCurrency()
    {
        // GameEventPremiumMarketSale (gameevent.cpp:1415-1439): id, rate (1/10000), n x covered id, currency item id
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(1);
            w.WriteUnicodeString("PremiumMarketSale"); w.WriteInt(21); w.WriteInt(1500);
            w.WriteInt(2); w.WriteInt(0); w.WriteInt(10); w.WriteInt(100000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.SaleEvents.Count, Is.EqualTo(1));
        var e = m.SaleEvents[0];
        Assert.That((e.Id, e.Rate, e.Currency), Is.EqualTo((21, 1500, 100000)));
        Assert.That(e.Ids, Is.EqualTo(new[] { 0, 10 }));
    }

    /// <summary>The id counts of these events are signed in the client (gameevent.cpp:1420, :4389): a negative one is no ids, and
    /// the fields and events after it are read.</summary>
    [Test]
    public void ANegativeIdCountIsNoIds()
    {
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("PremiumMarketSale"); w.WriteInt(21); w.WriteInt(1500); w.WriteInt(-1); w.WriteInt(100000);
            w.WriteUnicodeString("ShutdownFunctionItem"); w.WriteInt(81); w.WriteInt(-5);
            w.WriteUnicodeString("PremiumMarketSale"); w.WriteInt(22); w.WriteInt(1000); w.WriteInt(1); w.WriteInt(7); w.WriteInt(0);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.SaleEvents.Select(e => (e.Id, e.Rate, e.Currency, e.Ids.Count)), Is.EqualTo(new[] { (21, 1500, 100000, 0), (22, 1000, 0, 1) }));
    }

    [Test]
    public void BeautyShopSaleEventsKeepTheirSaleIdRateAndFlag()
    {
        // GameEventSaleBeautyShop::vfunc_4 (gameevent.cpp:787-805): id, sale event id, rate (1/10000), flag byte
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(1);
            w.WriteUnicodeString("SaleBeautyShop"); w.WriteInt(31); w.WriteInt(7); w.WriteInt(2500); w.WriteByte(1);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.BeautySaleEvents, Is.EqualTo(new[] { new BeautyShopSaleEvent(31, 7, 2500, 1) }));
    }

    [Test]
    public void MesoRevivalEventsKeepTheirIdAndFlag()
    {
        // GameEventMesoRevival::vfunc_4 (gameevent.cpp:901-905): id, then ReadBool m_d0; the other id, B types around it
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(3); w.WriteInt(3);
            w.WriteUnicodeString("MesoRevival"); w.WriteInt(40); w.WriteByte(0);
            w.WriteUnicodeString("TransferItemBound"); w.WriteInt(41); w.WriteByte(1);
            w.WriteUnicodeString("MesoRevival"); w.WriteInt(42); w.WriteByte(2);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.MesoRevivalEvents, Is.EqualTo(new[] { new MesoRevivalEvent(40, false), new MesoRevivalEvent(42, true) }));
    }

    [Test]
    public void MasteryReduceEventsKeepTheirIdAndRate()
    {
        // GameEventMasteryReduce::vfunc_4 (gameevent.cpp:3610-3614): id, then ReadInt m_d0; an id, I type after it
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
            w.WriteUnicodeString("GuildCoin"); w.WriteInt(51); w.WriteInt(3);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }));
    }

    [Test]
    public void LapenshardUpgradeSaleEventsKeepTheirIdAndRate()
    {
        // GameEventSaleLapenshardUpgradeRGB is read as GameEventSale (gameevent.cpp:1952): id, then ReadInt m_d0; the
        // entries around it are still read
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(3); w.WriteInt(3);
            w.WriteUnicodeString("SaleGemStoneUpgrade"); w.WriteInt(70); w.WriteInt(1000);
            w.WriteUnicodeString("SaleLapenshardUpgradeRGB"); w.WriteInt(71); w.WriteInt(3000);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.LapenshardUpgradeSaleEvents, Is.EqualTo(new[] { new LapenshardUpgradeSaleEvent(71, 3000) }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }));
    }

    [Test]
    public void GameRuleSaleEventsKeepTheirIdRateAndItemClass()
    {
        // SaleGemStoneUpgrade (a GameEventSale, gameevent.cpp:1952) and PetComposeSale (:4149): id, then ReadInt m_d0;
        // SaleRemake (:1995): id, ReadInt m_d0, ReadByte m_d4; the entries around them are still read
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(4);
            w.WriteUnicodeString("SaleGemStoneUpgrade"); w.WriteInt(70); w.WriteInt(1000);
            w.WriteUnicodeString("SaleRemake"); w.WriteInt(72); w.WriteInt(2500); w.WriteByte(3);
            w.WriteUnicodeString("PetComposeSale"); w.WriteInt(73); w.WriteInt(4000);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[]
        {
            new GameRuleSaleEvent(GameRuleSaleKind.GemStoneUpgrade, 70, 1000),
            new GameRuleSaleEvent(GameRuleSaleKind.Remake, 72, 2500, 3),
            new GameRuleSaleEvent(GameRuleSaleKind.PetCompose, 73, 4000),
        }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }));
    }

    [Test]
    public void BlackMarketFeeDiscountKeepsItsIdRateAndTimes()
    {
        // GameEventBlackMarketFeeDiscount vfunc_4 (gameevent.cpp:1304): id, ReadInt m_d0, then the begin and end times (m_28, m_38)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("BlackMarketFeeDiscount"); w.WriteInt(90); w.WriteInt(250); w.WriteLong(1_700_000_000); w.WriteLong(1_700_086_400);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[]
        {
            new GameRuleSaleEvent(GameRuleSaleKind.BlackMarketFeeDiscount, 90, 250, 0, Begin: 1_700_000_000, End: 1_700_086_400),
        }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }));
    }

    [Test]
    public void APetMasteryEventKeepsItsPetMasteryAndTamingRates()
    {
        // GameEventPetMastery::vfunc_4 (gameevent.cpp:4069): id, ReadInt m_d0 (the pet mastery rate), ReadInt m_d4 (the taming rate)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("PetMastery"); w.WriteInt(80); w.WriteInt(3000); w.WriteInt(1500);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[] { new GameRuleSaleEvent(GameRuleSaleKind.PetMastery, 80, 3000, TamingRate: 1500) }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the entry after it is still read");
    }

    [Test]
    public void UgcMapSaleEventsKeepTheirIdRateAndKind()
    {
        // GameEventUGCMapContractSale / GameEventUGCMapExtensionSale::vfunc_4 (@0x1403c8800 / @0x1403c8a70): id, then ReadInt
        // m_d0; the entries around them are still read
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(4);
            w.WriteUnicodeString("UGCMapContractSale"); w.WriteInt(80); w.WriteInt(2000);
            w.WriteUnicodeString("GuildCoin"); w.WriteInt(81); w.WriteInt(5);
            w.WriteUnicodeString("UGCMapExtensionSale"); w.WriteInt(82); w.WriteInt(3500);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.UgcMapSaleEvents, Is.EqualTo(new[] { new UgcMapSaleEvent(80, 2000, false), new UgcMapSaleEvent(82, 3500, true) }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after them");
    }

    [Test]
    public void TransferItemBoundEventsKeepTheirIdAndFlag()
    {
        // GameEventTransferItemBound::vfunc_4 (@0x1403c9350): id, then ReadBool m_d0; DeleteUrlCache's id, B is still skipped
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(4);
            w.WriteUnicodeString("TransferItemBound"); w.WriteInt(90); w.WriteByte(1);
            w.WriteUnicodeString("DeleteUrlCache"); w.WriteInt(91); w.WriteByte(1);
            w.WriteUnicodeString("TransferItemBound"); w.WriteInt(92); w.WriteByte(0);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.TransferItemBoundEvents, Is.EqualTo(new[] { new TransferItemBoundEvent(90, true), new TransferItemBoundEvent(92, false) }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after them");
    }

    [Test]
    public void EventFieldPopupEventsKeepTheirIdAndField()
    {
        // GameEventEventFieldPopup::vfunc_4 (gameevent.cpp:1529): id, then ReadInt m_d0 (the field)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("EventFieldPopup"); w.WriteInt(150017); w.WriteInt(63000060);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventFieldPopupEvents, Is.EqualTo(new[] { new EventFieldPopupEvent(150017, 63000060) }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after it");
    }

    [Test]
    public void QuestAdditionalRewardEventsKeepTheirKeyRatesAndItemRows()
    {
        // GameEventQuestAdditionalReward::vfunc_4 (gameevent.cpp:3170-3177): id, u16 type, u16 subtype, then the context
        // (gameeventcontext.cpp:984-995): 8 x u32 rates, u32 n, n x (item id, rate)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("QuestAdditionalReward"); w.WriteInt(70); w.WriteShort(11); w.WriteShort(2);
            for (int i = 0; i < 8; i++) w.WriteInt(1000 * (i + 1));
            w.WriteInt(2); w.WriteInt(20300001); w.WriteInt(5); w.WriteInt(20300002); w.WriteInt(7);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        var e = m.QuestAdditionalRewardEvents.Single();
        Assert.That((e.Id, e.Type, e.Subtype), Is.EqualTo((70, 11, 2)));
        Assert.That(e.Rates, Is.EqualTo(new uint[] { 1000, 2000, 3000, 4000, 5000, 6000, 7000, 8000 }));
        Assert.That(e.ItemRates, Is.EqualTo(new[] { (20300001u, 5u), (20300002u, 7u) }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after it");
    }

    [Test]
    public void StampEventsKeepTheirTagKeyAndStamps()
    {
        // StampEventContext::Read (gameeventcontext.cpp:707): title, i64 end, i32 n, i32 key, bool, n x (quest, special byte, x, y),
        // i32 rewards x (count, byte, 2 items), 1 item
        void Item(ByteWriter w, int id = 20300001, int count = 1) { w.WriteInt(id); w.WriteShort(2); w.WriteInt(count); for (int i = 0; i < 4; i++) w.WriteBool(false); }
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("StampEvent"); w.WriteInt(90); w.WriteUnicodeString("spring"); w.WriteLong(123456); w.WriteInt(2); w.WriteInt(10001); w.WriteBool(true);
            w.WriteInt(50000100); w.WriteByte(0); w.WriteInt(1); w.WriteInt(2);
            w.WriteInt(50000101); w.WriteByte(1); w.WriteInt(3); w.WriteInt(4);
            w.WriteInt(1); w.WriteInt(5); w.WriteByte(1); Item(w, 20300002, 3); Item(w, 20300003, 4);
            Item(w, 20300009, 7);
            w.WriteUnicodeString("StampEventChar"); w.WriteInt(91); w.WriteUnicodeString(""); w.WriteLong(0); w.WriteInt(0); w.WriteInt(0); w.WriteBool(false);
            w.WriteInt(0);
            Item(w);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.StampEvents.Count, Is.EqualTo(2));
        var e = m.StampEvents[0];
        Assert.That((e.Id, e.Tag, e.Key), Is.EqualTo((90, "spring", 10001)));
        Assert.That(e.Stamps, Is.EqualTo(new[] { new StampRow(50000100, false, 1, 2), new StampRow(50000101, true, 3, 4) }), "the places on the board are kept");
        Assert.That((e.FirstList, e.EndTime), Is.EqualTo((true, 123456L)), "m_b9c and the end time are kept");
        Assert.That(e.Rewards, Is.EqualTo(new[] { new StampReward(5, true, new(20300002, 2, 3, false, false, false, false), new(20300003, 2, 4, false, false, false, false)) }));
        Assert.That((e.CompleteItem.ItemId, e.CompleteItem.Count), Is.EqualTo((20300009, 7)), "the complete reward is the last item");
        Assert.That((m.StampEvents[1].Id, m.StampEvents[1].Stamps.Count), Is.EqualTo((91, 0)), "the char form has the same body");
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after them");
    }

    [Test]
    public void ShutdownItemEventsKeepTheirIdsAndKind()
    {
        // CShutdownEventFunctionItem / CShutdownEventKeyCountMapUInt (gameevent.cpp:4385, :4466): id, i32 n, n x item id
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("ShutdownSkillItem"); w.WriteInt(80); w.WriteInt(2); w.WriteInt(20300001); w.WriteInt(20300002);
            w.WriteUnicodeString("ShutdownFunctionItem"); w.WriteInt(81); w.WriteInt(1); w.WriteInt(20300003);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.ShutdownItemEvents.Select(e => (e.Id, e.Skill, string.Join(",", e.ItemIds))),
            Is.EqualTo(new[] { (80, true, "20300001,20300002"), (81, false, "20300003") }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after them");
    }

    [Test]
    public void DungeonExtraRewardEventsKeepTheirRoomCounts()
    {
        // GameEventDungeonExtraReward::vfunc_4 (gameevent.cpp:1899-1905): id, the map's i32 n, each the key then the context
        // (gameeventcontext.cpp:724-732: dungeon id, owner event id m_18, count)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("DungeonExtraReward"); w.WriteInt(60); w.WriteInt(2);
            w.WriteInt(20000001); w.WriteInt(20000001); w.WriteInt(60); w.WriteInt(3);
            w.WriteInt(20000002); w.WriteInt(20000002); w.WriteInt(61); w.WriteInt(5);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.DungeonExtraRewardEvents.Count, Is.EqualTo(1));
        Assert.That(m.DungeonExtraRewardEvents[0].Id, Is.EqualTo(60));
        Assert.That(m.DungeonExtraRewardEvents[0].Counts, Is.EqualTo(new[]
        {
            new DungeonExtraRewardCount(20000001, 60, 3), new DungeonExtraRewardCount(20000002, 61, 5),
        }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after it");
    }

    [Test]
    public void DungeonRoomEventsKeepTheirValuesInPacketOrder()
    {
        // GameEventDungeonEnterTimeLimit::vfunc_4 (gameevent.cpp:2362-2366, EventTimeLimitDungeonContext::Read gameeventcontext.cpp:623-629:
        // event id, dungeon id, start and end seconds), GameEventDungeonOpenPeriod::vfunc_4 (:1771-1777: id, unicode tag, i64 begin, i64 end),
        // GameEventFindDungeonHelperBonus::vfunc_4 (:4599-4603: id, i32 bonus)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(4);
            w.WriteUnicodeString("DungeonEnterTimeLimit"); w.WriteInt(70); w.WriteInt(2);
            w.WriteInt(70); w.WriteInt(20000001); w.WriteInt(3600); w.WriteInt(7200);
            w.WriteInt(70); w.WriteInt(20000002); w.WriteInt(0); w.WriteInt(86399);
            w.WriteUnicodeString("DungeonOpenPeriod"); w.WriteInt(71); w.WriteUnicodeString("tagA"); w.WriteLong(1000); w.WriteLong(2000);
            w.WriteUnicodeString("FindDungeonHelperBonus"); w.WriteInt(72); w.WriteInt(5);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.DungeonRoomEvents.Count, Is.EqualTo(3));
        var t = (DungeonEnterTimeLimitEvent)m.DungeonRoomEvents[0];
        Assert.That(t.Id, Is.EqualTo(70));
        Assert.That(t.Ranges, Is.EqualTo(new[]
        {
            new DungeonEnterTimeLimitRange(70, 20000001, 3600, 7200), new DungeonEnterTimeLimitRange(70, 20000002, 0, 86399),
        }));
        Assert.That(m.DungeonRoomEvents[1], Is.EqualTo(new DungeonOpenPeriodEvent(71, "tagA", 1000, 2000)));
        Assert.That(m.DungeonRoomEvents[2], Is.EqualTo(new DungeonHelperBonusEvent(72, 5)));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after them");
    }

    [Test]
    public void AnAdventureLevelBonusExpRateKeepsItsRate()
    {
        // GameEventAdventureLevelBonusExpRate::vfunc_4 (@0x1403d1890, gameevent.cpp:5887-5892): the event id, i32 rate
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("AdventureLevelBonusExpRate"); w.WriteInt(90); w.WriteInt(5000);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.DungeonRoomEvents, Is.EqualTo(new object[] { new AdventureLevelBonusExpRateEvent(90, 5000) }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after it");
    }

    [Test]
    public void ADungeonBonusRewardKeepsItsContext()
    {
        // GameEventDungeonBonusReward::vfunc_4 (gameevent.cpp:1019-1030) -> DungeonBonusRewardCtx::Read (gameeventcontext.cpp:775-783):
        // id, u32 dungeon id, u8 group type, f32 meso rate, f32 exp rate, i32 item rolls, i32 n x u32 custom drop box id
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("DungeonBonusReward"); w.WriteInt(80); w.WriteInt(20000003); w.WriteByte(2);
            w.WriteFloat(1.5f); w.WriteFloat(2f); w.WriteInt(3); w.WriteInt(2); w.WriteInt(30000001); w.WriteInt(30000002);
            w.WriteUnicodeString("MasteryReduce"); w.WriteInt(50); w.WriteInt(20000);
        }));
        Assert.That(m.Truncated, Is.False);
        var e = (DungeonBonusRewardEvent)m.DungeonRoomEvents.Single();
        Assert.That((e.Id, e.DungeonId, e.GroupType, e.MesoRate, e.ExpRate, e.ItemRolls), Is.EqualTo((80, 20000003u, 2, 1.5f, 2f, 3)));
        Assert.That(e.CustomDropBoxIds, Is.EqualTo(new uint[] { 30000001, 30000002 }));
        Assert.That(m.MasteryReduceEvents, Is.EqualTo(new[] { new MasteryReduceEvent(50, 20000) }), "the next entry is read after it");
    }

    [Test]
    public void ConstructionEventsKeepTheirListsInPacketOrder()
    {
        // GameEventMassiveConstructionEvent::vfunc_4 (gameevent.cpp:2926-2944): id, n x u32 field id, i32 channel,
        // n x i64 account id; GameEventIgnoreConstructionLockEvent::vfunc_4 (:4939-4948): id, n x i64 account id
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("IgnoreConstructionLockEvent"); w.WriteInt(4); w.WriteInt(2); w.WriteLong(70); w.WriteLong(-1);
            w.WriteUnicodeString("MassiveConstructionEvent"); w.WriteInt(5);
            w.WriteInt(2); w.WriteInt(unchecked((int)0x80000001u)); w.WriteInt(2000002);
            w.WriteInt(3);
            w.WriteInt(1); w.WriteLong(1L << 40);
            Shutdown(w, 6, (2000001, 10));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.ConstructionEvents.Count, Is.EqualTo(2));
        var ignore = (IgnoreConstructionLockEvent)m.ConstructionEvents[0];
        Assert.That(ignore.Id, Is.EqualTo(4));
        Assert.That(ignore.AccountIds, Is.EqualTo(new[] { 70L, -1L }));
        var massive = (MassiveConstructionEvent)m.ConstructionEvents[1];
        Assert.That((massive.Id, massive.Channel), Is.EqualTo((5, 3)));
        Assert.That(massive.FieldIds, Is.EqualTo(new[] { 0x80000001u, 2000002u }));
        Assert.That(massive.AccountIds, Is.EqualTo(new[] { 1L << 40 }));
        Assert.That(m.Shutdowns.Count, Is.EqualTo(1), "the entry after them is read in place");
    }

    [Test]
    public void ReactorEventKeepsItsContext()
    {
        // GameEventReactor::vfunc_4 (gameevent.cpp:5498): id, then ReactorContext::Read (gameeventcontext.cpp:1602-1613):
        // i32 m_eventId, i32 m_28, i64 m_endTime, i32 n x u32 field id
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("Reactor"); w.WriteInt(31); w.WriteInt(900051); w.WriteInt(3); w.WriteLong(1700000000);
            w.WriteInt(2); w.WriteInt(2000062); w.WriteInt(unchecked((int)0x80000002u));
            Shutdown(w, 6, (2000001, 10));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.ReactorEvents.Count, Is.EqualTo(1));
        var e = m.ReactorEvents[0];
        Assert.That((e.Id, e.EventId, e.MaxCount, e.EndTime), Is.EqualTo((31, 900051, 3, 1700000000L)));
        Assert.That(e.FieldIds, Is.EqualTo(new[] { 2000062u, 0x80000002u }));
        Assert.That(m.Shutdowns.Count, Is.EqualTo(1), "the entry after it is read in place");
    }

    [Test]
    public void TheCoupleDanceContextIsKept()
    {
        // GameEventCoupleDance::vfunc_4 -> CoupleDanceContext::Read (gameeventcontext.cpp:1486): id, event id, begin, end, the daily item
        // lists, the good end count and items, the rounds (a byte), the dance names, the steps (action and message), the field id
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("CoupleDance"); w.WriteInt(31); w.WriteInt(7); w.WriteLong(100); w.WriteLong(200);
            w.WriteInt(2); w.WriteInt(1); Item(w, 20000001); w.WriteInt(0);
            w.WriteShort(3); w.WriteInt(1); Item(w, 20000002);
            w.WriteByte(4);
            w.WriteInt(3); w.WriteUnicodeString("a"); w.WriteUnicodeString("b"); w.WriteUnicodeString("c");
            w.WriteInt(1); w.WriteUnicodeString("act"); w.WriteUnicodeString("msg");
            w.WriteInt(2000001);
            Shutdown(w, 8, (2000006, 1));
        }));
        Assert.That(m.Truncated, Is.False);
        var e = m.CoupleDanceEvents.Single();
        Assert.That((e.Id, e.EventId, e.Begin, e.End, e.GoodEndCount, e.MaxRound, e.FieldId), Is.EqualTo((31, 7, 100L, 200L, 3, 4, 2000001)));
        Assert.That(e.DailyItems, Is.EqualTo(new[] { (20000001, 1, 1), (0, 0, 0) }), "the first item of each day");
        Assert.That(e.Dances, Is.EqualTo(new[] { "a", "b", "c" }));
        Assert.That(e.Steps, Is.EqualTo(new[] { ("act", "msg") }));
        Assert.That(m.Shutdowns.Select(x => x.Id), Is.EqualTo(new[] { 8 }), "the entry after it is still read");
    }
    [Test]
    public void AUgcMapCommendationKeepsItsKeyAccountAndName()
    {
        // GameEventUgcMapCommendationGM::vfunc_4 (gameevent.cpp:3935-3941): GameEvent::vfunc_4 i32 id, then m_d0, m_d8 i64, m_e0
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("UgcMapCommendationGM"); w.WriteInt(51); w.WriteInt(1); w.WriteLong(0x1_0000_0002L); w.WriteUnicodeString("rec");
            w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts.OfType<UgcMapCommendationEvent>().Single(), Is.EqualTo(new UgcMapCommendationEvent(51, 1, 0x1_0000_0002L, "rec")));
        Assert.That(m.Names, Is.EqualTo(new[] { (51, "UgcMapCommendationGM"), (77, "FinishPayback") }), "the entry after it is still read");
    }

    [Test]
    public void AFestivalReadsItsTwoBytesAndEveryEventKeepsItsIdAndName()
    {
        // GameEventFestival: GameEvent::vfunc_4 i32 id, FestivalContext::Read (gameeventcontext.cpp:2105) m_18 then m_1c
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(3);
            w.WriteUnicodeString("Festival"); w.WriteInt(41); w.WriteByte(3); w.WriteByte(1);
            w.WriteUnicodeString("MeratMarketNotice"); w.WriteUnicodeString("notice");
            w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts.OfType<FestivalEvent>().Single(), Is.EqualTo(new FestivalEvent(41, 3, 1)));
        Assert.That(m.Names, Is.EqualTo(new[] { (41, "Festival"), (0, "MeratMarketNotice"), (77, "FinishPayback") }));
    }

    [Test]
    public void AnEventTheClientCannotCreateKeepsNoName()
    {
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
            w.WriteUnicodeString("NoSuchEventType"); w.WriteInt(5);
        }));
        Assert.That(m.Truncated, Is.True);
        Assert.That(m.Names, Is.EqualTo(new[] { (77, "FinishPayback") }));
    }

    [Test]
    public void BattlePetSpawnKeepsItsIdModeAndXmlValues()
    {
        // GameEventBattlePetSpawn::vfunc_4 (@0x1403cca30, commonfiles/gameevent.cpp:4759-4765): id, u8 mode (0 spawn, 1 improve),
        // unicode XML values string; kept in EventContexts alongside following entries
        const string spawnXml = "<v targetFieldIDs=\"2000001,2000002\" spawnProbabilities=\"100,200\" spawnCounts=\"1,2\" spawnPetIDs=\"50000001\"/>";
        const string improveXml = "<v targetFieldIDs=\"2000001\" improveProbabilities=\"500\"/>";
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(3);
            w.WriteUnicodeString("BattlePetSpawn"); w.WriteInt(81); w.WriteByte(0); w.WriteUnicodeString(spawnXml);
            w.WriteUnicodeString("BattlePetSpawn"); w.WriteInt(82); w.WriteByte(1); w.WriteUnicodeString(improveXml);
            Shutdown(w, 9, (2000003, 4));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Has.Count.EqualTo(2));
        Assert.That(m.EventContexts.OfType<BattlePetSpawnEvent>().ToArray(), Is.EqualTo(new[]
        {
            new BattlePetSpawnEvent(81, 0, spawnXml),
            new BattlePetSpawnEvent(82, 1, improveXml),
        }));
        Assert.That(m.Names, Is.EqualTo(new[] { (81, "BattlePetSpawn"), (82, "BattlePetSpawn"), (9, GameEventMessage.ShutdownInteractObjectName) }));
        Assert.That(m.Shutdowns.Select(x => x.Id), Is.EqualTo(new[] { 9 }), "the entry after BattlePetSpawn is still read");
    }

    [Test]
    public void SaleEnchantAndEnchantRateConsumeBodyWhenContextsIsNull()
    {
        // GameEventSaleEnchant::vfunc_4 (gameevent.cpp:1183) and GameEventEnchantRate::vfunc_4 (gameevent.cpp:3021)
        var readBody = typeof(GameEventMessage).GetMethod("ReadBody", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.That(readBody, Is.Not.Null);
        object[] Args(string name, ByteReader r)
        {
            var ps = readBody.GetParameters();
            var a = new object[ps.Length];
            a[0] = name; a[1] = r;
            return a;
        }
        var r1 = Reader(w => { w.WriteInt(10); w.WriteInt(2500); });
        Assert.That((bool)readBody.Invoke(null, Args("SaleEnchant", r1)), Is.True);
        Assert.That(r1.Available, Is.EqualTo(0), "SaleEnchant must consume id and rate even when contexts is null");

        var r2 = Reader(w => { w.WriteInt(11); w.WriteInt(10); w.WriteInt(500); });
        Assert.That((bool)readBody.Invoke(null, Args("EnchantRate", r2)), Is.True);
        Assert.That(r2.Available, Is.EqualTo(0), "EnchantRate must consume id, level, and rate even when contexts is null");
    }

    [Test]
    public void GuildSkillSalePersonalSkillSaleExpAndFundKeepTheirEventIdAndRate()
    {
        // GameEventGuildSkillSale / GuildPersonalSkillSale / GuildExp / GuildFund vfunc_4 (gameevent.cpp:3218, :3264, :3318, :3367): GameEvent::vfunc_4's id, then m_d0
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(4);
            w.WriteUnicodeString("GuildSkillSale"); w.WriteInt(61); w.WriteInt(2500);
            w.WriteUnicodeString("GuildPersonalSkillSale"); w.WriteInt(62); w.WriteInt(1000);
            w.WriteUnicodeString("GuildExp"); w.WriteInt(63); w.WriteInt(5000);
            w.WriteUnicodeString("GuildFund"); w.WriteInt(64); w.WriteInt(3000);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Is.EqualTo(new object[] { new GuildSkillSaleEvent(61, 2500), new GuildPersonalSkillSaleEvent(62, 1000), new GuildExpEvent(63, 5000), new GuildFundEvent(64, 3000) }));
    }

    [Test]
    public void ArcadeOpenDecodesEventAndArcadeId()
    {
        // GameEventArcadeOpen (gameevent.cpp:6692 -> ArcadeOpenContext::Read @0x140405c90, gameeventcontext.cpp:2225)
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(2);
            w.WriteUnicodeString("ArcadeOpen"); w.WriteInt(501); w.WriteInt(6);
            w.WriteUnicodeString("ArcadeOpen"); w.WriteInt(502); w.WriteInt(7);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts.OfType<ArcadeOpenEvent>().ToArray(),
            Is.EqualTo(new[] { new ArcadeOpenEvent(501, 6), new ArcadeOpenEvent(502, 7) }));
    }

    [Test]
    public void MapleSurvivalSwitchesAndPassBundleAreRead()
    {
        // The restored client's maplesurvival.cpp registers GameEventMapleSurvivalSwitch<0..3> (ShutdownMapleSurvival,
        // ShutdownMapleSurvivalSquad, ShutdownMapleSurvivalPass, ShutdownSurvivalObserver: GameEvent::vfunc_4 reads the id) and
        // GameEventMapleSurvivalPassBundle (vfunc_4: id, i64 default price, i64 bundle price, i32 bonus item); without them the
        // client's list stops at the first one and drops every entry after it.
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(0); w.WriteInt(6);
            w.WriteUnicodeString("ShutdownMapleSurvival"); w.WriteInt(61);
            w.WriteUnicodeString("ShutdownMapleSurvivalSquad"); w.WriteInt(62);
            w.WriteUnicodeString("ShutdownMapleSurvivalPass"); w.WriteInt(63);
            w.WriteUnicodeString("ShutdownSurvivalObserver"); w.WriteInt(64);
            w.WriteUnicodeString("MapleSurvivalPassBundle"); w.WriteInt(65); w.WriteLong(990); w.WriteLong(1490); w.WriteInt(20300001);
            w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts.OfType<MapleSurvivalPassBundleEvent>().Single(),
            Is.EqualTo(new MapleSurvivalPassBundleEvent(65, 990, 1490, 20300001)));
        Assert.That(m.Names, Is.EqualTo(new[]
        {
            (61, "ShutdownMapleSurvival"), (62, "ShutdownMapleSurvivalSquad"), (63, "ShutdownMapleSurvivalPass"),
            (64, "ShutdownSurvivalObserver"), (65, "MapleSurvivalPassBundle"), (77, "FinishPayback"),
        }), "the entry after the pass bundle is still read");
    }

    [Test]
    public void NpcShopGivePointAndResetPriceSaleKeepTheirShopAndValues()
    {
        // GameEventNpcShopGivePoint::vfunc_4 (gameevent.cpp:5380): id, i32 shop, u8 type, W xml; GameEventNpcShopResetPriceSale
        // (:5425): id, i32 shop, i32 rate. Both used to be read and dropped, so the shop never saw them
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(3);
            w.WriteUnicodeString("NpcShopGivePoint"); w.WriteInt(31); w.WriteInt(106); w.WriteByte(1);
            w.WriteUnicodeString("<ms2><x giveItemID=\"30000001\"/></ms2>");
            w.WriteUnicodeString("NpcShopResetPriceSale"); w.WriteInt(32); w.WriteInt(106); w.WriteInt(2500);
            Shutdown(w, 8, (2000006, 1));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts.OfType<NpcShopGivePointEvent>(),
            Is.EqualTo(new[] { new NpcShopGivePointEvent(31, 106, 1, "<ms2><x giveItemID=\"30000001\"/></ms2>") }));
        Assert.That(m.EventContexts.OfType<NpcShopResetPriceSaleEvent>(), Is.EqualTo(new[] { new NpcShopResetPriceSaleEvent(32, 106, 2500) }));
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 8 }), "the entry after them is still read");
    }

    [Test]
    public void NpcShopTalkKeepsItsShopAndText()
    {
        // GameEventNpcShopTalk::vfunc_4 (gameevent.cpp:5324): id, i32 shop, i32 text id. It used to be read and dropped with
        // the other three-int events, so the shop never showed its greeting
        var m = GameEventMessage.Read(Reader(w =>
        {
            w.WriteByte(1); w.WriteInt(2);
            w.WriteUnicodeString("NpcShopTalk"); w.WriteInt(41); w.WriteInt(106); w.WriteInt(72);
            Shutdown(w, 8, (2000006, 1));
        }));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts.OfType<NpcShopTalkEvent>(), Is.EqualTo(new[] { new NpcShopTalkEvent(41, 106, 72) }));
        Assert.That(m.Shutdowns.Select(e => e.Id), Is.EqualTo(new[] { 8 }), "the entry after it is still read");
    }
}
