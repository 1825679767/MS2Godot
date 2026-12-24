using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class BuffBarGuardTests
{
    /// <summary>What a canvas has drawn of a strip: it copies the values the marks name, as the canvas draws them.</summary>
    sealed class Drawn
    {
        sealed class Copy
        {
            public int X, Y, Order, Frame, Ring;
            public double Alpha;
            public bool Visible;
            public BuffBorder Border;
            public string Picture, Text, Count;
        }

        readonly List<Copy>[] rows = { new(), new() };
        readonly (double X, double Y)[] at = new (double, double)[2];

        public void Fill(BuffStrip strip)
        {
            if (!strip.Dirty) return;
            Fill(strip.Buffs, 0);
            Fill(strip.Debuffs, 1);
            strip.Drawn();
        }

        void Fill(BuffIconRow row, int r)
        {
            if (row.TakeMoved()) at[r] = (row.X, row.Y);
            for (int i = 0; i < row.Count; i++)
            {
                var mark = row.Take(i);
                if (i == rows[r].Count) rows[r].Add(new Copy());
                var (c, n) = (rows[r][i], row[i]);
                if (n == null) { if (mark != 0) c.Visible = false; continue; }
                if ((mark & BuffIconMark.Place) != 0) (c.X, c.Y, c.Order, c.Alpha, c.Visible) = (n.X, n.Y, n.Order, n.Alpha, n.Visible);
                if ((mark & BuffIconMark.Appear) != 0) c.Frame = Math.Min(n.Frame, BuffIcon.RingFirst);
                if ((mark & BuffIconMark.Ring) != 0) (c.Ring, c.Border) = (n.Frame < BuffIcon.RingFirst ? 0 : n.Frame, n.Border);
                if ((mark & BuffIconMark.Picture) != 0) c.Picture = n.Picture;
                if ((mark & BuffIconMark.Texts) != 0) (c.Text, c.Count) = (n.Text, n.Count);
            }
        }

        public void Same(BuffStrip strip, string when)
        {
            Same(strip.Buffs, 0, when + ", buffs");
            Same(strip.Debuffs, 1, when + ", debuffs");
        }

        void Same(BuffIconRow row, int r, string when)
        {
            Assert.That(at[r], Is.EqualTo((row.X, row.Y)), when);
            for (int i = 0; i < row.Count; i++)
            {
                var (c, n) = (rows[r][i], row[i]);
                Assert.That(c.Visible, Is.EqualTo(n is { Visible: true }), $"{when}, slot {i} shown");
                if (!c.Visible) continue;
                Assert.That((c.X, c.Y, c.Order, c.Alpha, c.Frame, c.Ring, c.Border, c.Picture, c.Text, c.Count), Is.EqualTo((n.X, n.Y, n.Order, n.Alpha,
                    Math.Min(n.Frame, BuffIcon.RingFirst), n.Frame < BuffIcon.RingFirst ? 0 : n.Frame, n.Border, n.Picture, n.Text, n.Count)), $"{when}, slot {i}");
            }
        }
    }

    [Test]
    [GameData]
    public void AHiddenIconAsksForNothingUntilItShows()
    {
        var b = new Bar();
        b.C.NativeBuffs = true;
        var strip = b.C.BuffStrip;
        var icon = strip.Add(false, () => null);
        icon.Visible = false;
        strip.Settle();
        var drawn = new Drawn();
        drawn.Fill(strip);
        int woke = 0;
        strip.Changed = () => woke++;
        for (int f = 2; f < 60; f++)
        {
            (icon.Frame, icon.Text, icon.Count, icon.Border, icon.Alpha) = (f, f.ToString(), "2", BuffBorder.Red, f / 100.0);
            icon.MoveTo(f, 0);
            drawn.Fill(strip);
        }
        Assert.That((strip.Dirty, woke), Is.EqualTo((false, 0)), "hidden");
        icon.Visible = true;
        Assert.That((strip.Dirty, woke), Is.EqualTo((true, 1)), "shown");
        drawn.Fill(strip);
        drawn.Same(strip, "shown");
    }

    // buffs come, change, end and go at random, with short and long frames; every icon has the movie's values after each frame, and
    // what the marks had drawn is what the icons hold
    [Test]
    [GameData]
    public void TheTwoBarsAgreeThroughARandomRun([Values(1, 2, 3, 4, 5, 6)] int seed)
    {
        var p = new Pair();
        var r = new Random(seed);
        var levels = Levels().Where(l => l.ShowIcon(true)).ToList();
        var some = Enumerable.Range(0, 30).Select(_ => levels[r.Next(levels.Count)]).Append(Ring()).Append(NoRing()).Append(Ring(debuff: true)).ToList();
        var there = new Dictionary<int, AdditionalLevelData>();
        var drawn = new Drawn();
        var of = p.Strip;
        bool switched = false;
        for (int i = 0; i < 500; i++)
        {
            for (int n = r.Next(3); n > 0; n--)
            {
                int key = r.Next(1, 40), what = r.Next(6);
                uint now = p.Movie.Server, end = r.Next(4) == 0 ? now : now + (uint)r.Next(1, 20000);
                var level = some[r.Next(some.Count)];
                int count = r.Next(1, 4), caster = r.Next(1, 3);
                byte on = (byte)(r.Next(5) == 0 ? 0 : 1);
                if (there.TryGetValue(key, out var old))
                {
                    if (what < 3) p.Do(b => b.Modify(key, old, now, end, count, on));
                    else
                    {
                        p.Do(b => b.Remove(key));
                        there.Remove(key);
                        if (what == 3) { p.Do(b => b.Add(key, level, now, end, count, on, caster)); there[key] = level; }
                    }
                }
                else { p.Do(b => b.Add(key, level, now, end, count, on, caster)); there[key] = level; }
            }
            switch (r.Next(60))
            {
                case 0: { bool on = r.Next(2) == 0; p.Do(b => b.C.SetGamePadMode(on)); break; }
                case 1: { bool on = r.Next(2) == 0; p.Do(b => b.C.SetExpiringPulse(on)); break; }
                case 2: p.Do(b => b.List.ClearAll()); there.Clear(); break;
                case 3 when seed > 3: p.Native.C.NativeBuffs = false; p.Do(b => b.Run(1)); p.Native.C.NativeBuffs = true; switched = true; break;
            }
            uint ms = r.Next(20) switch { 0 => 900, 1 => 6000, _ => (uint)r.Next(8, 60) };
            p.Do(b => { b.Server += ms; b.Run(1, ms); });
            if (p.Strip != of) (of, drawn) = (p.Strip, new Drawn());
            drawn.Fill(of);
            drawn.Same(of, $"seed {seed}, frame {i}, drawn");
            p.Same($"seed {seed}, frame {i}", appear: 2, shown: switched);
        }
        Assert.That(p.Native.Rt0.Errors, Is.Empty);
    }

    // the tooltip under a mouse that stands still, when the display goes and comes
    [Test]
    [GameData]
    public void TheTooltipOfAStillMouseGoesWithTheDisplay()
    {
        var p = new Pair();
        p.Do(b => { b.Add(1, Ring(), 1000, 100000); b.Run(30); });
        p.Mouse(-375, 8);
        foreach (var show in new[] { false, true, false })
        {
            p.Do(b => { ((AsDisplayObject)b.H.Child("m_effectManager")).Parent.visible = show; b.Run(2); });
            Assert.That(p.NativeTips.Select(t => t.Call), Is.EqualTo(p.MovieTips.Select(t => t.Call)), "shown: " + show);
        }
    }

    [Test]
    [GameData]
    public void TheTooltipStaysTheMoviesWhileTheBuffRunsAndIsRenewed()
    {
        var p = new Pair();
        p.Do(b => { b.Add(1, Ring(), 1000, 100000); b.Run(30); });
        p.Mouse(-375, 8);
        p.Do(b => { for (int i = 0; i < 100; i++) { b.Server += 200; b.Run(1, 200); } });
        Assert.That(p.NativeTips, Is.EqualTo(p.MovieTips), "the time runs");
        p.Do(b => { b.Modify(1, Ring(), b.Server, b.Server + 100000, 3, 1); b.Run(5); });
        Assert.That(p.NativeTips, Is.EqualTo(p.MovieTips), "renewed");
    }
}
