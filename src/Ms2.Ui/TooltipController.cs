using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>
/// GFxMovieTooltip (gfxui/gfxmovietooltip.cpp; movie id 5, ./Data/Resource/gfx/CommonTooltip.gfx, gfxmanager.cpp:91), the
/// C++ side of the tooltip movie the client loads once for the run. The movie's root (CommonTooltip) sends
/// "initializeClass" from configUI; every other movie's TooltipManager sends "Tooltip" calls, which GFxMovieMain forwards
/// here (<see cref="UiHost.Tooltips"/>). The root's createTooltip makes the named tooltip class, places it by the owner
/// rectangle and gives it the data; destroyTooltip removes it.
/// </summary>
public sealed class TooltipController : UiController, ITooltipMovie
{
    public override string Movie => "CommonTooltip";
    protected override string EntityMethod => "createTooltip";
    protected override bool IsDialog => false;
    public override int LoadLayer => -1;   // its own movie (gfxmanager.cpp:1133), in no layer
    /// <summary>A GFxMovie, no UISwfEntity: no load visibility step.</summary>
    public override bool LoadSetsVisibility => false;

    AsObject root;                                  // m_90 (ASUIComponent of the root)
    readonly List<object> open = new();             // m_a0: the ids of the tooltips shown
    double lastCloseMs = double.NegativeInfinity;   // the movie clock when the last tooltip closed (TooltipDelay.Smooth)
    readonly Dictionary<AsDisplayObject, int> held = new();   // tooltips the delay option keeps hidden: their show timer

    /// <summary>How many tooltips the delay option keeps hidden on a timer now.</summary>
    public int Held => held.Count + (Native?.Shown.Count(t => t.Timer >= 0) ?? 0);

    /// <summary>The item tooltips the client draws itself; null leaves every tooltip to the movie. They share the movie's ids, delay,
    /// Esc and placement.</summary>
    public ItemTooltips Native { get; set; }

    (double Left, double Right) sides;
    /// <summary>Port extension, not in the client: the strips at the stage's sides a touch screen keeps clear (a camera hole, a
    /// round corner), in stage units; none on a PC. The next tooltip and the next <see cref="ItemTooltips.Relay"/> heed them.</summary>
    public (double Left, double Right) Sides
    {
        get => sides;
        set
        {
            sides = value;
            if (Native != null) Native.Sides = value;
        }
    }

    /// <summary>The ids of the tooltips shown, oldest first.</summary>
    public IReadOnlyList<object> Open => open;

