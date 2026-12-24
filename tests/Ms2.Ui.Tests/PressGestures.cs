using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Tests;

/// <summary>What a window asks to hear for the ways to press a part other than a plain click: two clicks in a row, a finger (which
/// comes without a move before it), a press that is dragged off the part or onto it, and the keys that a focused button could take.
/// The movie's window and the engine's are asked the same.</summary>
static class PressGestures
{
    /// <summary>One window under test: a new one for each gesture, as a gesture may leave it closed or on another tab.</summary>
    internal sealed record Side(Player P, AsDisplayObject E, Action Step, UiHost H, Action<int> Wait);

    internal static readonly (string Name, Action<Side, Action<double, double>, Action, double, double, double, double> Do)[] All =
    {
        ("double click", (s, to, take, x, y, _, _) =>
        {
            to(x, y); take();
            for (int i = 0; i < 2; i++) { s.P.MouseButton(true); take(); s.P.MouseButton(false); take(); }
        }),
        ("double click in one step", (s, to, take, x, y, _, _) =>
        {
            to(x, y);
            for (int i = 0; i < 2; i++) { s.P.MouseButton(true); s.P.MouseButton(false); }
            take();
        }),
        ("finger", (s, to, take, x, y, _, _) => { to(x, y); s.P.MouseButton(true); take(); s.P.MouseButton(false); take(); }),
        ("lost finger", (s, to, take, x, y, _, _) => { to(x, y); s.P.MouseButton(true); take(); s.P.MouseButton(false, covered: true); take(); }),
        ("dragged off", (s, to, take, x, y, ox, oy) => { to(x, y); take(); s.P.MouseButton(true); take(); to(ox, oy); take(); s.P.MouseButton(false); take(); }),
        ("dragged off and back", (s, to, take, x, y, ox, oy) =>
        {
            to(x, y); take(); s.P.MouseButton(true); take(); to(ox, oy); take(); to(x, y); take(); s.P.MouseButton(false); take();
        }),
        ("dragged onto", (s, to, take, x, y, ox, oy) => { to(ox, oy); take(); s.P.MouseButton(true); take(); to(x, y); take(); s.P.MouseButton(false); take(); }),
        ("while it opens", (s, to, take, x, y, _, _) =>
        {
            s.H.Invoke("startOpen"); to(x, y); s.P.MouseButton(true); s.P.MouseButton(false); take();
            to(x, y); s.P.MouseButton(true); s.P.MouseButton(false); take();
        }),
        ("while it closes", (s, to, take, x, y, _, _) =>
        {
            s.H.Invoke("startClose"); to(x, y); s.P.MouseButton(true); s.P.MouseButton(false); take();
        }),
        ("at rest again", (s, to, take, x, y, _, _) =>
        {
            s.H.Invoke("startOpen"); s.Wait(40); to(x, y); take(); s.P.MouseButton(true); take(); s.P.MouseButton(false); take();
        }),
        ("keys", (s, to, take, x, y, _, _) =>
        {
            to(x, y); take(); s.P.MouseButton(true); take(); s.P.MouseButton(false); take();
            foreach (uint key in new uint[] { 9, 13, 32, 0x28, 0x27 }) { s.P.Key(key, key is 13 or 32 ? key : 0, true); s.P.Key(key, 0, false); take(); }
        }),
    };

    /// <summary>A place on each part a window has now, the one nearest to the part's middle.</summary>
    internal static List<(THit Hit, double X, double Y)> Places<THit>(Func<double, double, THit> hitTest, double left, double top, double right, double bottom, double step = 3)
    {
        var at = new Dictionary<THit, List<(double X, double Y)>>();
        for (double y = top + 1; y < bottom; y += step)
            for (double x = left + 1; x < right; x += step)
            {
                var h = hitTest(x, y);
                if (!at.TryGetValue(h, out var places)) at[h] = places = new();
                places.Add((x, y));
            }
        return at.Select(p =>
        {
            double mx = p.Value.Average(q => q.X), my = p.Value.Average(q => q.Y);
            var (x, y) = p.Value.MinBy(q => (q.X - mx) * (q.X - mx) + (q.Y - my) * (q.Y - my));
            return (p.Key, x, y);
        }).ToList();
    }

