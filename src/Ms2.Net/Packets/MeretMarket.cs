// Layouts from the restored client: CMeratMarketPacket::BuyPacket::Write / Read (meratmarketbasketinfo.cpp:2745, :2769),
// Unk_MeratProductKey (meratproductkey.h:22), CMeratMarketMan::SendMeretMarketMode30 (meratmarketman.cpp:1576, SendOp 0x39),
// CMeratMarketMan::OnBuySucceeded / OnBuyFailed (meratmarketman.cpp:2616, :2669; RecvOp 0x6C, sub-modes 0x1e / 0x1f).
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>
/// CMeratMarketPacket::BuyPacket: the request the client sends and the server echoes in the answer. u8 kind, i32 premium id
/// + i64 ugc id (the product key), i32 quantity, i32 option, i64 bookmark id, i32 index, i32 total, i32 shop id, u8 gift,
/// string receiver, string message, i64 price, bool star point, u8 pay type, i32 home sale a, b, remaining count, i32 random rate.
/// </summary>
public sealed class MeretMarketBuy {
    public int Kind;            // m_nKind: where the purchase starts (4 = the shop dialog)
    public int PremiumId;       // m_key.m_nPremiumId
    public long UgcId;          // m_key.m_nUgcId
    public int Quantity;        // m_n34 (the flag FUN_140d604c0 gets, 1)
    public int Option;          // m_n30: the selected option of the product
    public long BookmarkId;     // m_n38
    public int Index;           // m_n40: this row's place among the queued purchases
    public int Total;           // m_n44: how many are queued
    public int ShopId;          // m_n48
    public int Gift;            // m_n4c (u8)
    public string Receiver = "";    // m_str50
    public string Message = "";     // m_str58
    public long Price;          // m_n60
    public bool StarPoint;      // m_b68
    public int PayType;         // m_n6c (u8): 0x11 when unset
    public int HomeA, HomeB, HomeCount;   // m_n70, m_n74, m_n78 (type 6 products)
    public int RandomRate;      // m_n88 (type 7 / 8 products)

    /// <summary>BuyPacket::Write.</summary>
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);

    /// <summary>GMS2 stops after the pay type: the four home sale / random rate ints are not sent.</summary>
    public void Write(ByteWriter w, ProtocolProfile profile) {
        w.WriteByte((byte)Kind);
        w.WriteInt(PremiumId); w.WriteLong(UgcId);
        w.WriteInt(Quantity); w.WriteInt(Option); w.WriteLong(BookmarkId);
        w.WriteInt(Index); w.WriteInt(Total); w.WriteInt(ShopId);
        w.WriteByte((byte)Gift);
        w.WriteUnicodeString(Receiver); w.WriteUnicodeString(Message);
        w.WriteLong(Price); w.WriteBool(StarPoint); w.WriteByte((byte)PayType);
        if (profile.IsGms2) return;
        w.WriteInt(HomeA); w.WriteInt(HomeB); w.WriteInt(HomeCount); w.WriteInt(RandomRate);
    }

    /// <summary>BuyPacket::Read.</summary>
    public static MeretMarketBuy Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static MeretMarketBuy Read(ByteReader r, ProtocolProfile profile) {
        var b = new MeretMarketBuy { Kind = r.ReadByte() };
        b.PremiumId = r.ReadInt(); b.UgcId = r.ReadLong();
        b.Quantity = r.ReadInt(); b.Option = r.ReadInt(); b.BookmarkId = r.ReadLong();
        b.Index = r.ReadInt(); b.Total = r.ReadInt(); b.ShopId = r.ReadInt();
        b.Gift = r.ReadByte();
        b.Receiver = r.ReadUnicodeString(); b.Message = r.ReadUnicodeString();
        b.Price = r.ReadLong(); b.StarPoint = r.ReadBool(); b.PayType = r.ReadByte();
        if (profile.IsGms2) return b;
        b.HomeA = r.ReadInt(); b.HomeB = r.ReadInt(); b.HomeCount = r.ReadInt(); b.RandomRate = r.ReadInt();
        return b;
    }
}

/// <summary>Outbound 0x39 mode 0x1e (SendMeretMarketMode30): u8 0x1e, then the <see cref="MeretMarketBuy"/>.</summary>
public sealed record MeretMarketBuyRequest(MeretMarketBuy Buy) : IProfileOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(0x1e); Buy.Write(w, profile); }
}

