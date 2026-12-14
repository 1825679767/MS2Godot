namespace Ms2.Ui.Shop;

/// <summary>SetSaleTag (@0x14134a320, unit_141347b10.cpp:640-653): the sale tag of a product row.</summary>
public static class SaleTag
{
    /// <summary>
    /// Writes <c>saleTag</c>; for a discount tag (4) with a list price above 0 and above the sale price, also <c>saleTagText</c>,
    /// s_common_saletag_sale with the whole percent off, when that percent is above 0.
    /// </summary>
    public static void Set(IDictionary<string, object> row, GameTables tables, int tag, long salePrice, long price)
    {
        row["saleTag"] = tag;
        if (tag != 4 || price <= 0 || price <= salePrice) return;
        int percent = (int)((price - salePrice) * 100 / price);
        if (percent > 0) row["saleTagText"] = Ms2.Quest.ClientFormat.Format(tables?.Common("s_common_saletag_sale") ?? "", percent);
    }
}
