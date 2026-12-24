using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The menu entries that are there while a game event runs (CGameMenuItem::IsVisible @0x140cf0bf0,
/// gameeventmanagercli.cpp:335-342; CGameMenuTable::IsAffectedBy @0x140cf7250).</summary>
public partial class GameMenuTests
{
    static GameEventMessage Event(byte kind, int id, string name) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), kind == 2 ? new[] { id } : Array.Empty<int>(), false)
        { Names = kind == 2 ? Array.Empty<(int, string)>() : new[] { (id, name) } };

    static IEnumerable<GameMenuItem> WithChildren(IEnumerable<GameMenuItem> items) => items.SelectMany(i => WithChildren(i.Children).Prepend(i));
    static bool IsEventFilter(GameMenuItem i) => i.FilterType is "eventType" or "eventID";

    /// <summary>Every item of the menu's set that an event shows, with an event that shows it.</summary>
    static List<(GameMenuItem Item, int EventId, string EventName)> EventItems(GameMenuTable t, int set) =>
        WithChildren(t.TopItems(set)).Where(IsEventFilter)
            .Select(i => i.FilterType == "eventID" ? (i, i.FilterEventId, "AnyType") : (i, 77, i.FilterValue)).ToList();

    [Test]
    public void AnEventFilterFollowsTheHeldEvents()
    {
        var states = new GameEventStates();
        var byType = new GameMenuItem { FilterType = "eventType", FilterValue = "BingoEvent" };
        var byId = new GameMenuItem { FilterType = "eventID", FilterValue = "700001", FilterEventId = 700001 };
        var season = new GameMenuItem { FilterType = "season", FilterValue = "1" };
        (bool, bool, bool) shown() => (byType.EventFilterPasses(states), byId.EventFilterPasses(states), season.EventFilterPasses(states));
        Assert.That(byType.EventFilterPasses(null), Is.False);
        Assert.That(shown(), Is.EqualTo((false, false, false)));
        states.Apply(Event(1, 5, "BingoEvent"));
        Assert.That(shown(), Is.EqualTo((true, false, false)));
        states.Apply(Event(1, 700001, "Gallery"));
        Assert.That(shown(), Is.EqualTo((true, true, false)));
        states.Apply(Event(2, 5, ""));
        Assert.That(shown(), Is.EqualTo((false, true, false)));
        states.Apply(Event(2, 700001, ""));
        Assert.That(shown(), Is.EqualTo((false, false, false)));

        var parent = new GameMenuItem { Children = { byType, byId } };
        Assert.That(parent.IsAffectedBy(5, "BingoEvent"), Is.True);
        Assert.That(parent.IsAffectedBy(700001, "Gallery"), Is.True);
        Assert.That(parent.IsAffectedBy(5, "QuestTag"), Is.False);
        Assert.That((byId.IsAffectedBy(5, "BingoEvent"), byType.IsAffectedBy(700001, "Gallery")), Is.EqualTo((false, false)), "each by its own filter");
        Assert.That(season.IsAffectedBy(1, "1"), Is.False);
        Assert.That(new GameMenuItem { FilterType = "cashAttend" }.IsAffectedBy(1, "AttendGift"), Is.False);
        Assert.That(new GameMenuItem { FilterType = "attendGift" }.IsAffectedBy(1, "AttendGift"), Is.True);
        Assert.That(new GameMenuItem { FilterType = "cashAttend" }.IsAffectedBy(1, "CashAttend"), Is.True);
    }

    /// <summary>Every entry with an event filter, in the bar's set and the gamepad's, runs a window or action that is there.</summary>
    [Test]
    [GameData]
    public void NoEntryOfAnEventOpensNothing()
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        foreach (int set in new[] { GameMenuTable.SetGame, GamePadMenuController.MenuSet })
        {
            var items = EventItems(t, set);
            Assert.That(items, Is.Not.Empty, "set " + set);
            foreach (var (item, id, name) in items)
            {
                var def = t.Find(item.Id);
                TestContext.WriteLine($"set {set}: {def?.Name} {item.FilterType}={item.FilterValue} -> {def?.Action ?? "0x" + def?.UiId.ToString("x")}");
                Assert.That(def, Is.Not.Null, item.FilterValue);
                Assert.That(GameMenuBindings.StateOf(def), Is.EqualTo(GameMenuBindings.State.Bound), def.Name);
                Assert.That(t.IsAffectedBy(id, name, set), Is.True, def.Name);
            }
            Assert.That(t.IsAffectedBy(-1, "NoSuchEvent", set), Is.False);
        }
    }

    /// <summary>On the real movie: the start of an event puts its entry on the bar and its end takes it off, for every top entry; a
    /// change that shows nothing leaves the menu as it is.</summary>
    [Test]
    [GameData]
    public void TheBarIsBuiltAgainWhenAnEventStartsOrEnds()
    {
        var states = new GameEventStates();
        var (h, c) = Load(enabledBy: _ => true);
        c.FilterPasses = i => i.EventFilterPasses(states);
        states.Changed += (id, name, _) => c.OnGameEventChanged(id, name);
        c.RefreshMenu();
        void ticks() { c.Update(); for (int i = 0; i < 5; i++) h.Player.Tick(); }
        ticks();
        Assert.That(c.Update(), Is.False, "nothing to do");
        states.Apply(Event(1, 3, "NoSuchEvent"));
        Assert.That(c.Update(), Is.False, "an event no entry follows");

        var tops = EventItems(c.Table, GameMenuTable.SetGame).Where(e => c.Table.TopItems().Contains(e.Item)).ToList();
        Assert.That(tops, Is.Not.Empty);
        foreach (var (item, id, name) in tops)
        {
            Assert.That(Rt.IsNullish(TopButton(h, c, item.Id)), Is.True, name + " before its event");
            states.Apply(Event(1, id, name));
            ticks();
            Assert.That(Rt.IsNullish(TopButton(h, c, item.Id)), Is.False, name + " while it runs");
            states.Apply(Event(2, id, ""));
            ticks();
            Assert.That(Rt.IsNullish(TopButton(h, c, item.Id)), Is.True, name + " after it");
        }
        foreach (var (item, id, name) in EventItems(c.Table, GameMenuTable.SetGame).Except(tops))
        {
            Assert.That(c.Listed, Does.Not.Contain(item.Id), name);
            states.Apply(Event(1, id, name));
            Assert.That(c.Update(), Is.True, name + " builds the menu again");
            Assert.That(c.Listed, Does.Contain(item.Id), name);
            states.Apply(Event(2, id, ""));
            Assert.That(c.Update(), Is.True);
        }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The gamepad menu is built at each open: a running event's entries are on its pages.</summary>
    [Test]
    [GameData]
    public void TheGamePadMenuHasTheEntriesOfTheRunningEvents()
    {
        var m = HudTests.Model();
        var table = GameMenuTable.Load(Packs(), m.IsFeatureEnabled);
        int entries(GameEventStates states)
        {
            long clock = 1000;
            var c = new GamePadMenuController { Table = table, EnabledBy = _ => true, FilterPasses = i => i.EventFilterPasses(states), Clock = () => clock };
            var h = HudTests.Load(c, m);
            for (int i = 0; i < 100 && c.PendingMenus.Count > 0; i++) { clock += GamePadMenuController.MoveMs; c.Tick(clock); }
            for (int i = 0; i < 30; i++) h.Player.Tick();
            Assert.That(h.RT.Errors, Is.Empty);
            return c.Pages.Sum(p => p.Value);
        }
        int none = entries(new GameEventStates());
        var events = EventItems(table, GamePadMenuController.MenuSet);
        var one = new GameEventStates();
        one.Apply(Event(1, events[0].EventId, events[0].EventName));
        int shownByOne = events.Count(e => e.Item.EventFilterPasses(one));
        Assert.That(entries(one), Is.EqualTo(none + shownByOne));
        var all = new GameEventStates();
        int next = 1000;
        foreach (var e in events) all.Apply(Event(1, e.Item.FilterType == "eventID" ? e.EventId : next++, e.EventName));
        Assert.That(entries(all), Is.EqualTo(none + events.Count));
    }

    /// <summary>A frame, and an event that changes no entry, make nothing.</summary>
    [Test]
    [GameData]
    public void AFrameWithoutAChangeMakesNothing()
    {
        var states = new GameEventStates();
        states.Apply(Event(1, 5, "BingoEvent"));
        var (h, c) = Load(enabledBy: _ => true);
        c.FilterPasses = i => i.EventFilterPasses(states);
        c.RefreshMenu();
        c.Update();
        var item = EventItems(c.Table, GameMenuTable.SetGame)[0].Item;
        bool any = false;
        Assert.That(Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++) any |= c.Update() | c.OnGameEventChanged(3, "NoSuchEvent") | item.EventFilterPasses(states) & false;
        }), Is.Zero);
        Assert.That(any, Is.False);
    }
}
