using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// The black market on a phone: from the left what is searched for or the chosen thing with its price and button, the goods (or the
/// bag's slots while something is to be sold), the four pages. The state and what it asks for are the desktop window's
/// (<see cref="BlackMarketWindowState"/>), so are the questions before anything costs something. A tap on a listing only chooses it.
/// PhoneMarketWindow.Form.cs has the filters, PhoneMarketWindow.Goods.cs the lists, PhoneMarketWindow.Sheet.cs the details.
/// </summary>
public sealed partial class PhoneMarketWindow : PhoneTradeWindow
{
    /// <summary>The window's width at the size the layout is given in.</summary>
    public const int LayoutWidth = 2826;
    /// <summary>The slot name of the item laid out to be sold.</summary>
    public const string SaleKey = "sale";
    const string Emblem = "uishopdialog#UIShopDialog_emblem_shop";
    const string OwnKey = "$s_ms2godot_market_";

    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = new[] { Emblem, PhoneBagWindow.MesoPicture, PhoneBagWindow.MeratPicture }
        .Concat(new[] { 3, 9, 10 }.Select(c => ShopController.CurrencyIcon(c, 0, false).Icon).Where(n => n.Length > 0))
        .Concat(Enumerable.Range(0, ItemBook.Tabs).Select(PhoneBagWindow.CategoryPicture).Where(p => p != null)).Distinct().ToArray();

    public readonly PhoneMarketState State = new();
    readonly BlackMarketDialogController controller;
    public PhoneArea Details { get; }
    public PhoneArea Goods { get; }
    /// <summary>The bag's categories, only while its slots show.</summary>
    public PhoneArea Kinds { get; }
    public PhoneArea Pages { get; }

    // ---- set by the host and the hud

    /// <summary>The tooltip of a listing, or of the bag's item that is laid out.</summary>
    public Func<long, bool, IReadOnlyDictionary<string, object>> Tip;
    /// <summary>Shows a listing's item in the item preview, or links it into the chat.</summary>
    public Action<long> Preview, Link;
    /// <summary>The search field came or went.</summary>
    public Action SearchMoved;

    protected override PhoneArea SheetArea => Details;
    protected override UiModel Data => controller.Model;
    string Own(string name) => T(OwnKey + name);
    string Wait => Word("s_guild_search_last_request", T("$s_ms2godot_shop_wait"));
    string Ok => Word("s_word_ok", T("$s_ms2godot_shop_take"));

    readonly int side, middleLeft;

    public PhoneMarketWindow(PhoneKit kit, BlackMarketDialogController controller) : base(kit)
    {
        this.controller = controller;
        side = Math.Max(M.S(248), M.Button);
        Pages = AddArea("pages", Inside.Right - side, side, true);
        Kinds = AddArea("categories", Pages.Box.X - M.Gap - side, side, true);
        Details = AddArea("details", Inside.X, M.S(900), true);
        middleLeft = Details.Box.Right + M.Gap;
        Goods = AddArea("goods", middleLeft, Pages.Box.X - M.Gap - middleLeft, true);
        CloseEdges = Pages.Box;
        Edges();
        State.Changed = Changes;
        State.RowsMoved = Moved;
        State.ListMoved = Names;
        State.PageMoved = Turned;
        State.Stepped = () => StepBack() || BackToForm();
    }

    /// <summary>What the title bar has over the goods, and the room of the goods themselves.</summary>
    void Edges()
    {
        int g = M.Gap;
        bool kinds = Bag != null && Selling, search = Page == 0;
        var room = new PhoneRect(middleLeft, Inside.Y, (kinds ? Kinds.Box.X : Pages.Box.X) - g - middleLeft, Inside.H);
        if (Goods.Box != room || Kinds.Hidden == kinds)
        {
            Goods.Box = room;
            Kinds.Hidden = !kinds;
            Goods.List.Scroll.Jump(0);
            Mark(Frame);
            Mark(Goods);
            Mark(Kinds);
        }
        int whole = Pages.Box.X - g - middleLeft, half = (whole - g) / 2;
        bool had = !SearchEdges.Empty;
        MoneyEdges = new PhoneRect(middleLeft, Inside.Y, search ? half : whole, Inside.H);
        SearchEdges = search ? new PhoneRect(MoneyEdges.Right + g, Inside.Y, middleLeft + whole - MoneyEdges.Right - g, Inside.H) : default;
        if (had != search) { Mark(Bar); SearchMoved?.Invoke(); }
    }

