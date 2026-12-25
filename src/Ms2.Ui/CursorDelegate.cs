using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui;

/// <summary>
/// main.gfx's scaleform.ms2.delegate.DelegateMouseCursor, which scaleform.ms2.Main.addedToStage makes on its stage
/// (m_mouseCursor = new DelegateMouseCursor(stage), after TooltipManager.init and DragManager.init). In the client every dialog
/// is in main.gfx's one stage, so this one delegate sees the mouse over every dialog's objects. Here each movie has its own
/// stage (as for Main's right button, Player.ListenForRightButton), so each game movie gets one. It sends the cursor type by
/// what the mouse is over, through ExternalInterface "MouseCursor" (GFxMovieMain::vfunc_4, gfxmoviemain.cpp:139-146) to the
/// cursor movie (<see cref="MouseCursorController.Call"/>):
/// <list type="bullet">
/// <item>mouseOver (checkTargetOver): a DragButton (a dialog's title bar) the move cursor, an input text field the text
/// cursor, a ResizeButton its own cursor (6 by default), a TalkCursorMovie the talk cursor with the hint $s_cursor_talk; an
/// MDragTarget (a slot) leaves it. Then the cursor's "over" label, and for a type other than the hand the target is watched
/// for leaving the stage (the hand again then).</item>
/// <item>mouseOut (checkTargetOut): the hand for any of those five, then the "default" label and the watch ends.</item>
/// <item>Neither while a drag (DragManager.inDrag), a button or the right button (rightMouseDown / rightMouseUp on the stage)
/// is down.</item>
/// <item>mouseDown (checkTargetDown): an MDragTarget whose content is an Icon, the drag cursor.</item>
/// <item>mouseUp (checkTargetUp): as for the over, except an MDragTarget, which falls to the hand like any other target.</item>
/// </list>
/// The press's "down" label and the release's hand and "up" label come for every left press and release, over a dialog or the
/// field, from the cursor layer (<see cref="MouseCursorController.MouseDown"/>, <see cref="MouseCursorController.MouseUp"/>),
/// which hears them before the movies do. So the press here only adds the drag, and the release only the types other than the
/// hand, each followed by the label again ("down", "up"): the label plays on the cursor of the type shown, as checkTargetDown's
/// drag and checkTargetUp's types come before the client's one "down" or "up".
/// <para>The client's one delegate sees one mouseOut before the next mouseOver. Here a move from one movie to another runs the
/// new movie's over before the old one's out (the top view's MouseMove, then the covered movie's out), so the cursor type
/// and which delegate last set it (m_currentCursor) are shared: an out, or the watched target leaving the stage, puts the hand
/// back only for the delegate that set the cursor since, else it only ends the watch (an input field in one movie keeps the
/// text cursor while the title bar under the mouse a moment ago, in another, sends its out).</para>
/// </summary>
public sealed class CursorDelegate
{
    /// <summary>DelegateMouseCursor's CURSOR_ constants used here.</summary>
    public const uint Hand = 0, Move = 2, Text = 3, Drag = 5, Talk = 9, Interact = 11;

    /// <summary>The text field and UTF-16 range [Begin, End) of the clickable html "event:" link currently under the mouse,
    /// or (null, 0, 0) when none.</summary>
    public static (AsTextField Field, int Begin, int End) HoveredLink { get; private set; }

    /// <summary>Raised when <see cref="HoveredLink"/> changes so views can show or clear subtle hover underline feedback.</summary>
    public static event System.Action<AsTextField, int, int> LinkHoverChanged;

    /// <summary>Optional view-side zero-allocation glyph hit callback returning the UTF-16 character index at local point
    /// (lx, ly), -1 when the point is outside every glyph of a registered view field, or -2 when the field has no view.</summary>
    public static System.Func<AsTextField, double, double, int> TextFieldGlyphAt;

    static readonly object[] HandArgs = { Hand };
    static CursorDelegate activeLinkOwner;

