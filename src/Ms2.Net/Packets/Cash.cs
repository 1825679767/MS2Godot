// Inbound 0xAD Cash (GMS2 0xAF): CCashMarketMan::OnCash (@0x140b06020, cashinventorybag.cpp:304, networkservice.cpp:694).
// Outbound 0x6A Cash (GMS2 0x6B): CCashMarketMan::SendCashMode0..7 (cashinventorybag.cpp:332-415).
// Product wire formats: commonfiles/cashproductdata.cpp (@0x1401d4f40, @0x1401d5580, @0x1401d5840).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

public enum CashPacketKind
{
    Unknown,
    SaleList,
    Balance,
    BuyResult,
    GiftResult,
    RefundResult,
    InventoryPage,
    PickupResult,
    Error,
    Enabled,
    /// <summary>Mode 0xC9: the whole buy limit history (FUN_140b06bd0, cashinventorybag.cpp:528).</summary>
    BuyLimitHistory,
    /// <summary>Mode 0xCA: one bought row merged into the history (OnBuyLimitHistoryUpdate, cashinventorybag.cpp:547).</summary>
    BuyLimitUpdate,
}

/// <summary>
/// CMarketBuyLimitHistory::Read (@0x140268e70, unit_140268b20_marketbuylimithistory.cpp): account id, character id
/// (compared only for type 2), u8 type, product id, bought count, then the bought item uids (i32 count, i64 each).
/// A 0xCA row is CDBMarketBuyLimitHistory::Read (@0x140268a00): the same fields with one item uid and no count prefix.
/// </summary>
public sealed record CashBuyLimitHistory(long AccountId, long CharacterId, byte Type, int ProductId, int Count, IReadOnlyList<long> ItemUids)
{
    public static CashBuyLimitHistory Read(ByteReader r)
    {
        long account = r.ReadLong();
        long character = r.ReadLong();
        byte type = r.ReadByte();
        int product = r.ReadInt();
        int count = r.ReadInt();
        int n = r.ReadInt();
        if (n < 0 || n > r.Available / 8) throw new PacketLayoutException("Cash buy limit uid count");
        var uids = new long[n];
        for (int i = 0; i < n; i++) uids[i] = r.ReadLong();
        return new CashBuyLimitHistory(account, character, type, product, count, uids);
    }

    public static CashBuyLimitHistory ReadRow(ByteReader r)
    {
        long account = r.ReadLong();
        long character = r.ReadLong();
        byte type = r.ReadByte();
        int product = r.ReadInt();
        int count = r.ReadInt();
        long uid = r.ReadLong();
        return new CashBuyLimitHistory(account, character, type, product, count, new[] { uid });
    }
}

/// <summary>CCashProductData::Read (@0x1401d4f40, cashproductdata.cpp:138).</summary>
public sealed record CashProductData(
    int ProductSn,
    string Name,
    int ItemId,
    byte ItemRank,
    long Price,
    long OriginalValue,
    byte SaleTag,
    byte CategoryA,
    byte CategoryB,
    int Slot,
    int Page,
    byte CanGift,
    byte CanRefund,
    long Timestamp,
    long SaleStart,
    long SaleEnd,
    byte LimitType,
    int LimitMax,
    int LimitBought)
{
    public static CashProductData Read(ByteReader r)
    {
        int sn = r.ReadInt();
        string name = r.ReadUnicodeString();
        int itemId = ItemReader.Name(r.ReadInt());
        byte rank = r.ReadByte();
        long price = r.ReadLong();
        long val = r.ReadLong();
        byte saleTag = r.ReadByte();
        byte catA = r.ReadByte();
        byte catB = r.ReadByte();
        int slot = r.ReadInt();
        int page = r.ReadInt();
        byte canGift = r.ReadByte();
        byte canRefund = r.ReadByte();
        long ts = r.ReadLong();
        long start = r.ReadLong();
        long end = r.ReadLong();
        byte limitType = r.ReadByte();
        int limitMax = r.ReadInt();
        int limitBought = r.ReadInt();
        return new CashProductData(sn, name, itemId, rank, price, val, saleTag, catA, catB,
            slot, page, canGift, canRefund, ts, start, end, limitType, limitMax, limitBought);
    }
}

/// <summary>A mode 7 result of code 1 (FUN_140b08ab0, cashinventorybag.cpp:899-902): nA, nB, nC, nD.</summary>
public sealed record CashPickupResult(int Serial, int SubId, int Count, int ProductId);

/// <summary>CCashSaleProduct::Read (@0x1401d5580, cashproductdata.cpp:198).</summary>
public sealed record CashSaleProduct(int Id, int SalePrice, CashProductData Data)
{
    public static CashSaleProduct Read(ByteReader r) => new(r.ReadInt(), r.ReadInt(), CashProductData.Read(r));
}

