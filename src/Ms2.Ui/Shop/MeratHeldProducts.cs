using Ms2.Net.Packets;

namespace Ms2.Ui.Shop;

/// <summary>
/// CMeratMarketMan's held products, the player's own listings (m_products, a map of the product key to CMeratMarketProduct,
/// meratmarketman.cpp), fed by the MeretMarket answers of the seller's own list:
/// <list type="bullet">
/// <item>0x0b OnMySaleProducts (@0x140d5cb90): the map emptied, m_n1b0 (the sales total) kept, every product that exists added.</item>
/// <item>0x0d OnProductRegistered (@0x140d5cfa0): AddProduct; a new one is announced (the market's OnRegisterItem, the register
/// dialog's FUN_141318aa0 and the s_designUpload sound).</item>
/// <item>0x0e OnProductRemoved (@0x140d5d140): removed when the held product of the key has that uid (m_ugc.m_n20).</item>
/// <item>0x12 OnProductUpdated (@0x140d5d2c0) and 0x13 FUN_140d5d3e0: the held product of the key takes the read ugc part
/// (m_ugc.CopyFrom); an unknown key changes nothing.</item>
/// <item>0x16 OnBookMarkList, 0x17 OnBookMarkAdded and 0x18 OnBookMarkRemoved: the bookmark ids (m_bookMarks, at most 16).</item>
/// <item>0x15 OnProductSaleStateChanged (@0x140d5d760): the held product's state m_n28, kind m_n70 and end m_n68; announced to
/// the register dialog's OnProductChanged.</item>
/// <item>0x1a OnSaleNoticeTimes (@0x140d5de90): m_n1b0 from the first i64, the second into every held product's m_ugc.m_n88.</item>
/// <item>0x67 OnAdProducts (@0x140d5c2f0): the ad products (m_270), see <see cref="AdProducts"/>.</item>
/// <item>0x65 OnMainPageProducts (@0x140d5bc30) and 0x66 OnUgcProductsPacket (@0x140d5c2f0): the market's page lists (m_228 and
/// m_248), see <see cref="Premium"/>; the open market builds its page from them (<see cref="ListsArrived"/>).</item>
/// </list>
/// The lists live as long as the process, as CMeratMarketMan does: its destructor (meratmarketman.cpp:322-333) is the only place
/// that empties them all, run by DestroyMeratMarketMan (unit_1414a1c30.cpp:635) at the app's teardown (ms2.cpp:2174); nothing clears
/// them at the character select or a server change, every answer above replaces its own list. The ads also go with each 0x67
/// request and when the field's play sub-scene closes (<see cref="CloseMarketAndClearAds"/>, uiservice.cpp:1154). The page lists
/// go when the market closes (OnDialogClosed(0x4ec1) @0x140d5a1f0: ClearLists) and with every new page.
/// </summary>
public sealed class MeratHeldProducts
{
    readonly Dictionary<MeratKey, MeratProduct> products = new();

    /// <summary>m_n1b0: the seller's sales total of the last 0x0b list.</summary>
    public long SalesTotal { get; private set; }
    /// <summary>m_ne0 (meratmarketman.cpp:540, 2345, 988): accumulated settled merets across the current collect run.</summary>
    public long SettledTotal { get; private set; }
    public void ResetSettledTotal() => SettledTotal = 0;
    /// <summary>GetProductCount (@0x140d56160): every held product. GetRegisteredDesignCount (@0x140d5b170) is
    /// <see cref="DesignCount"/>.</summary>
    public int Count => products.Count;
    public IEnumerable<MeratProduct> All => products.Values;

    /// <summary>OnProductRegistered with a product that was not held yet.</summary>
    public event Action<MeratProduct> Registered;
    /// <summary>OnProductSaleStateChanged of a held product.</summary>
    public event Action<MeratProduct> StateChanged;
    /// <summary>OnProductRemoved (@0x140d5d140) of a held product: the open market's OnRemoveItem (@0x14130e560).</summary>
    public event Action<MeratProduct> Removed;
    /// <summary>OnProductUpdated (@0x140d5d2c0) of a held product: the open market's OnUpdateItem (@0x14130e790).</summary>
    public event Action<MeratProduct> Updated;
    /// <summary>The page lists of a 0x65 (its page 0..2) or 0x66 (3) answer: the open market's BuildItemList(page)
    /// (meratmarketman.cpp:2058-2060, 2206-2208).</summary>
    public event Action<int> ListsArrived;
    /// <summary>0x0b OnMySaleProducts (@0x140d5cb90): RefreshMyShopPage + InitMarketData.</summary>
    public event Action MyShopLoaded;
    /// <summary>0x0c OnSellerList (@0x140d5cf10): RefreshSellerInfo / InitMarketData.</summary>
    public event Action SellerHistoryLoaded;
    /// <summary>0x14 OnSellerSettled (@0x140d5d510): (id, result, amount).</summary>
    public event Action<long, int, long> SellerSettled;
    /// <summary>0x00 OnErrorReply (@0x140d5f610, meratmarketman.cpp:2804): HandleErrorByRequestKind.</summary>
    public event Action<MeratMarketError> ErrorReceived;
    /// <summary>0x16 OnBookMarkList: UpdateSellerList.</summary>
    public event Action BookMarksLoaded;
    /// <summary>0x17 OnBookMarkAdded: ShowSellerProducts(sellerId).</summary>
    public event Action<long> BookMarkAdded;
    /// <summary>0x18 OnBookMarkRemoved: OnRemoveSellerComplete(sellerId).</summary>
    public event Action<long> BookMarkRemoved;
    /// <summary>0x19 OnBookMarkUpdated: OnSellerChanged(sellerId).</summary>
    public event Action<long> BookMarkUpdated;
    /// <summary>0x1a OnSaleNoticeTimes: UpdateSaleNotice.</summary>
    public event Action SaleNoticeUpdated;
    /// <summary>0x6b with another number of days until a sale is collectable: UIMeratMarketDialog::OnSellerVisible(true).</summary>
    public event Action SettleDaysChanged;
    /// <summary>0x1b / 0x20 / 0x21 OnSearchResultPage (meratmarketman.cpp:2498): (page, first, last, total, endPage).</summary>
    public event Action<int, int, int, int, bool> SearchResultArrived;
    /// <summary>0x6e OnHomeRefreshPacket (meratmarketman.cpp:2571).</summary>
    public event Action HomeRefreshArrived;
    /// <summary>0x72 OnRandomCouponPick (meratmarketman.cpp:2581).</summary>
    public event Action<MeratRandomPick> RandomPickArrived;
    /// <summary>AddBasketLine / RemoveBasketLine (meratmarketman.cpp): the basket changed.</summary>
    public event Action<MeratBasketEntry, int> BasketAdded;
    public event Action<MeratKey, int> BasketRemoved;
    /// <summary>A newer list brought the product of a basket line again (<see cref="RefreshBasket"/>).</summary>
    public event Action<MeratBasketEntry, int> BasketUpdated;

