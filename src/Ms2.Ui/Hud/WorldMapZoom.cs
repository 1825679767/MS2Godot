using System.Diagnostics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// The world map's zoom levels and view math (GitHub issue #177). The movie has two levels: zoom() puts the four layers at
/// scale 1 (fn_2327) and zoomout() at 0.5 (fn_2325); handleScroll picks one by the wheel's sign. Here the scale runs
/// through <see cref="Steps"/> steps between the two, each a constant ratio, so both of the movie's levels stay steps of
/// the range (step 0 = zoomout's scale, step <see cref="Steps"/> = zoom's, the open state).
/// <para>
/// The movie's moveCanvas keeps a layer's offset in [-(mapWidth - InitialStartX) * k, 0] with k = 1 zoomed in and 0.25
/// zoomed out, and puts each layer's mask at -offset * (zoomed in ? 1 : 2). Both are the two ends of the functions below:
/// k = s * s (the pan range in map units, k / s, grows linearly with the scale) and the mask at scale 1 / s, offset -x / s,
/// which keeps the mask on the same screen rectangle at any scale.
/// </para>
/// </summary>
public static class WorldMapZoom
{
    /// <summary>zoomout()'s layer scale (fn_2325).</summary>
    public const double MinScale = 0.5;
    /// <summary>zoom()'s layer scale (fn_2327), the state the dialog opens in.</summary>
    public const double MaxScale = 1;
    /// <summary>Wheel steps from <see cref="MinScale"/> to <see cref="MaxScale"/>.</summary>
    public const int Steps = 10;
    /// <summary>WorldMapConstant.InitialStartX / InitialStartY: moveCanvas moves no layer of a map smaller than these, and
    /// measures the far edge's bound from them.</summary>
    public const double StartX = 615.5, StartY = 568.5;

    /// <summary>The scale of a step: MinScale * 2^(step / Steps), the ends exact.</summary>
    public static double ScaleAt(int step) =>
        step <= 0 ? MinScale : step >= Steps ? MaxScale : MinScale * Math.Pow(MaxScale / MinScale, (double)step / Steps);

    /// <summary>The step nearest a scale (the movie's own zoom() or zoomout() may have set it).</summary>
    public static int StepOf(double scale)
    {
        if (!(scale > MinScale)) return 0;
        if (scale >= MaxScale) return Steps;
        return (int)Math.Round(Math.Log(scale / MinScale) / Math.Log(MaxScale / MinScale) * Steps);
    }

    /// <summary>A step on from <paramref name="step"/> by the wheel's sign (handleScroll: delta &lt; 0 zooms out).</summary>
    public static int WheelStep(int step, int delta) => Math.Clamp(step + Math.Sign(delta), 0, Steps);

    /// <summary>moveCanvas's k: 1 at scale 1, 0.25 at 0.5.</summary>
    public static double PanFactor(double scale) => scale * scale;

    /// <summary>moveCanvas's first test: a map smaller than the start point does not move.</summary>
    public static bool Pans(double mapWidth, double mapHeight) => !(mapHeight < StartY) && !(mapWidth < StartX);

    /// <summary>moveCanvas's bound on one axis: an offset in [-(extent - start) * k, 0] stays, below it the lower bound, above
    /// 0 is 0; anything else (NaN) is left as it is.</summary>
    public static double Clamp(double offset, double extent, double start, double scale)
    {
        double min = -((extent - start) * PanFactor(scale));
        if (offset > min && offset <= 0) return offset;
        if (offset <= min) return min;
        return offset > 0 ? 0 : offset;
    }

    /// <summary>The layer offset that keeps the map point under <paramref name="point"/> (the layers' parent's coordinates)
    /// in place when the scale goes from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static double Anchor(double point, double offset, double from, double to) => point - (point - offset) * (to / from);

    /// <summary>The layer offset that keeps the view centre in place (the parent point at the mask rectangle's middle).</summary>
    public static double CentreX(double offset, double from, double to) => Anchor(MaskX + MaskWidth * 0.5, offset, from, to);
    public static double CentreY(double offset, double from, double to) => Anchor(MaskY + MaskHeight * 0.5, offset, from, to);

    /// <summary>WorldMapConstant.Mask_x / Mask_y / Mask_width / Mask_height: the screen rectangle each layer's mask covers.</summary>
    public const double MaskX = 17, MaskY = 163, MaskWidth = 1265, MaskHeight = 811;