    public int SearchTextSize => M.S(42);

    /// <summary>The words that wait for the translator.</summary>
    public void Start()
    {
        MostLabel = Word("s_common_max_size", MostLabel);
        SearchHint = T(State.HintOf(MarketField.Name));
        SetTitle(PhoneMarkup.Text(T("$s_blackmarket_title")), Kit.Font.Shape(Emblem) > 0 ? Emblem : null);
        MarkAll();
    }

    /// <summary>Shows what the window showed that this one replaces on a changed screen, as far as it is still there.</summary>
    public void Follow(PhoneMarketWindow before)
    {
        if (before.Page != Page) return;
        fromBag = before.fromBag && (Page != 1 || Bag != null);
        if (before.chosen != 0) for (int i = 0; i < State.RowCount; i++) if (State.IdAt(i) == before.chosen) (chosen, sheetTab) = (before.chosen, before.sheetTab);
        if (chosen == 0 && State.Sale != null) sheetTab = before.sheetTab;
        static double Down(PhoneArea a) => a.List.Scroll.Max > 0 ? a.List.Scroll.Offset / (double)a.List.Scroll.Max : 0;
        (goodsDown, detailsDown) = (before.goodsDown ?? Down(before.Goods), before.detailsDown ?? Down(before.Details));
        Edges();
        MarkAll();
    }
    double? goodsDown, detailsDown;      // how far down the lists of the window before were, until they are built here

    void TakePlace(PhoneArea area, ref double? down)
    {
        if (down is not { } d) return;
        down = null;
        area.List.Scroll.Jump(d * area.List.Scroll.Max);
        if (area == Goods && ChosenRow >= 0 && area.List.Parts.Find(p => p.Chosen) is { } card) area.List.Show(card);
    }

    /// <summary>The window is gone from its stage.</summary>
    public void Closed()
    {
        Rest();
        ClosePopup();
        CloseBag();
    }

    // ---- the pages

    public int Page => State.Page;
    /// <summary>The page of what the player sells shows the bag, not the own listings.</summary>
    public bool Selling => Page == 1 && fromBag;
    bool fromBag = true;
    bool Single => State.Setup.OneMesoUnit;

    void BuildPages()
    {
        var cells = new List<PhoneKit.Cell>();
        string items = PhoneBagWindow.CategoryPicture(1);
        foreach (bool mesos in State.Setup.Mesos ? new[] { false, true } : new[] { false })
            foreach (bool selling in new[] { false, true })
            {
                string tab = T(selling ? "$s_blackmarket_tab_register" : "$s_blackmarket_tab_search");
                string label = State.Setup.Mesos ? T(mesos ? "$s_blackmarket_meso" : "$s_blackmarket_item") + "\n" + tab : tab;
                string icon = mesos ? PhoneBagWindow.MesoPicture : items;
                cells.Add(new((mesos ? "mesos " : "items ") + (selling ? "sell" : "search"), label.Replace('\n', ' '), () => Open(selling, mesos), Icon: icon != null && Kit.Font.Shape(icon) > 0 ? icon : null));
            }
        Kit.Column(Pages, "pages", Pages.Box.Less(M.CellGap), Math.Max(M.S(230), M.Button), cells, (State.Mesos ? 2 : 0) + (State.Selling ? 1 : 0));
    }

    /// <summary>Shows a page.</summary>
    public void Open(bool selling, bool mesos)
    {
        LeaveSearch();
        if (mesos != State.Mesos) State.PickGoods(mesos);
        if (selling != State.Selling) State.PickTab(selling);
    }

    void Turned()
    {
        nameWaits = false;
        ClosePopup();
        chosen = 0;
        sheetTab = 0;
        moneyOld = true;
        fromBag = true;
        if (Page != 1 && Bag != null) CloseBag();
        Goods.List.Scroll.Jump(0);
        Details.List.Scroll.Jump(0);
        Edges();
        MarkAll();
    }

    /// <summary>Of what is sold: the bag to choose from, or the listings there are.</summary>
    public void ShowOwn(bool listings)
    {
        if (Page != 1 || fromBag != listings) return;
        fromBag = !listings;
        chosen = 0;
        Goods.List.Scroll.Jump(0);
        Edges();
        Mark(Goods);
        Mark(Details);
        Mark(Kinds);
    }