    /// <summary>The movie's root, under which its tooltips are, the newest last; null before the movie gave it.</summary>
    public AsContainer Root => root as AsContainer;
    /// <summary>A tooltip came into the movie or left it (not one the client draws itself).</summary>
    public event Action MovieTooltipsChanged;

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>vfunc_4 @0x1422f0d00: "initializeClass"(root) keeps the root (after RegisterFormatFunction and
    /// InvokeCommonCallback, which the host runs for every movie); the movie's own "Tooltip" "destroyTooltip"(id).</summary>
    public override bool OnMovieEvent(string ev, object[] args)
    {
        if (Is(ev, "initializeClass"))
        {
            if (args.Length > 0 && args[0] is AsObject r) root = r;
            return true;
        }
        if (Is(ev, "Tooltip"))
        {
            if (args.Length > 1 && Is(Rt.ToString(args[0]), "destroyTooltip")) DestroyTooltip(args[1]);
            return true;
        }
        return false;
    }

    /// <summary>vfunc_3 @0x1422f0a90 (nothing before the root is known): "createTooltip"(id, data, rect) with both objects
    /// copied into this movie (GFxObjectAdapter), "destroyTooltip"(id).</summary>
    public void Call(string method, object[] args)
    {
        if (root == null) return;
        if (Is(method, "createTooltip"))
        {
            if (args.Length < 3) return;
            if (Native?.Takes(args[1]) == true) { CreateNative(args[0], (IReadOnlyDictionary<string, object>)args[1], args[2]); return; }
            DropNative(args[0]);
            CreateTooltip(args[0], Copy(args[1]), Copy(args[2]));
        }
        else if (Is(method, "destroyTooltip"))
        {
            if (args.Length < 1) return;
            DestroyTooltip(args[0]);
        }
    }

    /// <summary>VisitMembers into a new object: the members of an object, an empty one for anything else.</summary>
    object Copy(object v) => v is IDictionary<string, object> ? Host.ToAs(v) : Host.Obj();

    int Find(object id) => open.FindIndex(o => Equals(o, id) || (IsNumber(o) && IsNumber(id) && Rt.ToNumber(o) == Rt.ToNumber(id)));
    static bool IsNumber(object o) => o is int or uint or double or float or long;

    /// <summary>CreateTooltip @0x1422f1150: the id joins the list if new, then the root's createTooltip.</summary>
    void CreateTooltip(object id, object data, object rect)
    {
        var rt = Host.Player.RT;
        // Classic (the default) adds nothing to the open: no lookup, no timer
        int mode = TooltipDelay.Mode;
        double? wait = mode == TooltipDelay.Classic ? null
            : TooltipDelay.Wait(mode, AnotherShown(id) ? 0 : rt.TimerMs - lastCloseMs);
        // a text or world map tooltip hides itself for data.onDelay (setTimeout; 1 ms at least, a 0 would mean 300 to
        // the sender's TooltipManager); every other kind ignores it
        if (wait is { } w && !(Host.Get(data, "onDelay") is null or Undefined)) Host.Set(data, "onDelay", Math.Max(1, w));
        if (Find(id) < 0) open.Add(id);
        // the root makes the class data.tooltip names (getDefinitionByName); it takes the client's private method names first
        if (Host.Get(data, "tooltip") is string cls && cls.Length > 0 && Host.Player.RT.GetClass(cls) is { } c) ScaleformPrivateNames.Share(c);
        int before = (root as AsContainer)?.numChildren ?? 0;
        Host.Invoke(root, "createTooltip", id, data, rect);
        // the root adds the new tooltip as its last child (addChild, then the placement)
        if (root is AsContainer r && r.numChildren > before)
        {
            var tip = r.getChildAt(r.numChildren - 1);
            Place(tip, rect);
            if (wait is { } ms) Delay(tip, ms);
        }
        MovieTooltipsChanged?.Invoke();
    }

    /// <summary>The same for an item tooltip the client draws: the movie's own one of this id goes, and a native one is made anew.</summary>
    void CreateNative(object id, IReadOnlyDictionary<string, object> data, object rect)
    {
        var rt = Host.Player.RT;
        int mode = TooltipDelay.Mode;
        double wait = mode == TooltipDelay.Classic ? 0 : TooltipDelay.Wait(mode, AnotherShown(id) ? 0 : rt.TimerMs - lastCloseMs) ?? 0;
        if (Find(id) < 0) open.Add(id);
        else if (!DropNative(id)) { Closed(id); Host.Invoke(root, "destroyTooltip", id); MovieTooltipsChanged?.Invoke(); }
        var r = rect as IReadOnlyDictionary<string, object>;
        var tip = Native.Add(id, data, (Side("x"), Side("y"), Side("width"), Side("height")), Host.Player.StageW, Host.Player.StageH, wait <= 0);
        if (wait > 0)
            tip.Timer = rt.AddTimeout(new AsPlainFunction(rt, new NativeMethod("tooltipDelay", (_, _) => { Native?.Show(tip); return null; })),
                (uint)wait, Array.Empty<object>(), false);

        double Side(string name) => r != null && r.TryGetValue(name, out object v) && Rt.ToNumber(v) is var n && !double.IsNaN(n) ? n : 0;
    }

    /// <summary>Takes the native tooltip of <paramref name="id"/> off, false when there is none.</summary>
    bool DropNative(object id)
    {
        if (Native?.Find(id) is not { } tip) return false;
        StopTimer(tip);
        if (tip.Visible && TooltipDelay.Mode != TooltipDelay.Classic) lastCloseMs = Host.Player.RT.TimerMs;
        return Native.Remove(tip);
    }

    void StopTimer(ItemTip tip)
    {
        if (tip.Timer >= 0) Host.Player.RT.ClearTimeout(tip.Timer);
        tip.Timer = -1;
    }

    /// <summary>The mouse over the native tooltips (stage units); a pinned one closes by its button.</summary>
    public void NativeMouse(double x, double y, bool down, bool up)
    {
        if (Native?.Mouse(x, y, down, up) is { } closed) DestroyTooltip(closed.Id);
    }

    /// <summary>The native tooltips go to the movie: the player took the original ones back, or a picture of them is missing.</summary>
    public void NativeToMovie()
    {
        if (Native == null || Native.Shown.Count == 0) return;
        var tips = new List<ItemTip>(Native.Shown);
        foreach (var tip in tips) DropNative(tip.Id);
        foreach (var tip in tips)
            CreateTooltip(tip.Id, Host.ToAs(tip.Data), Host.ToAs(new Dictionary<string, object>
                { ["x"] = tip.Owner.X, ["y"] = tip.Owner.Y, ["width"] = tip.Owner.W, ["height"] = tip.Owner.H }));
    }

    /// <summary>The tooltip delay option on a new tooltip (<see cref="TooltipDelay"/>): no wait shows one the movie hid for
    /// its onDelay at once; a wait hides one the movie showed at once until a movie timer <paramref name="ms"/> later
    /// (one hidden by the movie already waits <paramref name="ms"/> on its own timer).</summary>
    void Delay(AsDisplayObject tip, double ms)
    {
        if (ms <= 0) { if (!tip.visible) tip.visible = true; return; }
        if (!tip.visible) return;
        tip.visible = false;
        var rt = Host.Player.RT;
        held[tip] = rt.AddTimeout(new AsPlainFunction(rt, new NativeMethod("tooltipDelay", (_, _) =>
        {
            // one the movie took off its root meanwhile (replaced under its id, or closed before its own close call
            // reached the host) stays hidden
            if (held.Remove(tip) && tip.Parent == root) tip.visible = true;
            return null;
        })), (uint)ms, Array.Empty<object>(), false);
    }

    /// <summary>Another tooltip than <paramref name="id"/>'s shows on the root now: one held by the delay option, or a label
    /// still hidden for its onDelay, does not count.</summary>
    bool AnotherShown(object id)
    {
        if (Native != null)
            foreach (var t in Native.Shown) if (t.Visible && !ItemTooltips.Same(t.Id, id)) return true;
        if (root is not AsContainer r) return false;
        double own = Rt.ToNumber(id);
        for (int i = 0; i < r.numChildren; i++)
            if (r.getChildAt(i) is { visible: true } c && Has(c, "getTooltipID") && Rt.ToNumber(Host.Invoke(c, "getTooltipID")) != own) return true;
        return false;
    }

    /// <summary>A tooltip closes: its delay timer stops, and when it showed, the movie clock is kept for
    /// <see cref="TooltipDelay.Smooth"/> (one closed while it still waited, as on a sweep over a bag, starts no grace).
    /// Every held one off the root stops too: one the movie replaced under the id (or took off before its own close call
    /// reached the host) has no other close. Classic with nothing held does no lookup.</summary>
    void Closed(object id)
    {
        if (TooltipDelay.Mode == TooltipDelay.Classic && held.Count == 0) return;
        var shown = TooltipById(id);
        if (shown is { visible: true }) lastCloseMs = Host.Player.RT.TimerMs;
        if (held.Count == 0) return;
        if (shown != null && held.Remove(shown, out int own)) Host.Player.RT.ClearTimeout(own);
        foreach (var (t, timer) in held)
            if (t.Parent != root) { gone.Add(t); Host.Player.RT.ClearTimeout(timer); }
        foreach (var t in gone) held.Remove(t);
        gone.Clear();
    }

    readonly List<AsDisplayObject> gone = new();   // Closed's scratch: held tooltips off the root

    /// <summary>The shown tooltip of <paramref name="id"/> (as the root's private getTooltipByID: the root's child whose
    /// getTooltipID is the id), null when none.</summary>
    public AsDisplayObject TooltipById(object id)
    {
        if (root is not AsContainer r) return null;
        for (int i = 0; i < r.numChildren; i++)
            if (r.getChildAt(i) is { } c && Has(c, "getTooltipID") && Rt.ToNumber(Host.Invoke(c, "getTooltipID")) == Rt.ToNumber(id)) return c;
        return null;
    }

    /// <summary>The host's fix to where the movie put a new tooltip (<see cref="TooltipPlacement"/>): the root placed it
    /// once (calcInitPosition, Tooltip.setPositionInStage); only its y is moved. The movie measures the tooltip on each ask
    /// (an item tooltip's height alone is about 6 KB): its width is asked only where it decides, above the owner.</summary>
    void Place(AsDisplayObject tip, object rect)
    {
        var (x, y, align) = Spot(tip);
        double h = Rt.ToNumber(Host.Invoke(tip, "getRealH"));
        double w = TooltipPlacement.AboveOwner(align) || sides != default ? Rt.ToNumber(Host.Invoke(tip, "getRealW")) : 0;
        var owner = (Rt.ToNumber(Host.Get(rect, "x")), Rt.ToNumber(Host.Get(rect, "y")), Rt.ToNumber(Host.Get(rect, "width")), Rt.ToNumber(Host.Get(rect, "height")));
        if (double.IsNaN(x + y + w + h) || h <= 0) return;
        var (_, ny) = TooltipPlacement.Fix(x, y, w, h, owner, align, Host.Player.StageW, Host.Player.StageH);
        if (ny != y) Host.Set(tip, "y", ny);
        if (sides != default && TooltipPlacement.Clear(x, w, sides, Host.Player.StageW) is var nx && nx != x) Host.Set(tip, "x", nx);
    }

    /// <summary>Where the movie put <paramref name="tip"/> (its display x and y) and its align (Tooltip's m_tooltipAlign),
    /// read on every open.</summary>
    internal (double X, double Y, int Align) Spot(AsDisplayObject tip) => (tip.x, tip.y, (int)Rt.ToNumber(Align(tip)));

    /// <summary><paramref name="o"/>'s class has a method <paramref name="local"/> (the root also holds the movie's other
    /// clips, which have no getTooltipID).</summary>
    static bool Has(AsObject o, string local)
    {
        if (o.Traits != null)
            foreach (var b in o.Traits.All)
                if (b.Local == local && b.Kind == BindingKind.Method) return true;
        return false;
    }

    /// <summary>The value of <paramref name="o"/>'s slot m_tooltipAlign in whatever namespace the movie keeps it (it is not
    /// public there: the host's public Get does not reach it); undefined when none. The slot's name is found once per class.</summary>
    object Align(AsObject o)
    {
        if (o.Traits == null) return Rt.Undef;
        if (!alignNames.TryGetValue(o.Traits, out var name))
        {
            foreach (var b in o.Traits.All)
                if (b.Local == "m_tooltipAlign" && b.Kind == BindingKind.Slot) { name = new Name(b.Local, new[] { b.Ns }); break; }
            alignNames[o.Traits] = name;
        }
        return name == null ? Rt.Undef : Host.Player.RT.GetProperty(o, name.Value);
    }

    readonly Dictionary<TraitTable, Name?> alignNames = new();   // a class's m_tooltipAlign slot name, null when it has none

    /// <summary>DestroyTooltip @0x1422f12b0: the id leaves the list, then the root's destroyTooltip.</summary>
    void DestroyTooltip(object id)
    {
        int i = Find(id);
        if (i >= 0) open.RemoveAt(i);
        if (root == null || DropNative(id)) return;
        Closed(id);
        Host.Invoke(root, "destroyTooltip", id);
        MovieTooltipsChanged?.Invoke();
    }

    /// <summary>DestroyTooltips @0x1422f1020: every shown tooltip is destroyed (false when none was: the Esc goes on). Every
    /// delay timer stops and the Smooth grace ends: after an Esc or a relog the next tooltip waits as a first one.</summary>
    public bool DestroyTooltips()
    {
        bool any = open.Count > 0;
        if (root != null)
            foreach (var id in open) Host.Invoke(root, "destroyTooltip", id);
        open.Clear();
        StopHeld();
        Native?.Clear();
        lastCloseMs = double.NegativeInfinity;
        if (any) MovieTooltipsChanged?.Invoke();
        return any;
    }

    /// <summary>The delay option changed (<see cref="TooltipDelay.Mode"/>): the Smooth grace ends, and outside Smooth every
    /// tooltip still held shows at once (Instant shows at once; Classic shows an item tooltip at once, and the movie's own
    /// onDelay timer still holds a label it hid).</summary>
    public void DelayModeChanged()
    {
        lastCloseMs = double.NegativeInfinity;
        if (TooltipDelay.Mode == TooltipDelay.Smooth) return;
        if (Native != null)
            for (int i = 0; i < Native.Shown.Count; i++) { StopTimer(Native.Shown[i]); Native.Show(Native.Shown[i]); }
        if (held.Count == 0) return;
        foreach (var (t, timer) in held)
        {
            Host.Player.RT.ClearTimeout(timer);
            if (t.Parent == root) t.visible = true;
        }
        held.Clear();
    }

    /// <summary>The window lost its focus: every tooltip still waiting to show (held by the delay option, or a label on its
    /// own onDelay) closes, and the Smooth grace ends; a shown one stays, as in the client. Classic keeps the movie's own.</summary>
    public void DropWaiting()
    {
        if (TooltipDelay.Mode == TooltipDelay.Classic || root == null) return;
        for (int i = open.Count - 1; i >= 0; i--)
            if (Native?.Find(open[i]) is { } tip ? !tip.Visible : TooltipById(open[i]) is not { visible: true }) DestroyTooltip(open[i]);
        StopHeld();
        lastCloseMs = double.NegativeInfinity;
    }

    /// <summary>Every delay timer stops; the tooltips stay as they are.</summary>
    void StopHeld()
    {
        if (Native != null) foreach (var t in Native.Shown) StopTimer(t);
        if (held.Count == 0) return;
        foreach (var (_, timer) in held) Host.Player.RT.ClearTimeout(timer);
        held.Clear();
    }
}
