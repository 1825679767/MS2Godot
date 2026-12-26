using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// The search of the native journals on the player's data, typed into the field of their own player; the movie has none.
public partial class QuestWindowMovieTests
{
    static QuestWindowState StateOf(Journal j) => j.Native != null ? j.Native.Window : j.Phone.Window.Quests;
    static AsTextField FieldOf(Journal j) => j.Native != null ? j.Native.Search : j.Phone.Search;
    static List<QuestLogNode> RowsOf(QuestWindowState w) => Enumerable.Range(0, w.RowCount).Select(w.Row).ToList();

    /// <summary>What a search leaves of the whole list, found the plain way.</summary>
    static List<(uint, int)> Expected(QuestLog log, QuestLogNode root, string text)
    {
        bool Has(string name) => name.Contains(text, StringComparison.OrdinalIgnoreCase);
        var found = new List<(uint, int)>();
        foreach (var n in root.Nodes.Where(n => n.Renderer == QuestWindowState.ChapterRow))
        {
            var quests = Has(n.Label) ? n.Nodes : n.Nodes.Where(q => Has(log.QuestTitle((int)q.Id))).ToList();
            if (quests.Count == 0 && !Has(n.Label)) continue;
            found.Add((0, n.Chapter));
            found.AddRange(quests.Select(q => (q.Id, 0)));
        }
        return found;
    }

    [Test, GameData]
    public void WhatIsTypedIsFoundInEveryList([Values] bool phone)
    {
        var j = Journal.Open(!phone, true, phone);
        var w = StateOf(j);
        int lists = 0, narrowed = 0;
        w.SearchFocus(true);
        for (int tab = 0; tab < 4; tab++)
            for (int sub = 0; sub < (tab is 1 or 3 ? 2 : 3); sub++)
            {
                w.PickTab(tab);
                w.PickSubTab(sub);
                var before = RowsOf(w).Select(n => (n.Id, n.Chapter, n.Label, n.Field)).ToList();
                foreach (string text in new[] { "the", "a", "zzzz" })
                {
                    w.ClearSearch();
                    j.P.TypeText(text);
                    Assert.That((FieldOf(j).Text, w.SearchText), Is.EqualTo((text, text)));
                    var rows = RowsOf(w);
                    Assert.That(rows.Where(n => n.Renderer is QuestWindowState.QuestRow or QuestWindowState.ChapterRow).Select(n => (n.Id, n.Chapter)),
                        Is.EqualTo(Expected(j.C.Log, j.C.Log.Build(), text)), $"list {tab}/{sub} '{text}'");
                    for (int i = 0; i < rows.Count; i++)
                        if (rows[i].Renderer is QuestWindowState.ContinentRow or QuestWindowState.RegionRow)
                            Assert.That(rows.Skip(i).FirstOrDefault(n => n.Renderer is not (QuestWindowState.ContinentRow or QuestWindowState.RegionRow)), Is.Not.Null, "a heading has something under it");
                    if (rows.Count > 0 && rows.Count < before.Count) narrowed++;
                }
                w.ClearSearch();
                Assert.That(RowsOf(w).Select(n => (n.Id, n.Chapter, n.Label, n.Field)), Is.EqualTo(before), "the list as it was");
                if (before.Count > 0) lists++;
            }
        Assert.That((lists, narrowed), Is.GreaterThan((5, 3)), "the test's quests fill the lists");
        TestContext.Progress.WriteLine($"{lists} lists with quests, {narrowed} searches left a part of one");
    }

