using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A nif part's useShadow (CNifEffectParam::vfunc_1, nifeffectparam.cpp:395; SetShadowCaster, :804): which parts have it
/// and how many of their meshes are opaque, the ones that cast here.</summary>
[DataFixture]
public class EffectShadowTests
{
    [Test]
    public void WithoutTheAttributeAPartCastsNothing()
    {
        static EffectPart Part(string attach) => EffectTable.Parse(System.Xml.Linq.XDocument.Parse(
            $"<ms2><effect type=\"nif\" filePath=\"a.nif\" duration=\"1\">{attach}</effect></ms2>")).Single();
        Assert.That(Part("").UseShadow, Is.False);
        Assert.That(Part("<attachInfo attachType=\"1\"/>").UseShadow, Is.False);
        Assert.That(Part("<attachInfo useShadow=\"true\"/>").UseShadow, Is.True);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void GlidersAndCoupleActionsHaveOpaqueMeshesToCast(string env)
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        const string archive = "Resource/Model/Effect";
        var nifs = new Dictionary<string, string>();
        int rows = 0;
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            List<EffectPart> list;
            try { list = EffectTable.Parse(PackXml.Parse(packs.Read("Xml", entry))); } catch { continue; }
            foreach (var p in list.Where(p => p.UseShadow && !string.IsNullOrEmpty(p.FilePath)))
            {
                rows++;
                nifs.TryAdd(p.FilePath.Replace('\\', '/').ToLowerInvariant(), string.Join('/', entry.Split('/').Skip(1).Take(2)));
            }
        }
        var read = nifs.Where(n => packs.Exists(archive, n.Key)).AsParallel().WithDegreeOfParallelism(4)
            .Select(n => (n.Key, Dir: n.Value, Meshes: EffectScene.Load(NifFile.Load(spec, packs.Read(archive, n.Key))).Meshes.Where(m => !m.Master).ToList())).ToList();
        foreach (var g in read.GroupBy(r => r.Dir).OrderByDescending(g => g.Count()))
        {
            var all = g.SelectMany(r => r.Meshes).ToList();
            var solid = all.Where(m => m.Mesh.Blend == BlendForm.Opaque && !m.Mesh.NoShadow && !m.Mesh.Shimmer).ToList();
            TestContext.Out.WriteLine($"{env}: rows of {g.Key}: {g.Count()} nifs, {all.Count} meshes, {solid.Count} opaque and cast ({solid.Count(m => (m.Mesh.AlphaFlags & 0x200) != 0 && m.Mesh.AlphaFlags >= 0)} alpha tested, {solid.Count(m => m.Morph != null)} morphed), "
                + $"{all.Count(m => m.Mesh.Blend == BlendForm.Mix && !m.Mesh.NoShadow)} mix, {all.Count(m => m.Mesh.Blend is BlendForm.Add or BlendForm.AddUnweighted && !m.Mesh.NoShadow)} additive, {all.Count(m => m.Mesh.NoShadow)} tagged NoShadow; "
                + $"{g.Count(r => !r.Meshes.Any(m => solid.Contains(m)))} nifs without an opaque one");
        }
        Assert.That(rows, Is.GreaterThan(380));
        Assert.That(read.Count(r => r.Dir == "ch/fly" && r.Meshes.Any(m => m.Mesh.Blend == BlendForm.Opaque)), Is.GreaterThan(100), "gliders with a solid mesh");
    }
}