    readonly Player player;
    readonly AsPlainFunction removed, linkMove;
    AsTextField watchedLinkField;
    int watchedTextVersion = -1;
    readonly System.Collections.Generic.List<(int Begin, int End)> watchedLinkSpans = new();
    bool overLink;
    bool rightDown;                 // m_rightDown
    static uint current = Hand;     // m_currentCursor, shared by the movies' delegates as the client's one delegate's
    static int owner;               // the delegate whose over or press came last (its number, so a closed movie's is not kept)
    static int holder;              // the delegate whose part is held (TakePart); what the mouse passes meanwhile has no say
    static int made;
    readonly int id = System.Threading.Interlocked.Increment(ref made);
    AsClass dragButton, textField, dragTarget, resizeButton, talkMovie, icon, dragManager;
    bool classesKnown;

    /// <summary>The class's full name in main.gfx (and in the movies that carry a copy).</summary>
    public const string ClassName = "scaleform.ms2.delegate.DelegateMouseCursor";

    /// <summary>
    /// Makes the delegate on <paramref name="player"/>'s stage. A movie that carries the class itself (every movie with a
    /// scaleform.ms2.entity.AvatarController 3D view, whose onAvatarMouseDown calls DelegateMouseCursor.getInstance()
    /// .changeType(CURSOR_ROTATE) while a button turns the view and onAvatarMouseUp changeType(CURSOR_HAND)) gets its copy
    /// constructed on its stage, as Main does: in the client the name resolves to main's class in main's VM, whose
    /// getInstance() is main's delegate, and without one made the copy's getInstance() is null and the view never sets the
    /// rotate cursor. That copy's press and release also send the "down" label, the hand and the "up" label the cursor layer
    /// sent just before, the same frame and type again. Null then. Any other movie gets this port of it.
    /// </summary>
    public static CursorDelegate Listen(Player player)
    {
        if (player.RT.GetClass(ClassName) is { } own) { own.Construct(player.Stage); return null; }
        return new(player);
    }

    CursorDelegate(Player player)
    {
        this.player = player;
        var rt = player.RT;
        removed = Fn("handlerRemovedFromStage", _ =>
        {
            StopLinkWatch();
            if (owner == id) { ClearHoveredLink(); Fire(Hand); }
        });
        linkMove = Fn("handlerLinkMouseMove", LinkMove);
        var stage = player.Stage;
        stage.addEventListener("mouseUp", Fn("handlerMouseUp", e => Up(e.target)));
        stage.addEventListener("mouseDown", Fn("handlerMouseDown", e => Down(e.target)));
        stage.addEventListener("mouseOut", Fn("handlerMouseOut", Out));
        stage.addEventListener("mouseOver", Fn("handlerMouseOver", Over));
        stage.addEventListener("rightMouseUp", Fn("handlerMouseRUp", _ => rightDown = false));
        stage.addEventListener("rightMouseDown", Fn("handlerMouseRDown", _ => rightDown = true));

        AsPlainFunction Fn(string name, System.Action<AsEvent> f) =>
            new(rt, new NativeMethod("DelegateMouseCursor." + name, (_, a) =>
            {
                if (a.Length > 0 && a[0] is AsEvent e) f(e);
                return Rt.Undef;
            }));
    }

    // ---- a window without a movie

    System.Func<uint> overPart;
    System.Func<bool> overContent;
    uint partCursor;                // the type PartMove set last, for as long as the mouse is on that part

    /// <summary>A window the game draws itself has one object under the mouse where a movie has a DragButton and MDragTargets, so
    /// it says what lies there: <paramref name="part"/>, the cursor of the part (the title bar's is <see cref="Move"/>, most have
    /// <see cref="Hand"/>), <paramref name="content"/>, a slot with something in it (the drag cursor when pressed).</summary>
    public void Watch(System.Func<uint> part, System.Func<bool> content)
    {
        if (overPart == null)
            player.Stage.addEventListener("mouseMove", new AsPlainFunction(player.RT, new NativeMethod("DelegateMouseCursor.partMove", (_, a) =>
            {
                if (a.Length > 0 && a[0] is AsEvent e) PartMove(e);
                return Rt.Undef;
            })));
        (overPart, overContent) = (part, content);
    }

