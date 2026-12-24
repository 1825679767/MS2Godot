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
    };

    /// <summary>
    /// A GMS2 per-skill file's &lt;glideProperty&gt; (SkillGlideData::LoadGlideProperty @0x140802a40) and &lt;kinds
    /// offsetNameTag&gt; scaled into KMS Table/glideData.xml units: gravity / 10, speeds / accelerations / amplitude / 100
    /// (cm/s to m/s), frequency / 1000 (ms to s), heightLimit unchanged (field units). The global reader
    /// (SkillGlideData::LoadGlideProperty @gms 0x1404665c0, skillglidedata_gms2.cpp:27) keeps the numbers as they are written,
    /// a block per level, and scales them where they are used; the scales here are INFERRED from the data: every numeric
    /// field and nameTagOffset matches KMS Table/glideData.xml across all 154 shared ids.
    /// </summary>
    public static GlideData LoadGms2(int id, XElement kinds, XElement e) => new()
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
    };
}

/// <summary>
/// SkillDataTable's glide rows (m_glides, SkillDataTable::LoadGlideData @0x1407eef70, skilloverlapcompare.cpp:1382-1401): each
/// &lt;glide&gt; under &lt;ms2&gt; of Table/glideData.xml by id, the first row of an id kept (unordered_map::insert). On a data
/// set without Table/glideData.xml (GMS2), reads each per-skill file whose &lt;basic&gt;&lt;kinds state="gosGlide"/&gt; carries a
/// &lt;level&gt;&lt;glideProperty/&gt; keyed by the skill id (SkillLevelData's
/// m_glide @gms, skillleveldata_gms2.cpp:245).
/// </summary>
public sealed class GlideDataTable
{
    const string CachePiece = "glidedata";
    static string CacheBuild => CacheStore.Build(typeof(GlideDataTable).Assembly, typeof(GameStrings).Assembly);
    static readonly PackCache<GlideDataTable> shared = new();

    readonly Dictionary<int, GlideData> rows = new();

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
            var gp = root.Element("level")?.Element("glideProperty");
            if (gp == null || !int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out int id)) continue;
            t ??= new GlideDataTable();
            t.rows.TryAdd(id, GlideData.LoadGms2(id, kinds, gp));
        }
        return t ?? Empty;
    }

    /// <summary>SkillDataTable::GetGlideData @0x1407ee470 (skilloverlapcompare.cpp:1267): the row of the id, null without one.</summary>
    public GlideData Find(int id) => rows.TryGetValue(id, out var g) ? g : null;
}