    /// <summary>The mask's scale inside a layer at <paramref name="scale"/> (fn_2325: 2 at 0.5; fn_2327: 1).</summary>
    public static double MaskScale(double scale) => 1 / scale;

    /// <summary>The mask's offset inside a layer at <paramref name="offset"/> (fn_2357: -x * (zoomed in ? 1 : 2)).</summary>
    public static double MaskOffset(double offset, double scale) => -(offset / scale);

    /// <summary>IconTile.adjustZoom's tooltip offset: 0 zoomed in, -(width * 0.25) zoomed out; between, the same share of the
    /// width the scale takes off, (int) as adjustTooltipOffset's int argument.</summary>
    public static int TooltipOffset(double width, double scale) => (int)(-(width * (1 - scale) * 0.5));

    /// <summary>
    /// The layer offset that shows a field where zoom()'s setInitalGrid shows it. setInitalGrid moves the layers to
    /// -<paramref name="delta"/> (delta = getCanvas(grid) - getCanvas(0, 0, 0, size)); that puts the field's centre on
    /// <paramref name="focus"/> (getCanvas(0, 0, 0, size) plus the half size). At any scale the same centre goes to the same
    /// point: focus * (1 - s) - s * delta, which is -delta at scale 1.
    /// </summary>
    public static double Focus(double delta, double focus, double scale) => focus * (1 - scale) - scale * delta;

    /// <summary>
    /// tracingSkyFortress's layer offset on one axis: at scale 1 it is -((pos - 50) - mask extent * 0.5), the fortress's
    /// point (pos - 50) on the mask's half extent in the dialog. Zoomed out the movie multiplies that offset by moveCanvas's
    /// 0.25 instead of the scale, so the fortress drifts across the view as it flies; here the same point stays on the same
    /// dialog point at every scale (the movie's own offset at scale 1). The offset then goes through <see cref="Clamp"/>: near
    /// 0.5 its pan range (k = 0.25) is too short for most of the fortress's flight box, so there the layers stop at the map
    /// edge and the fortress moves inside the view, as it does at scale 1 near an edge.
    /// </summary>
    public static double Trace(double pos, double maskExtent, double scale) => maskExtent * 0.5 - scale * (pos - 50);

    /// <summary>How long one animated step takes, in seconds (a new step during it starts a new one from where it is).</summary>
    public const double GlideSeconds = 0.12;

    /// <summary>The glide's ease-out at time share <paramref name="t"/>: 1 - (1 - t)^3, 0 before the start, 1 from the end.</summary>
    public static double GlideEase(double t)
    {
        if (!(t > 0)) return 0;
        if (t >= 1) return 1;
        double u = 1 - t;
        return 1 - u * u * u;
    }

    /// <summary>The scale at eased share <paramref name="e"/> from <paramref name="from"/> to <paramref name="to"/>: even in
    /// ratio (each step is a constant ratio, so a step in and a step out feel the same), <paramref name="to"/> exactly from
    /// 1.</summary>
    public static double GlideScale(double from, double to, double e)
    {
        if (e >= 1) return to;
        if (!(e > 0)) return from;
        return from * Math.Pow(to / from, e);
    }
}

