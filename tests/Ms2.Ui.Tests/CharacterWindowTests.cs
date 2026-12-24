using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The character window without a movie (<see cref="CharacterWindow"/>): where its parts are, what the mouse does to them, and what is drawn again.</summary>
[TestFixture]
public class CharacterWindowTests
{
    sealed class Win
    {
        public readonly CharacterWindow W = new();
        public ICharacterWindow I => W;
        public readonly List<string> Sent = new();
        public readonly Dictionary<string, long> Items = new() { ["E.0"] = 11, ["E.1"] = 12 };
        public readonly List<(string, object)> Members = new() { ("itemID", 1), ("iconPath", "a.png") };
        public long Now = 1000;
        public int Wakes;

        public Win(int titles = 9, int left = 5)
        {
            W.Clock = () => Now;
            W.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args) + ")");
            W.SlotDrag = b => Sent.Add("drag " + b);
            W.WindowDrag = () => Sent.Add("bar down");
            W.WindowDrop = () => Sent.Add("bar up");
            W.CloseAsked = () => Sent.Add("close");
            W.GuideAsked = () => Sent.Add("guide");
            W.ClosetAsked = () => Sent.Add("closet");
            W.Resized = () => Sent.Add("resized");
            W.ItemAt = b => Items.GetValueOrDefault(b);
            W.SlotMembers = (b, list) => { if (!Items.ContainsKey(b)) return false; list.AddRange(Members); return true; };
            W.Changed = () => Wakes++;
            for (var p = CharacterPart.Screenshot; p < CharacterPart.Count; p++) I.SetPart(p, true);
            I.SetTabs(new CharacterTab[] { new("gear", "tip0", 0, false), new("outfits", "tip1", 1, false), new("badges", "tip2", 2, true) });
            I.SetSlots(Enumerable.Range(0, 12).Select(i => ("E." + i, "K" + i)).ToArray());
            I.SetTitles(Enumerable.Range(0, titles + 1).Select(i => new CharacterTitle((uint)i * 100, i == 0 ? null : "title " + i)).ToArray(), 0, Math.Min(titles + 1, 5), true);
            for (int i = 0; i < CharacterWindow.PointRows; i++) I.SetStatPoint(i, "stat" + i, "1", false, left > 0);
            I.SetStatPoints((uint)left, left > 0);
            I.SetPicture("p.png", true, "portrait");
            I.SetMotto(true);
            I.ShowAvatar(true);
            I.SetCanDrag(true);
            Drawn();
            Sent.Clear();
        }

        public (CharacterDirty Parts, int[] Slots) Drawn()
        {
            var parts = W.TakeDirty();
            ulong bits = W.TakeSlots();
            var slots = Enumerable.Range(0, CharacterWindow.MaxSlots).Where(i => (bits & 1UL << i) != 0).ToArray();
            foreach (int s in slots) W.LookOf(s);
            return (parts, slots);
        }

        public (double X, double Y) Mid(int slot) { var (x, y) = W.SlotPlace(slot); return (x + 30, y + 30); }
        public (double X, double Y) Mid(CharacterSpot button) { var (x, y, w, h) = W.Box(button); return (x + w / 2, y + h / 2); }
        public void Click(double x, double y, bool shift = false) { W.MouseDown(x, y); W.MouseUp(x, y, shift); }
        public void ClickOn(CharacterSpot button) { var (x, y) = Mid(button); Click(x, y); }
        public void ClickSlot(int slot) { var (x, y) = Mid(slot); Click(x, y); }
        public void OpenTitles() => Click(CharacterWindow.TitleX + 5, CharacterWindow.TitleY + 5);
        public void OpenStats(params int[] rows)
        {
            I.SetStats(rows.SelectMany((n, g) => Enumerable.Range(0, n).Select(i => new CharacterStat(g, i, "s", "1", "-"))).ToArray());
            ClickOn(CharacterSpot.Detail);
            Take(); Drawn();
        }
        public string[] Take() { var s = Sent.ToArray(); Sent.Clear(); return s; }
    }

    const double RowX = CharacterWindow.TitleX + 10, BarX = CharacterWindow.ListX + CharacterWindow.ListWidth - 12, PlusX = CharacterWindow.PointX + CharacterWindow.PlusX + 10;
    static double RowY(int shown) => CharacterWindow.ListY + shown * CharacterWindow.ListRow + 5;
    static double PlusY(int row) => CharacterWindow.PointY + row * CharacterWindow.PointStep + 10;

    [Test]
    public void TheInsigniaIsItsIconsSmallMark()
    {
        var w = new Win();
        w.I.SetSymbol("Insignia", "guild", false);
        Assert.That((w.W.SymbolMark, w.W.SymbolOff), Is.EqualTo(("nametag_small_mark_guild", false)));
        Assert.That(w.Drawn().Parts & CharacterDirty.Buttons, Is.Not.EqualTo(default(CharacterDirty)));
        w.I.SetSymbol("Insignia", "disabled", true);
        Assert.That((w.W.SymbolMark, w.W.SymbolOff), Is.EqualTo(("nametag_small_mark_disabled", true)));
    }

    /// <summary>onDragStart: the slots of the dragged item's kind, both hands for "OH", none for a badge; onDragEnd: none.</summary>
    [Test]
    public void TheSlotsADraggedBagItemGoesIntoAreLit()
    {
        var w = new Win();
        string[] kinds = { "CP", "EA", "PD", "BE", "CL", "GL", "PA", "RI", "MT", "SH", "RH", "LH" };
        w.I.SetSlots(kinds.Select((k, i) => ("E." + i, k)).ToArray());
        w.Drawn();
        int[] Lit() => Enumerable.Range(0, 12).Where(w.W.Lit).ToArray();
        foreach (var (kind, slots) in new[] { ("CL", new[] { 4 }), ("OH", new[] { 10, 11 }), ("gem", new int[0]), ("", new int[0]), ("ER", new int[0]) })
        {
            w.I.SetDragKind(kind);
            Assert.That(Lit(), Is.EqualTo(slots), kind);
            Assert.That(w.Drawn().Parts, Is.EqualTo(CharacterDirty.Lit), kind);
        }
        w.I.SetDragKind("RH");
        var (x, y) = w.Mid(10);
        w.W.MouseMove(x, y);
        Assert.That(Lit(), Is.Empty, "the slot under the mouse has its own light");
        w.W.MouseMove(0, 0);
        Assert.That(Lit(), Is.EqualTo(new[] { 10 }));
        w.I.SetDragKind(null);
        Assert.That(Lit(), Is.Empty);
        Assert.That((CharacterWindow.LitSize(0), CharacterWindow.LitSize(16).Slot), Is.EqualTo(((1.0, 1.0), 1.0)));
    }

    [Test]
    public void EveryPartIsFoundAtItsPlace()
    {
        var c = new Win();
        Assert.Multiple(() =>
        {
            Assert.That(c.W.HitTest(-1, 10), Is.EqualTo(CharacterHit.None));
            Assert.That(c.W.HitTest(300, 20).Part, Is.EqualTo(CharacterSpot.DragBar));
            for (var b = CharacterSpot.Close; b <= CharacterSpot.Reset; b++)
            {
                if (!c.W.Shown(b)) continue;
                var (x, y) = c.Mid(b);
                Assert.That(c.W.HitTest(x, y).Part, Is.EqualTo(b), b + " at " + x + "," + y);
            }
            for (int i = 0; i < 3; i++) Assert.That(c.W.HitTest(CharacterWindow.TabX + i * CharacterWindow.TabStep + 5, 235), Is.EqualTo(new CharacterHit(CharacterSpot.Tab, i)));
            Assert.That(c.W.HitTest(CharacterWindow.TabX + 3 * CharacterWindow.TabStep + 5, 235).Part, Is.Not.EqualTo(CharacterSpot.Tab), "no fourth tab");
            for (int i = 0; i < 12; i++) { var (x, y) = c.Mid(i); Assert.That(c.W.HitTest(x, y), Is.EqualTo(new CharacterHit(CharacterSpot.Slot, i))); }
            Assert.That(c.W.HitTest(225, 500).Part, Is.EqualTo(CharacterSpot.Avatar));
            Assert.That(c.W.HitTest(PlusX, PlusY(2)), Is.EqualTo(new CharacterHit(CharacterSpot.StatPlus, 2)));
            Assert.That(c.W.HitTest(CharacterWindow.PointX + 5, PlusY(5)), Is.EqualTo(new CharacterHit(CharacterSpot.StatPoint, 5)));
            Assert.That(c.W.HitTest(800, 300).Part, Is.EqualTo(CharacterSpot.None), "the stat page is closed");
        });
    }

    [Test]
    public void EachButtonReportsWhatTheMovieReports()
    {
        var c = new Win();
        c.I.SetWedding(WeddingMark.Marriage);
        var said = new List<string>();
        foreach (var b in new[] { CharacterSpot.Close, CharacterSpot.WebGuide, CharacterSpot.Screenshot, CharacterSpot.Picture, CharacterSpot.Motto, CharacterSpot.Symbol,
                                  CharacterSpot.News, CharacterSpot.Wedding, CharacterSpot.Closet, CharacterSpot.Reset })
        { c.ClickOn(b); said.AddRange(c.Take()); }
        Assert.That(said, Is.EqualTo(new[] { "close", "guide", "onScreenshot()", "onChangeProfile()", "onChangeTodayMemo()", "onSymbolClick()", "OnClickMyNews()", "onWedding()", "closet", "onResetStatPoint()" }));
    }

    [Test]
    public void TheMottoButtonKeepsItsLabelAndOnlyTheOwnMottoCanBeChanged()
    {
        var c = new Win();
        string label = c.W.MottoText;
        Assert.That(label, Does.EndWith("s_myInfo_menu_input_memo"));
        c.I.SetMotto(false);
        c.ClickOn(CharacterSpot.Motto);
        Assert.That((c.W.MottoText, c.Take().Length), Is.EqualTo((label, 0)));
        c.I.SetMotto(true);
        c.ClickOn(CharacterSpot.Motto);
        Assert.That((c.W.MottoText, c.Take().Length), Is.EqualTo((label, 1)));
    }

    [Test]
    public void APressThatEndsElsewhereOrOnADisabledButtonDoesNothing()
    {
        var c = new Win(left: 0);
        c.ClickOn(CharacterSpot.Reset);
        c.I.SetPicture("p.png", false, "portrait");
        c.ClickOn(CharacterSpot.Picture);
        var (x, y) = c.Mid(CharacterSpot.Close);
        c.W.MouseDown(x, y);
        c.W.MouseUp(300, 300, false);
        c.Click(PlusX, PlusY(0));
        c.I.SetPart(CharacterPart.News, false);
        Assert.That(c.W.Shown(CharacterSpot.News), Is.False);
        Assert.That(c.Take(), Is.Empty);
    }

    [Test]
    public void TheActionsReportAsTheClicksDoAndRefuseTheSame()
    {
        var c = new Win();
        c.I.SetWedding(WeddingMark.Marriage);
        for (var b = CharacterSpot.Close; b <= CharacterSpot.Reset; b++)
        {
            if (b == CharacterSpot.Detail) continue;
            c.ClickOn(b); var clicked = c.Take();
            c.W.Press(b);
            Assert.That(c.Take(), Is.EqualTo(clicked), $"{b}");
            Assert.That(clicked, Is.Not.Empty, $"{b}");
        }
        c.W.Press(CharacterSpot.Detail);
        Assert.That((c.W.Wide, string.Join(" ", c.Take())), Is.EqualTo((true, "resized onDetailInfo()")));
        c.W.Press(CharacterSpot.Detail);
        Assert.That((c.W.Wide, string.Join(" ", c.Take())), Is.EqualTo((false, "resized")));
        c.W.PickTab(2); c.W.PickTab(2); c.W.PickTab(3); c.W.PickTab(-1);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onChangeTab(2)" }));
        c.W.TakeOff(1); c.W.TakeOff(-1); c.W.TakeOff(12);
        Assert.That(c.Take(), Is.EqualTo(new[] { "notifySlotUse(E.1,1)" }), "the right click");
        c.W.AddPoint(3); c.W.AddPoint(-1); c.W.AddPoint(CharacterWindow.PointRows);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAddStatPoint(4)" }));
        c.W.Press(CharacterSpot.Title);
        Assert.That(c.W.TitlesOpen, Is.True);
        c.W.PickTitle(2); c.W.PickTitle(2); c.W.PickTitle(-1); c.W.PickTitle(10);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onTitleChange(200)" }));
        Assert.That(c.W.TitlesOpen, Is.False);
        c.W.Configure(0); c.W.Configure(99); c.W.Press(CharacterSpot.Body); c.W.Press(CharacterSpot.None);
        Assert.That(c.Take(), Is.Empty, "a slot without settings, and what is no button");
    }

    [Test]
    public void AnActionThatMayNotBeDoesNothing()
    {
        var c = new Win(left: 0);
        c.I.SetPicture("p.png", false, "portrait");
        c.I.SetPart(CharacterPart.News, false);
        c.I.SetTitles(new CharacterTitle[] { new(1, "a"), new(2, "b") }, 0, 2, false);
        c.W.Press(CharacterSpot.Reset); c.W.Press(CharacterSpot.Picture); c.W.Press(CharacterSpot.News); c.W.Press(CharacterSpot.Wedding);
        c.W.Press(CharacterSpot.Title); c.W.PickTitle(1); c.W.AddPoint(0);
        Assert.That(c.Take(), Is.Empty);
        Assert.That((c.W.TitlesOpen, c.W.SelectedTitle), Is.EqualTo((false, 0)));
    }

    [Test]
    public void ATabIsReportedOnceAndItsSlotsAreReadAgain()
    {
        var c = new Win();
        c.Click(CharacterWindow.TabX + CharacterWindow.TabStep * 2 + 5, 235);
        c.Click(CharacterWindow.TabX + CharacterWindow.TabStep * 2 + 5, 235);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onChangeTab(2)" }));
        Assert.That(c.W.Badges, Is.True);
        Assert.That(c.Drawn().Slots, Has.Length.EqualTo(12));
    }

    [Test]
    public void ADoubleClickUsesTheItemButNotOneThatChangedBetween()
    {
        var c = new Win();
        c.ClickSlot(0); c.Now += 100; c.ClickSlot(0);
        Assert.That(c.Take(), Is.EqualTo(new[] { "notifySlotUse(E.0,0)" }));
        c.ClickSlot(0); c.Now += 100; c.Items["E.0"] = 99; c.ClickSlot(0);
        Assert.That(c.Take(), Is.Empty, "another item since the first click");
        c.Now += 5000; c.ClickSlot(0);
        Assert.That(c.Take(), Is.Empty, "too late");
        var (x, y) = c.Mid(1);
        c.W.RightDown(x, y); c.W.RightUp(x, y);
        Assert.That(c.Take(), Is.EqualTo(new[] { "notifySlotUse(E.1,1)" }));
        c.W.RightDown(x, y); c.Items["E.1"] = 77; c.W.RightUp(x, y);
        Assert.That(c.Take(), Is.Empty, "the item under the press is gone");
    }

    [Test]
    public void OnlyASlotWithItsPressedItemIsDragged()
    {
        var c = new Win();
        var (x, y) = c.Mid(0);
        c.W.MouseDown(x, y);
        c.W.MouseMove(x + CharacterWindow.DragDistance - 1, y);
        Assert.That(c.Take(), Is.Empty);
        c.W.MouseMove(x + CharacterWindow.DragDistance, y);
        Assert.That(c.Take(), Is.EqualTo(new[] { "drag E.0" }));
        c.W.MouseUp(x + 9, y, false);
        c.W.MouseDown(x, y); c.Items["E.0"] = 55; c.W.MouseMove(x + 20, y); c.W.MouseUp(x + 20, y, false);
        var (ex, ey) = c.Mid(4);
        c.W.MouseDown(ex, ey); c.W.MouseMove(ex + 20, ey); c.W.MouseUp(ex + 20, ey, false);
        Assert.That(c.Take(), Is.Empty, "a changed item and an empty slot");
    }

    [Test]
    public void TheTitleListOpensAtTheWornTitleAndClosesByAPick()
    {
        var c = new Win();
        c.I.SetTitles(Enumerable.Range(0, 10).Select(i => new CharacterTitle((uint)i * 100, "t" + i)).ToArray(), 7, 5, true);
        c.OpenTitles();
        Assert.That((c.W.TitlesOpen, c.W.FirstTitle, c.W.ShownTitles), Is.EqualTo((true, 3, 5)));
        Assert.That(c.W.HitTest(RowX, RowY(1)), Is.EqualTo(new CharacterHit(CharacterSpot.TitleRow, 4)));
        c.Click(BarX, CharacterWindow.ListY + 5);
        Assert.That(c.W.FirstTitle, Is.EqualTo(2), "the upper arrow");
        Assert.That(c.W.Wheel(RowX, RowY(0), -1), Is.True);
        Assert.That(c.W.FirstTitle, Is.GreaterThan(2));
        c.W.Wheel(RowX, RowY(0), 50);
        c.Click(RowX, RowY(2));
        Assert.That(c.Take(), Is.EqualTo(new[] { "onTitleChange(200)" }));
        Assert.That((c.W.TitlesOpen, c.W.SelectedTitle), Is.EqualTo((false, 2)));
        c.OpenTitles();
        c.Click(RowX, RowY(2 - c.W.FirstTitle));
        Assert.That(c.Take(), Is.Empty, "the worn title again");
    }

    /// <summary>A new record of the player (a changed item, a level) fills the window again: an open list with the same titles stays
    /// open where it was scrolled to, other titles close it.</summary>
    [Test]
    public void TheOpenTitleListStaysThroughAnUpdateWithTheSameTitles()
    {
        var c = new Win();
        CharacterTitle[] Titles(int n) => Enumerable.Range(0, n).Select(i => new CharacterTitle((uint)i * 100, "t" + i)).ToArray();
        c.I.SetTitles(Titles(10), 0, 5, true);
        c.OpenTitles();
        c.W.TitleBar.MoveTo(3);
        c.I.SetTitles(Titles(10), 1, 5, true);
        Assert.That((c.W.TitlesOpen, c.W.FirstTitle, c.W.SelectedTitle), Is.EqualTo((true, 3, 1)));
        c.Click(RowX, RowY(1));
        Assert.That(c.Take(), Is.EqualTo(new[] { "onTitleChange(400)" }));
        c.OpenTitles();
        c.I.SetTitles(Titles(9), 1, 5, true);
        Assert.That(c.W.TitlesOpen, Is.False);
    }

    [Test]
    public void APressElsewhereClosesTheTitleListAndADisabledOneStaysClosed()
    {
        var c = new Win();
        c.OpenTitles();
        c.Click(500, 660);
        Assert.That(c.W.TitlesOpen, Is.False);
        c.OpenTitles();
        c.W.PressedOutside();
        Assert.That(c.W.TitlesOpen, Is.False);
        c.OpenTitles(); c.OpenTitles();
        Assert.That(c.W.TitlesOpen, Is.False, "its own button");
        c.I.SetTitles(new CharacterTitle[] { new(1, "a") }, 0, 1, false);
        c.OpenTitles();
        Assert.That(c.W.TitlesOpen, Is.False);
    }

    [Test]
    public void ThePlusButtonAddsOnceOrRepeatsWhileHeld()
    {
        var c = new Win();
        c.Click(PlusX, PlusY(3));
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAddStatPoint(4)" }));
        c.W.MouseDown(PlusX, PlusY(3));
        Assert.That(c.W.Counting, Is.True);
        c.W.Advance(0.69);
        Assert.That(c.Take(), Is.Empty);
        for (int i = 0; i < 3; i++) c.W.Advance(0.05);
        c.W.MouseUp(PlusX, PlusY(3), false);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAddStatPointRepeat(4)", "onAddStatPointRepeat(4)", "onAddStatPointRepeat(4)", "onAddStatPointStop(4)" }), "held: no single add as well");
        Assert.That(c.W.Counting, Is.False);
        c.W.MouseDown(PlusX, PlusY(1));
        c.W.Advance(0.71); c.Take();
        c.W.MouseGone();
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAddStatPointStop(2)" }), "the window closes while it is held");
    }

    /// <summary>The game stood still for two seconds with the plus button down: no points were asked for in that time.</summary>
    [Test]
    public void AHeldPlusButtonAddsNoPointsForAStandstill()
    {
        var c = new Win();
        c.W.MouseDown(PlusX, PlusY(0));
        c.W.Advance(2.0);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAddStatPointRepeat(1)" }));
        c.W.Advance(0.04);
        Assert.That(c.Take(), Is.Empty, "the next one is a whole interval away");
        c.W.Advance(0.02);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAddStatPointRepeat(1)" }));
    }

    [TestCase(9, 25, 19, 200.0, 692.0)]
    [TestCase(8, 24, 18, 180.0, 672.0)]
    public void TheStatPageShowsTheLinesTheMovieHas(int first, int attack, int defense, double second, double third)
    {
        var c = new Win();
        c.I.SetStats(new[] { first, attack, defense }.SelectMany((n, g) => Enumerable.Range(0, n).Select(i => new CharacterStat(g, i, (g, i) is (1, 21) ? "" : "s", "1", "-"))).ToArray());
        Assert.That(c.W.Groups.Select(g => (g.Rows, g.Y)), Is.EqualTo(new[] { (first, 8.0), (24, second), (18, third) }), "a nameless stat between others keeps its line");
        Assert.That(c.W.Stats, Has.Count.EqualTo(first + 24 + 18));
    }

    [TestCase(1)]
    [TestCase(4)]
    [TestCase(40)]
    [TestCase(300)]
    public void TheTitleListKeepsItsArrowsAndHasOneThumbLength(int rows)
    {
        var c = new Win();
        c.I.SetTitles(Enumerable.Range(0, rows).Select(i => new CharacterTitle((uint)i * 100, "t" + i)).ToArray(), 0, Math.Min(rows, 5), true);
        c.OpenTitles();
        Assert.That(c.W.TitleBar.ThumbHeight, Is.EqualTo(rows > 5 ? CharacterWindow.ListThumb : 0));
        Assert.That(c.W.HitTest(BarX, CharacterWindow.ListY + 3).Part, Is.EqualTo(CharacterSpot.TitleUp));
        c.Click(BarX, CharacterWindow.ListY + 3);
        Assert.That((c.W.TitlesOpen, c.W.FirstTitle), Is.EqualTo((true, 0)), "a press on the bar picks no title");
    }

    [Test]
    public void TheStatPageOpensAndScrollsByRows()
    {
        var c = new Win();
        c.I.SetStats(new[] { 9, 24, 18 }.SelectMany((n, g) => Enumerable.Range(0, n).Select(i => new CharacterStat(g, i, "s", "1", "-"))).ToArray());
        c.ClickOn(CharacterSpot.Detail);
        Assert.That(c.Take(), Is.EqualTo(new[] { "resized", "onDetailInfo()" }));
        Assert.That(c.W.Width, Is.EqualTo(CharacterWindow.WideWidth));
        Assert.That(c.W.Groups.Select(g => (g.First, g.Rows, g.Y)), Is.EqualTo(new[] { (0, 9, 8.0), (9, 24, 200.0), (33, 18, 692.0) }));
        Assert.That(c.W.HitTest(800, CharacterWindow.StatOriginY + 205), Is.EqualTo(new CharacterHit(CharacterSpot.StatLine, 9)));
        Assert.That(c.W.Wheel(800, 300, -1), Is.True);
        Assert.That(c.W.StatOffset, Is.EqualTo(20 * c.W.StatScroll).And.GreaterThan(0));
        c.W.Wheel(800, 300, -500);
        Assert.That(c.W.StatScroll, Is.EqualTo(c.W.LastStatScroll));
        Assert.That(c.W.StatThumbY, Is.EqualTo(CharacterWindow.StatBarHeight - CharacterWindow.StatThumb));
        double x = CharacterWindow.StatBarX + 4, y = CharacterWindow.StatBarY + c.W.StatThumbY + 10;
        c.W.MouseDown(x, y); c.W.MouseMove(x, CharacterWindow.StatBarY - 100); c.W.MouseUp(x, CharacterWindow.StatBarY - 100, false);
        Assert.That(c.W.StatScroll, Is.Zero, "the thumb pulled to the top");
        c.ClickOn(CharacterSpot.Detail);
        Assert.That(c.W.Width, Is.EqualTo(CharacterWindow.NarrowWidth));
    }

    [Test]
    public void TheAvatarTurnsWithTheRightButtonAndZoomsWithTheWheel()
    {
        var c = new Win();
        c.W.RightDown(225, 500);
        c.W.MouseMove(235, 497);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAvatarMouseDown(1)", "onAvatarMouseMove(10,-3,1)" }));
        Assert.That(c.W.Pressing, Is.True);
        c.W.RightUp(235, 497);
        c.Take();
        c.W.MouseMove(240, 497);
        Assert.That(c.Take(), Is.Empty);
        Assert.That(c.W.Wheel(225, 500, 1), Is.True);
        Assert.That(c.Take(), Is.EqualTo(new[] { "onAvatarMouseWheel(1)" }));
        c.I.ShowAvatar(false);
        Assert.That(c.W.Wheel(225, 500, 1), Is.False);
        c.W.RightDown(225, 500);
        Assert.That(c.Take(), Is.Empty);
    }

    [Test]
    public void TheWindowIsDraggedByItsBarOnlyWhenItMayBe()
    {
        var c = new Win();
        c.Click(300, 20);
        Assert.That(c.Take(), Is.EqualTo(new[] { "bar down", "bar up" }));
        c.I.SetCanDrag(false);
        c.Click(300, 20);
        Assert.That(c.Take(), Is.Empty);
    }

    [Test]
    public void OnlyWhatChangedIsDrawnAgain()
    {
        var c = new Win();
        Assert.That(c.W.Dirty, Is.False);
        c.W.Advance(1);
        Assert.That(c.W.Dirty, Is.False, "nothing is drawn while the window stands still");
        c.I.SlotChanged("E.1");
        Assert.That(c.Drawn().Slots, Is.EqualTo(new[] { 1 }));
        var (x, y) = c.Mid(0);
        c.W.MouseMove(x, y);
        Assert.That(c.Drawn(), Is.EqualTo((CharacterDirty.Motion, Array.Empty<int>())).Using<(CharacterDirty, int[])>((a, b) => a.Item1 == b.Item1 && a.Item2.SequenceEqual(b.Item2)));
        c.W.MouseMove(x + 1, y);
        Assert.That(c.W.Dirty, Is.False, "still over the same slot");
        c.I.SetStatPoint(0, "s", "2", true, null);
        Assert.That(c.Drawn().Parts, Is.EqualTo(CharacterDirty.Points));
        Assert.That(c.W.Point(0).CanAdd, Is.True, "null keeps what it was");
    }

    [Test]
    public void ACooldownRunsOutByItself()
    {
        var c = new Win();
        c.Members.Add(("totalTime", 10f)); c.Members.Add(("remainTime", 2f));
        c.I.SlotChanged("E.0"); c.Drawn();
        Assert.That(c.W.Counting, Is.True);
        c.W.Advance(1);
        Assert.That(c.W.Cooldown(0).Remain, Is.EqualTo(1).Within(0.01));
        c.W.Advance(1.1);
        Assert.That(c.W.Cooldown(0).Total, Is.Zero);
        Assert.That(c.W.Counting, Is.False);
    }

    [Test]
    public void MovingOverTheWindowAllocatesNothing()
    {
        var c = new Win();
        c.OpenStats(9, 24, 18);
        void Sweep() { for (int y = 60; y < 720; y += 7) for (int x = 5; x < 1080; x += 9) c.W.MouseMove(x, y); }
        Sweep(); c.Drawn();
        // the smallest of a few: a collection another test starts counts the thread's unused allocation buffer as allocated
        long least = long.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Sweep();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.Zero);
    }
}
