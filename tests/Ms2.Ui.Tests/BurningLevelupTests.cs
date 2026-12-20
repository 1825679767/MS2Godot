using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The burning level-up event's client side (GameEventBurningLevelupCli, gameeventcli.cpp:1141-1330, and UIBurningEventWidgetDialog,
/// uileveluppackagewidgetdialog.cpp): <see cref="BurningLevelupEvents"/> over the held contexts and the player's event values (list 0:
/// 2000 the picked character, 0x7d1 reached, 0x7d2 the reward taken, 0x7d3 the jumping notify flag). Neither data set has a burning
/// event row (the server sends them), so the events here are injected. The events class is new, so these do not compile on the old code;
/// the old widget never opened and the old name tag condition was never met.
/// </summary>
public class BurningLevelupTests
{
    internal const long Now = 1_700_000_000, Me = 5_000_000_123;

    internal static BurningLevelupEvent Event(int id, int eventId, int rewards = 1, short symbol = 31, int target = 0, bool jumping = false,
        string notify = "s_notify", int rewardId = 20000001) =>
        new(id, eventId, Now + 86_400, 20, 50, 2, 0, "s_set", "s_set_bottom", "s_desc", "s_title_" + eventId, symbol, new[] { 10 },
            Enumerable.Range(0, rewards).Select(i => new GuildStorageItem(rewardId + i, 3, 1 + i, false, false, false, false)).ToList(),
            jumping ? new GuildStorageItem(30000001, 4, 2, false, false, false, false) : null, target, 0, "s_jdesc", jumping ? notify : "", "s_done");

