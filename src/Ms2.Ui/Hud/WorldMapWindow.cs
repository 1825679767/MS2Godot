namespace Ms2.Ui.Hud;

/// <summary>What the mouse can be on in the world map. The first ones lie over the map.</summary>
public enum WorldMapSpot
{
    None, Close, Filter, FilterOk, Panel, Settings, Mode, Locate, MissionToggle, RewardPrev, RewardNext, RewardTake, RewardSlot, MissionPanel, Attack, Fortress,
    Map, DragBar, World, Island, Tickets, Search, SearchButton, Row, RowButton, ListThumb, ListTrack, Body,
}

/// <summary>A part, which one of its kind (the tab, the row; on the map the field's place in the list, -1 beside all) and the field's mark.</summary>
public readonly record struct WorldMapHit(WorldMapSpot Part, int Index = 0, MapMark Mark = MapMark.None)
{
    public static readonly WorldMapHit None = new(WorldMapSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(WorldMapHit o) => Part == o.Part && Index == o.Index && Mark == o.Mark;
    public override int GetHashCode() => (int)Part << 24 ^ (int)Mark << 16 ^ Index;
}

/// <summary>
/// The world map for the mouse, in the original's layout: where its parts are, and what the mouse does to them
/// (<see cref="WorldMapState"/> holds what they show). It has no engine reference: the canvas reads it, <see cref="WorldMapWindowHost"/>
/// feeds it. The numbers are the window's places at its layout's own size, measured on the running window.
/// </summary>
public sealed partial class WorldMapWindow : WorldMapState, IDrawnWindow
{
    public const double Width = 1699, Height = 993, BarHeight = 60;
    public const double CloseX = 1659, CloseY = 15.5, CloseSize = 28;
    public const double WorldX = 12, WorldY = 62, WorldWidth = 288, WorldHeight = 55;
    public const double TabX = 17, TabY = 120, TabWidth = 196, TabStep = 197, TabHeight = 42;
    public const double TicketX = 1278, TicketY = 67, TicketWidth = 400, TicketHeight = 45;
    public const double ModeY = 173, ModeWidth = 159.9, ModeHeight = 47, FirstMode = 294;
    public const double SettingsX = 1239, SettingsY = 183, SettingsWidth = 28, SettingsHeight = 29;
    public const double PanelX = 1023.5, PanelY = 222, PanelWidth = 252, PanelHeight = 124, FilterX = PanelX + 5, FilterY = PanelY + 16, FilterStep = 33.1,
        FilterWidth = 237, FilterHeight = 35, OkX = PanelX + 91, OkY = PanelY + 82, OkWidth = 70, OkHeight = 31;
    public const double LocateX = 1240.33, LocateY = 228, LocateWidth = 25, LocateHeight = 33;
    public const double MissionX = 27, MissionY = 172, MissionWidth = 236, MissionHeight = 382;
    public const double ToggleX = MissionX + 55.5, ToggleY = MissionY + 191, ToggleWidth = 125, ToggleHeight = 42;
    public const double PrevX = MissionX + 49, NextX = MissionX + 151, PageY = MissionY + 286, PageSize = 36;
    public const double SlotX = MissionX + 88, SlotY = MissionY + 274, SlotSize = 60;
    public const double TakeX = MissionX + 28, TakeY = MissionY + 339, TakeWidth = 180, TakeHeight = 31;
    public const double AttackX = 488.5, AttackY = 878, AttackWidth = 322, AttackHeight = 80;
    public const double FortressX = 26, FortressY = 866, FortressWidth = 119, FortressHeight = 103;
    public const double SearchX = 1291, SearchY = 173, SearchWidth = 381, SearchHeight = 30, SearchTextX = 1296, SearchTextY = 178, SearchTextWidth = 347,
        SearchButtonX = 1646, SearchButtonY = 176, SearchButtonWidth = 24, SearchButtonHeight = 25;
    public const double ListX = 1283, ListY = 213, ListWidth = 381, ListHeight = 761, RowHeight = 30, RowButtonX = 352, RowButtonWidth = 28.8, RowButtonHeight = 25.8;
    public const int ShownRows = 25;
    public const double ListBarX = 1665, ListBarY = 216, ListBarWidth = 15, ListTrack = 755, ListThumb = 30;
    /// <summary>A press that moves this far takes the map with it; a shorter one is a click.</summary>
    public const double DragFrom = 4;
    const int TooltipAbove = 1, TooltipRow = 5, TooltipMs = 60000;

    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<WorldMapHit, WorldMapHit> Hovered;
    public Action WindowDrag, WindowDrop;
    public Action Changed { get; set; }
    /// <summary>Milliseconds, for a second click.</summary>
    public Func<long> Clock = static () => Environment.TickCount64;

    /// <summary>The title's sign stands ten units over the window, and the original counts it.</summary>
    public override (double Width, double Height) CentredSize => (1699.09, Height + SignHeight);
    const double SignHeight = 10.06;

    /// <summary>Ours: the original's window is larger than the stage of a small screen or a large interface, which hides its close
    /// button. This one is drawn smaller there, with a little of the stage around it.</summary>
    public override double Fit => fit;
    double fit = 1;
    const double FitMargin = 4;
    /// <summary><see cref="Fit"/> is another one.</summary>
    public Action Fitted;

    public override void FitTo(double stageW, double stageH)
    {
        double now = FitOn(stageW, stageH);
        if (now == fit) return;
        fit = now;
        Fitted?.Invoke();
    }

    public static double FitOn(double stageW, double stageH) =>
        stageW > 0 && stageH > 0 ? Math.Min(1, Math.Min(stageW / (Width + 2 * FitMargin), stageH / (Height + SignHeight + 2 * FitMargin))) : 1;

    public override (double X, double Y) Inside(double x, double y, double stageW, double stageH) =>
        (Math.Clamp(x, 0, Math.Max(0, stageW - Width * Fit)), Math.Clamp(y, SignHeight * Fit, Math.Max(SignHeight * Fit, stageH - Height * Fit)));

    public readonly ListScroll List = new() { MinThumb = ListThumb, MaxThumb = ListThumb };

    public WorldMapWindow()
    {
        List.Place(ListBarX, ListBarY, ListBarWidth, 0, ListTrack);
        List.Moved = () => { MarkRows(AllRows); Mark(WorldMapDirty.ListBar); };
    }

    // ---- what is dirty

    const uint AllRows = (1u << ShownRows) - 1;
    WorldMapDirty dirty = WorldMapDirty.All;
    uint rowDirty = AllRows;

    protected override void Mark(WorldMapDirty what)
    {
        if ((what & WorldMapDirty.List) != 0) rowDirty = AllRows;
        if (what == 0) return;
        bool first = !Dirty;
        dirty |= what;
        if (first) Changed?.Invoke();
    }

    void MarkRows(uint which)
    {
        if (which == 0) return;
        bool first = !Dirty;
        rowDirty |= which;
        if (first) Changed?.Invoke();
    }

    void INativeWindow.Wake() => Changed?.Invoke();
    public bool Dirty => dirty != WorldMapDirty.None || rowDirty != 0;
    public void MarkAll() { dirty = WorldMapDirty.All; rowDirty = AllRows; Changed?.Invoke(); }
    public WorldMapDirty TakeDirty() { var d = dirty; dirty = WorldMapDirty.None; return d; }
    /// <summary>The shown rows to draw again, a bit for each place from the top.</summary>
    public uint TakeRows() { uint r = rowDirty; rowDirty = 0; return r; }

    protected override void RowsChanged()
    {
        if (pressed.Part is WorldMapSpot.Row or WorldMapSpot.RowButton or WorldMapSpot.ListThumb) LetGo();
        List.SetRows(Rows.Count, ShownRows);
        List.MoveTo(0);
    }

    // ---- the parts

    static bool In(double x, double y, double left, double top, double width, double height) => x >= left && y >= top && x < left + width && y < top + height;

    public bool SearchShown => !MissionMode;
    public bool ModesShown => !MissionMode;

    /// <summary>A part's place in the window.</summary>
    public (double X, double Y, double Width, double Height) Box(WorldMapHit h) => h.Part switch
    {
        WorldMapSpot.Close => (CloseX, CloseY, CloseSize, CloseSize),
        WorldMapSpot.Filter => (FilterX, FilterY + h.Index * FilterStep, FilterWidth, FilterHeight),
        WorldMapSpot.FilterOk => (OkX, OkY, OkWidth, OkHeight),
        WorldMapSpot.Settings => (SettingsX, SettingsY, SettingsWidth, SettingsHeight),
        WorldMapSpot.Mode => (FirstMode + h.Index * ModeWidth, ModeY, 150, ModeHeight),
        WorldMapSpot.Locate => (LocateX, LocateY, LocateWidth, LocateHeight),
        WorldMapSpot.MissionToggle => (ToggleX, ToggleY, ToggleWidth, ToggleHeight),
        WorldMapSpot.RewardPrev => (PrevX, PageY, PageSize, PageSize),
        WorldMapSpot.RewardNext => (NextX, PageY, PageSize, PageSize),
        WorldMapSpot.RewardTake => (TakeX, TakeY, TakeWidth, TakeHeight),
        WorldMapSpot.RewardSlot => (SlotX, SlotY, SlotSize, SlotSize),
        WorldMapSpot.MissionPanel => (MissionX, MissionY, MissionWidth, MissionHeight),
        WorldMapSpot.Attack => (AttackX, AttackY, AttackWidth, AttackHeight),
        WorldMapSpot.Fortress => (FortressX, FortressY, FortressWidth, FortressHeight),
        WorldMapSpot.World => (WorldX, WorldY, WorldWidth, WorldHeight),
        WorldMapSpot.Island => (TabX + h.Index * TabStep, TabY, TabWidth, TabHeight),
        WorldMapSpot.Tickets => (TicketX, TicketY, TicketWidth, TicketHeight),
        WorldMapSpot.Search => (SearchX, SearchY, SearchWidth, SearchHeight),
        WorldMapSpot.SearchButton => (SearchButtonX, SearchButtonY, SearchButtonWidth, SearchButtonHeight),
        WorldMapSpot.Row => (ListX, ListY + (h.Index - List.First) * RowHeight, ListWidth, RowHeight),
        WorldMapSpot.RowButton => (ListX + RowButtonX, ListY + (h.Index - List.First) * RowHeight, RowButtonWidth, RowButtonHeight),
        _ => default,
    };

    bool On(double x, double y, WorldMapHit h) { var (l, t, w, d) = Box(h); return In(x, y, l, t, w, d); }

    static readonly WorldMapSpot[] OverMap = { WorldMapSpot.Settings, WorldMapSpot.Locate, WorldMapSpot.MissionToggle, WorldMapSpot.RewardPrev, WorldMapSpot.RewardNext,
        WorldMapSpot.RewardTake, WorldMapSpot.RewardSlot, WorldMapSpot.MissionPanel, WorldMapSpot.Attack, WorldMapSpot.Fortress };

    /// <summary>The part shows now.</summary>
    public bool Shows(WorldMapSpot part) => part switch
    {
        WorldMapSpot.MissionToggle or WorldMapSpot.MissionPanel => MissionsShown,
        WorldMapSpot.RewardPrev => MissionsShown && HasPrev,
        WorldMapSpot.RewardNext => MissionsShown && HasNext,
        WorldMapSpot.RewardTake or WorldMapSpot.RewardSlot => MissionsShown && RewardSlot.Length > 0,
        WorldMapSpot.Attack => Attacks >= 0,
        WorldMapSpot.Fortress => FortressShown,
        _ => true,
    };

    public WorldMapHit HitTest(double x, double y)
    {
        if (!In(x, y, 0, 0, Width, Height)) return WorldMapHit.None;
        if (SettingsOpen && In(x, y, PanelX, PanelY, PanelWidth, PanelHeight))
        {
            if (On(x, y, new(WorldMapSpot.FilterOk))) return new(WorldMapSpot.FilterOk);
            for (int i = 0; i < Filters; i++) if (On(x, y, new(WorldMapSpot.Filter, i))) return new(WorldMapSpot.Filter, i);
            return new(WorldMapSpot.Panel);
        }
        if (View.Holds(x, y))
        {
            foreach (var part in OverMap) if (Shows(part) && On(x, y, new(part))) return new(part);
            if (ModesShown) for (int i = 0; i < Modes; i++) if (On(x, y, new(WorldMapSpot.Mode, i))) return new(WorldMapSpot.Mode, i);
            var f = FieldAt(x, y, out var mark);
            // the field under the mouse shows the air taxi's sign, which reaches over its ground
            if (mark == MapMark.None && FieldOf(hover) is { } over && WorldMapMarks.OnAirTaxi(over, View.MapPoint(x, y))) return new(WorldMapSpot.Map, hover.Index, MapMark.AirTaxi);
            return f != null ? new(WorldMapSpot.Map, IndexOf(f), mark) : new(WorldMapSpot.Map, -1);
        }
        if (On(x, y, new(WorldMapSpot.Close))) return new(WorldMapSpot.Close);
        if (y < BarHeight) return new(WorldMapSpot.DragBar);
        if (On(x, y, new(WorldMapSpot.World))) return new(WorldMapSpot.World);
        if (On(x, y, new(WorldMapSpot.Tickets))) return new(WorldMapSpot.Tickets);
        for (int i = 0; i < Islands; i++) if (On(x, y, new(WorldMapSpot.Island, i))) return new(WorldMapSpot.Island, i);
        if (SearchShown)
        {
            if (On(x, y, new(WorldMapSpot.SearchButton))) return new(WorldMapSpot.SearchButton);
            if (On(x, y, new(WorldMapSpot.Search))) return new(WorldMapSpot.Search);
        }
        if (List.Last > 0 && List.PartAt(x, y) is not ScrollPart.None and var bar) return new(bar == ScrollPart.Thumb ? WorldMapSpot.ListThumb : WorldMapSpot.ListTrack);
        if (In(x, y, ListX, ListY, ListWidth, ShownRows * RowHeight))
        {
            int row = List.First + (int)((y - ListY) / RowHeight);
            if (row >= Rows.Count) return new(WorldMapSpot.Body);
            return new(Rows[row].Button != null && On(x, y, new(WorldMapSpot.RowButton, row)) ? WorldMapSpot.RowButton : WorldMapSpot.Row, row);
        }
        return new(WorldMapSpot.Body);
    }

    /// <summary>A field by its number in a hit: first those on the ground, then what flies.</summary>
    public MapField FieldOf(WorldMapHit h) => h.Part != WorldMapSpot.Map || h.Index < 0 ? null
        : h.Index < Fields.Count ? Fields[h.Index] : h.Index - Fields.Count < Flying.Count ? Flying[h.Index - Fields.Count] : null;

    int IndexOf(MapField f)
    {
        for (int i = 0; i < Fields.Count; i++) if (Fields[i] == f) return i;
        for (int i = 0; i < Flying.Count; i++) if (Flying[i] == f) return Fields.Count + i;
        return -1;
    }

    // ---- the mouse

    WorldMapHit hover = WorldMapHit.None, pressed = WorldMapHit.None;
    double mouseX, mouseY, pressX, pressY;
    bool barTaken;
    public WorldMapHit Hover => hover;
    public WorldMapHit Pressed => pressed;
    public bool Pressing => pressed.Part != WorldMapSpot.None;
    public bool Counting => Moving;

    static WorldMapDirty PartDirty(WorldMapHit h) => h.Part switch
    {
        WorldMapSpot.Close or WorldMapSpot.Settings or WorldMapSpot.Locate => WorldMapDirty.Buttons,
        WorldMapSpot.Filter or WorldMapSpot.FilterOk => WorldMapDirty.Panel,
        WorldMapSpot.Mode => WorldMapDirty.Radio,
        >= WorldMapSpot.MissionToggle and <= WorldMapSpot.MissionPanel => WorldMapDirty.Missions,
        WorldMapSpot.Fortress => WorldMapDirty.Fortress,
        WorldMapSpot.Map => WorldMapDirty.Lit,
        WorldMapSpot.World or WorldMapSpot.Island => WorldMapDirty.World,
        WorldMapSpot.Search or WorldMapSpot.SearchButton => WorldMapDirty.Search,
        WorldMapSpot.ListThumb or WorldMapSpot.ListTrack => WorldMapDirty.ListBar,
        _ => WorldMapDirty.None,
    };

    void MarkPart(WorldMapHit h)
    {
        Mark(PartDirty(h));
        if (h.Part is WorldMapSpot.Row or WorldMapSpot.RowButton && (uint)(h.Index - List.First) < ShownRows) MarkRows(1u << (h.Index - List.First));
    }

    void SetHover(WorldMapHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        MarkPart(from);
        MarkPart(to);
        Hovered?.Invoke(from, to);
    }

    void SetPressed(WorldMapHit to)
    {
        if (to == pressed) return;
        MarkPart(pressed);
        MarkPart(to);
        pressed = to;
    }

    /// <summary>What is under the resting mouse may be another part now.</summary>
    void Look() { if (!padOnField && hover.Part != WorldMapSpot.None && !View.Dragging) SetHover(HitTest(mouseX, mouseY)); }
    protected override void ViewMoved() { if (hover.Part == WorldMapSpot.Map) Look(); }
    protected override void PartsChanged() => Look();

    protected override void FieldsChanged()
    {
        // a field's number is that of another one now
        if (pressed.Part == WorldMapSpot.Map) LetGo();
        last = null;
        if (hover.Part == WorldMapSpot.Map) SetHover(new(WorldMapSpot.Map, -1));
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY, padOnField) = (x, y, false);
        if (List.Dragging) { List.Drag(y); return; }
        if (pressed.Part == WorldMapSpot.Map)
        {
            if (!View.Dragging)
            {
                if (Math.Abs(x - pressX) <= DragFrom && Math.Abs(y - pressY) <= DragFrom) return;
                View.Take(pressX, pressY);
                last = null;
                SetHover(new(WorldMapSpot.Map, -1));
            }
            View.Drag(x, y);
            return;
        }
        SetHover(HitTest(x, y));
    }

    void LetGo()
    {
        SetPressed(WorldMapHit.None);
        List.Release();
        View.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone() { padOnField = false; SetHover(WorldMapHit.None); LetGo(); }
    public void PressedOutside() { }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (WorldMapSpot.None, "no part"), (WorldMapSpot.Panel, "the settings' picture"), (WorldMapSpot.MissionPanel, "the exploration panel's picture"),
        (WorldMapSpot.RewardSlot, "an item's slot"), (WorldMapSpot.Attack, "a line that tells how many attacks are left"), (WorldMapSpot.DragBar, "the title bar"),
        (WorldMapSpot.Map, "the map; its fields and signs are heard by what they do"), (WorldMapSpot.Tickets, "the ticket count"),
        (WorldMapSpot.Search, "a text field"), (WorldMapSpot.ListTrack, "a scroll bar's track"), (WorldMapSpot.Body, "the window's picture"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    /// <summary>The part takes a press.</summary>
    public bool Enabled(WorldMapHit h) => h.Part switch
    {
        WorldMapSpot.Row => Rows[h.Index].Line == MapLine.Row,
        WorldMapSpot.RewardTake => RewardReady,
        _ => true,
    };

    public void MouseDown(double x, double y)
    {
        if (Pressing) LetGo();
        MouseMove(x, y);
        (pressX, pressY) = (x, y);
        SetPressed(hover);
        switch (hover.Part)
        {
            case WorldMapSpot.Search: if (!SearchFocused) FocusSearch(true); break;
            case WorldMapSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case WorldMapSpot.ListThumb: List.Press(ScrollPart.Thumb, y); break;
            case WorldMapSpot.ListTrack: List.Press(ScrollPart.Track, y); break;
        }
    }

    // a second click on a field calls the air taxi to it
    MapField last;
    long lastAt;
    bool lastAsked;

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        bool dragged = View.Dragging;
        LetGo();
        MouseMove(x, y);
        if (from.Part == WorldMapSpot.None || dragged) return;
        // the map moved by itself, or a sign was put beside the one that was pressed: the same field is meant
        if (hover != from && !(hover.Part == WorldMapSpot.Map && from.Part == WorldMapSpot.Map && hover.Index == from.Index && hover.Mark == from.Mark)) return;
        Click(from);
    }

    void Click(WorldMapHit from)
    {
        switch (from.Part)
        {
            case WorldMapSpot.Close: CloseAsked?.Invoke(); break;
            case WorldMapSpot.Filter: PickFilter(from.Index); break;
            case WorldMapSpot.FilterOk: SaveSettings(); break;
            case WorldMapSpot.Settings: ToggleSettings(); break;
            case WorldMapSpot.Mode: PickMode(from.Index); break;
            case WorldMapSpot.Locate: LocateAsked?.Invoke(); break;
            case WorldMapSpot.MissionToggle: ToggleMissions(); break;
            case WorldMapSpot.RewardPrev: StepReward(-1); break;
            case WorldMapSpot.RewardNext: StepReward(1); break;
            case WorldMapSpot.RewardTake: TakeReward(); break;
            case WorldMapSpot.Fortress: ToggleFortress(); break;
            case WorldMapSpot.World: PickWorld(); break;
            case WorldMapSpot.Island: PickIsland(from.Index); break;
            case WorldMapSpot.SearchButton: Search(); break;
            case WorldMapSpot.Row: PickRow(from.Index); break;
            case WorldMapSpot.RowButton: PickRowButton(from.Index); break;
            case WorldMapSpot.Map: ClickField(FieldOf(from), from.Mark); break;
        }
    }

    void ClickField(MapField f, MapMark mark)
    {
        FocusSearch(false);
        if (f == null) return;
        long now = Clock();
        if (f == last && now - lastAt <= BagWindow.DoubleClickMs) 
        {
            last = null;
            if (!lastAsked) AskAirTaxi(f);
            return;
        }
        (last, lastAt, lastAsked) = (f, now, Asks(f, mark));
        PickField(f, mark);
    }

    // the right button does nothing here; one pressed beside the window is told as let go at (-1, -1)
    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }

    /// <summary>The wheel moves the list a row for each notch, or changes the map's scale about the mouse.</summary>
    public bool Wheel(double x, double y, int notches)
    {
        if (In(x, y, ListX, ListY, ListBarX + ListBarWidth - ListX, ListHeight)) List.MoveTo(List.First - notches);
        else if (View.Holds(x, y) && HitTest(x, y).Part == WorldMapSpot.Map) View.Zoom(notches, x, y);
        else return false;
        MouseMove(x, y);
        return true;
    }

    // ---- tooltips

    /// <summary>How wide a row's text is; unknown without fonts.</summary>
    public Func<string, double> RowTextWidth;
    /// <summary>The room a row's text has.</summary>
    public const double RowRoom = 338;

    /// <summary>The text a part explains itself with, null for a part without one. The fields' come from <see cref="WorldMapTips"/>.</summary>
    public string TooltipText(WorldMapHit h) => h.Part switch
    {
        WorldMapSpot.Filter => Translate?.Invoke(h.Index == 0 ? "$s_worldmap_setting_check3_tooltip" : "$s_worldmap_setting_check4_tooltip"),
        WorldMapSpot.Locate => Place,
        WorldMapSpot.Tickets => Translate?.Invoke("$s_worldmap_tooltip_airtaxi_ticket"),
        WorldMapSpot.Row when Rows[h.Index].Line == MapLine.Row && RowTextWidth?.Invoke(Rows[h.Index].Text) > RowRoom => Rows[h.Index].Text,
        _ => null,
    };

    /// <summary>On which side of its part a text tooltip stands, and how long it stays when that is not left to the layer.</summary>
    public (int Align, int? StayMs) TooltipSide(WorldMapHit h) => h.Part is WorldMapSpot.Row ? (TooltipRow, null) : h.Part == WorldMapSpot.Tickets ? (TooltipRow, TooltipMs) : (TooltipAbove, TooltipMs);
}
