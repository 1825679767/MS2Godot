using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CubeHolderManager::FUN_1410b50d0 (@0x1410b50d0, cubemapinformationservice_2.cpp:72-88), the build mode entry's cube
/// (MyPC::FUN_14152feb0 without a palette ask): the default list's first cube IsItemAllowedInCurrentSpace (@0x1410b5f10,
/// :221-229) allows, none while holding a lift (craft mode 2), without a field or with no cube the space allows.
/// </summary>
[DataFixture]
public class CubeHolderSpaceTests
{
    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables() => tablesBySet.Value ??= GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");

    static CubeHolder Holder(int mask, int craftMode = 1, bool field = true)
    {
        var ctx = new CubePaletteContext
        {
            Tables = Tables(), HasPc = () => true, InOwnersHouse = () => false, PcVip = () => 0, PlotMode = () => 1,
            Field = () => field ? new FieldData { Id = 1, IndoorMask = mask } : null, CraftMode = () => craftMode,
            PlacedById = _ => 0, PlacedByIdAndOwner = (_, _) => 0, PlacedByUid = _ => 0,
        };
        return new CubeHolder(ctx);
    }

    static int FirstCovering(CubeHolder h, int mask)
    {
        for (int i = 0; i < h.Cubes.Count; i++)
            if ((h.Cubes[i].Data.InstallSpace & mask) == mask) return i;
        return -1;
    }

    static int Pick(int mask, int sort, out CubeHolder h, out CubeItemInfo info)
    {
        h = Holder(mask);
        if (sort != 5) h.LoadCubes(new CubePaletteFilter { SortType = sort });
        var kept = new List<UgcCube>(h.Cubes);
        info = h.SelectFirstAllowed();
        Assert.That(h.Cubes, Is.Not.Empty, $"mask {mask} sort {sort}: the default list loads when empty");
        if (sort != 5) Assert.That(h.Cubes, Is.EqualTo(kept), "a loaded list is kept");
        int want = FirstCovering(h, mask);
        if (want < 0) Assert.That((info, h.Selected), Is.EqualTo(((CubeItemInfo)null, (UgcCube)null)), $"mask {mask} sort {sort}");
        else
        {
            Assert.That(info, Is.SameAs(h.Cubes[want].Info), $"mask {mask} sort {sort}: cube {want} of {h.Cubes.Count}");
            Assert.That(h.Selected, Is.SameAs(h.Cubes[want]));
        }
        return want;
    }

    /// <summary>The default list (sort 5) and the lists the palette's other sorts leave in the holder (FUN_1410b50d0 loads the
    /// default list only when the holder is empty) on an outdoor field and both indoor types: the data's install spaces (1, 6,
    /// 7) cover the whole indoor mask of every field whose list takes them (FUN_140df23f0's outdoor bit 1 / indoor bits 6), so
    /// outside a lift the entry's cube is the list's first.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheEntryTakesTheListsFirstCubeTheFieldsSpaceAllows(string set)
    {
        foreach (int mask in new[] { 1, 2, 4 })
            for (int sort = 0; sort <= 5; sort++)
            {
                int want = Pick(mask, sort, out var h, out _);
                Assert.That(want, Is.EqualTo(0), $"mask {mask} sort {sort}");
                foreach (var c in h.Cubes) Assert.That(h.IsItemAllowedInCurrentSpace(c.ItemId), Is.True, $"mask {mask}: {c.ItemId} space {c.Data.InstallSpace}");
            }
    }

    /// <summary>The space test is the whole mask, not a shared bit: with a two-bit mask (3) the list the palette's name search
    /// leaves for an item of install space 1 does not give that item.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheSpaceMustCoverTheWholeMask(string set)
    {
        var all = Holder(3);
        all.LoadCubes(new CubePaletteFilter());
        var one = all.Cubes.FirstOrDefault(c => (c.Data.InstallSpace & 3) == 1 && !string.IsNullOrEmpty(c.Name));
        Assert.That(one, Is.Not.Null, "an outdoor-only item");
        var h = Holder(3);
        h.LoadCubes(new CubePaletteFilter { Text = one.Name });
        Assert.That(h.Cubes.Any(c => c.ItemId == one.ItemId), Is.True, "the search finds it");
        var info = h.SelectFirstAllowed();
        int want = FirstCovering(h, 3);
        Assert.That(want, Is.Not.EqualTo(0), $"{one.ItemId} '{one.Name}' heads a list of {h.Cubes.Count}");
        Assert.That(info, want < 0 ? Is.Null : Is.SameAs(h.Cubes[want].Info));
        Assert.That(info?.ItemId ?? 0, Is.Not.EqualTo(one.ItemId));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void NoCubeWhileHoldingALiftOrWithoutAField(string set)
    {
        var lift = Holder(2, craftMode: 2);
        Assert.That(lift.SelectFirstAllowed(), Is.Null, "craft mode 2 allows nothing");
        Assert.That(lift.Selected, Is.Null);
        Assert.That(lift.Cubes, Is.Not.Empty);
        var none = Holder(2, field: false);
        Assert.That(none.SelectFirstAllowed(), Is.Null, "no field, no list and nothing allowed");
        Assert.That(none.Cubes, Is.Empty);
    }
}
