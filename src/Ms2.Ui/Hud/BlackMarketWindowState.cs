using System.Globalization;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>The parts of a market window whose picture changed since it was last drawn.</summary>
[Flags]
public enum MarketDirty
{
    None = 0, Page = 1, Head = 2, Filters = 4, Sale = 8, Rows = 16, Foot = 32, Notice = 64, List = 128, Motion = 256,
    /// <summary>What the mouse is on or holds.</summary>
    Lights = 512,
    All = 1023,
}

/// <summary>The lines of text entry of the market.</summary>
public enum MarketField
{
    Name, MinLevel, MaxLevel, Least0, Least1, Least2, EnchantMin, EnchantMax, SocketMin, SocketMax, Price, Amount, MesoPrice,
    None,
}

/// <summary>The market's lists of choices; one is open at a time.</summary>
public enum MarketList { None, Names, Kind, LowKind, Job, Rank, Option0, Option1, Option2, MesoFrom, MesoTo, MesoSale }

/// <summary>
/// The black market without its places: what it shows, what a click does to it and what it asks its controller for, the same for every
/// layout. The rules and packets are <see cref="BlackMarketDialogController"/>'s (<see cref="IBlackMarketActions"/>). What is typed
/// stands in the runtime's fields, which keep its editing, clipboard and input method; <see cref="Typed"/> says what may stay of it.
/// </summary>
public abstract class BlackMarketWindowState : IBlackMarketWindow
{
    public const int PageRows = 7, OptionLists = 3, Fields = (int)MarketField.None;
    public const int EnchantCap = 15, SocketCap = 3;
    /// <summary>The digits a least value of an option takes.</summary>
    const int LeastDigits = 7;

    public IBlackMarketActions Actions;
    public Action CloseAsked;
    public Func<UiHost, AsObject> Opening;
    public Func<int> ScrollSpeed;
    public Func<string, string> Translate = static k => k;
    /// <summary>Puts a text into a field, with the caret at its end.</summary>
    public Action<MarketField, string> Write = static (_, _) => { };
    /// <summary>Gives a field the keys, with all of its text chosen or the caret at its end; <see cref="MarketField.None"/> takes them away.</summary>
    public Action<MarketField, bool> Focus = static (_, _) => { };
    /// <summary>Puts what an input method is composing into its field.</summary>
    public Action FinishTyping = static () => { };

    AsObject IBlackMarketWindow.Open(UiHost host) => Opening(host);
    public abstract (double Width, double Height) CentredSize { get; }
    public virtual bool CoversStage => false;

    // ---- what a layout does about a change

    protected abstract void Mark(MarketDirty what);
    /// <summary>The rows are other ones.</summary>
    protected virtual void RowsChanged() { }
    /// <summary>Another list of choices is open, or none, or its rows are other ones.</summary>
    protected virtual void ListChanged() { }
    /// <summary>Another page shows.</summary>
    protected virtual void PageChanged() { }

    // ---- the pages

    public MarketSetup Setup { get; private set; } = new();
    /// <summary>The own listings show, not the search.</summary>
    public bool Selling { get; private set; }
    /// <summary>The mesos show, not the items.</summary>
    public bool Mesos { get; private set; }
    /// <summary>The page's number at the controller.</summary>
    public int Page => Mesos ? Selling ? 3 : Setup.OneMesoUnit ? 4 : 2 : Selling ? 1 : 0;

    public void SetUp(MarketSetup setup)
    {
        Setup = setup;
        for (var f = MarketField.Name; f < MarketField.None; f++) { texts[(int)f] = DefaultOf(f); Write(f, texts[(int)f]); }
        (MesoTo, MesoFrom, MesoUnit) = (Math.Max(0, setup.SearchUnits.Count - 1), 0, 0);
        Mark(MarketDirty.All);
    }

    public void SetPage(int page) => GoTo(page is 1 or 3, page >= 2, false);

    void GoTo(bool selling, bool mesos, bool told)
    {
        if ((selling, mesos) == (Selling, Mesos)) return;
        LeaveField();
        CloseList();
        (Selling, Mesos) = (selling, mesos);
        PageChanged();
        Mark(MarketDirty.All);
        if (told) Actions?.ShowPage(Page);
        RowsChanged();
    }

    public void PickTab(bool selling) => GoTo(selling, Mesos, true);
    public void PickGoods(bool mesos) { if (!mesos || Setup.Mesos) GoTo(Selling, mesos, true); }
    public void PickHelp() { if (HelpShown) Actions.MesoHelp(); }
    public bool HelpShown => Setup.MesoHelp && Page is 3 or 4;

