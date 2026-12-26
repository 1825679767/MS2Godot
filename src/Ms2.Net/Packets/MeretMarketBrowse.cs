// Layouts from the restored client: CMeratMarketMan::OnMeretMarket dispatch (meratmarketman.cpp:338) and its readers, CMeratMarketProduct::Read
// (meratmarketbasketinfo.cpp:2083), CDBPremiumProduct::Read (:523), CMeratMarketPremiumProduct::Read (:1127), CUgcMarketProduct::Read (ugcdef.cpp:2058),
// CUgcMarketSeller::Read (ugcdef.cpp:2259), CUgcBookMark::Read (ugcdef.cpp:2296), CMeratMarketPacket::ErrorPacket::Read (meratmarketbasketinfo.cpp:2817),
// CMeratMarketSchCond::Write (meratmarketbasketinfo.cpp:1823). Sub-mode numbers are the same on GMS2 (checked against the recordings).
// Field names without a client name come from the Maple2 server's writer where it names the field, else from the client member offset.
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>Unk_MeratProductKey: i32 premium id, i64 ugc id.</summary>
public readonly record struct MeratKey(int PremiumId, long UgcId) {
    public static MeratKey Read(ByteReader r) => new(r.ReadInt(), r.ReadLong());
    public void Write(ByteWriter w) { w.WriteInt(PremiumId); w.WriteLong(UgcId); }
}

/// <summary>CDBPremiumProduct::Read (meratmarketbasketinfo.cpp:523) plus the CMeratMarketPremiumProduct tail (:1127: buy count, sub / limit
/// products, sold counts). Every field the client reads is kept, in read order.</summary>
public sealed class MeratPremiumProduct {
    public int Id;                      // m_nId
    public byte Flag1c;                 // m_n1c
    public string Name = "";            // m_strName
    public int Type;                    // m_nType (u8): 1 a set with sub products, 3 a limited set, 6 a home sale, 7 / 8 a random sale
    public int ParentId;                // m_n2c
    public int ChartOrder;              // m_nChartOrder
    public int CouponFlags;             // m_nCouponFlags
    public bool Visible;                // m_bVisible
    public byte SaleTag, Currency;      // m_nSaleTag, m_nCurrency
    public long Price, SalePrice;       // m_nPrice, m_nSalePrice
    public byte Giftable;               // m_n58
    public long StartDate, EndDate;     // m_startDate, m_endDate
    public int Flags80, Flags84;        // m_n80, m_n84
    public byte BuyLimit;               // m_nBuyLimit: the buy limit's scope
    public int BuyLimitMax;             // m_nBuyLimitMax
    public byte BuyLimitReset;          // m_n90
    public short MinLevel, MaxLevel;    // m_n94, m_n96
    public int JobFlags;                // m_n98
    public int ItemId;                  // m_nItemId
    public byte Grade;                  // m_nGrade
    public int Quantity, DurationDays, BonusQuantity;   // m_nb0, m_nb4, m_nb8
    public int CategoryId;              // m_nCategoryId
    public int LimitCount;              // m_nLimitCount
    public byte ValueC4;                // m_nc4
    public int BannerTag;               // m_n9c
    public string Category = "", Icon = "";             // m_strCategory, m_strIcon
    public bool FlagF0;                 // m_bf0
    public byte ValueF4;                // m_nf4
    public int Value104;                // m_n104
    public bool Flag108;                // m_b108
    public int AchievementId, AchievementRank, Value100;   // m_nf8, m_nfc, m_n100
    public byte PcCafe;                 // m_n10c
    public bool HasPoint; public int Point;             // m_bPoint, m_nPoint
    public bool HasEvent; public string EventCategory = ""; public long EventStart, EventEnd;   // the event block
    public byte Value158;               // m_n158
    /// <summary>m_str160, KMS only: GMS2 has no string here (every recorded product: 6 bytes where KMS has 8 before the sub count).</summary>
    public string Text160 = "";
    public bool Flag168;                // m_b168
    // type 6 (home sale)
    public byte RandomArg1, RandomArg2; // m_n16c, m_n170
    public int Value174;                // m_n174
    public long Time178, RandomSaleEnd, Time198;        // m_time178, m_time188 (UIMeratMarketDialog::SendRandomSaleRequest counts down to it), m_time198
    public int Value1a8;                // m_n1a8
    // type 7 / 8 (random sale)
    public int RandomSale, RandomRate, RandomCount;     // m_n1ac, m_n1b0, m_n1b4
    public long RandomSaleDay;          // m_randomSaleDay
    // CMeratMarketPremiumProduct
    public int BuyCount, SoldCount, HomeSoldCount;      // m_nBuyCount, m_nSoldCount (type 3), m_nHomeSoldCount (type 6)
    public readonly List<MeratPremiumProduct> Subs = new();             // m_mapSub (type 1)
    /// <summary>The product this one is a sub product of: GetSalePrice takes the parent's coupon flags.</summary>
    public MeratPremiumProduct Parent;
    public readonly List<MeratPremiumProduct> LimitProducts = new();    // m_mapLimit (type 3)