    /// <summary>One line for each place, with what a click of the left and of the right button asks to hear. The window is opened again
    /// after a click on a place that <paramref name="changes"/> it.</summary>
    internal static List<string> Clicks(Func<Side> open, IEnumerable<(string What, double X, double Y)> places, double offX, double offY, Func<string, bool> changes)
    {
        var got = new List<string>();
        var lines = new List<string>();
        UiSound.Requested = (n, a) => { if (n != "button_over") got.Add(n + (a.Length > 0 ? "|" + a : "")); };   // parallel-ok: every test that runs this is [NonParallelizable]
        try
        {
            Side s = null;
            foreach (var (what, x, y) in places)
                foreach (int button in new[] { 0, Player.RightButton })
                {
                    s ??= open();
                    void To(double px, double py) { var (a, b) = s.E.LocalToGlobal(px, py); s.P.MouseMove(a, b); s.Step(); }
                    string Take() { s.Step(); string t = string.Join(",", got); got.Clear(); return t; }
                    To(offX, offY); Take();
                    To(x, y);
                    string over = Take();
                    if (button == 0) s.P.MouseButton(true); else s.P.MouseButton(true, button);
                    string down = Take();
                    if (button == 0) s.P.MouseButton(false); else s.P.MouseButton(false, button);
                    lines.Add($"{what}{(button == 0 ? "" : " with the right button")}: over [{over}] down [{down}] up [{Take()}]");
                    if (changes(what)) s = null;
                }
            return lines;
        }
        finally { UiSound.Requested = null; }   // parallel-ok: every test that runs this is [NonParallelizable]
    }

    /// <summary>Both windows ask for the same at a click on each place; <paramref name="twice"/> as in <see cref="Compare"/>.</summary>
    internal static List<string> CompareClicks(Func<bool, Side> open, IReadOnlyList<(string What, double X, double Y)> places, double offX, double offY, Func<string, bool> changes, string twice = null)
    {
        var movie = Clicks(() => open(false), places, offX, offY, changes);
        var own = Clicks(() => open(true), places, offX, offY, changes);
        foreach (var (m, n) in movie.Zip(own)) NUnit.Framework.TestContext.Out.WriteLine(m == n ? m : $"MOVIE {m} OWN {n}");
        NUnit.Framework.Assert.That(own, NUnit.Framework.Is.EqualTo(movie.Select(m => Halved(m, twice)).ToList()));
        return own;
    }

