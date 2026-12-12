using System.Numerics;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The plot cube clear of a plot release: FUN_1410c2a90 (@0x1410c2a90, cubemapinformationservice_3.cpp:1755-1777) from
/// FUN_1410c44b0 (:2568-2569) when ResponseCube 5's flag byte is 0 (scenestategame.cpp:9953), through FUN_1410c2610
/// (:1724-1747) for each placed cube of the group.
/// </summary>
public class PlotReleaseClearTests
{
    const int Known = 50100001;
    const int Plot = 7, OtherPlot = 8;
    static bool Exists(int id) => id == Known;
    static CubeItemInfo Item() => new() { ItemId = Known, Count = 1 };

    // a 4x4 map floor of plot 7 (CubeSalableGroup 7) and one map cube of plot 8
    static CubeCellMap Map(out List<CubeChange> log)
    {
        var m = new CubeCellMap();
        for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++)
                m.AddMapCube((x, y, 0), new Vector3(x * 150 + 75, y * 150 + 75, 0), new CubeTraits { Kind = 1, Group = Plot });
        m.AddMapCube((9, 9, 0), new Vector3(9 * 150 + 75, 9 * 150 + 75, 0), new CubeTraits { Kind = 1, Group = OtherPlot });
        var l = new List<CubeChange>();
        m.Changed += l.Add;
        log = l;
        return m;
    }

    [Test]
    public void AReleaseClearsThePlotsPlacedCubesAndRebuildsItsMapCubes()
    {
        var m = Map(out var log);
        int onFloor = CubeCell.Key(1, 1, 0), above = CubeCell.Key(1, 1, 1), awayOne = CubeCell.Key(2, 2, 0);
        int other = CubeCell.Key(9, 9, 1), otherFloor = CubeCell.Key(9, 9, 0);
        Assert.That(m.Replace(onFloor, Item(), Exists), Is.True);              // keeps the map cube's group 7
        Assert.That(m.Place(above, Item(), Exists, 0, Plot, 1), Is.True);
        Assert.That(m.Replace(awayOne, Item(), Exists), Is.True);
        Assert.That(m.SendAway(awayOne, 100, 0), Is.True);
        Assert.That(m.Place(other, Item(), Exists, 0, OtherPlot, 1), Is.True);
        log.Clear();

        Assert.That(m.ClearPlotCubes(Plot, _ => true), Is.EqualTo(3));
        // f98's key order; an f2b8 key gets its map cube back, a key without one stays empty
        var keys = new[] { onFloor, above, awayOne };
        Array.Sort(keys);
        var expected = new List<(CubeChangeKind, int)>();
        foreach (int k in keys)
        {
            expected.Add((CubeChangeKind.Removed, k));
            if (k != above) expected.Add((CubeChangeKind.MapRestored, k));
        }
        Assert.That(log.Select(c => (c.Kind, c.Key)), Is.EqualTo(expected));
        Assert.That((m.IsMapCubeAt(onFloor), m.HasCubeAtKey(above), m.IsMapCubeAt(awayOne)), Is.EqualTo((true, false, true)));
        Assert.That(m.TryTraits(onFloor, out var t) && t.Group == Plot && !t.Placed, Is.True);
        // GetCubeAtCell misses an away cube (:1731-1735): its rebuilt map cube takes group 0
        Assert.That(m.TryTraits(awayOne, out var a) && a.Group == 0, Is.True);
        // the other plot's cubes and the plot's own map cubes stay
        Assert.That((m.HasCubeAtKey(other), m.IsMapCubeAt(otherFloor), m.IsMapCubeAt(CubeCell.Key(0, 0, 0))), Is.EqualTo((true, true, true)));
        Assert.That(m.PlacedKeys, Is.EquivalentTo(new[] { other }));
    }

    [Test]
    public void NoSalePostClearsNothing()
    {
        // :1757-1760: "SalePost entity doesn't exist"
        var m = Map(out var log);
        Assert.That(m.Place(CubeCell.Key(1, 1, 1), Item(), Exists, 0, Plot, 1), Is.True);
        log.Clear();
        Assert.That(m.ClearPlotCubes(Plot, _ => false), Is.EqualTo(0));
        Assert.That((log.Count, m.HasCubeAtKey(CubeCell.Key(1, 1, 1))), Is.EqualTo((0, true)));
    }

    [Test]
    public void TheClearRunsAfterThePostCheckAndBeforeTheMarksHide()
    {
        // FUN_1410c44b0: ff8 check (:2566), FUN_1410c2a90 (:2568-2569), marks hide (:2570-2574), RemoveCubeOwner (:2575)
        var cells = Map(out _);
        cells.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeStates, [(Plot, (byte)0)], [], []));
        cells.Plots.SetOwner(Plot, 0, "a", 77);
        Assert.That(cells.Place(CubeCell.Key(1, 1, 1), Item(), Exists, 0, Plot, 1), Is.True);
        var order = new List<string>();
        bool post = false;
        bool Release(bool clear) => cells.Plots.RemoveOwner(Plot, 0, _ => post,
            o => order.Add($"marks owner={cells.Plots.FindOwner(Plot, 0)?.OwnerId}"),
            clear ? p => order.Add($"clear {p} cleared={cells.ClearPlotCubes(p, _ => post)}") : null);

        Assert.That((Release(true), order.Count), Is.EqualTo((false, 0)));    // no post: no clear
        post = true;
        Assert.That(Release(true), Is.True);
        Assert.That(order, Is.EqualTo(new[] { $"clear {Plot} cleared=1", "marks owner=77" }));
        Assert.That(cells.HasCubeAtKey(CubeCell.Key(1, 1, 1)), Is.False);
    }

    [Test]
    public void AFlaggedReleaseKeepsThePlotsCubes()
    {
        // flag byte 1: FUN_1410c44b0(plot, block, false) skips FUN_1410c2a90 (:2568)
        var cells = Map(out _);
        cells.Plots.Apply(new LoadCubesPlots(LoadCubesPlots.ModeStates, [(Plot, (byte)0)], [], []));
        cells.Plots.SetOwner(Plot, 0, "a", 77);
        Assert.That(cells.Place(CubeCell.Key(1, 1, 1), Item(), Exists, 0, Plot, 1), Is.True);
        Assert.That(cells.Plots.RemoveOwner(Plot, 0, _ => true), Is.True);
        Assert.That(cells.HasCubeAtKey(CubeCell.Key(1, 1, 1)), Is.True);
    }
}
