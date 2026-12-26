using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>What <see cref="GameOptionController"/> drives when the options are not its movie. The pages and their rows are the
/// controller's <see cref="OptionForm"/>, which outlives the window.</summary>
public interface IOptionWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    Ms2.Avm2.AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;
    /// <summary>Escape inside the window: true when it left something of its own, a list or a search, and stays open.</summary>
    bool StepBack() => false;
}

/// <summary>The parts of the options window whose picture changed since it was last drawn.</summary>
[Flags]
public enum OptionDirty { None = 0, Back = 1, Groups = 2, Sheets = 4, Rows = 8, Place = 16, Bar = 32, Foot = 64, Menu = 128, All = 255 }

/// <summary>What the mouse can be on in it. An open list lies over the rest.</summary>
public enum OptionSpot
{
    None, Body, DragBar, Close, Group, Sheet, Row, Name, Cell, Unbind, Filter, FilterClear, Defaults, Apply, Ok, Search, SearchGo, Hits,
    BarUp, BarDown, BarThumb, BarTrack, Menu, MenuRow, MenuUp, MenuDown, MenuThumb, MenuTrack,
}

public readonly record struct OptionHit(OptionSpot Part, int Index = 0)
{
    public static readonly OptionHit None = new(OptionSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(OptionHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

public readonly record struct OptionBox(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Holds(double x, double y) => x >= X && y >= Y && x < Right && y < Bottom;
    public OptionBox Moved(double x, double y) => new(X + x, Y + y, Width, Height);
}

/// <summary>
/// The options window drawn without its movie, in the original's layout (symbol gameoption_dialog_body of the player's file): the
/// buttons over it, the side list, the page with its scroll bar, and the search between the buttons under it. What the pages hold is
/// <see cref="OptionForm"/>'s; here is where it stands and what the mouse and the keys do.
/// </summary>
public sealed partial class OptionWindow : IOptionWindow, IDrawnWindow
{
    public const double Width = 681, Height = 681, CentredWidth = 681, CentredHeight = 690.9;
    public const double DragY = 16, DragWidth = 566, DragHeight = 30;
    public const double GroupX = 12, GroupY = 63, GroupHeight = 32, GroupGap = 1;
    public const double SheetX = 14, SheetY = 103, SheetWidth = 137, SheetHeight = 31;
    /// <summary>Where a page's own coordinates begin, and the part of it that shows.</summary>
    public const double PageX = 152, PageY = 95, ViewX = 153, ViewY = 97, ViewWidth = 487, ViewHeight = 524;
    /// <summary>The page goes on until this much of it is left in view, in steps of ten.</summary>
    const int PageShown = 500, PageStep = 10;
    public const double FilterX = 6, FilterY = 10, FilterWidth = 447, FilterHeight = 26, ClearX = 459, ClearWidth = 26;
    public const double KeysX = 6, KeysY = 42, KeyHeight = 34, KeyWidth = 479, UnbindX = 452.4, UnbindWidth = 24.5;
    public const int KeysShown = 14;
    public const double SliderLead = 8, SliderTrack = 273, SliderRange = SliderTrack - 16, ThumbX = -1.2, ThumbWidth = 22, SliderHeight = 23;
    public const double MenuRowHeight = 26, MenuRim = 1, MenuBarWidth = 24, MenuArrow = 25;
    public const int HitsShown = 10;
    const double HitsWidth = 320, JumpRim = 70;

    public static readonly OptionBox CloseBox = new(641, 16, 26, 27), DefaultsBox = new(10, 630, 106, 42), ApplyBox = new(461, 630, 106, 42),
        OkBox = new(565, 630, 106, 42), SearchBox = new(126, 636, 159, 30), GoBox = new(263, 638, 20, 26), HitsBox = new(292, 636, 159, 30),
        View = new(ViewX, ViewY, ViewWidth, ViewHeight);

    public Action WindowDrag, WindowDrop, CloseAsked;
    public Func<UiHost, Ms2.Avm2.AsObject> Opening;
    public Func<int> ScrollSpeed;
    public Func<bool> ShiftDown;
    public Action Changed { get; set; }
    public Action<OptionHit, OptionHit> Hovered;

    public OptionForm Form { get; }
    /// <summary>The bar of the page, and on a key page that of its list; it counts pixels there and rows here.</summary>
    public readonly ListScroll Scroll = new() { MinThumb = 14 };

    Ms2.Avm2.AsObject IOptionWindow.Open(UiHost host) => Opening(host);
    public (double Width, double Height) CentredSize => (CentredWidth, CentredHeight);

    /// <param name="barWidth">How wide the bar of the buttons is in the player's movie.</param>
    public OptionWindow(OptionForm form, double barWidth = 660)
    {
        Form = form;
        form.KeepsScreen = false;
        BarWidth = barWidth;
        Scroll.Place(642, 97, 24, 25, 474);
        Scroll.ScrollSpeed = menuBar.ScrollSpeed = () => ScrollSpeed?.Invoke() ?? UiScrollOptions.DefaultStep;
        Scroll.Moved = ScrollMoved;
        menuBar.Moved = () => { Mark(OptionDirty.Menu); MovedUnder(); };
        form.Changed += Follow;
        form.Shown += PageShownNow;
        form.Sought += Seek;
        PageShownNow();
    }

    /// <summary>The window is gone; the form stays with its controller.</summary>
    public void Leave()
    {
        Form.Changed -= Follow;
        Form.Shown -= PageShownNow;
        Form.Sought -= Seek;
    }

    // ---- what is dirty

    OptionDirty dirty = OptionDirty.All;
    void Mark(OptionDirty what)
    {
        if (what == 0) return;
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    public void Wake() => Changed?.Invoke();
    public bool Dirty => dirty != OptionDirty.None;
    public void MarkAll() { dirty = OptionDirty.All; Changed?.Invoke(); }
    public OptionDirty TakeDirty() { var d = dirty; dirty = OptionDirty.None; return d; }

    // ---- the page

    public OptionSheet Page => Form.Current;
    public bool OnKeys => Page is { IsKeys: true };
    /// <summary>How far the page is scrolled, in its own units.</summary>
    public double Offset => OnKeys ? 0 : Scroll.First;
    static readonly OptionControl[] NoRows = Array.Empty<OptionControl>();
    public IReadOnlyList<OptionControl> Rows => Page?.Rows ?? NoRows;

    /// <summary>Something of the form is another one: the page may be longer, a list have other entries.</summary>
    void Follow()
    {
        if (Page == null) return;
        if (Page != shown) { PageShownNow(); return; }     // the old page's place is not the new one's
        Measure();
        SyncFields();
        if (menuOf is { } c && (!c.Takes || c.Items.Count != menuBar.Rows || !Rows.Contains(c)) || menuHits && Form.Hits.Count + 1 != menuBar.Rows) CloseMenu();
        Mark(OptionDirty.Groups | OptionDirty.Sheets | OptionDirty.Rows | OptionDirty.Foot | OptionDirty.Menu);
        MovedUnder();
    }

    /// <summary>Where the last row ends: the movie's height of a page can stop short of it, and its last row stayed cut.</summary>
    double LowestRow()
    {
        double end = 0;
        foreach (var c in Page.Rows) if (c.Shown && c.Kind != OptionKind.Line) end = Math.Max(end, c.Bottom);
        return end;
    }

    void Measure()
    {
        bool keys = OnKeys;
        Scroll.Unit = keys ? 1 : PageStep;
        if (keys) Scroll.SetRows(Page.KeyRows.Count, KeysShown);
        else Scroll.SetRows(Page.Height <= ViewHeight ? PageShown : (int)Math.Ceiling(Math.Max(Page.Height, LowestRow() - (ViewY + ViewHeight - PageY) + PageShown)), PageShown);
        Mark(OptionDirty.Bar);
    }

    bool placing;
    /// <summary>The page the bar stands for.</summary>
    OptionSheet shown;

    /// <summary>Another page is shown, or this window is a new one: it stands where it was seen last.</summary>
    void PageShownNow()
    {
        if (Page == null) return;
        CloseMenu();
        // what is held was pressed on the old page
        LetGo();
        rightPressed = OptionHit.None;
        focused = null;
        PadBegin();
        shown = Page;
        placing = true;
        try
        {
            Scroll.MoveTo(0);
            Measure();
            if (OnKeys) Scroll.MoveTo(Page.FirstKey);
            else if (Page.Top is { } top) Scroll.MoveTo(TopAt(Page.Place) == top ? Page.Place : (int)((top.Y - 4) / PageStep) * PageStep);
        }
        finally { placing = false; }
        TakeInputs();
        SyncFields();
        Mark(OptionDirty.All & ~OptionDirty.Back);
        MovedUnder();
    }

    OptionControl TopAt(int offset)
    {
        foreach (var c in Rows) if (c.Shown && c.Y >= offset) return c;
        return null;
    }

    void ScrollMoved()
    {
        if (Page != null && !placing)
        {
            if (OnKeys) Page.FirstKey = Scroll.First;
            else (Page.Top, Page.Place) = (Scroll.First == 0 ? null : TopAt(Scroll.First), Scroll.First);
        }
        CloseMenu();
        PlaceFields();
        Mark(OptionDirty.Place | OptionDirty.Bar | (OnKeys ? OptionDirty.Rows : 0));
        MovedUnder();
    }

    /// <summary>A match of the search: its row stands a little under the top of the view.</summary>
    void Seek(OptionControl c)
    {
        double most = Math.Max(1, Page.Height - ViewHeight);
        if (Page.Height > ViewHeight) Scroll.MoveTo((int)Math.Round(Scroll.Last * Math.Clamp((c.Y - JumpRim) / most, 0, 1) / PageStep) * PageStep);
        FocusField(null);
        SetFocused(c);
        PadBegin();
        if (c.Kind == OptionKind.Input && FieldOf(c) is { } f) f.Focus(true);
    }

    OptionControl focused, held;
    /// <summary>The row the keys work on: the one pressed or searched last.</summary>
    public OptionControl Focused => focused;
    /// <summary>The slider that is held: its bubble shows.</summary>
    public OptionControl Held => held;

    void SetFocused(OptionControl c)
    {
        if (focused == c) return;
        focused = c;
        Mark(OptionDirty.Rows);
    }

    // ---- places

    public double BarWidth { get; }
    /// <summary>How wide one button of the bar is: narrower than the movie's only when the bar has no room for all of them.</summary>
    public double GroupWidth
    {
        get
        {
            double own = BarWidth < 650 ? 98 : 90;
            int n = Form.Groups.Count;
            return n * (own + GroupGap) < BarWidth ? own : Math.Ceiling(BarWidth / n - GroupGap) - 1;
        }
    }

    /// <summary>The place a part takes the mouse at.</summary>
    public OptionBox Box(OptionHit h) => h.Part switch
    {
        OptionSpot.Close => CloseBox,
        OptionSpot.DragBar => new(0, DragY, DragWidth, DragHeight),
        OptionSpot.Defaults => DefaultsBox,
        OptionSpot.Apply => ApplyBox,
        OptionSpot.Ok => OkBox,
        OptionSpot.Search => SearchBox,
        OptionSpot.SearchGo => GoBox,
        OptionSpot.Hits => HitsBox,
        OptionSpot.Group => new(GroupX + h.Index * (GroupWidth + GroupGap), GroupY, GroupWidth, GroupHeight),
        OptionSpot.Sheet => new(SheetX, SheetY + h.Index * SheetHeight, SheetWidth, SheetHeight),
        OptionSpot.Row or OptionSpot.Name => BoxOf(Rows[h.Index]),
        OptionSpot.Filter => new(PageX + FilterX, PageY + FilterY, FilterWidth, FilterHeight),
        OptionSpot.FilterClear => new(PageX + ClearX, PageY + FilterY, ClearWidth, FilterHeight),
        OptionSpot.Cell => CellBox(h.Index % 4).Moved(PageX + KeysX, KeyRowY(h.Index / 4)),
        OptionSpot.Unbind => new(PageX + KeysX + UnbindX, KeyRowY(h.Index), UnbindWidth, 30),
        OptionSpot.MenuRow => new(menu.X + MenuRim, menu.Y + MenuRim + (h.Index - menuBar.First) * MenuRowHeight, menu.Width - 2 * MenuRim - (menuBar.Last > 0 ? MenuBarWidth : 0), MenuRowHeight),
        OptionSpot.Menu => menu,
        _ => default,
    };

    double KeyRowY(int row) => PageY + KeysY + (row - Scroll.First) * KeyHeight;
    /// <summary>The cells of an action's keys, in its row.</summary>
    public static OptionBox CellBox(int slot) => slot switch { 0 => new(152.2, 0, 81.6, 31), 1 => new(269.6, 0, 81.6, 31), _ => new(387, 0, 61.3, 31) };

    /// <summary>Where a row of the page takes the mouse in the window.</summary>
    public OptionBox BoxOf(OptionControl c)
    {
        double x = PageX + c.X, y = PageY + c.Y - Offset;
        return c.Kind switch
        {
            OptionKind.Check => new(x, y - 4, c.Width, c.Height),     // its box stands four under the row's top
            OptionKind.Slider => new(x, y, c.Width, SliderHeight),
            _ => new(x, y, c.Width, c.Height),
        };
    }

    public OptionHit HitTest(double x, double y)
    {
        if (MenuOpen && menu.Holds(x, y)) return MenuHit(x, y);
        if (x < 0 || y < 0 || x >= Width || y >= Height) return OptionHit.None;
        if (CloseBox.Holds(x, y)) return new(OptionSpot.Close);
        if (Box(new(OptionSpot.DragBar)).Holds(x, y)) return new(OptionSpot.DragBar);
        if (View.Holds(x, y)) return OnKeys ? KeyHit(x, y) : RowHit(x, y);
        if (Scroll.PartAt(x, y) is not ScrollPart.None and var part)
            return new(part switch { ScrollPart.Up => OptionSpot.BarUp, ScrollPart.Down => OptionSpot.BarDown, ScrollPart.Thumb => OptionSpot.BarThumb, _ => OptionSpot.BarTrack });
        for (int i = 0; i < Form.Groups.Count; i++) if (Box(new(OptionSpot.Group, i)).Holds(x, y)) return new(OptionSpot.Group, i);
        if (Form.CurrentGroup is { } g)
            for (int i = 0; i < g.Sheets.Count; i++) if (g.Sheets[i].Listed && Box(new(OptionSpot.Sheet, i)).Holds(x, y)) return new(OptionSpot.Sheet, i);
        if (GoBox.Holds(x, y)) return new(OptionSpot.SearchGo);
        if (SearchBox.Holds(x, y)) return new(OptionSpot.Search);
        if (HitsBox.Holds(x, y)) return new(OptionSpot.Hits);
        if (OkBox.Holds(x, y)) return new(OptionSpot.Ok);
        if (ApplyBox.Holds(x, y)) return new(OptionSpot.Apply);
        if (DefaultsBox.Holds(x, y)) return new(OptionSpot.Defaults);
        return new(OptionSpot.Body);
    }

    OptionHit RowHit(double x, double y)
    {
        var rows = Rows;
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            var c = rows[i];
            if (!c.Shown || !BoxOf(c).Holds(x, y)) continue;
            if (c.Kind is OptionKind.Check or OptionKind.Radio or OptionKind.Slider or OptionKind.Drop or OptionKind.Input or OptionKind.Button) return new(OptionSpot.Row, i);
            if (c.Owner != null) return new(OptionSpot.Name, i);
        }
        return new(OptionSpot.Body);
    }

    OptionHit KeyHit(double x, double y)
    {
        if (Box(new(OptionSpot.Filter)).Holds(x, y)) return new(OptionSpot.Filter);
        if (Box(new(OptionSpot.FilterClear)).Holds(x, y)) return new(OptionSpot.FilterClear);
        double at = y - PageY - KeysY;
        if (at < 0 || at >= KeysShown * KeyHeight) return new(OptionSpot.Body);
        int row = Scroll.First + (int)(at / KeyHeight);
        if (row >= Page.KeyRows.Count) return new(OptionSpot.Body);
        for (int s = 0; s < 3; s++) if (Box(new(OptionSpot.Cell, row * 4 + s)).Holds(x, y)) return new(OptionSpot.Cell, row * 4 + s);
        return Box(new(OptionSpot.Unbind, row)).Holds(x, y) ? new(OptionSpot.Unbind, row) : new(OptionSpot.Body);
    }

    public bool Enabled(OptionHit h) => h.Part switch
    {
        OptionSpot.Apply => Form.ApplyEnabled,
        OptionSpot.Group => h.Index < Form.Groups.Count && Form.Groups[h.Index].Enabled,
        OptionSpot.Row or OptionSpot.Name => h.Index < Rows.Count && (Rows[h.Index].Owner ?? Rows[h.Index]).Takes,
        OptionSpot.Cell => h.Index / 4 < Page.KeyRows.Count && OptionForm.Unlocked(Page.KeyRows[h.Index / 4], h.Index % 4),
        OptionSpot.Unbind => h.Index < Page.KeyRows.Count && Page.KeyRows[h.Index].IsClearable(),
        OptionSpot.BarUp => Scroll.First > 0,
        OptionSpot.BarDown => Scroll.First < Scroll.Last,
        OptionSpot.MenuUp => menuBar.First > 0,
        OptionSpot.MenuDown => menuBar.First < menuBar.Last,
        _ => true,
    };

    // ---- a slider

    /// <summary>Where a slider's thumb begins in it.</summary>
    public static double ThumbAt(OptionControl c) => ThumbX + SliderRange * Share(c);
    public static double Share(OptionControl c) => c.Max <= c.Min ? 0 : (c.Value - c.Min) / (double)(c.Max - c.Min);

    double grab;

    void SlideTo(double x)
    {
        double at = x - PageX - held.X - grab - SliderLead;
        Form.Slide(held, held.Min + Math.Clamp(at / SliderRange, 0, 1) * (held.Max - held.Min));
    }

    // ---- the open list

    readonly ListScroll menuBar = new() { MinThumb = 14 };
    OptionControl menuOf;
    bool menuHits;
    OptionBox menu;
    public bool MenuOpen => menuOf != null || menuHits;
    /// <summary>The row whose entries are open, null for the matches of the search.</summary>
    public OptionControl MenuOwner => menuOf;
    public OptionBox MenuBox => menu;
    public ListScroll MenuBar => menuBar;
    /// <summary>An entry's text; the matches have their number over them.</summary>
    public string MenuText(int row) => menuOf != null ? Form.Read(menuOf.Items[row]) : row == 0 ? Form.HitsTitle : Form.HitLine(Form.Hits[row - 1]);
    public int MenuIndex => menuOf?.Index ?? 0;

    void OpenMenu(OptionControl c)
    {
        CloseMenu();
        int count = c?.Items.Count ?? Form.Hits.Count + 1, shown = Math.Min(count, c?.MenuRows ?? HitsShown);
        if (count == 0) return;
        double height = shown * MenuRowHeight + 2 * MenuRim;
        var at = c == null ? HitsBox : BoxOf(c);
        // the matches and a row of ours in the lower half open upwards, a row of the client's only where there is no room under it
        bool up = c == null || (c.Own ? at.Y - PageY > 300 : at.Bottom + 1 + height > Height);
        double y = up ? at.Y - 1 - height : at.Bottom + 1;
        menu = new(at.X, Math.Max(0, y), c == null ? Math.Max(at.Width, HitsWidth) : at.Width, height);
        (menuOf, menuHits) = (c, c == null);
        menuBar.Place(menu.Right - MenuRim - MenuBarWidth, menu.Y + MenuRim, MenuBarWidth, MenuArrow, shown * MenuRowHeight - 2 * MenuArrow);
        menuBar.SetRows(count, shown);
        menuBar.MoveTo(MenuIndex - shown / 2);
        Mark(OptionDirty.Menu | OptionDirty.Rows | OptionDirty.Foot);
    }

    public bool CloseMenu()
    {
        if (!MenuOpen) return false;
        (menuOf, menuHits) = (null, false);
        menuBar.Release();
        Mark(OptionDirty.Menu | OptionDirty.Rows | OptionDirty.Foot);
        MovedUnder();
        return true;
    }

    OptionHit MenuHit(double x, double y)
    {
        if (menuBar.Last > 0 && menuBar.PartAt(x, y) is not ScrollPart.None and var part)
            return new(part switch { ScrollPart.Up => OptionSpot.MenuUp, ScrollPart.Down => OptionSpot.MenuDown, ScrollPart.Thumb => OptionSpot.MenuThumb, _ => OptionSpot.MenuTrack });
        int row = menuBar.First + (int)Math.Floor((y - menu.Y - MenuRim) / MenuRowHeight);
        return row >= menuBar.First && row < Math.Min(menuBar.Rows, menuBar.First + menuBar.ShownRows) ? new(OptionSpot.MenuRow, row) : new(OptionSpot.Menu);
    }

    void Pick(int row)
    {
        var c = menuOf;
        CloseMenu();
        if (c != null) Form.Choose(c, row);
        else if (row > 0 && row <= Form.Hits.Count) Form.GoTo(Form.Hits[row - 1]);
    }

    public bool StepBack() => CloseMenu();

    // ---- the mouse

    OptionHit hover = OptionHit.None, pressed = OptionHit.None, rightPressed = OptionHit.None;
    OptionControl openedBefore;
    bool hitsBefore, barTaken;
    double mouseX, mouseY;
    NativeTextField pressedField;
    public OptionHit Hover => hover;
    public OptionHit Pressed => pressed;
    public bool Pressing => pressed.Part != OptionSpot.None;
    public bool Counting => Scroll.Repeating || menuBar.Repeating || Form.Cell != null;

    static OptionDirty PartDirty(OptionHit h) => h.Part switch
    {
        OptionSpot.Group => OptionDirty.Groups,
        OptionSpot.Sheet => OptionDirty.Sheets,
        OptionSpot.Row or OptionSpot.Cell or OptionSpot.Unbind or OptionSpot.Filter or OptionSpot.FilterClear => OptionDirty.Rows,
        OptionSpot.Close or OptionSpot.Defaults or OptionSpot.Apply or OptionSpot.Ok or OptionSpot.Search or OptionSpot.SearchGo or OptionSpot.Hits => OptionDirty.Foot,
        >= OptionSpot.BarUp and <= OptionSpot.BarTrack => OptionDirty.Bar,
        >= OptionSpot.Menu => OptionDirty.Menu,
        _ => OptionDirty.None,
    };

    void MovedUnder() { if (hover.Part != OptionSpot.None && held == null) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(OptionHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(PartDirty(from) | PartDirty(to));
        Hovered?.Invoke(from, to);
    }

    void SetPressed(OptionHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (pressedField is { Dragging: true } f) { f.Drag(x - FieldLeft(f)); return; }
        if (held != null) { SlideTo(x); return; }
        if (Scroll.Dragging) { Scroll.Drag(y); return; }
        if (menuBar.Dragging) { menuBar.Drag(y); return; }
        SetHover(HitTest(x, y));
    }

    void LetGo()
    {
        SetPressed(OptionHit.None);
        Scroll.Release();
        menuBar.Release();
        pressedField?.Release();
        pressedField = null;
        if (held != null) { held = null; Mark(OptionDirty.Rows); }
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    public void MouseGone() { SetHover(OptionHit.None); LetGo(); }

    public void PressedOutside()
    {
        CloseMenu();
        Form.LeaveCell();
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (OptionSpot.None, "no part"), (OptionSpot.Body, "the window's picture"), (OptionSpot.DragBar, "the title bar"), (OptionSpot.Name, "a row's text"),
        (OptionSpot.Filter, "a text field"), (OptionSpot.Search, "a text field"), (OptionSpot.BarTrack, "a scroll bar's track"),
        (OptionSpot.Menu, "a list's rim"), (OptionSpot.MenuTrack, "a scroll bar's track"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) =>
        HitTest(x, y) is var h && Enabled(h) && !(h.Part == OptionSpot.Row && Rows[h.Index].Kind == OptionKind.Input) ? PartSounds[(int)h.Part] : null;

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        var h = hover;
        if (FinishComposing(FieldAt(h)))
        {
            // the filter knows more now: the row of the key list that was aimed at may be another key's
            if (h.Part is OptionSpot.Cell or OptionSpot.Unbind) { FocusField(null); return; }
            MouseMove(x, y);
            h = hover;
        }
        (openedBefore, hitsBefore) = (menuOf, menuHits);
        if (h.Part < OptionSpot.Menu) CloseMenu();
        if (h.Part != OptionSpot.Cell) Form.LeaveCell();
        SetPressed(h);
        if (FieldAt(h) is { } field)
        {
            pressedField = field;
            SetFocused(h.Part == OptionSpot.Row ? Rows[h.Index] : null);
            field.Press(x - FieldLeft(field), ShiftDown?.Invoke() == true, unchecked((uint)Environment.TickCount));
            return;
        }
        FocusField(null);
        if (!Enabled(h)) return;
        switch (h.Part)
        {
            case OptionSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case OptionSpot.BarUp: Scroll.Press(ScrollPart.Up, y); break;
            case OptionSpot.BarDown: Scroll.Press(ScrollPart.Down, y); break;
            case OptionSpot.BarThumb: Scroll.Press(ScrollPart.Thumb, y); break;
            case OptionSpot.BarTrack: Scroll.Press(ScrollPart.Track, y); break;
            case OptionSpot.MenuUp: menuBar.Press(ScrollPart.Up, y); break;
            case OptionSpot.MenuDown: menuBar.Press(ScrollPart.Down, y); break;
            case OptionSpot.MenuThumb: menuBar.Press(ScrollPart.Thumb, y); break;
            case OptionSpot.MenuTrack: menuBar.Press(ScrollPart.Track, y); break;
            // the mouse's own buttons can be keys: a cell waits from the press on
            case OptionSpot.Cell: Form.EditKey(Page.KeyRows[h.Index / 4], h.Index % 4); break;
            case OptionSpot.Row:
                var c = Rows[h.Index];
                SetFocused(c);
                if (c.Kind != OptionKind.Slider) break;
                double thumb = PageX + c.X + ThumbAt(c);
                (held, grab) = (c, x >= thumb && x < thumb + ThumbWidth ? x - PageX - c.X - SliderLead - SliderRange * Share(c) : 0);
                if (grab == 0) SlideTo(x);
                Mark(OptionDirty.Rows);
                break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part == OptionSpot.None || hover != from || !Enabled(from)) return;
        Click(from);
    }

    void Click(OptionHit on)
    {
        switch (on.Part)
        {
            case OptionSpot.Close: CloseAsked?.Invoke(); break;
            case OptionSpot.Ok: CloseAsked?.Invoke(); break;
            case OptionSpot.Defaults: Form.Defaults(); break;
            case OptionSpot.Apply: Form.Apply(); break;
            case OptionSpot.Group: Form.Open(Form.Groups[on.Index]); break;
            case OptionSpot.Sheet: Form.Open(Form.CurrentGroup.Sheets[on.Index]); break;
            case OptionSpot.SearchGo: Form.GoToFirst(); break;
            case OptionSpot.Hits: if (!hitsBefore) OpenMenu(null); break;
            case OptionSpot.MenuRow: Pick(on.Index); break;
            case OptionSpot.FilterClear: Form.FilterKeys(""); break;
            case OptionSpot.Unbind: Form.ClearKeys(Page.KeyRows[on.Index]); break;
            case OptionSpot.Row:
                var c = Rows[on.Index];
                if (c.Kind == OptionKind.Drop) { if (openedBefore != c) OpenMenu(c); }
                else Form.Press(c);
                break;
        }
    }

    public void RightDown(double x, double y)
    {
        rightPressed = OptionHit.None;
        if (Pressing) return;
        MouseMove(x, y);
        rightPressed = hover;
    }

    /// <summary>The right button takes a row back to its default, and a key off its cell, where it went down on it too.</summary>
    public void RightUp(double x, double y)
    {
        var from = rightPressed;
        rightPressed = OptionHit.None;
        if (Pressing || x < 0) return;
        var h = HitTest(x, y);
        if (h != from || !Enabled(h)) return;
        if (h.Part is OptionSpot.Row) Form.Reset(Rows[h.Index]);
        else if (h.Part == OptionSpot.Cell) Form.ClearKey(Page.KeyRows[h.Index / 4], h.Index % 4);
    }

    /// <summary>The wheel goes over the page here, not over a list of rows (<see cref="UiScrollPolicy.PagesWhere"/>).</summary>
    public bool OverPage => !OnKeys && !(MenuOpen && menu.Holds(mouseX, mouseY)) && (View.Holds(mouseX, mouseY) || Scroll.PartAt(mouseX, mouseY) != ScrollPart.None);

    /// <summary>How far one step of the wheel moves what lies at a place, 0 where nothing is to scroll.</summary>
    public double WheelRow(double x, double y)
    {
        if (MenuOpen && menu.Holds(x, y)) return menuBar.Last > 0 ? MenuRowHeight : 0;
        return Scroll.Last > 0 && (View.Holds(x, y) || Scroll.PartAt(x, y) != ScrollPart.None) ? OnKeys ? KeyHeight : PageStep : 0;
    }

    public bool Wheel(double x, double y, int steps)
    {
        if (Pressing) return true;
        if (MenuOpen && menu.Holds(x, y)) menuBar.Wheel(steps);
        else if (WheelRow(x, y) > 0) Scroll.Wheel(steps);
        else return false;
        MouseMove(x, y);
        return true;
    }

    public void Advance(double dt)
    {
        if (Scroll.Repeating) Scroll.Advance(dt, hover == pressed);
        if (menuBar.Repeating) menuBar.Advance(dt, hover == pressed);
        if (Form.Cell != null) Form.Settle();
    }

    // ---- the keys

    const int EnterKey = 13, EndKey = 35, HomeKey = 36, LeftKey = 37, RightKey = 39, DeleteKey = 46;

    /// <summary>A key goes down or up: Enter in the search leads to its first match. The slider pressed last follows the arrows, at their release
    /// Home and End, and Delete takes it back to its default. A tick has no keys, as in the movie: the same keys are the game's. Not while
    /// a cell waits for its key.</summary>
    public void Key(int code, bool down)
    {
        if (Form.Cell != null) return;
        if (search is { Focused: true }) { if (down && code == EnterKey) Form.GoToFirst(); return; }
        if (focused is not { Takes: true, Kind: OptionKind.Slider } c || !Rows.Contains(c)) return;
        switch (code)
        {
            case DeleteKey when down: Form.Reset(c); break;
            case LeftKey or RightKey when down: Form.Slide(c, c.Value + (code == LeftKey ? -c.Step : c.Step)); break;
            case HomeKey or EndKey when !down: Form.Slide(c, code == HomeKey ? c.Min : c.Max); break;
        }
    }

    // ---- the texts that are typed

    NativeTextField search, filter;
    readonly List<NativeTextField> inputs = new();
    readonly List<OptionControl> inputRows = new();
    Func<int, NativeTextField> newInput;
    public NativeTextField SearchField => search;
    public NativeTextField FilterField => filter;
    /// <summary>The number fields of the page, with the rows they are.</summary>
    public IReadOnlyList<OptionControl> InputRows => inputRows;
    public NativeTextField InputField(int i) => inputs[i];

    public const string DefaultsText = "$s_gameoption_button_init", UnbindText = OptionForm.OwnKey + "unbind";
    public const string SearchHint = "$s_common_input_search_default", FilterHint = OptionForm.OwnKey + "filter_keys";
    /// <summary>From a box's edge to its text.</summary>
    public const double TextRim = 7;

    /// <param name="newInput">Makes one more field for a number.</param>
    public void TakeFields(NativeTextField search, NativeTextField filter, Func<int, NativeTextField> newInput)
    {
        (this.search, this.filter, this.newInput) = (search, filter, newInput);
        search.SetText(Form.Query);
        search.Changed += () => Form.Search(search.Text);
        filter.Changed += () => Form.FilterKeys(filter.Text);
        filter.FocusChanged += on => { if (on) Form.FilterFocused(); Mark(OptionDirty.Rows); };
        search.FocusChanged += _ => Mark(OptionDirty.Foot);
        TakeInputs();
        SyncFields();
        PlaceFields();
    }

    void TakeInputs()
    {
        FocusField(null);
        inputRows.Clear();
        if (newInput == null) return;
        foreach (var c in Rows)
        {
            if (c.Kind != OptionKind.Input) continue;
            int i = inputRows.Count;
            inputRows.Add(c);
            if (i == inputs.Count)
            {
                var f = newInput(i);
                inputs.Add(f);
                f.Changed += () => { if (i < inputRows.Count) Form.Type(inputRows[i], f.Text); };
                f.FocusChanged += _ => Mark(OptionDirty.Rows);
            }
            inputs[i].Field.maxChars = c.MaxChars;
        }
        PlaceFields();
    }

    void SyncFields()
    {
        if (filter != null && OnKeys && filter.Text != Page.KeyFilter) filter.SetText(Page.KeyFilter);
        for (int i = 0; i < inputRows.Count; i++)
        {
            if (inputs[i].Text != inputRows[i].Text) inputs[i].SetText(inputRows[i].Text);
            if (inputs[i].Focused && !inputRows[i].Takes) inputs[i].Focus(false);
        }
    }

    /// <summary>A box's typed text in the window: between its rims, before a button in it.</summary>
    public static OptionBox TextOf(OptionBox b, double end) => new(b.X + TextRim, b.Y, end - b.X - 2 * TextRim, b.Height);
    public static readonly OptionBox SearchText = TextOf(SearchBox, GoBox.X + TextRim - 2);

    void PlaceFields()
    {
        if (search == null) return;
        static void Put(NativeTextField f, OptionBox b) => f.Place(b.X, b.Y, b.Width, b.Height);
        Put(search, SearchText);
        var box = Box(new(OptionSpot.Filter));
        Put(filter, TextOf(box, box.Right));
        for (int i = 0; i < inputRows.Count; i++) { box = BoxOf(inputRows[i]); Put(inputs[i], TextOf(box, box.Right)); }
    }

    static double FieldLeft(NativeTextField f) => f.Field.x;

    NativeTextField FieldOf(OptionControl c) => inputRows.IndexOf(c) is >= 0 and var i ? inputs[i] : null;

    NativeTextField FieldAt(OptionHit h) => h.Part switch
    {
        OptionSpot.Search => search,
        OptionSpot.Filter => filter,
        OptionSpot.Row when Rows[h.Index] is { Kind: OptionKind.Input, Takes: true } c => FieldOf(c),
        _ => null,
    };

    /// <summary>Puts what an input method is composing in a field into its text.</summary>
    public Action<NativeTextField> FinishTyping;

    /// <summary>The syllable being composed belongs to what is looked for: a press beside the field ends it. True when there was one.</summary>
    bool FinishComposing(NativeTextField to)
    {
        // what a field draws can still show the last composition, but only the one with the keys has one
        var from = search is { Composing: true, Focused: true } ? search : filter is { Composing: true, Focused: true } ? filter : null;
        if (from == null || from == to) return false;
        FinishTyping?.Invoke(from);
        return true;
    }

    void FocusField(NativeTextField to)
    {
        if (to != null) { to.Focus(true); return; }
        search?.Focus(false);
        filter?.Focus(false);
        foreach (var f in inputs) f.Focus(false);
    }

    // ---- hover texts

    /// <summary>What a part says when the mouse rests on it, null for nothing.</summary>
    public string TipOf(OptionHit h) => h.Part switch
    {
        OptionSpot.Group => Form.Groups[h.Index].Tip,
        OptionSpot.Sheet => Form.CurrentGroup.Sheets[h.Index].Tip,
        OptionSpot.Row or OptionSpot.Name => Rows[h.Index].Tip,
        OptionSpot.SearchGo => OptionForm.OwnKey + "first_match",
        OptionSpot.FilterClear => OptionForm.OwnKey + "filter_clear",
        OptionSpot.Unbind => UnbindText,
        _ => null,
    };
}