    internal static GameEventMessage Msg(byte kind, params BurningLevelupEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    internal static GameEventUserValues Values(params (int Type, int EventId, long Value)[] v)
    {
        var values = new GameEventUserValues(() => Now);
        values.Apply(new GameEventUserValueMessage(0, 0, v.Select(x => new GameEventVariable(x.Type, x.EventId, x.Value.ToString(), Now + 100)).ToList()));
        return values;
    }

    static BurningLevelupEvents Held(params BurningLevelupEvent[] e)
    {
        var b = new BurningLevelupEvents();
        b.Apply(Msg(0, e));
        return b;
    }

    [Test]
    public void TheWidgetContextIsTheFirstWithRewardsPickedForMeAndNotTaken()
    {
        // vfunc_84/85: in start order, skip no rewards, picked for another character, reward taken
        var b = Held(Event(1, 101, rewards: 0), Event(2, 102), Event(3, 103), Event(4, 104), Event(5, 105));
        var v = Values((2000, 101, Me), (2000, 102, Me + 1), (2000, 103, Me), (0x7d2, 103, 1), (2000, 104, Me), (2000, 105, Me));
        Assert.That(b.WidgetContext(v, Me)?.EventId, Is.EqualTo(104));
        Assert.That(b.WidgetContext(v, Me + 1)?.EventId, Is.EqualTo(102));
        Assert.That(b.WidgetContext(Values(), Me), Is.Null, "not picked");
        Assert.That(b.WidgetContext(null, Me), Is.Null, "no values");
        Assert.That(new BurningLevelupEvents().WidgetContext(v, Me), Is.Null, "no event");
    }

    [Test]
    public void AValuePastItsExpiryCountsAsNotSet()
    {
        var b = Held(Event(1, 101));
        var v = new GameEventUserValues(() => Now);
        v.Apply(new GameEventUserValueMessage(0, 0, new[] { new GameEventVariable(2000, 101, Me.ToString(), Now) }));
        Assert.That(b.WidgetContext(v, Me), Is.Null);
    }

    [Test]
    public void TheClaimNeedsRewardsPickedReachedAndNotTaken()
    {
        // vfunc_86: each rejected case
        var b = Held(Event(1, 101), Event(2, 102, rewards: 0));
        Assert.That(b.CanClaim(101, Values((2000, 101, Me), (0x7d1, 101, 1)), Me), Is.True);
        Assert.That(b.CanClaim(999, Values((2000, 999, Me), (0x7d1, 999, 1)), Me), Is.False, "no such event");
        Assert.That(b.CanClaim(102, Values((2000, 102, Me), (0x7d1, 102, 1)), Me), Is.False, "no reward items");
        Assert.That(b.CanClaim(101, Values((2000, 101, Me + 1), (0x7d1, 101, 1)), Me), Is.False, "picked for another character");
        Assert.That(b.CanClaim(101, Values((2000, 101, Me)), Me), Is.False, "not reached");
        Assert.That(b.CanClaim(101, Values((2000, 101, Me), (0x7d1, 101, 1), (0x7d2, 101, 1)), Me), Is.False, "taken");
    }

    [Test]
    public void TheWidgetEventIsTheLastStartedAndAnyEndClearsIt()
    {
        var b = new BurningLevelupEvents();
        b.Apply(Msg(0, Event(1, 101), Event(2, 102)));
        Assert.That(b.WidgetEvent?.EventId, Is.EqualTo(102));
        b.Apply(Removed(1));            // vfunc_6 of the other event: SetEvent(0) as well
        Assert.That(b.WidgetEvent, Is.Null);
        Assert.That(b.Held.All.Select(e => e.EventId), Is.EqualTo(new[] { 102 }));
        b.Apply(Msg(1, Event(3, 103)));
        Assert.That(b.WidgetEvent?.EventId, Is.EqualTo(103));
        b.Clear();
        Assert.That((b.WidgetEvent, b.Held.Count), Is.EqualTo(((BurningLevelupEvent)null, 0)));
    }

    [Test]
    public void TheNameTagIsMetForThePickedEventsSymbolUntilReached()
    {
        // FUN_140ce64e0: the widget's event, picked, not reached, the symbol as u16
        var b = Held(Event(1, 101, symbol: -3));
        var picked = Values((2000, 101, Me));
        Assert.That(b.NametagMet(0xfffd, picked, Me), Is.True);
        Assert.That(b.NametagMet(31, picked, Me), Is.False, "another symbol");
        Assert.That(b.NametagMet(0xfffd, Values((2000, 101, Me + 1)), Me), Is.False, "picked for another character");
        Assert.That(b.NametagMet(0xfffd, Values((2000, 101, Me), (0x7d1, 101, 1)), Me), Is.False, "reached");
        b.Apply(Removed(1));
        Assert.That(b.NametagMet(0xfffd, picked, Me), Is.False, "no widget event");
    }

    [Test]
    public void ALevelUpBelowTheTargetShowsTheNotifyBoxWhenFlagged()
    {
        // vfunc_10: level up only, a target level and a jumping item, picked, below the target with 0x7d3 set
        var b = Held(Event(1, 101, target: 30, jumping: true), Event(2, 102, target: 30), Event(3, 103, jumping: true), Event(4, 104, target: 30, jumping: true));
        var v = Values((2000, 101, Me), (0x7d3, 101, 1), (2000, 102, Me), (0x7d3, 102, 1), (2000, 103, Me), (0x7d3, 103, 1), (2000, 104, Me));
        var boxes = b.LevelBoxes(20, 21, v, Me);
        Assert.That(boxes, Is.EqualTo(new[] { new BurningLevelupEvents.Box("s_notify", new GuildStorageItem(30000001, 4, 2, false, false, false, false)) }));
        Assert.That(b.LevelBoxes(21, 21, v, Me), Is.Empty, "no level change");
        Assert.That(b.LevelBoxes(22, 21, v, Me), Is.Empty, "a level down");
        Assert.That(b.LevelBoxes(20, 21, v, Me + 1), Is.Empty, "picked for another character");
    }

    [Test]
    public void CrossingTheTargetShowsTheCompleteBoxWithTheFirstReward()
    {
        var b = Held(Event(1, 101, rewards: 2, target: 30, jumping: true), Event(2, 102, rewards: 0, target: 30, jumping: true));
        var v = Values((2000, 101, Me), (2000, 102, Me));
        var first = new GuildStorageItem(20000001, 3, 1, false, false, false, false);
        Assert.That(b.LevelBoxes(29, 30, v, Me), Is.EqualTo(new[] { new BurningLevelupEvents.Box("s_done", first), new BurningLevelupEvents.Box("s_done", null) }));
        Assert.That(b.LevelBoxes(25, 40, v, Me).Count, Is.EqualTo(2), "a jump past the target");
        Assert.That(b.LevelBoxes(30, 31, v, Me), Is.Empty, "already at the target");
        Assert.That(b.LevelBoxes(29, 0x1_001e, v, Me).Count, Is.EqualTo(2), "the levels are compared as u16");
    }

    [Test]
    public void TheJumpingItemReplyShowsTheNotifyBoxOfThatEventOnly()
    {
        // FUN_140ce7250 type 0x11: the events of that id with a notify key
        var b = Held(Event(1, 101, jumping: true), Event(2, 102, jumping: true), Event(3, 103, jumping: true, notify: ""), Event(4, 104));
        Assert.That(b.JumpingItemBoxes(101).Select(x => (x.TextKey, x.Item?.ItemId)), Is.EqualTo(new[] { ("s_notify", (int?)30000001) }));
        Assert.That(b.JumpingItemBoxes(103), Is.Empty, "no notify key");
        Assert.That(b.JumpingItemBoxes(104), Is.Empty, "no jumping block");
        Assert.That(b.JumpingItemBoxes(999), Is.Empty);
    }
}

/// <summary>The burning widget (UIBurningEventWidgetDialog, uileveluppackagewidgetdialog.cpp) over the tables of MS2_DATA and MS2_GMS2_DATA:
/// when it opens (vfunc_84), the data it sends (vfunc_85) and when the reward button sends EventReward 0x0f (vfunc_86).</summary>
[DataFixture]
public class BurningWidgetTests
{
    const long Me = BurningLevelupTests.Me;

    static UiModel NewModel() => new(GameTables.Shared(TestData.Packs(DataSets.Dir()), "en")) { HasLocalPlayer = true };