    /// <summary>An answer of the server is out: nothing else can be asked for.</summary>
    public bool Waiting { get; private set; }
    public void SetWaiting(bool waiting)
    {
        if (Waiting == waiting) return;
        Waiting = waiting;
        Mark(MarketDirty.Rows | MarketDirty.Sale | MarketDirty.Filters);
    }

    readonly MarketNotice[] notices = { MarketNotice.Start, MarketNotice.Own, MarketNotice.Start, MarketNotice.Own, MarketNotice.Start };
    public MarketNotice Notice => notices[Page];
    public bool Loading => notices[0] == MarketNotice.Loading;
    public void SetNotice(int page, MarketNotice notice)
    {
        if (notices[page] == notice) return;
        notices[page] = notice;
        if (page == Page) Mark(MarketDirty.Notice | MarketDirty.Filters | MarketDirty.Rows | MarketDirty.Foot);
    }

    readonly string[] told = Enumerable.Repeat("", (int)MarketText.Count).ToArray();
    /// <summary>A text the client words itself (html).</summary>
    public string Told(MarketText which) => told[(int)which];
    public void SetText(MarketText which, string html)
    {
        html ??= "";
        if (told[(int)which] == html) return;
        told[(int)which] = html;
        Mark(which is MarketText.OwnCount or MarketText.MesoBought or MarketText.Merats or MarketText.MesoListedToday or MarketText.MesoListCount
            ? MarketDirty.Foot | MarketDirty.Sale : MarketDirty.Sale);
    }

    // ---- what is typed

    readonly string[] texts = Enumerable.Repeat("", Fields).ToArray();
    public string Text(MarketField f) => texts[(int)f];
    public MarketField Focused { get; private set; } = MarketField.None;

    string DefaultOf(MarketField f) => f switch
    {
        MarketField.MinLevel => "1", MarketField.EnchantMin or MarketField.SocketMin or MarketField.Price or MarketField.MesoPrice => "0", _ => "",
    };

    /// <summary>What an empty field says.</summary>
    public string HintOf(MarketField f) => f switch
    {
        MarketField.Name => "$s_blackmarket_search_input_name_default",
        MarketField.MaxLevel when Focused != f => "$s_blackmarket_search_maxlevel",
        MarketField.EnchantMax when Focused != f => "$s_blackmarket_search_enchant_maxlevel",
        MarketField.SocketMax when Focused != f => "$s_blackmarket_search_open_socket_max",
        _ => "",
    };

    /// <summary>Whether a field takes text; one that does not shows its text gray.</summary>
    public bool Editable(MarketField f) => f switch
    {
        >= MarketField.Least0 and <= MarketField.Least2 => OptionsOffered,
        >= MarketField.EnchantMin and <= MarketField.SocketMax => OptionsOffered,
        MarketField.Price => Sale != null,
        MarketField.Amount => Sale is { Count: > 0 },
        MarketField.None => false,
        _ => true,
    };

    /// <summary>The field stands on the page that shows.</summary>
    public bool Shown(MarketField f) => f switch
    {
        <= MarketField.MaxLevel => Page == 0,
        <= MarketField.EnchantMax => Page == 0 && Details,
        <= MarketField.SocketMax => Page == 0 && Details && Setup.Sockets,
        MarketField.Price or MarketField.Amount => Page == 1,
        MarketField.MesoPrice => Page == 3,
        _ => false,
    };

    public static bool OnlyDigits(MarketField f) => f != MarketField.Name;

    protected static long NumberOf(string text)
    {
        long n = 0;
        foreach (char c in text)
        {
            if (c is < '0' or > '9') continue;
            if (n > (long.MaxValue - 9) / 10) return long.MaxValue;
            n = n * 10 + (c - '0');
        }
        return n;
    }
    long Number(MarketField f) => NumberOf(texts[(int)f]);
    int? NumberOrAny(MarketField f) => texts[(int)f].Length == 0 ? null : (int)Math.Min(int.MaxValue, Number(f));

    /// <summary>The player typed: what stays of it, the digits of an amount in groups and never more than the field's most.</summary>
    public string Typed(MarketField f, string text)
    {
        string to = Allowed(f, text);
        if (to == texts[(int)f]) return to;
        texts[(int)f] = to;
        switch (f)
        {
            case MarketField.Name: OfferNames(); break;
            case MarketField.Price: Priced(); break;
            case MarketField.Amount: KeepPrice(); Priced(); break;
            case MarketField.MesoPrice: Actions?.MesoSaleChanged(); to = texts[(int)f]; break;
        }
        return to;
    }

