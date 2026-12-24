using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// Session-lived cash shop state mirroring CCashMarketMan (cashinventorybag.cpp:284-961):
/// enabled flag (mode 9, default true), cash balance (mode 1), sale products (mode 0), inventory page (mode 5) and the results
/// of buy (2), gift (3), refund (4) and pickup (7).
/// </summary>
public sealed class CashMarketState
{
    readonly Dictionary<int, CashSaleProduct> saleById = new();
    readonly Dictionary<int, BuyLimit> limits = new();

    /// <summary>CMarketBuyLimitHistory (m_mapLimit's value): the bought count and item uids of one product.</summary>
    sealed class BuyLimit
    {
        public long AccountId, CharacterId;
        public byte Type;
        public int ProductId, Count;
        public readonly List<long> ItemUids = new();
    }

    /// <summary>CCashMarketMan::m_bFlag (cashinventorybag.cpp:285): default true; false causes entry 16 to show box 0xa69.</summary>
    public bool Enabled { get; private set; } = true;
    public int Balance { get; private set; }
    public int InventoryPage { get; private set; } = 1;
    public IReadOnlyList<CashSaleProduct> SaleProducts { get; private set; } = Array.Empty<CashSaleProduct>();
    public IReadOnlyList<CashInventoryProduct> InventoryProducts { get; private set; } = Array.Empty<CashInventoryProduct>();
    /// <summary>The product numbers in the cash shop's basket. Kept here and not in the window: closing it keeps the basket, the end
    /// of the session (<see cref="Reset"/>) empties it.</summary>
    public List<int> Basket { get; } = new();

    public event Action SaleListChanged;
    public event Action<int> BalanceChanged;
    public event Action<int> InventoryPageChanged;
    public event Action<IReadOnlyList<int>> BuySucceeded;
    /// <summary>A failed buy result (mode 2) or a common error (mode 8): the buy that was sent is over.</summary>
    public event Action BuyFailed;
    public event Action<int> ErrorBoxId;
    /// <summary>An error's system notice (FUN_141275260 without numbers, Unk_CashMessage(id, 1, 1, ...) with them): the string id and
    /// the numbers its text names, the answer's code, for 0xa68 the packet's protocol byte before it (cashinventorybag.cpp:521).</summary>
    public event Action<int, int[]> ErrorNotice;
    /// <summary>The type and the tag of an error's or a result's box (FUN_140d73bc0(id, type, 0, tag)): the cash lock's 0xa85 asks
    /// Yes / No with the tag "unlockcash" (cashinventorybag.cpp:702, :784), every other one has the OK alone.</summary>
    public static (int Type, string Tag) BoxShape(int id) => id == 0xa85 ? (1, Hud.MessageBoxController.UnlockCashTag) : (0, "");
    /// <summary>Raised after a 0xC9 history or a 0xCA row changed the buy limit counts.</summary>
    public event Action BuyLimitsChanged;
    /// <summary>A successful gift (mode 3 code 1, FUN_140b07cb0, cashinventorybag.cpp:740-746) to the named character: box
    /// FormatStringId(0xa63, name) whose close shuts the bill dialog the cash shop opened (FUN_140b08fe0, :964).</summary>
    public event Action<string> GiftSent;
    /// <summary>A successful pickup (mode 7 code 1, FUN_140b08ab0, cashinventorybag.cpp:897-924), raised before its box.</summary>
    public event Action<CashPickupResult> PickedUp;
    /// <summary>cashinventorybag.cpp:194, :905: system sound played on KR cash inventory pickup.</summary>
    public const string CashInventoryToBagSound = "cash_InventorytoBag";
    /// <summary>cashinventorybag.cpp:195, :913: system sound played on JP cash inventory pickup.</summary>
    public const string CashBuySound = "cash_Buy";
    /// <summary>cashinventorybag.cpp:922: CItemData::HasStringTag(0x13) triggers CashshopFigureAddressPage URL open.</summary>
    public const int FigureAddressStringTag = 0x13;
    /// <summary>unit_1402ab440_constantsblocks.cpp:1524: default value of Client::Constants::CashshopFigureAddressPage (+0xdaa0).</summary>
    public const string DefaultFigureAddressUrl = "http://maplestory2.nexon.com/cashshop/address";

