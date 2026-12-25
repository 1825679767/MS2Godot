using System.Globalization;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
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
    public static GlideData Load(TableXml.Node e) => new()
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
        EffectRun = e["effectRun"] ?? "",
        EffectIdle = e["effectIdle"] ?? "",
        AniIdle = e["aniIdle"] ?? "",
        AniRun = e["aniRun"] ?? "",
        OnGroundDisable = Xml.GetBool(e, "onGroundDisable", false),
        NameTagOffset = Xml.Int(e, "nameTagOffset"),
        HpBarOffset = Xml.Int(e, "nameTagOffset"),
    };

    /// <summary>
    /// One level's &lt;glideProperty&gt; of a GMS2 per-skill file (SkillGlideData::LoadGlideProperty @gms 0x1404665c0) and its
    /// &lt;kinds offsetNameTag offsetHPBar&gt;, in the units StateGlide::Set (@gms 0x140c66400) and Reset (@gms 0x140c66050) hand
    /// to the move: gravity / 10, speeds / accelerations / amplitude / 100 (cm/s to m/s), frequency / 1000 (ms to s),
    /// heightLimit unchanged (field units), as the KMS Table/glideData.xml holds them. A level without the element keeps the
    /// block's zeros and empty names (<paramref name="e"/> not there).
    /// </summary>
    public static GlideData LoadGms2(int id, TableXml.Node kinds, TableXml.Node e) => !e.Exists ? new()
    {
        Id = id,
        NameTagOffset = kinds.Exists ? Xml.Int(kinds, "offsetNameTag") : 0,
        HpBarOffset = kinds.Exists ? Xml.Int(kinds, "offsetHPBar") : 0,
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
        EffectRun = e["effectRun"] ?? "",
        EffectIdle = e["effectIdle"] ?? "",
        AniIdle = e["aniIdle"] ?? "",
        AniRun = e["aniRun"] ?? "",
        OnGroundDisable = Xml.GetBool(e, "onGroundDisable", false),
        NameTagOffset = kinds.Exists ? Xml.Int(kinds, "offsetNameTag") : 0,
        HpBarOffset = kinds.Exists ? Xml.Int(kinds, "offsetHPBar") : 0,
    };
}

/// <summary>
/// SkillDataTable's glide rows (m_glides, SkillDataTable::LoadGlideData @0x1407eef70, skilloverlapcompare.cpp:1382-1401): each
/// &lt;glide&gt; under &lt;ms2&gt; of Table/glideData.xml by id, the first row of an id kept (unordered_map::insert). On a data
/// set without Table/glideData.xml (GMS2) the glide belongs to the skill level (StateGlide::Set @gms 0x140c66400 takes the
/// level row's block): a per-skill file whose &lt;basic&gt;&lt;kinds state="gosGlide"/&gt; gives a row per &lt;level value&gt;, read when
/// its skill is asked for.
/// Set falls back to the Glide_* constants without a level row, but StateMoveSkill::vfunc_38 (@gms 0x140c77160) has sent the
/// state to StateFall by then, so they are never used.
/// </summary>
public sealed class GlideDataTable
{
    static readonly PackCache<GlideDataTable> shared = new();

    readonly Dictionary<int, GlideData> rows = new();
    /// <summary>GMS2: a skill's rows with their levels, in its file's order, read when the skill is asked for; empty for a skill without a glide.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<int, (int Level, GlideData Row)[]> bySkill = new();
    readonly PackSet packs;

    GlideDataTable(bool perSkill = false, PackSet packs = null) { PerSkill = perSkill; this.packs = packs; }

    /// <summary>The rows belong to skill levels (GMS2), not to the glide ids of items (KMS).</summary>
    public bool PerSkill { get; }
    /// <summary>The GMS2 rows with their skill and level: reads every skill's file (the data sweeps).</summary>
    public IEnumerable<(int Skill, int Level, GlideData Row)> LevelRows => Skills().SelectMany(id => Levels(id).DistinctBy(l => l.Level).Select(l => (id, l.Level, l.Row)));