    /// <summary>CMeratMarketPremiumProduct::GetRemainCount (meratmarketbasketinfo.cpp:1020): what is left of the limit for a type 3 or 6
    /// product with a limit, else 0.</summary>
    public int RemainCount => LimitCount <= 0 ? 0 : Type switch {
        3 => Math.Max(0, LimitCount - SoldCount),
        6 => Math.Max(0, LimitCount - HomeSoldCount),
        _ => 0,
    };

    public static MeratPremiumProduct ReadBase(ByteReader r, bool gms2) {
        var p = new MeratPremiumProduct { Id = r.ReadInt(), Flag1c = r.ReadByte(), Name = r.ReadUnicodeString(), Type = r.ReadByte() };
        p.ParentId = r.ReadInt(); p.ChartOrder = r.ReadInt(); p.CouponFlags = r.ReadInt(); p.Visible = r.ReadByte() != 0;
        p.SaleTag = r.ReadByte(); p.Currency = r.ReadByte();
        p.Price = r.ReadLong(); p.SalePrice = r.ReadLong(); p.Giftable = r.ReadByte();
        p.StartDate = r.ReadLong(); p.EndDate = r.ReadLong();
        p.Flags80 = r.ReadInt(); p.Flags84 = r.ReadInt();
        p.BuyLimit = r.ReadByte(); p.BuyLimitMax = r.ReadInt(); p.BuyLimitReset = r.ReadByte();
        p.MinLevel = r.ReadShort(); p.MaxLevel = r.ReadShort(); p.JobFlags = r.ReadInt();
        p.ItemId = ItemReader.Name(r.ReadInt()); p.Grade = r.ReadByte();
        p.Quantity = r.ReadInt(); p.DurationDays = r.ReadInt(); p.BonusQuantity = r.ReadInt();
        p.CategoryId = r.ReadInt(); p.LimitCount = r.ReadInt();
        p.ValueC4 = r.ReadByte(); p.BannerTag = r.ReadInt();
        p.Category = r.ReadString(); p.Icon = r.ReadString();
        p.FlagF0 = r.ReadBool(); p.ValueF4 = r.ReadByte(); p.Value104 = r.ReadInt(); p.Flag108 = r.ReadBool();
        p.AchievementId = r.ReadInt(); p.AchievementRank = r.ReadInt(); p.Value100 = r.ReadInt(); p.PcCafe = r.ReadByte();
        p.HasPoint = r.ReadBool(); p.Point = r.ReadInt();
        if (p.HasEvent = r.ReadBool()) { p.EventCategory = r.ReadString(); p.EventStart = r.ReadLong(); p.EventEnd = r.ReadLong(); }
        p.Value158 = r.ReadByte();
        if (!gms2) p.Text160 = r.ReadUnicodeString();
        p.Flag168 = r.ReadBool();
        // the GMS2 CDBPremiumProduct read ends at the bool (u8 0x1403e905d, bool 0x1403e906f, ret 0x1403e9081): no type 6/7/8 fields
        if (gms2) return p;
        if (p.Type == 6) {
            p.RandomArg1 = r.ReadByte(); p.RandomArg2 = r.ReadByte(); p.Value174 = r.ReadInt();
            p.Time178 = r.ReadLong(); p.RandomSaleEnd = r.ReadLong(); p.Time198 = r.ReadLong(); p.Value1a8 = r.ReadInt();
        }
        if (p.Type == 7 || p.Type == 8) { p.RandomSale = r.ReadInt(); p.RandomRate = r.ReadInt(); p.RandomCount = r.ReadInt(); p.RandomSaleDay = r.ReadLong(); }
        return p;
    }