    /// <summary>A common string box of a successful result (FUN_140d73bc0): pickup 0xa65 / 0xa60 / 0xa61, refund 0xa64.</summary>
    public event Action<int> ResultBoxId;
    /// <summary>PlaySystemSound (cashinventorybag.cpp:905, :913): "cash_InventorytoBag" (KR) or "cash_Buy" (JP).</summary>
    public event Action<string> PlaySound;
    /// <summary>FUN_1418fe1c0 (cashinventorybag.cpp:923): opens CashshopFigureAddressPage when a picked-up item has string tag 0x13.</summary>
    public event Action<string> OpenUrl;

    /// <summary>DAT_143ab0248, the client region (0 KR, 1 JP, 2 NA); CFeatureManager::IsRegionKR / IsRegionJP compare the
    /// region's locale name, which follows it (localepath.cpp:597-607).</summary>
    public Func<int> Region = () => 0;
    /// <summary>The Cash request sender (SendOp 0x6A), for the automatic pickup after a page.</summary>
    public Action<CashRequest> Send = _ => { };
    /// <summary>CItemData::HasStringTag(0x13) for a picked-up item id (cashinventorybag.cpp:919-922).</summary>
    public Func<int, bool> ItemHasStringTag0x13 = _ => false;
    /// <summary>Client::Constants::CashshopFigureAddressPage (+0xdaa0, cashinventorybag.cpp:923).</summary>
    public Func<string> FigureAddressPageUrl = () => DefaultFigureAddressUrl;

    /// <summary>CashRegionSelectB (@0x1401d5ad0, cashproductdata.cpp:245): set in the KR region only.</summary>
    public bool RegionSelectB => Region() == 0;
    /// <summary>CashRegionSelectC (cashproductdata.cpp:261): set in the JP region only.</summary>
    public bool RegionSelectC => Region() == 1;

    public void Reset()
    {
        Enabled = true;
        Balance = 0;
        InventoryPage = 1;
        saleById.Clear();
        SaleProducts = Array.Empty<CashSaleProduct>();
        InventoryProducts = Array.Empty<CashInventoryProduct>();
        limits.Clear();
        Basket.Clear();
    }

    /// <summary>GetBuyLimitCount (@0x140b06ed0, cashinventorybag.cpp:569): the bought count of a product, 0 when unknown.</summary>
    public int BuyLimitCount(int productId) => limits.TryGetValue(productId, out var l) ? l.Count : 0;

    /// <summary>The bought item uids of a product's history (CMarketBuyLimitHistory +0x38).</summary>
    public IReadOnlyList<long> BuyLimitItemUids(int productId) =>
        limits.TryGetValue(productId, out var l) ? l.ItemUids : Array.Empty<long>();

    /// <summary>
    /// FUN_140b06f90 / FUN_140b07060 (cashinventorybag.cpp:582-596): a product with a limit has reached it when its bought
    /// count is at least the limit.
    /// </summary>
    public bool BuyLimitReached(int productId, bool hasLimit, int limit) => hasLimit && BuyLimitCount(productId) >= limit;

    public CashSaleProduct FindSaleProduct(int id) => saleById.TryGetValue(id, out var p) ? p : null;

    /// <summary>FindInventoryProduct (@0x140b06870, cashinventorybag.cpp:454): the page row of serial m_n1c and sub id m_n18.</summary>
    public CashInventoryProduct FindInventoryProduct(int serial, int subId)
    {
        foreach (var p in InventoryProducts)
            if (p.Serial == serial && p.SubId == subId) return p;
        return null;
    }

    /// <summary>GetInventoryProduct (@0x140b067d0, cashinventorybag.cpp:446): the page row at the index, null past the page.</summary>
    public CashInventoryProduct InventoryProductAt(int index) =>
        (uint)index < (uint)InventoryProducts.Count ? InventoryProducts[index] : null;