    readonly List<MeratProduct> premium = new(), second = new(), searchProducts = new();
    readonly List<MeratSeller> sellers = new();
    readonly List<MeratBasketEntry> basket = new();
    bool hasBoughtBasketLines; // m_b1f0 (MarkBasketLineBought / ClearPendingPurchases, meratmarketman.cpp:1290, 1457)
    /// <summary>m_228: the home page's products (its three groups, then the flagged ones) or a category page's, or the ugc
    /// products of home category 1 (0x66).</summary>
    public IReadOnlyList<MeratProduct> Premium => premium;
    /// <summary>m_248: the ugc products of home category 2 (0x66).</summary>
    public IReadOnlyList<MeratProduct> Second => second;
    /// <summary>m_100: the products of the last 0x1b / 0x20 / 0x21 search answer (meratmarketman.cpp:2498).</summary>
    public IReadOnlyList<MeratProduct> SearchProducts => searchProducts;
    /// <summary>m_history: the seller settlement history of mode 0x0c (meratmarketman.cpp:2250).</summary>
    public IReadOnlyList<MeratSeller> Sellers => sellers;
    /// <summary>m_basket: the basket lines (cap 16, uimeratmarketdialog.cpp:4097).</summary>
    public IReadOnlyList<MeratBasketEntry> Basket => basket;
    /// <summary>Mode 0x6b settle settings (meratmarketman.cpp:2476): [0] settle days, [1..3].</summary>
    public int[] SettleSettings { get; private set; } = Array.Empty<int>();
    /// <summary>CUgcGetCostTable (Inbound Ugc mode 0x15, ugcdef.cpp:2642): sorted threshold -> fee percent.</summary>
    public SortedDictionary<long, int> CostTable { get; } = new();

    /// <summary>The basket cap (0x10, uimeratmarketdialog.cpp:4097).</summary>
    public const int BasketCap = 16;

    /// <summary>AddBasketLine (meratmarketman.cpp): appends a product to the basket up to 16 entries.</summary>
    public bool AddBasketLine(MeratBasketEntry entry)
    {
        if (entry?.Product == null || basket.Count >= BasketCap) return false;
        int idx = basket.Count;
        basket.Add(entry);
        BasketAdded?.Invoke(entry, idx);
        return true;
    }

    /// <summary>RemoveBasketLine (@0x140d584c0, meratmarketman.cpp:1296): removes the basket entry at <paramref name="index"/>.</summary>
    public bool RemoveBasketLine(int index)
    {
        if (index < 0 || index >= basket.Count) return false;
        var key = basket[index]?.Product?.Key ?? default;
        basket.RemoveAt(index);
        BasketRemoved?.Invoke(key, index);
        return true;
    }

    /// <summary>The basket lines take the product of a list that arrives, and with it the price and the packs the server sells now. The client's
    /// line keeps the product it was added with, so its bill would show, and send, a price of long ago.</summary>
    void RefreshBasket(IReadOnlyList<MeratProduct> arrived)
    {
        if (arrived == null) return;
        for (int i = 0; i < basket.Count; i++)
            foreach (var p in arrived)
            {
                if (p == null || !p.Key.Equals(basket[i].Product.Key) || ReferenceEquals(p, basket[i].Product)) continue;
                basket[i].Product = p;
                basket[i].Currency = MeratProductRules.BillCurrency(p);
                BasketUpdated?.Invoke(basket[i], i);
                break;
            }
    }

    /// <summary>GetBasketLine (meratmarketman.cpp): the basket line at <paramref name="index"/>, null when out of range.</summary>
    public MeratBasketEntry GetBasketLine(int index) => index >= 0 && index < basket.Count ? basket[index] : null;