    /// <summary>The window closed or left the screen under the mouse: the cursor of its part does not outlive it.</summary>
    public void WindowGone()
    {
        if (holder == id) holder = 0;
        if (partCursor != Hand && owner == id && current == partCursor) Fire(Hand);
        partCursor = Hand;
    }

    /// <summary>A part that goes with the mouse was taken with the button down, or let go: its cursor from the first move of it on, also
    /// beside the window, then the hand.</summary>
    public void TakePart(bool taken)
    {
        if (taken == (holder == id)) return;
        holder = taken ? id : 0;
        owner = id;
        partCursor = taken ? Move : Hand;
        Fire(partCursor);
        Label(taken ? "down" : "up");
    }

    /// <summary>The stage is the target where the window is not, or lies under another one.</summary>
    uint PartAt(object target) => partCursor = overPart != null && !ReferenceEquals(target, player.Stage) ? overPart() : Hand;

    /// <summary>The parts of a window are one object: going from one to another is a move, not an over and an out.</summary>
    void PartMove(AsEvent e)
    {
        if (Held(e)) return;
        uint old = partCursor, part = PartAt(e.target);
        if (part == (owner == id && current == old ? old : Hand)) return;
        owner = id;
        FirePart(part);
        Label("over");
    }

    /// <summary>The last type a delegate sent (m_currentCursor).</summary>
    public static uint Current => current;

    void Classes()
    {
        if (classesKnown) return;
        classesKnown = true;
        var rt = player.RT;
        dragButton = rt.GetClass("scaleform.ms2.controls.DragButton");
        textField = rt.GetClass("flash.text.TextField");
        dragTarget = rt.GetClass("com.scaleform.mmo.core.MDragTarget");
        resizeButton = rt.GetClass("scaleform.ms2.controls.ResizeButton");
        talkMovie = rt.GetClass("scaleform.ms2.controls.TalkCursorMovie");
        icon = rt.GetClass("com.scaleform.mmo.core.Icon");
        dragManager = rt.GetClass("scaleform.clik.managers.DragManager");
    }

    bool Is(object o, AsClass c) => o != null && c != null && player.RT.IsType(o, c);

    bool InputField(object o) => Is(o, textField) && Rt.ToString(player.RT.GetProperty(o, Name.Public("type"))) == "input";

    /// <summary>handlerMouseOver / handlerMouseOut's guard: DragManager.inDrag() || buttonDown || m_rightDown.</summary>
    bool Held(AsEvent e) =>
        (dragManager != null && Rt.ToBoolean(player.RT.CallProperty(dragManager, Name.Public("inDrag"), System.Array.Empty<object>())))
        || (e as AsMouseEvent)?.buttonDown == true || rightDown;