    public static MeratPremiumProduct Read(ByteReader r, bool gms2) {
        var p = ReadBase(r, gms2);
        p.BuyCount = r.ReadInt();
        if (p.Type == 1)                                                                    // ReadSubProducts (:1486)
        {
            ReadSubs(r, gms2, p.Subs);
            foreach (var s in p.Subs) s.Parent = p;
        }
        else if (p.Type == 3) { p.SoldCount = r.ReadInt(); ReadSubs(r, gms2, p.LimitProducts); }   // ReadLimitProducts, the same shape
        else if (p.Type == 6 && !gms2) p.HomeSoldCount = r.ReadInt();                     // GMS2 0x1403ea540-0x1403ea5bd has no type 6 count
        return p;
    }

    /// <summary>u8 count, then each: u8 exists, a CDBPremiumProduct when it is 1.</summary>
    static void ReadSubs(ByteReader r, bool gms2, List<MeratPremiumProduct> into) {
        int n = r.ReadByte();
        for (int i = 0; i < n; i++) if (r.ReadByte() == 1) into.Add(ReadBase(r, gms2));
    }
}

/// <summary>CUgcUserProxy::Read (ugcdef.cpp:229): i32 type, i64 account, i64 character, wstr object name, wstr name.</summary>
public sealed record MeratUgcUser(int Type, long AccountId, long CharacterId, string ObjectName, string Name) {
    public static MeratUgcUser Read(ByteReader r) => new(r.ReadInt(), r.ReadLong(), r.ReadLong(), r.ReadUnicodeString(), r.ReadUnicodeString());
}

/// <summary>CUgcItemMusicNote::Read (ugcdef.cpp:1727). The Maple2 server writes m_str28 as the author and m_str30 as the title, m_info.m_n00 as the
/// author type and m_info.m_n08 as the author id.</summary>
public sealed record MeratMusicNote(long ItemUid, int Length, int Instrument, string Text28, string Text30, string Mml, int AuthorType, long AuthorId, long Info10, string Info18) {
    public static MeratMusicNote Read(ByteReader r) => new(r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadString(),
        r.ReadInt(), r.ReadLong(), r.ReadLong(), r.ReadUnicodeString());
}

/// <summary>CBlueprintItemData::Read (ugcdef.cpp:1385): m_n18 .. m_n48 and m_strName; the names after the uid are the Maple2 server's.</summary>
public sealed record MeratBlueprint(long Uid, int Length, int Width, int Height, long CreationTime, int Type, long AccountId, long CharacterId, string Name) {
    public static MeratBlueprint Read(ByteReader r) => new(r.ReadLong(), r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadLong(), r.ReadInt(), r.ReadLong(), r.ReadLong(),
        r.ReadUnicodeString());
}

/// <summary>CUgcMarketProduct::Read (ugcdef.cpp:2058): a user-designed product (kind 1).</summary>
public sealed class MeratUgcProduct {
    public int Value18;                 // m_n18
    public long Uid;                    // m_n20
    public byte State;                  // m_n28: the listing state
    public int ItemId, CategoryId;      // m_n2c, m_n30 (the tab)
    public byte Gender;                 // m_n34
    public int Value38;                 // m_n38
    public long Price;                  // m_n50
    public int Value3c, Value40, SalesCount, Value48;   // m_n3c, m_n40, m_n44, m_n48
    public long CreationTime, Time60, SaleEnd;          // m_n58, m_n60, m_n68 (the listing end)
    public int SellKind;                // m_n70
    public long PromotionEnd, Time88, Time78;           // m_n80, m_n88, m_n78
    public MeratUgcUser User;           // m_user: the designer
    public string Title = "";           // m_str200 (the Maple2 server writes the tags and name here)
    public string Description = "";     // m_str208
    public string SellerName = "";      // m_str210
    public UgcLook Look;                // m_look
    public MeratMusicNote Music;        // m_music
    public MeratBlueprint Blueprint;    // m_blueprint
    public byte HomeCategory;           // m_n1f4

