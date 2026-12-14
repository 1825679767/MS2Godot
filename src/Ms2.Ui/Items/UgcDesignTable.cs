using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Items;

/// <summary>
/// CUGCDesignTable (commonfiles/ugcdesigntable.cpp; Reload @0x14089e630: GetXmlPath("Table", "UGCDesign.xml")): per &lt;list&gt; row of
/// the available feature and locale with an itemID a CUGCDesignData (Parse @0x14089e270): itemGrade, visible, priceType (through
/// ConvertPriceType @0x14088da20: 1 to 3, 2 to 9, 3 to 10, else 1), price, salePrice, marketMinPrice, marketMaxPrice (0 takes the default),
/// dpOrder, category and saleTag. A later row of an item replaces the earlier one (CRBMap::SetAt); GetData (@0x14089e9f0) answers null
/// for an item without a row.
/// The default of marketMaxPrice is UGCShopSellMaxPrice (constants +0x4660, clientconstants.h:350), which GameTables passes in.
/// </summary>
public sealed class UgcDesignTable
{
    public static readonly UgcDesignTable Empty = new(null, null);

    /// <summary>CUGCDesignData's fields (m_nItemID .. m_nDpOrder).</summary>
    public sealed record Row(int ItemId, int ItemGrade, bool Visible, int PriceType, long Price, long SalePrice, long MarketMinPrice,
        long MarketMaxPrice, int SaleTag, int Category, int DpOrder)
    {
        public UgcDesignInfo Info => new(ItemId, ItemGrade, PriceType, SalePrice, Visible, Price, Category, DpOrder, SaleTag);
    }

    readonly Dictionary<int, Row> rows = new();

    public UgcDesignTable(PackSet packs, XDocument doc, long defaultMarketMaxPrice = 0)
    {
        var root = doc?.Root;
        if (root == null || root.Name.LocalName != "ms2") return;
        foreach (var e in root.Elements("list"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            int id = (int)Num((string)e.Attribute("itemID"));
            if (id == 0) continue;
            long max = Num((string)e.Attribute("marketMaxPrice"));
            rows[id] = new Row(id, (int)Num((string)e.Attribute("itemGrade")), Bool((string)e.Attribute("visible")),
                ConvertPriceType((int)Num((string)e.Attribute("priceType"))), Num((string)e.Attribute("price")),
                Num((string)e.Attribute("salePrice")), Num((string)e.Attribute("marketMinPrice")), max == 0 ? defaultMarketMaxPrice : max,
                // XmlValue<eShopSaleTag> (ugcdesigntable.cpp:71): the data holds numbers in both sets (0-2), so the number read is the value.
                (int)Num((string)e.Attribute("saleTag")), (int)Num((string)e.Attribute("category")), (int)Num((string)e.Attribute("dpOrder")));
        }
    }

    public int Count => rows.Count;

    /// <summary>GetData: null for an item without a row.</summary>
    public Row Get(int itemId) => rows.TryGetValue(itemId, out var r) ? r : null;

    /// <summary>Every row in item id order.</summary>
    public IEnumerable<Row> All => rows.Values.OrderBy(r => r.ItemId);

    /// <summary>ConvertPriceType (@0x14088da20).</summary>
    public static int ConvertPriceType(int type) => type switch { 1 => 3, 2 => 9, 3 => 10, _ => 1 };

    /// <summary>XmlGetAttr(bool) (FUN_1408730a0): ParseBoolW, not empty and holding one of "1oOtT" (m_bVisible starts false).</summary>
    static bool Bool(string s) => !string.IsNullOrEmpty(s) && s.IndexOfAny("1oOtT".ToCharArray()) >= 0;

    /// <summary>XmlGetAttr's number read: atoi, 0 for a missing attribute.</summary>
    static long Num(string s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
}
