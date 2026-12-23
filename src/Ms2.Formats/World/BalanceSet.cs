using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Ms2.Formats.World;

/// <summary>The sections of a <see cref="BalanceSet"/>, the same numbers as in the server. The fields of a row in their order; two
/// numbers in a key are first * 1000 + second.</summary>
public enum BalanceSection : byte
{
    /// <summary>level: experience to the next level</summary>
    NextExp = 2,
    /// <summary>pet level: experience per rarity from 1</summary>
    PetExp = 3,
    /// <summary>pet item level: evolution points per rarity from 1</summary>
    PetEvolution = 4,
    /// <summary>gem: next gem, each ingredient's count</summary>
    Gemstone = 5,
    /// <summary>lapenshard: lapenshards needed, mesos, then each ingredient's tag and count</summary>
    Lapenshard = 6,
    /// <summary>recipe: level, mastery, mesos, mastery reward, high and normal rate limits, count and amounts of the ingredients,
    /// count and amounts of the rewards</summary>
    Recipe = 7,
    /// <summary>premium goods: hours, price, sale price, red merets only, buy limit (-1: the server has none)</summary>
    VipGoods = 9,
    /// <summary>dungeon room: rewards, sub rewards, experience, experience rate (float bits), mesos, seconds, users from and to, gear
    /// score, level, revivals, cooldown value</summary>
    Dungeon = 10,
    /// <summary>guild skill and level: guild level, price, upgrade price, minutes, cooldown minutes</summary>
    GuildBuff = 11,
    /// <summary>guild house rank and theme: guild level, upgrade price, theme price</summary>
    GuildHouse = 12,
    /// <summary>guild npc type and level: guild level, house level, upgrade price</summary>
    GuildNpc = 13,
    /// <summary>guild level: experience, funds at most, donations at most</summary>
    GuildProperty = 14,
    /// <summary>multicontrol type (3: an equipment's sell price by rarity, 5: a quest's mesos by quest type) and key: factor (float
    /// bits)</summary>
    Factor = 15,
}

/// <summary>
/// The numbers a server uses where the client shows its own data files' (docs/server-extensions.md, BalanceTables): constants by
/// their key in table/constants.xml, auto action prices, and rows of numbers per table. Immutable.
///
/// The bytes: u8 version 1; count, then key and value text per constant; count, then per section u8 id, row count and the rows. A row
/// is its key, its field count and the fields. Counts are varints, keys and fields zigzag varints, a text its byte count and UTF-8.
/// Sections this client does not know are skipped, and the fields after the ones it reads. A constant or a row with a number the client
/// cannot hold is left out (<see cref="BalanceRules"/>).
/// </summary>
public sealed class BalanceSet
{
    public const byte Version = 1;
    /// <summary>The largest set taken, as sent and unpacked.</summary>
    public const int MaxDeflated = 256 * 1024, MaxRaw = 1024 * 1024;
    const int MaxRows = 10000, MaxFields = 64, MaxTexts = 2000, MaxText = 200, MaxSections = 64;
    const string AutoActionPrefix = "autoaction/", CountPrefix = "count/";

    static readonly IReadOnlyDictionary<long, long[]> NoRows = new Dictionary<long, long[]>();

    /// <summary>No server numbers: every table shows its own.</summary>
    public static readonly BalanceSet Empty = new(new(StringComparer.OrdinalIgnoreCase), new(), new(), new());

    readonly Dictionary<string, string> constants;
    readonly List<(string List, int Count)> counts;
    readonly Dictionary<(string, int), long[]> autoActions;
    readonly Dictionary<BalanceSection, IReadOnlyDictionary<long, long[]>> sections;

    BalanceSet(Dictionary<string, string> constants, List<(string List, int Count)> counts, Dictionary<(string, int), long[]> autoActions,
        Dictionary<BalanceSection, IReadOnlyDictionary<long, long[]>> sections)
    {
        this.constants = constants;
        this.counts = counts;
        this.autoActions = autoActions;
        this.sections = sections;
    }

    readonly ConcurrentDictionary<string, (int Sent, int Differ)> compared = new();