    string Allowed(MarketField f, string text)
    {
        switch (f)
        {
            case MarketField.Name: return text;
            case >= MarketField.Least0 and <= MarketField.Least2: return Decimal(text, StatOf(f - MarketField.Least0) is { Percent: true });
        }
        long number = NumberOf(text), most = f switch
        {
            MarketField.MinLevel or MarketField.MaxLevel => Setup.LevelCap,
            MarketField.EnchantMin or MarketField.EnchantMax => EnchantCap,
            MarketField.SocketMin or MarketField.SocketMax => SocketCap,
            MarketField.Price => MostEach,
            MarketField.Amount => Sale?.Count ?? 0,
            _ => 999_999_999_999,
        };
        if (!text.Any(char.IsAsciiDigit)) return "";
        number = Math.Min(number, most);
        return f is MarketField.Price or MarketField.MesoPrice ? Grouped(number) : number.ToString(CultureInfo.InvariantCulture);
    }

    static string Decimal(string text, bool point)
    {
        var s = new System.Text.StringBuilder();
        int digits = 0;
        bool had = false;
        foreach (char c in text)
        {
            if (char.IsAsciiDigit(c) && digits < LeastDigits) { s.Append(c); digits++; }
            else if (c == '.' && point && !had && s.Length > 0) { s.Append(c); had = true; }
        }
        return s.ToString();
    }

    public static string Grouped(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);

    void Put(MarketField f, string text)
    {
        if (texts[(int)f] == text) return;
        texts[(int)f] = text;
        Write(f, text);
        Mark(f < MarketField.Price ? MarketDirty.Filters : MarketDirty.Sale);
    }

    public void FocusChanged(MarketField f, bool on)
    {
        if (on ? Focused == f : Focused != f) return;
        Focused = on ? f : MarketField.None;
        // a field left empty that has to hold a number holds its least again
        if (!on && texts[(int)f].Length == 0 && Refill(f) is { Length: > 0 } text) { Put(f, text); if (f is MarketField.Amount) Priced(); }
        if (!on && f == MarketField.Name && OpenList == MarketList.Names && NamesNeedTheField) CloseList();
        Mark(f < MarketField.Price ? MarketDirty.Filters : MarketDirty.Sale);
    }

    /// <summary>The names found go with the field's keys. Not where the tap on a name takes the keys away first.</summary>
    protected virtual bool NamesNeedTheField => true;

    /// <summary>A value that was not typed into the field itself: what stays of it stands there.</summary>
    public void Enter(MarketField f, string text)
    {
        if (!Editable(f)) return;
        string to = Typed(f, text);
        if (to.Length == 0) texts[(int)f] = to = Refill(f);
        Write(f, to);
        Mark(f < MarketField.Price ? MarketDirty.Filters : MarketDirty.Sale);
    }

    string Refill(MarketField f) => f == MarketField.Amount ? Sale is { Count: > 0 } ? "1" : "" : DefaultOf(f);

    protected void LeaveField() { if (Focused != MarketField.None) Focus(MarketField.None, false); }

    /// <summary>Gives a field the keys as a click beside its text does; a price of 0 is chosen, so that the first digit takes its place.</summary>
    public void PickField(MarketField f)
    {
        if (!Editable(f)) return;
        if (OpenList != MarketList.Names || f != MarketField.Name) CloseList();
        if (Focused != f) Focus(f, texts[(int)f] == "0");
    }

    static readonly MarketField[] SearchTabs =
    {
        MarketField.Name, MarketField.MinLevel, MarketField.MaxLevel, MarketField.Least0, MarketField.Least1, MarketField.Least2,
        MarketField.EnchantMin, MarketField.EnchantMax, MarketField.SocketMin, MarketField.SocketMax,
    };

    public void Key(bool enter)
    {
        if (Focused == MarketField.None) return;
        if (enter)
        {
            if (Focused == MarketField.Name && OpenList == MarketList.Names && Marked >= 0) { PickRow(Marked); return; }
            if (Page == 0) PickSearch();
            return;
        }
        FinishTyping();
        if (Focused == MarketField.Price) { if (Editable(MarketField.Amount)) Focus(MarketField.Amount, true); return; }
        int at = Array.IndexOf(SearchTabs, Focused);
        if (at < 0) return;
        for (int i = at + 1; i < SearchTabs.Length; i++)
            if (Shown(SearchTabs[i]) && Editable(SearchTabs[i])) { CloseList(); Focus(SearchTabs[i], true); return; }
    }

    // ---- what is searched for

    IReadOnlyList<MarketChoice> kinds = Array.Empty<MarketChoice>(), low = Array.Empty<MarketChoice>(), jobs = Array.Empty<MarketChoice>(), ranks = Array.Empty<MarketChoice>();
    readonly IReadOnlyList<MarketOption>[] stats = { Array.Empty<MarketOption>(), Array.Empty<MarketOption>(), Array.Empty<MarketOption>() };
    readonly int[] picks = new int[Enum.GetValues<MarketList>().Length];
    MarketOptions options;

