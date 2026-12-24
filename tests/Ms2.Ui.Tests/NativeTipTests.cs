using NUnit.Framework;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Tests;

/// <summary>The tooltips of the drawn party frames and the drawn quest tracker: what they say and the box they stand beside.</summary>
public partial class HudTests
{
    sealed class HeardTooltips : ITooltipMovie
    {
        readonly List<string> heard = new();

        public void Call(string method, object[] args)
        {
            if (method == "createTooltip") heard.Add(Say(args[1]) + " at " + Say(args[2]));
        }

        public string Told() { string s = string.Join(" | ", heard); heard.Clear(); return s; }

        static string Say(object o) => o switch
        {
            null => "null",
            string s => s,
            System.Collections.IDictionary d => "{" + string.Join(" ", d.Keys.Cast<object>().Select(k => k + "=" + Say(d[k])).OrderBy(s => s, StringComparer.Ordinal)) + "}",
            System.Collections.IEnumerable e => "[" + string.Join(",", e.Cast<object>().Select(Say)) + "]",
            IConvertible c when o is not bool => Math.Round(Convert.ToDouble(c), 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => o.ToString(),
        };
    }

    /// <summary>What the mouse is told at each place, in the movie and in the drawn part.</summary>
    static void SameTips(Func<bool, HeardTooltips, IEnumerable<string>> run)
    {
        try
        {
            var (movie, native) = (new HeardTooltips(), new HeardTooltips());
            UiHost.Tooltips = movie;   // parallel-ok: every caller is NonParallelizable
            var a = run(false, movie).ToArray();
            UiHost.Tooltips = native;   // parallel-ok: every caller is NonParallelizable
            var b = run(true, native).ToArray();
            Assert.That(a.Any(s => s.Contains(" at ")), Is.True, "no tooltip at all");
            Assert.That(b, Is.EqualTo(a), string.Join("\n", a.Zip(b).Where(p => p.First != p.Second).Select(p => $"  movie  {p.First}\n  native {p.Second}")));
        }
        finally { UiHost.Tooltips = null; }   // parallel-ok: every caller is NonParallelizable
    }

    [Test, GameData, NonParallelizable]
    public void NativeTracker_HasTheMoviesTooltips() => SameTips((native, tips) =>
    {
        var t = new TrackerRig(native);
        t.Build(t.Mission(2), false, t.Quest(1, 1, navi: true, goals: 2), t.Quest(2, 2, go: "gotoNpc"), t.Quest(3, 3), t.Quest(4, 4), t.Quest(5, 5), t.Quest(6, 6));
        t.Frames(60);
        var said = new List<string>();
        void Over(double to)
        {
            for (double y = 5; y < to; y += 9)
                foreach (double x in new[] { 15.0, 45, 62, 90, 145, 200, 243, 276 })
                {
                    t.To(900, 900);
                    tips.Told();
                    t.To(x, y);
                    said.Add($"{x},{y}: {tips.Told()}");
                }
        }
        Over(620);
        t.Click(276, 113);      // the last page
        t.Frames(60);
        Over(150);
        return said;
    });

    [Test, GameData, NonParallelizable]
    public void NativeParty_HasTheMoviesTooltips() => SameTips((native, tips) =>
    {
        var p = new PartyRig(native, 4);
        p.Set(3, ("observeMode", 1));
        p.Frames(5);
        var said = new List<string>();
        for (double y = -20; y < 260; y += 8)
            foreach (double x in new[] { 15.0, 60, 120, 200, 243, 262, 276 })
            {
                p.To(700, 700);
                tips.Told();
                p.To(x, y);
                said.Add($"{x},{y}: {tips.Told()}");
            }
        p.To(200, 52);
        tips.Told();
        foreach (double x in new[] { 262.0, 200 })
        {
            p.To(x, 52);
            said.Add($"on to {x}: {tips.Told()}");
        }
        return said;
    });
}