/// <summary>CCashInventoryProduct::Read (@0x1401d5840, cashproductdata.cpp:234): m_n18 (<see cref="SubId"/>), m_n1c
/// (<see cref="Serial"/>), m_n24, m_n20, m_nB8 (<see cref="Flags"/>: set once a gift was accepted), the sender m_strA8, the
/// message m_strB0, then the product. The row's key is (m_n1c, m_n18) (FindInventoryProduct @0x140b06870); m_n1c is the order
/// serial the buy result (mode 2) hands back, not a product id.</summary>
public sealed record CashInventoryProduct(
    int SubId,
    int Serial,
    int OrderId,
    int ItemCount,
    byte Flags,
    string SenderName,
    string GiftMessage,
    CashProductData Data)
{
    public static CashInventoryProduct Read(ByteReader r) => new(
        r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadByte(),
        r.ReadUnicodeString(), r.ReadUnicodeString(), CashProductData.Read(r));
}

/// <summary>
/// Inbound 0xAD / GMS2 0xAF (CCashMarketMan::OnCash, cashinventorybag.cpp:304).
/// Modes 0xC9/0xCA carry the market buy limit history (<see cref="LimitHistory"/>); the layout is the same on GMS2 (the
/// GMS2 server does not send either mode, so the KMS2 client's reader is the reference for both).
/// </summary>
public sealed record CashPacket(
    CashPacketKind Kind,
    byte Mode,
    int ResultCode,
    int CashBalance,
    int Page,
    bool EnabledFlag,
    byte ErrorSub,
    string GiftTarget,
    IReadOnlyList<CashSaleProduct> SaleProducts,
    IReadOnlyList<CashInventoryProduct> InventoryProducts,
    IReadOnlyList<int> BoughtProductIds,
    IReadOnlyList<CashBuyLimitHistory> LimitHistory = null,
    CashPickupResult Pickup = null)
{
    static readonly IReadOnlyList<CashSaleProduct> NoSale = Array.Empty<CashSaleProduct>();
    static readonly IReadOnlyList<CashInventoryProduct> NoInv = Array.Empty<CashInventoryProduct>();
    static readonly IReadOnlyList<int> NoIds = Array.Empty<int>();

    public static CashPacket Read(ByteReader r)
    {
        byte mode = r.ReadByte();
        switch (mode)
        {
            case 0:
            {
                int count = r.ReadInt();
                if (count < 0 || count > r.Available / 40)
                    throw new InvalidDataException($"Cash sale list count {count}");
                var list = new CashSaleProduct[count];
                for (int i = 0; i < count; i++) list[i] = CashSaleProduct.Read(r);
                r.ExpectEnd("Cash sale list");
                return new CashPacket(CashPacketKind.SaleList, mode, 1, 0, 0, false, 0, "", list, NoInv, NoIds);
            }
            case 1:
            {
                int code = r.ReadInt();
                int cash = r.ReadInt();
                r.ExpectEnd("Cash balance");
                return new CashPacket(CashPacketKind.Balance, mode, code, cash, 0, false, 0, "", NoSale, NoInv, NoIds);
            }
            case 2:
            {
                int code = r.ReadInt();
                var bought = NoIds;
                if (code == 1)
                {
                    _ = r.ReadInt();
                    int count = r.ReadInt();
                    if (count < 0 || count > r.Available / 4)
                        throw new InvalidDataException($"Cash buy result count {count}");
                    var ids = new int[count];
                    for (int i = 0; i < count; i++) ids[i] = r.ReadInt();
                    bought = ids;
                }
                r.ExpectEnd("Cash buy result");
                return new CashPacket(CashPacketKind.BuyResult, mode, code, 0, 0, false, 0, "", NoSale, NoInv, bought);
            }
            case 3:
            {
                int code = r.ReadInt();
                string target = r.ReadUnicodeString();
                r.ExpectEnd("Cash gift result");
                return new CashPacket(CashPacketKind.GiftResult, mode, code, 0, 0, false, 0, target, NoSale, NoInv, NoIds);
            }
            case 4:
            {
                int code = r.ReadInt();
                if (code == 1) { _ = r.ReadInt(); _ = r.ReadInt(); _ = r.ReadInt(); }
                r.ExpectEnd("Cash refund result");
                return new CashPacket(CashPacketKind.RefundResult, mode, code, 0, 0, false, 0, "", NoSale, NoInv, NoIds);
            }
            case 5:
            {
                int code = r.ReadInt();
                int page = 0;
                IReadOnlyList<CashInventoryProduct> inv = NoInv;
                if (code == 1)
                {
                    page = r.ReadInt();
                    int count = r.ReadInt();
                    if (count < 0 || count > r.Available / 40)
                        throw new InvalidDataException($"Cash inventory count {count}");
                    var arr = new CashInventoryProduct[count];
                    for (int i = 0; i < count; i++) arr[i] = CashInventoryProduct.Read(r);
                    inv = arr;
                }
                r.ExpectEnd("Cash inventory");
                return new CashPacket(CashPacketKind.InventoryPage, mode, code, 0, page, false, 0, "", NoSale, inv, NoIds);
            }
            case 7:
            {
                // FUN_140b08ab0 (cashinventorybag.cpp:893): code 1 is followed by the row's serial and sub id, the count and
                // the product id.
                int code = r.ReadInt();
                CashPickupResult picked = null;
                if (code == 1) picked = new CashPickupResult(r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt());
                r.ExpectEnd("Cash pickup result");
                return new CashPacket(CashPacketKind.PickupResult, mode, code, 0, 0, false, 0, "", NoSale, NoInv, NoIds, null, picked);
            }
            case 8:
            {
                byte sub = r.ReadByte();
                int res = r.ReadInt();
                r.ExpectEnd("Cash error");
                return new CashPacket(CashPacketKind.Error, mode, res, 0, 0, false, sub, "", NoSale, NoInv, NoIds);
            }
            case 9:
            {
                bool on = r.ReadByte() == 1;
                r.ExpectEnd("Cash enabled");
                return new CashPacket(CashPacketKind.Enabled, mode, 1, 0, 0, on, 0, "", NoSale, NoInv, NoIds);
            }
            case 0xC9:
            {
                // FUN_140b06bd0 (cashinventorybag.cpp:528-545): i32 count, then per entry a u8 "has" flag and a history.
                int n = r.ReadInt();
                if (n < 0 || n > r.Available) throw new PacketLayoutException("Cash buy limit history count");
                var rows = new List<CashBuyLimitHistory>(n);
                for (int i = 0; i < n; i++)
                    if (r.ReadByte() != 0) rows.Add(CashBuyLimitHistory.Read(r));
                r.ExpectEnd("Cash buy limit history");
                return new CashPacket(CashPacketKind.BuyLimitHistory, mode, 1, 0, 0, false, 0, "", NoSale, NoInv, NoIds, rows);
            }
            case 0xCA:
            {
                var row = CashBuyLimitHistory.ReadRow(r);
                r.ExpectEnd("Cash buy limit update");
                return new CashPacket(CashPacketKind.BuyLimitUpdate, mode, 1, 0, 0, false, 0, "", NoSale, NoInv, NoIds, new[] { row });
            }
            default:
                return new CashPacket(CashPacketKind.Unknown, mode, 0, 0, 0, false, 0, "", NoSale, NoInv, NoIds);
        }
    }
}

