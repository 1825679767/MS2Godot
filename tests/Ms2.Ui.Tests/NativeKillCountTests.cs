using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The kill counter drawn by the engine beside the movie's: the same controller is given the same kills and waits, and in every frame
/// both counters show the same (<see cref="NativeKillCount"/>).
/// </summary>
[DataFixture]
public class NativeKillCountTests
{
    const long Self = 1;

    static IEnumerable<AsDisplayObject> Tree(AsDisplayObject o)
    {
        yield return o;
        if (o is AsContainer c) foreach (var ch in c.Children) foreach (var x in Tree(ch)) yield return x;
    }

    /// <summary>One counter, the movie's or ours, and what it shows.</summary>
    sealed class Rig
    {
        public readonly KillCountController C;
        public UiHost H;
        public bool Native;
        public double Now = 100_000;
        public readonly List<string> Balloons = new();
        double due;

        public Rig(bool native)
        {
            C = new KillCountController { TickMs = () => (uint)Now, Random45 = () => 4, Balloon = Balloons.Add };
            Load(native);
        }

        public void Load(bool native)
        {
            Native = native;
            if (native)
            {
                var part = NativeKillCount.NewHost(C);
                H = new UiHost(part.Player, C, HudTests.Model());
            }
            else
            {
                var (_, p) = TestData.Movies(TestData.Packs(DataSets.Dir())).Open(C.Movie, r => r.Budget = 20_000_000, C.Libraries);
                p.StageW = 1920; p.StageH = 1080;
                H = new UiHost(p, C, HudTests.Model());
            }
            Assert.That(H.Load(), Is.True);
            H.Player.Clock = () => Now;
        }

        /// <summary>The counter of the other form takes this one's place, as the view does it (MovieDialog.ReplacedBy).</summary>
        public void Switch()
        {
            H.Unload();
            C.PartHost?.Release();
            Load(!Native);
        }

        public void Kill() => C.OnHitRecord(Self, Self, true, 10, 0, false, 20, 20);

        public void Frame(double ms, Action<Rig> comes = null)
        {
            Now += ms;
            comes?.Invoke(this);
            C.Process();
            due += ms;
            int n = 0;
            while (due >= 1000.0 / 60 - 1e-6 && n < 4) { due -= 1000.0 / 60; n++; }
            H.Player.Advance(ms, n);
        }

        static string Digits(AsDisplayObject under) => string.Concat(Tree(under).OfType<AsMovieClip>()
            .Where(m => m.Class?.Name?.StartsWith("killcount_imgfont_") == true).OrderBy(m => m.LocalToGlobal(0, 0).Item1).Select(m => m.currentFrameLabel?.TrimStart('_')));

        /// <summary>The grade, the frame of its clip, the number and the experience; null for nothing.</summary>
        public (int Grade, int Frame, string Number, string Exp)? Look()
        {
            if (Native)
            {
                if (C.Counter is not { Showing: true } n) return null;
                return (n.Grade, n.Frame, n.Count.ToString(), n.Grade == 0 ? "" : n.Exp);
            }
            var root = (AsDisplayObject)H.Entity;
            if (!root.visible) return null;
            if (Tree(root).OfType<AsMovieClip>().FirstOrDefault(m => m.Class?.Name?.StartsWith("killcount_ani_grade") == true) is not { visible: true } ani) return null;
            AsDisplayObject Named(string name) => Tree(ani).FirstOrDefault(o => o.InstanceName == name);
            return (ani.Class.Name[^1] - '1', ani.currentFrame - 1, Named("m_number") is { } num ? Digits(num) : null, Named("m_exp") is { } exp ? Digits(exp) : "");
        }
    }