/// <summary>
/// The world map dialog's view at any of <see cref="WorldMapZoom"/>'s steps (GitHub issue #177). The movie's own wheel and
/// drag listeners on m_iconmap (handleScroll, onDragWorldMapDown) know two scales only: handleScroll jumps to the other
/// end and moveCanvas bounds and masks the layers for scale 1 or 0.5. Attach takes those two listeners off and puts these
/// in their place; everything else stays the movie's (zoom() from resetSelect still restores the open state, setInitalPos
/// still focuses a field, the icon tiles still lay themselves out). The layers' scale is read back from the movie each
/// time, so a zoom() or zoomout() the movie makes itself is the state the next step starts from.
/// <para>
/// Panning and stepping set the layers' x, y and scale and their masks' through the display objects' own members, no AS
/// call: a drag move or a frame allocates nothing. A step that changes the scale calls each icon tile's adjustZoom (the
/// tooltip offsets) once, as the movie's updateIconTiles does.
/// </para>
/// <para>
/// With <see cref="Glide"/> on, a step goes there over <see cref="WorldMapZoom.GlideSeconds"/> instead of in one frame:
/// each frame's <see cref="Process"/> puts the layers at the eased scale with the same map point on the same dialog point
/// (the formula of <see cref="WorldMapZoom.Anchor"/>), bounded and masked as a step is, and the last frame is the step
/// itself (its exact scale, the movie's flag and the icon tiles). The frames between set the layers' members only.
/// </para>
/// </summary>
public sealed class WorldMapZoomView
{
    readonly UiHost host;
    AsDisplayObject entity;
    // m_worldmap first: the scale and offset are read from it
    readonly AsDisplayObject[] layers = new AsDisplayObject[4];
    int layerCount;
    readonly AsFunction wheel, down, move, up, tick;
    AsStage dragStage;
    AsDisplayObject dragFrom;
    double dragMouseX, dragMouseY, dragX, dragY, dragW, dragH;
    // the view this class last put the layers in: a frame that finds them elsewhere at a scale between the movie's two had
    // the movie's moveCanvas move them (sky fortress tracing) with its two-level bounds and masks
    double setScale = WorldMapZoom.MaxScale, setX, setY;
    // the movie's private m_zoom (WorldMapDialog's two-level flag), found on its class at Attach
    Name zoomFlag;
    bool hasZoomFlag;

    public WorldMapZoomView(UiHost host)
    {
        this.host = host;
        var rt = host.RT;
        wheel = Listener(rt, "world map wheel", OnWheel);
        down = Listener(rt, "world map drag down", OnDown);
        move = Listener(rt, "world map drag move", OnMove);
        up = Listener(rt, "world map drag up", OnUp);
        tick = Listener(rt, "world map tracing", OnTick);
    }

    static AsFunction Listener(Runtime rt, string name, Action<object> on) =>
        new AsPlainFunction(rt, new NativeMethod(name, (_, a) => { on(a.Length > 0 ? a[0] : null); return null; }, (_, e) => { on(e); return null; }));

    /// <summary>Whether the movie's layers were found and its two-level listeners replaced.</summary>
    public bool Attached { get; private set; }

    /// <summary>The layers' scale now (the movie's open state: <see cref="WorldMapZoom.MaxScale"/>).</summary>
    public double Scale => layerCount > 0 ? layers[0].scaleX : WorldMapZoom.MaxScale;
    /// <summary>The step the view is at, or is gliding to (a notch during a glide goes on from its end).</summary>
    public int Step => gliding ? glideStep : WorldMapZoom.StepOf(Scale);

    /// <summary>Whether a step glides (the option; off: the step is made in one frame). Turning it off mid-glide ends the
    /// glide at its step.</summary>
    public bool Glide
    {
        get => glide;
        set { glide = value; if (!value) Settle(); }
    }
    bool glide;

    /// <summary>The time in seconds the glide reads (tests put their own).</summary>
    public Func<double> Clock { get; set; } = Now;
    static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>Whether a step is gliding now.</summary>
    public bool Gliding => gliding;

    /// <summary>
    /// The view the map is drawn in holds the text under a layer at its screen scale (As3View.HoldScale): called for each
    /// layer when a glide starts, so the frames between two steps scale the labels by their transform only. Null: no hold.
    /// </summary>
    public Action<AsDisplayObject> HoldScale { get; set; }
    /// <summary>Ends the hold (As3View.ReleaseScale): called whenever a glide ends, by its end, Settle (locate, the option off,
    /// the controller), the movie's own zoom()/zoomout(), a notch back to the scale it is at, or the close (Detach). The text is
    /// laid out once, at the scale the layers end at.</summary>
    public Action ReleaseScale { get; set; }

    /// <summary>Starts or ends a glide; the only writer of <see cref="gliding"/>, so the hold always ends with it.</summary>
    void SetGliding(bool on)
    {
        if (gliding == on) return;
        gliding = on;
        if (on)
        {
            if (HoldScale is { } hold) for (int i = 0; i < layerCount; i++) hold(layers[i]);
        }
        else ReleaseScale?.Invoke();
    }

    // the glide: to glideStep, scale g0 to g1 from time gt0; the map point (gux, guy) (layer units from the offset, at
    // the scale) stays on the dialog point (gax, gay); the map size and whether it pans, read at the glide's start
    bool gliding;
    int glideStep;
    double g0, g1, gt0, gax, gay, gux, guy, gw, gh;
    bool gpans;
    public double X => layerCount > 0 ? layers[0].x : 0;
    public double Y => layerCount > 0 ? layers[0].y : 0;

