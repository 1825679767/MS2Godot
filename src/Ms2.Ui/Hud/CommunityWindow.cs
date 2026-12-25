namespace Ms2.Ui.Hud;

/// <summary>What lies under a point of the friends window.</summary>
public enum CommunityPart
{
    None, Panel, Bar, Close, Tab, Add, Row, Vip, Trophy, Party, Friend, Visit, Cancel, Accept, Decline, Memo, Input, ScrollUp, ScrollDown, ScrollThumb, ScrollTrack,
}

/// <summary>A part of the window and which one of its kind (the tab, the row in the whole list).</summary>
public readonly record struct CommunityHit(CommunityPart Part, int Index = 0)
{
    // the record's own go through the enum's boxing comparer
    public bool Equals(CommunityHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part * 397 ^ Index;
}

/// <summary>What of the window has to be drawn again.</summary>
[Flags]
public enum CommunityDirty { None = 0, Frame = 1, Tabs = 2, Count = 4, Rows = 8, Scroll = 16, Memo = 32, Trophies = 64, All = 127 }

/// <summary>
/// The friends window drawn without its movie, in the original's layout: which part stands where and what the mouse does to it
/// (<see cref="CommunityModel"/> holds what it shows and what its buttons do). It has no engine reference. The numbers are the places
/// of the player's own file (symbol community_dialog); the global client's window is one tab narrower.
/// </summary>
public sealed partial class CommunityWindow : IDrawnWindow
{
    public const double Height = 847, RowStep = 114, RowHeight = 112;
    public const int ShownRows = 6;
    /// <summary>What the client that also blocks from the house has the window wider by.</summary>
    public const double ExtraWidth = 40;

    CommunityDirty dirty;
    bool barTaken;
    CommunityHit rightPressed;

    public CommunityWindow(bool homeTab)
    {
        Wide = homeTab;
        Model = new CommunityModel(homeTab)
        {
            Size = () => Centred,
            Changed = OnModel,
            Restarted = () => Scroll.MoveTo(0),
            Reveal = ShowRow,
        };
        Scroll.Place(ScrollRect.X, ScrollRect.Y, ScrollRect.W, 25, ScrollRect.H - 50);
        Scroll.SetRows(0, ShownRows);
        Scroll.ScrollSpeed = () => ScrollSpeed?.Invoke() ?? Ms2.Formats.Options.UiScrollOptions.DefaultStep;
        Scroll.Moved = () => { Model.FinishMemo(); PlaceField(); Mark(CommunityDirty.Rows | CommunityDirty.Scroll); };
    }

    public CommunityModel Model { get; }
    public ListScroll Scroll { get; } = new();
    /// <summary>The window of the client with the fifth tab.</summary>
    public bool Wide { get; }

    // ---- what the canvas and the host give

    public Action Changed { get; set; }
    public Action<CommunityHit, CommunityHit> Hovered;
    public Action WindowDrag, WindowDrop;
    public Func<bool> Shift;
    /// <summary>The scroll speed option (<see cref="UiModel.EffectiveUiScrollSpeed"/>).</summary>
    public Func<int> ScrollSpeed;
    /// <summary>Point of the window to point of the stage.</summary>
    public Func<double, double, (double X, double Y)> ToStage;

    // ---- what stands where

    double Extra => Wide ? ExtraWidth : 0;
    public double Width => 578 + Extra;
    /// <summary>The size of the original's picture with its shadow, by which it is kept on the screen.</summary>
    public (double Width, double Height) Outer => (Width + 4, 857.95);
    /// <summary>The stage a window is centred on reaches one unit further on each side than the one the original's window takes.</summary>
    (double Width, double Height) Centred => (Outer.Width + 2, Outer.Height + 2);
    public ChatRect Bar => new(0, 0, Width, 55);
    public ChatRect Close => new(542 + Extra, 16, 26, 27);
    public ChatRect Add => new(448 + Extra, 62, 126, 42);
    public ChatRect CountRect => new(Wide ? 422 : 344, 80, Wide ? 190 : 228, 50);
    public ChatRect ScrollRect => new(544 + Extra, 150, 24, 680);
    /// <summary>The rows' part of the window.</summary>
    public ChatRect List => new(16, 149, 523 + Extra, 678);
    public ChatRect TabRect(int tab) => new(TabX + tab * TabStep, 55, 80, 81);
    public const double TabX = 13, TabStep = 80;

    /// <summary>A row's corner; <paramref name="row"/> counts from the first one shown.</summary>
    public (double X, double Y) RowAt(int row) => (List.X, List.Y + row * RowStep);

    // in a row
    /// <summary>The trophies stand behind the line with level and job, the friend and party marks behind the name. How long those are
    /// the canvas knows (<see cref="PlaceMarks"/>); <paramref name="row"/> counts from the first one shown.</summary>
    public ChatRect TrophyRect(int row) => new(InfoLeft + ends[row].Info + TrophyGap, 36, 60, 24);
    public ChatRect FriendRect(int row) => new(NameLeft + ends[row].Name + MarkGap, 8, IconWidth, IconHeight);
    public ChatRect PartyRect(int row) => FriendRect(row) with { X = FriendRect(row).X + (Marked(row) ? IconWidth + MarkStep : 0) };
    /// <summary>Where a row's name with its marks ends.</summary>
    public double HeadEnd(int shown, CommunityRow row) =>
        row.Party ? PartyRect(shown).Right : ShowsFriend(row) ? FriendRect(shown).Right : NameLeft + ends[shown].Name;
    const double IconWidth = 23, IconHeight = 25, NameLeft = 116, InfoLeft = 118, TrophyGap = 6, MarkGap = 7, MarkStep = 2;
    readonly (double Name, double Info)[] ends = new (double, double)[ShownRows];
    bool Marked(int row) => Scroll.First + row < Model.RowCount && ShowsFriend(Model.Rows[Scroll.First + row]);
    /// <summary>The list of friends has no mark for one.</summary>
    public bool ShowsFriend(CommunityRow row) => row.Friend && Model.Tab == CommunityModel.Nearby;

    /// <summary>How wide a shown row's name and its line with level and job are. What stands behind them begins at a whole unit,
    /// a mark always beyond the name's end.</summary>
    public void PlaceMarks(int row, double name, double info) => ends[row] = (Math.Floor(name) + 1, Math.Ceiling(info));

    /// <summary>Beside someone who has not answered yet the button stands a little lower, under the one that takes the request back.</summary>
    public ChatRect VisitRect(bool waiting) => new(414 + Extra, waiting ? 38 : 32, 104, 29);
    public ChatRect CancelRect => new(414 + Extra, 8, 104, 29);
    public ChatRect AcceptRect => new(343, 74, 84, 29);
    public ChatRect DeclineRect => new(Wide ? 439 : 429, 74, 84, 29);
    public ChatRect MemoRect => new(116, 76, MemoWidth(Wide), 30);
    public static double MemoWidth(bool wide) => wide ? 441 : 401;

    public CommunityHit HitTest(double x, double y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height - 10) return default;
        if (Close.Has(x, y)) return new(CommunityPart.Close);
        if (Model.CanAdd && Add.Has(x, y)) return new(CommunityPart.Add);
        if (y is >= 55 and < 136)
            for (int i = 0; i < Model.TabCount; i++)
                if (TabRect(i).Has(x, y)) return new(CommunityPart.Tab, i);
        if (Bar.Has(x, y)) return new(CommunityPart.Bar);
        if (Scroll.Last > 0)
            switch (Scroll.PartAt(x, y))
            {
                case ScrollPart.Up: return new(CommunityPart.ScrollUp);
                case ScrollPart.Down: return new(CommunityPart.ScrollDown);
                case ScrollPart.Thumb: return new(CommunityPart.ScrollThumb);
                case ScrollPart.Track: return new(CommunityPart.ScrollTrack);
            }
        if (!List.Has(x, y)) return new(CommunityPart.Panel);
        double inList = y - List.Y;
        int at = Scroll.First + (int)(inList / RowStep);
        if (at >= Model.RowCount) return new(CommunityPart.Panel);
        return new(PartOfRow(at, at - Scroll.First, x - List.X, inList % RowStep), at);
    }

    // a button that waits for its answer takes no mouse: the row under it does
    CommunityPart PartOfRow(int at, int shown, double x, double y)
    {
        if (y >= RowHeight) return CommunityPart.Panel;
        var row = Model.Rows[at];
        if (row.Vip) return CommunityPart.Vip;
        switch (Model.Tab)
        {
            case CommunityModel.Nearby or CommunityModel.Friends:
                if (Model.CanVisit(at) && VisitRect(row.Waiting).Has(x, y)) return CommunityPart.Visit;
                if (row.Waiting && CancelRect.Has(x, y)) return Model.CanAnswer(at) ? CommunityPart.Cancel : CommunityPart.Row;
                if (!row.Waiting && TrophyRect(shown).Has(x, y)) return CommunityPart.Trophy;
                if (row.Party && PartyRect(shown).Has(x, y)) return CommunityPart.Party;
                if (ShowsFriend(row) && FriendRect(shown).Has(x, y)) return CommunityPart.Friend;
                break;
            case CommunityModel.Requests:
                if (AcceptRect.Has(x, y)) return Model.CanAnswer(at) ? CommunityPart.Accept : CommunityPart.Row;
                if (DeclineRect.Has(x, y)) return Model.CanAnswer(at) ? CommunityPart.Decline : CommunityPart.Row;
                break;
            default:
                if (MemoRect.Has(x, y)) return Model.Editing == row.Id ? CommunityPart.Input : CommunityPart.Memo;
                break;
        }
        return CommunityPart.Row;
    }

    /// <summary>What a part says while the mouse rests on it: the text's key and the place it belongs to; null for a part without one.</summary>
    public (string Key, ChatRect At, int Align)? TooltipOf(CommunityHit h)
    {
        ChatRect InRow(ChatRect r)
        {
            var (x, y) = RowAt(h.Index - Scroll.First);
            return new(x + r.X, y + r.Y, r.W, r.H);
        }
        (string, ChatRect)? tip = h.Part switch
        {
            CommunityPart.Tab => (TabTips[h.Index], TabRect(h.Index)),
            CommunityPart.Add => (Model.AddsBlocked ? "$s_tooltip_community_btn_addban" : "$s_tooltip_community_btn_addbuddy", Add),
            CommunityPart.Visit => ("$s_tooltip_community_btn_homevisit", InRow(VisitRect(Model.Rows[h.Index].Waiting))),
            CommunityPart.Cancel => ("$s_tooltip_community_btn_cancel_buddy", InRow(CancelRect)),
            CommunityPart.Accept => ("$s_tooltip_community_btn_admit_buddy", InRow(AcceptRect)),
            CommunityPart.Decline => ("$s_tooltip_community_btn_deny_buddy", InRow(DeclineRect)),
            CommunityPart.Memo => ("$s_tooltip_community_edit_banmemo", InRow(MemoRect)),
            CommunityPart.Party => ("$s_tooltip_community_party", InRow(PartyRect(h.Index - Scroll.First))),
            CommunityPart.Friend => ("$s_tooltip_community_buddy", InRow(FriendRect(h.Index - Scroll.First))),
            _ => null,
        };
        return tip is var (key, at) ? (key, at, h.Part == CommunityPart.Memo ? BesideAlign : AboveAlign) : null;
    }

    // a tooltip begins over its button's left edge; the long one of the note stands right of it
    const int AboveAlign = 5, BesideAlign = 4;

    static readonly string[] TabTips =
    {
        "$s_tooltip_community_tab_player", "$s_tooltip_community_tab_list", "$s_tooltip_community_tab_recv", "$s_tooltip_community_tab_ban", "$s_tooltip_community_tab_homeblock",
    };

    // ---- what changed

    public bool Dirty => dirty != 0;
    public CommunityDirty TakeDirty() { var d = dirty; dirty = 0; return d; }
    public void MarkAll() => Mark(CommunityDirty.All);
    public void Wake() => Changed?.Invoke();

    void Mark(CommunityDirty what)
    {
        bool first = dirty == 0;
        dirty |= what;
        if (first && what != 0) Changed?.Invoke();
    }

    string hoverId, pressedId, rightId;   // whose row
    string IdAt(int row) => row < Model.RowCount ? Model.Rows[row].Id : null;
    static bool InRows(CommunityPart p) => p is >= CommunityPart.Row and <= CommunityPart.Input;

    void OnModel(CommunityChange what)
    {
        if ((what & CommunityChange.Rows) != 0)
        {
            Scroll.SetRows(Model.RowCount, ShownRows);
            PlaceField();      // the row with the typed note may stand elsewhere now
            Mark(CommunityDirty.Rows | CommunityDirty.Scroll | CommunityDirty.Trophies);
            // another row may be under the mouse now: what was pressed on the one before does not act on it
            if (InRows(Hover.Part) && IdAt(Hover.Index) != hoverId) SetHover(default);
            if (InRows(Pressed.Part) && IdAt(Pressed.Index) != pressedId) Pressed = default;
            if (InRows(rightPressed.Part) && IdAt(rightPressed.Index) != rightId) rightPressed = default;
        }
        if ((what & CommunityChange.Memo) != 0) { PlaceField(); Mark(CommunityDirty.Memo | CommunityDirty.Rows); }
        if ((what & CommunityChange.Tabs) != 0) Mark(CommunityDirty.Tabs);
        if ((what & CommunityChange.Count) != 0) Mark(CommunityDirty.Count);
    }

    // ---- the note's field

    public void TakeField(NativeTextField field)
    {
        Model.TakeField(field);
        PlaceField();
    }

    /// <summary>Where the typed note stands in the window; empty while none is typed.</summary>
    public ChatRect FieldRect
    {
        get
        {
            int at = Model.IndexOf(Model.Editing) - Scroll.First;
            if (at < 0 || at >= ShownRows) return default;
            var (x, y) = RowAt(at);
            return new(x + MemoRect.X + 5, y + MemoRect.Y + 4, MemoRect.W - 10, MemoRect.H - 8);
        }
    }

    void PlaceField()
    {
        if (Model.Field == null) return;
        var r = FieldRect;
        Model.Field.Place(r.X, r.Y, r.W, r.H);
    }

    void ShowRow(int at)
    {
        if (at < Scroll.First) Scroll.MoveTo(at);
        else if (at >= Scroll.First + ShownRows) Scroll.MoveTo(at - ShownRows + 1);
    }

    // ---- the mouse

    public CommunityHit Hover { get; private set; }
    public CommunityHit Pressed { get; private set; }
    public bool Pressing => Pressed.Part != CommunityPart.None || barTaken || Scroll.Dragging || Model.Field?.Dragging == true;
    public bool Counting => Scroll.Repeating || Model.Counting;

    public void Advance(double dt)
    {
        Scroll.Advance(dt, Hover == Pressed);
        Model.Advance(dt);
    }

    static CommunityDirty LayerOf(CommunityPart p) => p switch
    {
        CommunityPart.None or CommunityPart.Panel or CommunityPart.Bar => 0,
        CommunityPart.Close or CommunityPart.Add => CommunityDirty.Frame,
        CommunityPart.Tab => CommunityDirty.Tabs,
        CommunityPart.ScrollUp or CommunityPart.ScrollDown or CommunityPart.ScrollThumb or CommunityPart.ScrollTrack => CommunityDirty.Scroll,
        CommunityPart.Trophy => CommunityDirty.Trophies,
        CommunityPart.Row or CommunityPart.Party or CommunityPart.Friend => 0,
        _ => CommunityDirty.Rows,
    };

    void SetHover(CommunityHit h)
    {
        if (h == Hover) return;
        var from = Hover;
        Mark(LayerOf(from.Part) | LayerOf(h.Part));
        Hover = h;
        hoverId = InRows(h.Part) ? IdAt(h.Index) : null;
        Hovered?.Invoke(from, h);
    }

    void SetPressed(CommunityHit h)
    {
        if (h == Pressed) return;
        Mark(LayerOf(Pressed.Part) | LayerOf(h.Part));
        Pressed = h;
        pressedId = InRows(h.Part) ? IdAt(h.Index) : null;
    }

    /// <summary>A button's look: 0 up, 1 over, 2 down.</summary>
    public int StateOf(CommunityPart part, int index = 0) =>
        Hover != new CommunityHit(part, index) ? 0 : Pressed == Hover ? 2 : 1;

    public void MouseMove(double x, double y)
    {
        if (Model.Field is { Dragging: true } field) { field.Drag(x - FieldRect.X); return; }
        if (Scroll.Dragging) { Scroll.Drag(y); return; }
        SetHover(HitTest(x, y));
    }

    public void MouseGone()
    {
        SetHover(default);
        EndPress();
    }

    void EndPress()
    {
        if (barTaken) { barTaken = false; WindowDrop?.Invoke(); }
        Scroll.Release();
        Model.Field?.Release();
        SetPressed(default);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (CommunityPart.None, "no part"), (CommunityPart.Panel, "the window's picture"), (CommunityPart.Bar, "the title bar"), (CommunityPart.ScrollTrack, "a scroll bar's track"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y).Part is var p && Enabled(p) ? PartSounds[(int)p] : null;

    /// <summary>An arrow rests at its end of the list.</summary>
    bool Enabled(CommunityPart p) => p switch
    {
        CommunityPart.ScrollUp => Scroll.First > 0,
        CommunityPart.ScrollDown => Scroll.First < Scroll.Last,
        _ => true,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        if (Hover.Part != CommunityPart.Input) Model.FinishMemo();
        SetPressed(Hover);
        switch (Hover.Part)
        {
            case CommunityPart.Bar: barTaken = true; WindowDrag?.Invoke(); break;
            case CommunityPart.ScrollUp: Scroll.Press(ScrollPart.Up, y); break;
            case CommunityPart.ScrollDown: Scroll.Press(ScrollPart.Down, y); break;
            case CommunityPart.ScrollThumb: Scroll.Press(ScrollPart.Thumb, y); break;
            case CommunityPart.ScrollTrack: Scroll.Press(ScrollPart.Track, y); break;
            case CommunityPart.Input: Model.Field?.Press(x - FieldRect.X, Shift?.Invoke() == true, (uint)Environment.TickCount); break;
        }
    }

    public void PressedOutside()
    {
        Model.FinishMemo();
        EndPress();
    }

    public void MouseUp(double x, double y, bool shift = false)
    {
        var from = Pressed;
        EndPress();
        MouseMove(x, y);
        if (from.Part != CommunityPart.None && Hover == from) Click(from);
    }

    void Click(CommunityHit on)
    {
        switch (on.Part)
        {
            case CommunityPart.Close: CloseAsked?.Invoke(); break;
            case CommunityPart.Tab: Model.PickTab(on.Index); break;
            case CommunityPart.Add: Model.AskPerson(); break;
            case CommunityPart.Vip: Model.OpenVip(); break;
            case CommunityPart.Visit: Model.Visit(on.Index); break;
            case CommunityPart.Cancel: Model.Cancel(on.Index); break;
            case CommunityPart.Accept: Model.Accept(on.Index); break;
            case CommunityPart.Decline: Model.Decline(on.Index); break;
            case CommunityPart.Memo: Model.EditMemo(Model.Rows[on.Index].Id, false); break;
        }
    }

    public Action CloseAsked;

    /// <summary>The right button opens the player's menu from any place of a row that is no button.</summary>
    public bool HasMenu(CommunityPart part) => Model.HasMenus
        && part is CommunityPart.Row or CommunityPart.Trophy or CommunityPart.Party or CommunityPart.Friend or CommunityPart.Memo;

    void Menu(int row, double x, double y)
    {
        var (sx, sy) = ToStage?.Invoke(x, y) ?? (x, y);
        Model.Menu(row, sx, sy);
    }

    public void RightDown(double x, double y) { MouseMove(x, y); rightPressed = Hover; rightId = hoverId; }

    public void RightUp(double x, double y)
    {
        var from = rightPressed;
        rightPressed = default;
        MouseMove(x, y);
        if (Hover == from && rightId == hoverId && HasMenu(from.Part)) Menu(from.Index, x, y);
    }

    public bool Wheel(double x, double y, int steps)
    {
        if (!List.Has(x, y) && !ScrollRect.Has(x, y)) return false;
        Scroll.Wheel(steps);
        MouseMove(x, y);
        return true;
    }
}
