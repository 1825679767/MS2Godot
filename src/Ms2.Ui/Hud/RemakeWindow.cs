using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The parts of the attribute window under the mouse.</summary>
public enum RemakePart { None, Body, Item, ItemUp, ItemDown, ItemThumb, ItemTrack, Chosen, Outcome, Ingredient, Option, Lock, Set, Kept, Change }

/// <summary>A part and which one of its kind (the item, the ingredient, the lock, the set).</summary>
public readonly record struct RemakeHit(RemakePart Part, int Index = 0)
{
    public static readonly RemakeHit None = new(RemakePart.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(RemakeHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>
/// The attribute window beside the smith's talk: its places, its scroll bar and what the mouse does. The places are the ones of the
/// original window's layout (uiitemenchantdialog) and those its panel takes at rest.
/// </summary>
public sealed partial class RemakeWindow : RemakeWindowState, IDrawnWindow
{
    public const double Width = 835, Height = 688;
    /// <summary>The panel, its lines at rest and the item's slot before and after a set was kept.</summary>
    public const double PanelX = 73, PanelY = 39, PanelWidth = 390, PanelHeight = 537, ListX = PanelX, ListY = PanelY + 172;
    public const double ChosenX = PanelX + 165, ChosenY = PanelY + 83, KeptSlotY = PanelY + 218;
    public const double ButtonX = 184, ButtonY = 604, ButtonWidth = 168, ButtonHeight = 54;
    /// <summary>The boxes of attributes: the item's own, the two to choose from, and the one that was kept.</summary>
    public const double BoxX = PanelX + 5, BoxWidth = 380, BoxHeight = 126, OptionY = ListY + 230, SetY = ListY + 92, SetStep = 124, KeptY = PanelY + 384;
    /// <summary>A lock stands before its attribute; its picture is a pixel larger on the left and at the top.</summary>
    public const double LockSize = 24, LockX = 19.4, LockY = 32;
    /// <summary>A box has room for its title and this many attributes; with more its lines stand higher.</summary>
    public const int RoomFor = 3;
    public const double Raise = 8, RowStep = 19.5, FirstRow = 28.5;
    public const int Columns = 4, ShownRows = 9, ShownSlots = Columns * ShownRows, MostIngredients = 3;
    public const double SlotSize = 60, SlotStep = 63, BagX = 478, ItemsY = 92, IngredientY = ListY + 100, IngredientStep = 100;
    public const double ScrollX = 729, ScrollWidth = 24, ArrowHeight = 25, TrackHeight = 515;
    const double BagsX = 477, BagsWidth = 276, BagHeight = 565;

    public static double IngredientX(int i) => ListX + 54 + IngredientStep * i;
    public static double SetTop(int set) => SetY + SetStep * set;
    /// <summary>How much higher the lines of a box stand.</summary>
    public static double Raised(uint options) => options > RoomFor ? Raise : 0;
    /// <summary>Where the item's attributes were drawn: the middle of the first one in its field, and the way from one to the next.
    /// Larger texts stand further apart, and the locks stand beside them.</summary>
    public void RowsDrawn(double first, double step)
    {
        if (step > 0) (firstRow, rowStep) = (first, step);
    }

    double firstRow = FirstRow, rowStep = RowStep;

    public (double X, double Y) LockPlace(int i) =>
        (BoxX + LockX, OptionY + LockY - Raised(Shown?.OptionCount ?? 0) + firstRow - FirstRow + i * rowStep);

    public readonly ListScroll ItemScroll = new();
    /// <summary>The mouse went from one part to another; the same part twice when what it shows changed.</summary>
    public Action<RemakeHit, RemakeHit> Hovered;
    /// <summary>A slot was filled again.</summary>
    public Action Filled;
    /// <summary>A bag item is dragged out of its slot.</summary>
    public Action<string> SlotDrag;
    /// <summary>The item in a slot, 0 for none.</summary>
    public Func<string, long> ItemAt = static _ => 0;
    public Action Changed { get; set; }

    RemakeHit hover, pressed;
    bool strayed;
    double pressX, pressY, mouseX, mouseY = -1;
    long pressedItem;
    RemakeDirty dirty = RemakeDirty.All;
    readonly List<(string, object)> members = new(48);
    readonly BagSlotLook dragLook = new();

    public RemakeWindow()
    {
        ItemScroll.Place(ScrollX, ItemsY - 1, ScrollWidth, ArrowHeight, TrackHeight);
        ItemScroll.Moved = () => Mark(RemakeDirty.Items | RemakeDirty.ItemBar);
    }

    public RemakeHit Hover => hover;
    public bool Down(RemakeHit h) => pressed == h && hover == h;
    public bool Pressing => pressed.Part != RemakePart.None;
    public bool TooltipWaits => Pressing && !(strayed && hover == pressed);
    public bool Counting => Runs || ItemScroll.Repeating;

    // ---- drawing again

    protected override void Mark(RemakeDirty what)
    {
        bool first = !Dirty;
        dirty |= what;
        if (first && Dirty) Changed?.Invoke();
    }

    public bool Dirty => dirty != RemakeDirty.None;
    public RemakeDirty TakeDirty() { var was = dirty; dirty = RemakeDirty.None; return was; }
    public void MarkAll() => Mark(RemakeDirty.All);
    public void Wake() => Changed?.Invoke();

    // ---- the lists and the slots

    protected override void ListsChanged()
    {
        ItemScroll.SetRows((Items.Count + Columns - 1) / Columns, ShownRows);
        Filled?.Invoke();
        if (hover.Part == RemakePart.Item) Hovered?.Invoke(hover, hover);
    }

    protected override void SlotFilled(string binding)
    {
        bool bag = false;
        for (int i = 0; i < Items.Count && !bag; i++) bag = Items[i] == binding;
        Mark(bag ? RemakeDirty.Items : RemakeDirty.Info);
        Filled?.Invoke();
        if (BindingOf(hover) == binding) Hovered?.Invoke(hover, hover);
    }

    /// <summary>The look of a slot; null gives an empty one.</summary>
    public BagSlotLook Read(string binding, BagSlotLook look)
    {
        members.Clear();
        look.Read(binding != null && SlotMembers?.Invoke(binding, members) == true ? members : null);
        return look;
    }

    /// <summary>The bag item in a drawn slot, counted from the first row in view.</summary>
    public string ItemBinding(int shown) => At(ItemScroll.First * Columns + shown);
    string At(int i) => i >= 0 && i < Items.Count ? Items[i] : null;
    public static (double X, double Y) SlotPlace(int shown) => (BagX + shown % Columns * SlotStep, ItemsY + shown / Columns * SlotStep);

    /// <summary>The slot an item stands in, by the controller's names; null for what is no slot.</summary>
    public string BindingOf(RemakeHit h) => h.Part switch
    {
        RemakePart.Item => At(h.Index),
        RemakePart.Chosen => Shown?.EnchantItem,
        RemakePart.Outcome => Kept?.Binding ?? Outcome?.Binding,
        RemakePart.Ingredient => Shown?.Ingredients is { } l && h.Index < l.Count ? l[h.Index].Binding : null,
        _ => null,
    };

    public (double X, double Y) PlaceOf(RemakeHit h) => h.Part switch
    {
        RemakePart.Item => SlotPlace(h.Index - ItemScroll.First * Columns),
        RemakePart.Ingredient => (IngredientX(h.Index), IngredientY),
        _ => (ChosenX, Phase == RemakePhase.Applied ? KeptSlotY : ChosenY),
    };

    // ---- the mouse

    static bool In(double x, double y, double left, double top, double width, double height) =>
        x >= left && y >= top && x < left + width && y < top + height;

    public RemakeHit HitTest(double x, double y)
    {
        if (In(x, y, BagsX, ItemsY - 1, BagsWidth, BagHeight)) return InBag(x, y);
        if (In(x, y, ButtonX, ButtonY, ButtonWidth, ButtonHeight)) return new(RemakePart.Change);
        // the holes of the picture let the mouse through
        if (!In(x, y, PanelX, PanelY, PanelWidth, ButtonY - PanelY)) return RemakeHit.None;
        switch (Phase)
        {
            case RemakePhase.Chosen:
                if (In(x, y, ChosenX, ChosenY, SlotSize, SlotSize)) return new(RemakePart.Chosen);
                for (int i = 0; i < Math.Min(MostIngredients, Shown.Ingredients?.Count ?? 0); i++)
                    if (In(x, y, IngredientX(i), IngredientY, SlotSize, SlotSize)) return new(RemakePart.Ingredient, i);
                if (HasLocks)
                    for (int i = 0; i < Shown.OptionCount; i++)
                    {
                        var (left, top) = LockPlace(i);
                        if (In(x, y, left - 1, top - 1, LockSize, rowStep)) return new(RemakePart.Lock, i);
                    }
                if (In(x, y, BoxX, OptionY, BoxWidth, BoxHeight)) return new(RemakePart.Option);
                break;
            case RemakePhase.Film or RemakePhase.Choice:
                if (In(x, y, ChosenX, ChosenY, SlotSize, SlotSize)) return new(RemakePart.Outcome);
                for (int i = 0; i < 2 && Phase == RemakePhase.Choice; i++)
                    if (In(x, y, BoxX, SetTop(i), BoxWidth, i == 0 ? SetStep : BoxHeight)) return new(RemakePart.Set, i);
                break;
            case RemakePhase.Applied:
                if (In(x, y, ChosenX, KeptSlotY, SlotSize, SlotSize)) return new(RemakePart.Outcome);
                if (Kept != null && In(x, y, BoxX, KeptY, BoxWidth, BoxHeight)) return new(RemakePart.Kept);
                break;
        }
        return new(RemakePart.Body);
    }

    RemakeHit InBag(double x, double y)
    {
        switch (ItemScroll.PartAt(x, y))
        {
            case ScrollPart.Up: return new(RemakePart.ItemUp);
            case ScrollPart.Down: return new(RemakePart.ItemDown);
            case ScrollPart.Thumb: return new(RemakePart.ItemThumb);
            case ScrollPart.Track: return new(RemakePart.ItemTrack);
        }
        x -= BagX;
        y -= ItemsY;
        if (x < 0 || y < 0 || x % SlotStep >= SlotSize || y % SlotStep >= SlotSize) return new(RemakePart.Body);
        int column = (int)(x / SlotStep), row = (int)(y / SlotStep), i = (ItemScroll.First + row) * Columns + column;
        return column < Columns && row < ShownRows && i < Items.Count ? new(RemakePart.Item, i) : new(RemakePart.Body);
    }

    public bool Enabled(RemakeHit h) => h.Part switch
    {
        RemakePart.ItemUp => ItemScroll.First > 0,
        RemakePart.ItemDown => ItemScroll.First < ItemScroll.Last,
        RemakePart.Change => ButtonOn,
        RemakePart.Lock => HasLocks,
        _ => true,
    };

    /// <summary>The original centres the text over the box's left part, whose right end the attributes seldom reach.</summary>
    const double TipWidth = 258;

    /// <summary>The whole text of a box, and the place it stands over.</summary>
    public (string Text, double X, double Y, double Width, double Height, int Align)? TextTooltip(RemakeHit h) => h.Part switch
    {
        RemakePart.Option => (Shown.Option, BoxX, OptionY, TipWidth, BoxHeight, 1),
        RemakePart.Set => (h.Index == 0 ? Outcome.Before : Outcome.After, BoxX, SetTop(h.Index), TipWidth, BoxHeight, 1),
        RemakePart.Kept => (Kept.Text, BoxX, KeptY, TipWidth, BoxHeight, 1),
        _ => null,
    };

    static readonly PressSounds PartSounds = PressSounds.Of(
        (RemakePart.None, "no part"), (RemakePart.Body, "the window's picture"), (RemakePart.Item, "an item slot; its item sounds by itself"),
        (RemakePart.ItemTrack, "a scroll bar's track"), (RemakePart.Chosen, "a slot that only shows"), (RemakePart.Outcome, "a slot that only shows"),
        (RemakePart.Ingredient, "a slot that only shows"), (RemakePart.Option, "a box that only shows"), (RemakePart.Kept, "a box that only shows"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    protected override void Moved() { if (hover.Part != RemakePart.None) SetHover(HitTest(mouseX, mouseY)); }

    static RemakeDirty PartDirty(RemakePart p) => p switch
    {
        RemakePart.Item or RemakePart.Chosen or RemakePart.Outcome or RemakePart.Ingredient => RemakeDirty.Light,
        RemakePart.ItemUp or RemakePart.ItemDown or RemakePart.ItemThumb => RemakeDirty.ItemBar,
        RemakePart.Change => RemakeDirty.Button,
        RemakePart.Lock => RemakeDirty.Locks,
        RemakePart.Option or RemakePart.Set or RemakePart.Kept => RemakeDirty.Boxes,
        _ => RemakeDirty.None,
    };

    void SetHover(RemakeHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        if (from == pressed) strayed = true;
        MarkParts(from, to);
        Hovered?.Invoke(from, to);
    }

    void SetPressed(RemakeHit to)
    {
        if (to == pressed) return;
        MarkParts(pressed, to);
        (pressed, strayed) = (to, false);
    }

    void MarkParts(RemakeHit a, RemakeHit b)
    {
        if ((PartDirty(a.Part) | PartDirty(b.Part)) is not RemakeDirty.None and var what) Mark(what);
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (ItemScroll.Dragging) { ItemScroll.Drag(y); return; }
        if (pressedItem != 0 && Math.Max(Math.Abs(x - pressX), Math.Abs(y - pressY)) >= BagWindow.DragDistance)
        {
            string binding = BindingOf(pressed);
            long item = pressedItem;
            pressedItem = 0;
            SetPressed(RemakeHit.None);
            if (binding != null && ItemAt(binding) == item && Read(binding, dragLook) is { Empty: false, NoDrag: false }) SlotDrag?.Invoke(binding);
        }
        SetHover(HitTest(x, y));
    }

    public void MouseGone()
    {
        ItemScroll.Release();
        SetHover(RemakeHit.None);
        SetPressed(RemakeHit.None);
        pressedItem = 0;
    }

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        (pressX, pressY) = (x, y);
        SetPressed(hover);
        pressedItem = BindingOf(hover) is { } binding ? ItemAt(binding) : 0;
        if (ItemScroll.PartAt(x, y) is not ScrollPart.None and var part)
        {
            ItemScroll.Press(part, y);
            Wake();
            if (part == ScrollPart.Track) Moved();
        }
    }

    public void MouseUp(double x, double y, bool shift = false)
    {
        var (from, held, item) = (pressed, hover, pressedItem);
        ItemScroll.Release();
        MouseMove(x, y);
        bool dropped = from.Part != RemakePart.None && pressed != from;
        SetPressed(RemakeHit.None);
        pressedItem = 0;
        if (from.Part != RemakePart.None && hover == held && hover != from && hover.Part != RemakePart.None) Hovered?.Invoke(hover, hover);
        if (dropped || from.Part == RemakePart.None || hover != from) return;
        // another item came into the slot between press and release
        if (from.Part == RemakePart.Item && (item == 0 || EnchantWindowState.UidOf(BindingOf(from)) != item)) return;
        Click(from);
    }

    void Click(RemakeHit h)
    {
        switch (h.Part)
        {
            case RemakePart.Item: ChooseItem(EnchantWindowState.UidOf(BindingOf(h))); break;
            case RemakePart.Lock: ToggleLock(h.Index); break;
            case RemakePart.Set: Select(h.Index); break;
            case RemakePart.Change: Press(); break;
        }
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public void PressedOutside() { }

    public bool Wheel(double x, double y, int steps)
    {
        if (!In(x, y, BagsX, ItemsY - 1, BagsWidth, BagHeight)) return HitTest(x, y).Part != RemakePart.None;
        ItemScroll.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    public void Advance(double dt)
    {
        Step(dt);
        if (ItemScroll.Repeating) ItemScroll.Advance(dt, hover == pressed);
    }
}
