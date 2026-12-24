using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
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
/// The global client ships no such table: it fills the same map while it reads the item files (<see cref="BlackMarketItemIds"/>),
/// so there the list arrives some time after the start (<see cref="Collect"/>) and is empty until then.
/// </summary>
public sealed class BlackMarketSearchable
{
    /// <summary>A name, its item id and its search form (FUN_1413fa9b0 of the name, taken once here: the client takes it
    /// per name on every key).</summary>
    public readonly record struct Entry(string Name, int Id, string Form);

    public static readonly BlackMarketSearchable Empty = new(null, _ => "");

    volatile Entry[] entries = Array.Empty<Entry>();
    volatile bool pending, failed;

    /// <summary>The names are still being collected.</summary>
    public bool Pending => pending;
    /// <summary>The collection was stopped by an exception: the list is empty and stays so.</summary>
    public bool Failed => failed;

    public BlackMarketSearchable(XDocument doc, Func<int, string> itemName) => entries = Named(TableIds(doc), itemName);

    BlackMarketSearchable() { }

    /// <summary>
    /// A list without names yet, filled on a thread of its own, below the game's in priority: <paramref name="ids"/> gives the
    /// item ids in the order the client names them (it may read thousands of files), <paramref name="itemName"/> their names.
    /// <paramref name="done"/> is told when it ended, with what stopped it or null; the list stays empty then.
    /// </summary>
    public static BlackMarketSearchable Collect(Func<IEnumerable<int>> ids, Func<int, string> itemName, Action<BlackMarketSearchable, Exception> done)
    {
        var list = new BlackMarketSearchable { pending = true };
        new Thread(() =>
        {
            Exception stopped = null;
            try { list.entries = Named(ids(), itemName); }
            catch (Exception e) { stopped = e; list.failed = true; }   // the search works without the list; an exception here would end the game
            list.pending = false;
            done?.Invoke(list, stopped);
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "black market names" }.Start();
        return list;
    }

    static IEnumerable<int> TableIds(XDocument doc)
    {
        if (doc?.Root is not { } root || root.Name.LocalName != "ms2") yield break;
        foreach (var v in root.Elements("v"))
            yield return (int)(uint.TryParse((string)v.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint n) ? n : 0);
    }

    static Entry[] Named(IEnumerable<int> items, Func<int, string> itemName)
    {
        var ids = new Dictionary<string, int>(NoCase.Instance);
        foreach (int id in items)
        {
            string name = itemName(id);
            if (string.IsNullOrEmpty(name)) continue;
            ids[name] = id;   // the indexer keeps the stored key, as SetAt does
        }
        var entries = new Entry[ids.Count];
        int i = 0;
        foreach (var (name, id) in ids) entries[i++] = new Entry(name, id, JamoSearchText.Of(name));
        Array.Sort(entries, (a, b) => NoCase.Instance.Compare(a.Name, b.Name));
        return entries;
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
