using System.Buffers.Binary;
using System.Text;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// The rows of korItemDescription.xml by item id (CStringTable::GetItemDescription, stringtable.cpp:737), kept as one block
/// with an id index: a lookup decodes the one text asked for. The rows are read as FUN_141814750 (:1113) does: each
/// available &lt;key&gt; (IsElementAvailable) by id, a later one replacing an earlier one (SetAt), with FUN_141815650 (:1259)
/// keeping the non-empty tags with "\n" turned into line breaks. With several string languages, the first language that
/// has the row is used (the client loads one language's file). The texts are stored as read; the object words are
/// replaced by <see cref="GameTables.ItemDescription"/> on first use (CDesc::FUN_141813a30, :574).
/// <para>The block is a file of the per-install cache (<see cref="CacheStore"/>, piece "itemdescription"), built at the
/// setup step (<see cref="BuildCache"/>): a session reads it instead of the language files (15.3 MB of XML on the KMS
/// data, 7.5 MB on GMS2), and the block is the table, so nothing is rebuilt from it.</para>
/// </summary>
public sealed class ItemDescriptionTable
{
    /// <summary>ParseItemDesc (stringtable.cpp:1247): the tags kept, with "name" (read first by FUN_141815650), in record order.</summary>
    public static readonly string[] Tags = { "name", "mainDescription", "functionDescription", "tooltipDescription", "guideDescription" };

    public static readonly ItemDescriptionTable Empty = new(Encode(new Dictionary<int, string[]>()));

    // body: int count; int ids[count], ascending; int ends[count], each record's end in the data part; the data part: per
    // record and tag (Tags order) an int byte length (-1: no such tag) and the UTF-8 bytes. Little endian.
    readonly byte[] body;
    readonly int count, dataStart;

