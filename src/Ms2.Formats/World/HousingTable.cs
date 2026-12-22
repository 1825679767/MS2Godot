using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// The install items' housing rows, CItemDataTable::LoadHousing (@0x14055b030, commonfiles/itemdatatable.cpp:1211-1239):
/// Xml.m2d : table/housing.xml, &lt;ms2&gt;&lt;housing id=...&gt; read by ItemHousing::LoadElement (@0x140548fe0,
/// itemdatastruct.cpp:1473-1486), with each row's money type from the price table (CPriceTable::GetHousing @0x140738d40,
/// pricetable.cpp:78-87).
/// <para>Read are the attributes the cube lock check and the build validator use (filter, categoryIndex, trophyID,
/// trophyLevel, interiorLevel, setItemID, doNotInstallBlueprint, and categoryTag for the cube palette's filters) and the price
/// table's money type, price and ugcHousingBuy (ItemHousing hasPrice).</para>
/// <para>Data without table/housing.xml that keeps one file per item (GMS2, <see cref="PerItemFiles"/>): the row is the
/// &lt;housing&gt; of the environment the client picks (FeatureElements.SelectEnvironment) in the item's own file, read with
/// the same attributes and defaults when the item is first asked for. INFERRED from the data (the GMS2 client's item reader
/// is packed, so unread): every GMS2 item file has one &lt;housing&gt;; of the 2171 ids both data sets have, 2014 carry the
/// KMS row's values, the rest differ in categoryIndex (148) or filter (9), and of the 34894 GMS2-only ids all but one hold
/// the defaults.</para>
/// </summary>
public sealed class HousingTable
{
    /// <summary>One ItemHousing (itemdatastruct.cpp:1447-1450 for the defaults).</summary>
    public sealed record Row
    {
        public int ItemId { get; init; }
        /// <summary>"filter" (ItemHousingFilterDefault 100).</summary>
        public int Filter { get; init; } = 100;
        /// <summary>"categoryIndex" (ItemHousingCategoryDefault 10000), the interior table's key.</summary>
        public int CategoryIndex { get; init; } = 10000;
        /// <summary>The price table's ugcHousingMoneyType (the client keeps it in ItemHousing priceCount, default 1).</summary>
        public int MoneyType { get; init; } = 1;
        /// <summary>The price table's ugcHousingDefaultPrice (0 without a price row).</summary>
        public long Price { get; init; }
        /// <summary>"trophyID": the achievement the item needs (0 = none).</summary>
        public uint TrophyId { get; init; }
        /// <summary>"trophyLevel": its grade (default 1).</summary>
        public uint TrophyLevel { get; init; } = 1;
        /// <summary>"interiorLevel": the housing grade the item needs (default 1).</summary>
        public ushort InteriorLevel { get; init; } = 1;
        /// <summary>"setItemID".</summary>
        public uint SetItemId { get; init; }
        /// <summary>The price table's ugcHousingBuy (ItemHousing hasPrice, false without a price row; CPriceTable::GetHousing
        /// @0x140738d40, pricetable.cpp:78-87).</summary>
        public bool HasPrice { get; init; }
        /// <summary>"doNotInstallBlueprint" (XmlQuery's bool, tinyxmlhelper.cpp:211-214; itemdatastruct.cpp:1486).</summary>
        public bool DoNotInstallBlueprint { get; init; }
        /// <summary>"categoryTag" (XmlTokenList: CString::Tokenize on ",", no empty token, atoi each; itemdatastruct.cpp:1478),
        /// the palette's sub category tags (UGCCube::HasCategoryTag, ugccubepalette.cpp) and the menus' owned-item test.</summary>
        public IReadOnlyList<int> CategoryTags { get; init; } = Array.Empty<int>();
    }

    /// <summary>One price table row (Unk_PriceHousing, pricetable.cpp:121-136): ugcHousingDefaultPrice,
    /// ugcHousingMoneyType and ugcHousingBuy.</summary>
    public readonly record struct Price(long DefaultPrice, int MoneyType, bool Buy = false);

    /// <summary>What the table's own files hold: the housing rows by item and the price rows by id.</summary>
    public sealed class Files
    {
        public readonly Dictionary<int, Row> Rows = new();
        public readonly Dictionary<uint, Price> Prices = new();
    }

    readonly Dictionary<int, Row> rows;
    readonly Dictionary<uint, Price> prices;
    /// <summary>The per-item data's pack set (null with a housing table), its index (built on first use) and the rows read.</summary>
    readonly PackSet perItemPacks;
    Dictionary<int, string> perItemIndex;
    readonly Dictionary<int, Row> perItemRows = new();

