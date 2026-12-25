using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;

namespace Ms2.Formats.Text;

/// <summary>
/// The rows of a table that is spread over several files, each &lt;ms2&gt; with its rows under it, by number. The files are read side
/// by side once, which finds where each row stands; a row's element is made from its part of its file when it is asked for. The bytes
/// of a file are kept while the collector leaves them and read from the pack again after that.
/// </summary>
public sealed class RowFiles
{
    readonly Dictionary<uint, Row> rows = new();

    // a row's text in its file; the listed row itself from a file whose text can not be cut (none in the client's data);
    // Before: the row of the same number that this one follows
    sealed record Row(OneFile File, int Start, int Length, TableXml.Node Listed) { public Row Before; }

    sealed class OneFile(PackSet packs, string entry)
    {
        readonly WeakReference<byte[]> held = new(null);

        public byte[] Bytes()
        {
            if (held.TryGetTarget(out var bytes)) return bytes;
            held.SetTarget(bytes = packs.Read("Xml", entry));
            return bytes;
        }
    }

    /// <param name="files">The Xml archive's entries, in the order the client takes them: a later row of a number replaces an earlier one.
    /// A file that does not parse is passed over.</param>
    public RowFiles(PackSet packs, IReadOnlyList<string> files, string element, string id = "id")
    {
        var tables = new List<(uint Id, Row Row)>[files.Count];
        Parallel.For(0, tables.Length, i =>
        {
            try { tables[i] = Rows(new OneFile(packs, files[i]), element, id); }
            catch (Exception bad) when (TableXml.Unreadable(bad)) { }
        });
        foreach (var table in tables)
            if (table != null)
                foreach (var (n, row) in table)
                {
                    row.Before = rows.GetValueOrDefault(n);
                    rows[n] = row;
                }
    }

    static List<(uint Id, Row Row)> Rows(OneFile file, string element, string id)
    {
        var list = new List<(uint, Row)>();
        var table = TableXml.Read(file.Bytes());
        bool listed = false;
        if (table.Root.Is("ms2"))
            foreach (var e in table.Root.Elements(element))
            {
                var (start, length) = table.RowText(e);
                listed |= length == 0;
                list.Add((Number(e[id]), length == 0 ? new Row(null, 0, 0, e) : new Row(file, start, length, default)));
            }
        if (listed) table.Keep(); else table.Dispose();
        return list;
    }

    // atoi: leading spaces, a sign, the digits
    static uint Number(string s)
    {
        s = (s ?? "").TrimStart();
        int end = s.Length > 0 && s[0] is '-' or '+' ? 1 : 0;
        while (end < s.Length && s[end] is >= '0' and <= '9') end++;
        return long.TryParse(s.AsSpan(0, end), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n) ? (uint)n : 0;
    }

    /// <summary>The rows' numbers, in no order.</summary>
    public IReadOnlyCollection<uint> Ids => rows.Keys;

    public bool Has(uint id) => rows.ContainsKey(id);

    /// <summary>The element of row <paramref name="id"/>, made anew; null without the row.</summary>
    public XElement Element(uint id) => rows.TryGetValue(id, out var row) ? Element(row) : null;

    /// <summary>Every row of the number, the last one first (a table that drops some rows takes the last one it keeps).</summary>
    public IEnumerable<XElement> Elements(uint id)
    {
        for (var row = rows.GetValueOrDefault(id); row != null; row = row.Before) yield return Element(row);
    }

    static XElement Element(Row row)
    {
        if (row.File == null) return row.Listed.ToXElement();
        using var x = TableXml.Read(row.File.Bytes().AsSpan(row.Start, row.Length).ToArray());
        return x.Root.ToXElement();
    }
}
