namespace Ms2.Ui.Hud;

/// <summary>What the mouse can be on in the black market. An open list lies over the rest.</summary>
public enum MarketSpot
{
    None, Close, Help, TabSearch, TabSell, Items, Mesos, Details, Reset, Search, Register, MesoSearch, SortLevel, SortPrice, PageBack, PageOn, MeratInfo,
    Body, DragBar, Panel, Row, Slot, Button, SaleSlot, Field, Box, Choice, ListUp, ListDown, ListThumb, ListTrack,
}

/// <summary>A part and which one of its kind (the row, the field, the list).</summary>
public readonly record struct MarketHit(MarketSpot Part, int Index = 0)
{
    public static readonly MarketHit None = new(MarketSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(MarketHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>
/// The black market drawn without its movie, in the original's layout: where its parts are, and what the mouse does to them
/// (<see cref="BlackMarketWindowState"/> holds what they show). It has no engine reference: the canvas reads it,
/// <see cref="BlackMarketWindowHost"/> feeds it. The numbers are the window's places in the player's file.
/// </summary>
public sealed partial class BlackMarketWindow : BlackMarketWindowState, IDrawnWindow
{
    public const double Width = 1009, Height = 748, BarHeight = 55;
    /// <summary>The left side, and the list beside it.</summary>
    public const double SideX = 13, SideWidth = 283, ListX = 298, ListY = 142, RowWidth = 693, RowHeight = 76, RowStep = 78;
    public const double SlotAt = 8, SlotSize = 60, ButtonX = 578, ButtonY = 18, ButtonWidth = 106, ButtonHeight = 42;
    public const double SaleX = 17, SaleY = 142, SaleWidth = 275, SaleHeight = 440, SaleSlotX = 125, SaleSlotY = 155;
    public const double BoxHeight = 30, ChoiceHeight = 26, ListBar = 24, ListArrow = 25;
    /// <summary>From a box's edge to its field, and the field's own rim around its text.</summary>
    public const double FieldX = 5, FieldY = 4, TextInset = 2;
    /// <summary>What the coin at the end of a money box takes.</summary>
    public const double CoinWidth = 20;
    /// <summary>The choices a list shows at once.</summary>
    const int NamesShown = 5, KindsShown = 22, LowShown = 15, OptionsShown = 12;
    const double OptionListWidth = 278;

    public Action WindowDrag, WindowDrop;
    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<MarketHit, MarketHit> Hovered;
    /// <summary>A press on a field: it, and the place from the left edge of its text.</summary>
    public Action<MarketField, double> FieldPressed, FieldDragged;
    public Action FieldLetGo;
    /// <summary>Shift+click on a listing (or, with the row -1, on the item to be sold), and a right click.</summary>
    public Action<int> Linked, Previewed;
    /// <summary>How far the window reaches down on the stage; a list opens upwards when it has no room under its box.</summary>
    public Func<double> RoomBelow = static () => double.PositiveInfinity;
    public Action Changed { get; set; }

    // the file's window is a little higher than its panel
    public override (double Width, double Height) CentredSize => (Width, 760);

    public readonly ListScroll Scroll = new();

    public BlackMarketWindow()
    {
        Scroll.ScrollSpeed = () => ScrollSpeed?.Invoke() ?? Ms2.Formats.Options.UiScrollOptions.DefaultStep;
        Scroll.Moved = () => Mark(MarketDirty.List);
    }

    // ---- what is dirty

    MarketDirty dirty = MarketDirty.All;
    protected override void Mark(MarketDirty what)
    {
        if (what == 0) return;
        if ((what & MarketDirty.List) != 0) ShowMarked();
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
        if ((what & ~(MarketDirty.List | MarketDirty.Motion | MarketDirty.Lights)) != 0) KeepPress();
    }
    void INativeWindow.Wake() => Changed?.Invoke();
    public bool Dirty => dirty != MarketDirty.None;
    public void MarkAll() { dirty = MarketDirty.All; Changed?.Invoke(); }
    public MarketDirty TakeDirty() { var d = dirty; dirty = MarketDirty.None; return d; }

    protected override void RowsChanged()
    {
        KeepPress();
        var over = hover;
        MovedUnder();
        // another item can lie under the mouse now
        if (hover == over && hover.Part is MarketSpot.Slot or MarketSpot.SaleSlot) Hovered?.Invoke(over, over);
    }

    protected override void PageChanged() { KeepPress(); MovedUnder(); }

    protected override void ListChanged()
    {
        KeepPress();
        PlaceList();
        MovedUnder();
    }

    // ---- the open list

    (double X, double Y, double Width) listAt;
    public (double X, double Y, double Width) ListPlace => listAt;
    /// <summary>The choices that show, and which is the first.</summary>
    public int ChoicesShown { get; private set; }
    public int FirstChoice => Scroll.Last > 0 ? Scroll.First : 0;
    public bool ListScrolls => ChoicesShown < RowsOf(OpenList);
    /// <summary>The lists of mesos have their bar also when there is nothing to scroll.</summary>
    public bool ListHasBar => ListScrolls || OpenList >= MarketList.MesoFrom;
    public double ChoiceWidth => listAt.Width - (ListHasBar ? ListBar : 0);

    void PlaceList()
    {
        if (OpenList == MarketList.None) { ChoicesShown = 0; Scroll.SetRows(0, 1); return; }
        int rows = RowsOf(OpenList), most = OpenList switch
        {
            MarketList.Names => NamesShown, MarketList.Kind => KindsShown, MarketList.LowKind => LowShown,
            >= MarketList.Option0 and <= MarketList.Option2 => OptionsShown, _ => int.MaxValue,
        };
        var box = OpenList == MarketList.Names ? BoxOf(MarketField.Name) : BoxOf(OpenList);
        // on a stage with less room the list shows fewer choices, never ones that cannot be reached
        double below = RoomBelow() - (box.Y + BoxHeight + 3), above = box.Y - 3;
        int fits = Math.Max(3, (int)(Math.Max(below, above) / ChoiceHeight));
        ChoicesShown = Math.Min(rows, Math.Min(most, fits));
        double height = ChoicesShown * ChoiceHeight, width = OpenList is >= MarketList.Option0 and <= MarketList.Option2 ? OptionListWidth : box.Width;
        // the rows lie inside a rim of one, and that a little off the box
        listAt = (box.X + 1, height <= below || below >= above ? box.Y + BoxHeight + 2 : box.Y - height - 2, width - 2);
        Scroll.Place(listAt.X + listAt.Width - ListBar, listAt.Y, ListBar, ListArrow, height - 2 * ListArrow);
        Scroll.SetRows(rows, ChoicesShown);
        Scroll.MoveTo(Math.Max(0, PickedIn(OpenList) - ChoicesShown / 2));
    }

    void ShowMarked()
    {
        if (Marked < 0 || OpenList == MarketList.None) return;
        if (Marked < Scroll.First) Scroll.MoveTo(Marked);
        else if (Marked >= Scroll.First + ChoicesShown) Scroll.MoveTo(Marked - ChoicesShown + 1);
    }

    // ---- places

    /// <summary>The sign stands before the merats that are told, however long they are. The canvas sets it.</summary>
    public double MeratInfoX = 847;

    /// <summary>A button's place in the window.</summary>
    public (double X, double Y, double Width, double Height) Box(MarketSpot button) => button switch
    {
        MarketSpot.Close => (969, 16, 26, 27),
        MarketSpot.Help when HelpShown => (872, 14, 90, 31),
        MarketSpot.TabSearch => (12, 63, 97, 33),
        MarketSpot.TabSell => (110, 63, 97, 33),
        MarketSpot.Items => (29, 107, 116, 27),
        MarketSpot.Mesos when Setup.Mesos => (155, 107, 116, 27),
        MarketSpot.Details when Page == 0 => (13, 368, 283, 32),
        MarketSpot.Reset when Page == 0 && Details => (240, 373, 22, 23),
        MarketSpot.Search when Page == 0 => (48, Details ? 593 : 408, 186, 42),
        MarketSpot.Register when Page == 1 => (62, 590, 186, 42),
        MarketSpot.Register when Page == 3 => (62, 620, 186, 42),
        MarketSpot.MesoSearch when Page == 2 => (62, 279, 186, 42),
        MarketSpot.MesoSearch when Page == 4 => (62, 685, 186, 42),
        MarketSpot.SortLevel when Page == 0 => (593, 108, 106, 26),
        MarketSpot.SortPrice when Page == 0 => (700, 108, 293, 26),
        MarketSpot.PageBack => (592, 692, 36, 36),
        MarketSpot.PageOn => (660, 692, 36, 36),
        MarketSpot.MeratInfo when Page == 2 => (MeratInfoX, 699, 22, 22),
        _ => default,
    };

    /// <summary>The box of a line of text entry.</summary>
    public static (double X, double Y, double Width) BoxOf(MarketField f) => f switch
    {
        MarketField.Name => (85, 148, 204),
        MarketField.MinLevel => (85, 288, 80), MarketField.MaxLevel => (209, 288, 80),
        MarketField.Least0 => (235, 411, 54), MarketField.Least1 => (235, 445, 54), MarketField.Least2 => (235, 479, 54),
        MarketField.EnchantMin => (159, 513, 54), MarketField.EnchantMax => (235, 513, 54),
        MarketField.SocketMin => (159, 547, 54), MarketField.SocketMax => (235, 547, 54),
        MarketField.Price => (28, 312.5, 253), MarketField.Amount => (28, 440, 253),
        MarketField.MesoPrice => (28, 320, 253),
        _ => default,
    };
    /// <summary>An amount of money has its coin at the end of its box.</summary>
    public static bool HasCoin(MarketField f) => f is MarketField.Price or MarketField.MesoPrice;
    public static double FieldWidth(MarketField f) => BoxOf(f).Width - 2 * FieldX - (HasCoin(f) ? CoinWidth : 0);

    /// <summary>The box a list of choices opens from.</summary>
    public static (double X, double Y, double Width) BoxOf(MarketList list) => list switch
    {
        MarketList.Kind => (85, 183, 204), MarketList.LowKind => (85, 218, 204), MarketList.Job => (85, 253, 204), MarketList.Rank => (85, 323, 204),
        MarketList.Option0 => (19, 411, 212), MarketList.Option1 => (19, 445, 212), MarketList.Option2 => (19, 479, 212),
        MarketList.MesoFrom => (30, 172, 110.5), MarketList.MesoTo => (169, 172, 110.5), MarketList.MesoSale => (28, 178, 253),
        _ => default,
    };

    /// <summary>The list has a box on the page that shows.</summary>
    public bool Shown(MarketList list) => list switch
    {
        >= MarketList.Kind and <= MarketList.Rank => Page == 0,
        >= MarketList.Option0 and <= MarketList.Option2 => Page == 0 && Details,
        MarketList.MesoFrom or MarketList.MesoTo => Page == 2,
        MarketList.MesoSale => Page == 3,
        _ => false,
    };

    static bool In(double x, double y, double left, double top, double width, double height) => x >= left && y >= top && x < left + width && y < top + height;
    static bool In(double x, double y, (double X, double Y, double Width, double Height) box) => In(x, y, box.X, box.Y, box.Width, box.Height);

    /// <summary>A list can reach over the window's lower edge.</summary>
    bool OnList(double x, double y) => OpenList != MarketList.None && In(x, y, listAt.X, listAt.Y, listAt.Width, ChoicesShown * ChoiceHeight);

    public MarketHit HitTest(double x, double y)
    {
        if (OnList(x, y))
        {
            if (ListHasBar && Scroll.PartAt(x, y) is not ScrollPart.None and var part)
                return new(part switch { ScrollPart.Up => MarketSpot.ListUp, ScrollPart.Down => MarketSpot.ListDown, ScrollPart.Thumb => MarketSpot.ListThumb, _ => MarketSpot.ListTrack });
            return new(MarketSpot.Choice, FirstChoice + (int)((y - listAt.Y) / ChoiceHeight));
        }
        if (!In(x, y, 0, 0, Width, Height)) return MarketHit.None;
        // the button to reset lies on the one that opens the further conditions
        if (In(x, y, Box(MarketSpot.Reset))) return new(MarketSpot.Reset);
        for (var b = MarketSpot.Close; b <= MarketSpot.MeratInfo; b++) if (In(x, y, Box(b))) return new(b);
        if (y < BarHeight) return new(MarketSpot.DragBar);
        if (x >= ListX)
        {
            double down = y - ListY;
            int row = (int)Math.Floor(down / RowStep);
            if (row < 0 || row >= RowCount || down - row * RowStep >= RowHeight || x >= ListX + RowWidth) return new(MarketSpot.Body);
            (x, y) = (x - ListX, down - row * RowStep);
            if (!Mesos && In(x, y, SlotAt, SlotAt, SlotSize, SlotSize)) return new(MarketSpot.Slot, row);
            return new(In(x, y, ButtonX, ButtonY, ButtonWidth, ButtonHeight) ? MarketSpot.Button : MarketSpot.Row, row);
        }
        for (var f = MarketField.Name; f < MarketField.None; f++)
            if (Shown(f) && BoxOf(f) is var b && In(x, y, b.X, b.Y, b.Width, BoxHeight)) return new(MarketSpot.Field, (int)f);
        for (var l = MarketList.Kind; l <= MarketList.MesoSale; l++)
            if (Shown(l) && BoxOf(l) is var b && In(x, y, b.X, b.Y, b.Width, BoxHeight)) return new(MarketSpot.Box, (int)l);
        if (Page == 1)
        {
            if (In(x, y, SaleSlotX, SaleSlotY, SlotSize, SlotSize)) return new(MarketSpot.SaleSlot);
            if (In(x, y, SaleX, SaleY, SaleWidth, SaleHeight)) return new(MarketSpot.Panel);
        }
        return new(MarketSpot.Body);
    }

    public static (double X, double Y) SlotPlace(MarketHit h) => h.Part == MarketSpot.SaleSlot ? (SaleSlotX, SaleSlotY) : (ListX + SlotAt, ListY + h.Index * RowStep + SlotAt);

    /// <summary>An item lies in the slot.</summary>
    public bool HasItem(MarketHit h) => h.Part == MarketSpot.SaleSlot ? Sale != null : h.Part == MarketSpot.Slot && GoodsAt(h.Index) != null;

    // ---- the mouse

    MarketHit hover = MarketHit.None, pressed = MarketHit.None;
    double mouseX, mouseY;
    bool barTaken;
    MarketField dragged = MarketField.None;
    public MarketHit Hover => hover;
    public MarketHit Pressed => pressed;
    public bool Pressing => pressed.Part != MarketSpot.None;
    public bool Counting => Scroll.Repeating;

    static MarketDirty PartDirty(MarketHit h) => h.Part switch
    {
        >= MarketSpot.Close and <= MarketSpot.MeratInfo or MarketSpot.Button or MarketSpot.Field or MarketSpot.Box => MarketDirty.Lights,
        MarketSpot.Slot or MarketSpot.SaleSlot => MarketDirty.Motion,
        >= MarketSpot.Choice and <= MarketSpot.ListTrack => MarketDirty.List,
        _ => MarketDirty.None,
    };

    void MovedUnder() { if (hover.Part != MarketSpot.None) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(MarketHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(PartDirty(from) | PartDirty(to));
        Hovered?.Invoke(from, to);
    }

    void SetPressed(MarketHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    double FieldPlace(MarketField f, double x) => x - BoxOf(f).X - FieldX - TextInset;

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (Scroll.Dragging) { Scroll.Drag(y); return; }
        if (dragged != MarketField.None) { FieldDragged?.Invoke(dragged, FieldPlace(dragged, x)); return; }
        SetHover(HitTest(x, y));
    }

    // what the pressed part stood for when the button went down
    (long Id, int Meaning) pressedAs;

    (long Id, int Meaning) MeaningOf(MarketHit h) => h.Part switch
    {
        MarketSpot.Row or MarketSpot.Slot => (IdAt(h.Index), Page),
        MarketSpot.Button => (IdAt(h.Index), RowEnabled(h.Index) ? 1 + (GoodsAt(h.Index)?.State ?? 0) : -1),
        MarketSpot.SaleSlot or MarketSpot.Register => (Sale?.Uid ?? 0, Page),
        MarketSpot.Choice => ((long)OpenList, Page),
        MarketSpot.Field or MarketSpot.Search or MarketSpot.MesoSearch or MarketSpot.Reset => (0, Page),
        _ => default,
    };

    /// <summary>A press is for what it began on: when an answer puts another listing or button in its place, it ends.</summary>
    void KeepPress() { if (Pressing && MeaningOf(pressed) != pressedAs) LetGo(); }

    void LetGo()
    {
        SetPressed(MarketHit.None);
        Scroll.Release();
        if (dragged != MarketField.None) { dragged = MarketField.None; FieldLetGo?.Invoke(); }
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone() { SetHover(MarketHit.None); LetGo(); right = MarketHit.None; }
    public void PressedOutside() { CloseList(); LeaveField(); }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (MarketSpot.None, "no part"), (MarketSpot.Body, "the window's picture"), (MarketSpot.Panel, "the counter's picture"), (MarketSpot.DragBar, "the title bar"),
        (MarketSpot.Row, "a listing's picture"), (MarketSpot.Slot, "an item's slot"), (MarketSpot.SaleSlot, "an item's slot"), (MarketSpot.Field, "a text field"),
        (MarketSpot.MeratInfo, "a sign that only explains"), (MarketSpot.ListTrack, "a scroll bar's track"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    /// <summary>The part takes a press.</summary>
    public bool Enabled(MarketHit h) => h.Part switch
    {
        MarketSpot.Search or MarketSpot.SortLevel or MarketSpot.SortPrice => SearchEnabled,
        MarketSpot.Reset => OptionsOffered,
        MarketSpot.Register => Page == 3 ? !Waiting : RegisterEnabled,
        MarketSpot.MesoSearch => !Waiting,
        MarketSpot.PageBack => CanGoBack,
        MarketSpot.PageOn => CanGoOn,
        MarketSpot.Button => RowEnabled(h.Index),
        MarketSpot.Field => Editable((MarketField)h.Index),
        MarketSpot.Box => ListEnabled((MarketList)h.Index),
        MarketSpot.Choice => RowTakes(OpenList, h.Index),
        MarketSpot.ListUp => Scroll.First > 0,
        MarketSpot.ListDown => Scroll.First < Scroll.Last,
        _ => true,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        var h = hover;
        // a press beside an open list closes it; its own box does that when the button comes up
        bool ofList = h.Part is >= MarketSpot.Choice and <= MarketSpot.ListTrack || h.Part == MarketSpot.Box && h.Index == (int)OpenList;
        if (!ofList && !(h.Part == MarketSpot.Field && h.Index == (int)MarketField.Name && OpenList == MarketList.Names)) { CloseList(); h = hover; }
        if (h.Part != MarketSpot.Field && !ofList) { FinishTyping(); LeaveField(); }
        SetPressed(h);
        pressedAs = MeaningOf(h);
        switch (h.Part)
        {
            case MarketSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case MarketSpot.ListUp: Scroll.Press(ScrollPart.Up, y); break;
            case MarketSpot.ListDown: Scroll.Press(ScrollPart.Down, y); break;
            case MarketSpot.ListThumb: Scroll.Press(ScrollPart.Thumb, y); break;
            case MarketSpot.ListTrack: Scroll.Press(ScrollPart.Track, y); break;
            case MarketSpot.Field when Enabled(h):
                var f = (MarketField)h.Index;
                if (Focused != f && Text(f) == "0") { PickField(f); break; }     // the first digit takes the place of the 0
                dragged = f;
                FieldPressed?.Invoke(f, FieldPlace(f, x));
                break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part == MarketSpot.None || hover != from) return;
        if (!shift || from.Part is not (MarketSpot.Slot or MarketSpot.SaleSlot)) Click(from);
        else if (from.Part == MarketSpot.Slot) Linked?.Invoke(from.Index);
        else if (Sale != null) Linked?.Invoke(-1);
    }

    void Click(MarketHit from)
    {
        if (!Enabled(from)) return;
        switch (from.Part)
        {
            case MarketSpot.Close: CloseAsked?.Invoke(); break;
            case MarketSpot.Help: PickHelp(); break;
            case MarketSpot.TabSearch: PickTab(false); break;
            case MarketSpot.TabSell: PickTab(true); break;
            case MarketSpot.Items: PickGoods(false); break;
            case MarketSpot.Mesos: PickGoods(true); break;
            case MarketSpot.Details: PickDetails(); break;
            case MarketSpot.Reset: PickReset(); break;
            case MarketSpot.Search: PickSearch(); break;
            case MarketSpot.Register: PickRegister(); break;
            case MarketSpot.MesoSearch: PickMesoSearch(); break;
            case MarketSpot.SortLevel: PickSort("level"); break;
            case MarketSpot.SortPrice: PickSort("price"); break;
            case MarketSpot.PageBack: PickPage(false); break;
            case MarketSpot.PageOn: PickPage(true); break;
            case MarketSpot.Button: PickButton(from.Index); break;
            case MarketSpot.Box: PickList((MarketList)from.Index); break;
            case MarketSpot.Choice: PickRow(from.Index); break;
        }
    }

    MarketHit right = MarketHit.None;
    long rightId;

    static bool OnRow(MarketHit h) => h.Part is MarketSpot.Row or MarketSpot.Slot or MarketSpot.Button;

    public void RightDown(double x, double y)
    {
        MouseMove(x, y);
        CloseList();
        (right, rightId) = OnRow(hover) ? (hover, IdAt(hover.Index)) : hover.Part == MarketSpot.SaleSlot ? (hover, Sale?.Uid ?? 0) : (MarketHit.None, 0);
    }

    // one pressed beside the window is told as let go at (-1, -1)
    public void RightUp(double x, double y)
    {
        var from = right;
        long id = rightId;
        right = MarketHit.None;
        if (id == 0) return;
        MouseMove(x, y);
        if (from.Part == MarketSpot.SaleSlot)
        {
            if (hover != from || Sale?.Uid != id) return;
            Previewed?.Invoke(-1);
            PickClearSale();
        }
        else if (OnRow(hover) && hover.Index == from.Index && IdAt(from.Index) == id && !Mesos)
        {
            Previewed?.Invoke(from.Index);
            // the own listings have nothing on the right button
            if (!Selling) PickButton(from.Index);
        }
    }

    /// <summary>How far one step of the wheel moves what lies at a place, 0 where nothing is to scroll.</summary>
    public double WheelRow(double x, double y) => OnList(x, y) && ListScrolls ? ChoiceHeight : 0;

    public bool Wheel(double x, double y, int steps)
    {
        if (!OnList(x, y)) return false;
        if (ListScrolls) Scroll.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    /// <summary>Lets <paramref name="dt"/> seconds pass for a held arrow.</summary>
    public void Advance(double dt) { if (Counting) Scroll.Advance(dt, hover == pressed); }

    // ---- tooltips

    /// <summary>A row's name does not fit in it. The canvas sets it.</summary>
    public Func<int, bool> NameCut = static _ => false;

    /// <summary>The text a part explains itself with, null for a part without one (a slot's comes from the controller).</summary>
    public string TooltipText(MarketHit h) => h.Part switch
    {
        MarketSpot.TabSearch => "$s_tooltip_blackmarket_tab_search",
        MarketSpot.TabSell => "$s_tooltip_blackmarket_tab_register",
        MarketSpot.Details => "$s_tooltip_blackmarket_btn_option_search",
        MarketSpot.Reset => "$s_tooltip_blackmarket_btn_option_reset",
        MarketSpot.Search => "$s_tooltip_blackmarket_btn_search",
        MarketSpot.Register when Page == 1 => "$s_tooltip_blackmarket_btn_register",
        MarketSpot.PageBack => "$s_tooltip_prev_page",
        MarketSpot.PageOn => "$s_tooltip_next_page",
        MarketSpot.MeratInfo => "$s_mesoMarket_myMerat_tooltip",
        MarketSpot.Button => GoodsAt(h.Index) switch
        {
            null => null,
            { Own: true, State: 5 } => "$s_tooltip_blackmarket_btn_cancelsell_hide",
            { Own: true, State: 3 } => "$s_tooltip_blackmarket_btn_cancelsell_expired",
            { Own: true } => "$s_tooltip_blackmarket_btn_cancelsell",
            { State: 2 } => "$s_tooltip_blackmarket_btn_buy",
            _ => null,
        },
        MarketSpot.Row when NameCut(h.Index) => GoodsAt(h.Index)?.Name,
        MarketSpot.Field => (MarketField)h.Index switch
        {
            MarketField.Name => NameNeeded ? "$s_tooltip_blackmarket_input_name_essential" : "$s_tooltip_blackmarket_input_name",
            MarketField.MinLevel => "$s_tooltip_blackmarket_input_minlevel",
            MarketField.MaxLevel => "$s_tooltip_blackmarket_input_maxlevel",
            MarketField.EnchantMin => "$s_tooltip_blackmarket_input_min_enchant",
            MarketField.EnchantMax => "$s_tooltip_blackmarket_input_max_enchant",
            MarketField.SocketMin => "$s_tooltip_blackmarket_input_min_socket",
            MarketField.SocketMax => "$s_tooltip_blackmarket_input_max_socket",
            MarketField.Price => Setup.PriceTooltip,
            MarketField.Amount => "$s_tooltip_blackmarket_input_sellcount",
            MarketField.MesoPrice => null,
            _ => "$s_tooltip_blackmarket_input_minvalue",
        },
        _ => null,
    };

    const double NameX = 72, NameY = 6, NameWidth = 222, NameHeight = 42;

    /// <summary>The part a text tooltip stands at, and on which side of it.</summary>
    public (double X, double Y, double Width, double Height, int Align) TooltipPlace(MarketHit h)
    {
        const int beside = 4, over = 5;
        switch (h.Part)
        {
            case MarketSpot.Button: return (ListX + ButtonX, ListY + h.Index * RowStep + ButtonY, ButtonWidth, ButtonHeight, over);
            case MarketSpot.Row: return (ListX + NameX, ListY + h.Index * RowStep + NameY, NameWidth, NameHeight, over);
            case MarketSpot.Field:
                var f = (MarketField)h.Index;
                var at = BoxOf(f);
                return (at.X, at.Y, at.Width, BoxHeight, f is MarketField.Name or MarketField.Amount or MarketField.Least0 or MarketField.Least1 or MarketField.Least2 ? beside : over);
            default:
                var b = Box(h.Part);
                return (b.X, b.Y, b.Width, b.Height, h.Part == MarketSpot.Details ? beside : over);
        }
    }
}