    /// <summary>MarkBasketLineBought (@0x140d583d0, meratmarketman.cpp:1281-1292): marks the basket line
    /// as bought and sets m_b1f0 so ClearPendingPurchases drops it.</summary>
    public void MarkBasketLineBought(MeratBasketEntry line)
    {
        if (line == null) return;
        line.Bought = true;
        hasBoughtBasketLines = true;
    }

    /// <summary>ClearPendingPurchases' basket pass (@0x140d595b0, meratmarketman.cpp:1457-1477): drops every basket line
    /// marked bought in reverse index order and notifies the open market dialog (RemoveBasket).</summary>
    public void ClearBoughtBasketLines()
    {
        if (!hasBoughtBasketLines) return;
        for (int i = basket.Count - 1; i >= 0; i--)
        {
            if (basket[i] is not { Bought: true } line) continue;
            var key = line.Product?.Key ?? default;
            basket.RemoveAt(i);
            BasketRemoved?.Invoke(key, i);
        }
        hasBoughtBasketLines = false;
    }

    /// <summary>m_n1c4 (OnSettleSettings, meratmarketman.cpp:2476): days until a sale is collectable.</summary>
    public int SettleDays => SettleSettings.Length >= 4 ? SettleSettings[3] : 0;

    /// <summary>CMeratMarketMan::IsSettled (@0x140d567c0, meratmarketman.cpp:975): sale time (m_n88) + settle days &lt;= now.</summary>
    public bool IsSettled(MeratSeller s, long now) => s != null && s.Value88 + SettleDays * 86400L <= now;

    /// <summary>FUN_140d56470 (meratmarketman.cpp:905): sum of collectable seller proceeds (IsSettled).</summary>
    public long SettleableAmount(long now)
    {
        long total = 0;
        foreach (var s in sellers) if (IsSettled(s, now)) total += s.Value80;
        return total;
    }

    /// <summary>FUN_140d56490 (meratmarketman.cpp:911): sum of all seller proceeds in history.</summary>
    public long TotalHistoryAmount()
    {
        long total = 0;
        foreach (var s in sellers) if (s != null) total += s.Value80;
        return total;
    }

    /// <summary>First settled seller entry ready for mode 0x14 collection (FUN_140d54ac0, meratmarketman.cpp:544).</summary>
    public MeratSeller NextSettleable(long now)
    {
        foreach (var s in sellers) if (IsSettled(s, now)) return s;
        return null;
    }

    /// <summary>ClearLists (@0x140d57e40, meratmarketman.cpp:1213): m_1f8, m_228, m_248 and search results emptied.</summary>
    public void ClearLists() { premium.Clear(); second.Clear(); searchProducts.Clear(); }

    /// <summary>CloseMarketAndClearAds (@0x140d5a290, meratmarketman.cpp:1615): OnDialogClosed(0x4ec1) (ClearLists, the pending
    /// purchases finished: <see cref="MeratPurchaseQueue.Cancel"/> by the caller), OnDialogClosed(0x4f7f) (nothing for that id)
    /// and ClearAdProducts (@0x140d59ce0: m_270 and the level watch). STILL-OPEN: OnDialogClosed's m_bf8 (not read by a ported
    /// path).</summary>
    public void CloseMarketAndClearAds()
    {
        ClearLists();
        ClearAdProducts();
    }

    /// <summary>FindProduct: the held product of a key, null when none.</summary>
    public MeratProduct Find(MeratKey key) => products.TryGetValue(key, out var p) ? p : null;

    /// <summary>FindAdProduct: the ad product of <paramref name="key"/> in m_270, null when none.</summary>
    public MeratProduct FindAdProduct(MeratKey key)
    {
        for (int i = 0; i < adProducts.Count; i++) if (adProducts[i].Key.Equals(key)) return adProducts[i];
        return null;
    }

    /// <summary>FUN_140d57150 (meratmarketman.cpp): finds a product by key across a bookmarked seller's list (sellerId != 0),
    /// the current shop/home page lists (isShop), the search results, own products, or ad products.</summary>
    public MeratProduct FindProduct(MeratKey key, long sellerId = 0, bool isShop = false)
    {
        if (sellerId != 0 && bookMarkEntries.TryGetValue(sellerId, out var bm))
        {
            foreach (var p in bm.Products) if (p != null && p.Key.Equals(key)) return p;
        }
        if (isShop)
        {
            foreach (var p in premium) if (p != null && p.Key.Equals(key)) return p;
            foreach (var p in second) if (p != null && p.Key.Equals(key)) return p;
        }
        foreach (var p in searchProducts) if (p != null && p.Key.Equals(key)) return p;
        foreach (var p in premium) if (p != null && p.Key.Equals(key)) return p;
        foreach (var p in second) if (p != null && p.Key.Equals(key)) return p;
        if (Find(key) is { } own) return own;
        return FindAdProduct(key);
    }

    /// <summary>FindBasketProduct (@0x140d57f70, meratmarketman.cpp:1233): the product of the first basket line of the key.</summary>
    public MeratProduct FindBasketProduct(MeratKey key)
    {
        foreach (var line in basket) if (line?.Product != null && line.Product.Key.Equals(key)) return line.Product;
        return null;
    }

    /// <summary>m_150 / m_170: the blueprint market's held pages (OnBlueprintPage fills them, the blueprint dialog shows them).</summary>
    public List<MeratProduct> BlueprintProducts => blueprintProducts;
    readonly List<MeratProduct> blueprintProducts = new();

