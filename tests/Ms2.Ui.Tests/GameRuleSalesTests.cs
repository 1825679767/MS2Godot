using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CGameRule's gem upgrade (m_588), pet compose (m_e78) and remake (m_568) sale rates as the game event list sets them
/// (GameEventManagerCli Add, Remove, Update and Clear with the events' OnStart and vfunc_6).</summary>
public class GameRuleSalesTests
{
    static GameEventMessage Events(byte kind, params GameRuleSaleEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { GameRuleSaleEvents = e };

    static GameEventMessage Removed(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    static GameRuleSaleEvent Gem(int id, int rate) => new(GameRuleSaleKind.GemStoneUpgrade, id, rate);
    static GameRuleSaleEvent Pet(int id, int rate) => new(GameRuleSaleKind.PetCompose, id, rate);
    static GameRuleSaleEvent Remake(int id, int rate, int cls) => new(GameRuleSaleKind.Remake, id, rate, cls);

    /// <summary>GameEventSaleUGCDesign's rate map (m_8f0 under key 0, GetSaleUgcDesignRate @0x14047bab0): the largest running rate,
    /// unsigned, on a map of its own.</summary>
    [Test]
    public void TheDesignSaleRateIsTheLargestRunningOne()
    {
        var s = new GameRuleSales();
        Assert.That(s.UgcDesignRate, Is.EqualTo(0u), "no event");
        s.Apply(Events(0, new GameRuleSaleEvent(GameRuleSaleKind.UgcDesign, 1, 5000), new GameRuleSaleEvent(GameRuleSaleKind.UgcDesign, 2, 8000),
            Gem(3, 9000)));
        Assert.That((s.UgcDesignRate, s.GemStoneUpgradeRate), Is.EqualTo((8000u, 9000u)), "the largest design rate, apart from the gem rate");
        s.Apply(Removed(2));
        Assert.That(s.UgcDesignRate, Is.EqualTo(5000u));
        s.Apply(Events(3, new GameRuleSaleEvent(GameRuleSaleKind.UgcDesign, 1, -1)));
        Assert.That(s.UgcDesignRate, Is.EqualTo(uint.MaxValue), "a negative rate is a large unsigned one");
        s.Clear();
        Assert.That(s.UgcDesignRate, Is.EqualTo(0u));
    }

    static GameRuleSaleEvent AutoFish(int id, int sale, string name) => new(GameRuleSaleKind.AutoFishing, id, sale, Name: name);
    static GameRuleSaleEvent AutoPlay(int id, int sale, string name) => new(GameRuleSaleKind.AutoPlayInstrument, id, sale, Name: name);

    /// <summary>GameEventSaleAutoFishing / SaleAutoPlayInstrument (gameevent.cpp:1589-1606, :1648-1665): OnStart sets the rule's sale and
    /// package name (one value each, the last start wins), vfunc_6 sets 0 and ""; the getters give the default name when it is empty.
    /// The Cli classes refresh the push strip on each start and stop (gameeventcli.cpp:361-392).</summary>
    [Test]
    public void AutoFishingAndInstrumentEventsSetTheSaleAndPackageName()
    {
        var s = new GameRuleSales();
        int changed = 0;
        s.AutoActionChanged += () => changed++;
        Assert.That((s.AutoFishingSale, s.AutoFishingName, s.AutoPlayInstrumentSale, s.AutoPlayInstrumentName),
            Is.EqualTo((0u, "AutoFishing", 0u, "AutoPlayInstrument")), "no event: the default names");
        s.Apply(Events(0, AutoFish(1, 2000, "FishEvent"), AutoPlay(2, 500, "")));
        Assert.That((s.AutoFishingSale, s.AutoFishingName, s.AutoPlayInstrumentSale, s.AutoPlayInstrumentName),
            Is.EqualTo((2000u, "FishEvent", 500u, "AutoPlayInstrument")), "an empty name reads as the default");
        Assert.That(changed, Is.EqualTo(2));
        s.Apply(Events(1, AutoFish(1, 9000, "Other")));
        Assert.That((s.AutoFishingSale, s.AutoFishingName), Is.EqualTo((2000u, "FishEvent")), "an id already held is not started again");
        s.Apply(Events(0, AutoFish(3, 1000, "Second")));
        Assert.That((s.AutoFishingSale, s.AutoFishingName), Is.EqualTo((1000u, "Second")), "the last start wins, not the largest sale");
        s.Apply(Removed(1));
        Assert.That((s.AutoFishingSale, s.AutoFishingName), Is.EqualTo((0u, "AutoFishing")), "any stop clears the rule's value");
        s.Apply(Events(3, AutoPlay(2, 300, "Renamed")));
        Assert.That((s.AutoPlayInstrumentSale, s.AutoPlayInstrumentName), Is.EqualTo((300u, "Renamed")), "an update stops, then starts");
        changed = 0;
        s.Clear();
        Assert.That((s.AutoFishingSale, s.AutoPlayInstrumentSale, s.AutoPlayInstrumentName), Is.EqualTo((0u, 0u, "AutoPlayInstrument")));
        Assert.That(changed, Is.EqualTo(1), "Clear refreshes the strip");
        changed = 0;
        s.Clear();
        Assert.That(changed, Is.EqualTo(0), "nothing was running");
    }

    static GameRuleSaleEvent Reward(int id, int type, string xml) => new(GameRuleSaleKind.MasteryReward, id, type, Name: xml);
    static GameRuleSaleEvent OpenTab(int id, string tab) => new(GameRuleSaleKind.MeratMarketOpenTab, id, 0, Name: tab);

    /// <summary>GameEventMasteryReward OnStart (@0x1403c7ca0) skips a type of 0, else CGameEventValueMasteryReward::Load (@0x140423b10) keeps the
    /// "v" children of the xml root (any name) with a fieldID and a rate, the first of a repeated field, under the event id, unless that id is
    /// held; GetRate (@0x1404239c0) sums the events; vfunc_6 Remove drops the id.</summary>
    [Test]
    public void MasteryRewardEventsKeepTheirFieldRatesUnderTheEventId()
    {
        var s = new GameRuleSales();
        Assert.That(s.MasteryRewardRate(2, 100), Is.EqualTo(0), "no event");
        s.Apply(Events(0, Reward(1, 2, "<any><v fieldID=\"100\" rate=\"50\"/><v fieldID=\"100\" rate=\"90\"/><v fieldID=\"0\" rate=\"7\"/><v fieldID=\"101\" rate=\"0\"/><w fieldID=\"102\" rate=\"4\"/></any>")));
        Assert.That(s.MasteryRewardRate(2, 100), Is.EqualTo(50), "the first of a repeated field wins");
        Assert.That(s.MasteryRewardRate(2, 0) + s.MasteryRewardRate(2, 101) + s.MasteryRewardRate(2, 102), Is.EqualTo(0), "zero ids and rates and other children are skipped");
        Assert.That(s.MasteryRewardRate(3, 100), Is.EqualTo(0), "the rate is under the event's mastery type");
        s.Apply(Events(0, Reward(2, 2, "<x><v fieldID=\"100\" rate=\"25\"/></x>"), Reward(3, 0, "<x><v fieldID=\"100\" rate=\"1000\"/></x>"), Reward(4, 2, "not xml")));
        Assert.That(s.MasteryRewardRate(2, 100), Is.EqualTo(75), "GetRate sums the held events; type 0 and a broken xml add nothing");
        s.Apply(Events(0, Reward(5, 6, "<x><v fieldID=\" 200 \" rate=\"\t8 \"/></x>")));
        Assert.That(s.MasteryRewardRate(6, 200), Is.EqualTo(8), "white space around a number is accepted");
        s.Apply(Removed(5));
        s.Apply(Events(1, Reward(2, 2, "<x><v fieldID=\"100\" rate=\"999\"/></x>")));
        Assert.That(s.MasteryRewardRate(2, 100), Is.EqualTo(75), "an id already held is not loaded again");
        s.Apply(Removed(1));
        Assert.That(s.MasteryRewardRate(2, 100), Is.EqualTo(25), "vfunc_6 removes that event's rates");
        s.Apply(Events(3, Reward(2, 4, "<x><v fieldID=\"7\" rate=\"3\"/></x>")));
        Assert.That((s.MasteryRewardRate(2, 100), s.MasteryRewardRate(4, 7)), Is.EqualTo((0, 3)), "an update removes, then loads");
        s.Clear();
        Assert.That(s.MasteryRewardRate(4, 7), Is.EqualTo(0));
    }

    /// <summary>GameEventMeratMarketOpenTab OnStart (@0x1403c80f0) SetTab(name); vfunc_6 (@0x1403c8140) SetTab(""): one value, the last start wins,
    /// any stop clears it.</summary>
    [Test]
    public void MeratMarketOpenTabEventSetsTheTabNameUntilAnyStop()
    {
        var s = new GameRuleSales();
        Assert.That(s.MeratMarketOpenTab, Is.EqualTo(""));
        s.Apply(Events(0, OpenTab(1, "red")));
        Assert.That(s.MeratMarketOpenTab, Is.EqualTo("red"));
        s.Apply(Events(1, OpenTab(1, "blue")));
        Assert.That(s.MeratMarketOpenTab, Is.EqualTo("red"), "an id already held is not started again");
        s.Apply(Events(0, OpenTab(2, "limited")));
        Assert.That(s.MeratMarketOpenTab, Is.EqualTo("limited"), "the last start wins");
        s.Apply(Removed(1));
        Assert.That(s.MeratMarketOpenTab, Is.EqualTo(""), "a stop of any of the events clears the name");
        s.Apply(Events(3, OpenTab(2, "home")));
        Assert.That(s.MeratMarketOpenTab, Is.EqualTo("home"), "an update stops, then starts");
        s.Clear();
        Assert.That(s.MeratMarketOpenTab, Is.EqualTo(""));
    }

    static GameRuleSaleEvent Chat(int id, int world, int channel) =>
        new(GameRuleSaleKind.SuperChat, id, 10000, WorldRate: world, ChannelRate: channel);

    /// <summary>GameEventSaleChat (gameevent.cpp:579-642): OnStart SetChatMeratRates puts m_d0 (10000), m_d4 and m_d8 on the super, world
    /// and channel maps under one event id; each map keeps its largest running rate; vfunc_6 RemoveChatMeratRates removes all three.</summary>
    [Test]
    public void ASaleChatEventSetsTheSuperWorldAndChannelRates()
    {
        var s = new GameRuleSales();
        Assert.That((s.SuperChatRate, s.WorldChatRate, s.ChannelChatRate), Is.EqualTo((0u, 0u, 0u)), "no event");
        s.Apply(Events(0, Chat(1, 2500, 4000), Chat(2, 1000, 9000), Gem(3, 700)));
        Assert.That((s.SuperChatRate, s.WorldChatRate, s.ChannelChatRate), Is.EqualTo((10000u, 2500u, 9000u)), "the largest rate of each map");
        Assert.That(s.GemStoneUpgradeRate, Is.EqualTo(700u), "the other maps are apart");
        s.Apply(Events(1, Chat(1, 8000, 8000)));
        Assert.That(s.WorldChatRate, Is.EqualTo(2500u), "an id already held is not started again");
        s.Apply(Removed(1));
        Assert.That((s.SuperChatRate, s.WorldChatRate, s.ChannelChatRate), Is.EqualTo((10000u, 1000u, 9000u)));
        s.Apply(Events(3, Chat(2, 300, 0)));
        Assert.That((s.WorldChatRate, s.ChannelChatRate), Is.EqualTo((300u, 0u)), "an update replaces the held event's rates");
        s.Clear();
        Assert.That((s.SuperChatRate, s.WorldChatRate, s.ChannelChatRate), Is.EqualTo((0u, 0u, 0u)), "Clear runs every vfunc_6");
    }

    /// <summary>NotifyGameEventChanged("SaleChat") (UIMessenger::FUN_141a0f550, uimessenger.cpp:1254): raised with the new rates in place.</summary>
    [Test]
    public void AChatSaleIsNotifiedWhenItStartsAndWhenItEnds()
    {
        var s = new GameRuleSales();
        var seen = new List<(uint, uint)>();
        s.ChatSaleChanged += () => seen.Add((s.WorldChatRate, s.ChannelChatRate));
        s.Apply(Events(0, Gem(3, 700)));
        Assert.That(seen, Is.Empty, "another sale");
        s.Apply(Events(0, Chat(1, 2500, 4000)));
        Assert.That(seen, Is.EqualTo(new[] { (2500u, 4000u) }));
        s.Apply(Removed(1));
        Assert.That(seen.Last(), Is.EqualTo((0u, 0u)));
        Assert.That(seen, Has.Count.EqualTo(2));
        s.Clear();
        Assert.That(seen, Has.Count.EqualTo(2), "no chat sale held");
        s.Apply(Events(0, Chat(2, 100, 200), Chat(4, 100, 200)));
        seen.Clear();
        s.Clear();
        Assert.That(seen, Is.EqualTo(new[] { (0u, 0u) }), "once for all");
    }

    /// <summary>CGameRule::GetWorldChatMeratCost (@0x140477210) = FUN_140482050(constant, rate) (gamerule.cpp:360).</summary>
    [TestCase(5u, 0u, 5u)]
    [TestCase(5u, 2000u, 4u)]
    [TestCase(5u, 10000u, 0u)]
    [TestCase(2u, 5000u, 1u)]
    public void TheChatPriceIsTheConstantCutByTheRate(uint value, uint rate, uint price) =>
        Assert.That(GameRuleSales.ApplyRate(value, rate), Is.EqualTo(price));

    /// <summary>FUN_14088df20 (@0x14088df20): rate 0 keeps the value, the whole gives 0, else value * (total - rate) / total, the
    /// product in 64 bits and the division signed (toward zero); a rate past the whole wraps total - rate as unsigned 32 bits.</summary>
    [Test]
    public void TheRemainingShareIsTheClientsSignedDivision()
    {
        Assert.That(GameRuleSales.RemainingShare(0, 10000, 12345), Is.EqualTo(12345));
        Assert.That(GameRuleSales.RemainingShare(10000, 10000, 12345), Is.EqualTo(0));
        Assert.That(GameRuleSales.RemainingShare(8000, 10000, 3000), Is.EqualTo(600));
        Assert.That(GameRuleSales.RemainingShare(3333, 10000, 999), Is.EqualTo(666), "999 * 6667 / 10000 = 666.03");
        Assert.That(GameRuleSales.RemainingShare(5000, 10000, -1001), Is.EqualTo(-500), "signed, toward zero");
        Assert.That(GameRuleSales.RemainingShare(10001, 10000, 1), Is.EqualTo(429496), "(u32)(10000 - 10001) = 4294967295");
        Assert.That(GameRuleSales.RemainingShare(uint.MaxValue, 10000, 2), Is.EqualTo(2), "(u32)(10000 + 1) * 2 / 10000");
    }

    [Test]
    public void EachKindKeepsTheLargestRunningRate()
    {
        var s = new GameRuleSales();
        Assert.That((s.GemStoneUpgradeRate, s.PetComposeRate, s.RemakeRate(3)), Is.EqualTo((0u, 0u, 0u)), "no event");
        s.Apply(Events(0, Gem(1, 2000), Gem(2, 3000), Pet(3, 1500)));
        Assert.That(s.GemStoneUpgradeRate, Is.EqualTo(3000u), "the largest gem rate");
        Assert.That(s.PetComposeRate, Is.EqualTo(1500u), "the pet compose rate on its own map");
        s.Apply(Events(1, Gem(1, 9000)));
        Assert.That(s.GemStoneUpgradeRate, Is.EqualTo(3000u), "an id already held is not started again");
        s.Apply(Removed(2));
        Assert.That(s.GemStoneUpgradeRate, Is.EqualTo(2000u), "the largest of the rest");
        s.Apply(Events(3, Gem(1, 500)));
        Assert.That(s.GemStoneUpgradeRate, Is.EqualTo(500u), "an update replaces the held event's rate");
        s.Apply(Removed(1, 3));
        Assert.That((s.GemStoneUpgradeRate, s.PetComposeRate), Is.EqualTo((0u, 0u)), "no event left");
    }

    [Test]
    public void TheRemakeRateIsTheLargerOfTheClassAndAll()
    {
        // GetRemakeSaleRate (@0x140478db0): max(m_568[type], m_568[0])
        var s = new GameRuleSales();
        s.Apply(Events(0, Remake(10, 2000, 3), Remake(11, 1000, 0), Remake(12, 4000, 1)));
        Assert.That(s.RemakeRate(3), Is.EqualTo(2000u), "the pet class over all");
        Assert.That(s.RemakeRate(2), Is.EqualTo(1000u), "a class with none takes the all rate");
        Assert.That(s.RemakeRate(1), Is.EqualTo(4000u));
        s.Apply(Removed(10));
        Assert.That(s.RemakeRate(3), Is.EqualTo(1000u), "the removal finds the class of its id");
        s.Apply(Events(3, Remake(11, 3000, 3)));
        Assert.That((s.RemakeRate(3), s.RemakeRate(2)), Is.EqualTo((3000u, 0u)), "an update can move the event's class");
    }

    [Test]
    public void TheRemakeRateOfAnItemFollowsItsClass()
    {
        // FUN_140478cd0: armor (equip subtype 0xd-0x11, 0x16) 1, accessory (0xc, 0x12-0x15) 2, pet 3, else 0
        static Items.ItemData Equip(int sub) => new() { Type = 1, Subtype = sub };
        var s = new GameRuleSales();
        s.Apply(Events(0, Remake(1, 1000, 1), Remake(2, 2000, 2), Remake(3, 3000, 3)));
        foreach (int sub in new[] { 0xd, 0xe, 0xf, 0x10, 0x11, 0x16 })
            Assert.That(s.RemakeRateOf(Equip(sub)), Is.EqualTo(1000u), $"armor subtype {sub:x}");
        foreach (int sub in new[] { 0xc, 0x12, 0x13, 0x14, 0x15 })
            Assert.That(s.RemakeRateOf(Equip(sub)), Is.EqualTo(2000u), $"accessory subtype {sub:x}");
        Assert.That(s.RemakeRateOf(new Items.ItemData { Type = 0xb }), Is.EqualTo(3000u), "a pet");
        Assert.That(s.RemakeRateOf(Equip(0x32)), Is.Zero, "a weapon has no class rate");
        Assert.That(s.RemakeRateOf(null), Is.Zero);
        s.Apply(Events(0, Remake(4, 500, 0)));
        Assert.That(s.RemakeRateOf(Equip(0x32)), Is.EqualTo(500u), "the all rate reaches any item");
    }

    static GameRuleSaleEvent Fee(int id, int rate, long begin = 10, long end = 20) =>
        new(GameRuleSaleKind.BlackMarketFeeDiscount, id, rate, Begin: begin, End: end);

    [Test]
    public void TheBlackMarketFeeDiscountIsOneValueTheLastEventSets()
    {
        // CGameRule m_690/m_698/m_6a0: -1, 0, 0 from the ctor; OnStart (gameevent.cpp:1314) sets rate and times, vfunc_6 (:1325) resets
        var s = new GameRuleSales();
        Assert.That((s.BlackMarketFeeDiscountRate, s.BlackMarketFeeDiscountBegin, s.BlackMarketFeeDiscountEnd), Is.EqualTo((-1, 0L, 0L)));
        s.Apply(Events(0, Fee(1, 250, 100, 200)));
        Assert.That((s.BlackMarketFeeDiscountRate, s.BlackMarketFeeDiscountBegin, s.BlackMarketFeeDiscountEnd), Is.EqualTo((250, 100L, 200L)));
        s.Apply(Events(1, Fee(1, 900, 1, 2)));
        Assert.That(s.BlackMarketFeeDiscountRate, Is.EqualTo(250), "an id already held is not started again");
        s.Apply(Events(3, Fee(1, 0, 5, 6)));
        Assert.That((s.BlackMarketFeeDiscountRate, s.BlackMarketFeeDiscountBegin), Is.EqualTo((0, 5L)), "an update restarts it; rate 0 is a discount of everything");
        s.Apply(Removed(1));
        Assert.That((s.BlackMarketFeeDiscountRate, s.BlackMarketFeeDiscountBegin, s.BlackMarketFeeDiscountEnd), Is.EqualTo((-1, 0L, 0L)));
        s.Apply(Events(0, Fee(2, 10000)));
        Assert.That(s.BlackMarketFeeDiscountRate, Is.EqualTo(10000), "10000 is inside Unk_GameEventIntRange(0, 10000)");
        s.Clear();
        Assert.That(s.BlackMarketFeeDiscountRate, Is.EqualTo(-1), "Clear runs every vfunc_6");
    }

    [Test]
    public void ABlackMarketFeeDiscountOutsideItsRangeSetsNothing()
    {
        var s = new GameRuleSales();
        s.Apply(Events(0, Fee(1, 10001), Fee(2, -5)));
        Assert.That(s.BlackMarketFeeDiscountRate, Is.EqualTo(-1), "OnStart asserts and does not call SetBlackMarketFeeDiscount");
        s.Apply(Events(0, Fee(3, 100)));
        s.Apply(Removed(1));
        Assert.That(s.BlackMarketFeeDiscountRate, Is.EqualTo(-1), "the held event's vfunc_6 resets even when it never started");
    }

    [Test]
    public void ApplyPetComposeSaleScalesOnlyWithARate()
    {
        // ApplyPetComposeSale (@0x14047f670): the value at rate 0, else FUN_140482050 (value * (1 - rate / 10000) + 1e-06)
        var s = new GameRuleSales();
        Assert.That(s.ApplyPetComposeSale(12345), Is.EqualTo(12345));
        s.Apply(Events(0, Pet(3, 2500)));
        Assert.That(s.ApplyPetComposeSale(12345), Is.EqualTo(9258));
        Assert.That(s.ApplyPetComposeSale(1000), Is.EqualTo(750));
    }

    [Test]
    public void ANewGameSceneEndsEveryEvent()
    {
        var s = new GameRuleSales();
        s.Apply(Events(3, Gem(8, 4000), Pet(9, 2000), Remake(10, 1000, 0)));
        Assert.That((s.GemStoneUpgradeRate, s.PetComposeRate, s.RemakeRate(3)), Is.EqualTo((4000u, 2000u, 1000u)), "an update of an id not held starts it");
        s.Clear();
        Assert.That((s.GemStoneUpgradeRate, s.PetComposeRate, s.RemakeRate(3)), Is.EqualTo((0u, 0u, 0u)));
        s.Apply(Events(0, Gem(8, 1500)));
        Assert.That(s.GemStoneUpgradeRate, Is.EqualTo(1500u), "the id can start again after the clear");
    }
}
