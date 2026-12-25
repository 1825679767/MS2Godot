using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>A row of one of the market's lists of choices: a kind of goods, a job, a quality.</summary>
public readonly record struct MarketChoice(string Label, int Id);

/// <summary>A stat goods can be searched by; <see cref="Index"/> is -1 for "none".</summary>
public sealed record MarketOption(string Label, int Index, int Group, bool Percent, double Default);

/// <summary>What the picked kind of goods can be searched by. <see cref="Lists"/> is null when the last kind's lists stay.</summary>
public sealed record MarketOptions(int Id, bool NamesOffered, IReadOnlyList<(int Place, uint Table, IReadOnlyList<MarketOption> Rows)> Lists);

/// <summary>A stat a search asks for, and its least value.</summary>
public readonly record struct MarketWish(int Index, int Group, bool Percent, double Least);

/// <summary>A search as the window asks for it. A highest level of 0, a highest enchantment and most sockets of -1 are "any".</summary>
public sealed record MarketQuery
{
    public int Category;
    public string Name = "";
    public int MinLevel, MaxLevel, Job = AllJobs, Rank;
    public int Page = 1;
    public byte Sort;
    public bool Details;
    public int EnchantMin, EnchantMax = -1, SocketMin, SocketMax = -1;
    public readonly MarketWish?[] Wishes = new MarketWish?[3];

    public const int AllJobs = 200;
}

/// <summary>What stands over a page's list instead of goods.</summary>
public enum MarketNotice { None, Start, Empty, Own, Loading }

/// <summary>A listing of an item as a row shows it. The name is html in the item's colour; <see cref="State"/> is
/// <see cref="BlackMarketEntry.GetState"/>'s.</summary>
public sealed class MarketGoods
{
    public long Id;
    public int State;
    public string Name = "", Price = "", UnitPrice = "", Period = "";
    public int Level;
    /// <summary>The pieces that are left, and what one of them costs.</summary>
    public int Count;
    public long Each;
    /// <summary>One of the player's own listings on the page of them; <see cref="Mine"/>: one found by a search.</summary>
    public bool Own, Mine;
    public long ListedTime;
    public List<(string Name, object Value)> Slot = new();
}

/// <summary>A listing of mesos as a row shows it. The price is html with its coin.</summary>
public sealed record MarketMesos(long Id, string Mesos, string Words, string Price, string PerUnit, string Note, string Button);

/// <summary>The item laid out to be sold.</summary>
public sealed record MarketSale(long Uid, string Name, int Count, string ReferencePrice, string MaxPrice, List<(string Name, object Value)> Slot);

/// <summary>What never changes while the market is open.</summary>
public sealed record MarketSetup
{
    public int LevelCap = 99;
    public bool Sockets, Mesos, OneMesoUnit, MesoHelp, PriceWords;
    public long MinPrice, MaxPrice;
    public string PriceTooltip = "", Fee = "", PriceIcon = "", ProfitIcon = "";
    public IReadOnlyList<string> SearchUnits = Array.Empty<string>(), SaleUnits = Array.Empty<string>();
}

/// <summary>The texts the pages write beside their lists, as the client words them (html).</summary>
public enum MarketText
{
    OwnCount, PriceWords,
    MesoExplain, MesoAverage, MesoBought, Merats, Tokens,
    MesoPriceTitle, HeldMesos, MesoRange, MesoFee, MesoListedToday, MesoListCount, MesoTotal, MesoProfit,
    Count,
}

/// <summary>What the player does in a drawn market window. The rules are the client's pages' (<see cref="BlackMarketDialogController"/>),
/// the same that answer the movie.</summary>
public interface IBlackMarketActions
{
    /// <summary>A page: 0 the search, 1 the own listings, 2 and 4 the mesos on sale, 3 the own mesos.</summary>
    void ShowPage(int page);
    /// <summary>The kinds inside a kind of goods; none when it stands alone.</summary>
    IReadOnlyList<MarketChoice> KindsIn(int category);
    MarketOptions OptionsOf(int category);
    /// <summary>The item names that hold a typed text.</summary>
    IReadOnlyList<string> NamesWith(string text);
    /// <summary>False when nothing will be sent.</summary>
    bool Search(MarketQuery query);
    bool SortBy(string column, bool up);
    void TurnPage(bool on);
    void Buy(long id, int shownState);
    void TakeBack(long id);
    void PriceTyped(long total);
    void Register(long uid, long price, int count);
    void LayOut(string slotBinding);
    /// <summary>An item of the bag by its number; false when the market does not take it.</summary>
    bool LayOutItem(long uid);
    void ClearSale();
    void SearchMesos(int from, int to);
    /// <summary>A meso row's button: buy it, or take the own one back.</summary>
    void PickMesos(long id);
    void MesoSaleChanged();
    void RegisterMesos();
    void MesoHelp();
}

/// <summary>A market window the engine draws, as its controller fills it.</summary>
public interface IBlackMarketWindow
{
    AsObject Open(UiHost host);
    (double Width, double Height) CentredSize { get; }
    bool CoversStage { get; }
    /// <summary>Escape: whether the window had something of its own to close first.</summary>
    bool StepBack();

    /// <summary>Enter (true) or Tab in one of its fields.</summary>
    void Key(bool enter);
    /// <summary>The up and down keys: marks the name before or after in the open list of names; false without one.</summary>
    bool StepName(int by);

    void SetUp(MarketSetup setup);
    /// <summary>Shows a page without a click of the player's.</summary>
    void SetPage(int page);
    void SetChoices(IReadOnlyList<MarketChoice> kinds, IReadOnlyList<MarketChoice> jobs, IReadOnlyList<MarketChoice> ranks);
    void SetNames(IReadOnlyList<string> names);
    void ClearName();
    /// <summary>One page of the goods found.</summary>
    void SetGoods(IReadOnlyList<MarketGoods> goods, int page, bool canGoBack, bool canGoOn);
    /// <summary>The last search or sorting found no answer: what showed before it still stands.</summary>
    void SearchRefused();
    void SetOwnGoods(IReadOnlyList<MarketGoods> goods);
    void SetMesos(bool own, IReadOnlyList<MarketMesos> rows);
    void SetNotice(int page, MarketNotice notice);
    /// <summary>Null takes the item off the counter.</summary>
    void SetSale(MarketSale sale);
    void SetReferencePrice(string price);
    void SetText(MarketText which, string html);
    /// <summary>The unit of mesos laid out to be sold, and its price for each base amount.</summary>
    int MesoUnit { get; }
    long MesoPrice { get; }
    void SetMesoPrice(long price);
    void ClearMesoSale();
    /// <summary>An answer of the server is out: no other request can be made.</summary>
    void SetWaiting(bool waiting);
}