    /// <summary>FindBlueprintProduct (@0x140d576a0, meratmarketman.cpp:1132): m_170's product of the key (SetAt: the last one
    /// held under it), null when none.</summary>
    public MeratProduct FindBlueprintProduct(MeratKey key)
    {
        for (int i = blueprintProducts.Count - 1; i >= 0; i--)
            if (blueprintProducts[i] is { } p && p.Key.Equals(key)) return p;
        return null;
    }

    /// <summary>FUN_140d57150 (meratmarketman.cpp:1095) as a buy answer looks its product up: with a bookmark id only that
    /// bookmark's products; else the search results (m_120), the blueprint page (m_170), the page lists (m_1f8), the basket,
    /// then the ads.</summary>
    public MeratProduct FindAnswered(MeratKey key, long bookmarkId)
    {
        if (bookmarkId != 0)
        {
            if (bookMarkEntries.TryGetValue(bookmarkId, out var bm))
                foreach (var p in bm.Products) if (p != null && p.Key.Equals(key)) return p;
            return null;
        }
        foreach (var p in searchProducts) if (p != null && p.Key.Equals(key)) return p;
        if (FindBlueprintProduct(key) is { } bp) return bp;
        foreach (var p in premium) if (p != null && p.Key.Equals(key)) return p;
        foreach (var p in second) if (p != null && p.Key.Equals(key)) return p;
        return FindBasketProduct(key) ?? FindAdProduct(key);
    }

    /// <summary>A failed buy's product to show again (RefreshAfterBuyFailure's market half): the open market dialog
    /// reselects it (OnProductSelected), the blueprint market refreshes its row when <c>ugc</c> (OnProductChanged).</summary>
    public event Action<MeratProduct, bool> BuyFailedRefresh;

    /// <summary>
    /// RefreshAfterBuyFailure (@0x140d5f330, meratmarketman.cpp:2693), after OnBuyFailed's OnPendingPurchaseResult: a shop's buy
    /// (m_n48 set) only restarts the shop's merat item on error 0x9d while the queue's buy type is the shop's (4); a shop buy is
    /// one row, so its answer has already finished the queue and cleared that type, and the branch never runs (the exe's
    /// StartMeratItem(int) would also only call itself). Else the product of the key (<see cref="FindAnswered"/>): a ugc product
    /// gets state 3 on error 0x6a and is shown again in both dialogs, any other ugc error does nothing; a premium product is
    /// reselected in the market dialog.
    /// </summary>
    public void RefreshAfterBuyFailure(MeretMarketBuy buy, int error)
    {
        if (buy == null || buy.ShopId != 0) return;
        var p = FindAnswered(new MeratKey(buy.PremiumId, buy.UgcId), buy.BookmarkId);
        if (p == null) return;
        if (p.Kind != 0)
        {
            if (error != 0x6a || p.Ugc == null) return;
            p.Ugc.State = 3;
            BuyFailedRefresh?.Invoke(p, true);
        }
        else if (p.Premium != null) BuyFailedRefresh?.Invoke(p, false);
    }

    /// <summary>FindProductByDesignUid (meratmarketman.cpp:769): the first product whose look uid
    /// (m_ugc.m_look.m_n18) is the design's ugc uid.</summary>
    public MeratProduct FindByDesignUid(long ugcUid)
    {
        foreach (var p in products.Values) if (p?.Ugc?.Look is { } l && l.Uid == ugcUid) return p;
        return null;
    }

    /// <summary>FindProductByMusicUid (meratmarketman.cpp:783): the first music product (IsMusicType: category 400..499)
    /// whose music block names the item uid (m_music.m_n18).</summary>
    public MeratProduct FindByMusicUid(long itemUid)
    {
        foreach (var p in products.Values)
            if (p?.Ugc is { } u && IsMusicType(u) && u.Music is { } m && m.ItemUid == itemUid) return p;
        return null;
    }

    /// <summary>UIMeratMarketRegisterDialog::IsAlreadyListed (@0x141319f10): a design (HasCubeTextureMesh or ugc type) is listed
    /// when a held product has its ugc uid; a written score (CItem::FUN_140525790: a music block that is not empty) when a
    /// held music product names its item uid.</summary>
    public bool IsListed(Ms2.Ui.Items.Item item)
    {
        if (item?.Data == null) return false;
        if (item.Data.HasCubeTextureMesh || item.Data.IsUgcType)
            return item.Record?.Ugc is { } look && FindByDesignUid(look.Uid) != null;
        if (item.Record is { HasMusic: true } rec && !string.IsNullOrEmpty(rec.MusicWriter))
            return FindByMusicUid(item.Uid) != null;
        return false;
    }

    /// <summary>GetRegisteredDesignCount (@0x140d5b170) for the register fee: FUN_1406a50b0(m_products)
    /// (meratmarketbasketinfo.cpp:2355) counts the held ugc products that are not music and are on sale (m_n28 == 2; the CN
    /// region also counts state 1). The Maple2 server counts its active listings the same way.</summary>
    public int DesignCount(bool regionCn) =>
        products.Values.Count(p => p?.Ugc is { } u && !IsMusicType(u) && (u.State == 2 || regionCn && u.State == 1));