    // ---- what is chosen

    long chosen;              // the number of the chosen listing, 0 for none

    /// <summary>The row of the chosen listing, -1 for none.</summary>
    public int ChosenRow
    {
        get
        {
            if (chosen != 0 && !Selling) for (int i = 0; i < State.RowCount; i++) if (State.IdAt(i) == chosen) return i;
            return -1;
        }
    }

    /// <summary>The bag slot of the item that is laid out, -1 for none.</summary>
    public int ChosenSlot
    {
        get
        {
            if (Bag == null || State.Sale is not { } sale) return -1;
            for (int i = 0; i < Bag.Slots; i++) if (Bag.Controller.ShownUidAt(i) == sale.Uid) return i;
            return -1;
        }
    }

    public void Choose(long id)
    {
        LeaveSearch();
        if (id != chosen) { Details.List.Scroll.Jump(0); sheetTab = 0; Hush(); }
        chosen = id;
        Mark(Goods);
        Mark(Details);
    }

    /// <summary>From a listing back to the filters.</summary>
    bool BackToForm()
    {
        if (chosen == 0) return false;
        Choose(0);
        return true;
    }

    // ---- the bag

    protected override void BagChanged() { Edges(); Mark(Kinds); Mark(Goods); Mark(Details); }
    protected override void BagTurned() { if (Selling) Goods.List.Scroll.Jump(0); }
    protected override void BagSlotChanged(int i) { if (Selling) MarkSlot(Goods, i); }
    protected override void BagLost()
    {
        if (Page == 1) fromBag = false;      // something else closed it: the own listings are left
        Edges();
        MarkAll();
    }

    /// <summary>Lays an item of the bag out to be sold, or says that it cannot be.</summary>
    public void LayOut(long uid)
    {
        if (State.Waiting) { Say(Wait); return; }
        if (State.Sale?.Uid == uid) return;
        Hush();
        if (!State.Actions.LayOutItem(uid)) { Say(Own("not_taken")); return; }
        Details.List.Scroll.Jump(0);
        sheetTab = 0;
    }

    // ---- what the state says

    void Changes(MarketDirty what)
    {
        const MarketDirty Left = MarketDirty.Filters | MarketDirty.Sale | MarketDirty.Rows | MarketDirty.Page;
        const MarketDirty Middle = MarketDirty.Rows | MarketDirty.Foot | MarketDirty.Notice | MarketDirty.Page;
        if ((what & Left) != 0) Mark(Details);
        if ((what & Middle) != 0) Mark(Goods);
        if ((what & MarketDirty.Page) != 0) Mark(Pages);
        if ((what & (MarketDirty.Sale | MarketDirty.Foot)) != 0) { moneyOld = true; if (Selling) Reframe(Goods); }
        if ((what & MarketDirty.List) != 0 && PopupName == Found) Mark(Popup);
    }

    long firstShown;
    void Moved()
    {
        if (chosen != 0 && ChosenRow < 0) { chosen = 0; Mark(Details); }
        long first = State.IdAt(0);
        if (first != firstShown && !Selling) Goods.List.Scroll.Jump(0);
        firstShown = first;
        Mark(Goods);
    }

    /// <summary>The bag is open where it is shown; without one the own listings are.</summary>
    public void ReadyBag()
    {
        if (!Selling || Bag != null) return;
        OpenBag?.Invoke();
        if (Bag == null) fromBag = false;
    }

    protected override void BeforeSettle()
    {
        ReadyBag();
        // a tap beside the names shut them
        if (State.OpenList == MarketList.Names && PopupName != Found) State.CloseList();
        Edges();
        int slot = ChosenSlot;
        if (Selling && slot != slotShown) { slotShown = slot; Mark(Goods); }
    }
    int slotShown = -1;

    protected override void Build(PhoneArea area)
    {
        if (area == Pages) BuildPages();
        else if (area == Kinds) BuildKinds();
        else if (area == Goods) { BuildGoods(); TakePlace(Goods, ref goodsDown); }
        else { BuildDetails(); TakePlace(Details, ref detailsDown); }
    }

    // ---- the item's name

