using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// The cube palette's menus, sort orders and category tabs, UGCCubeCategoryTable::LoadMenus
/// (commonfiles/ugccubecategorytable.cpp:224-283): Xml.m2d : table/cubecategory.xml, &lt;ms2&gt; with
/// <list type="bullet">
/// <item>&lt;menus&gt;&lt;menu name category filter delegator&gt;: every available one (IsElementAvailable) in file order,
/// name 0, category 0, filter 0 and delegator 1 when missing. SortMenus only runs when a box menu is added or removed
/// (<see cref="AddMenu"/>, <see cref="AddMenuById"/>, <see cref="RemoveMenu"/>; the ConstructShowItem game event).</item>
/// <item>&lt;sort&gt;&lt;sort name order&gt;: every one, no availability check.</item>
/// <item>&lt;category&gt;: the n-th one (from 1) holds the tabs of the menu whose category is n (GetTabs(n)); its available
/// &lt;tab name category delegator&gt; children (ReadTab, delegator 1 and category 0 when missing) are the main tabs, and their
/// available children the sub tabs (ReadTabChildren, :313-330). A sub tab's category goes to the owned-item set
/// (<see cref="HasAnyField"/>) when its menu's or its own delegator is 0; the children are only read when a menu has that
/// category.</item>
/// </list>
/// Names are string table 0x32 ids (stringugccubecategory), kept as ids here.
/// </summary>
public sealed class CubeCategoryTable
{
    public const string File = "cubecategory.xml";

    /// <summary>Unk_CubeNewTag as a menu (MenuInfo): m_strName as the string table 0x32 id <paramref name="Name"/>, or the
    /// name itself (<paramref name="Text"/>) for a menu <see cref="AddMenu"/> made; m_nOrder (<paramref name="Order"/>) is 0 for
    /// the file's menus (MenuInfo ctor, ugccubecategorytable.cpp:81).</summary>
    public sealed record Menu(int Name, int Category, int Filter, int Delegator, int Order = 0, string Text = null);
    /// <summary>Unk_CubeNewTag as a sort.</summary>
    public sealed record Sort(int Name, int Order);
    /// <summary>Unk_CubeNewTag as a tab: name, category, delegator and m_children.</summary>
    public sealed class Tab
    {
        public int Name { get; init; }
        public int Category { get; init; }
        public int Delegator { get; init; } = 1;
        public List<Tab> Children { get; } = new();
    }

    readonly List<Menu> menus = new();
    readonly List<Sort> sorts = new();
    readonly Dictionary<int, List<Tab>> tabs = new();
    readonly HashSet<int> tabCategories = new();
    readonly Func<XElement, bool> available;

    /// <param name="available">IsElementAvailable (locale and feature).</param>
    public CubeCategoryTable(PackSet packs, Func<XElement, bool> available)
    {
        this.available = available ?? (_ => true);
        if (HousingTable.EntryOf(packs, File) is { } e) Load(PackXml.Parse(packs.Read("Xml", e)));
    }

    /// <summary>The table from the xml itself (tests).</summary>
    public CubeCategoryTable(XDocument doc, Func<XElement, bool> available = null)
    {
        this.available = available ?? (_ => true);
        Load(doc);
    }

    /// <summary>GetMenus.</summary>
    public IReadOnlyList<Menu> Menus => menus;
    /// <summary>GetSorts.</summary>
    public IReadOnlyList<Sort> Sorts => sorts;

    /// <summary>GetTabs(category): the main tabs, null when the file has no such &lt;category&gt;.</summary>
    public IReadOnlyList<Tab> GetTabs(int category) => tabs.TryGetValue(category, out var t) ? t : null;

    /// <summary>FindMenu(category): the first menu with that category.</summary>
    public Menu FindMenu(int category)
    {
        foreach (var m in menus) if (m.Category == category) return m;
        return null;
    }

    /// <summary>HasAnyField (@0x140886a40): any of the tags is in m_tabCategories.</summary>
    public bool HasAnyField(IReadOnlyList<int> fields)
    {
        if (fields == null) return false;
        for (int i = 0; i < fields.Count; i++) if (tabCategories.Contains(fields[i])) return true;
        return false;
    }

