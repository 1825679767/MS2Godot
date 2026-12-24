using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A nif part's useShadow (CNifEffectParam::vfunc_1, nifeffectparam.cpp:395; SetShadowCaster, :804): which parts have it
/// and which of their meshes cast: the opaque ones, and the blended ones while their own material's alpha is 1
/// (ShadowCullingProcess::Process @0x141753590, unit_141753550.cpp:86-139).</summary>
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
            var solid = all.Where(m => m.Mesh.Blend == BlendForm.Opaque && !m.Mesh.NoShadow).ToList();
            TestContext.Out.WriteLine($"{env}: rows of {g.Key}: {g.Count()} nifs, {all.Count} meshes, {solid.Count} opaque and cast ({solid.Count(m => (m.Mesh.AlphaFlags & 0x200) != 0 && m.Mesh.AlphaFlags >= 0)} alpha tested, {solid.Count(m => m.Morph != null)} morphed), "
                + $"{all.Count(m => m.Mesh.Blend == BlendForm.Mix && !m.Mesh.NoShadow)} mix, {all.Count(m => m.Mesh.Blend is BlendForm.Add or BlendForm.AddUnweighted && !m.Mesh.NoShadow)} additive, {all.Count(m => m.Mesh.NoShadow)} tagged NoShadow; "
                + $"{g.Count(r => !r.Meshes.Any(m => solid.Contains(m)))} nifs without an opaque one");
        }
        // the blended meshes that cast: an own material whose alpha is 1, always or at some time of its curve
        static bool AlphaOne(EffectMesh m) => m.Mesh.Diffuse != null && !m.Mesh.NoShadow && m.Mesh.Blend != BlendForm.Opaque
            && (m.Alpha == null ? Math.Abs(m.Mesh.MaterialAlpha - 1f) < 1e-6f : Enumerable.Range(0, 200).Any(i => Math.Abs(m.Opacity(i * 0.05, false) - 1) < 1e-6));
        int changed = 0, without = 0;
        foreach (var r in read.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var blended = r.Meshes.Where(AlphaOne).ToList();
            if (blended.Count == 0) continue;
            changed++;
            bool none = !r.Meshes.Any(m => m.Mesh.Blend == BlendForm.Opaque && !m.Mesh.NoShadow);
            if (none) without++;
            TestContext.Out.WriteLine($"{env}: blended casters: {r.Dir} {r.Key}: {blended.Count} meshes ({blended.Count(m => m.Alpha != null)} by a curve, {blended.Count(m => m.Mesh.AlphaFlags >= 0 && (m.Mesh.AlphaFlags & 0x200) != 0)} alpha tested, {blended.Count(m => m.Mesh.Shimmer)} shimmer), {blended.Sum(m => m.Mesh.Indices.Length / 3)} triangles{(none ? ", no opaque one" : "")}");
        }
        TestContext.Out.WriteLine($"{env}: {changed} nifs with a blended caster, {without} of them had no shadow at all");
        Assert.That(changed, Is.GreaterThan(0), "effects with a blended mesh that casts");
        Assert.That(rows, Is.GreaterThan(380));
        Assert.That(read.Count(r => r.Dir == "ch/fly" && r.Meshes.Any(m => m.Mesh.Blend == BlendForm.Opaque)), Is.GreaterThan(100), "gliders with a solid mesh");
    }
}
