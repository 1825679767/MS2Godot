using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// One row of the meso pages' lists as CMesoMarketProductCli's row fillers set it (mesomarketproductcli.cpp:80-127):
/// FillCommonRow's listing id, mesos, token price and unit price, then FillOwnRow's or FillMarketRow's sub text and button
/// text. <see cref="SubText"/> and <see cref="ButtonText"/> are the client's "$key" texts (the movie translates them);
/// <see cref="EndTime"/> is set instead of a sub text when an own row is still on sale (FillOwnRow formats it with
/// s_mesoMarket_endSellTime, a page's matter).
/// </summary>
public sealed record MesoMarketRow(MesoMarketProduct Product, long UnitPrice, string SubText, string ButtonText, long? EndTime)
{
    public long Id => Product.Id;
}

/// <summary>
/// The meso market manager, CMesoMarketMan (client/ms2/mesomarketproductcli.cpp:181-585): the market's limits, the counts
/// (registered today, bought this month), the own listings by listing id (a CRBMap: in unsigned id order), the search result
/// (in the server's order, and by listing id), the checks the pages run before a register or a buy, the price range and what
/// OnMesoMarket (@0x140d6e490) does on each MesoMarket packet (0x99, <see cref="MesoMarketMessage"/>). Only
/// <see cref="SendLoad"/> changes anything on a send (it forgets the lists, as SendMesoMarket does); the rest changes only on
/// the server's answers. ShowResultMessage's UI calls come out as hooks and events, as in <see cref="BlackMarketBook"/>.
/// </summary>
public sealed class MesoMarketBook
{
    /// <summary>FUN_140710590: the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>GetStringByKey / GetStringCommonByKey: the common string of a key.</summary>
    public Func<string, string> CommonKey = _ => "";
    /// <summary>GetStringCommon: the common string of an id.</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>DAT_143ab2898: the mesos held.</summary>
    public Func<long> Mesos = () => 0;
    /// <summary>GetServerTime, for the own rows' expiry.</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>Client::Constants MesoMarketBasePrice (<see cref="GameTables.MesoMarketBasePrice"/>), for the rows' unit price.</summary>
    public Func<long> BasePrice = () => 10000000;
    /// <summary>CBlockManager::FindBlockedAction(kind) found a block (the host's <see cref="BlockBook"/>);
    /// without one results 0x12 / 0x13 show nothing, as in the client.</summary>
    public Func<int, bool> ActionBlocked = _ => false;

    /// <summary>ShowMessageBoxWithCallback(text, 0, ...): an OK box.</summary>
    public event Action<string> Box;
    /// <summary>ShowSystemNotice(text, 1, 1): a notice of a text, its type and whether it also goes to the chat log.</summary>
    public event Action<string, int, bool> Notice;
    /// <summary>CUIService::FUN_141add1f0 = ShowLackMeratAsk.</summary>
    public event Action LackMeratAsk;
    /// <summary>CUIService::ShowLackMesoMarketTokenAsk.</summary>
    public event Action LackTokenAsk;
    /// <summary>ShowBlockNotice(block, kind, 0) for a found block of the kind.</summary>
    public event Action<int> BlockNotice;
    /// <summary>Raised after each packet is applied, with the packet; the pages refresh from it.</summary>
    public event Action<MesoMarketMessage> Changed;

    /// <summary>The block kind of result 0x13.</summary>
    public const int RegisterBlockKind = 0x27;
    /// <summary>The block kind of result 0x12.</summary>
    public const int BuyBlockKind = 0x28;

    static readonly IComparer<long> Unsigned = Comparer<long>.Create((a, b) => ((ulong)a).CompareTo((ulong)b));
    readonly SortedDictionary<long, MesoMarketProduct> own = new(Unsigned);
    readonly List<MesoMarketProduct> market = new();
    readonly Dictionary<long, MesoMarketProduct> marketById = new();

