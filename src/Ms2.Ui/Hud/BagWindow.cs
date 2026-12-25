using Ms2.Avm2;
using Ms2.Formats.Options;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>What the mouse can be on in the bag window.</summary>
public enum BagPart { None, Body, DragBar, Close, Tab, Button, Slot, ScrollUp, ScrollDown, Thumb, Track, Count, Search, SearchGo, Candidate, CandidateUp, CandidateDown, CandidateThumb, CandidateTrack }

/// <summary>A part and which one of its kind (the tab, the button, the bag slot, the candidate row).</summary>
public readonly record struct BagHit(BagPart Part, int Index = 0)
{
    public static readonly BagHit None = new(BagPart.None);
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(BagHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part << 16 ^ Index;
}

/// <summary>The parts of the window whose picture changed since it was last drawn.</summary>
[Flags]
public enum BagDirty { None = 0, Tabs = 1, Buttons = 2, Scroll = 4, Texts = 8, Search = 16, Candidates = 32, Close = 64, Motion = 128, Clocks = 256, Title = 512, All = 1023 }

/// <summary>One of the bag's twelve function buttons.</summary>
public sealed class BagButton
{
    public readonly string Name, Callback, Label;
    public readonly int Column, Row;
    public bool Hidden, Enabled = true;
    public string Tooltip = "";
    /// <summary>The row it stands on once the hidden ones above it are left out.</summary>
    public int ShownRow;
    public BagButton(string name, string callback, string label, int column, int row)
    { Name = name; Callback = callback; Label = label; Column = column; Row = ShownRow = row; }
}

/// <summary>
/// The bag drawn without its movie (<see cref="BagUiMode.Native"/>): the window's state, where its parts are, and what the mouse
/// does to them. It holds no item logic: <see cref="InventoryController"/> (UIInventoryDialog, uiinventorydialog.cpp) fills it
/// through <see cref="IBagWindow"/> and gets the player's input back through <see cref="Report"/>, by the same callback names and
/// arguments as from the movie. It has no engine reference: the canvas reads it, <see cref="BagWindowHost"/> feeds it.
/// Every change marks only the parts it touches (<see cref="TakeDirty"/>, <see cref="TakeSlots"/>), so an idle bag draws nothing.
/// </summary>
public sealed partial class BagWindow : IBagWindow, IDrawnWindow
{
    public const double Width = 582, Height = 834;
    public const int Columns = 6, ShownRows = 8, ShownSlots = Columns * ShownRows;
    public const double SlotX = 161, SlotY = 100, SlotStep = 63, SlotSize = 60;
    public const double TabX = 14, TabY = 64, TabWidth = 142, TabStep = 31;
    public const double ButtonWidth = 168, ButtonHeight = 29, ButtonY = 663, ButtonStep = 40;
    public const int ButtonRows = 4;
    public const double BarWidth = 580, BarHeight = 55;
    public const double CloseX = 542, CloseY = 16, CloseWidth = 26, CloseHeight = 27;
    public const double ScrollX = 540, ScrollY = 100, ScrollWidth = 24, ScrollHeight = 503, ArrowHeight = 25, TrackHeight = ScrollHeight - 2 * ArrowHeight;
    public const double SearchX = 162, SearchY = 68, SearchWidth = 402, SearchHeight = 30, GoX = 537, GoY = 71, GoWidth = 24, GoHeight = 25;
    /// <summary>The place of the text in the search field, and the most characters it takes.</summary>
    public const double SearchTextX = 7, SearchTextY = 7;
    public const int SearchMaxChars = 31;
    public const double CandidateX = 162, CandidateY = 99, CandidateWidth = 402, CandidateHeight = 26;
    /// <summary>The names shown at once under the search field; a longer list scrolls.</summary>
    public const int ShownCandidates = 5;
    /// <summary>The scroll bar at the right of that list (always there; its arrows are off when every name shows).</summary>
    public const double CandidateBarX = CandidateX + CandidateWidth - ScrollWidth;
    /// <summary>The used and total slots of the bag (its text is drawn there and has a tooltip).</summary>
    public const double CountX = 170, CountY = 615, CountWidth = 95, CountHeight = 24;
    /// <summary>The largest thumb, and the length its size is a share of.</summary>
    const double ThumbMax = 360, ThumbTrack = 455, ThumbTop = 24;
    /// <summary>How far the pressed mouse goes on a slot, along either axis, before its item is picked up.</summary>
    public const double DragDistance = 4;
    static readonly double[] ButtonX = { 23, 208, 395 };

    /// <summary>What a press on the button of a name reports.</summary>
    internal static string CallbackOf(string button) =>
        button == "m_range" ? "onClickSort" : "onClick" + char.ToUpperInvariant(button[2]) + button[3..];

    public readonly BagButton[] Buttons =
    {
        new("m_itemEnchant", "onClickItemEnchant", "$s_inventory_item_enchant", 0, 0) { Tooltip = "$s_inventory_item_enchant_tooltip" },
        new("m_itemRemakeOption", "onClickItemRemakeOption", "$s_inventory_item_remakeoption", 0, 1) { Tooltip = "$s_inventory_item_remakeoption_tooltip" },
        new("m_itemSocketAndGem", "onClickItemSocketAndGem", "$s_inventory_item_socket_and_gemstone", 0, 2) { Tooltip = "$s_inventory_item_socket_tooltip" },
        new("m_itemMerge", "onClickItemMerge", "$s_inventory_item_merge", 0, 3) { Tooltip = "$s_inventory_item_merge_tooltip" },
        new("m_itemBreak", "onClickItemBreak", "$s_inventory_item_break", 1, 0),
        new("m_itemLock", "onClickItemLock", "$s_inventory_item_lock", 1, 1) { Tooltip = "$s_inventory_item_lock_tooltip" },
        new("m_openBank", "onClickOpenBank", "$s_inventory_open_bank", 1, 2),
        new("m_itemEnchantTransform", "onClickItemEnchantTransform", "$s_inventory_item_enchant_transform", 1, 3) { Tooltip = "$s_inventory_item_enchant_transform_tooltip" },
        new("m_slotExpand", "onClickSlotExpand", "$s_inventory_slot_expand", 2, 0),
        new("m_range", "onClickSort", "$s_inventory_range", 2, 1) { Tooltip = "$s_inventory_range_tooltip" },
        new("m_itemOption", "onClickItemOption", "$s_inventory_item_option", 2, 2) { Tooltip = "$s_inventory_get_option_tooltip" },
        new("m_unlimitedEnchant", "onClickUnlimitedEnchant", "$s_inventory_unlimited_enchant", 2, 3) { Tooltip = "$s_inventory_unlimited_enchant_tooltip" },
    };

    // what the window asks of its host
    /// <summary>A callback of the window to its controller, by the movie's callback name.</summary>
    public Action<string, object[]> Report;
    /// <summary>A tab button was selected (the controller fills the bag from it).</summary>
    public Action<int> TabSelected;
    /// <summary>The part under the mouse changed: from, to. The host shows and takes down the tooltip.</summary>
    public Action<BagHit, BagHit> Hovered;
    /// <summary>The controller filled a slot, or all of them, again.</summary>
    public Action Filled;
    /// <summary>A slot's item is picked up / the title bar is taken / it is let go.</summary>
    public Action<int> SlotDrag;
    public Action WindowDrag, WindowDrop, CloseAsked;
    /// <summary>Focus and text of the search field, which the host owns.</summary>
    public Action<bool> SearchFocus, WindowFocus;
    public Action<string> SearchTextSet;
    /// <summary>A slot's members from the controller (InvenSlot::vfunc_8's); false = no item.</summary>
    public Func<int, List<(string, object)>, bool> SlotMembers;
    /// <summary>Which item a slot holds now (its uid, 0 = none). A press, a double click and a drag are for the item they began on:
    /// the bag can change in between, and another item in that slot is not to be used, moved or destroyed for it.</summary>
    public Func<int, long> ItemAt = static _ => 0;
    /// <summary>Makes the window's objects on its host's stage and gives the dialog's entity.</summary>
    public Func<UiHost, AsObject> Opening;
    /// <summary>The scroll speed option (<see cref="UiModel.EffectiveUiScrollSpeed"/>): how fast a held arrow repeats.</summary>
    public Func<int> ScrollSpeed;
    /// <summary>Something needs drawing (once until the marks are taken).</summary>
    public Action Changed { get; set; }

    BagTab[] tabs = Array.Empty<BagTab>();
    bool[] tabNew = Array.Empty<bool>();
    int selectedTab = -1;
    BagHit hover = BagHit.None, pressed = BagHit.None;
    double pressX, pressY, thumbGrab;
    string[] candidates = Array.Empty<string>();
    BagDirty dirty = BagDirty.All;
    ulong slotDirty = ulong.MaxValue >> (64 - ShownSlots);
    readonly BagSlotLook[] looks = new BagSlotLook[ShownSlots];
    readonly List<(string, object)> members = new(48);
    readonly Dictionary<int, Cooling> cooldowns = new();
    /// <summary>One running cooldown. A class, so the dictionary is one the runtime already has compiled at the first open.</summary>
    sealed class Cooling(float remain, float total) { public float Remain = remain; public readonly float Total = total; }
    readonly List<int> ended = new();

    public BagWindow() { for (int i = 0; i < looks.Length; i++) looks[i] = new BagSlotLook(); }

    public IReadOnlyList<BagTab> Tabs => tabs;
    public int SelectedTab => selectedTab;
    public bool TabNew(int i) => i >= 0 && i < tabNew.Length && tabNew[i];
    public string Mesos { get; private set; } = "";
    public string Expand { get; private set; } = "";
    /// <summary>The names under the search field, and the first of them that shows.</summary>
    public IReadOnlyList<string> Candidates => candidates;
    public int FirstCandidate { get; private set; }
    public int CandidateRows => Math.Min(ShownCandidates, candidates.Length);
    public int LastCandidate => candidates.Length - CandidateRows;
    /// <summary>The top of the list's lower arrow, from the list's top (one row: right under the upper arrow).</summary>
    public double CandidateDownY => Math.Max(ArrowHeight, CandidateRows * CandidateHeight - ArrowHeight);
    /// <summary>The list's thumb: its height (0 when every name shows) and its top from the list's top.</summary>
    public double CandidateThumbHeight => LastCandidate == 0 ? 0 : 40;
    public double CandidateThumbY => LastCandidate == 0 ? ArrowHeight : ArrowHeight + Math.Round((CandidateDownY - ArrowHeight - CandidateThumbHeight) * FirstCandidate / LastCandidate);
    public int SlotCount { get; private set; }
    public int FirstRow { get; private set; }
    public int Rows => (SlotCount + Columns - 1) / Columns;
    public int LastRow => Math.Max(0, Rows - ShownRows);
    public BagHit Hover => hover;
    public BagHit Pressed => pressed;
    bool strayed;
    /// <summary>The part that looks pressed: until the held mouse has left it once; back on it, it looks as any part under the mouse.</summary>
    public BagHit Down => strayed ? default : pressed;
    public bool CanDrag { get; private set; } = true;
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
    /// <summary>Goes up at each play of the slot expansion effect.</summary>
    public int ExpandPlays { get; private set; }

    // ---- marks

    void Mark(BagDirty what)
    {
        bool first = dirty == BagDirty.None && slotDirty == 0;
        dirty |= what;
        if (first) Changed?.Invoke();
    }

    void MarkShown(int shown)
    {
        if (shown is < 0 or >= ShownSlots) return;
        bool first = dirty == BagDirty.None && slotDirty == 0;
        slotDirty |= 1UL << shown;
        if (first) Changed?.Invoke();
    }

    void MarkClock(int shown) { if (shown is >= 0 and < ShownSlots) Mark(BagDirty.Clocks); }

    void MarkSlots()
    {
        bool first = dirty == BagDirty.None && slotDirty == 0;
        slotDirty = ulong.MaxValue >> (64 - ShownSlots);
        if (first) Changed?.Invoke();
    }

    /// <summary>Asks for a frame without anything to draw again (time has to pass).</summary>
    public void Wake() => Changed?.Invoke();
    public bool Dirty => dirty != BagDirty.None || slotDirty != 0;
    public BagDirty TakeDirty() { var d = dirty; dirty = BagDirty.None; return d; }
    /// <summary>The shown slots (bit = place on the page) to draw again.</summary>
    public ulong TakeSlots() { var s = slotDirty; slotDirty = 0; return s; }
    /// <summary>Everything is drawn again (a new size of the screen or of its texts).</summary>
    public void MarkAll() { Mark(BagDirty.All); MarkSlots(); }

    // ---- the slots

    /// <summary>The bag slot at a place of the shown page, -1 past the bag's end.</summary>
    public int SlotAt(int shown) { int i = FirstRow * Columns + shown; return i < SlotCount ? i : -1; }
    /// <summary>The place of a slot among the shown ones, -1 when it is scrolled out.</summary>
    public int ShownOf(int slot) { int i = slot - FirstRow * Columns; return i is >= 0 and < ShownSlots && slot < SlotCount ? i : -1; }
    /// <summary>The place in the window of a shown slot.</summary>
    public (double X, double Y) SlotPlace(int shown) => (SlotLeft + shown % Columns * SlotStep, SlotTop + shown / Columns * SlotStep);
    /// <summary>The first slot's place. The client's data sets differ by a pixel here, so the drawing sets it from the layout it draws.</summary>
    public double SlotLeft { get; private set; } = SlotX;
    public double SlotTop => LastRow > 0 ? slotTop : slotTop + stillDown;
    double slotTop = SlotY, stillDown;
    /// <param name="stillDown">How much lower the slots stand while every row shows.</param>
    public void PlaceSlots(double left, double top, double stillDown = 0) => (SlotLeft, slotTop, this.stillDown) = (left, top, stillDown);

    /// <summary>Reads a shown slot from the bag again and gives what it shows (the canvas calls it for the slots it draws).</summary>
    public BagSlotLook ReadSlot(int shown)
    {
        var look = looks[shown];
        members.Clear();
        int slot = SlotAt(shown);
        look.Read(slot >= 0 && SlotMembers != null && SlotMembers(slot, members) ? members : null);
        if (slot >= 0 && look.Total > 0 && look.Remain > 0) cooldowns[slot] = new(look.Remain, look.Total);
        return look;
    }

    /// <summary>What a shown slot showed when it was last read.</summary>
    public BagSlotLook Look(int shown) => looks[shown];
    /// <summary>What a bag slot shows now, null when it is not on the page.</summary>
    public BagSlotLook LookOf(int slot) => ShownOf(slot) is >= 0 and var shown ? (slotDirty & 1UL << shown) != 0 ? ReadSlot(shown) : looks[shown] : null;

    void IBagWindow.SetSlots(int count)
    {
        SlotCount = Math.Max(0, count);
        cooldowns.Clear();
        SetFirstRow(FirstRow);
        MarkSlots();
        Mark(BagDirty.Scroll);
        var was = hover;
        Rehover();
        if (hover == was) HoverAgain(was.Index);
        Filled?.Invoke();
    }

    void IBagWindow.SlotChanged(int slot)
    {
        cooldowns.Remove(slot);
        MarkShown(ShownOf(slot));
        HoverAgain(slot);
        Filled?.Invoke();
    }

    // the tooltip of a slot that is filled again under the mouse follows what is in it now
    void HoverAgain(int slot) { if (hover.Part == BagPart.Slot && hover.Index == slot) Hovered?.Invoke(hover, hover); }

    // ---- scrolling

    public void ScrollToRow(int row) { if (SetFirstRow(row)) Rehover(); }

    bool SetFirstRow(int row)
    {
        row = Math.Clamp(row, 0, LastRow);
        if (row == FirstRow) return false;
        FirstRow = row;
        MarkSlots();
        Mark(BagDirty.Scroll);
        return true;
    }

    /// <summary>The thumb's height: the shown share of the rows, 0 when every row is shown.</summary>
    public double ThumbHeight => LastRow == 0 ? 0 : Math.Min(ThumbMax, ThumbTrack * ShownRows / Rows);
    /// <summary>The thumb's top in the window: whole pixels, except at the end of the track.</summary>
    public double ThumbY
    {
        get
        {
            if (LastRow == 0) return ScrollY + ThumbTop;
            double y = ThumbTop + (ThumbTrack - ThumbHeight) * FirstRow / LastRow;
            return ScrollY + (FirstRow == LastRow ? y : Math.Round(y));
        }
    }

    // an arrow held down repeats after a wait, as the movies' scroll bars do
    double repeatIn = double.PositiveInfinity;
    void HoldArrow() => repeatIn = (Fast ? UiScrollOptions.ScrollbarRepeatDelayMs : UiScrollOptions.RetailScrollbarRepeatDelayMs) / 1000;
    bool Fast => Speed > UiScrollOptions.DefaultStep;
    int Speed => Math.Max(1, ScrollSpeed?.Invoke() ?? UiScrollOptions.DefaultStep);
    void RepeatArrow(double dt)
    {
        if (pressed.Part is not (BagPart.ScrollUp or BagPart.ScrollDown or BagPart.CandidateUp or BagPart.CandidateDown)) { repeatIn = double.PositiveInfinity; return; }
        repeatIn -= dt;
        while (repeatIn <= 0)
        {
            if (hover == pressed) StepArrow(pressed.Part);
            repeatIn += (Fast ? UiScrollOptions.ScrollbarRepeatIntervalMs : UiScrollOptions.RetailScrollbarRepeatIntervalMs) / 1000;
        }
    }
    void StepArrow(BagPart arrow)
    {
        if (arrow is BagPart.CandidateUp or BagPart.CandidateDown) SetFirstCandidate(FirstCandidate + (arrow == BagPart.CandidateUp ? -1 : 1));
        else SetFirstRow(FirstRow + (arrow == BagPart.ScrollUp ? -1 : 1));
    }

    void SetFirstCandidate(int first)
    {
        first = Math.Clamp(first, 0, LastCandidate);
        if (first == FirstCandidate) return;
        FirstCandidate = first;
        Mark(BagDirty.Candidates);
    }

    // ---- cooldowns

    void IBagWindow.CooldownStart(int slot, float remain, float total)
    {
        if (remain > 0 && total > 0) cooldowns[slot] = new(remain, total); else cooldowns.Remove(slot);
        MarkShown(ShownOf(slot));
    }

    void IBagWindow.CooldownEnd(int slot) { if (cooldowns.Remove(slot)) MarkShown(ShownOf(slot)); }

    /// <summary>The cooldown a slot shows, (0, 0) when none runs.</summary>
    public (float Remain, float Total) Cooldown(int slot) => cooldowns.TryGetValue(slot, out var c) ? (c.Remain, c.Total) : default;
    public bool Pressing => Pressed.Part != BagPart.None;
    public bool TooltipWaits => Pressing && !(strayed && hover == pressed);
    /// <summary>Time has to pass for what the window shows.</summary>
    public bool Counting => cooldowns.Count > 0 || repeatIn < double.PositiveInfinity;

    /// <summary>The steps of the cooldown's clock.</summary>
    public const int CooldownSteps = 120;
    public static int CooldownStep(float remain, float total) => total <= 0 ? CooldownSteps : Math.Clamp((int)((1 - remain / total) * CooldownSteps), 0, CooldownSteps);

    /// <summary>Lets <paramref name="dt"/> seconds pass: the clocks are drawn again only when one of them or its text moves a step,
    /// the slot itself (read from the bag again) only when its cooldown ends.</summary>
    public void Advance(double dt)
    {
        if (repeatIn < double.PositiveInfinity) RepeatArrow(dt);
        if (cooldowns.Count == 0) return;
        ended.Clear();
        foreach (var (slot, c) in cooldowns)
        {
            float before = c.Remain, remain = before - (float)dt;
            if (remain <= 0) { ended.Add(slot); MarkShown(ShownOf(slot)); continue; }
            c.Remain = remain;
            if (CooldownStep(remain, c.Total) != CooldownStep(before, c.Total) || TextStep(remain) != TextStep(before)) MarkClock(ShownOf(slot));
        }
        foreach (int slot in ended) cooldowns.Remove(slot);
    }

    internal static int TextStep(float remain) => remain < 1 ? -(int)(remain * 10) : remain < 60 ? (int)remain : 60 + (int)(remain / 60);

    // ---- what the controller sets

    // the movie's window with its emblem, which stands out above the panel
    (double Width, double Height) IBagWindow.CentredSize => (582.05, 845.1);
    void IBagWindow.SetCanDrag(bool on) => CanDrag = on;

    void IBagWindow.SetTabs(IReadOnlyList<BagTab> list)
    {
        tabs = list.ToArray();
        tabNew = new bool[tabs.Length];
        if (selectedTab >= tabs.Length) selectedTab = -1;
        Mark(BagDirty.Tabs | BagDirty.Buttons);
        Rehover();
    }

    AsObject IBagWindow.Open(UiHost host) => Opening?.Invoke(host);
    void IBagWindow.Start(int tabButton, bool devMode) => Select(tabButton);
    void IBagWindow.SelectTab(int tabButton) => Select(tabButton);

    void Select(int index)
    {
        if (index < 0 || index >= tabs.Length || index == selectedTab) return;
        selectedTab = index;
        Mark(BagDirty.Tabs | BagDirty.Buttons);
        SetFirstRow(0);
        TabSelected?.Invoke(index);
    }

    void IBagWindow.SetTabNew(int tabButton, bool on)
    {
        if (tabButton < 0 || tabButton >= tabNew.Length || tabNew[tabButton] == on) return;
        tabNew[tabButton] = on;
        Mark(BagDirty.Tabs);
    }

    BagButton Button(string name) => Array.Find(Buttons, b => b.Name == name);
    void SetButton(string name, bool enabled, string tooltip = null)
    {
        var b = Button(name);
        if (tooltip != null) b.Tooltip = tooltip;
        if (b.Enabled == enabled) return;
        b.Enabled = enabled;
        Mark(BagDirty.Buttons);
    }

    void IBagWindow.SetButtons(InventoryButtonState s)
    {
        SetButton("m_itemEnchant", s.bItemEchant);
        SetButton("m_itemBreak", s.bItemBreak, s.itemBreakToolTip ?? "");
        SetButton("m_itemLock", s.bItemLock);
        SetButton("m_itemRemakeOption", s.bRemakeOption);
        SetButton("m_unlimitedEnchant", s.bUnlimitedEnchant);
        SetButton("m_itemSocketAndGem", s.bGem);
        SetButton("m_openBank", s.bOpenBank, s.openBankTooltip ?? "");
        Button("m_slotExpand").Tooltip = s.slotExpandToolTip ?? "";
    }

    bool IBagWindow.BreakEnabled => Button("m_itemBreak").Enabled;
    void IBagWindow.SetBreakTooltip(string text) => Button("m_itemBreak").Tooltip = text ?? "";

    void IBagWindow.HideButton(string name)
    {
        if (Button(name) is not { Hidden: false } b) return;
        b.Hidden = true;
        Mark(BagDirty.Buttons);
    }

    void IBagWindow.LayoutButtons()
    {
        int most = 0;
        for (int column = 0; column < ButtonX.Length; column++)
        {
            int row = 0;
            foreach (var b in Buttons) if (b.Column == column && !b.Hidden) b.ShownRow = row++;
            most = Math.Max(most, row);
        }
        buttonsY = ButtonY + (ButtonRows - most) * ButtonStep / 2;
        Mark(BagDirty.Buttons);
        Rehover();
    }

    // the block stays centred over its four rows when the longest column is shorter
    double buttonsY = ButtonY;
    public (double X, double Y) ButtonPlace(BagButton b) => (ButtonX[b.Column], buttonsY + b.ShownRow * ButtonStep);

    void IBagWindow.SetMesos(string text) { if (Mesos == (text ?? "")) return; Mesos = text ?? ""; Mark(BagDirty.Texts); }
    void IBagWindow.SetExpandText(string text) { if (Expand == (text ?? "")) return; Expand = text ?? ""; Mark(BagDirty.Texts); }
    void IBagWindow.PlayExpandEffect() { ExpandPlays++; Mark(BagDirty.Motion); }

    // ---- the search field

    public string SearchText { get; private set; } = "";
    public bool SearchFocused { get; private set; }
    void IItemSearchField.FocusSearch(bool on) => SearchFocus?.Invoke(on);
    void IItemSearchField.FocusWindow(bool on)
    {
        WindowFocus?.Invoke(on);
        if (on) SetCandidateList(Array.Empty<string>());   // the search is made: also with the mouse on the list
    }
    void IItemSearchField.ClearSearch() { SearchTextSet?.Invoke(""); SearchChanged(""); }
    void IItemSearchField.SetCandidates(IReadOnlyList<string> names) => SetCandidateList(names);

    void SetCandidateList(IReadOnlyList<string> names)
    {
        if (names.Count == 0 && candidates.Length == 0) return;
        candidates = names.ToArray();
        FirstCandidate = 0;
        Mark(BagDirty.Candidates);
        Rehover();
    }

    /// <summary>The field's text and focus as the host's text field has them.</summary>
    public void SearchChanged(string text)
    {
        text ??= "";
        if (text.Length == 0) SetCandidateList(Array.Empty<string>());
        if (SearchText == text) return;
        SearchText = text;
        if (!SearchFocused) Mark(BagDirty.Search);   // the hint stands in an empty field
    }
    public void SearchFocusChanged(bool on)
    {
        if (SearchFocused == on) return;
        SearchFocused = on;
        Mark(BagDirty.Search);
        if (!on && !OnList(hover)) SetCandidateList(Array.Empty<string>());
    }

    // a press on the list takes the focus from the field and keeps the list open for its release or its scroll bar: the next
    // press elsewhere closes it
    void LeaveList(BagHit to) { if (!SearchFocused && !OnList(to)) SetCandidateList(Array.Empty<string>()); }

    /// <summary>The mouse was pressed beside the window.</summary>
    public void PressedOutside() => LeaveList(BagHit.None);

    static bool OnList(BagHit h) => h.Part is >= BagPart.Candidate and <= BagPart.CandidateTrack;
    void GoSearch(string text) => Report?.Invoke("onItemSearch", new object[] { text });

    // ---- the mouse

    static bool In(double x, double y, double left, double top, double width, double height) =>
        x >= left && y >= top && x < left + width && y < top + height;

    /// <summary>The part at a point of the window.</summary>
    public BagHit HitTest(double x, double y)
    {
        if (!In(x, y, 0, 0, Width, Height)) return BagHit.None;
        if (candidates.Length > 0 && In(x, y, CandidateX, CandidateY, CandidateWidth, CandidateRows * CandidateHeight))
        {
            double down = y - CandidateY;
            if (x < CandidateBarX) return new(BagPart.Candidate, FirstCandidate + (int)(down / CandidateHeight));
            if (down < ArrowHeight) return new(BagPart.CandidateUp);
            if (down >= CandidateDownY) return new(BagPart.CandidateDown);
            return LastCandidate > 0 && down >= CandidateThumbY && down < CandidateThumbY + CandidateThumbHeight ? new(BagPart.CandidateThumb) : new(BagPart.CandidateTrack);
        }
        if (In(x, y, CloseX, CloseY, CloseWidth, CloseHeight)) return new(BagPart.Close);
        if (In(x, y, GoX, GoY, GoWidth, GoHeight)) return new(BagPart.SearchGo);
        if (In(x, y, SearchX, SearchY, SearchWidth, SearchHeight)) return new(BagPart.Search);
        if (In(x, y, 0, 0, BarWidth, BarHeight)) return new(BagPart.DragBar);
        if (In(x, y, TabX, TabY, TabWidth, tabs.Length * TabStep)) return new(BagPart.Tab, (int)((y - TabY) / TabStep));
        if (In(x, y, ScrollX, ScrollY, ScrollWidth, ScrollHeight))
        {
            if (y < ScrollY + ArrowHeight) return new(BagPart.ScrollUp);
            if (y >= ScrollY + ScrollHeight - ArrowHeight) return new(BagPart.ScrollDown);
            return LastRow > 0 && y >= ThumbY && y < ThumbY + ThumbHeight ? new(BagPart.Thumb) : new(BagPart.Track);
        }
        if (In(x, y, SlotLeft, SlotTop, Columns * SlotStep, ShownRows * SlotStep))
        {
            int column = (int)((x - SlotLeft) / SlotStep), row = (int)((y - SlotTop) / SlotStep);
            if (x - SlotLeft - column * SlotStep < SlotSize && y - SlotTop - row * SlotStep < SlotSize && SlotAt(row * Columns + column) is >= 0 and var slot)
                return new(BagPart.Slot, slot);
            return new(BagPart.Body);
        }
        if (In(x, y, CountX, CountY, CountWidth, CountHeight)) return new(BagPart.Count);
        for (int i = 0; i < Buttons.Length; i++)
            if (!Buttons[i].Hidden && ButtonPlace(Buttons[i]) is var (bx, by) && In(x, y, bx, by, ButtonWidth, ButtonHeight)) return new(BagPart.Button, i);
        return new(BagPart.Body);
    }

    /// <summary>The text of a part's tooltip ("$" + a string's name, or the text), its rectangle and how it is aligned; null = none.
    /// A slot's tooltip is its item's, from the controller.</summary>
    public (string Text, double X, double Y, double Width, double Height, int Align)? TextTooltip(BagHit h) => h.Part switch
    {
        BagPart.Tab when h.Index < tabs.Length => (tabs[h.Index].Tooltip, TabX, TabY + h.Index * TabStep, TabWidth, TabStep, 5),
        BagPart.Button when Buttons[h.Index] is { Tooltip.Length: > 0 } b && ButtonPlace(b) is var (x, y) => (b.Tooltip, x, y, ButtonWidth, ButtonHeight, 5),
        BagPart.Count => ("$s_inventory_slot_count", CountX, CountY, CountWidth, CountHeight, 1),
        _ => null,
    };

    double mouseX = -1, mouseY = -1;
    void Rehover() { if (hover.Part != BagPart.None) SetHover(HitTest(mouseX, mouseY)); }

    void SetHover(BagHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        if (from == pressed) strayed = true;
        Mark(PartDirty(from) | PartDirty(to));
        Hovered?.Invoke(from, to);
    }

    static BagDirty PartDirty(BagHit h) => h.Part switch
    {
        BagPart.Tab => BagDirty.Tabs,
        BagPart.Button => BagDirty.Buttons,
        BagPart.ScrollUp or BagPart.ScrollDown or BagPart.Thumb => BagDirty.Scroll,
        BagPart.Search or BagPart.SearchGo => BagDirty.Search,
        >= BagPart.Candidate and <= BagPart.CandidateTrack => BagDirty.Candidates,
        BagPart.Close => BagDirty.Close,
        BagPart.Slot => BagDirty.Motion,
        _ => BagDirty.None,
    };

    void SetPressed(BagHit to)
    {
        if (to == pressed) return;
        Mark(PartDirty(pressed) | PartDirty(to));
        (pressed, strayed) = (to, false);
    }

    public void MouseMove(double x, double y)
    {
        mouseX = x; mouseY = y;
        if (pressed.Part == BagPart.Thumb)
        {
            double free = ThumbTrack - ThumbHeight;
            if (free > 0) SetFirstRow((int)Math.Round((y - thumbGrab - ScrollY - ThumbTop) / free * LastRow));
            return;
        }
        if (pressed.Part == BagPart.CandidateThumb)
        {
            double free = CandidateDownY - ArrowHeight - CandidateThumbHeight;
            if (free > 0) SetFirstCandidate((int)Math.Round((y - thumbGrab - CandidateY - ArrowHeight) / free * LastCandidate));
            return;
        }
        if (pressed.Part == BagPart.Slot && Math.Max(Math.Abs(x - pressX), Math.Abs(y - pressY)) >= DragDistance)
        {
            int slot = pressed.Index;
            SetPressed(BagHit.None);
            if (ItemAt(slot) == pressedItem && LookOf(slot) is { Empty: false, NoDrag: false }) SlotDrag?.Invoke(slot);
        }
        SetHover(HitTest(x, y));
    }

    bool barTaken;
    void DropBar() { if (!barTaken) return; barTaken = false; WindowDrop?.Invoke(); }

    /// <summary>The mouse left the window, or something else took it: nothing stays lit or held.</summary>
    public void MouseGone()
    {
        SetHover(BagHit.None);
        DropBar();
        SetPressed(BagHit.None);
        rightPressed = lastClick = lastRight = -1;
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (BagPart.None, "no part"), (BagPart.Body, "the window's picture"), (BagPart.DragBar, "the title bar"),
        (BagPart.Slot, "an item slot; its item sounds by itself"), (BagPart.Track, "a scroll bar's track"), (BagPart.CandidateTrack, "a scroll bar's track"),
        (BagPart.Count, "a text"), (BagPart.Search, "a text field"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => HitTest(x, y) is var h && Enabled(h) ? PartSounds[(int)h.Part] : null;

    /// <summary>The part takes a press.</summary>
    public bool Enabled(BagHit h) => h.Part switch
    {
        BagPart.Button => Buttons[h.Index].Enabled,
        BagPart.ScrollUp => FirstRow > 0,
        BagPart.ScrollDown => FirstRow < LastRow,
        BagPart.CandidateUp => FirstCandidate > 0,
        BagPart.CandidateDown => FirstCandidate < LastCandidate,
        _ => true,
    };

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        pressX = x; pressY = y;
        LeaveList(hover);
        SetPressed(hover);
        pressedItem = hover.Part == BagPart.Slot ? ItemAt(hover.Index) : 0;
        switch (hover.Part)
        {
            case BagPart.DragBar when CanDrag: barTaken = true; WindowDrag?.Invoke(); break;
            // the whole box takes the cursor, also its edge around the text field
            case BagPart.Search: if (!SearchFocused) SearchFocus?.Invoke(true); break;
            case BagPart.ScrollUp or BagPart.ScrollDown or BagPart.CandidateUp or BagPart.CandidateDown: StepArrow(hover.Part); HoldArrow(); Wake(); break;
            case BagPart.Thumb: thumbGrab = y - ThumbY; break;
            case BagPart.Track: SetFirstRow(FirstRow + (y < ThumbY ? -1 : 1)); Rehover(); break;
            case BagPart.CandidateThumb: thumbGrab = y - CandidateY - CandidateThumbY; break;
            case BagPart.CandidateTrack: SetFirstCandidate(FirstCandidate + (y - CandidateY < CandidateThumbY ? -1 : 1)); Rehover(); break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        var held = hover;
        SetPressed(BagHit.None);
        DropBar();
        MouseMove(x, y);
        // the button was let go on another part than it was pressed on: that part's tooltip was held back until now
        if (from.Part != BagPart.None && hover == held && hover != from && hover.Part != BagPart.None) Hovered?.Invoke(hover, hover);
        if (from.Part == BagPart.None || hover != from) return;
        if (from.Part != BagPart.Slot) Click(from);
        else if (ItemAt(from.Index) == pressedItem)
        {
            if (Second(ref lastClick, ref lastClickItem, ref clickAt, from.Index, pressedItem)) Use(from.Index, 0);
            else if (shift) Report?.Invoke("notifySlotShiftClick", new object[] { InventoryController.SlotName(from.Index) });
        }
    }

    /// <summary>What a click does on a part that is no slot.</summary>
    void Click(BagHit on)
    {
        switch (on.Part)
        {
            case BagPart.Close: CloseAsked?.Invoke(); break;
            case BagPart.Tab: Select(on.Index); break;
            case BagPart.Button when Buttons[on.Index].Enabled: Report?.Invoke(Buttons[on.Index].Callback, ButtonArgs(on.Index)); break;
            case BagPart.SearchGo: GoSearch(SearchText); break;
            case BagPart.Candidate when on.Index < candidates.Length:
                string name = candidates[on.Index];
                SearchChanged(name);
                SearchTextSet?.Invoke(name);
                SetCandidateList(Array.Empty<string>());
                SearchFocus?.Invoke(false);
                Report?.Invoke("onSelected", new object[] { name });
                break;
        }
    }

    // the slot expansion callback takes the tab it is for
    object[] ButtonArgs(int button) => Buttons[button].Name == "m_slotExpand" ? new object[] { TabText } : Array.Empty<object>();

    /// <summary>Gives the text of a "$key" in the player's language.</summary>
    public Func<string, string> Translate = static k => k;
    string TabText => selectedTab >= 0 ? Translate(tabs[selectedTab].Label) : "";

    /// <summary>What a button says: the slot expansion's text has the open tab's name in it.</summary>
    public string ButtonText(BagButton b)
    {
        string s = Translate(b.Label) ?? "";
        return b.Name == "m_slotExpand" ? s.Replace("{0}", TabText) : s;
    }

    /// <summary>Two clicks on a slot within this time are a double click.</summary>
    public const long DoubleClickMs = 300;
    /// <summary>The clock of the clicks, in milliseconds.</summary>
    public Func<long> Clock = static () => Environment.TickCount64;
    int lastClick = -1, lastRight = -1, rightPressed = -1;
    long clickAt, rightAt, pressedItem, rightPressedItem, lastClickItem, lastRightItem;

    /// <summary>A click is the second of two on the same item in the same slot (the third one starts a new pair).</summary>
    bool Second(ref int last, ref long lastItem, ref long at, int slot, long item)
    {
        long now = Clock();
        bool second = last == slot && lastItem == item && now - at <= DoubleClickMs;
        last = second ? -1 : slot;
        lastItem = item;
        at = now;
        return second;
    }

    void Use(int slot, int button) => Report?.Invoke("notifySlotUse", new object[] { InventoryController.SlotName(slot), button });

    public void RightDown(double x, double y)
    {
        rightPressed = HitTest(x, y) is { Part: BagPart.Slot } h ? h.Index : -1;
        rightPressedItem = rightPressed >= 0 ? ItemAt(rightPressed) : 0;
    }

    /// <summary>A right click uses the slot at once; the second one of a double click does nothing.</summary>
    public void RightUp(double x, double y)
    {
        int slot = rightPressed;
        rightPressed = -1;
        if (slot < 0 || HitTest(x, y) != new BagHit(BagPart.Slot, slot) || ItemAt(slot) != rightPressedItem) return;
        if (!Second(ref lastRight, ref lastRightItem, ref rightAt, slot, rightPressedItem)) Use(slot, 1);
    }

    /// <summary>The wheel over the slots or the bar: a row for each step. A notch already comes as so many steps as the scroll
    /// speed option says (<see cref="UiScrollPolicy.DispatchWheel"/>).</summary>
    public bool Wheel(double x, double y, int steps)
    {
        var over = HitTest(x, y).Part;
        if (over is >= BagPart.Candidate and <= BagPart.CandidateTrack)
        {
            SetFirstCandidate(FirstCandidate - steps);
            MouseMove(x, y);
            return true;
        }
        if (over is not (BagPart.Slot or BagPart.Body or BagPart.ScrollUp or BagPart.ScrollDown or BagPart.Thumb or BagPart.Track)) return false;
        SetFirstRow(FirstRow - steps);
        MouseMove(x, y);
        return true;
    }
}
