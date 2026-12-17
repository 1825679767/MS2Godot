using System.Collections.Generic;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;
using Kind = Ms2.Ui.CubeCraftState.ConstructionGuide.ModelKind;

namespace Ms2.Ui.Tests;

/// <summary>The construction guide's model choice (FUN_1410a2a60, cubecraft_1.cpp:669-694): a fitting doll item gets the
/// doll (CFittingDollCubeGuide) only while the owner's craft is in mode 0 or 2 (FUN_1410ad6a0, cubecraft_2.cpp:763-776;
/// FUN_1407072e0, objectdata.cpp:420-435), else its preset or install asset.</summary>
[DataFixture]
public class ConstructionGuideDollTests
{
    /// <summary>The furnishing item files (50xxxxxx), every item with an install objCode.</summary>
    static List<int> InstallItems(GameTables t)
    {
        var ids = new List<int>();
        for (int id = 50000000; id < 51000000; id++)
            if (t.Items.Get(id) is { InstallObjCode: not 0 }) ids.Add(id);
        return ids;
    }

    [Test, GameData]
    public void EveryFittingDollItemGetsTheDollInModes0And2Only()
    {
        using var packs = new PackSet(DataSets.Dir());
        var t = new GameTables(packs, "en");
        int dolls = 0, others = 0;
        foreach (int id in InstallItems(t))
        {
            var d = t.Items.Get(id);
            bool doll = t.ObjectDataOf(d.InstallObjCode)?.Cube is { Enabled: true, ControlType: 3, UiFunction: 2 };
            var rest = string.IsNullOrEmpty(d.InstallPreset) ? Kind.Asset : Kind.Preset;
            Assert.That(CubeCraftState.ConstructionGuide.ModelOf(1, id, d, t.ObjectDataOf), Is.EqualTo(rest), $"{id} mode 1");
            Assert.That(CubeCraftState.ConstructionGuide.ModelOf(3, id, d, t.ObjectDataOf), Is.EqualTo(rest), $"{id} mode 3");
            foreach (int mode in new[] { 0, 2 })
                Assert.That(CubeCraftState.ConstructionGuide.ModelOf(mode, id, d, t.ObjectDataOf), Is.EqualTo(doll ? Kind.FittingDoll : rest),
                    $"{id} mode {mode}");
            if (!doll) { others++; continue; }
            dolls++;
            // the doll's build data (InitFromItem): every doll item resolves with a valid kfm asset in Resource/Model/Character
            var meta = FittingDollStore.ResolveFromTables(t, id);
            Assert.That(meta, Is.Not.Null, $"{id} doll data");
            Assert.That(meta.Value.Asset, Is.Not.Empty, $"{id} doll asset");
            string kfmEntry = $"fittingdoll/{meta.Value.Asset.ToLowerInvariant()}.kfm";
            Assert.That(packs.Exists("Resource/Model/Character", kfmEntry), Is.True, $"{id} kfm {kfmEntry}");
            var kfm = Ms2.Formats.Model.KfmFile.Load(packs, "Resource/Model/Character", kfmEntry);
            string nifEntry = Ms2.Formats.Model.KfmFile.Resolve(kfmEntry, kfm.Nif);
            Assert.That(packs.Exists("Resource/Model/Character", nifEntry), Is.True, $"{id} nif {nifEntry}");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {dolls} fitting doll items, {others} other install items");
        Assert.That(dolls, Is.GreaterThan(0));
        Assert.That(others, Is.GreaterThan(dolls));
    }

    [Test]
    public void NoItemDataNoGuideAndNoItemNoDoll()
    {
        Assert.That(CubeCraftState.ConstructionGuide.ModelOf(0, 50100001, null, _ => null), Is.EqualTo(Kind.None));
        var d = new Items.ItemData { InstallObjCode = 1 };
        var od = new Ms2.Formats.World.ObjectData();
        od.Cube.Enabled = true; od.Cube.ControlType = 3; od.Cube.UiFunction = 2;
        Assert.That(CubeCraftState.ConstructionGuide.ModelOf(0, 0, d, _ => od), Is.EqualTo(Kind.Asset));
        Assert.That(CubeCraftState.ConstructionGuide.ModelOf(0, 7, d, _ => od), Is.EqualTo(Kind.FittingDoll));
        od.Cube.Enabled = false;
        Assert.That(CubeCraftState.ConstructionGuide.ModelOf(0, 7, d, _ => od), Is.EqualTo(Kind.Asset));
    }
}
