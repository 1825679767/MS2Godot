using Ms2.Avm2;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Shop;

/// <summary>What of the shop window the mouse can be on.</summary>
public enum ShopPart
{
    None, Body, DragBar, Close, Guide, Tab, Category, Usable, Search, SearchGo,
    Cell, Buy, Preview,
    ScrollUp, ScrollDown, Thumb, Track,
    Reset, Truck, Coins, Figure, Pose, UnequipAll, MyEquip, MainItems, Worn, WornDelete,
}

/// <summary>A part and which one of its kind: a tab, a line, a product (its place in the whole list), a worn item, a pose.</summary>
public readonly struct ShopHit : IEquatable<ShopHit>
{
    public readonly ShopPart Part;
    public readonly int Index;
    public ShopHit(ShopPart part, int index = 0) => (Part, Index) = (part, index);
    public static readonly ShopHit None = default;
    // the generated comparison goes through a comparer per type, which a release build compiles at the first open
    public bool Equals(ShopHit o) => Part == o.Part && Index == o.Index;
    public override bool Equals(object o) => o is ShopHit h && Equals(h);
    public override int GetHashCode() => (int)Part * 4096 + Index;
    public static bool operator ==(ShopHit a, ShopHit b) => a.Equals(b);
    public static bool operator !=(ShopHit a, ShopHit b) => !a.Equals(b);

    /// <summary>On a product: its cell or a button in it.</summary>
    public bool OnProduct => Part is ShopPart.Cell or ShopPart.Buy or ShopPart.Preview;
    public bool OnScroll => Part is ShopPart.ScrollUp or ShopPart.ScrollDown or ShopPart.Thumb or ShopPart.Track;
}

/// <summary>What has to be drawn again; the products have a mask of their own.</summary>
[Flags]
public enum ShopDirty
{
    None = 0, Back = 1, Tabs = 2, Usable = 4, Search = 8, Categories = 0x10, Scroll = 0x20, Close = 0x40, Guide = 0x80,
    Reset = 0x100, Gauge = 0x200, Talk = 0x400, Coins = 0x800, Buttons = 0x1000, Poses = 0x2000, Worn = 0x4000, Figure = 0x8000,
    All = 0xffff,
    /// <summary>The tabs and category lines whose states changed; what they say did not.</summary>
    Lights = 0x10000,
}

/// <summary>A line of the category column as it is shown: its place in the controller's list, its name and how deep it stands.</summary>
public readonly record struct ShopCategoryLine(int Row, string Name, int Depth);

/// <summary>An item the figure wears, with the slot's looks.</summary>
public sealed class ShopWorn
{
    public int Slot;
    public List<(string Name, object Value)> Members;
    public Func<AsTooltip> Tooltip;
    public readonly BagSlotLook Look = new();
}

/// <summary>
/// The npc shop without its movie: what it shows, what the mouse is on and what a click asks of <see cref="ShopController"/>. It
/// knows nothing of drawing: a canvas takes what changed (<see cref="TakeDirty"/>, <see cref="TakeCells"/>).
/// </summary>
public sealed partial class ShopWindow : IShopWindow, IDrawnWindow
{
    const uint AllCells = (1u << ShopLayout.Cells) - 1;

    // ---- what the host answers

    public Func<UiHost, ShopForm, Ms2.Avm2.AsObject> Opening;
    /// <summary>A call the shop's controller takes, by the name the movie gives it. Products go as <see cref="ShopRow"/> and
    /// worn items as <see cref="ShopWorn"/>.</summary>
    public Action<string, object[]> Report;
    public Action<ShopHit, ShopHit> Hovered;
    public Action WindowDrag, WindowDrop, CloseAsked, GuideAsked;
    public Action<bool> SearchFocus;
    public Action<string> SearchTextSet;
    public Func<int> ScrollSpeed { set => Scroll.ScrollSpeed = value; }
    public Func<long> Clock = static () => Environment.TickCount64;

    void Say(string name, params object[] args) => Report?.Invoke(name, args);

    // ---- what is to be drawn

    ShopDirty dirty;
    uint cellDirty, cellLit;
    public Action Changed { get; set; }
    public bool Dirty => dirty != ShopDirty.None || (cellDirty | cellLit) != 0;
    public ShopDirty TakeDirty() { var d = dirty; dirty = ShopDirty.None; return d; }
    /// <summary>The cells to draw again, a bit for each of the shown ones.</summary>
    public uint TakeCells() { var c = cellDirty; cellDirty = 0; return c; }
    /// <summary>The cells whose lights and buttons changed while what they show did not.</summary>
    public uint TakeLit() { var c = cellLit; cellLit = 0; return c; }

