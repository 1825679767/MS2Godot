using System.Diagnostics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The world map zoom animation's curve (GitHub issue #177): an ease-out that ends exactly on the step.</summary>
public class WorldMapZoomGlideMathTests
{
    [Test]
    public void TheEaseStartsAtZeroEndsAtOneAndSlowsDown()
    {
        Assert.That(WorldMapZoom.GlideEase(0), Is.EqualTo(0.0));
        Assert.That(WorldMapZoom.GlideEase(-1), Is.EqualTo(0.0));
        Assert.That(WorldMapZoom.GlideEase(double.NaN), Is.EqualTo(0.0));
        Assert.That(WorldMapZoom.GlideEase(1), Is.EqualTo(1.0));
        Assert.That(WorldMapZoom.GlideEase(5), Is.EqualTo(1.0));
        double last = 0, lastStep = double.MaxValue;
        for (int i = 1; i <= 100; i++)
        {
            double e = WorldMapZoom.GlideEase(i / 100.0);
            Assert.That(e, Is.GreaterThan(last), "rises");
            Assert.That(e - last, Is.LessThanOrEqualTo(lastStep + 1e-12), "ease-out: each share moves less than the last");
            lastStep = e - last;
            last = e;
        }
        Assert.That(WorldMapZoom.GlideEase(0.5), Is.EqualTo(0.875).Within(1e-12));
    }

    [Test]
    public void TheScaleEndsExactlyOnTheStepAndMovesEvenlyInRatio()
    {
        for (int step = 0; step < WorldMapZoom.Steps; step++)
        {
            double a = WorldMapZoom.ScaleAt(step + 1), b = WorldMapZoom.ScaleAt(step);
            Assert.That(WorldMapZoom.GlideScale(a, b, 1), Is.EqualTo(b), "out: the step's own scale");
            Assert.That(WorldMapZoom.GlideScale(b, a, 1), Is.EqualTo(a), "in: the step's own scale");
            Assert.That(WorldMapZoom.GlideScale(a, b, 0), Is.EqualTo(a));
            // half way in ratio: the geometric mean, the same for a step in and out
            Assert.That(WorldMapZoom.GlideScale(a, b, 0.5), Is.EqualTo(Math.Sqrt(a * b)).Within(1e-12));
            Assert.That(WorldMapZoom.GlideScale(b, a, 0.5), Is.EqualTo(Math.Sqrt(a * b)).Within(1e-12));
        }
        Assert.That(WorldMapZoom.GlideSeconds, Is.InRange(0.1, 0.15), "about 100 to 150 ms");
    }
}

public partial class WorldMapTests
{
    /// <summary>The map loaded with the zoom animation on and a clock the test moves.</summary>
    static (UiHost, WorldMapController, Runtime, Func<double, double>) LoadGliding()
    {
        var (h, c, rt) = Load(setup: k => k.ZoomGlide = true);
        double now = 1000;
        c.Zoom.Clock = () => now;
        Assert.That(c.Zoom.Glide, Is.True, "the controller hands the option to the view");
        return (h, c, rt, dt => now += dt);
    }