    public const string HousingFile = "housing.xml";
    /// <summary>CPriceTable::Load (@0x140738ba0, pricetable.cpp:53-62): the housing prices from these two files, in order.</summary>
    public static readonly string[] PriceFiles = { "shop_maid.xml", "shop_ugcall.xml" };

    /// <summary>GetXmlPath("Table", file): the locale's table folder first (the data keeps the price files in table/kr/),
    /// then the shared one; null when neither has it.</summary>
    public static string EntryOf(PackSet packs, string file)
    {
        return TablePath.Resolve(packs, file);
    }

    /// <param name="files">Gives <see cref="ReadFiles"/> of the packs (a caller's kept copy); null reads them here.</param>
    public HousingTable(PackSet packs, Func<Files> files = null)
    {
        var f = files?.Invoke() ?? ReadFiles(packs);
        (rows, prices) = (f.Rows, f.Prices);
        if (EntryOf(packs, HousingFile) == null) perItemPacks = packs;
    }

    /// <summary>The housing file's rows and the price files' (no housing rows in per-item data).</summary>
    public static Files ReadFiles(PackSet packs)
    {
        var priceDocs = new List<XDocument>();
        foreach (var file in PriceFiles)
            if (EntryOf(packs, file) is { } e) priceDocs.Add(PackXml.Parse(packs.Read("Xml", e)));
        var h = EntryOf(packs, HousingFile);
        return Load(h != null ? PackXml.Parse(packs.Read("Xml", h)) : null, priceDocs);
    }

    /// <summary>The table from the xml itself (tests): the housing file and the price files in load order.</summary>
    public HousingTable(XDocument housing, params XDocument[] priceFiles)
    {
        var f = Load(housing, priceFiles);
        (rows, prices) = (f.Rows, f.Prices);
    }

    /// <summary>The number of <see cref="Rows"/>.</summary>
    public int Count => perItemPacks == null ? rows.Count : Rows.Count();
    /// <summary>Every row, in no set order. Per-item data: every item file's row, reading the files not read yet (only
    /// tests and tools enumerate; the game asks by id).</summary>
    public IEnumerable<Row> Rows
    {
        get
        {
            if (perItemPacks == null) return rows.Values;
            lock (perItemRows) perItemIndex ??= PerItemFiles.Index(perItemPacks);
            return perItemIndex.Keys.Select(Get).Where(r => r != null).ToList();
        }
    }

    /// <summary>CItemDataTable::GetHousing: the item's row, null when it has none.</summary>
    public Row Get(int itemId)
    {
        Row r;
        if (perItemPacks == null) return rows.TryGetValue(itemId, out r) ? r : null;
        lock (perItemRows)
        {
            if (perItemRows.TryGetValue(itemId, out r)) return r;   // null: read, no row
            perItemIndex ??= PerItemFiles.Index(perItemPacks);
            if (perItemIndex.TryGetValue(itemId, out var entry)
                && PackXml.Parse(perItemPacks.Read("Xml", entry))?.Root is { } root
                && Ms2.Ui.FeatureElements.SelectEnvironment(perItemPacks, root)?.Element("housing") is { } e)
                r = RowOf(itemId, e, prices);
            perItemRows[itemId] = r;
            return r;
        }
    }

    /// <summary>CItemDataTable::GetHousingByCategory (@0x140559c40, uimasterydialog.cpp:1028): all housing rows matching
    /// <paramref name="categoryIndex"/>. On per-item data (GMS2), checks priced housing items plus any caller-supplied owned ids
    /// to avoid reading all 35k non-housing item files.</summary>
    public List<Row> ByCategory(int categoryIndex, IEnumerable<int> extraItemIds = null)
    {
        var result = new List<Row>();
        if (perItemPacks == null)
        {
            foreach (var r in rows.Values)
                if (r.CategoryIndex == categoryIndex) result.Add(r);
            return result;
        }
        var seen = new HashSet<int>();
        foreach (uint id in prices.Keys)
        {
            int iid = (int)id;
            if (seen.Add(iid) && Get(iid) is { } r && r.CategoryIndex == categoryIndex)
                result.Add(r);
        }
        if (extraItemIds != null)
        {
            foreach (int id in extraItemIds)
                if (seen.Add(id) && Get(id) is { } r && r.CategoryIndex == categoryIndex)
                    result.Add(r);
        }
        return result;
    }

