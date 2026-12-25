using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Shop;

/// <summary>
/// The npc shop on a phone: from the left the chosen thing with its price and button, the goods (or the bag's slots while selling),
/// the categories. It shows what <see cref="ShopController"/> says through the desktop window's model and reports through it, so the
/// checks and packets are the same ones. A tap on a product only chooses it; its button buys. PhoneShopWindow.Goods.cs has the lists,
/// PhoneShopWindow.Sheet.cs the details and what costs money.
/// </summary>
public sealed partial class PhoneShopWindow : PhoneWindow, IPhoneBagPage
{
    /// <summary>The window's width at the size the layout is given in.</summary>
    public const int LayoutWidth = 2826;
    /// <summary>The slot name of the chosen thing's picture, and those of the figure's things.</summary>
    public const string ChosenKey = "chosen", WornKey = "worn ", EquippedKey = "equipped";
    const string PosePicture = "component_v1#export_avatar_control_pose_0";
    const string OwnKey = "$s_ms2godot_shop_";
    /// <summary>The desktop window's emblem of a shop, by the name that its npc's data gives.</summary>
    const string Emblem = "uishopdialog#UIShopDialog_emblem_", AnyShop = Emblem + "shop";

    /// <summary>The pictures the window needs, loaded before it opens.</summary>
    public static readonly string[] Pictures = new[] { Emblem + "*", PhoneBagWindow.MesoPicture, PhoneBagWindow.MeratPicture }
        .Concat(Enumerable.Range(0, 17).Select(c => ShopController.CurrencyIcon(c, 0, true).Icon).Where(n => n.Length > 0 && !n.EndsWith("_0", StringComparison.Ordinal)))
        .Concat(Enumerable.Range(0, ItemBook.Tabs).Select(PhoneBagWindow.CategoryPicture).Where(p => p != null))
        .Concat(Enumerable.Range(1, ShopLayout.PoseCount).Select(i => PosePicture + i.ToString(CultureInfo.InvariantCulture))).Distinct().ToArray();

    public readonly ShopWindow Shop;
    readonly ShopController controller;
    /// <summary>The capsule shop: it shows the character with the things tried on.</summary>
    public bool Capsules { get; }
    public PhoneArea Details { get; }
    public PhoneArea Goods { get; }
    public PhoneArea Kinds { get; }
    /// <summary>The character's area, null in the other shops.</summary>
    public PhoneArea Doll { get; }

    // ---- set by the host and the hud

    public Func<string, string> Translate;
    /// <summary>The tooltip of a listed product.</summary>
    public Func<ShopRow, IReadOnlyDictionary<string, object>> Tip;
    /// <summary>Opens the bag inside the shop (<see cref="ShowBag"/>), and closes it.</summary>
    public Action OpenBag, ShutBag;
    /// <summary>The search field came or went.</summary>
    public Action SearchMoved;