    /// <summary>The further conditions are open.</summary>
    public bool Details { get; private set; }
    /// <summary>The picked kind of goods can be searched by its stats.</summary>
    public bool OptionsOffered => options is { Id: >= 0 };
    public bool SearchEnabled => !Loading && !Waiting;

    public void SetChoices(IReadOnlyList<MarketChoice> kinds, IReadOnlyList<MarketChoice> jobs, IReadOnlyList<MarketChoice> ranks)
    {
        (this.kinds, this.jobs, this.ranks) = (kinds, jobs, ranks);
        if (kinds.Count > 0) SetKind(0);
        Mark(MarketDirty.Filters);
    }

    /// <summary>A search by stats through all kinds of goods needs a name; the server refuses it without one.</summary>
    public bool NameNeeded => Details && OptionsOffered && kinds.Count > 0 && BlackMarketDialogController.MinorCategory(Category) == 99999 && Enumerable.Range(0, OptionLists).Any(i => StatOf(i) != null);

    int Category => low.Count > 0 ? low[picks[(int)MarketList.LowKind]].Id : kinds.Count > 0 ? kinds[picks[(int)MarketList.Kind]].Id : 0;

    void SetKind(int kind)
    {
        picks[(int)MarketList.Kind] = kind;
        picks[(int)MarketList.LowKind] = 0;
        low = Actions?.KindsIn(kinds[kind].Id) ?? Array.Empty<MarketChoice>();
        ReadOptions();
    }

    void ReadOptions()
    {
        options = Actions?.OptionsOf(Category);
        if (options?.Lists is { } lists)
        {
            foreach (var (place, _, rows) in lists) if (place < OptionLists) { stats[place] = rows; SetStat(place, 0); }
        }
        if (!OptionsOffered) for (int i = 0; i < OptionLists; i++) SetStat(i, 0);
        OfferNames();
        Mark(MarketDirty.Filters);
    }

    /// <summary>The stat picked in one of the three lists, null for none.</summary>
    public MarketOption StatOf(int list) => stats[list] is { Count: > 0 } rows && rows[picks[(int)MarketList.Option0 + list]] is { Index: >= 0 } stat ? stat : null;

    void SetStat(int list, int row)
    {
        picks[(int)MarketList.Option0 + list] = row;
        var stat = StatOf(list);
        Put(MarketField.Least0 + list, stat == null ? "" : stat.Default.ToString("0.##", CultureInfo.InvariantCulture));
    }

    public void PickDetails()
    {
        CloseList();
        if (Focused >= MarketField.Least0) LeaveField();
        Details = !Details;
        PageChanged();
        Mark(MarketDirty.Page | MarketDirty.Filters);
    }

    /// <summary>Everything under the further conditions goes back to "any".</summary>
    public void PickReset()
    {
        CloseList();
        LeaveField();
        for (int i = 0; i < OptionLists; i++) SetStat(i, 0);
        for (var f = MarketField.EnchantMin; f <= MarketField.SocketMax; f++) Put(f, DefaultOf(f));
        Mark(MarketDirty.Filters);
    }

    /// <summary>What the search button asks for. With the further conditions closed none of them counts, though they are kept.</summary>
    public MarketQuery Query()
    {
        int min = NumberOrAny(MarketField.MinLevel) ?? 1, max = NumberOrAny(MarketField.MaxLevel) ?? 0;
        var q = new MarketQuery
        {
            Category = Category, Name = Text(MarketField.Name), MinLevel = min, MaxLevel = max,
            Job = jobs.Count > 0 ? jobs[picks[(int)MarketList.Job]].Id : MarketQuery.AllJobs,
            Rank = ranks.Count > 0 ? ranks[picks[(int)MarketList.Rank]].Id : 0,
            Sort = BlackMarketDialogController.SortCode(SortColumn, SortUp),
        };
        if (!Details || !OptionsOffered) return q;
        (q.EnchantMin, q.EnchantMax) = Range(MarketField.EnchantMin, MarketField.EnchantMax);
        if (Setup.Sockets) (q.SocketMin, q.SocketMax) = Range(MarketField.SocketMin, MarketField.SocketMax);
        for (int i = 0; i < OptionLists; i++)
        {
            if (StatOf(i) is not { } stat) continue;
            q.Details = true;
            double.TryParse(Text(MarketField.Least0 + i), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double least);
            q.Wishes[i] = new(stat.Index, stat.Group, stat.Percent, least);
        }
        return q;
    }

