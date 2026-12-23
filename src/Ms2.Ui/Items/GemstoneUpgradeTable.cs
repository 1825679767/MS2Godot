using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// CItemGemStoneUpgradeTable (ms2/commonfiles/itemgemstonedata.cpp), the parts the item tooltip reads. Load (:105) reads
/// Table/itemGemstoneUpgrade.xml (the locale folder first) on first use: each available &lt;key&gt; with an ItemId, its
/// NextItemID and up to four IngredientItemID&lt;n&gt; ("id:tag") with an IngredientCount&lt;n&gt;; a later row of an id
/// replaces an earlier one. A row whose EquipPart mixes part 4 with others ends the load (the rows before it stay).
/// </summary>
public sealed class GemstoneUpgradeTable
{
    /// <summary>CItemGemStoneData: m_nLinked (NextItemID), the ingredient item ids in file order, m_nMask (the EquipPart
    /// bits, <see cref="EquipPartMask"/>) and m_strName, which Load reads from IconId (itemgemstonedata.cpp:140) and
    /// GetGemStoneName returns.</summary>
    public sealed record Row(int NextItemId, IReadOnlyList<int> Ingredients, uint Mask = 7, string Icon = "", int Level = 0)
    {
        /// <summary>CIngredientInfo::m_c of each ingredient (IngredientCount&lt;n&gt;), in the order of <see cref="Ingredients"/>;
        /// empty for a row built without counts.</summary>
        public IReadOnlyList<int> IngredientCounts { get; init; } = Array.Empty<int>();
    }

    readonly PackSet packs;
    // read once, on the first thread that asks; another that asks meanwhile waits for that read (the field's prefetch reads it
    // on a worker while a hover may ask on the main thread)
    readonly Lazy<Dictionary<int, Row>> rows;
    readonly BalanceView<IReadOnlyDictionary<int, Row>> inUse;          // the rows with the connected server's numbers

    /// <summary>How many times the table was read, for the tests: at most once.</summary>
    internal int Loads;

    public static readonly GemstoneUpgradeTable Empty = new(null);

    public GemstoneUpgradeTable(PackSet packs)
    {
        this.packs = packs;
        rows = new(LoadRows, LazyThreadSafetyMode.ExecutionAndPublication);
        inUse = new(BalanceOverlay.Of(packs), set => set.Over(rows.Value, BalanceSection.Gemstone, id => id, 1, WithNumbers));
    }

    /// <summary>The next gem and the count of each ingredient, by place; the counts only for as many ingredients as the row has.</summary>
    internal static Row WithNumbers(Row row, long[] n)
    {
        bool counts = n.Length - 1 == row.IngredientCounts.Count && !row.IngredientCounts.Select(c => (long)c).SequenceEqual(n.Skip(1));
        if (row.NextItemId == n[0] && !counts) return row;
        return row with { NextItemId = (int)n[0], IngredientCounts = counts ? n.Skip(1).Select(c => (int)c).ToArray() : row.IngredientCounts };
    }

    /// <summary>FindData (:233): the row of an item id, null when none.</summary>
    public Row Find(int itemId) => Rows().TryGetValue(itemId, out var r) ? r : null;

    /// <summary>FUN_140626f20 (itemsocketsystemutil.cpp:205): the row's GemLevel, 0 for no row.</summary>
    public int Level(int itemId) => Find(itemId)?.Level ?? 0;

    /// <summary>FUN_140627020 (itemsocketsystemutil.cpp:223): no next tier, or the next tier has no row.</summary>
    public bool IsLastTier(Row row) => row.NextItemId == 0 || Find(row.NextItemId) == null;

    /// <summary>The gem ids that have a row.</summary>
    public IEnumerable<int> ItemIds => Rows().Keys;

    IReadOnlyDictionary<int, Row> Rows() => inUse.Value;

    Dictionary<int, Row> LoadRows()
    {
        Interlocked.Increment(ref Loads);
        var rows = new Dictionary<int, Row>();
        XDocument doc = null;
        if (packs != null && TablePath.Resolve(packs, "itemgemstoneupgrade.xml") is { } gp) doc = GameStrings.Parse(packs.Read("Xml", gp));   // GetXmlPath("Table", ...)
        if (doc?.Root == null) return rows;
        foreach (var e in doc.Root.Elements("key"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            int id = ItemData.Atoi((string)e.Attribute("ItemId") ?? "0");
            if (id == 0) continue;
            int next = ItemData.Atoi((string)e.Attribute("NextItemID") ?? "0");
            var ingredients = new List<int>();
            var counts = new List<int>();
            for (int i = 1; i <= 4; i++)
            {
                // an ingredient needs both attributes; its id is the text before the first ':'
                if ((string)e.Attribute("IngredientItemID" + i) is not { } value || e.Attribute("IngredientCount" + i) == null) continue;
                var tokens = value.Split(':', StringSplitOptions.RemoveEmptyEntries);
                ingredients.Add(tokens.Length > 0 ? ItemData.Atoi(tokens[0]) : 0);
                counts.Add(ItemData.Atoi((string)e.Attribute("IngredientCount" + i) ?? "0"));
            }
            uint mask = EquipPartMask(e);                       // the ctor's m_nMask is 7 (:85)
            if ((mask & 8) != 0 && mask != 8) break;
            int level = ItemData.Atoi((string)e.Attribute("GemLevel") ?? "0");   // m_nSlot (itemgemstonedata.cpp:138)
            rows[id] = new Row(next, ingredients, mask, (string)e.Attribute("IconId") ?? "", level) { IngredientCounts = counts };
        }
        return rows;
    }

    /// <summary>The EquipPart list of a row as Load reads it (itemgemstonedata.cpp:188, the same in
    /// itemlapensharddata.cpp:274): bit part - 1 for each part, 7 for no attribute or a part below 1; a list with no
    /// number keeps the data's constructor value <paramref name="unset"/> (7 for a gemstone, 0 for a lapenshard).</summary>
    public static uint EquipPartMask(XElement e, uint unset = 7)
    {
        string parts = ((string)e.Attribute("EquipPart") ?? "").Trim();
        if (parts.Length == 0) return 7;
        var list = parts.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(ItemData.Atoi).ToList();
        if (list.Count == 0) return unset;
        uint mask = 0;
        foreach (int part in list)
        {
            if (part - 1 < 0) return 7;
            mask |= 1u << (part - 1);
        }
        return mask;
    }
}