    void Mark(ShopDirty what, uint cells = 0, uint lit = 0)
    {
        if (what == ShopDirty.None && (cells | lit) == 0) return;
        bool first = !Dirty;
        dirty |= what;
        cellDirty |= cells;
        cellLit |= lit;
        if (first) Changed?.Invoke();
    }
    public void MarkAll() => Mark(ShopDirty.All, AllCells);
    public void Wake() => Changed?.Invoke();

    void MarkHit(ShopHit h)
    {
        if (h.OnProduct)
        {
            int shown = h.Index - FirstCell;
            if (shown is >= 0 and < ShopLayout.Cells) Mark(ShopDirty.None, 0, 1u << shown);
            return;
        }
        Mark(h.Part switch
        {
            ShopPart.Close => ShopDirty.Close,
            ShopPart.Guide => ShopDirty.Guide,
            ShopPart.Tab or ShopPart.Category => ShopDirty.Lights,
            ShopPart.Usable => ShopDirty.Usable,
            ShopPart.Search or ShopPart.SearchGo => ShopDirty.Search,
            ShopPart.ScrollUp or ShopPart.ScrollDown or ShopPart.Thumb => ShopDirty.Scroll,
            ShopPart.Reset => ShopDirty.Reset,
            ShopPart.Pose => ShopDirty.Poses,
            ShopPart.UnequipAll or ShopPart.MyEquip or ShopPart.MainItems => ShopDirty.Buttons,
            ShopPart.Worn or ShopPart.WornDelete => ShopDirty.Worn,
            _ => ShopDirty.None,
        });
    }

    // ---- the form

    public ShopForm Form { get; private set; }
    public ShopLayout Layout { get; private set; } = ShopLayout.Of(ShopForm.Plain);
    public ShopStart Opened { get; private set; }

    Ms2.Avm2.AsObject IShopWindow.Open(UiHost host, ShopForm form)
    {
        SetForm(form);
        return Opening?.Invoke(host, form);
    }

    public void SetForm(ShopForm form)
    {
        (Form, Layout) = (form, ShopLayout.Of(form));
        var (x, y, width, arrow, track) = Layout.Scroll;
        Scroll.Place(x, y, width, arrow, track);
        Scroll.MaxThumb = Layout.MaxThumb;
        MarkAll();
    }

    public (double Width, double Height) CentredSize => Layout.Centred;
    public double Bottom => Layout.Panel.Y + PanelHeight;
    public double Right => Layout.Panel.Right;
    /// <summary>A shop that never restocks has no line for it and ends higher up.</summary>
    public double PanelHeight => ResetLine is { Enabled: true } ? Layout.Panel.Height : Layout.ShortHeight;
    /// <summary>The panel became longer or shorter.</summary>
    public Action Resized;

    void IShopWindow.Start(ShopStart start)
    {
        Opened = start;
        Enabled = true;
        UsableOnly = start.UsableOnly;
        SelectedTab = 0;
        newMarks = 0;
        lines = [];
        SelectedLine = -1;
        rows.Clear();
        Scroll.SetRows(0, ShopLayout.ShownRows);
        worn.Clear();
        // the star shop's money box is never told a number and shows the 0 it is made with
        (Talk, Coins, GuideShown, FigureShown, PosesShown, MainItemsShown, SelectedPose) = ("", start.Form == ShopForm.Star ? "0" : "", false, false, false, false, 0);
        ResetLine = null;
        (timerEnd, interval, GaugeAt, TimerOver) = (0, 0, 0, false);
        SearchTextSet?.Invoke("");
        SearchChanged("");
        Drop();
        hover = ShopHit.None;
        ReadLooks();
        MarkAll();
    }

    /// <summary>It is the model of a window that fills the screen (a phone's): it has no place of its own beside the bag.</summary>
    public bool Covers { get; init; }
    bool IShopWindow.CoversStage => Covers;
    /// <summary>Back or Escape was pressed: true when something inside the window took it.</summary>
    public Func<bool> Stepped;
    bool IShopWindow.StepBack() => Stepped?.Invoke() == true;

    public bool Enabled { get; private set; } = true;
    void IShopWindow.SetEnabled(bool on)
    {
        if (Enabled == on) return;
        Enabled = on;
        if (!on) Drop();
        // the product may be gone with the answer
        if (padLit.Part != ShopPart.None) SetHover(on && (!padLit.OnProduct || RowAt(padLit) != null) ? padLit : ShopHit.None);
        else Rehover();
        EnabledChanged?.Invoke();
    }
    /// <summary>The window waits for an answer, or no longer does.</summary>
    public Action EnabledChanged;

    public string Talk { get; private set; } = "";
    void IShopWindow.SetTalk(string html) { Talk = html ?? ""; Mark(ShopDirty.Talk); }
    public bool GuideShown { get; private set; }
    void IShopWindow.SetWebGuide(bool shown) { GuideShown = shown; Mark(ShopDirty.Guide); }

    // ---- the restock line

