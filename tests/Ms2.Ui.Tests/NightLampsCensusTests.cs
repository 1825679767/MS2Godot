using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The field models the night lamp pass takes (FieldBuilder.AddNightLamps: a shown map-archive model that is a lamp,
/// <see cref="NightGlow.LampModel"/>, or has a self-lit part, <see cref="NightGlow.LightTexture"/>) and that the path tracer
/// leaves out because the effect runtime plays them (<see cref="NightLamps.LightsTracer"/>). A placed effect registers no
/// glow light, so the tracer gives these no light at all, while the raster's lamp grid still lights from them at night on
/// the fields with the day and night cycle (<see cref="DayNightFields.Applies(FieldData, string)"/>). The day and night fields
/// are pinned here with their entity counts; none of the models left out is a lamp.
/// </summary>
[DataFixture]
public class NightLampsCensusTests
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

    sealed class Walk(PackSet packs)
    {
        readonly FlatLibrary flats = new(packs);
        readonly AssetIndex assets = AssetIndex.For(packs);
        readonly NifSpec spec = Spec();
        readonly Dictionary<string, ModelData> models = new(StringComparer.OrdinalIgnoreCase);

        public int Lamps;

        /// <summary>The night lamp candidates of xblock <paramref name="xblock"/> the tracer leaves out, by model name.</summary>
        public SortedDictionary<string, int> LeftOut(string xblock)
        {
            var byModel = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, xblock); } catch (Exception) { return byModel; }
            foreach (var e in map.Entities)
            {
                // only an EffectMesh entity can play as an effect (FieldEntity.IsEffectModel): the rest need no model read
                if (!e.Bool("IsVisible", true) || !e.HasMixin("EffectMesh") || FieldCollision.NifLlid(e) is not { } llid) continue;
                var (archive, entry) = assets.Resolve(llid);
                if (entry == null || !string.Equals(archive, NightGlow.Archive, StringComparison.OrdinalIgnoreCase)) continue;
                if (!models.TryGetValue(entry, out var md))
                {
                    try { md = ModelData.Load(NifFile.Load(spec, packs.Read(archive, entry))); } catch (Exception) { md = null; }
                    models[entry] = md;
                }
                if (md == null) continue;
                bool lamp = NightGlow.LampModel(archive, entry);
                if (!lamp && !md.Meshes.Any(m => NightGlow.LightTexture(m) != null)) continue;
                if (NightLamps.LightsTracer(e, archive, md)) continue;
                if (lamp) Lamps++;
                var name = Path.GetFileNameWithoutExtension(entry);
                byModel[name] = byModel.GetValueOrDefault(name) + 1;
            }
            return byModel;
        }
    }

    /// <summary>The day and night fields where the raster's night lamp grid lights from models the tracer leaves out.</summary>
    [GameData]
    [DataCase("MS2_DATA", 91, "02000146 02000394 02000414 02000496 02000554 02020001 02020003 02020009 02020010 02020018 02020029 02020032 02020034 02020037 02020051")]
    [DataCase("MS2_GMS2_DATA", 89, "02000146 02000394 02000414 02000496 02000499 02020001 02020003 02020009 02020010 02020018 02020029 02020032 02020034 02020037 02020051")]
    public void DayNightFieldsLightFromEffectModelsOnTheRasterOnly(string variable, int entities, string fields)
    {
        if (variable == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS field census (the GMS2 case holds its own)");
        using var packs = new PackSet(RcGap.Data(variable));
        var walk = new Walk(packs);
        var hit = new List<string>();
        int count = 0;
        foreach (var x in FieldData.Document(packs).Root!.Elements("fieldData"))
        {
            var fd = FieldData.FromEntry(packs, x);
            if (fd?.XBlock == null) continue;
            string bg;
            try { bg = (string)MapXBlock.Load(packs, fd.XBlock)?.Root?.Element("clientProperty")?.Attribute("bgDay"); }
            catch (Exception) { continue; }
            if (!DayNightFields.Applies(fd, bg)) continue;
            var left = walk.LeftOut(fd.XBlock);
            if (left.Count == 0) continue;
            hit.Add(fd.Id.ToString("D8"));
            count += left.Values.Sum();
            TestContext.Out.WriteLine($"{fd.Id:D8} {fd.XBlock}: " + string.Join(" ", left.Select(kv => $"{kv.Key} x{kv.Value}")));
        }
        hit.Sort(StringComparer.Ordinal);
        Assert.That(walk.Lamps, Is.Zero, "a lamp model is left out of the tracer");
        Assert.That(string.Join(" ", hit), Is.EqualTo(fields));
        Assert.That(count, Is.EqualTo(entities));
    }

    /// <summary>Every field (slow: every map, every lit map model loaded once): the entities and maps the tracer leaves out.</summary>
    [Explicit, GameData, DataCase("MS2_DATA", 801, 118), DataCase("MS2_GMS2_DATA", 756, 105)]
    public void EveryFieldEffectModelsLeftOutOfTheTracer(string variable, int entities, int maps)
    {
        using var packs = new PackSet(RcGap.Data(variable));
        var walk = new Walk(packs);
        int count = 0, hit = 0;
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            var left = walk.LeftOut(Path.GetFileNameWithoutExtension(x));
            if (left.Count == 0) continue;
            hit++;
            count += left.Values.Sum();
        }
        TestContext.Out.WriteLine($"{variable}: {count} entities on {hit} maps");
        Assert.That(walk.Lamps, Is.Zero, "a lamp model is left out of the tracer");
        Assert.That((count, hit), Is.EqualTo((entities, maps)));
    }
}
