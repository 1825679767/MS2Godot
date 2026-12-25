using System.Globalization;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The cast bar drawn by the engine beside the movie's: the same controller is given the same casts, ends, break-offs, texts and
/// values, and in every frame both bars show the same (<see cref="NativeCastBar"/>).
/// </summary>
[DataFixture]
public class NativeCastBarTests
{
    static readonly string[] Shows = { "show", "showBlue", "showchargingred_start" }, Colours = { "yellow", "blue", "green", "red", "red2" };
    static readonly double[] Even = { 1000.0 / 60 }, Uneven = { 16, 9, 34, 7, 7, 51, 17, 12, 25, 16, 41, 6 }, Slow = { 1000.0 / 30 }, Fast = { 1000.0 / 144 };

    sealed class Caster : ICastingEventListener
    {
        public int Finished, Cancelled;
        public void OnCastingFinished() => Finished++;
        public void OnCastingCancelled() => Cancelled++;
    }

    /// <summary>What a bar shows in a frame.</summary>
    readonly record struct Look(double Frame, double Wide, bool Edge, string Color, string Caption, string Time)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"frame {Frame} fill {Wide:0.00} edge {Edge} {Color} '{Caption}' '{Time}'");
    }

    /// <summary>One cast bar, the movie's or ours, and what it shows.</summary>
    sealed class Rig
    {
        public readonly CastingBarController C;
        public UiHost H;
        public bool Native;
        public double Now = 1000;
        double due;
        public readonly Caster Caster = new();

        public Rig(bool native)
        {
            C = new CastingBarController { NowMs = () => (long)Now, Western = DataSets.Name == "gms2" };
            Load(native);
        }

        public void Load(bool native)
        {
            Native = native;
            if (native)
            {
                var part = NativeCastBar.NewHost(C);
                H = new UiHost(part.Player, C, HudTests.Model());
                H.Load();
            }
            else H = HudTests.Load(C, HudTests.Model(), ticks: 0);
            H.Player.Clock = () => Now;
        }

        /// <summary>The bar of the other form takes this one's place, as the view does it (MovieDialog.ReplacedBy).</summary>
        public void Switch()
        {
            H.Unload();
            C.PartHost?.Release();
            Load(!Native);
        }

        /// <summary>One frame of the game: what comes, the controller, then the movie with the frames the time has reached.</summary>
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

        /// <summary>What it shows now, null for nothing.</summary>
        public Look? Look()
        {
            if (Native) return C.Bar is { Showing: true } b ? new Look(b.Frame, b.Share * 377, b.Edge, b.Color, b.Caption, b.TimeShown ? b.Time : null) : null;
            var root = (AsMovieClip)H.Entity;
            if (!root.visible) return null;
            var g = H.Get(root, "m_gauge");
            T Of<T>(string n) where T : AsDisplayObject => (T)H.Get(g, n);
            var time = Of<AsTextField>("m_timetext1");
            Assert.That(Of<AsTextField>("m_text2").text, Is.EqualTo(Of<AsTextField>("m_text1").text));
            return new Look(root.currentFrame - 1, Of<AsDisplayObject>("m_mask").width, Of<AsDisplayObject>("m_eff").visible,
                Of<AsMovieClip>("m_statusbar").currentLabel, Of<AsTextField>("m_text1").text, time.visible ? time.text : null);
        }
    }

    /// <summary>The same words and colour now; the timeline, the fill with its edge light and the time as in one of the last few
    /// frames of the other bar, because the movie moves by whole frames of its own. <paramref name="even"/>: both run frame by frame.</summary>
    static void Same(Rig[] rigs, List<Look?>[] seen, double perFrame, bool even, int since, Func<string> log)
    {
        for (int i = 0; i < 2; i++)
        {
            seen[i].Insert(0, rigs[i].Look());
            if (seen[i].Count > (even ? 3 : 8)) seen[i].RemoveAt(seen[i].Count - 1);
        }
        bool Near(Func<Look?, Look?, bool> alike) => seen[0].Any(m => alike(m, seen[1][0])) || seen[1].Any(n => alike(seen[0][0], n));
        bool Is(Func<Look, Look, bool> alike) => Near((a, b) => a == null || b == null ? a == null && b == null : alike(a.Value, b.Value));
        // at an uneven pace it hangs on the frames which ends the cast, the full bar or the controller's timer; the edge light and the
        // time that stay tell the two apart
        bool ending = !even && (Ends(seen[0][0]) || Ends(seen[1][0]));
        static bool Ends(Look? l) => l is { Frame: >= NativeCastBar.HideFrame and <= NativeCastBar.GoneFrame };
        bool same = Is((_, _) => true) && Is((m, n) => Math.Abs(m.Frame - n.Frame) <= (even ? 1 : 3))
            && (since == 0 && !even || Is((m, n) => Math.Abs(m.Wide - n.Wide) <= perFrame && (ending || m.Edge == n.Edge)))
            && (since < 3 || ending || Is((m, n) => m.Time == n.Time));
        if (seen[0][0] is { } movie && seen[1][0] is { } ours) same &= movie.Color == ours.Color && movie.Caption == ours.Caption;
        if (!same) Assert.Fail($"after: {log()}\nmovie: {seen[0][0]?.ToString() ?? "nothing"}\nours:  {seen[1][0]?.ToString() ?? "nothing"}");
    }

    static void Exactly(Rig[] rigs, int f, bool time = true)
    {
        var (m, n) = (rigs[0].Look(), rigs[1].Look());
        bool same = m is { } a && n is { } b
            ? a.Frame == b.Frame && Math.Abs(a.Wide - b.Wide) <= 0.1 && a.Edge == b.Edge && a.Color == b.Color && a.Caption == b.Caption && (!time || a.Time == b.Time)
            : m == null && n == null;
        Assert.That(same, Is.True, $"frame {f}\nmovie: {m}\nours:  {n}");
    }

    [Test, GameData]
    public void TheNativeCastBarShowsWhatTheMoviesDoesInEveryFrame([Range(1, 24)] int seed)
    {
        var rnd = new Random(seed);
        var rigs = new[] { new Rig(false), new Rig(true) };
        var seen = new[] { new List<Look?>(), new List<Look?>() };
        var told = new[] { new List<(int, int, bool)>(), new List<(int, int, bool)>() };
        var log = new List<string>();
        var pace = (seed % 4) switch { 0 => Uneven, 1 => Even, 2 => Slow, _ => Fast };
        int at = 0;
        double shortest = 1e9;
        // At an uneven pace the movie's clock stands behind the controller's by a part of a frame, and it hangs on that part whether the bar
        // is full or stopped first, which decides on the end text and on the next cast's start value: both are compared at an even pace.
        bool even = pace == Even;
        for (int step = 0; step < 40; step++)
        {
            Action<Rig> comes;
            string did;
            int what = rnd.Next(12);
            if (what < 6 || step == 0)
            {
                var p = new CastingParam
                {
                    Duration = rnd.Next(8) == 0 ? 0 : rnd.Next(100, 2500), Text = "Cast " + step, End = rnd.Next(2) == 0 || !even ? "" : "End " + step, ShowTime = rnd.Next(2) == 0,
                    Str18 = Shows[rnd.Next(3)], Str20 = Colours[rnd.Next(5)], N10 = rnd.Next(3), Active = rnd.Next(10) != 0,
                    Start = rnd.Next(4) == 0 && even ? rnd.Next(1, 100) / 100f : 0, Scale = 1,
                };
                bool again = rnd.Next(3) == 0;
                if (p.Active && p.Duration > 0) shortest = Math.Min(shortest, p.Duration);
                comes = r => { if (again) r.C.RestartCasting(r.Caster, p); else r.C.StartCasting(r.Caster, p); };
                did = $"{(again ? "restart" : "cast")} {p.Duration} {p.Str18} {p.Str20} ease {p.N10} from {p.Start} time {p.ShowTime} active {p.Active}";
            }
            else if (what < 8) (comes, did) = (r => r.C.Cancel(), "break off");
            else if (what == 8) (comes, did) = (r => { if (!r.C.IsCasting) return; r.C.UpdateValue(1f); r.C.Cancel(); }, "full and break off");
            else if (what == 9) { string t = "Text " + step; (comes, did) = (r => r.C.SetCastText(t), "text"); }
            else if (what == 10) (comes, did) = (r => r.C.ResetForFieldUnload(), "field left");
            else (comes, did) = (null, "wait");
            int frames = rnd.Next(4) switch { 0 => rnd.Next(1, 4), 1 => rnd.Next(4, 30), 2 => rnd.Next(30, 90), _ => rnd.Next(90, 200) };
            // the movie takes up the very first cast of its life a picture late; nothing of ours comes in between
            if (step == 0) frames += 3;
            log.Add($"{did} ({frames})");
            // nothing comes between the two ends of a cast, the one of the movie and ours
            for (int f = 0; f < frames || f < frames + 8 && told[0][0] != told[1][0]; f++)
            {
                double ms = pace[at++ % pace.Length];
                foreach (var r in rigs) r.Frame(ms, f == 0 ? comes : null);
                Same(rigs, seen, 377 * 2 * (ms + 17) / Math.Min(shortest, 2500), even, f, () => $"{string.Join(", ", log.TakeLast(12))}, frame {f}");
                for (int i = 0; i < 2; i++)
                {
                    told[i].Insert(0, (rigs[i].Caster.Finished, rigs[i].Caster.Cancelled, rigs[i].C.IsCasting));
                    if (told[i].Count > (even ? 1 : 8)) told[i].RemoveAt(told[i].Count - 1);
                }
                Assert.That(told[0].Contains(told[1][0]) || told[1].Contains(told[0][0]), Is.True,
                    $"the caster: {told[0][0]} with the movie, {told[1][0]} with ours, after {string.Join(", ", log.TakeLast(12))}, frame {f}");
            }
        }
        Assert.That(rigs[1].H.RT.Errors, Is.Empty);
    }

    /// <summary>The fill of an undisturbed cast, frame by frame, to a tenth of a pixel; and the bar's whole coming and going.</summary>
    [Test, GameData]
    public void AFillStandsWhereTheMoviesDoes([Values(0, 1)] int ease, [Values(0f, 0.4f)] float start, [Values(0, 1, 2)] int way)
    {
        var rigs = new[] { new Rig(false), new Rig(true) };
        var p = new CastingParam { Duration = 1500, Text = "Cast", Str18 = Shows[way], Str20 = Colours[way], N10 = ease, Start = start, ShowTime = true, End = "Done" };
        for (int f = 0; f < 180; f++)
        {
            foreach (var r in rigs) r.Frame(1000.0 / 60, f == 0 ? x => x.C.StartCasting(null, p) : null);
            // at half a tenth of a second the movie rounds either way
            Exactly(rigs, f, time: f % 6 != 3);
        }
        Assert.That(rigs[1].Look(), Is.Null, "gone at the end");
    }

    /// <summary>A cast whose scale is not 1 (a skill's maxGauge): its fill, a value set on its way and its end; and one that goes on in
    /// the other form.</summary>
    [Test, GameData]
    public void AScaleOtherThanOneFillsAsTheMovieDoes([Values(0.5f, 2f)] float scale, [Values(0f, 0.2f, 0.45f)] float start, [Values(0, 1)] int ease)
    {
        var rigs = new[] { new Rig(false), new Rig(true) };
        var p = new CastingParam { Duration = 1200, Text = "Cast", N10 = ease, Start = start, Scale = scale };
        for (int f = 0; f < 140; f++)
        {
            foreach (var r in rigs) r.Frame(1000.0 / 60, f == 0 ? x => x.C.StartCasting(null, p) : f == 40 ? x => { x.C.UpdateValue(0.3f); x.C.Cancel(); } : null);
            Exactly(rigs, f);
        }
        foreach (var r in rigs) { r.C.StartCasting(null, p); for (int f = 0; f < 30; f++) r.Frame(1000.0 / 60); }
        double before = rigs[1].Look().Value.Wide;
        rigs[1].Switch();
        rigs[1].Frame(1000.0 / 60);
        Assert.That(rigs[1].Look().Value.Wide, Is.EqualTo(before).Within(12), "in the other form");
    }

    /// <summary>A start value over the scale: the movie's fill runs out of the bar at its right end, ours is a full bar.</summary>
    [Test, GameData]
    public void AStartOverTheScaleStaysInTheBar()
    {
        var rigs = new[] { new Rig(false), new Rig(true) };
        foreach (var r in rigs) r.Frame(1000.0 / 60, x => x.C.StartCasting(null, new CastingParam { Duration = 1200, Text = "Cast", Start = 0.7f, Scale = 0.5f }));
        Assert.That(rigs[0].Look().Value.Wide, Is.GreaterThan(500));
        Assert.That(rigs[1].Look().Value.Wide, Is.EqualTo(377));
    }

    /// <summary>A cast of over a minute writes its seconds as the movie does.</summary>
    [Test, GameData]
    public void ALongCastCountsItsTimeAsTheMovieDoes()
    {
        var rigs = new[] { new Rig(false), new Rig(true) };
        var p = new CastingParam { Duration = 72_000, Text = "Cast", ShowTime = true };
        for (int f = 0; f < 72 * 60 + 60; f++)
        {
            foreach (var r in rigs) r.Frame(1000.0 / 60, f == 0 ? x => x.C.StartCasting(null, p) : null);
            Exactly(rigs, f, time: f % 6 != 3);
        }
        Assert.That(rigs[1].Look(), Is.Null);
    }

    /// <summary>Casts without a time, below zero and shorter than a frame; the caster hears of each once.</summary>
    [Test, GameData]
    public void ACastThatIsOverAtOnceEndsAsInTheMovie([Values(-1, 0, 1, 10, 17)] int ms, [Values("", "Done")] string end, [Values(0f, 0.5f)] float start)
    {
        var rigs = new[] { new Rig(false), new Rig(true) };
        var seen = new[] { new List<Look?>(), new List<Look?>() };
        var p = new CastingParam { Duration = ms, Text = "Cast", End = end, ShowTime = true, Start = start };
        for (int f = 0; f < 120; f++)
        {
            foreach (var r in rigs) r.Frame(1000.0 / 60, f is 0 or 60 ? x => x.C.StartCasting(x.Caster, p) : null);
            Same(rigs, seen, 377, true, f % 60, () => $"{ms} ms, frame {f}");
        }
        Assert.That((rigs[1].Caster.Finished, rigs[1].Caster.Cancelled), Is.EqualTo((rigs[0].Caster.Finished, rigs[0].Caster.Cancelled)));
    }

    /// <summary>A skill may name a way or a colour the bar does not have: as the first cast, and after another one.</summary>
    [Test, GameData]
    public void AWayOrAColourTheBarDoesNotHaveShowsAsInTheMovie([Values("show", "nowhere")] string way, [Values("yellow", "purple")] string colour, [Values] bool first)
    {
        var rigs = new[] { new Rig(false), new Rig(true) };
        var before = new CastingParam { Duration = 400, Text = "Before", Str18 = "showBlue", Str20 = "blue" };
        var p = new CastingParam { Duration = 710, Text = "Cast", Str18 = way, Str20 = colour };
        for (int f = 0; f < 200; f++)
        {
            foreach (var r in rigs) r.Frame(1000.0 / 60, f == 0 && !first ? x => x.C.StartCasting(null, before) : f == 90 ? x => x.C.StartCasting(null, p) : null);
            Exactly(rigs, f);
        }
    }

    [Test, GameData]
    public void ACastGoesOnWhenTheBarsFormIsSwitched([Values] bool native, [Values(0, 1)] int ease)
    {
        var r = new Rig(native);
        var stays = new Rig(!native);
        var p = new CastingParam { Duration = 2000, Text = "Cast", Str20 = "green", N10 = ease, End = "Done" };
        foreach (var x in new[] { r, stays }) { x.C.StartCasting(x.Caster, p); x.C.SetCastText("Other"); for (int i = 0; i < 40; i++) x.Frame(1000.0 / 60); }
        r.Switch();
        Assert.That(r.Look().Value.Caption, Is.EqualTo("Other"), "the text the caster gave the cast on its way");
        foreach (var x in new[] { r, stays }) x.Frame(1000.0 / 60);
        var (now, want) = (r.Look().Value, stays.Look().Value);
        Assert.That(now.Caption, Is.EqualTo(want.Caption));
        Assert.That(now.Wide, Is.EqualTo(want.Wide).Within(4));
        Assert.That(now.Color, Is.EqualTo("green"));
        Assert.That((r.Caster.Finished, r.Caster.Cancelled, r.C.IsCasting), Is.EqualTo((0, 0, true)), "the caster hears nothing of it");
        r.C.SetCastText("New");
        Assert.That(r.Look().Value.Caption, Is.EqualTo("New"), "the texts are bound again");
        for (int i = 0; i < 100; i++) r.Frame(1000.0 / 60);
        Assert.That((r.Caster.Finished, r.Look().HasValue && r.Look().Value.Caption == "Done"), Is.EqualTo((1, true)));
        for (int i = 0; i < 60; i++) r.Frame(1000.0 / 60);
        Assert.That(r.Look(), Is.Null);
        r.Switch();
        Assert.That(r.Look(), Is.Null, "an ended cast does not come up again");
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AHiddenBarStaysAwayUntilItIsLoadedAgain()
    {
        var r = new Rig(true);
        r.C.UnloadMovie = () => r.H.Unload();
        r.C.StartCasting(r.Caster, new CastingParam { Duration = 1000 });
        r.C.Hide();
        Assert.That((r.C.Bar, r.C.IsCasting, r.Caster.Finished + r.Caster.Cancelled), Is.EqualTo(((NativeCastBar)null, false, 0)));
        r.C.StartCasting(r.Caster, new CastingParam { Duration = 100 });
        r.Now += 200;
        r.C.Process();
        Assert.That(r.Caster.Finished, Is.EqualTo(1), "a cast without a bar still runs its time");
    }

    [Test, GameData]
    public void TheBarStandsWhereTheMoviesDoesInEveryWindow(
        [Values("1024x768", "1280x720", "1366x768", "1920x1080", "1921x1081", "2400x1080", "2560x1440", "3440x1440", "3840x2160")] string size)
    {
        var wh = size.Split('x').Select(double.Parse).ToArray();
        var at = new List<(double, double)>();
        foreach (var r in new[] { new Rig(false), new Rig(true) })
        {
            (r.H.Player.StageW, r.H.Player.StageH) = (wh[0], wh[1]);
            r.C.Layout(wh[0], wh[1]);
            var e = (AsDisplayObject)r.H.Entity;
            at.Add((e.x, e.y));
        }
        Assert.That(at[1], Is.EqualTo(at[0]));
    }

    [Test, GameData]
    public void NothingIsAllocatedWhileACastRunsAndNothingIsDrawnAfterIt()
    {
        var r = new Rig(true);
        r.C.StartCasting(null, new CastingParam { Duration = 4000, Text = "Cast" });
        var bar = r.C.Bar;
        for (int i = 0; i < 60; i++) { r.Now += 16; r.C.Process(); }
        bar.TakeMarks();
        // the clock runs on and the cast ends at 4000 ms: the 100 frames are cut into 5 parts, not run again
        long bytes = Alloc.LeastOfParts(5, _ => { for (int i = 0; i < 20; i++) { r.Now += 7; r.C.Process(); } });
        Assert.That(bytes, Is.Zero);
        Assert.That(bar.TakeMarks(), Is.EqualTo(NativeCastBar.Marks.Fill), "only the fill was drawn again");
        for (int i = 0; i < 300; i++) { r.Now += 16; r.C.Process(); }
        Assert.That(bar.Showing, Is.False);
        bar.TakeMarks();
        for (int i = 0; i < 100; i++) { r.Now += 16; r.C.Process(); }
        Assert.That(bar.Marked, Is.EqualTo(NativeCastBar.Marks.None));
    }

    /// <summary>The bar lets every click through, as the movie's does.</summary>
    [Test, GameData]
    public void TheBarTakesNoClick([Values] bool native)
    {
        var r = new Rig(native);
        r.H.Player.StageW = 1920; r.H.Player.StageH = 1080;
        r.C.Layout(1920, 1080);
        r.C.StartCasting(null, new CastingParam { Duration = 4000, Text = "Cast" });
        for (int i = 0; i < 40; i++) r.Frame(1000.0 / 60);
        var e = (AsDisplayObject)r.H.Entity;
        foreach (double x in new[] { -150.0, 0, 150 }) Assert.That(r.H.Player.MouseTarget(e.x + x, e.y), Is.Null.Or.SameAs(r.H.Player.Root));
    }
}
