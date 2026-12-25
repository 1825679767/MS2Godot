namespace Ms2.Ui.Hud;

/// <summary>What the mouse can be on in the mailbox.</summary>
public enum MailSpot
{
    None, Close, Write, ReadMarked, TakeMarked, DeleteMarked, PageBack, PageOn, MarkAll,
    Body, DragBar, Tab, Row, Mark, Sender, Left, Paper, Link, Slot, TextUp, TextDown, TextThumb, TextTrack, Act, Remove,
}

/// <summary>A part and which one of its kind (the tab, the row, the slot).</summary>
public readonly record struct MailHit(MailSpot Part, int Index = 0)
{
    public static readonly MailHit None = new(MailSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(MailHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The page a letter is drawn on.</summary>
public enum MailPage { Empty, Plain, OneAmount, TwoAmounts, Offer, OfferItems, Wedding }

/// <summary>
/// The mailbox drawn without its movie, in the original's layout: where its parts are, and what the mouse does to them
/// (<see cref="MailWindowState"/> holds what they show). It has no engine reference: the canvas reads it,
/// <see cref="MailWindowHost"/> feeds it. The numbers are the window's places in the player's file (symbol mail_dialog_body).
/// </summary>
public sealed partial class MailWindow : MailWindowState, IDrawnWindow
{
    public const double Width = 967, Height = 684, BarHeight = 54;
    public const double TabX = 12, TabY = 63, TabWidth = 97, TabHeight = 32;
    public const double ListX = 16, ListY = 130, RowWidth = 478, RowHeight = 32;
    public const double MarkX = 5, MarkY = 5, MarkSize = 22, SenderX = 30, SenderWidth = 118, LeftX = 401, LeftWidth = 72;
    public const double AllX = 21, AllY = 102;
    public const double PageX = 504, PageY = 102, PageWidth = 451;
    public const double SlotSize = 60, SlotX = 85, SlotStep = 66;
    public const double TextX = 20, TextWidth = 396, TextBarWidth = 22, Arrow = 22;
    /// <summary>What an arrow or a notch moves the letter by.</summary>
    public const int TextStep = 25;
    /// <summary>The original centres the window by the size of all its parts, which reach over its edges.</summary>
    const double CentredWidth = 973.97, CentredHeight = 687.06;
    const int TooltipAlign = 1, TooltipMs = 60000;

    /// <summary>How high a letter's text (html) is drawn. The canvas sets it.</summary>
    public Func<string, double> TextHeight = static text => text.Length == 0 ? 0 : 19;
    /// <summary>The address of the link at a place of the letter's text, null for none.</summary>
    public Func<double, double, string> LinkAt;
    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<MailHit, MailHit> Hovered;
    /// <summary>A place of the window on the stage.</summary>
    public Func<double, double, (double X, double Y)> OnStage = static (x, y) => (x, y);
    public Action WindowDrag, WindowDrop;
    public Action Changed { get; set; }

    public override (double Width, double Height) CentredSize => (CentredWidth, CentredHeight);

    public readonly ListScroll Text = new() { Unit = TextStep };

    public MailWindow()
    {
        Text.ScrollSpeed = () => ScrollSpeed?.Invoke() ?? Ms2.Formats.Options.UiScrollOptions.DefaultStep;
        Text.Moved = () => Mark(MailDirty.LetterPlace);
    }

    // ---- what is dirty

    MailDirty dirty = MailDirty.All;
    bool placed;

    protected override void Mark(MailDirty what)
    {
        if (what == 0) return;
        if ((what & MailDirty.Letter) != 0) placed = links.Known = false;
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
        if ((what & MailDirty.Letter) == 0) return;
        KeepPress();
        Place();
        var over = hover;
        Moved();
        // another letter's item can lie under the mouse now
        if (hover == over && hover.Part == MailSpot.Slot) Hovered?.Invoke(over, over);
    }

    void INativeWindow.Wake() => Changed?.Invoke();
    public bool Dirty => dirty != MailDirty.None;
    /// <summary>Everything is drawn again; the texts may have another size now.</summary>
    public void MarkAll() { placed = links.Known = false; dirty = MailDirty.All; Changed?.Invoke(); }
    public MailDirty TakeDirty() { var d = dirty; dirty = MailDirty.None; return d; }

    protected override void RowsChanged()
    {
        KeepPress();
        var over = hover;
        Moved();
        if (hover == over && OnRow(hover)) Hovered?.Invoke(over, over);
    }
    protected override void Opened() => Text.MoveTo(0);

    // ---- the open letter's page

    /// <summary>An item or an amount shows only while it is in the letter; more than two amounts stand in two lines.</summary>
    public MailPage Page => Letter switch
    {
        null => MailPage.Empty,
        { Wedding: not null } => MailPage.Wedding,
        // a bought one has the plain page (SetMailData, uimaillistdialog.cpp: "ad", not "ad_attached")
        { Ad: true } l => l.Slots > 0 && !l.AdSold ? MailPage.OfferItems : MailPage.Offer,
        _ when Amounts.Count > 2 => MailPage.TwoAmounts,
        _ when Amounts.Count > 0 || Letter.Slots > 0 => MailPage.OneAmount,
        _ => MailPage.Plain,
    };

    /// <summary>The place of the letter's text on its page: its top and how much of it shows.</summary>
    public (double Y, double Height) TextPlace => Page switch
    {
        MailPage.Plain => (103, 336),
        MailPage.OneAmount or MailPage.TwoAmounts => (103, 236),
        MailPage.Offer => (103, 336),
        MailPage.OfferItems => (212, 236),
        _ => default,
    };
    /// <summary>Its scroll bar on the page, with the arrows.</summary>
    public (double X, double Y, double Height) TextBar => Page switch
    {
        MailPage.Plain => (419, 102, 336),
        MailPage.OneAmount or MailPage.TwoAmounts => (419, 102, 239),
        MailPage.Offer => (420, 103, 347),
        MailPage.OfferItems => (420, 209, 241),
        _ => default,
    };
    public double SlotTop => Page switch { MailPage.OneAmount => 379, MailPage.TwoAmounts => 388, MailPage.OfferItems => 132, _ => 0 };
    public double SlotLeft => Page == MailPage.OfferItems ? 23 : SlotX;

    void Place()
    {
        if (placed) return;
        placed = true;
        double height = TextPlace.Height;
        double all = height == 0 || Letter == null ? 0 : TextHeight(Letter.Content);
        var bar = TextBar;
        Text.Place(PageX + bar.X, PageY + bar.Y, TextBarWidth, Arrow, bar.Height - 2 * Arrow);
        Text.SetRows(all > height ? (int)Math.Ceiling(all) : 0, Math.Max(1, (int)height));
    }

    /// <summary>The page's two buttons, in the window: what the letter is for, and its removal.</summary>
    public (double X, double Y, double Width, double Height) ActBox => Letter is { Ad: true } ? (PageX + 86, PageY + 463, 144, 38) : (PageX + 140, PageY + 467, 84, 29);
    public (double X, double Y, double Width, double Height) RemoveBox => Letter is { Ad: true } ? (PageX + 230, PageY + 463, 144, 38) : (PageX + 226, PageY + 467, 84, 29);

    /// <summary>Where an amount stands on the page and how wide it can be: two in a line, more only where the original's four places
    /// are not enough.</summary>
    public (double X, double Y, double Width) AmountPlace(int amount)
    {
        bool two = Page == MailPage.TwoAmounts;
        int columns = Math.Max(2, two ? (Amounts.Count + 1) / 2 : 1);
        double step = AmountStep * 2 / columns;
        return (AmountX + amount % columns * step, two ? 344 + amount / columns * 21 : 354, step - 4);
    }
    const double AmountX = 86, AmountStep = 173;

    // ---- places

    /// <summary>A button's place in the window.</summary>
    public static (double X, double Y, double Width, double Height) Box(MailSpot button) => button switch
    {
        MailSpot.Close => (932, 16, 26, 27),
        MailSpot.Write => (404, 626, 185, 42),
        MailSpot.ReadMarked => (10, 626, 106, 42),
        MailSpot.TakeMarked => (117, 626, 106, 42),
        MailSpot.DeleteMarked => (224, 626, 106, 42),
        MailSpot.PageBack => (197, 583, 36, 36),
        MailSpot.PageOn => (259, 583, 36, 36),
        MailSpot.MarkAll => (AllX, AllY, MarkSize, MarkSize),
        _ => default,
    };

    static bool In(double x, double y, double left, double top, double width, double height) => x >= left && y >= top && x < left + width && y < top + height;
    static bool In(double x, double y, (double X, double Y, double Width, double Height) box) => In(x, y, box.X, box.Y, box.Width, box.Height);

    public MailHit HitTest(double x, double y)
    {
        if (!In(x, y, 0, 0, Width, Height)) return MailHit.None;
        for (var b = MailSpot.Close; b <= MailSpot.MarkAll; b++) if (In(x, y, Box(b))) return new(b);
        if (y < BarHeight) return new(MailSpot.DragBar);
        if (In(x, y, TabX, TabY, Tabs * TabWidth, TabHeight)) return new(MailSpot.Tab, (int)((x - TabX) / TabWidth));
        if (In(x, y, ListX, ListY, RowWidth, PageRows * RowHeight))
        {
            int row = (int)((y - ListY) / RowHeight);
            if (row >= Rows.Count) return new(MailSpot.Body);
            double top = ListY + row * RowHeight;
            return new(CanMark(row) && In(x, y, ListX + MarkX, top + MarkY, MarkSize, MarkSize) ? MailSpot.Mark
                : In(x, y, ListX + SenderX, top, SenderWidth, RowHeight) ? MailSpot.Sender : In(x, y, ListX + LeftX, top, LeftWidth, RowHeight) ? MailSpot.Left : MailSpot.Row, row);
        }
        if (Letter == null) return new(MailSpot.Body);
        Place();
        if (OfferLabel == null && In(x, y, ActBox)) return new(MailSpot.Act);
        if (In(x, y, RemoveBox)) return new(MailSpot.Remove);
        if (SlotTop > 0)
            for (int i = 0; i < SlotCount; i++)
                if (Binding(i) != null && In(x, y, PageX + SlotLeft + i * SlotStep, PageY + SlotTop, SlotSize, SlotSize)) return new(MailSpot.Slot, i);
        var (textY, height) = TextPlace;
        if (height == 0) return new(MailSpot.Body);
        if (Text.PartAt(x, y) is not ScrollPart.None and var part)
            return new(part switch { ScrollPart.Up => MailSpot.TextUp, ScrollPart.Down => MailSpot.TextDown, ScrollPart.Thumb => MailSpot.TextThumb, _ => MailSpot.TextTrack });
        if (In(x, y, PageX + TextX, PageY + textY, TextWidth, height)) return new(LinkUnder(x, y) != null ? MailSpot.Link : MailSpot.Paper);
        return new(MailSpot.Body);
    }

    string LinkUnder(double x, double y) => LinkAt?.Invoke(x - PageX - TextX, y - PageY - TextPlace.Y + Text.First);

    public string Binding(MailHit h) => h.Part == MailSpot.Slot ? Binding(h.Index) : null;
    public (double X, double Y) SlotPlace(int slot) => (PageX + SlotLeft + slot * SlotStep, PageY + SlotTop);

    // ---- the mouse

    MailHit hover = MailHit.None, pressed = MailHit.None;
    double mouseX, mouseY;
    bool barTaken;
    public MailHit Hover => hover;
    public MailHit Pressed => pressed;
    public bool Pressing => pressed.Part != MailSpot.None;
    public bool Counting => Text.Repeating;

    static bool OnRow(MailHit h) => h.Part is MailSpot.Row or MailSpot.Mark or MailSpot.Sender or MailSpot.Left;

    static MailDirty PartDirty(MailHit h) => h.Part switch
    {
        MailSpot.PageBack or MailSpot.PageOn => MailDirty.Page,
        MailSpot.MarkAll or MailSpot.Row or MailSpot.Mark or MailSpot.Sender or MailSpot.Left => MailDirty.List,
        >= MailSpot.Close and <= MailSpot.DeleteMarked => MailDirty.Buttons,
        MailSpot.Tab => MailDirty.Tabs,
        MailSpot.Slot => MailDirty.Motion,
        >= MailSpot.TextUp and <= MailSpot.TextTrack => MailDirty.LetterPlace,
        MailSpot.Act or MailSpot.Remove => MailDirty.Actions,
        _ => MailDirty.None,
    };

    void Moved() { if (hover.Part != MailSpot.None) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(MailHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(PartDirty(from) | PartDirty(to));
        Hovered?.Invoke(from, to);
    }

    void SetPressed(MailHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (Text.Dragging) { Text.Drag(y); return; }
        SetHover(HitTest(x, y));
    }

    // what the pressed part stood for when the button went down: a letter, and what its button did
    long pressedId;
    MailAct pressedAct;

    (long Id, MailAct Act) Meaning(MailHit h) =>
        OnRow(h) ? ((uint)h.Index < (uint)Rows.Count ? Rows[h.Index].Id : 0, MailAct.None)
        : h.Part >= MailSpot.Paper ? (OpenId, h.Part == MailSpot.Act ? Act : MailAct.None) : (0, MailAct.None);

    /// <summary>A press is for what it began on: when the server's answer puts another letter or button in its place, it ends.</summary>
    void KeepPress() { if (Pressing && Meaning(pressed) != (pressedId, pressedAct)) LetGo(); }

    void LetGo()
    {
        SetPressed(MailHit.None);
        Text.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone() { SetHover(MailHit.None); LetGo(); }
    public void PressedOutside() { }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (MailSpot.None, "no part"), (MailSpot.Body, "the window's picture"), (MailSpot.DragBar, "the title bar"), (MailSpot.Paper, "the letter's text"),
        (MailSpot.TextTrack, "a scroll bar's track"), (MailSpot.Slot, "an item's slot"), (MailSpot.Link, "a link in a text"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    /// <summary>The part takes a press.</summary>
    public bool Enabled(MailHit h) => h.Part switch
    {
        MailSpot.ReadMarked or MailSpot.TakeMarked or MailSpot.DeleteMarked => MarkedEnabled,
        MailSpot.PageBack => CanGoBack,
        MailSpot.PageOn => CanGoOn,
        MailSpot.MarkAll => CanMarkAny,
        MailSpot.TextUp => Text.First > 0,
        MailSpot.TextDown => Text.First < Text.Last,
        MailSpot.Act => ActEnabled,
        MailSpot.Remove => RemoveEnabled,
        _ => true,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        SetPressed(hover);
        (pressedId, pressedAct) = Meaning(pressed);
        switch (hover.Part)
        {
            case MailSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case MailSpot.TextUp: Text.Press(ScrollPart.Up, y); break;
            case MailSpot.TextDown: Text.Press(ScrollPart.Down, y); break;
            case MailSpot.TextThumb: Text.Press(ScrollPart.Thumb, y); break;
            case MailSpot.TextTrack: Text.Press(ScrollPart.Track, y); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part != MailSpot.None && hover == from) Click(from, from.Part == MailSpot.Link ? LinkUnder(x, y) : null);
    }

    /// <param name="link">The address under the mouse, for a link.</param>
    void Click(MailHit on, string link)
    {
        switch (on.Part)
        {
            case MailSpot.Close: CloseAsked?.Invoke(); break;
            case MailSpot.Write: PickWrite(); break;
            case MailSpot.ReadMarked: PickReadMarked(); break;
            case MailSpot.TakeMarked: PickTakeMarked(); break;
            case MailSpot.DeleteMarked: PickDeleteMarked(); break;
            case MailSpot.PageBack: PickPage(false); break;
            case MailSpot.PageOn: PickPage(true); break;
            case MailSpot.MarkAll: PickAll(); break;
            case MailSpot.Tab: PickTab(on.Index); break;
            case MailSpot.Row or MailSpot.Sender or MailSpot.Left: PickRow(on.Index); break;
            case MailSpot.Mark: PickMark(on.Index); break;
            case MailSpot.Act: PickAct(); break;
            case MailSpot.Remove: PickRemove(); break;
            case MailSpot.Link: if (link is { Length: > 0 }) LinkAsked?.Invoke(link); break;
        }
    }

    long rightId;
    public void RightDown(double x, double y)
    {
        MouseMove(x, y);
        rightId = hover.Part == MailSpot.Sender ? Rows[hover.Index].Id : 0;
    }
    /// <summary>The menu opens this far beside the mouse.</summary>
    const double MenuRight = 7;
    // one pressed beside the window is told as let go at (-1, -1)
    public void RightUp(double x, double y)
    {
        long id = rightId;
        rightId = 0;
        if (id == 0) return;
        MouseMove(x, y);
        if (hover.Part != MailSpot.Sender || Rows[hover.Index].Id != id) return;
        var (sx, sy) = OnStage(x, y);
        PickSender(hover.Index, sx + MenuRight, sy);
    }

    bool OnText(double x, double y) => TextPlace is { Height: > 0 } t && In(x, y, PageX + TextX, PageY + t.Y, TextBar.X + TextBarWidth - TextX, t.Height);

    /// <summary>How far one step of the wheel moves what lies at a place, 0 where nothing is to scroll.</summary>
    public double WheelRow(double x, double y) => OnText(x, y) && Text.Last > 0 ? TextStep : 0;

    public bool Wheel(double x, double y, int steps)
    {
        if (!OnText(x, y)) return false;
        Text.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    /// <summary>Lets <paramref name="dt"/> seconds pass for a held arrow.</summary>
    public void Advance(double dt) { if (Counting) Text.Advance(dt, hover == pressed); }

    // ---- tooltips

    /// <summary>A row's title does not fit in it. The canvas sets it.</summary>
    public Func<int, bool> TitleCut = static _ => false;
    const double TitleX = 158, TitleWidth = 240;

    /// <summary>The text a part explains itself with: a letter how long it stays, and its title where the row cuts it. Null for a part
    /// without one (a slot's comes from the controller).</summary>
    public string TooltipText(MailHit h)
    {
        if ((uint)h.Index >= (uint)Rows.Count) return null;
        return h.Part switch { MailSpot.Left => Rows[h.Index].LeftTooltip, MailSpot.Row when TitleCut(h.Index) => Rows[h.Index].Title, _ => null };
    }

    /// <summary>The part a text tooltip stands at, on which side of it, and how long it stays.</summary>
    public (double X, double Y, double Width, double Height, int Align, int? StayMs) TooltipPlace(MailHit h) =>
        (ListX + (h.Part == MailSpot.Left ? LeftX : TitleX), ListY + h.Index * RowHeight + 7, h.Part == MailSpot.Left ? LeftWidth : TitleWidth, 22, TooltipAlign, TooltipMs);
}
