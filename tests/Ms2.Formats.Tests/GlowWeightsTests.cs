using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The glow weight file beside a nif (GlowWeights; ApplyWeights @0x141555f50, nifeffectparam.cpp:2229-2276). Magic
/// Armor's sphere (ch/skill/wizard/eff_wizard_magicarmor_keep_01_a, Sphere02, MS2StandardMaterial) has weight 30, so the client
/// adds 0.3 of its glow map; the effect drew the whole map, which made the bubble's shimmer and glow a solid gold swirl over
/// the body. The Shield of the Archon names its scene root at 60: every mesh under it takes 0.6, but not its mesh particles' masters,
/// which are no node's children (SetWeights walks the children only).</summary>
[DataFixture]
public class GlowWeightsTests
{
    const string Effect = "Resource/Model/Effect";
    const string MagicArmor = "ch/skill/wizard/eff_wizard_magicarmor_keep_01_a.nif";

    static List<(string Name, int Weight)> Parse(string xml) => GlowWeights.Parse(Encoding.UTF8.GetBytes(xml));

    [Test]
    public void ParseKeepsOrderAndSkipsIncompleteNodes()
    {
        var list = Parse("<ms2><glow><node name=\"A\" weight=\"30\"/><node name=\"B\"/><node weight=\"5\"/>"
            + "<node name=\"A\" weight=\" 75x\"/><other name=\"C\" weight=\"1\"/><node name=\"D\" weight=\"-4\"/></glow></ms2>");
        Assert.That(list, Is.EqualTo(new[] { ("A", 30), ("A", 75), ("D", -4) }));
    }

    [Test]
    public void ParseWithoutGlowOrBrokenGivesNothing()
    {
        Assert.That(Parse("<ms2><node name=\"A\" weight=\"30\"/></ms2>"), Is.Empty);
        Assert.That(Parse("<ms2><glow><node name=\"A\" weight=\"30\"></glow>"), Is.Empty);
        Assert.That(GlowWeights.FileOf("a/b/eff_x.nif"), Is.EqualTo("a/b/eff_x.xml"));
    }

    [Test]
    [GameData]
    public void MagicArmorSphereGlowsAtThirtyPercent()
    {
        var (packs, spec) = NifEnv.Open();
        var sc = EffectScene.Load(GlowWeights.Load(spec, packs, Effect, MagicArmor));
        var sphere = sc.Meshes.Where(m => m.Mesh?.Name == "Sphere02").ToList();
        Assert.That(sphere, Is.Not.Empty);
        foreach (var m in sphere)
        {
            Assert.That(m.Mesh.ExtraFloats[GlowWeights.Key], Is.EqualTo(0.30f));
            Assert.That(m.GlowScale, Is.EqualTo(0.30f));
        }
        var rest = sc.Meshes.Where(m => m.Mesh != null && m.Mesh.Name != "Sphere02").ToList();
        Assert.That(rest, Is.Not.Empty);
        foreach (var m in rest)
        {
            Assert.That(m.Mesh.ExtraFloats.ContainsKey(GlowWeights.Key), Is.False, m.Mesh.Name);
            Assert.That(m.GlowScale, Is.EqualTo(1f), m.Mesh.Name);
        }
    }

    [Test]
    [GameData]
    public void SceneRootWeightReachesEveryMesh()
    {
        var (packs, spec) = NifEnv.Open();
        var sc = EffectScene.Load(GlowWeights.Load(spec, packs, Effect, "ch/skill/priest/eff_priest_shieldofarcon_keep_01_a.nif"));
        var meshes = sc.Meshes.Where(m => m.Mesh != null && !m.Master).ToList();
        Assert.That(meshes.Count, Is.GreaterThan(4));
        foreach (var m in meshes) Assert.That(m.Mesh.ExtraFloats[GlowWeights.Key], Is.EqualTo(0.60f), m.Mesh.Name);
        Assert.That(meshes.Where(m => m.Mesh.Shimmer).Select(m => m.GlowScale), Is.Not.Empty.And.All.EqualTo(0.60f));
        // the shields draw through MS2CharacterMaterial, which the library builds as an MS2StandardMaterial: the weight applies
        Assert.That(meshes.Where(m => !m.Mesh.Shimmer && m.ActiveMaterial == "MS2CharacterMaterial").Select(m => m.GlowScale),
            Is.Not.Empty.And.All.EqualTo(0.60f));
        // a mesh-particle system's master particles hang off "Master Particles", not "Children": the walk never reaches them
        var masters = sc.Meshes.Where(m => m.Mesh != null && m.Master).ToList();
        Assert.That(masters, Is.Not.Empty);
        foreach (var m in masters) Assert.That(m.Mesh.ExtraFloats.ContainsKey(GlowWeights.Key), Is.False, m.Mesh.Name);
    }

