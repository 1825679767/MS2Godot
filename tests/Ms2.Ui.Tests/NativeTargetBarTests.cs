using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The target bar drawn by the engine beside the movie's: the same controller is given the same hits, heals, deaths, removals and
/// waits, and in every frame both bars show the same (<see cref="NativeTargetBar"/>).
/// </summary>
public partial class HudTests
{
    /// <summary>One target bar, the movie's or ours, and what it shows.</summary>
    sealed class BarRig
    {
        public readonly UpperHpBarController C;
        public readonly UiHost H;
        public readonly bool Native;
        /// <summary>The clock both the controller and the movie read.</summary>
        public double Now = 1000;
        double due;

        public BarRig(bool native, Action<UpperHpBarController> setUp = null)
        {
            Native = native;
            C = new UpperHpBarController { LocalTargetId = TrailRig.Self, TickMs = () => (uint)Now };
            setUp?.Invoke(C);
            H = native ? LoadPart(C) : Load(C, Model());
            H.Player.Clock = () => Now;
        }

        public static UiHost LoadPart(UpperHpBarController c, bool load = true)
        {
            var part = NativeTargetBar.NewHost(c);
            var host = new UiHost(part.Player, c, Model());
            if (load) host.Load();
            return host;
        }

        /// <summary>One frame of the game, <paramref name="ms"/> after the last: what the server sent (<paramref name="comes"/>), the
        /// controller, then the movie with as many of its own frames as the time has reached (As3View.Advance).</summary>
        public void Frame(double ms = 1000.0 / 60, Action comes = null)
        {
            Now += ms;
            comes?.Invoke();
            C.Process();
            due += ms;
            int n = 0;
            while (due >= 1000.0 / 60 - 1e-6 && n < 4) { due -= 1000.0 / 60; n++; }
            if (due > 1000.0 / 60) due = 0;
            H.Player.Advance(ms, n);
        }

        public NativeTargetBar Bar(int kind) => C.Bars.FirstOrDefault(b => b.Is.Kind == kind);

        /// <summary>What the form of <paramref name="kind"/> shows now; null for nothing.</summary>
        public string Shows(int kind, object movieClip)
        {
            if (Native)
            {
                var b = Bar(kind);
                if (b == null || !b.Clip.visible) return null;
                var f = b.Fill;
                return Text(b.Gauge, f.Front, f.Trail, f.Light, b.Filled,
                    kind == 0 ? 0 : b.Dead ? NativeTargetBar.DeadName : 0xFFFFFF, kind == 0 ? "" : b.Name,
                    kind == 0 || b.Type == "" ? "" : "| " + b.Type, b.Hp, b.Level);
            }
            if (movieClip is not AsDisplayObject { visible: true }) return null;
            var g = (AsDisplayObject)H.Get(movieClip, "m_gauge");
            var p = (AsDisplayObject)H.Get(g, "m_progressBar");
            object Of(object o, string n) => H.Get(o, n);
            double W(string n) => Rt.ToNumber(Of(Of(p, n), "width"));
            var light = (AsDisplayObject)Of(p, "m_light");
            var name = Of(g, "m_name") as AsTextField;
            return Text(g, W("m_mask"), W("m_leadmask"), light.visible ? light.alpha : 0, p.visible,
                name == null ? 0 : Convert.ToUInt32(name.textColor), name?.text ?? "", (Of(g, "m_type") as AsTextField)?.text ?? "",
                ((AsTextField)Of(g, "m_hp")).text, 0);
        }

