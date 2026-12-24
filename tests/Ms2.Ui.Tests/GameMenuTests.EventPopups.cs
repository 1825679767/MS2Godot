using Ms2.Avm2;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class GameMenuTests
{
    static (bool Visible, string Text) EventPopup(UiHost h, object button)
    {
        var pop = h.Get(button, "m_eventPopup");
        if (Rt.IsNullish(pop)) return (false, "");
        var tf = h.Get(pop, "textField");
        return (Rt.ToBoolean(h.Get(pop, "visible")), Rt.IsNullish(tf) ? "" : Rt.ToString(h.Get(tf, "text")));
    }

    static GameEventMessage PopupMsg(byte kind, params GameMenuPopupEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    /// <summary>
    /// UpdateEventPopups @0x1419384d0 (uigamemenudialog.cpp:1243-1251) on the real movie: a running GameMenuPopup event's text shows in the
    /// popup above the top button of its menu (setEventPopup, set_eventPopup), its end hides it (the "" text), and RefreshMenu
    /// (uigamemenudialog.cpp:1506) sends the map again after the rebuild. The old controller never called setEventPopup.
    /// </summary>
    [Test]
    [GameData]
    public void ARunningPopupEventShowsItsTextOnItsMenusTopButtonUntilItEnds()
    {
        var (h, c) = Load();
        var popups = new GameMenuPopups();
        c.MenuTexts = () => popups.MenuTexts;
        popups.Changed += c.UpdateEventPopups;
        const int menu = 7;
        var button = TopButton(h, c, menu);
        Assert.That(button, Is.Not.Null, "the option menu's top button");
        Assert.That(h.Has(button, "setEventPopup"), Is.True, "the movie's own method");
        Assert.That(EventPopup(h, button).Visible, Is.False, "no event: hidden");

        popups.Apply(PopupMsg(0, new GameMenuPopupEvent(9, menu, "Popup text")));
        Assert.That(EventPopup(h, button), Is.EqualTo((true, "Popup text")), "OnStart with the menu open");

        c.RefreshMenu();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        button = TopButton(h, c, menu);
        Assert.That(EventPopup(h, button), Is.EqualTo((true, "Popup text")), "RefreshMenu sends the popups again");

        popups.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 9 }, false));
        Assert.That(EventPopup(h, button).Visible, Is.False, "vfunc_6: the empty text hides it");
    }

    /// <summary>OnNotifyGameEventChanged @0x14193a020 (uigamemenudialog.cpp:1576): a SurvivalKillExp or SurvivalTimeExp change runs
    /// FUN_14193a120, UpdateEventPopups.</summary>
    [Test]
    [GameData]
    public void ASurvivalExpEventChangeSendsThePopupsAgain()
    {
        var (h, c) = Load();
        var texts = new List<KeyValuePair<int, string>>();
        c.MenuTexts = () => texts;
        var button = TopButton(h, c, 7);
        texts.Add(new(7, "Kill exp"));
        Assert.That(c.OnGameEventChanged(0, "SurvivalTimeExp"), Is.True);
        Assert.That(EventPopup(h, button), Is.EqualTo((true, "Kill exp")));
        Assert.That(c.OnGameEventChanged(0, "SomethingElse"), Is.False);
    }

    /// <summary>FUN_1419381f0 @0x1419381f0 (uigamemenudialog.cpp:1201-1214), the menu's party packet handler: the six modes 2, 3,
    /// 4, 7, 8, 9 send the popups again, every other mode byte does nothing; OnNotifySurvivalState (@0x14193a0f0) always does.</summary>
    [Test]
    [GameData]
    public void PartyModesTwoToFourAndSevenToNineAndTheSurvivalStateSendThePopupsAgain()
    {
        var (h, c) = Load();
        var texts = new List<KeyValuePair<int, string>>();
        c.MenuTexts = () => texts;
        var button = TopButton(h, c, 7);
        var ran = new List<int>();
        for (int mode = 0; mode < 256; mode++)
        {
            texts.Clear();
            texts.Add(new(7, $"mode {mode}"));
            bool did = c.OnPartyPacket(mode);
            Assert.That(EventPopup(h, button).Text == $"mode {mode}", Is.EqualTo(did), $"mode {mode}");
            if (did) ran.Add(mode);
        }
        Assert.That(ran, Is.EqualTo(new[] { 2, 3, 4, 7, 8, 9 }));
        texts.Clear();
        texts.Add(new(7, "survival"));
        c.OnSurvivalState();
        Assert.That(EventPopup(h, button), Is.EqualTo((true, "survival")));
    }
}