    /// <summary>The movie's two spark clips stand at the frame of the clip round them and stay on their last picture, which is
    /// how ours picks a spark picture; also after a kill early in the arrival and in another grade.</summary>
    [Test, GameData]
    public void TheMoviesSparksStandAtTheFrameOfTheirGrade()
    {
        var r = new Rig(false);
        int met = 0;
        foreach (var (kills, frames) in new[] { (7, 70), (1, 5), (1, 70), (20, 70), (30, 70) })
            for (int f = 0; f < frames; f++)
            {
                r.Frame(1000.0 / 60, f == 0 ? q => { for (int i = 0; i < kills; i++) q.Kill(); } : null);
                foreach (var g in Tree((AsDisplayObject)r.H.Entity).OfType<AsMovieClip>().Where(m => m.visible && m.Class?.Name?.StartsWith("killcount_ani_grade") == true).ToList())
                    foreach (var spark in g.Children.OfType<AsMovieClip>().Where(c => c.InstanceName?.StartsWith("m_particle") == true))
                    {
                        Assert.That(spark.currentFrame, Is.EqualTo(Math.Min(g.currentFrame, spark.totalFrames)), $"{kills} kills, frame {f}: {g.Class.Name}");
                        met++;
                    }
            }
        Assert.That(met, Is.GreaterThan(500));
    }

    [Test, GameData]
    public void TheNativeCounterShowsWhatTheMoviesDoesInEveryFrame([Range(1, 16)] int seed)
    {
        var rnd = new Random(seed);
        var rigs = new[] { new Rig(false), new Rig(true) };
        var seen = new[] { new List<(int Grade, int Frame, string Number, string Exp)?>(), new() };
        double[] uneven = { 16, 9, 34, 7, 7, 51, 17, 12, 25, 16, 41, 6 };
        var log = new List<string>();
        int at = 0, highest = 0;
        for (int step = 0; step < 40; step++)
        {
            int kills = rnd.Next(5) switch { 0 => 0, 1 => rnd.Next(5, 25), _ => rnd.Next(1, 4) };
            int frames = rnd.Next(6) switch { 0 => 1, 1 => rnd.Next(2, 8), 2 or 3 => rnd.Next(8, 40), 4 => rnd.Next(40, 120), _ => rnd.Next(5) == 0 ? rnd.Next(300, 345) : 60 };
            log.Add($"{kills} kills ({frames})");
            for (int f = 0; f < frames; f++)
            {
                double ms = seed % 2 == 0 ? 1000.0 / 60 : uneven[at++ % uneven.Length];
                foreach (var r in rigs) r.Frame(ms, f == 0 ? x => { for (int k = 0; k < kills; k++) x.Kill(); } : null);
                for (int i = 0; i < 2; i++) { seen[i].Insert(0, rigs[i].Look()); if (seen[i].Count > 3) seen[i].RemoveAt(3); }
                highest = Math.Max(highest, rigs[1].C.Shown);
                bool Alike((int Grade, int Frame, string Number, string Exp)? a, (int Grade, int Frame, string Number, string Exp)? b)
                {
                    if (a is not { } m || b is not { } n) return a == null && b == null;
                    // ours stands still from the frame on in which nothing of the movie's moves any more
                    int frame = Math.Min(m.Frame, 88) is >= NativeKillCount.RestFrame and < NativeKillCount.HideFrame && m.Frame < NativeKillCount.HideFrame ? NativeKillCount.RestFrame : m.Frame;
                    return m.Grade == n.Grade && Math.Abs(frame - n.Frame) <= 1 && m.Number == n.Number && m.Exp == n.Exp;
                }
                if (seen[0].Any(m => Alike(m, seen[1][0])) || seen[1].Any(n => Alike(seen[0][0], n))) continue;
                Assert.Fail($"frame {f} after: {string.Join(", ", log.TakeLast(6))}\nmovie: {seen[0][0]}\nours:  {seen[1][0]}");
            }
            Assert.That(rigs[1].Balloons, Is.EqualTo(rigs[0].Balloons));
        }
        Assert.That(highest, Is.GreaterThan(2));
        Assert.That(rigs[1].H.RT.Errors, Is.Empty);
    }

    [TestCase(3, "", 0), TestCase(20, "", 0), TestCase(21, "1.01", 1), TestCase(50, "1.07", 1), TestCase(51, "1.10", 2), TestCase(1234, "1.15", 2), GameData]
    public void EveryStreakShowsItsGradeItsNumberAndItsExperience(int kills, string exp, int grade)
    {
        foreach (bool native in new[] { false, true })
        {
            var r = new Rig(native);
            for (int i = 0; i < kills; i++) r.Kill();
            for (int i = 0; i < 40; i++) r.Frame(1000.0 / 60);
            Assert.That((r.Look()?.Grade, r.Look()?.Number, r.Look()?.Exp), Is.EqualTo(((int?)grade, kills.ToString(), exp)), native ? "ours" : "the movie's");
        }
    }

