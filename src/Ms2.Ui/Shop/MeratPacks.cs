using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Shop;

/// <summary>One choice of a premium product: the product itself (<see cref="Id"/> 0) or one of its sub products, a pack. Its points are 0
/// without a point price (CDBPremiumProduct::GetPoint).</summary>
public readonly record struct MeratPack(int Id, int ItemId, int Quantity, int Days, int Bonus, long SalePrice, long Price, bool HasPoint, long Point,
    int Currency, int Grade);

/// <summary>A row of the bill's drop down (ASBillData::AddOptionRow @0x1409ad420, asbilldata.cpp:596).</summary>
public sealed record MarketBillOption(int Id, string Label, string SaleText, long SalePrice, long Price, string StarPointText, long Point);

/// <summary>
/// The packs of a premium product (CMeratMarketPremiumProduct::m_mapSub, type 1): the product itself, then its sub products by days or
/// by pieces. A pack has its own price, count and bonus; the bill, the basket and the buy packet name it by its id.
/// </summary>
public static class MeratPacks
{
    public static bool Has(MeratPremiumProduct m) => m is { Type: 1, Subs.Count: > 0 };

    /// <summary>The choices of a market product, itself first. A sub product's price goes by the coupon flags of its parent.</summary>
    public static List<MeratPack> Of(MeratPremiumProduct m, GameTables tables, Func<MeratPremiumProduct, long> salePrice)
    {
        MeratPack Pack(MeratPremiumProduct p, int id) =>
            new(id, p.ItemId, p.Quantity, p.DurationDays, p.BonusQuantity, salePrice(p), p.Price, p.HasPoint, p.HasPoint ? p.Point : 0, p.Currency, p.Grade);
        return Sorted(Pack(m, 0), Has(m) ? m.Subs.Select(s => Pack(s, s.Id)) : [], tables);
    }

    /// <summary>The same of a star shop product.</summary>
    public static List<MeratPack> Of(PremiumProduct m, GameTables tables, ShopSaleEvents events)
    {
        MeratPack Pack(PremiumProduct p, int id) =>
            new(id, p.ItemId, p.ItemCount, p.ItemDays, p.ItemBonus, events.SalePrice(p, id == 0 ? null : m), p.Price, p.PointPrice, p.PointPrice ? p.Point : 0, p.Currency, p.Grade);
        return Sorted(Pack(m, 0), m.Type == 1 ? m.Sub.Select(s => Pack(s, s.Id)) : [], tables);
    }

    static List<MeratPack> Sorted(MeratPack self, IEnumerable<MeratPack> subs, GameTables tables)
    {
        bool byDay = ByDay(self, tables);
        var packs = new List<MeratPack> { self };
        packs.AddRange(subs.OrderBy(s => byDay ? s.Days : s.Quantity).ThenBy(s => s.Id));
        return packs;
    }

    /// <summary>The choice of id <paramref name="option"/>, null when the product has none of it.</summary>
    public static MeratPack? Find(List<MeratPack> packs, int option)
    {
        foreach (var p in packs) if (p.Id == option) return p;
        return null;
    }

    /// <summary>The choice still is what the bill showed: the same price in the same currency, and the same item, grade, count and bonus.</summary>
    public static bool Stands(List<MeratPack> now, List<MeratPack> opened, int option, long price) =>
        Find(now, option) is { } n && n.SalePrice == price && Find(opened, option) is { } o
        && (n.Currency, n.ItemId, n.Grade, n.Quantity, n.Days, n.Bonus) == (o.Currency, o.ItemId, o.Grade, o.Quantity, o.Days, o.Bonus);

    /// <summary>CDBPremiumProduct::GetItemKind() == 2 (@0x14069fe40, meratmarketbasketinfo.cpp:765): sold by days, not by pieces.</summary>
    static bool ByDay(MeratPack self, GameTables tables) =>
        tables?.Items.Get(self.ItemId) is { } data && (data.SlotMax <= 1 || self.Days != 0);

    /// <summary>FUN_140ebd020 (@0x140ebd020, uimeratmarketcommon.cpp:457): the days or the pieces, with the bonus.</summary>
    static string CountText(MeratPack p, bool byDay, GameTables tables)
    {
        if (byDay && p.Days == 0) return tables.Common("s_common_day_limitless") ?? "";
        string key = (byDay ? "s_common_day" : "s_common_count") + (p.Bonus == 0 ? "" : "_bonus");
        return ClientFormat.Format(tables.Common(key) ?? "", byDay ? p.Days : p.Quantity, p.Bonus);
    }

    /// <summary>FUN_140ebd520 (@0x140ebd520, uimeratmarketcommon.cpp:497): the text of a choice; without packs the pieces of an item that
    /// stacks, else "".</summary>
    public static string OptionText(List<MeratPack> packs, int option, GameTables tables)
    {
        if (tables == null || Find(packs, option) is not { } pack) return "";
        if (packs.Count > 1) return CountText(pack, ByDay(packs[0], tables), tables);
        return tables.Items.Get(pack.ItemId) is { SlotMax: > 1 } ? CountText(pack, false, tables) : "";
    }

    /// <summary>
    /// ASMeratMarketBuyBillData::FUN_1409ac6f0 (@0x1409ac6f0, asbilldata.cpp:410): the price, count text, star points and drop down of a
    /// bill row that shows the choice <paramref name="option"/>. False when the product has no such pack: it has no price then.
    /// </summary>
    public static bool Fill(MarketBillRow row, List<MeratPack> packs, int option, UiModel model)
    {
        if (Find(packs, option) is not { } pack) return false;
        row.Option = option;
        row.Price = row.PrevPrice = pack.SalePrice;
        if (model == null) return true;
        var tables = model.Tables;
        if (tables.Items.Get(packs[0].ItemId) != null) row.SelectedOption = OptionText(packs, option, tables);
        row.StarPointText = MeratProductRules.StarPointText(model, packs[0].HasPoint, packs[0].Point);
        if (row.StarPointText.Length > 0)
        {
            row.PaybackType = 0xf;
            row.Payback = row.PrevPayback = pack.Point;
        }
        if (packs.Count > 1)
        {
            bool byDay = ByDay(packs[0], tables);
            foreach (var p in packs)
                row.Options.Add(new MarketBillOption(p.Id, CountText(p, byDay, tables), SaleText(p, tables), p.SalePrice, p.Price, MeratProductRules.StarPointText(model, p.HasPoint, p.Point), p.Point));
        }
        return true;
    }

    /// <summary>"N% OFF" of a choice sold under its list price, "" from less than one percent.</summary>
    static string SaleText(MeratPack p, GameTables tables)
    {
        if (p.Price <= 0 || p.Price <= p.SalePrice) return "";
        int percent = (int)((p.Price - p.SalePrice) * 100 / p.Price);
        return percent > 0 ? ClientFormat.Format(tables.Common("s_meratmarket_bill_sale_off") ?? "", percent) : "";
    }

    /// <summary>CMeratMarketBuy::vfunc_1 (meratmarketman.cpp:1908): the name in the notice of a bought premium row, with what was picked.</summary>
    public static string NoticeName(MarketBillRow row, GameTables tables) =>
        row.SelectedOption.Length > 0 && tables?.Common("s_meratmarket_buy_itemname") is { Length: > 0 } format
            ? ClientFormat.Format(format, row.Name, row.SelectedOption) : row.Name;
}