    /// <summary>The field is a real one of the player: a click gives it the keys, a click elsewhere takes them; Escape and Enter are its own while
    /// it has them.</summary>
    [Test, GameData]
    public void TheFieldTakesTheKeysWhileItHasTheFocus()
    {
        var j = Journal.Open(true, false);
        var w = j.Native.Window;
        int all = w.RowCount;
        Assert.That(j.C.KeysWhileTextFocused, Is.False);
        Assert.That(j.C.EnterKey(), Is.False, "Enter is the chat's");
        j.Click(QuestWindow.SearchX + 40, QuestWindow.SearchY + 15);
        Assert.That((j.P.Focus == j.Native.Search, w.SearchFocused, j.C.KeysWhileTextFocused), Is.EqualTo((true, true, true)));
        j.P.TypeText("zzzz");
        Assert.That(w.NothingFound, Is.True);
        Assert.That(j.C.EscapeKey(), Is.True);
        Assert.That((w.SearchText, w.SearchFocused, w.RowCount, j.C.IsClosed), Is.EqualTo(("", true, all, false)));
        Assert.That(j.C.EscapeKey(), Is.True);
        Assert.That((w.SearchFocused, j.C.KeysWhileTextFocused, j.C.IsClosed), Is.EqualTo((false, false, false)));
        j.Click(QuestWindow.SearchButtonX + 12, QuestWindow.SearchButtonY + 12);
        Assert.That(w.SearchFocused, Is.True, "the magnifier");
        j.P.TypeText("a");
        Assert.That(j.C.EnterKey(), Is.True);
        Assert.That((w.SearchFocused, w.SearchText), Is.EqualTo((false, "a")));
        j.Click(QuestWindow.SearchButtonX + 12, QuestWindow.SearchButtonY + 12);
        Assert.That((w.SearchFocused, w.SearchText, j.Native.Search.Text), Is.EqualTo((true, "", "")), "the cross");
        j.Click(75, 400);
        Assert.That(w.SearchFocused, Is.False, "a click beside it");
        j.C.EscapeKey();
        j.Pass(40);
        Assert.That(j.C.IsClosed, Is.True);
    }

    /// <summary>A chapter clicked in a search sounds and empties the detail as one of the list does, and the log's own chapters stay.</summary>
    [Test, GameData]
    public void AFoundChapterFoldsAsOneOfTheListDoes([Values] bool phone)
    {
        var j = Journal.Open(!phone, false, phone);
        var w = StateOf(j);
        var chapters = RowsOf(w).Where(n => n.Renderer == QuestWindowState.ChapterRow).Select(n => (n.Chapter, w.Opened(n))).ToList();
        int quest = (int)RowsOf(w).First(n => n.Renderer == QuestWindowState.QuestRow).Id;
        j.C.FocusQuest(quest);
        w.SearchFocus(true);
        j.P.TypeText(DataSets.Name == "cms2" ? j.C.Log.Table.QuestName(quest).First(char.IsLetter).ToString() : "a");
        int chapter = RowsOf(w).FindIndex(n => n.Renderer == QuestWindowState.ChapterRow);
        j.Said.Clear();
        w.PickRow(chapter);
        Assert.That((j.Said.Contains("sound " + QuestDialogController.ChapterCloseSound), w.SelectedId, w.Id, w.Hint), Is.EqualTo((true, 0, 0u, true)));
        w.PickRow(chapter);
        Assert.That(j.Said, Does.Contain("sound " + QuestDialogController.ChapterOpenSound));
        w.ClearSearch();
        j.C.RefreshTab();
        Assert.That(RowsOf(w).Where(n => n.Renderer == QuestWindowState.ChapterRow).Select(n => (n.Chapter, w.Opened(n))), Is.EqualTo(chapters));
    }

    /// <summary>A window that closes has let go of the keys before it is gone; Enter is the chat's while somebody writes there.</summary>
    [Test, GameData]
    public void TheKeysAreTheGamesAgainWhenTheWindowCloses([Values] bool phone)
    {
        var j = Journal.Open(!phone, false, phone);
        var w = StateOf(j);
        w.SearchFocus(true);
        j.P.TypeText("a");
        Assert.That((j.C.EnterKey(chatTyping: true), w.SearchFocused), Is.EqualTo((false, true)));
        w.CloseAsked();
        Assert.That((w.SearchFocused, j.P.Focus, j.C.KeysWhileTextFocused), Is.EqualTo((false, (object)null, false)));
        j.Pass(40);
        Assert.That(j.C.IsClosed, Is.True);
    }

