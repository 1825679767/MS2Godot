using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The search of the native quest journal (<see cref="QuestWindowState"/>): what it leaves in the list, what stays chosen and
/// open, and its field in the two layouts.</summary>
[TestFixture]
public class QuestSearchTests
{
    static QuestLogNode Quest(uint id, string label, bool progress = true) =>
        new() { Renderer = QuestWindowState.QuestRow, Id = id, Label = label, Progress = progress, Icon = progress ? "progress" : "complete" };

    static QuestLogNode Chapter(int id, string name, bool open, params QuestLogNode[] quests) =>
        new() { Renderer = QuestWindowState.ChapterRow, Chapter = id, Label = name, Level = "", Type = open ? QuestLogTree.TypeOpen : QuestLogTree.TypeClosed, Nodes = quests.ToList() };

    static QuestLogNode Continent(string name) => new() { Renderer = QuestWindowState.ContinentRow, Label = name };
    static QuestLogNode Region(string name) => new() { Renderer = QuestWindowState.RegionRow, Field = name };

    // "Rose garden" and "stone" in Korean
    const string Rose = "\uc7a5\ubbf8 \uc815\uc6d0", Stone = "\ub3cc";

    static QuestLogNode List(bool boy = true, string boyLabel = "A Boy's Curiosity (Lv. 6)") => new()
    {
        Type = QuestLogTree.TypeOpen,
        Nodes = new()
        {
            Continent("Victoria"), Region("Ellinia"),
            Chapter(1, "Forest Lurkers", true, Quest(11, "Relaying the Message (Lv. 8)"), Quest(12, "Wolf Hunt (Lv. 9)")),
            Region("Perion"),
            Chapter(2, "The Mischievous Sibling", false, boy ? new[] { Quest(21, boyLabel), Quest(22, "The Lost Cat (Lv. 7)") } : new[] { Quest(22, "The Lost Cat (Lv. 7)") }),
            Continent("Karkar"),
            Chapter(3, "Stone Garden", true, Quest(31, Rose), Quest(32, "Élan vital")),
            new QuestLogNode(),      // a chapter without a text
        },
    };

    static string Rows(QuestWindowState w) => string.Join(" ", Enumerable.Range(0, w.RowCount).Select(i => w.Row(i)).Select(n =>
        n.Renderer switch { QuestWindowState.QuestRow => n.Id.ToString(), QuestWindowState.ChapterRow => (w.Opened(n) ? "c" : "x") + n.Chapter, QuestWindowState.ContinentRow => n.Label, _ => n.Field ?? "?" }));

    const string All = "Victoria Ellinia c1 11 12 Perion x2 Karkar c3 31 32 ?";