    /// <summary>The designer's name (m_user's name).</summary>
    public string Seller => User?.Name ?? "";

    public static MeratUgcProduct Read(ByteReader r) {
        var p = new MeratUgcProduct { Value18 = r.ReadInt(), Uid = r.ReadLong(), State = r.ReadByte(), ItemId = r.ReadInt(), CategoryId = r.ReadInt() };
        p.Gender = r.ReadByte(); p.Value38 = r.ReadInt(); p.Price = r.ReadLong();
        p.Value3c = r.ReadInt(); p.Value40 = r.ReadInt(); p.SalesCount = r.ReadInt(); p.Value48 = r.ReadInt();
        p.CreationTime = r.ReadLong(); p.Time60 = r.ReadLong(); p.SaleEnd = r.ReadLong(); p.SellKind = r.ReadInt();
        p.PromotionEnd = r.ReadLong(); p.Time88 = r.ReadLong(); p.Time78 = r.ReadLong();
        p.User = MeratUgcUser.Read(r);
        p.Title = r.ReadUnicodeString(); p.Description = r.ReadUnicodeString(); p.SellerName = r.ReadUnicodeString();
        p.Look = ItemReader.ReadUgcLook(r);
        p.Music = MeratMusicNote.Read(r);
        p.Blueprint = MeratBlueprint.Read(r);
        p.HomeCategory = r.ReadByte();
        return p;
    }
}

/// <summary>CMeratMarketProduct::Read: u8 kind (0 premium, else ugc), the key, then the product.</summary>
public sealed class MeratProduct {
    public int Kind;
    public MeratKey Key;
    public MeratPremiumProduct Premium;
    public MeratUgcProduct Ugc;

    public static MeratProduct Read(ByteReader r, bool gms2) {
        var p = new MeratProduct { Kind = r.ReadByte() };
        p.Key = MeratKey.Read(r);
        if (p.Kind == 0) p.Premium = MeratPremiumProduct.Read(r, gms2); else p.Ugc = MeratUgcProduct.Read(r);
        return p;
    }

    /// <summary>u8 exists, then the product when it is set (the list entries of every page).</summary>
    public static MeratProduct ReadOptional(ByteReader r, bool gms2) => r.ReadByte() != 0 ? Read(r, gms2) : null;
}

/// <summary>CUgcMarketSeller::Read (ugcdef.cpp:2259): one sale of the player's designs (OnSellerList, mode 0x0c).</summary>
public sealed record MeratSeller(long Id, long Value20, string Name, int Value30, MeratUgcUser User, int Value78, long Value80, long Value88, long Value90) {
    public static MeratSeller Read(ByteReader r) =>
        new(r.ReadLong(), r.ReadLong(), r.ReadUnicodeString(), r.ReadInt(), MeratUgcUser.Read(r), r.ReadInt(), r.ReadLong(), r.ReadLong(), r.ReadLong());
}

/// <summary>CUgcBookMark::Read (ugcdef.cpp:2296): i64 m_n18, i64 m_n20 (the id the bookmark modes name), wstr name, wstr url.</summary>
public sealed record MeratBookMark(long Value18, long Id, string Name, string Url) {
    public static MeratBookMark Read(ByteReader r) => new(r.ReadLong(), r.ReadLong(), r.ReadUnicodeString(), r.ReadUnicodeString());
}

/// <summary>CMeratMarketPacket::ErrorPacket::Read (meratmarketbasketinfo.cpp:2817, mode 0x00): u8 the request mode that failed, i32 the
/// error, the product key, i64 a value, u8 m_n30 (OnErrorReply opens the blueprint dialog's message when it is set).</summary>
public sealed record MeratMarketError(byte Kind, int Code, MeratKey Key, long Value, byte BlueprintDialog) {
    /// <summary>The number as the server sent it when it is not <see cref="Code"/>'s.</summary>
    public int? WireCode { get; init; }