    (int Min, int Max) Range(MarketField min, MarketField max)
    {
        int least = NumberOrAny(min) ?? 0, most = NumberOrAny(max) ?? -1;
        return most >= 0 && most < least ? (most, least) : (least, most);
    }

    /// <summary>All the player filled in, for another view of the same window.</summary>
    public sealed record Filled(string[] Texts, int[] Picks, bool Details, string SortColumn, bool SortUp, bool LevelUp, bool PriceUp, int MesoFrom, int MesoTo, int MesoUnit, long Sale, int[] Pages);

    public Filled Fill
    {
        get => new((string[])texts.Clone(), (int[])picks.Clone(), Details, SortColumn, SortUp, levelUp, priceUp, MesoFrom, MesoTo, MesoUnit, Sale?.Uid ?? 0, (int[])firstPage.Clone());
        set
        {
            if (value == null) return;
            int Kept(MarketList list) => Math.Clamp(value.Picks[(int)list], 0, Math.Max(0, RowsOf(list) - 1));
            if (kinds.Count > 0) SetKind(Kept(MarketList.Kind));
            if (low.Count > 0) { picks[(int)MarketList.LowKind] = Kept(MarketList.LowKind); ReadOptions(); }
            (picks[(int)MarketList.Job], picks[(int)MarketList.Rank]) = (Kept(MarketList.Job), Kept(MarketList.Rank));
            for (int i = 0; i < OptionLists; i++) if (OptionsOffered) SetStat(i, Kept(MarketList.Option0 + i));
            (Details, SortColumn, SortUp, levelUp, priceUp) = (value.Details, value.SortColumn, value.SortUp, value.LevelUp, value.PriceUp);
            int units = Math.Max(0, Setup.SearchUnits.Count - 1);
            (MesoFrom, MesoTo, MesoUnit) = (Math.Min(value.MesoFrom, units), Math.Min(value.MesoTo, units), Math.Min(value.MesoUnit, Math.Max(0, Setup.SaleUnits.Count - 1)));
            for (var f = MarketField.Name; f <= MarketField.SocketMax; f++) Put(f, value.Texts[(int)f]);
            if (value.Sale != 0 && Actions?.LayOutItem(value.Sale) == true)
            {
                Enter(MarketField.Amount, value.Texts[(int)MarketField.Amount]);
                Enter(MarketField.Price, value.Texts[(int)MarketField.Price]);
            }
            Put(MarketField.MesoPrice, value.Texts[(int)MarketField.MesoPrice]);
            Actions?.MesoSaleChanged();
            foreach (int own in OwnPages) firstPage[own] = Math.Clamp(value.Pages[own], 0, Math.Max(0, (CountOf(own) - 1) / PageRows));
            names = Array.Empty<string>();
            PageChanged();
            Mark(MarketDirty.All);
        }
    }

    public void PickSearch()
    {
        FinishTyping();
        CloseList();
        if (!SearchEnabled) return;
        LeaveField();
        sortBefore = null;
        Actions.Search(Query());
    }

    public void ClearName() { Put(MarketField.Name, ""); if (OpenList == MarketList.Names) CloseList(); }

    // ---- the goods found

    public string SortColumn { get; private set; } = "price";
    public bool SortUp { get; private set; } = true;
    public IReadOnlyList<MarketGoods> Found { get; private set; } = Array.Empty<MarketGoods>();
    int foundPage = 1;
    bool foundBack, foundOn;

    public void SetGoods(IReadOnlyList<MarketGoods> goods, int page, bool canGoBack, bool canGoOn)
    {
        (Found, foundPage, foundBack, foundOn) = (goods, page, canGoBack, canGoOn);
        if (Page != 0) return;
        Mark(MarketDirty.Rows | MarketDirty.Foot);
        RowsChanged();
    }

    bool levelUp, priceUp = true;

    /// <summary>A column's title turns that column round; each keeps its own direction while the other one sorts.</summary>
    public void PickSort(string column)
    {
        if (Page != 0 || !SearchEnabled) return;
        bool level = column == "level", up = !(level ? levelUp : priceUp);
        if (!Actions.SortBy(column, up)) return;
        sortBefore = (SortColumn, SortUp, levelUp, priceUp);
        if (level) levelUp = up; else priceUp = up;
        (SortColumn, SortUp) = (column, up);
        Mark(MarketDirty.Rows);
    }

    (string Column, bool Up, bool LevelUp, bool PriceUp)? sortBefore;
    /// <summary>The goods are still in the order they were in: the titles say so.</summary>
    public void SearchRefused()
    {
        if (sortBefore is not { } b) return;
        (SortColumn, SortUp, levelUp, priceUp) = b;
        sortBefore = null;
        Mark(MarketDirty.Rows);
    }

    // ---- the rows and pages of every list