    /// <summary>SendCashMode4 (@0x140b063b0, cashinventorybag.cpp:372): sends mode 4 only when CashRegionSelectB (KR) is set.</summary>
    public void SendRefund(int serial, int subId, int count)
    {
        if (!RegionSelectB) return;
        Send(CashRequest.Refund(serial, subId, count));
    }

    /// <summary>SendCashMode7 (@0x140b064c0, cashinventorybag.cpp:394): an automatic pickup (flag 1) is not sent unless
    /// CashRegionSelectC is set.</summary>
    public void SendPickup(int serial, int subId, int count, byte flag)
    {
        if (flag == 1 && !RegionSelectC) return;
        Send(CashRequest.Pickup(serial, subId, count, flag));
    }

    /// <summary>
    /// FUN_140b06600 / FUN_140b06680 (cashinventorybag.cpp:418-436): 0x6d when the product is not listed, 0x6a when
    /// <paramref name="now"/> is before its sale start or at/after its sale end, else 0 (buyable). A start or end of 0 reads
    /// as open, as the sale list always read it here (the client compares without that case).
    /// </summary>
    public int PendingCode(int productId, long now)
    {
        var p = FindSaleProduct(productId);
        if (p == null) return 0x6d;
        if (p.Data.SaleStart > 0 && now < p.Data.SaleStart) return 0x6a;
        if (p.Data.SaleEnd > 0 && now >= p.Data.SaleEnd) return 0x6a;
        return 0;
    }

    /// <summary>FUN_140b06980 (cashinventorybag.cpp:466) for a code found on the client side before sending.
    /// <paramref name="protocol"/> is what the caller gives as the packet's protocol byte: 2 a purchase, 3 a gift.</summary>
    public void ShowCommonError(int protocol, int code) => DispatchCommonError(protocol, code);

