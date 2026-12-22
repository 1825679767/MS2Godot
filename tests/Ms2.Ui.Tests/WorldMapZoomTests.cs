using System.Diagnostics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The world map's zoom steps and view math (GitHub issue #177): both of the movie's two levels are steps of the
/// range and the bounds and masks are the movie's at those two scales.</summary>
public class WorldMapZoomMathTests
{
    [Test]
    public void TheEndsAreTheMoviesTwoLevels()
    {
        Assert.That(WorldMapZoom.ScaleAt(0), Is.EqualTo(0.5), "zoomout()'s scale (fn_2325)");
        Assert.That(WorldMapZoom.ScaleAt(WorldMapZoom.Steps), Is.EqualTo(1.0), "zoom()'s scale (fn_2327), the open state");
        Assert.That(WorldMapZoom.ScaleAt(-3), Is.EqualTo(0.5));
        Assert.That(WorldMapZoom.ScaleAt(WorldMapZoom.Steps + 3), Is.EqualTo(1.0));
        Assert.That(WorldMapZoom.Steps, Is.GreaterThanOrEqualTo(8), "many steps, not two");
    }

    [Test]
    public void StepsGrowByOneRatioAndRoundTrip()
    {
        double ratio = WorldMapZoom.ScaleAt(1) / WorldMapZoom.ScaleAt(0);
        for (int i = 0; i <= WorldMapZoom.Steps; i++)
        {
            Assert.That(WorldMapZoom.StepOf(WorldMapZoom.ScaleAt(i)), Is.EqualTo(i));
            if (i > 0) Assert.That(WorldMapZoom.ScaleAt(i) / WorldMapZoom.ScaleAt(i - 1), Is.EqualTo(ratio).Within(1e-12), $"step {i}");
        }
        Assert.That(WorldMapZoom.StepOf(0.25), Is.EqualTo(0));
        Assert.That(WorldMapZoom.StepOf(2), Is.EqualTo(WorldMapZoom.Steps));
    }

    [Test]
    public void TheWheelMovesOneStepAndStopsAtTheEnds()
    {
        Assert.That(WorldMapZoom.WheelStep(10, -1), Is.EqualTo(9), "handleScroll: delta < 0 zooms out, here by one step");
        Assert.That(WorldMapZoom.WheelStep(10, -3), Is.EqualTo(9), "one step per notch whatever the delta");
        Assert.That(WorldMapZoom.WheelStep(4, 2), Is.EqualTo(5));
        Assert.That(WorldMapZoom.WheelStep(0, -1), Is.EqualTo(0));
        Assert.That(WorldMapZoom.WheelStep(10, 1), Is.EqualTo(10));
        Assert.That(WorldMapZoom.WheelStep(6, 0), Is.EqualTo(6));
    }

    /// <summary>moveCanvas: offset in [-(mapWidth - InitialStartX) * k, 0], k = 1 zoomed in and 0.25 zoomed out.</summary>
    [Test]
    public void TheBoundsAreMoveCanvasAtBothEnds()
    {
        const double w = 4665, start = WorldMapZoom.StartX;
        Assert.That(WorldMapZoom.PanFactor(1), Is.EqualTo(1));
        Assert.That(WorldMapZoom.PanFactor(0.5), Is.EqualTo(0.25));
        Assert.That(WorldMapZoom.Clamp(-99999, w, start, 1), Is.EqualTo(-(w - start)));
        Assert.That(WorldMapZoom.Clamp(-99999, w, start, 0.5), Is.EqualTo(-(w - start) * 0.25));
        Assert.That(WorldMapZoom.Clamp(50, w, start, 0.7), Is.EqualTo(0));
        Assert.That(WorldMapZoom.Clamp(-100, w, start, 0.7), Is.EqualTo(-100));
        double prev = 0;
        for (int i = 0; i <= WorldMapZoom.Steps; i++)
        {
            double min = WorldMapZoom.Clamp(double.MinValue, w, start, WorldMapZoom.ScaleAt(i));
            Assert.That(min, Is.LessThan(prev), $"the pan range grows with the scale (step {i})");
            prev = min;
        }
        Assert.That(WorldMapZoom.Pans(600, 900), Is.False, "a map narrower than InitialStartX does not move");
        Assert.That(WorldMapZoom.Pans(900, 500), Is.False);
        Assert.That(WorldMapZoom.Pans(615.5, 568.5), Is.True);
    }

    [Test]
    public void TheAnchorPointStaysPut()
    {
        foreach (var (point, offset, from, to) in new[] { (640.0, -1750.0, 1.0, 0.933), (17.0, -20.0, 0.6, 0.8), (900.0, 0.0, 0.5, 1.0) })
        {
            double mapUnit = (point - offset) / from;
            double next = WorldMapZoom.Anchor(point, offset, from, to);
            Assert.That(next + mapUnit * to, Is.EqualTo(point).Within(1e-9));
        }
        Assert.That(WorldMapZoom.CentreX(-300, 1, 0.5) + (WorldMapZoom.MaskX + WorldMapZoom.MaskWidth / 2 + 300) * 0.5,
                    Is.EqualTo(WorldMapZoom.MaskX + WorldMapZoom.MaskWidth / 2).Within(1e-9));
        Assert.That(WorldMapZoom.CentreY(-300, 1, 0.5) + (WorldMapZoom.MaskY + WorldMapZoom.MaskHeight / 2 + 300) * 0.5,
                    Is.EqualTo(WorldMapZoom.MaskY + WorldMapZoom.MaskHeight / 2).Within(1e-9));
    }