    /// <summary>A wheel notch with the animation on: the scale goes from the step to the next over the glide, each frame
    /// with the map point under the cursor still under it, and the last frame is the step's exact scale with the
    /// movie's flag and the tooltip offsets of that step (as the instant step leaves them).</summary>
    [Test]
    [GameData]
    public void AGlideKeepsTheCursorPointAndEndsOnTheStep()
    {
        var (h, c, rt, advance) = LoadGliding();
        var p = h.Player;
        var z = c.Zoom;
        var e = (AsDisplayObject)h.Entity;
        var l = Layer(h);
        p.MouseMove(640, 400);
        double mx = e.mouseX, my = e.mouseY;
        double ux = (mx - l.x) / l.scaleX, uy = (my - l.y) / l.scaleY;
        p.Wheel(-1); p.Tick();
        Assert.That(z.Gliding, Is.True);
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps - 1), "the step is the glide's end");
        Assert.That(l.scaleX, Is.EqualTo(1.0), "no frame yet: nothing moved");
        double to = WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 1), last = 1;
        int frames = 0;
        while (z.Gliding)
        {
            advance(1 / 60.0);
            c.Process();
            frames++;
            Assert.That(l.scaleX, Is.LessThan(last).And.GreaterThanOrEqualTo(to), $"frame {frames} goes on toward the step");
            last = l.scaleX;
            Assert.That(l.x + ux * l.scaleX, Is.EqualTo(mx).Within(1e-6), $"frame {frames}: the cursor's map point stays (x)");
            Assert.That(l.y + uy * l.scaleY, Is.EqualTo(my).Within(1e-6), $"frame {frames}: the cursor's map point stays (y)");
            foreach (var n in ZoomLayers) Assert.That(Layer(h, n).mask.scaleX, Is.EqualTo(1 / l.scaleX).Within(1e-12), n + " mask");
            Assert.That(frames, Is.LessThan(20));
        }
        Assert.That(frames, Is.InRange(7, 9), "about 120 ms at 60 frames a second");
        Assert.That(l.scaleX, Is.EqualTo(to), "exactly the step's scale");
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps - 1));
        // the step's tooltip offsets (the settle ran the tiles as the instant step does)
        var (tile, _) = TileAndCell(h, Tria);
        var hit = (AsDisplayObject)h.Get(tile, "m_hitarea");
        Assert.That(Rt.ToNumber(h.Get(h.Get(hit, "_tooltipData"), "offsetX")), Is.EqualTo(WorldMapZoom.TooltipOffset(hit.width, to)));
        double x = z.X;
        for (int i = 0; i < 10; i++) { advance(1 / 60.0); c.Process(); }
        Assert.That((z.Scale, z.X), Is.EqualTo((to, x)), "after the glide the view stays");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A notch mid-glide starts the next glide from where the layers are (no jump), the steps add up, and the
    /// glide ends on the last notch's step; a notch back to the scale it is at is that step at once.</summary>
    [Test]
    [GameData]
    public void ANotchMidGlideGoesOnFromWhereItIs()
    {
        var (h, c, rt, advance) = LoadGliding();
        var z = c.Zoom;
        var l = Layer(h);
        z.StepBy(-1);
        advance(0.04); c.Process();
        double s1 = l.scaleX, x1 = l.x, y1 = l.y;
        Assert.That(s1, Is.LessThan(1).And.GreaterThan(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 1)));
        z.StepBy(-1);
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps - 2), "the second notch goes on from the first's step");
        Assert.That((l.scaleX, l.x, l.y), Is.EqualTo((s1, x1, y1)), "the notch itself moves nothing");
        c.Process();    // the same moment: the new glide's start is where the old one was
        Assert.That(l.scaleX, Is.EqualTo(s1).Within(1e-12));
        Assert.That(l.x, Is.EqualTo(x1).Within(1e-9));
        Assert.That(l.y, Is.EqualTo(y1).Within(1e-9));
        advance(0.02); c.Process();
        Assert.That(l.scaleX, Is.LessThan(s1), "on toward the new step");
        advance(WorldMapZoom.GlideSeconds); c.Process();
        Assert.That(z.Gliding, Is.False);
        Assert.That(l.scaleX, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 2)));

        // wheel many notches fast: the glide runs to the last one's step, the ends hold
        for (int i = 0; i < 30; i++) { z.StepBy(-1); advance(0.01); c.Process(); }
        Assert.That(z.Step, Is.EqualTo(0));
        advance(1); c.Process();
        Assert.That(l.scaleX, Is.EqualTo(WorldMapZoom.MinScale));

        // a notch in and straight back out before a frame: back at the step it is at, no glide
        z.StepBy(1);
        Assert.That(z.Gliding, Is.True);
        z.StepBy(-1);
        Assert.That(z.Gliding, Is.False);
        Assert.That((z.Step, l.scaleX), Is.EqualTo((0, WorldMapZoom.MinScale)));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The option off is the instant step (the layers at the step in the call); turned off mid-glide the glide
    /// ends at its step.</summary>
    [Test]
    [GameData]
    public void WithTheOptionOffAStepIsInstant()
    {
        var (h, c, rt, advance) = LoadGliding();
        var z = c.Zoom;
        var l = Layer(h);
        z.StepBy(-1);
        advance(0.03); c.Process();
        Assert.That(z.Gliding, Is.True);
        c.ZoomGlide = false;
        Assert.That(z.Glide, Is.False, "the controller hands the change to the open view");
        Assert.That(z.Gliding, Is.False);
        Assert.That(l.scaleX, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 1)), "ended at its step");
        z.StepBy(-1);
        Assert.That(z.Gliding, Is.False);
        Assert.That(l.scaleX, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 2)), "the step in the call");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>resetSelect mid-glide (a world change): the movie's zoom() restores the open view and the glide stops
    /// there.</summary>
    [Test]
    [GameData]
    public void TheMoviesZoomMidGlideWins()
    {
        var (h, c, rt, advance) = LoadGliding();
        var z = c.Zoom;
        for (int i = 0; i < 3; i++) z.StepBy(-1);
        advance(0.03); c.Process();
        Assert.That(z.Scale, Is.LessThan(1));
        h.Invoke("resetSelect");
        h.Player.Tick();
        advance(0.02); c.Process();
        Assert.That(z.Gliding, Is.False, "the movie's scale stands");
        for (int i = 0; i < 10; i++) { advance(0.02); c.Process(); }
        foreach (var n in ZoomLayers)
        {
            var l = Layer(h, n);
            Assert.That(l.scaleX, Is.EqualTo(1.0), n);
            Assert.That(l.mask.scaleX, Is.EqualTo(1.0), n + " mask");
        }
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The locate button mid-glide: the glide ends at its step, then the field shows where the open state shows
    /// it at that step (as after an instant step).</summary>
    [Test]
    [GameData]
    public void LocateMidGlideEndsTheGlideFirst()
    {
        var (h, c, rt, advance) = LoadGliding();
        var z = c.Zoom;
        var l = Layer(h);
        z.StepBy(-1); z.StepBy(-1);
        advance(0.03); c.Process();
        c.LocateMe();
        Assert.That(z.Gliding, Is.False);
        Assert.That(l.scaleX, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 2)));
        double x = l.x, y = l.y;

        // the same through instant steps
        var (h2, c2, _) = Load();
        c2.Zoom.StepBy(-1); c2.Zoom.StepBy(-1);
        c2.LocateMe();
        Assert.That(Layer(h2).x, Is.EqualTo(x).Within(1e-9));
        Assert.That(Layer(h2).y, Is.EqualTo(y).Within(1e-9));
        advance(1); c.Process();
        Assert.That((l.x, l.y), Is.EqualTo((x, y)), "nothing left of the glide");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A drag across a glide: the layers follow the cursor while the scale glides, and the drag goes on from the
    /// step's view when the glide ends (no jump back to where the drag started).</summary>
    [Test]
    [GameData]
    public void ADragAcrossAGlideFollowsTheCursor()
    {
        var (h, c, rt, advance) = LoadGliding();
        var p = h.Player;
        var z = c.Zoom;
        z.StepTo(WorldMapZoom.Steps / 2, 649.5, 568.5);
        advance(1); c.Process();
        c.LocateMe();
        var (tile, _) = TileAndCell(h, Tria);
        var at = HitPoint(h, (AsDisplayObject)h.Get(tile, "m_hitarea"));
        Assert.That(at, Is.Not.Null);
        p.MouseMove(at.Value.X, at.Value.Y);
        p.MouseButton(true); p.Tick();
        Assert.That(z.Dragging, Is.True);
        double s0 = z.Scale, x0 = z.X, y0 = z.Y;
        const double cx = WorldMapZoom.MaskX + WorldMapZoom.MaskWidth * 0.5, cy = WorldMapZoom.MaskY + WorldMapZoom.MaskHeight * 0.5;
        z.StepBy(1);
        advance(0.03); c.Process();
        p.MouseMove(at.Value.X + 30, at.Value.Y + 20); p.Tick();
        advance(0.02); c.Process();
        double s = z.Scale;
        Assert.That(z.X, Is.EqualTo(cx + 30 - (cx - x0) / s0 * s).Within(1e-6), "mid-glide: the centre's map point, moved with the cursor");
        Assert.That(z.Y, Is.EqualTo(cy + 20 - (cy - y0) / s0 * s).Within(1e-6));
        advance(1); c.Process();
        double s1 = WorldMapZoom.ScaleAt(WorldMapZoom.Steps / 2 + 1);
        Assert.That(z.Scale, Is.EqualTo(s1));
        double x1 = cx + 30 - (cx - x0) / s0 * s1, y1 = cy + 20 - (cy - y0) / s0 * s1;
        Assert.That(z.X, Is.EqualTo(x1).Within(1e-6));
        Assert.That(z.Y, Is.EqualTo(y1).Within(1e-6));
        p.MouseMove(at.Value.X + 40, at.Value.Y + 25); p.Tick();
        Assert.That(z.X, Is.EqualTo(x1 + 10).Within(1e-6), "the drag goes on from the step's view");
        Assert.That(z.Y, Is.EqualTo(y1 + 5).Within(1e-6));
        p.MouseButton(false); p.Tick();
        Assert.That(z.Dragging, Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A glide's frames between set the layers' members only: they allocate nothing and cost far less than a
    /// step (the icon tiles are set once, on the last frame); the idle pass after a glide allocates nothing.</summary>
    [Test]
    [GameData]
    public void AGlideFrameAllocatesNothing()
    {
        var (h, c, rt, advance) = LoadGliding();
        var z = c.Zoom;
        z.StepTo(WorldMapZoom.Steps / 2, 649.5, 568.5);
        advance(1); c.Process();
        long bytes = 0;
        int frames = 0;
        var sw = new Stopwatch();
        for (int run = 0; run < 40; run++)
        {
            z.StepBy(run % 2 == 0 ? -1 : 1);
            for (int i = 0; i < 6; i++)
            {
                advance(0.015);
                // alloc-window: one glide frame, summed over the frames of 40 glides (a glide ends at its own time, so it is not run again)
                long b = GC.GetAllocatedBytesForCurrentThread();
                sw.Start();
                c.Process();
                sw.Stop();
                b = GC.GetAllocatedBytesForCurrentThread() - b;
                Assert.That(z.Gliding, Is.True);
                if (run >= 2) { bytes += b; frames++; }
            }
            advance(1); c.Process();
            Assert.That(z.Gliding, Is.False);
        }
        TestContext.WriteLine($"glide frame: {sw.Elapsed.TotalMilliseconds * 1000 / (40 * 6):0.#} us, {bytes} bytes over {frames} frames");
        Assert.That(bytes, Is.Zero, "a glide frame allocates nothing");
        Assert.That(sw.Elapsed.TotalMilliseconds / (40 * 6), Is.LessThan(1), "a glide frame sets members only");

        for (int i = 0; i < 50; i++) c.Process();
        long idle = Alloc.Least(() => { for (int i = 0; i < 1000; i++) { advance(1 / 60.0); c.Process(); } });
        Assert.That(idle, Is.Zero, "the idle pass after a glide allocates nothing");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>What the view the map is drawn in was told: the text hold (As3View.HoldScale / ReleaseScale).</summary>
    sealed class HoldLog
    {
        public readonly List<AsDisplayObject> Held = new();
        public int Holds, Releases;
        public bool On => Held.Count > 0;
        public void Wire(WorldMapController k)
        {
            k.ZoomHoldScale = o => { Holds++; Held.Add(o); };
            k.ZoomReleaseScale = () => { Releases++; Held.Clear(); };
        }
    }

    static (UiHost, WorldMapController, Runtime, Func<double, double>, HoldLog) LoadHeld(bool glide = true)
    {
        var log = new HoldLog();
        var (h, c, rt) = Load(setup: k => { k.ZoomGlide = glide; log.Wire(k); });
        double now = 1000;
        c.Zoom.Clock = () => now;
        return (h, c, rt, dt => now += dt, log);
    }

    /// <summary>A glide holds the map's text at its screen scale from its first frame to its end: the four layers are
    /// held once when it starts, a notch mid-glide holds nothing more, the end releases once, and the next notch holds
    /// again. An instant step (the option off) and the idle frames never hold.</summary>
    [Test]
    [GameData]
    public void TheTextHoldRunsExactlyAsLongAsTheGlide()
    {
        var (h, c, rt, advance, log) = LoadHeld();
        var z = c.Zoom;
        for (int i = 0; i < 10; i++) { advance(1 / 60.0); c.Process(); }
        Assert.That(log.Holds + log.Releases, Is.Zero, "idle: no hold");
        z.StepBy(-1);
        Assert.That(log.On, Is.True, "the glide's start holds");
        Assert.That(log.Held, Is.EquivalentTo(ZoomLayers.Select(n => Layer(h, n))), "the four layers");
        advance(0.03); c.Process();
        z.StepBy(-1);
        advance(0.03); c.Process();
        Assert.That((log.Holds, log.Releases), Is.EqualTo((4, 0)), "a notch mid-glide keeps the one hold");
        while (z.Gliding) { advance(1 / 60.0); c.Process(); }
        Assert.That((log.On, log.Releases), Is.EqualTo((false, 1)), "the end releases once");
        Assert.That(z.Scale, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 2)), "released at the step's exact scale");
        z.StepBy(1);
        Assert.That((log.On, log.Holds), Is.EqualTo((true, 8)), "the next glide holds again");
        advance(1); c.Process();
        Assert.That((log.On, log.Releases), Is.EqualTo((false, 2)));

        var (_, c2, _, advance2, log2) = LoadHeld(glide: false);
        c2.Zoom.StepBy(-1); c2.Zoom.StepBy(-1); c2.Zoom.StepBy(1);
        for (int i = 0; i < 10; i++) { advance2(1 / 60.0); c2.Process(); }
        Assert.That(log2.Holds + log2.Releases, Is.Zero, "instant steps never hold");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Every way a glide ends releases the hold, once, before anything else can draw: its end (settle), a notch
    /// back to the scale it is at (cancel), the option turned off, the close, the close a field change makes, the movie
    /// unloaded without a close, the locate button, the movie's own zoom() (resetSelect, also before the glide's first
    /// frame), the world drawn again (a packet's BuildWorldTiles), and a drag across it (the glide goes on under the drag
    /// and releases at its end; a drag alone never holds).</summary>
    [TestCase("settle")]
    [TestCase("cancel")]
    [TestCase("option off")]
    [TestCase("close")]
    [TestCase("field change")]
    [TestCase("unload")]
    [TestCase("locate")]
    [TestCase("movie zoom")]
    [TestCase("movie zoom first")]
    [TestCase("world again")]
    [TestCase("drag")]
    [GameData]
    public void EveryWayAGlideEndsReleasesTheHold(string how)
    {
        var (h, c, rt, advance, log) = LoadHeld();
        var z = c.Zoom;
        var p = h.Player;
        if (how == "drag")
        {
            z.StepTo(WorldMapZoom.Steps / 2, 649.5, 568.5);
            advance(1); c.Process();
            c.LocateMe();
            log.Holds = log.Releases = 0;
            var (tile, _) = TileAndCell(h, Tria);
            var at = HitPoint(h, (AsDisplayObject)h.Get(tile, "m_hitarea"));
            Assert.That(at, Is.Not.Null);
            p.MouseMove(at.Value.X, at.Value.Y);
            p.MouseButton(true); p.Tick();
            p.MouseMove(at.Value.X + 30, at.Value.Y + 20); p.Tick();
            Assert.That(z.Dragging, Is.True);
            Assert.That(log.Holds, Is.Zero, "a drag alone does not hold");
            z.StepBy(1);
            Assert.That(log.On, Is.True);
            advance(0.03); c.Process();
            p.MouseMove(at.Value.X + 40, at.Value.Y + 25); p.Tick();
            p.MouseButton(false); p.Tick();
            Assert.That(z.Dragging, Is.False);
            advance(1); c.Process();
        }
        else
        {
            z.StepBy(-1);
            Assert.That(log.On, Is.True);
            if (how is not ("cancel" or "movie zoom first")) { advance(0.03); c.Process(); Assert.That(z.Gliding, Is.True); }
            switch (how)
            {
                case "settle": advance(1); c.Process(); break;
                case "cancel": z.StepBy(1); break;
                case "option off": c.ZoomGlide = false; break;
                case "close": c.Close(); break;
                case "field change": Assert.That(c.CloseAtSceneLeave(), Is.True); break;
                case "unload": h.Unload(); break;
                case "locate": c.LocateMe(); break;
                case "movie zoom":
                case "movie zoom first": h.Invoke("resetSelect"); p.Tick(); advance(0.02); c.Process(); break;
                case "world again": c.OnIconPacket(); break;
            }
        }
        Assert.That(z.Gliding, Is.False, how);
        Assert.That((log.On, log.Releases), Is.EqualTo((false, 1)), how + ": released once");
        if (how is "movie zoom" or "movie zoom first") Assert.That(z.Scale, Is.EqualTo(1.0), how + ": the movie's zoom() view stands");
        if (how is not ("close" or "field change" or "unload"))
        {
            for (int i = 0; i < 10; i++) { advance(1 / 60.0); c.Process(); }
            Assert.That(log.Releases, Is.EqualTo(1), how + ": nothing after");
            Assert.That(z.Scale, Is.EqualTo(WorldMapZoom.ScaleAt(z.Step)), how + ": on a step");
        }
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The movie's zoom() (resetSelect) during a glide, then a settle (the locate button, the option off, a
    /// world rebuild's focus): zoom()'s view stands, the glide does not put its step back over it.</summary>
    [TestCase("settle")]
    [TestCase("locate")]
    [TestCase("option off")]
    [GameData]
    public void TheMovieZoomBeforeASettleStands(string how)
    {
        var (h, c, rt, advance, log) = LoadHeld();
        var z = c.Zoom;
        var p = h.Player;
        z.StepBy(-1);
        advance(0.03); c.Process();
        Assert.That(z.Gliding, Is.True);
        h.Invoke("resetSelect"); p.Tick();
        double x = z.X, y = z.Y;
        switch (how)
        {
            case "settle": z.Settle(); break;
            case "locate": c.LocateMe(); break;
            case "option off": c.ZoomGlide = false; break;
        }
        Assert.That(z.Gliding, Is.False, how);
        Assert.That((log.On, log.Releases), Is.EqualTo((false, 1)), how + ": released once");
        Assert.That(z.Scale, Is.EqualTo(1.0), how + ": zoom()'s scale, not the glide's step");
        if (how != "locate")
        {
            Assert.That(z.X, Is.EqualTo(x), how);
            Assert.That(z.Y, Is.EqualTo(y), how);
        }
        for (int i = 0; i < 10; i++) { advance(1 / 60.0); c.Process(); }
        Assert.That(z.Scale, Is.EqualTo(1.0), how + ": still");
        Assert.That(log.Releases, Is.EqualTo(1), how + ": nothing after");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A drag, a notch and a notch back before the glide drew a frame (the glide ends where it started): the drag
    /// goes on from where the layers are, not from where it started.</summary>
    [Test]
    [GameData]
    public void ANotchBackMidDragKeepsTheDragWhereTheLayersAre()
    {
        var (h, c, rt, advance) = LoadGliding();
        var p = h.Player;
        var z = c.Zoom;
        z.StepTo(WorldMapZoom.Steps / 2, 649.5, 568.5);
        advance(1); c.Process();
        c.LocateMe();
        var (tile, _) = TileAndCell(h, Tria);
        var at = HitPoint(h, (AsDisplayObject)h.Get(tile, "m_hitarea"));
        Assert.That(at, Is.Not.Null);
        p.MouseMove(at.Value.X, at.Value.Y);
        p.MouseButton(true); p.Tick();
        p.MouseMove(at.Value.X + 30, at.Value.Y + 20); p.Tick();
        Assert.That(z.Dragging, Is.True);
        double x0 = z.X, y0 = z.Y, s0 = z.Scale;
        int step = z.Step;
        z.StepBy(1);
        Assert.That(z.Gliding, Is.True);
        z.StepBy(-1);
        Assert.That(z.Gliding, Is.False, "back to the scale it is at");
        Assert.That((z.Scale, z.Step), Is.EqualTo((s0, step)));
        p.MouseMove(at.Value.X + 40, at.Value.Y + 25); p.Tick();
        Assert.That(z.X, Is.EqualTo(x0 + 10).Within(1e-6), "the drag goes on from where the layers are");
        Assert.That(z.Y, Is.EqualTo(y0 + 5).Within(1e-6));
        p.MouseButton(false); p.Tick();
        Assert.That(rt.Errors, Is.Empty);
    }
}