    /// <summary>For the log: per table made with this set so far, how many of the client's rows the server sent and how many of these
    /// have other numbers.</summary>
    public IReadOnlyDictionary<string, (int Sent, int Differ)> Compared => compared;

    /// <summary>Notes a table for <see cref="Compared"/>: per row of the client whether the server sent it, the client's and the one in use.</summary>
    public void Compare<T>(string table, IEnumerable<(bool Sent, T Own, T InUse)> rows)
    {
        if (IsEmpty) return;
        int sent = 0, differ = 0;
        foreach (var (has, own, inUse) in rows)
        {
            if (!has) continue;
            sent++;
            if (!EqualityComparer<T>.Default.Equals(own, inUse)) differ++;
        }
        compared[table] = (sent, differ);
    }

    public bool IsEmpty => constants.Count == 0 && counts.Count == 0 && autoActions.Count == 0 && sections.Count == 0;

    /// <summary>The server's constants by key (any case), each a number.</summary>
    public IReadOnlyDictionary<string, string> Constants => constants;

    /// <summary>True for a constant the server says it has none of: one of a numbered list (MesoMarketProductUnit0, 1, ...) at or past
    /// the server's count of that list.</summary>
    public bool IsPastCount(string key)
    {
        foreach (var (list, count) in counts)
            if (key.StartsWith(list, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(key.AsSpan(list.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i >= count) return true;
        return false;
    }

    /// <summary>The rows of a section by key; empty when the server sent none.</summary>
    public IReadOnlyDictionary<long, long[]> Section(BalanceSection id) => sections.GetValueOrDefault(id, NoRows);

    /// <summary>The row of a section, null without one or when it has fewer than <paramref name="fields"/> numbers.</summary>
    public long[] Row(BalanceSection id, long key, int fields) =>
        Section(id).TryGetValue(key, out var row) && row.Length >= fields ? row : null;

    /// <summary>The factor of a multicontrol type and key: the server's, else <paramref name="own"/>.</summary>
    public float Factor(int type, int key, float own) =>
        Row(BalanceSection.Factor, Pair(type, key), 1) is { } row ? BitConverter.Int32BitsToSingle((int)row[0]) : own;

    /// <summary>The key of a row found by two numbers.</summary>
    public static long Pair(int first, int second) => first * 1000L + second;

    /// <summary>An auto action package's minutes, merets and mesos; null when the server sent none.</summary>
    public long[] AutoAction(string content, int id) => autoActions.GetValueOrDefault((content, id));

    /// <summary>
    /// A table with the server's rows laid over its own: <paramref name="patch"/> gives the row with the server's numbers, or the row
    /// itself when nothing differs. Rows only the server has are left out (the client has no name, icon or model for them), and
    /// <paramref name="own"/> comes back when no row differs.
    /// </summary>
    public IReadOnlyDictionary<TKey, T> Over<TKey, T>(IReadOnlyDictionary<TKey, T> own, BalanceSection id, Func<TKey, long> key, int fields,
        Func<T, long[], T> patch) where T : class
    {
        if (Section(id).Count == 0) return own;
        Dictionary<TKey, T> changed = null;
        foreach (var (k, row) in own)
        {
            if (Row(id, key(k), fields) is not { } numbers) continue;
            var now = patch(row, numbers);
            if (ReferenceEquals(now, row)) continue;
            (changed ??= new(own))[k] = now;
        }
        var inUse = changed ?? own;
        Compare(id.ToString(), own.Select(r => (Row(id, key(r.Key), fields) != null, r.Value, inUse[r.Key])));
        return inUse;
    }

    /// <summary>A server's answer: unpacked, checked against <paramref name="hash"/> and read. Throws InvalidDataException for anything
    /// that is not that set.</summary>
    public static BalanceSet Unpack(ReadOnlySpan<byte> hash, int rawSize, byte[] deflated) =>
        Read(Inflate(hash, rawSize, deflated));

    /// <summary>The raw bytes of a server's answer, checked against its size and <paramref name="hash"/>.</summary>
    public static byte[] Inflate(ReadOnlySpan<byte> hash, int rawSize, byte[] deflated)
    {
        if (deflated.Length > MaxDeflated || rawSize is <= 0 or > MaxRaw)
            throw new InvalidDataException($"a balance set of {rawSize} bytes, {deflated.Length} packed");
        var raw = new byte[rawSize];
        using var inflate = new DeflateStream(new MemoryStream(deflated), CompressionMode.Decompress);
        int got = inflate.ReadAtLeast(raw, rawSize, throwOnEndOfStream: false);
        if (got != rawSize || inflate.ReadByte() >= 0) throw new InvalidDataException("a balance set of another size than it says");
        if (!IsNamed(hash, raw)) throw new InvalidDataException("a balance set with another hash");
        return raw;
    }

    /// <summary>True when <paramref name="hash"/> is the name of these raw bytes.</summary>
    public static bool IsNamed(ReadOnlySpan<byte> hash, byte[] raw) => hash.SequenceEqual(SHA256.HashData(raw));

    /// <summary>Reads the raw bytes of a set. Throws InvalidDataException for bytes that are none, or past the limits.</summary>
    public static BalanceSet Read(byte[] raw)
    {
        var r = new Reader(raw);
        byte version = r.Byte();
        if (version != Version) throw new InvalidDataException($"balance set version {version}");

        var constants = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var counts = new List<(string, int)>();
        var autoActions = new Dictionary<(string, int), long[]>();
        for (int n = r.Count(MaxTexts); n > 0; n--)
        {
            string key = r.Text(), value = r.Text();
            if (key.StartsWith(AutoActionPrefix, StringComparison.Ordinal))
            {
                var name = key.Split('/');
                var prices = value.Split(',');
                if (name.Length == 3 && int.TryParse(name[2], NumberStyles.None, CultureInfo.InvariantCulture, out int id) && prices.Length >= 3 &&
                    Price(prices[0], out long minutes) && Price(prices[1], out long merets) && Price(prices[2], out long mesos))
                    autoActions[(name[1], id)] = new[] { minutes, merets, mesos };
            }
            else if (key.StartsWith(CountPrefix, StringComparison.Ordinal))
            {
                if (BalanceRules.TakesCount(key[CountPrefix.Length..]) && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int count))
                    counts.Add((key[CountPrefix.Length..], count));
            }
            // the numbers of the list only: a server gives no paths, colours, addresses or camera distances this way
            else if (BalanceRules.Takes(key, value))
                constants[key] = value;
        }

        var sections = new Dictionary<BalanceSection, IReadOnlyDictionary<long, long[]>>();
        for (int n = r.Count(MaxSections); n > 0; n--)
        {
            var id = (BalanceSection)r.Byte();
            var rows = new Dictionary<long, long[]>();
            for (int row = r.Count(MaxRows); row > 0; row--)
            {
                long key = r.Number();
                var fields = new long[r.Count(MaxFields)];
                for (int i = 0; i < fields.Length; i++) fields[i] = r.Number();
                if (BalanceRules.Takes(id, key, fields)) rows[key] = fields;
            }
            sections[id] = rows;
        }
        if (!r.AtEnd) throw new InvalidDataException("bytes after a balance set");
        return new BalanceSet(constants, counts, autoActions, sections);
    }

    static bool Price(string text, out long value) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= int.MaxValue;

    ref struct Reader
    {
        readonly byte[] raw;
        int at;
        public Reader(byte[] raw) { this.raw = raw; at = 0; }

        public readonly bool AtEnd => at == raw.Length;

        public byte Byte() => at < raw.Length ? raw[at++] : throw new InvalidDataException("a balance set that ends too soon");

        ulong Varint()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                byte next = Byte();
                value |= (ulong)(next & 0x7F) << shift;
                if (next < 0x80) return value;
            }
            throw new InvalidDataException("a number too long in a balance set");
        }

        public int Count(int most)
        {
            ulong value = Varint();
            return value <= (ulong)most ? (int)value : throw new InvalidDataException($"{value} entries in a balance set, at most {most}");
        }

        public long Number()
        {
            ulong value = Varint();
            return (long)(value >> 1) ^ -(long)(value & 1);
        }

        public string Text()
        {
            int size = Count(MaxText);
            if (raw.Length - at < size) throw new InvalidDataException("a balance set that ends too soon");
            at += size;
            return Encoding.UTF8.GetString(raw, at - size, size);
        }
    }
}
