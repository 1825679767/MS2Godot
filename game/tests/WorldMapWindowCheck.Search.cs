using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part search: the native map's search field with real clicks and keys, that the game's own keys stay out while somebody
/// types. --part cost: what the open call costs, beside the movie's (all frames: window_compare).</summary>
public partial class WorldMapWindowDriver
{
    async Task Press(Key key, char letter = '\0')
    {
        Send(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = letter, Pressed = true });
        await Frames(1);
        Send(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(1);
    }

    async Task Type(string text) { foreach (char c in text) await Press(char.IsAsciiLetter(c) ? (Key)char.ToUpperInvariant(c) : c == ' ' ? Key.Space : Key.None, c); }

    async Task CheckSearch()
    {
        await OpenFresh(false);
        // a field of the shown island whose name is letters only
        string word = Win.Fields.SelectMany(f => f.Name.Split(' ')).First(w => w.Length is >= 4 and <= 10 && w.All(char.IsAsciiLetter));
        await Press(Key.Enter);
        Check(Win.SearchFocused, "Enter gives the field the keys");
        // letters that are the game's keys while nobody types
        await Type("ikm");
        Check(Win.SearchText == "ikm" && Field<object>("inventoryMovie") == null && Map is { IsClosed: false }, $"the letters open and close no window, the field has '{Win?.SearchText}'");
        for (int i = 0; i < 3; i++) await Press(Key.Backspace);
        await Type(word);
        Check(Win.SearchText == word, $"'{word}' typed is '{Win.SearchText}'");
        await Press(Key.Enter); await Seconds(0.4);
        Check(!Win.SearchFocused && !UiFocus.IsTyping, "Enter ends the typing, not in the chat");
        Check(Win.Rows.Any(r => r.Text.Contains(word, StringComparison.OrdinalIgnoreCase)), $"'{word}' is found, {Win.Rows.Count} lines");
        await Click(On(WorldMapSpot.Search));
        Check(Win.SearchFocused, "a click gives the field the keys");
        await Click(At(700, 990));
        Check(!Win.SearchFocused, "a click beside it takes them");
        await Press(Key.Escape); await Seconds(0.8);
        Check(Movie == null, "Escape closes the window");
        Call("ToggleWorldMap"); await Seconds(0.8);
        Check(Movie != null, "and it opens again");
        await CloseWindow();
    }

    const int Opens = 12;

    async Task CheckCost()
    {
        double Ms(long from) => Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        double byWindow = 0, byMovie = 0;
        foreach (bool original in new[] { false, true, false, true })
        {
            Settings.OriginalInventory = original;
            var opens = new List<double>();
            long bytes = 0;
            await Away();
            double closed = await DrawCalls(), open;
            for (int i = 0; i < Opens; i++)
            {
                long a = GC.GetAllocatedBytesForCurrentThread(), t = Stopwatch.GetTimestamp();
                Call("ToggleWorldMap");
                opens.Add(Ms(t));
                bytes = GC.GetAllocatedBytesForCurrentThread() - a;
                await Drawn();
                if (i < Opens - 1) await CloseWindow();
            }
            var later = opens.Skip(3).Order().ToList();
            GD.Print($"world map window cost {(original ? "original" : "native")}: open call first {opens[0]:F1} ms, later {later[0]:F1} at least, {later[later.Count / 2]:F1} half of them, {bytes / 1048576.0:F2} MB");
            await Away();
            open = await DrawCalls();
            GD.Print($"world map window cost {(original ? "original" : "native")}: {closed} draw calls closed, {open} open");
            if (original) byMovie = open - closed; else byWindow = open - closed;
            await CloseWindow();
        }
        Check(byWindow <= byMovie, $"the native map takes {byWindow} draw calls, the movie {byMovie}");
        Settings.OriginalInventory = false;
    }

    /// <summary>The draw calls of an idle frame, the least of some.</summary>
    async Task<double> DrawCalls()
    {
        double least = double.MaxValue;
        for (int i = 0; i < 10; i++) { await Frames(2); least = Math.Min(least, Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)); }
        return least;
    }
}