    public ShopResetLine ResetLine { get; private set; }
    public bool GaugeShown => ResetLine is { Enabled: true };
    /// <summary>The shop's own line at the bottom; it has the restock bar's place and shows only without that bar.</summary>
    public string Notice => GaugeShown ? "" : Opened?.Notice ?? "";
    public bool ResetButtonShown => ResetLine is { Enabled: true, Button: true } && Layout.Reset.Width > 0;

    void IShopWindow.SetReset(ShopResetLine line)
    {
        ResetLine = line;
        Resized?.Invoke();
        Mark(ShopDirty.Back | ShopDirty.Reset | ShopDirty.Gauge);
    }
    void IShopWindow.SetResetPrice(bool shown, string price, string originalPrice)
    {
        if (ResetLine == null) return;
        ResetLine = ResetLine with { Button = shown, Price = price, OriginalPrice = originalPrice };
        Mark(ShopDirty.Reset);
        Rehover();
    }

    long timerEnd;
    uint interval;
    /// <summary>How far the gauge has run down, in the window's pixels; it moves by quarters, so that a slow one does not have the
    /// window drawn each frame.</summary>
    public double GaugeAt { get; private set; }
    /// <summary>The time is over: the truck is gone and its empty cart stands at the end.</summary>
    public bool TimerOver { get; private set; }
    /// <summary>The seconds until the next restock, 0 without one.</summary>
    public double SecondsLeft => interval == 0 || TimerOver ? 0 : Math.Max(0, (timerEnd - Clock()) / 1000.0);

    void IShopWindow.SetTimer(uint left, uint interval)
    {
        this.interval = interval;
        timerEnd = Clock() + left * 1000L;
        TimerOver = false;
        GaugeAt = -1;
        MoveGauge();
    }
    void IShopWindow.EndTimer()
    {
        if (TimerOver) return;
        TimerOver = true;
        GaugeAt = Layout.Gauge.Width - 1;
        Mark(ShopDirty.Gauge);
        Rehover();
    }
    public void Tick() { if (interval > 0 && !TimerOver) MoveGauge(); }

    void MoveGauge()
    {
        double left = interval == 0 ? 0 : Math.Clamp((timerEnd - Clock()) / (interval * 1000.0), 0, 1);
        double at = Math.Min(Layout.Gauge.Width - 1, Math.Round(Layout.Gauge.Width * (1 - left) * 4) / 4);
        if (at == GaugeAt) return;
        GaugeAt = at;
        Mark(ShopDirty.Gauge);
    }

    // ---- the tabs, the categories and the search

    public IReadOnlyList<ShopTabButton> Tabs => Opened?.Tabs ?? [];
    public int SelectedTab { get; private set; }
    uint newMarks;
    public bool IsNew(int tab) => (newMarks >> Tabs[tab].Group & 1) != 0;
    void IShopWindow.SetNew(int group, bool on)
    {
        uint to = on ? newMarks | 1u << group : newMarks & ~(1u << group);
        if (to == newMarks) return;
        newMarks = to;
        Mark(ShopDirty.Tabs);
    }

    ShopCategoryLine[] lines = [];
    public IReadOnlyList<ShopCategoryLine> Lines => lines;
    public int SelectedLine { get; private set; } = -1;

    void IShopWindow.SetCategories(IReadOnlyList<ShopCategoryRow> list)
    {
        lines = Ordered(list);
        SelectedLine = lines.Length > 0 ? 0 : -1;
        Mark(ShopDirty.Categories);
        Rehover();
        Say("onChangeCategory", lines.Length > 0 ? lines[0].Row : -1);
    }

    /// <summary>The lines from the top down: a line belongs to the one before it in the list that stands less deep, and the lines
    /// of one parent stand by their priority.</summary>
    static ShopCategoryLine[] Ordered(IReadOnlyList<ShopCategoryRow> list)
    {
        var parent = new int[list.Count];
        for (int i = 0; i < parent.Length; i++)
        {
            int p = i - 1;
            while (p >= 0 && list[p].Depth >= list[i].Depth) p--;
            parent[i] = p;
        }
        var shown = new List<ShopCategoryLine>(list.Count);
        void Under(int p)
        {
            var children = Enumerable.Range(0, parent.Length).Where(i => parent[i] == p).ToList();
            ClientSort.Sort(children, (a, b) => list[a].Priority.CompareTo(list[b].Priority));
            foreach (int i in children)
            {
                shown.Add(new(i, list[i].Name, list[i].Depth));
                Under(i);
            }
        }
        Under(-1);
        return shown.ToArray();
    }

    public bool UsableOnly { get; private set; }
    double usableWidth = 171;
    /// <summary>The check box with its text ends at a fixed place, so the text's width says where it begins.</summary>
    public double UsableWidth { get => usableWidth; set { if (usableWidth == value) return; usableWidth = value; Mark(ShopDirty.Usable); } }
    public ShopBox UsableBox => new(Layout.Usable.Right - usableWidth, Layout.Usable.Y, usableWidth, 31);