    /// <summary>CCashMarketMan::OnCash (@0x140b06020, cashinventorybag.cpp:304).</summary>
    public void Apply(CashPacket m)
    {
        switch (m.Kind)
        {
            case CashPacketKind.SaleList:
                saleById.Clear();
                SaleProducts = m.SaleProducts;
                foreach (var p in m.SaleProducts) saleById[p.Id] = p;
                SaleListChanged?.Invoke();
                break;

            case CashPacketKind.Balance:
                if (m.ResultCode == 1)
                {
                    Balance = m.CashBalance;
                    BalanceChanged?.Invoke(m.CashBalance);
                }
                else
                {
                    DispatchBalanceError(m.ResultCode);
                }
                break;

            case CashPacketKind.BuyLimitHistory:
                // FUN_140b06bd0 (cashinventorybag.cpp:528-545): the history replaces the map; a later row of the same
                // product replaces the earlier one (SetAt).
                limits.Clear();
                if (m.LimitHistory != null)
                    foreach (var h in m.LimitHistory)
                    {
                        var l = new BuyLimit { AccountId = h.AccountId, CharacterId = h.CharacterId, Type = h.Type, ProductId = h.ProductId, Count = h.Count };
                        l.ItemUids.AddRange(h.ItemUids);
                        limits[h.ProductId] = l;
                    }
                BuyLimitsChanged?.Invoke();
                break;

            case CashPacketKind.BuyLimitUpdate:
                if (m.LimitHistory is { Count: > 0 } && m.LimitHistory[0] is { } row)
                {
                    // OnBuyLimitHistoryUpdate (cashinventorybag.cpp:547-567): a new product starts from the row's keys with
                    // count 0; CMarketBuyLimitHistory::Merge (@0x140268ca0) adds the row only when the account, type,
                    // product and (type 2) character match.
                    if (!limits.TryGetValue(row.ProductId, out var l))
                    {
                        l = new BuyLimit { AccountId = row.AccountId, CharacterId = row.CharacterId, Type = row.Type, ProductId = row.ProductId };
                        limits[row.ProductId] = l;
                    }
                    if (row.AccountId == l.AccountId && row.Type == l.Type && (l.Type != 2 || row.CharacterId == l.CharacterId)
                        && row.ProductId == l.ProductId)
                    {
                        l.Count += row.Count;
                        l.ItemUids.AddRange(row.ItemUids);
                    }
                    BuyLimitsChanged?.Invoke();
                }
                break;

            case CashPacketKind.BuyResult:
                if (m.ResultCode == 1)
                {
                    foreach (int id in m.BoughtProductIds) Basket.Remove(id);
                    // FUN_140b07490 (cashinventorybag.cpp:654-679): the KR region's cash shop shows its box and takes the answer,
                    // then the sound. (The box of 0x9e0 before it is built and dropped again: FUN_140d73e40 only creates one.)
                    BuySucceeded?.Invoke(m.BoughtProductIds);
                    if (Region() == 0) PlaySound?.Invoke(CashBuySound);
                }
                else
                {
                    DispatchBuyError(m.ResultCode);
                    BuyFailed?.Invoke();
                }
                break;

            case CashPacketKind.InventoryPage:
                if (m.ResultCode == 1)
                {
                    // FUN_140b08760 (cashinventorybag.cpp:848-877): the page's rows replace the held ones; the dialog takes the
                    // page (SetCategory, KR); then with CashRegionSelectC the first row is picked up at once (mode 7 flag 1).
                    InventoryPage = m.Page;
                    InventoryProducts = m.InventoryProducts;
                    InventoryPageChanged?.Invoke(m.Page);
                    if (InventoryProducts.Count > 0 && RegionSelectC)
                        SendPickup(InventoryProducts[0].Serial, InventoryProducts[0].SubId, 1, 1);
                }
                else if (m.ResultCode == 0xff)
                {
                    ErrorNotice?.Invoke(0xa8d, Array.Empty<int>());
                }
                else
                {
                    ErrorNotice?.Invoke(0xa8c, new[] { m.ResultCode });
                }
                break;

            case CashPacketKind.GiftResult:
                if (m.ResultCode == 1) GiftSent?.Invoke(m.GiftTarget ?? "");
                else DispatchGiftError(m.ResultCode);
                break;

            case CashPacketKind.RefundResult:
                // FUN_140b084f0 (cashinventorybag.cpp:814-845)
                if (m.ResultCode == 1) ResultBoxId?.Invoke(0xa64);
                else
                {
                    int box = m.ResultCode switch { 2 => 0xa93, 4 => 0xa94, 7 => 0xa95, 8 => 0xa96, _ => 0 };
                    if (box != 0) ErrorBoxId?.Invoke(box);
                    else ErrorNotice?.Invoke(0xa92, new[] { m.ResultCode });
                }
                break;

            case CashPacketKind.PickupResult:
                if (m.ResultCode == 1 && m.Pickup is { } picked)
                {
                    // FUN_140b08ab0 (cashinventorybag.cpp:897-925): KR box 0xa65 + cash_InventorytoBag, JP box 0xa61 ([900000,1000000))
                    // or 0xa60 + cash_Buy; another region shows no box/sound. If the picked-up item has string tag 0x13, opens
                    // CashshopFigureAddressPage (+0xdaa0).
                    PickedUp?.Invoke(picked);
                    int region = Region();
                    if (region == 0)
                    {
                        ResultBoxId?.Invoke(0xa65);
                        PlaySound?.Invoke(CashInventoryToBagSound);
                    }
                    else if (region == 1)
                    {
                        ResultBoxId?.Invoke((uint)picked.ProductId >= 900000 && (uint)picked.ProductId < 1000000 ? 0xa61 : 0xa60);
                        PlaySound?.Invoke(CashBuySound);
                    }
                    if (FindInventoryProduct(picked.Serial, picked.SubId) is { } prod && ItemHasStringTag0x13(prod.Data.ItemId))
                    {
                        string url = FigureAddressPageUrl?.Invoke() ?? "";
                        if (url.Length > 0) OpenUrl?.Invoke(url);
                    }
                }
                else if (m.ResultCode != 1)
                {
                    int box = m.ResultCode switch { 2 => 0xa8f, 3 => 0xa90, _ => 0 };
                    if (box != 0) ErrorBoxId?.Invoke(box);
                    else if (m.ResultCode == 0xff) ErrorNotice?.Invoke(0xa91, Array.Empty<int>());
                    else ErrorNotice?.Invoke(0xa8e, new[] { m.ResultCode });
                }
                break;

            case CashPacketKind.Enabled:
                Enabled = m.EnabledFlag;
                break;

            case CashPacketKind.Error:
                DispatchCommonError(m.ErrorSub, m.ResultCode);
                BuyFailed?.Invoke();
                break;
        }
    }

