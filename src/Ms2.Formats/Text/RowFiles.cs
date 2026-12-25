using System.Globalization;
using System.Text;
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

    /// <summary>How many files had to be listed to find their rows (none of the client's data).</summary>
    internal int Listed => listedFiles;
    int listedFiles;

    List<(uint Id, Row Row)> Rows(OneFile file, string element, string id)
    {
        var list = new List<(uint, Row)>();
        var bytes = file.Bytes();
        if (Cut(bytes, element, id, list, file)) return list;
        list.Clear();
        Interlocked.Increment(ref listedFiles);
        var table = TableXml.Read(bytes);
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

    /// <summary>
    /// The places of the rows without listing what is in them: the client's row files are &lt;ms2&gt; with nothing but
    /// &lt;element id="n" ...&gt; ... &lt;/element&gt; after each other, and no '&lt;' stands in an attribute or a text of XML, so a row
    /// ends at the first end tag of its name. A fifth of the time of the list for the largest npc file. False for a file of any
    /// other form (a comment, a row inside a row, one without an end tag, another element or a text between, another encoding),
    /// which is then listed. What is wrong inside a row is seen when it is read.
    /// </summary>
    static bool Cut(ReadOnlySpan<byte> text, string element, string id, List<(uint, Row)> list, OneFile file)
    {
        static int Skip(ReadOnlySpan<byte> t, int at)
        {
            while (at < t.Length && t[at] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') at++;
            return at;
        }
        if (text.IndexOf("<!"u8) >= 0) return false;
        int at = text.StartsWith("\uFEFF"u8) ? 3 : 0;
        if (text[at..].StartsWith("<?xml "u8))
        {
            int end = text[at..].IndexOf("?>"u8);
            if (end < 0) return false;
            string head = Encoding.Latin1.GetString(text.Slice(at, end));
            if (head.Contains("encoding", StringComparison.OrdinalIgnoreCase) && !head.Contains("\"utf-8\"", StringComparison.OrdinalIgnoreCase)) return false;
            at += end + 2;
        }
        at = Skip(text, at);
        if (!text[at..].StartsWith("<ms2>"u8)) return false;
        at = Skip(text, at + 5);
        byte[] open = Encoding.UTF8.GetBytes($"<{element} {id}=\""), again = Encoding.UTF8.GetBytes("<" + element), close = Encoding.UTF8.GetBytes($"</{element}>");
        while (text[at..].StartsWith(open))
        {
            var rest = text[at..];
            int length = rest.IndexOf(close) + close.Length, value = rest[open.Length..].IndexOf((byte)'"');
            if (length < close.Length || value < 0) return false;
            var number = rest.Slice(open.Length, value);
            if (number.Contains((byte)'&') || rest[again.Length..length].IndexOf(again) >= 0) return false;
            list.Add((Number(Encoding.UTF8.GetString(number)), new Row(file, at, length, default)));
            at = Skip(text, at + length);
        }
        return text[at..].StartsWith("</ms2>"u8) && Skip(text, at + 6) == text.Length;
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

    /// <summary>The element of row <paramref name="id"/>, made anew; null without the row, or when it can not be read (the archive
    /// changed under the running game).</summary>
    public XElement Element(uint id) => rows.TryGetValue(id, out var row) ? Element(row) : null;

    /// <summary>Every row of the number, the last one first (a table that drops some rows takes the last one it keeps).</summary>
    public IEnumerable<XElement> Elements(uint id)
    {
        for (var row = rows.GetValueOrDefault(id); row != null; row = row.Before)
            if (Element(row) is { } e) yield return e;
    }

    /// <summary>The first thing <paramref name="make"/> gives for a row of the number, the last row first; null without one. The
    /// node is good for the call only.</summary>
    public T First<T>(uint id, Func<TableXml.Node, T> make) where T : class
    {
        for (var row = rows.GetValueOrDefault(id); row != null; row = row.Before)
        {
            using var x = Open(row, out var node);
            if (node.Exists && make(node) is { } made) return made;
        }
        return null;
    }

    static XElement Element(Row row)
    {
        using var x = Open(row, out var node);
        return node.ToXElement();
    }

    static TableXml Open(Row row, out TableXml.Node node)
    {
        node = row.Listed;
        if (row.File == null) return null;
        try
        {
            var x = TableXml.Read(row.File.Bytes().AsSpan(row.Start, row.Length).ToArray());
            node = x.Root;
            return x;
        }
        catch (Exception bad) when (TableXml.Unreadable(bad) || bad is ArgumentOutOfRangeException) { return null; }
    }
}