/// <summary>Outbound 0x39 (0x3A on GMS2) mode 0x65 (CMeratMarketMan::SendMeretMarketMode101 @0x140d54300, meratmarketman.cpp:399): u8 0x65, u8 tab, u8 sort. The client sends nothing for tab 5 or a sort that is no shop tab.</summary>
public sealed record MeretMarketTabRequest(byte Tab, byte Sort) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(0x65); w.WriteByte(Tab); w.WriteByte(Sort); }
}

/// <summary>The Meret Market requests that are only their mode byte (meratmarketman.cpp): 0x0B (SendMeretMarketMode11, :438), 0x0C (Mode12, :446),
/// 0x16 (Mode22, :555), 0x66 (Mode102, :411), 0x67 (Mode103, the ad list, :420; the client also drops its cached ad list), 0x6B (Mode107, :430),
/// and 0xC9 (the user command's request, usercommandcli.cpp:952; the client has no handler for an answer of that mode).</summary>
public sealed record MeretMarketModeRequest(byte Mode) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) => w.WriteByte(Mode);
}

/// <summary>Outbound mode 0x0d (SendMeretMarketMode13, meratmarketman.cpp:455): register a design for sale, u8 0x0d then the <see cref="MeratAddProduct"/>.</summary>
public sealed record MeretMarketAddProductRequest(MeratAddProduct Product) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(MeratAddProduct.Mode); Product.Write(w); }
}

/// <summary>Outbound modes 0x0e (SendMeretMarketMode14, meratmarketman.cpp:467) and 0x0f (Mode15, :481): u8 mode, the product key, i64 the
/// listing uid (m_ugc.m_n20).</summary>
public sealed record MeretMarketProductRequest(byte Mode, MeratKey Key, long Uid) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(Mode); Key.Write(w); w.WriteLong(Uid); }
}

/// <summary>Outbound mode 0x12 (SendMeretMarketMode18, meratmarketman.cpp:495): list a sold-out design again; the UgcResaleProduct write has
/// the <see cref="MeratAddProduct"/> fields, its product being the listing's uid.</summary>
public sealed record MeretMarketResaleRequest(MeratAddProduct Product) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(0x12); Product.Write(w); }
}

/// <summary>Outbound modes that carry one i64 (meratmarketman.cpp): 0x13 a listing uid (SendMeretMarketMode19, :513), 0x14 a sale to settle
/// (Mode20, :528), 0x17 / 0x18 / 0x19 a bookmark's designer id (Mode23 add :563, Mode24 remove :572, Mode25 update :581).</summary>
public sealed record MeretMarketIdRequest(byte Mode, long Id) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteLong(Id); }
}

/// <summary>Outbound search modes with the <see cref="MeratSearchCond"/>: 0x1b (SendMeretMarketMode27, meratmarketman.cpp:591), and from
/// SendSearchCondition (:607) the blueprint search, 0x1c with no text or 0x69 with text followed by a bool true. The caller applies
/// <see cref="MeratSearchCond.ForPage"/> first, as Mode27 does.</summary>
public sealed record MeretMarketSearchRequest(MeratSearchCond Cond, byte Mode = 0x1b) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public static MeretMarketSearchRequest Blueprint(MeratSearchCond cond) => new(cond, string.IsNullOrEmpty(cond.Text) ? (byte)0x1c : (byte)0x69);
    public void Write(ByteWriter w) { w.WriteByte(Mode); Cond.Write(w); if (Mode == 0x69) w.WriteBool(true); }
}

/// <summary>Outbound mode 0x68 (SendMeretMarketMode104, meratmarketman.cpp:644): the search condition (after the same page fix-up as Mode27,
/// <see cref="MeratSearchCond.ForPage"/>), then u8 the sort.</summary>
public sealed record MeretMarketSortedSearchRequest(MeratSearchCond Cond, byte Sort) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(0x68); Cond.Write(w); w.WriteByte(Sort); }
}

/// <summary>Outbound mode 0x1d (SendMeretMarketMode29, meratmarketman.cpp:631): u8 the product kind flag (the decomp names it bLike; its
/// callers pass whether the id is a premium one), i64 the id, bool whether the asking dialog is the blueprint market (UI type 0x4f7f).</summary>
public sealed record MeretMarketFindRequest(bool Premium, long Id, bool FromBlueprintMarket) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(0x1d); w.WriteByte((byte)(Premium ? 1 : 0)); w.WriteLong(Id); w.WriteBool(FromBlueprintMarket); }
}