    static (BurningEventWidgetController W, List<int> Sent, BurningLevelupEvents Events) Widget(UiModel model, GameEventUserValues v,
        params BurningLevelupEvent[] e)
    {
        var events = new BurningLevelupEvents();
        events.Apply(BurningLevelupTests.Msg(0, e));
        var sent = new List<int>();
        var w = new BurningEventWidgetController(model) { Events = events, Values = () => v, CharacterId = () => Me, SendClaim = sent.Add };
        return (w, sent, events);
    }

    [Test]
    [GameData]
    public void EveryBurningSymbolOfTheDataAsksTheBurningEvents()
    {
        // CheckCondition NAMETAG_CONDITION_BURNING (nametagsymboltable.cpp:275): MyPC::FUN_1415275b0 with the symbol's own id
        var t = NewModel().Tables.NametagSymbols;
        var ids = t.Ids.Where(i => t.Get(i).Condition == NametagSymbols.Condition.Burning).ToList();
        TestContext.Out.WriteLine($"burning symbols: {ids.Count} of {t.Ids.Count()}");
        Assert.That(NametagSymbols.IsEvaluated(NametagSymbols.Condition.Burning), Is.True);
        foreach (var id in ids)
        {
            var events = new BurningLevelupEvents();
            events.Apply(BurningLevelupTests.Msg(0, BurningLevelupTests.Event(1, 101, symbol: (short)id)));
            var v = BurningLevelupTests.Values((2000, 101, Me));
            var p = new NametagSymbols.Player(1, 0, 0, Array.Empty<uint>(), 0, Burning: s => events.NametagMet(s, v, Me));
            Assert.That(t.CheckCondition(id, p), Is.EqualTo(1u), $"symbol {id}");
            Assert.That(t.CheckCondition(id, p with { Burning = null }), Is.Zero, $"symbol {id} without events");
            v.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(0x7d1, 101, "1", BurningLevelupTests.Now + 100) }));
            Assert.That(t.CheckCondition(id, p), Is.Zero, $"symbol {id} reached");
        }
    }

    static void Click(BurningEventWidgetController w) => w.OnCallback("onClickReward", Array.Empty<object>());

    [Test]
    [GameData]
    public void TheWidgetOpensForAPickedEventWithALocalPlayer()
    {
        var model = NewModel();
        var (w, _, _) = Widget(model, BurningLevelupTests.Values((2000, 101, Me)), BurningLevelupTests.Event(1, 101));
        Assert.That(w.ShouldOpen(), Is.True);
        model.HasLocalPlayer = false;
        Assert.That(w.ShouldOpen(), Is.False);
        Assert.That(w.Data(), Is.Null);
        model.HasLocalPlayer = true;
        var (taken, _, _) = Widget(model, BurningLevelupTests.Values((2000, 101, Me), (0x7d2, 101, 1)), BurningLevelupTests.Event(1, 101));
        Assert.That(taken.ShouldOpen(), Is.False, "reward taken");
    }

    [Test]
    [GameData]
    public void TheDataIsTheFirstRewardAndTheLevelOfTheEndLevel()
    {
        var model = NewModel();
        model.Player.Level = 27;
        // an item both data sets have (the level-up package reward of the KR rows, then common ones)
        int item = new[] { 12200297, 20000027, 20300001, 30000001, 11000001 }.First(i => model.Tables.Items.Get(i) != null);
        var (w, _, _) = Widget(model, BurningLevelupTests.Values((2000, 102, Me)), BurningLevelupTests.Event(1, 101),
            BurningLevelupTests.Event(2, 102, rewards: 2, rewardId: item));
        var d = w.Data();
        Assert.That(d, Is.Not.Null);
        Assert.That(w.EventId, Is.EqualTo(102));
        Assert.That((d["max"], d["current"], d["text"]), Is.EqualTo((50, 27, "27/50")));
        Assert.That(d["title"], Is.EqualTo(model.Tables.Common("s_title_102") ?? ""));
        Assert.That(d["binding"], Is.EqualTo("BurningEventWidget_1"));
        var slot = model.ItemSlots[(string)d["binding"]];
        Assert.That((slot.Item.ItemId, slot.Item.Count), Is.EqualTo((item, 1u)));
    }

    [Test]
    [GameData]
    public void TheRewardButtonSendsOnlyWhenTheClaimIsOpen()
    {
        var model = NewModel();
        var v = BurningLevelupTests.Values((2000, 101, Me));
        var (w, sent, _) = Widget(model, v, BurningLevelupTests.Event(1, 101));
        Assert.That(w.Data(), Is.Not.Null);
        Click(w);
        Assert.That(sent, Is.Empty, "not reached: nothing sent");
        v.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(0x7d1, 101, "1", BurningLevelupTests.Now + 100) }));
        Click(w);
        Assert.That(sent, Is.EqualTo(new[] { 101 }));
        v.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(0x7d2, 101, "1", BurningLevelupTests.Now + 100) }));
        Click(w);
        Assert.That(sent, Is.EqualTo(new[] { 101 }), "taken: nothing more sent");
        model.HasLocalPlayer = false;
        v.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(0x7d2, 101, "0", BurningLevelupTests.Now + 100) }));
        Click(w);
        Assert.That(sent, Is.EqualTo(new[] { 101 }), "no local player: nothing sent");
    }
}
