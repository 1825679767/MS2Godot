using System.Diagnostics;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Phone;

/// <summary>An amount of the money field: its picture, the number, and what a tap on it does.</summary>
public readonly record struct PhoneMoney(string Name, string Icon, string Amount, Action Tap = null);

/// <summary>
/// The base of the windows drawn for fingers: a frame over the whole height with a title bar, areas with parts, lists that swipe,
/// one popup over them, a note, and the mode that waits for a place. A tap acts when the finger leaves, and only on what it was put
/// down on: a finger that moved more than <see cref="PhoneMetrics.Swipe"/> only swipes, and a part that changed, moved or was
/// covered in between does nothing. The second of two quick taps acts on nothing either, for what lies there now is not what the
/// first one was meant for (<see cref="PhonePart.Again"/>). All coordinates are screen pixels.
/// </summary>
public abstract partial class PhoneWindow : IDrawnWindow
{
    const double HoldTime = 0.45, PressShown = 0.08, NoteTime = 3, AgainTime = 0.35;
    // the times of the original's plus button at the stat points (MyInfoDialog.REPEAT_DELAY, m_repeatAddStatTimer)
    const double RepeatDelay = 0.7, RepeatEvery = 0.05;

    public PhoneKit Kit { get; }
    public PhoneMetrics M => Kit.M;

    readonly List<PhoneArea> areas = new();
    /// <summary>The areas as they lie over each other, the popup and the note last.</summary>
    public IReadOnlyList<PhoneArea> Areas => areas;
    public PhoneArea Frame { get; } = new("frame") { Look = PhoneLook.None };
    public PhoneArea Bar { get; } = new("title bar") { Look = PhoneLook.None };
    public PhoneArea Popup { get; } = new("popup", list: true) { Hidden = true, Popup = true };
    public PhoneArea Note { get; } = new("note") { Hidden = true };

