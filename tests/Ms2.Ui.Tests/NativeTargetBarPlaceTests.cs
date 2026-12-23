using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>What stands under the target bar is placed below its root: the engine's bar says the same room as the movie's, with
    /// no target and with each of its forms.</summary>
    [Test, GameData]
    public void TheLinesUnderTheTargetBarStandWhereTheyDoUnderTheMovies()
    {
        var places = new List<string>[] { new(), new() };
        foreach (bool native in new[] { false, true })
        {
            uint now = 1000;
            var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => now };
            var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
            void Note(int form)
            {
                var lines = new SystemTextController { UpperHpBar = c };
                var on = Load(lines, h.Model);
                places[native ? 1 : 0].Add($"{form}: lines {on.Get(on.Entity, "y")}, below {c.Bottom}, boss bar {c.BossBarBottom:0}");
            }
            Note(0);
            foreach (int form in new[] { 1, 3, 4, StagedBoss })
            {
                TrackedNpc(c, 30, form == StagedBoss ? 4 : form, boss: form != 1, tag5: form == StagedBoss);
                c.Damaged(30, TrailRig.Self, TrailRig.Self);
                for (int i = 0; i < 40; i++) { now += 17; c.Process(); h.Player.Tick(); }
                Note(form);
            }
        }
        Assert.That(places[1], Is.EqualTo(places[0]));
    }

    /// <summary>One frame's numbers of a bar: alpha, size, front, trail, light; all 0 for a bar that is not there.</summary>
    static double[] Numbers(string shows)
    {
        if (shows == null) return new double[5];
        var w = shows.Split(' ');
        return new[] { 6, 4, 8, 9, 10 }.Select(i => double.Parse(w[i], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    }

    /// <summary>Whatever the frame rate and however uneven the frames, the bar's sizes, fades and fill are at every time where the
    /// movie's are within one of its own frames (and the time of frames the movie left out).</summary>
    [Test, GameData]
    public void TheNativeBarKeepsTheMoviesTimeAtEveryFrameRate(
        [Values("gain", "loss", "new", "kill", "leave", "zero", "two hits")] string what, [Values(30, 60, 144, 0, -1)] int fps)
    {
        // 0: uneven frames; -1: a hit after and before a very long one
        double[] uneven = { 16, 9, 34, 7, 7, 51, 17, 12, 25, 16, 41, 6 };
        double Ms(int i) => fps > 0 ? 1000.0 / fps : fps == 0 ? uneven[i % uneven.Length] : i is 0 or 4 ? 140 : 1000.0 / 60;
        var rigs = new[] { new BarRig(false), new BarRig(true) };
        var who = rigs.ToDictionary(r => r, r => { var a = TrackedNpc(r.C, 10, 4); a.Hp = what == "gain" ? 200 : 900; return a; });
        // the movie's very first move starts at its hit, every later one at the frame before the hit: begin with some
        foreach (long hp in new[] { 700L, 600, what == "gain" ? 200 : 900 })
            for (int i = 0; i < (what == "new" ? 240 : 40); i++)
                Together(rigs, 1000.0 / 60, i > 0 ? null : r =>
                {
                    (who[r].PrevHp, who[r].Hp) = (who[r].Hp, hp);
                    r.C.Damaged(10, TrailRig.Self, TrailRig.Self);
                });
        var (want, got) = (new List<(double At, double[] N)>(), new List<(double At, double[] N)>());
        double at = 0;
        int second = fps < 0 ? 12 : 6;
        for (int i = 0; at < 4200; i++)
        {
            double ms = Ms(i);
            if (i > 0) at += ms;
            Together(rigs, ms, r =>
            {
                var a = who[r];
                if (i == 0 && what == "leave") { r.C.Untrack(a.ObjectId); return; }
                if (i != 0 && !(what == "two hits" && i == second)) return;
                a.PrevHp = a.Hp;
                a.Hp = what is "kill" or "zero" ? 0 : i == 0 ? 500 : 100;
                a.Dead = what == "kill";
                if (what != "zero") r.C.Damaged(10, TrailRig.Self, TrailRig.Self);
            });
            want.Add((at, Numbers(rigs[0].Shows(1, ((AsContainer)rigs[0].H.Entity).Children[^1]))));
            got.Add((at, Numbers(rigs[1].Shows(1, null))));
        }
        string[] names = { "alpha", "size", "front", "trail", "light" };
        // the movie counts its frames for its size, its waits and its fades, also those that had passed when a hit came
        const double frame = 1000.0 / 60;
        double counted = fps < 0 ? 230 : frame + 2 + Enumerable.Range(0, 12).Max(Ms), hit = 0;
        if (fps == 0 && what is "kill" or "zero") counted += 40;   // its fill ends late, and what follows waits for that
        for (int i = 0; i < got.Count; i++)
        {
            if (what == "two hits" && i == second) hit = got[i].At;
            double t = got[i].At;
            bool ends = t - hit > 150;
            for (int k = 0; k < 5; k++)
            {
                // a bar on its way out: how big and how full it is no longer matters
                if (k > 0 && (got[i].N[0] < .07 || want[i].N[0] < .07)) continue;
                // the movie holds its fill short of the end for a frame or two and then sets it, longer after a long frame
                double v = got[i].N[k], before = k >= 2 ? frame + 2 : counted, after = k >= 2 ? frame + 2 + (ends ? 150 : 0) : counted;
                var near = want.Where((w, j) => w.At >= t - before && w.At <= t + after || Math.Abs(i - j) <= 1).Where(w => k == 0 || w.N[0] > 0).Select(w => w.N[k]).ToList();
                double off = k is 2 or 3 ? .2 : .021;
                if (v < near.Min() - off || v > near.Max() + off) Assert.Fail($"{names[k]} {v} at {t:0} ms, the movie's {near.Min()} to {near.Max()}");
            }
            // when the movie draws every frame, the fill is the same in the same frame
            if (fps is 30 or 60 && t - hit < 225)
                Assert.That((got[i].N[2], got[i].N[3], got[i].N[4]), Is.EqualTo((want[i].N[2], want[i].N[3], want[i].N[4])).Within(.11), $"frame {i}");
        }
        Assert.That(rigs[1].H.RT.Errors, Is.Empty);
    }

    /// <summary>A target's effect that ends while the bar of its form shows another target is not there when it comes back.</summary>
    [Test, GameData]
    public void AnEffectThatEndedMeanwhileDoesNotComeBackWithItsTarget([Values] bool native, [Values(7, 8)] int ends)
    {
        var (c, h, _, list) = BossWithTwoEffects(native);
        TrackedNpc(c, 31, 4, boss: true);
        c.Damaged(31, TrailRig.Self, TrailRig.Self);
        c.Process();
        list.Apply(StripRemove(30, ends));
        c.Process();
        c.Damaged(30, TrailRig.Self, TrailRig.Self);
        c.Process();
        Assert.That(c.BuffKeysOf(30), Is.EqualTo(new[] { 15 - ends }));
        if (native) Assert.That(Icons(c.Bars.Single()), Is.EqualTo(1));
        list.Apply(StripRemove(30, 15 - ends));
        c.Process();
        if (native) Assert.That(Icons(c.Bars.Single()), Is.Zero);
        Assert.That(h.RT.Errors, Is.Empty);
    }
    /// <summary>More effects than the bar has places for: the number of the hidden ones stands where the movie's stands and looks the same.</summary>
    [Test, GameData]
    public void TheNumberOfHiddenEffectsLooksLikeTheMovies()
    {
        var says = new List<string>();
        string font = null;
        foreach (bool native in new[] { false, true })
        {
            uint now = 1000;
            var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => now, IconFont = font };
            var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
            TrackedNpc(c, 30, 4, boss: true);
            var list = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = TrailRig.Self };
            c.Damaged(30, TrailRig.Self, TrailRig.Self);
            for (int i = 0; i < 24; i++) list.Apply(StripAdd(30, 100 + i, StripPlain));
            for (int i = 0; i < 30; i++) { now += 17; c.Process(); h.Player.Tick(); }
            var m = c.StripOf(30);
            var badge = m.BuffOverflowBadge ?? m.DebuffOverflowBadge;
            Assert.That(badge, Is.Not.Null);
            var (x, y) = badge.LocalToGlobal(0, 0);
            says.Add($"{badge.Text} {m.BuffOverflow + m.DebuffOverflow} at {x} {y} seen {badge.visible} font {badge.Format.font} {badge.Format.size} {badge.Format.color} {badge.Format.align} " +
                $"{badge.antiAliasType} box {badge.Box}");
            font ??= badge.Format.font as string;
            Assert.That(h.RT.Errors, Is.Empty);
        }
        Assert.That(font, Is.Not.Null.And.Not.Empty);
        Assert.That(says[1], Is.EqualTo(says[0]));
    }

    /// <summary>The tooltip of an effect over the bar goes with the bar: when its time is over, when a target of another form takes the
    /// place, when its target leaves; the mouse stands still meanwhile.</summary>
    [Test, GameData]
    public void AnEffectsTooltipGoesWithItsBar([Values] bool native, [Values("time", "other form", "leaves", "same form")] string how)
    {
        uint now = 1000;
        var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => now };
        var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
        h.Player.Clock = () => now;
        var calls = new List<string>();
        var next = h.Player.External;
        h.Player.External = (ev, a) =>
        {
            if (Rt.ToString(ev) == "Tooltip") calls.Add(Rt.ToString(a[0]));
            return next?.Invoke(ev, a) ?? Rt.Undef;
        };
        void Run(int frames) { for (int i = 0; i < frames; i++) { now += 17; c.Process(); h.Player.Tick(); h.Player.MouseRetest(false); } }
        TrackedNpc(c, 30, 4, boss: true);
        TrackedNpc(c, 31, 4, boss: true);
        TrackedNpc(c, 32, 4, boss: true, tag5: true);
        var list = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = TrailRig.Self };
        c.Damaged(30, TrailRig.Self, TrailRig.Self);
        list.Apply(StripAdd(30, 7, StripPlain));
        Run(60);
        var m = c.StripOf(30);
        var row = (AsDisplayObject)(native ? m.Strip.Root : m.ContainerB is AsContainer { Children.Count: > 0 } ? m.ContainerB : m.ContainerA);
        var at = native ? (m.Strip.Buffs.Count > 0 ? m.Strip.Buffs.X : m.Strip.Debuffs.X, m.Strip.Buffs.Count > 0 ? m.Strip.Buffs.Y : m.Strip.Debuffs.Y) : (0.0, 0.0);
        var (x, y) = row.LocalToGlobal(at.Item1 + 18, at.Item2 + 18);
        h.Player.MouseMove(x, y);
        Run(5);
        Assert.That(calls, Is.EqualTo(new[] { "createTooltip" }));
        calls.Clear();
        if (how == "other form") c.Damaged(32, TrailRig.Self, TrailRig.Self);
        if (how == "same form") c.Damaged(31, TrailRig.Self, TrailRig.Self);
        if (how == "leaves") c.Untrack(30);
        Run(how == "time" ? 220 : 40);
        Assert.That(calls, Is.EqualTo(new[] { "destroyTooltip" }));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The dialog of a fallen player stands below the boss's bar and the effects under it. The movie's icons reach a little
    /// further down than they show anything, ours end with their picture.</summary>
    [Test, GameData]
    public void TheBossBarEndsWhereTheMoviesDoes([Values(1, 9, 24)] int effects, [Values(StripPlain, StripCategory9)] uint id)
    {
        var ends = new List<double>[] { new(), new() };
        foreach (bool native in new[] { false, true })
        {
            uint now = 1000;
            var c = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => now };
            var h = native ? BarRig.LoadPart(c) : LoadWithLibraries(c, Model());
            void Run() { for (int i = 0; i < 40; i++) { now += 17; c.Process(); h.Player.Tick(); } }
            void Note() => ends[native ? 1 : 0].Add(c.BossBarBottom);
            foreach (bool stages in new[] { false, true })
            {
                int target = stages ? 32 : 30;
                TrackedNpc(c, target, 4, boss: true, tag5: stages);
                var list = new AdditionalBuffList(StripLevel) { OwnerIsNpc = true, OwnerIsBoss = true, UpperBar = () => c, UpperTargetId = TrailRig.Self };
                c.Damaged(target, TrailRig.Self, TrailRig.Self);
                Run(); Note();
                for (int i = 0; i < effects; i++) list.Apply(StripAdd(target, 100 + i, id));
                Run(); Note();
                for (int i = 0; i < effects; i++) list.Apply(StripRemove(target, 100 + i));
                Run(); Note();
            }
        }
        for (int i = 0; i < ends[0].Count; i++)
        {
            bool under = i == 4;   // the accumulated-damage bar's effects are under it, a boss's buffs over it
            Assert.That(ends[1][i], Is.EqualTo(ends[0][i] - (under ? 9 : 0)).Within(.6), $"{i}: {string.Join(" ", ends[0])} | {string.Join(" ", ends[1])}");
        }
    }
    /// <summary>Every job a player can have (999 is none of them) has its icon on the bar; the engine's bar draws the one of the job's label.</summary>
    [Test, GameData]
    public void EveryJobHasItsIconOnTheTargetBar()
    {
        var c = new UpperHpBarController { LocalTargetId = TrailRig.Self };
        var h = LoadWithLibraries(c, Model());
        var pc = c.Track(50);
        (pc.IsPc, pc.Name, pc.Hp, pc.MaxHp, pc.PrevHp, pc.Level, pc.SubJob) = (true, "Somebody", 500, 1000, 1000, 70, 1);
        c.Damaged(50, TrailRig.Self, TrailRig.Self);
        var icon = h.Get(h.Get(c.ShownClip, "m_gauge"), "m_jobIcon");
        var labels = new HashSet<string>();
        var list = h.Get(icon, "currentLabels");
        for (int i = 0; i < (int)Rt.ToNumber(h.Get(list, "length")); i++) labels.Add(Rt.ToString(h.Get(h.Get(list, i.ToString()), "name")));
        var jobs = Enumerable.Range(1, 1999).Where(j => j != 999 && h.Model.Tables.JobNameOrEmpty(j) != "").ToList();
        Assert.That(jobs, Has.Count.GreaterThan(10));
        Assert.That(jobs.Where(j => !labels.Contains("_" + j)), Is.Empty);
    }
}
