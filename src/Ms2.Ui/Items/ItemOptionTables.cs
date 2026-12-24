using System.Collections.Concurrent;
using System.Xml.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// The option tables the item tooltip's status rows read: the stat and special ability definitions (LoadStatDefinitions,
/// stat.cpp:172; LoadSpecialAbilityStringTable, specialability.cpp:170), CItemOptionTable's random options and variation
/// rows (itemoptiondata_3.cpp:909, :942) and CItemEnchantLimitTable (itemenchantlimittable.cpp:150). Each is read on
/// first use.
/// </summary>
public sealed partial class ItemOptionTables
{
    /// <summary>A stat or special ability definition: its option name, valueType and value format text (the name string of
    /// its valueStringID). A pack without the tables (GMS2) has a text for a rate and one for a value beside it, else null.</summary>
    sealed record Def(string Name, int ValueType, string ValueText, string RateText = null, string FlatText = null);

    /// <summary>ItemOptionValueRandom (itemoptiondata_2.cpp:1378): the stat (-1 when none) or special (0 when none), its
    /// "statID" (the KMS variation row), its "weight" (default 1), and on a GMS2 manual "min,max" row
    /// (<see cref="Gms2Randoms"/>) the row's explicit <paramref name="Min"/>..<paramref name="Max"/> roll range
    /// (<paramref name="HasRange"/> true); on a GMS2 single-value row both are that value. <paramref name="OtherKind"/> as in <see cref="ConstantValue"/>.</summary>
    sealed record RandomValue(int Stat, int Special, int StatId, int Weight = 1, bool HasRange = false, int Min = 0, int Max = 0, bool OtherKind = false);

    /// <summary>ItemOptionRandom (itemoptiondata_2.cpp:1737): "pickCount", "isRarePickOne", "statGroup" and the values.
    /// A GMS2 option (<see cref="Gms2Randoms"/>) gives its pick count per grade in <paramref name="PickByGrade"/> instead.</summary>
    sealed record Random(int PickCount, bool RarePickOne, List<RandomValue> Values, Dictionary<int, int> PickByGrade = null, int StatGroup = 0)
    {
        /// <summary>GMS2 only: each grade's &lt;option multiply_factor&gt; (1 when the row has none) and values.</summary>
        public Dictionary<int, (double Factor, List<RandomValue> Values)> Grades;
    }

    /// <summary>ItemOptionVariationData (itemoptiondata_2.cpp:1633): "highStat" and the &lt;v stat weight&gt; entries in file order.</summary>
    sealed record Variation(int HighStat, List<int> Stats, List<(uint CumWeight, int Stat)> Weighted, uint TotalWeight);

    /// <summary>A constant option row: either a fixed value (ItemOptionValue) or a formula-computed stat (ItemOptionValueRef, createType 3).
    /// <paramref name="OtherKind"/>: a GMS2 row with a rate (in thousandths) of an option whose valueType is a value, or the other way round.</summary>
    sealed record ConstantValue(int Stat, int Special, int Value, uint LuaIndex = 0, bool IsRef = false, bool OtherKind = false);

    /// <summary>ItemOptionConstant (itemoptiondata_2.cpp:1493): its "grade" and the &lt;v&gt; values (a stat, or -1 and a
    /// special).</summary>
    sealed record Constant(int Grade, List<ConstantValue> Values);

    /// <summary>EnchantLimit (itemenchantlimittable.cpp:150): "minLv", "maxLv", "maxGrade".</summary>
    sealed record EnchantLimit(int MinLv, int MaxLv, int MaxGrade);

    readonly PackSet packs;
    readonly Dictionary<string, string> statValueNames, specialValueNames;
    // Each table is read once, on the first thread that asks; a thread that asks while it is read waits for that read (the
    // field's prefetch reads some of them on a worker while a hover may ask on the main thread). One Lazy per table, so a
    // wait on one table never waits on another's read.
    readonly Lazy<Def[]> stats, specials;
    readonly Lazy<Rows<Random>> randoms;
    readonly Lazy<Dictionary<int, Variation>> variations;
    readonly Lazy<Dictionary<int, EnchantLimit>> limits;
    readonly Lazy<Rows<List<Constant>>> constants;
    readonly Lazy<Dictionary<int, int>> singleGrades;
    readonly Lazy<Dictionary<int, List<Constant>>> picks;
    readonly Lazy<HashSet<string>> exclusiveNames;
    // Set inside LoadRandoms() before randoms.Value is published by LazyThreadSafetyMode.ExecutionAndPublication.
    bool gms2Randoms;

    // The per-install cache's pieces of the two option tables a made item's first tooltip reads (ItemTooltip.MadeRecord:
    // ConstantOptions and RollRandomOptions). Their rows hold only data-set values and the stat and special ids the option
    // names resolve to (no language text), so they are keyed by the feature levels the rows are picked by; BuildCache
    // writes them at setup, so a first hover reads them from the store, not the XML.
    const string ConstantPiece = "itemoptionconstant", RandomPiece = "itemoptionrandom";
    static string CacheBuild => CacheStore.Build(typeof(ItemOptionTables).Assembly, typeof(GameStrings).Assembly);
    static string CacheConfig(PackSet packs) => LobbyFeatures.Stamp(packs);

    /// <summary>The random option rows and whether they are GMS2's per-kind rows (<see cref="Gms2Randoms"/>): the parse.</summary>
    sealed class RandomRows
    {
        public Dictionary<int, Random> Rows;
        public bool Gms2;
    }

    /// <summary>The random option table's cache piece: each row's own snapshot (<see cref="Rows{T}"/>) and the GMS2 flag.</summary>
    sealed class RandomIndex
    {
        public Dictionary<int, byte[]> Rows;
        public bool Gms2;
    }

    /// <summary>
    /// A table's rows by id: the parse, or the cache piece's snapshot of each row, read the first time that row is asked for.
    /// A tooltip asks for one or two rows; reading the whole GMS2 random table (2.3 MB) took 46 ms of the first tooltip.
    /// Rows are only read, so threads share them; two threads asking for an unread row may both read it, one is kept.
    /// A read row's snapshot is let go once the read row is kept (a session that reads every GMS2 row holds the rows, not
    /// the rows and their 2.6 MB of snapshots).
    /// A row's read runs on the first ask, outside the cache's "the cache is never why a table fails" catch
    /// (CacheStore.Get): the piece passed its checksum and the build key covers the codec and the row types, so only a codec
    /// bug can throw there.
    /// </summary>
    sealed class Rows<T> where T : class
    {
        readonly Dictionary<int, T> parsed;
        // the piece: each id's slot in snapshots; a slot is null once its row is in read
        readonly Dictionary<int, int> slots;
        readonly byte[][] snapshots;
        readonly ConcurrentDictionary<int, T> read;

        public Rows(Dictionary<int, T> parsed) => this.parsed = parsed;

        public Rows(Dictionary<int, byte[]> piece)
        {
            slots = new Dictionary<int, int>(piece.Count);
            snapshots = new byte[piece.Count][];
            foreach (var (id, b) in piece)
            {
                slots[id] = slots.Count;
                snapshots[slots[id]] = b;
            }
            read = new();
        }

        /// <summary>The piece form of <paramref name="rows"/>: each row's snapshot by id.</summary>
        public static Dictionary<int, byte[]> Index(Dictionary<int, T> rows)
        {
            var ix = new Dictionary<int, byte[]>(rows.Count);
            foreach (var (id, row) in rows) ix[id] = Snapshot.Write(row);
            return ix;
        }

        /// <summary>How many rows are read (the tests): from the cache, only the rows asked for; the parse holds every row.</summary>
        public int RowsRead => read?.Count ?? parsed.Count;

        /// <summary>The snapshot bytes still held (the tests): the rows not read yet.</summary>
        public long SnapshotBytes
        {
            get
            {
                long n = 0;
                for (int i = 0; i < (snapshots?.Length ?? 0); i++) n += Volatile.Read(ref snapshots[i])?.Length ?? 0;
                return n;
            }
        }

        public bool TryGetValue(int id, out T row)
        {
            if (parsed != null) return parsed.TryGetValue(id, out row);
            if (read.TryGetValue(id, out row)) return true;
            if (!slots.TryGetValue(id, out int slot)) return false;
            var b = Volatile.Read(ref snapshots[slot]);
            // null: another thread kept the row and let go of its snapshot after its GetOrAdd, so the row is in read
            if (b == null) return read.TryGetValue(id, out row);
            row = read.GetOrAdd(id, Snapshot.Read<T>(b));
            Volatile.Write(ref snapshots[slot], null);
            return true;
        }

        /// <summary>Every row (the tests' check): reads the rows not yet read.</summary>
        public Dictionary<int, T> All()
        {
            if (parsed != null) return parsed;
            var all = new Dictionary<int, T>(slots.Count);
            foreach (int id in slots.Keys)
                if (TryGetValue(id, out var row)) all[id] = row;
            return all;
        }
    }

    // the store of the pack set, or null (no pack set, or no store: tests and tools parse the XML and keep the parse)
    CacheStore StoreOf() => packs == null ? null : CacheStore.Of?.Invoke(packs);

