using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The late start of the props with a RandomStartDelay (<see cref="RandomStart"/>), and every such prop of the maps.</summary>
[DataFixture]
public class RandomStartTests
{
    [Test]
    public void TheWaitEndsOnAFullSecond()
    {
        Assert.That(RandomStart.Wait(0, 5, 100.25), Is.EqualTo(0), "no delay");
        Assert.That(RandomStart.Wait(3, 0, 100.25), Is.EqualTo(0), "a roll of 0 is due at once");
        Assert.That(RandomStart.Wait(3, 2, 100.25), Is.EqualTo(1.75).Within(1e-9));
        Assert.That(RandomStart.Wait(3, 5, 100), Is.EqualTo(2).Within(1e-9), "the roll is below the delay");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheLatePropsAreEffectsNotSeenBeforeTheirStart(string env)
    {
        var (packs, spec) = NifEnv.Open();
        using var _ = packs;
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var late = packs.List(XBlock.Archive).Where(x => x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) && x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => FieldMap.Load(packs, flats, Path.GetFileNameWithoutExtension(x)).Entities).Where(e => e.Number("RandomStartDelay") > 0).ToList();
        TestContext.Out.WriteLine($"{env}: {late.Count} late props: {string.Join(", ", late.GroupBy(e => (e.ModelName, e.Number("RandomStartDelay"))).Select(g => $"{g.Key} x{g.Count()}"))}");
        Assert.That(late, Has.Count.EqualTo(5));
        foreach (var model in late.GroupBy(e => e.Get("NifAsset")))
        {
            Assert.That(model.All(e => e.HasMixin("EffectMesh")), Is.True, "played by FieldEffects");
            var (archive, entry) = assets.Resolve(model.Key);
            var scene = EffectScene.Load(GlowWeights.Load(spec, packs, archive, entry));
            Assert.That(scene.Meshes, Is.Not.Empty, entry);
            // the pose while it waits: long past the end of each clamped controller
            foreach (var m in scene.Meshes) Assert.That(m.Opacity(1000, true), Is.EqualTo(0).Within(1e-6), $"{entry} {m.Mesh.Name}");
        }
    }
}
