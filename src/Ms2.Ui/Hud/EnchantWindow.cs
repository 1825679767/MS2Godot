using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The parts of the enchant window under the mouse.</summary>
public enum EnchantPart
{
    None, Body, Item, ItemUp, ItemDown, ItemThumb, ItemTrack, Catalyst, CatalystUp, CatalystDown, CatalystThumb, CatalystTrack,
    BagInfo, Chosen, Outcome, Equip, Ingredient, Enchant, StackUp, StackDown, StackInfo,
}

/// <summary>A part and which one of its kind (the item, the catalyst, the ingredient).</summary>
public readonly record struct EnchantHit(EnchantPart Part, int Index = 0)
{
    public static readonly EnchantHit None = new(EnchantPart.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(EnchantHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>Where the panel's lines stand under the item's name, which follows what there is to tell.</summary>
public readonly record struct EnchantRows(double Prop, double Slots, int Ingredients, double Fee, double Options, double OptionStep, int OptionCount, double Success, double Sale,
    double Name, double Stack)
{
    public const int MostOptions = 3;

    /// <summary>
    /// <paramref name="chance"/>: how high the text of the chance stands; an event's rate is a second line of it. <paramref name="line"/>:
    /// how high a line of text is, <paramref name="saleLine"/>: the discount's, which is written larger. The original lets a list that is too long run under the panel's edge, the last lines cut (charges, three
    /// rows and a discount at once do that); here the gaps between the lines give way first, and only when that is not enough the discount
    /// stands over the item.
    /// </summary>
    public static EnchantRows Of(EnchantInfo i, double chance, double line = 18, double saleLine = 26)
    {
        bool sale = !string.IsNullOrEmpty(i?.SaleDesc);
        var rows = Tight(i, chance, 0);
        double over = (sale ? rows.Sale + saleLine : rows.Success + line) + Below - Bottom;
        if (over <= 0) return rows;
        var least = Tight(i, chance, 1);
        double room = sale ? rows.Sale - least.Sale : rows.Success - least.Success;
        if (over <= room) return Tight(i, chance, over / room);
        if (!sale) return least;
        over = rows.Success + line + Below - Bottom;
        return Tight(i, chance, Math.Clamp(over / (rows.Success - least.Success), 0, 1)) with { Sale = OverItem };
    }

    /// <summary>The panel's lower edge and a place over the item, seen from the list, and what a line keeps clear under it.</summary>
    const double Bottom = 380, OverItem = -148, Below = 5;

    /// <summary><paramref name="tight"/>: from the original's gaps (0) to the smallest ones (1).</summary>
    static EnchantRows Tight(EnchantInfo i, double chance, double tight)
    {
        bool gauge = i?.Frame == EnchantInfo.GaugeFrame, stack = i?.Frame == EnchantInfo.FailStackFrame;
        double name = gauge ? 0 : -10 * tight, prop = name + (stack || gauge ? 26 : 27);
        double charges = prop + chance + ChanceGap - 5 * tight, slots = gauge ? 72 : charges + (stack ? StackHeight - 6 * tight : 0);
        double y = slots + 112 - 12 * tight, fee = y;
        if (!string.IsNullOrEmpty(i?.Fee)) y += 24;
        int count = Math.Min(MostOptions, i?.Options?.Count ?? 0);
        // the KMS row says the value in the name and is a line lower
        double step = count > 0 && i.Options[0].Before != null ? 41 : 31;
        step -= 3 * tight;
        double success = y + count * step;
        return new(prop, slots, i?.Ingredients?.Count ?? 0, fee, y, step, count, success, success + 20 - 2 * tight, name, charges);
    }

    public const double SlotStep = 80, StackHeight = 68, ChanceGap = 10;
    /// <summary>The slots stand in the middle, the equipment's first.</summary>
    public double EquipX => 152 - SlotStep / 2 * Ingredients;
    public double IngredientX(int i) => EquipX + SlotStep * (i + 1);
}

/// <summary>
/// The enchant window beside the smith's talk, of the enchant and of the peachy enchant: its places, its scroll bars and what the
/// mouse does. The places are the ones of the original window's layout (uiitemenchantdialog) and those its panel takes at rest.
/// </summary>
public sealed partial class EnchantWindow : EnchantWindowState, IDrawnWindow
{
    public const double Width = 835, Height = 688;
    /// <summary>The panel, its lines at rest and the chosen item's slot before and after the item is known.</summary>
    public const double PanelX = 73, PanelY = 39, PanelWidth = 390, PanelHeight = 537, ListX = PanelX, ListY = PanelY + 172;
    public const double ChosenX = PanelX + 165, EmptyY = PanelY + 218, ChosenY = PanelY + 83;
    public const double ButtonX = 184, ButtonY = 604, ButtonWidth = 168, ButtonHeight = 54;
    public const int Columns = 4, ShownRows = 4, ShownSlots = Columns * ShownRows;
    public const double SlotSize = 60, SlotStep = 63, BagX = 478, ItemsY = 92, CatalystsY = 407;
    public const double ScrollX = 729, ScrollWidth = 24, ArrowHeight = 25, TrackHeight = 200;
    public const double TitleX = 478, TitleY = 368, BagInfoY = 367, InfoSize = 22;
    /// <summary>In the row of the charges.</summary>
    public const double StackX = 55.35, StackDownX = 67, StackUpX = 193, StackButtonY = 30, StackButtonSize = 28;
    /// <summary>The marks of the two tooltips stand beside their texts: behind the catalysts' title, before the charges' line.</summary>
    public double BagInfoX = 731.6, StackInfoX = 25.1;
    const double BagsX = 477, BagsWidth = 276, BagHeight = 250;

    public readonly ListScroll ItemScroll = new();
    public readonly ListScroll CatalystScroll = new();

    // what the window asks of its host
    public Action<EnchantHit, EnchantHit> Hovered;
    /// <summary>A slot is filled again: the item under the finger or the mouse may be another one.</summary>
    public Action Filled;
    public Action<string> SlotDrag;
    /// <summary>The uid of the item in a binding's slot, 0 for none.</summary>
    public Func<string, long> ItemAt = static _ => 0;
    public Action Changed { get; set; }

    EnchantHit hover, pressed;
    bool strayed;
    double pressX, pressY, mouseX = -1, mouseY = -1;
    long pressedItem;
    EnchantDirty dirty = EnchantDirty.All;
    readonly List<(string, object)> members = new(48);
    readonly BagSlotLook dragLook = new();

    public EnchantWindow()
    {
        ItemScroll.Place(ScrollX, ItemsY - 1, ScrollWidth, ArrowHeight, TrackHeight);
        CatalystScroll.Place(ScrollX, CatalystsY - 1, ScrollWidth, ArrowHeight, TrackHeight);
        ItemScroll.Moved = () => Mark(EnchantDirty.Items | EnchantDirty.ItemBar);
        CatalystScroll.Moved = () => Mark(EnchantDirty.Catalysts | EnchantDirty.CatalystBar);
    }

    public EnchantHit Hover => hover;
    /// <summary>The part that looks pressed: the held one while the mouse is on it.</summary>
    public EnchantHit Down => strayed ? default : pressed;
    public bool Pressing => pressed.Part != EnchantPart.None;
    public bool TooltipWaits => Pressing && !(strayed && hover == pressed);
    public bool Counting => Runs || ItemScroll.Repeating || CatalystScroll.Repeating;

    /// <summary>The lines' places for what is shown; a new item or update gives new ones.</summary>
    public EnchantRows Rows { get; private set; } = EnchantRows.Of(null, 0);
    double chanceHeight;
    /// <summary>How high the text of the chance is as it is drawn: the lines below follow it.</summary>
    public double ChanceHeight
    {
        get => chanceHeight;
        set { if (chanceHeight != value) Rows = EnchantRows.Of(Shown, chanceHeight = value, lineHeight, saleHeight); }
    }
    double lineHeight = 18, saleHeight = 26;
    /// <summary>How high one line of the panel's text and the line of a discount are as they are drawn.</summary>
    public void SetLines(double line, double sale)
    {
        if (lineHeight == line && saleHeight == sale) return;
        Rows = EnchantRows.Of(Shown, chanceHeight, lineHeight = line, saleHeight = sale);
    }

    // ---- what is to be drawn again

    protected override void Mark(EnchantDirty what)
    {
        if ((what & (EnchantDirty.Info | EnchantDirty.Values)) != 0) Rows = EnchantRows.Of(Shown, chanceHeight, lineHeight, saleHeight);
        bool first = !Dirty;
        dirty |= what;
        if (first && Dirty) Changed?.Invoke();
    }

    public bool Dirty => dirty != EnchantDirty.None;
    public EnchantDirty TakeDirty() { var d = dirty; dirty = EnchantDirty.None; return d; }
    public void MarkAll() => Mark(EnchantDirty.All);
    public void Wake() => Changed?.Invoke();

    protected override void ListsChanged()
    {
        ItemScroll.SetRows((Items.Count + Columns - 1) / Columns, ShownRows);
        CatalystScroll.SetRows((Catalysts.Count + Columns - 1) / Columns, ShownRows);
        Filled?.Invoke();
        if (hover.Part is EnchantPart.Item or EnchantPart.Catalyst) Hovered?.Invoke(hover, hover);
    }

    protected override void SlotFilled(string binding)
    {
        Mark(binding.StartsWith(ItemEnchantDialogController.EquipBag + ".", StringComparison.Ordinal) ? EnchantDirty.Catalysts
            : UidOf(binding) != 0 && ItemsHave(binding) ? EnchantDirty.Items : EnchantDirty.Info | EnchantDirty.Result);
        Filled?.Invoke();
        if (BindingOf(hover) == binding) Hovered?.Invoke(hover, hover);
    }

    bool ItemsHave(string binding) { foreach (string b in Items) if (b == binding) return true; return false; }

    /// <summary>Fills a look with what a binding's slot holds.</summary>
    public BagSlotLook Read(string binding, BagSlotLook look)
    {
        members.Clear();
        look.Read(binding != null && SlotMembers?.Invoke(binding, members) == true ? members : null);
        return look;
    }

    /// <summary>The binding in a shown slot of the items or of the catalysts, null in an empty one.</summary>
    public string ItemBinding(int shown) => Binding(Items, ItemScroll.First * Columns + shown);
    public string CatalystBinding(int shown) => Binding(Catalysts, CatalystScroll.First * Columns + shown);
    static string Binding(IReadOnlyList<string> of, int i) => i >= 0 && i < of.Count ? of[i] : null;

    public static (double X, double Y) SlotPlace(bool catalysts, int shown) =>
        (BagX + shown % Columns * SlotStep, (catalysts ? CatalystsY : ItemsY) + shown / Columns * SlotStep);

    /// <summary>The binding of a slot under the mouse, null for a part that is no slot.</summary>
    public string BindingOf(EnchantHit h) => h.Part switch
    {
        EnchantPart.Item => Binding(Items, h.Index),
        EnchantPart.Catalyst => Binding(Catalysts, h.Index),
        EnchantPart.Chosen => Shown?.EnchantItem,
        EnchantPart.Outcome => Outcome?.Binding,
        EnchantPart.Equip => Shown?.EquipIngredient?.Binding,
        EnchantPart.Ingredient => Shown?.Ingredients is { } list && h.Index < list.Count ? list[h.Index].Binding : null,
        _ => null,
    };

    /// <summary>Where a part's slot stands.</summary>
    public (double X, double Y) PlaceOf(EnchantHit h) => h.Part switch
    {
        EnchantPart.Item => SlotPlace(false, h.Index - ItemScroll.First * Columns),
        EnchantPart.Catalyst => SlotPlace(true, h.Index - CatalystScroll.First * Columns),
        EnchantPart.Chosen => (ChosenX, ChosenY),
        EnchantPart.Outcome => (ChosenX, EmptyY),
        EnchantPart.Equip => (ListX + Rows.EquipX, ListY + Rows.Slots),
        EnchantPart.Ingredient => (ListX + Rows.IngredientX(h.Index), ListY + Rows.Slots),
        _ => default,
    };

    // ---- the parts under the mouse

    static bool In(double x, double y, double left, double top, double w, double h) => x >= left && y >= top && x < left + w && y < top + h;

    public EnchantHit HitTest(double x, double y)
    {
        if (!In(x, y, 0, 0, Width, Height)) return EnchantHit.None;
        if (In(x, y, BagsX, ItemsY - 1, BagsWidth, BagHeight)) return InBag(x, y, false);
        if (In(x, y, BagsX, CatalystsY - 1, BagsWidth, BagHeight)) return InBag(x, y, true);
        if (In(x, y, BagInfoX, BagInfoY, InfoSize, InfoSize)) return new(EnchantPart.BagInfo);
        if (In(x, y, ButtonX, ButtonY, ButtonWidth, ButtonHeight)) return new(EnchantPart.Enchant);
        if (!In(x, y, PanelX, PanelY, PanelWidth, ButtonY - PanelY)) return EnchantHit.None;   // the holes of the picture let the mouse through
        if (Phase == EnchantPhase.Done && Outcome?.Binding != null && In(x, y, ChosenX, EmptyY, SlotSize, SlotSize)) return new(EnchantPart.Outcome);
        if (Phase != EnchantPhase.Chosen || Shown == null) return new(EnchantPart.Body);
        if (In(x, y, ChosenX, ChosenY, SlotSize, SlotSize)) return new(EnchantPart.Chosen);
        double lx = x - ListX, ly = y - ListY;
        if (In(lx, ly, Rows.EquipX, Rows.Slots, SlotSize, SlotSize)) return new(EnchantPart.Equip);
        for (int i = 0; i < Rows.Ingredients; i++) if (In(lx, ly, Rows.IngredientX(i), Rows.Slots, SlotSize, SlotSize)) return new(EnchantPart.Ingredient, i);
        if (HasStack)
        {
            (lx, ly) = (lx - StackX, ly - Rows.Stack);
            if (In(lx, ly, StackInfoX, 0, InfoSize, InfoSize)) return new(EnchantPart.StackInfo);
            if (In(lx, ly, StackDownX, StackButtonY, StackButtonSize, StackButtonSize)) return new(EnchantPart.StackDown);
            if (In(lx, ly, StackUpX, StackButtonY, StackButtonSize, StackButtonSize)) return new(EnchantPart.StackUp);
        }
        return new(EnchantPart.Body);
    }

    EnchantHit InBag(double x, double y, bool catalysts)
    {
        var scroll = catalysts ? CatalystScroll : ItemScroll;
        switch (scroll.PartAt(x, y))
        {
            case ScrollPart.Up: return new(catalysts ? EnchantPart.CatalystUp : EnchantPart.ItemUp);
            case ScrollPart.Down: return new(catalysts ? EnchantPart.CatalystDown : EnchantPart.ItemDown);
            case ScrollPart.Thumb: return new(catalysts ? EnchantPart.CatalystThumb : EnchantPart.ItemThumb);
            case ScrollPart.Track: return new(catalysts ? EnchantPart.CatalystTrack : EnchantPart.ItemTrack);
        }
        x -= BagX;
        y -= catalysts ? CatalystsY : ItemsY;
        if (x < 0 || y < 0 || x % SlotStep >= SlotSize || y % SlotStep >= SlotSize) return new(EnchantPart.Body);
        int column = (int)(x / SlotStep), row = (int)(y / SlotStep), i = (scroll.First + row) * Columns + column;
        return column < Columns && row < ShownRows && i < (catalysts ? Catalysts : Items).Count
            ? new(catalysts ? EnchantPart.Catalyst : EnchantPart.Item, i) : new(EnchantPart.Body);
    }

    /// <summary>Whether a part takes a press.</summary>
    public bool Enabled(EnchantHit h) => h.Part switch
    {
        EnchantPart.ItemUp => ItemScroll.First > 0,
        EnchantPart.ItemDown => ItemScroll.First < ItemScroll.Last,
        EnchantPart.CatalystUp => CatalystScroll.First > 0,
        EnchantPart.CatalystDown => CatalystScroll.First < CatalystScroll.Last,
        EnchantPart.Enchant => ButtonOn,
        EnchantPart.StackUp => StackUpOn,
        EnchantPart.StackDown => StackDownOn,
        _ => true,
    };

    /// <summary>The text of a part's tooltip ("$" + a string's name), its rectangle and how it is aligned; null = none.</summary>
    public (string Text, double X, double Y, double Width, double Height, int Align)? TextTooltip(EnchantHit h) => h.Part switch
    {
        EnchantPart.BagInfo => ("$s_enchant_equip_ingredient_tooltip", BagInfoX, BagInfoY, InfoSize, InfoSize, 1),
        EnchantPart.StackInfo => ("$s_enchant_fail_stack_info_tooltip", ListX + StackX + StackInfoX, ListY + Rows.Stack, InfoSize, InfoSize, 1),
        _ => null,
    };

    static readonly PressSounds PartSounds = PressSounds.Of(
        (EnchantPart.None, "no part"), (EnchantPart.Body, "the window's picture"),
        (EnchantPart.Item, "an item slot; its item sounds by itself"), (EnchantPart.Catalyst, "an item slot; its item sounds by itself"),
        (EnchantPart.ItemTrack, "a scroll bar's track"), (EnchantPart.CatalystTrack, "a scroll bar's track"),
        (EnchantPart.BagInfo, "a tooltip's mark"), (EnchantPart.StackInfo, "a tooltip's mark"),
        (EnchantPart.Chosen, "a slot that only shows"), (EnchantPart.Outcome, "a slot that only shows"),
        (EnchantPart.Equip, "a slot that only shows"), (EnchantPart.Ingredient, "a slot that only shows"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    protected override void Moved() { if (hover.Part != EnchantPart.None) SetHover(HitTest(mouseX, mouseY)); }

    static EnchantDirty PartDirty(EnchantHit h) => h.Part switch
    {
        EnchantPart.Item or EnchantPart.Catalyst or EnchantPart.Chosen or EnchantPart.Outcome or EnchantPart.Equip or EnchantPart.Ingredient => EnchantDirty.Light,
        EnchantPart.ItemUp or EnchantPart.ItemDown or EnchantPart.ItemThumb => EnchantDirty.ItemBar,
        EnchantPart.CatalystUp or EnchantPart.CatalystDown or EnchantPart.CatalystThumb => EnchantDirty.CatalystBar,
        EnchantPart.BagInfo => EnchantDirty.BagInfo,
        EnchantPart.Enchant => EnchantDirty.Button,
        EnchantPart.StackUp or EnchantPart.StackDown or EnchantPart.StackInfo => EnchantDirty.Stack,
        _ => EnchantDirty.None,
    };

    void SetHover(EnchantHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        if (from == pressed) strayed = true;
        if ((PartDirty(from) | PartDirty(to)) is not EnchantDirty.None and var what) Mark(what);
        Hovered?.Invoke(from, to);
    }

    void SetPressed(EnchantHit to)
    {
        if (to == pressed) return;
        if ((PartDirty(pressed) | PartDirty(to)) is not EnchantDirty.None and var what) Mark(what);
        (pressed, strayed) = (to, false);
    }

    public void MouseMove(double x, double y)
    {
        mouseX = x; mouseY = y;
        if (ItemScroll.Dragging) { ItemScroll.Drag(y); return; }
        if (CatalystScroll.Dragging) { CatalystScroll.Drag(y); return; }
        if (pressedItem != 0 && Math.Max(Math.Abs(x - pressX), Math.Abs(y - pressY)) >= BagWindow.DragDistance)
        {
            string binding = BindingOf(pressed);
            long item = pressedItem;
            pressedItem = 0;
            SetPressed(EnchantHit.None);
            if (binding != null && ItemAt(binding) == item && Read(binding, dragLook) is { Empty: false, NoDrag: false }) SlotDrag?.Invoke(binding);
        }
        SetHover(HitTest(x, y));
    }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone()
    {
        ItemScroll.Release();
        CatalystScroll.Release();
        SetHover(EnchantHit.None);
        SetPressed(EnchantHit.None);
        pressedItem = 0;
    }

    static (bool Catalysts, ScrollPart Part) ScrollOf(EnchantPart p) => p switch
    {
        EnchantPart.ItemUp => (false, ScrollPart.Up),
        EnchantPart.ItemDown => (false, ScrollPart.Down),
        EnchantPart.ItemThumb => (false, ScrollPart.Thumb),
        EnchantPart.ItemTrack => (false, ScrollPart.Track),
        EnchantPart.CatalystUp => (true, ScrollPart.Up),
        EnchantPart.CatalystDown => (true, ScrollPart.Down),
        EnchantPart.CatalystThumb => (true, ScrollPart.Thumb),
        EnchantPart.CatalystTrack => (true, ScrollPart.Track),
        _ => default,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        (pressX, pressY) = (x, y);
        SetPressed(hover);
        pressedItem = BindingOf(hover) is { } binding ? ItemAt(binding) : 0;
        var (catalysts, part) = ScrollOf(hover.Part);
        if (part == ScrollPart.None) return;
        (catalysts ? CatalystScroll : ItemScroll).Press(part, y);
        Wake();
        if (part == ScrollPart.Track) Moved();
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        var held = hover;
        long item = pressedItem;
        ItemScroll.Release();
        CatalystScroll.Release();
        MouseMove(x, y);
        // a press that became a drag is over
        bool dropped = from.Part != EnchantPart.None && pressed != from;
        SetPressed(EnchantHit.None);
        pressedItem = 0;
        // the button was let go on another part than it was pressed on: that part's tooltip was held back until now
        if (from.Part != EnchantPart.None && hover == held && hover != from && hover.Part != EnchantPart.None) Hovered?.Invoke(hover, hover);
        if (dropped || from.Part == EnchantPart.None || hover != from) return;
        if (from.Part is EnchantPart.Item or EnchantPart.Catalyst && (item == 0 || UidOf(BindingOf(from)) != item)) return;
        Click(from);
    }

    /// <summary>What a left click on a part does.</summary>
    public void Click(EnchantHit on)
    {
        switch (on.Part)
        {
            case EnchantPart.Item: ChooseItem(UidOf(BindingOf(on))); break;
            case EnchantPart.Catalyst: TogglePut(UidOf(BindingOf(on))); break;
            case EnchantPart.Enchant: Press(); break;
            case EnchantPart.StackUp: StackUp(); break;
            case EnchantPart.StackDown: StackDown(); break;
        }
    }

    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }
    public void PressedOutside() { }

    public bool Wheel(double x, double y, int steps)
    {
        ListScroll scroll = In(x, y, BagsX, ItemsY - 1, BagsWidth, BagHeight) ? ItemScroll : In(x, y, BagsX, CatalystsY - 1, BagsWidth, BagHeight) ? CatalystScroll : null;
        if (scroll == null) return HitTest(x, y).Part != EnchantPart.None;
        scroll.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    public void Advance(double dt)
    {
        Step(dt);
        if (ItemScroll.Repeating) ItemScroll.Advance(dt, hover == pressed);
        if (CatalystScroll.Repeating) CatalystScroll.Advance(dt, hover == pressed);
    }
}
