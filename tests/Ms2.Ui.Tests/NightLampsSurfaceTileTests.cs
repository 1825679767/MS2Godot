using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The lava and fluid surface tiles the raster's night lamp pass leaves out (<see cref="NightLamps.SurfaceTile"/>,
/// FieldBuilder.AddNightLamps): on every field with the day and night cycle (<see cref="DayNightFields.Applies(FieldData, string)"/>),
/// every shown map model with a self-lit part (<see cref="NightGlow.LightTexture"/>) that is a fluid block, a fluid model or
/// a lava ground block, by model, with the fields that place them. Before, each was a glowing object whose night light the
/// lamp grid summed over the lava and the rock beside it (02000010 at night: the lava floor flat yellow, the rock red, the
/// grid's cell edges bright lines). The lava and fluid models with a self-lit part kept as glowing objects are pinned too:
/// the lava windows, single props in a wall.
/// </summary>
[DataFixture]
public class NightLampsSurfaceTileTests
{
    static NifSpec Spec()
    {
        var nx = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(nx))
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "MS2Godot.sln"))) { nx = Path.Combine(d.FullName, "external", "nifxml", "nif.xml"); break; }
        if (string.IsNullOrEmpty(nx) || !File.Exists(nx)) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return new NifSpec(nx);
    }

    static string Line(SortedDictionary<string, int> byModel) => string.Join(" ", byModel.Select(kv => $"{kv.Key} x{kv.Value}"));

    [GameData]
    [DataCase("MS2_DATA", "ca_fluid_lava_a01 x582 ca_fluid_lava_a02 x966 ca_fluid_lava_a03 x1586 ca_ground_lava_a01 x271 ca_ground_lava_a02 x121 ca_ground_lava_a03 x204 ca_ground_lava_a04 x251 co_fluid_radioactive_a01 x146 ks_fluid_liquid_a01 x467 ks_fluid_liquid_a02 x457 uw_fluid_poison_a01 x70",
        "ca_fi_prop_lavawindow_a01 x9 ca_fi_prop_lavawindow_c01 x16",
        "02000010_ad 02000022_bf 02000039_bf 02000044_bf 02000046_ad 02000086_bf 02000096_bf 02000162_bf 02000163_bf 02000267_bf 02000270_bf 02000377_bf 02000554_bf 02020004_bf 02020009_bf 02020010_bf 02020017_bf 02020018_bf 02020035_bf 02020051_bf 02020070_bf", 5121)]
    [DataCase("MS2_GMS2_DATA", "ca_fluid_lava_a01 x582 ca_fluid_lava_a02 x966 ca_fluid_lava_a03 x1586 ca_ground_lava_a01 x271 ca_ground_lava_a02 x121 ca_ground_lava_a03 x204 ca_ground_lava_a04 x251 co_fluid_radioactive_a01 x18 ks_fluid_liquid_a01 x467 ks_fluid_liquid_a02 x457",
        "ca_fi_prop_lavawindow_a01 x9 ca_fi_prop_lavawindow_c01 x16",
        "02000010_ad 02000022_bf 02000039_bf 02000044_bf 02000046_ad 02000086_bf 02000096_bf 02000162_bf 02000163_bf 02000267_bf 02000270_bf 02000377_bf 02020004_bf 02020009_bf 02020010_bf 02020017_bf 02020018_bf 02020035_bf 02020051_bf", 4923)]
    public void DayNightFieldsLeaveLavaAndFluidTilesOutOfTheRasterLamps(string variable, string tiles, string kept, string fields, int entities)
    {
        if (variable == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS tile census (the GMS2 case holds its own)");
        using var packs = new PackSet(RcGap.Data(variable));
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var spec = Spec();
        var models = new Dictionary<string, ModelData>(StringComparer.OrdinalIgnoreCase);
        var tileModels = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var keptModels = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var hit = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in FieldData.Document(packs).Root!.Elements("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, x);
            if (fd?.XBlock == null) continue;
            string bg;
            try { bg = (string)MapXBlock.Load(packs, fd.XBlock)?.Root?.Element("clientProperty")?.Attribute("bgDay"); }
            catch (Exception) { continue; }
            if (!DayNightFields.Applies(fd, bg) || !seen.Add(fd.XBlock)) continue;
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, fd.XBlock); } catch (Exception) { continue; }
            foreach (var e in map.Entities)
            {
                if (!e.Bool("IsVisible", true) || FieldCollision.NifLlid(e) is not { } llid) continue;
                var (archive, entry) = assets.Resolve(llid);
                if (entry == null || !string.Equals(archive, NightGlow.Archive, StringComparison.OrdinalIgnoreCase)) continue;
                if (NightGlow.LampModel(archive, entry)) continue;
                if (!models.TryGetValue(entry, out var md))
                {
                    try { md = ModelData.Load(NifFile.Load(spec, packs.Read(archive, entry))); } catch (Exception) { md = null; }
                    models[entry] = md;
                }
                if (md == null || !md.Meshes.Any(m => NightGlow.LightTexture(m) != null)) continue;
                var name = Path.GetFileNameWithoutExtension(entry).ToLowerInvariant();
                if (NightLamps.SurfaceTile(e, entry))
                {
                    tileModels[name] = tileModels.GetValueOrDefault(name) + 1;
                    hit.Add(fd.XBlock.ToLowerInvariant());
                }
                else if (name.Contains("lava") || name.Contains("fluid"))
                    keptModels[name] = keptModels.GetValueOrDefault(name) + 1;
            }
        }
        TestContext.Out.WriteLine($"tiles: {Line(tileModels)}");
        TestContext.Out.WriteLine($"kept: {Line(keptModels)}");
        TestContext.Out.WriteLine($"fields: {string.Join(" ", hit)}");
        TestContext.Out.WriteLine($"entities: {tileModels.Values.Sum()}");
        Assert.That(Line(tileModels), Is.EqualTo(tiles));
        Assert.That(Line(keptModels), Is.EqualTo(kept));
        Assert.That(string.Join(" ", hit), Is.EqualTo(fields));
        Assert.That(tileModels.Values.Sum(), Is.EqualTo(entities));
    }
}
