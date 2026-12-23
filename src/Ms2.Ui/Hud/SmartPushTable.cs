using System.Xml.Linq;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// CSmartPushTable (smartpushtable.cpp, Load @0x140810730): Table/smartPush.xml &lt;ms2&gt;&lt;push id content actionType actionValue
/// requireMerat requireItem imgPath&gt;. A row failing IsElementAvailable is skipped; a later row with the same id replaces
/// an earlier one (m_data.SetAt); a requireItem that does not split into three comma parts drops the row.
/// </summary>
public sealed class SmartPushTable
{
    /// <summary>CSmartPushData::m_nActionType: Parse_140219650 (commonenum.cpp:535) maps "additionalEffect" to 1 and
    /// "autoInteraction" to 2, case-insensitive; anything else is 0.</summary>
    public const int ActionAdditionalEffect = 1, ActionAutoInteraction = 2;

    public sealed class Data
    {
        public int Id;
        public string Content = "";
        public int ActionType, ActionValue, RequireMerat;
        /// <summary>m_requireItem {id, tag, count}: "id:tag,x,count" (id and tag split by ':').</summary>
        public uint RequireItemId, RequireItemCount;
        public string RequireItemTag = "";
        public string ImgPath = "";
    }

    /// <summary>One &lt;package&gt; row of Table/AutoActionPricePackage.xml (CAutoActionPricePackage, smartpushtable.cpp:57,162-182).</summary>
    public sealed record PricePackage(string Content, int Id, uint DurationMinutes, long Merat, long Meso);

    readonly Dictionary<int, Data> rows = new();
    readonly Dictionary<string, List<PricePackage>> packages = new(StringComparer.Ordinal);
    readonly BalanceView<Dictionary<string, List<PricePackage>>> pricesInUse;

    public static readonly SmartPushTable Empty = new(null, _ => true);

    public SmartPushTable(XDocument xml, Func<XElement, bool> available, XDocument packageXml = null, BalanceOverlay balance = null)
    {
        pricesInUse = new(balance, WithNumbers);
        if (xml?.Root is { Name.LocalName: "ms2" } root)
        {
            foreach (var e in root.Elements("push"))
            {
                if (!available(e)) continue;
                var d = new Data
                {
                    Id = Int(e, "id"),
                    Content = (string)e.Attribute("content") ?? "",
                    ActionType = ParseActionType((string)e.Attribute("actionType") ?? ""),
                    ActionValue = Int(e, "actionValue"),
                    RequireMerat = Int(e, "requireMerat"),
                    ImgPath = (string)e.Attribute("imgPath") ?? "",
                };
                var item = (string)e.Attribute("requireItem") ?? "";
                if (item.Length != 0)
                {
                    var parts = item.Split(',');
                    if (parts.Length != 3) continue;
                    var idTag = parts[0].Split(':');
                    if (idTag.Length > 0) uint.TryParse(idTag[0], out d.RequireItemId);
                    if (idTag.Length > 1) d.RequireItemTag = idTag[1];
                    uint.TryParse(parts[2], out d.RequireItemCount);
                }
                rows[d.Id] = d;
            }
        }
        LoadPackages(packageXml);
    }

    /// <summary>CSmartPushTable::LoadPackages (@0x140810d30, smartpushtable.cpp:150-183): Table/AutoActionPricePackage.xml.</summary>
    void LoadPackages(XDocument packageXml)
    {
        if (packageXml?.Root is not { Name.LocalName: "ms2" } root) return;
        foreach (var e in root.Elements("package"))
        {
            string content = (string)e.Attribute("content") ?? "";
            int id = Int(e, "id");
            uint duration = (uint)Math.Max(0, Int(e, "duration"));
            long merat = Long(e, "merat");
            long meso = Long(e, "meso");
            var pkg = new PricePackage(content, id, duration, merat, meso);
            if (!packages.TryGetValue(content, out var list))
                packages[content] = list = new List<PricePackage>();
            while (list.Count <= id) list.Add(null);
            list[id] = pkg;
        }
    }