/// <summary>Outbound mode 0x20 (SendMeretMarketMode32, meratmarketman.cpp:661): i32 count, i32 premium ids. The client sends nothing for more than 20.</summary>
public sealed record MeretMarketPremiumIdsRequest(int[] Ids) : IProfileOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public bool SentOn(ProtocolProfile profile) => Ids.Length <= 0x14;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(0x20); w.WriteInt(Ids.Length); foreach (var id in Ids) w.WriteInt(id); }
}

/// <summary>Outbound mode 0x21 (SendMeretMarketMode33, meratmarketman.cpp:675): i32 count, i64 ugc ids. The client sends nothing for more than 20.</summary>
public sealed record MeretMarketUgcIdsRequest(long[] Ids) : IProfileOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public bool SentOn(ProtocolProfile profile) => Ids.Length <= 0x14;
    public void Write(ByteWriter w) => Write(w, ProtocolProfile.Kms2525);
    public void Write(ByteWriter w, ProtocolProfile profile) { w.WriteByte(0x21); w.WriteInt(Ids.Length); foreach (var id in Ids) w.WriteLong(id); }
}

/// <summary>Outbound modes 0x6f (UIMeratMarketDialog::SendRandomSaleRequest for a type 6 product, uimeratmarketdialog.cpp:2801) and 0x70
/// (uimeratmarketcommon.cpp:561, the same layout): i32 m_n2c, u8 m_n16c, u8 m_n170, i32 the remaining count (GetRemainCount), i64 the seconds
/// left to m_time188 (never below 0), i64 the sale price. Every value comes from the server's product row: build it with <see cref="From"/>.</summary>
public sealed record MeretMarketRandomSaleRequest(byte Mode, int ParentId, byte Arg1, byte Arg2, int RemainCount, long RemainSeconds, long SalePrice) : IProfileOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    /// <summary>The global client has no sale of random items: nothing is sent there.</summary>
    public bool SentOn(ProtocolProfile profile) => !profile.IsGms2;
    public void Write(ByteWriter w, ProtocolProfile profile) => Write(w);
    /// <param name="now">The server time (the client's serverNow), in the unit of the row's times.</param>
    public static MeretMarketRandomSaleRequest From(byte mode, MeratPremiumProduct p, long now) =>
        new(mode, p.ParentId, p.RandomArg1, p.RandomArg2, p.RemainCount, Math.Max(0, p.RandomSaleEnd - now), p.SalePrice);
    public void Write(ByteWriter w) {
        w.WriteByte(Mode); w.WriteInt(ParentId); w.WriteByte(Arg1); w.WriteByte(Arg2); w.WriteInt(RemainCount); w.WriteLong(RemainSeconds); w.WriteLong(SalePrice);
    }
}

/// <summary>Outbound mode 0x72 (uimeratmarketdialog.cpp:3891): pick a random coupon, i32 the product id, u8 its type.</summary>
public sealed record MeretMarketRandomCouponPickRequest(int ProductId, byte Type) : IProfileOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    /// <summary>The global client has no sale of random items: nothing is sent there.</summary>
    public bool SentOn(ProtocolProfile profile) => !profile.IsGms2;
    public void Write(ByteWriter w, ProtocolProfile profile) => Write(w);
    public void Write(ByteWriter w) { w.WriteByte(0x72); w.WriteInt(ProductId); w.WriteByte(Type); }
}

