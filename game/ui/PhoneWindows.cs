using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: the windows on a touch screen (autoload). On a phone a window is drawn as large as the
/// screen allows, in its middle, with the game darkened behind it; on a tablet it stays where a PC has it and is drawn large
/// enough for a finger. Only the drawing changes (<see cref="MovieDialog.FitTo"/>): the movie, its stage and its own place are the
/// client's. A window takes its form when it opens and keeps it until it closes. On a PC nothing here runs.
/// </summary>
public partial class PhoneWindows : Node
{
    /// <summary>What is kept for a movie while it is in the tree.</summary>
    internal sealed class Info
    {
        public bool Shown;
        /// <summary>What is shown (<see cref="MovieDialog.Page"/>).</summary>
        public object What;
        public WindowForm Form;
        /// <summary>The real time it is open, as its opening move runs by; <see cref="Still"/> when that move is over.</summary>
        public double Age;
        public bool Still;
        public float MovieY;
        /// <summary>What it shows, on its stage, and from its own place; that place's size (<see cref="UiController.ShownBounds"/>) when
        /// it was looked at.</summary>
        public FitBox Box, Part;
        /// <summary>Its edges as the eye takes them, on its stage (<see cref="WindowFit.Frame"/>).</summary>
        public FitBox Frame;
        public float OwnW, OwnH;
        /// <summary>The movie's change count at the last look, and what was shown out of the area then.</summary>
        public long Marks;
        public FitBox Over;
        public float PcScale;
        /// <summary>It covers its stage and is not moved; its stage may be made smaller (<see cref="WindowMovies.StageScale"/>).</summary>
        public bool Full;
        /// <summary>It shows a cover of the whole screen and nothing else.</summary>
        public bool Cover;
        /// <summary>It is a screen over the whole display, however little of it shows (<see cref="WindowKind.Screen"/>).</summary>
        public bool Whole;
        /// <summary>Its movie is laid out over the whole stage (<see cref="WindowMovies.OnWholeStage"/>).</summary>
        public bool Spread;
        /// <summary>It is made for a phone (<see cref="MovieDialog.TakesScreen"/>): it covers the screen and is neither placed nor darkened here.</summary>
        public bool Own;
        /// <summary>The window that stands right of this one, and the one this stands right of.</summary>
        public MovieDialog Right, Left;
        /// <summary>What stands or stood right and left of this one: closed and opened again while this window is open, it stands
        /// there again.</summary>
        public Type RightKind, LeftKind;
        /// <summary>Where the player moved a window that can be moved.</summary>
        public FitPlace? Moved;
        public CanvasLayer Canvas;
        public Func<bool> DragTaken;
        /// <summary>The frame it opened in.</summary>
        public ulong Since;
    }

    /// <summary>A window opens with a move of its movie; its place is followed each frame meanwhile.</summary>
    const double SettleSeconds = 0.6;
    /// <summary>Frames between two looks at the windows' sizes.</summary>
    const int MeasureFrames = 12;
    const double ScreenSeconds = 0.5;

    static WindowForm form;
    /// <summary>The large windows are on: a phone's or a tablet's.</summary>
    public static bool Active => form != WindowForm.Pc;
    public static WindowForm Form => form;

    int seen = -1, frame;
    bool wanted, started;
    bool left;                      // a large window is open: it stays one until it closes, also with the option turned off
    double screenWait;
    TouchDisplay.Measure screen;
    FitBox area;
    MovieDialog dragged;
    Vector2 dragFrom;
    FitPlace dragPlace;
    MovieDialog talkBehind;         // the talk that lies dark behind the window it opened
    MovieDialog bag;                // the bag that is open, if any
    ulong bagSince, bagLast;        // the frames a bag has been open from and to; one that gives way to another is the same bag
    int bagAlone = -1;              // the frames since the window that brought the bag along is gone, -1 for a bag the player opened

    public override void _EnterTree()
    {
        ProcessPriority = 1000;       // after the scenes and the windows
        StartFingers();
        // a phone's first texts are read before the first frame here
        TouchWords.On = TouchDisplay.Device && Settings.TouchWindows != TouchOptions.Mode.Off;
        if (FrontEndPadLayer.NativeKeyboard) FrontEndPadLayer.Ensure(this);
    }

    public override void _ExitTree()
    {
        EndFingers();
        FollowWords(false);
        form = WindowForm.Pc;
        UiController.PlacedBeside = null;
        UiHost.TooltipPlace = null;
    }

