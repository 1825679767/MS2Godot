namespace Ms2.Avm2.Flash;

[AsClass("flash.events.EventDispatcher")]
public class AsEventDispatcher : AsObject
{
    /// <summary>One listener: its event type and phase (capture or not), in the order the phase's listeners are called.</summary>
    struct Listener { public string Type; public AsFunction F; public int Priority; public bool Capture; }

    // every listener of both phases in one array: an object keeps one or two, and per type and phase a map of lists made
    // a dictionary, a list and a listener object for each (some 0.4 KB per listener, GitHub issue #12)
    Listener[] listeners;
    int listenerCount;

    bool Is(int i, string type, bool useCapture) => listeners[i].Capture == useCapture && string.Equals(listeners[i].Type, type, StringComparison.Ordinal);

    /// <summary>Whether the object has a listener of <paramref name="type"/> in that phase.</summary>
    bool Has(string type, bool useCapture)
    {
        for (int i = 0; i < listenerCount; i++) if (Is(i, type, useCapture)) return true;
        return false;
    }
    AsObject target;

    [AsCtor] void Ctor(object[] a) { target = a.Length > 0 ? a[0] as AsObject : null; }

    public Runtime RT => Class.Runtime;

    /// <summary>Events Flash sends to every listener whether or not the object is on the stage.</summary>
    public static readonly HashSet<string> BroadcastTypes = new() { "enterFrame", "exitFrame", "frameConstructed", "render", "activate", "deactivate" };

    [As] public void addEventListener(string type, AsFunction listener, bool useCapture = false, int priority = 0, bool useWeakReference = false)
    {
        if (type == null || listener == null) return;
        // higher priority first, then in the order added: the new one goes before the first listener of its type and phase
        // with a lower priority, else after every listener
        int at = listenerCount;
        for (int i = listenerCount - 1; i >= 0; i--)
        {
            if (!Is(i, type, useCapture)) continue;
            if (Rt.StrictEquals(listeners[i].F, listener)) return;
            if (listeners[i].Priority < priority) at = i;
        }
        if (listeners == null) listeners = new Listener[2];
        else if (listenerCount == listeners.Length) Array.Resize(ref listeners, listenerCount * 2);
        Array.Copy(listeners, at, listeners, at + 1, listenerCount - at);
        listeners[at] = new Listener { Type = type, F = listener, Priority = priority, Capture = useCapture };
        listenerCount++;
        if (BroadcastTypes.Contains(type)) RT.Player?.Broadcast(type, this, true);
    }

    [As] public void removeEventListener(string type, AsFunction listener, bool useCapture = false)
    {
        if (type == null || !Has(type, useCapture)) return;
        int n = 0;
        for (int i = 0; i < listenerCount; i++)
            if (!Is(i, type, useCapture) || !Rt.StrictEquals(listeners[i].F, listener)) listeners[n++] = listeners[i];
        Array.Clear(listeners, n, listenerCount - n);
        listenerCount = n;
        if (BroadcastTypes.Contains(type) && !hasEventListener(type)) RT.Player?.Broadcast(type, this, false);
    }