    public Action Changed { get; set; }
    /// <summary>A list moved: only its place changed.</summary>
    public Action<PhoneArea> ListMoved { get; set; }
    /// <summary>Another part is pressed, or none.</summary>
    public Action PressChanged { get; set; }
    public Action CloseAsked { get; set; }
    /// <summary>The seconds the presses are measured with.</summary>
    public Func<double> Clock { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>The screen behind the window is darkened and takes no taps.</summary>
    public bool Dims { get; }

    /// <summary>Off: there is no frame and no title bar, only the popup while it is open.</summary>
    protected virtual bool Framed => true;

    /// <param name="top">The window's top edge in pixels, for one that leaves the upper part of the screen free; below the safe edge
    /// without one.</param>
    /// <param name="dims">Off: the screen beside the window stays as it is, and a tap there is the game's.</param>
    protected PhoneWindow(PhoneKit kit, int? top = null, bool dims = true)
    {
        Kit = kit;
        Dims = dims;
        int side = M.S(20);
        int least = M.SafeTop + M.S(4), y = Math.Max(top ?? least, least), bottom = M.SafeBottom - M.S(3);
        Window = new PhoneRect(M.SafeLeft - side, y, M.SafeRight - M.SafeLeft + 2 * side, bottom - y);
        TitleBar = new PhoneRect(Window.X + M.S(4), y + M.S(15), Window.W - 2 * M.S(4), 2 * M.Gap + M.Button);
        int first = TitleBar.Bottom + M.S(4) + M.Gap;
        Inside = new PhoneRect(M.SafeLeft, first, M.SafeRight - M.SafeLeft, bottom - M.Gap - first);
        FootTop = Inside.Bottom - M.Gap - M.Foot;
        ContentTop = Inside.Y + M.Gap;
        ContentHeight = FootTop - M.Gap - ContentTop;
        areas.Add(Frame);
        areas.Add(Bar);
        areas.Add(Popup);
        areas.Add(Note);
    }

    // ---- layout

    /// <summary>The window's frame, its title bar, and the room for the areas between the safe edges.</summary>
    public PhoneRect Window { get; }
    /// <summary>The part of the screen whose taps are the window's: all of it while the screen is dimmed or a popup is open (a tap
    /// beside the popup closes it).</summary>
    public PhoneRect Touched => Dims || !Popup.Hidden ? new PhoneRect(0, 0, M.Screen.Width, M.Screen.Height) : Framed ? Window : default;
    /// <summary><see cref="Touched"/> changed.</summary>
    public Action TouchedChanged { get; set; }
    public PhoneRect TitleBar { get; }
    public PhoneRect Inside { get; }
    /// <summary>In an area: the top and height of its content, and the top of its last row of buttons.</summary>
    public int ContentTop { get; }
    public int ContentHeight { get; }
    public int FootTop { get; }

    /// <summary>Adds an area over the room's whole height, below the popup.</summary>
    protected PhoneArea AddArea(string name, int x, int width, bool list = false)
    {
        var a = new PhoneArea(name, list) { Box = new PhoneRect(x, Inside.Y, width, Inside.H) };
        areas.Insert(areas.Count - 2, a);
        return a;
    }

    /// <summary>A row of an area: its box less the gap at both sides.</summary>
    protected PhoneRect FootOf(PhoneArea a) => new(a.Box.X + M.Gap, FootTop, a.Box.W - 2 * M.Gap, M.Foot);
    protected PhoneRect ContentOf(PhoneArea a) => new(a.Box.X + M.Gap, ContentTop, a.Box.W - 2 * M.Gap, ContentHeight);

    /// <summary>A finger that went down in an area, beside its list and its parts, moves on: whether the window goes with it
    /// (<see cref="Dragged"/> until <see cref="DragEnded"/>).</summary>
    protected virtual bool DragBegun(PhoneArea area, double x, double y) => false;
    protected virtual void Dragged(double x, double y) { }
    protected virtual void DragEnded() { }
    /// <summary>A tap in an area where no part is.</summary>
    protected virtual void Tapped(PhoneArea area, double x, double y) { }

    /// <summary>Lays out an area's parts from the window's state.</summary>
    protected abstract void Build(PhoneArea area);

    /// <summary>What an area shows changed.</summary>
    public void Mark(PhoneArea area)
    {
        if (area.Stale) return;
        area.Stale = area.Dirty = true;
        Changed?.Invoke();
    }

    /// <summary>Only the frames of an area's slots changed.</summary>
    protected void Reframe(PhoneArea area)
    {
        if (area.Reframed) return;
        area.Reframed = true;
        Changed?.Invoke();
    }

    protected void MarkSlot(PhoneArea area, int slot)
    {
        if (area.Stale || area.ChangedSlots.Contains(slot)) return;
        area.ChangedSlots.Add(slot);
        Changed?.Invoke();
    }

    public virtual void MarkAll()
    {
        foreach (var a in areas) a.Stale = a.Dirty = true;
        Changed?.Invoke();
    }

    /// <summary>Something waits to be laid out or drawn. A window with more to draw than its areas adds its own.</summary>
    public virtual bool Dirty
    {
        get
        {
            foreach (var a in areas) if (a.Stale || a.Dirty || a.Reframed || a.ChangedSlots.Count > 0) return true;
            return false;
        }
    }

    /// <summary>The window puts right what hangs on something else (what is chosen, what it shows of it) before anything is laid out.</summary>
    protected virtual void BeforeSettle() { }

    /// <summary>Lays out what changed since the last time. The canvas calls it before it draws, a press before it looks for a part.</summary>
    public void Settle()
    {
        BeforeSettle();
        for (int i = 0; i < areas.Count; i++)
        {
            var a = areas[i];
            if (!a.Stale) continue;
            a.Stale = false;
            a.Dirty = true;
            a.Parts.Clear();
            if (a == Frame) { if (Framed) BuildFrame(); }
            else if (a == Bar) { if (Framed) BuildBar(); }
            else if (a == Popup) BuildPopup();
            else if (a == Note) BuildNote();
            else Build(a);
            if (placing != null) Light(a);
        }
    }

    void BuildFrame()
    {
        Frame.Box = new PhoneRect(0, 0, M.Screen.Width, M.Screen.Height);
        if (Dims) Frame.Parts.Add(new PhonePart { Name = "behind", Kind = PhoneKind.Panel, Look = PhoneLook.Dim, Box = Frame.Box });
        Frame.Parts.Add(new PhonePart { Name = "window", Kind = PhoneKind.Panel, Look = PhoneLook.Window, Box = Window });
        foreach (var a in areas)
            if (a.Look == PhoneLook.Panel && !a.Hidden && a != Popup && a != Note)
                Frame.Parts.Add(new PhonePart { Name = a.Name, Kind = PhoneKind.Panel, Look = PhoneLook.Panel, Box = a.Box });
    }

    // ---- title bar

    public string Title { get; private set; } = "";
    public string TitleIcon { get; private set; }
    protected void SetTitle(string title, string icon) { (Title, TitleIcon) = (title, icon); Mark(Bar); }

    readonly List<PhoneMoney> money = new();
    /// <summary>Where the money field and the search field stand: the left and right edge of the area below; no width = none.</summary>
    protected PhoneRect MoneyEdges, SearchEdges, CloseEdges;
    /// <summary>The edges of what a window puts into the title bar itself (<see cref="BuildOwn"/>).</summary>
    protected PhoneRect OwnEdges;
    /// <summary>Puts the window's own parts into the title bar.</summary>
    protected virtual void BuildOwn(PhoneRect box) { }

    protected void SetMoney(IEnumerable<PhoneMoney> amounts) { money.Clear(); money.AddRange(amounts); Mark(Bar); }

    public PhoneRect SearchBox => SearchEdges.Empty ? default : new PhoneRect(SearchEdges.X, TitleBar.Y + M.Gap, SearchEdges.W, M.Button);
    /// <summary>Where the search text is written: between the magnifier and the cross that clears it.</summary>
    public PhoneRect SearchTextBox
    {
        get
        {
            var b = SearchBox;
            return new PhoneRect(b.X + M.Button, b.Y, b.W - M.Button - (Clears ? M.Button : 2 * M.Gap), b.H);
        }
    }
    string searchText = "", searchHint = "";
    bool searchFocused;
    protected string SearchHint { set { searchHint = value ?? ""; Mark(Bar); } }
    protected void ShowSearch(string text, bool focused)
    {
        if (text == searchText && focused == searchFocused) return;
        (searchText, searchFocused) = (text, focused);
        Mark(Bar);
    }
    public bool SearchFocused => searchFocused;
    /// <summary>The field has its cross without a text too: it shuts the search.</summary>
    protected bool SearchShuts;
    bool Clears => SearchShuts || searchText.Length > 0;
    protected virtual void SearchTapped() { }
    protected virtual void SearchCleared() { }

    void BuildBar()
    {
        Bar.Box = TitleBar;
        int y = TitleBar.Y + M.Gap, h = M.Button, middle = y + h / 2;
        int x = M.SafeLeft + M.Gap, icon = M.S(112);
        double shape = TitleIcon == null ? 0 : Kit.Font.Shape(TitleIcon);
        if (shape > 0)
        {
            int w = (int)Math.Round(icon * shape);
            var box = new PhoneRect(x, middle - icon / 2, w, icon);
            var p = new PhonePart { Name = "title picture", Kind = PhoneKind.Picture, Box = box };
            p.Icons.Add(new PhoneIcon(TitleIcon, box));
            Bar.Parts.Add(p);
            x += w + M.Gap;
        }
        else x = Math.Max(x, TitleBar.X + 2 * M.Gap);
        int end = !OwnEdges.Empty ? OwnEdges.X : !MoneyEdges.Empty ? MoneyEdges.X : !SearchEdges.Empty ? SearchEdges.X : CloseEdges.Empty ? M.SafeRight - h : CloseEdges.X;
        Bar.Parts.Add(Kit.Text("title", Title, M.S(56), PhoneKit.White, x, middle, width: end - x - M.Gap));
        if (!MoneyEdges.Empty) BuildMoney(new PhoneRect(MoneyEdges.X, y, MoneyEdges.W, h), middle);
        if (!SearchEdges.Empty) BuildSearch(middle);
        if (!OwnEdges.Empty) BuildOwn(new PhoneRect(OwnEdges.X, y, OwnEdges.W, h));
        var close = CloseEdges.Empty ? new PhoneRect(M.SafeRight - h, y, h, h) : new PhoneRect(CloseEdges.X, y, CloseEdges.W, h);
        Bar.Parts.Add(Kit.Button("close", close, null, AskClose, icon: "close", iconHeight: M.S(56), row: "title bar"));
    }

    void BuildSearch(int middle)
    {
        var b = SearchBox;
        var field = new PhonePart { Name = "search", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = b, Tap = SearchTapped, Row = "title bar" };
        int s = M.S(52);
        double shape = Kit.Font.Shape("search");
        int w = Math.Max(1, (int)Math.Round(s * (shape > 0 ? shape : 1)));
        field.Icons.Add(new PhoneIcon("search", new PhoneRect(b.X + (M.Button - w) / 2, middle - s / 2, w, s), PhoneKit.InField));
        var t = SearchTextBox;
        // a text being written is drawn by its field
        if (!searchFocused)
        {
            string text = searchText.Length > 0 ? searchText : searchHint;
            field.Label = Kit.Cut(text, M.S(42), t.W);
            field.LabelSize = M.S(42);
            field.Texts.Add(new PhoneText(field.Label, field.LabelSize, searchText.Length > 0 ? PhoneKit.White : PhoneKit.InField, t.X, middle));
        }
        Bar.Parts.Add(field);
        if (!Clears) return;
        var clear = new PhonePart { Name = "clear search", Kind = PhoneKind.Button, Look = PhoneLook.None, Box = new PhoneRect(b.Right - M.Button, b.Y, M.Button, b.H), Tap = SearchCleared };
        Bar.Parts.Add(Kit.Face(clear, null, 0, 0, "close", M.S(44), iconColor: PhoneKit.OnCell));
    }

    /// <summary>The amounts stand as one group in the middle of their field. Numbers that are too long are all made smaller alike.</summary>
    void BuildMoney(PhoneRect box, int middle)
    {
        var field = new PhonePart { Name = "money", Kind = PhoneKind.Field, Look = PhoneLook.Field, Box = box, Row = "title bar" };
        Bar.Parts.Add(field);
        if (money.Count == 0) return;
        int icon = M.S(56), gap = M.Gap, between = 3 * M.Gap, size = M.Big;
        double Group(int s)
        {
            double sum = (money.Count - 1) * between;
            foreach (var m in money) sum += icon * Shape(m.Icon) + gap + Kit.Width(m.Amount, s);
            return sum;
        }
        double Shape(string name) { double v = Kit.Font.Shape(name); return v > 0 ? v : 1; }
        while (size > 8 && Group(size) > box.W - 2 * M.Gap - M.Gap) size--;
        double x = box.X + (box.W - Group(size)) / 2;
        for (int i = 0; i < money.Count; i++)
        {
            var m = money[i];
            int w = (int)Math.Round(icon * Shape(m.Icon)), left = (int)Math.Round(x);
            field.Icons.Add(new PhoneIcon(m.Icon, new PhoneRect(left, middle - icon / 2, w, icon)));
            field.Texts.Add(new PhoneText(m.Amount, size, PhoneKit.White, left + w + gap, middle));
            double next = x + icon * Shape(m.Icon) + gap + Kit.Width(m.Amount, size) + between;
            if (m.Tap != null)
            {
                // the finger may hit anywhere in the amount's share of the field
                int a = i == 0 ? box.X : (int)(x - between / 2.0), b = i == money.Count - 1 ? box.Right : (int)(next - between / 2.0);
                Bar.Parts.Add(new PhonePart { Name = m.Name, Kind = PhoneKind.Field, Look = PhoneLook.None, Box = new PhoneRect(a, box.Y, b - a, box.H), Tap = m.Tap });
            }
            x = next;
        }
    }

    /// <summary>The back gesture's step out of an open search; false when none is open.</summary>
    protected virtual bool LeaveSearch() => false;

    protected virtual void AskClose() => CloseAsked?.Invoke();

    /// <summary>The back gesture: first what lies over the window goes, then an open search, then the window.</summary>
    public void Back() { if (!StepBack()) AskClose(); }

    /// <summary>One step back inside the window; false when only the window itself is left to close.</summary>
    protected bool StepBack()
    {
        if (placing != null) StopPlacing();
        else if (!Popup.Hidden) ClosePopup();
        else return LeaveSearch();
        return true;
    }

    // ---- the finger

    PhoneArea pressedArea;
    string pressedName;
    string pressedKey;
    bool pressedOff;
    int pressedPopup;
    PhoneRect pressedBox;
    double downX, downY, downAt, movedAt, tapAt = double.NegativeInfinity;
    bool down, swiped, stopped, acted, shown, dragging;
    /// <summary>A slider in a list was pressed: the finger's way tells whether it is meant or the list.</summary>
    bool slideWaits;
    /// <summary>A slider in a list shows its press by its knob, not by a light over the whole row's end.</summary>
    bool inSlide;
    bool repeating;         // the part under the finger has repeated: its tap is spent
    double repeatAt;
    Action repeatEnd;

    /// <summary>The part under the finger that a tap would act on, for the canvas to show; null for none.</summary>
    public (PhoneArea Area, PhonePart Part) Pressed => shown && pressedArea != null && pressedArea.Find(pressedName) is { } p ? (pressedArea, p) : default;
    public bool Pressing => down;
    /// <summary>The box of the last tap.</summary>
    protected (double X, double Y) LastTap { get; private set; } = (-1, -1);

    PhoneArea AreaAt(double x, double y)
    {
        for (int i = areas.Count - 1; i >= 0; i--)
        {
            var a = areas[i];
            if (a.Hidden || a == Frame || a == Note) continue;
            if (a.Box.Has(x, y)) return a;
            if (a.Popup) return null;
        }
        return null;
    }

    public void MouseDown(double x, double y)
    {
        Settle();
        if (down) Lose();
        (down, swiped, stopped, acted, shown, slideWaits, inSlide) = (true, false, false, false, false, false, false);
        (downX, downY, downAt) = (x, y, movedAt = Clock());
        repeatAt = downAt + RepeatDelay;
        pressedArea = AreaAt(x, y);
        (pressedName, pressedPopup) = (null, popups);
        if (pressedArea == null) { acted = Second(x, y, downAt); return; }
        var list = pressedArea.List;
        bool inList = list != null && list.View.Has(x, y);
        if (inList) stopped = list.Scroll.Press(y, downAt);
        var p = pressedArea.At(x, y);
        if (p is not { Again: true } && Second(x, y, downAt)) { acted = true; return; }
        if (p == null || stopped) return;
        (pressedName, pressedBox, pressedKey, pressedOff) = (p.Name, p.Box, p.Key, p.Off);
        if (p.Slide != null)
        {
            slideWaits = inSlide = inList;
            if (inList) pressedBox = p.Box.Moved(list.View.X, 0); else p.Slide(Along(p.Box, x));
            return;
        }
        if (inList) Wake();        // a window at rest counts no time: neither the press would show nor the hold end
        else Show(true);
    }

    /// <summary>The window opened by a tap on something else: a quick second one there is not for the window.</summary>
    protected void OpenedBy(double x, double y) => (LastTap, tapAt) = ((x, y), Clock());

    /// <summary>A press so soon after a tap at the same place belongs to that tap.</summary>
    bool Second(double x, double y, double now) => now - tapAt < AgainTime && Near(x, y, LastTap.X, LastTap.Y, M.Button / 2.0);

    static bool Near(double x, double y, double toX, double toY, double room) => (x - toX) * (x - toX) + (y - toY) * (y - toY) < room * room;

    static double Along(PhoneRect box, double x) => Math.Clamp((x - box.X) / Math.Max(1, box.W), 0, 1);

    void Show(bool on)
    {
        if (shown == on) return;
        shown = on;
        PressChanged?.Invoke();
    }

    public void MouseMove(double x, double y)
    {
        if (!down || pressedArea == null) return;
        if (repeating)
        {
            if (!Near(x, y, downX, downY, M.Swipe)) StopRepeat();
            return;
        }
        var list = pressedArea.List;
        if (slideWaits && !Near(x, y, downX, downY, M.Swipe))
        {
            slideWaits = false;
            if (Math.Abs(x - downX) > Math.Abs(y - downY)) list.Scroll.Cancel();
            else pressedName = null;
        }
        if (!slideWaits && !swiped && pressedName != null && pressedArea.Find(pressedName) is { Slide: { } slide }) { slide(Along(pressedBox, x)); return; }
        if (!swiped)
        {
            double before = movedAt;
            movedAt = Clock();
            if (Near(x, y, downX, downY, M.Swipe)) return;
            swiped = true;
            Show(false);
            if (list != null && list.Scroll.Held)
            {
                // a slow frame tells of the whole way at once: only what makes it a swipe is left out
                double way = y - downY;
                list.Scroll.Take(Math.Abs(way) > M.Swipe ? downY + Math.Sign(way) * M.Swipe : y, before);
                if (list.Scroll.Drag(y, movedAt)) ListMoved?.Invoke(pressedArea);
            }
            else if (pressedName == null && !stopped) dragging = DragBegun(pressedArea, x, y);
            return;
        }
        if (dragging) { Dragged(x, y); return; }
        if (list != null && list.Scroll.Drag(y, Clock())) ListMoved?.Invoke(pressedArea);
    }

    /// <summary>The click of a used button. It comes with the tap and not with the press, for a press may begin a swipe; items and
    /// text fields have none, as on the desktop.</summary>
    public Action Click = () => UiSound.Play("button_click");

    public void MouseUp(double x, double y, bool shift)
    {
        if (!down) return;
        if (dragging) Dragged(x, y);
        down = false;
        EndDrag();
        StopRepeat();
        repeating = false;
        var area = pressedArea;
        string name = pressedName;
        bool tap = !swiped && !stopped && !acted && Near(x, y, downX, downY, M.Swipe);
        Show(false);
        (pressedArea, pressedName) = (null, null);
        if (area?.List is { } list && list.Scroll.Held) { list.Scroll.Release(Clock()); if (list.Scroll.Running) Wake(); }
        if (!tap) return;
        Settle();
        (LastTap, tapAt) = ((x, y), Clock());
        // something opened or closed over the window while the finger lay on it
        if (pressedPopup != popups) return;
        if (area == null)
        {
            if (placing != null) StopPlacing();
            else if (!Popup.Hidden && !Popup.Box.Has(x, y)) ClosePopup();
            return;
        }
        var p = name == null ? null : area.At(downX, downY);
        if (name != null && (p == null || p.Name != name || p.Key != pressedKey || pressedOff && !p.Off)) return;
        if (placing != null && !area.Popup && p is not { Keeps: true, Off: false }) { Placed(area, p); return; }
        if (p == null) { Tapped(area, x, y); return; }
        if (p.Slide != null) { if (slideWaits) p.Slide(Along(pressedBox, x)); return; }
        if (p.Why is { Length: > 0 } why) { Say(why); return; }
        if (p.Tap != null && (p.Clicks || p.Kind is not (PhoneKind.Slot or PhoneKind.Field))) Click?.Invoke();
        p.Tap?.Invoke();
        if (Counting) Wake();      // the tap may have moved a list
    }

    /// <summary>The press is gone without a tap: the window lost the finger.</summary>
    public void Lose()
    {
        if (!down) return;
        down = false;
        EndDrag();
        StopRepeat();
        repeating = false;
        Show(false);
        if (pressedArea?.List is { } list) { list.Scroll.Cancel(); if (list.Scroll.Running) Wake(); }
        (pressedArea, pressedName) = (null, null);
    }

    /// <summary>A finger that already lies on an area goes on dragging there; letting it go is no tap.</summary>
    protected void Carry(PhoneArea area, double x, double y)
    {
        Lose();
        (down, swiped, pressedArea, pressedName, downX, downY) = (true, true, area, null, x, y);
        dragging = DragBegun(area, x, y);
    }

    void EndDrag()
    {
        if (!dragging) return;
        dragging = false;
        DragEnded();
    }

    public void MouseGone() { }
    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public void PressedOutside() { }

    public virtual bool Wheel(double x, double y, int notches)
    {
        Settle();
        if (AreaAt(x, y)?.List is not { } list || !list.View.Has(x, y) || list.Scroll.Max <= 0) return false;
        int step = list.Row > 0 ? list.Row : M.S(60);
        list.Scroll.MoveTo(Math.Round((double)list.Scroll.Offset / step - notches) * step);
        Wake();
        return true;
    }

    // ---- time

    /// <summary>Something moves or counts, so the canvas asks for frames. A window with motion of its own adds it.</summary>
    public virtual bool Counting
    {
        get
        {
            if (down || noteLeft > 0) return true;
            for (int i = 0; i < areas.Count; i++) if (areas[i].List is { } l && l.Scroll.Running) return true;
            return false;
        }
    }

    /// <summary>Asks the canvas for frames.</summary>
    public void Wake() => Changed?.Invoke();

    public virtual void Advance(double dt)
    {
        for (int i = 0; i < areas.Count; i++)
            if (areas[i].List is { } l && l.Scroll.Advance(dt)) ListMoved?.Invoke(areas[i]);
        if (down && !swiped && !stopped && (!acted || repeatEnd != null) && pressedName != null) Repeat();
        if (down && !swiped && !stopped && !acted && pressedName != null)
        {
            double held = Clock() - downAt;
            if (held >= PressShown && !inSlide) Show(true);
            if (held >= HoldTime && pressedArea.Find(pressedName)?.Hold is { } hold && placing == null) { (acted, LastTap) = (true, (downX, downY)); Show(false); hold(); }
        }
        if (noteLeft > 0 && (noteLeft -= dt) <= 0) { Note.Hidden = true; Mark(Note); }
    }

    void Repeat()
    {
        double now = Clock();
        if (now < repeatAt) return;
        var p = pressedPopup == popups && placing == null ? pressedArea.Find(pressedName) : null;
        if (p?.Repeat == null || p.Off || p.Key != pressedKey) { StopRepeat(); return; }
        if (!repeating) Click?.Invoke();
        repeating = acted = true;
        repeatEnd = p.RepeatEnd ?? Nothing;
        repeatAt = now + RepeatEvery;      // one a frame at most: a standstill of the game adds none
        p.Repeat();
    }

    static readonly Action Nothing = () => { };

    void StopRepeat()
    {
        var end = repeatEnd;
        repeatEnd = null;
        end?.Invoke();
        if (end != null) Show(false);
    }

    // ---- a place for what was chosen

    sealed record Placing(Func<PhoneArea, PhonePart, bool> Can, Action<PhoneArea, PhonePart> Put);
    Placing placing;
    /// <summary>The next tap says where to.</summary>
    public bool IsPlacing => placing != null;

    /// <summary>The parts that can take it glow; a tap on one puts it there, a tap anywhere else gives up.</summary>
    protected void StartPlacing(string say, Func<PhoneArea, PhonePart, bool> can, Action<PhoneArea, PhonePart> put)
    {
        ClosePopup();
        placing = new Placing(can, put);
        Settle();
        foreach (var a in areas) Light(a);
        PlacingChanged();
        if (!string.IsNullOrEmpty(say)) Say(say);
    }

    /// <summary>The wait for a place began or ended.</summary>
    protected virtual void PlacingChanged() { }

    protected void StopPlacing()
    {
        if (placing == null) return;
        placing = null;
        Hush();
        foreach (var a in areas) Light(a);
        PlacingChanged();
    }

    void Light(PhoneArea a)
    {
        bool any = false;
        void Look(List<PhonePart> parts)
        {
            foreach (var p in parts)
            {
                bool lit = placing != null && !a.Popup && p.Tap != null && placing.Can(a, p);
                any |= lit != p.Lit;
                p.Lit = lit;
            }
        }
        Look(a.Parts);
        if (a.List != null) Look(a.List.Parts);
        if (any) Reframe(a);
    }

    void Placed(PhoneArea area, PhonePart p)
    {
        var was = placing;
        StopPlacing();
        if (p != null && was.Can(area, p)) was.Put(area, p);
    }

    // ---- the note

    string note = "";
    double noteLeft;

    /// <summary>Says something for a moment, over the window's lower part, or beside an open popup.</summary>
    public void Say(string text)
    {
        (note, noteLeft, Note.Hidden) = (text ?? "", NoteTime, false);
        Mark(Note);
        Wake();
    }

    /// <summary>What was said is over: something else begins.</summary>
    protected void Hush()
    {
        noteLeft = 0;
        if (Note.Hidden) return;
        Note.Hidden = true;
        Mark(Note);
    }

    void BuildNote()
    {
        if (Note.Hidden || note.Length == 0) return;
        int size = M.Text(44), side = 2 * M.Gap;
        List<PhoneRun[]> lines;
        int pitch = PhoneKit.LinePitch(size), w, h;
        void Wrap(double room)
        {
            lines = new List<PhoneRun[]>();
            foreach (string given in note.Split('\n')) lines.AddRange(Kit.Wrap(new[] { new PhoneRun(given, PhoneKit.White) }, size, room));
            double widest = 0;
            foreach (var l in lines) widest = Math.Max(widest, Kit.Width(l[0].Text, size));
            w = (int)Math.Ceiling(widest) + 2 * side;
            h = Math.Max(M.Button, (lines.Count - 1) * pitch + (int)Math.Ceiling(Kit.Font.Cap(size)) + 2 * side);
        }
        Wrap(Inside.W * 0.6);
        Note.Box = new PhoneRect(M.Screen.Width / 2 - w / 2, FootTop - M.Gap - h, w, h);
        if (!Popup.Hidden && Note.Box.Meets(Popup.Box))
        {
            // the popup's own parts are what it is about: above it, else at the side with more room
            var b = Popup.Box;
            if (b.Y - M.Gap - h >= M.SafeTop) Note.Box = Note.Box with { Y = b.Y - M.Gap - h };
            else
            {
                bool right = M.SafeRight - b.Right >= b.X - M.SafeLeft;
                int x = right ? b.Right + M.Gap : M.SafeLeft, room = (right ? M.SafeRight - x : b.X - M.Gap - x) - 2 * side;
                if (room >= M.S(300))
                {
                    Wrap(room);
                    Note.Box = new PhoneRect(right ? x : b.X - M.Gap - w, Math.Max(M.SafeTop, b.Y + (b.H - h) / 2), w, h);
                }
            }
        }
        var p = new PhonePart { Name = "note", Kind = PhoneKind.Panel, Look = PhoneLook.Clear, Box = Note.Box, Label = note, LabelSize = size };
        double first = Note.Box.Y + (h - (lines.Count - 1) * pitch) / 2.0;
        for (int i = 0; i < lines.Count; i++)
            p.Texts.Add(new PhoneText(lines[i][0].Text, size, PhoneKit.White, Note.Box.X + w / 2, (int)Math.Round(first + i * pitch), PhoneAlign.Middle));
        Note.Parts.Add(p);
    }

    /// <summary>Everything that belongs to the moment goes: the window closes or its field does.</summary>
    protected void Rest()
    {
        Lose();
        StopPlacing();
        ClosePopup();
        Hush();
    }
}