    /// <summary>The longest text the original search field takes.</summary>
    public const int SearchMaxChars = 15;

    public string SearchText { get; private set; } = "";
    public bool SearchFocused { get; private set; }
    void IShopWindow.ClearSearch() { SearchTextSet?.Invoke(""); SearchChanged(""); }
    public void SearchChanged(string text)
    {
        text ??= "";
        if (SearchText == text) return;
        SearchText = text;
        if (!SearchFocused) Mark(ShopDirty.Search);   // the hint stands in an empty field
    }
    public void SearchFocusChanged(bool on)
    {
        if (SearchFocused == on) return;
        SearchFocused = on;
        Mark(ShopDirty.Search);
    }

    // ---- the products

    public readonly ListScroll Scroll = new();
    readonly List<ShopRow> rows = new();
    readonly BagSlotLook[] looks = Enumerable.Range(0, ShopLayout.Cells).Select(_ => new BagSlotLook()).ToArray();
    public IReadOnlyList<ShopRow> Rows => rows;
    public int FirstCell => Scroll.First * ShopLayout.Columns;
    /// <summary>The product a shown cell stands for, or null.</summary>
    public ShopRow Shown(int cell) => FirstCell + cell is var i && i < rows.Count ? rows[i] : null;
    public BagSlotLook Look(int cell) => looks[cell];

    public ShopWindow() => Scroll.Moved = () => { ReadLooks(); Mark(ShopDirty.Scroll, AllCells); };

    void ReadLooks() { for (int i = 0; i < looks.Length; i++) ReadLook(i); }
    void ReadLook(int cell)
    {
        if (Shown(cell) is { } row) looks[cell].Read(row.Members); else looks[cell].Clear();
    }

    void Counted()
    {
        int first = Scroll.First;
        Scroll.SetRows((rows.Count + ShopLayout.Columns - 1) / ShopLayout.Columns, ShopLayout.ShownRows);
        if (first == Scroll.First) ReadLooks();   // else the move has read them
        Mark(ShopDirty.Scroll, AllCells);
        Rehover(true);
    }

    void IShopWindow.SetProducts(IReadOnlyList<ShopRow> list, bool shuffled)
    {
        rows.Clear();
        rows.AddRange(list);
        if (!shuffled) ClientSort.Sort(rows, Before);
        Scroll.Release();
        Scroll.MoveTo(0);
        Counted();
    }

    /// <summary>The order of the products: Meret items, then what is better by one of the premium ground, the ribbon and the shop's own
    /// place, then the higher level, then the serial. The second product's advantages count before the first's, so two products that are each better in
    /// something stay in an order that depends on the sort itself: measured on the original window.</summary>
    static int Before(ShopRow a, ShopRow b)
    {
        bool merat = On(a["meratItem"]);
        if (merat != On(b["meratItem"])) return merat ? -1 : 1;
        if (Better(b, a)) return 1;
        if (Better(a, b)) return -1;
        double level = Number(a["level"]), other = Number(b["level"]);
        if (level > other) return -1;
        if (level < other) return 1;
        return a.Serial < b.Serial ? -1 : 1;
    }
    static bool Better(ShopRow a, ShopRow b)
    {
        if (On(a["premiumSlotBG"]) && !On(b["premiumSlotBG"])) return true;
        int tag = Number(a["saleTag"]) is > 0 and var t ? (int)t : 0, other = Number(b["saleTag"]) is > 0 and var o ? (int)o : 0;
        if (tag > 0 && (other == 0 || tag < other)) return true;
        return Number(a["displayOrder"]) < Number(b["displayOrder"]);
    }
    static double Number(object v) => v is IConvertible and not string ? Convert.ToDouble(v) : double.NaN;

    void IShopWindow.AddProduct(ShopRow row) { rows.Add(row); Counted(); }
    void IShopWindow.RemoveProduct(int serial)
    {
        if (rows.RemoveAll(r => r.Serial == serial) > 0) Counted();
    }
    /// <summary>A listed product says something else, wherever the list is scrolled to.</summary>
    public Action<int> RowChanged;
    void IShopWindow.UpdateProduct(ShopRow row)
    {
        int index = rows.FindIndex(r => r.Kind == row.Kind && r.Serial == row.Serial);
        if (index < 0) return;
        rows[index] = row;
        RowChanged?.Invoke(index);
        int cell = index - FirstCell;
        if (cell is >= 0 and < ShopLayout.Cells) { ReadLook(cell); Mark(ShopDirty.None, 1u << cell); }
        if (hover.OnProduct && hover.Index == index) Rehover(true);
    }