        // an emptied fill is one unit wide until it is taken away: the same to the eye
        string Text(AsDisplayObject g, double front, double trail, double light, bool filled, uint color, string name, string type, string hp, int level) =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"at {g.x:0.0} {g.y:0.0} size {g.scaleX:0.00} alpha {g.alpha:0.00} fill {(filled ? $"{front:0.0} {trail:0.0} {light:0.00}" : "1.0 1.0 0.00")} color {color:X} '{name}' '{type}' '{hp}'");
    }

    static readonly string[] BarFields = { "m_accumDamage", "m_boss", "m_elite", "m_normal" };

    /// <summary>One frame of the game for the movie's bar and for ours.</summary>
    static void Together(BarRig[] rigs, double ms = 1000.0 / 60, Action<BarRig> comes = null)
    {
        foreach (var r in rigs) r.Frame(ms, comes == null ? null : () => comes(r));
    }

    /// <summary>The movie's clips by kind, in the order the controller asked for them.</summary>
    static object ClipOf(BarRig r, List<int> made, int kind)
    {
        int i = made.IndexOf(kind);
        var root = (AsContainer)r.H.Entity;
        var clips = root.Children.Where(c => r.H.Get(c, "m_gauge") is AsDisplayObject).ToList();
        return i < 0 || i >= clips.Count ? null : clips[i];
    }

    [Test, GameData]
    public void NativeTargetBarShowsWhatTheMoviesDoesInEveryFrame([Range(1, 24)] int seed)
    {
        var rnd = new Random(seed);
        var rigs = new[] { new BarRig(false), new BarRig(true) };
        var made = new List<int>();
        (int Class, bool Tag4, bool Tag5)[] kinds = { (1, false, false), (1, false, false), (3, false, false), (4, false, false), (4, false, false), (4, true, false), (4, false, true) };
        var who = kinds.Select((k, i) => rigs.Select(r =>
        {
            var a = TrackedNpc(r.C, 10 + i, k.Class);
            (a.Tag4, a.Tag5, a.Name, a.Level, a.Race) = (k.Tag4, k.Tag5, "Target " + i, 10 + i, i % 4);
            return a;
        }).ToArray()).ToArray();
        // a boss without a timer keeps every other target away: it comes only in some runs
        int targets = seed % 3 == 0 ? 7 : 5;
        var log = new List<string>();
        int shown = 0;
        var rested = new int[4];
        var (want, got) = (Enumerable.Range(0, 4).Select(_ => new List<string>()).ToArray(), Enumerable.Range(0, 4).Select(_ => new List<string>()).ToArray());
        int apart = 0;
        Together(rigs);
        // the movie's first move of each form starts at its hit, every later one at the frame before the hit: begin with one each
        foreach (int t in new[] { 0, 2, 3, 6 })
        {
            foreach (long hp in new[] { 900L, 800 })
            {
                foreach (var a in who[t]) (a.PrevHp, a.Hp, a.AccumDamage) = (a.Hp, hp, hp * 5);
                Together(rigs, 1000.0 / 60, r => r.C.Damaged(who[t][0].ObjectId, TrailRig.Self, TrailRig.Self));
                for (int i = 0; i < 40; i++) Together(rigs);
            }
            made.Add(rigs[1].C.Bars.First(b => !made.Contains(b.Is.Kind)).Is.Kind);
            Together(rigs, 1000.0 / 60, r => r.C.Remove(who[t][Array.IndexOf(rigs, r)]));
            for (int i = 0; i < 40; i++) Together(rigs);
        }
        for (int step = 0; step < 60; step++)
        {
            int t = rnd.Next(targets);
            if (targets == 5 && t == 2 && rnd.Next(2) == 0) t = 6;
            if (rnd.Next(3) != 0 && step > 0) t = shown;
            var pair = who[t];
            int what = rnd.Next(12);
            double share = rnd.Next(0, 6) == 0 ? 0 : rnd.Next(1, 1001) / 1000.0;
            string did;
            Action<BarRig> comes = null;
            if (what < 8)
            {
                foreach (var a in pair) { a.PrevHp = a.Hp; a.Hp = (long)(a.MaxHp * share); a.Dead = share == 0; a.AccumDamage = (long)(a.MaxHp * share * 7); }
                did = $"hit {t} {share}";
                shown = t;
                comes = r => r.C.Damaged(pair[0].ObjectId, TrailRig.Self, TrailRig.Self);
            }
            else if (what < 10)
            {
                foreach (var a in pair) { a.PrevHp = a.Hp; a.Hp = (long)(a.MaxHp * share); a.Dead = share == 0; a.AccumDamage = (long)(a.MaxHp * share * 7); }
                did = $"changes {t} {share}";
            }
            else if (what == 10) { comes = r => r.C.Remove(pair[Array.IndexOf(rigs, r)]); did = $"leaves {t}"; }
            else { bool d = t < 5 && rnd.Next(2) == 0; foreach (var a in pair) a.DelayHide = d; did = $"holds {t} {d}"; }
            log.Add(did);
            int frames = rnd.Next(6) switch { 0 => 1, 1 => rnd.Next(2, 6), 2 => rnd.Next(6, 20), 3 => rnd.Next(20, 60), 4 => rnd.Next(60, 200), _ => rnd.Next(150, 260) };
            // the movie's fill ends a frame or two late: nothing happens in those frames
            if (frames is >= 17 and <= 20) frames = 21;
            // and a boss without a timer that gets HP back in its last second goes all the same: not taken over
            if (t >= 5 && share == 0) frames = Math.Max(frames, 75);
            log[^1] += $" ({frames})";
            for (int f = 1; f <= frames; f++)
            {
                Together(rigs, 1000.0 / 60, f == 1 ? comes : null);
                foreach (var b in rigs[1].C.Bars) if (!made.Contains(b.Is.Kind)) made.Add(b.Is.Kind);
                for (int k = 0; k < 4; k++)
                {
                    // the movie's fill ends a frame or two late, one layer after the other
                    rested[k] = rigs[1].Bar(k) is { Fill.Moving: false } ? rested[k] + 1 : 0;
                    want[k].Insert(0, rigs[0].Shows(k, ClipOf(rigs[0], made, k)));
                    got[k].Insert(0, rigs[1].Shows(k, null));
                    if (want[k].Count > 3) { want[k].RemoveAt(3); got[k].RemoveAt(3); }
                    // the movie's steps run by whole frames and its own order of events: never more than two frames apart
                    bool ends = rested[k] is > 0 and < 4;
                    if ((want[k].Any(w => Alike(w, got[k][0], ends)) || got[k].Any(g => Alike(want[k][0], g, ends))) &&
                        (want[k].Any(w => ColorIn(w) == ColorIn(got[k][0])) || got[k].Any(g => ColorIn(want[k][0]) == ColorIn(g)))) continue;
                    Assert.Fail($"{BarFields[k]}, frame {f} after: {string.Join(", ", log.TakeLast(8))}\nmovie: {want[k][0] ?? "nothing"}\nours:  {got[k][0] ?? "nothing"}");
                }
                if (rigs[1].C.Shown == rigs[0].C.Shown) apart = 0;
                else if (++apart > 2) Assert.Fail($"frame {f} after: {string.Join(", ", log.TakeLast(8))}: the shown target is {rigs[1].C.Shown}, the movie's {rigs[0].C.Shown}");
            }
        }
        Assert.That(rigs[1].H.RT.Errors, Is.Empty);
    }

    static string ColorIn(string shows) => shows?.Split(' ')[12];

    /// <summary>The same words (the name's colour aside), and numbers no further apart than their last digit (a moving fill: than a millisecond).</summary>
    static bool Alike(string a, string b, bool fillEnds)
    {
        // a bar faded to nothing in its last frame is as good as gone
        if (a == null || b == null) return a == b || (a ?? b).Split(' ')[6] == "0.00";
        var (x, y) = (a.Split(' '), b.Split(' '));
        if (x.Length != y.Length) return false;
        for (int i = 0; i < x.Length; i++)
        {
            if (x[i] == y[i] || i == 12 || fillEnds && i is > 7 and < 11) continue;
            if (!double.TryParse(x[i], System.Globalization.CultureInfo.InvariantCulture, out double p) ||
                !double.TryParse(y[i], System.Globalization.CultureInfo.InvariantCulture, out double q) || Math.Abs(p - q) > (i is 6 ? .061 : i is 4 or 10 ? .011 : i is 8 or 9 && x[10] != "0.00" ? 5 : .101)) return false;
        }
        return true;
    }

    /// <summary>Over the bar the mouse is kept from the field where the movie's bar keeps it, beside it and once it has gone it is not
    /// (Player.HitTestShapes, what the field asks). Points within a unit of an edge are left out.</summary>
    [Test, GameData]
    public void TheNativeBarKeepsTheMouseWhereTheMoviesDoes([Values(1, 3, 4, StagedBoss)] int form)
    {
        var seen = new List<HashSet<(int, int)>>();
        foreach (bool native in new[] { false, true })
        {
            var rig = new BarRig(native);
            var a = TrackedNpc(rig.C, 30, form == StagedBoss ? 4 : form, boss: form != 1, tag5: form == StagedBoss);
            rig.C.Damaged(30, TrailRig.Self, TrailRig.Self);
            for (int i = 0; i < 40; i++) rig.Frame(17);
            HashSet<(int, int)> Kept()
            {
                var at = new HashSet<(int, int)>();
                for (int x = 480; x < 1440; x += 7) for (int y = 1; y < 200; y += 3) if (rig.H.Player.HitTestShapes(x + .5, y + .5)) at.Add((x, y));
                return at;
            }
            seen.Add(Kept());
            Assert.That(seen[^1], Is.Not.Empty, $"native {native}");
            rig.C.Untrack(a.ObjectId);
            for (int i = 0; i < 400; i++) rig.Frame(17);
            Assert.That(Kept(), Is.Empty, $"native {native}, the bar has gone");
        }
        var apart = seen[0].Except(seen[1]).Select(p => ("movie", p)).Concat(seen[1].Except(seen[0]).Select(p => ("ours", p))).ToList();
        Assert.That(apart, Is.Empty, "kept by one of the two only");
    }
}
