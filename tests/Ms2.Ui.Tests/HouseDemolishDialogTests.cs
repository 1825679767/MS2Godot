using System.Numerics;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIHouseDemolishDialog (UI 0x4ea1, unit_14134fc90.cpp): Show/Hide/Refresh (@0x1413503b0, @0x141350440, @0x141350490), the
/// dirty tick (vfunc_15 @0x141350320), the building notify (@0x141350810), the cube map service's panel rule (FUN_1410ca170
/// :5018-5023) with its near groups (FUN_1410bb170), the own plot test (FUN_1410ca900) and the building count (FUN_1410d27c0)
/// on the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class HouseDemolishDialogTests
{
    const int Known = 50100001, OtherKnown = 50100002;
    static bool Exists(int id) => id is Known or OtherKnown;
    static CubeItemInfo Item(int id) => new() { ItemId = id, Count = 1 };
    sealed record Row(int Height, int Limit);

    /// <summary>A 5x5 ground of group 7 at z 0, a group 0 cube and a group 8 cube in the box, a group 9 cube out of it.</summary>
    static CubeCellMap Plot()
    {
        var m = new CubeCellMap();
        for (int x = 0; x <= 4; x++)
            for (int y = 0; y <= 4; y++)
                m.AddMapCube(CubeCell.Key(x, y, 0), new CubeTraits { Group = x == 4 && y == 4 ? 9 : 7 });
        m.AddMapCube(CubeCell.Key(1, 1, 1), new CubeTraits { Group = 0 });
        m.AddMapCube(CubeCell.Key(3, 3, 1), new CubeTraits { Group = 8 });
        return m;
    }

    [Test]
    public void TheNearGroupsAreTheBoxAroundTheCellBehindThePawnWithTheirNearestCube()
    {
        var m = Plot();
        var near = new Dictionary<int, (int X, int Y, int Z)>();
        // InFrontOf(pawn, 0, -150, 0): (385, 385, 1), the cell (2, 2, 0) holds a cube; the box is x/y 1..3, z -2..2
        m.NearGroups(new Vector3(310, 310, 151), 0, 1, 2, near);
        Assert.That(near.Keys.OrderBy(k => k), Is.EqualTo(new[] { 7, 8 }), "group 0 skipped, group 9 out of the box");
        Assert.That(near[7], Is.EqualTo((2, 2, 0)));
        Assert.That(near[8], Is.EqualTo((3, 3, 1)));
    }

    [Test]
    public void NoBaseCubeGivesNoGroups()
    {
        var near = new Dictionary<int, (int X, int Y, int Z)>();
        Plot().NearGroups(new Vector3(3000, 3000, 151), 0, 5, 2, near);
        Assert.That(near, Is.Empty);
    }

    [Test]
    public void AnOwnGroupNeedsTheOwnerAndCubes()
    {
        var m = Plot();
        m.Plots.SetOwner(7, 100, "a", 42);
        m.Plots.SetOwner(3, 100, "a", 42);
        Assert.That(m.OwnsGroupWithCubes(7, 100, 42), Is.True);
        Assert.That(m.OwnsGroupWithCubes(7, 100, 99), Is.False, "another account");
        Assert.That(m.OwnsGroupWithCubes(7, 101, 42), Is.False, "another block");
        Assert.That(m.OwnsGroupWithCubes(3, 100, 42), Is.False, "no cubes in the group");
    }

    [Test]
    public void TheBuildingCountTakesTheLowestOwnGroupsColumnsUpToTheHeight()
    {
        var m = Plot();
        m.Plots.SetOwner(7, 100, "a", 42);
        m.Plots.SetOwner(8, 100, "b", 42);
        m.Place(CubeCell.Key(2, 2, 1), Item(Known), Exists);
        m.Place(CubeCell.Key(2, 2, 3), Item(OtherKnown), Exists);
        m.Place(CubeCell.Key(0, 0, 2), Item(Known), Exists);
        m.Place(CubeCell.Key(0, 0, 6), Item(Known), Exists);   // above the height
        bool ok = m.PlaceCount(42, 100, false, g => g is 7 or 8 ? new Row(5, g == 7 ? 3 : 50) : null, r => r.Height, r => r.Limit,
            id => id == Known, out int n, out int limit);
        Assert.That((ok, n, limit), Is.EqualTo((true, 2, 3)), "group 7 (the lowest); only Known counts; z 6 above 5");
        m.Place(CubeCell.Key(1, 0, 1), Item(Known), Exists);
        ok = m.PlaceCount(42, 100, false, g => g is 7 or 8 ? new Row(5, g == 7 ? 3 : 50) : null, r => r.Height, r => r.Limit,
            id => id == Known, out n, out limit);
        Assert.That((ok, n, limit), Is.EqualTo((false, 3, 3)), "full");
        Assert.That(m.PlaceCount(99, 100, false, g => new Row(5, 3), r => r.Height, r => r.Limit, _ => true, out n, out limit),
            Is.False);
        Assert.That((n, limit), Is.EqualTo((0, 0)), "no own group");
    }

    [Test]
    public void TheRuleShowsByAnOwnPlotOutsideAHouse()
    {
        Assert.That(HouseDemolishDialogController.ShowsFor(0, true), Is.True);
        Assert.That(HouseDemolishDialogController.ShowsFor(0, false), Is.False);
        Assert.That(HouseDemolishDialogController.ShowsFor(5, true), Is.False);
        Assert.That(HouseDemolishDialogController.IsBuilding(6, 4), Is.True);
        Assert.That(HouseDemolishDialogController.IsBuilding(6, 3), Is.False);
        Assert.That(HouseDemolishDialogController.IsBuilding(5, 4), Is.False);
    }

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    static string Text(UiHost h, string child) => h.Get(h.Child(child), "htmlText")?.ToString() ?? "";
    static bool Visible(UiHost h) => h.Get(h.Entity, "visible") is true;

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieLoadsHiddenAndShowWritesTheCountAndKey(string set)
    {
        var (packs, src) = Data();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var count = (2, 5);
        string key = "KEY_Z";
        var c = new HouseDemolishDialogController
        {
            Indoor = () => false,
            BuildingCount = () => count,
            ActionKeyName = id => id == HouseDemolishDialogController.DemolishAction ? key : "?",
            Common = id => id == HouseDemolishDialogController.CountText ? "built {0}/{1}" : "",
        };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        Assert.That(h.Child("m_textField"), Is.Not.Null);
        Assert.That(h.Child("m_textKey"), Is.Not.Null);
        Assert.That(Visible(h), Is.False, "loaded hidden");
        c.Show();
        Assert.That(Visible(h), Is.True);
        Assert.That(Text(h, "m_textField"), Does.Contain("built 2/5"));
        Assert.That(Text(h, "m_textKey"), Does.Contain("KEY_Z"));
        count = (3, 5);
        c.OnBuildingCount(Known, false);
        Assert.That(c.Dirty, Is.Zero, "not a building");
        c.OnBuildingCount(Known, true);
        c.Tick(100);
        Assert.That(Text(h, "m_textField"), Does.Contain("built 2/5"), "before 300 ms");
        c.Tick(250);
        Assert.That(Text(h, "m_textField"), Does.Contain("built 3/5"));
        c.Hide();
        Assert.That(Visible(h), Is.False);
        count = (4, 5);
        c.Show();
        Assert.That(c.Dirty, Is.EqualTo(HouseDemolishDialogController.DirtyCount | HouseDemolishDialogController.DirtyKey),
            "a later show marks both dirty");
        c.Tick(400);
        Assert.That(Text(h, "m_textField"), Does.Contain("built 4/5"));
        // NotifyChangeGameOptionInput (@0x141350770): only option 9 marks the key line, and only while shown
        key = "KEY_X";
        c.OnGameOptionInput(10);
        Assert.That(c.Dirty, Is.Zero, "another input option");
        c.OnGameOptionInput(HouseDemolishDialogController.KeyOption);
        Assert.That(c.Dirty, Is.EqualTo(HouseDemolishDialogController.DirtyKey));
        c.Tick(400);
        Assert.That(Text(h, "m_textKey"), Does.Contain("KEY_X"));
        c.Hide();
        c.OnGameOptionInput(HouseDemolishDialogController.KeyOption);
        Assert.That(c.Dirty, Is.Zero, "hidden: nothing");
        Assert.That(rt.Errors, Is.Empty);
    }
}