    /// <summary>The next letter goes behind the text of a window that was laid out again.</summary>
    [Test, GameData]
    public void TypingGoesOnBehindTheTextInTheWindowLaidOutAgain()
    {
        var j = Journal.Open(false, false, true);
        j.Phone.Window.Search = ("ab", true, true);
        Assert.That((j.P.Focus == j.Phone.Search, j.Phone.Search.visible), Is.EqualTo((true, true)));
        j.P.TypeText("c");
        Assert.That(j.Phone.Window.Quests.SearchText, Is.EqualTo("abc"));
    }

    /// <summary>A quest the tracker opens the journal on shows, whatever is searched for; the shown quest stays when a search hides it.</summary>
    [Test, GameData]
    public void AQuestAskedForFromOutsideEndsTheSearch([Values] bool phone)
    {
        var j = Journal.Open(!phone, false, phone);
        var w = StateOf(j);
        int quest = (int)RowsOf(w).First(n => n.Renderer == QuestWindowState.QuestRow).Id;
        j.C.FocusQuest(quest);
        Assert.That((w.SelectedId, (int)w.Id), Is.EqualTo((quest, quest)));
        w.SearchFocus(true);
        j.P.TypeText("zzzz");
        Assert.That((w.RowCount, w.SelectedId, (int)w.Id, j.C.GetSelectedID()), Is.EqualTo((0, quest, quest, quest)), "hidden, and still the shown one");
        j.C.OnParty(0x1e);
        Assert.That((int)w.Id, Is.EqualTo(quest));
        j.C.FocusQuest(quest);
        Assert.That((w.SearchText, FieldOf(j).Text, w.Row(w.Selected).Id), Is.EqualTo(("", "", (uint)quest)));
    }

    /// <summary>The phone's field stands where the window draws the text, in the screen's pixels at any scale of the stage.</summary>
    [Test, GameData]
    public void ThePhonesFieldStandsInItsPlaceInTheBar()
    {
        var j = Journal.Open(false, false, true);
        var (w, f) = (j.Phone.Window, j.Phone.Search);
        j.Phone.Place(0, 0, 1.5);
        Assert.That(f.visible, Is.False);
        w.Quests.SearchFocus(true);
        w.Settle();
        var box = w.SearchTextBox;
        Assert.That((f.visible, w.SearchOpen, j.P.Focus == f), Is.EqualTo((true, true, true)));
        Assert.That((f.x + 2 / 1.5) * 1.5, Is.EqualTo(box.X).Within(3), "the left edge");
        Assert.That(f.y * 1.5 + f.height * 1.5 / 2, Is.EqualTo(box.Y + box.H / 2.0).Within(w.SearchTextSize * 0.2), "about halfway down");
        Assert.That(f.width * 1.5, Is.EqualTo(box.W).Within(1), "as wide as its place");
        w.Quests.SearchFocus(false);
        Assert.That(f.visible, Is.False);
    }

    /// <summary>What the first letter costs, which makes the names' forms, and a further one, on the longest list.</summary>
    [Test, GameData]
    public void ALetterIsCheapOnTheLongestList()
    {
        var j = Journal.Open(true, true);
        var w = j.Native.Window;
        w.SearchFocus(true);
        j.P.TypeText("z");       // the code is ready
        w.ClearSearch();
        QuestLogNode longest = null;
        for (int tab = 0; tab < 4; tab++)
            for (int sub = 0; sub < (tab is 1 or 3 ? 2 : 3); sub++)
            {
                w.PickTab(tab); w.PickSubTab(sub);
                var root = j.C.Log.Build();
                if (longest == null || Count(root) > Count(longest)) longest = root;
            }
        static int Count(QuestLogNode root) => root.Nodes.Sum(n => n.Nodes?.Count ?? 0);
        var other = new QuestWindow { PlainName = j.C.QuestName };
        double Time(Action what) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); what(); return System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        double set = Time(() => other.SetList(longest)), first = Time(() => other.SearchChanged("t")), next = Time(() => other.SearchChanged("th"));
        TestContext.Progress.WriteLine($"{Count(longest)} quests: list {set:F3} ms, first letter {first:F3} ms, the next {next:F3} ms");
        Assert.That(first, Is.LessThan(50));
    }
}
