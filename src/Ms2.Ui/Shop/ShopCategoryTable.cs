using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Ui.Shop;

/// <summary>
/// One tab row of a shop's tab tree (CShopCategoryTable::TabInfo, shopcategorytable.cpp:102): its name id (string table 13),
/// symbol, the product categories it lists (comma separated; a parent's grows by each sub tab's), priority, static flag, id
/// and sub tabs. A tab of a category with tabType "sort" is a SortTabInfo (NewTab @0x1407caee0, :262) and keeps its
/// sortGender / sortJob flags (SortTabInfo::Load @0x1407ca590, :166).
/// </summary>
public sealed class ShopTab
{
    public int NameId;
    public string Symbol = "";
    public string Category = "";
    public int Priority;
    /// <summary>m_nStatic: the tab is listed with no product in it.</summary>
    public int Static;
    /// <summary>m_nId (-1 when the row has none).</summary>
    public int Id = -1;
    public bool AlwaysOpen;
    /// <summary>The tab is a SortTabInfo (its category's tabType is "sort").</summary>
    public bool IsSort;
    /// <summary>SortTabInfo m_bSortGender / m_bSortJob (+0x78 / +0x79): the market search keeps the movie's gender / job
    /// filter on this tab; each is and-ed with the parent sort tab's.</summary>
    public bool SortGender, SortJob;
    public readonly List<ShopTab> SubTabs = new();
}

/// <summary>
/// CShopCategoryTable (shopcategorytable.cpp): the shop tab trees of table/shopcategory.xml and table/meratmarketcategory.xml,
/// by category id.
/// </summary>
public sealed class ShopCategoryTable
{
    readonly Dictionary<int, List<ShopTab>> tabs = new();
    readonly PackSet packs;
    readonly Func<string, bool> featureEnabled;

    public static readonly ShopCategoryTable Empty = new(null);

    /// <summary>The pack set's table, read once: the client loads shopcategory.xml and meratmarketcategory.xml once
    /// (CShopCategoryTable::Load, shopcategorytable.cpp:214; Reload :318 again only when a file changed on disk), not per shop open. The rows
    /// depend only on the pack set's files and features.</summary>
    public static ShopCategoryTable Of(PackSet packs) => packs == null ? Empty : shared.GetValue(packs, static p => new ShopCategoryTable(p));

    static readonly PackCache<ShopCategoryTable> shared = new();

    /// <summary>The shops that have a category list of their own.</summary>
    public IReadOnlyCollection<int> ShopIds() => tabs.Keys;

    /// <summary>The ctor (@0x1407ca7a0, :195) and Load (:214): both files at their GetXmlPath entry (the locale folder first:
    /// meratmarketcategory.xml is only under table/kr or table/na), each &lt;ms2&gt; root and the environment FUN_14028f8d0
    /// selects under it.</summary>
    public ShopCategoryTable(PackSet packs)
    {
        this.packs = packs;
        featureEnabled = f => LobbyFeatures.IsEnabledByName(packs, f);
        if (packs == null) return;
        foreach (var file in new[] { "shopCategory.xml", "meratMarketCategory.xml" })
        {
            if (TablePath.Resolve(packs, file) is not { } path) continue;
            var root = PackXml.Parse(packs.Read("Xml", path)).Root;
            if (root == null || root.Name != "ms2") continue;
            LoadCategories(root);
            if (FeatureElements.SelectEnvironment(packs, root) is { } env) LoadCategories(env);
        }
    }

    /// <summary>LoadCategories (:229): each available &lt;category&gt; with an id above 0; a later one with the same id
    /// replaces the list (CAtlMap::SetAt).</summary>
    void LoadCategories(XElement root)
    {
        foreach (var c in root.Elements("category"))
        {
            uint.TryParse((string)c.Attribute("id"), out uint id);
            if (id == 0) continue;
            if (!FeatureElements.IsAvailable(packs, c)) continue;
            var list = new List<ShopTab>();
            LoadTabs((string)c.Attribute("tabType") == "sort", c, list, null);
            tabs[(int)id] = list;
        }
    }

    /// <summary>
    /// LoadTabs (:269): each available &lt;tab&gt;. One with a name is loaded (a failed Load still adds the tab), its sub
    /// tabs read into it, and its category appended to the parent's; one without copies the tabs of the category its
    /// copyid names. <paramref name="sort"/>: the category's tabType is "sort" (NewTab makes SortTabInfo rows).
    /// </summary>
    void LoadTabs(bool sort, XElement parent, List<ShopTab> list, ShopTab parentTab)
    {
        foreach (var e in parent.Elements("tab"))
        {
            if (!FeatureElements.IsAvailable(packs, e)) continue;
            int.TryParse((string)e.Attribute("name"), out int name);
            if (name > 0)
            {
                var tab = new ShopTab { IsSort = sort };
                if (Load(tab, e) && sort)
                {
                    // SortTabInfo::Load (:166-183): the flags only after TabInfo::Load passed, each and-ed with a sort parent's
                    tab.SortGender = Bool(e, "sortGender");
                    tab.SortJob = Bool(e, "sortJob");
                    if (parentTab is { IsSort: true })
                    {
                        tab.SortGender &= parentTab.SortGender;
                        tab.SortJob &= parentTab.SortJob;
                    }
                }
                LoadTabs(sort, e, tab.SubTabs, tab);
                if (parentTab != null && tab.Category.Length > 0)
                    parentTab.Category += (parentTab.Category.Length == 0 ? "" : ",") + tab.Category;
                list.Add(tab);
            }
            else
            {
                int.TryParse((string)e.Attribute("copyid"), out int copy);
                if (tabs.TryGetValue(copy, out var copied)) list.AddRange(copied);
            }
        }
    }

