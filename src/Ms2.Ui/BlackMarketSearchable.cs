using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Text;

namespace Ms2.Ui;

/// <summary>
/// CItemDataTable::GetBlackMarketSearchable (commonfiles/itemdatatable.cpp:903): the names the black market's item search
/// offers as it is typed. LoadBlackMarketSearchable (@0x140557050, :499) reads Table/blackMarketSearchableItemID.xml: under
/// its &lt;ms2&gt; root every &lt;v&gt;'s id, named by string table 1 (the item name); an id without a name is skipped.
/// The map is a CRBMap keyed by the name with CStringElementTraitsI: case blind (_wcsicmp in the C locale the client
/// never changes, so only A-Z fold), in that order, and SetAt of a name already held keeps the first spelling and takes
/// the later id.
/// </summary>
public sealed class BlackMarketSearchable
{
    /// <summary>A name, its item id and its search form (FUN_1413fa9b0 of the name, taken once here: the client takes it
    /// per name on every key).</summary>
    public readonly record struct Entry(string Name, int Id, string Form);

    public static readonly BlackMarketSearchable Empty = new(null, _ => "");

    readonly Entry[] entries;

    public BlackMarketSearchable(XDocument doc, Func<int, string> itemName)
    {
        var ids = new Dictionary<string, int>(NoCase.Instance);
        var root = doc?.Root;
        if (root != null && root.Name.LocalName == "ms2")
        {
            foreach (var v in root.Elements("v"))
            {
                uint id = uint.TryParse((string)v.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint n) ? n : 0;
                string name = itemName((int)id);
                if (string.IsNullOrEmpty(name)) continue;
                ids[name] = (int)id;   // the indexer keeps the stored key, as SetAt does
            }
        }
        entries = new Entry[ids.Count];
        int i = 0;
        foreach (var (name, id) in ids) entries[i++] = new Entry(name, id, JamoSearchText.Of(name));
        Array.Sort(entries, (a, b) => NoCase.Instance.Compare(a.Name, b.Name));
    }

    /// <summary>The names in the map's order.</summary>
    public IReadOnlyList<Entry> Entries => entries;

    /// <summary>
    /// UpdateNameCandidates' match (uiblackmarketpage.cpp:557-573): the typed text with its trailing blanks trimmed
    /// (TrimRight) in its search form; when that is not empty, every entry whose form holds it (CStringW::Find, case
    /// sensitive: the client lowers neither side), in the map's order.
    /// </summary>
    public void Match(string typed, List<Entry> into)
    {
        string search = JamoSearchText.Of((typed ?? "").TrimEnd(' ', '\t', '\n', '\v', '\f', '\r'));
        if (search.Length == 0) return;
        foreach (var e in entries)
            if (e.Form.Length > 0 && e.Form.Contains(search, StringComparison.Ordinal)) into.Add(e);
    }

    /// <summary>_wcsicmp in the C locale: A-Z fold to a-z, the rest compares by code unit.</summary>
    sealed class NoCase : IComparer<string>, IEqualityComparer<string>
    {
        public static readonly NoCase Instance = new();

        static char Fold(char c) => c is >= 'A' and <= 'Z' ? (char)(c + 0x20) : c;

        public int Compare(string a, string b)
        {
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
            {
                int d = Fold(a[i]) - Fold(b[i]);
                if (d != 0) return d;
            }
            return a.Length - b.Length;
        }

        public bool Equals(string a, string b) => a.Length == b.Length && Compare(a, b) == 0;

        public int GetHashCode(string s)
        {
            var h = new HashCode();
            foreach (char c in s) h.Add(Fold(c));
            return h.ToHashCode();
        }
    }
}