    /// <summary>fn_2325 / fn_2327 / fn_2357: the mask at scale 2 and -x * 2 zoomed out, 1 and -x zoomed in; at every scale it
    /// covers the same rectangle of the layers' parent.</summary>
    [Test]
    public void TheMaskStaysOnTheSameRectangle()
    {
        Assert.That(WorldMapZoom.MaskScale(0.5), Is.EqualTo(2));
        Assert.That(WorldMapZoom.MaskScale(1), Is.EqualTo(1));
        Assert.That(WorldMapZoom.MaskOffset(-300, 0.5), Is.EqualTo(600));
        Assert.That(WorldMapZoom.MaskOffset(-300, 1), Is.EqualTo(300));
        for (int i = 0; i <= WorldMapZoom.Steps; i++)
        {
            double s = WorldMapZoom.ScaleAt(i), x = -123.25 * i;
            // the mask's own point px lands at x + s * (mask.x + mask.scale * px) = px
            Assert.That(x + s * (WorldMapZoom.MaskOffset(x, s) + WorldMapZoom.MaskScale(s) * WorldMapZoom.MaskX), Is.EqualTo(WorldMapZoom.MaskX).Within(1e-9));
        }
    }

    /// <summary>IconTile.adjustZoom: 0 zoomed in, -(width * 0.25) zoomed out (int as adjustTooltipOffset takes it).</summary>
    [Test]
    public void TooltipOffsetsAreAdjustZoomsAtTheEnds()
    {
        Assert.That(WorldMapZoom.TooltipOffset(97, 1), Is.EqualTo(0));
        Assert.That(WorldMapZoom.TooltipOffset(97, 0.5), Is.EqualTo((int)-(97 * 0.25)));
        Assert.That(WorldMapZoom.TooltipOffset(97, 0.75), Is.EqualTo((int)-(97 * 0.125)));
    }

    /// <summary>setInitalGrid's offset -delta at scale 1; at any scale the field's centre on the same point.</summary>
    [Test]
    public void FocusIsSetInitalGridAtScaleOneAndKeepsTheCentre()
    {
        const double delta = 2365, focus = 465 + 200;
        Assert.That(WorldMapZoom.Focus(delta, focus, 1), Is.EqualTo(-delta));
        foreach (var s in new[] { 0.5, 0.62, 0.81 })
            Assert.That(WorldMapZoom.Focus(delta, focus, s) + s * (delta + focus), Is.EqualTo(focus).Within(1e-9));
    }
}

/// <summary>GitHub issue #177 on the movie: the wheel steps, the sweep keeps every layer, mask, icon and hit area on its
/// cell, the drag stays inside the bounds, and the locate button brings the player's field back.</summary>
public partial class WorldMapTests
{
    static readonly string[] ZoomLayers = { "m_worldmap", "m_shadow", "m_iconmap", "m_cloud" };

    static AsDisplayObject Layer(UiHost h, string name = "m_worldmap") => (AsDisplayObject)h.Get(h.Entity, name);

    /// <summary>The icon tile of a field (m_iconmap) and its map cell (m_worldmap at the same index, as createMap adds them).</summary>
    static (AsContainer Tile, AsDisplayObject Cell) TileAndCell(UiHost h, uint field)
    {
        var icons = (AsContainer)Layer(h, "m_iconmap");
        var cells = (AsContainer)Layer(h);
        for (int i = 1; i < icons.numChildren; i++)
            if (icons.getChildAt(i) is AsContainer t && Rt.ToNumber(h.Get(t, "m_fieldSN")) == field)
                return (t, i < cells.numChildren ? cells.getChildAt(i) : null);
        return (null, null);
    }

    /// <summary>A stage point whose mouse target is <paramref name="o"/> or inside it.</summary>
    static (double X, double Y)? HitPoint(UiHost h, AsDisplayObject o)
    {
        var b = o.GetBounds(null);
        for (double y = Math.Max(b.Y, 0) + 1; y < Math.Min(b.Y + b.H, 720); y += 2)
            for (double x = Math.Max(b.X, 0) + 1; x < Math.Min(b.X + b.W, 1280); x += 2)
                if (Hits(h, x, y, o)) return (x, y);
        return null;
    }

    static bool Hits(UiHost h, double x, double y, AsDisplayObject o)
    {
        for (var t = (AsDisplayObject)h.Player.MouseTarget(x, y); t != null; t = t.Parent)
            if (t == o) return true;
        return false;
    }

    static double ZoomMin(UiHost h, bool y, double s)
    {
        double extent = Rt.ToNumber(h.Get(h.Entity, y ? "m_mapHeight" : "m_mapWidth"));
        return -((extent - (y ? WorldMapZoom.StartY : WorldMapZoom.StartX)) * s * s);
    }