    /// <summary>Takes the movie's layers and replaces its wheel and drag listeners (after the movie's initializeWorldmap).</summary>
    public bool Attach()
    {
        Detach();
        entity = host.Entity as AsDisplayObject;
        if (entity == null) return false;
        layerCount = 0;
        foreach (var name in LayerNames)
            if (host.Get(entity, name) is AsDisplayObject l) layers[layerCount++] = l;
        var icons = host.Get(entity, "m_iconmap") as AsDisplayObject;
        if (layerCount == 0 || layers[0] != host.Get(entity, "m_worldmap") || icons == null) { layerCount = 0; return false; }
        if (host.Get(entity, "handleScroll") is AsFunction scroll) icons.removeEventListener("mouseWheel", scroll);
        if (host.Get(entity, "onDragWorldMapDown") is AsFunction drag) icons.removeEventListener("mouseDown", drag);
        icons.addEventListener("mouseWheel", wheel);
        icons.addEventListener("mouseDown", down);
        hasZoomFlag = PrivateSlot(entity as AsObject, "m_zoom", out zoomFlag);
        tilesFlag = null;
        tileCount = -1;
        Remember();
        return Attached = true;
    }

    static readonly string[] LayerNames = { "m_worldmap", "m_shadow", "m_iconmap", "m_cloud" };

    /// <summary>The name of <paramref name="o"/>'s private slot <paramref name="local"/> (its class's own namespace object:
    /// a private slot answers to that one only, so the host's public Get and Set do not reach it).</summary>
    static bool PrivateSlot(AsObject o, string local, out Name name)
    {
        name = default;
        if (o?.Class?.InstanceTraits == null) return false;
        foreach (var b in o.Class.InstanceTraits.All)
            if (b.Local == local && b.Kind == BindingKind.Slot && b.Ns.Kind == NsKind.Private)
            {
                name = new Name(local, new[] { b.Ns });
                return true;
            }
        return false;
    }

    /// <summary>Drops the movie's objects (the dialog closed: the movie unloads with it).</summary>
    public void Detach()
    {
        EndDrag();
        timer?.removeEventListener("timer", tick);
        timer = null;
        fortress = null;
        if (Attached && host.Get(entity, "m_iconmap") is AsDisplayObject icons)
        {
            icons.removeEventListener("mouseWheel", wheel);
            icons.removeEventListener("mouseDown", down);
        }
        SetGliding(false);
        Array.Clear(layers);
        layerCount = 0;
        hasZoomFlag = false;
        tiles.Clear();
        tileCount = -1;
        entity = null;
        Attached = false;
    }

    (double W, double H) MapSize() =>
        (Rt.ToNumber(host.Get(entity, "m_mapWidth")), Rt.ToNumber(host.Get(entity, "m_mapHeight")));

    /// <summary>One wheel notch: a step in or out, the map point under the cursor staying under it.</summary>
    void OnWheel(object e)
    {
        if (e is not AsMouseEvent m || m.delta == 0 || layerCount == 0) return;
        StepTo(WorldMapZoom.WheelStep(Step, m.delta), entity.mouseX, entity.mouseY);
    }

    /// <summary>A step in (+1) or out (-1) about the view centre (keys, buttons).</summary>
    public void StepBy(int dir)
    {
        if (layerCount == 0) return;
        StepTo(WorldMapZoom.WheelStep(Step, dir), WorldMapZoom.MaskX + WorldMapZoom.MaskWidth * 0.5, WorldMapZoom.MaskY + WorldMapZoom.MaskHeight * 0.5);
    }

    /// <summary>Goes to <paramref name="step"/>, the map point at (<paramref name="ax"/>, <paramref name="ay"/>) in the
    /// dialog's coordinates staying where it is (moveCanvas's bounds may move it back inside the map).</summary>
    public void StepTo(int step, double ax, double ay)
    {
        if (layerCount == 0) return;
        if (glide) { GlideTo(Math.Clamp(step, 0, WorldMapZoom.Steps), ax, ay); return; }
        double from = Scale, to = WorldMapZoom.ScaleAt(step);
        if (to == from) return;
        double x = X, y = Y;
        var (w, h) = MapSize();
        if (WorldMapZoom.Pans(w, h))
        {
            x = WorldMapZoom.Clamp(WorldMapZoom.Anchor(ax, x, from, to), w, WorldMapZoom.StartX, to);
            y = WorldMapZoom.Clamp(WorldMapZoom.Anchor(ay, y, from, to), h, WorldMapZoom.StartY, to);
        }
        Apply(to, x, y);
    }