    const string Found = "found";
    /// <summary>The field's own text changed.</summary>
    public void SearchTyped(string text)
    {
        State.Typed(MarketField.Name, text);
        ShowSearch(State.Text(MarketField.Name), State.Focused == MarketField.Name);
        Mark(Details);
    }
    public void ShowName() { ShowSearch(State.Text(MarketField.Name), State.Focused == MarketField.Name); Mark(Details); }
    public void SearchFocusChanged(bool on)
    {
        State.FocusChanged(MarketField.Name, on);
        ShowSearch(State.Text(MarketField.Name), on);
    }
    protected override void SearchTapped() => State.PickField(MarketField.Name);
    protected override void SearchCleared() => State.ClearName();
    protected override bool LeaveSearch()
    {
        if (State.Focused != MarketField.Name) return false;
        State.Focus(MarketField.None, false);
        return true;
    }

    void Names()
    {
        if (State.OpenList != MarketList.Names) { if (PopupName == Found) ClosePopup(); }
        else if (PopupName == Found) Mark(Popup);
        else OpenPopup(Found, Goods.Box, BuildNames);
    }

    void BuildNames()
    {
        int count = State.RowsOf(MarketList.Names), pitch = M.Button + M.CellGap, most = Math.Max(1, (Inside.H - 4 * M.Gap) / pitch), shown = Math.Min(count, most);
        var inside = PopupPanel(SearchEdges.X, Inside.Y, SearchEdges.W, shown * pitch - M.CellGap + 2 * M.Gap);
        var list = Popup.List;
        list.View = inside;
        list.Row = pitch;
        list.Content = count * pitch - M.CellGap;
        for (int i = 0; i < count; i++)
        {
            int row = i;
            string name = State.LabelOf(MarketList.Names, i);
            list.Parts.Add(Kit.Button("found " + i, new PhoneRect(0, i * pitch, inside.W, M.Button), name, () => PickName(row, name), i == State.Marked ? PhoneLook.CellOn : PhoneLook.Cell, size: M.S(42)));
        }
        if (count > shown) list.Bar = new PhoneRect(Popup.Box.Right - M.S(11), inside.Y, M.S(6), inside.H);
    }

    /// <summary>The name that was tapped is what is searched for.</summary>
    void PickName(int row, string name)
    {
        if (State.OpenList != MarketList.Names || row >= State.RowsOf(MarketList.Names) || State.LabelOf(MarketList.Names, row) != name) return;
        State.PickRow(row);
        if (State.SearchEnabled) Search(); else nameWaits = true;
    }
    bool nameWaits;      // a tapped name is searched for as soon as the answer to the search before is there

    void Search()
    {
        nameWaits = false;
        chosen = 0;
        State.PickSearch();
        Mark(Details);
        Mark(Goods);
    }

    // ---- the money, and what changes by itself

    bool moneyOld = true;
    long mesosShown = -1;
    double moneyWait;
    const double MoneySeconds = 0.25;

    /// <summary>Called each frame while the market is open.</summary>
    public void Watch(double dt)
    {
        if (nameWaits && Page == 0 && State.SearchEnabled) Search();
        if ((moneyWait -= dt) > 0) return;
        moneyWait = MoneySeconds;
        long mesos = controller.Book.Mesos();
        if (mesos == mesosShown && !moneyOld) return;
        (mesosShown, moneyOld) = (mesos, false);
        var money = new List<PhoneMoney> { new("mesos", PhoneBagWindow.MesoPicture, Shown(mesos)) };
        if (Page is 2 or 4 && Flat(State.Told(Page == 4 ? MarketText.Tokens : MarketText.Merats)) is { Length: > 0 } other)
            money.Add(new("merets", IconOf(State.Setup.PriceIcon) ?? PhoneBagWindow.MeratPicture, other, () => Say(PhoneMarkup.Lines(T(Page == 4 ? "$s_mesoMarket_myToken" : "$s_mesoMarket_myMerat_tooltip")))));
        SetMoney(money);
        if (chosen != 0) Mark(Details);
    }

    /// <summary>The first picture of a text of the client.</summary>
    static string IconOf(string html)
    {
        foreach (var line in PhoneMarkup.Plain(html ?? "", PhoneKit.White))
        {
            if (!string.IsNullOrEmpty(line.Icon)) return line.Icon;
            foreach (var run in line.Runs) if (!string.IsNullOrEmpty(run.Icon)) return run.Icon;
        }
        return null;
    }
}
