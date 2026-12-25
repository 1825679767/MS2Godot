using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ms2.Formats.Pack;

/// <summary>
/// The asset-web catalog (Resource/asset-web-metadata.m2d, N-Triples): resolves the <c>urn:llid:&lt;id&gt;</c> asset ids
/// used by flat models (NifAsset, ...) to an archive and entry, e.g. "/Model/Map/Tria/Cube/x.nif" ->
/// ("Resource/Model/Map", "tria/cube/x.nif").
/// The two files (llid.nt, relpath.nt: about 30 MB of text, 83k llids in the KMS data) are read once a session, their lines
/// taken straight from the bytes; only the paths are kept.
/// </summary>
public sealed class AssetIndex
{
    public const string Archive = "Resource/asset-web-metadata";

    // The catalog is the same for every field of a pack set, so it is read once per pack set. The pack set holds the
    // cache, so it never outlives the pack set; the index itself holds no reference to it.
    static readonly PackCache<Lazy<AssetIndex>> cache = new();

    /// <summary>The catalog of a pack set, read on first use and shared afterwards (safe to call from any thread).</summary>
    public static AssetIndex For(PackSet packs) => cache.GetValue(packs, p => new Lazy<AssetIndex>(() => new AssetIndex(p))).Value;

    /// <summary>Reads the catalog in the background so a later <see cref="For"/> finds it ready.</summary>
    public static void Prefetch(PackSet packs) => System.Threading.Tasks.Task.Run(() => { try { For(packs); } catch { } });

    readonly Table table;

    public AssetIndex(PackSet packs)
    {
        // each file fills its own table, so the two are read side by side
        var paths = System.Threading.Tasks.Task.Run(() => PathsOf(packs.Read(Archive, "relpath.nt")));
        var uuids = UuidsOf(packs.Read(Archive, "llid.nt"));
        table = new Table(uuids, paths.GetAwaiter().GetResult());
    }

    /// <summary>The catalog of the two files' bytes (tests).</summary>
    internal AssetIndex(byte[] llidNt, byte[] relpathNt) => table = new Table(UuidsOf(llidNt), PathsOf(relpathNt));

    /// <summary>How many llids resolve.</summary>
    internal int Count => table.Count;

    /// <summary>An id of the catalog: its 16 bytes in the 36-character GUID form (so case does not matter), else its text
    /// (no id of the KMS or GMS2 data).</summary>
    readonly record struct Id(Guid Guid, string Other)
    {
        public static Id Of(ReadOnlySpan<byte> text) =>
            text.Length == 36 && Utf8Parser.TryParse(text, out Guid g, out int used, 'D') && used == 36 ? new(g, null) : new(default, Encoding.UTF8.GetString(text).ToUpperInvariant());

        public static Id Of(string text) =>
            text.Length == 36 && Guid.TryParseExact(text, "D", out var g) ? new(g, null) : new(default, text.ToUpperInvariant());
    }

    /// <summary>The paths of relpath.nt, one after the other, and each uuid's place in them.</summary>
    sealed record Paths(Dictionary<Id, (int At, int Length)> Rows, byte[] Text);

    static Paths PathsOf(byte[] relpathNt)
    {
        var rows = new Dictionary<Id, (int, int)>(relpathNt.Length / 180);
        var text = new byte[relpathNt.Length / 2];
        int used = 0;
        foreach (var line in new Lines(relpathNt))
        {
            if (!rows.TryAdd(Id.Of(line.Uuid), (used, line.Value.Length))) continue;    // the first path of a uuid stays
            if (used + line.Value.Length > text.Length) Array.Resize(ref text, Math.Max(text.Length * 2, used + line.Value.Length));
            line.Value.CopyTo(text.AsSpan(used));
            used += line.Value.Length;
        }
        Array.Resize(ref text, used);
        return new(rows, text);
    }

    static Dictionary<Id, Id> UuidsOf(byte[] llidNt)
    {
        var uuids = new Dictionary<Id, Id>(llidNt.Length / 180);
        foreach (var line in new Lines(llidNt)) uuids.TryAdd(Id.Of(line.Value), Id.Of(line.Uuid));   // the first uuid of an llid stays
        return uuids;
    }