    ItemDescriptionTable(byte[] body)
    {
        if (body.Length < 4) throw new InvalidDataException("item descriptions: no row count");
        count = BinaryPrimitives.ReadInt32LittleEndian(body);
        if (count < 0 || (long)count * 8 + 4 > body.Length) throw new InvalidDataException("item descriptions: bad row count");
        dataStart = 4 + count * 8;
        int at = 0, dataLength = body.Length - dataStart;
        for (int i = 0; i < count; i++)
        {
            if (i > 0 && Id(body, i) <= Id(body, i - 1)) throw new InvalidDataException("item descriptions: ids out of order");
            for (int t = 0; t < Tags.Length; t++)
            {
                if (at + 4 > dataLength) throw new InvalidDataException("item descriptions: record cut");
                int n = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(dataStart + at));
                at += 4;
                if (n < -1 || (n > 0 && at + (long)n > dataLength)) throw new InvalidDataException("item descriptions: bad text length");
                if (n > 0) at += n;
            }
            if (End(body, count, i) != at) throw new InvalidDataException("item descriptions: bad record end");
        }
        if (at != dataLength) throw new InvalidDataException("item descriptions: trailing bytes");
        this.body = body;
    }

    static int Id(byte[] b, int i) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4 + i * 4));
    static int End(byte[] b, int count, int i) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4 + count * 4 + i * 4));

    /// <summary>The number of rows.</summary>
    public int Count => count;

    /// <summary>The ids of the rows, ascending.</summary>
    public IEnumerable<int> Ids
    {
        get { for (int i = 0; i < count; i++) yield return Id(body, i); }
    }

    /// <summary>Whether the data has a row for <paramref name="id"/> (a row may have no tag).</summary>
    public bool Has(int id) => IndexOf(id) >= 0;

    /// <summary>The text of tag <paramref name="tag"/> (an index of <see cref="Tags"/>) in the row of <paramref name="id"/>, as
    /// read (object words not replaced); null without such a row or tag.</summary>
    public string Text(int id, int tag)
    {
        if ((uint)tag >= (uint)Tags.Length) return null;
        int i = IndexOf(id);
        if (i < 0) return null;
        int at = dataStart + (i == 0 ? 0 : End(body, count, i - 1));
        for (int t = 0; ; t++)
        {
            int n = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(at));
            at += 4;
            if (t == tag) return n < 0 ? null : Encoding.UTF8.GetString(body, at, n);
            if (n > 0) at += n;
        }
    }

    int IndexOf(int id)
    {
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1, v = Id(body, mid);
            if (v == id) return mid;
            if (v < id) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    /// <summary>The table read from the data's description files of <paramref name="languages"/> (the cache's reference).</summary>
    public static ItemDescriptionTable Parse(PackSet packs, IReadOnlyList<string> languages)
    {
        var built = new Dictionary<int, string[]>();
        if (packs != null)
            foreach (var lang in languages)
            {
                string entry = $"string/{lang}/koritemdescription.xml";
                if (!packs.Exists("Xml", entry)) continue;
                var file = new Dictionary<int, string[]>();
                foreach (var r in XmlRows.Elements(packs.Read("Xml", entry), "key", rootChildren: true))    // Root.Elements("key"), streamed
                {
                    if (!FeatureElements.IsAvailable(packs, r.GetAttribute("locale") ?? "", r.GetAttribute("feature") ?? "")) continue;
                    var desc = new string[Tags.Length];
                    for (int t = 0; t < Tags.Length; t++)
                        if (r.GetAttribute(Tags[t]) is { Length: > 0 } v) desc[t] = v.Replace("\\n", "\n");
                    file[ReservedWords.Atoi(r.GetAttribute("id") ?? "")] = desc;
                }
                foreach (var (k, v) in file) built.TryAdd(k, v);
            }
        return new ItemDescriptionTable(Encode(built));
    }

    /// <summary>A table of the given rows (per id the texts in <see cref="Tags"/> order, null for a missing tag), for the tests.</summary>
    internal static ItemDescriptionTable Of(Dictionary<int, string[]> rows) => new(Encode(rows));

    static byte[] Encode(Dictionary<int, string[]> rows)
    {
        var ids = rows.Keys.ToArray();
        Array.Sort(ids);
        int data = 0;
        foreach (var id in ids)
            foreach (var s in rows[id]) data += 4 + (s == null ? 0 : Encoding.UTF8.GetByteCount(s));
        var b = new byte[4 + ids.Length * 8 + data];
        BinaryPrimitives.WriteInt32LittleEndian(b, ids.Length);
        int start = 4 + ids.Length * 8, at = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4 + i * 4), ids[i]);
            foreach (var s in rows[ids[i]])
            {
                int n = s == null ? -1 : Encoding.UTF8.GetBytes(s, 0, s.Length, b, start + at + 4);
                BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(start + at), n);
                at += 4 + Math.Max(n, 0);
            }
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4 + ids.Length * 4 + i * 4), at);
        }
        return b;
    }

    /// <summary>The first difference of two tables, null when they have the same rows and texts.</summary>
    public static string FirstDifference(ItemDescriptionTable a, ItemDescriptionTable b)
    {
        if (a.count != b.count) return $"rows {a.count} against {b.count}";
        for (int i = 0; i < a.count; i++)
        {
            int id = Id(a.body, i);
            if (Id(b.body, i) != id) return $"row {i}: id {id} against {Id(b.body, i)}";
            for (int t = 0; t < Tags.Length; t++)
                if (a.Text(id, t) != b.Text(id, t)) return $"item {id} {Tags[t]}";
        }
        return null;
    }

    const string CachePiece = "itemdescription";

    static string CacheConfig(PackSet packs, IReadOnlyList<string> languages) =>
        $"{string.Join(",", languages)}|{LobbyFeatures.Stamp(packs)}|{LobbyFeatures.LocaleOf(packs)}";   // the feature filter reads both

    static string CacheBuild => CacheStore.Build(typeof(ItemDescriptionTable).Assembly, typeof(XmlRows).Assembly);

    /// <summary>The table of <paramref name="languages"/> from the install's cache file, or parsed (and the file written) when
    /// it has none; parsed without a store (<see cref="CacheStore.Of"/>).</summary>
    public static ItemDescriptionTable Load(PackSet packs, IReadOnlyList<string> languages)
    {
        var store = CacheStore.Of?.Invoke(packs);
        if (store == null) return Parse(packs, languages);
        var t = store.Get(CachePiece, CacheConfig(packs, languages), CacheBuild, () => Parse(packs, languages),
            x => x.body, b => new ItemDescriptionTable(b), FirstDifference, out var outcome);
        CacheStore.Logged?.Invoke(outcome);
        return t;
    }

    /// <summary>Writes the cache file of <paramref name="languages"/>' table when it is missing (the setup step); true when written.</summary>
    public static bool BuildCache(PackSet packs, IReadOnlyList<string> languages, CacheStore cache) =>
        cache.Ensure(CachePiece, CacheConfig(packs, languages), CacheBuild, () => Parse(packs, languages), x => x.body);
}
