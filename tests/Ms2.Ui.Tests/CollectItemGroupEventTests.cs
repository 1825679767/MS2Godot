using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The collect item group event window (uicollectitemgroupeventdialog, UICollectItemGroupEventDialog 0x4f81,
/// uicollectitemgroupeventdialog.cpp): <see cref="CollectItemGroupBoard"/> over the held events, the user value 0x898, the bag and the worn
/// items, and the movie of <see cref="CollectItemGroupEventDialogController"/> on the restored data (MS2_DATA) and the GMS2 data
/// (MS2_GMS2_DATA). Neither data set has a collect item group event row, so the event is injected. The board and the controller are new, so
/// these do not compile on the old code.
/// </summary>
[DataFixture]
public class CollectItemGroupEventTests
{
    const long Begin = 1_700_000_000;
    const long Day = 86_400;
    const int EventId = 40;
    const int A = 20000004, B = 20000005, C = 20000006, Reward = 30000001;

    static GuildStorageItem Item(int id, int rank, int count) => new(id, rank, count, false, false, false, false);

    static CollectItemGroupEvent Event(int id, int eventId, params GuildStorageItem[] conditions) =>
        new(id, eventId, "collect_name", Begin, Begin + 30 * Day, conditions, Item(Reward, 1, 1));

    static CollectItemGroupEvent Event(params GuildStorageItem[] conditions) => Event(5, EventId, conditions.Length > 0 ? conditions : new[] { Item(A, 1, 2), Item(B, 1, 1), Item(C, 1, 1) });

    sealed class Rig
    {
        public List<CollectItemGroupEvent> Held = new();
        public long Now = Begin + 12 * 3600;
        public long Msec = 1000;
        public Dictionary<(int, int), int> Bag = new();
        public HashSet<int> Worn = new();
        public GameEventUserValues Values;
        public CollectItemGroupBoard Board;
        public List<IOutPacket> Sent = new();
        public Rig(params CollectItemGroupEvent[] events)
        {
            Held.AddRange(events);
            Values = new GameEventUserValues(() => Now);
            Board = new CollectItemGroupBoard
            {
                Events = () => Held, Values = Values, Send = Sent.Add, NowMsec = () => Msec, Throttle = new PacketThrottle(),
                ItemCount = (id, rarity) => Bag.Where(kv => kv.Key.Item1 == id && (rarity == 0 || kv.Key.Item2 == rarity)).Sum(kv => kv.Value),
                Worn = Worn.Contains,
            };
        }
        public void Receive(int eventId, string v) =>
            Values.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(CollectItemGroupBoard.ReceivedType, eventId, v, Begin + 1000 * Day) }));
    }

    /// <summary>The global client asks the bag alone (GMS2 @0x140644ae0): a worn item is not held, and the reward is not asked for.</summary>
    [Test]
    public void AWornItemDoesNotCountForTheGlobalClient()
    {
        var e = Event(Item(B, 1, 1));
        var r = new Rig(e);
        r.Worn.Add(B);
        Assert.That((r.Board.HasItem(B, 1, 1), r.Board.IsComplete(e)), Is.EqualTo((true, true)), "the Korean rule");
        r.Board.BagOnly = true;
        Assert.That((r.Board.HasItem(B, 1, 1), r.Board.IsComplete(e)), Is.EqualTo((false, false)));
        r.Bag[(B, 1)] = 1;
        Assert.That((r.Board.HasItem(B, 1, 1), r.Board.IsComplete(e)), Is.EqualTo((true, true)), "in the bag");
    }

    [Test]
    public void AConditionIsHeldByTheBagCountOrAWornSingleItem()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.HasItem(A, 1, 2), Is.False);
        r.Bag[(A, 1)] = 1;
        Assert.That(r.Board.HasItem(A, 1, 2), Is.False, "1 of 2");
        r.Bag[(A, 1)] = 2;
        Assert.That(r.Board.HasItem(A, 1, 2), Is.True);
        Assert.That(r.Board.HasItem(A, 0, 2), Is.True, "rarity 0 is any");
        Assert.That(r.Board.HasItem(A, 2, 1), Is.False, "another rarity");
        r.Worn.Add(B);
        Assert.That(r.Board.HasItem(B, 1, 1), Is.True, "worn counts for exactly one");
        Assert.That(r.Board.HasItem(B, 1, 2), Is.False, "worn does not count for two");
    }

    [Test]
    public void TheEventIsCompleteWhenEveryConditionOfTheMapIsHeldAndTheFirstOfEqualKeysCounts()
    {
        var e = Event(Item(A, 1, 2), Item(A, 1, 3), Item(B, 1, 1));
        var r = new Rig(e);
        Assert.That(CollectItemGroupBoard.ConditionKeys(e).Select(kv => (kv.Key, kv.Value)), Is.EqualTo(new[] { ((A, 1), 2), ((B, 1), 1) }));
        r.Bag[(A, 1)] = 1; r.Bag[(B, 1)] = 1;
        Assert.That(r.Board.IsComplete(e), Is.False, "the first of the equal keys asks for 2");
        r.Bag[(A, 1)] = 2;
        Assert.That(r.Board.IsComplete(e), Is.True);
        Assert.That(r.Board.IsComplete(null), Is.False);
    }

    [Test]
    public void TheRewardIsReceivedWhenTheUserValueIsAboveZeroUnderTheEventId()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.Received(r.Held[0]), Is.False);
        r.Receive(EventId, "0");
        Assert.That(r.Board.Received(r.Held[0]), Is.False);
        r.Receive(EventId, "1");
        Assert.That(r.Board.Received(r.Held[0]), Is.True);
        r.Receive(EventId + 1, "1");
        Assert.That(r.Board.Received(Event(6, EventId + 2, Item(A, 1, 1), Item(B, 1, 1))), Is.False, "another event id");
    }

    [Test]
    public void TheRequestIsSentOnlyWhenCompleteAndOncePerSecond()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.Receive(r.Held[0]), Is.False, "not complete");
        Assert.That(r.Sent, Is.Empty);
        r.Bag[(A, 1)] = 2; r.Bag[(B, 1)] = 1; r.Bag[(C, 1)] = 1;
        Assert.That(r.Board.Receive(r.Held[0]), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new CollectItemGroupRewardRequest(EventId) }));
        r.Msec += 500;
        Assert.That(r.Board.Receive(r.Held[0]), Is.False, "throttled");
        r.Msec += 600;
        Assert.That(r.Board.Receive(r.Held[0]), Is.True);
        Assert.That(r.Sent, Has.Count.EqualTo(2));
    }

    // ---- the movie ----

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();
    static (PackSet, MovieSource) SetData()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Opened
    {
        public CollectItemGroupEventDialogController C; public UiHost Host; public Runtime Rt; public Player P; public UiModel Model;
    }

    /// <summary>Loads the dialog on the data set; both data sets have the movie.</summary>
    static Opened Open(string set, Rig r)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var o = new Opened();
        var c = new CollectItemGroupEventDialogController(r.Board);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        o.C = c; o.Host = host; o.Rt = rt; o.P = p; o.Model = model;
        return o;
    }

    static bool Visible(Opened o, object target) => Rt.ToBoolean(o.Host.Get(target, "visible"));

    /// <summary>The event's name through GetString (@0x14087ede0), which replaces the value words of the text it finds.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ATabNamesTheEventInTheOwnGendersForm(string set)
    {
        var tables = GameTables.Shared(SetData().Item1, "en");
        var before = tables.ReservedWords.LocalPlayerGender;
        try
        {
            tables.ReservedWords.LocalPlayerGender = () => 1;
            tables.GameEventStrings.SetString("words", "$male:King,female:Queen$ of snow");
            var o = Open(set, new Rig(Event() with { Name = "$words$" }));
            Assert.That(o.C.ButtonLabel(0), Does.Contain("Queen of snow").And.Not.Contain("$"));
        }
        finally { tables.ReservedWords.LocalPlayerGender = before; tables.GameEventStrings.RemoveString("words"); }
    }

    /// <summary>The window stays open: a tab whose text names the user is written again when streamer mode is switched.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ATabThatNamesTheUserFollowsStreamerMode(string set)
    {
        var tables = GameTables.Shared(SetData().Item1, "en");
        try
        {
            tables.GameEventStrings.SetString("words", "$MyPCName$'s snow");
            var o = Open(set, new Rig(Event() with { Name = "$words$" }));
            bool on = false;
            o.Model.Player.Name = "Fixture";
            o.Model.StreamerMode = () => on;
            o.C.OnStreamerModeChanged();
            Assert.That(o.C.ButtonLabel(0), Does.Contain("Fixture's snow"));
            on = true;
            o.C.OnStreamerModeChanged();
            Assert.That(o.C.ButtonLabel(0), Does.Contain("'s snow").And.Not.Contain("Fixture"));
        }
        finally { tables.GameEventStrings.RemoveString("words"); }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheTabsAreTheHeldEventsAndTheFirstIsShownWithItsConditionPanel(string set)
    {
        var r = new Rig(Event(), Event(6, 41, Item(A, 1, 1), Item(B, 1, 1)));
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.Movie, Is.EqualTo("uicollectitemgroupeventdialog"));
        Assert.That(c.Contexts, Has.Count.EqualTo(2));
        Assert.That(c.Selected, Is.EqualTo(0));
        Assert.That(Visible(o, o.Host.Child("m_eventButton0")), Is.True);
        Assert.That(Visible(o, o.Host.Child("m_eventButton1")), Is.True);
        Assert.That(Visible(o, o.Host.Child("m_eventButton2")), Is.False, "no third event");
        Assert.That(c.ButtonLabel(0), Does.Contain("collect_name").Or.Not.Empty);
        var cond = o.Host.Child("m_conditionItem");
        Assert.That(Visible(o, cond), Is.True);
        Assert.That(Visible(o, o.Host.Child("item_panel3", cond)), Is.True, "3 conditions");
        Assert.That(Visible(o, o.Host.Child("item_panel2", cond)), Is.False);
        Assert.That(c.SlotCount, Is.EqualTo(4), "3 conditions and the reward");
        c.SelectEvent(1);
        Assert.That(c.Selected, Is.EqualTo(1));
        Assert.That(Visible(o, o.Host.Child("item_panel2", cond)), Is.True, "2 conditions");
        Assert.That(Visible(o, o.Host.Child("item_panel3", cond)), Is.False);
        c.SelectEvent(2);
        Assert.That(c.Selected, Is.EqualTo(1), "no such event");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheReceiveButtonFollowsTheConditionsAndTheReceivedValueAndAClickSends(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        var c = o.C;
        var button = o.Host.Child("m_recieveItemButton");
        Assert.That(Rt.ToBoolean(o.Host.Get(button, "enabled")), Is.False, "nothing held");
        r.Bag[(A, 1)] = 2; r.Bag[(B, 1)] = 1; r.Bag[(C, 1)] = 1;
        c.Refresh();
        Assert.That(Rt.ToBoolean(o.Host.Get(button, "enabled")), Is.True, "complete");
        Assert.That(Visible(o, o.Host.Child("m_effect", o.Host.Child("m_rewardPanel"))), Is.True);
        o.Host.Invoke(button, "dispatchEvent", o.Host.RT.Construct(o.Host.RT.GetClass("flash.events.Event"), new object[] { "buttonClick" }));
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new CollectItemGroupRewardRequest(EventId) }), "the click sends the request");
        r.Receive(EventId, "1");                      // the 0x898 listener refreshes the window
        Assert.That(Rt.ToBoolean(o.Host.Get(button, "enabled")), Is.False, "received");
        Assert.That(Visible(o, o.Host.Child("m_effect", o.Host.Child("m_rewardPanel"))), Is.False);
        r.Msec += 5000;
        c.OnReceive();
        Assert.That(r.Sent, Has.Count.EqualTo(2), "OnReceive (@0x140be8ba0) gates on complete only: the disabled button is what stops a received event");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutAnEventTheWindowOpensEmptyAndTheValueListenerComesOffAtTheClose(string set)
    {
        var r = new Rig();
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.Selected, Is.EqualTo(-1));
        Assert.That(Visible(o, o.Host.Child("m_eventButton0")), Is.False);
        c.OnReceive();
        Assert.That(r.Sent, Is.Empty);
        r.Held.Add(Event());
        c.Close();
        for (int i = 0; i < 5; i++) o.P.Tick();
        r.Receive(EventId, "1");
        Assert.That(c.SlotCount, Is.EqualTo(0));
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    /// <summary>OnLoadComplete's BindCloseButton("m_closeButton") (uicollectitemgroupeventdialog.cpp:141): a click on the X closes the
    /// window with its tween (vfunc_67 = UIDialog's, :179-182) and the close unloads it.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheXClosesTheWindow(string set)
    {
        var r = new Rig();
        var o = Open(set, r);
        int unloads = 0;
        o.C.Unloaded += () => unloads++;
        var x = o.Host.Child("m_closeButton");
        Assert.That(x, Is.Not.Null, "the movie's X");
        o.Host.Invoke(x, "dispatchEvent", o.Host.RT.Construct(o.Host.RT.GetClass("flash.events.Event"), new object[] { "buttonClick" }));
        for (int i = 0; i < 120 && !o.C.IsClosed; i++) o.P.Tick();
        Assert.That((o.C.IsClosed, unloads), Is.EqualTo((true, 1)), "the X closes and unloads the window");
        Assert.That(o.Rt.Errors, Is.Empty);
    }
}
