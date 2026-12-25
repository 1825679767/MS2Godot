using System.Collections.Concurrent;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The models drawn as field meshes whose material dyes its base map (<see cref="MeshDye.DyeMap"/>;
/// MS2StandardMaterial::HandleColorOverride, ms2standardmaterial.cpp:85-110): shop dummies, weapon racks, a few props. The fitting
/// dolls' base map is the control map itself (red, green, blue weights), so an undyed one shows in raw colours.
/// </summary>
[DataFixture]
public class FieldDyeSweepTests
{
    static readonly string[] Archives = { "Map", "Npc", "Item", "Character" };

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheDyedFieldModels(string env)
    {
        var spec = new NifSpec(CoupleEmotionTableTests.NifXmlPath());
        using var packs = new PackSet(DataSets.Dir());
        var dyed = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var archive in Archives.Select(a => "Resource/Model/" + a))
            Parallel.ForEach(packs.List(archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)), new ParallelOptions { MaxDegreeOfParallelism = 6 }, entry =>
            {
                var bytes = packs.Read(archive, entry);
                if (bytes.AsSpan().IndexOf("OverrideColor0"u8) < 0) return;
                foreach (var m in ModelData.Load(NifFile.Load(spec, bytes)).Meshes)
                    if (m.DyeMap() != null)
                        dyed[archive + ":" + entry] = $"{m.Name} {m.DyeMap()} base {m.Textures.GetValueOrDefault("base")} "
                            + string.Join(" ", Enumerable.Range(0, 3).Select(i => m.ExtraColors.TryGetValue("OverrideColor" + i, out var c) ? $"({c[0]:0.##} {c[1]:0.##} {c[2]:0.##})" : "-"));
            });
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        string Dyed(FieldEntity e)
        {
            if (FieldCollision.NifLlid(e) is not { } llid) return null;
            var (archive, entry) = assets.Resolve(llid);
            return archive != null && entry != null && dyed.ContainsKey(archive + ":" + entry) ? archive + ":" + entry : null;
        }
        var fields = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var x in packs.List(XBlock.Archive).Where(x => x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) && x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)))
        {
            string field = Path.GetFileNameWithoutExtension(x);
            foreach (var e in FieldMap.Load(packs, flats, field).Entities)
                if (Dyed(e) is { } nif) (fields.TryGetValue(nif, out var at) ? at : fields[nif] = new(StringComparer.Ordinal)).Add(field);
        }
        TestContext.Out.WriteLine($"{env}: {dyed.Count} models with a dye; {fields.Count} placed in fields");
        foreach (var (nif, at) in fields) TestContext.Out.WriteLine($"  field {nif}: {dyed[nif]}; {at.Count} fields, {string.Join(" ", at.Take(3))}");
        Assert.That(fields.Keys, Has.Some.Contains("fittingdoll_m_default01").And.Some.Contains("fittingdoll_f_default01"));
        // the doll's base map is the control map: undyed it is red
        Assert.That(dyed["Resource/Model/Character:fittingdoll/fittingdoll_m_default01.nif"], Does.Contain("base FittingDoll_M_Default01_C.dds (0.76 0.76 0.76)"));
    }
}