    /// <summary>GetMarketRegisterFee (@0x1406a5240, meratmarketbasketinfo.cpp:2391) = CLua::CalcMarketRegisterFee(count,
    /// GetLocaleName()) (luautil.cpp:563-578): the Lua calcMarketRegisterFee(n, locale) of the data's lua/Precompiled.m2d
    /// (luapack64.o). By locale, for 0 / 1 / 2..8 / any other count (a negative one too): CN 0/120/200/300, NA 190/290/390/390,
    /// JP 0/30/60/110, every other 0/30/50/100. The KMS chunk has only the CN branch and the 0/30/50/100 rest, so it agrees
    /// for the KR data; the GMS2 chunk adds NA and JP, so the NA data pays 190 before its first listing. A music score pays
    /// none (the dialog's GetRegisterFee).</summary>
    public static long RegisterFee(int designCount, string locale)
    {
        var (none, one, few, many) = locale switch
        {
            "CN" => (0L, 120L, 200L, 300L),
            "NA" => (190L, 290L, 390L, 390L),
            "JP" => (0L, 30L, 60L, 110L),
            _ => (0L, 30L, 50L, 100L),
        };
        return designCount == 0 ? none : designCount == 1 ? one : designCount >= 2 && designCount < 9 ? few : many;
    }

    /// <summary>CLua::CalcMarketSellPriceMinMaxMusicScore (luautil.cpp:581-597), called by GetSellPriceRange (@0x1406a5480,
    /// meratmarketbasketinfo.cpp:2472) with GetLocaleName(): the Lua calcMarketSellPriceMinMaxMusicScore reads get_locale()
    /// (set_locale of the same name, CLuaContext::SetLocale luautil.cpp:249) and returns CN (100, 0), KR (15, 0); the GMS2
    /// chunk returns nothing for any other locale, which the wrapper reads as (0, 0) (CLuaContext::Number past the top is 0),
    /// so the constants stay. A bound of 0 keeps the constant.</summary>
    public static (long Min, long Max) ScoreSellPriceBounds(string locale) => locale switch
    {
        "CN" => (100, 0),
        "KR" => (15, 0),
        _ => (0, 0),
    };

    /// <summary>CUgcMarketProduct::IsMusicType (ugcdef.cpp:2195): the category m_n30 is in 400..499.</summary>
    public static bool IsMusicType(MeratUgcProduct u) => u.CategoryId >= 400 && u.CategoryId <= 499;

    /// <summary>AddProduct (@0x140d55620): only a ugc product (kind 1) is held; true when its key was not held before.</summary>
    public bool Add(MeratProduct p)
    {
        if (p == null || p.Kind != 1) return false;
        bool added = !products.ContainsKey(p.Key);
        products[p.Key] = p;
        return added;
    }

    readonly HashSet<long> bookMarks = new();
    readonly Dictionary<long, MeratBookMarkEntry> bookMarkEntries = new();

    /// <summary>GetBookMarkCount (@0x140d56e40): the held bookmarks (m_bookMarks).</summary>
    public int BookMarkCount => bookMarks.Count;
    public bool HasBookMark(long id) => bookMarks.Contains(id);
    public IEnumerable<MeratBookMarkEntry> BookMarkEntries => bookMarkEntries.Values;
    public MeratBookMarkEntry FindBookMark(long id) => bookMarkEntries.TryGetValue(id, out var e) ? e : null;

    /// <summary>AddBookMark (@0x140d56b40, meratmarketman.cpp:1002): none past 16 (0x10), none twice.</summary>
    bool AddBookMark(MeratBookMark bm, IReadOnlyList<MeratProduct> items = null)
    {
        if (bm == null || bookMarks.Count >= BookMarkCap || !bookMarks.Add(bm.Id)) return false;
        var entry = new MeratBookMarkEntry { Info = bm };
        if (items != null) foreach (var p in items) if (p != null) entry.Products.Add(p);
        bookMarkEntries[bm.Id] = entry;
        return true;
    }

    /// <summary>The bookmark cap of AddBookMark and the market's onClickBookMark (0x10).</summary>
    public const int BookMarkCap = 16;

    /// <summary>~CMeratMarketMan (meratmarketman.cpp:322-333): everything held; see the class text for when the client runs it.</summary>
    public void Clear()
    {
        products.Clear(); bookMarks.Clear(); bookMarkEntries.Clear(); SalesTotal = 0; SettledTotal = 0; EarliestSaleEnd = 0;
        ClearAdProducts(); AdFlags = 0; SellerState = 0; settlement = null;
        sellers.Clear(); basket.Clear(); hasBoughtBasketLines = false; SettleSettings = Array.Empty<int>();
        ClearLists();
    }

    /// <summary>CMeratMarketMan::GetEarliestSaleEnd (@0x140d59980, meratmarketman.cpp:1504-1507): m_n1a8, the earliest sale
    /// end among the player's own products currently on sale (state 2); 0 when none.</summary>
    public long EarliestSaleEnd { get; private set; }

    /// <summary>CMeratMarketMan::UpdateEarliestSaleEnd (@0x140d601c0, meratmarketman.cpp:2238-2246).</summary>
    void UpdateEarliestSaleEnd(MeratProduct p)
    {
        if (p?.Ugc is not { State: 2 } ugc) return;
        EarliestSaleEnd = EarliestSaleEnd != 0 ? Math.Min(EarliestSaleEnd, ugc.SaleEnd) : ugc.SaleEnd;
    }

    readonly List<MeratProduct> adProducts = new();
    // CMeratMarketMan::m_lists (@0x140d59a60, meratmarketman.cpp:1526): sorted by (achieveId, achieveRank), free products first.
    readonly SortedDictionary<(uint AchieveId, int AchieveRank), LinkedList<MeratProduct>> adBuckets = new();

