using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bag and the equipment on a phone: from the left the chosen item (or the character's page), the worn equipment around the
/// figure, the bag's slots, its categories. It shows what <see cref="InventoryController"/> says through <see cref="IBagWindow"/>
/// and what the character window's controller says through <see cref="PhoneWorn"/>; a tap on an item only chooses it, its
/// buttons act (PhoneBagWindow.Actions.cs).
/// </summary>
public sealed partial class PhoneBagWindow : PhoneWindow, IBagWindow
{
    /// <summary>The window's width at the size the layout is given in.</summary>
    public const int LayoutWidth = 2826;
    const string Menu = "component_v1#export_common_mainmanu@", KindMark = "uimyinfodialog#UIMyInfoDialog_slotbg_";
    public const string TitlePicture = Menu + "10", Plus = "uimyinfodialog#myinfo_button_statpoint_plus:dark",
        MesoPicture = "component_v1#export_icon_meso", MeratPicture = "component_v1#export_icon_merat";

    /// <summary>The picture of an empty slot of the equipment.</summary>
    public static string KindPicture(string kind) => KindMark + kind;
    /// <summary>The picture of a place that takes nothing in this version of the game.</summary>
    public const string ClosedPicture = KindMark + "lock";

    /// <summary>The picture of a category, null for one that has a name only.</summary>
    internal static string CategoryPicture(int tab) => tab >= 0 && tab < CategoryFrames.Length && CategoryFrames[tab] is >= 0 and var f ? Menu + f : null;

    /// <summary>Of each tab of the bag, the frame of the menu's pictures.</summary>
    static readonly int[] CategoryFrames = CategoryFramesOf();

    static int[] CategoryFramesOf()
    {
        var f = Enumerable.Repeat(-1, ItemBook.Tabs).ToArray();
        foreach (var (tab, frame) in new[]
                 {
                     (0, 0), (1, 570), (2, 450), (3, 210), (4, 460), (5, 30), (6, 130), (7, 420), (8, 319), (9, 170), (10, 60), (11, 540), (12, 500), (13, 590),
                     (14, 580), (ItemBook.InstrumentTab, 460), (ItemBook.ScoreTab, 299), (ItemBook.SurvivalTab, 200),
                 })
            if (tab >= 0 && tab < f.Length) f[tab] = frame;
        return f;
    }

    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = new[]
        {
            TitlePicture, Plus, MesoPicture, MeratPicture, ClosedPicture,
        }
        .Concat(Enumerable.Range(0, ItemBook.Tabs).Select(CategoryPicture).Where(p => p != null)).Concat(MyInfoController.SlotKinds.Select(KindPicture)).Distinct().ToArray();

    readonly InventoryController bag;
    public PhoneWorn Worn { get; }
    public PhoneArea Details { get; }
    public PhoneArea Middle { get; }
    public PhoneArea Grid { get; }
    public PhoneArea Kinds { get; }

    // ---- set by the host

    public Action<string, object[]> Report;
    public Action<int> TabSelected;
    public Action<bool> SearchFocus, WindowFocus;
    public Action<string> SearchTextSet;
    public Func<int, List<(string, object)>, bool> SlotMembers;
    public Func<int, long> ItemAt;
    public Func<UiHost, Ms2.Avm2.AsObject> Opening;
    public Func<string, string> Translate;

    // ---- the quick slots, set by the hud

    public int QuickSlots;
    /// <summary>The picture in a quick slot ("" for none), and whether the player may fill it.</summary>
    public Func<int, string> QuickIcon;
    public Func<int, bool> QuickFree;
    /// <summary>Puts the item of a bag slot into a quick slot.</summary>
    public Action<int, int> PutQuick;

    readonly int columns, cell, dollCell, dollWidth;

    public PhoneBagWindow(PhoneKit kit, InventoryController bag, PhoneWorn worn) : base(kit)
    {
        (this.bag, Worn) = (bag, worn);
        int g = M.Gap, side = Math.Max(M.S(248), M.Button), least = M.S(840), middle = M.S(794);
        int rows = Math.Max(1, (int)Math.Floor((ContentHeight + g) / (double)(M.S(188) + g) + 0.02));
        cell = (ContentHeight - (rows - 1) * g) / rows;
        dollCell = (ContentHeight - 5 * g) / 6;
        columns = 4;
        int Left() => Inside.W - side - middle - 3 * g - (columns * cell + (columns + 1) * g);
        while (columns > 3 && Left() < least) columns--;
        // the places around the figure grow with the height: where they take the figure's room, the details give what they can spare
        int figure = (int)Math.Ceiling(FigureRoom.H * FigureShape);
        middle += Math.Clamp(2 * (2 * g + dollCell) + figure - middle, 0, Math.Max(0, Left() - least));
        Kinds = AddArea("categories", Inside.Right - side, side, list: true);
        int grid = columns * cell + (columns + 1) * g;
        Grid = AddArea("bag", Kinds.Box.X - g - grid, grid, list: true);
        Middle = AddArea("character", Grid.Box.X - g - middle, middle);
        Details = AddArea("details", Inside.X, Middle.Box.X - g - Inside.X, list: true);
        (MoneyEdges, SearchEdges, CloseEdges) = (Middle.Box, Grid.Box, Kinds.Box);
        dollWidth = Middle.Box.W - 2 * (2 * g + dollCell);
        if (worn != null) worn.Changed = OnWorn;
    }

    string Tr(string key) => Translate?.Invoke(key) ?? key;
    string Own(string name) => Tr(InventoryController.OfferKey + name);

    /// <summary>The window's own texts, once the translator is there.</summary>
    public void Start()
    {
        SetTitle(Tr("$s_inventory_title"), TitlePicture);
        SearchHint = Own("search");
        if (bag.Model?.Tables.Common("s_common_max_size") is { Length: > 0 } most) MostLabel = most;
        Money();
    }

    // ---- what is chosen

    int slot = -1;
    string binding;
    long uid;
    bool recheck;
    /// <summary>The worn item the chosen one would take the place of.</summary>
    string replaced;
    int sheetTab;
    bool page;

    /// <summary>The chosen slot of the bag, -1 for none; the chosen place of the equipment, null for none.</summary>
    public int ChosenSlot => slot;
    public string ChosenWorn => binding;
    /// <summary>The details show the character instead of an item.</summary>
    public bool ShowsCharacter => page;

    /// <summary>Chooses a slot of the bag. An empty one chooses nothing.</summary>
    public void ChooseSlot(int i) => Choose(ItemAt?.Invoke(i) is > 0 and var id ? i : -1, null, ItemAt?.Invoke(i) ?? 0);
    public void ChooseWorn(string place) => Choose(-1, Worn.ItemAt?.Invoke(place) is > 0 ? place : null, Worn.ItemAt?.Invoke(place) ?? 0);

    void Choose(int s, string b, long id)
    {
        bool same = s == slot && b == binding && id == uid && !page;
        (slot, binding, uid) = (s, b, id);
        if (same) return;
        (sheetTab, page) = (0, false);
        ChosenChanged();
        Details.List.Scroll.Jump(0);
        Mark(Middle);
    }

    void ChosenChanged()
    {
        replaced = slot >= 0 && bag.SlotItem(slot) is { } item && bag.WornCompare(item) is { } other ? Worn?.Holds(other.Uid) : null;
        if (replaced == null) sheetTab = 0;
        Mark(Details);
        Frames();
    }

    void Frames()
    {
        foreach (var p in Grid.List.Parts) p.Chosen = slot >= 0 && p.Slot == slot;
        foreach (var p in Middle.Parts) FrameOf(p);
        Reframe(Grid);
        Reframe(Middle);
    }

    void FrameOf(PhonePart p)
    {
        if (p.Binding == null) return;
        p.Chosen = p.Binding == binding;
        p.Marked = p.Binding == replaced;
    }

    /// <summary>An item that moved (put on, taken off, sorted) stays the chosen one. One that is gone chooses nothing, and is
    /// chosen again should it come back: the bag loses an item a moment before the equipment has it.</summary>
    protected override void BeforeSettle()
    {
        if (!recheck) return;
        recheck = false;
        if (uid == 0) return;
        if (!(binding != null ? Worn.ItemAt?.Invoke(binding) == uid : slot >= 0 && ItemAt(slot) == uid))
        {
            int s = -1;
            for (int i = 0; i < slots && s < 0; i++) if (ItemAt(i) == uid) s = i;
            (slot, binding) = (s, s < 0 ? Worn?.Holds(uid) : null);
        }
        ChosenChanged();
    }

    void Recheck()
    {
        recheck = true;
        Mark(Details);
    }

    // ---- the areas

    protected override void Build(PhoneArea a)
    {
        if (a == Kinds) BuildKinds(a);
        else if (a == Grid) BuildGrid(a);
        else if (a == Middle) BuildMiddle(a);
        else if (page) BuildPage(a);
        else BuildDetails(a);
    }

    void BuildKinds(PhoneArea a)
    {
        var cells = new List<PhoneKit.Cell>(tabs.Length);
        for (int i = 0; i < tabs.Length; i++)
        {
            int n = i;
            string icon = CategoryPicture(tabs[i].Tab);
            cells.Add(new PhoneKit.Cell("category " + i, Tr(tabs[i].Label), () => Open(n), Icon: icon != null && Kit.Font.Shape(icon) > 0 ? icon : null));
        }
        Kit.Column(a, "categories", a.Box.Less(M.CellGap), M.S(204), cells, tab);
        if (showKind && (uint)tab < (uint)a.List.Parts.Count)
        {
            showKind = false;
            a.List.Show(a.List.Parts[tab]);
        }
        for (int i = 0; i < a.List.Parts.Count && i < tabNew.Length; i++)
        {
            a.List.Parts[i].Dot = tabNew[i];
            // one that is not on the first page shows at the cell that goes on
            if (tabNew[i] && a.List.Parts[i].Box.Bottom > a.List.View.H && a.Find("categories next") is { } next) next.Dot = true;
        }
    }

    /// <summary>"Dismantle" stands in the bag's "More", not under the slots.</summary>
    bool breakInMenu;

    void BuildGrid(PhoneArea a)
    {
        Kit.Slots(a.List, ContentOf(a), columns, cell, slots, SlotPart, ChooseSlot);
        a.List.Bar = a.List.Content > a.List.View.H ? new PhoneRect(a.Box.Right - M.S(11), a.List.View.Y, M.S(6), a.List.View.H) : default;
        foreach (var p in a.List.Parts)
        {
            int n = p.Slot;
            p.Chosen = slot >= 0 && n == slot;
            p.Hold = () => MoveFrom(n);
        }
        var foot = new List<PhoneKit.Cell>
        {
            new("expand", expand, () => Press("m_slotExpand", new object[] { (uint)tab < (uint)tabs.Length ? Tr(tabs[tab].Label) : "" }), Icon: Plus),
            new("sort", Tr("$s_inventory_range"), () => Press("m_range")),
            new("dismantle", Tr("$s_inventory_item_break"), () => Press("m_itemBreak"), Why("m_itemBreak")),
            new("bag more", Own("more"), GridMenu),
        };
        // under three columns there is no room to read four buttons
        breakInMenu = !Kit.RowHolds(foot, FootOf(a).W);
        if (breakInMenu) foot.RemoveAt(2);
        Kit.ButtonRow(a.Parts, "bag foot", FootOf(a), foot, M.Small, column: true);
    }

    static string SlotPart(int i) => "slot " + i;

    /// <summary>Column (0 left, 1 right) and row of a place around the figure, as the character window has them.</summary>
    static (int Column, int Row) WornPlace(int i, bool badges) =>
        !badges || i < 9 ? (i & 1, i >> 1) : i == 9 ? (0, 5) : (1, i - 6);

    /// <summary>The figure's width for its height at the reference, and the least one that has its hands and what they hold in it.</summary>
    const double FigureShape = 0.69, FigureLeast = 0.55;

    /// <summary>The height there is for the figure.</summary>
    (int Y, int H) FigureRoom
    {
        get
        {
            int top = ContentTop + M.S(24) + 2 * M.Gap;
            return (top, ContentTop + 4 * dollCell + 3 * M.Gap - top);
        }
    }

    /// <summary>Where the figure stands: as high as its room, but never so high that its sides would be cut off.</summary>
    public PhoneRect Figure
    {
        get
        {
            var (y, h) = FigureRoom;
            int high = Math.Min(h, (int)(dollWidth / FigureLeast));
            return new PhoneRect(Middle.Box.X + 2 * M.Gap + dollCell, y + (h - high) / 2, dollWidth, high);
        }
    }

    /// <summary>The height of the picture the figure is taken from: its view leaves a wide empty rim over and under it, and the
    /// same part of that is cut off on both sides, so that the figure is a fifth larger.</summary>
    public int FigurePicture => Figure.H * 6 / 5 / 2 * 2;

    void BuildMiddle(PhoneArea a)
    {
        if (Worn == null) return;
        int g = M.Gap, left = a.Box.X + g, right = a.Box.Right - g - dollCell, x = left + dollCell + g;
        for (int i = 0; i < Worn.Slots.Count; i++)
        {
            var (place, kind) = Worn.Slots[i];
            var (column, row) = WornPlace(i, Worn.Badges);
            if (row > 5) continue;
            var box = new PhoneRect(column == 0 ? left : right, ContentTop + row * (dollCell + g), dollCell, dollCell);
            bool has = Worn.ItemAt?.Invoke(place) > 0;
            var p = Kit.SlotAt("worn " + place, 1000 + i, box, has ? () => ChooseWorn(place) : null);
            p.Binding = place;
            if (!has)
            {
                p.Look = PhoneLook.None;
                string picture = Worn.Closed(place) ? ClosedPicture : KindPicture(kind);
                if (Kit.Font.Shape(picture) is > 0 and var shape)
                {
                    int w = shape >= 1 ? box.W : (int)Math.Round(box.W * shape), h = shape >= 1 ? (int)Math.Round(box.H / shape) : box.H;
                    p.Icons.Add(new PhoneIcon(picture, new PhoneRect(box.X + (box.W - w) / 2, box.Y + (box.H - h) / 2, w, h)));
                }
            }
            FrameOf(p);
            a.Parts.Add(p);
        }
        if (Worn.GearScore.Length > 0) BuildScore(a, x);
        int y = ContentTop + 4 * (dollCell + g);
        bool closet = Worn.Has(CharacterPart.Closet);
        a.Parts.Add(Kit.Button("character", new PhoneRect(x, y, dollWidth, dollCell), Word("s_character_ability_character_category_name", "character"), ShowPage, page ? PhoneLook.CellOn : PhoneLook.Grey, size: M.Big));
        if (closet) a.Parts.Add(Kit.Button("wardrobe", new PhoneRect(x, y + dollCell + g, dollWidth, dollCell), Own("wardrobe"), () => Worn.ClosetAsked?.Invoke(), size: M.Big));
        var cells = new List<PhoneKit.Cell>(Worn.Tabs.Count);
        for (int i = 0; i < Worn.Tabs.Count; i++)
        {
            int n = i;
            cells.Add(new PhoneKit.Cell("set " + i, Tr(Worn.Tabs[i].Label), () => Worn.SelectTab(n)));
        }
        if (cells.Count > 0) Kit.TabRow(a.Parts, "sets", FootOf(a), cells, Worn.Tab, M.Big);
    }

    /// <summary>The gear score's name and number stand as one group over the figure.</summary>
    void BuildScore(PhoneArea a, int x)
    {
        string label = PhoneMarkup.Text(Tr("$s_myInfo_label_item_level"));   // the text has the desktop's colour in it
        int small = M.S(36), big = M.Big, y = ContentTop + M.S(24);
        double number = Kit.Width(Worn.GearScore, big), room = dollWidth - number - M.Gap;
        while (small > M.Least && Kit.Width(label, small) > room) small--;
        label = Kit.Cut(label, small, room);
        double at = x + (dollWidth - number - M.Gap - Kit.Width(label, small)) / 2;
        var name = Kit.Text("gear score name", label, small, PhoneKit.Gold, (int)Math.Round(at), y);
        a.Parts.Add(name);
        a.Parts.Add(Kit.Text("gear score", Worn.GearScore, big, PhoneKit.White, name.Box.Right + M.Gap, y));
    }

    string Word(string key, string own) => bag.Model?.Tables.Common(key) is { Length: > 0 } s ? s : Own(own);

    void OnWorn(PhoneWorn.Part part, int i)
    {
        switch (part)
        {
            case PhoneWorn.Part.Slots: Recheck(); Mark(Middle); break;
            // an empty place has no frame and no tap: the area is laid out again
            case PhoneWorn.Part.Slot: Recheck(); Mark(Middle); break;
            default:
                // a level or a job gained changes what the chosen item's button says
                if (page || Worn.Level != level || Worn.Job != job) Mark(Details);
                (level, job) = (Worn.Level, Worn.Job);
                if (Worn.Has(CharacterPart.Closet) != closetShown) { closetShown = !closetShown; Mark(Middle); }
                break;
        }
    }
    bool closetShown;
    int level;
    string job = "";

    // ---- the money

    string mesos = "0";
    long merats = -1, redMerats;

    /// <summary>Called every frame: the merets have no event of their own. Nothing happens while the sum stays.</summary>
    public void Watch(PlayerState pc)
    {
        if (pc == null) return;
        WatchOffer();
        long now = Shop.CurrencyWallet.Merat(pc), red = pc.RedMerat;
        if (now == merats && red == redMerats) return;
        (merats, redMerats) = (now, red);
        Money();
        if (PopupName == "merets") MeratList();
    }

    void Money()
    {
        if (merats < 0) SetMoney(new PhoneMoney[] { new("mesos", MesoPicture, mesos) });
        else SetMoney(new PhoneMoney[] { new("mesos", MesoPicture, mesos), new("merets", MeratPicture, Thousands(merats), MeratList) });
    }

    static string Thousands(long n) => n.ToString("#,##0", CultureInfo.InvariantCulture);

    /// <summary>The kinds of merets the player has, with the amount of each.</summary>
    void MeratList()
    {
        if (bag.Pc is not { } pc) return;
        var rows = new List<(string, string)>();
        string Common(string key) => bag.Model?.Tables.Common(key) ?? "";
        if (pc.MeratWallet is { } wallet)
            for (int i = 0; i < wallet.Length && i < MeratNames.Length; i++)
                if (wallet[i] != 0 || i == 0) rows.Add((Common(MeratNames[i]), Thousands(wallet[i])));
        if (bag.Model?.IsFeatureEnabled(Feature.RedMerat) == true) rows.Add((Common("s_common_meratname_red"), Thousands(pc.RedMerat)));
        ShowAmounts("merets", Own("merets"), MoneyEdges, rows, MeratPicture);
    }
    static readonly string[] MeratNames = { "s_common_meratname_cash", "s_common_meratname_free", "s_common_meratname_market", "s_common_meratname_event" };

    // ---- the search

    string searchText = "";
    IReadOnlyList<string> found = Array.Empty<string>();

    /// <summary>The size of the typed text.</summary>
    public int SearchTextSize => M.S(42);

    /// <summary>The typed text changed (the field's own change).</summary>
    public void SearchChanged(string text)
    {
        searchText = text ?? "";
        if (searchText.Length == 0) Found(Array.Empty<string>());
        ShowSearch(searchText, SearchFocused);
    }

    /// <summary>The names found stay open: a press on one of them takes the focus from the field before the window hears of it. A tap
    /// beside them closes them, like any list of the window.</summary>
    public void SearchFocusChanged(bool on)
    {
        if (on) StopPlacing();
        ShowSearch(searchText, on);
    }

    protected override void SearchTapped() => SearchFocus?.Invoke(true);
    protected override void SearchCleared()
    {
        SearchTextSet?.Invoke("");
        SearchChanged("");
    }

    /// <summary>What the player had before them, for the same window laid out again: the tab, the chosen item, how far down the list
    /// is (of its length), the search and whether somebody types.</summary>
    public readonly record struct Place(int Tab, int Slot, string Worn, bool Character, double Down, string Search, bool Typing);

    public Place State
    {
        get => new(tab, slot, binding, page, Grid.List.Scroll.Max > 0 ? Grid.List.Scroll.Offset / (double)Grid.List.Scroll.Max : 0, searchText, SearchFocused);
        set
        {
            Open(value.Tab);
            Settle();
            if (value.Slot >= 0) ChooseSlot(value.Slot);
            else if (value.Worn != null) ChooseWorn(value.Worn);
            else if (value.Character) ShowPage();
            Grid.List.Scroll.Jump((int)Math.Round(value.Down * Grid.List.Scroll.Max));
            Mark(Grid);
            ListMoved?.Invoke(Grid);
            if (value.Search.Length > 0)
            {
                SearchTextSet?.Invoke(value.Search);
                SearchChanged(value.Search);
            }
            if (value.Typing) SearchFocus?.Invoke(true);
        }
    }

    void Found(IReadOnlyList<string> names)
    {
        found = names;
        if (names.Count == 0) { if (PopupName == "found") ClosePopup(); }
        else if (PopupName == "found") Mark(Popup);
        else OpenPopup("found", Grid.Box, BuildFound);
    }

    void BuildFound()
    {
        int pitch = M.Button + M.CellGap, most = Math.Max(1, (Inside.H - 4 * M.Gap) / pitch), shown = Math.Min(found.Count, most);
        var inside = PopupPanel(Grid.Box.X, Inside.Y, Grid.Box.W, shown * pitch - M.CellGap + 2 * M.Gap);
        var list = Popup.List;
        list.View = inside;
        list.Row = pitch;
        list.Content = found.Count * pitch - M.CellGap;
        for (int i = 0; i < found.Count; i++)
        {
            string name = found[i];
            list.Parts.Add(Kit.Button("found " + i, new PhoneRect(0, i * pitch, inside.W, M.Button), name, () => Search(name), PhoneLook.Cell, size: M.S(42)));
        }
        if (found.Count > shown) list.Bar = new PhoneRect(Popup.Box.Right - M.S(11), inside.Y, M.S(6), inside.H);
    }

    /// <summary>Goes to the item of a name: the bag opens its tab and marks it, nothing is hidden.</summary>
    void Search(string name)
    {
        ClosePopup();
        SearchTextSet?.Invoke(name);
        SearchChanged(name);
        Found(Array.Empty<string>());
        SearchFocus?.Invoke(false);
        SearchNow();
    }

    public void SearchNow() { if (searchText.Length > 0) Report?.Invoke("onItemSearch", new object[] { searchText }); }

    // ---- what the controller sets

    BagTab[] tabs = Array.Empty<BagTab>();
    bool[] tabNew = Array.Empty<bool>();
    int tab = -1, slots;
    string expand = "";
    readonly Dictionary<string, (bool Enabled, string Tooltip)> buttons = new();
    readonly HashSet<string> hidden = new();

    public int Slots => slots;
    public int Columns => columns;
    public IReadOnlyList<BagTab> Tabs => tabs;
    public int Tab => tab;

    /// <summary>The list of the categories moves to the open one when it is laid out next: at the window's first open it has no cells yet.</summary>
    bool showKind;

    void Open(int i)
    {
        if (i == tab || (uint)i >= (uint)tabs.Length) return;
        tab = i;
        StopPlacing();
        (slot, uid) = binding != null ? (-1, uid) : (-1, 0);
        Mark(Kinds);
        Mark(Grid);
        ChosenChanged();
        Grid.List.Scroll.Jump(0);
        showKind = true;
        TabSelected?.Invoke(i);
    }

    Ms2.Avm2.AsObject IBagWindow.Open(UiHost host) => Opening?.Invoke(host);
    void IBagWindow.SetCanDrag(bool on) { }
    (double Width, double Height) IBagWindow.CentredSize => default;
    bool IBagWindow.CoversStage => true;
    void IBagWindow.SetTabs(IReadOnlyList<BagTab> list)
    {
        tabs = list.ToArray();
        tabNew = new bool[tabs.Length];
        if (tab >= tabs.Length) tab = -1;
        Mark(Kinds);
    }
    void IBagWindow.Start(int tabButton, bool devMode) => Open(tabButton);
    void IBagWindow.SelectTab(int tabButton) => Open(tabButton);
    void IBagWindow.SetTabNew(int tabButton, bool on)
    {
        if ((uint)tabButton >= (uint)tabNew.Length || tabNew[tabButton] == on) return;
        tabNew[tabButton] = on;
        Mark(Kinds);
    }

    void IBagWindow.SetButtons(InventoryButtonState s)
    {
        buttons["m_itemEnchant"] = (s.bItemEchant, "");
        buttons["m_itemBreak"] = (s.bItemBreak, s.itemBreakToolTip ?? "");
        buttons["m_itemLock"] = (s.bItemLock, "");
        buttons["m_itemRemakeOption"] = (s.bRemakeOption, "");
        buttons["m_unlimitedEnchant"] = (s.bUnlimitedEnchant, "");
        buttons["m_itemSocketAndGem"] = (s.bGem, "");
        buttons["m_openBank"] = (s.bOpenBank, s.openBankTooltip ?? "");
        Mark(Grid);
        Mark(Details);
    }
    bool IBagWindow.BreakEnabled => !buttons.TryGetValue("m_itemBreak", out var b) || b.Enabled;
    void IBagWindow.SetBreakTooltip(string text)
    {
        buttons["m_itemBreak"] = (((IBagWindow)this).BreakEnabled, text ?? "");
        Mark(Grid);
    }
    void IBagWindow.HideButton(string name) { if (hidden.Add(name)) Mark(Grid); }
    void IBagWindow.LayoutButtons() { }
    void IBagWindow.SetMesos(string text)
    {
        if (mesos == (text ?? "")) return;
        mesos = text ?? "";
        Money();
    }
    void IBagWindow.SetExpandText(string text)
    {
        if (expand == (text ?? "")) return;
        expand = text ?? "";
        Mark(Grid);
    }
    void IBagWindow.PlayExpandEffect() { }
    void IBagWindow.SetSlots(int count)
    {
        slots = count;
        cooldowns.Clear();
        Mark(Grid);
        Recheck();
    }
    void IBagWindow.SlotChanged(int i)
    {
        cooldowns.Remove(i);
        MarkSlot(Grid, i);
        if (uid != 0 || i == slot) Recheck();
    }
    void IBagWindow.ScrollToRow(int row)
    {
        Settle();
        int first = row * BagWindow.Columns;
        if ((uint)first < (uint)Grid.List.Parts.Count) Grid.List.Show(Grid.List.Parts[first]);
        ListMoved?.Invoke(Grid);
    }
    /// <summary>The slot the search found is chosen too, so that it is seen among the others.</summary>
    void IBagWindow.ShowSlot(int i)
    {
        Settle();
        if ((uint)i < (uint)Grid.List.Parts.Count) Grid.List.Show(Grid.List.Parts[i]);
        ListMoved?.Invoke(Grid);
        ChooseSlot(i);
    }
    string IItemSearchField.SearchText => searchText;
    bool IItemSearchField.SearchFocused => SearchFocused;
    void IItemSearchField.FocusSearch(bool on) => SearchFocus?.Invoke(on);
    void IItemSearchField.ClearSearch() => SearchCleared();
    void IItemSearchField.SetCandidates(IReadOnlyList<string> names) => Found(names);
    void IItemSearchField.FocusWindow(bool on) => WindowFocus?.Invoke(on);

    // ---- cooldowns

    sealed class Cooling(float remain, float total) { public float Remain = remain; public readonly float Total = total; }
    readonly Dictionary<int, Cooling> cooldowns = new();
    readonly List<int> ended = new();

    void IBagWindow.CooldownStart(int i, float remain, float total)
    {
        if (remain > 0 && total > 0) cooldowns[i] = new(remain, total); else cooldowns.Remove(i);
        MarkSlot(Grid, i);
    }
    void IBagWindow.CooldownEnd(int i) { if (cooldowns.Remove(i)) MarkSlot(Grid, i); }

    /// <summary>A slot was read to be drawn: a cooldown its members carry runs on in the window.</summary>
    public void SlotRead(int i, float remain, float total) { if (total > 0 && remain > 0) cooldowns[i] = new(remain, total); }

    /// <summary>The cooldown a slot of the bag shows, (0, 0) when none runs.</summary>
    public (float Remain, float Total) Cooldown(int i) => cooldowns.TryGetValue(i, out var c) ? (c.Remain, c.Total) : default;
    public override bool Counting => base.Counting || cooldowns.Count > 0;

    public override void Advance(double dt)
    {
        base.Advance(dt);
        if (cooldowns.Count == 0) return;
        ended.Clear();
        foreach (var (i, c) in cooldowns)
        {
            float before = c.Remain, remain = before - (float)dt;
            if (remain <= 0) { ended.Add(i); MarkSlot(Grid, i); continue; }
            c.Remain = remain;
            if (BagWindow.CooldownStep(remain, c.Total) != BagWindow.CooldownStep(before, c.Total) || BagWindow.TextStep(remain) != BagWindow.TextStep(before)) MarkSlot(Grid, i);
        }
        foreach (int i in ended) cooldowns.Remove(i);
    }

    /// <summary>The window goes: nothing of this visit stays for the next.</summary>
    public void Closed()
    {
        Rest();
        ClosePopup();
        (slot, binding, uid, replaced, sheetTab, page) = (-1, null, 0, null, 0, false);
        MarkAll();
    }
}