    /// <summary>A product that is only shown: the new items of the season are not sold here.</summary>
    public static bool ShowsOnly(ShopRow row) => row.Kind == 2;
    static bool On(object v) => v switch { bool b => b, int i => i != 0, uint u => u != 0, _ => false };
    public bool IsSoldOut(ShopRow row) => Form != ShopForm.Gacha && On(row["soldOut"]);
    public bool HasPreview(ShopRow row) => (Form != ShopForm.Gacha || ShowsOnly(row)) && On(row["showPreview"]);

    // ---- a capsule shop's figure

    public string Coins { get; private set; } = "";
    /// <summary>Set by who makes the window: its data set draws the coin beside the count.</summary>
    public bool OwnCoinIcon { get; set; }
    void IShopWindow.SetCoins(string text) { Coins = text ?? ""; Mark(ShopDirty.Coins); }
    public bool FigureShown { get; private set; }
    void IShopWindow.ShowAvatar(bool on) { FigureShown = on; Mark(ShopDirty.Figure | ShopDirty.Buttons); Rehover(); }
    public bool PosesShown { get; private set; }
    public int SelectedPose { get; private set; }
    void IShopWindow.SetPoses(bool shown) { (PosesShown, SelectedPose) = (shown, 0); Mark(ShopDirty.Poses); Rehover(); }
    public bool MainItemsShown { get; private set; }
    void IShopWindow.SetMainItemsButton(bool shown) { MainItemsShown = shown; Mark(ShopDirty.Buttons); Rehover(); }

    readonly List<ShopWorn> worn = new();
    /// <summary>What the figure wears, the newest first.</summary>
    public IReadOnlyList<ShopWorn> Worn => worn;
    void IShopWindow.SetWorn(int slot, List<(string Name, object Value)> members, Func<AsTooltip> tooltip)
    {
        worn.RemoveAll(w => w.Slot == slot);
        var item = new ShopWorn { Slot = slot, Members = members, Tooltip = tooltip };
        item.Look.Read(members);
        worn.Insert(0, item);
        WornChanged();
    }
    void IShopWindow.RemoveWorn(int slot) { if (worn.RemoveAll(w => w.Slot == slot) > 0) WornChanged(); }
    void IShopWindow.ClearWorn() { if (worn.Count == 0) return; worn.Clear(); WornChanged(); }
    void WornChanged() { Mark(ShopDirty.Worn); Rehover(hover.Part is ShopPart.Worn or ShopPart.WornDelete); }

    // ---- the mouse

    ShopHit hover, pressed;
    public ShopHit Hover => hover;
    public ShopHit Pressed => pressed;
    bool strayed;
    /// <summary>The part that looks pressed: until the held mouse has left it once; back on it, it looks as any part under the mouse.</summary>
    public ShopHit Down => strayed ? default : pressed;
    double mouseX = -1, mouseY = -1, pressX, pressY;
    // a press is for the product, the worn item or the category it began on: the list can change before the button is let go
    object pressedOn;
    int figureButton = -1;
    ShopHit rightPressed;
    object rightOn;
    bool barTaken;

    public bool Pressing => pressed.Part != ShopPart.None || figureButton >= 0;
    public bool TooltipWaits => Pressing && !(strayed && hover == pressed);
    public bool Counting => Scroll.Repeating;

    object On(ShopHit h) => h.OnProduct && h.Index < rows.Count ? (long)rows[h.Index].Kind << 32 | (uint)rows[h.Index].Serial
        : h.Part is ShopPart.Worn or ShopPart.WornDelete && h.Index < worn.Count ? worn[h.Index]
        : h.Part == ShopPart.Category && h.Index < lines.Length ? lines[h.Index] : null;

    public ShopHit HitTest(double x, double y)
    {
        var l = Layout;
        if (l.Close.Has(x, y)) return new(ShopPart.Close);
        if (Enabled && PartAt(x, y) is { Part: not ShopPart.None } hit) return hit;
        if (l.Bar.Has(x, y)) return new(ShopPart.DragBar);
        return (l.Panel with { Height = PanelHeight }).Has(x, y) || l.Npc.Has(x, y) ? new(ShopPart.Body) : ShopHit.None;
    }