    void DispatchBalanceError(int code)
    {
        switch (code)
        {
            case 0x2ee1: ErrorBoxId?.Invoke(0xa79); break;
            case 0x2ee2: ErrorBoxId?.Invoke(0xa7b); break;
            case 0xff: ErrorNotice?.Invoke(0xa7a, Array.Empty<int>()); break;
            default: ErrorNotice?.Invoke(0xa78, new[] { code }); break;
        }
    }

    void DispatchBuyError(int code)
    {
        int box = code switch
        {
            3 => 0xa7d, 4 => 0xa7e, 0x16 => 0xa7f, 0x1a => 0xa80, 0x1e => 0xa81, 0x1f => 0xa82,
            0x2af9 => 0xa84, 0x2afa => 0xa85, 0x2ee1 => 0xa86, 0x2ee2 => 0xa87, 0x2f08 => 0xa88,
            0x2f0c => 0xa89, 0x1d4eb => 0xa8a, 0x1d4fe => 0xa8b, _ => 0,
        };
        if (box != 0) ErrorBoxId?.Invoke(box);
        else if (code == 0xff) ErrorNotice?.Invoke(0xa83, Array.Empty<int>());
        else ErrorNotice?.Invoke(0xa7c, new[] { code });
    }

    /// <summary>FUN_140b07cb0 (cashinventorybag.cpp:749-810): the gift's error boxes, 0xff the notice 0xa83, else 0xa9b.</summary>
    void DispatchGiftError(int code)
    {
        int box = code switch
        {
            1000 => 0xa97, 0x3e9 => 0xa98, 0x3ea => 0xa99, 0x3eb => 0xa9a, 3 => 0xa7d, 4 => 0xa9c, 0x16 => 0xa7f,
            0x1a => 0xa80, 0x1e => 0xa81, 0x1f => 0xa82, 0x2afa => 0xa85, 0x1d4eb => 0xa8a, 0x2ee1 => 0xa86,
            0x2ee2 => 0xa87, 0x2f08 => 0xa88, 0x2f0c => 0xa89, 0x1d4fe => 0xa8b, _ => 0,
        };
        if (box != 0) ErrorBoxId?.Invoke(box);
        else if (code == 0xff) ErrorNotice?.Invoke(0xa83, Array.Empty<int>());
        else ErrorNotice?.Invoke(0xa9b, new[] { code });
    }

    void DispatchCommonError(int protocol, int code)
    {
        int id = code switch
        {
            2 or 0x65 => 0xa6b, 0x66 => 0xa6c, 0x67 => 0xa6d, 0x68 => 0xa6e, 0x69 => 0xa6f,
            0x6a => 0xa71, 0x6b => 0xa72, 0x6c => 0xa73, 0x6d => 0xa74, 0x6e => 0xa75,
            0x6f => 0xa76, 0x70 => 0xa7d, 0x73 or 0x74 => 0xa48, 0x75 => 0xd56, 0x76 => 0xa70,
            _ => 0,
        };
        if (id == 0xa6b) ErrorNotice?.Invoke(id, Array.Empty<int>());
        else if (id != 0) ErrorBoxId?.Invoke(id);
        else ErrorNotice?.Invoke(0xa68, new[] { protocol, code });
    }
}
