using System;
using System.IO;
using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The sale post's model by the plot's state: FUN_1410cf160 (cubemapinformationservice_3.cpp:4026-4032) keeps each MS2SalePost
/// (0xf01a7608) by its group (FUN_1410bbf20, ff8), and LoadCubes mode 1 (OnLoadCubes, scenestategame.cpp:10902-10911) runs
/// FUN_1410bbc00 for each plot it names, whose FUN_1410bbcd0 (@0x1410bbcd0, :3160-3184) sets the post's NifAsset (0x770e5fc6)
/// to its ForSaleAsset (0x2472f50d, state 2, also the default with no sale state), SoldOutAsset (0x811e9044, state 1) or
/// WaitingAsset (0x46fed193, state 4), and to an empty asset for any other state. On every field (the 9999xxxx test maps aside) the
/// posts have no model of their own and all three are empty, so no state draws a post, as ours draws none for a post with no NifAsset.
/// </summary>
[DataFixture]
public class SalePostModelTests
{
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void NoStateOfAHousingSalePostDrawsAModel(string env)
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        int fields = 0, maps = 0, posts = 0;
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            var name = Path.GetFileNameWithoutExtension(x);
            if (name.StartsWith("9999")) continue;   // the 9999xxxx test maps (99999938/99999939 set the assets), no field of the game
            var map = FieldMap.Load(packs, flats, name);
            fields++;
            var here = map.Entities.Where(e => e.HasMixin("MS2SalePost")).ToList();
            if (here.Count == 0) continue;
            maps++;
            posts += here.Count;
            foreach (var e in here)
                foreach (var key in new[] { "ForSaleAsset", "SoldOutAsset", "WaitingAsset", "NifAsset" })
                {
                    Assert.That(e.Has(key), $"{name} {e.Name}: the post's flat has {key}");
                    Assert.That(e.Get(key), Is.Empty, $"{name} {e.Name} {key}");
                }
        }
        TestContext.Out.WriteLine($"{env}: {fields} fields, {maps} with sale posts, {posts} posts, none with a model");
        Assert.That(posts, Is.GreaterThan(0), "the walk found the housing posts");
    }
}