    /// <summary>m_270: the premium products of the last 0x67 answer (AddAdProduct; OnAdProducts skips a ugc product).</summary>
    public IReadOnlyList<MeratProduct> AdProducts => adProducts;
    /// <summary>m_lists: ad products grouped by (AchievementId, AchievementRank), free (SalePrice == 0) first.</summary>
    public IReadOnlyDictionary<(uint AchieveId, int AchieveRank), LinkedList<MeratProduct>> AdBuckets => adBuckets;
    /// <summary>Whether NotifyChangeMyLevel is registered (OnAdProducts :2151 when (flags &amp; 1) != 0 and ads non-empty; cleared by ClearAdProducts :1562).</summary>
    public bool LevelWatchRegistered { get; private set; }
    /// <summary>m_nFlags: the bits of the 0x67 requests not answered yet (1 the ad push dialog, 2 the market's limited tab).</summary>
    public int AdFlags { get; private set; }
    /// <summary>OnAdProducts with the flags of its requests, before ClearFlags: the market refreshes its limited tab on flag 2
    /// (meratmarketman.cpp:2158-2161) and pushes ad bundles on flag 1 (:2160).</summary>
    public event Action<int> AdProductsArrived;

    /// <summary>CMeratMarketMan::AddAdProduct (@0x140d59a60, meratmarketman.cpp:1526-1553): adds to m_270 and its
    /// (AchievementId, AchievementRank) bucket, with free products (SalePrice == 0) inserted at the front.</summary>
    public bool AddAdProduct(MeratProduct p)
    {
        if (p is not { Kind: 0, Premium: { } prem }) return false;
        adProducts.Add(p);
        var key = (unchecked((uint)prem.AchievementId), prem.AchievementRank);
        if (!adBuckets.TryGetValue(key, out var list))
        {
            list = new LinkedList<MeratProduct>();
            adBuckets[key] = list;
        }
        if (prem.SalePrice == 0) list.AddFirst(p);
        else list.AddLast(p);
        return true;
    }

    /// <summary>CMeratMarketMan::ClearAdProducts (@0x140d59ce0, meratmarketman.cpp:1557-1565): clears m_270, m_lists and level watch.</summary>
    public void ClearAdProducts()
    {
        adProducts.Clear();
        adBuckets.Clear();
        LevelWatchRegistered = false;
    }

    /// <summary>CMeratMarketMan::GetVisiblePremiumProducts (@0x140d57a80, meratmarketman.cpp:1174-1201): premium products
    /// in bucket (<paramref name="achieveId"/>, <paramref name="achieveRank"/>) allowed at <paramref name="playerLevel"/>.</summary>
    public List<MeratProduct> GetVisiblePremiumProducts(uint achieveId, int achieveRank, int playerLevel, int levelCap)
    {
        var result = new List<MeratProduct>();
        if (!adBuckets.TryGetValue((achieveId, achieveRank), out var list) || list.Count == 0) return result;
        foreach (var p in list)
        {
            if (p is not { Kind: 0, Premium: { } prem }) continue;
            if (!MeratProductRules.IsLevelAllowed(playerLevel, prem, levelCap)) continue;
            result.Add(p);
        }
        return result;
    }