    public override void _Process(double delta)
    {
        int revision = Settings.TouchRevision;
        if (revision != seen)
        {
            seen = revision;
            var mode = Settings.TouchWindows;
            wanted = mode == TouchOptions.Mode.On || (mode == TouchOptions.Mode.Auto && TouchDisplay.Device);
            screenWait = 0;
        }
        if (!wanted && form == WindowForm.Pc && !left) { started = true; return; }
        ReadScreen(delta);
        bool look = ++frame % MeasureFrames == 0;
        bool changed = look;
        var open = MovieDialog.Open;
        left = false;
        for (int i = 0; i < open.Count; i++)
        {
            changed |= Follow(open[i], delta, look);
            left |= open[i].Dimmed || open[i].Phone is { Shown: true } p && (p.Own || p.Form != WindowForm.Pc);
        }
        Drag();
        // a movie thrown away on closing is in the list no more: seen now, not at the next look, which would let go of a finger that landed since
        if (changed || Gone(front) || Gone(under)) Arrange();
        FollowBag();
        if (Active) FollowKeyboard(delta);
        else if (lifted != null) { var d = lifted; (lifted, lift) = (null, 0f); PutBack(d); }
        TickFingers();
    }

    static bool Gone(MovieDialog d) => d != null && (!IsInstanceValid(d) || d.Released);

    /// <summary>The screen's size and the form the next window opens in.</summary>
    void ReadScreen(double delta)
    {
        screenWait -= delta;
        var vp = GetViewport();
        if (screenWait > 0 && vp.GetVisibleRect().Size == screen.Size) return;
        screenWait = ScreenSeconds;
        var now = TouchDisplay.Read(vp);
        if (now != screen)
        {
            screen = now;
            area = now.Area;
            frame = -1;                 // the windows are placed again
        }
        var next = wanted ? WindowFit.FormOf(Settings.TouchWindows, TouchDisplay.Device, now.ShortSideMm) : WindowForm.Pc;
        if (next == form) { ScaleTooltips(); return; }
        if (form == WindowForm.Pc && started) KeepOpenOnes();
        started = true;
        form = next;
        if (next != WindowForm.Pc) (UiController.PlacedBeside, UiHost.TooltipPlace) = (Beside, TooltipPoint);
        else (UiController.PlacedBeside, UiHost.TooltipPlace) = (null, null);
        ScaleTooltips();
    }

    /// <summary>The option was turned on: the windows that are open keep the form they opened in.</summary>
    static void KeepOpenOnes()
    {
        foreach (var d in MovieDialog.Open)
        {
            if (!ShownNow(d) || d.Phone is { Shown: true, Form: not WindowForm.Pc }) continue;
            var i = d.Phone ??= new Info();
            (i.Shown, i.Form, i.Own, i.Canvas) = (true, WindowForm.Pc, d.TakesScreen, CanvasOf(d));
        }
    }

    static bool ShownNow(MovieDialog d) =>
        MovieDialog.IsViewShown(d) && d.Host?.Controller is { } c && !(c.IsDialogEntity && c.IsClosed) && As3View.Shows(c.ShownPart);

    /// <summary>A movie's open and close, and its size; true when the windows are to be placed again.</summary>
    bool Follow(MovieDialog d, double delta, bool look)
    {
        if (d.Host?.Controller is Ms2.Ui.Hud.PopupMenuController menu) { FollowMenu(d, menu, look); return false; }
        var i = d.Phone;
        bool shown = ShownNow(d);
        if (shown && d.Host.Controller is InventoryController) bag = d;
        if (shown != (i?.Shown ?? false))
        {
            i ??= d.Phone = new Info();
            i.Shown = shown;
            if (shown) i.Since = Engine.GetProcessFrames();
            if (shown) Opened(d, i);
            else Closed(d, i);
            return true;
        }
        if (!shown || i.Form == WindowForm.Pc) return false;
        if (look && d.Page != i.What)
        {
            Opened(d, i);
            return true;
        }
        i.Age += GameClock.Real(delta);
        if (i.Still && !look && i.PcScale == d.PcPlace.Scale) return false;
        return Measure(d, i, look);
    }

