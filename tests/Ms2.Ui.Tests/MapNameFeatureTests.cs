using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The client's string tables hold only the rows IsElementAvailable (commonutil.cpp:1047) lets through: CStringTable::Load
/// (stringtable.cpp:615) and its table loaders (stringtable.cpp:1034-1150) skip a &lt;key&gt; whose locale is not the client's or whose
/// feature is off. A map's name is such a row (table 3), so the world map's labels, its search and every other map-name
/// reader never see a feature-off name (GitHub issue #40: the GMS2 data's "MAPNAME_02000554_NAME:[F]EpicApocalypse01" row,
/// feature EpicApocalypse01 off for NA).
/// </summary>
[DataFixture]
public class MapNameFeatureTests
{
    const int EpicApocalypseField = 2000554;

    static string Id(int mapId) => mapId.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Every row of the mapname table (string/&lt;lang&gt;/mapname.xml and its _n parts) in the languages the table reads, as (id, name, available).</summary>
    static List<(string Id, string Name, bool Available)> RawRows(PackSet packs, GameStrings strings, string table = "mapname", string attr = "name")
    {
        var files = new System.Text.RegularExpressions.Regex(@"^string/(" + string.Join("|", strings.Languages) + @")/" + table + @"(_\d+)?\.xml$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var rows = new List<(string, string, bool)>();
        foreach (var entry in packs.List("Xml").Where(n => files.IsMatch(n)))
            foreach (var r in Ms2.Formats.Text.XmlRows.Elements(packs.Read("Xml", entry), "key"))
                if (r.GetAttribute("id") is { } id)
                    rows.Add((id, r.GetAttribute(attr), FeatureElements.IsAvailable(packs, r.GetAttribute("locale") ?? "", r.GetAttribute("feature") ?? "")));
        return rows;
    }

    /// <summary>Whole list: no id of the table gets its name from a row the client's gate drops, and an id with no available row has no name.</summary>
    static void EveryRowIsGated(string data, out int offIds, out int total, out int markers)
    {
        using var packs = new PackSet(data);
        var strings = new GameStrings(packs, "en");
        var names = strings.Table("mapname", "name");
        var raw = RawRows(packs, strings);
        var byId = raw.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.ToList());
        offIds = 0;
        markers = 0;
        total = byId.Count;
        foreach (var (id, rows) in byId)
        {
            bool anyOn = rows.Any(r => r.Available);
            if (!anyOn)
            {
                offIds++;
                Assert.That(names.ContainsKey(id), Is.False, $"{id}: every row is feature-off, the client has no name for it");
            }
            else if (rows.All(r => !r.Available || GameStrings.IsUntranslated(r.Name)))
            {
                // no language has a real text: the id has no name, never the raw key
                Assert.That(names.ContainsKey(id), Is.False, $"{id}: only a marker, no name");
                markers++;
            }
            else
            {
                Assert.That(names.TryGetValue(id, out var n), Is.True, id);
                Assert.That(rows.Any(r => r.Available && r.Name == n), Is.True, $"{id}: the name comes from an available row");
                Assert.That(GameStrings.IsUntranslated(n), Is.False, $"{id}: a real text of another language is used over the marker");
            }
        }
        Assert.That(names.Keys.All(byId.ContainsKey), Is.True, "no name without a row");
        TestContext.Out.WriteLine($"{data}: {total} map ids, {offIds} with every row feature-off, {markers} with only a marker, {names.Count} names");
    }

    [Test, GameData("gms2")]
    public void TheGms2MapNamesLeaveOutFeatureOffRows()
    {
        var data = RcGap.Data("MS2_GMS2_DATA");
        EveryRowIsGated(data, out int off, out _, out _);
        TestContext.Out.WriteLine($"{off} map ids with every row feature-off");
    }

    /// <summary>
    /// Whole list: every table of table/string.xml (the client's string tables, 83 keys), not only the map names. In each one,
    /// an id whose every row is feature-off or of another locale has no entry, and an id with an available row has one of
    /// them. Counts the ids dropped per data set.
    /// </summary>
    [GameData]
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    public void EveryClientStringTableDropsItsFeatureOffRows(string variable)
    {
        string data = variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);
        using var packs = new PackSet(data);
        var strings = new GameStrings(packs, "en");
        var path = Ms2.Formats.Pack.TablePath.Resolve(packs, "string.xml");
        Assert.That(path, Is.Not.Null);
        var tables = Ms2.Formats.Text.XmlRows.Elements(packs.Read("Xml", path), "key")
            .Where(k => k.GetAttribute("name") != null && FeatureElements.IsAvailable(packs, k.GetAttribute("locale") ?? "", k.GetAttribute("feature") ?? ""))
            .Select(k => k.GetAttribute("name")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int checkedTables = 0, droppedIds = 0, totalIds = 0;
        foreach (var name in tables)
        {
            // the value attribute: the first one a row of the table has besides its id, locale and feature
            string attr = null;
            foreach (var lang in strings.Languages)
            {
                var entry = $"string/{lang}/{name.ToLowerInvariant()}.xml";
                if (!packs.Exists("Xml", entry)) continue;
                attr = GameStrings.Parse(packs.Read("Xml", entry)).Descendants("key")
                    .SelectMany(r => r.Attributes().Select(a => a.Name.LocalName)).FirstOrDefault(a => a is not ("id" or "locale" or "feature" or "class"));
                if (attr != null) break;
            }
            if (attr == null) continue;
            var rows = RawRows(packs, strings, name.ToLowerInvariant(), attr);
            if (rows.Count == 0) continue;
            var table = strings.Table(name.ToLowerInvariant(), attr);
            var byId = rows.GroupBy(r => r.Id).ToList();
            foreach (var g in byId)
            {
                // a row with no text is skipped too (stringtable.cpp:1102), except in the race name loader
                bool race = name.Equals("racename", StringComparison.OrdinalIgnoreCase);
                bool on = g.Any(r => r.Available && (race || !string.IsNullOrEmpty(r.Name)));
                // a bare placeholder key (NPCTITLE_11004101_NAME) is no text for an id whose row in another language is empty
                if (on && !race && g.Any(r => r.Available && string.IsNullOrEmpty(r.Name))
                    && g.Where(r => r.Available && !string.IsNullOrEmpty(r.Name)).All(r => System.Text.RegularExpressions.Regex.IsMatch(r.Name, "^[A-Z]+_[0-9]+_[A-Z]+$")))
                    on = false;
                // a marker no language has a real text for is no text either
                if (on && g.Any(r => r.Available && !string.IsNullOrEmpty(r.Name))
                    && g.Where(r => r.Available && !string.IsNullOrEmpty(r.Name)).All(r => GameStrings.IsUntranslated(r.Name)))
                    on = false;
                Assert.That(table.ContainsKey(g.Key), Is.EqualTo(on), $"{name} {g.Key}");
                if (!on) droppedIds++;
            }
            totalIds += byId.Count;
            checkedTables++;
        }
        TestContext.Out.WriteLine($"{variable}: {checkedTables} tables checked, {totalIds} ids, {droppedIds} ids dropped by the feature or locale");
        Assert.That(checkedTables, Is.GreaterThan(20));
    }