    ShopHit PartAt(double x, double y)
    {
        var l = Layout;
        if (GuideShown && l.Guide.Has(x, y)) return new(ShopPart.Guide);
        if (l.UsableInFront && UsableBox.Has(x, y)) return new(ShopPart.Usable);
        for (int i = 0; i < Tabs.Count; i++) if (l.TabMouse(i).Has(x, y)) return new(ShopPart.Tab, i);
        if (UsableBox.Has(x, y)) return new(ShopPart.Usable);
        if (l.SearchGo.Has(x, y)) return new(ShopPart.SearchGo);
        if (l.Search.Has(x, y)) return new(ShopPart.Search);
        if (Scroll.PartAt(x, y) is not ScrollPart.None and var bar) return new(ScrollHit(bar));
        for (int i = ShopLayout.Cells - 1; i >= 0; i--)
            if (l.CellMouse(i).Has(x, y) && l.CellAt(i) is var cell && Shown(i) is { } row) return new(CellPart(row, x - cell.X, y - cell.Y), FirstCell + i);
        for (int i = 0; i < lines.Length; i++) if (l.CategoryAt(i).Has(x, y)) return new(ShopPart.Category, i);
        if (ResetButtonShown && l.Reset.Has(x, y)) return new(ShopPart.Reset);
        if (GaugeShown && !TimerOver && interval > 0 && l.TruckAt(GaugeAt).Has(x, y)) return new(ShopPart.Truck);
        if (Form != ShopForm.Gacha) return ShopHit.None;
        if (l.Coins.Has(x, y)) return new(ShopPart.Coins);
        if (!FigureShown) return ShopHit.None;
        for (int i = 0; i < worn.Count; i++)
        {
            if (ShopLayout.WornDelete(i).Has(x, y)) return new(ShopPart.WornDelete, i);
            if (ShopLayout.Worn(i).Has(x, y)) return new(ShopPart.Worn, i);
        }
        if (PosesShown) for (int i = 0; i < ShopLayout.PoseCount; i++) if (ShopLayout.Pose(i).Has(x, y)) return new(ShopPart.Pose, i);
        if (l.UnequipAll.Has(x, y)) return new(ShopPart.UnequipAll);
        if (l.MyEquip.Has(x, y)) return new(ShopPart.MyEquip);
        if (MainItemsShown && l.MainItems.Has(x, y)) return new(ShopPart.MainItems);
        return l.Figure.Has(x, y) ? new(ShopPart.Figure) : ShopHit.None;
    }

    ShopPart CellPart(ShopRow row, double x, double y)
    {
        if (HasPreview(row) && Layout.CellButton(ShowsOnly(row)).Has(x, y)) return ShopPart.Preview;
        return !ShowsOnly(row) && !IsSoldOut(row) && Layout.Buy.Has(x, y) ? ShopPart.Buy : ShopPart.Cell;
    }

    static ShopPart ScrollHit(ScrollPart p) => p switch
    {
        ScrollPart.Up => ShopPart.ScrollUp, ScrollPart.Down => ShopPart.ScrollDown, ScrollPart.Thumb => ShopPart.Thumb, _ => ShopPart.Track,
    };
    static ScrollPart ScrollOf(ShopPart p) => p switch
    {
        ShopPart.ScrollUp => ScrollPart.Up, ShopPart.ScrollDown => ScrollPart.Down, ShopPart.Thumb => ScrollPart.Thumb,
        ShopPart.Track => ScrollPart.Track, _ => ScrollPart.None,
    };

    // the window changed under the mouse; other: what the hovered part stands for may be another one now
    void Rehover(bool other = false)
    {
        if (hover.Part == ShopPart.None) return;
        var to = HitTest(mouseX, mouseY);
        if (to != hover) SetHover(to);
        else if (other && !Pressing) Hovered?.Invoke(hover, hover);
    }
    void SetHover(ShopHit to)
    {
        if (to == hover) return;
        var from = hover;
        hover = to;
        if (from == pressed) strayed = true;
        MarkHit(from);
        MarkHit(to);
        Hovered?.Invoke(from, to);
    }
    void SetPressed(ShopHit to)
    {
        if (to == pressed) return;
        MarkHit(pressed);
        MarkHit(to);
        (pressed, strayed) = (to, false);
    }

    // ends what a held button does, without its click
    void Drop()
    {
        if (barTaken) { barTaken = false; WindowDrop?.Invoke(); }
        Scroll.Release();
        SetPressed(ShopHit.None);
        rightPressed = ShopHit.None;
        (pressedOn, rightOn) = (null, null);
        DropFigure();
    }
    void DropFigure()
    {
        if (figureButton < 0) return;
        figureButton = -1;
        Say("OnAvatarMouseUp");
    }
    void TakeFigure(int button, double x, double y)
    {
        DropFigure();
        (figureButton, pressX, pressY) = (button, x, y);
        Say("OnAvatarMouseDown", button);
    }

