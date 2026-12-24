using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sounds of the quest journal's own parts: the native window asks for what the movie asks for, at the same mouse step.</summary>
public partial class QuestWindowMovieTests
{
    // the left column under the lists' tabs has nothing to press
    const double RestX = 75, RestY = 500;

    /// <summary>One place of each part the window has now, a list part in a row of each kind.</summary>
    static List<(string What, double X, double Y)> Places(QuestWindow w)
    {
        var found = new Dictionary<string, (double X, double Y)>();
        for (double y = 3; y < QuestWindow.Height; y += 6)
            for (double x = 3; x < QuestWindow.Width; x += 6)
            {
                var hit = w.HitTest(x, y);
                if (w.HitTest(x + 6, y + 6) != hit) continue;
                string kind = hit.Part switch
                {
                    QuestSpot.Row => "Row " + w.Row(hit.Index).Renderer,
                    QuestSpot.Tab or QuestSpot.SubTab or QuestSpot.Action => $"{hit.Part} {hit.Index}",
                    var p => p.ToString(),
                };
                found.TryAdd(kind, (x + 6, y + 6));
            }
        return found.Select(f => (f.Key, f.Value.X, f.Value.Y)).ToList();
    }

    [Test, GameData, NonParallelizable]   // sets UiSound.Requested
    public void TheWindowSoundsLikeTheMovie()
    {
        var got = new List<string>();
        var heard = new Dictionary<QuestSpot, string>();
        var wrong = new List<string>();
        UiSound.Requested = (n, a) => { if (n != "button_over") got.Add(n + (a.Length > 0 ? "|" + a : "")); };   // parallel-ok: the test is [NonParallelizable]
        try
        {
            Journal movie = Journal.Open(false, false), own = Journal.Open(true, false);
            var w = own.Native.Window;
            string Take() { string s = string.Join(",", got); got.Clear(); return s; }
            (double Story, double[] Goals) heights = default;
            w.TextHeight = (story, text) => (story ? heights.Story : heights.Goals.ElementAtOrDefault(w.Goals.ToList().FindIndex(g => g.Text == text))) - 5;
            void Both(Action<Journal> what) { what(movie); heights = movie.Heights(); what(own); got.Clear(); }
            void Press(string what, double x, double y)
            {
                var part = w.HitTest(x, y).Part;
                string Of(Journal j)
                {
                    j.Move(RestX, RestY); j.Move(x, y); got.Clear();
                    j.P.MouseButton(true); j.Pass(2); string down = Take();
                    j.P.MouseButton(false); j.Pass(2); string up = Take();
                    j.Pass(25);
                    return $"down [{down}] up [{up}] later [{Take()}]";
                }
                string m = Of(movie);
                if (part == QuestSpot.Check) m = PressGestures.Once(m, 2);   // the box hands its press on to its row, which clicks too
                heights = movie.Heights();
                string n = Of(own);
                TestContext.Out.WriteLine(m == n ? $"{what}: {m}" : $"{what}: MOVIE {m} OWN {n}");
                if (m != n) wrong.Add($"{what}: the movie {m}\n  the window {n}");
                if (n.StartsWith("down [" + UiSound.ButtonClick + "]")) heard[part] = n;
            }
            // every place is looked for anew: a press can fold a chapter or empty the pane
            void All(string when, Action<Journal> start, Func<string, bool> which)
            {
                Both(start);
                foreach (string what in Places(w).Select(p => p.What).Where(which).ToList())
                {
                    Both(start);
                    var (_, x, y) = Places(w).Single(p => p.What == what);
                    Press($"{when} {what}", x, y);
                }
            }
            Action<Journal> List(int tab, int sub) => j => { j.Click(TabX(tab), 80); j.Click(75, SubY(sub)); j.Wheel(RowX, 300, 40); };

            // the arrow of the end the list is at takes no press; a notch brings it to where both do
            All("in progress", List(0, 1), p => p is not ("Close" or "Settings" or "WebGuide") && !p.StartsWith("Search"));     // the movie has no search
            All("world", List(2, 0), p => p.StartsWith("Row"));
            Both(List(0, 0));
            Press("chosen list", 75, SubY(0));
            Press("chosen tab", TabX(0), 80);
            Both(j => j.Wheel(RowX, 300, -2));
            Press("arrow up", 549, 145);
            Press("arrow down", 549, 595);

            // a quest with everything in its pane, with each of the buttons
            var table = movie.C.Log.Table;
            var going = movie.State.Records.Where(r => r.IsActive && table.Quest(r.Id) != null).ToList();
            var full = going.OrderByDescending(r => (table.Quest(r.Id).Conditions.Any(k => k.Type == 2) ? 100_000 : 0) + table.QuestDesc(r.Id).Length).First();
            foreach (var q in going.Where(r => r.Id % 4 != 0).GroupBy(r => r.Id % 28).Select(g => g.First()).Prepend(full))
            {
                All("quest " + q.Id, j => { j.C.SetSubTab(1); j.C.SelectQuest(q.Id); j.Pass(4); }, p => p.StartsWith("Action") || q == full && (p.StartsWith("Detail") || p is "Reward" or "Goal" or "Link"));
            }

            Press("settings", 1018, 74);
            Assert.That(w.SettingsOpen, Is.True);
            All("options", _ => { }, p => p is "Panel" or "SettingBox");
            Press("options saved", 909, 215);
            Assert.That(w.SettingsOpen, Is.False);
            Press("close", 1017, 29);
        }
        finally { UiSound.Requested = null; }   // parallel-ok: the test is [NonParallelizable]
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        Assert.That(heard.Keys, Is.SupersetOf(new[] { QuestSpot.Close, QuestSpot.Settings, QuestSpot.SettingBox, QuestSpot.SettingOk, QuestSpot.Tab,
            QuestSpot.SubTab, QuestSpot.Filter, QuestSpot.Row, QuestSpot.Check, QuestSpot.ListDown, QuestSpot.Action }));
    }

    static readonly PerDataSet<int> gestureQuest = new();

    /// <summary>The journal at rest on the quests in progress, with one chosen that has a button.</summary>
    static PressGestures.Side JournalSide(bool native)
    {
        var j = Journal.Open(native, false);
        j.C.SetSubTab(1); j.C.SelectQuest(gestureQuest.Value); j.Pass(40);
        return new(j.P, native ? j.Native.Entity : (AsDisplayObject)j.H.Entity, () => j.Pass(2), j.H, j.Pass);
    }

    [Test, GameData, NonParallelizable]   // sets UiSound.Requested
    public void EveryWayToPressTheWindowSoundsLikeTheMovie()
    {
        var j = Journal.Open(true, false);
        var table = j.C.Log.Table;
        gestureQuest.Value = j.State.Records.First(r => r.IsActive && r.Id % 4 == 1 && table.Quest(r.Id) != null).Id;
        j.C.SetSubTab(1); j.C.SelectQuest(gestureQuest.Value); j.Pass(40);
        var places = Places(j.Native.Window);
        PressGestures.Compare(JournalSide, places.Where(p => p.What is "Tab 1" or "SubTab 0" or "Filter" or "Check" or "Action 0" or "Settings" or "Close" || p.What.StartsWith("Row"))
            .ToList(), RestX, RestY, "Check", 2);   // see above
    }
}