    /// <summary>
    /// Whole list: stringCommon.xml is not a table of table/string.xml, but its reader skips the same rows
    /// (CommonString::LoadCommon @0x140259340, commonstringtable.cpp:5054-5055: IsElementAvailable on each &lt;key&gt;). A key
    /// whose every row is of another locale or a feature that is off has no common text, and a key with an available row
    /// takes its text from one (the KMS data holds rows of other locales for the same key, the GMS2 data drum instrument
    /// names of a feature that is off).
    /// </summary>
    [GameData]
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    public void TheCommonStringsDropRowsTheClientSkips(string variable)
    {
        string data = variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);
        using var packs = new PackSet(data);
        var strings = new GameStrings(packs, "en");
        var common = strings.CommonTables().Common;
        var rows = RawRows(packs, strings, "stringcommon", "value");
        int off = 0;
        foreach (var g in rows.GroupBy(r => r.Id))
        {
            // an available row that is only the placeholder key (STRINGCOMMON_<KEY>_VALUE) is no text: the id reads as missing
            bool on = g.Any(r => r.Available && !System.Text.RegularExpressions.Regex.IsMatch(r.Name ?? "", "^STRINGCOMMON_[A-Z0-9_]+_VALUE$"));
            Assert.That(common.ContainsKey(g.Key), Is.EqualTo(on), g.Key);
            if (on) Assert.That(g.Any(r => r.Available && r.Name == common[g.Key]), Is.True, $"{g.Key}: the text comes from an available row");
            if (g.Any(r => !r.Available)) off++;
        }
        TestContext.Out.WriteLine($"{variable}: {rows.Count} rows, {off} keys with a row the client skips");
        Assert.That(off, Is.GreaterThan(0), "the data has rows the gate skips");
    }

    [Test, GameData("kms")]
    public void TheKmsMapNamesKeepRowsOfFeaturesThatAreOn()
    {
        var data = RcGap.KmsData();
        EveryRowIsGated(data, out _, out int total, out _);
        Assert.That(total, Is.GreaterThan(1000));
        using var packs = new PackSet(data);
        Assert.That(LobbyFeatures.IsEnabledByName(packs, "EpicApocalypse01"), Is.True, "the feature is on for KR");
        var name = GameTables.Shared(packs, "en").MapName(EpicApocalypseField);
        Assert.That(name, Is.Not.Null.And.Not.Empty, "the field keeps its name");
        Assert.That(name, Does.Not.Contain(":[F]"), "the other language's text, not the placeholder row of the en table");
    }

    [GameData]
    [DataCase("MS2_GMS2_DATA")]
    [DataCase("MS2_DATA")]
    public void NoWorldMapEntryIsNamedByAPlaceholder(string variable)
    {
        string data = variable == "MS2_DATA" ? RcGap.KmsData() : RcGap.Data(variable);
        using var packs = new PackSet(data);
        var meta = FieldMeta.Load(packs);
        var names = GameTables.Shared(packs, "en");
        var table = WorldMapTable.Load(packs, names.MapName, id => meta.ParentFields.TryGetValue(id, out int p) ? p : null);
        int tiles = table.Worlds.Values.Sum(w => w.Count), unnamedTiles = 0, markers = 0;
        foreach (var t in table.Worlds.Values.SelectMany(w => w))
        {
            var n = names.MapName((int)t.FieldId);
            if (string.IsNullOrEmpty(n)) unnamedTiles++;
            else if (n.Contains(":[F]")) markers++;
        }
        int search = table.Search.Count, unnamedSearch = table.Search.Values.Count(i => i.Name.Length == 0),
            markerSearch = table.Search.Values.Count(i => i.Name.Contains(":[F]"));
        TestContext.Out.WriteLine($"{variable}: {tiles} tiles ({unnamedTiles} unnamed, {markers} markers), {search} search entries ({unnamedSearch} unnamed, {markerSearch} markers)");
        Assert.That(markers + markerSearch, Is.Zero, "no placeholder row is a world map label");
        if (variable == "MS2_DATA")
        {
            Assert.That(table.FindTile(EpicApocalypseField), Is.Not.Null, "the KMS world map has the field above Tria");
            Assert.That(table.Search[EpicApocalypseField].Name, Is.Not.Empty);
        }
    }
}
