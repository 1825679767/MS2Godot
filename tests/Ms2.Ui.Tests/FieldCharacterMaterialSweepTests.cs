using System.Collections.Concurrent;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The models placed in fields whose material is one of the character materials (type 1-3). The client lights a mesh by
/// its material's type alone (MS2StandardMaterial::Init @0x142754010, ms2standardmaterial.cpp:1816-1852), so each takes the
/// character light in the field too (<see cref="MeshDye.TakesCharacterLight"/>, ModelBuilder's field materials).</summary>
[DataFixture]
public class FieldCharacterMaterialSweepTests
{
    static readonly string[] Archives = { "Map", "Npc", "Item", "Character" };

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ModelsPlacedInFieldsTakeTheCharacterLight(string env)
    {
        var spec = new NifSpec(CoupleEmotionTableTests.NifXmlPath());
        using var packs = new PackSet(DataSets.Dir());
        var found = new ConcurrentDictionary<string, List<(string Mesh, string Material, bool Character, bool Tangents)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var archive in Archives.Select(a => "Resource/Model/" + a))
            Parallel.ForEach(packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)), new ParallelOptions { MaxDegreeOfParallelism = 6 }, entry =>
            {
                var bytes = packs.Read(archive, entry);
                if (bytes.AsSpan().IndexOf("MS2Cha"u8) < 0 && bytes.AsSpan().IndexOf("_HO"u8) < 0) return;
                List<(string Mesh, string Material, bool Character, bool Tangents)> rows = null;
                foreach (var m in ModelData.Load(NifFile.Load(spec, bytes)).Meshes)
                {
                    var a = m.ActiveMaterial;
                    if (a == null || a is "MS2StandardMaterial" or "MS2AlphaBoostMaterial" or "MS2GlassMaterial") continue;
                    (rows ??= new()).Add((m.Name, a, m.TakesCharacterLight(), m.Tangents != null));
                }
                if (rows != null) found[archive + ":" + entry] = rows;
            });
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var fields = new SortedDictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);
        foreach (var x in packs.List(XBlock.Archive).Where(x => x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) && x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)))
        {
            string field = Path.GetFileNameWithoutExtension(x);
            foreach (var e in FieldMap.Load(packs, flats, field).Entities)
            {
                if (FieldCollision.NifLlid(e) is not { } llid) continue;
                var (archive, entry) = assets.Resolve(llid);
                if (archive == null || entry == null || !found.ContainsKey(archive + ":" + entry)) continue;
                var nif = archive + ":" + entry;
                var at = fields.TryGetValue(nif, out var d) ? d : fields[nif] = new(StringComparer.Ordinal);
                at[field] = at.GetValueOrDefault(field) + 1;
            }
        }
        var rowsPlaced = fields.Keys.SelectMany(nif => found[nif].Select(r => (Nif: nif, r.Mesh, r.Material, r.Character, r.Tangents))).ToList();
        TestContext.Out.WriteLine($"{env}: {fields.Count} placed models, {fields.Values.Sum(at => at.Values.Sum())} pieces, {rowsPlaced.Count} meshes with a character material");
        foreach (var (nif, at) in fields)
            TestContext.Out.WriteLine($"{nif}\t{at.Count} fields\t{at.Values.Sum()} pieces\t{string.Join(' ', at.OrderByDescending(p => p.Value).Take(4).Select(p => p.Key + " x" + p.Value))}");
        Assert.That(fields.Count, Is.GreaterThanOrEqualTo(200));
        // the names no material of the client has ("..._HO") are the only ones left out
        Assert.That(rowsPlaced.Where(r => !r.Character).Select(r => r.Material).Distinct(), Is.All.EndsWith("_HO"));
        Assert.That(rowsPlaced.Count(r => r.Character), Is.GreaterThanOrEqualTo(400));
        // the field build gives these meshes their tangents for the normal map; some have them
        Assert.That(rowsPlaced.Count(r => r.Character && r.Tangents), Is.GreaterThan(100));
    }
}