    void Opened(MovieDialog d, Info i)
    {
        var c = d.Host.Controller;
        var kind = WindowMovies.KindOf(c.Movie, d.TouchLayer, c.IsDialogEntity, c.FullViewportOverlay, c.AlwaysOn || c.NotClosable);
        i.Whole = kind == WindowKind.Screen;
        i.Spread = WindowMovies.OnWholeStage(c.Movie);
        i.What = d.Page;
        i.Own = d.TakesScreen;
        i.Form = d.PlacesItself ? WindowForm.Pc : kind switch
        {
            WindowKind.Window or WindowKind.Screen => form,
            WindowKind.Side => form == WindowForm.Phone ? WindowForm.Side : form,
            _ => WindowForm.Pc,
        };
        (i.Age, i.Still, i.Box, i.Moved, i.Full, i.Marks, i.Over) = (0, false, default, null, false, -1, default);
        i.Canvas = CanvasOf(d);
        if (i.Form == WindowForm.Pc)
        {
            if (d.PlacedByOwner) return;
            // another box in a movie that was large until the option went off
            LetGo(d, i);
            d.SetStageScale(0f);
            d.SetClientPart(default);
            return;
        }
        // the client draws some windows under the HUD: the chat and the minimap would lie over the buttons of one this large
        if (kind == WindowKind.Window && d.DepthLayer < CommonDepth.Dialog) d.Raise(CommonDepth.Dialog);
        if (Partner(i.Left) == null && Partner(i.Right) == null) BesideAgain(d, c.GetType());
        c.DragTaken = i.DragTaken ??= () => TakeDrag(d);
        Measure(d, i, true);
    }

    void Closed(MovieDialog d, Info i)
    {
        Unlink(d, i);
        (i.LeftKind, i.RightKind) = (null, null);
        if (dragged == d) dragged = null;
        // a full screen keeps its stage for the next open, so that one is not laid out twice
        if (i.Form != WindowForm.Pc) LetGo(d, i);
    }

    /// <summary>The frames in which what one press opens or closes follows: another window may open at once and take the bag over.</summary>
    const int BagFrames = 3;

    /// <summary>A bag that opened with the window beside it, or after it, was there for that window only and closes behind it. One that
    /// was open before is the phone's own again.</summary>
    void FollowBag()
    {
        var d = bag;
        bag = null;
        if (d?.Phone is not { Shown: true } i) return;
        ulong now = Engine.GetProcessFrames();
        if (bagLast + BagFrames < now) (bagSince, bagAlone) = (now, -1);
        bagLast = now;
        if ((Partner(i.Left) ?? Partner(i.Right)) is { } beside)
        {
            if (bagAlone >= 0 || beside.Phone.Form == WindowForm.Phone && bagSince + BagFrames >= beside.Phone.Since) bagAlone = 0;
        }
        else if (bagAlone >= 0 && ++bagAlone > BagFrames)
        {
            bagAlone = -1;
            d.Host.Controller.Close();
        }
    }

    /// <summary>The window has the client's place, layer and drag again.</summary>
    static void LetGo(MovieDialog d, Info i)
    {
        if (i.DragTaken != null && d.Host?.Controller is { } c && c.DragTaken == i.DragTaken) c.DragTaken = null;
        d.FitTo(null);
        d.SetDim(false);
        d.Raise(-1);
    }

    /// <summary>
    /// The window's shown part (<see cref="WindowBounds"/>). It is looked at while the window opens and when the window's own size
    /// changes; later only what stays shown out of the area is taken in, a long list opened at the lower edge for one. It never gets
    /// smaller while the window is open, so the window does not jump while it is used.
    /// </summary>
    bool Measure(MovieDialog d, Info i, bool look)
    {
        var c = d.Host.Controller;
        var own = c.ShownBounds();
        if (!(own.Width > 0f && own.Height > 0f)) return false;
        float y = own.Y;
        bool opening = !i.Still;
        if (opening)
        {
            float now = c.EntityY;
            i.Still = i.Age >= SettleSeconds && now == i.MovieY;
            i.MovieY = now;
            if (!i.Still) y += c.OpenPosition().Y - now;        // the opening move shifts it
        }
        if (opening) i.Part = PartOf(d, own, out i.Cover);
        else if (own.Width != i.OwnW || own.Height != i.OwnH) i.Part = i.Part.Union(PartOf(d, own, out _));
        else if (look && d != lifted && d.Player.RT.DisplayMarks is var marks && marks != i.Marks)
        {
            i.Marks = marks;
            var part = PartOf(d, own, out _);
            bool over = !i.Full && d.Fitted is { } at && at.Of(part with { X = own.X + part.X, Y = own.Y + part.Y }).Leaves(area, 1.5f);
            if (over && part == i.Over) i.Part = i.Part.Union(part);
            i.Over = over ? part : default;
            if (over) i.Marks = -1;                             // looked at again whether or not it changes
        }
        (i.OwnW, i.OwnH) = (own.Width, own.Height);
        var box = i.Part with { X = own.X + i.Part.X, Y = y + i.Part.Y };
        float pc = d.PcPlace.Scale;
        // what covers the screen for its opening only is no full screen
        bool full = i.Whole || i.Spread || (opening ? i.Cover || WindowFit.IsFull(box, (float)d.Player.StageW, (float)d.Player.StageH) : i.Full);
        if (box == i.Box && pc == i.PcScale && full == i.Full) return false;
        (i.Box, i.PcScale, i.Full) = (box, pc, full);
        i.Frame = WindowFit.Frame(new FitBox(own.X, y, own.Width, own.Height), box);
        return true;
    }