    T FromStore<T>(CacheStore store, string piece, Func<T> build) where T : class
    {
        var t = store.Get(piece, CacheConfig(packs), CacheBuild, build, _ => { }, out var outcome);
        CacheStore.Logged?.Invoke(outcome);
        return t;
    }

    RandomIndex IndexRandoms()
    {
        var r = ParseRandoms();
        return new RandomIndex { Rows = Rows<Random>.Index(r.Rows), Gms2 = r.Gms2 };
    }

    Dictionary<int, byte[]> IndexConstants() => Rows<List<Constant>>.Index(ParseConstants());

    /// <summary>Writes the store's files of the constant and random option tables that are missing (the setup step); true
    /// when any was written. The rows resolve option names only, so the value texts are not needed.</summary>
    public static bool BuildCache(PackSet packs, CacheStore store)
    {
        var t = new ItemOptionTables(packs, new(), new());
        bool built = store.Ensure(ConstantPiece, CacheConfig(packs), CacheBuild, t.IndexConstants);
        built |= store.Ensure(StaticPickPiece, CacheConfig(packs), CacheBuild, t.ParseStaticPicks);
        built |= store.Ensure(StaticRowPiece, CacheConfig(packs), CacheBuild, t.IndexStaticRows);
        return store.Ensure(RandomPiece, CacheConfig(packs), CacheBuild, t.IndexRandoms) | built;
    }

    /// <summary>The cached constant and random tables against a parse of the XML (the tests' check): the rows read from the
    /// cache straight against the parse's rows, so a field the snapshot codec drops shows; null when they are the same.</summary>
    internal string CheckCache()
    {
        var r = ParseRandoms();
        return Snapshot.Diff(Constants().All(), ParseConstants()) ?? Snapshot.Diff(Randoms().All(), r.Rows) ?? Snapshot.Diff(StaticRows().All(), ParseStaticRows())
            ?? (gms2Randoms == r.Gms2 ? null : "gms2Randoms");
    }

    /// <summary>The snapshot bytes of the cache rows not read yet (the tests).</summary>
    internal long SnapshotBytes => (randoms.IsValueCreated ? randoms.Value.SnapshotBytes : 0) + (constants.IsValueCreated ? constants.Value.SnapshotBytes : 0);

    /// <summary>The random and constant rows read so far (the tests).</summary>
    internal (int Randoms, int Constants) RowsRead => (randoms.IsValueCreated ? randoms.Value.RowsRead : 0, constants.IsValueCreated ? constants.Value.RowsRead : 0);

    /// <summary>The tables, for <see cref="Loads"/>.</summary>
    internal enum Table { Stats, Specials, Randoms, Variations, Limits, Constants, SingleGrades, ExclusiveNames, Picks }

    /// <summary>How many times each table was read (by <see cref="Table"/>), for the tests: at most once each.</summary>
    internal readonly int[] Loads = new int[9];