    /// <summary>The llids that resolve, each with its path (an llid whose uuid has no path resolves to nothing, so it is left out).</summary>
    sealed class Table
    {
        readonly Dictionary<Id, (int At, int Length)> rows;
        readonly byte[] text;

        public Table(Dictionary<Id, Id> uuids, Paths paths)
        {
            text = paths.Text;
            rows = new(Math.Min(uuids.Count, paths.Rows.Count));
            foreach (var (llid, uuid) in uuids)
                if (paths.Rows.TryGetValue(uuid, out var at)) rows.Add(llid, at);
        }

        public int Count => rows.Count;

        public string Find(string llid) => rows.TryGetValue(Id.Of(llid), out var r) ? Encoding.UTF8.GetString(text, r.At, r.Length) : null;
    }

    /// <summary>The lines of a file that name an id: "&lt;urn:uuid:ID&gt; &lt;.../llid|relpath&gt; "value" ...": the id, then a predicate ending in
    /// /llid or /relpath, then the value. Other lines are passed over.</summary>
    internal ref struct Lines(ReadOnlySpan<byte> file)
    {
        ReadOnlySpan<byte> rest = file;

        public ReadOnlySpan<byte> Uuid { get; private set; }
        public ReadOnlySpan<byte> Value { get; private set; }
        public readonly Lines Current => this;
        public readonly Lines GetEnumerator() => this;

        public bool MoveNext()
        {
            while (rest.Length > 0)
            {
                int end = rest.IndexOfAny((byte)'\n', (byte)'\r');
                var line = end < 0 ? rest : rest[..end];
                rest = end < 0 ? default : rest[(end + 1)..];
                if (Parse(line)) return true;
            }
            return false;
        }

        bool Parse(ReadOnlySpan<byte> l)
        {
            var head = "<urn:uuid:"u8;
            if (!l.StartsWith(head)) return false;
            l = l[head.Length..];
            int i = 0;
            while (i < l.Length && (char.IsAsciiHexDigit((char)l[i]) || l[i] == '-')) i++;
            if (i == 0 || i >= l.Length || l[i] != '>') return false;
            var uuid = l[..i];
            if (!Next(ref l, i + 1, (byte)'<')) return false;
            int close = l.IndexOf((byte)'>');
            if (close < 0 || !(l[..close].EndsWith("/llid"u8) || l[..close].EndsWith("/relpath"u8))) return false;
            if (!Next(ref l, close + 1, (byte)'"')) return false;
            int quote = l.IndexOf((byte)'"');
            if (quote < 0) return false;
            Uuid = uuid;
            Value = l[..quote];
            return true;
        }

        /// <summary>Past the white space at <paramref name="at"/> (at least one) and the <paramref name="open"/> after it.</summary>
        static bool Next(ref ReadOnlySpan<byte> l, int at, byte open)
        {
            int i = at;
            while (i < l.Length && (l[i] == ' ' || l[i] is >= 9 and <= 13)) i++;
            if (i == at || i >= l.Length || l[i] != open) return false;
            l = l[(i + 1)..];
            return true;
        }
    }

    /// <summary>"/Model/Map/Tria/Cube/x.nif" for "urn:llid:085d045d-..." (or the bare id), or null.</summary>
    public string RelPath(string llid)
    {
        if (string.IsNullOrEmpty(llid)) return null;
        if (llid.StartsWith("urn:llid:", StringComparison.OrdinalIgnoreCase)) llid = llid[9..];
        return table.Find(llid);
    }

    /// <summary>Splits a catalog path into (archive relative to Data, entry): the first two folders name the archive.</summary>
    public static (string archive, string entry) Split(string relPath)
    {
        var parts = relPath.TrimStart('/').Split('/', 3);
        if (parts.Length < 3) return (null, null);
        return ($"Resource/{parts[0]}/{parts[1]}", parts[2].ToLowerInvariant());
    }

    public (string archive, string entry) Resolve(string llid)
    {
        var p = RelPath(llid);
        return p == null ? (null, null) : Split(p);
    }
}
