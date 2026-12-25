using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What of the storage window the mouse can be on.</summary>
public enum StorePart { None, Body, DragBar, Close, Button, Slot, ScrollUp, ScrollDown, Thumb, Track, Count, Search, SearchGo, Grip, Candidate, CandidateUp, CandidateDown, CandidateThumb, CandidateTrack }

/// <summary>A part and which one of its kind (the button, the store's slot, the name in the search list).</summary>
public readonly record struct StoreHit(StorePart Part, int Index = 0)
{
    public static readonly StoreHit None = new(StorePart.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(StoreHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The parts of the window whose picture changed since it was last drawn.</summary>
[Flags]
public enum StoreDirty { None = 0, Buttons = 1, Scroll = 2, Texts = 4, Search = 8, Close = 16, Motion = 32, Clocks = 64, Title = 128, Grip = 256, Candidates = 512, All = 1023 }

/// <summary>One of the bank's four buttons: an icon with its text ("$" + a string's name) under it.</summary>
public sealed record StoreButton(string Name, string Callback, string Label, double X);

/// <summary>
/// The storage window without its movie, the bank's and the storage cube's: where its parts are, what the mouse is on, what is
/// scrolled, and what a click asks of <see cref="StoreDialogController"/>. It knows nothing of drawing: a canvas takes what
/// changed (<see cref="TakeDirty"/>, <see cref="TakeSlots"/>).
/// </summary>
public sealed partial class StoreWindow : IStoreWindow, IDrawnWindow
{
    public const double Width = 436, BarHeight = 55;
    public const int Columns = 6, MostRows = 6, MostShown = Columns * MostRows;
    public const double SlotStep = 63, SlotSize = 60, SlotX = 17;
    public const double CloseX = 396, CloseY = 16, CloseWidth = 26, CloseHeight = 27;
    public const double SearchX = 15, SearchY = 68, SearchWidth = 406, SearchHeight = 30, SearchTextX = 7, SearchTextY = 7;
    public const double GoX = 394, GoY = 71, GoWidth = 24, GoHeight = 25;
    public const int SearchMaxChars = 32;
    /// <summary>The names offered under the search field: up to five rows, their scroll bar at the right end.</summary>
    public const double CandidateX = SearchX, CandidateY = 99, CandidateWidth = SearchWidth, CandidateHeight = 26, CandidateBarX = CandidateX + CandidateWidth - ScrollWidth;
    public const int ShownCandidates = 5;
    public const double ScrollX = 397, ScrollWidth = 24, ArrowHeight = 25;
    public const double CountX = 24, CountY = 492, CountWidth = 95, CountHeight = 24.1;
    /// <summary>A button's icon, and its text's field from the icon's corner. The mouse takes both, not what lies between them.</summary>
    public const double ButtonY = 536, IconSize = 28, LabelX = -36, LabelY = 32, LabelWidth = 100, LabelHeight = 21;
    /// <summary>The grip at the cube window's lower right corner: it lights up, the window has one size.</summary>
    public const double GripSize = 30, GripRight = 30.4, GripBottom = 30.4;
    /// <summary>The grip is a triangle in its corner: across and down together, this much of its box is empty.</summary>
    public const double GripCut = 25.5;

    public readonly StoreButton[] Buttons =
    {
        new("m_depositMeso", "onClickDeposit", "$s_store_savemeso", 56),
        new("m_withDrawMeso", "onClickWithDraw", "$s_store_takemeso", 156),
        new("m_sort", "onClickSort", "$s_store_range", 254),
        new("m_expandSlot", "onClickExpandSlot", "$s_store_expand", 354),
    };

    // what the window asks of its host
    /// <summary>A callback of the window to its controller, by the movie's callback name.</summary>
    public Action<string, object[]> Report;
    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<StoreHit, StoreHit> Hovered;
    /// <summary>The controller filled a slot, or all of them, again.</summary>
    public Action Filled;
    /// <summary>A slot's item is picked up / the title bar is taken / it is let go.</summary>
    public Action<int> SlotDrag;
    public Action WindowDrag, WindowDrop, CloseAsked;
    /// <summary>Sets the search field, which the host owns.</summary>
    public Action<string> SearchTextSet;
    /// <summary>The search field gets or loses the cursor.</summary>
    public Action<bool> SearchFocus;
    /// <summary>The window itself takes the keyboard or drops it.</summary>
    public Action<bool> WindowFocus;
    /// <summary>The binding name of a slot.</summary>
    public Func<int, string> SlotName = static i => StoreDialogController.SlotName(i);
    /// <summary>A slot's members from the controller; false = no item.</summary>
    public Func<int, List<(string, object)>, bool> SlotMembers;
    /// <summary>Which item a slot holds now (its uid, 0 = none). A press and a drag are for the item they began on: the store can
    /// change in between, and another item in that slot is not to be moved or taken out for it.</summary>
    public Func<int, long> ItemAt = static _ => 0;
    /// <summary>Makes the window's objects on its host's stage and gives the dialog's entity.</summary>
    public Func<UiHost, AsObject> Opening;
    /// <summary>Something needs drawing (once until the marks are taken).</summary>
    public Action Changed { get; set; }

    /// <summary>The rows of the store and which of them show.</summary>
    public readonly ListScroll Scroll = new();
    /// <summary>The names under the search field and which of them show; its thumb has one length.</summary>
    public readonly ListScroll List = new() { MinThumb = 40, MaxThumb = 40 };

    StoreHit hover = StoreHit.None, pressed = StoreHit.None;
    double pressX, pressY;
    long pressedItem, rightPressedItem;
    int rightPressed = -1;
    StoreDirty dirty = StoreDirty.All;
    ulong slotDirty = AllSlots;
    const ulong AllSlots = ulong.MaxValue >> (64 - MostShown);
    readonly BagSlotLook[] looks = new BagSlotLook[MostShown];
    readonly List<(string, object)> members = new(48);
    readonly Dictionary<int, Cooling> cooldowns = new();
    sealed class Cooling(float remain, float total) { public float Remain = remain; public readonly float Total = total; }
    readonly List<int> ended = new();

    public StoreWindow()
    {
        for (int i = 0; i < looks.Length; i++) looks[i] = new BagSlotLook();
        Scroll.Moved = () => { MarkSlots(); Mark(StoreDirty.Scroll | StoreDirty.Motion); };
        List.Moved = () => Mark(StoreDirty.Candidates);
        Shape(StoreForm.Bank, MostRows);
    }

    // ---- the two forms

    public StoreForm Form { get; private set; }
    public bool Bank => Form == StoreForm.Bank;
    /// <summary>The rows of slots the window has room for.</summary>
    public int ShownRows { get; private set; }
    public int ShownSlots => ShownRows * Columns;
    public double Height => Bank ? 610 : 185 + SlotStep * ShownRows;
    public double SlotY => Bank ? 105 : 167;
    public double SlotsHeight => SlotStep * ShownRows;

    AsObject IStoreWindow.Open(UiHost host, StoreForm form, int rows)
    {
        Shape(form, rows);
        return Opening?.Invoke(host);
    }

    void Shape(StoreForm form, int rows)
    {
        Form = form;
        ShownRows = form == StoreForm.Bank ? MostRows : Math.Clamp(rows, 1, MostRows);
        Scroll.Place(ScrollX, form == StoreForm.Bank ? 103 : 165, ScrollWidth, ArrowHeight, SlotsHeight - 2 * ArrowHeight);
        Scroll.SetRows(Rows, ShownRows);
        MarkAll();
    }

    // the movies' whole size, with the parts they keep hidden beside the panel: measured from the places they open at, the same in
    // both data sets, at any number of items and at any stage size
    (double Width, double Height) IStoreWindow.CentredSize => Form == StoreForm.Bank ? (885, 621) : (872, 682);

    // ---- what it shows

    public string Mesos { get; private set; } = "";
    public string Count { get; private set; } = "";
    public string ItemName { get; private set; } = "";
    public string ItemDescription { get; private set; } = "";
    public int SlotCount { get; private set; }
    public int Rows => (SlotCount + Columns - 1) / Columns;
    public StoreHit Hover => hover;
    public StoreHit Pressed => pressed;
    bool strayed;
    /// <summary>The part that looks pressed: until the held mouse has left it once; back on it, it looks as any part under the mouse.</summary>
    public StoreHit Down => strayed ? default : pressed;
    /// <summary>Goes up at each play of the slot expansion effect.</summary>
    public int ExpandPlays { get; private set; }
    /// <summary>The slot whose item is being dragged (its icon is dimmed), -1 for none.</summary>
    public int Dragged { get; private set; } = -1;
    public void SetDragged(int slot)
    {
        if (slot == Dragged) return;
        int from = Dragged;
        Dragged = slot;
        if (from >= 0) MarkShown(ShownOf(from));
        if (slot >= 0) MarkShown(ShownOf(slot));
    }

    void IStoreWindow.SetItem(string name, string description)
    {
        (ItemName, ItemDescription) = (name ?? "", description ?? "");
        Mark(StoreDirty.Texts);
    }
    void IStoreWindow.SetMesos(string text) { if (Mesos == (text ?? "")) return; Mesos = text ?? ""; Mark(StoreDirty.Texts); }
    void IStoreWindow.SetCount(string text) { if (Count == (text ?? "")) return; Count = text ?? ""; Mark(StoreDirty.Texts); }
    void IStoreWindow.PlayExpandEffect() { ExpandPlays++; Mark(StoreDirty.Motion); }

    // ---- marks

    void Mark(StoreDirty what)
    {
        bool first = !Dirty;
        dirty |= what;
        if (first && Dirty) Changed?.Invoke();
    }

    void MarkShown(int shown)
    {
        if (shown < 0 || shown >= ShownSlots) return;
        bool first = !Dirty;
        slotDirty |= 1UL << shown;
        if (first) Changed?.Invoke();
    }

    void MarkSlots()
    {
        bool first = !Dirty;
        slotDirty = AllSlots;
        if (first) Changed?.Invoke();
    }

    /// <summary>Asks for a frame without anything to draw again (time has to pass).</summary>
    public void Wake() => Changed?.Invoke();
    public bool Dirty => dirty != StoreDirty.None || slotDirty != 0;
    public StoreDirty TakeDirty() { var d = dirty; dirty = StoreDirty.None; return d; }
    /// <summary>The shown slots (bit = place on the page) to draw again.</summary>
    public ulong TakeSlots() { var s = slotDirty; slotDirty = 0; return s; }
    /// <summary>Everything is drawn again (a new size of the screen or of its texts).</summary>
    public void MarkAll() { Mark(StoreDirty.All); MarkSlots(); }

    // ---- the slots

    /// <summary>The store's slot at a place of the shown page, -1 past the store's end.</summary>
    public int SlotAt(int shown) { int i = Scroll.First * Columns + shown; return shown >= 0 && shown < ShownSlots && i < SlotCount ? i : -1; }
    /// <summary>The place of a slot among the shown ones, -1 when it is scrolled out.</summary>
    public int ShownOf(int slot) { int i = slot - Scroll.First * Columns; return i >= 0 && i < ShownSlots && slot < SlotCount ? i : -1; }
    /// <summary>The place in the window of a shown slot.</summary>
    public (double X, double Y) SlotPlace(int shown) => (SlotX + shown % Columns * SlotStep, SlotY + shown / Columns * SlotStep);

    /// <summary>Reads a shown slot from the store again and gives what it shows (the canvas calls it for the slots it draws).</summary>
    public BagSlotLook ReadSlot(int shown)
    {
        var look = looks[shown];
        members.Clear();
        int slot = SlotAt(shown);
        look.Read(slot >= 0 && SlotMembers != null && SlotMembers(slot, members) ? members : null);
        if (slot >= 0) { if (look.Total > 0 && look.Remain > 0) cooldowns[slot] = new(look.Remain, look.Total); else cooldowns.Remove(slot); }
        return look;
    }

    /// <summary>What a shown slot showed when it was last read.</summary>
    public BagSlotLook Look(int shown) => looks[shown];
    /// <summary>What a slot of the store shows now, null when it is not on the page.</summary>
    public BagSlotLook LookOf(int slot) => ShownOf(slot) is >= 0 and var shown ? (slotDirty & 1UL << shown) != 0 ? ReadSlot(shown) : looks[shown] : null;

    void IStoreWindow.SetSlots(int count)
    {
        SlotCount = Math.Max(0, count);
        cooldowns.Clear();
        Scroll.SetRows(Rows, ShownRows);
        MarkSlots();
        Mark(StoreDirty.Scroll);
        var was = hover;
        Rehover();
        if (hover == was) HoverAgain(was.Index);
        Filled?.Invoke();
    }

    void IStoreWindow.SlotChanged(int slot)
    {
        cooldowns.Remove(slot);
        MarkShown(ShownOf(slot));
        HoverAgain(slot);
        Filled?.Invoke();
    }

    // the tooltip of a slot that is filled again under the mouse follows what is in it now
    void HoverAgain(int slot) { if (hover.Part == StorePart.Slot && hover.Index == slot) Hovered?.Invoke(hover, hover); }

    /// <summary>The found slot's row shows: where it is when it already shows, else with up to four rows above it. All slots are
    /// drawn again: the mark of the search before leaves its slots.</summary>
    void IStoreWindow.ShowFound(int slot)
    {
        if (ShownOf(slot) < 0 && Scroll.MoveTo(slot / Columns - 4)) Rehover();
        MarkSlots();
    }

    // ---- cooldowns

    /// <summary>The cooldown a slot shows, (0, 0) when none runs.</summary>
    public (float Remain, float Total) Cooldown(int slot) => cooldowns.TryGetValue(slot, out var c) ? (c.Remain, c.Total) : default;
    public bool Pressing => pressed.Part != StorePart.None;
    public bool TooltipWaits => Pressing && !(strayed && hover == pressed);
    /// <summary>Time has to pass for what the window shows.</summary>
    public bool Counting => cooldowns.Count > 0 || Scroll.Repeating || List.Repeating;

    /// <summary>Lets <paramref name="dt"/> seconds pass: the clocks are drawn again only when one of them or its text moves a step,
    /// the slot itself only when its cooldown ends.</summary>
    public void Advance(double dt)
    {
        if (Scroll.Repeating) Scroll.Advance(dt, hover == pressed);
        if (List.Repeating) List.Advance(dt, hover == pressed);
        if (cooldowns.Count == 0) return;
        ended.Clear();
        foreach (var (slot, c) in cooldowns)
        {
            float before = c.Remain, remain = before - (float)dt;
            if (remain <= 0) { ended.Add(slot); MarkShown(ShownOf(slot)); continue; }
            c.Remain = remain;
            if (ShownOf(slot) >= 0 && (BagWindow.CooldownStep(remain, c.Total) != BagWindow.CooldownStep(before, c.Total) || BagWindow.TextStep(remain) != BagWindow.TextStep(before)))
                Mark(StoreDirty.Clocks);
        }
        foreach (int slot in ended) cooldowns.Remove(slot);
    }

    // ---- the search field

    public string SearchText { get; private set; } = "";
    public bool SearchFocused { get; private set; }
    void IItemSearchField.FocusSearch(bool on) => SearchFocus?.Invoke(on);
    void IItemSearchField.FocusWindow(bool on)
    {
        WindowFocus?.Invoke(on);
        if (on) SetCandidateList(Array.Empty<string>());   // the search is made: also with the mouse on the list
    }
    /// <summary>The names offered under the field.</summary>
    public IReadOnlyList<string> Candidates { get; private set; } = Array.Empty<string>();
    public int CandidateRows => Math.Min(ShownCandidates, Candidates.Count);
    void IItemSearchField.SetCandidates(IReadOnlyList<string> names) => SetCandidateList(names);
    void IItemSearchField.ClearSearch() { SearchTextSet?.Invoke(""); SearchChanged(""); MarkSlots(); }

    void SetCandidateList(IReadOnlyList<string> names)
    {
        if (names.Count == 0 && Candidates.Count == 0) return;
        Candidates = names.ToArray();
        List.Release();
        List.SetRows(0, 1);   // from the first name again
        List.Place(CandidateBarX, CandidateY, ScrollWidth, ArrowHeight, Math.Max(0, CandidateRows * CandidateHeight - 2 * ArrowHeight));
        List.SetRows(Candidates.Count, CandidateRows);
        Mark(StoreDirty.Candidates);
        Rehover();
    }

    /// <summary>The field's text and focus as the host's text field has them.</summary>
    public void SearchChanged(string text)
    {
        text ??= "";
        if (text.Length == 0) SetCandidateList(Array.Empty<string>());
        if (SearchText == text) return;
        SearchText = text;
        if (!SearchFocused) Mark(StoreDirty.Search);   // the hint stands in an empty field
    }
    public void SearchFocusChanged(bool on)
    {
        if (SearchFocused == on) return;
        SearchFocused = on;
        Mark(StoreDirty.Search);
        if (!on && !OnList(hover)) SetCandidateList(Array.Empty<string>());
    }

    // a press on the list takes the focus from the field and keeps the list open for its release or its scroll bar: the next
    // press elsewhere closes it
    void LeaveList(StoreHit to) { if (!SearchFocused && !OnList(to)) SetCandidateList(Array.Empty<string>()); }
    static bool OnList(StoreHit h) => h.Part is >= StorePart.Candidate and <= StorePart.CandidateTrack;

    /// <summary>The mouse was pressed beside the window.</summary>
    public void PressedOutside() => LeaveList(StoreHit.None);

    // ---- the mouse

    static bool In(double x, double y, double left, double top, double width, double height) =>
        x >= left && y >= top && x < left + width && y < top + height;

    public (double X, double Y) GripPlace => (Width - GripRight, Height - GripBottom);

    /// <summary>The part at a point of the window.</summary>
    public StoreHit HitTest(double x, double y)
    {
        if (!In(x, y, 0, 0, Width, Height)) return StoreHit.None;
        if (Candidates.Count > 0 && In(x, y, CandidateX, CandidateY, CandidateWidth, CandidateRows * CandidateHeight))   // over the slots
            return List.PartAt(x, y) switch
            {
                ScrollPart.Up => new(StorePart.CandidateUp),
                ScrollPart.Down => new(StorePart.CandidateDown),
                ScrollPart.Thumb => new(StorePart.CandidateThumb),
                ScrollPart.Track => new(StorePart.CandidateTrack),
                _ => new(StorePart.Candidate, List.First + (int)((y - CandidateY) / CandidateHeight)),
            };
        if (In(x, y, CloseX, CloseY, CloseWidth, CloseHeight)) return new(StorePart.Close);
        if (In(x, y, 0, 0, Width, BarHeight)) return new(StorePart.DragBar);
        switch (Scroll.PartAt(x, y))
        {
            case ScrollPart.Up: return new(StorePart.ScrollUp);
            case ScrollPart.Down: return new(StorePart.ScrollDown);
            case ScrollPart.Thumb: return new(StorePart.Thumb);
            case ScrollPart.Track: return new(StorePart.Track);
        }
        if (In(x, y, SlotX, SlotY, Columns * SlotStep, SlotsHeight))
        {
            int column = (int)((x - SlotX) / SlotStep), row = (int)((y - SlotY) / SlotStep);
            return x - SlotX - column * SlotStep < SlotSize && y - SlotY - row * SlotStep < SlotSize && SlotAt(row * Columns + column) is >= 0 and var slot
                ? new(StorePart.Slot, slot) : new(StorePart.Body);
        }
        if (!Bank) return In(x, y, GripPlace.X, GripPlace.Y, GripSize, GripSize) && x - GripPlace.X + y - GripPlace.Y >= GripCut ? new(StorePart.Grip) : new(StorePart.Body);
        if (In(x, y, GoX, GoY, GoWidth, GoHeight)) return new(StorePart.SearchGo);
        if (In(x, y, SearchX, SearchY, SearchWidth, SearchHeight)) return new(StorePart.Search);
        if (In(x, y, CountX, CountY, CountWidth, CountHeight)) return new(StorePart.Count);
        for (int i = 0; i < Buttons.Length; i++)
            if (In(x, y, Buttons[i].X, ButtonY, IconSize, IconSize) || In(x, y, Buttons[i].X + LabelX, ButtonY + LabelY, LabelWidth, LabelHeight)) return new(StorePart.Button, i);
        return new(StorePart.Body);
    }

    /// <summary>The text of a part's tooltip ("$" + a string's name), its rectangle and how it is aligned; null = none. A slot's
    /// tooltip is its item's, from the controller.</summary>
    public (string Text, double X, double Y, double Width, double Height, int Align)? TextTooltip(StoreHit h) =>
        h.Part == StorePart.Count ? ("$s_inventory_slot_count", CountX, CountY, CountWidth, CountHeight, 1) : null;

    double mouseX = -1, mouseY = -1;
    void Rehover() { if (hover.Part != StorePart.None) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(StoreHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        if (from == pressed) strayed = true;
        if ((PartDirty(from) | PartDirty(to)) is not StoreDirty.None and var what) Mark(what);
        Hovered?.Invoke(from, to);
    }

    static StoreDirty PartDirty(StoreHit h) => h.Part switch
    {
        StorePart.Button => StoreDirty.Buttons,
        StorePart.ScrollUp or StorePart.ScrollDown or StorePart.Thumb => StoreDirty.Scroll,
        StorePart.SearchGo => StoreDirty.Search,   // the box itself has no look of its own under the mouse
        StorePart.Close => StoreDirty.Close,
        StorePart.Slot => StoreDirty.Motion,
        StorePart.Grip => StoreDirty.Grip,
        >= StorePart.Candidate and <= StorePart.CandidateTrack => StoreDirty.Candidates,
        _ => StoreDirty.None,
    };

    void SetPressed(StoreHit to)
    {
        if (to == pressed) return;
        if ((PartDirty(pressed) | PartDirty(to)) is not StoreDirty.None and var what) Mark(what);
        (pressed, strayed) = (to, false);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (StorePart.None, "no part"), (StorePart.Body, "the window's picture"), (StorePart.DragBar, "the title bar"),
        (StorePart.Slot, "an item slot; its item sounds by itself"), (StorePart.Track, "a scroll bar's track"), (StorePart.CandidateTrack, "a scroll bar's track"),
        (StorePart.Count, "a text"), (StorePart.Search, "a text field"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    /// <summary>Whether a part takes a press; an arrow at its end of the list does not.</summary>
    public bool Enabled(StoreHit h) => h.Part switch
    {
        StorePart.ScrollUp => Scroll.First > 0,
        StorePart.ScrollDown => Scroll.First < Scroll.Last,
        StorePart.CandidateUp => List.First > 0,
        StorePart.CandidateDown => List.First < List.Last,
        _ => true,
    };

    public void MouseMove(double x, double y)
    {
        mouseX = x; mouseY = y;
        if (Scroll.Dragging) { Scroll.Drag(y); return; }
        if (List.Dragging) { List.Drag(y); return; }
        if (pressed.Part == StorePart.Slot && Math.Max(Math.Abs(x - pressX), Math.Abs(y - pressY)) >= BagWindow.DragDistance)
        {
            int slot = pressed.Index;
            SetPressed(StoreHit.None);
            if (ItemAt(slot) == pressedItem && LookOf(slot) is { Empty: false, NoDrag: false }) SlotDrag?.Invoke(slot);
        }
        SetHover(HitTest(x, y));
    }

    bool barTaken;
    void DropBar() { if (!barTaken) return; barTaken = false; WindowDrop?.Invoke(); }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone()
    {
        Scroll.Release();
        List.Release();
        SetHover(StoreHit.None);
        DropBar();
        SetPressed(StoreHit.None);
        rightPressed = -1;
    }

    static ScrollPart ScrollPartOf(StorePart p) => p switch
    {
        StorePart.ScrollUp or StorePart.CandidateUp => ScrollPart.Up,
        StorePart.ScrollDown or StorePart.CandidateDown => ScrollPart.Down,
        StorePart.Thumb or StorePart.CandidateThumb => ScrollPart.Thumb,
        StorePart.Track or StorePart.CandidateTrack => ScrollPart.Track,
        _ => ScrollPart.None,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        pressX = x; pressY = y;
        LeaveList(hover);
        SetPressed(hover);
        pressedItem = hover.Part == StorePart.Slot ? ItemAt(hover.Index) : 0;
        if (hover.Part == StorePart.DragBar) { barTaken = true; WindowDrag?.Invoke(); }
        else if (ScrollPartOf(hover.Part) is not ScrollPart.None and var part)
        {
            (OnList(hover) ? List : Scroll).Press(part, y);
            Wake();
            if (part == ScrollPart.Track) Rehover();
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        var held = hover;
        Scroll.Release();
        List.Release();
        SetPressed(StoreHit.None);
        DropBar();
        MouseMove(x, y);
        // the button was let go on another part than it was pressed on: that part's tooltip was held back until now
        if (from.Part != StorePart.None && hover == held && hover != from && hover.Part != StorePart.None) Hovered?.Invoke(hover, hover);
        if (from.Part != StorePart.None && hover == from && (from.Part != StorePart.Slot || ItemAt(from.Index) == pressedItem)) Click(from, shift);
    }

    /// <summary>What a left click on a part does.</summary>
    public void Click(StoreHit on, bool shift = false)
    {
        switch (on.Part)
        {
            case StorePart.Close: CloseAsked?.Invoke(); break;
            case StorePart.Button when on.Index < Buttons.Length: Report?.Invoke(Buttons[on.Index].Callback, Array.Empty<object>()); break;
            // the whole box takes the cursor, also its edge around the text field
            case StorePart.Search: if (!SearchFocused) SearchFocus?.Invoke(true); break;
            case StorePart.SearchGo: Report?.Invoke("onItemSearch", new object[] { SearchText }); break;
            case StorePart.Candidate when on.Index < Candidates.Count:
                string name = Candidates[on.Index];
                SearchChanged(name);
                SearchTextSet?.Invoke(name);
                SetCandidateList(Array.Empty<string>());
                SearchFocus?.Invoke(false);
                Report?.Invoke("onSelected", new object[] { name });
                break;
            case StorePart.Slot when shift: Report?.Invoke("notifySlotShiftClick", new object[] { SlotName(on.Index) }); break;
        }
    }

    /// <summary>Takes a slot's item out, as a right click on it does.</summary>
    public void Use(int slot) => Report?.Invoke("notifySlotUse", new object[] { SlotName(slot), 1 });

    public void RightDown(double x, double y)
    {
        rightPressed = HitTest(x, y) is { Part: StorePart.Slot } h ? h.Index : -1;
        rightPressedItem = rightPressed >= 0 ? ItemAt(rightPressed) : 0;
    }

    /// <summary>Every right click takes from the slot: unlike the bag's, two quick ones are two.</summary>
    public void RightUp(double x, double y)
    {
        int slot = rightPressed;
        rightPressed = -1;
        if (slot >= 0 && HitTest(x, y) == new StoreHit(StorePart.Slot, slot) && ItemAt(slot) == rightPressedItem) Use(slot);
    }

    /// <summary>The wheel over the slots, the bar or the list of names: a row for each notch, times the scroll speed option.</summary>
    public bool Wheel(double x, double y, int notches)
    {
        var over = HitTest(x, y);
        if (OnList(over))
        {
            List.Wheel(notches);
            MouseMove(x, y);
            return true;
        }
        if (over.Part is not (StorePart.Slot or StorePart.Body or StorePart.ScrollUp or StorePart.ScrollDown or StorePart.Thumb or StorePart.Track)) return false;
        Scroll.Wheel(notches);
        MouseMove(x, y);
        return true;
    }
}