    sealed class Win
    {
        public readonly QuestWindow W = new();
        public readonly List<string> Sent = new();
        public Win()
        {
            W.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args) + ")");
            W.SearchTextSet = t => Sent.Add("text '" + t + "'");
            W.SearchFocus = on => { Sent.Add(on ? "focus" : "no focus"); W.SearchFocusChanged(on); };
            W.SetList(List());
            Drawn();
        }
        public string Find(string text) { W.SearchChanged(text); return Rows(W); }
        public string Take() { string s = string.Join(" ", Sent); Sent.Clear(); return s; }
        public (QuestDirty Parts, uint Rows) Drawn() => (W.TakeDirty(), W.TakeRows());
        public void Click(double x, double y) { W.MouseDown(x, y); W.MouseUp(x, y, false); }
        public void Pick(uint quest) { for (int i = 0; i < W.RowCount; i++) if (W.Row(i).Id == quest) { W.PickRow(i); return; } Assert.Fail("no row of " + quest); }
    }

    [TestCase("", All, TestName = "NothingTypedIsTheWholeList")]
    [TestCase("   ", All, TestName = "BlanksAreNoSearch")]
    [TestCase("wolf", "Victoria Ellinia c1 12", TestName = "AQuestShowsUnderItsChapterAndHeadings")]
    [TestCase("  WOLF ", "Victoria Ellinia c1 12", TestName = "CaseAndBlanksAroundDoNotCount")]
    [TestCase("lost", "Victoria Perion c2 22", TestName = "AShutChapterShowsWhatWasFound")]
    [TestCase("forest", "Victoria Ellinia c1 11 12", TestName = "AChapterShowsAllItsQuests")]
    [TestCase("the", "Victoria Ellinia c1 11 Perion c2 21 22", TestName = "ChaptersAndQuestsTogether")]
    [TestCase("ÉLAN", "Karkar c3 32", TestName = "AccentedLettersHaveNoCaseEither")]
    [TestCase("\uc7a5", "Karkar c3 31", TestName = "ASyllable")]
    [TestCase("\uc790", "Karkar c3 31", TestName = "AHalfTypedSyllableFindsTheWholeOne")]
    [TestCase("\u3148", "Karkar c3 31", TestName = "ALoneConsonant")]
    [TestCase(Stone, "", TestName = "NothingFound")]
    [TestCase("victoria", "", TestName = "AHeadingIsNoName")]
    public void TheListIsWhatWasFound(string text, string rows)
    {
        var c = new Win();
        Assert.That(c.Find(text), Is.EqualTo(rows));
        Assert.That(c.W.NothingFound, Is.EqualTo(rows.Length == 0));
        Assert.That(c.Find(""), Is.EqualTo(All), "the list as it was");
        Assert.That(c.W.NothingFound, Is.False);
        Assert.That(c.Take(), Is.Empty, "the game hears nothing of a search");
    }

    /// <summary>The level beside a name is no part of it.</summary>
    [Test]
    public void TheNameAloneCounts()
    {
        var c = new Win();
        int asked = 0;
        c.W.PlainName = id => { asked++; return id == 12 ? "Wolf Hunt" : null; };
        Assert.That(c.Find("hunt"), Is.EqualTo("Victoria Ellinia c1 12"));
        Assert.That(c.Find("9"), Is.Empty, "the name of its own has no level");
        Assert.That(asked, Is.EqualTo(6), "each name once, however many letters are typed");
        Assert.That(new Win().Find("(lv. 9"), Is.EqualTo("Victoria Ellinia c1 12"), "without one the row's text is looked at");
    }

    [Test]
    public void TheNamesAreNotLookedAtBeforeTheFirstLetter()
    {
        var c = new Win();
        int asked = 0;
        c.W.PlainName = _ => { asked++; return null; };
        c.W.SetList(List());
        c.W.SearchFocusChanged(true);
        Assert.That(asked, Is.Zero);
    }

    [Test]
    public void TheChosenQuestStaysChosenWhileItIsHidden()
    {
        var c = new Win();
        c.Pick(12);
        c.Take();
        c.Find("lost");
        Assert.That((c.W.Selected, c.W.SelectedId), Is.EqualTo((-1, 12)));
        c.Find("lost c");
        Assert.That(c.W.SelectedId, Is.EqualTo(12), "a further letter");
        c.Find("hunt");
        Assert.That(c.W.Row(c.W.Selected).Id, Is.EqualTo(12));
        c.Find("lost");
        c.W.SetList(List());
        Assert.That(c.W.SelectedId, Is.EqualTo(12), "the list came anew");
        c.Find("");
        Assert.That((c.W.Row(c.W.Selected).Id, c.W.SelectedId), Is.EqualTo((12u, 12)));
        Assert.That(c.Take(), Is.Empty);
        c.Find("lost");
        c.W.SetTab(1);
        Assert.That(c.W.SelectedId, Is.Zero, "another list has another choice");
        Assert.That(c.W.SearchText, Is.EqualTo("lost"), "the search goes on in the next list");
    }

    [Test]
    public void AHiddenQuestThatLeftTheListIsNotChosenAnyMore()
    {
        var c = new Win();
        c.Find("boy");
        c.Pick(21);
        c.Find("forest");
        Assert.That(c.W.SelectedId, Is.EqualTo(21));
        c.W.SetList(List(boy: false));
        Assert.That(c.W.SelectedId, Is.Zero);
    }

    [Test]
    public void AQuestThatChangesWhileFilteredChangesInTheFilteredList()
    {
        var c = new Win();
        Assert.That(c.Find("boy"), Is.EqualTo("Victoria Perion c2 21"));
        var done = List();
        done.Nodes[4].Nodes[0].Progress = false;
        c.W.SetList(done);
        Assert.That(Rows(c.W), Is.EqualTo("Victoria Perion c2 21"));
        Assert.That(c.W.Row(3).Progress, Is.False);
        c.W.SetList(List(boy: false));
        Assert.That(Rows(c.W), Is.Empty, "given up");
        Assert.That(c.W.NothingFound, Is.True);
        c.W.SetList(List());
        Assert.That(Rows(c.W), Is.EqualTo("Victoria Perion c2 21"), "taken again");
        c.Find("");
        Assert.That(Rows(c.W), Is.EqualTo(All));
    }

    [Test]
    public void AChapterShutInASearchIsAsBeforeAfterIt()
    {
        var c = new Win();
        c.Find("lost");
        c.W.PickRow(2);
        Assert.That((Rows(c.W), c.Take()), Is.EqualTo(("Victoria Perion x2", "OnFoldFoundChapter(False)")), "the log keeps its open chapters: it hears of no choice in its own list");
        c.W.PickRow(2);
        Assert.That((Rows(c.W), c.Take()), Is.EqualTo(("Victoria Perion c2 22", "OnFoldFoundChapter(True)")));
        c.W.PickRow(2);
        c.Take();
        Assert.That(c.Find("the lost"), Is.EqualTo("Victoria Perion c2 22"), "another search shows all it finds");
        Assert.That(c.Take(), Is.Empty);
        Assert.That(c.Find(""), Is.EqualTo(All));
        c.W.PickRow(6);
        Assert.That(c.Take(), Is.EqualTo("OnSelectChapter(2)"));
    }

    [Test]
    public void ASearchBeginsAtTheTopAndEndsAtTheChosenQuest()
    {
        var c = new Win();
        c.W.SetList(new QuestLogNode { Type = QuestLogTree.TypeOpen, Nodes = new() { Chapter(1, "one", true, Enumerable.Range(1, 60).Select(i => Quest((uint)i, "quest " + i)).ToArray()) } });
        c.W.SelectRow(40);
        Assert.That(c.W.List.First, Is.EqualTo(40));
        c.Find("quest");
        Assert.That(c.W.List.First, Is.Zero);
        c.Find("");
        Assert.That(c.W.List.First, Is.EqualTo(40));
    }

    static QuestLogNode Long() => new() { Type = QuestLogTree.TypeOpen, Nodes = new() { Chapter(1, "one", true, Enumerable.Range(1, 60).Select(i => Quest((uint)i, "quest " + i)).ToArray()) } };

    /// <summary>A search that chose nothing leaves the list where it stood, with a quest chosen elsewhere in it or none.</summary>
    [Test]
    public void AnEmptiedSearchBringsTheListsPlaceBack([Values] bool chosen)
    {
        var c = new Win();
        c.W.SetList(Long());
        if (chosen) c.W.SelectRow(3);
        c.W.List.MoveTo(20);
        c.Find("quest 4");
        c.Find("quest 41");
        c.W.SetList(Long());
        c.Find("");
        Assert.That(c.W.List.First, Is.EqualTo(20));
        c.Find("quest 41");
        c.Pick(41);
        c.Find("");
        Assert.That((c.W.SelectedId, c.W.List.First), Is.EqualTo((41, 41)), "to the quest chosen in the search");
    }

    [Test]
    public void AnotherListOrFilterInASearchBeginsAtTheTopAfterIt([Values] bool filter)
    {
        var c = new Win();
        c.W.SetList(Long());
        c.W.List.MoveTo(20);
        c.Find("quest 4");
        if (filter) c.W.PickFilter(); else c.W.PickTab(2);
        c.W.SetList(Long());
        c.Find("");
        Assert.That(c.W.List.First, Is.Zero);
    }

    [Test]
    public void AnEmptiedSearchBringsThePhonesPlaceBack()
    {
        var c = new PhoneQuestWindowTests.Win(200);
        var list = c.W.List.List.Scroll;
        list.Jump(3000);
        int at = list.Offset;
        Assert.That(at, Is.EqualTo(3000));
        c.W.Quests.SearchChanged("quest 5000");
        Assert.That(list.Offset, Is.Zero);
        c.W.Quests.SearchChanged("");
        c.W.Settle();
        Assert.That(list.Offset, Is.EqualTo(at));
        Assert.That(c.W.List.List.Parts.Any(p => p.Box.Y < c.W.List.List.View.Bottom + at && p.Box.Bottom > at), Is.True, "with its rows");
    }

    /// <summary>The paper asks for a quest to be picked when the list has some, found or not.</summary>
    [Test]
    public void TheHintIsForTheListNotForWhatWasFound()
    {
        var c = new Win();
        string hint = c.W.HintText;
        c.Find(Stone);
        Assert.That(c.W.HintText, Is.EqualTo(hint));
    }

    [Test]
    public void EscapeEmptiesTheFieldThenLeavesIt()
    {
        var c = new Win();
        Assert.That(c.W.LeaveSearch(), Is.False, "without the focus the key is the window's");
        c.W.SearchFocus(true);
        c.Find("lost");
        c.Take();
        Assert.That(c.W.LeaveSearch(), Is.True);
        Assert.That((c.Take(), c.W.SearchText, c.W.SearchFocused, Rows(c.W)), Is.EqualTo(("text ''", "", true, All)));
        Assert.That(c.W.LeaveSearch(), Is.True);
        Assert.That(c.Take(), Is.EqualTo("no focus"));
        Assert.That(c.W.LeaveSearch(), Is.False);
    }

    [Test]
    public void EnterLeavesTheFieldAndKeepsTheSearch()
    {
        var c = new Win();
        Assert.That(c.W.EndSearch(), Is.False);
        c.W.SearchFocus(true);
        c.Find("lost");
        Assert.That(c.W.EndSearch(), Is.True);
        Assert.That((c.W.SearchFocused, Rows(c.W)), Is.EqualTo((false, "Victoria Perion c2 22")));
        Assert.That(c.W.EndSearch(), Is.False);
    }

    // ---- the window with a mouse

    /// <summary>The field stands on the list's left edge, halfway down the filter's row, between the tabs and the list, and leaves the filter its text.</summary>
    [Test]
    public void TheFieldIsInLineWithTheListAndTheFilter()
    {
        const double middle = QuestWindow.FilterY + QuestWindow.FilterSize / 2;
        Assert.Multiple(() =>
        {
            Assert.That(QuestWindow.SearchX, Is.EqualTo(QuestWindow.ListX));
            Assert.That(QuestWindow.SearchY + QuestWindow.SearchHeight / 2, Is.EqualTo(middle));
            Assert.That(QuestWindow.SearchY, Is.GreaterThanOrEqualTo(QuestWindow.TabY + QuestWindow.TabHeight));
            Assert.That(QuestWindow.SearchY + QuestWindow.SearchHeight, Is.LessThanOrEqualTo(QuestWindow.ListY));
            Assert.That(QuestWindow.SearchButtonX + QuestWindow.SearchButtonWidth, Is.LessThan(QuestWindow.SearchX + QuestWindow.SearchWidth));
            Assert.That(QuestWindow.FilterTextX, Is.GreaterThan(QuestWindow.SearchX + QuestWindow.SearchWidth));
        });
    }

    [Test]
    public void TheMouseFocusesTheFieldAndItsButtonEmptiesIt()
    {
        var c = new Win();
        const double fieldX = QuestWindow.SearchX + 40, fieldY = QuestWindow.SearchY + 15, buttonX = QuestWindow.SearchButtonX + 12, buttonY = QuestWindow.SearchButtonY + 12;
        Assert.That((c.W.HitTest(fieldX, fieldY).Part, c.W.HitTest(buttonX, buttonY).Part), Is.EqualTo((QuestSpot.Search, QuestSpot.SearchButton)));
        c.Click(fieldX, fieldY);
        Assert.That(c.Take(), Is.EqualTo("focus"));
        c.Click(fieldX, fieldY);
        Assert.That(c.Take(), Is.Empty, "it has the focus");
        c.W.SearchFocusChanged(false);
        c.Click(buttonX, buttonY);
        Assert.That(c.Take(), Is.EqualTo("focus"), "the magnifier");
        c.Find("lost");
        c.W.SearchFocusChanged(false);
        c.Click(buttonX, buttonY);
        Assert.That((c.Take(), Rows(c.W)), Is.EqualTo(("text '' focus", All)), "the cross");
    }

    /// <summary>The runtime's field draws the letters: the window draws its own part of the field when the hint or the button changes.</summary>
    [Test]
    public void ALetterDrawsTheListNotTheField()
    {
        var c = new Win();
        c.W.SearchFocusChanged(true);
        Assert.That(c.Drawn().Parts, Is.EqualTo(QuestDirty.Search));
        c.Find("l");
        Assert.That(c.Drawn().Parts.HasFlag(QuestDirty.Search), Is.True, "the cross comes");
        c.Find("lo");
        Assert.That(c.Drawn().Parts, Is.EqualTo(QuestDirty.ListBar));
        c.Find("lo ");
        Assert.That(c.Drawn(), Is.EqualTo((QuestDirty.None, 0u)), "nothing else is found");
    }

    // ---- the window for fingers

    static (PhoneQuestWindowTests.Win Win, List<string> Asked) Phone(double text = 1)
    {
        var c = new PhoneQuestWindowTests.Win(text: text);
        var asked = new List<string>();
        c.W.Quests.SearchTextSet = t => asked.Add("text '" + t + "'");
        c.W.Quests.SearchFocus = on => { asked.Add(on ? "focus" : "no focus"); c.W.Quests.SearchFocusChanged(on); };
        return (c, asked);
    }

    static string Names(PhoneQuestWindowTests.Win c) { c.W.Settle(); return string.Join(" ", c.W.List.List.Parts.Where(p => p.Texts.Count > 0 && !p.Name.StartsWith("track")).Select(p => p.Name.Replace(' ', '_'))); }

    [TestCase(1.0), TestCase(1.5)]
    public void TheMagnifierOpensTheFieldOverTheList(double text)
    {
        var (c, asked) = Phone(text);
        var bar = c.W.Bar;
        Assert.That(bar.Find("search"), Is.Null);
        var open = bar.Find("open search").Box;
        Assert.That((open.W, open.H, open.Right), Is.EqualTo((c.W.M.Button, c.W.M.Button, c.W.List.Box.Right)), "a finger's size, at the list's edge");
        c.Tap(bar, "open search");
        c.W.Settle();
        Assert.That(asked, Is.EqualTo(new[] { "focus" }));
        var field = bar.Find("search").Box;
        Assert.That((field.X, field.Right, field.Y), Is.EqualTo((c.W.List.Box.X, c.W.List.Box.Right, open.Y)), "as wide as the list");
        var cross = bar.Find("clear search").Box;
        Assert.That((cross.W, cross.H, cross.Right), Is.EqualTo((c.W.M.Button, c.W.M.Button, field.Right)));
        Assert.That(c.W.SearchTextBox.Right, Is.LessThanOrEqualTo(cross.X));
        Assert.That(bar.Find("options"), Is.Null);
        Assert.That(bar.Find("tracked"), Is.Null);
        // the phone's keyboard takes the lower part of the screen: the field and the first quests are over it
        Assert.That(c.W.List.List.View.Y + c.W.M.Foot, Is.LessThan(c.W.M.Screen.Height * 0.42));
        // a tap elsewhere leaves the bar as it is under the finger
        c.W.Quests.SearchFocusChanged(false);
        c.W.Settle();
        Assert.That(bar.Find("search"), Is.Not.Null);
        c.Tap(bar, "clear search");
        c.W.Settle();
        Assert.That((bar.Find("search"), bar.Find("options") != null), Is.EqualTo(((Ms2.Ui.Phone.PhonePart)null, true)));
    }

    [Test]
    public void ThePhonesListShowsWhatWasFoundOrSaysSo()
    {
        var (c, _) = Phone();
        c.Tap(c.W.Bar, "open search");
        c.W.Quests.SearchChanged("quest 5000");
        Assert.That(Names(c), Is.EqualTo("chapter_2 quest_5000"));
        c.W.Quests.SearchChanged("no such");
        Assert.That(Names(c), Is.EqualTo("nothing_found"));
        c.Tap(c.W.Bar, "clear search");
        Assert.That(Names(c), Does.StartWith("chapter_1 quest_1 quest_2").And.Not.Contains("nothing_found"));
        Assert.That(c.W.SearchOpen, Is.False);
        Assert.That(c.Take(), Is.Empty);
    }

    [Test]
    public void TheWayBackEmptiesTheFieldShutsItAndThenTheWindow()
    {
        var (c, _) = Phone();
        c.Tap(c.W.Bar, "open search");
        c.W.Quests.SearchChanged("5000");
        c.W.Back();
        Assert.That((c.W.Quests.SearchText, c.W.SearchOpen, c.W.Quests.SearchFocused), Is.EqualTo(("", true, true)));
        c.W.Back();
        Assert.That((c.W.SearchOpen, c.W.Quests.SearchFocused), Is.EqualTo((false, false)));
        Assert.That(c.Take(), Is.Empty);
        c.W.Back();
        Assert.That(c.Take(), Is.EqualTo("close"));
    }

    /// <summary>The Escape key steps back as the back gesture does: what lies over the window goes before the search.</summary>
    [Test]
    public void EscapeShutsAPopupBeforeThePhonesSearch()
    {
        var (c, _) = Phone();
        c.Tap(c.W.Bar, "open search");
        c.W.Quests.SearchChanged("5000");
        c.W.Quests.ToggleSettings();
        c.W.Settle();
        Assert.That(c.W.Popup.Hidden, Is.False);
        Assert.That(c.W.Quests.LeaveSearch(), Is.True);
        Assert.That((c.W.Popup.Hidden, c.W.Quests.SearchText), Is.EqualTo((true, "5000")));
        Assert.That(c.W.Quests.LeaveSearch(), Is.True);
        Assert.That(c.W.Quests.SearchText, Is.Empty);
    }

    /// <summary>The window is laid out again when the screen changes, as when the phone's keyboard comes: the typing goes on.</summary>
    [TestCase("", true), TestCase("", false), TestCase("5000", true), TestCase("5000", false)]
    public void ASearchGoesOnInTheWindowLaidOutAgain(string text, bool typing)
    {
        var (c, _) = Phone();
        c.Tap(c.W.Bar, "open search");
        c.W.Quests.SearchChanged(text);
        if (!typing) c.W.Quests.SearchFocusChanged(false);
        var (next, asked) = Phone(1.5);
        next.W.Search = c.W.Search;
        Assert.That((next.W.Search, asked.Contains("focus")), Is.EqualTo(((text, true, typing), typing)));
    }

    /// <summary>The keyboard's Enter puts it away; the search stands, an empty field goes with it.</summary>
    [Test]
    public void EnterOnAPhoneKeepsASearchAndShutsAnEmptyField()
    {
        var (c, _) = Phone();
        c.Tap(c.W.Bar, "open search");
        c.W.Quests.SearchChanged("5000");
        Assert.That(c.W.Quests.EndSearch(), Is.True);
        c.W.Settle();
        Assert.That((c.W.SearchOpen, c.W.Bar.Find("search").Label), Is.EqualTo((true, "5000")));
        c.Tap(c.W.Bar, "search");
        c.W.Quests.SearchChanged("");
        c.W.Quests.EndSearch();
        Assert.That(c.W.SearchOpen, Is.False);
    }
}
