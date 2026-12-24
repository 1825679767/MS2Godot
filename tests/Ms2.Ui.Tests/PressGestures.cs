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
    /// engine's window once; <paramref name="times"/>: how often. <paramref name="leaves"/>: the part whose press closes a window
    /// that has no closing sound.</summary>
    internal static void Compare(Func<bool, Side> open, IReadOnlyList<(string What, double X, double Y)> parts, double offX, double offY, string repeats = null,
        int times = AsEventDispatcher.MaxNestedFires, string leaves = null)
    {
        var movie = Run(() => open(false), parts, offX, offY);
        var own = Run(() => open(true), parts, offX, offY);
        foreach (var (m, n) in movie.Zip(own)) NUnit.Framework.TestContext.Out.WriteLine(m == n ? m : $"MOVIE {m} OWN {n}");
        for (int i = 0; i < movie.Count; i++)
        {
            movie[i] = Closing(repeats != null && movie[i].StartsWith(repeats + " ") ? Once(movie[i], times) : movie[i]);
            if (leaves != null && movie[i].StartsWith(leaves + " ")) movie[i] = After(movie[i], UiSound.ButtonClick);
        }
        NUnit.Framework.Assert.That(own, NUnit.Framework.Is.EqualTo(movie));
        NUnit.Framework.Assert.That(own.Count(l => l.Contains(UiSound.ButtonClick)), NUnit.Framework.Is.GreaterThan(parts.Count));
    }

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
