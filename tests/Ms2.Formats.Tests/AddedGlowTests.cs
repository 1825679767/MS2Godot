using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The glow map a mesh adds to its lit colour (MS2StandardMaterial::HandleMS2PostLightTextureApplication,
/// ms2standardmaterial.cpp:1541-1556): every material type but the chaos ones, not the standard type alone.</summary>
[DataFixture]
public class AddedGlowTests
{
    static ModelMesh Mesh(string material, float? modifier)
    {
        var m = new ModelMesh { Material = material };
        m.Textures["glow"] = "a_g.dds";
        if (modifier is { } v) m.ExtraFloats[GlowWeights.Key] = v;
        return m;
    }

    [TestCase("MS2StandardMaterial")]
    [TestCase("MS2GlassMaterial")]
    [TestCase("MS2CharacterMaterial")]
    [TestCase("MS2CharacterSkinMaterial")]
    [TestCase("MS2CharacterHairMaterial")]
    public void AMaterialOfTheClientAddsItTimesTheMeshsModifier(string material)
    {
        Assert.That(Mesh(material, null).AddedGlow(), Is.EqualTo(1f));
        Assert.That(Mesh(material, 0.25f).AddedGlow(), Is.EqualTo(0.25f));
    }

    [TestCase("MS2ChaosMaterial")]
    [TestCase("MS2ChaosSkinMaterial")]
    [TestCase("MS2ChaosHairMaterial")]
    public void TheChaosMaterialsAddNone(string material) => Assert.That(Mesh(material, 0.25f).AddedGlow(), Is.Null);

    [Test]
    public void WithoutAMaterialItIsAddedWhole() => Assert.That(Mesh(null, 0.25f).AddedGlow(), Is.EqualTo(1f));

    [Test]
    public void WithoutAGlowMapNoneIsAdded() => Assert.That(new ModelMesh { Material = "MS2CharacterMaterial" }.AddedGlow(), Is.Null);

    /// <summary>A fishing rod both data sets hold: a character material with a glow map.</summary>
    [Test]
    [GameData]
    public void AnItemWithACharacterMaterialGlows()
    {
        var model = ModelData.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()),
            PackSet.Shared(DataSets.Dir()).Read("Resource/Model/Item", "1/90/19000025_fishingrod025.nif")));
        var glowing = model.Meshes.Where(m => m.Textures.ContainsKey("glow") && m.TakesCharacterLight()).ToArray();
        Assert.That(glowing, Is.Not.Empty);
        Assert.That(glowing.Select(m => m.AddedGlow()), Is.All.EqualTo(1f));
    }
}