    /// <summary>What the window shows, from its own place on; <paramref name="cover"/>: nothing but a cover of the whole screen.</summary>
    static FitBox PartOf(MovieDialog d, DialogRect own, out bool cover)
    {
        var o = d.IsNative ? null : d.Host.Controller.ShownPart;
        var b = WindowBounds.Shown(o, d.Player.StageW, d.Player.StageH);
        cover = b.IsEmpty && o != null && !WindowBounds.Shown(o).IsEmpty;
        return b.IsEmpty ? new FitBox(0f, 0f, own.Width, own.Height) : new FitBox((float)b.X - own.X, (float)b.Y - own.Y, (float)b.W, (float)b.H);
    }

    /// <summary>Places every large window and darkens what is behind the front one.</summary>
    void Arrange()
    {
        var before = front;
        front = under = null;
        var open = MovieDialog.Open;
        LayTalk(open);
        for (int n = 0; n < open.Count; n++)
        {
            var d = open[n];
            if (d.Phone is not { Shown: true } i || d == menuDialog) continue;
            if (!i.Own && !d.AsksOverDark)
            {
                if (i.Form == WindowForm.Pc || i.Box.W <= 0f) continue;
                PlaceOne(d, i);
                if (i.Form != WindowForm.Phone || i.Whole) continue;
            }
            if (front == null || InFront(d, front)) front = d;
        }
        under = front;
        if (front?.Phone is { } f)
        {
            if (Partner(f.Right) is { } r && InFront(under, r)) under = r;
            if (Partner(f.Left) is { } l && InFront(under, l)) under = l;
        }
        var dark = under is { Phone: { Full: false, Own: false } } ? under : null;      // a full screen covers what it wants covered itself
        for (int n = 0; n < open.Count; n++) if (open[n] == dark || open[n].Dimmed) open[n].SetDim(open[n] == dark);
        if (front != before) FrontChanged();
    }

    /// <summary>The client draws a talk over the window it opened (the enchant window for one), which stands in the free upper part of
    /// the screen there. A phone's window needs the whole screen: the talk lies behind it, dark, until the window closes.</summary>
    void LayTalk(IReadOnlyList<MovieDialog> open)
    {
        MovieDialog talk = talkBehind = null;
        ulong last = 0;
        for (int n = 0; n < open.Count; n++)
        {
            if (open[n].Phone is not { Shown: true } i) continue;
            if (open[n].Host?.Controller is TalkCinematicController) talk = open[n];
            else if (i.Own || i is { Form: WindowForm.Phone, Whole: false }) last = Math.Max(last, i.Since);
        }
        if (talk?.Phone is not { Canvas: { } canvas } t || !IsInstanceValid(canvas)) return;
        if (last > t.Since) talkBehind = talk;
        int layer = talkBehind != null ? UiCanvasOrder.TalkBehind : UiCanvasOrder.Talk;
        if (canvas.Layer != layer) canvas.Layer = layer;
    }

    void PlaceOne(MovieDialog d, Info i)
    {
        float mm = screen.PxPerMm;
        if (i.Full)
        {
            Put(d, null);
            if (i.Whole) { d.SetClientPart(WindowFit.TalkPart(area, screen.Size.Y)); return; }
            d.SetStageScale(WindowMovies.StageScale(d.Host.Controller.Movie, i.Form, UiScale.For(screen.Size), mm, screen.Size.X, screen.Size.Y,
                MathF.Max(area.X, screen.Size.X - area.X - area.W)));
            return;
        }
        d.SetStageScale(0f);
        float max = WindowFit.MaxScale(i.Form, i.PcScale, mm);
        if (i.Form != WindowForm.Phone && (i.Moved != null || !(Partner(i.Left) is { Phone.Moved: null } || Partner(i.Right) is { Phone.Moved: null })))
        {
            Put(d, i.Moved is { } m ? WindowFit.Moved(i.Box, m, 0f, 0f, area) : WindowFit.Placed(i.Box, d.PcPlace, screen.Size.X, screen.Size.Y, area, max));
            return;
        }
        if (Partner(i.Left) != null) return;            // the left one places both
        if (Partner(i.Right) is { } right)
        {
            var (a, b) = WindowFit.Pair(i.Box, i.Frame, right.Phone.Box, right.Phone.Frame, area, max, MathF.Round(WindowFit.MarginMm * mm));
            Put(d, a);
            Put(right, b);
        }
        else Put(d, WindowFit.One(i.Box, i.Frame, area, max));
    }

