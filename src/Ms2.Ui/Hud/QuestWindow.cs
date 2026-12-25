using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>What the mouse can be on in the quest journal. The three buttons come first, then the indicator options, which lie over the rest.</summary>
public enum QuestSpot
{
    None, Close, WebGuide, Settings,
    SettingBox, SettingOk, Panel,
    Body, DragBar, Tab, SubTab, Filter, Search, SearchButton, Row, Check, ListUp, ListDown, ListThumb, ListTrack,
    Goal, Reward, Link, Detail, DetailUp, DetailDown, DetailThumb, DetailTrack, Action,
}

/// <summary>A part and which one of its kind (the tab, the row, the slot, the button; for a link the text it is in).</summary>
public readonly record struct QuestHit(QuestSpot Part, int Index = 0)
{
    public static readonly QuestHit None = new(QuestSpot.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(QuestHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>
/// The quest journal drawn without its movie, in the original's layout: where its parts are, and what the mouse does to them
/// (<see cref="QuestWindowState"/> holds what they show). It has no engine reference: the canvas reads it,
/// <see cref="QuestWindowHost"/> feeds it. The numbers are the window's places at its layout's own size (the player's file, symbol
/// qd_dialog_body) and those measured on the running window for the detail pane, whose parts stand under each other.
/// </summary>
public sealed partial class QuestWindow : QuestWindowState, IDrawnWindow
{
    public const double Width = 1046, Height = 665, BarHeight = 54;
    public const double TabX = 12, TabY = 64, TabWidth = 125, TabStep = 126, TabHeight = 32;
    public const double SubX = 14, SubY = 104, SubWidth = 137, SubStep = 31;
    public const double FilterX = 538, FilterY = 102, FilterSize = 22, FilterTextEnd = 534;
    /// <summary>The search field, between the list's left edge and the filter's text, halfway down the filter's row; its text's corner in
    /// it, and the button at its end: a magnifier, or a cross while the field has a text.</summary>
    public const double SearchX = ListX, SearchWidth = 180, SearchHeight = 30, SearchY = FilterY + (FilterSize - SearchHeight) / 2;
    public const double SearchTextX = 7, SearchTextY = 7, SearchButtonWidth = 24, SearchButtonHeight = 25, SearchButtonX = SearchX + SearchWidth - SearchButtonWidth - 3,
        SearchButtonY = SearchY + 3;
    /// <summary>Where the filter's text can begin.</summary>
    public const double FilterTextX = SearchX + SearchWidth + 6;
    public const double ListX = 155, ListY = 130, RowWidth = 379, RowHeight = 32;
    public const int ShownRows = 15;
    public const double CheckX = 14, CheckY = 5, CheckSize = 22;
    public const double ListBarX = 537, ListBarY = 132, ListBarWidth = 24, ListArrow = 25, ListTrack = 427, ListThumb = 213.5;
    public const double PaperX = 571, PaperY = 99, HeadX = 586, HeadY = 119;
    /// <summary>The part of the detail pane that shows, higher for a quest without buttons, and its content's corner.</summary>
    public const double ViewX = 598, ViewY = 200, ViewWidth = 382, ActiveView = 370, WholeView = 408, ContentX = 600, ContentY = 201;
    public const double StoryWidth = 370, GoalWidth = 327, BlockX = 3, BlockInset = 19, BlockWidth = 365;
    public const double DetailBarX = 982, DetailBarWidth = 22, DetailArrow = 22, ActiveThumb = 163, WholeThumb = 182;
    /// <summary>What an arrow or a notch moves the detail pane by; its content has as much room again at its end.</summary>
    public const int DetailStep = 25;
    public const double SlotSize = 60;
    public const double ActionY = 578, ActionWidth = 106, ActionStep = 111, ActionHeight = 42, ActionMiddle = 797;
    public const double PanelX = 783, PanelY = 88, PanelWidth = 252, PanelHeight = 154, BoxX = 793, BoxY = 100, BoxStep = 30, BoxWidth = 230, BoxHeight = 31, BoxInset = 4;
    const double OkX = 874, OkY = 200, OkWidth = 70, OkHeight = 31;
    // the detail pane's blocks: under a text field, from block to block, from a block's top to its content, around the content
    const double UnderStory = 23, UnderBlock = 28, Head = 25, GoalsTop = 37, RewardsTop = 39, GoalsFrame = 24, RewardsFrame = 28;
    const double FieldFrame = 5, UnderGoal = 6, UnderSlot = 10, LeastGoal = 24;
    const int TooltipAlign = 1, RowTooltipAlign = 5, TooltipMs = 60000;
    /// <summary>The widest name a row shows whole.</summary>
    const double NameRoom = 295;

    /// <summary>How high a text (html) of the detail pane is drawn in a width: the story, or a goal. The canvas sets it.</summary>
    public Func<bool, string, double> TextHeight = static (_, text) => text.Length == 0 ? 0 : 19;
    /// <summary>The address of the link at a place of a text's field (-1 the story, else the goal), null for none.</summary>
    public Func<int, double, double, string> LinkAt;
    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<QuestHit, QuestHit> Hovered;
    public Action WindowDrag, WindowDrop;
    public Action Changed { get; set; }

    public override (double Width, double Height) CentredSize => (1045.94, 670.9);

    public readonly ListScroll List = new() { MinThumb = ListThumb, MaxThumb = ListThumb };
    public readonly ListScroll Content = new() { Unit = DetailStep };

    public QuestWindow()
    {
        List.Place(ListBarX, ListBarY, ListBarWidth, ListArrow, ListTrack);
        List.ScrollSpeed = Content.ScrollSpeed = () => ScrollSpeed?.Invoke() ?? Ms2.Formats.Options.UiScrollOptions.DefaultStep;
        List.Moved = () => { MarkRows(AllRows); Mark(QuestDirty.ListBar); };
        Content.Moved = () => Mark(QuestDirty.DetailPlace);
        PlaceContent();
    }

    // ---- what is dirty

    const uint AllRows = (1u << ShownRows) - 1;
    QuestDirty dirty = QuestDirty.All;
    uint rowDirty = AllRows;

    protected override void Mark(QuestDirty what)
    {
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

    void MarkRow(int row) { row -= List.First; if ((uint)row < ShownRows) MarkRows(1u << row); }

    void INativeWindow.Wake() => Changed?.Invoke();
    public bool Dirty => dirty != QuestDirty.None || rowDirty != 0;
    /// <summary>Everything is drawn again; the texts may have another size now.</summary>
    public void MarkAll() { placed = false; dirty = QuestDirty.All; rowDirty = AllRows; Changed?.Invoke(); }
    public QuestDirty TakeDirty() { var d = dirty; dirty = QuestDirty.None; return d; }
    /// <summary>The shown rows to draw again, a bit for each place from the top.</summary>
    public uint TakeRows() { uint r = rowDirty; rowDirty = 0; return r; }

    // ---- the list

    protected override void RowsChanged()
    {
        KeepPress();
        List.SetRows(RowCount, ShownRows);
        MarkRows(AllRows);
        Mark(QuestDirty.ListBar);
        var over = hover;
        Moved();
        // another quest can stand under the mouse now
        if (hover == over && hover.Part is (QuestSpot.Row or QuestSpot.Check)) Hovered?.Invoke(over, over);
    }
    protected override void RowChanged(int row) => MarkRow(row);
    protected override void ScrollTo(int row) { List.MoveTo(row); Moved(); }
    protected override int ListPlace { get => List.First; set => ScrollTo(value); }

    // ---- the detail pane's content

    bool placed;
    double storyHeight, goalsY = -1, goalsHeight, rewardsY = -1;
    readonly List<(double Y, double Height, double Slot)> goalPlaces = new();

    /// <summary>The height of the story's field, and of what stands in the pane.</summary>
    public double StoryHeight { get { Place(); return storyHeight; } }
    public double ContentHeight { get; private set; }
    /// <summary>The tops of the goals' and the rewards' blocks under the content's, -1 for one that does not show; the height of their grounds.</summary>
    public double GoalsY { get { Place(); return goalsY; } }
    public double RewardsY { get { Place(); return rewardsY; } }
    public double GoalsGround { get { Place(); return goalsHeight + GoalsFrame; } }
    public double RewardsGround => Rewards.Height + RewardsFrame;
    /// <summary>The corners of the goals' and rewards' content from the content's, the first when their block shows.</summary>
    public (double X, double Y) GoalsCorner => (BlockX + BlockInset, GoalsY + GoalsTop);
    public (double X, double Y) RewardsCorner => (BlockX + BlockInset, RewardsY + RewardsTop);
    /// <summary>A goal's field and its item's slot (-1: none), under the goals' corner.</summary>
    public (double Y, double Height, double Slot) GoalPlace(int goal) { Place(); return goalPlaces[goal]; }
    public double View => InProgress ? ActiveView : WholeView;

    protected override void DetailChanged()
    {
        placed = false;
        KeepPress();
        Content.MoveTo(0);
        Place();
        var over = hover;
        Moved();
        // another quest's slot or button can stand under the mouse now
        if (hover == over && hover.Part is QuestSpot.Goal or QuestSpot.Reward or QuestSpot.Action) Hovered?.Invoke(over, over);
    }

    void Place()
    {
        if (placed) return;
        placed = true;
        padLinksKnown = false;
        PlaceContent();
    }

    void PlaceContent()
    {
        double y = storyHeight = TextHeight(true, Story) + FieldFrame, end = y;
        y += UnderStory;
        goalPlaces.Clear();
        (goalsY, rewardsY, goalsHeight) = (-1, -1, 0);
        if (Goals.Count > 0)
        {
            goalsY = y;
            double at = 0;
            foreach (var goal in Goals)
            {
                double height = Math.Max(LeastGoal, TextHeight(false, goal.Text) + FieldFrame), slot = -1;
                goalsHeight = at + height;
                if (goal.Binding.Length > 0) { slot = at + height + UnderGoal; goalsHeight = slot + SlotSize; }
                goalPlaces.Add((at, height, slot));
                at = goalsHeight + (slot >= 0 ? UnderSlot : UnderGoal);
            }
            end = y + Head + goalsHeight + GoalsFrame;
            y = end + UnderBlock;
        }
        if (!Rewards.Empty)
        {
            rewardsY = y;
            end = y + Head + RewardsGround;
        }
        ContentHeight = end;
        double view = View;
        Content.MinThumb = Content.MaxThumb = InProgress ? ActiveThumb : WholeThumb;
        Content.Place(DetailBarX, ViewY, DetailBarWidth, DetailArrow, view - 2 * DetailArrow);
        // the whole of a content that does not fit can be scrolled a step further than its end
        Content.SetRows(end > view ? (int)Math.Ceiling(end + DetailStep) : 0, (int)view);
        Mark(QuestDirty.DetailPlace);
    }

    // ---- places

    /// <summary>A button's place in the window.</summary>
    public static (double X, double Y, double Width, double Height) Box(QuestSpot button) => button switch
    {
        QuestSpot.Close => (1004, 16, 26, 27),
        QuestSpot.WebGuide => (942, 16, 52, 29),
        QuestSpot.Settings => (1004, 60, 28, 29),
        QuestSpot.SettingOk => (OkX, OkY, OkWidth, OkHeight),
        _ => default,
    };

    public double ActionX(int action) => ActionMiddle - (Actions.Count * ActionStep - (ActionStep - ActionWidth)) / 2 + action * ActionStep;

    static bool In(double x, double y, double left, double top, double width, double height) => x >= left && y >= top && x < left + width && y < top + height;

    static QuestSpot ListSpot(ScrollPart part) => part switch
    {
        ScrollPart.Up => QuestSpot.ListUp, ScrollPart.Down => QuestSpot.ListDown, ScrollPart.Thumb => QuestSpot.ListThumb, _ => QuestSpot.ListTrack,
    };
    static QuestSpot DetailSpot(ScrollPart part) => part switch
    {
        ScrollPart.Up => QuestSpot.DetailUp, ScrollPart.Down => QuestSpot.DetailDown, ScrollPart.Thumb => QuestSpot.DetailThumb, _ => QuestSpot.DetailTrack,
    };

    public QuestHit HitTest(double x, double y)
    {
        if (SettingsOpen && In(x, y, PanelX, PanelY, PanelWidth, PanelHeight))
        {
            if (In(x, y, OkX, OkY, OkWidth, OkHeight)) return new(QuestSpot.SettingOk);
            for (int i = 0; i < Settings; i++) if (In(x, y, BoxX, BoxY + i * BoxStep, BoxWidth, BoxHeight)) return new(QuestSpot.SettingBox, i);
            return new(QuestSpot.Panel);
        }
        if (!In(x, y, 0, 0, Width, Height)) return QuestHit.None;
        for (var b = QuestSpot.Close; b <= QuestSpot.Settings; b++)
        {
            if (b == QuestSpot.WebGuide && !Guide) continue;
            var (bx, by, bw, bh) = Box(b);
            if (In(x, y, bx, by, bw, bh)) return new(b);
        }
        if (y < BarHeight) return new(QuestSpot.DragBar);
        if (In(x, y, TabX, TabY, Tabs * TabStep, TabHeight))
        {
            int tab = (int)((x - TabX) / TabStep);
            return x - TabX - tab * TabStep < TabWidth ? new(QuestSpot.Tab, tab) : new(QuestSpot.Body);
        }
        if (In(x, y, SubX, SubY, SubWidth, SubTabs * SubStep)) return new(QuestSpot.SubTab, (int)((y - SubY) / SubStep));
        if (In(x, y, FilterX, FilterY, FilterSize, FilterSize)) return new(QuestSpot.Filter);
        if (In(x, y, SearchButtonX, SearchButtonY, SearchButtonWidth, SearchButtonHeight)) return new(QuestSpot.SearchButton);
        if (In(x, y, SearchX, SearchY, SearchWidth, SearchHeight)) return new(QuestSpot.Search);
        if (List.PartAt(x, y) is not ScrollPart.None and var bar) return new(ListSpot(bar));
        if (In(x, y, ListX, ListY, RowWidth, ShownRows * RowHeight))
        {
            int shown = (int)((y - ListY) / RowHeight), row = List.First + shown;
            if (row >= RowCount) return new(QuestSpot.Body);
            bool box = CanCheck(Row(row)) && In(x, y, ListX + CheckX, ListY + shown * RowHeight + CheckY, CheckSize, CheckSize);
            return new(box ? QuestSpot.Check : QuestSpot.Row, row);
        }
        if (Id == 0) return new(QuestSpot.Body);
        Place();
        if (Content.PartAt(x, y) is not ScrollPart.None and var part) return new(DetailSpot(part));
        if (In(x, y, ViewX, ViewY, ViewWidth, View)) return OnContent(x - ContentX, y - ContentY + Content.First);
        for (int i = 0; i < Actions.Count; i++) if (In(x, y, ActionX(i), ActionY, ActionWidth, ActionHeight)) return new(QuestSpot.Action, i);
        return new(QuestSpot.Body);
    }

    /// <summary>What lies at a place of the detail pane's content.</summary>
    QuestHit OnContent(double x, double y)
    {
        if (In(x, y, 0, 0, StoryWidth, storyHeight) && LinkAt?.Invoke(-1, x, y) != null) return new(QuestSpot.Link, -1);
        if (goalsY >= 0)
        {
            var (left, top) = GoalsCorner;
            for (int i = 0; i < goalPlaces.Count; i++)
            {
                var (at, height, slot) = goalPlaces[i];
                if (slot >= 0 && In(x, y, left, top + slot, SlotSize, SlotSize)) return new(QuestSpot.Goal, i);
                if (In(x, y, left, top + at, GoalWidth, height) && LinkAt?.Invoke(i, x - left, y - top - at) != null) return new(QuestSpot.Link, i);
            }
        }
        if (rewardsY >= 0)
        {
            var (left, top) = RewardsCorner;
            if (Rewards.SlotAt(x - left, y - top) is >= 0 and var slot) return new(QuestSpot.Reward, slot);
        }
        return new(QuestSpot.Detail);
    }

    /// <summary>The address of the link the mouse is on, null for none.</summary>
    string LinkUnderMouse(int text)
    {
        double x = mouseX - ContentX, y = mouseY - ContentY + Content.First;
        if (text < 0) return LinkAt?.Invoke(-1, x, y);
        var (left, top) = GoalsCorner;
        return (uint)text < (uint)goalPlaces.Count ? LinkAt?.Invoke(text, x - left, y - top - goalPlaces[text].Y) : null;
    }

    /// <summary>The binding of a slot, null for another part.</summary>
    public string Binding(QuestHit h) => h.Part switch
    {
        QuestSpot.Goal when (uint)h.Index < (uint)Goals.Count => Goals[h.Index].Binding,
        QuestSpot.Reward when (uint)h.Index < (uint)Rewards.Slots.Count => Rewards.Slots[h.Index],
        _ => null,
    };

    /// <summary>A slot's corner in the window.</summary>
    public (double X, double Y) SlotPlace(QuestHit h)
    {
        var (left, top) = h.Part == QuestSpot.Goal ? GoalsCorner : RewardsCorner;
        var (x, y) = h.Part == QuestSpot.Goal ? (0, goalPlaces[h.Index].Slot) : Rewards.SlotPlace(h.Index);
        return (ContentX + left + x, ContentY + top + y - Content.First);
    }

    // ---- the mouse

    QuestHit hover = QuestHit.None, pressed = QuestHit.None;
    double mouseX, mouseY;
    bool barTaken;
    public QuestHit Hover => hover;
    public QuestHit Pressed => pressed;
    public bool Pressing => pressed.Part != QuestSpot.None;
    public bool Counting => List.Repeating || Content.Repeating;

    static QuestDirty PartDirty(QuestHit h) => h.Part switch
    {
        QuestSpot.Close or QuestSpot.WebGuide or QuestSpot.Settings => QuestDirty.Buttons,
        QuestSpot.SettingBox or QuestSpot.SettingOk => QuestDirty.Panel,
        QuestSpot.Tab => QuestDirty.Tabs,
        QuestSpot.SubTab => QuestDirty.SubTabs,
        QuestSpot.Filter => QuestDirty.Filter,
        QuestSpot.Search or QuestSpot.SearchButton => QuestDirty.Search,
        >= QuestSpot.ListUp and <= QuestSpot.ListTrack => QuestDirty.ListBar,
        QuestSpot.Goal or QuestSpot.Reward => QuestDirty.Motion,
        >= QuestSpot.DetailUp and <= QuestSpot.DetailTrack => QuestDirty.DetailPlace,
        QuestSpot.Action => QuestDirty.Actions,
        _ => QuestDirty.None,
    };

    void MarkPart(QuestHit h)
    {
        Mark(PartDirty(h));
        if (h.Part is QuestSpot.Row or QuestSpot.Check) MarkRow(h.Index);
    }

    protected override void Moved() { if (hover.Part != QuestSpot.None) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(QuestHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        MarkPart(from);
        MarkPart(to);
        Hovered?.Invoke(from, to);
    }

    void SetPressed(QuestHit to)
    {
        if (to == pressed) return;
        MarkPart(pressed);
        MarkPart(to);
        pressed = to;
    }

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (List.Dragging) { List.Drag(y); return; }
        if (Content.Dragging) { Content.Drag(y); return; }
        SetHover(HitTest(x, y));
    }

    // what the pressed part stood for when the button went down: a quest or chapter, and a button's callback
    uint pressedId;
    int pressedChapter;
    string pressedCallback;

    void Meaning(QuestHit h, out uint id, out int chapter, out string callback)
    {
        (id, chapter, callback) = (0, 0, null);
        if (h.Part is QuestSpot.Row or QuestSpot.Check)
        {
            if ((uint)h.Index < (uint)RowCount) (id, chapter) = (Row(h.Index).Id, Row(h.Index).Chapter);
        }
        else if (h.Part >= QuestSpot.Goal)
        {
            id = Id;
            if (h.Part == QuestSpot.Action && (uint)h.Index < (uint)Actions.Count) callback = Actions[h.Index].Callback;
        }
    }

    /// <summary>A press is for what it began on: when the server's answer puts another quest or button in its place, it ends.</summary>
    void KeepPress()
    {
        if (!Pressing) return;
        Meaning(pressed, out uint id, out int chapter, out string callback);
        if (id != pressedId || chapter != pressedChapter || callback != pressedCallback) LetGo();
    }

    void LetGo()
    {
        SetPressed(QuestHit.None);
        List.Release();
        Content.Release();
        if (!barTaken) return;
        barTaken = false;
        WindowDrop?.Invoke();
    }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone() { SetHover(QuestHit.None); LetGo(); }

    public void PressedOutside() { }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (QuestSpot.None, "no part"), (QuestSpot.Panel, "the options' picture"), (QuestSpot.Body, "the window's picture"), (QuestSpot.DragBar, "the title bar"),
        (QuestSpot.ListTrack, "a scroll bar's track"), (QuestSpot.DetailTrack, "a scroll bar's track"), (QuestSpot.Detail, "the pane's text"),
        (QuestSpot.Search, "a text field"), (QuestSpot.Goal, "an item's slot"), (QuestSpot.Reward, "an item's slot"), (QuestSpot.Link, "a link in a text"));
    public PressSounds Sounds => PartSounds;
    /// <summary>A quest clicks, a heading that folds its quests is silent, as in the movie.</summary>
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) && (h.Part != QuestSpot.Row || Row(h.Index).Renderer == QuestRow) ? PartSounds[(int)h.Part] : null;

    /// <summary>The part takes a press: a bar's arrow does not at its end.</summary>
    public bool Enabled(QuestHit h) => h.Part switch
    {
        QuestSpot.ListUp => List.First > 0,
        QuestSpot.ListDown => List.First < List.Last,
        QuestSpot.DetailUp => Content.First > 0,
        QuestSpot.DetailDown => Content.First < Content.Last,
        _ => true,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        SetPressed(hover);
        Meaning(pressed, out pressedId, out pressedChapter, out pressedCallback);
        switch (hover.Part)
        {
            case QuestSpot.Search: if (!SearchFocused) SearchFocus?.Invoke(true); break;
            case QuestSpot.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case QuestSpot.ListUp: List.Press(ScrollPart.Up, y); break;
            case QuestSpot.ListDown: List.Press(ScrollPart.Down, y); break;
            case QuestSpot.ListThumb: List.Press(ScrollPart.Thumb, y); break;
            case QuestSpot.ListTrack: List.Press(ScrollPart.Track, y); break;
            case QuestSpot.DetailUp: Content.Press(ScrollPart.Up, y); break;
            case QuestSpot.DetailDown: Content.Press(ScrollPart.Down, y); break;
            case QuestSpot.DetailThumb: Content.Press(ScrollPart.Thumb, y); break;
            case QuestSpot.DetailTrack: Content.Press(ScrollPart.Track, y); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        LetGo();
        MouseMove(x, y);
        if (from.Part == QuestSpot.None || hover != from) return;
        Click(from, from.Part == QuestSpot.Link ? LinkUnderMouse(from.Index) : null);
    }

    void Click(QuestHit from, string link)
    {
        switch (from.Part)
        {
            case QuestSpot.Close: CloseAsked?.Invoke(); break;
            case QuestSpot.WebGuide: GuideAsked?.Invoke(); break;
            case QuestSpot.Settings: ToggleSettings(); break;
            case QuestSpot.SettingBox: PickSetting(from.Index); break;
            case QuestSpot.SettingOk: SaveSettings(); break;
            case QuestSpot.Tab: PickTab(from.Index); break;
            case QuestSpot.SubTab: PickSubTab(from.Index); break;
            case QuestSpot.Filter: PickFilter(); break;
            case QuestSpot.SearchButton:
                if (SearchText.Length > 0) ClearSearch();
                SearchFocus?.Invoke(true);
                break;
            case QuestSpot.Row: PickRow(from.Index); break;
            case QuestSpot.Check: PickCheck(from.Index); break;
            case QuestSpot.Action: PickAction(from.Index); break;
            case QuestSpot.Link: if (link is { Length: > 0 }) LinkAsked?.Invoke(link); break;
        }
    }

    // the right button does nothing here; one pressed beside the window is told as let go at (-1, -1)
    public void RightDown(double x, double y) { }
    public void RightUp(double x, double y) { }

    /// <summary>What the wheel moves at a place, null for nothing: the list or the detail pane, each with its bar. The indicator
    /// options lie over them.</summary>
    ListScroll Under(double x, double y) =>
        SettingsOpen && In(x, y, PanelX, PanelY, PanelWidth, PanelHeight) ? null
        : In(x, y, ListX, ListY, ListBarX + ListBarWidth - ListX, ShownRows * RowHeight) ? List
        : Id != 0 && In(x, y, ViewX, ViewY, DetailBarX + DetailBarWidth - ViewX, View) ? Content : null;

    /// <summary>How far one step of the wheel moves what lies at a place, 0 where nothing is to scroll.</summary>
    public double WheelRow(double x, double y) => Under(x, y) is not { Last: > 0 } bar ? 0 : bar == List ? RowHeight : DetailStep;

    /// <summary>The wheel moves the list a row for each step, or the detail pane its own step.</summary>
    public bool Wheel(double x, double y, int steps)
    {
        if (Under(x, y) is not { } bar) return false;
        bar.Wheel(steps);
        MouseMove(x, y);
        return true;
    }

    /// <summary>Lets <paramref name="dt"/> seconds pass for a held arrow.</summary>
    public void Advance(double dt)
    {
        if (!Counting) return;
        List.Advance(dt, hover == pressed);
        Content.Advance(dt, hover == pressed);
    }

    // ---- tooltips

    /// <summary>How wide a quest's name is in its row; unknown without fonts.</summary>
    public Func<string, double> NameWidth;

    /// <summary>The text a part explains itself with: a quest whose name its row cuts has the whole of it. Null for a part without
    /// one (a slot's comes from the controller).</summary>
    public string TooltipText(QuestHit h) => h.Part switch
    {
        QuestSpot.SettingBox => SettingTooltip(h.Index),
        QuestSpot.Action => Actions[h.Index].Tooltip,
        QuestSpot.Row or QuestSpot.Check when Row(h.Index) is var n && n.Renderer == QuestRow && NameWidth?.Invoke(n.Label) > NameRoom => n.Label,
        _ => null,
    };

    /// <summary>The part a text tooltip stands at, on which side of it, and how long it stays when that is not left to the layer.</summary>
    public (double X, double Y, double Width, double Height, int Align, int? StayMs) TooltipPlace(QuestHit h) => h.Part switch
    {
        QuestSpot.SettingBox => (BoxX, BoxY + BoxInset + h.Index * BoxStep, BoxWidth, BoxHeight, TooltipAlign, TooltipMs),
        QuestSpot.Action => (ActionX(h.Index), ActionY, ActionWidth, ActionHeight, TooltipAlign, TooltipMs),
        _ => (ListX, ListY + (h.Index - List.First) * RowHeight, RowWidth, RowHeight, RowTooltipAlign, null),
    };
}
