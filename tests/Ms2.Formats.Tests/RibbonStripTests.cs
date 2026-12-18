using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The strip of a ribbon part (CRibbonEffect::UpdateMesh @0x141702d00, ribboneffectparam.cpp:120-460) as the fishing line
/// uses it, and that the line's effect (the common resource FISHING_LINE_EFFECT) is a ribbon whose nif and texture load
/// in each data set.
/// </summary>
[DataFixture]
public class RibbonStripTests
{
    static EffectStripParam Param(int quality = 50, float width = 2f) => new() { Quality = quality, Width = width };

    static readonly Vector3 Camera = new(0, 1, 0);

    [TestCase(0, 50, 0)]
    [TestCase(3, 50, 0)]
    [TestCase(4, 50, 50)]
    [TestCase(5, 50, 100)]
    [TestCase(4, 0, 0)]
    public void TheCurveHasNMinus3SegmentsOfQualitySamples(int points, int quality, int samples) =>
        Assert.That(RibbonStrip.Samples(points, quality), Is.EqualTo(samples));

    [Test]
    public void FewerThanFourPointsLayNothing()
    {
        var s = new RibbonStrip(Param(), 4);
        s.Rebuild(new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(2, 0, 0) }, Camera);
        Assert.That(s.Count, Is.EqualTo(0));
        Assert.That(s.Minus.Length, Is.EqualTo(0));
    }

    [Test]
    public void TheCurveStartsAtTheSecondPointAndStopsShortOfTheThird()
    {
        var s = new RibbonStrip(Param(10, 2f), 4);
        var p = new Vector3[] { new(-10, 0, 0), new(0, 0, 0), new(10, 0, 0), new(20, 0, 0) };
        s.Rebuild(p, Camera);
        Assert.That(s.Count, Is.EqualTo(10));
        var first = (s.Minus[0] + s.Plus[0]) * 0.5f;
        var last = (s.Minus[9] + s.Plus[9]) * 0.5f;
        Assert.That(Vector3.Distance(first, p[1]), Is.LessThan(1e-3f), "t = 0 is p[1]");
        Assert.That(last.X, Is.EqualTo(9f).Within(1e-3), "t = 9/10 of the way to p[2]");
    }

    [Test]
    public void TheRowsSitHalfTheWidthEitherSideOfTheCurveAlongDirectionCrossCamera()
    {
        var s = new RibbonStrip(Param(8, 6f), 4);
        s.Rebuild(new Vector3[] { new(-10, 0, 0), new(0, 0, 0), new(10, 0, 0), new(20, 0, 0) }, new Vector3(0, 1, 0));
        // direction +x, camera +y: side = x cross y = +z
        for (int i = 0; i < s.Count; i++)
        {
            var mid = (s.Minus[i] + s.Plus[i]) * 0.5f;
            Assert.That(Vector3.Distance(s.Plus[i] - mid, new Vector3(0, 0, 3)), Is.LessThan(1e-3f), $"plus {i}");
            Assert.That(Vector3.Distance(s.Minus[i] - mid, new Vector3(0, 0, -3)), Is.LessThan(1e-3f), $"minus {i}");
        }
    }

    [Test]
    public void AStripFacingTheCameraNarrowsToNothing()
    {
        var s = new RibbonStrip(Param(4, 6f), 4);
        s.Rebuild(new Vector3[] { new(0, -10, 0), new(0, 0, 0), new(0, 10, 0), new(0, 20, 0) }, new Vector3(0, 1, 0));
        for (int i = 0; i < s.Count; i++) Assert.That(Vector3.Distance(s.Plus[i], s.Minus[i]), Is.LessThan(1e-3f));
    }

    [Test]
    public void AShorterListAfterALongerOneRebuildsInPlace()
    {
        var s = new RibbonStrip(Param(5, 2f), 5);
        var p = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(2, 0, 0), new(3, 0, 0), new(4, 0, 0) };
        s.Rebuild(p, Camera);
        Assert.That(s.Count, Is.EqualTo(10));
        s.Rebuild(p.AsSpan(0, 4), Camera);
        Assert.That(s.Count, Is.EqualTo(5));
        s.Rebuild(p.AsSpan(0, 2), Camera);
        Assert.That(s.Count, Is.EqualTo(0));
    }

    [Test]
    public void ARebuildAllocatesNothing()
    {
        var s = new RibbonStrip(Param(), 4);
        var p = new Vector3[] { new(0, 0, 0), new(5, 2, 1), new(10, 1, 3), new(15, 4, 6) };
        for (int i = 0; i < 100; i++) s.Rebuild(p, Camera);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { p[1].X = i; s.Rebuild(p, Camera); }
        long grown = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(grown, Is.LessThanOrEqualTo(256), "1000 rebuilds allocate nothing (the counter itself may show a few bytes)");
    }

    /// <summary>FISHING_LINE_EFFECT (the common resource, commonresource.cpp:214-217) names an effect with a ribbon part whose
    /// param the client draws as the line: the nif's mesh and the texture it names load.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheLineEffectIsARibbonWhoseNifAndTextureLoad(string env)
    {
        var (packs, spec) = NifEnv.Open();
        string path = LineEffectPath(packs);
        Assert.That(path, Is.Not.Empty, "FISHING_LINE_EFFECT names an effect");
        var parts = EffectTable.For(packs).Get(path);
        var ribbon = parts.Where(p => p.TypeId == EffectSkipTable.TypeRibbon).ToList();
        Assert.That(ribbon, Has.Count.EqualTo(1), $"{path} has one ribbon part");
        var part = ribbon[0];
        Assert.That(part.Strip, Is.Not.Null);
        Assert.That(EffectRandom.ParamMade(parts, part), Is.True, "the part is made");
        Assert.That(RibbonStrip.Samples(4, part.Strip.Quality), Is.GreaterThanOrEqualTo(2), "four points make a strip");
        Assert.That(part.Strip.Width, Is.GreaterThan(0f));
        string nif = part.Strip.NifPath;
        Assert.That(nif, Is.Not.Empty, "the ribbon names a nif");
        string entry = nif.Replace('\\', '/').ToLowerInvariant();
        Assert.That(packs.Exists("Resource/Model/Effect", entry), Is.True, $"{nif} is in the Effect archive");
        var sc = EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", entry)));
        Assert.That(sc.WalkedMesh, Is.Not.Null, "the nif has the mesh the ribbon takes its properties from");
        Assert.That(part.Loop, Is.True, "the line stays until it is stopped");
    }

    /// <summary>The line's mesh (the ribbon's walked mesh) has no ambient or diffuse light term (zero in the material or replaced
    /// by black vertex colours), so it draws its material's emissive times its maps: a deep blue, not white. The map that
    /// carries the colour is the detail map (no base map), and its alpha is part of the opacity.</summary>
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheLineMeshDrawsItsEmissiveOverBlackVertexColours(string env)
    {
        var (packs, spec) = NifEnv.Open();
        var parts = EffectTable.For(packs).Get(LineEffectPath(packs));
        string nif = parts.Single(p => p.TypeId == EffectSkipTable.TypeRibbon).Strip.NifPath.Replace('\\', '/').ToLowerInvariant();
        var mesh = EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", nif))).WalkedMesh;
        Assert.That(mesh, Is.Not.Null);
        Assert.That(mesh.Emissive, Is.Not.Null, "the line's material has an emissive");
        Assert.That(mesh.LightingE, Is.False, "the nif's lighting mode is E_A_D, so the lit terms are what the check below clears");
        Assert.That(mesh.VertexColors.Emissive, Is.False);
        var tint = mesh.EmissiveOnlyColor;
        Assert.That(tint, Is.Not.Null, "the ambient and the diffuse are zero, so the emissive is left");
        Assert.That(tint, Is.EqualTo(mesh.Emissive));
        Assert.That(tint[2], Is.GreaterThan(tint[0]).And.GreaterThan(tint[1]), "blue dominates");
        Assert.That(mesh.Textures.ContainsKey("base"), Is.False, "no base map");
        Assert.That(mesh.Textures.ContainsKey("detail"), Is.True, "the detail map carries the colour and the alpha");
    }

    /// <summary>Table/commonResource.xml's FISHING_LINE_EFFECT value (the GameTables.CommonResource read).</summary>
    static string LineEffectPath(PackSet packs)
    {
        var root = PackXml.Parse(packs.Read("Xml", "table/commonresource.xml")).Root;
        var e = root?.Descendants().FirstOrDefault(x => x.Name.LocalName == "FISHING_LINE_EFFECT");
        return (string)e?.Attribute("value") ?? "";
    }
}