    /// <summary>The number a text shows: the server's own.</summary>
    public int ShownCode => WireCode ?? Code;

    public static MeratMarketError Read(ByteReader r, ProtocolProfile profile) {
        byte kind = r.ReadByte();
        int wire = r.ReadInt(), code = CodeFromWire(wire, profile);
        return new(kind, code, MeratKey.Read(r), r.ReadLong(), r.ReadByte()) { WireCode = wire != code ? wire : null };
    }

    /// <summary>The KMS2 number of a market error, of this answer and of a refused purchase. The GMS2 client (@0x14072ae70, @0x1407272e0)
    /// has no 0x8c (forbidden word in the tags), 0xa1 (changeable product sold out), 0xa2 and 0xa3 (random payback, random coupon), so its
    /// 0x8c to 0x9f are one lower and everything from its 0xa0 on is four lower.</summary>
    public static int CodeFromWire(int code, ProtocolProfile profile) =>
        profile?.IsGms2 != true || code < 0x8c ? code : code < 0xa0 ? code + 1 : code + 4;
}

/// <summary>OnRandomCouponPick (meratmarketman.cpp:2581, mode 0x72): i32 product id, i32 sale (m_n1ac), i32 rate (m_n1b0), u8 count
/// (m_n1b4), i64 the sale day.</summary>
public sealed record MeratRandomPick(int ProductId, int Sale, int Rate, byte Count, long SaleDay) {
    public static MeratRandomPick Read(ByteReader r) => new(r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadByte(), r.ReadLong());
}

/// <summary>CMeratMarketSchCond::Write (meratmarketbasketinfo.cpp:1823), the search condition of Outbound modes 0x1b, 0x1c, 0x68, 0x69.</summary>
public sealed record MeratSearchCond(int A, byte Kind, int Mask, byte B, string Text, int Page, int PageCopy, byte C, byte D, byte E) {
    public static MeratSearchCond Read(ByteReader r) =>
        new(r.ReadInt(), r.ReadByte(), r.ReadInt(), r.ReadByte(), r.ReadUnicodeString(), r.ReadInt(), r.ReadInt(), r.ReadByte(), r.ReadByte(), r.ReadByte());

    public void Write(ByteWriter w) {
        w.WriteInt(A); w.WriteByte(Kind); w.WriteInt(Mask); w.WriteByte(B); w.WriteUnicodeString(Text);
        w.WriteInt(Page); w.WriteInt(PageCopy); w.WriteByte(C); w.WriteByte(D); w.WriteByte(E);
    }

    /// <summary>SendMeretMarketMode27's page fix-up (meratmarketman.cpp:591): m_34 takes the page, then m_30 steps 4 back when m_44
    /// (<paramref name="shiftBack"/>, not written) is set.</summary>
    public static MeratSearchCond ForPage(MeratSearchCond c, int page, bool shiftBack) => c with { Page = shiftBack ? page - 4 : page, PageCopy = page };
}

/// <summary>The browse answers of Inbound MeretMarket (0x6C, GMS2 0x6E): one case per sub-mode CMeratMarketMan::OnMeretMarket
/// (meratmarketman.cpp:338-395) handles. The buy answers 0x1e / 0x1f are <see cref="MeretMarketPacket"/>'s; here they are read too.</summary>
public sealed class MeretMarketBrowse {
    public byte Mode;
    public List<MeratProduct> Products = new();
    /// <summary>Mode 0x65 page 0: the three product groups of the home page (no exists byte before each product).</summary>
    public List<MeratProduct>[] HomeGroups;
    public List<MeratSeller> Sellers;
    public List<MeratBookMark> BookMarks;
    public int Page, Value, Total, Count, PerPage;
    public long Time, Uid, Id, Amount;
    /// <summary>Modes 0x0b and 0x1a: the first i64, CMeratMarketMan::m_n1b0, the seller's sales total; IsSellerLimitReached
    /// (meratmarketman.cpp:1623) compares it with GetSellerLimit. Not a time.</summary>
    public long SalesTotal;
    /// <summary>Mode 0x1a: the second i64, m_n1a0, the sale end OnSaleNoticeTimes (meratmarketman.cpp:2454) writes into every held product's m_n88.</summary>
    public long SaleEnd;
    public int Result;
    public MeratKey Key;
    public byte State, SaleKind;
    public int[] Settings;
    public MeratMarketError Error;
    public MeratRandomPick RandomPick;
    public MeretMarketPacket Buy;
    /// <summary>Mode 0x22: the item the uid named was held and its body read into <see cref="Item"/> (a copy of the held item).</summary>
    public bool ItemFound; public EquipItem Item;
    /// <summary>False for a mode the client's dispatcher does not handle (0xc9 and any other): its body stays unread.</summary>
    public bool Known = true;

