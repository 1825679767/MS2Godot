using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every npc row and every placed prop of the data that asks the camera to stand farther back (WorldService's update,
/// worldservice_1.cpp:9690-9800, and the props' list at the entity add, :10478-10501): each gives its own extra distance in its
/// range and none past the range's edge.
/// </summary>
[DataFixture]
public class CameraPullDataTests
{
    const float Height = 200f;   // CameraExtraDistance

    static void Check(CameraExtraSources c, float extra, float range, float x, float z, string what)
    {
        float best = Height;
        Assert.That(c.Best(x + range * 0.99f, z, Height, ref best) && best >= extra, Is.True, what + ": in range " + best);
        if (c.Count > 1) return;   // others of the field may be in range there
        best = Height;
        Assert.That(c.Best(x + range * 1.001f, z, Height, ref best), Is.False, what + ": out of range");
        float edge = MathF.Min(range * CameraExtraSources.EdgeShare, CameraExtraSources.MostEdge);
        Assert.That(c.Best(x + range + edge * 0.9f, z, extra, ref best), Is.True, what + ": held just past the edge");
        best = Height;
        Assert.That(c.Best(x + range + edge * 1.1f, z, extra, ref best), Is.False, what + ": past the edge's margin");
    }

    [Test, GameData]
    public void EveryNpcRowPullsInItsRangeAndTheConstantsAreTheTables()
    {
        using var packs = new PackSet(DataSets.Dir());
        var k = Ms2.Ui.FeatureElements.Constants(packs);
        Assert.That((k.Float("CameraExtraDistance", 0), k.Float("CameraExtraMoveScaleByMonster", 0), k.Float("CameraExtraMoveScaleByMap", 0)),
            Is.EqualTo((200f, 3f, 2f)));
        int asks = 0, pulls = 0, bosses = 0;
        var extras = new SortedDictionary<float, int>();
        foreach (var row in new NpcTable(packs).Rows)
        {
            if (row.CheckCameraDistance <= 0) continue;
            asks++;
            if (row.ExtraCameraDistance <= Height) continue;
            pulls++;
            if (row.IsBoss) bosses++;
            extras[row.ExtraCameraDistance] = extras.GetValueOrDefault(row.ExtraCameraDistance) + 1;
            var c = new CameraExtraSources();
            c.Add(row.ExtraCameraDistance, row.CheckCameraDistance, 1000f, -500f);
            Check(c, row.ExtraCameraDistance, row.CheckCameraDistance, 1000f, -500f, "npc " + row.Id);
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {asks} rows with a check distance, {pulls} pull ({bosses} bosses): {string.Join(", ", extras.Select(e => $"{e.Key} x{e.Value}"))}");
        Assert.That(pulls, Is.GreaterThan(200));
    }

    [Test, GameData]
    public void EveryPlacedPropPullsInItsRange()
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var found = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int fields = 0;
        foreach (var entry in packs.List(XBlock.Archive).Where(e => e.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = packs.Read(XBlock.Archive, entry);
            fields++;
            if (bytes.AsSpan().IndexOf("CameraExtraDistance"u8) < 0) continue;   // the flat's own value is 0, so a prop that asks names it
            var entities = XBlock.Parse(bytes).Entities.Select(r => new FieldEntity { Raw = r, Flat = flats.Get(r.ModelName) }).ToList();
            var all = new CameraExtraSources();
            all.AddProps(entities, Height);
            if (all.Count == 0) continue;
            found[Path.GetFileNameWithoutExtension(entry)] = all.Count;
            foreach (var e in entities)
            {
                float extra = (float)e.Number("CameraExtraDistance"), range = (float)e.Number("checkCameraDistance");
                if (extra > Height && range > 0) Check(all, extra, range, (float)e.Position.X, (float)-e.Position.Y, entry + " " + e.Name);
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {fields} fields, props that pull: {string.Join(", ", found.Select(f => $"{f.Key} {f.Value}"))}");
        Assert.That(found.GetValueOrDefault("02010086_bf"), Is.GreaterThan(100), "the cargo car's floor");
    }
}