    [Test, GameData]
    public void AComboStaysWhenTheCountersFormIsSwitched([Values] bool native)
    {
        var r = new Rig(native);
        for (int i = 0; i < 30; i++) r.Kill();
        for (int i = 0; i < 90; i++) r.Frame(1000.0 / 60);
        int balloons = r.Balloons.Count;
        for (int turn = 0; turn < 2; turn++)
        {
            r.Switch();
            r.Frame(1000.0 / 60);
            Assert.That((r.Look()?.Number, r.Look()?.Exp, r.C.Shown, r.Balloons.Count), Is.EqualTo(("30", "1.01", 30, balloons)));
        }
        r.Kill();
        for (int i = 0; i < 5; i++) r.Frame(1000.0 / 60);
        Assert.That(r.Look()?.Number, Is.EqualTo("31"));
        for (int i = 0; i < 400; i++) r.Frame(1000.0 / 60);
        Assert.That(r.Look(), Is.Null, "the combo ends as ever");
        r.Switch();
        r.Frame(1000.0 / 60);
        Assert.That(r.Look(), Is.Null, "an ended combo does not come up again");
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    /// <summary>Leaving a field takes the counter away; the combo goes on in the next one.</summary>
    [Test, GameData]
    public void AnUnloadedCounterLeavesAndComesBackWithTheNextKill()
    {
        var r = new Rig(true);
        for (int i = 0; i < 5; i++) r.Kill();
        r.Frame(16);
        r.C.Unload();
        Assert.That(r.C.Shown, Is.Zero);
        for (int i = 0; i < 40; i++) r.Frame(1000.0 / 60);
        Assert.That(r.Look(), Is.Null);
        r.Kill();
        r.Frame(16);
        Assert.That(r.Look()?.Number, Is.EqualTo("6"));
    }

    [Test, GameData]
    public void TheCounterStandsWhereTheMoviesDoesInEveryWindow(
        [Values("1024x768", "1280x720", "1366x768", "1920x1080", "1921x1081", "2400x1080", "2560x1440", "3440x1440", "3840x2160")] string size)
    {
        var wh = size.Split('x').Select(double.Parse).ToArray();
        var at = new List<(double, double)>();
        foreach (var r in new[] { new Rig(false), new Rig(true) })
        {
            (r.H.Player.StageW, r.H.Player.StageH) = (wh[0], wh[1]);
            r.C.Layout(wh[0], wh[1]);
            var (x, y) = ((AsContainer)r.H.Entity).Children[0].LocalToGlobal(0, 0);
            at.Add((Math.Round(x, 2), Math.Round(y, 2)));
        }
        Assert.That(at[1], Is.EqualTo(at[0]));
    }

    [Test, GameData]
    public void NothingIsAllocatedOrDrawnWhileTheCounterStands()
    {
        Rig r = null!;
        // the arrival runs in the first frames of the window: every window makes the counter again, so each one measures the same frames
        long Window()
        {
            r = new Rig(true);
            for (int i = 0; i < 25; i++) r.Kill();
            r.C.Process();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) { r.Now += 16; r.C.Process(); }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.That(Alloc.Least(Window), Is.Zero, "the arrival");
        Assert.That(r.C.Counter.Frame, Is.EqualTo(NativeKillCount.RestFrame));
        r.C.Counter.TakeMarks();
        for (int i = 0; i < 100; i++) { r.Now += 16; r.C.Process(); }
        Assert.That(r.C.Counter.Marked, Is.EqualTo(NativeKillCount.Marks.None));
        // the next kill of the same grade draws its number; the parts only move
        r.Kill();
        Assert.That(r.C.Counter.TakeMarks(), Is.EqualTo(NativeKillCount.Marks.All));
        r.Now += 16; r.C.Process();
        Assert.That(r.C.Counter.TakeMarks(), Is.EqualTo(NativeKillCount.Marks.Frame));
    }
}
