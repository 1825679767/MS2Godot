using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The parts of the party search window whose picture changed since it was last drawn.</summary>
[Flags]
public enum PartyDirty { None = 0, Back = 1, Rows = 2, Page = 4, Buttons = 8, Sort = 16, Search = 32, List = 64, All = 127 }

/// <summary>
/// The party search without its places: the page of listings, the sort, the search and which button takes a press now, the same for
/// every layout. <see cref="PartySearchDialogController"/> searches, checks and joins; nothing here speaks to the server.
/// </summary>
public abstract class PartySearchState : IPartySearchWindow
{
    public const int PageRows = PartySearchDialogController.PageSize;
    /// <summary>The most characters of a search.</summary>
    public const int SearchChars = 19;

    public Action<string, object[]> Report = static (_, _) => { };
    public Action CloseAsked;
    public Func<UiHost, AsObject> Opening;
    /// <summary>The listings from one on, at most so many of them.</summary>
    public Func<int, int, IReadOnlyList<PartyRow>> RowsOf = static (_, _) => [];
    /// <summary>Asks the server for a page (from 1 on) after those that are held; false when it can not be asked now.</summary>
    public Func<int, bool> AskPage = static _ => false;

    AsObject IPartySearchWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;

    protected abstract void Mark(PartyDirty what);
    /// <summary>Other listings stand in the rows now.</summary>
    protected virtual void RowsMoved() { }

    // ---- the page

    /// <summary>The shown page, from 0 on, and its listings.</summary>
    public int Page { get; private set; }
    public IReadOnlyList<PartyRow> Rows { get; private set; } = [];
    /// <summary>The listings the player's list holds; the server can have more (<see cref="ended"/>).</summary>
    public int Total { get; private set; }
    public string Notice { get; private set; } = "";
    public bool Searching { get; private set; }
    public bool Listed { get; private set; }
    bool ended = true, wantsNext;

    /// <summary>No page is turned while a line stands in the listings' place.</summary>
    bool Turns => !Searching && Notice.Length == 0;
    public bool CanGoBack => Turns && Page > 0;
    /// <summary>The server gives a page at a time: behind a full last page there may be more.</summary>
    public bool CanGoOn => Turns && (Total > (Page + 1) * PageRows || !ended && Total == (Page + 1) * PageRows);

    public void ShowResults(int total, bool first)
    {
        bool more = total > Total;
        Total = total;
        if (first) { Page = 0; ended = total < PageRows; }
        else
        {
            ended = !more || total % PageRows != 0;
            if (wantsNext && total > (Page + 1) * PageRows) Page++;
        }
        wantsNext = false;
        Read();
    }

    void Read()
    {
        Rows = Notice.Length > 0 ? [] : RowsOf(Page * PageRows, PageRows);
        RowsMoved();
        Mark(PartyDirty.Rows | PartyDirty.Page);
    }

    public void RowsChanged() => Read();

    public void SetNotice(string text)
    {
        text ??= "";
        if (text == Notice) return;
        Notice = text;
        Read();
    }

    public void SetSearching(bool on)
    {
        if (on == Searching) return;
        Searching = on;
        if (!on) wantsNext = false;
        Mark(PartyDirty.Page | PartyDirty.Buttons | PartyDirty.Search);
    }

    public void SetListed(bool on)
    {
        if (on == Listed) return;
        Listed = on;
        Mark(PartyDirty.Buttons);
    }

    public void PickPage(bool on)
    {
        if (!(on ? CanGoOn : CanGoBack)) return;
        if (on && Total <= (Page + 1) * PageRows) { wantsNext = true; if (!AskPage(Page + 2)) wantsNext = false; return; }
        Page += on ? 1 : -1;
        Read();
    }

    // ---- the sort and the search

    public IReadOnlyList<string> Sorts { get; private set; } = [];
    public int Sort { get; private set; }

    public void SetSorts(IReadOnlyList<string> labels, int chosen) { (Sorts, Sort) = (labels, chosen); Mark(PartyDirty.Sort | PartyDirty.List); }

    public void PickSort(int row)
    {
        if ((uint)row >= (uint)Sorts.Count || row == Sort) return;
        Sort = row;
        Mark(PartyDirty.Sort | PartyDirty.List);
        Sought = SearchText;
        Report("onChangeSortMemeberSearch", [PartySearchDialogController.SortKind(row), Sought]);
    }

