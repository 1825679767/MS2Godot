using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part search: the native journal's search field with real clicks and keys at three text sizes: where its parts are drawn, that no
/// text is cut, and that the game's own keys stay out while somebody types. --part cost: what the open call and a letter cost with every quest of
/// the data taken.</summary>
public partial class QuestWindowDriver
{
    async Task Press(Key key, char letter = '\0')
    {
        Send(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = letter, Pressed = true });
        await Frames(1);
        Send(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(1);
    }

    async Task Type(string text) { foreach (char c in text) await Press(char.IsAsciiLetter(c) ? (Key)char.ToUpperInvariant(c) : c == ' ' ? Key.Space : Key.None, c); }

    static Vector2 FieldPoint => new((float)QuestWindow.SearchX + 60, (float)(QuestWindow.SearchY + QuestWindow.SearchHeight / 2));
    static Vector2 ButtonPoint => new((float)(QuestWindow.SearchButtonX + QuestWindow.SearchButtonWidth / 2), (float)(QuestWindow.SearchButtonY + QuestWindow.SearchButtonHeight / 2));

    /// <summary>A word of a shown quest's name that not all of them have.</summary>
    string WordOfAName()
    {
        var names = Enumerable.Range(0, Win.RowCount).Select(i => Win.Row(i)).Where(Quest).Select(n => Win.PlainName((int)n.Id) ?? n.Label).ToList();
        return names.SelectMany(n => n.Split(' ')).Where(w => w.Length is >= 3 and <= 10 && w.All(char.IsLetter)).First(w => names.Count(n => n.Contains(w, StringComparison.OrdinalIgnoreCase)) < names.Count);
    }

    async Task CheckSearch()
    {
        foreach (int size in new[] { 100, 125, 150 })
        {
            Settings.TextSize = size;
            await OpenFresh(false);
            var canvas = Canvases(Movie).OfType<QuestCanvas>().Single();
            async Task Look(string at, IEnumerable<DrawnMark> marks)
            {
                await Away(); await Seconds(0.4);
                foreach (string part in CutTexts.Of(canvas).Where(p => p is "search" or "nothing" or "filterText")) Check(false, $"text {size} {at}: a text of {part} is cut");
                await Measure($"search-{size}-{at}", marks.Concat(FilterMarks()).ToList(), size == 100 && at != "empty");     // the magnifier has not three pixels of ground around it
            }
            int all = Win.RowCount;
            await Look("empty", SearchMarks("search hint", true));
            await Click(At(FieldPoint.X, FieldPoint.Y));
            Check(Win.SearchFocused, $"text {size}: a click gives the field the keys");
            string word = WordOfAName();
            // letters that are the game's keys while nobody types
            await Type("ik");
            Check(Win.SearchText == "ik" && Field<object>("inventoryMovie") == null && Log is { IsClosed: false }, $"text {size}: the letters open no window");
            await Press(Key.Escape);
            await Type(word);
            Check(Win.SearchText == word, $"text {size}: '{word}' typed is '{Win.SearchText}'");
            Check(Win.RowCount > 0 && Win.RowCount < all, $"text {size}: '{word}' leaves {Win.RowCount} of {all} rows");
            await Look("typed", SearchMarks("search text", false));
            await Press(Key.Enter);
            Check(!Win.SearchFocused && Win.SearchText == word && !UiFocus.IsTyping, $"text {size}: Enter ends the typing, not in the chat");
            await Look("found", SearchMarks("search text", true));
            await Click(At(ButtonPoint.X, ButtonPoint.Y));
            Check(Win.SearchFocused && Win.SearchText.Length == 0 && Win.RowCount == all, $"text {size}: the cross empties the field");
            await Type("Zzzz");
            Check(Win.NothingFound, $"text {size}: nothing is found");
            await Look("nothing", SearchMarks("search text", false).Append(new("nothing", Unit(QuestWindow.ListX + 4, QuestWindow.ListY + 4, QuestWindow.RowWidth - 8, 24),
                Middle: QuestWindow.ListX + QuestWindow.RowWidth / 2, MiddleY: QuestWindow.ListY + 16)));
            await Press(Key.Escape);
            Check(Win is { SearchFocused: true, SearchText.Length: 0 } && Win.RowCount == all, $"text {size}: Escape empties the field");
            await Press(Key.Escape);
            Check(Win is { SearchFocused: false } && Log is { IsClosed: false }, $"text {size}: Escape leaves the field");
            await Press(Key.Escape); await Seconds(0.6);
            Check(Movie == null, $"text {size}: then Escape closes the window");
        }
        Settings.TextSize = 100;
    }