    /// <summary>A press on each place of a grid is heard in both windows or in none, but for the places that <paramref name="skip"/>
    /// names (the edges of the parts). Each object of the movie is pressed once and its answer stands for every
    /// place where it takes the mouse, so the grid may be a fine one. <paramref name="ours"/>: the own part and the movie's object of a
    /// difference that is wanted.</summary>
    internal static void ComparePresses(Func<Side> open, INativeWindow window, IEnumerable<(double X, double Y)> grid, Func<double, double, string> part,
        Func<double, double, bool> skip, Func<string, string, bool> ours = null)
    {
        var s = open();
        // whom the movie at rest gives the mouse, place by place: a press can move what is there
        var at = grid.Where(q => !skip(q.X, q.Y)).Select(q => (q.X, q.Y, On: Under(s, q.X, q.Y))).ToList();
        var asks = new Dictionary<AsDisplayObject, (int Clicks, string Name)>();
        // pressed well inside: at an edge the hover picture alone can put another object under the mouse
        static (long, long) Key(double x, double y) => ((long)Math.Round(x * 4), (long)Math.Round(y * 4));
        var on = at.ToDictionary(q => Key(q.X, q.Y), q => q.On);
        double step = at.Select(q => q.X).Distinct().Order().Take(2).ToArray() is [var a, var b] ? b - a : 1;
        bool Inside((double X, double Y, AsDisplayObject On) q) => new[] { (q.X - step, q.Y), (q.X + step, q.Y), (q.X, q.Y - step), (q.X, q.Y + step) }.All(p => on.GetValueOrDefault(Key(p.Item1, p.Item2)) == q.On);
        int n = 0;
        UiSound.Requested = (name, _) => { if (name != "button_over") n++; };   // parallel-ok: every test that runs this is [NonParallelizable]
        try
        {
            foreach (var o in at.Where(q => q.On != null).GroupBy(q => q.On))
            {
                var inside = o.Where(Inside).DefaultIfEmpty(o.ElementAt(o.Count() / 2)).ToList();
                var (x, y, _) = inside[inside.Count / 2];
                string name = Named(s, o.Key);
                var fresh = Under(s, x, y) == o.Key ? s : open();       // the presses before it can have moved or covered it
                var (gx, gy) = fresh.E.LocalToGlobal(x, y);
                fresh.P.MouseMove(gx, gy); fresh.Wait(1); n = 0;
                int before = fresh.H.Calls.Count;
                fresh.P.MouseButton(true); fresh.Wait(1);
                asks[o.Key] = (n, name);
                fresh.P.MouseButton(false); fresh.Wait(1);
                NUnit.Framework.TestContext.Out.WriteLine($"{name}: x {o.Min(q => q.X)}..{o.Max(q => q.X)} y {o.Min(q => q.Y)}..{o.Max(q => q.Y)}, {n} clicks {string.Join(" ", fresh.H.Calls.Skip(before))}");
            }
        }
        finally { UiSound.Requested = null; }   // parallel-ok: every test that runs this is [NonParallelizable]
        var lines = at.Select(q => (q.X, q.Y, Own: window.PressSound(q.X, q.Y) != null, Part: part(q.X, q.Y), Movie: q.On == null ? (0, "nothing") : asks[q.On]))
            .Where(q => q.Own != q.Movie.Item1 > 0 && ours?.Invoke(q.Part, q.Movie.Item2) != true)
            .GroupBy(q => $"{q.Part} {(q.Own ? "is heard" : "is silent")} on the movie's {q.Movie.Item2}, which asks {q.Movie.Item1} times")
            .Select(w => $"{w.Key}: {w.Count()} places x {w.Min(q => q.X)}..{w.Max(q => q.X)} y {w.Min(q => q.Y)}..{w.Max(q => q.Y)}").ToList();
        NUnit.Framework.Assert.That(at.Count(q => q.On != null && asks[q.On].Clicks > 0), NUnit.Framework.Is.GreaterThan(100));
        NUnit.Framework.Assert.That(lines, NUnit.Framework.Is.Empty, string.Join("\n", lines));
    }

    static AsDisplayObject Under(Side s, double x, double y)
    {
        var (gx, gy) = s.E.LocalToGlobal(x, y);
        return s.P.MouseTarget(gx, gy);
    }

    /// <summary>Whether another part begins within some pixels of a place: who has the last pixels of an edge is not compared.</summary>
    internal static bool AtAnEdge<THit>(Func<double, double, THit> hitTest, double x, double y, double within = 2)
    {
        var h = hitTest(x, y);
        for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
            if (!EqualityComparer<THit>.Default.Equals(hitTest(x + i * within, y + j * within), h)) return true;
        return false;
    }

    /// <summary>An object of the movie by the names on its way up and its box in the window.</summary>
    static string Named(Side s, AsDisplayObject o)
    {
        if (o == null) return "nothing";
        var b = o.GetBounds(s.E);
        var names = new List<string>();
        for (var up = o; up != null && up != s.E && names.Count < 5; up = up.parent as AsDisplayObject) names.Add(up.name);
        names.Reverse();
        return $"{string.Join(".", names)} {b.X:0.#},{b.Y:0.#} {b.W:0.#}x{b.H:0.#}";
    }

    /// <summary>The places of a grid.</summary>
    internal static IEnumerable<(double X, double Y)> Grid(double left, double top, double right, double bottom, double step)
    {
        for (double y = top; y < bottom; y += step) for (double x = left; x < right; x += step) yield return (x, y);
    }