    /// <param name="findItem">Mode 0x22: the held item of a uid (g_143ab2a90.FindItemByUid), null when not held; without it no body is read.</param>
    public static MeretMarketBrowse Read(ByteReader r, ProtocolProfile profile, Func<long, EquipItem> findItem = null) {
        bool gms = profile.IsGms2;
        var m = new MeretMarketBrowse { Mode = r.ReadByte() };
        switch (m.Mode) {
            case 0x65: {                                    // OnMainPageProducts (:2043)
                m.Page = r.ReadByte(); m.Value = r.ReadByte();
                // GMS2 has no three product groups on the home page: page 0 is the category page's u8, u8 count and entries (every
                // GMS2 answer seen: u8 1, u8 14, 2 empty slots, 4 products, 8 empty slots).
                if (m.Page == 0 && !gms) {                  // ReadHomePage (:2064): three ReadHomeProductGroup (:2088), then the list
                    m.HomeGroups = new List<MeratProduct>[3];
                    for (int g = 0; g < 3; g++) {
                        int n = r.ReadByte(); m.HomeGroups[g] = new List<MeratProduct>(n);
                        for (int i = 0; i < n; i++) m.HomeGroups[g].Add(MeratProduct.Read(r, gms));
                    }
                }
                if (m.Page <= 2) {                          // ReadCategoryPage (:2104): u8 not kept, u8 count, entries
                    r.ReadByte();
                    ReadEntries(r, gms, m, r.ReadByte());
                }
                break;
            }
            case 0x67: ReadEntries(r, gms, m, r.ReadByte()); break;                     // OnAdProducts (:2129)
            case 0x66: ReadEntries(r, gms, m, r.ReadInt()); break;                      // OnUgcProductsPacket (:2182)
            case 0x0b: m.SalesTotal = r.ReadLong(); ReadEntries(r, gms, m, r.ReadInt()); break;   // OnMySaleProducts (:2211): m_n1b0
            case 0x0c: {                                    // OnSellerList (:2250)
                m.Count = r.ReadInt(); m.Sellers = new List<MeratSeller>();
                for (int i = 0; i < m.Count; i++) m.Sellers.Add(MeratSeller.Read(r));
                break;
            }
            case 0x0d: case 0x12: case 0x13:                // OnProductRegistered (:2270), OnProductUpdated (:2306), FUN_140d5d3e0 (:2320)
                m.Products.Add(MeratProduct.Read(r, gms)); break;
            case 0x0e: m.Key = MeratKey.Read(r); m.Uid = r.ReadLong(); break;          // OnProductRemoved (:2288)
            case 0x14: m.Id = r.ReadLong(); m.Result = r.ReadInt(); m.Amount = r.ReadLong(); break;   // OnSellerSettled (:2334): 0x3fa = settled
            case 0x15:                                      // OnProductSaleStateChanged (:2364)
                m.Key = MeratKey.Read(r); m.Uid = r.ReadLong(); m.State = r.ReadByte(); m.SaleKind = r.ReadByte(); m.Time = r.ReadLong(); break;
            case 0x16: {                                    // OnBookMarkList (:2392)
                m.Count = r.ReadByte(); m.BookMarks = new List<MeratBookMark>();
                for (int i = 0; i < m.Count; i++) m.BookMarks.Add(MeratBookMark.Read(r));
                break;
            }
            case 0x17: case 0x19: {                         // OnBookMarkAdded (:2412) / OnBookMarkUpdated (:2440), then ReadBookMarkProducts (:1064)
                // The client returns before the products when it already holds the bookmark (0x17) or does not hold it (0x19);
                // that test is the later manager's: the packet is read whole here.
                m.BookMarks = new List<MeratBookMark> { MeratBookMark.Read(r) };
                m.Count = r.ReadInt();
                for (int i = 0; i < m.Count; i++) m.Products.Add(MeratProduct.Read(r, gms));
                break;
            }
            case 0x18: m.Id = r.ReadLong(); break;          // OnBookMarkRemoved (:2427)
            case 0x1a: m.SalesTotal = r.ReadLong(); m.SaleEnd = r.ReadLong(); break;   // OnSaleNoticeTimes (:2454): m_n1b0, m_n1a0
            case 0x6b: m.Settings = new[] { r.ReadInt(), r.ReadInt(), r.ReadInt(), r.ReadInt() }; break;   // OnSettleSettings (:2476)
            case 0x1b: case 0x20: case 0x21:                // OnSearchResultPage (:2498); FUN_140d5f5b0 (:2735) and FUN_140d5f5e0 (:2742) call it
                m.Count = r.ReadInt(); m.Total = r.ReadInt(); m.Page = r.ReadInt();
                ReadEntries(r, gms, m, m.Count);
                break;
            case 0x1c:                                      // OnBlueprintPage (:2534)
                m.Count = r.ReadInt(); m.Total = r.ReadInt(); m.PerPage = r.ReadByte(); m.Page = r.ReadInt();
                ReadEntries(r, gms, m, m.Count);
                break;
            case 0x6e: break;                               // OnHomeRefreshPacket (:2571): no body
            case 0x72: m.RandomPick = MeratRandomPick.Read(r); break;                    // OnRandomCouponPick (:2581)
            case 0x1e: case 0x1f:                           // OnBuySucceeded (:2617) / OnBuyFailed (:2669)
                m.Buy = MeretMarketPacket.ReadBody(m.Mode, r, profile); break;
            case 0x22: {                                    // OnItemUpdatePacket (:2681)
                m.Uid = r.ReadLong();
                var held = findItem?.Invoke(m.Uid);
                // CItem::ReadFromStream runs only for an item FindItemByUid finds; the client leaves the body unread otherwise.
                if (held == null) return m;
                m.ItemFound = true; m.Item = ItemReader.ReadBodyCopy(r, held, profile);
                break;
            }
            case 0x00: m.Error = MeratMarketError.Read(r, profile); break;                        // OnErrorReply (:2804)
            default: m.Known = false; return m;
        }
        r.ExpectEnd($"MeretMarket mode 0x{m.Mode:x2}");
        return m;
    }

