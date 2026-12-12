using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The model of the build guide lines (Ms2.Ui.PlotBuildGuides): FUN_1410cc160's instanced MS2PhysXProp
/// (cubemapinformationservice_3.cpp:5622-5631), drawn by the field as one static MultiMesh per model mesh.
/// </summary>
[DataFixture]
public class PlotBuildGuideDataTests
{
    // PlotBuildGuides.Asset (:5622-5624)
    const string Asset = "urn:gamebryo-scenegraph:Eff_Build_GuideLine_01";

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheGuideLineModelIsInTheEffectModels(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        string stem = Asset["urn:gamebryo-scenegraph:".Length..].ToLowerInvariant();
        string entry = packs.FindByFileName(FieldEntity.EffectArchive, stem + ".nif");
        Assert.That(entry, Is.Not.Null, $"{stem}.nif in {FieldEntity.EffectArchive}");
        var nif = NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read(FieldEntity.EffectArchive, entry));
        var md = ModelData.Load(nif);
        Assert.That(KfAnimation.FromControllers(nif, loopWhenAnyLoops: true), Is.Null, "no controllers: the copies are static");
        Assert.That(md.Meshes.Select(m => m.Name), Is.EquivalentTo(new[] { "Plane52", "Plane58", "Tube39", "Tube38" }), env);
    }
}