    IReadOnlyList<MarketGoods> own = Array.Empty<MarketGoods>();
    IReadOnlyList<MarketMesos> ownMesos = Array.Empty<MarketMesos>(), saleMesos = Array.Empty<MarketMesos>();
    readonly int[] firstPage = new int[5];
    static readonly int[] OwnPages = { 1, 3 };

    public void SetOwnGoods(IReadOnlyList<MarketGoods> goods) { own = goods; Changed(1); }
    public void SetMesos(bool own, IReadOnlyList<MarketMesos> rows)
    {
        if (own) ownMesos = rows; else saleMesos = rows;
        if (!own) firstPage[2] = firstPage[4] = 0;
        Changed(own ? 3 : Setup.OneMesoUnit ? 4 : 2);
    }

    void Changed(int page)
    {
        firstPage[page] = Math.Clamp(firstPage[page], 0, Math.Max(0, (CountOf(page) - 1) / PageRows));
        if (page != Page) return;
        Mark(MarketDirty.Rows | MarketDirty.Foot);
        RowsChanged();
    }

    int CountOf(int page) => page switch { 0 => Found.Count, 1 => own.Count, 3 => ownMesos.Count, _ => saleMesos.Count };
    int First => Page == 0 ? 0 : firstPage[Page] * PageRows;
    /// <summary>The rows the page shows.</summary>
    public int RowCount => Math.Clamp(CountOf(Page) - First, 0, PageRows);
    /// <summary>The listing in a row, null on the pages of mesos.</summary>
    public MarketGoods GoodsAt(int row) => Mesos || (uint)row >= (uint)RowCount ? null : Selling ? own[First + row] : Found[row];
    public MarketMesos MesosAt(int row) => !Mesos || (uint)row >= (uint)RowCount ? null : (Selling ? ownMesos : saleMesos)[First + row];
    /// <summary>The number of a row's listing, 0 for none.</summary>
    public long IdAt(int row) => GoodsAt(row)?.Id ?? MesosAt(row)?.Id ?? 0;

    /// <summary>The page as it is told, from 1.</summary>
    public int PageNumber => Page == 0 ? foundPage : firstPage[Page] + 1;
    public bool CanGoBack => Page == 0 ? foundBack && !Loading : firstPage[Page] > 0;
    public bool CanGoOn => Page == 0 ? foundOn && !Loading : First + PageRows < CountOf(Page);

    public void PickPage(bool on)
    {
        if (!(on ? CanGoOn : CanGoBack)) return;
        if (Page == 0) { sortBefore = null; Actions.TurnPage(on); return; }
        firstPage[Page] += on ? 1 : -1;
        Mark(MarketDirty.Rows | MarketDirty.Foot);
        RowsChanged();
    }

    /// <summary>What a row's button says.</summary>
    public string ButtonOf(int row)
    {
        if (MesosAt(row) is { } m) return m.Button;
        return GoodsAt(row) switch
        {
            null => "",
            { Own: true, State: 5 } => "$s_blackmarket_btn_cancel_sell_hide",
            { Own: true, State: 3 } => "$s_blackmarket_btn_cancel_sell_expired",
            { Own: true } => "$s_blackmarket_btn_cancel_sell",
            { State: 3 } => "$s_blackmarket_btn_buy_expired",
            _ => "$s_blackmarket_btn_buy",
        };
    }

    /// <summary>The line under a row's name.</summary>
    public string NoteOf(int row) => GoodsAt(row) switch
    {
        null => MesosAt(row)?.Note ?? "",
        { Own: true, State: 5 } => "$s_blackmarket_notice_hide",
        { Own: true, State: 3 } => "$s_blackmarket_notice_expired",
        { Mine: true } => "$s_blackmarket_notice_my_account_item",
        var g => g.Period,
    };

    /// <summary>A row's button takes a press. One of goods that are sold out does too: the press says so.</summary>
    public bool RowEnabled(int row) => !Waiting && !Loading && (GoodsAt(row) is { } g ? g.Own || g.State is 2 or 4 : MesosAt(row) != null);

    /// <summary>A row's button: buys the goods, or takes the own ones back.</summary>
    public void PickButton(int row)
    {
        if (!RowEnabled(row)) return;
        CloseList();
        LeaveField();
        if (MesosAt(row) is { } m) Actions.PickMesos(m.Id);
        else if (GoodsAt(row) is { Own: true } mine) Actions.TakeBack(mine.Id);
        else if (GoodsAt(row) is { } g) Actions.Buy(g.Id, g.State);
    }

    // ---- what is sold

