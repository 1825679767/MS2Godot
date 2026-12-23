using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>One VIP goods row from table/vipgoodstable.xml (CVIPGoods, commonfiles/vipgoods.cpp:61).</summary>
public sealed record VipGoods(
    int Id,
    long SalesStartFields,
    long SalesEndFields,
    uint DisplayOrder,
    long VipPeriodSeconds,
    long Price,
    long SalePrice,
    int SaleTag,
    int PriceType,
    int BuyLimit,
    int BuyLimitResetType,
    IReadOnlyList<int> BonusItemIds,
    IReadOnlyList<int> BonusItemRanks,
    IReadOnlyList<int> BonusItemCounts,
    IReadOnlyList<long> BonusItemPeriods)
{
    /// <summary>m_salesStartDate / m_salesEndDate as times (CMsTime::Get, mstime.h:73): 0 when unset, else the table's local date
    /// (the fields) plus the server's zone offset.</summary>
    public long SalesStartDate => SalesStartFields == 0 ? 0 : SalesStartFields + Ms2.Net.MsTime.CalcZoneOffset;
    public long SalesEndDate => SalesEndFields == 0 ? 0 : SalesEndFields + Ms2.Net.MsTime.CalcZoneOffset;

    /// <summary>CVIPGoods::HasSalesPeriod (@0x1408f5510, vipgoods.cpp:106).</summary>
    public bool HasSalesPeriod => SalesStartDate != 0 && SalesEndDate != 0;

    /// <summary>CVIPGoods::HasBuyLimit (@0x1408f5590, vipgoods.cpp:112).</summary>
    public bool HasBuyLimit => BuyLimit != 0;

    /// <summary>UIVIPGoodsShopDialog::GetPayType (@0x140fbbe00, uivipgoodsshopdialog.cpp:440): 0 -> 3 (meret), 1 -> 9 (red meret).</summary>
    public int PayType => PriceType == 1 ? 9 : 3;
}

/// <summary>One daily VIP benefit item row from table/vipbenefititemtable.xml (CVIPBenefitItem, vipgoods.cpp:118).</summary>
public sealed record VipBenefitItem(int Id, int ItemId, int ItemCount, int ItemRank, long ItemPeriod);

/// <summary>One VIP benefit effect row from table/vipbenefiteffecttable.xml (CVIPBenefitEffect, vipgoods.cpp:128).</summary>
public sealed record VipBenefitEffect(int EffectId, short EffectLevel);

/// <summary>
/// CVIPTable (commonfiles/vipgoods.cpp, @0x1408f5930): reads table/vipgoodstable.xml, table/vipbenefititemtable.xml,
/// table/vipbenefiteffecttable.xml (locale/feature selected via FeatureElements.Collect) and stringvipgoodsname.xml (table 0x2e).
/// </summary>
public sealed class VipTable
{
    public static readonly VipTable Empty = new(
        Array.Empty<VipGoods>(),
        Array.Empty<VipBenefitItem>(),
        Array.Empty<VipBenefitEffect>(),
        new Dictionary<int, string>());

    readonly Dictionary<int, VipGoods> goodsById;
    readonly Dictionary<int, VipBenefitItem> benefitById;
    readonly Dictionary<int, string> goodsNames;

    public IReadOnlyList<VipGoods> Goods { get; }
    public IReadOnlyList<VipBenefitItem> BenefitItems { get; }
    public IReadOnlyList<VipBenefitEffect> BenefitEffects { get; }

    public VipTable(
        IReadOnlyList<VipGoods> goods,
        IReadOnlyList<VipBenefitItem> benefitItems,
        IReadOnlyList<VipBenefitEffect> benefitEffects,
        Dictionary<int, string> goodsNames)
    {
        Goods = goods;
        BenefitItems = benefitItems;
        BenefitEffects = benefitEffects;
        this.goodsNames = goodsNames;
        goodsById = new Dictionary<int, VipGoods>(goods.Count);
        foreach (var g in goods) goodsById[g.Id] = g;
        benefitById = new Dictionary<int, VipBenefitItem>(benefitItems.Count);
        foreach (var b in benefitItems) benefitById[b.Id] = b;
    }

    /// <summary>The table with the connected server's hours, prices and buy limits; itself without any.</summary>
    internal VipTable With(BalanceSet set)
    {
        if (set.Section(BalanceSection.VipGoods).Count == 0) return this;
        var goods = Goods.Select(g => set.Row(BalanceSection.VipGoods, g.Id, 5) is not { } n ? g : g with
        {
            VipPeriodSeconds = n[0] * 3600, Price = n[1], SalePrice = n[2], PriceType = n[3] != 0 ? 1 : g.PriceType == 1 ? 0 : g.PriceType,
            BuyLimit = n[4] < 0 ? g.BuyLimit : (int)n[4],                // below 0: the server does not know it
        }).ToList();
        set.Compare(nameof(BalanceSection.VipGoods), Goods.Zip(goods, (a, b) => (set.Row(BalanceSection.VipGoods, a.Id, 5) != null, a, b)));
        return new(goods, BenefitItems, BenefitEffects, goodsNames);
    }

    public VipGoods GetGoods(int id) => goodsById.TryGetValue(id, out var g) ? g : null;
    public VipBenefitItem GetBenefitItem(int id) => benefitById.TryGetValue(id, out var b) ? b : null;
    public string GoodsName(int id) => goodsNames.TryGetValue(id, out var n) ? n : "";