    static bool MayContainEventLink(string html) =>
        html != null && html.Contains("href", System.StringComparison.OrdinalIgnoreCase)
        && html.Contains("event:", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="tf"/> has a "link" listener and at least one "event:" html link span.</summary>
    public static bool HasEventLinks(AsTextField tf)
    {
        if (tf == null || !tf.IsHtml || !tf.willTrigger("link")) return false;
        return MayContainEventLink(FieldTextSource.Html(tf));
    }

    static void CollectEventLinkSpans(AsTextField tf, System.Collections.Generic.List<(int Begin, int End)> dst)
    {
        dst.Clear();
        if (tf == null || !tf.IsHtml) return;
        var html = FieldTextSource.Html(tf);
        if (!MayContainEventLink(html)) return;
        var p = new HtmlText.Parser(tf.multiline, '\r', false, true, HtmlText.TextCapacity(html));
        p.Feed(html);
        var f = p.Formats;
        int len = System.Math.Min(p.Count, System.Math.Min(f.Length, tf.Text?.Length ?? 0));
        for (int i = 0; i < len;)
        {
            if (f[i].Url is not { } url || !url.StartsWith("event:", System.StringComparison.OrdinalIgnoreCase)) { i++; continue; }
            int j = i + 1;
            while (j < len && f[j].Url == url) j++;
            dst.Add((i, j));
            i = j;
        }
    }

    /// <summary>
    /// Finds the UTF-16 span [<paramref name="begin"/>, <paramref name="end"/>) of the clickable "event:" html link at
    /// local point (<paramref name="lx"/>, <paramref name="ly"/>) inside <paramref name="tf"/>, using the view's
    /// <see cref="TextFieldGlyphAt"/> / <see cref="AsTextField.LinkRunHit"/> when attached or
    /// <see cref="AsTextField.getCharBoundaries"/> otherwise.
    /// </summary>
    public static bool TryEventLinkSpanAt(AsTextField tf, double lx, double ly, out int begin, out int end)
    {
        begin = end = 0;
        if (!HasEventLinks(tf)) return false;
        var spans = new System.Collections.Generic.List<(int Begin, int End)>();
        CollectEventLinkSpans(tf, spans);
        return TryEventLinkSpanInList(tf, spans, lx, ly, out begin, out end);
    }

    /// <summary>Zero-allocation span lookup over a pre-collected sorted list of event link spans.</summary>
    public static bool TryEventLinkSpanInList(AsTextField tf, System.Collections.Generic.List<(int Begin, int End)> spans,
        double lx, double ly, out int begin, out int end)
    {
        begin = end = 0;
        if (tf == null || spans == null || spans.Count == 0 || !tf.willTrigger("link")) return false;
        if (TextFieldGlyphAt != null)
        {
            int idx = TextFieldGlyphAt(tf, lx, ly);
            if (idx != -2)
            {
                if (idx < 0) return false;
                int lo = 0, hi = spans.Count - 1;
                while (lo <= hi)
                {
                    int mid = lo + ((hi - lo) >> 1);
                    var s = spans[mid];
                    if (idx < s.Begin) hi = mid - 1;
                    else if (idx >= s.End) lo = mid + 1;
                    else { begin = s.Begin; end = s.End; return true; }
                }
                return false;
            }
        }
        if (tf.LinkRunHit != null)
        {
            for (int i = 0; i < spans.Count; i++)
            {
                var s = spans[i];
                if (tf.LinkRunHit(lx, ly, s.Begin, s.End)) { begin = s.Begin; end = s.End; return true; }
            }
            return false;
        }
        if (tf.EventLinkAt(lx, ly) == null) return false;
        double shift = 0;
        int len = tf.Text?.Length ?? 0;
        int first = tf.FirstShownLine;
        if (first > 0 && len > 0)
        {
            int line = 0, firstChar = 0;
            for (int k = 0; k < len && line < first; k++)
                if (tf.Text[k] is '\n' or '\r') { line++; firstChar = k + 1; }
            if (firstChar < len && tf.getCharBoundaries(0) is { } top0 && tf.getCharBoundaries(firstChar) is { } topN)
                shift = topN.y - top0.y;
        }
        double sy = ly + shift;
        for (int i = 0; i < spans.Count; i++)
        {
            var s = spans[i];
            for (int k = s.Begin; k < s.End; k++)
            {
                var r = tf.getCharBoundaries(k);
                if (r != null && lx >= r.x && lx < r.x + r.width && sy >= r.y && sy < r.y + r.height)
                {
                    begin = s.Begin; end = s.End;
                    return true;
                }
            }
        }
        return false;
    }

    bool TryWatchedLinkSpan(AsTextField tf, double lx, double ly, out int begin, out int end)
    {
        if (!ReferenceEquals(watchedLinkField, tf) || watchedTextVersion != tf.TextVersion)
        {
            CollectEventLinkSpans(tf, watchedLinkSpans);
            watchedTextVersion = tf.TextVersion;
        }
        return TryEventLinkSpanInList(tf, watchedLinkSpans, lx, ly, out begin, out end);
    }

    (double X, double Y) LocalPoint(AsTextField tf, AsMouseEvent me) =>
        me != null && ReferenceEquals(me.target, tf) ? (me.localX, me.localY) : tf.GlobalToLocal(player.MouseX, player.MouseY);

    void StartLinkWatch(AsTextField tf)
    {
        if (ReferenceEquals(watchedLinkField, tf)) return;
        StopLinkWatch();
        watchedLinkField = tf;
        watchedTextVersion = -1;
        activeLinkOwner = this;
        tf.addEventListener("mouseMove", linkMove);
    }

    void StopLinkWatch()
    {
        if (watchedLinkField == null) return;
        watchedLinkField.removeEventListener("mouseMove", linkMove);
        watchedLinkField = null;
        watchedTextVersion = -1;
        watchedLinkSpans.Clear();
        overLink = false;
        if (ReferenceEquals(activeLinkOwner, this)) activeLinkOwner = null;
    }

    /// <summary>
    /// Clears any active clickable-link hover state (underline, mouseMove watch, and Interact cursor -> Hand) when a view
    /// hides, unloads, leaves the window, or loses focus. Pass <paramref name="onlyField"/> or <paramref name="onlyPlayer"/>
    /// to scope the clear to a specific field or movie player.
    /// </summary>
    public static void ClearLinkHover(AsTextField onlyField = null, Player onlyPlayer = null)
    {
        var linkOwner = activeLinkOwner;
        bool fieldMatches = onlyField == null
            || ReferenceEquals(HoveredLink.Field, onlyField)
            || ReferenceEquals(linkOwner?.watchedLinkField, onlyField);
        bool playerMatches = onlyPlayer == null
            || ReferenceEquals(linkOwner?.player, onlyPlayer)
            || ReferenceEquals(HoveredLink.Field?.Class?.Runtime?.Player, onlyPlayer);
        if (!fieldMatches || !playerMatches) return;
        bool hadHover = HoveredLink.Field != null || linkOwner is { overLink: true };
        linkOwner?.StopLinkWatch();
        ClearHoveredLink();
        if (hadHover && current == Interact)
        {
            current = Hand;
            UiHost.MouseCursor?.Call("fireCursorEvent", HandArgs);
        }
    }

    static void SetHoveredLink(AsTextField tf, int begin, int end)
    {
        if (ReferenceEquals(HoveredLink.Field, tf) && HoveredLink.Begin == begin && HoveredLink.End == end) return;
        HoveredLink = (tf, begin, end);
        LinkHoverChanged?.Invoke(tf, begin, end);
    }

    static void ClearHoveredLink()
    {
        if (HoveredLink.Field == null && HoveredLink.Begin == 0 && HoveredLink.End == 0) return;
        HoveredLink = default;
        LinkHoverChanged?.Invoke(null, 0, 0);
    }

    void LinkMove(AsEvent e)
    {
        if (watchedLinkField == null || Held(e) || owner != id) return;
        var (lx, ly) = LocalPoint(watchedLinkField, e as AsMouseEvent);
        if (TryWatchedLinkSpan(watchedLinkField, lx, ly, out int b, out int end))
        {
            SetHoveredLink(watchedLinkField, b, end);
            if (!overLink || current != Interact)
            {
                overLink = true;
                LinkCursor();
                Label("over");
            }
        }
        else
        {
            ClearHoveredLink();
            if (overLink)
            {
                overLink = false;
                Fire(Hand);
                Label("over");
            }
        }
    }

    void Over(AsEvent e)
    {
        Classes();
        if (Held(e)) return;
        owner = id;
        var t = e.target;
        if (watchedLinkField != null && !ReferenceEquals(watchedLinkField, t)) StopLinkWatch();
        bool typed = true;
        if (Is(t, dragButton)) { ClearHoveredLink(); Fire(Move); }
        else if (PartAt(t) is not Hand and var part) { ClearHoveredLink(); FirePart(part); }
        else if (Is(t, textField))
        {
            if (InputField(t)) { ClearHoveredLink(); Fire(Text); }
            else if (t is AsTextField tf && HasEventLinks(tf))
            {
                StartLinkWatch(tf);
                var (lx, ly) = LocalPoint(tf, e as AsMouseEvent);
                if (TryWatchedLinkSpan(tf, lx, ly, out int b, out int end))
                {
                    overLink = true;
                    LinkCursor();
                    SetHoveredLink(tf, b, end);
                }
                else
                {
                    overLink = false;
                    typed = false;
                    ClearHoveredLink();
                }
            }
            else { ClearHoveredLink(); typed = false; }
        }
        else if (Is(t, dragTarget)) { ClearHoveredLink(); typed = false; }
        else if (Is(t, resizeButton)) { ClearHoveredLink(); Fire(CursorOf(t)); }
        else if (Is(t, talkMovie)) { ClearHoveredLink(); TalkCursor(); }
        else { ClearHoveredLink(); typed = false; }
        if (!typed && current != Hand) Fire(Hand);   // another movie's type whose out comes after this over
        Label("over");
        if (t is AsEventDispatcher d && (current != Hand || ReferenceEquals(watchedLinkField, t))) d.addEventListener("removedFromStage", removed);   // checkTargetRemoveFromStage(t, true)
    }

    void Out(AsEvent e)
    {
        Classes();
        if (Held(e)) return;
        var t = e.target;
        if (ReferenceEquals(watchedLinkField, t)) StopLinkWatch();
        if (owner == id)
        {
            ClearHoveredLink();
            if (Is(t, dragButton) || Is(t, textField) || Is(t, dragTarget) || Is(t, resizeButton) || Is(t, talkMovie) || (partCursor != Hand && current == partCursor)) Fire(Hand);
            partCursor = Hand;
            Label("default");
        }
        (t as AsEventDispatcher)?.removeEventListener("removedFromStage", removed);                                  // checkTargetRemoveFromStage(t, false)
    }

    void Down(AsObject t)
    {
        Classes();
        owner = id;
        if (Is(t, dragTarget) && Is(player.RT.GetProperty(t, Name.Public("content")), icon)
            || overContent != null && !ReferenceEquals(t, player.Stage) && overContent()) { ClearHoveredLink(); Fire(Drag); Label("down"); }
    }

    void Up(AsObject t)
    {
        Classes();
        owner = id;
        if (watchedLinkField != null && !ReferenceEquals(watchedLinkField, t)) StopLinkWatch();
        if (Is(t, dragButton)) { ClearHoveredLink(); Fire(Move); }
        else if (PartAt(t) is not Hand and var part) { ClearHoveredLink(); FirePart(part); }
        else if (InputField(t)) { ClearHoveredLink(); Fire(Text); }
        else if (t is AsTextField tf && HasEventLinks(tf))
        {
            StartLinkWatch(tf);
            tf.addEventListener("removedFromStage", removed);
            var (lx, ly) = tf.GlobalToLocal(player.MouseX, player.MouseY);
            if (TryWatchedLinkSpan(tf, lx, ly, out int b, out int end))
            {
                overLink = true;
                LinkCursor();
                SetHoveredLink(tf, b, end);
            }
            else
            {
                overLink = false;
                ClearHoveredLink();
                current = Hand;
                return;
            }
        }
        else if (Is(t, textField) || Is(t, dragTarget)) { ClearHoveredLink(); current = Hand; return; }
        else if (Is(t, resizeButton)) { ClearHoveredLink(); Fire(CursorOf(t)); }
        else if (Is(t, talkMovie)) { ClearHoveredLink(); TalkCursor(); }
        else { ClearHoveredLink(); current = Hand; return; }   // the last branch's hand: the cursor layer sent it, and its "up"
        Label("up");
    }

    uint CursorOf(AsObject t) => (uint)Rt.ToNumber(player.RT.GetProperty(t, Name.Public("cursor")));

    static readonly object[] EmptyHintArgs = { "" };

    void LinkCursor()
    {
        Fire(Interact);
        UiHost.MouseCursor?.Call("setText", EmptyHintArgs);
    }

    void FirePart(uint type) { if (type == Interact) LinkCursor(); else Fire(type); }

    void TalkCursor()
    {
        Fire(Talk);
        UiHost.MouseCursor?.Call("setText", new object[] { "$s_cursor_talk" });
    }

    /// <summary>fireCursorEvent(type): m_currentCursor, then ExternalInterface "MouseCursor" "fireCursorEvent".</summary>
    void Fire(uint type)
    {
        if (holder != 0 && holder != id) return;
        current = type;
        UiHost.MouseCursor?.Call("fireCursorEvent", new object[] { type });
    }

    /// <summary>fireCursorMouseEvent(label).</summary>
    static void Label(string label) => UiHost.MouseCursor?.Call("fireCursorMouseEvent", new object[] { label });
}