    string T(string key) => string.IsNullOrEmpty(key) ? "" : Translate?.Invoke(key) ?? key;
    string Own(string name) => Games.TryGetValue(name, out var key) && T(key) is { Length: > 0 } s && s != key ? s.TrimEnd(' ', ':') : T(OwnKey + name);
    /// <summary>The texts that the client has itself, in every language of the data; ours stand in where it lacks one.</summary>
    static readonly Dictionary<string, string> Games = new()
    {
        ["price"] = "$s_blackmarket_list_column_price", ["your_money"] = "$s_cashshop_user_balance_title", ["none_found"] = "$s_meratmarket_text_empty_search",
        ["total"] = "$s_bill_total", ["you_get"] = "$s_meratmarket_text_register_sellprice",
    };
    string Wait => Word("s_guild_search_last_request", Own("wait"));
    string Bags(string name) => T(InventoryController.OfferKey + name);
    string Word(string key, string own) => controller.Model?.Tables.Common(key) is { Length: > 0 } s ? s : own;
    string With(string own, params object[] args) => Ms2.Quest.ClientFormat.Format(Own(own), args);
    /// <summary>The line of a question that names an amount: what it is, how much, of which money.</summary>
    string Amount(string what, long n, ShopPurse purse) => $"{Own(what)}: {Shown(n)} {purse.Name}";
    static string Shown(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    public PhoneShopWindow(PhoneKit kit, ShopController controller) : base(kit)
    {
        this.controller = controller;
        Shop = new ShopWindow { Covers = true, Stepped = StepBack };
        Capsules = controller.Info.ShopType == (int)ShopForm.Gacha;
        int g = M.Gap, side = Math.Max(M.S(248), M.Button), detail = M.S(900);
        Kinds = AddArea("categories", Inside.Right - side, side, true);
        Details = AddArea("details", Inside.X, detail, true);
        int left = Details.Box.Right + g;
        if (Capsules)
        {
            Doll = AddArea("figure", left, M.S(640), true);
            left = Doll.Box.Right + g;
        }
        Goods = AddArea("goods", left, Kinds.Box.X - g - left, true);
        CloseEdges = Kinds.Box;
        Edges();
        Shop.Changed = Changes;
        Shop.EnabledChanged = () => { Mark(Details); Mark(Goods); };
        controller.Refused = Refused;
        Shop.RowChanged = _ => { Mark(Details); Mark(Goods); };
    }

    /// <summary>The search has nothing to find in the bag and in what was sold.</summary>
    bool Searches => !Selling && Group == 0;

    void Edges()
    {
        int g = M.Gap;
        var from = Doll?.Box ?? Goods.Box;
        int whole = Goods.Box.Right - from.X, half = (whole - g) / 2;
        var money = new PhoneRect(from.X, from.Y, Doll != null ? Doll.Box.W : half, from.H);
        bool had = !SearchEdges.Empty;
        MoneyEdges = Searches ? money : money with { W = whole };
        SearchEdges = Searches ? new PhoneRect(money.Right + g, from.Y, Goods.Box.Right - money.Right - g, from.H) : default;
        if (had != Searches) { Mark(Bar); SearchMoved?.Invoke(); }
    }

    public int SearchTextSize => M.S(42);

    /// <summary>The words that wait for the translator.</summary>
    public void Start()
    {
        MostLabel = Word("s_common_max_size", MostLabel);
        SearchHint = T("$s_shop_notice_search");
        MarkAll();
    }

    /// <summary>Shows what the window showed that this one replaces on a changed screen.</summary>
    public void Follow(PhoneShopWindow before)
    {
        (kind, serial, count, startSelling) = (before.kind, before.serial, before.count, before.Selling || before.startSelling);
        foreach (var (item, sale) in before.sales) sales[item] = sale;       // still on their way
        // a window that never had its goods still has what it was to show itself
        follow = before.follow ?? (before.Shop.SelectedTab, before.Shop.SelectedLine, before.Shop.SearchText, before.Shop.UsableOnly);
    }
    bool startSelling;
    (int Tab, int Line, string Search, bool Usable)? follow;

    /// <summary>The window is gone from its stage.</summary>
    public void Closed()
    {
        Rest();
        ClosePopup();
        ShutBag?.Invoke();
        Bag = null;
        if (controller.Refused == Refused) controller.Refused = null;
    }

    // ---- what is shown

    /// <summary>The bag's slots are shown, to sell from.</summary>
    public bool Selling { get; private set; }
    public PhoneShopBag Bag { get; private set; }
    /// <summary>0 purchase, 1 buy back, 2 new items; also the one behind the bag's slots.</summary>
    public int Group => (uint)Shop.SelectedTab < (uint)Shop.Tabs.Count ? Shop.Tabs[Shop.SelectedTab].Group : 0;

    int kind, serial;         // the chosen product, serial 0 for none
    long uid;                 // the chosen item of the bag
    int count = 1;
    int sheetTab;
    // the items a sale was sent for, with what the bag had of them then and how long an answer is waited for
    readonly Dictionary<long, (long Count, double Until)> sales = new();
    bool waits;               // the details say that a sale is waited for
    const double SaleSeconds = 8;

    /// <summary>The place of the chosen product in the list, -1 for none.</summary>
    public int ChosenRow
    {
        get
        {
            if (serial == 0 || Selling) return -1;
            var rows = Shop.Rows;
            for (int i = 0; i < rows.Count; i++) if (rows[i].Kind == kind && rows[i].Serial == serial) return i;
            return -1;
        }
    }
    /// <summary>The bag slot of the chosen item, -1 for none.</summary>
    public int ChosenSlot
    {
        get
        {
            if (!Selling || uid == 0 || Bag == null) return -1;
            for (int i = 0; i < Bag.Slots; i++) if (Bag.Controller.ShownUidAt(i) == uid) return i;
            return -1;
        }
    }
    public int Count => count;

    (int Tab, int Line, string Search) listed = (-1, -1, "");

    void Changes()
    {
        var what = Shop.TakeDirty();
        uint cells = Shop.TakeCells();
        Shop.TakeLit();
        if ((what & (ShopDirty.Tabs | ShopDirty.Categories)) != 0) { Mark(Kinds); Mark(Goods); }
        if (cells != 0 || (what & (ShopDirty.Scroll | ShopDirty.Usable | ShopDirty.Reset | ShopDirty.Guide | ShopDirty.Back)) != 0) { Mark(Goods); Mark(Details); }
        if ((what & ShopDirty.Search) != 0)
        {
            ShowSearch(Shop.SearchText, Shop.SearchFocused);
            if (Shop.SearchFocused) searching = true;
            else if (searching) { searching = false; if (Shop.SearchText != sought) Seek(); }
        }
        if ((what & ShopDirty.Talk) != 0) Mark(Details);
        if ((what & (ShopDirty.Coins | ShopDirty.Scroll | ShopDirty.Reset)) != 0) moneyOld = true;
        if (Doll != null && (what & (ShopDirty.Poses | ShopDirty.Worn | ShopDirty.Buttons | ShopDirty.Figure)) != 0) Mark(Doll);
        if ((what & ShopDirty.Figure) != 0 && Doll != null) Doll.Dirty = true;
    }

    // ---- the search

    bool searching;
    string sought = "";

    /// <summary>The list for the text as it is now: the field was left, or its Enter was pressed.</summary>
    void Seek()
    {
        if (!Searches) return;
        sought = Shop.SearchText;
        Shop.Search();
    }
    /// <summary>The Enter key searched already.</summary>
    public void Sought() => sought = Shop.SearchText;
    protected override void SearchTapped() { if (Shop.Enabled) Shop.SearchFocus?.Invoke(true); }
    protected override void SearchCleared()
    {
        ((IShopWindow)Shop).ClearSearch();
        if (!Shop.SearchFocused) Seek();
    }
    protected override bool LeaveSearch()
    {
        if (!Shop.SearchFocused) return false;
        Shop.SearchFocus?.Invoke(false);
        return true;
    }

    ShopStart titled;

    protected override void BeforeSettle()
    {
        if (Shop.Opened != titled)
        {
            titled = Shop.Opened;
            string emblem = Emblem + (titled?.Icon is { Length: > 0 } npc ? npc : "shop");
            SetTitle(PhoneMarkup.Text(T(titled?.Title ?? "")), Kit.Font.Shape(emblem) > 0 ? emblem : AnyShop);
        }
        if (follow is { } f && Shop.Rows.Count > 0)
        {
            follow = null;
            var (k, s, n) = (kind, serial, count);
            if (f.Usable && !Shop.UsableOnly) Shop.ToggleUsable();
            if (f.Tab != Shop.SelectedTab) Shop.PickTab(f.Tab);
            if (f.Search.Length > 0) { Shop.SearchTextSet?.Invoke(f.Search); Shop.SearchChanged(f.Search); Seek(); }
            else if (f.Line != Shop.SelectedLine && (uint)f.Line < (uint)Shop.Lines.Count) Shop.PickCategory(Shop.Lines[f.Line].Row);
            (kind, serial, count) = (k, s, n);
        }
        if (startSelling && Shop.Opened != null) { startSelling = false; Sell(); }
        var now = (Shop.SelectedTab, Shop.SelectedLine, Shop.SearchText.Length > 0 ? sought : "");
        if (now != listed && !Selling) { Goods.List.Scroll.Jump(0); listed = now; }
        // what was chosen is gone: sold out of the list, bought back, another tab
        if (!Selling && serial != 0 && ChosenRow < 0) Choose(0, 0);
        if (Selling && uid != 0 && ChosenSlot < 0) ChooseItem(0);
        Edges();
    }

    // ---- the tabs and what they lead to

    /// <summary>Whether the shop takes the player's things.</summary>
    public bool Buys => !controller.Info.SellOnly;

    /// <summary>Shows a tab of the shop.</summary>
    public void Open(int tab)
    {
        if (!Shop.Enabled) { Say(Wait); return; }
        LeaveSearch();
        bool was = Selling;
        Selling = false;
        ShutBag?.Invoke();
        Bag = null;
        uid = 0;
        Shop.PickTab(tab);
        ((IShopWindow)Shop).SetNew(Group, false);      // it is looked at now
        if (was) { Goods.List.Scroll.Jump(0); listed = (-1, -1, ""); }
        Fresh();
    }

    /// <summary>Shows the bag, to sell from.</summary>
    public void Sell()
    {
        if (Selling || !Buys) return;
        if (!Shop.Enabled) { Say(Wait); return; }
        LeaveSearch();
        Selling = true;
        OpenBag?.Invoke();
        if (Bag == null) { Selling = false; Say(Own("not_now")); return; }
        (kind, serial, uid) = (0, 0, 0);
        Goods.List.Scroll.Jump(0);
        Fresh();
    }

    void Fresh()
    {
        (sheetTab, count, moneyOld) = (0, 1, true);
        Edges();
        MarkAll();
    }

    /// <summary>The bag's controller runs: its slots are what is shown while selling.</summary>
    public void ShowBag(PhoneShopBag bag)
    {
        Bag = bag;
        bag.Changed = () => { if (Bag == bag) { Mark(Kinds); Mark(Goods); Mark(Details); } };
        bag.Turned = () => { if (Bag == bag && Selling) Goods.List.Scroll.Jump(0); };
        bag.SlotChanged = i =>
        {
            if (Bag != bag || !Selling) return;
            MarkSlot(Goods, i);
            if (i == ChosenSlot || ChosenSlot < 0) Mark(Details);
        };
    }

    /// <summary>The bag was closed by something else: the shop's own goods are shown again.</summary>
    public void BagGone(PhoneShopBag bag)
    {
        if (Bag != bag) return;
        Bag = null;
        if (!Selling) return;
        Selling = false;
        uid = 0;
        Fresh();
    }

    /// <summary>Shows a product's details.</summary>
    public void Choose(int kind, int serial)
    {
        if (kind != this.kind || serial != this.serial) { Details.List.Scroll.Jump(0); (sheetTab, count) = (0, 1); }
        if (serial != 0 && serial != this.serial) Hush();
        (this.kind, this.serial) = (kind, serial);
        moneyOld = true;
        Mark(Goods);
        Mark(Details);
    }

    /// <summary>Shows the details of an item of the bag, all of a stack to be sold.</summary>
    public void ChooseItem(long item)
    {
        if (item != uid) { Details.List.Scroll.Jump(0); sheetTab = 0; }
        if (item != 0 && item != uid) Hush();
        uid = item;
        count = item != 0 ? (int)Math.Max(1, Bag?.Controller.FindItem(item)?.Count ?? 1) : 1;
        Mark(Goods);
        Mark(Details);
    }

    protected override void Build(PhoneArea area)
    {
        if (area == Kinds) BuildKinds();
        else if (area == Goods) { if (Selling) BuildBag(); else BuildGoods(); }
        else if (area == Doll) BuildDoll();
        else BuildDetails();
    }

    // ---- the money

    readonly List<ShopPurse> purses = new();
    bool moneyOld = true;

    void ReadMoney()
    {
        moneyOld = false;
        if (Selling) { purses.Clear(); purses.Add(controller.PurseOf(1, 0)); }
        else controller.Purses(purses);
        int room = Doll != null && Searches ? 1 : 2;
        var shown = new List<PhoneMoney>(2);
        if (ChosenRow >= 0 && controller.OfferOf(kind, serial, 1) is { } o)
        {
            // what the chosen product is paid with is one of those that are seen
            int at = purses.FindIndex(p => p.Currency == o.Currency && (p.Currency != 2 || p.ItemId == o.CurrencyItem));
            if (at >= room) { var p = purses[at]; purses.RemoveAt(at); purses.Insert(room - 1, p); }
        }
        for (int i = 0; i < purses.Count && i < room; i++)
            shown.Add(new("money " + i, purses[i].Icon, Shown(purses[i].Have), MoneyList));
        SetMoney(shown);
    }

    void MoneyList()
    {
        // the most used stand first: what the screen has no room for goes
        int most = Math.Max(1, (Inside.H - M.S(70) - 3 * M.Gap) / M.S(88));
        var rows = new List<(string, string)>(purses.Count);
        foreach (var p in purses) if (rows.Count < most) rows.Add((p.Name, Shown(p.Have)));
        ShowAmounts("money list", Own("your_money"), MoneyEdges, rows);
    }

    /// <summary>An amount with its currency's picture left of it, ending at <paramref name="right"/>; returns where it begins.</summary>
    int PutMoney(PhonePart p, ShopPurse purse, long amount, int size, uint color, int right, int middle, double room, bool struck = false)
    {
        string s = Shown(amount);
        int high = (int)Math.Round(size * 1.15);
        double shape = Pictured(purse.Icon);
        int wide = shape > 0 ? (int)Math.Round(high * shape) : 0, gap = size / 5;
        // a currency without a picture is written out
        string name = shape > 0 ? "" : purse.Name ?? "";
        while (size > M.Least && Kit.Width(s, size) + (wide > 0 ? wide + gap : 0) > room) size--;
        double text = Kit.Width(s, size);
        p.Texts.Add(new PhoneText(s, size, color, right, middle, PhoneAlign.Right));
        int left = right - (int)Math.Ceiling(text);
        if (struck) p.Icons.Add(new PhoneIcon(PhoneIcon.Fill, new PhoneRect(left, middle - M.S(3) / 2, right - left, Math.Max(2, M.S(3))), color));
        if (wide > 0)
        {
            left -= gap + wide;
            p.Icons.Add(new PhoneIcon(purse.Icon, new PhoneRect(left, middle - high / 2, wide, high)));
        }
        else if (name.Length > 0 && !struck)
        {
            double free = room - text - 2 * gap;
            if (free > 2 * size)
            {
                name = Kit.Cut(name, size, free);
                p.Texts.Add(new PhoneText(name, size, color, left - 2 * gap, middle, PhoneAlign.Right));
                left -= 2 * gap + (int)Math.Ceiling(Kit.Width(name, size));
            }
        }
        return left;
    }

    /// <summary>A picture's width as a part of its height; an item's picture file is square.</summary>
    double Pictured(string icon) => string.IsNullOrEmpty(icon) ? 0 : icon.IndexOf('#') < 0 && icon.AsSpan().IndexOfAny('/', '\\') >= 0 ? 1 : Kit.Font.Shape(icon);

    // ---- what changes by itself

    double moneyWait, askWait;
    const double MoneySeconds = 0.25, AskSeconds = 1;
    int minute = -1;
    string whyShown = "";

    /// <summary>Called each frame while the shop is open: money that came or went, the time to the restock, a reason that is no more.</summary>
    public void Watch(double dt)
    {
        if (Doll != null) TurnEnded();
        if (waits && !Sold(Bag?.Controller.FindItem(uid))) { waits = false; Mark(Details); }
        if ((moneyWait -= dt) <= 0)
        {
            moneyWait = MoneySeconds;
            bool other = moneyOld;
            foreach (var p in purses) other |= controller.HaveOf(p.Currency, p.ItemId) != p.Have;
            if (other) { ReadMoney(); Mark(Goods); Mark(Details); }
            int left = (int)Math.Ceiling(Shop.SecondsLeft / 60);
            if (left != minute) { minute = left; Mark(Goods); }
        }
        if ((askWait -= dt) > 0) return;
        askWait = AskSeconds;
        string why = Selling ? uid == 0 ? "" : controller.WhyNotSell(Bag?.Controller.FindItem(uid)) : ChosenRow < 0 ? "" : controller.OfferOf(kind, serial, count)?.Why ?? "";
        if (why != whyShown) Mark(Details);
    }
}
