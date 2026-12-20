using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The game menu popup event's text map (GameEventGameMenuPopupCli OnStart @0x140ce2aa0 and vfunc_6 @0x140ce2b10, gameeventcli.cpp:236-262;
/// UIGameMenuDialog::SetMenuText @0x141938490 and UpdateEventPopups @0x1419384d0, uigamemenudialog.cpp:1237-1251): <see cref="GameMenuPopups"/>.
/// The Maple2 server never sends a GameMenuPopup event (its event table has no such type), so the events here are injected. The class is
/// new, so these do not compile on the old code; the old session dropped the event's body.
/// </summary>
public class GameMenuPopupsTests
{
    static GameMenuPopupEvent Event(int id, int menuId, string text) => new(id, menuId, text);

    static GameEventMessage Msg(byte kind, params GameMenuPopupEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    [Test]
    public void AStartSetsTheTextOfItsMenuAndAnEndKeepsTheKeyWithAnEmptyText()
    {
        var p = new GameMenuPopups();
        int changed = 0;
        p.Changed += () => changed++;
        Assert.That(p.MenuTexts, Is.Empty);
        p.Apply(Msg(0, Event(5, 7, "Sale!")));
        Assert.That(p.MenuTexts, Is.EqualTo(new[] { new KeyValuePair<int, string>(7, "Sale!") }));
        Assert.That(changed, Is.EqualTo(1), "OnStart runs UpdateEventPopups");
        p.Apply(Removed(5));
        Assert.That(p.MenuTexts, Is.EqualTo(new[] { new KeyValuePair<int, string>(7, "") }), "vfunc_6: SetMenuText(id, \"\"), the key stays so the popup hides");
        Assert.That(changed, Is.EqualTo(2));
        p.Clear();
        Assert.That(p.MenuTexts, Is.Empty, "a new session starts with an empty map");
    }

    [Test]
    public void TwoEventsOnOneMenuShareItsKeyAndTheLastWriteWins()
    {
        var p = new GameMenuPopups();
        p.Apply(Msg(0, Event(1, 7, "one"), Event(2, 7, "two")));
        Assert.That(p.MenuTexts, Is.EqualTo(new[] { new KeyValuePair<int, string>(7, "two") }));
        p.Apply(Removed(1));
        Assert.That(p.MenuTexts, Is.EqualTo(new[] { new KeyValuePair<int, string>(7, "") }), "any end of the menu's events empties its text");
    }

    [Test]
    public void TheWalkGoesBinByBinAndNewestFirstInsideABin()
    {
        var p = new GameMenuPopups();
        p.SetMenuText(20, "a");   // bin 3
        p.SetMenuText(3, "b");    // bin 3, newer: first in the bin
        p.SetMenuText(1, "c");    // bin 1
        p.SetMenuText(20, "a2");  // an existing key keeps its place
        Assert.That(p.MenuTexts.Select(e => e.Key), Is.EqualTo(new[] { 1, 3, 20 }));
        Assert.That(p.MenuTexts.Select(e => e.Value), Is.EqualTo(new[] { "c", "b", "a2" }));
    }
}