    IEnumerable<int> Skills()
    {
        if (packs == null) return bySkill.Keys;
        var ids = packs.List("Xml").Select(PerSkillFile.Id).Where(id => id != null).Select(id => int.Parse(id, CultureInfo.InvariantCulture)).ToArray();
        Parallel.ForEach(ids, id => Levels(id));
        return ids;
    }

    public static readonly GlideDataTable Empty = new();

    public int Count => Rows.Count();
    public IEnumerable<GlideData> Rows => PerSkill ? Skills().Select(Find).Where(r => r != null) : rows.Values;

    static string TableEntry(PackSet packs) =>
        packs.Exists("Xml", "table/glidedata.xml") ? "table/glidedata.xml"
        : packs.Exists("Xml", "table/glideData.xml") ? "table/glideData.xml" : null;

    public static GlideDataTable Load(PackSet packs) =>
        packs == null ? Empty : TableEntry(packs) is { } path ? Load(TableXml.Read(packs, "Xml", path)) : new GlideDataTable(true, packs);

    /// <summary>The pack set's glide table, shared for the session.</summary>
    public static GlideDataTable Shared(PackSet packs) =>
        packs == null ? Empty : shared.GetValue(packs, static p => Load(p));

    public static GlideDataTable Load(TableXml doc)
    {
        var root = doc?.Root ?? default;
        if (!root.Is("ms2")) return Empty;
        var t = new GlideDataTable();
        foreach (var g in root.Elements("glide"))
        {
            var row = GlideData.Load(g);
            t.rows.TryAdd(row.Id, row);
        }
        return t;
    }

    /// <summary>The &lt;glideProperty&gt; rows of a GMS2 skill's own file, skill/&lt;first two digits of the 8-digit id&gt;/&lt;id&gt;.xml.</summary>
    (int Level, GlideData Row)[] Levels(int skill) => bySkill.GetOrAdd(skill, static (id, packs) =>
    {
        var file = string.Create(CultureInfo.InvariantCulture, $"skill/{id / 1000000:00}/{id:00000000}.xml");
        if (id <= 0 || packs == null || !packs.Exists("Xml", file)) return Array.Empty<(int, GlideData)>();
        var bytes = packs.Read("Xml", file);
        if (bytes.AsSpan().IndexOf("gosGlide"u8) < 0) return Array.Empty<(int, GlideData)>();
        using var table = TableXml.Read(bytes);
        var kinds = table.Root.Element("basic").Element("kinds");
        if (!table.Root.Is("ms2") || kinds["state"] != "gosGlide") return Array.Empty<(int, GlideData)>();
        var levels = new List<(int, GlideData)>();
        foreach (var level in table.Root.Elements("level"))
            levels.Add((Xml.Int(level, "value"), GlideData.LoadGms2(id, kinds, level.Element("glideProperty"))));
        return levels.ToArray();
    }, packs);

    /// <summary>A table with one GMS2 row (tests).</summary>
    internal static GlideDataTable OfLevels(int skill, int level, GlideData row)
    {
        var t = new GlideDataTable(true);
        t.bySkill[skill] = new[] { (level, row) };
        return t;
    }

    /// <summary>SkillDataTable::GetGlideData @0x1407ee470 (skilloverlapcompare.cpp:1267): the row of the id, null without one (GMS2: the
    /// first level's of the skill).</summary>
    public GlideData Find(int id) => PerSkill ? Levels(id) is { Length: > 0 } levels ? levels[0].Row : null : rows.TryGetValue(id, out var g) ? g : null;

    /// <summary>The row a glide state runs on: KMS by the glide id of the item (GetGlideData, stateglide.cpp:290-301), GMS2 by the
    /// skill and its level (StateGlide::Set @gms 0x140c66400).</summary>
    public GlideData Find(int glideId, int skill, int level)
    {
        if (!PerSkill) return Find(glideId);
        foreach (var (at, row) in Levels(skill)) if (at == level) return row;
        return null;
    }
}