    /// <summary>One wheel notch out is one step (the movie's handleScroll jumped to 0.5), the map point under the cursor
    /// stays under it; a notch in goes back.</summary>
    [Test]
    [GameData]
    public void TheWheelStepsOneLevelAboutTheCursor()
    {
        var (h, c, rt) = Load();
        var p = h.Player;
        var e = (AsDisplayObject)h.Entity;
        var l = Layer(h);
        Assert.That(l.scaleX, Is.EqualTo(1.0), "opens in the retail state");
        p.MouseMove(640, 400);
        double mx = e.mouseX, my = e.mouseY;
        double ux = (mx - l.x) / l.scaleX, uy = (my - l.y) / l.scaleY;
        p.Wheel(-1); p.Tick();
        Assert.That(l.scaleX, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 1)).Within(1e-12), "one step down, not zoomout's 0.5");
        Assert.That(l.x + ux * l.scaleX, Is.EqualTo(mx).Within(1e-6), "the map point under the cursor stays (x)");
        Assert.That(l.y + uy * l.scaleY, Is.EqualTo(my).Within(1e-6), "the map point under the cursor stays (y)");
        for (int i = 0; i < 3; i++) { p.Wheel(-1); p.Tick(); }
        Assert.That(c.Zoom.Step, Is.EqualTo(WorldMapZoom.Steps - 4));
        for (int i = 0; i < 4; i++) { p.Wheel(1); p.Tick(); }
        Assert.That(l.scaleX, Is.EqualTo(1.0));
        Assert.That(l.x + ux, Is.EqualTo(mx).Within(1e-6), "back at scale 1 the same point is under the cursor");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// The seam test: from the player's field, max -> min -> max one step at a time about the view centre. At every step
    /// the four layers share one scale and offset, each mask covers the view rectangle, the offset is inside moveCanvas's
    /// bounds for that scale, every icon tile keeps its offset to its map cell in map units, the point on the field's
    /// hit area found at scale 1 (in map units) still hits the field's tile, and the hit area's tooltip offset is that
    /// scale's.
    /// </summary>
    [Test]
    [GameData]
    public void TheZoomSweepKeepsEveryLayerIconAndHitAreaOnItsCell()
    {
        var (h, c, rt) = Load();
        var z = c.Zoom;
        Assert.That(z?.Attached, Is.True);
        var e = (AsDisplayObject)h.Entity;
        var layers = ZoomLayers.Select(n => Layer(h, n)).ToArray();
        c.LocateMe();
        var (tile, cell) = TileAndCell(h, Tria);
        Assert.That(tile, Is.Not.Null, "Tria's icon tile");
        Assert.That(cell, Is.Not.Null, "Tria's map cell");
        var hit = (AsDisplayObject)h.Get(tile, "m_hitarea");
        var start = HitPoint(h, hit);
        Assert.That(start, Is.Not.Null, "a point on Tria's hit area at scale 1");
        var (ux, uy) = layers[0].GlobalToLocal(start.Value.X, start.Value.Y);

        // every icon tile against its cell, in map units
        var icons = (AsContainer)layers[2];
        var cells = (AsContainer)layers[0];
        int n = Math.Min(icons.numChildren, cells.numChildren);
        var baseOff = new (double, double)?[n];
        (double, double)? Off(int i, double s)
        {
            // the icon tile's origin against the cell's, on screen (a cell's image is not loaded in a test, and the tile's
            // drawn bounds move with its own bobbing marks): the icons are the tile's children, so they scale with it
            if (icons.getChildAt(i) is not { } t || h.Get(t, "m_fieldSN") is null || cells.getChildAt(i) is not { } k) return null;
            var (tx, ty) = t.LocalToGlobal(0, 0);
            var (kx, ky) = k.LocalToGlobal(0, 0);
            return ((tx - kx) / s, (ty - ky) / s);
        }
        for (int i = 1; i < n; i++) baseOff[i] = Off(i, 1);
        int pairs = baseOff.Count(o => o != null);
        Assert.That(pairs, Is.GreaterThan(30), "icon tiles with cells");

        var bad = new List<string>();
        double worstIcon = 0, worstMask = 0;
        string worstAt = "";
        int hits = 0, checkedSteps = 0;
        void Check(string when)
        {
            checkedSteps++;
            double s = layers[0].scaleX, x = layers[0].x, y = layers[0].y;
            foreach (var l in layers)
            {
                if (l.scaleX != s || l.scaleY != s || l.x != x || l.y != y) bad.Add($"{when}: {l.name} at {l.scaleX},{l.x},{l.y} not {s},{x},{y}");
                var mb = l.mask.GetBounds(e);
                worstMask = Math.Max(worstMask, Math.Max(Math.Max(Math.Abs(mb.X - WorldMapZoom.MaskX), Math.Abs(mb.Y - WorldMapZoom.MaskY)),
                                                         Math.Max(Math.Abs(mb.W - WorldMapZoom.MaskWidth), Math.Abs(mb.H - WorldMapZoom.MaskHeight))));
            }
            if (x > 0 || x < ZoomMin(h, false, s) - 1e-9 || y > 0 || y < ZoomMin(h, true, s) - 1e-9) bad.Add($"{when}: offset {x},{y} out of bounds at {s}");
            for (int i = 1; i < n; i++)
                if (baseOff[i] is { } b0 && Off(i, s) is { } b)
                {
                    double d = Math.Max(Math.Abs(b.Item1 - b0.Item1), Math.Abs(b.Item2 - b0.Item2));
                    if (d > worstIcon) { worstIcon = d; worstAt = $"{when} tile {i} sn {h.Get(icons.getChildAt(i), "m_fieldSN")} {b0} -> {b}"; }
                }
            var (gx, gy) = layers[0].LocalToGlobal(ux, uy);
            if (Hits(h, gx, gy, tile)) hits++;
            else bad.Add($"{when}: ({gx:0.#},{gy:0.#}) misses Tria's tile");
            double want = s >= 1 ? 0 : WorldMapZoom.TooltipOffset(hit.width, s);
            double got = Rt.ToNumber(h.Get(h.Get(hit, "_tooltipData"), "offsetX"));
            if (got != want) bad.Add($"{when}: tooltip offset {got} not {want}");
            TestContext.WriteLine($"{when}: step {z.Step} scale {s:0.####} offset {x:0.##},{y:0.##} hit ({gx:0.#},{gy:0.#}) tooltip {got}");
        }
        Check("open");
        for (int i = 0; i < WorldMapZoom.Steps; i++) { z.StepBy(-1); h.Player.Tick(); c.Process(); Check($"out {i + 1}"); }
        Assert.That(z.Scale, Is.EqualTo(WorldMapZoom.MinScale));
        for (int i = 0; i < WorldMapZoom.Steps; i++) { z.StepBy(1); h.Player.Tick(); c.Process(); Check($"in {i + 1}"); }
        Assert.That(z.Scale, Is.EqualTo(WorldMapZoom.MaxScale));
        TestContext.WriteLine($"steps {checkedSteps}, icon/cell pairs {pairs}, worst icon-vs-cell drift {worstIcon:g4} map units ({worstAt}), worst mask edge {worstMask:g4}, hits {hits}/{checkedSteps}");
        Assert.That(worstIcon, Is.LessThan(1e-6), "every icon tile keeps its offset to its cell in map units");
        Assert.That(worstMask, Is.LessThan(1e-6), "each mask covers the view rectangle");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The cost of a zoom step (both directions about the view centre, every icon tile's tooltip offsets).</summary>
    [Test]
    [GameData]
    public void AZoomStepCosts()
    {
        var (h, c, rt) = Load();
        var z = c.Zoom;
        Assert.That(z.Attached, Is.True);
        for (int i = 0; i < 20; i++) z.StepBy(i % 10 < 5 ? -1 : 1);
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps));
        z.StepBy(-1);
        Assert.That(Layer(h).scaleX, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 1)), "a step moves the layers");
        z.StepBy(1);
        const int runs = 200;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < runs; i++) z.StepBy(i % 10 < 5 ? -1 : 1);
        sw.Stop();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        TestContext.WriteLine($"zoom step: {sw.Elapsed.TotalMilliseconds / runs:0.###} ms, {bytes / runs} bytes ({((AsContainer)Layer(h, "m_iconmap")).numChildren - 1} icon tiles)");
        Assert.That(sw.Elapsed.TotalMilliseconds / runs, Is.LessThan(16), "a step inside a frame");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A drag at a scale between the two: moves the layers by the mouse's move, stops at 0 and at that scale's
    /// moveCanvas bound, ends on the mouse up; a drag move allocates nothing.</summary>
    [Test]
    [GameData]
    public void TheDragStaysInsideTheBoundsAtAScaleBetween()
    {
        var (h, c, rt) = Load();
        var p = h.Player;
        var z = c.Zoom;
        z.StepTo(WorldMapZoom.Steps / 2, 649.5, 568.5);
        c.LocateMe();
        double s = z.Scale;
        Assert.That(s, Is.GreaterThan(WorldMapZoom.MinScale).And.LessThan(WorldMapZoom.MaxScale));
        var (tile, _) = TileAndCell(h, Tria);
        var at = HitPoint(h, (AsDisplayObject)h.Get(tile, "m_hitarea"));
        Assert.That(at, Is.Not.Null);
        double x0 = z.X, y0 = z.Y;
        p.MouseMove(at.Value.X, at.Value.Y);
        p.MouseButton(true); p.Tick();
        Assert.That(z.Dragging, Is.True, "a mouse down on an icon tile starts a drag");
        p.MouseMove(at.Value.X + 30, at.Value.Y + 20); p.Tick();
        Assert.That(z.X, Is.EqualTo(x0 + 30).Within(1e-9));
        Assert.That(z.Y, Is.EqualTo(y0 + 20).Within(1e-9));

        // far each way (the listener's own move, the cursor anywhere): 0 and that scale's bound
        p.MouseMove(at.Value.X + 9000, at.Value.Y + 9000); z.OnMove(null);
        Assert.That((z.X, z.Y), Is.EqualTo((0.0, 0.0)));
        p.MouseMove(at.Value.X - 9000, at.Value.Y - 9000); z.OnMove(null);
        Assert.That(z.X, Is.EqualTo(ZoomMin(h, false, s)).Within(1e-9));
        Assert.That(z.Y, Is.EqualTo(ZoomMin(h, true, s)).Within(1e-9));
        Assert.That(Layer(h, "m_cloud").x, Is.EqualTo(z.X), "every layer");

        p.MouseMove(at.Value.X + 5, at.Value.Y + 5);
        for (int i = 0; i < 50; i++) z.OnMove(null);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) z.OnMove(null);
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        TestContext.WriteLine($"drag move: {bytes} bytes over 1000");
        Assert.That(bytes, Is.Zero, "a drag move allocates nothing");

        p.MouseButton(false); p.Tick();
        Assert.That(z.Dragging, Is.False, "the mouse up ends the drag");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The locate button: the own-position icon's pin under the settings button, inside the view; clicked after a
    /// drag, the view is the open state's again (setInitalPos for the player's field at scale 1).</summary>
    [Test]
    [GameData]
    public void TheLocateButtonBringsBackTheOpenView()
    {
        var (h, c, rt) = Load();
        var p = h.Player;
        var z = c.Zoom;
        var e = (AsDisplayObject)h.Entity;
        double x0 = z.X, y0 = z.Y;
        var button = c.LocateButton;
        Assert.That(button, Is.Not.Null, "worldmapicon_mypc made");
        var bb = button.GetBounds(e);
        var sb = ((AsDisplayObject)h.Get(e, "m_settingBtn")).GetBounds(e);
        TestContext.WriteLine($"locate {bb.X:0.#},{bb.Y:0.#} {bb.W:0.#}x{bb.H:0.#}; settings {sb.X},{sb.Y} {sb.W}x{sb.H}");
        Assert.That(bb.Y, Is.GreaterThanOrEqualTo(sb.Y + sb.H), "under the settings button");
        Assert.That(bb.X + bb.W / 2, Is.EqualTo(sb.X + sb.W / 2).Within(1e-6), "on its column");
        Assert.That(bb.H, Is.LessThan(sb.H * 1.5), "about the settings button's size");

        var (tile, _) = TileAndCell(h, Tria);
        var at = HitPoint(h, (AsDisplayObject)h.Get(tile, "m_hitarea"));
        p.MouseMove(at.Value.X, at.Value.Y);
        p.MouseButton(true); p.Tick();
        p.MouseMove(at.Value.X + 120, at.Value.Y - 80); p.Tick();
        p.MouseButton(false); p.Tick();
        Assert.That(z.X, Is.Not.EqualTo(x0), "dragged away");

        var bp = HitPoint(h, button);
        Assert.That(bp, Is.Not.Null, "the button takes the mouse");
        p.Click(bp.Value.X, bp.Value.Y); p.Tick();
        Assert.That((z.X, z.Y), Is.EqualTo((x0, y0)), "the open state's view of the player's field");
        Assert.That(z.Scale, Is.EqualTo(1.0));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Locate at a scale between the two: the field's centre comes to the point the open state shows it at.</summary>
    [Test]
    [GameData]
    public void LocateBetweenScalesPutsTheFieldWhereTheOpenStateShowsIt()
    {
        var (h, c, rt) = Load();
        var z = c.Zoom;
        Assert.That(z.Attached, Is.True);
        var t = c.LocateTile();
        var k = rt.GetClass("scaleform.ms2.controls.dialog.WorldMap.WorldMapConstant");
        double Canvas(string f, int x, int y, int zz) => Rt.ToNumber(h.Invoke(k, f, x, y, zz, t.Size));
        double fx = Canvas("getCanvasX", t.X, t.Y, t.Z) + WorldMapZoomView.TileHalfW * t.Size;
        double fy = Canvas("getCanvasY", t.X, t.Y, t.Z) + WorldMapZoomView.TileHalfH * t.Size;
        double cx = z.X + fx, cy = z.Y + fy;
        foreach (int step in new[] { 7, 3, 0 })
        {
            z.StepTo(step, 100, 900);
            Assert.That(z.Step, Is.EqualTo(step));
            c.LocateMe();
            double s = z.Scale;
            Assert.That(Layer(h).scaleX, Is.EqualTo(s), $"step {step} on the layers");
            TestContext.WriteLine($"step {step}: field centre at {z.X + s * fx:0.##},{z.Y + s * fy:0.##} (open {cx},{cy})");
            Assert.That(z.X + s * fx, Is.EqualTo(cx).Within(s), $"step {step} x (setInitalGrid's int offset)");
            Assert.That(z.Y + s * fy, Is.EqualTo(cy).Within(s), $"step {step} y");
        }
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A child map (no tile of its own) locates its parent field, the field the open state focuses.</summary>
    [Test]
    [GameData]
    public void AChildMapLocatesItsParentField()
    {
        Packs();
        var child = meta.ParentFields.FirstOrDefault(kv => table.FindTile((uint)kv.Key) == null && table.FindTile((uint)kv.Value) != null);
        Assert.That(child.Key, Is.Not.Zero, "a child map with a parent on the world map");
        var (h, c, rt) = Load(fieldId: (uint)child.Key);
        Assert.That(c.LocateTile()?.FieldId, Is.EqualTo((uint)child.Value));
        Assert.That(c.SelectedWorld, Is.EqualTo(table.FindTile((uint)child.Value).World));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Locate from another world's page goes back to the player's world and field.</summary>
    [Test]
    [GameData]
    public void LocateFromAnotherWorldGoesBack()
    {
        var (h, c, rt) = Load();
        var z = c.Zoom;
        double x0 = z.X, y0 = z.Y;
        int home = c.SelectedWorld;
        int other = table.Worlds.Select(w => w.Key).First(w => w != home && table.WorldTiles(w).Any());
        Assert.That(c.OnCallback("onChangeWorld", new object[] { other }), Is.True);
        for (int i = 0; i < 4000 && c.QueuedTiles > 0; i++) c.Process();
        Assert.That(c.SelectedWorld, Is.EqualTo(other));
        c.LocateMe();
        for (int i = 0; i < 4000 && c.QueuedTiles > 0; i++) c.Process();
        Assert.That(c.SelectedWorld, Is.EqualTo(home));
        Assert.That((z.X, z.Y), Is.EqualTo((x0, y0)));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The movie's resetSelect (zoom()) still restores the open scale from a step between, masks included.</summary>
    [Test]
    [GameData]
    public void ResetSelectRestoresTheOpenScale()
    {
        var (h, c, rt) = Load();
        var z = c.Zoom;
        for (int i = 0; i < 4; i++) z.StepBy(-1);
        h.Invoke("resetSelect");
        h.Player.Tick(); c.Process();
        foreach (var n in ZoomLayers)
        {
            var l = Layer(h, n);
            Assert.That(l.scaleX, Is.EqualTo(1.0), n);
            Assert.That(l.mask.scaleX, Is.EqualTo(1.0), n + " mask");
        }
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A click on the player's field selects it at the smallest, a middle and the open scale (the movie's
    /// OnMouseClickTile through the hit area drawn at that scale).</summary>
    [Test]
    [GameData]
    public void AClickSelectsTheFieldAtThreeScales()
    {
        var (h, c, rt) = Load();
        var p = h.Player;
        var z = c.Zoom;
        // a second click within 300 ms is the tile's double click (onMouseClickTile sends OnCashTaxi): a second apart
        double now = 100000;
        p.Clock = () => now;
        foreach (int step in new[] { 0, WorldMapZoom.Steps / 2, WorldMapZoom.Steps })
        {
            now += 1000;
            z.StepTo(step, 649.5, 568.5);
            c.LocateMe();
            Assert.That(c.SelectedField, Is.Zero);
            var (tile, _) = TileAndCell(h, Tria);
            var at = HitPoint(h, (AsDisplayObject)h.Get(tile, "m_hitarea"));
            Assert.That(at, Is.Not.Null, $"step {step}: a point on the hit area");
            p.Click(at.Value.X, at.Value.Y); p.Tick();
            Assert.That(c.SelectedField, Is.EqualTo(Tria), $"step {step}");
            Assert.That(z.Dragging, Is.False);
        }
        Assert.That(rt.Errors, Is.Empty);
    }

    static string Tooltip(UiHost h, AsObject o) => h.Get(h.Get(o, "_tooltipData"), "text") as string;

    /// <summary>
    /// A close and an open again on the same controller (the HUD keeps it and makes a new movie): the zoom is the new
    /// movie's (a wheel notch is one step, not the movie's own jump to 0.5), the old one let go, and the locate button
    /// names the field of each open.
    /// </summary>
    [Test]
    [GameData]
    public void AReopenZoomsTheNewMovieAndNamesItsField()
    {
        var (h, c, rt) = Load();
        var names = NewModel().Tables;
        var first = c.Zoom;
        Assert.That(first?.Attached, Is.True);
        Assert.That(Tooltip(h, c.LocateButton), Is.EqualTo(names.MapName((int)Tria)).And.Not.Empty, "the first open's field");
        Action unload = () => h.Unload();
        c.Unloaded += unload;
        c.Close();
        for (int i = 0; i < 60 && !c.IsClosed; i++) h.Player.Tick();
        c.Unloaded -= unload;
        Assert.That(c.IsClosed, Is.True);
        Assert.That(first.Attached, Is.False, "the closed movie's view let go");

        uint henesys = table.FindSearch("Henesys").MappedId;
        c.FieldId = (int)henesys;
        var (rt2, p2) = src.Open(c.Movie, r => r.Budget = 200_000_000);
        p2.StageW = 1280; p2.StageH = 720;
        var h2 = new UiHost(p2, c, NewModel());
        Assert.That(h2.Load(), Is.True, "reopen: " + string.Join("; ", rt2.Errors));
        for (int i = 0; i < 10; i++) p2.Tick();
        for (int i = 0; i < 400 && c.QueuedTiles > 0; i++) { c.Process(); p2.Tick(); }
        var z = c.Zoom;
        Assert.That(z, Is.Not.SameAs(first));
        Assert.That(z.Attached, Is.True, "the new movie's view");
        Assert.That(Tooltip(h2, c.LocateButton), Is.EqualTo(names.MapName((int)henesys)).And.Not.Empty, "the reopen's field");
        p2.MouseMove(640, 400);
        p2.Wheel(-1); p2.Tick();
        Assert.That(Layer(h2).scaleX, Is.EqualTo(WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 1)).Within(1e-12), "one step, not the movie's 0.5");
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps - 1));
        Assert.That(rt2.Errors, Is.Empty);
    }

    /// <summary>The settings bar's row has no room (the mode tabs end where the bar starts): the button sits under the bar,
    /// clear of the bar, its text and the tabs, inside the view, and under the settings popup that opens over it; the
    /// icon's hidden ring is stopped.</summary>
    [Test]
    [GameData]
    public void TheLocateButtonSitsClearOfTheSettingsBar()
    {
        var (h, c, rt) = Load();
        var e = (AsContainer)h.Entity;
        var button = c.LocateButton;
        Assert.That(button, Is.Not.Null);
        var bb = button.GetBounds(e);
        TestContext.WriteLine($"locate {bb.X:0.#},{bb.Y:0.#} {bb.W:0.#}x{bb.H:0.#}");
        foreach (var name in new[] { "m_settingBg", "m_settingTxt", "m_settingBtn", "m_bgRadio" })
        {
            var o = (AsDisplayObject)h.Get(e, name);
            Assert.That(o, Is.Not.Null, name);
            var r = o.GetBounds(e);
            bool overlaps = bb.X < r.X + r.W && r.X < bb.X + bb.W && bb.Y < r.Y + r.H && r.Y < bb.Y + bb.H;
            Assert.That(overlaps, Is.False, $"clear of {name} ({r.X},{r.Y} {r.W}x{r.H})");
        }
        Assert.That(bb.X, Is.GreaterThan(WorldMapZoom.MaskX));
        Assert.That(bb.X + bb.W, Is.LessThan(WorldMapZoom.MaskX + WorldMapZoom.MaskWidth));
        Assert.That(bb.Y, Is.GreaterThan(WorldMapZoom.MaskY));
        var popup = (AsDisplayObject)h.Get(e, "m_setting");
        Assert.That(e.getChildIndex(button), Is.LessThan(e.getChildIndex(popup)), "the settings popup draws over it");
        var ring = ((AsContainer)button).getChildAt(0) as AsMovieClip;
        Assert.That(ring, Is.Not.Null, "the icon's pulsing ring");
        Assert.That((ring.visible, ring.isPlaying), Is.EqualTo((false, false)), "the hidden ring does not play");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// Hot Spots at a scale between the two: updateAdditional's makeRank puts the rank's tooltip offset at zoomout's
    /// (the tile's flag is false below scale 1); it goes back to this scale's.
    /// </summary>
    [Test]
    [GameData]
    public void TheHotSpotRankTooltipKeepsTheScaleBetween()
    {
        var (h, c, rt) = Load();
        var z = c.Zoom;
        Assert.That(z.Attached, Is.True);
        c.CurrentChannel = () => 4;
        c.SendRequestWorldmap = (m, radio, w) => { };
        z.StepTo(WorldMapZoom.Steps / 2, 649.5, 568.5);
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps / 2));
        double s = z.Scale;
        Assert.That(c.OnCallback("onRadioBtn", new object[] { 1 }), Is.True);
        c.OnWorldmap(new Worldmap(1, null, null, new[] { new WorldmapRanking((int)Tria, 2, 4) }));
        Settle(h, c);
        var (tile, _) = TileAndCell(h, Tria);
        var rank = (AsDisplayObject)h.Get(tile, "m_ranking");
        Assert.That(rank?.visible, Is.True, "Tria's rank shown");
        double got = Rt.ToNumber(h.Get(h.Get(rank, "_tooltipData"), "offsetX"));
        double want = WorldMapZoom.TooltipOffset(rank.width, s);
        TestContext.WriteLine($"scale {s:0.####}: rank width {rank.width}, tooltip offset {got} (want {want}, zoomout's {WorldMapZoom.TooltipOffset(rank.width, WorldMapZoom.MinScale)})");
        Assert.That(got, Is.EqualTo(want));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// Sky fortress tracing (its 50 ms timer runs tracingSkyFortress -> moveCanvas, bounded and masked for the movie's two
    /// scales) at the smallest, a middle and the open scale: after every frame, before the controller's per-frame pass,
    /// the layers share this scale's offset inside its bounds, every mask covers the view rectangle, and the fortress's
    /// point is where tracingSkyFortress puts it at scale 1 (clamped at the bounds) from the first timer tick on.
    /// The fortress draws its place and heading while it is made (SkyFortress.create), so the seed is there from the load on;
    /// seed 3 flies straight down, its x never changes.
    /// </summary>
    [TestCase(0, 12345u)]
    [TestCase(WorldMapZoom.Steps / 2, 12345u)]
    [TestCase(WorldMapZoom.Steps, 12345u)]
    [TestCase(WorldMapZoom.Steps, 3u)]
    [GameData]
    public void SkyFortressTracingStaysOnItsPointAndMask(int step, uint seed)
    {
        Packs();
        var sky = table.Worlds.SelectMany(w => w.Value).FirstOrDefault(t => t.TileType == 1);
        Assert.That(sky, Is.Not.Null, "a sky fortress tile");
        var home = table.WorldTiles(sky.World).First(t => t.TileType == 0 && t.FieldId != 0);
        var (h, c, rt) = Load(fieldId: home.FieldId, setup: k => k.QuestRewarded = _ => true, random: new AsRandom(seed));
        var p = h.Player;
        var z = c.Zoom;
        var e = (AsDisplayObject)h.Entity;
        Assert.That(z.Attached, Is.True);
        var fortress = h.Invoke("getMoveableTile", 1) as AsDisplayObject;
        Assert.That(fortress, Is.Not.Null, "the fortress tile made");
        Assert.That(z.Tracing, Is.True, "the view listens on the movie's timer");
        var toggle = h.Get(h.Get(e, "m_skyFortressMode"), "m_toggle");
        h.Set(toggle, "selected", true);
        c.OnCallback("onclickskyfortressmode", new object[] { true });
        Assert.That(Rt.ToBoolean(h.Get(e, "tracingMode")), Is.True);
        z.StepTo(step, 649.5, 568.5);
        Assert.That(z.Step, Is.EqualTo(step));
        double s = z.Scale;
        double w = Rt.ToNumber(h.Get(e, "m_mapWidth")), ht = Rt.ToNumber(h.Get(e, "m_mapHeight"));
        var layers = ZoomLayers.Select(n => Layer(h, n)).ToArray();
        int frames = 0, badMask = 0, badPoint = 0, centred = 0, moves = 0;
        double worstMask = 0, worstPoint = 0, lastX = fortress.x, lastY = fortress.y;
        string firstBad = null;
        for (int i = 0; i < 40; i++)
        {
            p.Tick();       // the timer fires inside; the controller's per-frame pass has not run yet
            frames++;
            if (fortress.x != lastX || fortress.y != lastY) { moves++; lastX = fortress.x; lastY = fortress.y; }
            double x = layers[0].x, y = layers[0].y;
            bool maskOk = true;
            foreach (var l in layers)
            {
                var mb = l.mask.GetBounds(e);
                double d = Math.Max(Math.Max(Math.Abs(mb.X - WorldMapZoom.MaskX), Math.Abs(mb.Y - WorldMapZoom.MaskY)),
                                    Math.Max(Math.Abs(mb.W - WorldMapZoom.MaskWidth), Math.Abs(mb.H - WorldMapZoom.MaskHeight)));
                worstMask = Math.Max(worstMask, d);
                if (d > 1e-6 || l.scaleX != s || l.x != x || l.y != y) maskOk = false;
            }
            if (!maskOk) { badMask++; firstBad ??= $"frame {i}: mask or layer off"; }
            if (moves == 0) { c.Process(); continue; }      // the first timer tick: the view is still the step's
            double wx = WorldMapZoom.Clamp(WorldMapZoom.Trace(fortress.x, WorldMapZoom.MaskWidth, s), w, WorldMapZoom.StartX, s);
            double wy = WorldMapZoom.Clamp(WorldMapZoom.Trace(fortress.y, WorldMapZoom.MaskHeight, s), ht, WorldMapZoom.StartY, s);
            double dp = Math.Max(Math.Abs(x - wx), Math.Abs(y - wy));
            worstPoint = Math.Max(worstPoint, dp);
            if (dp > 1e-6) { badPoint++; firstBad ??= $"frame {i}: layers at {x},{y}, trace {wx},{wy}"; }
            if (wx == WorldMapZoom.Trace(fortress.x, WorldMapZoom.MaskWidth, s) && wy == WorldMapZoom.Trace(fortress.y, WorldMapZoom.MaskHeight, s)) centred++;
            c.Process();
        }
        var fb = fortress.GetBounds(e);
        TestContext.WriteLine($"step {step} scale {s:0.####}: {frames} frames, fortress moved {moves}, bad mask {badMask} (worst {worstMask:g4}), "
                              + $"off its point {badPoint} (worst {worstPoint:g4}), unclamped {centred}; fortress at {fb.X + fb.W / 2:0.#},{fb.Y + fb.H / 2:0.#} "
                              + $"(view centre {WorldMapZoom.MaskX + WorldMapZoom.MaskWidth / 2},{WorldMapZoom.MaskY + WorldMapZoom.MaskHeight / 2})");
        Assert.That(moves, Is.GreaterThan(5), "the fortress flies");
        Assert.That(badMask, Is.Zero, firstBad);
        Assert.That(badPoint, Is.Zero, firstBad);
        Assert.That(fb.X + fb.W / 2, Is.InRange(WorldMapZoom.MaskX, WorldMapZoom.MaskX + WorldMapZoom.MaskWidth), "inside the view");
        Assert.That(fb.Y + fb.H / 2, Is.InRange(WorldMapZoom.MaskY, WorldMapZoom.MaskY + WorldMapZoom.MaskHeight), "inside the view");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The controller's per-frame pass at a scale between, nothing moved: allocates nothing.</summary>
    [Test]
    [GameData]
    public void AnIdleFramePassAllocatesNothing()
    {
        var (h, c, rt) = Load();
        var z = c.Zoom;
        Assert.That(z.Attached, Is.True);
        z.StepTo(WorldMapZoom.Steps / 2, 649.5, 568.5);
        Assert.That(z.Step, Is.EqualTo(WorldMapZoom.Steps / 2));
        for (int i = 0; i < 50; i++) c.Process();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) c.Process();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        TestContext.WriteLine($"idle Process: {bytes} bytes over 1000");
        Assert.That(bytes, Is.Zero);
        Assert.That(rt.Errors, Is.Empty);
    }
}