/// <summary>
/// Outbound 0x6A / GMS2 0x6B (SendOp::Cash, CCashMarketMan::SendCashMode0..7, cashinventorybag.cpp:332-415):
/// 0 = request sale products; 1 = request balance; 2 = buy (i32, i32); 5 = request inventory page (i32 page);
/// 6 = accept a gift (i32 serial, i32 sub id); 7 = pickup (i32, i32, i32, u8).
/// </summary>
public sealed record CashRequest(byte Mode, int Arg0 = 0, int Arg1 = 0, int Arg2 = 0, byte Flag = 0,
    string Recipient = null, string Message = null) : IOutPacket
{
    public Outbound Op => Outbound.Cash;

    public static CashRequest SaleProducts() => new(0);
    public static CashRequest Balance() => new(1);
    public static CashRequest Buy(int productId, int count) => new(2, productId, count);
    /// <summary>Gift purchase, mode 3 (SendCashMode3 @0x140b062c0, cashinventorybag.cpp:358): product, count, recipient, message.</summary>
    public static CashRequest Gift(int productId, int count, string recipient, string message) =>
        new(3, productId, count, Recipient: recipient ?? "", Message: message ?? "");
    /// <summary>Mode 4 (SendCashMode4 @0x140b063b0, cashinventorybag.cpp:372): refunds/retracts an inventory row (m_n1c, m_n18, count).</summary>
    public static CashRequest Refund(int serial, int subId, int count) => new(4, serial, subId, count);
    public static CashRequest InventoryPage(int page) => new(5, page);
    /// <summary>Mode 7 (SendCashMode7 @0x140b064c0, cashinventorybag.cpp:394): moves an inventory row (m_n1c, m_n18) to the
    /// bag; flag 1 is the automatic pickup after a page (sent only when CashRegionSelectC is set).</summary>
    public static CashRequest Pickup(int serial, int subId, int count, byte flag) => new(7, serial, subId, count, flag);
    /// <summary>Mode 6 (SendCashMode6 @0x140b06580, cashinventorybag.cpp:408): accepts the gift row (m_n1c, m_n18).</summary>
    public static CashRequest GiftAccept(int serial, int subId) => new(6, serial, subId);

    public void Write(ByteWriter w)
    {
        w.WriteByte(Mode);
        switch (Mode)
        {
            case 2:
            case 6:
                w.WriteInt(Arg0);
                w.WriteInt(Arg1);
                break;
            case 3:
                w.WriteInt(Arg0);
                w.WriteInt(Arg1);
                w.WriteUnicodeString(Recipient ?? "");
                w.WriteUnicodeString(Message ?? "");
                break;
            case 4:
                w.WriteInt(Arg0);
                w.WriteInt(Arg1);
                w.WriteInt(Arg2);
                break;
            case 5:
                w.WriteInt(Arg0);
                break;
            case 7:
                w.WriteInt(Arg0);
                w.WriteInt(Arg1);
                w.WriteInt(Arg2);
                w.WriteByte(Flag);
                break;
        }
    }
}