    /// <summary>CPriceTable::GetHousing's row for an id, null when the price table has none.</summary>
    public Price? PriceOf(uint id) => prices.TryGetValue(id, out var p) ? p : null;

    /// <summary>CPriceTable::HasHousing (@0x140738dc0, pricetable.cpp:91-96): the price table has a row for the id.</summary>
    public bool HasPriceRow(uint id) => prices.ContainsKey(id);

    /// <summary>CPriceTable::IsHousingBuyable (@0x140738e00, pricetable.cpp:100-106): the id's price row has ugcHousingBuy.</summary>
    public bool IsHousingBuyable(uint id) => prices.TryGetValue(id, out var p) && p.Buy;

    static Files Load(XDocument housing, IEnumerable<XDocument> priceFiles)
    {
        var f = new Files();
        // CPriceTable::LoadHousing (@0x140738e60, :105-137): every <ms2><key>, CAtlMap::SetAt, so a later row wins
        foreach (var doc in priceFiles)
        {
            if (doc?.Root is not { Name.LocalName: "ms2" } root) continue;
            foreach (var e in root.Elements("key"))
            {
                uint id = UInt(e, "id", 0);
                f.Prices[id] = new Price(Long(e, "ugcHousingDefaultPrice", 0), (int)UInt(e, "ugcHousingMoneyType", 1),
                    Bool(e, "ugcHousingBuy", false));
            }
        }
        if (housing?.Root is not { Name.LocalName: "ms2" } hroot) return f;
        foreach (var e in hroot.Elements("housing"))
        {
            int id = (int)UInt(e, "id", 0);
            // std::map::insert: the first row of an id stays
            f.Rows.TryAdd(id, RowOf(id, e, f.Prices));
        }
        return f;
    }

    /// <summary>ItemHousing::LoadElement on one &lt;housing&gt; element, with the price table's money type and price.</summary>
    static Row RowOf(int id, XElement e, Dictionary<uint, Price> prices)
    {
        Price? p = prices.TryGetValue((uint)id, out var priced) ? priced : null;
        return new Row
        {
            ItemId = id,
            Filter = Int(e, "filter", 100),
            CategoryIndex = Int(e, "categoryIndex", 10000),
            TrophyId = UInt(e, "trophyID", 0),
            TrophyLevel = UInt(e, "trophyLevel", 1),
            InteriorLevel = (ushort)UInt(e, "interiorLevel", 1),
            MoneyType = p?.MoneyType ?? 1,
            Price = p?.DefaultPrice ?? 0,
            SetItemId = UInt(e, "setItemID", 0),
            HasPrice = p?.Buy ?? false,
            DoNotInstallBlueprint = Bool(e, "doNotInstallBlueprint", false),
            CategoryTags = Tokens(e, "categoryTag"),
        };
    }

    static IReadOnlyList<int> Tokens(XElement e, string a)
    {
        var text = (string)e.Attribute(a);
        if (string.IsNullOrEmpty(text)) return Array.Empty<int>();
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var r = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) r[i] = Atoi(parts[i]);
        return r;
    }

    /// <summary>atoi: leading white space, a sign, then digits up to the first other character (0 without digits).</summary>
    internal static int Atoi(string s)
    {
        int i = 0, sign = 1;
        long v = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) { if (s[i] == '-') sign = -1; i++; }
        while (i < s.Length && s[i] >= '0' && s[i] <= '9' && v < int.MaxValue) v = v * 10 + (s[i++] - '0');
        return (int)Math.Clamp(sign * v, int.MinValue, int.MaxValue);
    }

    static int Int(XElement e, string a, int keep) =>
        int.TryParse((string)e.Attribute(a), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : keep;
    static uint UInt(XElement e, string a, uint keep) =>
        uint.TryParse((string)e.Attribute(a), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v) ? v : keep;
    /// <summary>TiXmlElement::QueryBoolAttribute (tinyxml.cpp): "true", "yes" or "1" is true, "false", "no" or "0" false,
    /// any case; anything else keeps the value.</summary>
    static bool Bool(XElement e, string a, bool keep) => ((string)e.Attribute(a))?.ToLowerInvariant() switch
    {
        "true" or "yes" or "1" => true,
        "false" or "no" or "0" => false,
        _ => keep,
    };
    static long Long(XElement e, string a, long keep) =>
        long.TryParse((string)e.Attribute(a), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : keep;
}