    /// <summary>The item laid out to be sold, null for none.</summary>
    public MarketSale Sale { get; private set; }
    public string ReferencePrice { get; private set; } = "";
    public long PriceEach => Number(MarketField.Price);
    public int Pieces => (int)Math.Min(int.MaxValue, Number(MarketField.Amount));
    /// <summary>What the whole pile costs its buyer.</summary>
    public long Total => Pieces > 0 && PriceEach > long.MaxValue / Pieces ? long.MaxValue : PriceEach * Pieces;
    /// <summary>The highest price for one piece that the market takes for the pieces laid out.</summary>
    public long MostEach => Math.Max(0, Setup.MaxPrice / Math.Max(1, Pieces));
    public bool RegisterEnabled => Sale != null && !Waiting;

    public void SetSale(MarketSale sale)
    {
        var had = Sale;
        Sale = sale;
        bool same = sale != null && had?.Uid == sale.Uid;
        ReferencePrice = sale?.ReferencePrice ?? "";
        if (sale == null && Focused is MarketField.Price or MarketField.Amount) LeaveField();
        if (!same)
        {
            Put(MarketField.Price, "0");
            Put(MarketField.Amount, sale is { Count: > 0 } ? "1" : "");
        }
        else if (Pieces > sale.Count) Put(MarketField.Amount, sale.Count.ToString(CultureInfo.InvariantCulture));
        Priced();
        Mark(MarketDirty.Sale | MarketDirty.Motion);
        RowsChanged();
        if (sale != null && !same && Page == 1 && AsksPriceAtOnce) Focus(MarketField.Price, true);
    }

    /// <summary>The price is asked for as soon as an item lies on the counter; not where that would bring up a keyboard over it.</summary>
    protected virtual bool AsksPriceAtOnce => true;

    public void SetReferencePrice(string price)
    {
        ReferencePrice = price ?? "";
        Mark(MarketDirty.Sale);
    }

    void Priced()
    {
        Actions?.PriceTyped(Total);
        Mark(MarketDirty.Sale);
    }

    // more pieces at the same price can be more than the market takes: the price for one comes down to what it does take
    void KeepPrice() { if (PriceEach > MostEach) Put(MarketField.Price, Grouped(MostEach)); }

    /// <summary>All pieces of the pile.</summary>
    public void PickAllPieces()
    {
        if (Sale is not { Count: > 0 } sale) return;
        Put(MarketField.Amount, sale.Count.ToString(CultureInfo.InvariantCulture));
        KeepPrice();
        Priced();
    }

    public void PickRegister()
    {
        FinishTyping();
        CloseList();
        LeaveField();
        if (Page == 1) { if (RegisterEnabled) Actions.Register(Sale.Uid, PriceEach, Pieces); }
        else if (Page == 3 && !Waiting) Actions.RegisterMesos();
    }

    public void PickClearSale() { if (Sale != null && !Waiting) Actions.ClearSale(); }

    // ---- the mesos

    public int MesoFrom { get; private set; }
    public int MesoTo { get; private set; }
    public int MesoUnit { get; private set; }
    public long MesoPrice => Number(MarketField.MesoPrice);
    public void SetMesoPrice(long price) => Put(MarketField.MesoPrice, Grouped(price));
    public void ClearMesoSale()
    {
        MesoUnit = 0;
        Put(MarketField.MesoPrice, "0");
        Mark(MarketDirty.Sale);
    }

    public void PickMesoSearch()
    {
        CloseList();
        if (!Waiting) Actions.SearchMesos(MesoFrom, MesoTo);
    }

    // ---- the lists of choices

    public MarketList OpenList { get; private set; }
    IReadOnlyList<string> names = Array.Empty<string>();
    /// <summary>The row the keys marked, -1 for none.</summary>
    public int Marked { get; private set; } = -1;

    public int RowsOf(MarketList list) => list switch
    {
        MarketList.Names => names.Count, MarketList.Kind => kinds.Count, MarketList.LowKind => low.Count, MarketList.Job => jobs.Count, MarketList.Rank => ranks.Count,
        >= MarketList.Option0 and <= MarketList.Option2 => stats[list - MarketList.Option0].Count,
        MarketList.MesoFrom or MarketList.MesoTo => Setup.SearchUnits.Count, MarketList.MesoSale => Setup.SaleUnits.Count, _ => 0,
    };

    public string LabelOf(MarketList list, int row) => list switch
    {
        MarketList.Names => names[row], MarketList.Kind => kinds[row].Label, MarketList.LowKind => low[row].Label, MarketList.Job => jobs[row].Label, MarketList.Rank => ranks[row].Label,
        >= MarketList.Option0 and <= MarketList.Option2 => stats[list - MarketList.Option0][row].Label,
        MarketList.MesoFrom or MarketList.MesoTo => Setup.SearchUnits[row], MarketList.MesoSale => Setup.SaleUnits[row], _ => "",
    };