    /// <summary>Starts a glide to <paramref name="step"/> about (ax, ay), or turns the one running there from where it is
    /// now (no jump: the scale and offset it starts from are the layers').</summary>
    void GlideTo(int step, double ax, double ay)
    {
        double s = Scale, to = WorldMapZoom.ScaleAt(step);
        if (gliding ? step == glideStep : to == s) return;
        if (to == s)
        {
            // back to the scale it is at: that is the step now
            SetGliding(false);
            Apply(s, X, Y, true);
            // a drag goes on from here
            if (dragFrom != null) { dragX = X; dragY = Y; dragMouseX = dragFrom.mouseX; dragMouseY = dragFrom.mouseY; }
            return;
        }
        if (!gliding)
        {
            (gw, gh) = MapSize();
            gpans = WorldMapZoom.Pans(gw, gh);
            // the frames between are below scale 1: zoom() (resetSelect) restores the open view from them, as from a step
            if (hasZoomFlag) host.RT.SetProperty(entity, zoomFlag, Rt.Box(false));
        }
        SetGliding(true);
        glideStep = step;
        g0 = s; g1 = to;
        gax = ax; gay = ay;
        gux = (ax - X) / s; guy = (ay - Y) / s;
        gt0 = Clock();
        // a drag on goes on from here
        if (dragFrom != null) { dragMouseX = dragFrom.mouseX; dragMouseY = dragFrom.mouseY; }
    }

    /// <summary>Puts the layers where the glide is now (<paramref name="end"/>: at its end, which is the step itself).</summary>
    void Advance(bool end)
    {
        double e = end ? 1 : WorldMapZoom.GlideEase((Clock() - gt0) / WorldMapZoom.GlideSeconds);
        double s = WorldMapZoom.GlideScale(g0, g1, e);
        double x = X, y = Y;
        if (gpans)
        {
            x = WorldMapZoom.Clamp(gax - gux * s, gw, WorldMapZoom.StartX, s);
            y = WorldMapZoom.Clamp(gay - guy * s, gh, WorldMapZoom.StartY, s);
        }
        if (e < 1) { Apply(s, x, y, false); return; }
        SetGliding(false);
        Apply(s, x, y, true);
        // a drag goes on from the step's view
        if (dragFrom != null) { dragX = x; dragY = y; dragMouseX = dragFrom.mouseX; dragMouseY = dragFrom.mouseY; }
    }

    /// <summary>Ends a glide at its step now (nothing when none runs). When the movie's own zoom() or zoomout() ran since
    /// the last frame, its view stands and the glide just ends.</summary>
    public void Settle()
    {
        if (gliding && layerCount > 0 && !MovieZoomed(Scale)) { Advance(true); return; }
        EndForMovie();
    }

    /// <summary>Whether the movie's own zoom() or zoomout() ran during a glide: the scale is not the one this view put,
    /// or zoom() set the flag a glide clears at its start (zoom() from scale 1 leaves the scale as it was). Reads one
    /// slot; allocates nothing.</summary>
    bool MovieZoomed(double s) => s != setScale || (hasZoomFlag && Rt.ToBoolean(host.RT.GetProperty(entity, zoomFlag)));

    /// <summary>The glide ends where the movie put the layers: its zoom also ran its updateIconTiles, so the tiles' flag is
    /// its now.</summary>
    void EndForMovie()
    {
        if (!gliding) return;
        SetGliding(false);
        tilesFlag = null;
        Remember();
    }

