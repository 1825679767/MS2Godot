using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The upper HUD's scrolling notice (UIUpperHudDialog m_eventText, uiupperhuddialog.cpp:598-840): the game events' StringBoard texts
/// reach the field, scroll left at 50 px/s from the right edge, repeat to fill the bar, and a click opens the link.
/// </summary>
public partial class HudTests
{
    static GameEventMessage Board(byte kind, params object[] events) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = events };

    static (UpperHudController C, UiHost H, GameNotices N, AsTextField Field) NoticeHud(Func<int, string> boardText = null)
    {
        var c = new UpperHudController { Notices = new GameNotices(boardText) };
        var h = Load(c, Model());
        var holder = h.FindNamed("m_eventText");
        Assert.That(holder, Is.Not.Null);
        return (c, h, c.Notices, (AsTextField)h.FindNamed("textField", holder));
    }

    static void ClickNotice(UiHost h, object target) =>
        h.Invoke(target, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));

    [Test]
    [GameData]
    public void AStringBoardEventShowsItsTextInTheUpperHudNotice()
    {
        var (c, h, n, field) = NoticeHud();
        n.Apply(Board(1, new StringBoardEvent(7, 0, "Welcome\\nto the server")));
        c.ShowPendingNotice();
        var holder = h.FindNamed("m_eventText");
        Assert.That(holder.visible, Is.True);
        // the literal \n is a space (FUN_14047d820) and every text ends with seven spaces (FUN_14047d970)
        Assert.That(c.Notice, Is.EqualTo("Welcome to the server       "));
        Assert.That(field.Text, Does.StartWith("Welcome to the server"));
        Assert.That(c.NoticePosition, Is.EqualTo(470f), "the notice starts at the right edge");
        Assert.That(field.x, Is.EqualTo(470.0));
    }

    [Test]
    [GameData]
    public void TheNoticeScrollsLeftAtFiftyPixelsASecondAndRepeats()
    {
        var (c, _, n, field) = NoticeHud();
        n.Apply(Board(1, new StringBoardEvent(7, 0, "Found a bug? Report it")));
        c.ShowPendingNotice();
        c.Process(10_000);          // the first frame only sets the clock
        c.Process(11_000);          // one second
        Assert.That(c.NoticePosition, Is.EqualTo(420f).Within(0.01f));
        Assert.That(field.x, Is.EqualTo(420.0));
        c.Process(13_000);          // two more
        Assert.That(field.x, Is.EqualTo(320.0));
        // the run is the text repeated until it is wider than the bar (RefreshNotice :819)
        int copies = (field.Text.Length) / c.Notice.Length;
        Assert.That(copies, Is.GreaterThanOrEqualTo(2));
        Assert.That(field.Text.Length % c.Notice.Length, Is.Zero);
        // a field that scrolled out its own text width starts over from 0
        c.Process(13_000 + 60_000);
        Assert.That(field.x, Is.LessThanOrEqualTo(0.0).And.GreaterThan(-field.width));
    }

    [Test]
    [GameData]
    public void ARemovedStringBoardHidesTheNoticeAndANewOneWaitsForTheOldToScrollOut()
    {
        var (c, h, n, field) = NoticeHud();
        n.Apply(Board(1, new StringBoardEvent(7, 0, "first")));
        c.ShowPendingNotice();
        c.Process(1); c.Process(1001);
        // a notice set while another one scrolls: the old one scrolls out first (m_bNoticeOnce)
        n.Apply(Board(3, new StringBoardEvent(7, 0, "second")));
        c.ShowPendingNotice();
        Assert.That(field.Text, Does.StartWith("first"));
        ulong t = 2001;
        for (; t <= 61_001 && !field.Text.StartsWith("second"); t += 1000) c.Process(t);   // one second frames: a refresh re-applies the last frame's step (:840)
        Assert.That(field.Text, Does.StartWith("second"));
        Assert.That(field.x, Is.EqualTo(470.0).Within(60.0), "the new text starts at the right edge once the old one is out");
        // the text ends: m_eventText hides
        n.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 7 }, false));
        c.ShowPendingNotice();
        for (t += 1000; t <= 122_001; t += 1000) c.Process(t);
        var holder = h.FindNamed("m_eventText");
        Assert.That(holder.visible, Is.False);
        Assert.That(c.Notice, Is.Empty);
    }

    [Test]
    [GameData]
    public void AStringIdTakesTheTableTextAndAnEmptyTextStaysOut()
    {
        var (c, _, n, _) = NoticeHud(id => id == 5 ? "From the table" : "");
        n.Apply(Board(1, new StringBoardEvent(1, 5, "ignored"), new StringBoardEvent(2, 0, ""), new StringBoardEvent(3, 9, "also ignored")));
        Assert.That(n.Count, Is.EqualTo(1));
        c.ShowPendingNotice();
        Assert.That(c.Notice, Is.EqualTo("From the table       "));
    }

    [Test]
    [GameData]
    public void AClickOnTheNoticeOpensTheLinkOfTheStringBoardLinkEvent()
    {
        var (c, h, n, _) = NoticeHud();
        var opened = new List<string>();
        c.OpenLink += opened.Add;
        n.Apply(Board(1, new StringBoardEvent(7, 0, "news")));
        c.ShowPendingNotice();
        var holder = h.FindNamed("m_eventText");
        ClickNotice(h, holder);
        Assert.That(opened, Is.Empty, "no link, no navigation");
        n.Apply(Board(1, new StringBoardLinkEvent(8, "https://example.invalid/news")));
        ClickNotice(h, holder);
        Assert.That(opened, Is.EqualTo(new[] { "https://example.invalid/news" }));
        n.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 8 }, false));
        Assert.That(n.Link, Is.Empty);
    }

    [Test]
    [GameData]
    public void AHotTimeEventsTextScrollsAndSetsTheHotTimeEffect()
    {
        var (c, h, n, field) = NoticeHud();
        var rule = new SpecialAbilityHotTimes(_ => false);
        c.HotTimes = rule;
        var m = new GameEventMessage(1, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
        {
            HotTimes = new[] { new SpecialAbilityHotTimeEvent(3, false, "35", "0.5", "Double EXP") },
        };
        rule.Apply(m);
        n.Apply(m);
        c.ShowPendingNotice();
        c.Process(1000); c.Process(2000);
        Assert.That(field.Text, Does.StartWith("Double EXP"));
        var effect = h.FindNamed("m_effectHotTime");
        Assert.That(effect.visible, Is.True);
    }

    static Ms2.Net.Packets.PartyUser PartyMember(long id, string name) => new()
    {
        AccountId = id + 100, CharacterId = id, Name = name, MapId = 2000001, Level = 30, Channel = 1, JobGroup = 50, Job = 500, MaxHp = 10, Hp = 10,
    };

    [Test]
    [GameData]
    public void ThePartySearchIconFollowsThePartyPacketsSearchBits()
    {
        // OnSearchDungeonPacket (uiupperhuddialog.cpp:679, handler 0x53) -> UpdateSearchDungeon (:810): m_searchDungeon shows
        // CPartyManager::IsAnySearching (permissions, read by OnPartyInfo and OnPartyDungeonMatchRegister, reset by ClearParty)
        const long self = 11;
        var book = new Ms2.Net.Packets.PartyBook();
        var c = new UpperHudController { Party = book };
        var h = Load(c, Model());
        var icon = h.FindNamed("m_searchDungeon");
        Assert.That(icon, Is.Not.Null);
        book.Applied += _ => c.UpdateSearchDungeon();
        Assert.That(icon.visible, Is.False, "no party, no search");
        var info = new Ms2.Net.Packets.PartyInfo(false, 9, self, new[] { new Ms2.Net.Packets.PartyInfoMember(false, PartyMember(self, "Lead")), new Ms2.Net.Packets.PartyInfoMember(false, PartyMember(12, "Other")) }, false, 0) { SearchBits = 0x02 };
        book.Apply(info, self, false);
        Assert.That(icon.visible, Is.True, "a party that was already searching");
        book.Apply(new Ms2.Net.Packets.PartyDungeonMatchRegister(1, false, true, 0), self, true);
        Assert.That(icon.visible, Is.False, "bits 0 hide it");
        book.Apply(new Ms2.Net.Packets.PartyDungeonMatchRegister(1, true, true, 1), self, true);
        Assert.That(icon.visible, Is.True, "bits 1 show it");
        book.Apply(new Ms2.Net.Packets.PartyDisband(), self, true);
        Assert.That(icon.visible, Is.False, "ClearParty resets the permissions");
        book.Apply(info, self, false);
        Assert.That(icon.visible, Is.True);
        book.Apply(new Ms2.Net.Packets.PartyKick(self), self, true);
        Assert.That(icon.visible, Is.False, "kicked: ClearParty");
        // the dialog loading after the search began shows it at once (OnLoadComplete -> UpdateSearchDungeon)
        book.Apply(info, self, false);
        var late = Load(new UpperHudController { Party = book }, Model());
        Assert.That(late.FindNamed("m_searchDungeon").visible, Is.True);
    }

#if !DEBUG
    [Test]
    [GameData]
    public void TheScrollingNoticeBoxesNoDoublePerMovedPixel()
    {
        var (c, _, n, _) = NoticeHud();
        n.Apply(Board(1, new StringBoardEvent(7, 0, "Found a bug? Report it on the forum")));
        c.ShowPendingNotice();
        ulong t = 10_000;
        c.Process(t);
        long bytes = Alloc.Least(() => { for (int i = 0; i < 300; i++) { t += 16; c.Process(t); } });
        Assert.That(bytes, Is.LessThan(8192), "x moves about every frame at 50 px/s: an int (cached box), no boxed double; two boxed doubles per frame measured 11.5 KB over 300 frames, the rest is the host call itself");
    }
#endif
}
