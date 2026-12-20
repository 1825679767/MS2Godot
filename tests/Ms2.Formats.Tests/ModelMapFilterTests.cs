using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The filter modes (TexMap.Filter) of the maps the model shaders draw: the ModelData meshes of every nif in the item,
/// effect, map, character and npc archives, both data sets. The client sets each map's filter mode on its texture stage
/// (MS2FragmentShader::PrepareTextureStage, ms2fragmentshader.cpp:463, :682; NiD3DTextureStage::SetFilterMode,
/// NiD3DTextureStage.cpp:200-209; ms_akD3DFilterMapping, NiDX9Renderer.cpp:2197-2262); the model shaders take NEAREST,
/// BILERP and TRILERP (field_uv's uv_filter, ModelBuilder.UvFilter), and no map takes another.
/// </summary>
[DataFixture]
public class ModelMapFilterTests
{
    static readonly string[] Archives = { "Resource/Model/Item", "Resource/Model/Effect", "Resource/Model/Map", "Resource/Model/Character", "Resource/Model/Npc" };

    /// <summary>Every model map of both data sets has a filter mode the model shaders take (0 NEAREST, 1 BILERP, 2 TRILERP),
    /// counted per archive, map slot and mode (the effect archive's item/ folder, the item effects, apart).</summary>
    [Test, GameData]
    public void EveryModelMapHasAShaderFilter()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var count = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var example = new Dictionary<string, string>();
        var bad = new List<string>();
        int nifs = 0, skipped = 0;
        foreach (var arc in Archives)
        {
            string a = arc[(arc.LastIndexOf('/') + 1)..];
            foreach (var entry in packs.List(arc).Where(e => e.EndsWith(".nif", StringComparison.Ordinal)))
            {
                ModelData md;
                try { md = ModelData.Load(NifFile.Load(spec, packs.Read(arc, entry))); }
                catch (Exception) { skipped++; continue; }
                nifs++;
                string group = a == "Effect" && entry.StartsWith("item/", StringComparison.Ordinal) ? "Effect/item" : a;
                foreach (var m in md.Meshes)
                    foreach (var (slot, map) in m.Maps)
                    {
                        if (map.Filter is < TexMap.FilterNearest or > TexMap.FilterTrilerp) bad.Add($"{arc} {entry} {m.Name} {slot}: filter {map.Filter}");
                        string k = $"{group} {slot} filter {map.Filter}";
                        count[k] = count.GetValueOrDefault(k) + 1;
                        example.TryAdd(k, entry);
                    }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {nifs} nifs, {skipped} skipped (do not load)");
        foreach (var (k, c) in count) TestContext.Out.WriteLine($"  {k}: {c} (e.g. {example[k]})");
        Assert.That(nifs, Is.GreaterThan(20000));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)));
        Assert.That(count.GetValueOrDefault("Effect/item base filter 0"), Is.GreaterThan(0));
        Assert.That(count.GetValueOrDefault("Item base filter 1"), Is.GreaterThan(0));
    }

    /// <summary>The bow, knuckle and throwing star enchant glows (item/enchant, the +12..+15 weapon glow, table/itemdata.xml's
    /// enchant rows) draw their spark meshes' base and glow maps NEAREST: the client reads them POINT from the top level, so
    /// a spark keeps its crisp texels at any size.</summary>
    [TestCase("item/enchant/eff_bowenchant_type1_level1.nif")]
    [TestCase("item/enchant/eff_knuckleenchant_level1_type1.nif")]
    [TestCase("item/enchant/eff_starenchant_type1_level1.nif")]
    [GameData]
    public void EnchantGlowSparksAreNearest(string nif)
    {
        var (packs, spec) = NifEnv.Open();
        var md = ModelData.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", nif)));
        var nearest = md.Meshes.Where(m => m.Maps.TryGetValue("base", out var b) && b.Filter == TexMap.FilterNearest).ToList();
        Assert.That(nearest, Is.Not.Empty, $"{nif}: a mesh with a NEAREST base map");
        foreach (var m in nearest.Where(m => m.Maps.ContainsKey("glow")))
            Assert.That(m.Maps["glow"].Filter, Is.EqualTo(TexMap.FilterNearest), $"{nif} {m.Name} glow");
    }
}