    /// <summary>
    /// Shows the field at (gx, gy, gz, size) where setInitalPos shows it, at the current scale. At scale 1 this is
    /// setInitalPos itself (the movie's call: it also records the field for its own zoom()); between, the same field
    /// centre goes to the same screen point (<see cref="WorldMapZoom.Focus"/>).
    /// </summary>
    public void Focus(int gx, int gy, int gz, int size)
    {
        Settle();
        double s = Scale;
        host.Invoke("setInitalPos", gx, gy, gz, size);
        if (layerCount == 0 || s >= WorldMapZoom.MaxScale) return;
        var c = host.RT.GetClass("scaleform.ms2.controls.dialog.WorldMap.WorldMapConstant");
        if (c == null) return;
        double x0 = Canvas(c, "getCanvasX", 0, 0, 0, size), y0 = Canvas(c, "getCanvasY", 0, 0, 0, size);
        // setInitalGrid's l1 / l2 are ints
        double dx = (int)(Canvas(c, "getCanvasX", gx, gy, gz, size) - x0), dy = (int)(Canvas(c, "getCanvasY", gx, gy, gz, size) - y0);
        var (w, h) = MapSize();
        if (!WorldMapZoom.Pans(w, h)) return;
        double x = WorldMapZoom.Clamp(WorldMapZoom.Focus(dx, x0 + TileHalfW * size, s), w, WorldMapZoom.StartX, s);
        double y = WorldMapZoom.Clamp(WorldMapZoom.Focus(dy, y0 + TileHalfH * size, s), h, WorldMapZoom.StartY, s);
        Apply(s, x, y);
    }

    /// <summary>WorldMapConstant.TileHalfW / TileHalfH: getCanvasX / getCanvasY put a tile of size n at the top left of its
    /// box, n * TileHalfW * 2 wide and n * TileHalfH * 2 high (a bigger tile starts that much further up and left).</summary>
    public const double TileHalfW = 50, TileHalfH = 26;

    double Canvas(AsClass c, string f, int gx, int gy, int gz, int size) => Rt.ToNumber(host.Invoke(c, f, gx, gy, gz, size));

    /// <summary>Puts the four layers at scale <paramref name="s"/> and offset (x, y), each mask on the same screen rectangle.</summary>
    void Apply(double s, double x, double y) => Apply(s, x, y, s != Scale);

    /// <summary><paramref name="settle"/>: the scale is a step's, so the movie's flag and the icon tiles follow it (a
    /// glide's frames between leave both).</summary>
    void Apply(double s, double x, double y, bool settle)
    {
        double ms = WorldMapZoom.MaskScale(s), mx = WorldMapZoom.MaskOffset(x, s), my = WorldMapZoom.MaskOffset(y, s);
        for (int i = 0; i < layerCount; i++)
        {
            var l = layers[i];
            l.scaleX = s; l.scaleY = s; l.x = x; l.y = y;
            if (l.mask is { } m) { m.scaleX = ms; m.scaleY = ms; m.x = mx; m.y = my; }
        }
        Remember();
        if (!settle) return;
        // the movie's own flag: zoom() (resetSelect: a world change, the close) restores the open view from anything but
        // scale 1, as it does from zoomout's
        if (hasZoomFlag) host.RT.SetProperty(entity, zoomFlag, Rt.Box(s >= WorldMapZoom.MaxScale));
        AdjustTiles(s);
    }

    void Remember() { setScale = Scale; setX = X; setY = Y; }

    /// <summary>The icon tiles at the current scale (the controller calls this when its tiles are all made: createMap's
    /// tiles take the movie's m_zoom, one of its two ends).</summary>
    public void AdjustTiles()
    {
        tilesFlag = null;
        tileCount = -1;
        if (layerCount == 0) return;
        HookTimer();
        if (Scale < WorldMapZoom.MaxScale) AdjustTiles(Scale);
    }

    /// <summary>
    /// After updateAdditional on the icon tile at <paramref name="index"/>: its makeRank puts the ranking's tooltip offset at
    /// zoomout's whenever the tile's flag is false, so at a scale between the two the tile's offsets go back to this scale's.
    /// </summary>
    public void AdjustTile(int index)
    {
        if (layerCount == 0) return;
        double s = Scale;
        if (s <= WorldMapZoom.MinScale || s >= WorldMapZoom.MaxScale) return;
        if (host.Get(entity, "m_iconmap") is not AsContainer icons || index < 1 || index >= icons.numChildren) return;
        if (icons.getChildAt(index) is not AsObject tile || host.Get(tile, "adjustZoom") is not AsFunction) return;
        Offset(Offsettable(host.Get(tile, "m_hitarea")), s);
        Offset(Offsettable(host.Get(tile, "m_ranking")), s);
    }