    [As] public bool hasEventListener(string type)
    {
        for (int i = 0; i < listenerCount; i++) if (string.Equals(listeners[i].Type, type ?? "", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>How many listeners of <paramref name="type"/> the object holds in that phase (tests: a listener added
    /// again and again must not pile up).</summary>
    internal int ListenerCount(string type, bool useCapture = false)
    {
        int n = 0;
        for (int i = 0; i < listenerCount; i++) if (Is(i, type, useCapture)) n++;
        return n;
    }

    /// <summary>
    /// Every listener of this object goes (Loader::unloadAndStop's ForceShutdown drops the loaded content's listeners,
    /// sfr_as3_19.cpp:8453): the broadcast kinds stop hearing it too, so a detached object gets no more enterFrame.
    /// </summary>
    internal void RemoveAllListeners()
    {
        // both phases' kinds: an enterFrame added with useCapture is a broadcast listener too (addEventListener), and the
        // player kept the object (and ran its broadcasts) after its listeners went
        for (int i = 0; i < listenerCount; i++)
            if (BroadcastTypes.Contains(listeners[i].Type)) RT.Player?.Broadcast(listeners[i].Type, this, false);
        if (listeners != null) Array.Clear(listeners, 0, listenerCount);
        listenerCount = 0;
    }

    /// <summary>
    /// EventDispatcher::RemoveListenersForMovieDef (@0x14246c700, sfr_as3_09.cpp:3249, RemoveMovieDefListeners @0x14246c530):
    /// the listeners, of both phases, whose function was loaded from the movie <paramref name="movieKey"/> go. A bound method
    /// (kVTableInd / kVTableIndClosure) takes the file of its receiver's traits; any other function value takes the traits
    /// of Function, which come from no file, so a function literal stays (as the movie's setInterval does in
    /// <see cref="Runtime.ShutdownTimersForMovieDef"/>).
    /// </summary>
    internal void RemoveListenersForMovieDef(string movieKey)
    {
        int n = 0;
        List<string> gone = null;
        for (int i = 0; i < listenerCount; i++)
        {
            if (listeners[i].F is AsMethodClosure mc && string.Equals(mc.Receiver switch { AsClass c => c.MovieKey, AsObject o => o.Class?.MovieKey, _ => null },
                    movieKey, StringComparison.OrdinalIgnoreCase))
            {
                if (BroadcastTypes.Contains(listeners[i].Type)) (gone ??= new()).Add(listeners[i].Type);
                continue;
            }
            listeners[n++] = listeners[i];
        }
        if (n == listenerCount) return;
        Array.Clear(listeners, n, listenerCount - n);
        listenerCount = n;
        if (gone != null)
            foreach (var type in gone)
                if (!hasEventListener(type)) RT.Player?.Broadcast(type, this, false);
    }

    [As] public bool willTrigger(string type)
    {
        for (AsObject o = this; o != null; o = (o as AsDisplayObject)?.Parent)
            if (o is AsEventDispatcher d && d.hasEventListener(type)) return true;
        return false;
    }

    [As] public bool dispatchEvent(AsEvent e)
    {
        if (e == null) throw RT.TypeError("Error #2007: Parameter event must be non-null.");
        if (e.Dispatched)
        {
            var c = RT.CallProperty(e, Name.Public("clone"), Array.Empty<object>()) as AsEvent;
            if (c != null) e = c;
        }
        return Dispatch(e);
    }

    /// <summary>Capture, target and bubble phases along the display list.</summary>
    public bool Dispatch(AsEvent e)
    {
        var tgt = target ?? this;
        if (tgt is AsDisplayObject seen) seen.Seen = true;
        e.Dispatched = true;
        e.Target = tgt;
        // the ancestors as they are at the start (pooled; none for an object off the display list)
        int n = 0;
        if (this is AsDisplayObject d) for (var p = d.Parent; p != null; p = p.Parent) n++;
        var path = n > 0 ? System.Buffers.ArrayPool<AsEventDispatcher>.Shared.Rent(n) : Array.Empty<AsEventDispatcher>();
        if (n > 0) { int k = 0; for (var p = ((AsDisplayObject)this).Parent; p != null; p = p.Parent) path[k++] = p; }
        try
        {
            // capture: from the top down; a listener that threw ends the dispatch and marks the phase's display object
            // (EventDispatcher::Dispatch, sfr_as3_09.cpp: each phase stops when DispatchSingleEvent returns false, and
            // Mask_ExecutionAborted goes on chain[i]'s display object, or on dobj at the target)
            bool ok = true;
            e.Phase = 1;
            for (int i = n - 1; i >= 0 && ok && !e.Stopped; i--) ok = path[i].Fire(e, true) || Aborted(path[i]);
            if (ok && !e.Stopped) { e.Phase = 2; ok = Fire(e, false) || Aborted(this); }
            if (ok && e.bubbles)
            {
                e.Phase = 3;
                for (int i = 0; i < n && ok; i++) { if (e.Stopped) break; ok = path[i].Fire(e, false) || Aborted(path[i]); }
            }
        }
        finally { if (n > 0) { Array.Clear(path, 0, n); System.Buffers.ArrayPool<AsEventDispatcher>.Shared.Return(path); } }
        e.CurrentTarget = null;
        e.Phase = 0;
        return !e.Prevented;
    }

    /// <summary>A listener of <paramref name="o"/> threw: a display object is marked (the client's <c>if (dobj)</c>); false.</summary>
    static bool Aborted(AsEventDispatcher o)
    {
        if (o is AsDisplayObject d) d.ExecutionAborted = true;
        return false;
    }

    /// <summary>The most calls of one object's listeners for one event type that may run inside one another. A chain that
    /// ends by itself goes 2 deep in the movies we run (a text input's formatter setting the text it was sent: TextInputMeso,
    /// TextInputToken; a button's select); 4 leaves room for a chain one or two steps longer, and an endless one (the skill
    /// slot's MOUSE_DOWN re-dispatch) still stops some 30 times sooner than the client's 128 frames.</summary>
    public const int MaxNestedFires = 4;
    [ThreadStatic] static List<(AsEventDispatcher, string, bool)> firingList;
    static List<(AsEventDispatcher, string, bool)> firing => firingList ??= new();

    /// <summary>Calls this object's listeners of <paramref name="e"/>'s type. An AS3 exception from a listener is output and
    /// ignored and the rest of the listeners are skipped (EventDispatcher::DispatchSingleEvent, sfr_as3_09.cpp:
    /// OutputAndIgnoreException, rv = false, break); false then, and the dispatch stops. dispatchEvent itself does not throw it.</summary>
    internal bool Fire(AsEvent e, bool useCapture)
    {
        if (!Has(e.type, useCapture)) return true;
        // a listener that dispatches its own event type on the same object again (SkillSlot.handleMousePress re-dispatches a
        // bubbling MOUSE_DOWN that bubbles back to itself) recurses until the VM's 128 frame limit throws Error #1023 in a
        // listener, output and ignored here; every level costs a dispatch and the error's stack. This object's nested calls
        // of the type are counted and the call that would be the MaxNestedFires + 1th throws the same error at once: the
        // listener that overflowed is output and ignored and the dispatch ends the same way, in a few frames instead of 128.
        int nested = 0;
        foreach (var (o, t, c) in firing) if (ReferenceEquals(o, this) && c == useCapture && string.Equals(t, e.type, StringComparison.Ordinal)) nested++;
        if (nested >= MaxNestedFires)
        {
            RT.OutputError("listener", e.type, RT.MakeError("Error", "Error #1023: Stack overflow occurred.", 1023));
            return false;
        }
        e.CurrentTarget = target ?? this;
        // the listeners as they are now, in a pooled copy (one added or removed by a listener does not change this dispatch)
        int n = 0;
        for (int i = 0; i < listenerCount; i++) if (Is(i, e.type, useCapture)) n++;
        var ls = System.Buffers.ArrayPool<AsFunction>.Shared.Rent(n);
        for (int i = 0, k = 0; k < n; i++) if (Is(i, e.type, useCapture)) ls[k++] = listeners[i].F;
        firing.Add((this, e.type, useCapture));
        try
        {
            for (int i = 0; i < n; i++)
            {
                if (e.StoppedNow) break;
                try { ls[i].Call1(null, e); }
                catch (AsThrow t) { RT.OutputError("listener", e.type, t); return false; }
            }
        }
        finally { firing.RemoveAt(firing.Count - 1); Array.Clear(ls, 0, n); System.Buffers.ArrayPool<AsFunction>.Shared.Return(ls); }
        return true;
    }

    /// <summary>
    /// Whether an event of <paramref name="type"/> dispatched from here calls any listener: an ancestor's capture listener,
    /// this object's own (target phase, its bubble listeners) or, for a bubbling event, an ancestor's bubble listener (the phases of
    /// <see cref="Dispatch"/>). willTrigger also counts the ancestors' bubble listeners of an event that does not bubble,
    /// which never hear it: a clip whose own addedToStage listener is a bubble one would make an event for every child
    /// a timeline places under it. With no listener called, no listener can add one during the dispatch either.
    /// </summary>
    internal bool Reaches(string type, bool bubbles)
    {
        if (Has(type, false)) return true;
        for (var p = (this as AsDisplayObject)?.Parent; p != null; p = p.Parent)
            if (p.Has(type, true) || bubbles && p.Has(type, false)) return true;
        return false;
    }

    /// <summary>Makes and dispatches a plain event of a native class (Event, MouseEvent ...), when a listener would hear it.</summary>
    public bool Send(string cls, string type, bool bubbles = false, Action<AsEvent> init = null)
    {
        if (type == null || !Reaches(type, bubbles)) return true;
        var e = (AsEvent)RT.GetClass(cls).Construct(type, Rt.Box(bubbles));
        init?.Invoke(e);
        return Dispatch(e);
    }
}

[AsClass("flash.events.Event", "Object")]
public class AsEvent : AsObject
{
    [As] public const string ACTIVATE = "activate", ADDED = "added", ADDED_TO_STAGE = "addedToStage", CANCEL = "cancel", CHANGE = "change",
        CLEAR = "clear", CLOSE = "close", COMPLETE = "complete", CONNECT = "connect", COPY = "copy", CUT = "cut", DEACTIVATE = "deactivate",
        ENTER_FRAME = "enterFrame", EXIT_FRAME = "exitFrame", FRAME_CONSTRUCTED = "frameConstructed", FULLSCREEN = "fullScreen", ID3 = "id3",
        INIT = "init", MOUSE_LEAVE = "mouseLeave", OPEN = "open", PASTE = "paste", REMOVED = "removed", REMOVED_FROM_STAGE = "removedFromStage",
        RENDER = "render", RESIZE = "resize", SCROLL = "scroll", SELECT = "select", SELECT_ALL = "selectAll", SOUND_COMPLETE = "soundComplete",
        TAB_CHILDREN_CHANGE = "tabChildrenChange", TAB_ENABLED_CHANGE = "tabEnabledChange", TAB_INDEX_CHANGE = "tabIndexChange", UNLOAD = "unload";
    [As] public string type { get; set; }
    [As] public bool bubbles { get; set; }
    [As] public bool cancelable { get; set; }
    internal bool Dispatched, Stopped, StoppedNow, Prevented;
    internal int Phase;
    internal AsObject Target, CurrentTarget;
    [As] public AsObject target => Target;
    [As] public AsObject currentTarget => CurrentTarget;
    [As] public int eventPhase => Phase;
    [AsCtor] protected virtual void Ctor(object[] a)
    {
        type = a.Length > 0 ? Rt.ToString(a[0]) : null;
        bubbles = a.Length > 1 && Rt.ToBoolean(a[1]);
        cancelable = a.Length > 2 && Rt.ToBoolean(a[2]);
    }
    /// <summary>Makes a pooled event like one just constructed as (type, false, false), not yet dispatched.</summary>
    internal void Rent(string t)
    {
        type = t; bubbles = false; cancelable = false;
        Dispatched = Stopped = StoppedNow = Prevented = false;
        Phase = 0; Target = null; CurrentTarget = null;
    }
    [As] public AsEvent clone()
    {
        var e = (AsEvent)Class.Construct(type, Rt.Box(bubbles), Rt.Box(cancelable));
        CopyTo(e);
        return e;
    }
    protected virtual void CopyTo(AsEvent e) { }
    [As] public void stopPropagation() => Stopped = true;
    [As] public void stopImmediatePropagation() { Stopped = true; StoppedNow = true; }
    [As] public void preventDefault() { if (cancelable) Prevented = true; }
    [As] public bool isDefaultPrevented() => Prevented;
    [As("toString")] public string ToAsString() => $"[{Class?.LocalName} type=\"{type}\" bubbles={bubbles} cancelable={cancelable} eventPhase={Phase}]";
    [As] public string formatToString(string className, params object[] args) => "[" + className + " " + string.Join(" ", args.Select(Rt.ToString)) + "]";
}

[AsClass("flash.events.MouseEvent", "flash.events.Event")]
public class AsMouseEvent : AsEvent
{
    [As] public new const string CLICK = "click", DOUBLE_CLICK = "doubleClick", MOUSE_DOWN = "mouseDown", MOUSE_MOVE = "mouseMove", MOUSE_OUT = "mouseOut",
        MOUSE_OVER = "mouseOver", MOUSE_UP = "mouseUp", MOUSE_WHEEL = "mouseWheel", ROLL_OUT = "rollOut", ROLL_OVER = "rollOver",
        MIDDLE_CLICK = "middleClick", MIDDLE_MOUSE_DOWN = "middleMouseDown", MIDDLE_MOUSE_UP = "middleMouseUp",
        RIGHT_CLICK = "rightClick", RIGHT_MOUSE_DOWN = "rightMouseDown", RIGHT_MOUSE_UP = "rightMouseUp", CONTEXT_MENU = "contextMenu";
    [As] public double localX { get; set; }
    [As] public double localY { get; set; }
    [As] public AsObject relatedObject { get; set; }
    [As] public bool ctrlKey { get; set; }
    [As] public bool altKey { get; set; }
    [As] public bool shiftKey { get; set; }
    [As] public bool buttonDown { get; set; }
    [As] public int delta { get; set; }
    public double StageX, StageY;
    /// <summary>The button of a player-made event (EventDispatcher::CreateMouseEventObject, sfr_as3_09.cpp:2325-2328, writes
    /// MouseEventEx.buttonIdx = evtId.ButtonId). The client's VM has MouseEventEx built in; a movie whose ABC does not declare
    /// it still gets the index here, which Main's right-button listeners read.</summary>
    public int ButtonIdx;
    [As] public double stageX => Target is AsDisplayObject d ? d.LocalToGlobal(localX, localY).X : StageX;
    [As] public double stageY => Target is AsDisplayObject d ? d.LocalToGlobal(localX, localY).Y : StageY;
    [As] public void updateAfterEvent() { }
    [AsCtor] protected override void Ctor(object[] a)
    {
        base.Ctor(a.Length > 1 ? a : new object[] { a.Length > 0 ? a[0] : null, Rt.True });
        double N(int i) => a.Length > i ? Rt.ToNumber(a[i]) : 0;
        localX = N(3); localY = N(4); relatedObject = a.Length > 5 ? a[5] as AsObject : null;
        ctrlKey = a.Length > 6 && Rt.ToBoolean(a[6]); altKey = a.Length > 7 && Rt.ToBoolean(a[7]); shiftKey = a.Length > 8 && Rt.ToBoolean(a[8]);
        buttonDown = a.Length > 9 && Rt.ToBoolean(a[9]); delta = a.Length > 10 ? Rt.ToInt32(a[10]) : 0;
    }
    protected override void CopyTo(AsEvent e)
    {
        if (e is not AsMouseEvent m) return;
        m.localX = localX; m.localY = localY; m.relatedObject = relatedObject; m.ctrlKey = ctrlKey; m.altKey = altKey; m.shiftKey = shiftKey;
        m.buttonDown = buttonDown; m.delta = delta; m.StageX = StageX; m.StageY = StageY;
    }
}

[AsClass("flash.events.KeyboardEvent", "flash.events.Event")]
public class AsKeyboardEvent : AsEvent
{
    [As] public const string KEY_DOWN = "keyDown", KEY_UP = "keyUp";
    [As] public uint charCode { get; set; }
    [As] public uint keyCode { get; set; }
    [As] public uint keyLocation { get; set; }
    [As] public bool ctrlKey { get; set; }
    [As] public bool altKey { get; set; }
    [As] public bool shiftKey { get; set; }
    [As] public void updateAfterEvent() { }
    [AsCtor] protected override void Ctor(object[] a)
    {
        base.Ctor(a.Length > 1 ? a : new object[] { a.Length > 0 ? a[0] : null, Rt.True });
        charCode = a.Length > 3 ? Rt.ToUint32(a[3]) : 0; keyCode = a.Length > 4 ? Rt.ToUint32(a[4]) : 0; keyLocation = a.Length > 5 ? Rt.ToUint32(a[5]) : 0;
        ctrlKey = a.Length > 6 && Rt.ToBoolean(a[6]); altKey = a.Length > 7 && Rt.ToBoolean(a[7]); shiftKey = a.Length > 8 && Rt.ToBoolean(a[8]);
    }
    protected override void CopyTo(AsEvent e)
    {
        if (e is not AsKeyboardEvent k) return;
        k.charCode = charCode; k.keyCode = keyCode; k.keyLocation = keyLocation; k.ctrlKey = ctrlKey; k.altKey = altKey; k.shiftKey = shiftKey;
    }
}

[AsClass("flash.events.FocusEvent", "flash.events.Event")]
public class AsFocusEvent : AsEvent
{
    [As] public const string FOCUS_IN = "focusIn", FOCUS_OUT = "focusOut", KEY_FOCUS_CHANGE = "keyFocusChange", MOUSE_FOCUS_CHANGE = "mouseFocusChange";
    [As] public AsObject relatedObject { get; set; }
    [As] public bool shiftKey { get; set; }
    [As] public uint keyCode { get; set; }
    [AsCtor] protected override void Ctor(object[] a)
    {
        base.Ctor(a.Length > 1 ? a : new object[] { a.Length > 0 ? a[0] : null, Rt.True });
        relatedObject = a.Length > 3 ? a[3] as AsObject : null; shiftKey = a.Length > 4 && Rt.ToBoolean(a[4]); keyCode = a.Length > 5 ? Rt.ToUint32(a[5]) : 0;
    }
    protected override void CopyTo(AsEvent e) { if (e is AsFocusEvent f) { f.relatedObject = relatedObject; f.shiftKey = shiftKey; f.keyCode = keyCode; } }
}

[AsClass("flash.events.TextEvent", "flash.events.Event")]
public class AsTextEvent : AsEvent
{
    [As] public const string LINK = "link", TEXT_INPUT = "textInput";
    [As] public string text { get; set; }
    /// <summary>The mouse and the button of a link event (scaleform.gfx.TextEventEx's fields). The game's movies declare
    /// TextEventEx with its own controllerIdx and buttonIdx slots, which hide these; the player sets buttonIdx by name too
    /// (Player.LinkClick). TooltipManager.showTooltipTextLinkEvent reads buttonIdx.</summary>
    [As] public int mouseIdx { get; set; }
    [As] public int buttonIdx { get; set; }
    [AsCtor] protected override void Ctor(object[] a) { base.Ctor(a); text = a.Length > 3 ? Rt.ToString(a[3]) : ""; }
    protected override void CopyTo(AsEvent e) { if (e is AsTextEvent t) { t.text = text; t.mouseIdx = mouseIdx; t.buttonIdx = buttonIdx; } }
}

[AsClass("flash.events.ErrorEvent", "flash.events.TextEvent")]
public class AsErrorEvent : AsTextEvent { [As] public new const string ERROR = "error"; [As] public int errorID => 0; }

[AsClass("flash.events.IOErrorEvent", "flash.events.ErrorEvent")]
public class AsIOErrorEvent : AsErrorEvent { [As] public const string IO_ERROR = "ioError"; }

[AsClass("flash.events.SecurityErrorEvent", "flash.events.ErrorEvent")]
public class AsSecurityErrorEvent : AsErrorEvent { [As] public const string SECURITY_ERROR = "securityError"; }

[AsClass("flash.events.TimerEvent", "flash.events.Event")]
public class AsTimerEvent : AsEvent { [As] public const string TIMER = "timer", TIMER_COMPLETE = "timerComplete"; [As] public void updateAfterEvent() { } }

[AsClass("flash.events.ProgressEvent", "flash.events.Event")]
public class AsProgressEvent : AsEvent
{
    [As] public const string PROGRESS = "progress", SOCKET_DATA = "socketData";
    [As] public double bytesLoaded { get; set; }
    [As] public double bytesTotal { get; set; }
}

[AsClass("flash.events.HTTPStatusEvent", "flash.events.Event")]
public class AsHttpStatusEvent : AsEvent { [As] public const string HTTP_STATUS = "httpStatus"; [As] public int status { get; set; } }

[AsClass("flash.events.IMEEvent", "flash.events.TextEvent")]
public class AsImeEvent : AsTextEvent { [As] public const string IME_COMPOSITION = "imeComposition"; }

[AsClass("flash.events.ContextMenuEvent", "flash.events.Event")]
public class AsContextMenuEvent : AsEvent { [As] public const string MENU_ITEM_SELECT = "menuItemSelect", MENU_SELECT = "menuSelect"; }

[AsClass("flash.events.NetStatusEvent", "flash.events.Event")]
public class AsNetStatusEvent : AsEvent { [As] public const string NET_STATUS = "netStatus"; [As] public object info { get; set; } }

[AsClass("flash.events.StatusEvent", "flash.events.Event")]
public class AsStatusEvent : AsEvent { [As] public const string STATUS = "status"; [As] public string code { get; set; } [As] public string level { get; set; } }

[AsClass("flash.events.EventPhase")]
public class AsEventPhase : AsObject { [As] public const int CAPTURING_PHASE = 1, AT_TARGET = 2, BUBBLING_PHASE = 3; }

/// <summary>
/// What a repeating timer's listener reads that a timeline can change without a script or the host having a part in it. For a
/// listener that works the same result out each time (<see cref="AsTimer.Inputs"/>).
/// </summary>
public interface ITimerInputs
{
    /// <summary>Reads the inputs as they are now, before a run; false when this movie's state cannot be judged by them.</summary>
    bool Take();
    /// <summary>Whether the inputs are what the last <see cref="Take"/> or Same read; the ones read now are kept. No allocation.</summary>
    bool Same();
}

/// <summary>
/// flash.utils.Timer (Instances::fl_utils::Timer, sfr_as3_14.cpp:863-960). A running timer is a core on the movie's
/// interval timer list (<see cref="Runtime.IntervalTimer"/>), the same list as setTimeout and setInterval, made at start
/// with the delay and repeat count of that moment: a delay or repeatCount set while it runs only takes effect at the next
/// start.
/// </summary>
[AsClass("flash.utils.Timer", "flash.events.EventDispatcher")]
public class AsTimer : AsEventDispatcher
{
    /// <summary>delaySet (@0x1424bf6c0) only stores it.</summary>
    [As] public double delay { get; set; }
    [As] public int repeatCount { get; set; }
    int count;
    Runtime.IntervalTimer core;
    /// <summary>currentCountGet (@0x1424bf620): the core's count while there is one.</summary>
    [As] public int currentCount => core != null ? unchecked((int)core.CurrentCount) : count;
    /// <summary>runningGet (@0x1424bffe0): a core that is still active.</summary>
    [As] public bool running => core != null && core.Active;
    [AsCtor] void Ctor(object[] a) { delay = a.Length > 0 ? Rt.ToNumber(a[0]) : 0; repeatCount = a.Length > 1 ? Rt.ToInt32(a[1]) : 0; }

    /// <summary>start (@0x1424c0240): a running timer keeps going; a stopped one continues from the count it reached on a
    /// new core with the delay as (unsigned)(SInt64)delay.</summary>
    [As] public void start()
    {
        if (core != null)
        {
            if (core.Active) return;
            count = unchecked((int)core.CurrentCount);
            core = null;
        }
        core = RT.AddIntervalTimer(new Runtime.IntervalTimer
        {
            TimerObj = this, Interval = (long)unchecked((uint)(long)delay) * 1000, CurrentCount = unchecked((uint)count), RepeatCount = unchecked((uint)repeatCount),
        });
    }

    /// <summary>stop (@0x1424c0310): an active core is cleared (ClearIntervalTimer); the core goes either way, so a stopped
    /// timer's currentCount reads the count kept at its last event or start.</summary>
    [As] public void stop()
    {
        if (core is { Active: true }) RT.ClearTimeout(core.Id);
        core = null;
    }

    /// <summary>reset (@0x1424bffc0): stop, and the count back to 0.</summary>
    [As] public void reset() { stop(); count = 0; }

    /// <summary>
    /// ExecuteEvent (@0x1424bdb60, sfr_as3_14.cpp:864), from IntervalTimer::Invoke after it counted the fire: the count
    /// is taken from the core, "timer" is sent, then "timerComplete" when the count is at or past repeatCount. The test is
    /// CurrentCount &gt;= RepeatCount with no check for 0, so a timer that repeats for ever (repeatCount 0) sends
    /// timerComplete after every timer event too; the core is still active while both are sent.
    /// </summary>
    internal void ExecuteEvent()
    {
        count = unchecked((int)core.CurrentCount);
        if (inputs != null && repeatCount == 0) { SendUnlessRepeated(); return; }
        Send("flash.events.TimerEvent", "timer");
        if (count >= repeatCount) Send("flash.events.TimerEvent", "timerComplete");
    }

    /// <summary>
    /// Set by the host on an endless timer whose listeners only work out positions from the movie's state: a fire whose run
    /// would repeat the last one is counted but not sent. That is when the last run changed nothing on the display list, no
    /// script ran and the host touched nothing since (<see cref="Runtime.Touches"/>), and the inputs are the same.
    /// </summary>
    public ITimerInputs Inputs { get => inputs; set { inputs = value; taken = false; seen = -1; } }
    ITimerInputs inputs;
    bool taken;
    long seen = -1;

    void SendUnlessRepeated()
    {
        var rt = RT;
        if (rt.Touches != seen) taken = false;
        else if (!taken) taken = inputs.Take();
        else if (inputs.Same()) return;
        long marks = rt.DisplayMarks;
        Send("flash.events.TimerEvent", "timer");
        Send("flash.events.TimerEvent", "timerComplete");
        if (rt.DisplayMarks != marks) taken = false;     // it moved something: the next run may still move more
        seen = rt.Touches;
    }
}