    Dictionary<string, List<PricePackage>> WithNumbers(BalanceSet set)
    {
        if (set.IsEmpty) return packages;
        var rows = packages.ToDictionary(p => p.Key, p => p.Value.ConvertAll(own => own == null || set.AutoAction(own.Content, own.Id) is not { } n ? own
            : own with { DurationMinutes = (uint)Math.Max(0, n[0]), Merat = n[1], Meso = n[2] }), StringComparer.Ordinal);
        set.Compare("AutoAction", packages.SelectMany(p => p.Value.Zip(rows[p.Key], (a, b) => (a != null && set.AutoAction(a.Content, a.Id) != null, a, b))));
        return rows;
    }

    public int Count => rows.Count;

    /// <summary>GetData (@0x140810ca0): the row, null without one.</summary>
    public Data Get(int id) => rows.TryGetValue(id, out var d) ? d : null;

    public IEnumerable<Data> All => rows.Values;

    /// <summary>The m_nActionValue of the row whose push is <paramref name="content"/> (Unk_SsPushMgr::FUN_FindPush, then its m_data,
    /// uisystemshopdialog.cpp:275, :327); 0 without one.</summary>
    public int ActionValueOf(string content)
    {
        foreach (var row in rows.Values)
            if (row.Content == content) return row.ActionValue;
        return 0;
    }

    /// <summary>GetPackageCount (@0x1408115a0, smartpushtable.cpp:253): count of packages for <paramref name="content"/>.</summary>
    public int GetPackageCount(string content) =>
        !string.IsNullOrEmpty(content) && packages.TryGetValue(content, out var list) ? list.Count : 0;

    /// <summary>GetPackage (@0x140811110, smartpushtable.cpp:203): package at index <paramref name="index"/>, or null.</summary>
    public PricePackage GetPackage(string content, int index) =>
        !string.IsNullOrEmpty(content) && index >= 0 && pricesInUse.Value.TryGetValue(content, out var list) && index < list.Count ? list[index] : null;

    /// <summary>All non-null packages for <paramref name="content"/> in index order.</summary>
    public IReadOnlyList<PricePackage> GetPackages(string content)
    {
        if (string.IsNullOrEmpty(content) || !pricesInUse.Value.TryGetValue(content, out var list) || list.Count == 0)
            return Array.Empty<PricePackage>();
        var result = new List<PricePackage>(list.Count);
        foreach (var p in list) if (p != null) result.Add(p);
        return result;
    }

    /// <summary>GetPackageMerat (@0x140811240, smartpushtable.cpp:215).</summary>
    public long GetPackageMerat(string content, int index) => GetPackage(content, index)?.Merat ?? 0;

    /// <summary>GetPackageDuration (@0x1408112d0, smartpushtable.cpp:224): milliseconds.</summary>
    public int GetPackageDurationMs(string content, int index) => (int)((GetPackage(content, index)?.DurationMinutes ?? 0) * 60 * 1000);

    /// <summary>GetPackageDurationText (@0x140811370, smartpushtable.cpp:233-250): 0x97f (h+m), 0x97d (h), or 0x97c (m).</summary>
    public string GetPackageDurationText(string content, int index, Func<int, object[], string> formatCommon)
    {
        var pkg = GetPackage(content, index);
        if (pkg == null || formatCommon == null) return "";
        int minutes = (int)pkg.DurationMinutes;
        int hours = minutes / 60, rem = minutes % 60;
        if (hours != 0 && rem != 0) return formatCommon(0x97f, new object[] { hours, rem });
        if (hours != 0) return formatCommon(0x97d, new object[] { hours });
        if (rem != 0) return formatCommon(0x97c, new object[] { rem });
        return "";
    }

    /// <summary>IsFirstUseRedMerat (@0x140811640, smartpushtable.cpp:263-276): true for push ids 1..4 when feature 0x10c is enabled.</summary>
    public static bool IsFirstUseRedMerat(int pushId, bool redMeratFeatureEnabled) =>
        redMeratFeatureEnabled && pushId is >= 1 and <= 4;

    public static int ParseActionType(string s) =>
        s.Equals("additionalEffect", StringComparison.OrdinalIgnoreCase) ? ActionAdditionalEffect
        : s.Equals("autoInteraction", StringComparison.OrdinalIgnoreCase) ? ActionAutoInteraction : 0;

    static int Int(XElement e, string a) => int.TryParse((string)e.Attribute(a), out int v) ? v : 0;
    static long Long(XElement e, string a) => long.TryParse((string)e.Attribute(a), out long v) ? v : 0;
}