    // ---- sky fortress tracing: onTileComplete's m_timer (50 ms) runs onTimer -> SkyFortress.update -> tracingSkyFortress
    // -> moveCanvas, which bounds and masks the layers for scale 1 or 0.5 only ----

    // the movie's timer this view listens on, the sky fortress (getMoveableTile(1)) and the map size, read when the tiles
    // are all made (onTileComplete makes a new timer each time)
    AsEventDispatcher timer;
    AsDisplayObject fortress;
    double mapW, mapH;

    void HookTimer()
    {
        var t = host.Get(entity, "m_timer") as AsEventDispatcher;
        if (t != timer)
        {
            timer?.removeEventListener("timer", tick);
            timer = t;
            // after onTimer (lower priority): the trace is put right inside the same timer tick, before the frame draws
            timer?.addEventListener("timer", tick, false, -1);
        }
        fortress = host.Invoke("getMoveableTile", 1) as AsDisplayObject;
        (mapW, mapH) = MapSize();
    }

    /// <summary>
    /// The timer tick after onTimer: below scale 1, when the movie's tracing moved the layers (they are not where this view
    /// put them), the fortress goes to <see cref="WorldMapZoom.Trace"/>'s point inside this scale's bounds, the masks with
    /// it. At scale 1 the movie's own tracing stays. Reads a few numbers when nothing moved; allocates nothing.
    /// </summary>
    void OnTick(object e)
    {
        if (layerCount == 0 || fortress == null) return;
        double s = Scale;
        if (gliding)
        {
            // the movie's tracing moved the layers mid-glide: the glide goes on about the fortress's trace point
            if ((X == setX && Y == setY) || MovieZoomed(s)) return;
            gax = WorldMapZoom.MaskWidth * 0.5; gux = fortress.x - 50;
            gay = WorldMapZoom.MaskHeight * 0.5; guy = fortress.y - 50;
            Advance(false);
            return;
        }
        // moveCanvas moves nothing on a map smaller than the start point
        if (s >= WorldMapZoom.MaxScale || s != setScale || (X == setX && Y == setY) || !WorldMapZoom.Pans(mapW, mapH)) return;
        Apply(s, WorldMapZoom.Clamp(WorldMapZoom.Trace(fortress.x, WorldMapZoom.MaskWidth, s), mapW, WorldMapZoom.StartX, s),
                 WorldMapZoom.Clamp(WorldMapZoom.Trace(fortress.y, WorldMapZoom.MaskHeight, s), mapH, WorldMapZoom.StartY, s));
    }

    /// <summary>The movie's timer the tracing listens on (tests).</summary>
    public bool Tracing => timer != null && fortress != null;

    // the two-level flag the icon tiles last had from adjustZoom (null: not known, so the next pass sets it)
    bool? tilesFlag;
    // the icon tiles with an adjustZoom and their hit area and ranking icons, for the m_iconmap child count they were
    // read at (-1: read them again)
    readonly List<(AsObject Tile, AsDisplayObject Hit, AsDisplayObject Rank)> tiles = new();
    int tileCount = -1;
    static readonly Name AdjustZoomName = Name.Public("adjustZoom"), AdjustOffsetName = Name.Public("adjustTooltipOffset");

    /// <summary>
    /// updateIconTiles (private to the movie): each icon tile's adjustZoom with the movie's two-level flag, which sets its
    /// tooltip offsets for scale 1 or 0.5 (only when the flag changes, as the movie calls it only on its two zooms); below
    /// scale 1 the hit area's and ranking's offsets are then put at that scale's (<see cref="WorldMapZoom.TooltipOffset"/>,
    /// adjustZoom's own at 0.5). The calls go straight to the runtime with boxed small ints.
    /// </summary>
    void AdjustTiles(double s)
    {
        if (host.Get(entity, "m_iconmap") is not AsContainer icons) return;
        if (icons.numChildren != tileCount) ReadTiles(icons);
        bool flag = s >= WorldMapZoom.MaxScale;
        bool setFlag = tilesFlag != flag;
        tilesFlag = flag;
        foreach (var (tile, hit, rank) in tiles)
        {
            if (setFlag)
                host.RT.Guard("call", "adjustZoom", (host.RT, tile, Rt.Box(flag)),
                    static c => c.RT.CallProperty1(c.tile, AdjustZoomName, c.Item3));
            if (flag) continue;
            Offset(hit, s);
            Offset(rank, s);
        }
    }