    static readonly PressSounds PartSounds = PressSounds.Of(
        (ShopPart.None, "no part"), (ShopPart.Body, "the window's picture"), (ShopPart.DragBar, "the title bar"), (ShopPart.Track, "a plain scroll bar's track"),
        (ShopPart.Search, "a text field"), (ShopPart.Truck, "a picture"), (ShopPart.Coins, "a text"), (ShopPart.Figure, "the character"),
        (ShopPart.Worn, "an item's picture"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y)
    {
        var h = HitTest(x, y);
        if (!Answers(h)) return null;
        bool button = h.Part switch
        {
            ShopPart.Track => Layout.Wood,
            ShopPart.Figure => ShopLayout.TurnHint.Has(x, y) || ShopLayout.WheelHint.Has(x, y),
            _ => false,
        };
        return button ? UiSound.ButtonClick : PartSounds[(int)h.Part];
    }

    /// <summary>Whether a part takes a press; an arrow at its end of the list does not.</summary>
    public bool Answers(ShopHit h) => h.Part switch
    {
        ShopPart.ScrollUp => Scroll.First > 0,
        ShopPart.ScrollDown => Scroll.First < Scroll.Last,
        _ => true,
    };

    public void MouseMove(double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        padLit = ShopHit.None;
        if (figureButton >= 0) { Say("OnAvatarMouseMove", figureButton, x - pressX, y - pressY); return; }
        if (Scroll.Dragging) { Scroll.Drag(y); return; }
        SetHover(HitTest(x, y));
    }
    public void MouseGone()
    {
        padLit = ShopHit.None;
        SetHover(ShopHit.None);
        Drop();
    }
    public void PressedOutside() { }

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        SetPressed(hover);
        pressedOn = On(hover);
        switch (hover.Part)
        {
            case ShopPart.DragBar: barTaken = true; WindowDrag?.Invoke(); break;
            case ShopPart.Figure: TakeFigure(0, x, y); break;
            // the whole box takes the cursor, also its edge around the text field
            case ShopPart.Search: if (!SearchFocused) SearchFocus?.Invoke(true); break;
            case ShopPart.ScrollUp or ShopPart.ScrollDown or ShopPart.Thumb or ShopPart.Track:
                Scroll.Press(ScrollOf(hover.Part), y);
                if (hover.Part != ShopPart.Thumb) Rehover();
                Wake();
                break;
        }
    }

    public void MouseUp(double x, double y, bool shift)
    {
        var from = pressed;
        var item = pressedOn;
        var held = hover;
        Drop();
        MouseMove(x, y);
        // the button was let go on another part than it was pressed on: that part's tooltip was held back until now
        if (from.Part != ShopPart.None && hover == held && hover != from && hover.Part != ShopPart.None) Hovered?.Invoke(hover, hover);
        if (from.Part == ShopPart.None || hover != from || !Equals(item, On(from))) return;
        Click(from, x, y, shift);
    }

    /// <summary>A page tab picked without the mouse, as a click on it.</summary>
    public void PickTab(int tab) { if (Enabled && tab >= 0 && tab < Tabs.Count) Click(new ShopHit(ShopPart.Tab, tab), 0, 0, false); }

    /// <summary>A category picked by its place in the controller's list, as a click on its line.</summary>
    public void PickCategory(int row)
    {
        int line = Array.FindIndex(lines, l => l.Row == row);
        if (Enabled && line >= 0) Click(new ShopHit(ShopPart.Category, line), 0, 0, false);
    }

    /// <summary>The product a part of the list stands for, null when there is none.</summary>
    public ShopRow RowAt(ShopHit at) => at.OnProduct && at.Index >= 0 && at.Index < rows.Count ? rows[at.Index] : null;

    // a product the player can act on: the window answers, and it is not one that is only shown
    ShopRow ForSale(int product) => Enabled && RowAt(new ShopHit(ShopPart.Cell, product)) is { } row && !ShowsOnly(row) ? row : null;

    // what a click does, for whoever asks: the mouse or a button of another layout. A product is its place in the whole list

    /// <summary>Asks to buy a product; the controller asks for the count, checks the money and sends it.</summary>
    public void Buy(int product) { if (ForSale(product) is { } row) Say("onBuyItem", row, product); }
    /// <summary>Tries a product on, or shows it.</summary>
    public void Use(int product) { if (ForSale(product) is { } row) Say("onUsePreview", row); }
    /// <summary>Tries a product on while the preview is up, and buys nothing.</summary>
    public void TryOn(int product) { if (ForSale(product) is { } row) Say("onRightClick", row); }
    /// <summary>Puts a product's link into the chat.</summary>
    public void Link(int product) { if (ForSale(product) is { } row) Say("onUseLink", row); }
    /// <summary>Opens the preview of a product.</summary>
    public void Preview(int product)
    {
        if (!Enabled || RowAt(new ShopHit(ShopPart.Preview, product)) is not { } row || !HasPreview(row)) return;
        Say("onClickPreview", row);
        if (!ShowsOnly(row)) Say("onUsePreview", row);
    }
    /// <summary>Sells what a slot of the bag holds, by the slot's binding.</summary>
    public void Sell(string binding) { if (Enabled) Say("onSell", binding); }
    /// <summary>Searches for the text in the field.</summary>
    public void Search() { if (Enabled) Say("onSearch", SearchText); }
    /// <summary>Shows only what the player can use, or everything again.</summary>
    public void ToggleUsable()
    {
        if (!Enabled) return;
        UsableOnly = !UsableOnly;
        Mark(ShopDirty.Usable);
        Say("onCheckEnableItems", UsableOnly);
    }
    /// <summary>Asks for new products now.</summary>
    public void Restock() { if (Enabled && ResetButtonShown) Say("onResetList"); }