    /// <summary>The window beside, while it is shown large too.</summary>
    static MovieDialog Partner(MovieDialog d) =>
        d != null && IsInstanceValid(d) && !d.Released && d.IsInsideTree() && d.Phone is { Shown: true, Form: WindowForm.Phone or WindowForm.Tablet, Full: false } i && i.Box.W > 0f ? d : null;

    static MovieDialog DialogOf(UiController c)
    {
        foreach (var d in MovieDialog.Open) if (d.Host?.Controller == c) return d;
        return null;
    }

    static void Beside(UiController left, UiController right)
    {
        if (DialogOf(left) is not { } l || DialogOf(right) is not { } r || l == r) return;
        Info a = l.Phone ??= new Info(), b = r.Phone ??= new Info();
        if (a.Right == r && b.Left == l) return;
        Unlink(l, a);
        Unlink(r, b);
        (a.Right, a.LeftKind, a.RightKind) = (r, null, right.GetType());
        (b.Left, b.RightKind, b.LeftKind) = (l, null, left.GetType());
    }

    /// <summary>A bag closed beside a shop and opened again comes back beside it, not over it; so does one that was open before
    /// the shop.</summary>
    static void BesideAgain(MovieDialog d, Type kind)
    {
        foreach (var o in MovieDialog.Open)
        {
            if (o == d || o.Phone is not { Shown: true, Form: WindowForm.Phone or WindowForm.Tablet } i) continue;
            if (i.RightKind == kind && Partner(i.Right) == null) { Beside(o.Host.Controller, d.Host.Controller); return; }
            if (i.LeftKind == kind && Partner(i.Left) == null) { Beside(d.Host.Controller, o.Host.Controller); return; }
        }
        if (d.Phone.Form != WindowForm.Phone || kind != typeof(InventoryController)) return;
        MovieDialog taker = null;
        foreach (var o in MovieDialog.Open)
            if (o != d && o.Phone is { Shown: true, Form: WindowForm.Phone } i && BagPartners.Has(o.Host?.Controller?.GetType())
                && Partner(o) == o && Partner(i.Left) == null && Partner(i.Right) == null && (taker == null || InFront(o, taker))) taker = o;
        if (taker != null) Beside(taker.Host.Controller, d.Host.Controller);
    }

    static void Unlink(MovieDialog d, Info i)
    {
        if (i.Right?.Phone is { } r && r.Left == d) r.Left = null;
        if (i.Left?.Phone is { } l && l.Right == d) l.Right = null;
        i.Left = i.Right = null;
    }

    static CanvasLayer CanvasOf(Node n)
    {
        while (n != null && n is not CanvasLayer) n = n.GetParent();
        return n as CanvasLayer;
    }

    static bool InFront(MovieDialog a, MovieDialog b)
    {
        int x = a.Phone.Canvas?.Layer ?? 0, y = b.Phone.Canvas?.Layer ?? 0;
        return x != y ? x > y : a.IsGreaterThan(b);
    }

    // ---- a tablet's window or a phone's side panel moved by its bar ----

    /// <summary>The window's bar is pressed: a phone's window stays, the others move as they are drawn.</summary>
    bool TakeDrag(MovieDialog d)
    {
        if (d.Phone is not { Shown: true, Form: not WindowForm.Pc } i) return false;
        if (i.Form != WindowForm.Phone && d.Fitted is { } at) (dragged, dragFrom, dragPlace) = (d, Pointer, at);
        return true;
    }

    void Drag()
    {
        if (dragged == null) return;
        if (!IsInstanceValid(dragged) || dragged.Released || !Input.IsMouseButtonPressed(MouseButton.Left)) { dragged = null; return; }
        var by = Pointer - dragFrom;
        dragged.Phone.Moved = WindowFit.Moved(dragged.Phone.Box, dragPlace, by.X, by.Y, area);
        dragged.FitTo(dragged.Phone.Moved);
        // the one beside it stays where it is
        if (Partner(dragged.Phone.Right) is { Phone: { Moved: null } r } right) r.Moved = right.Fitted;
        if (Partner(dragged.Phone.Left) is { Phone: { Moved: null } l } left) l.Moved = left.Fitted;
    }
}