    /// <summary>TabInfo::Load (:114): the name (0 fails); a feature that is off fails before the rest is read; a symbol with
    /// a '/' is dropped.</summary>
    bool Load(ShopTab tab, XElement e)
    {
        uint.TryParse((string)e.Attribute("name"), out uint name);
        if (name == 0) return false;
        tab.NameId = (int)name;
        if (!featureEnabled((string)e.Attribute("feature") ?? "")) return false;
        tab.Symbol = (string)e.Attribute("symbol") ?? "";
        if (tab.Symbol.Contains('/')) tab.Symbol = "";
        tab.Category = (string)e.Attribute("category") ?? "";
        tab.Priority = Int(e, "priority", 0);
        tab.Static = Int(e, "static", 0);
        tab.Id = Int(e, "id", -1);
        tab.AlwaysOpen = Bool(e, "alwaysOpen");
        return true;
    }

    static bool Bool(XElement e, string attr) => (string)e.Attribute(attr) is { } a && (a == "1" || a.Equals("true", StringComparison.OrdinalIgnoreCase));

    static int Int(XElement e, string attr, int fallback) => int.TryParse((string)e.Attribute(attr), out int v) ? v : fallback;

    /// <summary>GetTabs (:367): the tab list of a category, null when there is none.</summary>
    public IReadOnlyList<ShopTab> GetTabs(int category) => tabs.TryGetValue(category, out var l) ? l : null;

    /// <summary>FindTab (@0x1407cb520, :345) and FindSubTab (@0x1407cb740, :364): the first tab of the category's tree, depth
    /// first, whose id is <paramref name="tabId"/>; null when there is none.</summary>
    public ShopTab FindTab(int category, int tabId)
    {
        var list = GetTabs(category);
        if (list == null) return null;
        foreach (var t in list)
            if (FindSubTab(t, tabId) is { } found) return found;
        return null;
    }

    static ShopTab FindSubTab(ShopTab tab, int tabId)
    {
        if (tab == null) return null;
        if (tab.Id == tabId) return tab;
        foreach (var sub in tab.SubTabs)
            if (FindSubTab(sub, tabId) is { } found) return found;
        return null;
    }

    /// <summary>FUN_140ec1da0 (uimeratmarketcommon.cpp:1307): the sortGender / sortJob flags of the category's tab
    /// <paramref name="tabId"/>; both false for category 0, no tab or a tab that is not a sort tab.</summary>
    public (bool Gender, bool Job) SortFlags(int category, int tabId)
        => category != 0 && FindTab(category, tabId) is { IsSort: true } t ? (t.SortGender, t.SortJob) : (false, false);

    /// <summary>
    /// BuildShopTabs (@0x141348530, unit_141347b10.cpp:255) with no product (FUN_1413487e0, :286): the static tabs of the
    /// category's tree, depth first, each once; a tab that is not static is left out with its sub tabs.
    /// </summary>
    public List<ShopTab> StaticTabs(int category)
    {
        var list = new List<ShopTab>();
        if (GetTabs(category) is { Count: > 0 } tree) AddStatic(list, tree);
        return list;
    }

    /// <summary>BuildShopTabs (@0x141348530, unit_141347b10.cpp:255) preserving each static tab's nesting depth for
    /// BuildCategoryList (uimeratmarketdialog.cpp:3248, unit_141347b10.cpp:335).</summary>
    public List<(ShopTab Tab, int Depth)> StaticTabsWithDepth(int category)
    {
        var list = new List<(ShopTab, int)>();
        var seen = new HashSet<ShopTab>();
        if (GetTabs(category) is { Count: > 0 } tree) AddStaticWithDepth(list, seen, tree, 0);
        return list;
    }

    static void AddStaticWithDepth(List<(ShopTab, int)> list, HashSet<ShopTab> seen, IReadOnlyList<ShopTab> tree, int depth)
    {
        foreach (var tab in tree)
        {
            if (tab == null || tab.Static == 0) continue;
            if (seen.Add(tab)) list.Add((tab, depth));
            if (tab.SubTabs.Count > 0) AddStaticWithDepth(list, seen, tab.SubTabs, depth + 1);
        }
    }

    static void AddStatic(List<ShopTab> list, IReadOnlyList<ShopTab> tree)
    {
        foreach (var tab in tree)
        {
            if (tab == null || tab.Static == 0) continue;
            if (!list.Contains(tab)) list.Add(tab);
            if (tab.SubTabs.Count > 0) AddStatic(list, tab.SubTabs);
        }
    }
}
