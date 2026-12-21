using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The solid box of the Stellar Chest and the Lumina cube (<see cref="NpcSolidProps"/>, GitHub issue #81) is the size of the
/// model's own mesh: the mesh named like the model in each nif has the bounds the constants say (the model's other meshes are
/// effect planes). The rows are the ones the data has: every row whose model is one of the two.
/// </summary>
[DataFixture]
public class NpcSolidPropsTests
{
    [Test]
    [GameData]
    public void TheBoxIsTheModelsMeshBounds()
    {
        var (packs, spec) = NifEnv.Open();
        var table = new NpcTable(packs, "en");
        int checkedModels = 0;
        foreach (var kfm in new[] { NpcSolidProps.StellarChest, NpcSolidProps.LuminaCube })
        {
            var row = table.Rows.FirstOrDefault(r => r.Kfm == kfm);
            if (row == null) continue;
            string id = kfm[..8];
            var nif = NifFile.Load(spec, packs.Read("Resource/Model/Npc", $"{id[..2]}/{id}/{kfm}.nif"));
            var md = ModelData.Load(nif);
            var mesh = md.Meshes.First(m => m.Name == kfm);
            float[] mn = { 1e9f, 1e9f, 1e9f }, mx = { -1e9f, -1e9f, -1e9f };
            for (int i = 0; i < mesh.Positions.Length; i++)
            {
                int a = i % 3;
                mn[a] = Math.Min(mn[a], mesh.Positions[i]); mx[a] = Math.Max(mx[a], mesh.Positions[i]);
            }
            var box = NpcSolidProps.For(kfm).Value;
            TestContext.Out.WriteLine($"{DataSets.Var}: {kfm}: mesh {mx[0] - mn[0]:0.0} x {mx[1] - mn[1]:0.0} x {mx[2] - mn[2]:0.0} (feet at z {mn[2]:0.0}), box {box}");
            Assert.That(box.Width, Is.EqualTo(mx[0] - mn[0]).Within(1f), kfm + " width");
            Assert.That(box.Depth, Is.EqualTo(mx[1] - mn[1]).Within(1f), kfm + " depth");
            Assert.That(box.Height, Is.EqualTo(mx[2]).Within(1f), kfm + " height");
            Assert.That(mn[2], Is.EqualTo(0).Within(1f), kfm + " stands on its feet");
            Assert.That(row.CapsuleRadius * 2, Is.GreaterThan(box.Width), kfm + ": the row's capsule is wider than the model (the reason for the box)");
            checkedModels++;
        }
        if (checkedModels == 0 && !Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, "GemStoneJewelBox_01"))
            Assert.Ignore("the chests' feature (GemStoneJewelBox_01) is off in this data set, so its table loads no row of either model");
        Assert.That(checkedModels, Is.GreaterThan(0), "no row of either model in this data");
    }

    /// <summary>The rows that get the solid box are pinned: a data patch that gives another row one of the two models shows up here.</summary>
    [Test]
    [GameData]
    public void TheSolidRowsArePinned()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var table = new NpcTable(packs, "en");
        var ids = table.Rows.Where(r => NpcSolidProps.For(r.Kfm) != null).Select(r => r.Id).OrderBy(i => i).ToArray();
        TestContext.Out.WriteLine($"{DataSets.Var}: rows 11004216 / 11004449: " + string.Join(", ", table.Rows.Where(r => r.Id is 11004216 or 11004449).Select(r => $"{r.Id} kfm '{r.Kfm}'")));
        TestContext.Out.WriteLine($"{DataSets.Var}: solid rows {string.Join(", ", ids)}");
        // the GMS2 data has no Lumina cube rows (its table ends at the Stellar Chest's two)
        // and a later GMS2 build turns the chests' feature (GemStoneJewelBox_01) off, so its table loads neither
        int[] want = DataSets.Name == "gms2"
            ? (Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, "GemStoneJewelBox_01") ? new[] { 11004215, 11004448 } : Array.Empty<int>())
            : new[] { 11004215, 11004216, 11004448, 11004449 };
        Assert.That(ids, Is.EqualTo(want));
    }

    [Test]
    public void NoOtherModelIsASolidProp()
    {
        Assert.That(NpcSolidProps.For("11004215_chest"), Is.Not.Null);
        Assert.That(NpcSolidProps.For("11004216_chest"), Is.Not.Null);
        Assert.That(NpcSolidProps.For("02010001_Stan"), Is.Null);
        Assert.That(NpcSolidProps.For(null), Is.Null);
        Assert.That(NpcSolidProps.For(""), Is.Null);
    }
}