    /// <summary>AddMenuById (@0x140886790, :176-179): <see cref="AddMenu"/> with the name of string table 0x32 id
    /// <paramref name="nameId"/>.</summary>
    public int AddMenuById(int nameId, int order) => Add(nameId, null, order);

    /// <summary>AddMenu (@0x1408867f0, :182-193): a menu with the next category, the next filter, delegator 0, the name and the
    /// order (the next order when 0); the menus are sorted again. Returns the new filter, the box id.</summary>
    public int AddMenu(string name, int order) => Add(0, name ?? "", order);

    int Add(int nameId, string text, int order)
    {
        var menu = new Menu(nameId, Next(m => m.Category), Next(m => m.Filter), 0, order == 0 ? Next(m => m.Order) : order, text);
        menus.Add(menu);
        SortMenus();
        return menu.Filter;
    }

    /// <summary>RemoveMenu (@0x140886920, :196-209): the first menu with the filter goes and the menus are sorted again.</summary>
    public void RemoveMenu(int filter)
    {
        for (int i = 0; i < menus.Count; i++)
            if (menus[i].Filter == filter)
            {
                menus.RemoveAt(i);
                SortMenus();
                return;
            }
    }

    /// <summary>NextCategory / NextOrder / NextFilter (@0x1408876a0, @0x1408877a0, @0x1408878a0): the largest value (unsigned,
    /// from 0) plus 1.</summary>
    int Next(Func<Menu, int> value)
    {
        uint max = 0;
        foreach (var m in menus) max = Math.Max(max, (uint)value(m));
        return (int)(max + 1);
    }

    /// <summary>SortMenus (@0x1408879a0): the menus with a filter above 0x65 first, by order (a CRBMap: a second menu of the same
    /// order replaces the first, which leaves the list), then the others in their order.</summary>
    void SortMenus()
    {
        var kept = new List<Menu>();
        var sorted = new SortedDictionary<uint, Menu>();
        foreach (var m in menus)
            if (m.Filter <= 0x65) kept.Add(m);
            else sorted[(uint)m.Order] = m;
        menus.Clear();
        menus.AddRange(sorted.Values);
        menus.AddRange(kept);
    }

    void Load(XDocument doc)
    {
        if (doc?.Root is not { Name.LocalName: "ms2" } root) return;
        if (root.Element("menus") is { } ms)
            foreach (var m in ms.Elements("menu"))
                if (available(m))
                    menus.Add(new Menu(Num(m, "name", 0), Num(m, "category", 0), Num(m, "filter", 0), Num(m, "delegator", 1)));
        if (root.Element("sort") is { } ss)
            foreach (var s in ss.Elements("sort"))
                sorts.Add(new Sort(Num(s, "name", 0), Num(s, "order", 0)));
        int index = 0;
        foreach (var c in root.Elements("category"))
        {
            index++;
            var list = new List<Tab>();
            foreach (var t in c.Elements("tab"))
            {
                if (ReadTab(t) is not { } tab) continue;
                list.Add(tab);
                ReadChildren(index, t, tab);
            }
            tabs[index] = list;
        }
    }

    void ReadChildren(int category, XElement e, Tab parent)
    {
        if (FindMenu(category) is not { } menu) return;
        foreach (var t in e.Elements("tab"))
        {
            if (ReadTab(t) is not { } child) continue;
            parent.Children.Add(child);
            ReadChildren(category, t, child);
            if (menu.Delegator == 0 || child.Delegator == 0) tabCategories.Add(child.Category);
        }
    }

    Tab ReadTab(XElement e) => !available(e) ? null
        : new Tab { Name = Num(e, "name", 0), Delegator = Num(e, "delegator", 1), Category = Num(e, "category", 0) };

    /// <summary>XmlGetAttr: a missing attribute keeps the default, a present one is read with atoi.</summary>
    static int Num(XElement e, string a, int keep) => (string)e.Attribute(a) is { } s ? HousingTable.Atoi(s) : keep;
}