    /// <summary>The search's line.</summary>
    public ITextLine Line { get; private set; }
    public void TakeField(ITextLine field)
    {
        Line = field;
        field.Changed += () => Mark(PartyDirty.Search);
        field.FocusChanged += _ => Mark(PartyDirty.Search);
    }
    public string SearchText
    {
        get => Line?.Text ?? "";
        set { Line?.SetText(value ?? ""); Sought = value ?? ""; Mark(PartyDirty.Search); }
    }
    public void Write(string text) { Line?.SetText(text ?? ""); Mark(PartyDirty.Search); }
    /// <summary>What is being composed in the field becomes text.</summary>
    protected virtual void Finish() { }

    /// <summary>The text the listings were last asked for with.</summary>
    public string Sought { get; private set; } = "";
    /// <summary>The same search again waits for its answer; another one can be asked for meanwhile.</summary>
    public bool CanSearch => !Searching || SearchText != Sought;

    public void PickSearch() { Finish(); if (CanSearch) Ask("onClickSearch"); }
    public void PickRefresh() { if (!Searching) Ask("onClickRefresh"); }
    void Ask(string how)
    {
        Sought = SearchText;
        Mark(PartyDirty.Search);
        Report(how, [Sought]);
    }

    public virtual bool StepBack() => false;
    public virtual bool EnterKey()
    {
        if (Line is not { Focused: true }) return false;
        PickSearch();
        return true;
    }

    // ---- the listings and the player's own

    public void PickRegister() => Report(Listed ? "onClickRegisterMemeberSearchModify" : "onClickRegisterMemeberSearch", []);

    public static bool CanJoin(in PartyRow row) => row is { AutoJoin: true, Mine: false, Asked: false };

    public void PickJoin(int row) { if ((uint)row < (uint)Rows.Count && CanJoin(Rows[row])) Report("onClickPartyJoin", [Rows[row].Id.ToString()]); }
    public void PickWhisper(int row) { if ((uint)row < (uint)Rows.Count && !Rows[row].Mine) Report("onClickWhisper", [Rows[row].Leader]); }
    /// <summary>The leader's menu at a place of the stage.</summary>
    public void PickLeader(int row, double x, double y) { if ((uint)row < (uint)Rows.Count) Report("onRightClickChiefName", [x, y, Rows[row].Id.ToString()]); }
}

/// <summary>What the mouse can be on in the party search window.</summary>
public enum PartySpot
{
    None, Close, PageBack, PageOn, Refresh, Register, SearchGo,
    Body, DragBar, Sort, SortRow, Search, Row, Leader, Whisper, Join,
}