    Lazy<T> Once<T>(Table table, Func<T> load) => new(() =>
    {
        Interlocked.Increment(ref Loads[(int)table]);
        return load();
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    public static readonly ItemOptionTables Empty = new(null, new(), new());

    /// <param name="statValueNames">string table stringstatname (by id).</param>
    /// <param name="specialValueNames">string table stringspecialabilityname (by id).</param>
    public ItemOptionTables(PackSet packs, Dictionary<string, string> statValueNames, Dictionary<string, string> specialValueNames)
    {
        this.packs = packs;
        this.statValueNames = statValueNames;
        this.specialValueNames = specialValueNames;
        stats = Once(Table.Stats, LoadStats);
        specials = Once(Table.Specials, LoadSpecials);
        randoms = Once(Table.Randoms, LoadRandoms);
        variations = Once(Table.Variations, LoadVariations);
        limits = Once(Table.Limits, LoadLimits);
        constants = Once(Table.Constants, LoadConstants);
        singleGrades = Once(Table.SingleGrades, LoadSingleGrades);
        picks = Once(Table.Picks, ParsePicks);
        exclusiveNames = Once(Table.ExclusiveNames, LoadExclusiveNames);
    }

    XElement Root(string path) => packs != null && packs.Exists("Xml", path) ? GameStrings.Parse(packs.Read("Xml", path)).Root : null;

    static int Int(XElement e, string name) => ItemData.Atoi((string)e.Attribute(name) ?? "0");

    /// <summary>The definitions of a key table, by &lt;key id&gt; into <paramref name="slots"/> slots (a later key replaces an
    /// earlier one; an id outside the slots is dropped).</summary>
    Def[] Defs(string path, int slots, Dictionary<string, string> valueNames) => Defs(Root(path), slots, valueNames);

    Def[] Defs(XElement root, int slots, Dictionary<string, string> valueNames)
    {
        var d = new Def[slots];
        if (root == null) return d;
        foreach (var e in root.Elements("key"))
        {
            if (!int.TryParse((string)e.Attribute("id"), out int id) || (uint)id >= (uint)slots) continue;
            string row = (string)e.Attribute("valueStringID") ?? "";
            string text = valueNames.TryGetValue(row, out var t) && t != null ? t : "";
            d[id] = new Def((string)e.Attribute("option") ?? "", Int(e, "valueType"), text,
                valueNames.GetValueOrDefault(row + "_r"), valueNames.GetValueOrDefault(row + "_v"));
        }
        return d;
    }

    /// <summary>
    /// STAND-IN (STILL-OPEN): the stat definitions of a pack that has no statStringTable.xml (the GMS2 data has none, in table/,
    /// table/na/ or any other entry; LoadStatDefinitions stat.cpp:180 would find none either). The ids are the GMS2 client's own
    /// (GMS2_64 @0x1404789b0 builds its 0x23 rows in code): 0-28 and 32 as KMS2_DEV's table/statstringtable.xml, but 29 and 30
    /// are "dmg" (KMS: bap, bap_pet), 31 "pen", 33 "bap" and 34 "bap_pet". The value types are the KMS rows'. The texts are inferred from the option name: the GMS2 stringcommon.xml holds the client's own common-string keys
    /// s_word_stat_&lt;option&gt; (name) and s_word_stat_&lt;option&gt;_v (value format), which the client lists in its CommonStringTable
    /// (commonstringtable.cpp:2781-2880); <see cref="FallbackStatTexts"/> files them under the ids the table would give.
    /// The pack also has the rate texts s_word_stat_&lt;option&gt;_r, and the GMS2 client shows an option that holds a rate in that one
    /// (GMS2_64 @0x1404789b0 keeps both texts of each stat): <see cref="StatRateText"/>.
    /// </summary>
    public static readonly (string Option, int ValueType)[] DefaultStats =
    {
        ("str", 1), ("dex", 1), ("int", 1), ("luk", 1), ("hp", 1), ("hp_rgp", 1), ("hp_inv", 1), ("sp", 1), ("sp_rgp", 1), ("sp_inv", 1),
        ("ep", 1), ("ep_rgp", 1), ("ep_inv", 1), ("asp", 1), ("msp", 1), ("atp", 1), ("evp", 1), ("cap", 1), ("cad", 1), ("car", 1),
        ("ndd", 1), ("abp", 2), ("jmp", 2), ("pap", 1), ("map", 1), ("par", 1), ("mar", 1), ("wapmin", 1), ("wapmax", 1), ("dmg", 1),
        ("dmg", 1), ("pen", 2), ("rmsp", 1), ("bap", 1), ("bap_pet", 1),
    };

    /// <summary>The common-string key stem of a stat option: the weapon's min and max attack are s_word_stat_wap_d_v and
    /// s_word_stat_wap_u_v ("Min Attack {0}", "Max Attack {0}", commonstringtable.cpp:2841-2842); the rest are the option's name.</summary>
    static string TextKey(string option) => option switch { "wapmin" => "wap_d", "wapmax" => "wap_u", _ => option };

    /// <summary>The common-string key of a stat's name in a pack without statStringTable.xml (GMS2):
    /// GMS2_64 @0x1404789b0 maps both wapmin (0x1b @0x140479f35) and wapmax (0x1c @0x140479ffd) to common string 0x4bd
    /// (s_word_stat_wap, "Weapon Attack"); every other stat uses s_word_stat_&lt;option&gt;.</summary>
    public static string FallbackStatNameKey(string option) =>
        option is "wapmin" or "wapmax" ? "s_word_stat_wap" : "s_word_stat_" + option;

    /// <summary>The value format texts of <see cref="DefaultStats"/> by valueStringID (1000 + stat id), from the common strings,
    /// and under the same id with _r and _v the rate and the value text (<see cref="StatRateText"/>, <see cref="StatFlatText"/>).
    /// Name texts use <see cref="FallbackStatNameKey"/>.</summary>
    public static void FallbackStatTexts(Dictionary<string, string> common, Dictionary<string, string> valueNames)
    {
        for (int i = 0; i < DefaultStats.Length; i++)
        {
            string key = "s_word_stat_" + TextKey(DefaultStats[i].Option), row = (1000 + i).ToString();
            if (common.TryGetValue(key + "_v", out var v)) { valueNames.TryAdd(row, v); valueNames.TryAdd(row + "_v", v); }
            if (common.TryGetValue(key + "_r", out var r)) valueNames.TryAdd(row + "_r", r);
        }
    }

    Def[] Stats() => stats.Value;

    Def[] LoadStats()
    {
        var path = packs == null ? null : TablePath.Resolve(packs, "statstringtable.xml");
        if (path != null) return Defs(path, 0x23, statValueNames);
        var d = new Def[0x23];
        for (int i = 0; i < DefaultStats.Length; i++)
        {
            string row = (1000 + i).ToString();
            d[i] = new Def(DefaultStats[i].Option, DefaultStats[i].ValueType, statValueNames.TryGetValue(row, out var t) ? t : "",
                statValueNames.GetValueOrDefault(row + "_r"), statValueNames.GetValueOrDefault(row + "_v"));
        }
        return d;
    }
    /// <summary>
    /// LoadSpecialAbilityStringTable (specialability.cpp:131): the rows of table/specialAbilityStringTable.xml. A pack without
    /// the table (the GMS2 data) takes the rows 1-0xb3 of <see cref="Ms2.Ui.Skills.Gms2SpecialAbilities.DefaultRows"/>, the global
    /// client's numbers (@gms 0x140470190), with the value texts GameTables files from the pack's
    /// common strings (<see cref="Ms2.Ui.Skills.Gms2SpecialAbilities.LegacyValueTexts"/>). INFERRED: the GMS2 data names
    /// the kind of most rows in its own files (item options &lt;name&gt;_rate_base / _value_base, additional effects
    /// &lt;name&gt;rate / &lt;name&gt;value) and every one is the row's valueType but the rates of
    /// pvpdamageincrease and pvpdamagereduce in 6 option rows (<see cref="Gms2Values"/>) and one penvalue among 6,139 rate uses, which is
    /// dropped as having no KMS ability; the rows that no GMS2 file uses
    /// keep the KMS valueType, which nothing in the data tests.
    /// </summary>
    Def[] Specials() => specials.Value;

    Def[] LoadSpecials()
    {
        const string path = "table/specialabilitystringtable.xml";
        var root = Root(path);
        if (root == null && packs != null && !packs.Exists("Xml", path))
        {
            root = Ms2.Ui.Skills.Gms2SpecialAbilities.DefaultTable().Root;
            // the rows past the client's numbers are for the effects only
            root.Elements("key").Skip(Ms2.Ui.Skills.Gms2SpecialAbilities.LastId).ToList().ForEach(e => e.Remove());
        }
        return Defs(root, 0xcf, specialValueNames);
    }

    /// <summary>FindStatByName (stat.cpp): the stat whose option name equals <paramref name="name"/> (case-insensitive),
    /// -1 when none.</summary>
    public int FindStatByName(string name)
    {
        var s = Stats();
        for (int i = 0; i < s.Length; i++)
            if (s[i] != null && string.Equals(s[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>CItemOptionTable::m_f8, filled once by FUN_1405f78f0 (itemoptiondata_3.cpp:854-867): the display order of a
    /// special stat key.</summary>
    static readonly Dictionary<int, uint> displayOrder = new()
    {
        [0xc3] = 1, [0xc4] = 2, [0x18] = 3, [0x19] = 4, [0xb4] = 5, [0x1a] = 6, [0x1b] = 7,
        [0xbc] = 8, [0xbb] = 9, [0xba] = 10, [0xbe] = 11, [0xbf] = 12, [7] = 13, [199] = 14,
    };

    /// <summary>GetDisplayOrder (@0x1405f6ed0, itemoptiondata_3.cpp:676): the key's order, 0 when it has none.</summary>
    public static uint DisplayOrder(int key) => displayOrder.TryGetValue(key, out uint n) ? n : 0;

    /// <summary>FUN_14081d480 (specialability.cpp:263): the special stat key of a basic stat; 0 for a stat without one (the
    /// client asserts there).</summary>
    public static int StatSpecialKey(int stat) => stat switch
    {
        0 => 0x98, 1 => 0x99, 2 => 0x9a, 3 => 0x9b, 4 => 0xb4, 5 => 0xb5, 7 => 0xb6, 8 => 0xb7, 10 => 0xb8,
        0xc => 0xb9, 0xd => 0xba, 0xe => 0xbb, 0xf => 0xbc, 0x10 => 0xbd, 0x11 => 0xbe, 0x12 => 0xbf, 0x13 => 0xc0,
        0x14 => 0xc1, 0x15 => 0xc2, 0x17 => 0xc3, 0x18 => 0xc4, 0x19 => 0xc5, 0x1a => 0xc6, 0x1c => 0x82, 0x1d => 0xc9,
        0x1f => 199, 0x20 => 200,
        _ => 0,
    };

    /// <summary>FUN_14081d260 (specialability.cpp): the special ability whose option name equals <paramref name="name"/>
    /// (case-insensitive), 0 when none.</summary>
    public int FindSpecialByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;   // a GMS2 number without a name (Gms2SpecialAbilities.DefaultRows)
        var s = Specials();
        for (int i = 0; i < s.Length; i++)
            if (s[i] != null && string.Equals(s[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }

    /// <summary>FUN_14081d380 (specialability.cpp): the special ability's option name, "" when none.</summary>
    public string SpecialOption(int special) => (uint)special < 0xcf ? Specials()[special]?.Name ?? "" : "";

    /// <summary>IsStatKindTwo (stat.cpp): the stat's valueType is 2 (a rate, in tenths).</summary>
    public bool IsStatRate(int stat) => (uint)stat < 0x23 && Stats()[stat]?.ValueType == 2;
    /// <summary>GetStatValueText (stat.cpp): the stat's value format text, "" when none.</summary>
    public string StatValueText(int stat) => (uint)stat < 0x23 ? Stats()[stat]?.ValueText ?? "" : "";
    /// <summary>The text of a stat option that holds a rate (in percent) and of one that holds a value. The GMS2 data has both for
    /// every stat; a stat table (KMS) has the one text of its valueType, which is given for both.</summary>
    public string StatRateText(int stat) => (uint)stat < 0x23 ? Stats()[stat]?.RateText ?? StatValueText(stat) : "";
    /// <inheritdoc cref="StatRateText"/>
    public string StatFlatText(int stat) => (uint)stat < 0x23 ? Stats()[stat]?.FlatText ?? StatValueText(stat) : "";
    /// <summary>FUN_14081dc50 (specialability.cpp:460): the special ability's valueType is 1 (a plain number).</summary>
    public bool IsSpecialNumber(int special) => (uint)special < 0xcf && Specials()[special]?.ValueType == 1;
    /// <summary>FUN_14081dcd0 (specialability.cpp): the special ability's valueType is 2 (a rate, in tenths).</summary>
    public bool IsSpecialRate(int special) => (uint)special < 0xcf && Specials()[special]?.ValueType == 2;
    /// <summary>The special ability's value format text (SpecialAbilityInfo, valueStringID), "" when none.</summary>
    public string SpecialValueText(int special) => (uint)special < 0xcf ? Specials()[special]?.ValueText ?? "" : "";
    /// <summary>The texts of a special option that holds a rate and of one that holds a value, as <see cref="StatRateText"/>.</summary>
    public string SpecialRateText(int special) => (uint)special < 0xcf ? Specials()[special]?.RateText ?? SpecialValueText(special) : "";
    /// <inheritdoc cref="SpecialRateText"/>
    public string SpecialFlatText(int special) => (uint)special < 0xcf ? Specials()[special]?.FlatText ?? SpecialValueText(special) : "";

    /// <summary>
    /// LoadItemOptionRandom (itemoptiondata_3.cpp:909): every &lt;option&gt; of Table/ItemOptionRandom.xml whose feature is
    /// empty or on (FUN_14028f5d0, commonutil.cpp:1022), keyed by "code"; code 0 is dropped and the first of a code is kept
    /// (unordered_map insert; the client loads them in parallel, so which duplicate wins there is not fixed). Each
    /// option's &lt;v&gt; children pass the same filter; a v without a name, or whose name is neither a stat nor a special
    /// ability, is dropped.
    /// </summary>
    Rows<Random> Randoms() => randoms.Value;

    Rows<Random> LoadRandoms()
    {
        if (StoreOf() is not { } store)
        {
            var p = ParseRandoms();
            gms2Randoms = p.Gms2;
            return new(p.Rows);
        }
        var r = FromStore(store, RandomPiece, IndexRandoms);
        gms2Randoms = r.Gms2;
        return new(r.Rows);
    }

    RandomRows ParseRandoms()
    {
        var randoms = new Dictionary<int, Random>();
        var root = Root("table/itemoptionrandom.xml");
        if (root == null) return new RandomRows { Rows = Gms2Randoms(randoms), Gms2 = true };
        foreach (var e in root.Elements("option"))
        {
            if (!FeatureOn(e)) continue;
            int code = Int(e, "code");
            if (code == 0 || randoms.ContainsKey(code)) continue;
            var values = new List<RandomValue>();
            foreach (var v in e.Elements("v"))
            {
                if (!FeatureOn(v)) continue;
                string name = (string)v.Attribute("name") ?? "";
                if (name.Length == 0) continue;
                int statId = Int(v, "statID");
                int weight = v.Attribute("weight") != null ? Int(v, "weight") : 1;
                int stat = FindStatByName(name);
                if (stat != -1) { values.Add(new RandomValue(stat, 0, statId, weight)); continue; }
                int special = FindSpecialByName(name);
                if (special != 0) values.Add(new RandomValue(-1, special, statId, weight));
            }
            randoms[code] = new Random(Int(e, "pickCount"), Int(e, "isRarePickOne") != 0, values, StatGroup: Int(e, "statGroup"));
        }
        return new RandomRows { Rows = randoms };
    }

    /// <summary>
    /// GMS2 has no Table/ItemOptionRandom.xml: its random options are itemoption/option/random/itemoptionrandom_&lt;x&gt;.xml, one
    /// &lt;option code grade optionNumPick="min,max"&gt; per code and grade with the values as &lt;name&gt;_value_base /
    /// &lt;name&gt;_rate_base attributes (<see cref="Gms2RandomValues"/>: single-float rows and manual "min,max" range rows).
    /// The pick count of a grade is optionNumPick's max (min and max are equal in every row of the data). No row carries a
    /// statID, so these values link no KMS variation row (<see cref="Gms2RollRange"/> and <see cref="Gms2HighRoll"/> are the
    /// GMS2 client's range and best band). GMS2_64 @0x14038aaa0 (CItemOptionTable::LoadOptions).
    /// </summary>
    Dictionary<int, Random> Gms2Randoms(Dictionary<int, Random> into)
    {
        foreach (var e in Gms2Rows("itemoption/option/random/"))
        {
            int code = Int(e, "code");
            if (code == 0) continue;
            var values = Gms2RandomValues(e);
            if (!into.TryGetValue(code, out var r))
                into[code] = r = new Random(0, false, values, new()) { Grades = new() };
            var pick = ((string)e.Attribute("optionNumPick") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            r.PickByGrade.TryAdd(Int(e, "grade"), pick.Length == 0 ? 0 : ItemData.Atoi(pick[^1]));
            double factor = double.TryParse((string)e.Attribute("multiply_factor"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double f) && f > 0 ? f : 1;
            r.Grades.TryAdd(Int(e, "grade"), (factor, values));
        }
        return into;
    }

    /// <summary>The &lt;option&gt; rows of the GMS2 per-kind option files under <paramref name="folder"/>, the files in name order, without
    /// those of another locale or a feature that is off (FUN_14028fd90, commonutil.cpp:2131). The five rows with a locale (KR, of a pet's
    /// constant options) follow the ones they replace there.</summary>
    IEnumerable<XElement> Gms2Rows(string folder)
    {
        if (packs == null) yield break;
        foreach (var name in packs.List("Xml").Where(n => n.StartsWith(folder, StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(n => n, StringComparer.Ordinal))
            if (Root(name) is { } root)
                foreach (var e in root.Elements("option"))
                    if (FeatureElements.IsAvailable(packs, e)) yield return e;
    }

    /// <summary>
    /// The values of a GMS2 option row, in attribute order: &lt;name&gt;_value_base, and &lt;name&gt;_rate_base read in the KMS rows' unit
    /// (thousandths: GMS2's parpen_rate_base 0.054 is the KMS rows' parpen 54), rounded. OtherKind says that the attribute is not of the
    /// option's valueType (78 wapmin/wapmax_rate_base and 6 pvpdamage*_rate_base rows): a GMS2 option has a value and a rate. A name that is
    /// neither a stat nor a special ability (the calibration factors and hidden additions, <see cref="AddHidden(int, long, int, int)"/>) and a
    /// value of 0 are dropped. GMS2 has no specialabilitystringtable.xml, so a special is found in the stand-in rows
    /// (<see cref="Specials"/>).
    /// </summary>
    internal List<(int Stat, int Special, int Value, bool OtherKind)> Gms2Values(XElement e)
    {
        var values = new List<(int, int, int, bool)>();
        foreach (var a in e.Attributes())
        {
            string n = a.Name.LocalName;
            bool rate = n.EndsWith("_rate_base", StringComparison.Ordinal);
            if (!rate && !n.EndsWith("_value_base", StringComparison.Ordinal)) continue;
            string name = n[..^(rate ? "_rate_base".Length : "_value_base".Length)];
            if (!TryScaleGms2Value(a.Value, rate, out int value) || value == 0) continue;
            if (ResolveGms2Option(name, rate, out int stat, out int special, out bool other)) values.Add((stat, special, value, other));
        }
        return values;
    }

    /// <summary>
    /// Random-option values of a GMS2 &lt;option&gt; row (<see cref="Gms2Randoms"/>): accepts single-float attributes like
    /// <see cref="Gms2Values"/> and also manual-table "min,max" range attributes (e.g. evp_value_base="2,6",
    /// pen_rate_base="0.003,0.034" in itemoptionrandom_*manual.xml / itemoptionstatic_mergematerial.xml), storing both bounds
    /// on the <see cref="RandomValue"/> so <see cref="RandomHas(ItemData, int, int, int)"/> and <see cref="Gms2RollRange"/> both
    /// resolve manual rows accurately. Stat vs special resolution follows ItemOptionValueRandom::LoadFromXml
    /// (@0x1405d2590, itemoptiondata_2.cpp:1386-1402): FindStatByName first, else FindSpecialByName.
    /// </summary>
    List<RandomValue> Gms2RandomValues(XElement e)
    {
        var values = new List<RandomValue>();
        foreach (var a in e.Attributes())
        {
            string n = a.Name.LocalName;
            bool rate = n.EndsWith("_rate_base", StringComparison.Ordinal);
            if (!rate && !n.EndsWith("_value_base", StringComparison.Ordinal)) continue;
            string name = n[..^(rate ? "_rate_base".Length : "_value_base".Length)];
            if (a.Value.Contains(','))
            {
                var parts = a.Value.Split(',');
                if (parts.Length != 2 || !TryScaleGms2Value(parts[0], rate, out int lo) || !TryScaleGms2Value(parts[1], rate, out int hi)) continue;
                if (lo == 0 && hi == 0) continue;
                if (lo > hi) (lo, hi) = (hi, lo);
                if (ResolveGms2Option(name, rate, out int stat, out int special, out bool other))
                    values.Add(new RandomValue(stat, special, 0, HasRange: true, Min: lo, Max: hi, OtherKind: other));
                continue;
            }
            if (!TryScaleGms2Value(a.Value, rate, out int value) || value == 0) continue;
            if (ResolveGms2Option(name, rate, out int s, out int sp, out bool otherKind))
                values.Add(new RandomValue(s, sp, 0, Min: value, Max: value, OtherKind: otherKind));
        }
        // the client's reader asks for the stats and then the specials in the order of their numbers (GMS2_64 @0x14038aaa0)
        values.Sort((x, y) => (x.Stat == -1, x.Stat, x.Special).CompareTo((y.Stat == -1, y.Stat, y.Special)));
        return values;
    }

    static bool TryScaleGms2Value(string raw, bool rate, out int value)
    {
        value = 0;
        if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x)) return false;
        double scaled = rate ? Math.Round(x * 1000) : x;
        if (scaled > int.MaxValue || scaled < int.MinValue) return false;
        value = (int)scaled;
        return true;
    }

    bool ResolveGms2Option(string name, bool rate, out int stat, out int special, out bool otherKind)
    {
        stat = FindStatByName(name);
        special = stat != -1 ? 0 : FindSpecialByName(name);
        otherKind = (stat != -1 ? IsStatRate(stat) : IsSpecialRate(special)) != rate;
        return stat != -1 || special != 0;
    }

    /// <summary>IsElementFeatureEnabled (commonutil.cpp:1035): the "feature" attribute is empty or on.</summary>
    bool FeatureOn(XElement e)
    {
        string feature = (string)e.Attribute("feature") ?? "";
        return feature.Length == 0 || LobbyFeatures.IsEnabledByName(packs, feature);
    }

    /// <summary>LoadItemOptionVariation (itemoptiondata_3.cpp:942): every &lt;option&gt; of Table/itemOptionVariation.xml by
    /// "id" (std::map insert keeps the first), no feature filter.</summary>
    Dictionary<int, Variation> Variations() => variations.Value;

    Dictionary<int, Variation> LoadVariations()
    {
        var variations = new Dictionary<int, Variation>();
        var root = Root("table/itemoptionvariation.xml");
        if (root == null) return variations;
        foreach (var e in root.Elements("option"))
        {
            int id = Int(e, "id");
            if (variations.ContainsKey(id)) continue;
            var stats = new List<int>();
            var weighted = new List<(uint CumWeight, int Stat)>();
            uint total = 0;
            foreach (var v in e.Elements("v"))
            {
                int stat = Int(v, "stat");
                uint weight = v.Attribute("weight") != null ? (uint)Int(v, "weight") : 1u;
                stats.Add(stat);
                if (weight >= 1) { total += weight; weighted.Add((total, stat)); }
            }
            variations[id] = new Variation(Int(e, "highStat"), stats, weighted, total);
        }
        return variations;
    }

    /// <summary>CItemData::FUN_14053eff0 (@0x14053eff0, itemdata.cpp:1633): a pet's random option code by
    /// <paramref name="rank"/> (2 to 0x3a2c941, 3 to 0x3a2c942, 4 to 0x3a2c943, 5 and 6 to 0x3a2c944, else 0; 0 without a
    /// constantID), any other item's randomID.</summary>
    public static int RandomCode(ItemData d, int rank)
    {
        if (!d.IsPetItem) return d.RandomId;
        if (d.ConstantId == 0) return 0;
        return rank switch { 2 => 0x3a2c941, 3 => 0x3a2c942, 4 => 0x3a2c943, 5 or 6 => 0x3a2c944, _ => 0 };
    }

    /// <summary>
    /// CItemOptionTable::GetRandom(CItemData::FUN_14053eff0(rank)) (@0x14053eff0, itemdata.cpp:1633; item.cpp:2127;
    /// itemoptiondata_3.cpp:582, :597, :614, :639): resolves the random option table for <paramref name="d"/> at
    /// <paramref name="rank"/>. KMS tables key pets by <see cref="RandomCode(ItemData, int)"/> (0x3a2c941..0x3a2c944);
    /// GMS2 per-grade files key every item (including pets) by <see cref="ItemData.RandomId"/> so a pet with RandomId 0
    /// gets no table.
    /// </summary>
    bool TryGetRandom(ItemData d, int rank, out Random r)
    {
        r = null;
        if (d == null) return false;
        var map = Randoms();
        int code = gms2Randoms ? d.RandomId : RandomCode(d, rank);
        return code != 0 && map.TryGetValue(code, out r);
    }

    /// <summary>ItemOptionRandom::HasStat / HasSpecialStat (@0x1405d74d0, @0x1405d7550, itemoptiondata_2.cpp:2179, :2185) of the
    /// random option <paramref name="code"/> (GetRandom): the option has a value of the stat (or, with <paramref name="stat"/>
    /// -1, the special); null without the option.</summary>
    public bool? RandomHas(int code, int stat, int special)
    {
        if (!Randoms().TryGetValue(code, out var r)) return null;
        foreach (var v in r.Values)
            if (stat != -1 ? v.Stat == stat : v.Special == special) return true;
        return false;
    }

    /// <summary>ItemOptionRandom::HasStat / HasSpecialStat (@0x1405d74d0, @0x1405d7550, itemoptiondata_2.cpp:2179, :2185) of the
    /// item's random option at <paramref name="rank"/> (GetRandom of CItemData::FUN_14053eff0(rarity), itemremakescrolldata.cpp:324,
    /// :333, :346; resolved through <see cref="TryGetRandom"/>): whether that table (and <paramref name="rank"/>'s grade row on
    /// GMS2) has <paramref name="stat"/> (or, with -1, <paramref name="special"/>); null without the table or grade row.</summary>
    public bool? RandomHas(ItemData d, int rank, int stat, int special)
    {
        if (!TryGetRandom(d, rank, out var r)) return null;
        List<RandomValue> values;
        if (r.Grades != null)
        {
            if (!r.Grades.TryGetValue(rank, out var grade)) return null;
            values = grade.Values;
        }
        else
        {
            values = r.Values;
        }
        foreach (var v in values)
            if (stat != -1 ? v.Stat == stat : v.Special == special) return true;
        return false;
    }

    /// <summary>GetStatName (stat.cpp): the stat's option name, "" when none.</summary>
    public string StatOptionName(int stat) => (uint)stat < 0x23 ? Stats()[stat]?.Name ?? "" : "";

    static readonly int[] ExclusiveStats = { 0x17, 0x18, 0, 2, 3, 1, 0xf, 0xd, 0x1f };
    static readonly int[] ExclusiveSpecials = { 0x1b, 0x1a, 9, 0xb, 0xc, 0x23 };
    /// <summary>One more special of the GMS2 client's exclusive group (CItemOptionTable, itemoptiontable_gms2.cpp:145).</summary>
    const int Gms2ExclusiveSpecial = 10;
    bool Gms2Exclusive => packs != null && packs.Exists("Xml", "table/itemoptionpick.xml");
    /// <summary>g_mapSAAbilityList (specialability.cpp:117-164, FUN_14081d830 :327): the 12 special abilities that share one random-roll slot.</summary>
    static readonly HashSet<int> SpecialAbilityGroup = new() { 0x18, 0x19, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 7, 9, 0xb, 0xc };

    /// <summary>Unk_ItemOptionPicker&lt;T&gt; (itemoptiondata.h:178, itemoptiondata_2.cpp:2812-2852): weighted choice keyed by cumulative weight.</summary>
    struct WeightedPicker<T>
    {
        List<(uint Cum, uint Weight, T Value)> entries;
        public uint Total;
        public bool IsValid => Total != 0;

        public void Register(uint weight, T value)
        {
            if (weight < 1) return;
            entries ??= new();
            Total += weight;
            entries.Add((Total, weight, value));
        }

        public bool Pick(ref DropRandom rng, out T value)
        {
            if (Total == 0 || entries == null) { value = default; return false; }
            uint roll = rng.Next() % Total + 1;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Cum >= roll) { value = entries[i].Value; return true; }
            value = default;
            return false;
        }

        public bool PickN(List<T> output, int count, ref DropRandom rng)
        {
            if (Total == 0 || entries == null || entries.Count < count) return false;
            var remain = new List<(uint Cum, uint Weight, T Value)>(entries);
            uint total = Total;
            while (count > 0 && total != 0)
            {
                uint roll = rng.Next() % total + 1;
                int hit = -1;
                for (int i = 0; i < remain.Count; i++)
                    if (remain[i].Cum >= roll) { hit = i; break; }
                if (hit < 0) return false;
                output.Add(remain[hit].Value);
                remain.RemoveAt(hit);
                total = 0;
                for (int i = 0; i < remain.Count; i++)
                {
                    total += remain[i].Weight;
                    remain[i] = (total, remain[i].Weight, remain[i].Value);
                }
                count--;
            }
            return true;
        }
    }

    /// <summary>CItemOptionTable::RollVariation (@0x1405f6190, itemoptiondata_3.cpp:522; ItemOptionVariationData::FUN_1405d3a90, itemoptiondata_2.cpp:1667).</summary>
    int RollVariation(int statId, ref DropRandom rng)
    {
        if (!Variations().TryGetValue(statId, out var v) || v.TotalWeight == 0) return 0;
        uint roll = rng.Next() % v.TotalWeight + 1;
        for (int i = 0; i < v.Weighted.Count; i++)
            if (v.Weighted[i].CumWeight >= roll) return v.Weighted[i].Stat;
        return 0;
    }

    bool HasExclusiveOption(Dictionary<int, int> stats, Dictionary<int, int> specials, string name)
    {
        if (!IsExclusiveOptionName(name)) return false;
        foreach (int s in ExclusiveStats) if (stats.ContainsKey(s)) return true;
        foreach (int s in ExclusiveSpecials) if (specials.ContainsKey(s)) return true;
        return Gms2Exclusive && specials.ContainsKey(Gms2ExclusiveSpecial);
    }

    static bool HasSpecialAbilityInGroup(Dictionary<int, int> specials, int special)
    {
        if (!SpecialAbilityGroup.Contains(special)) return false;
        foreach (int s in SpecialAbilityGroup) if (specials.ContainsKey(s)) return true;
        return false;
    }

    /// <summary>
    /// CItemStatus::GenerateOptions (@0x1406306f0, itemsocketsystemutil.cpp:2031) -> CItemOptionTable::CreateOption
    /// (@0x1405f4ff0, itemoptiondata_3.cpp:342) -> ItemOptionRandom::RollOptions (@0x1405d3f70, itemoptiondata_2.cpp:1760):
    /// seeds Unk_Random(<paramref name="seed"/>), picks the random option rows (FUN_1405d7bf0, :2283) with at most one
    /// exclusive armor option (statGroup == 2) and one special ability group entry, and rolls each variation value
    /// (AddRandomValue, :2649) for option group 2. Empty on GMS2 data, which <see cref="Gms2MadeOptions"/> is for.
    /// </summary>
    public (Dictionary<int, int> Stat, Dictionary<int, int> Special) RollRandomOptions(ItemData d, int rank, int seed = 0)
    {
        var stat = new Dictionary<int, int>();
        var special = new Dictionary<int, int>();
        if (d == null || !TryGetRandom(d, rank, out var r) || gms2Randoms) return (stat, special);
        int count = r.RarePickOne ? (rank == 2 ? 1 : rank == 1 ? 0 : r.PickCount) : r.PickCount;
        if (count <= 0) return (stat, special);
        var picker = new WeightedPicker<RandomValue>();
        var pickerArmor = new WeightedPicker<RandomValue>();
        var pickerSpecial = new WeightedPicker<RandomValue>();
        foreach (var v in r.Values)
        {
            string name = v.Stat != -1 ? StatOptionName(v.Stat) : SpecialOption(v.Special);
            uint w = (uint)v.Weight;
            if (r.StatGroup == 2 && IsExclusiveOptionName(name)) { pickerArmor.Register(w, v); continue; }
            if (v.Stat == -1 && SpecialAbilityGroup.Contains(v.Special)) { pickerSpecial.Register(w, v); continue; }
            picker.Register(w, v);
        }
        var rng = DropRandom.Seeded(seed);
        if (pickerArmor.IsValid && pickerArmor.Pick(ref rng, out var armorVal))
            picker.Register(pickerArmor.Total, armorVal);
        if (pickerSpecial.IsValid && pickerSpecial.Pick(ref rng, out var specialVal))
            picker.Register(pickerSpecial.Total, specialVal);
        var picked = new List<RandomValue>(count);
        if (!picker.PickN(picked, count, ref rng) || picked.Count == 0) return (stat, special);
        foreach (var pv in picked)
        {
            if (count <= 0) break;
            string name = pv.Stat != -1 ? StatOptionName(pv.Stat) : SpecialOption(pv.Special);
            if (pv.Stat != -1)
            {
                if (r.StatGroup == 2 && HasExclusiveOption(stat, special, name)) continue;
                int val = RollVariation(pv.StatId, ref rng);
                if (val != 0) { stat[pv.Stat] = val; count--; }
            }
            else
            {
                if (HasSpecialAbilityInGroup(special, pv.Special)) continue;
                if (r.StatGroup == 2 && HasExclusiveOption(stat, special, name)) continue;
                int val = RollVariation(pv.StatId, ref rng);
                if (val != 0) { special[pv.Special] = val; count--; }
            }
        }
        return (stat, special);
    }
    /// <summary>CItemOptionTable::FindOptionNameList (@0x1405f6e40, itemoptiondata_3.cpp:667) is not null: the name is in the one
    /// exclusive group FUN_1405f78f0 (:817) builds, the names of the stats 0x17, 0x18, 0, 2, 3, 1, 0xf, 0xd, 0x1f and of the
    /// specials 0x1b, 0x1a, 9, 0xb, 0xc, 0x23 (a CString map, so the case counts).</summary>
    public bool IsExclusiveOptionName(string name) => exclusiveNames.Value.Contains(name ?? "");

    HashSet<string> LoadExclusiveNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (int s in ExclusiveStats) names.Add(StatOptionName(s));
        foreach (int s in ExclusiveSpecials) names.Add(SpecialOption(s));
        if (Gms2Exclusive) names.Add(SpecialOption(Gms2ExclusiveSpecial));
        return names;
    }

    /// <summary>ItemOptionRandom::GetPickCount (itemoptiondata_2.cpp:2021) of the item's random option at
    /// <paramref name="rank"/>; null without the option (GetRandom, a map find). The option is the one of CItem::FUN_14052a060
    /// (@0x14052a060, item.cpp:2127): GetRandom(CItemData::FUN_14053eff0(rarity)), resolved through <see cref="TryGetRandom"/>.</summary>
    public int? PickCount(ItemData d, int rank)
    {
        if (!TryGetRandom(d, rank, out var r)) return null;
        if (r.PickByGrade != null) return r.PickByGrade.TryGetValue(rank, out int n) ? n : null;     // GMS2 (Gms2Randoms)
        if (r.RarePickOne)
        {
            if (rank == 2) return 1;
            if (rank == 1) return 0;
        }
        return r.PickCount;
    }

    /// <summary>GetStatIdByStat / GetStatIdBySpecial (itemoptiondata_2.cpp:2198, :2207): the statID of the first value of
    /// the stat or special; 0 when none. <paramref name="stat"/> -1 matches by <paramref name="special"/>.</summary>
    int StatId(Random r, int stat, int special)
    {
        foreach (var v in r.Values)
            if (stat != -1 ? v.Stat == stat : v.Special == special) return v.StatId;
        return 0;
    }

    /// <summary>GetVariationRange (itemoptiondata_3.cpp:562): the first and last stat of the row, (0, 0) when none.</summary>
    (int First, int Last) VariationRange(int id) =>
        Variations().TryGetValue(id, out var v) && v.Stats.Count > 0 ? (v.Stats[0], v.Stats[^1]) : (0, 0);

    /// <summary>GetRandomOptionRange / GetRandomSpecialOptionRange (itemoptiondata_3.cpp:575, :582, :590, :597): the variation
    /// range of the stat (or, with <paramref name="stat"/> -1, the special) in the item's random option at
    /// <paramref name="rank"/> (GetRandom of FUN_14053eff0(nRank), resolved through <see cref="TryGetRandom"/>); (0, 0) when
    /// none. A GMS2 option has no statID: its range is <see cref="Gms2RollRange"/>, a rate in thousandths, rounded.</summary>
    public (int First, int Last) RandomOptionRange(ItemData d, int rank, int stat, int special)
    {
        if (!TryGetRandom(d, rank, out var r)) return (0, 0);
        if (r.Grades != null)
        {
            var (min, max) = Gms2RollRange(d, rank, stat, special, out bool rate);
            float units = rate ? 10 : 1;
            return ((int)MathF.Round(min * units), (int)MathF.Round(max * units));
        }
        return VariationRange(StatId(r, stat, special));
    }

    /// <summary>The GMS2 variation row name of a stat (or, with <paramref name="stat"/> -1, a special): its option name and Value,
    /// or Rate for a rate; null without a definition.</summary>
    internal string Gms2VariationName(int stat, int special)
    {
        var def = stat != -1 ? ((uint)stat < 0x23 ? Stats()[stat] : null) : ((uint)special < 0xcf ? Specials()[special] : null);
        if (def == null || string.IsNullOrEmpty(def.Name)) return null;
        return def.Name + ((stat != -1 ? IsStatRate(stat) : IsSpecialRate(special)) ? "Rate" : "Value");
    }

    /// <summary>The GMS2 variation table <paramref name="table"/> has a row named <paramref name="name"/> (any case).</summary>
    internal bool HasGms2Variation(string table, string name) => name != null && Gms2Variations(table).ContainsKey(name);

    /// <summary>table/itemoptionvariation_&lt;table&gt;.xml (GMS2): each &lt;option name idx0..idx17&gt; by name, any case.</summary>
    Dictionary<string, double[]> Gms2Variations(string table)
    {
        lock (gms2Variations)
        {
            if (gms2Variations.TryGetValue(table ?? "", out var rows)) return rows;
            rows = new(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Root($"table/itemoptionvariation_{table}.xml")?.Elements("option") ?? Enumerable.Empty<XElement>())
            {
                var v = new double[18];
                for (int i = 0; i < 18; i++)
                    double.TryParse((string)e.Attribute($"idx{i}"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i]);
                rows.TryAdd((string)e.Attribute("name") ?? "", v);
            }
            return gms2Variations[table ?? ""] = rows;
        }
    }

    readonly Dictionary<string, Dictionary<string, double[]>> gms2Variations = new();

    /// <summary>IsHighRollValue / IsHighRollSpecialValue (itemoptiondata_3.cpp:606, :614, :631, :639): the value is in the top
    /// band of its variation row for the item's random option at <paramref name="rank"/> (GetRandom of FUN_14053eff0(rarity),
    /// resolved through <see cref="TryGetRandom"/>); the item must be level 50 or more. The GMS2 data's band is
    /// <see cref="Gms2HighRoll"/>.</summary>
    public bool IsHighRoll(ItemData d, int rank, int stat, int special, int value)
    {
        if (d == null || (ushort)d.LevelLimit < 50) return false;
        if (!TryGetRandom(d, rank, out var r)) return false;
        if (r.Grades != null) return Gms2HighRoll(d, rank, stat, special, (stat != -1 ? IsStatRate(stat) : IsSpecialRate(special)) ? value / 1000.0f : value);
        int id = StatId(r, stat, special);
        int high = Variations().TryGetValue(id, out var v) ? v.HighStat : 0;
        if (high == 0) return false;
        var range = VariationRange(id);
        if (range.First == range.Last) return true;
        if (range.First >= value) return false;
        return value >= high;
    }

    /// <summary>Forwarding overload of <see cref="IsHighRoll(ItemData, int, int, int, int)"/> using the item data's default
    /// rank for callers whose item rarity does not change the random option code.</summary>
    public bool IsHighRoll(ItemData d, int stat, int special, int value) =>
        IsHighRoll(d, d?.Rank ?? 0, stat, special, value);

    /// <summary>CItemEnchantLimitTable::Load (itemenchantlimittable.cpp:150): the &lt;limit&gt; elements of
    /// Table/enchantLimitTable.xml picked per "slot" (FUN_14028faa0), by slot.</summary>
    Dictionary<int, EnchantLimit> Limits() => limits.Value;

    Dictionary<int, EnchantLimit> LoadLimits()
    {
        var limits = new Dictionary<int, EnchantLimit>();
        var root = Root("table/enchantlimittable.xml");
        if (root == null) return limits;
        foreach (var e in FeatureElements.Collect(packs, root, "limit", "slot"))
            limits[Int(e, "slot")] = new EnchantLimit((ushort)Int(e, "minLv"), (ushort)Int(e, "maxLv"), Int(e, "maxGrade"));
        return limits;
    }

    /// <summary>
    /// The enchant limit row of an item's slot (CItemEnchantLimitTable::Load, itemenchantlimittable.cpp:150): the level
    /// band and the highest grade the slot takes, or null when the item is not a gear item or its slot has no row.
    /// </summary>
    public (int MinLevel, int MaxLevel, int MaxGrade)? EnchantLimitOf(ItemData d)
    {
        if (d == null || d.Type != 1) return null;
        return Limits().TryGetValue(d.EquipSubtype, out var l) ? (l.MinLv, l.MaxLv, l.MaxGrade) : null;
    }

    /// <summary>
    /// CItemEnchantLimitTable::CanEnchant (itemenchantlimittable.cpp:185): an equip item that has not expired, has no
    /// unlimited enchant level, whose slot has a limit with the item's level limit inside it and the enchant level below
    /// its max grade, and whose data does not set exceptEnchant.
    /// </summary>
    public bool CanEnchant(Item item) =>
        item != null && CanEnchant(item.Data, item.ExpiryTime, item.UnlimitedEnchantLevel, item.EnchantLevel);

    /// <summary><see cref="CanEnchant(Item)"/> over an item's data and the three values it reads from the item (the expiry
    /// time, the plus level and the enchant level), for a caller that holds the raw record and makes no item.</summary>
    public bool CanEnchant(ItemData d, long expiryTime, int plusLevel, int enchantLevel)
    {
        if (d == null || d.Type != 1) return false;
        if (expiryTime > 0) return false;                                   // FUN_140525c60: 0 < FUN_140528910
        if (plusLevel > 0) return false;                                    // GetPlusLevel
        if (!Limits().TryGetValue(d.EquipSubtype, out var l)) return false;
        int level = (ushort)d.LevelLimit;                                   // GetRequiredLevel
        if (level < l.MinLv || level > l.MaxLv) return false;
        if (enchantLevel >= l.MaxGrade) return false;
        return !d.ExceptEnchant;
    }

    /// <summary>CItemEnchantLimitTable::IsMaxGrade (@0x14058e3a0, itemenchantlimittable.cpp:238): the item has data, its slot has
    /// a limit and its enchant level is that limit's max grade.</summary>
    public bool IsMaxGrade(Item item)
    {
        var d = item?.Data;
        return d != null && Limits().TryGetValue(d.EquipSubtype, out var l) && item.EnchantLevel == l.MaxGrade;
    }

    /// <summary>
    /// CItemEnchantLimitTable::FUN_14058e230 @0x14058e230 (itemenchantlimittable.cpp:218), the limit test of the enchant
    /// dialog's list (UIItemEnchantDialog::GetEnchantableItemUids): the item's slot has a limit with the required level inside
    /// it and the item data does not set exceptEnchant. Unlike <see cref="CanEnchant"/> it asks neither the item type, the lock,
    /// the plus level nor the enchant level against the max grade.
    /// </summary>
    public bool InEnchantLimit(Item item)
    {
        var d = item?.Data;
        if (d == null) return false;
        if (!Limits().TryGetValue(d.EquipSubtype, out var l)) return false;
        int level = (ushort)d.LevelLimit;
        if (level < l.MinLv || level > l.MaxLv) return false;
        return !d.ExceptEnchant;
    }

    /// <summary>
    /// LoadItemOptionConstant (itemoptiondata_3.cpp:872): every &lt;option&gt; of Table/ItemOptionConstant.xml whose feature is
    /// on (FUN_14028f5d0), by "code" (code 0 is dropped); each of its &lt;rank&gt; children that pass the same filter is one
    /// ItemOptionConstant of the code (a multimap, the ranks in file order; the client loads the options in parallel, so the
    /// order of two options with one code is not fixed). ItemOptionConstant::Load (itemoptiondata_2.cpp:1493): "grade",
    /// then for createType 3 the formula-computed rows (LoadLuaValues, itemoptiondata_2.cpp:1594), else the &lt;v&gt; children that pass
    /// the filter: an empty name is skipped, a stat name (FindStatByName) or else a special name (FUN_14081d260) keeps its
    /// "value" when it is not 0.
    /// </summary>
    /// <summary>
    /// The rank of a GMS2 item, whose file has no rank attribute: the grade of its constant option code when the code's
    /// rows (itemoption/constant/ and itemoption/rank/, feature on) all have one grade; else 0, as for a code without rows
    /// (the equips, whose codes have a row per grade 1..5, and the KMS data, which has its rank). itemoption/rank/
    /// itemoptionconstant_etc_rank.xml gives the codes 1..6 the grades 1..6, and the gem codes have one grade each.
    /// INFERRED from the data: over the 31428 ids both data sets have, the one grade is the KMS rank for 23469 of 23663
    /// items. STILL-OPEN: the GMS2 client's reader is packed, so unread.
    /// </summary>
    public int SingleGrade(int code) => singleGrades.Value.TryGetValue(code, out int grade) && grade > 0 ? grade : 0;

    Dictionary<int, int> LoadSingleGrades()
    {
        var grades = new Dictionary<int, int>();
        if (packs != null && !packs.Exists("Xml", "table/itemoptionconstant.xml"))
            foreach (var e in Gms2Rows("itemoption/constant/").Concat(Gms2Rows("itemoption/rank/")))
            {
                int c = Int(e, "code"), g = Int(e, "grade");
                if (c == 0) continue;
                grades[c] = !grades.TryGetValue(c, out int had) || had == g ? g : -1;   // -1: several grades
            }
        return grades;
    }

    Rows<List<Constant>> Constants() => constants.Value;

    /// <summary>
    /// GMS2 table/itemoptionpick.xml, the constant side (and the static one, <see cref="StaticFormulas"/>): one row per optionPickID (the item file's &lt;option optionID&gt;) and
    /// itemGrade whose constant_value lists "name,luaIndex" pairs (Option::AddRefs, GMS2_64 @0x14038db10), each a formula of the client's Lua
    /// chunk (<see cref="Gms2ConstantFormula"/>) with no stored value. An item whose constantMakeType is 2 has these options and never a row of
    /// itemoption/constant/ (ItemOptionData::FUN_1403540c0, @0x1403540c0). constant_rate is empty in all 222 rows, so it is not read. Empty on
    /// KMS. The client reads the table at 0x14038c7b0 (CItemOptionTable::LoadPick).
    /// </summary>
    Dictionary<int, List<Constant>> ParsePicks()
    {
        var picks = new Dictionary<int, List<Constant>>();
        if (packs == null || !packs.Exists("Xml", "table/itemoptionpick.xml")) return picks;
        foreach (var e in Root("table/itemoptionpick.xml").Elements("itemOptionPick"))
        {
            int id = Int(e, "optionPickID");
            if (id == 0 || !FeatureOn(e)) continue;
            var tokens = ((string)e.Attribute("constant_value") ?? "").Split(',');
            var values = new List<ConstantValue>();
            for (int i = 0; i + 1 < tokens.Length; i += 2)
            {
                if (tokens[i].Length == 0) continue;
                int stat = FindStatByName(tokens[i]);
                if (stat != -1) values.Add(new ConstantValue(stat, 0, 0, (uint)ItemData.Atoi(tokens[i + 1]), IsRef: true));
            }
            if (!picks.TryGetValue(id, out var list)) picks[id] = list = new();
            list.Add(new Constant(Int(e, "itemGrade"), values));
            staticFormulas.TryAdd((id, Int(e, "itemGrade")), ReadStaticFormulas(e));
        }
        return picks;
    }

    /// <summary>
    /// Reads now the option tables the first equipment tooltip reads: the stat and special ability names and the enchant
    /// limits (the field's prefetch, GameTables.PrefetchItemTooltip). The constant and random options are not read here: a
    /// made item's tooltip (ItemTooltip.MadeRecord) and a socket's gem line read them, from the per-install cache
    /// (<see cref="BuildCache"/>). The GMS2 single grades are read with the worn items' data (GameTables.PrefetchItems),
    /// whose per-item files ask for them.
    /// </summary>
    public void Prefetch()
    {
        Stats();
        Specials();
        Limits();
        if (!Gms2Exclusive) return;
        // a made item's static group reads these on the GMS2 data
        _ = picks.Value;
        StaticPicksOf();
        StaticRows();
    }

    Rows<List<Constant>> LoadConstants() =>
        StoreOf() is { } store ? new(FromStore(store, ConstantPiece, IndexConstants)) : new(ParseConstants());

    Dictionary<int, List<Constant>> ParseConstants()
    {
        var constants = new Dictionary<int, List<Constant>>();
        var root = Root("table/itemoptionconstant.xml");
        if (root == null)
        {
            // GMS2 has no Table/ItemOptionConstant.xml: itemoption/constant/itemoptionconstant_<x>.xml holds one <option code grade>
            // per code and grade, its values as attributes (Gms2Values), each row one rank of the code (CItemOptionTable::GetFiles and
            // LoadOptions, GMS2_64 @0x14038d1e0, @0x14038aaa0; itemoption/rank/ is no option file). The hidden additions, which the client
            // makes each time it makes the option, are in the stored value.
            foreach (var e in Gms2Rows("itemoption/constant/"))
            {
                int code = Int(e, "code");
                if (code == 0) continue;
                var values = new List<ConstantValue>();
                foreach (var v in Gms2Values(e))
                {
                    bool rate = v.Stat == -1 || IsStatRate(v.Stat) != v.OtherKind;
                    var (add, factor) = rate ? (0, 0) : Hidden(e, v.Stat);
                    values.Add(new ConstantValue(v.Stat, v.Special, rate ? v.Value : (int)AddHidden(v.Stat, v.Value, add, factor), OtherKind: v.OtherKind));
                }
                Add(code, new Constant(Int(e, "grade"), values));
            }
            return constants;
        }
        foreach (var e in root.Elements("option"))
        {
            if (!FeatureOn(e)) continue;
            int code = Int(e, "code");
            if (code == 0) continue;
            foreach (var r in e.Elements("rank"))
            {
                if (!FeatureOn(r)) continue;
                int grade = Int(r, "grade");
                if (Int(r, "createType") == 3)
                {
                    // ItemOptionConstant::LoadLuaValues (@0x1405d3490, itemoptiondata_2.cpp:1594): stat rows are
                    // ItemOptionValueRef (kept even when value is 0); special rows are plain ItemOptionValue (value != 0).
                    var refValues = new List<ConstantValue>();
                    foreach (var v in r.Elements("v"))
                    {
                        if (!FeatureOn(v)) continue;
                        string name = (string)v.Attribute("name") ?? "";
                        int value = Int(v, "value");
                        int stat = FindStatByName(name);
                        if (stat != -1) { refValues.Add(new ConstantValue(stat, 0, value, (uint)Int(v, "luaIndex"), IsRef: true)); continue; }
                        int special = FindSpecialByName(name);
                        if (special != 0 && value != 0) refValues.Add(new ConstantValue(-1, special, value));
                    }
                    Add(code, new Constant(grade, refValues));
                    continue;
                }
                var values = new List<ConstantValue>();
                foreach (var v in r.Elements("v"))
                {
                    if (!FeatureOn(v)) continue;
                    string name = (string)v.Attribute("name") ?? "";
                    if (name.Length == 0) continue;
                    int value = Int(v, "value");
                    int stat = FindStatByName(name);
                    if (stat != -1) { if (value != 0) values.Add(new ConstantValue(stat, 0, value)); continue; }
                    int special = FindSpecialByName(name);
                    if (special != 0 && value != 0) values.Add(new ConstantValue(-1, special, value));
                }
                Add(code, new Constant(grade, values));
            }
        }
        return constants;

        void Add(int code, Constant c)
        {
            if (!constants.TryGetValue(code, out var list)) constants[code] = list = new();
            list.Add(c);
        }
    }

    /// <summary>True when the item's optionID has pick rows and its constantMakeType is 2 (GMS2).</summary>
    bool HasPickRow(ItemData d) => d.ConstantMakeType == 2 && HasPickRowIgnoringMakeType(d);

    /// <summary>True when the item's optionID has pick rows, whatever its constantMakeType (the tests).</summary>
    internal bool HasPickRowIgnoringMakeType(ItemData d) => d.OptionId != 0 && picks.Value.ContainsKey(d.OptionId);

    /// <summary>True when the item's constant code has rows (<see cref="ConstantOptions"/>) or, for a GMS2 item whose constantMakeType is 2, its
    /// optionID has pick rows (<see cref="ParsePicks"/>): the items for which a constant option can resolve at all. The rest (GMS2 weapons
    /// whose code is 1, 3 or 4 and whose constantMakeType is not 2) have no data to resolve from.</summary>
    public bool HasConstantSource(ItemData d) =>
        d != null && (d.IsGms2File && d.ConstantMakeType == 2 ? HasPickRow(d) : Constants().TryGetValue(d.ConstantId, out _));

    /// <summary>
    /// ApplyConstantOptions (itemoptiondata_3.cpp:413) on a fresh option: the values FindConstantOption (:485) picks for
    /// the item's constantId at <paramref name="rank"/>, the last rank of the code whose grade is not above it, as
    /// FUN_1405d2e70 (itemoptiondata_2.cpp:1536) sets them in option group 0: a value above 0, the last of a stat or
    /// special winning (SetAt). Empty without a rank. A GMS2 item has only the row of just this rank. One number per option, so without a GMS2 row's options of the other kind
    /// (<see cref="ConstantOptionValues"/> has them).
    /// </summary>
    public (Dictionary<int, int> Stat, Dictionary<int, int> Special)? ConstantOptions(ItemData d, int rank)
    {
        var stat = new Dictionary<int, int>();
        var special = new Dictionary<int, int>();
        foreach (var (cv, v) in PickedConstants(d, rank))
        {
            if (cv.OtherKind) continue;
            if (cv.Stat != -1) stat[cv.Stat] = v; else special[cv.Special] = v;
        }
        return (stat, special);
    }

    /// <summary>
    /// The options of <see cref="ConstantOptions"/> as an item record has them, in the client's map order, the stats first: of a GMS2 item
    /// each with its value and its rate, whatever the option's usual kind (39 gems have wapmin/wapmax_rate_base), of a KMS item the number.
    /// </summary>
    public List<(int Stat, int Special, OptionValue Value)> ConstantOptionValues(ItemData d, int rank)
    {
        var all = new Dictionary<(int Stat, int Special), OptionValue>();
        foreach (var (cv, v) in PickedConstants(d, rank))
        {
            var key = (cv.Stat, cv.Stat != -1 ? 0 : cv.Special);
            var now = all.GetValueOrDefault(key, new(0, 0, d.IsGms2File));
            bool rate = d.IsGms2File && (cv.Stat != -1 ? IsStatRate(cv.Stat) : IsSpecialRate(cv.Special)) != cv.OtherKind;
            all[key] = rate ? now with { Rate = v / 1000.0f } : now with { Value = v };
        }
        var list = new List<(int, int, OptionValue)>(all.Count);
        foreach (int s in ItemTooltip.AtlMapOrder(all.Keys.Where(k => k.Stat != -1).Select(k => k.Stat))) list.Add((s, 0, all[(s, 0)]));
        foreach (int s in ItemTooltip.AtlMapOrder(all.Keys.Where(k => k.Stat == -1).Select(k => k.Special))) list.Add((-1, s, all[(-1, s)]));
        return list;
    }

    /// <summary>The values of the constant row an item gets at a rank (<see cref="ConstantOptions"/>) that are set, in file order.</summary>
    IEnumerable<(ConstantValue Row, int Value)> PickedConstants(ItemData d, int rank) =>
        d is { IsGms2File: true } ? Gms2PickedConstants(d, rank) : KmsPickedConstants(d, rank);

    /// <summary>CItemOptionTable::MakeGroup (GMS2_64 @0x14038d490): the row of the code FUN_1403540c0 (@0x1403540c0) gives, of just this grade.</summary>
    IEnumerable<(ConstantValue Row, int Value)> Gms2PickedConstants(ItemData d, int rank)
    {
        if (d.ConstantMakeType == 2 ? !picks.Value.TryGetValue(d.OptionId, out var rows) : !Constants().TryGetValue(d.ConstantId, out rows)) yield break;
        Constant row = null;
        foreach (var c in rows)
            if (c.Grade == rank) row = c;
        if (row == null) yield break;
        foreach (var cv in row.Values)
        {
            long value = cv.IsRef ? Gms2ConstantFormula.Value(cv.Stat, cv.LuaIndex, ItemOptionConstantFormula.Of(d), d.OptionRandom, rank, (ushort)d.LevelLimit) : cv.Value;
            if (value > 0) yield return (cv, (int)value);      // CItemOption::TrySetStatOption (@0x14037b4a0): not one of 0 or below
        }
    }

    IEnumerable<(ConstantValue Row, int Value)> KmsPickedConstants(ItemData d, int rank)
    {
        if (d == null) yield break;
        if (!Constants().TryGetValue(d.ConstantId, out var list)) yield break;
        Constant pick = null;
        int best = 0;
        foreach (var c in list)
            if (rank >= c.Grade && rank >= best) { pick = c; best = c.Grade; }
        if (pick == null) yield break;
        foreach (var cv in pick.Values)
        {
            int v = cv.IsRef ? ItemOptionConstantFormula.ResolveValue(d, cv.Stat, cv.LuaIndex, cv.Value, rank) : cv.Value;
            if (v > 0) yield return (cv, v);                // vfunc_1: FUN_1405d2e70 skips values <= 0
        }
    }

    static readonly int[] Rates20 = { 0, 10000, 10000, 10000, 5000, 5000, 5000, 2500, 2500, 2500, 2000, 2000, 1000, 500, 200, 100 };
    static readonly int[] Rates38 = { 0, 10000, 10000, 10000, 5000, 5000, 5000, 2500, 2500, 2500, 2000, 3334, 2000, 2000, 1250, 1250 };

    /// <summary>FUN_140528f90 (item.cpp): the enchant gauge step of the next level (<paramref name="level"/> + 1): with a
    /// charge, version 0 reads the first rate table and version 1 the second (any other version 0); without a charge the
    /// second. 0 past level 15.</summary>
    public static int EnchantStep(int level, int charge, int version)
    {
        int lv = level + 1;
        if ((uint)(lv - 1) >= 15) return 0;
        if (charge != 0) return version == 0 ? Rates20[lv] : version == 1 ? Rates38[lv] : 0;
        return Rates38[lv];
    }

}
