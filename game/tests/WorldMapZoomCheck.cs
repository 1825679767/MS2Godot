using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check scene (res://tests/world_map_zoom.tscn): the world map's smooth zoom in the running HUD (offline). Opens the
/// map, steps from the open scale (the movie's zoom) to the smallest (its zoomout) and back one step at a time, each
/// step on that scale's layers with the view inside its bounds; the locate button brings the view of the field back
/// from a scale between; with the zoom animation on, ten glides out and ten in and then a fast wheel (a notch every
/// other frame) keep every frame's layers on one scale between the step's two ends, masks on the view and offsets inside
/// the bounds, and end on the step's exact scale; a click on the field's hit area selects it at the smallest, a middle and the open scale; the
/// close and a repeat open start on the open scale again with the zoom on the new movie (a step moves its layers); on the
/// sky fortress's world with tracing on, at the smallest, a middle and the open scale, every drawn frame (checked at the
/// renderer's pre-draw) has the layers on this scale's offset inside its bounds, every mask on the view rectangle and the
/// fortress on its traced point inside the view. Quits with 0 when all hold, else 1.
/// </summary>
public partial class WorldMapZoomCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);   // a headless window is 64x64
        Settings.OriginalInventory = true;               // the movie's zoom; the native window's is world_map_window.tscn's
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new WorldMapZoomDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class WorldMapZoomDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    HudScene hud;
    WorldMapController map;
    int stage, wait, step, clicks;
    int zoomShadowCreated0, zoomRescaleLayouts0, zoomShapedOut0, zoomShapedIn0, zoomShadowRedraws0;
    // the glide stages: frames of the glide running now, the most and least of all glides, the scale last frame
    int glideFrames, glideMost, glideLeast = int.MaxValue, glides;
    double glideLast;
    int mC, mR, mL, mS;
    // the instant sweep's label layouts: the glides lay their labels out no more often (the text hold)
    int sweepLayouts;
    long checkDiffs0;
    void MarkText() { mC = GlyphShadow.Created; mR = GlyphShadow.UpdateRedraws; mL = TextNode.RescaleLayouts; mS = TextNode.ShapedBuilds; }
    void PrintText(string what) => GD.Print($"world map zoom: {what} text churn: shadowCreated={GlyphShadow.Created - mC} shadowRedraws={GlyphShadow.UpdateRedraws - mR} labelLayouts={TextNode.RescaleLayouts - mL} shaped={TextNode.ShapedBuilds - mS}");
    double openX, openY;
    Rect2 openHit;
    uint field;
    readonly System.Collections.Generic.List<string> bad = new();
    static readonly int[] TraceSteps = { 0, WorldMapZoom.Steps / 2, WorldMapZoom.Steps };
    int traceAt, drawn, badMask, badPoint, fortressMoves, clamped;
    // the fortress's on-screen centre over a trace step: all frames, and the frames whose traced point is inside the pan bound
    double minCx, maxCx, minCy, maxCy, minFreeCx, maxFreeCx, minFreeCy, maxFreeCy;
    double lastFortressX, lastFortressY;
    // after each step's trace the fortress is put on the 3x3 corners and middles of the box it flies in (MoveableTile.needTurn
    // turns it back inside [w/4, 3w/4] x [h/4, 3h/4]), so the trace reaches moveCanvas's pan bound wherever the random start was
    int sweepAt = -1, pointsAtBound, clampedAtPlace;
    ulong placedMs;
    AsDisplayObject fortress;
    readonly ulong startMs = Time.GetTicksMsec();
    ulong traceStartMs;

    /// <summary>A run on a display draws every frame, so FramePreDraw checks what each drawn frame shows; a headless run draws
    /// nothing and the driver calls the check itself once per frame, after the HUD and the movie (its process priority).</summary>
    static readonly bool Drawn = DisplayServer.GetName() != "headless";

    public WorldMapZoomDriver() { ProcessPriority = int.MaxValue; }   // after HudScene._Process and As3View._Process

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    void Toggle() => hud.GetType().GetMethod("ToggleWorldMap", Private)!.Invoke(hud, null);

    void Finish(bool ok, string what)
    {
        if (fortress != null) { if (Drawn) RenderingServer.FramePreDraw -= PreDraw; fortress = null; }
        if (bad.Count > 0) { ok = false; what += "; " + string.Join("; ", bad); }
        GD.Print("world map zoom: " + (ok ? "ok " : "FAIL ") + what);
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    WorldMapZoomView Zoom => map.Zoom;
    As3View View => (Get(hud, "worldMap") as MovieDialog)?.View;

    // a glide's frame holds the map's text at its scale (As3View.HoldScale); no other view of the HUD is held
    void CheckHeld(string when)
    {
        if (View is not { ScaleHeld: true }) bad.Add($"{when}: the text hold is off");
        CheckOthersFree(when);
    }

    // after a glide's end the hold is released and the end frame's sync walked the held layers once: a full check sync
    // (As3View.Check, the view's Checks) finds nothing the marked one left at a glide frame's scale
    void CheckReleased(string when)
    {
        if (View is not { } v) { bad.Add($"{when}: no world map view"); return; }
        if (v.ScaleHeld || v.ScaleDeferred != 0) bad.Add($"{when}: the text hold is still on ({v.ScaleDeferred} deferred)");
        if (As3View.CheckDiffs != checkDiffs0) bad.Add($"{when}: the full check sync found {As3View.CheckDiffs - checkDiffs0} changes left by the hold");
        checkDiffs0 = As3View.CheckDiffs;
        CheckOthersFree(when);
    }

    void CheckOthersFree(string when)
    {
        var own = View;
        foreach (var n in hud.FindChildren("*", nameof(As3View), true, false))
            if (n is As3View o && o != own && (o.ScaleHeld || o.ScaleDeferred != 0)) { bad.Add($"{when}: another view ({o.Name}) is held"); return; }
    }
    Ms2.Ui.UiHost Host => map.Host;

    // the layers on the zoom's scale and offset, the offset inside the scale's bounds
    void CheckView(string when)
    {
        var z = Zoom;
        double s = z.Scale, x = z.X, y = z.Y;
        if (System.Math.Abs(s - WorldMapZoom.ScaleAt(z.Step)) > 1e-9) bad.Add($"{when}: scale {s} off step {z.Step}");
        foreach (var name in new[] { "m_worldmap", "m_shadow", "m_iconmap", "m_cloud" })
            if (Host.Get(Host.Entity, name) is AsDisplayObject l && (l.scaleX != s || l.x != x || l.y != y))
                bad.Add($"{when}: {name} at {l.scaleX},{l.x},{l.y}");
        double w = Rt.ToNumber(Host.Get(Host.Entity, "m_mapWidth")), h = Rt.ToNumber(Host.Get(Host.Entity, "m_mapHeight"));
        if (WorldMapZoom.Pans(w, h) && (x > 1e-9 || y > 1e-9 || x < WorldMapZoom.Clamp(-1e9, w, WorldMapZoom.StartX, s) - 1e-9
                                         || y < WorldMapZoom.Clamp(-1e9, h, WorldMapZoom.StartY, s) - 1e-9))
            bad.Add($"{when}: offset {x},{y} out of bounds at {s}");
    }

    // a glide's frame: the layers on one scale between the glide's ends (moving one way), each mask on the view
    // rectangle, the offset inside that scale's bounds
    void CheckGlide(string when, double from, double to)
    {
        var z = Zoom;
        double s = z.Scale, x = z.X, y = z.Y;
        double lo = System.Math.Min(from, to), hi = System.Math.Max(from, to);
        if (s < lo - 1e-12 || s > hi + 1e-12) bad.Add($"{when}: scale {s} outside {from}..{to}");
        if (to < from ? s > glideLast + 1e-12 : s < glideLast - 1e-12) bad.Add($"{when}: scale {s} went back from {glideLast}");
        glideLast = s;
        foreach (var name in new[] { "m_worldmap", "m_shadow", "m_iconmap", "m_cloud" })
            if (Host.Get(Host.Entity, name) is AsDisplayObject l
                && (l.scaleX != s || l.x != x || l.y != y || l.mask is not { } m
                    || System.Math.Abs(m.scaleX - 1 / s) > 1e-12 || System.Math.Abs(m.x + x / s) > 1e-9 || System.Math.Abs(m.y + y / s) > 1e-9))
                bad.Add($"{when}: {name} at {l.scaleX},{l.x},{l.y} or its mask off the view");
        double w = Rt.ToNumber(Host.Get(Host.Entity, "m_mapWidth")), h = Rt.ToNumber(Host.Get(Host.Entity, "m_mapHeight"));
        if (WorldMapZoom.Pans(w, h) && (x > 1e-9 || y > 1e-9 || x < WorldMapZoom.Clamp(-1e9, w, WorldMapZoom.StartX, s) - 1e-9
                                         || y < WorldMapZoom.Clamp(-1e9, h, WorldMapZoom.StartY, s) - 1e-9))
            bad.Add($"{when}: offset {x},{y} out of bounds at {s}");
    }

    void EndGlide()
    {
        glides++;
        glideMost = System.Math.Max(glideMost, glideFrames);
        glideLeast = System.Math.Min(glideLeast, glideFrames);
        glideFrames = 0;
    }

    // the field's hit area on the icon layer
    AsDisplayObject FieldHit()
    {
        if (Host.Get(Host.Entity, "m_iconmap") is not AsContainer icons) return null;
        for (int i = 1; i < icons.numChildren; i++)
        {
            var t = icons.getChildAt(i);
            if (Rt.ToNumber(Host.Get(t, "m_fieldSN")) == field && Host.Get(t, "m_hitarea") is AsDisplayObject hit) return hit;
        }
        return null;
    }

    Rect2 Bounds(AsDisplayObject o)
    {
        var b = o.GetBounds(null);
        return new Rect2((float)b.X, (float)b.Y, (float)b.W, (float)b.H);
    }

    // a point on the field's hit area the movie's hit test reaches, else null
    (double X, double Y)? HitPoint()
    {
        if (FieldHit() is not { } hit) return null;
        var b = hit.GetBounds(null);
        for (double y = System.Math.Max(b.Y, 0) + 1; y < System.Math.Min(b.Y + b.H, 720); y += 2)
            for (double x = System.Math.Max(b.X, 0) + 1; x < System.Math.Min(b.X + b.W, 1280); x += 2)
                for (var o = Host.Player.MouseTarget(x, y) as AsDisplayObject; o != null; o = o.Parent)
                    if (o == hit) return (x, y);
        return null;
    }

    void StartTrace()
    {
        Zoom.StepTo(TraceSteps[traceAt], WorldMapZoom.MaskX + WorldMapZoom.MaskWidth / 2, WorldMapZoom.MaskY + WorldMapZoom.MaskHeight / 2);
        ResetCounts();
        traceStartMs = Time.GetTicksMsec();
    }

    void ResetCounts()
    {
        drawn = badMask = badPoint = fortressMoves = clamped = 0;
        minCx = minCy = minFreeCx = minFreeCy = double.MaxValue;
        maxCx = maxCy = maxFreeCx = maxFreeCy = double.MinValue;
        lastFortressX = fortress.x; lastFortressY = fortress.y;
    }

    // the fortress on sweep point sweepAt; the checks start once the movie's timer moved it on from there
    void Place()
    {
        var e = (AsDisplayObject)Host.Entity;
        double w = Rt.ToNumber(Host.Get(e, "m_mapWidth")), h = Rt.ToNumber(Host.Get(e, "m_mapHeight"));
        fortress.x = w * (1 + sweepAt % 3) / 4;
        fortress.y = h * (1 + sweepAt / 3) / 4;
        lastFortressX = fortress.x; lastFortressY = fortress.y;
        fortressMoves = 0;
        clampedAtPlace = clamped;
        placedMs = Time.GetTicksMsec();
    }

    string Counts() => $"bad mask {badMask}, off its point {badPoint}, at the pan bound {clamped} of {drawn} frames, on-screen travel "
                       + $"{Travel(minCx, maxCx)}x{Travel(minCy, maxCy)}, inside the bound {Travel(minFreeCx, maxFreeCx)}x{Travel(minFreeCy, maxFreeCy)}";

    void CheckCounts(string what)
    {
        if (badMask > 0) bad.Add($"{what} at step {Zoom.Step}: {badMask} frames with a mask or layer off");
        if (badPoint > 0) bad.Add($"{what} at step {Zoom.Step}: {badPoint} frames with the fortress off its point or out of the view");
    }

    static string Travel(double min, double max) => max < min ? "-" : (max - min).ToString("0.#");

    string FortressAt()
    {
        var b = fortress.GetBounds((AsDisplayObject)Host.Entity);
        return $"{b.X + b.W / 2:0.#},{b.Y + b.H / 2:0.#} (view {WorldMapZoom.MaskX},{WorldMapZoom.MaskY} {WorldMapZoom.MaskWidth}x{WorldMapZoom.MaskHeight})";
    }

    // what the frame about to be drawn shows (after the HUD's pass and the movie's timers and sync): the layers on the
    // zoom's scale and one offset, every mask on the view rectangle, the fortress on its traced point once it moved
    void PreDraw()
    {
        if (fortress == null || stage != 8 || map?.Zoom == null) return;
        drawn++;
        if (fortress.x != lastFortressX || fortress.y != lastFortressY) { fortressMoves++; lastFortressX = fortress.x; lastFortressY = fortress.y; }
        var e = (AsDisplayObject)Host.Entity;
        double s = Zoom.Scale, x = Zoom.X, y = Zoom.Y;
        foreach (var name in new[] { "m_worldmap", "m_shadow", "m_iconmap", "m_cloud" })
        {
            if (Host.Get(e, name) is not AsDisplayObject l) continue;
            var m = l.mask?.GetBounds(e);
            if (l.scaleX != s || l.x != x || l.y != y || m == null || System.Math.Abs(m.Value.X - WorldMapZoom.MaskX) > 1e-6
                || System.Math.Abs(m.Value.Y - WorldMapZoom.MaskY) > 1e-6 || System.Math.Abs(m.Value.W - WorldMapZoom.MaskWidth) > 1e-6
                || System.Math.Abs(m.Value.H - WorldMapZoom.MaskHeight) > 1e-6) { badMask++; break; }
        }
        if (fortressMoves == 0) return;
        double w = Rt.ToNumber(Host.Get(e, "m_mapWidth")), h = Rt.ToNumber(Host.Get(e, "m_mapHeight"));
        double tx = WorldMapZoom.Clamp(WorldMapZoom.Trace(fortress.x, WorldMapZoom.MaskWidth, s), w, WorldMapZoom.StartX, s);
        double ty = WorldMapZoom.Clamp(WorldMapZoom.Trace(fortress.y, WorldMapZoom.MaskHeight, s), h, WorldMapZoom.StartY, s);
        var b = fortress.GetBounds(e);
        double cx = b.X + b.W / 2, cy = b.Y + b.H / 2;
        minCx = System.Math.Min(minCx, cx); maxCx = System.Math.Max(maxCx, cx); minCy = System.Math.Min(minCy, cy); maxCy = System.Math.Max(maxCy, cy);
        // moveCanvas's pan bound (k = s * s) holds the layers at the map edge: the fortress then moves on screen as it flies
        if (System.Math.Abs(tx - WorldMapZoom.Trace(fortress.x, WorldMapZoom.MaskWidth, s)) > 1e-6
            || System.Math.Abs(ty - WorldMapZoom.Trace(fortress.y, WorldMapZoom.MaskHeight, s)) > 1e-6) clamped++;
        else
        {
            minFreeCx = System.Math.Min(minFreeCx, cx); maxFreeCx = System.Math.Max(maxFreeCx, cx);
            minFreeCy = System.Math.Min(minFreeCy, cy); maxFreeCy = System.Math.Max(maxFreeCy, cy);
        }
        if (System.Math.Abs(x - tx) > 1e-6 || System.Math.Abs(y - ty) > 1e-6 || cx < WorldMapZoom.MaskX || cx > WorldMapZoom.MaskX + WorldMapZoom.MaskWidth
            || cy < WorldMapZoom.MaskY || cy > WorldMapZoom.MaskY + WorldMapZoom.MaskHeight) badPoint++;
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Finish(false, $"timed out at stage {stage}"); return; }
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
                if (++wait < 30) return;
                hud = h; wait = 0;
                Toggle();
                stage = 1;
                return;
            case 1:
                if (!hud.WorldMapOpenScripted() || ++wait < 60) { if (wait > 600) Finish(false, "the world map did not open"); return; }
                map = (WorldMapController)Get(hud, "worldMapSide");
                if (map?.Zoom?.Attached != true) { Finish(false, "the zoom is not attached"); return; }
                field = map.LocateTile()?.FieldId ?? 0;
                if (Zoom.Scale != WorldMapZoom.MaxScale) bad.Add($"open at scale {Zoom.Scale}");
                openX = Zoom.X; openY = Zoom.Y;
                if (FieldHit() is not { } openFieldHit) { Finish(false, $"no hit area for field {field}"); return; }
                openHit = Bounds(openFieldHit);
                // the instant steps first; the glide stages turn it on. The option is set as the player sets it: each open
                // reads Settings.WorldMapZoomGlide again, so the reopen stage steps on the setting the test left
                Settings.WorldMapZoomGlide = map.ZoomGlide = false;
                CheckView("open");
                GD.Print($"world map zoom: open on field {field} at {openX},{openY}");
                zoomShadowCreated0 = GlyphShadow.Created;
                zoomShadowRedraws0 = GlyphShadow.UpdateRedraws;
                zoomRescaleLayouts0 = TextNode.RescaleLayouts;
                zoomShapedOut0 = TextNode.ShapedBuilds;
                step = 0; wait = 0; stage = 2;
                return;
            case 2:
                // one step a frame, out to the smallest and back in
                if (step < WorldMapZoom.Steps) Zoom.StepBy(-1); else Zoom.StepBy(1);
                CheckView($"step {step + 1}");
                if (++step == WorldMapZoom.Steps)
                {
                    if (Zoom.Step != 0) bad.Add($"out to step {Zoom.Step}, not 0");
                    zoomShapedIn0 = TextNode.ShapedBuilds;
                }
                if (step < 2 * WorldMapZoom.Steps) return;
                if (Zoom.Step != WorldMapZoom.Steps) bad.Add($"back in to step {Zoom.Step}");
                stage = 19;
                return;
            case 19:
                // a frame later: the last step's sync is in the counts, as each glide's end sync is in the glides' counts
                {
                    int shadowNew = GlyphShadow.Created - zoomShadowCreated0;
                    int shadowRedraws = GlyphShadow.UpdateRedraws - zoomShadowRedraws0;
                    int labelLayouts = TextNode.RescaleLayouts - zoomRescaleLayouts0;
                    int shapedOut = zoomShapedIn0 - zoomShapedOut0;
                    int shapedIn = TextNode.ShapedBuilds - zoomShapedIn0;
                    GD.Print($"world map zoom: 20-step sweep text churn: shadowCreated={shadowNew} shadowRedraws={shadowRedraws} labelLayouts={labelLayouts} shapedOut={shapedOut} shapedIn={shapedIn}");
                    if (shadowNew != 0) bad.Add($"20-step sweep recreated {shadowNew} GlyphShadow nodes");
                    if (shadowRedraws > 1600) bad.Add($"20-step sweep redrew GlyphShadow {shadowRedraws} times (expected only on shadow-ramp crossings)");
                    // 204 visible tiles x 20 steps = ~4080 rescale calls; only the ~2-4 ramp crossings per direction may touch Label
                    if (labelLayouts > 1200) bad.Add($"20-step sweep re-laid out labels {labelLayouts} times (expected only on ramp crossings)");
                    // On the return sweep every single-paragraph tile hits SharedText (bit-identical width & line spacing);
                    // only multi-line (\n) tile names re-shape at the ~2 ramp crossings (~147 vs ~785 before the fix).
                    if (shapedIn > 200) bad.Add($"return zoom sweep ran TextServer shaping {shapedIn} times instead of hitting SharedText");
                    sweepLayouts = labelLayouts;
                }
                Settings.WorldMapZoomGlide = map.ZoomGlide = true;
                // the glide stages check after each sync that nothing was left out (the hold's frames skip the check)
                View.Checks = true;
                checkDiffs0 = As3View.CheckDiffs;
                MarkText();
                step = 0; wait = 0; stage = 20;
                return;
            case 20:
                // ten glides out and ten in about the view centre, each to its end before the next
                if (Zoom.Gliding)
                {
                    glideFrames++;
                    CheckHeld($"glide {step} frame {glideFrames}");
                    CheckGlide($"glide {step} frame {glideFrames}", WorldMapZoom.ScaleAt(step <= WorldMapZoom.Steps ? WorldMapZoom.Steps - step + 1 : step - WorldMapZoom.Steps - 1),
                               WorldMapZoom.ScaleAt(Zoom.Step));
                    if (glideFrames > 2000) { Finish(false, $"glide {step} did not end"); return; }
                    return;
                }
                if (step > 0) { CheckView($"glide {step} end"); CheckReleased($"glide {step} end"); EndGlide(); }
                if (step == 2 * WorldMapZoom.Steps)
                {
                    if (Zoom.Step != WorldMapZoom.Steps) bad.Add($"glided back in to step {Zoom.Step}");
                    GD.Print($"world map zoom: {glides} glides, {glideLeast}..{glideMost} frames each");
                    PrintText("20 single glides");
                    // each glide's end lays its labels out once at the step's scale, as an instant step does
                    if (TextNode.RescaleLayouts - mL > sweepLayouts) bad.Add($"20 glides laid labels out {TextNode.RescaleLayouts - mL} times, the instant sweep {sweepLayouts}");
                    MarkText();
                    step = 0; wait = 0; glideLast = Zoom.Scale; stage = 21;
                    return;
                }
                glideLast = Zoom.Scale;
                Zoom.StepBy(step < WorldMapZoom.Steps ? -1 : 1);
                if (!Zoom.Gliding) bad.Add($"glide {step + 1} did not start");
                step++;
                return;
            case 21:
            {
                // a fast wheel: a notch every other frame, ten out then ten in, each turning the glide on from where it is
                wait++;
                int notches = 2 * WorldMapZoom.Steps;
                if (step < notches && wait % 2 == 1)
                {
                    glideLast = Zoom.Scale;
                    Zoom.StepBy(step < WorldMapZoom.Steps ? -1 : 1);
                    step++;
                    return;
                }
                if (Zoom.Gliding)
                {
                    // between notches the glide runs one way: out while the notches go out, then in
                    double from = glideLast, to = WorldMapZoom.ScaleAt(Zoom.Step);
                    CheckHeld($"wheel notch {step} frame {wait}");
                    CheckGlide($"wheel notch {step} frame {wait}", from, to);
                    if (wait > 4000) { Finish(false, "the fast wheel's glide did not end"); return; }
                    return;
                }
                if (step < notches) return;
                CheckView("fast wheel end");
                CheckReleased("fast wheel end");
                if (Zoom.Step != WorldMapZoom.Steps) bad.Add($"fast wheel ended at step {Zoom.Step}");
                PrintText("fast wheel");
                if (TextNode.RescaleLayouts - mL > sweepLayouts) bad.Add($"the fast wheel laid labels out {TextNode.RescaleLayouts - mL} times, the instant sweep {sweepLayouts}");
                GD.Print($"world map zoom: fast wheel {notches} notches in {wait} frames, ended at step {Zoom.Step} scale {Zoom.Scale}");
                step = 0; wait = 0; stage = 22;
                return;
            }
            case 22:
            {
                // hidden mid-glide: the view hidden (an ancestor or the view itself) holds nothing while it is not drawn,
                // and the labels lay out again once it shows; the map's layer hidden (Hide UI, a cutscene) ends the glide
                // at its step at once
                wait++;
                var dialog = Get(hud, "worldMap") as MovieDialog;
                switch (step)
                {
                    case 0:
                        Zoom.StepBy(-1);
                        if (!Zoom.Gliding) bad.Add("hide: the glide did not start");
                        step = 1;
                        return;
                    case 1:
                        CheckHeld("hide: glide frame");
                        View.Visible = false;
                        if (View.ScaleHeld || View.ScaleDeferred != 0) bad.Add($"hide: the hidden view still holds ({View.ScaleDeferred} deferred)");
                        step = 2;
                        return;
                    case 2:
                        if (View.ScaleHeld) bad.Add("hide: a hidden view's glide frame held again");
                        View.Visible = true;
                        step = 3;
                        return;
                    case 3:
                        if (Zoom.Gliding) { if (wait > 2000) { Finish(false, "hide: the glide did not end"); return; } return; }
                        CheckView("hide: shown again, glide end");
                        CheckReleased("hide: shown again, glide end");
                        Zoom.StepBy(1);
                        if (!Zoom.Gliding) bad.Add("layer hide: the glide did not start");
                        step = 4;
                        return;
                    case 4:
                        CheckHeld("layer hide: glide frame");
                        MovieLayerHost.Layers.SetVisible(dialog.DepthLayer, false);
                        if (Zoom.Gliding) bad.Add("layer hide: the glide goes on in a hidden layer");
                        if (View.ScaleHeld || View.ScaleDeferred != 0) bad.Add("layer hide: the hidden view still holds");
                        if (Zoom.Scale != WorldMapZoom.ScaleAt(Zoom.Step)) bad.Add($"layer hide: scale {Zoom.Scale} is not step {Zoom.Step}'s");
                        step = 5;
                        return;
                    case 5:
                        MovieLayerHost.Layers.SetVisible(dialog.DepthLayer, true);
                        step = 6;
                        return;
                    case 6:
                        CheckView("layer hide: shown again");
                        CheckReleased("layer hide: shown again");
                        if (Zoom.Step != WorldMapZoom.Steps) bad.Add($"hide checks ended at step {Zoom.Step}");
                        GD.Print($"world map zoom: hide mid-glide ok in {wait} frames");
                        break;
                }
                View.Checks = As3View.SyncCheck;
                Settings.WorldMapZoomGlide = map.ZoomGlide = false;
                Zoom.StepTo(WorldMapZoom.Steps / 2, 900, 600);
                if (map.LocateButton is not { } button) { Finish(false, "no locate button"); return; }
                var r = button.GetBounds(null);
                Host.Player.Click(r.X + r.W / 2, r.Y + r.H / 2);
                stage = 3;
                return;
            }
            case 3:
                // the field comes back where the open state shows it (its centre; the hit area itself is smaller)
                CheckView("located");
                if (Zoom.Step != WorldMapZoom.Steps / 2) bad.Add($"locate changed the step to {Zoom.Step}");
                var located = Bounds(FieldHit());
                GD.Print($"world map zoom: located at step {Zoom.Step}: hit area {located}, open {openHit}");
                if (located.GetCenter().DistanceTo(openHit.GetCenter()) > openHit.Size.X / 2)
                    bad.Add($"located hit area {located} away from the open one {openHit}");
                map.LocateMe();
                Zoom.StepTo(WorldMapZoom.Steps, 640, 400);
                map.LocateMe();
                if (System.Math.Abs(Zoom.X - openX) > 1e-6 || System.Math.Abs(Zoom.Y - openY) > 1e-6)
                    bad.Add($"locate at the open scale gives {Zoom.X},{Zoom.Y}, not the open {openX},{openY}");
                clicks = 0; wait = 0; stage = 4;
                return;
            case 4:
                // a click a level: the smallest, the middle, the open scale; 40 frames apart (a double click is 300 ms)
                if (++wait < 40) return;
                wait = 0;
                if (clicks > 0 && map.SelectedField != field) bad.Add($"click {clicks}: selected {map.SelectedField}, not {field}");
                if (clicks == 3) { hud.CloseWorldMapScripted(); stage = 5; return; }
                Zoom.StepTo(clicks * WorldMapZoom.Steps / 2, 640, 400);
                map.LocateMe();
                var at = HitPoint();
                if (at == null) { bad.Add($"click {clicks + 1}: no point of the field's hit area at step {Zoom.Step}"); clicks++; return; }
                Host.Player.Click(at.Value.X, at.Value.Y);
                GD.Print($"world map zoom: click {clicks + 1} at step {Zoom.Step} ({at.Value.X},{at.Value.Y})");
                clicks++;
                return;
            case 5:
                if (hud.WorldMapOpenScripted()) { if (++wait > 600) Finish(false, "the world map did not close"); return; }
                Toggle();
                wait = 0; stage = 6;
                return;
            case 6:
                if (!hud.WorldMapOpenScripted() || ++wait < 60) { if (wait > 600) Finish(false, "the world map did not open again"); return; }
                if (Zoom.Scale != WorldMapZoom.MaxScale) bad.Add($"reopened at scale {Zoom.Scale}");
                if (Zoom?.Attached != true) { Finish(false, "the reopened map's zoom is not attached"); return; }
                Zoom.StepBy(-1);
                if (Host.Get(Host.Entity, "m_worldmap") is not AsDisplayObject layer || layer.scaleX != WorldMapZoom.ScaleAt(WorldMapZoom.Steps - 1))
                    bad.Add("a step on the reopened map does not move its layers");
                Zoom.StepBy(1);
                GD.Print($"world map zoom: reopened at {Zoom.Scale}, a step moves the new movie's layers");
                // the sky fortress's world, its tile shown (its quest rewarded)
                var sky = System.Linq.Enumerable.FirstOrDefault(System.Linq.Enumerable.SelectMany(map.Table.Worlds, w => w.Value), t => t.TileType == 1);
                if (sky == null) { Finish(false, "no sky fortress tile"); return; }
                map.QuestRewarded = _ => true;
                map.OnCallback("onchangeworld", new object[] { sky.World });
                wait = 0; stage = 7;
                return;
            case 7:
                if (++wait > 900) { Finish(false, "the sky fortress's world did not draw"); return; }
                if (map.QueuedTiles > 0 || !Zoom.Tracing || wait < 10) return;
                fortress = Host.Invoke("getMoveableTile", 1) as AsDisplayObject;
                if (fortress == null) { Finish(false, "no sky fortress tile made"); return; }
                Host.Set(Host.Get(Host.Get(Host.Entity, "m_skyFortressMode"), "m_toggle"), "selected", true);
                map.OnCallback("onclickskyfortressmode", new object[] { true });
                if (Drawn) RenderingServer.FramePreDraw += PreDraw;
                traceAt = 0; StartTrace();
                stage = 8;
                return;
            case 8:
                if (!Drawn) PreDraw();
                // 90 frames and at least 10 of the movie's 50 ms fortress timer ticks (headless frames are not capped); a fortress that
                // stops moving fails below after 10 s
                if (sweepAt < 0)
                {
                    if (drawn < 90 || (fortressMoves < 10 && Time.GetTicksMsec() - traceStartMs < 10_000)) return;
                    GD.Print($"world map zoom: tracing at step {Zoom.Step} (scale {Zoom.Scale:0.####}): fortress moved {fortressMoves}, at {FortressAt()}; {Counts()}");
                    if (fortressMoves < 10) bad.Add($"tracing at step {Zoom.Step}: the fortress moved {fortressMoves} times");
                    CheckCounts("tracing");
                    ResetCounts();
                    pointsAtBound = 0;
                    sweepAt = 0; Place();
                    return;
                }
                // 5 timer moves from each sweep point (or 10 s, then it fails)
                if (fortressMoves < 5 && Time.GetTicksMsec() - placedMs < 10_000) return;
                if (fortressMoves < 5) bad.Add($"sweep at step {Zoom.Step}: the fortress moved {fortressMoves} times from point {sweepAt}");
                if (clamped != clampedAtPlace) pointsAtBound++;
                if (++sweepAt < 9) { Place(); return; }
                GD.Print($"world map zoom: sweep at step {Zoom.Step} (scale {Zoom.Scale:0.####}): {pointsAtBound} of 9 points at the pan bound; {Counts()}");
                CheckCounts("sweep");
                // zoomed out the pan range is a quarter (k = 0.25), so most of the flight box is past it: the sweep must reach the bound
                if (Zoom.Step == 0 && pointsAtBound == 0) bad.Add("sweep at step 0: no point reached the pan bound");
                sweepAt = -1;
                if (++traceAt < TraceSteps.Length) { StartTrace(); return; }
                Finish(true, $"field {field}: {2 * WorldMapZoom.Steps} steps on their layers, {glides} glides and a fast wheel, locate, 3 clicks, reopen at {Zoom.Scale}, "
                             + $"sky fortress tracing at steps {string.Join(",", TraceSteps)}");
                return;
        }
    }
}
