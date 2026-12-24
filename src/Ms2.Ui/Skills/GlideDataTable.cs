using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Ui.Skills;

/// <summary>
/// A &lt;glide&gt; row of Table/glideData.xml (SkillGlideData, read by SkillGlideData::Load @0x140802830,
/// skillleveldata.cpp:387-408): the StateGlide motion, effects and sequences of one glide id. A missing attribute keeps 0 / "" /
/// false.
/// </summary>
public sealed class GlideData
{
    public int Id;
    public float Gravity, HeightLimit, HorizontalAccelerate, HorizontalVelocity, VerticalAccelerate, VerticalVelocity,
        VerticalVibrateAmplitude, VerticalVibrateFrequency, GlideVerticalAccelerateLimit, GlideHorizontalAccelerateLimit;
    public string EffectRun = "", EffectIdle = "", AniIdle = "", AniRun = "";
    public bool OnGroundDisable;
    public int NameTagOffset;
    /// <summary>How far the glide moves the HP bar: the KMS client sets it from nameTagOffset too (stateglide.cpp:150-151), the
    /// GMS2 client from &lt;kinds offsetHPBar&gt; (StateGlide::vfunc_4, stateglide.cpp).</summary>
    public int HpBarOffset;

    /// <summary>SkillGlideData::Load @0x140802830.</summary>
    public static GlideData Load(XElement e) => new()
    {
        Id = (int)Xml.UInt(e, "id"),
        Gravity = Xml.Float(e, "gravity"),
        HeightLimit = Xml.Float(e, "heightLimit"),
        HorizontalAccelerate = Xml.Float(e, "horizontalAccelerate"),
        HorizontalVelocity = Xml.Float(e, "horizontalVelocity"),
        VerticalAccelerate = Xml.Float(e, "verticalAccelerate"),
        VerticalVelocity = Xml.Float(e, "verticalVelocity"),
        VerticalVibrateAmplitude = Xml.Float(e, "verticalVibrateAmplitude"),
        VerticalVibrateFrequency = Xml.Float(e, "verticalVibrateFrequency"),
        GlideVerticalAccelerateLimit = Xml.Float(e, "glideVerticalAccelerateLimit"),
        GlideHorizontalAccelerateLimit = Xml.Float(e, "glideHorizontalAccelerateLimit"),
        EffectRun = (string)e.Attribute("effectRun") ?? "",
        EffectIdle = (string)e.Attribute("effectIdle") ?? "",
        AniIdle = (string)e.Attribute("aniIdle") ?? "",
        AniRun = (string)e.Attribute("aniRun") ?? "",
        OnGroundDisable = Xml.GetBool(e, "onGroundDisable", false),
        NameTagOffset = Xml.Int(e, "nameTagOffset"),
        HpBarOffset = Xml.Int(e, "nameTagOffset"),
    };

    /// <summary>
    /// One level's &lt;glideProperty&gt; of a GMS2 per-skill file (SkillGlideData::LoadGlideProperty @gms 0x1404665c0) and its
    /// &lt;kinds offsetNameTag offsetHPBar&gt;, in the units StateGlide::Set (@gms 0x140c66400) and Reset (@gms 0x140c66050) hand
    /// to the move: gravity / 10, speeds / accelerations / amplitude / 100 (cm/s to m/s), frequency / 1000 (ms to s),
    /// heightLimit unchanged (field units), as the KMS Table/glideData.xml holds them. A level without the element keeps the
    /// block's zeros and empty names (<paramref name="e"/> null).
    /// </summary>
    public static GlideData LoadGms2(int id, XElement kinds, XElement e) => e == null ? new()
    {
        Id = id,
        NameTagOffset = kinds != null ? Xml.Int(kinds, "offsetNameTag") : 0,
        HpBarOffset = kinds != null ? Xml.Int(kinds, "offsetHPBar") : 0,
    } : new()
    {
        Id = id,
        Gravity = Xml.Float(e, "gravity") * 0.1f,
        HeightLimit = Xml.Float(e, "heightLimit"),
        HorizontalAccelerate = Xml.Float(e, "horizontalAccelerate") * 0.01f,
        HorizontalVelocity = Xml.Float(e, "horizontalVelocity") * 0.01f,
        VerticalAccelerate = Xml.Float(e, "verticalAccelerate") * 0.01f,
        VerticalVelocity = Xml.Float(e, "verticalVelocity") * 0.01f,
        VerticalVibrateAmplitude = Xml.Float(e, "verticalVibrateAmplitude") * 0.01f,
        VerticalVibrateFrequency = Xml.Float(e, "verticalVibrateFrequency") * 0.001f,
        GlideVerticalAccelerateLimit = Xml.Float(e, "glideVerticalAccelerateLimit") * 0.01f,
        GlideHorizontalAccelerateLimit = Xml.Float(e, "glideHorizontalAccelerateLimit") * 0.01f,
        EffectRun = (string)e.Attribute("effectRun") ?? "",
        EffectIdle = (string)e.Attribute("effectIdle") ?? "",
        AniIdle = (string)e.Attribute("aniIdle") ?? "",
        AniRun = (string)e.Attribute("aniRun") ?? "",
        OnGroundDisable = Xml.GetBool(e, "onGroundDisable", false),
        NameTagOffset = kinds != null ? Xml.Int(kinds, "offsetNameTag") : 0,
        HpBarOffset = kinds != null ? Xml.Int(kinds, "offsetHPBar") : 0,
    };
}