    /// <summary>
    /// CMeratMarketMan::HasBuyableAdProduct (@0x140d5b6b0, meratmarketman.cpp:2939-2960) and its helper FUN_140d5b710
    /// (@0x140d5b710): returns true when <see cref="AdProducts"/> holds at least one product whose <c>Flag108</c>
    /// (<c>m_premium.m_b108</c>) is false and <c>CanBuyProduct(product, false)</c> holds (non-premium products return true,
    /// premium products are checked by <paramref name="canBuyPremium"/>).
    /// </summary>
    public bool HasBuyableAdProduct(Func<MeratPremiumProduct, bool> canBuyPremium)
    {
        if (adProducts.Count == 0) return false;
        for (int i = 0; i < adProducts.Count; i++)
        {
            var p = adProducts[i];
            if (p == null) continue;
            if (p.Premium != null && p.Premium.Flag108) continue;
            if (p.Kind == 0 && p.Premium is { } prem)
            {
                if (canBuyPremium != null && canBuyPremium(prem)) return true;
            }
            else
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>SendMeretMarketMode103 (@0x140d543c0, meratmarketman.cpp:420): the 0x67 request; the held ads are dropped
    /// (ClearAdProducts @0x140d59ce0) and the flag marked.</summary>
    public MeretMarketModeRequest RequestAds(int flag)
    {
        ClearAdProducts();
        AdFlags |= flag;
        return new MeretMarketModeRequest(0x67);
    }

    /// <summary>m_nSellerState: 1 while a seller's sales are settled (FUN_140d54ac0, meratmarketman.cpp:545), else 0.</summary>
    public int SellerState { get; private set; }

    /// <summary>SetSellerState (@0x140d566f0, meratmarketman.cpp:955): true when the state changed (the open market's
    /// SetCollectState then).</summary>
    public bool SetSellerState(int state)
    {
        bool changed = SellerState != state;
        SellerState = state;
        return changed;
    }

    /// <summary>What a settlement run needs besides the answers: the server's time (m_nf0), the 0x14 request of a seller id
    /// (SendMeretMarketMode20), the box of the settled sum (0xa36) and the box of a refused request (0xa04).</summary>
    public sealed record Settlement(Func<long> ServerTime, Action<long> Ask, Action<long> ShowTotal, Action ShowFailed);

    /// <summary>The run whose 0x14 request is not answered yet. It is the manager's, not the dialog's: OnDialogClosed(0x4ec1)
    /// (@0x140d5a1f0, meratmarketman.cpp:1600) leaves the state as it is, so the run goes on with the market closed.</summary>
    Settlement settlement;

    /// <summary>FUN_140d54ac0 (@0x140d54ac0, meratmarketman.cpp:538-552): asks for the first settled seller. A run that is on
    /// is not started again (a second click must not ask twice). True when it started.</summary>
    public bool StartSettlement(Settlement run)
    {
        if (NextSettleable(run.ServerTime()) is not { } next || !SetSellerState(1)) return false;
        ResetSettledTotal();
        settlement = run;
        run.Ask(next.Id);
        return true;
    }

    /// <summary>ShowSettlementResult (@0x140d56840, meratmarketman.cpp:984-998): the state 0, and the settled sum's box when a
    /// run was on and settled something.</summary>
    void ShowSettlementResult()
    {
        long total = SettledTotal;
        bool ran = SetSellerState(0);
        ResetSettledTotal();
        if (ran && total > 0) settlement?.ShowTotal(total);
    }

    /// <summary>The refused requests whose window empties its result list (HandleErrorByRequestKind, meratmarketman.cpp:2755): every
    /// search and product lookup.</summary>
    public static bool ClearsSearch(MeratMarketError error) => error is { Kind: 0x1b or 0x1c or 0x1d or 0x20 or 0x21 or 0x68 or 0x69 };

    /// <summary>One MeretMarket answer; the modes of other lists change nothing.</summary>
    public void Apply(MeretMarketBrowse m)
    {
        if (m == null) return;
        if (basket.Count > 0)
        {
            if (m.HomeGroups != null) foreach (var g in m.HomeGroups) RefreshBasket(g);
            RefreshBasket(m.Products);
        }
        switch (m.Mode)
        {
            case 0x00:                                       // OnErrorReply / HandleErrorByRequestKind (@0x140d5fea0, meratmarketman.cpp:2749, 2804)
                if (m.Error != null)
                {
                    if (m.Error.Kind == 0x14)
                    {
                        ShowSettlementResult();
                        var failed = settlement;
                        settlement = null;
                        failed?.ShowFailed();
                    }
                    if (ClearsSearch(m.Error))               // ClearSearchResults (@0x140d60050, :2775-2801)
                    {
                        // the blueprint market reads its emptied list in OnBrowse
                        if (m.Error.BlueprintDialog == 1) blueprintProducts.Clear();
                        else { searchProducts.Clear(); SearchResultArrived?.Invoke(1, 0, 0, 0, false); }
                    }
                    ErrorReceived?.Invoke(m.Error);
                }
                break;
            case 0x0b:
                products.Clear();
                SalesTotal = m.SalesTotal;
                EarliestSaleEnd = 0;
                foreach (var p in m.Products) { UpdateEarliestSaleEnd(p); Add(p); }
                MyShopLoaded?.Invoke();
                break;
            case 0x0c:                                       // OnSellerList (meratmarketman.cpp:2250)
                sellers.Clear();
                if (m.Sellers != null) sellers.AddRange(m.Sellers);
                SetSellerState(0);                           // RecalcSalesSums (@0x140d56190, :865)
                SellerHistoryLoaded?.Invoke();
                break;
            case 0x0d:
                if (m.Products.Count > 0 && Add(m.Products[0])) Registered?.Invoke(m.Products[0]);
                break;
            case 0x0e:
                if (Find(m.Key) is { Ugc: { } u } gone && u.Uid == m.Uid) { products.Remove(m.Key); Removed?.Invoke(gone); }
                break;
            case 0x12: case 0x13:
                if (m.Products.Count > 0 && m.Products[0] is { Ugc: { } read } np && Find(np.Key) is { } held)
                {
                    held.Ugc = read;
                    Updated?.Invoke(held);
                }
                break;
            case 0x14:                                       // OnSellerSettled (@0x140d5d500, meratmarketman.cpp:2334-2360)
            {
                int idx = sellers.FindIndex(s => s != null && s.Id == m.Id);
                if (idx < 0) break;
                sellers.RemoveAt(idx);
                if (m.Result == 0x3fa && SellerState != 0)
                {
                    SettledTotal += m.Amount;
                    if (settlement != null && NextSettleable(settlement.ServerTime()) is { } next) settlement.Ask(next.Id);
                    else { ShowSettlementResult(); settlement = null; }
                }
                else
                {
                    // the client leaves the state on after any other result, which would keep the button dead
                    SetSellerState(0);
                    ResetSettledTotal();
                    settlement = null;
                }
                SellerSettled?.Invoke(m.Id, m.Result, m.Amount);
                break;
            }
            case 0x65:                                       // OnMainPageProducts (meratmarketman.cpp:2043-2128)
                if (m.Page <= 2)
                {
                    ClearLists();                            // ReadHomePage / ReadCategoryPage
                    if (m.Page == 0 && m.HomeGroups != null)
                        foreach (var g in m.HomeGroups) if (g != null) foreach (var p in g) if (p != null) premium.Add(p);
                    foreach (var p in m.Products) if (p != null) premium.Add(p);
                }
                ListsArrived?.Invoke(m.Page);
                break;
            case 0x66:                                       // OnUgcProductsPacket (meratmarketman.cpp:2182-2209)
                ClearLists();
                foreach (var p in m.Products)
                    if (p?.Ugc is { } hu) { if (hu.HomeCategory == 1) premium.Add(p); else if (hu.HomeCategory == 2) second.Add(p); }
                ListsArrived?.Invoke(3);
                break;
            case 0x16:                                       // OnBookMarkList (@0x140d5da10): ClearBookMarks, then each read
                bookMarks.Clear();
                bookMarkEntries.Clear();
                if (m.BookMarks != null) foreach (var b in m.BookMarks) AddBookMark(b);
                BookMarksLoaded?.Invoke();
                break;
            case 0x17:                                       // OnBookMarkAdded (@0x140d5dba0): a held id changes nothing
                if (m.BookMarks is { Count: > 0 } added && AddBookMark(added[0], m.Products))
                    BookMarkAdded?.Invoke(added[0].Id);
                break;
            case 0x18:                                       // OnBookMarkRemoved (@0x140d5dcf0)
                bookMarks.Remove(m.Id);
                bookMarkEntries.Remove(m.Id);
                BookMarkRemoved?.Invoke(m.Id);
                break;
            case 0x19:                                       // OnBookMarkUpdated (meratmarketman.cpp:2440)
                if (m.BookMarks is { Count: > 0 } upd && bookMarkEntries.TryGetValue(upd[0].Id, out var bmEntry))
                {
                    bmEntry.Info = upd[0];
                    bmEntry.Products.Clear();
                    foreach (var p in m.Products) if (p != null) bmEntry.Products.Add(p);
                    BookMarkUpdated?.Invoke(upd[0].Id);
                }
                break;
            case 0x1a:                                       // OnSaleNoticeTimes (meratmarketman.cpp:2454-2466)
                SalesTotal = m.SalesTotal;
                foreach (var p in products.Values) if (p?.Ugc is { } saleUgc) saleUgc.Time88 = m.SaleEnd;
                SaleNoticeUpdated?.Invoke();
                break;
            case 0x1b: case 0x20: case 0x21:                 // OnSearchResultPage (meratmarketman.cpp:2498)
            {
                int page = m.Page;
                bool more = false;
                if (page > 1 && m.Count == 0) { page--; more = true; }
                else searchProducts.Clear();
                int first = Math.Max(page - 1, 0) % MeratMarketDialogController.UnitPageCount * 18;
                foreach (var p in m.Products) if (p != null) searchProducts.Add(p);
                int end = first + 17;
                int last = Math.Min(end, searchProducts.Count - 1);
                if (!more) more = last < end;
                SearchResultArrived?.Invoke(page, first, last, m.Total, more);
                break;
            }
            case 0x1c:                                       // OnBlueprintPage (meratmarketman.cpp:2534-2558)
                // a page past the end (page > 1, no rows) keeps the held ones; any other answer replaces them, open dialog or not
                if (!(m.Page > 1 && m.Count == 0)) blueprintProducts.Clear();
                foreach (var p in m.Products) if (p != null) blueprintProducts.Add(p);
                break;
            case 0x67:                                       // OnAdProducts (meratmarketman.cpp:2129-2178)
                ClearAdProducts();
                foreach (var p in m.Products) AddAdProduct(p);
                if ((AdFlags & 1) != 0 && adProducts.Count > 0) LevelWatchRegistered = true;
                int flags = AdFlags;
                AdProductsArrived?.Invoke(flags);
                AdFlags = 0;
                break;
            case 0x6b:                                       // OnSettleSettings (meratmarketman.cpp:2476)
                if (m.Settings != null)
                {
                    int days = SettleDays;
                    SettleSettings = m.Settings;
                    if (days == SettleDays) break;
                    SetSellerState(0);                       // and RecalcSalesSums: the sums are counted when they are read
                    SettleDaysChanged?.Invoke();
                }
                break;
            case 0x6e:                                       // OnHomeRefreshPacket (meratmarketman.cpp:2571)
                HomeRefreshArrived?.Invoke();
                break;
            case 0x72:                                       // OnRandomCouponPick (meratmarketman.cpp:2581)
                if (m.RandomPick != null) RandomPickArrived?.Invoke(m.RandomPick);
                break;
            case 0x15:
                if (Find(m.Key) is { Ugc: { } s } changed)
                {
                    s.State = m.State;
                    s.SellKind = m.SaleKind;
                    s.SaleEnd = m.Time;
                    UpdateEarliestSaleEnd(changed);          // OnProductSaleStateChanged (meratmarketman.cpp:2379)
                    StateChanged?.Invoke(changed);
                }
                break;
        }
    }
}

/// <summary>CUgcCharBookMark (meratmarketman.cpp): a bookmarked seller and its cached product list.</summary>
public sealed class MeratBookMarkEntry
{
    public MeratBookMark Info;
    public readonly List<MeratProduct> Products = new();
}

/// <summary>CMeratMarketBasket (meratmarketbasketinfo.cpp): one line in the market basket.</summary>
public sealed class MeratBasketEntry
{
    public MeratProduct Product;
    public long SellerId;
    public int Currency = 1;
    public int Option;
    /// <summary>CMeratMarketBasket::m_b34 (SetBought / IsBought, meratmarketman.cpp:1289, 1463).</summary>
    public bool Bought;
}