    [Test]
    [GameData]
    public void WeightFollowsTheMaterial()
    {
        var (packs, spec) = NifEnv.Open();
        // knight cross swing: Shape05 has no material (the renderer's NiStandardMaterial adds the whole glow map) and PolyMesh
        // draws through MS2AlphaBoostMaterial (an MS2StandardMaterial)
        var cross = EffectScene.Load(GlowWeights.Load(spec, packs, Effect, "ch/skill/knight/eff_knight_crossswing_cast_01_a.nif"));
        var plain = cross.Meshes.Where(m => m.Mesh?.Name == "Shape05").ToList();
        Assert.That(plain, Is.Not.Empty);
        foreach (var m in plain)
        {
            Assert.That(m.ActiveMaterial, Is.Null);
            Assert.That(m.Mesh.ExtraFloats[GlowWeights.Key], Is.EqualTo(0.50f));
            Assert.That(m.GlowScale, Is.EqualTo(1f));
        }
        var boost = cross.Meshes.Where(m => m.Mesh?.Name == "PolyMesh").ToList();
        Assert.That(boost, Is.Not.Empty);
        foreach (var m in boost)
        {
            Assert.That(m.ActiveMaterial, Is.EqualTo("MS2AlphaBoostMaterial"));
            Assert.That(m.GlowScale, Is.EqualTo(0.80f));
        }
        Assert.That(EffectMesh.UsesGlowModifier("MS2ChaosMaterial"), Is.False);
        Assert.That(EffectMesh.UsesGlowModifier("MS2GlowMaterial"), Is.False);
        Assert.That(EffectMesh.UsesGlowModifier("MS2CharacterSkinMaterial"), Is.True);
        Assert.That(EffectMesh.UsesGlowModifier("MS2CharacterHairMaterial"), Is.True);
    }

    [Test]
    [GameData]
    public void ParticleSystemsTakeTheWeight()
    {
        var (packs, spec) = NifEnv.Open();
        // frost nova: both particle arrays sit under the weighted node at 60; PArray03's quads draw through MS2StandardMaterial,
        // PArray01's through the renderer's default material
        var sc = EffectScene.Load(GlowWeights.Load(spec, packs, Effect, "ch/skill/wizard/eff_wizard_frostnova_cast_01_b.nif"));
        var std = sc.Systems.Where(s => s.Name == "PArray03").ToList();
        Assert.That(std, Is.Not.Empty);
        foreach (var s in std)
        {
            Assert.That(s.Material.Mesh.ExtraFloats[GlowWeights.Key], Is.EqualTo(0.60f));
            Assert.That(s.Material.GlowScale, Is.EqualTo(0.60f));
        }
        var none = sc.Systems.Where(s => s.Name == "PArray01").ToList();
        Assert.That(none, Is.Not.Empty);
        foreach (var s in none)
        {
            Assert.That(s.Material.Mesh.ExtraFloats[GlowWeights.Key], Is.EqualTo(0.60f));
            Assert.That(s.Material.GlowScale, Is.EqualTo(1f));
        }
    }

    [Test]
    [GameData]
    public void LaterEntryWinsAndUnknownNamesAreSkipped()
    {
        var (packs, spec) = NifEnv.Open();
        var nif = NifFile.Load(spec, packs.Read(Effect, MagicArmor));
        GlowWeights.Apply(nif, new[] { ("Sphere02", 30), ("Scene Root", 60), ("NoSuchNode", 10) });
        var sc = EffectScene.Load(nif);
        var meshes = sc.Meshes.Where(m => m.Mesh != null).ToList();
        Assert.That(meshes.Count, Is.GreaterThan(1));
        foreach (var m in meshes) Assert.That(m.Mesh.ExtraFloats[GlowWeights.Key], Is.EqualTo(0.60f), m.Mesh.Name);

        var plain = EffectScene.Load(NifFile.Load(spec, packs.Read(Effect, MagicArmor)));
        Assert.That(plain.Meshes.Where(m => m.Mesh != null).All(m => !m.Mesh.ExtraFloats.ContainsKey(GlowWeights.Key)));
    }
}