public readonly record struct PartyHit(PartySpot Part, int Index = 0)
{
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(PartyHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The party search window drawn without its movie, in the original's layout (symbol UIPartySearchDialog of the player's
/// file).</summary>
public sealed partial class PartySearchWindow : PartySearchState, IDrawnWindow
{
    public const double Width = 950, Height = 754, BarHeight = 55;
    public const double ListX = 16, ListY = 188, RowWidth = 917.9, RowHeight = 40, RowStep = 42;
    /// <summary>The open list of sorts under its field, and its rows.</summary>
    public const double SortListY = 184, SortRowHeight = 26;
    /// <summary>The search's text in its field.</summary>
    public const double TextX = 5, TextY = 4, TextWidth = 207, TextHeight = 22;

    public NativeTextField Search => (NativeTextField)Line;
    /// <summary>What is being composed in the field becomes text.</summary>
    public Action<NativeTextField> FinishTyping = static _ => { };
    protected override void Finish() => FinishTyping(Search);

    public Action WindowDrag, WindowDrop;
    public Action<PartyHit, PartyHit> Hovered;
    public Action Changed { get; set; }
    public Func<bool> ShiftDown = static () => false;
    public Func<uint> Now = static () => (uint)Environment.TickCount;
    /// <summary>A place of the window on the stage.</summary>
    public Func<double, double, (double X, double Y)> OnStage = static (x, y) => (x, y);

    /// <summary>The size the movie centres itself by: the emblem reaches over its top.</summary>
    public override (double Width, double Height) CentredSize => (Width, 765);

    // ---- what is dirty

    PartyDirty dirty = PartyDirty.All;
    protected override void Mark(PartyDirty what)
    {
        if (what == 0) return;
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
    }
    public void Wake() => Changed?.Invoke();
    public bool Dirty => dirty != PartyDirty.None;
    public void MarkAll() { dirty = PartyDirty.All; Changed?.Invoke(); }
    public PartyDirty TakeDirty() { var d = dirty; dirty = PartyDirty.None; return d; }

    // ---- places

    public static (double X, double Y, double Width, double Height) Box(PartySpot part) => part switch
    {
        PartySpot.Close => (908.8, 16, 26, 27),
        PartySpot.PageBack => (423, 698, 36, 36),
        PartySpot.PageOn => (491, 698, 36, 36),
        PartySpot.Refresh => (14, 697, 106, 42),
        PartySpot.Register => (750, 697, 186, 42),
        PartySpot.SearchGo => (907, 157, 24, 25),
        PartySpot.Sort => (16, 154, 164, 30),
        PartySpot.Search => (694, 154, 240, 30),
        _ => default,
    };
    /// <summary>A part of a row, from the row's corner.</summary>
    public static (double X, double Y, double Width, double Height) RowBox(PartySpot part) => part switch
    {
        PartySpot.Leader => (577, 0, 160, RowHeight),
        PartySpot.Whisper => (742, 5, 70, 31),
        PartySpot.Join => (815, 5, 100, 31),
        _ => (0, 0, RowWidth, RowHeight),
    };
    public static double RowY(int row) => ListY + row * RowStep;
    public (double X, double Y, double Width, double Height) SortList => (Box(PartySpot.Sort).X, SortListY, Box(PartySpot.Sort).Width, Sorts.Count * SortRowHeight + 2);

    static bool In(double x, double y, (double X, double Y, double Width, double Height) b) => x >= b.X && y >= b.Y && x < b.X + b.Width && y < b.Y + b.Height;

    public PartyHit HitTest(double x, double y)
    {
        if (SortOpen && In(x, y, SortList)) return new(PartySpot.SortRow, Math.Clamp((int)((y - SortListY - 1) / SortRowHeight), 0, Sorts.Count - 1));
        if (!In(x, y, (0, 0, Width, Height))) return default;
        if (In(x, y, Box(PartySpot.Close))) return new(PartySpot.Close);
        if (y < BarHeight) return new(PartySpot.DragBar);
        for (var p = PartySpot.PageBack; p <= PartySpot.SearchGo; p++) if (In(x, y, Box(p))) return new(p);
        if (In(x, y, Box(PartySpot.Sort))) return new(PartySpot.Sort);
        if (In(x, y, Box(PartySpot.Search))) return new(PartySpot.Search);
        if (x < ListX || x >= ListX + RowWidth || y < ListY) return new(PartySpot.Body);
        int row = (int)((y - ListY) / RowStep);
        double inX = x - ListX, inY = y - RowY(row);
        if (row >= Rows.Count || inY >= RowHeight) return new(PartySpot.Body);
        if (In(inX, inY, RowBox(PartySpot.Whisper))) return new(PartySpot.Whisper, row);
        if (Rows[row] is { AutoJoin: true } or { Mine: true } && In(inX, inY, RowBox(PartySpot.Join))) return new(PartySpot.Join, row);
        return new(In(inX, inY, RowBox(PartySpot.Leader)) ? PartySpot.Leader : PartySpot.Row, row);
    }

    // ---- the list of sorts

    public bool SortOpen { get; private set; }
    void ShowSorts(bool on)
    {
        if (on == SortOpen) return;
        SortOpen = on;
        Mark(PartyDirty.Sort | PartyDirty.List);
    }

    public override bool StepBack()
    {
        if (!SortOpen) return false;
        ShowSorts(false);
        Moved();
        return true;
    }

    // ---- the mouse

    PartyHit hover, pressed;
    double mouseX, mouseY;
    long pressedId, rightId;
    bool barTaken;
    public PartyHit Hover => hover;
    public PartyHit Pressed => pressed;
    public bool Pressing => pressed.Part != PartySpot.None;
    public bool Counting => false;
    public void Advance(double dt) { }

    static bool OnRow(PartyHit h) => h.Part is PartySpot.Row or PartySpot.Leader or PartySpot.Whisper or PartySpot.Join;
    long IdOf(PartyHit h) => OnRow(h) && h.Index < Rows.Count ? Rows[h.Index].Id : 0;

    protected override void RowsMoved()
    {
        // a press is for the listing it began on
        if (OnRow(pressed) && IdOf(pressed) != pressedId) LetGo();
        var over = hover;
        Moved();
        if (over == hover && OnRow(over)) Hovered?.Invoke(over, over);
    }

    void Moved() { if (hover.Part != PartySpot.None) SetHover(HitTest(mouseX, mouseY)); }

    static PartyDirty PartDirty(PartyHit h) => h.Part switch
    {
        PartySpot.Close or PartySpot.Refresh or PartySpot.Register => PartyDirty.Buttons,
        PartySpot.PageBack or PartySpot.PageOn => PartyDirty.Page,
        PartySpot.Search or PartySpot.SearchGo => PartyDirty.Search,
        PartySpot.Sort => PartyDirty.Sort,
        PartySpot.SortRow => PartyDirty.List,
        PartySpot.Row or PartySpot.Leader or PartySpot.Whisper or PartySpot.Join => PartyDirty.Rows,
        _ => PartyDirty.None,
    };

    void SetHover(PartyHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        Mark(PartDirty(from) | PartDirty(to));
        Hovered?.Invoke(from, to);
    }

    void SetPressed(PartyHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        pressed = to;
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (PartySpot.None, "no part"), (PartySpot.Body, "the window's picture"), (PartySpot.DragBar, "the title bar"),
        (PartySpot.Search, "a text field"), (PartySpot.Row, "a listing; only its buttons take a press"), (PartySpot.Leader, "a name; its menu is the right button's"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    public bool Enabled(PartyHit h) => h.Part switch
    {
        PartySpot.PageBack => CanGoBack,
        PartySpot.PageOn => CanGoOn,
        PartySpot.Refresh => !Searching,
        PartySpot.SearchGo => CanSearch,
        PartySpot.Whisper => h.Index < Rows.Count && !Rows[h.Index].Mine,
        PartySpot.Join => h.Index < Rows.Count && CanJoin(Rows[h.Index]),
        _ => true,
    };

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (Search is { Dragging: true } f) { f.Drag(InField(x)); return; }
        SetHover(HitTest(x, y));
    }

    static double InField(double x) => x - Box(PartySpot.Search).X - TextX - MessageBoxWindow.TextInset;

    void LetGo()
    {
        SetPressed(default);
        Search?.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    public void MouseGone() { SetHover(default); LetGo(); rightId = 0; }
    public void PressedOutside() { ShowSorts(false); EndTyping(); }

    /// <summary>The keys are the game's again; what is written stays in the field.</summary>
    void EndTyping()
    {
        if (Search is not { Focused: true } f) return;
        FinishTyping(f);
        f.Focus(false);
    }

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        if (hover.Part != PartySpot.Search) EndTyping();
        // a press beside the open list closes it and does nothing else, unless it is on the list's own field
        if (SortOpen && hover.Part is not (PartySpot.Sort or PartySpot.SortRow)) { ShowSorts(false); if (hover.Part != PartySpot.DragBar) return; }
        SetPressed(hover);
        pressedId = IdOf(hover);
        switch (hover.Part)
        {
            case PartySpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case PartySpot.Search: Search?.Press(InField(x), ShiftDown(), Now()); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part == PartySpot.None || hover != from || !Enabled(from)) return;
        Click(from);
    }

    void Click(PartyHit from)
    {
        switch (from.Part)
        {
            case PartySpot.Close: CloseAsked?.Invoke(); break;
            case PartySpot.PageBack: PickPage(false); break;
            case PartySpot.PageOn: PickPage(true); break;
            case PartySpot.Refresh: PickRefresh(); break;
            case PartySpot.Register: PickRegister(); break;
            case PartySpot.SearchGo: PickSearch(); break;
            case PartySpot.Sort: ShowSorts(!SortOpen); break;
            case PartySpot.SortRow: ShowSorts(false); PickSort(from.Index); Moved(); break;
            case PartySpot.Whisper: PickWhisper(from.Index); break;
            case PartySpot.Join: PickJoin(from.Index); break;
        }
    }

    public void RightDown(double x, double y)
    {
        MouseMove(x, y);
        rightId = hover.Part == PartySpot.Leader ? IdOf(hover) : 0;
    }
    // one pressed beside the window is told as let go at (-1, -1)
    public void RightUp(double x, double y)
    {
        long id = rightId;
        rightId = 0;
        if (id == 0) return;
        MouseMove(x, y);
        if (hover.Part != PartySpot.Leader || IdOf(hover) != id) return;
        var (sx, sy) = OnStage(x, y);
        PickLeader(hover.Index, sx, sy);
    }

    public bool Wheel(double x, double y, int steps) => false;

    // ---- tooltips

    /// <summary>A row's title does not fit in it. The canvas sets it.</summary>
    public Func<int, bool> TitleCut = static _ => false;
    public string TooltipText(PartyHit h) => h.Part == PartySpot.Row && h.Index < Rows.Count && TitleCut(h.Index) ? Rows[h.Index].Title : null;
}