    /// <summary>One line for each part and gesture, with the sounds of each step of it.</summary>
    internal static List<string> Run(Func<Side> open, IEnumerable<(string What, double X, double Y)> parts, double offX, double offY)
    {
        var got = new List<string>();
        var lines = new List<string>();
        UiSound.Requested = (n, a) => { if (n != "button_over") got.Add(n + (a.Length > 0 ? "|" + a : "")); };   // parallel-ok: every fixture that runs this is [NonParallelizable]
        try
        {
            foreach (var (what, x, y) in parts)
                foreach (var (name, act) in All)
                {
                    var s = open();
                    var steps = new List<string>();
                    void To(double px, double py) { var (a, b) = s.E.LocalToGlobal(px, py); s.P.MouseMove(a, b); }
                    void Take() { s.Step(); steps.Add(string.Join(",", got)); got.Clear(); }
                    To(offX, offY); Take();
                    steps.Clear();
                    act(s, To, Take, x, y, offX, offY);
                    lines.Add($"{what} {name}: [{string.Join("][", steps)}]");
                }
            return lines;
        }
        finally { UiSound.Requested = null; }   // parallel-ok: every fixture that runs this is [NonParallelizable]
    }

    /// <summary>Both windows ask for the same at every step. The engine's window takes no press while it closes
    /// (a tenth of a second), so nothing happens and nothing is heard there, where the movie's still takes one.
    /// <paramref name="repeats"/>: the part whose movie asks again and again in the step of one press (a learned skill), and the
    /// engine's window once; <paramref name="times"/>: how often. <paramref name="twice"/>: the part that lies on another one, where the
    /// movie's two buttons both ask at one press, and the engine's window once. <paramref name="leaves"/>: the part whose press closes
    /// a window that has no closing sound.</summary>
    internal static void Compare(Func<bool, Side> open, IReadOnlyList<(string What, double X, double Y)> parts, double offX, double offY, string repeats = null,
        int times = AsEventDispatcher.MaxNestedFires, string twice = null, string leaves = null)
    {
        var movie = Run(() => open(false), parts, offX, offY);
        var own = Run(() => open(true), parts, offX, offY);
        foreach (var (m, n) in movie.Zip(own)) NUnit.Framework.TestContext.Out.WriteLine(m == n ? m : $"MOVIE {m} OWN {n}");
        for (int i = 0; i < movie.Count; i++)
        {
            movie[i] = Closing(repeats != null && movie[i].StartsWith(repeats + " ") ? Once(movie[i], times) : Halved(movie[i], twice));
            if (leaves != null && movie[i].StartsWith(leaves + " ")) movie[i] = After(movie[i], UiSound.ButtonClick);
        }
        NUnit.Framework.Assert.That(own, NUnit.Framework.Is.EqualTo(movie));
        NUnit.Framework.Assert.That(own.Count(l => l.Contains(UiSound.ButtonClick)), NUnit.Framework.Is.GreaterThan(parts.Count));
    }

    /// <summary>A line of the part <paramref name="twice"/> with one click for each two.</summary>
    static string Halved(string line, string twice) => twice != null && line.StartsWith(twice + " ")
        ? line.Replace($"{UiSound.ButtonClick},{UiSound.ButtonClick}", UiSound.ButtonClick) : line;

    /// <summary>The movie's line without the presses its window takes while it closes.</summary>
    static string Closing(string line)
    {
        if (line.Contains(" while it closes:")) return System.Text.RegularExpressions.Regex.Replace(line, @"\[[^\]]*\]", "[]");
        return After(line, "dialog_close");
    }

    /// <summary>The line without what follows the first <paramref name="sound"/>.</summary>
    static string After(string line, string sound)
    {
        int at = line.IndexOf(sound, StringComparison.Ordinal) + sound.Length;
        return at < sound.Length ? line : line[..at] + System.Text.RegularExpressions.Regex.Replace(line[at..], @"[^\[\]]", "");
    }

    /// <summary>A line of a part whose press comes back to it until the runtime ends that, with one request for each press.</summary>
    internal static string Once(string line, int times = AsEventDispatcher.MaxNestedFires) => System.Text.RegularExpressions.Regex.Replace(line,
        $@"([^\],\[]+)(,\1){{{times - 1}}}(?=[,\]])", "$1");
}
