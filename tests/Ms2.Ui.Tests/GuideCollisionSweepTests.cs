using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// What the construction guide's body can hit: CConstructionGuideObject::vfunc_10 (@0x1410a3640, cubecraft_1.cpp:785-796) gives its
/// controller SetGroups(8), group 3 alone. The placed cubes are in groups 8 and 9 (FUN_1410d0e30), so the guide passes through
/// them; the sweep counts what a field one can build in (a UGC map) has in group 3, and the furnishings' presets.
/// </summary>
[DataFixture]
public class GuideCollisionSweepTests
{
    const int GuideGroup = 3;

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NothingOnABuildFieldStopsTheGuide(string env)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var ugc = new UgcMapTable(packs);
        int fields = 0, entities = 0, boxes = 0;
        var groups = new SortedDictionary<int, int>();
        var hits = new SortedDictionary<string, int>();
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("ugcmap/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(e => e, StringComparer.Ordinal))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(entry), out int id) || !ugc.HasMap(id)) continue;
            string xb = FieldData.FindById(packs, id) == null ? null : FieldData.XBlockOf(packs, id);
            if (string.IsNullOrEmpty(xb) || !SweepMap.TryLoad(packs, flats, xb, out FieldMap map)) continue;
            fields++;
            foreach (var e in map.Entities)
            {
                // a whitebox that names no group is in 3 (worldservice_1.cpp:3748-3756)
                bool box = e.HasMixin("PhysXWhitebox");
                if (!e.Has("PropCollisionGroup") && !box) continue;
                entities++;
                if (box) boxes++;
                int g = (int)e.Number("PropCollisionGroup", GuideGroup);
                groups[g] = groups.GetValueOrDefault(g) + 1;
                if (g == GuideGroup) hits[$"{xb} {e.Raw.ModelName}"] = hits.GetValueOrDefault($"{xb} {e.Raw.ModelName}") + 1;
            }
        }
        int presets = 0, items = 0;
        var table = new ItemDataTable(packs);
        foreach (int id in table.Ids())
        {
            if (table.Get(id) is not { } d || string.IsNullOrEmpty(d.InstallPreset) && string.IsNullOrEmpty(d.InstallAsset)) continue;
            items++;
            if (d.InstallPropCollisionGroup == GuideGroup) hits[$"item {id}"] = 1;
            if (string.IsNullOrEmpty(d.InstallPreset) || flats.Get(d.InstallPreset) is not { } flat) continue;
            presets++;
            var e = new FieldEntity { Raw = new XEntity { Id = "p", ModelName = d.InstallPreset }, Flat = flat };
            if (e.Has("PropCollisionGroup") && (int)e.Number("PropCollisionGroup") == GuideGroup) hits[$"item {id} preset {d.InstallPreset}"] = 1;
        }
        TestContext.Out.WriteLine($"{env}: {fields} build fields, {entities} entities with a group, {boxes} whiteboxes ({string.Join(", ", groups.Select(g => $"{g.Key}: {g.Value}"))}), "
            + $"{items} furnishings, {presets} presets; group {GuideGroup}: {hits.Count} {string.Join("; ", hits.Take(20).Select(h => $"{h.Key} x{h.Value}"))}");
        Assert.That(fields, Is.GreaterThan(0));
        Assert.That(items, Is.GreaterThan(0));
        Assert.That(hits, Is.Empty);
    }
}