    /// <summary>The button is looked for on the field's plain ground: with the keys the field shines around it.</summary>
    IEnumerable<DrawnMark> SearchMarks(string text, bool plain)
    {
        double middle = QuestWindow.FilterY + QuestWindow.FilterSize / 2;
        yield return new(text, Unit(QuestWindow.SearchX + 6, QuestWindow.SearchY + 5, QuestWindow.SearchButtonX - QuestWindow.SearchX - 7, QuestWindow.SearchHeight - 10), MiddleY: middle);
        if (plain) yield return new("search button", Unit(QuestWindow.SearchButtonX - 3, QuestWindow.SearchY + 2, QuestWindow.SearchButtonWidth + 4, QuestWindow.SearchHeight - 4),
            Middle: QuestWindow.SearchButtonX + QuestWindow.SearchButtonWidth / 2, MiddleY: middle, Text: false);
    }

    IEnumerable<DrawnMark> FilterMarks()
    {
        yield return new("filter text", Unit(QuestWindow.FilterTextX, QuestWindow.FilterY + 1, QuestWindow.FilterTextEnd - QuestWindow.FilterTextX, 20), MiddleY: QuestWindow.FilterY + QuestWindow.FilterSize / 2);
    }

    const int Opens = 40;

    /// <summary>Every quest of the table taken, the longest list of them open.</summary>
    async Task CheckCost()
    {
        await OpenFresh(false);
        Log.Log.State = new QuestShotState(table, PlayerLevel, table.Quests.Select(q => (int)q.Id));
        int best = 0, tab = 0;
        for (int t = 0; t < Win.Tabs; t++)
        {
            Win.PickTab(t); Win.PickSubTab(1);
            int n = Log.Log.Build().Nodes.Sum(c => c.Nodes?.Count ?? 0);
            if (n > best) (best, tab) = (n, t);
        }
        Win.PickTab(tab); Win.PickSubTab(1);
        await CloseWindow();
        var canvas = default(QuestCanvas);
        double Ms(long from) => Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        var opens = new List<double>();
        for (int i = 0; i < Opens; i++)
        {
            (Log.OpenTab, Log.OpenSubTab) = (tab, 1);
            long t = Stopwatch.GetTimestamp();
            Call("OpenQuestLog", 0);
            opens.Add(Ms(t));
            await Seconds(0.4);
            canvas = Canvases(Movie).OfType<QuestCanvas>().Single();
            if (i < Opens - 1) await CloseWindow();
        }
        var later = opens.Skip(4).Order().ToList();
        GD.Print($"quest window: {best} quests in the list, open call {opens[0]:F2} ms, later ones {later[0]:F2} at least, {later[later.Count / 4]:F2} a quarter, {later[later.Count / 2]:F2} half of them");
        await Click(At(FieldPoint.X, FieldPoint.Y));
        foreach (int round in new[] { 1, 2, 3 })
        {
            var costs = new List<string>();
            foreach (string s in new[] { "t", "th", "the", "" })
            {
                long t = Stopwatch.GetTimestamp();
                Win.SetSearch(s);
                double find = Ms(t);
                t = Stopwatch.GetTimestamp();
                canvas._Process(0);
                costs.Add($"'{s}' {find:F2} + {Ms(t):F2}");
                await Frames(3);
            }
            GD.Print($"quest window: a letter (find + draw, ms), round {round}: {string.Join(", ", costs)}");
        }
        Log.Close(); await Seconds(0.6);
    }
}