/// <summary>Outbound modes 0x73 (SendRandomSaleRequest for a type 7 / 8 product, uimeratmarketdialog.cpp:2801) and 0x74
/// (uimeratmarketcommon.cpp:584): i32 the product id, i32 m_n1b0, i32 the notice string id: 0x73 sends 0xd67 for type 7 and 0xd71 for type 8,
/// 0x74 sends 0xd68 for type 7 and 0xd72 otherwise.</summary>
public sealed record MeretMarketRandomCouponRequest(byte Mode, int ProductId, int Rate, int Notice) : IProfileOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    /// <summary>The global client has no sale of random items: nothing is sent there.</summary>
    public bool SentOn(ProtocolProfile profile) => !profile.IsGms2;
    public void Write(ByteWriter w, ProtocolProfile profile) => Write(w);
    /// <summary>0x73 is built only for a type 7 or 8 row (SendRandomSaleRequest sends 0x6f for type 6 and 0x76 for the rest), 0x74 only
    /// for a type 7 or 8 row too (the bill dialog's random coupon row, uimeratmarketcommon.cpp:569); any other mode or type throws.
    /// The client also refuses 0x74 when IsRandomSaleExpired (meratmarketbasketinfo.cpp:830); that check is the caller's.</summary>
    public static MeretMarketRandomCouponRequest From(byte mode, MeratPremiumProduct p) {
        if (mode != 0x73 && mode != 0x74) throw new ArgumentOutOfRangeException(nameof(mode), $"mode 0x{mode:x2} is not a random coupon request");
        if (p.Type != 7 && p.Type != 8) throw new ArgumentException($"a type {p.Type} product sends no random coupon request", nameof(p));
        return new(mode, p.Id, p.RandomRate, mode == 0x73 ? (p.Type == 7 ? 0xd67 : 0xd71) : (p.Type == 7 ? 0xd68 : 0xd72));
    }
    public void Write(ByteWriter w) { w.WriteByte(Mode); w.WriteInt(ProductId); w.WriteInt(Rate); w.WriteInt(Notice); }
}

/// <summary>Outbound mode 0x76 (SendRandomSaleRequest for a product of another type, uimeratmarketdialog.cpp:2801): i32 the product id, i32 m_n2c.</summary>
public sealed record MeretMarketSaleProductRequest(int ProductId, int ParentId) : IOutPacket {
    public Outbound Op => Outbound.MeretMarket;
    public void Write(ByteWriter w) { w.WriteByte(0x76); w.WriteInt(ProductId); w.WriteInt(ParentId); }
}

/// <summary>
/// Inbound 0x6C, the two buy answers: u8 mode, the echoed <see cref="MeretMarketBuy"/>, then mode 0x1e (bought): i32 buy count,
/// i32 sold count, i32 ugc 3c, i32 ugc 40; mode 0x1f (failed): i32 error. Other modes are not read here.
/// </summary>
public sealed class MeretMarketPacket {
    public byte Mode;
    public MeretMarketBuy Buy;
    public int BuyCount, SoldCount, Ugc3c, Ugc40;   // mode 0x1e
    public int Error;                                // mode 0x1f
    public int WireError;                            // mode 0x1f: the number as sent, which a text shows

    public bool Succeeded => Mode == 0x1e;

    /// <summary>Null for a mode other than 0x1e / 0x1f.</summary>
    public static MeretMarketPacket Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    public static MeretMarketPacket Read(ByteReader r, ProtocolProfile profile) {
        byte mode = r.ReadByte();
        return mode == 0x1e || mode == 0x1f ? ReadBody(mode, r, profile) : null;
    }

    /// <summary>The body after the mode byte of a 0x1e / 0x1f answer.</summary>
    internal static MeretMarketPacket ReadBody(byte mode, ByteReader r, ProtocolProfile profile) {
        var p = new MeretMarketPacket { Mode = mode, Buy = MeretMarketBuy.Read(r, profile) };
        if (mode == 0x1e) { p.BuyCount = r.ReadInt(); p.SoldCount = r.ReadInt(); p.Ugc3c = r.ReadInt(); p.Ugc40 = r.ReadInt(); }
        else { p.WireError = r.ReadInt(); p.Error = MeratMarketError.CodeFromWire(p.WireError, profile); }
        return p;
    }

    static byte[] Bytes(ByteWriter w) => w.Buffer.AsSpan(0, w.Length).ToArray();

    public static byte[] WriteSucceeded(MeretMarketBuy buy, int buyCount, int soldCount, int ugc3c, int ugc40) {
        var w = new ByteWriter(); w.WriteByte(0x1e); buy.Write(w);
        w.WriteInt(buyCount); w.WriteInt(soldCount); w.WriteInt(ugc3c); w.WriteInt(ugc40);
        return Bytes(w);
    }

    public static byte[] WriteFailed(MeretMarketBuy buy, int error) {
        var w = new ByteWriter(); w.WriteByte(0x1f); buy.Write(w); w.WriteInt(error);
        return Bytes(w);
    }
}
