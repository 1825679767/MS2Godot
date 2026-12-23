using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every movie of the client data: each multi-frame clip symbol is played hidden, shown again and compared with the same clip
/// that applied every frame (AsMovieClip.MovesHeld against a clip marked AsDisplayObject.Lent, which never holds its moves).
/// Compared are frames, places, colours, bounds, names, visibility and child order of everything on the stage, the errors of
/// the scripts, and what a view that reads only the change marks has drawn.
/// </summary>
[DataFixture]
public class HiddenClipSweepTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly MethodInfo Instantiate = typeof(Player).GetMethod("Instantiate", BindingFlags.Instance | BindingFlags.NonPublic);

    // 1 and 2 frames, a part of a loop, whole loops and more than one, for the loop lengths there are (2 to a few hundred)
    static readonly int[] Hides = { 1, 2, 7, 31, 90 };

    sealed class Side
    {
        public Runtime Rt; public Player P; public bool Reference;
        public readonly List<string> Errors = new();
        public readonly List<AsDisplayObject> Clips = new();
        public int Held;

        public void Tick(int n)
        {
            for (int i = 0; i < n; i++)
            {
                if (Reference) Lend(P.Stage);
                P.Tick();
            }
            if (!Reference) foreach (var c in Clips) Held += Count(c);
        }
        static void Lend(AsDisplayObject o)
        {
            o.MarkLent();
            if (o is AsContainer c) for (int i = 0; i < c.Children.Count; i++) Lend(c.Children[i]);
        }
        static int Count(AsDisplayObject o)
        {
            int n = o is AsMovieClip { MovesHeld: true } ? 1 : 0;
            if (o is AsContainer c) for (int i = 0; i < c.Children.Count; i++) n += Count(c.Children[i]);
            return n;
        }
    }

    static Side Open(string key, bool reference)
    {
        var s = new Side { Reference = reference };
        (s.Rt, s.P) = TestData.SweepSource(packs, key).Open(key, r =>
        {
            r.Budget = 20_000_000; r.Random = new AsRandom(12345); r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        });
        s.P.StageW = 1280; s.P.StageH = 720;
        s.P.External = (n, a) => null;
        s.P.Start();
        s.P.NoInvisibleAdvance = false;         // hidden clips play on, as one added under a hidden parent does in game
        // each clip symbol once, under the stage, with nothing else of the movie knowing it
        var main = s.P.Main;
        if (main.Symbols != null)
            foreach (var (id, sym) in main.Symbols)
            {
                if ((string)sym["kind"] != "sprite" || sym["timeline"] is not JsonObject tl || (J.I(tl["frames"]) ?? 1) < 2) continue;
                var pl = new JsonObject { ["id"] = int.Parse(id), ["depth"] = 10_000 + s.Clips.Count };
                AsDisplayObject o = null;
                s.Rt.Guard("place", () => o = (AsDisplayObject)Instantiate.Invoke(s.P, new object[] { s.P.Stage, pl, main }));
                if (o != null) s.Clips.Add(o);
            }
        s.Tick(1);
        return s;
    }

    static void State(AsDisplayObject o, StringBuilder sb, int depth, bool bounds)
    {
        var m = o.Matrix; var c = o.Color;
        sb.Append(' ', depth).Append(o.Class?.Name).Append(' ').Append(o.InstanceName).Append(o.IsVisible ? " v " : " h ").Append(o.Depth);
        if (o is AsMovieClip mc) sb.Append(" f").Append(mc.Frame).Append(mc.Playing ? "p" : "s");
        sb.Append($" {m.A} {m.B} {m.C} {m.D} {m.Tx} {m.Ty} | {c}");
        if (bounds) sb.Append(" | ").Append(o.LocalBounds());
        sb.Append('\n');
        if (o is AsContainer k) for (int i = 0; i < k.Children.Count; i++) State(k.Children[i], sb, depth + 1, bounds);
    }
    static string State(Side s, bool bounds) { var sb = new StringBuilder(); State(s.P.Stage, sb, 0, bounds); return sb.ToString(); }

    /// <summary>The view's sync over the marks (As3View.SyncObject): a hidden object is deferred with its subtree, an unmarked one skipped.</summary>
    sealed class MarkView
    {
        sealed class Drawn { public Mat M; public Cx C; public bool Visible, Deferred; }
        public void Sync(AsStage stage) { if (!stage.ChangedBelow) return; bool deep = stage.ChangedDeep; stage.ClearMarks(); Kids(stage, deep); }
        void Kids(AsContainer c, bool deep) { for (int i = 0; i < c.Children.Count; i++) One(c.Children[i], deep); }
        void One(AsDisplayObject o, bool deep)
        {
            var d = o.Tag as Drawn;
            bool fresh = d == null;
            if (fresh) o.Tag = d = new Drawn();
            if (!o.IsVisible && o.ClipDepth is not > 0) { o.ClearMarks(); d.Deferred = true; d.Visible = false; return; }
            bool shown = d.Deferred;
            bool self = deep || fresh || shown || o.ChangedSelf, kidsDeep = deep || fresh || shown || o.ChangedDeep, below = kidsDeep || o.ChangedBelow;
            o.ClearMarks();
            d.Deferred = false;
            var m = o.Matrix;
            if (self) { d.M = m; d.C = o.Color; d.Visible = o.IsVisible; }
            if (below && o is AsContainer c) Kids(c, kidsDeep);
        }
        /// <summary>The first object drawn otherwise than it is, or null.</summary>
        public string Stale(AsDisplayObject o)
        {
            if (o is not AsStage)
            {
                if (!o.IsVisible && o.ClipDepth is not > 0) return o.Tag is Drawn { Visible: false } ? null : $"{o.InstanceName}: drawn while hidden";
                if (o.Tag is not Drawn d) return $"{o.Class?.Name} {o.InstanceName}: not drawn";
                if (d.Deferred || !d.M.Equals(o.Matrix) || !d.C.Equals(o.Color)) return $"{o.Class?.Name} {o.InstanceName} in {o.Parent?.InstanceName}: drawn at {d.M}, is at {o.Matrix}";
            }
            if (o is AsContainer c) for (int i = 0; i < c.Children.Count; i++) if (Stale(c.Children[i]) is { } s) return s;
            return null;
        }
    }

    /// <summary>The placements whose place at a frame depends on the frames before it: moved, but not from a place of their
    /// own (Player.ApplyHeldMoves applies the last frame's moves first for these, AsMovieClip.HeldPastEnd).</summary>
    static int Unplaced(AsDisplayObject o)
    {
        int n = 0;
        if (o is AsMovieClip { TL: { MovesOnly: true } tl })
            for (int i = 0; i < tl.Tracks.Length; i++)
                if (tl.Tracks[i].Moves != null && tl.Placements[i]["matrix"] is not JsonObject && (bool?)tl.Placements[i]["hasMatrix"] != true
                    && (!tl.Tracks[i].Resolve(0, out var m, out _) || m == null)) n++;
        if (o is AsContainer c) for (int i = 0; i < c.Children.Count; i++) n += Unplaced(c.Children[i]);
        return n;
    }

    static string First(string a, string b)
    {
        if (a == b) return null;
        var x = a.Split('\n'); var y = b.Split('\n');
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            string p = i < x.Length ? x[i] : "(end)", q = i < y.Length ? y[i] : "(end)";
            if (p != q) return $"line {i}: held '{p.Trim()}' applied '{q.Trim()}'";
        }
        return null;
    }

    static string Play(string key, bool bothReference, out int clips, out int held, out int unplaced)
    {
        var a = Open(key, bothReference); var b = Open(key, true);
        clips = a.Clips.Count; held = 0; unplaced = a.Clips.Sum(Unplaced);
        if (a.Clips.Count != b.Clips.Count) return "other clips";
        if (clips == 0) return null;
        var view = new MarkView();
        view.Sync(a.P.Stage);
        void Both(Action<Side> f) { f(a); f(b); }
        for (int round = 0; round < Hides.Length; round++)
        {
            int r = round;
            // every clip itself, or in turn every second one through its children: a loop under a hidden clip and beside one
            void Show(Side s, bool on)
            {
                for (int i = 0; i < s.Clips.Count; i++)
                    if ((i + r) % 3 != 2 || s.Clips[i] is not AsContainer c) s.Clips[i].IsVisible = on;
                    else for (int k = r % 2; k < c.Children.Count; k += 2) c.Children[k].IsVisible = on;
            }
            Both(s => Show(s, false));
            view.Sync(a.P.Stage);
            Both(s => s.Tick(Hides[r]));
            // a reader in the middle of the hidden time (a script's width, a mouse test), then on
            if (r % 2 == 1)
            {
                for (int i = 0; i < clips; i++)
                    if (!a.Clips[i].LocalBounds().Equals(b.Clips[i].LocalBounds())) return $"hide {Hides[r]}: bounds of {a.Clips[i].Class?.Name} while hidden";
                view.Sync(a.P.Stage);
                Both(s => s.Tick(3));
            }
            Both(s => Show(s, true));
            // shown and drawn before the next tick
            view.Sync(a.P.Stage);
            if (view.Stale(a.P.Stage) is { } st) return $"shown after {Hides[r]}: {st}";
            if (First(State(a, true), State(b, true)) is { } d) return $"shown after {Hides[r]}: {d}";
            // and played on
            Both(s => s.Tick(2));
            view.Sync(a.P.Stage);
            if (view.Stale(a.P.Stage) is { } st2) return $"2 after {Hides[r]}: {st2}";
            if (First(State(a, true), State(b, true)) is { } d2) return $"2 after {Hides[r]}: {d2}";
        }
        held = a.Held;
        return First(string.Join('\n', a.Rt.Errors), string.Join('\n', b.Rt.Errors));
    }

    [Test]
    [GameData]
    public void EveryLoopingClipShownAgainIsWhereItsFramesPutIt()
    {
        packs ??= TestData.Packs(DataSets.Dir());
        var keys = packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (Environment.GetEnvironmentVariable("MS2_SWEEP_MOVIES") is { Length: > 0 } only) keys = keys.Where(k => only.Split(',').Contains(k)).ToList();
        var failed = new List<string>(); var unread = new List<string>(); var unsteady = new List<string>();
        int movies = 0, clips = 0, held = 0, unplaced = 0;
        foreach (var key in keys)
        {
            string diff; int c, h, u;
            try { diff = Play(key, false, out c, out h, out u); }
            catch (Exception e) when (e is FormatException or InvalidDataException or FileNotFoundException) { unread.Add($"{key} ({e.GetType().Name})"); continue; }
            if (c > 0) movies++;
            clips += c; held += h; unplaced += u;
            if (diff == null) continue;
            // a movie that does not even repeat itself says nothing here
            if (Play(key, true, out _, out _, out _) is { } own) unsteady.Add($"{key}: {own}"); else failed.Add($"{key}: {diff}");
        }
        TestContext.WriteLine($"{keys.Count} movies, {movies} with {clips} multi-frame clips, {held} held clip states seen, {unplaced} moved children without a place of their own, {failed.Count} differ");
        TestContext.WriteLine("not read: " + string.Join(", ", unread));
        TestContext.WriteLine("differ from themselves:\n" + string.Join("\n", unsteady));
        TestContext.WriteLine(string.Join("\n", failed));
        Assert.That(failed, Is.Empty, string.Join("\n", failed.Take(10)));
        Assert.That(held, Is.GreaterThan(0), "clips that held their moves");
        Assert.That(unsteady.Count, Is.LessThan(movies / 20 + 1), "movies left out");
    }
}