    /// <summary>Loads CVIPTable from packs using the client's XML paths and locale/feature selection (vipgoods.cpp:149-311).</summary>
    public static VipTable Load(PackSet packs, IReadOnlyList<string> languages)
    {
        if (packs == null) return Empty;
        var goods = LoadGoods(packs);
        var benefits = LoadBenefitItems(packs);
        var effects = LoadBenefitEffects(packs);
        var names = LoadGoodsNames(packs, languages);
        return new VipTable(goods, benefits, effects, names);
    }

    static List<VipGoods> LoadGoods(PackSet packs)
    {
        var list = new List<VipGoods>();
        if (!packs.Exists("Xml", "table/vipgoodstable.xml")) return list;
        var root = GameStrings.Parse(packs.Read("Xml", "table/vipgoodstable.xml")).Element("ms2");
        if (root == null) return list;
        foreach (var node in FeatureElements.Collect(packs, root, "goods", "id"))
        {
            if (IntAttr(node, "disable") == 1) continue;
            int id = IntAttr(node, "id");
            long start = ParseDate((string)node.Attribute("salesStartDate"));
            long end = ParseDate((string)node.Attribute("salesEndDate"));
            uint order = (uint)Math.Max(0, IntAttr(node, "displayOrder"));
            long periodSec = LongAttr(node, "vipPeriod") * 3600L;
            long price = LongAttr(node, "price");
            long salePrice = LongAttr(node, "salePrice");
            int saleTag = IntAttr(node, "saleTag");
            int priceType = IntAttr(node, "priceType");
            int buyLimit = IntAttr(node, "buyLimit");
            int buyLimitReset = IntAttr(node, "buyLimitResetType");
            var bIds = SplitInts((string)node.Attribute("bonusItemID"));
            var bRanks = SplitInts((string)node.Attribute("bonusItemRank"));
            var bCounts = SplitInts((string)node.Attribute("bonusItemCount"));
            var bPeriods = SplitLongs((string)node.Attribute("bonusItemPeriod"));
            if (bIds.Count != bRanks.Count || bIds.Count != bCounts.Count || bIds.Count != bPeriods.Count)
                continue;
            list.Add(new VipGoods(id, start, end, order, periodSec, price, salePrice, saleTag, priceType,
                buyLimit, buyLimitReset, bIds, bRanks, bCounts, bPeriods));
        }
        return list;
    }

    static List<VipBenefitItem> LoadBenefitItems(PackSet packs)
    {
        var list = new List<VipBenefitItem>();
        if (!packs.Exists("Xml", "table/vipbenefititemtable.xml")) return list;
        var root = GameStrings.Parse(packs.Read("Xml", "table/vipbenefititemtable.xml")).Element("ms2");
        if (root == null) return list;
        foreach (var node in FeatureElements.Collect(packs, root, "benefit", "id"))
        {
            int id = IntAttr(node, "id");
            int itemId = IntAttr(node, "itemID");
            int count = IntAttr(node, "itemCount");
            int rank = IntAttr(node, "itemRank", 1);
            long period = LongAttr(node, "itemPeriod");
            list.Add(new VipBenefitItem(id, itemId, count, rank, period));
        }
        return list;
    }

    static List<VipBenefitEffect> LoadBenefitEffects(PackSet packs)
    {
        var list = new List<VipBenefitEffect>();
        if (!packs.Exists("Xml", "table/vipbenefiteffecttable.xml")) return list;
        var root = GameStrings.Parse(packs.Read("Xml", "table/vipbenefiteffecttable.xml")).Element("ms2");
        if (root == null) return list;
        foreach (var node in FeatureElements.Collect(packs, root, "benefit", "effectID", "effectLevel"))
        {
            int effectId = IntAttr(node, "effectID");
            short level = (short)IntAttr(node, "effectLevel", 1);
            list.Add(new VipBenefitEffect(effectId, level));
        }
        return list;
    }

    static Dictionary<int, string> LoadGoodsNames(PackSet packs, IReadOnlyList<string> languages)
    {
        var map = new Dictionary<int, string>();
        if (languages == null) return map;
        foreach (var lang in languages)
        {
            string path = $"string/{lang}/stringvipgoodsname.xml";
            if (!packs.Exists("Xml", path)) continue;
            var root = GameStrings.Parse(packs.Read("Xml", path)).Element("ms2");
            if (root == null) continue;
            foreach (var k in root.Elements("key"))
            {
                if (int.TryParse((string)k.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                    map.TryAdd(id, (string)k.Attribute("name") ?? "");
            }
            if (map.Count > 0) break;
        }
        return map;
    }

    static int IntAttr(XElement e, string name, int def = 0) =>
        int.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

    static long LongAttr(XElement e, string name, long def = 0) =>
        long.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : def;

    static List<int> SplitInts(string s)
    {
        var r = new List<int>();
        if (string.IsNullOrWhiteSpace(s)) return r;
        foreach (var part in s.Split(','))
            if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) r.Add(v);
        return r;
    }

    static List<long> SplitLongs(string s)
    {
        var r = new List<long>();
        if (string.IsNullOrWhiteSpace(s)) return r;
        foreach (var part in s.Split(','))
            if (long.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)) r.Add(v);
        return r;
    }

    /// <summary>Parses MS2 XML timestamps ("yyyy-MM-dd-HH-mm-ss") to Unix seconds; 0 when empty/invalid.</summary>
    public static long ParseDate(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        return DateTimeOffset.TryParseExact(s.Trim(), "yyyy-MM-dd-HH-mm-ss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)
            ? dt.ToUnixTimeSeconds() : 0;
    }
}