    public int PickedIn(MarketList list) => list switch
    {
        MarketList.Names or MarketList.None => -1, MarketList.MesoFrom => MesoFrom, MarketList.MesoTo => MesoTo, MarketList.MesoSale => MesoUnit, _ => picks[(int)list],
    };

    public bool ListEnabled(MarketList list) => list switch
    {
        >= MarketList.Option0 and <= MarketList.Option2 => OptionsOffered, _ => RowsOf(list) > 0,
    };

    /// <summary>What a closed list says: the picked row, or why there is none.</summary>
    public string Caption(MarketList list)
    {
        if (!ListEnabled(list)) return list is >= MarketList.Option0 and <= MarketList.Option2 ? "$s_blackmarket_search_default_disable_select" : "$s_blackmarket_search_default_disable_select_lowcategory";
        int row = PickedIn(list);
        return (uint)row < (uint)RowsOf(list) ? LabelOf(list, row) : "";
    }

    /// <summary>A stat that another list asks for already cannot be picked again.</summary>
    public bool RowTakes(MarketList list, int row)
    {
        if (list is < MarketList.Option0 or > MarketList.Option2) return true;
        int at = list - MarketList.Option0;
        var stat = stats[at][row];
        if (stat.Index < 0) return true;
        for (int i = 0; i < OptionLists; i++)
            if (i != at && StatOf(i) is { } o && (o.Index, o.Group, o.Percent) == (stat.Index, stat.Group, stat.Percent)) return false;
        return true;
    }

    /// <summary>A press on a list's box opens it, or closes it again.</summary>
    public void PickList(MarketList list)
    {
        bool open = OpenList != list && ListEnabled(list);
        LeaveField();
        CloseList();
        if (open) ShowList(list);
    }

    void ShowList(MarketList list)
    {
        OpenList = list;
        Marked = -1;
        ListChanged();
        Mark(MarketDirty.List | MarketDirty.Filters | MarketDirty.Sale);
    }

    public void CloseList() { if (OpenList != MarketList.None) ShowList(MarketList.None); }

    public void PickRow(int row)
    {
        var list = OpenList;
        if ((uint)row >= (uint)RowsOf(list) || !RowTakes(list, row)) return;
        string name = list == MarketList.Names ? names[row] : null;
        CloseList();
        switch (list)
        {
            case MarketList.Names: Put(MarketField.Name, name); names = Array.Empty<string>(); break;
            case MarketList.Kind: if (row != PickedIn(list)) SetKind(row); break;
            case MarketList.LowKind: if (row != PickedIn(list)) { picks[(int)list] = row; ReadOptions(); } break;
            case MarketList.Job or MarketList.Rank: picks[(int)list] = row; break;
            case >= MarketList.Option0 and <= MarketList.Option2: if (row != PickedIn(list)) SetStat(list - MarketList.Option0, row); break;
            // the two ends of the range push each other
            case MarketList.MesoFrom: (MesoFrom, MesoTo) = (row, Math.Max(row, MesoTo)); break;
            case MarketList.MesoTo: (MesoFrom, MesoTo) = (Math.Min(row, MesoFrom), row); break;
            case MarketList.MesoSale: MesoUnit = row; Actions?.MesoSaleChanged(); break;
        }
        Mark(MarketDirty.Filters | MarketDirty.Sale);
    }

    void OfferNames()
    {
        if (Focused != MarketField.Name && names.Count == 0) return;
        SetNames(Actions?.NamesWith(Text(MarketField.Name)) ?? Array.Empty<string>());
    }

    public void SetNames(IReadOnlyList<string> to)
    {
        // a name that is typed whole needs no completing
        if (to.Count == 1 && to[0] == Text(MarketField.Name)) to = Array.Empty<string>();
        if (names.SequenceEqual(to) && (OpenList == MarketList.Names) == (to.Count > 0)) return;
        names = to;
        if (Focused == MarketField.Name && to.Count > 0) ShowList(MarketList.Names);
        else if (OpenList == MarketList.Names) CloseList();
    }

    /// <summary>Up and down go through the names, round at their ends.</summary>
    public bool StepName(int by)
    {
        if (OpenList != MarketList.Names) return false;
        MarkRow(Marked < 0 ? by > 0 ? 0 : names.Count - 1 : (Marked + by + names.Count) % names.Count);
        return true;
    }

    public void MarkRow(int row)
    {
        if (Marked == row || row >= RowsOf(OpenList)) return;
        Marked = row;
        Mark(MarketDirty.List);
    }

    public virtual bool StepBack()
    {
        if (OpenList == MarketList.None) return false;
        CloseList();
        return true;
    }
}
