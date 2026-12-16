using System.Collections.Generic;
using System.Globalization;
using Ms2.Formats.Pack;

namespace Ms2.Ui;

/// <summary>
/// The rods of CFishingTable (table/fishingrod.xml, rows &lt;rod&gt;) as StateFishing::EquipRod reads them (@0x140ddb740,
/// statefishingdata.cpp:464-539): GetRod(nRod) by the rod's code, its chair model (m_strChair) and its chair effect
/// (m_strChairEffect). CFishingTable::Load is not decompiled: the rows are taken by their rodCode, each available one, a
/// later row of the same code replacing the kept one as the other item tables do.
/// </summary>
public sealed class FishingRods
{
    /// <summary>GEM_FISHING: the gem type a fishing gem has (AvatarPC::EquipItem's branch, avatarpc.cpp:611-623).</summary>
    public const int GemType = 8;

    /// <summary>A rod row: its code (the rod item's id), the item code of its model, the chair nif path and the chair effect.</summary>
    public sealed record Rod(int Code, int ItemCode, string Chair, string ChairEffect);

    readonly Dictionary<int, Rod> rods = new();
    readonly Dictionary<int, int> gemRods = new();

    public int Count => rods.Count;
    public IEnumerable<Rod> All => rods.Values;

    /// <summary>CFishingTable::GetRod: the rod of that code, null when none.</summary>
    public Rod Find(int code) => rods.TryGetValue(code, out var r) ? r : null;

    /// <summary>
    /// The rod a fishing gem's data id names: a KMS gem's param1 is the rod's code; a GMS2 gem's &lt;gem property&gt; is a row
    /// of table/itemgemproperty_fishing.xml (&lt;fishing id fishingRodID&gt;, GMS2 data only), whose rod it is.
    /// INFERRED: the GMS2 client's gem tables are not in the restored source; every row's fishingRodID is a fishingrod.xml rod.
    /// </summary>
    public Rod FindForGem(int gemData) => Find(gemData) ?? (gemRods.TryGetValue(gemData, out int code) ? Find(code) : null);

    public const string Path = "table/fishingrod.xml";
    public const string GemPath = "table/itemgemproperty_fishing.xml";

    public static FishingRods Load(PackSet packs)
    {
        var t = new FishingRods();
        if (!packs.Exists("Xml", Path)) return t;
        var root = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", Path)).Root;
        if (root == null) return t;
        foreach (var e in root.Elements("rod"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            if (!int.TryParse((string)e.Attribute("rodCode"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code) || code == 0) continue;
            int.TryParse((string)e.Attribute("itemCode"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int item);
            t.rods[code] = new Rod(code, item, (string)e.Attribute("chair") ?? "", (string)e.Attribute("fishingChairEffect") ?? "");
        }
        if (packs.Exists("Xml", GemPath) && Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", GemPath)).Root is { } gems)
            foreach (var e in gems.Elements("fishing"))
            {
                if (!FeatureElements.IsAvailable(packs, e)) continue;
                if (int.TryParse((string)e.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id != 0
                    && int.TryParse((string)e.Attribute("fishingRodID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rod) && rod != 0)
                    t.gemRods[id] = rod;
            }
        return t;
    }

    /// <summary>
    /// A "Data/Resource/Model/Item/3/20/x.nif" path as CNifLoadingService::Load takes it, split into its pack archive and the
    /// archive's lower case entry ("Resource/Model/Item", "3/20/x.nif"): the archive is the folder under Resource/Model
    /// (Resource/Model/&lt;kind&gt;). Null for an empty path or one outside Data/Resource/Model.
    /// </summary>
    public static (string Archive, string Entry)? ModelPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string p = path.Replace('\\', '/');
        if (p.StartsWith("Data/", System.StringComparison.OrdinalIgnoreCase)) p = p[5..];
        const string model = "Resource/Model/";
        if (!p.StartsWith(model, System.StringComparison.OrdinalIgnoreCase)) return null;
        int slash = p.IndexOf('/', model.Length);
        if (slash < 0 || slash == p.Length - 1) return null;
        return ("Resource/Model/" + p[model.Length..slash], p[(slash + 1)..].ToLowerInvariant());
    }
}