    void ReadTiles(AsContainer icons)
    {
        tiles.Clear();
        tileCount = icons.numChildren;
        for (int i = 1; i < tileCount; i++)
        {
            if (icons.getChildAt(i) is not AsObject tile || host.Get(tile, "adjustZoom") is not AsFunction) continue;
            tiles.Add((tile, Offsettable(host.Get(tile, "m_hitarea")), Offsettable(host.Get(tile, "m_ranking"))));
        }
    }

    AsDisplayObject Offsettable(object icon) =>
        icon is AsDisplayObject d && host.Get(d, "adjustTooltipOffset") is AsFunction ? d : null;

    void Offset(AsDisplayObject d, double s)
    {
        if (d == null) return;
        host.RT.Guard("call", "adjustTooltipOffset", (host.RT, d, Rt.Box(WorldMapZoom.TooltipOffset(d.width, s))),
            static c => c.RT.CallProperty2(c.d, AdjustOffsetName, c.Item3, Rt.Box(0)));
    }

    /// <summary>
    /// Per frame, after anything else that moved the layers (the tracing tick above puts its own move right): at a scale
    /// between the movie's two, layers the movie moved with its two-level bounds go back inside this scale's bounds with
    /// their masks. Reads four numbers when nothing moved.
    /// </summary>
    public void Process()
    {
        if (layerCount == 0) return;
        double s = Scale, x = X, y = Y;
        if (gliding)
        {
            if (!MovieZoomed(s)) { Advance(false); return; }
            // the movie's own zoom() or zoomout() ran: its view stands
            EndForMovie();
            return;
        }
        if (s == setScale && x == setX && y == setY) return;
        // the movie's own zoom()/zoomout() also ran its updateIconTiles: the tiles' flag is its now
        if (s != setScale) tilesFlag = null;
        if (s != setScale || s <= WorldMapZoom.MinScale || s >= WorldMapZoom.MaxScale) { Remember(); return; }
        var (w, h) = MapSize();
        if (WorldMapZoom.Pans(w, h))
        {
            x = WorldMapZoom.Clamp(x, w, WorldMapZoom.StartX, s);
            y = WorldMapZoom.Clamp(y, h, WorldMapZoom.StartY, s);
        }
        Apply(s, x, y);
    }

    // ---- drag: onDragWorldMapDown / Move / Up with this scale's bounds ----

    internal void OnDown(object e)
    {
        if (layerCount == 0) return;
        EndDrag();
        // onDragWorldMapDown reads the cursor in the dialog's parent
        dragFrom = entity.Parent as AsDisplayObject ?? entity;
        dragMouseX = dragFrom.mouseX; dragMouseY = dragFrom.mouseY;
        dragX = X; dragY = Y;
        (dragW, dragH) = MapSize();
        dragStage = entity.stage;
        dragStage?.addEventListener("mouseUp", up);
        entity.addEventListener("mouseMove", move);
    }

    internal void OnMove(object e)
    {
        if (layerCount == 0 || dragFrom == null || !WorldMapZoom.Pans(dragW, dragH)) return;
        if (gliding)
        {
            // the glide's dialog point moves with the cursor; the next frame puts the layers there
            double mx = dragFrom.mouseX, my = dragFrom.mouseY;
            gax += mx - dragMouseX; gay += my - dragMouseY;
            dragMouseX = mx; dragMouseY = my;
            return;
        }
        double s = Scale;
        double x = WorldMapZoom.Clamp(dragX - (dragMouseX - dragFrom.mouseX), dragW, WorldMapZoom.StartX, s);
        double y = WorldMapZoom.Clamp(dragY - (dragMouseY - dragFrom.mouseY), dragH, WorldMapZoom.StartY, s);
        Apply(s, x, y);
    }

    internal void OnUp(object e) => EndDrag();

    void EndDrag()
    {
        entity?.removeEventListener("mouseMove", move);
        dragStage?.removeEventListener("mouseUp", up);
        dragStage = null;
        dragFrom = null;
    }

    /// <summary>Whether a drag is on (tests).</summary>
    public bool Dragging => dragFrom != null;
}