    /// <summary><paramref name="n"/> list entries: u8 exists, then the product when it is set.</summary>
    static void ReadEntries(ByteReader r, bool gms, MeretMarketBrowse m, int n) {
        m.Count = n;
        for (int i = 0; i < n; i++) if (MeratProduct.ReadOptional(r, gms) is { } p) m.Products.Add(p);
    }
}

/// <summary>The client's UgcAddProduct write (product id, then id, enabled, name, description, price): the body of Outbound mode 0x0d
/// (SendMeretMarketMode13, meratmarketman.cpp:455) and of the resale mode 0x12 (Mode18, :495), which writes the same fields.</summary>
public sealed record MeratAddProduct(long Product, long Id, bool Enabled, string Name, string Description, long Price) {
    public const byte Mode = 0x0d;

    public static MeratAddProduct Read(ByteReader r) =>
        new(r.ReadLong(), r.ReadLong(), r.ReadByte() == 1, r.ReadUnicodeString(), r.ReadUnicodeString(), r.ReadLong());

    public void Write(ByteWriter w) {
        w.WriteLong(Product); w.WriteLong(Id); w.WriteByte((byte)(Enabled ? 1 : 0));
        w.WriteUnicodeString(Name); w.WriteUnicodeString(Description); w.WriteLong(Price);
    }
}