/// <summary>
/// SkillDataTable's glide rows (m_glides, SkillDataTable::LoadGlideData @0x1407eef70, skilloverlapcompare.cpp:1382-1401): each
/// &lt;glide&gt; under &lt;ms2&gt; of Table/glideData.xml by id, the first row of an id kept (unordered_map::insert). On a data
/// set without Table/glideData.xml (GMS2) the glide belongs to the skill level (StateGlide::Set @gms 0x140c66400 takes the
/// level row's block): each per-skill file whose &lt;basic&gt;&lt;kinds state="gosGlide"/&gt; gives a row per &lt;level value&gt;.
/// Set falls back to the Glide_* constants without a level row, but StateMoveSkill::vfunc_38 (@gms 0x140c77160) has sent the
/// state to StateFall by then, so they are never used.
/// </summary>
public sealed class GlideDataTable
{
    const string CachePiece = "glidedata";
    static string CacheBuild => CacheStore.Build(typeof(GlideDataTable).Assembly, typeof(GameStrings).Assembly);
    static readonly PackCache<GlideDataTable> shared = new();

    readonly Dictionary<int, GlideData> rows = new();
    /// <summary>The GMS2 rows by skill and level (<see cref="LevelKey"/>); empty on a set with Table/glideData.xml.</summary>
    readonly Dictionary<long, GlideData> levels = new();

    static long LevelKey(int skill, int level) => (long)skill << 16 | (ushort)level;

    /// <summary>The rows belong to skill levels (GMS2), not to the glide ids of items (KMS).</summary>
    public bool PerSkill => levels.Count != 0;
    /// <summary>The GMS2 rows with their skill and level.</summary>
    public IEnumerable<(int Skill, int Level, GlideData Row)> LevelRows
    {
        get { foreach (var (k, row) in levels) yield return ((int)(k >> 16), (int)(k & 0xffff), row); }
    }

    public static readonly GlideDataTable Empty = new();

    public int Count => rows.Count;
    public IEnumerable<GlideData> Rows => rows.Values;

    static string TableEntry(PackSet packs) =>
        packs.Exists("Xml", "table/glidedata.xml") ? "table/glidedata.xml"
        : packs.Exists("Xml", "table/glideData.xml") ? "table/glideData.xml" : null;

    public static GlideDataTable Load(PackSet packs)
    {
        if (packs == null) return Empty;
        if (TableEntry(packs) is { } path) return Load(GameStrings.Parse(packs.Read("Xml", path)));
        return CacheStore.Load(packs, CachePiece, "", CacheBuild, () => LoadFromPerSkillFiles(packs), _ => { });
    }

    /// <summary>The pack set's glide table, shared for the session and loaded from the install's cache store when Table/glideData.xml is absent.</summary>
    public static GlideDataTable Shared(PackSet packs) =>
        packs == null ? Empty : shared.GetValue(packs, static p => Load(p));

    /// <summary>Writes the install cache file for per-skill glide rows at setup (no-op when Table/glideData.xml exists).</summary>
    public static bool BuildCache(PackSet packs, CacheStore cache) =>
        packs != null && TableEntry(packs) == null && cache.Ensure(CachePiece, "", CacheBuild, () => LoadFromPerSkillFiles(packs));

    public static GlideDataTable Load(XDocument doc)
    {
        var root = doc?.Root?.Name == "ms2" ? doc.Root : null;
        if (root == null) return Empty;
        var t = new GlideDataTable();
        foreach (var g in root.Elements("glide"))
        {
            var row = GlideData.Load(g);
            t.rows.TryAdd(row.Id, row);
        }
        return t;
    }

    /// <summary>Reads GMS2 per-skill &lt;glideProperty&gt; rows from skill/&lt;nn&gt;/&lt;id&gt;.xml when Table/glideData.xml is absent.</summary>
    static GlideDataTable LoadFromPerSkillFiles(PackSet packs)
    {
        GlideDataTable t = null;
        foreach (var entry in packs.List("Xml"))
        {
            if (PerSkillFile.Id(entry) is not { } idText) continue;
            var bytes = packs.Read("Xml", entry);
            if (bytes.AsSpan().IndexOf("gosGlide"u8) < 0) continue;
            var root = GameStrings.Parse(bytes)?.Root;
            if (root?.Name != "ms2") continue;
            var kinds = root.Element("basic")?.Element("kinds");
            if ((string)kinds?.Attribute("state") != "gosGlide") continue;
            if (!int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) continue;
            foreach (var level in root.Elements("level"))
            {
                var row = GlideData.LoadGms2(id, kinds, level.Element("glideProperty"));
                t ??= new GlideDataTable();
                t.rows.TryAdd(id, row);
                t.levels.TryAdd(LevelKey(id, Xml.Int(level, "value")), row);
            }
        }
        return t ?? Empty;
    }

    /// <summary>A table with one GMS2 row (tests).</summary>
    internal static GlideDataTable OfLevels(int skill, int level, GlideData row)
    {
        var t = new GlideDataTable();
        t.rows[skill] = t.levels[LevelKey(skill, level)] = row;
        return t;
    }

    /// <summary>SkillDataTable::GetGlideData @0x1407ee470 (skilloverlapcompare.cpp:1267): the row of the id, null without one.</summary>
    public GlideData Find(int id) => rows.TryGetValue(id, out var g) ? g : null;

    /// <summary>The row a glide state runs on: KMS by the glide id of the item (GetGlideData, stateglide.cpp:290-301), GMS2 by the
    /// skill and its level (StateGlide::Set @gms 0x140c66400).</summary>
    public GlideData Find(int glideId, int skill, int level) =>
        !PerSkill ? Find(glideId) : levels.TryGetValue(LevelKey(skill, level), out var g) ? g : null;
}