    // the character of the capsule shop
    /// <summary>The character takes one of its poses.</summary>
    public void PickPose(int pose)
    {
        if (!Enabled || !PosesShown || pose == SelectedPose || pose < 0 || pose >= ShopLayout.PoseCount) return;
        SelectedPose = pose;
        Mark(ShopDirty.Poses);
        Say("OnAvatarClickPose", pose);
    }
    /// <summary>Takes everything off, puts the player's own things on again, or the capsule's main items.</summary>
    public void UnequipAll() { if (Enabled && FigureShown) Say("onClickUnequipAll"); }
    public void ShowMyEquip() { if (Enabled && FigureShown) Say("onClickShowMyEquip"); }
    public void ShowMainItems() { if (Enabled && MainItemsShown) Say("onClickShowMainItems"); }
    /// <summary>Takes one of the tried on things off, by its place in the column.</summary>
    public void Unequip(int place) { if (Enabled && place >= 0 && place < worn.Count) Say("onUnequip", worn[place].Slot, worn[place]); }

    void Click(ShopHit at, double x, double y, bool shift)
    {
        switch (at.Part)
        {
            case ShopPart.Close: CloseAsked?.Invoke(); break;
            case ShopPart.Guide: GuideAsked?.Invoke(); break;
            case ShopPart.Tab:
                if (at.Index == SelectedTab) break;
                SelectedTab = at.Index;
                Mark(ShopDirty.Tabs);
                Say("onChangeTab", Tabs[at.Index].Group);
                break;
            case ShopPart.Category:
                if (at.Index == SelectedLine) break;
                SelectedLine = at.Index;
                Mark(ShopDirty.Categories);
                Say("onChangeCategory", lines[at.Index].Row);
                break;
            case ShopPart.Usable: ToggleUsable(); break;
            case ShopPart.SearchGo:
                Search();
                SearchFocus?.Invoke(false);
                break;
            case ShopPart.Cell: if (shift) Link(at.Index); else Use(at.Index); break;
            case ShopPart.Buy:
                if (!TakePress(at.Index)) break;
                Buy(at.Index);
                if (shift) Link(at.Index);     // the original asks for both, and the question box stays open under the chat line
                break;
            case ShopPart.Preview: Preview(at.Index); break;
            case ShopPart.Reset: Restock(); break;
            case ShopPart.Pose: PickPose(at.Index); break;
            case ShopPart.UnequipAll: UnequipAll(); break;
            case ShopPart.MyEquip: ShowMyEquip(); break;
            case ShopPart.MainItems: ShowMainItems(); break;
            case ShopPart.WornDelete: Unequip(at.Index); break;
        }
    }

    /// <summary>How long a price button is deaf after a press it took, in ms: a double click buys once. The other products' buttons and
    /// the right button are not held.</summary>
    public const int BuyAgainAfter = 500;
    readonly Dictionary<(int Kind, int Serial), long> pricePressed = new();

    bool TakePress(int product)
    {
        if (ForSale(product) is not { } row) return false;
        long now = Clock();
        if (pricePressed.TryGetValue((row.Kind, row.Serial), out long at) && now - at < BuyAgainAfter) return false;
        pricePressed[(row.Kind, row.Serial)] = now;
        return true;
    }

    /// <summary>The right button on a product buys it, as its price button does; in the capsule shop it only shows it.</summary>
    public void RightDown(double x, double y)
    {
        if (pressed.Part != ShopPart.None) return;
        MouseMove(x, y);
        if (hover.Part == ShopPart.Figure) { TakeFigure(1, x, y); return; }
        (rightPressed, rightOn) = (hover, On(hover));
    }
    public void RightUp(double x, double y)
    {
        if (figureButton == 1)
        {
            DropFigure();
            if (x < 0 && y < 0) MouseGone(); else MouseMove(x, y);
            return;
        }
        var (from, item) = (rightPressed, rightOn);
        (rightPressed, rightOn) = (ShopHit.None, null);
        if (!from.OnProduct || pressed.Part != ShopPart.None) return;
        var at = HitTest(x, y);
        if (!at.OnProduct || at.Index != from.Index || !Equals(item, On(at))) return;
        if (Form == ShopForm.Gacha) TryOn(at.Index); else Buy(at.Index);
    }

    public bool Wheel(double x, double y, int notches)
    {
        if (!Enabled || notches == 0 || Pressing) return false;
        if (HitTest(x, y).Part == ShopPart.Figure) { Say("OnAvatarMouseWheel", Math.Sign(notches)); return true; }
        if (!Layout.List.Has(x, y)) return false;
        Scroll.Wheel(notches);
        MouseMove(x, y);
        return true;
    }

    public void Advance(double dt)
    {
        if (!Scroll.Repeating) return;
        Scroll.Advance(dt, hover == pressed);
        Rehover();
    }
}