    /// <summary>m_limits: all zero until the first mode 1.</summary>
    public MesoMarketLimits Limits { get; private set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    /// <summary>m_limits.m_bLoaded: a mode 1 has come.</summary>
    public bool LimitsLoaded { get; private set; }
    /// <summary>GetOwn (@0x140d6eb50): m_nOwn, the listings registered today.</summary>
    public int Registered { get; private set; }
    /// <summary>GetBuy (@0x140d6eb70): m_nBuy, the listings bought this month.</summary>
    public int Bought { get; private set; }
    /// <summary>m_mapOwn's values in its order (unsigned listing id), as FillOwnRows walks it.</summary>
    public IReadOnlyCollection<MesoMarketProduct> OwnProducts => own.Values;
    /// <summary>m_arrMarket, as FillMarketRows walks it.</summary>
    public IReadOnlyList<MesoMarketProduct> MarketProducts => market;

    /// <summary>FindOwnProduct (@0x140d6e7e0): the own listing of an id, or null.</summary>
    public MesoMarketProduct FindOwnProduct(long id) => own.GetValueOrDefault(id);
    /// <summary>FindMarketProduct (@0x140d6e890): the search result of an id, or null.</summary>
    public MesoMarketProduct FindMarketProduct(long id) => marketById.GetValueOrDefault(id);

    // ---- sends --------------------------------------------------------------------------------------------------------

    /// <summary>SendMesoMarket (@0x140d6e400): forget the search result and the own listings, then ask (u8 3).</summary>
    public void SendLoad()
    {
        market.Clear();
        marketById.Clear();
        own.Clear();
        Send(new MesoMarketLoadRequest());
    }

    /// <summary>
    /// SendMesoMarketMode7 (uiblackmarketpagemeso.cpp:405) with OnSearchButtonClick's gate (:263): nothing when the lowest
    /// amount is 0 or above the highest. False when nothing was sent.
    /// </summary>
    public bool SendSearch(long minMeso, long maxMeso)
    {
        if (minMeso == 0 || minMeso > maxMeso) return false;
        Send(new MesoMarketSearchRequest(minMeso, maxMeso));
        return true;
    }

    /// <summary>
    /// SendMesoMarketMode8 (uiblackmarketpagemeso.cpp:280), the buy box's yes answer. The page runs <see cref="CanBuy"/> on
    /// the click (:167) and keeps the id in the box. Here the send also needs <see cref="CheckBuy"/> to pass silently: the
    /// client sends the kept id even when a search answer dropped the row meanwhile (the server then answers 9); this
    /// sends only an id of a row the market list still holds. False when nothing was sent.
    /// </summary>
    public bool SendBuy(long id)
    {
        if (CheckBuy(id) != 0) return false;
        Send(new MesoMarketBuyRequest(id));
        return true;
    }

    /// <summary>
    /// SendMesoMarketMode5 (uiblackmarketpagemeso.cpp:615), the terms box's yes answer. The page checks the price field
    /// (the price of one MesoMarketBasePrice of mesos) with <see cref="CanRegister"/> on the click (:570) and keeps the
    /// mesos and <see cref="TotalPrice"/> in the box (:582-583), which the send carries. Here the send also needs
    /// <see cref="CheckRegister"/> to pass silently for the same amounts (the client does not check again at the answer)
    /// and a total above 0. False when nothing was sent.
    /// </summary>
    public bool SendRegister(long meso, long unitPrice)
    {
        if (meso <= 0 || CheckRegister(meso, unitPrice) != 0) return false;
        long total = TotalPrice(meso, unitPrice);
        if (total <= 0) return false;
        Send(new MesoMarketRegisterRequest(meso, total));
        return true;
    }

    /// <summary>
    /// GetTotalPrice (@0x140f1dec0, uiblackmarketpagemeso.cpp:801): the price field × (mesos / MesoMarketBasePrice), integer
    /// division; 0 when the mesos or the base are 0. 0 too when the product does not fit an i64 (the client would wrap).
    /// </summary>
    public long TotalPrice(long meso, long unitPrice)
    {
        long basePrice = BasePrice();
        if (meso == 0 || basePrice == 0) return 0;
        long units = meso / basePrice;
        long total;
        try { total = checked(unitPrice * units); }
        catch (OverflowException) { return 0; }
        return total;
    }

    /// <summary>SendMesoMarketMode6 (uiblackmarketpagemeso.cpp:631): cancel an own listing. Sent only for an id of the own
    /// map (the page's row). False when nothing was sent.</summary>
    public bool SendCancel(long id)
    {
        if (!own.ContainsKey(id)) return false;
        Send(new MesoMarketCancelRequest(id));
        return true;
    }

    // ---- checks -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// CanRegister's tests (@0x140d6e960) without the message, in its order: 5 when the mesos are above those held; 8 when
    /// the own listings are at the own limit (an unsigned compare: a negative limit never stops it); 0xd when the listings
    /// registered today are at the daily limit; 0x10 when the price is outside <see cref="MinPrice"/>..<see cref="MaxPrice"/>;
    /// else 0.
    /// </summary>
    public int CheckRegister(long meso, long price)
    {
        if (meso > Mesos()) return 5;
        if ((ulong)own.Count >= (uint)Limits.OwnLimit) return 8;
        if (Registered >= Limits.DailyRegisterLimit) return 0xd;
        if (price < MinPrice() || price > MaxPrice()) return 0x10;
        return 0;
    }

    /// <summary>CanRegister (@0x140d6e960): <see cref="CheckRegister"/>, showing the result message of a failed test.</summary>
    public bool CanRegister(long meso, long price)
    {
        int code = CheckRegister(meso, price);
        if (code != 0) ShowResultMessage(code);
        return code == 0;
    }

    /// <summary>CanBuy's tests (@0x140d6ea50) without the message, in its order: 9 when the id is not in the search result;
    /// 0xb when it is an own listing; 0xe when the listings bought this month are at the monthly limit; else 0.</summary>
    public int CheckBuy(long id)
    {
        if (!marketById.TryGetValue(id, out var p)) return 9;
        if (p.Own) return 0xb;
        if (Bought >= Limits.MonthlyBuyLimit) return 0xe;
        return 0;
    }

    /// <summary>CanBuy (@0x140d6ea50): <see cref="CheckBuy"/>, showing the result message of a failed test.</summary>
    public bool CanBuy(long id)
    {
        int code = CheckBuy(id);
        if (code != 0) ShowResultMessage(code);
        return code == 0;
    }

    /// <summary>GetMinPrice (@0x140d6ff60): (__int64)(market price × (1.0001 - range rate)) in double, clamped to the lowest and
    /// highest price (FUN_140d706c0: below the lowest gives the lowest, then above the highest the highest).</summary>
    public long MinPrice() => Clamp((long)((double)Limits.MarketPrice * (1.0001 - (double)Limits.RangeRate)));
    /// <summary>GetMaxPrice (@0x140d6ffe0): (__int64)(market price × (1.0001 + range rate)), clamped the same way.</summary>
    public long MaxPrice() => Clamp((long)((double)Limits.MarketPrice * (1.0001 + (double)Limits.RangeRate)));

    long Clamp(long v) => v < Limits.MinPrice ? Limits.MinPrice : v > Limits.MaxPrice ? Limits.MaxPrice : v;

    // ---- rows ---------------------------------------------------------------------------------------------------------

    /// <summary>FillOwnRows (@0x140d6e5b0): FillOwnRow (@0x140d6d940) of each own listing in the map's order.</summary>
    public List<MesoMarketRow> OwnRows()
    {
        long now = ServerTime(), basePrice = BasePrice();
        var rows = new List<MesoMarketRow>(own.Count);
        foreach (var p in own.Values)
            rows.Add(p.IsExpired(now)
                ? new MesoMarketRow(p, p.RowUnitPrice(basePrice), "$s_mesoMarket_own_product_expired", "$s_mesoMarket_cancel_sell_expired", null)
                : new MesoMarketRow(p, p.RowUnitPrice(basePrice), null, "$s_mesoMarket_cancel_sale", p.ExpireTime));
        return rows;
    }

    /// <summary>FillMarketRows (@0x140d6e6d0): FillMarketRow (@0x140d6dab0) of each search result in its order: the sub text
    /// "" ("$s_mesoMarket_own_product" for an own listing) and the buy button.</summary>
    public List<MesoMarketRow> MarketRows()
    {
        long basePrice = BasePrice();
        var rows = new List<MesoMarketRow>(market.Count);
        foreach (var p in market)
            rows.Add(new MesoMarketRow(p, p.RowUnitPrice(basePrice), p.Own ? "$s_mesoMarket_own_product" : "", "$s_mesoMarket_buy_product", null));
        return rows;
    }

    // ---- the packet ---------------------------------------------------------------------------------------------------

    /// <summary>OnMesoMarket (@0x140d6e490): apply one MesoMarket packet.</summary>
    public void OnMesoMarket(MesoMarketMessage m)
    {
        switch (m)
        {
            case MesoMarketMessage.Result r:                    // OnMesoMarketResult @0x140d6eb90
                ShowResultMessage(r.Code);
                break;
            case MesoMarketMessage.Limits l:                    // OnMesoMarketLimits @0x140d6ebe0
                Limits = l.Values;
                LimitsLoaded = true;
                break;
            case MesoMarketMessage.Counts c:                    // OnMesoMarketCounts @0x140d6ec20
                Registered = c.RegisteredToday;
                Bought = c.BoughtThisMonth;
                break;
            case MesoMarketMessage.OwnList o:                   // OnMesoMarketOwnList @0x140d6eca0: RemoveAll, ReadProductMap
                own.Clear();
                foreach (var (key, p) in o.Products) own[key] = p;
                break;
            case MesoMarketMessage.Registered g:                // OnMesoMarketRegistered @0x140d6ecf0: AddOwnProduct by id
                own[g.Product.Id] = g.Product;
                Registered = g.RegisteredToday;
                break;
            case MesoMarketMessage.OwnRemoved x:                // OnMesoMarketOwnRemoved @0x140d6ee00: removed whatever the code
                own.Remove(x.Id);
                ShowResultMessage(x.Code);
                break;
            case MesoMarketMessage.MarketList ml:               // OnMesoMarketMarketList @0x140d6eec0
                market.Clear();
                marketById.Clear();
                market.AddRange(ml.Products);
                foreach (var p in market) marketById[p.Id] = p;
                break;
            case MesoMarketMessage.BuyResult b:                 // OnBuyResult @0x140d6efb0
                Bought = b.BoughtThisMonth;
                if (b.Code is 0 or 0x11) RemoveMarketProduct(b.Id);
                ShowResultMessage(b.Code);
                break;
            default:
                return;                                         // other modes: ignored
        }
        Changed?.Invoke(m);
    }

    /// <summary>RemoveMarketProduct (@0x140d70060): out of the map, and the first row of the id out of the list.</summary>
    void RemoveMarketProduct(long id)
    {
        marketById.Remove(id);
        int i = market.FindIndex(p => p.Id == id);
        if (i >= 0) market.RemoveAt(i);
    }

    /// <summary>The result codes' common string keys (ShowResultMessage's MESO_NOTICE boxes).</summary>
    static string ResultKey(int code) => code switch
    {
        2 => "s_mesoMarket_error_errorDB",
        3 => "s_mesoMarket_error_shutDown",
        4 => "s_mesoMarket_error_alreadyDbWork",
        5 => "s_mesoMarket_error_hasNotMeso",
        8 => "s_mesoMarket_error_maxCountOwnProduct",
        9 => "s_mesoMarket_error_notFoundProduct",
        10 => "s_mesoMarket_error_invalidSearchParam",
        0xb => "s_mesoMarket_error_cannotBuyOwnProduct",
        0xc => "s_mesoMarket_error_cannotBuyExpireDate",
        0xd => "s_mesoMarket_error_maxCountRegister",
        0xe => "s_mesoMarket_error_maxCountBuy",
        0xf => "s_mesoMarket_error_invalidSaleMoney",
        _ => null,
    };

    /// <summary>
    /// ShowResultMessage (@0x140d6f130, mesomarketproductcli.cpp:424): nothing for 0; a box of the code's string for the
    /// plain codes; 6 the lack of merat ask; 7 the lack of token ask; 0x10 a box of s_mesoMarket_error_invalidBuyMerat with
    /// the range in percent and the price range; 0x11 the system notice s_mesoMarket_error_alreadySoldProduct (type 1, to the
    /// chat log too); 0x12 / 0x13 the block notice of kind 0x28 / 0x27 when a block of it is found; 0x14 a box of the common
    /// string 0xd56; any other code a box of s_mesoMarket_error_unknown with the code.
    /// </summary>
    public void ShowResultMessage(int code)
    {
        if (code == 0) return;
        if (ResultKey(code) is { } key) { Box?.Invoke(CommonKey(key)); return; }
        switch (code)
        {
            case 6: LackMeratAsk?.Invoke(); break;
            case 7: LackTokenAsk?.Invoke(); break;
            case 0x10:
                Box?.Invoke(ClientFormat.Format(CommonKey("s_mesoMarket_error_invalidBuyMerat"), Limits.RangeRate * 100.0f, MinPrice(), MaxPrice()));
                break;
            case 0x11: Notice?.Invoke(CommonKey("s_mesoMarket_error_alreadySoldProduct"), 1, true); break;
            case 0x12:
            case 0x13:
                int kind = code == 0x13 ? RegisterBlockKind : BuyBlockKind;
                if (ActionBlocked(kind)) BlockNotice?.Invoke(kind);
                break;
            case 0x14: Box?.Invoke(Common(0xd56)); break;
            default: Box?.Invoke(ClientFormat.Format(CommonKey("s_mesoMarket_error_unknown"), code)); break;
        }
    }
}
