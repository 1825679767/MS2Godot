using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The rain's cube height index at run time (Unk_CubeHeightIndex, cubemapinformationservice_1.cpp:71-103): the cubes that
/// enter and leave the field's cube map and the vibrate objects that break, drop and come back move the column tops the
/// drops land on, and each change marks the rain dirty (DestroyRain).
/// </summary>
public class RainColumnsTests
{
    const int Both = 1, NoCubeProp = 2, NoPhysX = 3;

    static FieldEntity MapCube(int x, int y, int z, bool physX = true, bool vibrate = false, string id = "c")
    {
        var flat = new FlatModel { Name = "cube" };
        flat.Mixins.Add("MS2CubeProp");
        if (vibrate)
        {
            flat.Mixins.Add("MS2Vibrate");
            flat.Props["Enabled"] = "True";
            flat.Props["ShapeDimensions"] = "150, 150, 150";
        }
        var raw = new XEntity { Id = id, ModelName = flat.Name, Name = id };
        raw.Props["Position"] = $"{x * 150}, {y * 150}, {z * 150}";
        raw.Props["GeneratePhysX"] = physX ? "True" : "False";
        raw.Props["brokenDefence"] = "50";
        raw.Props["brokenTick"] = "4000";
        raw.Props["resetTimer"] = "10000";
        raw.Props["frequency"] = "2";
        raw.Props["amp"] = "10";
        raw.Props["duration"] = "1";
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    static FieldEntity Vibrate(int x, int y, int z, string id)
    {
        var e = MapCube(x, y, z, vibrate: true, id: id);
        e.Flat.Mixins.Remove("MS2CubeProp");
        return e;
    }

    /// <summary>The field's wiring (Field.BindRainColumns): the cube map's changes and the vibrate objects' cells.</summary>
    sealed class Rig
    {
        public readonly CubeCellMap Cells = new()
        {
            ItemDataOf = id => id switch
            {
                Both => new ItemData { InstallCubeProp = 1, InstallGeneratePhysX = 1 },
                NoCubeProp => new ItemData { InstallCubeProp = 0, InstallGeneratePhysX = 1 },
                NoPhysX => new ItemData { InstallCubeProp = 1, InstallGeneratePhysX = 0 },
                _ => null,
            },
        };
        public readonly RainCubeHeights Heights;
        public readonly FieldVibrates Vibrates = new() { Random01 = () => 0.5f, RandomBit = () => 1 };
        public int Dirty;

        public Rig(params FieldEntity[] map)
        {
            Heights = RainCubeHeights.Build(map);
            foreach (var e in map)
                if (RainCubeHeights.MakesCube(e))
                    Cells.AddMapCube(RainCubeHeights.Cell(e.Position),
                        new System.Numerics.Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z), CubeCellMap.MapTraits(e.Get));
            Cells.Changed += c => { if (Heights.Apply(c, Cells, Vibrates)) Dirty++; };
            Vibrates.CellCleared = e => { if (Heights.VibrateCleared(e, Cells, Vibrates)) Dirty++; };
            Vibrates.CellReturned = e => { if (Heights.VibrateReturned(e, Cells)) Dirty++; };
            Vibrates.AttachField(map, 0);
        }

        public bool Place(int x, int y, int z, int item) =>
            Cells.Place(CubeCell.Key(x, y, z), new CubeItemInfo { ItemId = item }, _ => true);
    }

    static Vibrate Cast(string name, int serial) => new(0, name, 1, 70000065, 1, 0, 0, default, serial, "", "", 0);

    [Test]
    public void ALeavingCubeBelowTheTopChangesNothing()
    {
        var h = RainCubeHeights.Build(new[] { MapCube(0, 0, 1), MapCube(0, 0, 3), MapCube(0, 0, 5) });
        Assert.That(h.Remove(0, 0, 3, (_, _, z) => z is 1 or 5), Is.False, "the column's height 5 is above 3");
        Assert.That(h.GetHeight(0, 0), Is.EqualTo(5));
    }

    [Test]
    public void ALeavingTopCubeWalksDownToTheNextCubeAndAnEmptyColumnStopsAtZero()
    {
        var h = RainCubeHeights.Build(new[] { MapCube(0, 0, 1), MapCube(0, 0, 3), MapCube(0, 0, 5) });
        Assert.That(h.Remove(0, 0, 5, (_, _, z) => z is 1 or 3), Is.True);
        Assert.That(h.GetHeight(0, 0), Is.EqualTo(3));
        Assert.That(h.Remove(0, 0, 3, (_, _, z) => z == 1), Is.True);
        Assert.That(h.GetHeight(0, 0), Is.EqualTo(1));
        Assert.That(h.Remove(0, 0, 1, (_, _, _) => true), Is.True, "the walk starts below the cell and stops above 0");
        Assert.That(h.GetHeight(0, 0), Is.Zero, "no cube found: height 0, not the empty column's int.MinValue");
        Assert.That(h.Remove(4, 4, 2, (_, _, _) => false), Is.True, "a column with no height yet is set too");
        Assert.That(h.GetHeight(4, 4), Is.Zero);
    }

    [Test]
    public void APlacedCubeRaisesItsColumnOnlyWithItsItemsCubePropAndGeneratePhysX()
    {
        var r = new Rig(MapCube(2, 2, 1));
        Assert.That(r.Place(2, 2, 4, NoCubeProp), Is.True);
        Assert.That(r.Place(2, 2, 6, NoPhysX), Is.True);
        Assert.That(r.Heights.GetHeight(2, 2), Is.EqualTo(1));
        Assert.That(r.Dirty, Is.Zero);
        Assert.That(r.Place(2, 2, 3, Both), Is.True);
        Assert.That(r.Heights.GetHeight(2, 2), Is.EqualTo(3));
        Assert.That(r.Dirty, Is.EqualTo(1));
        Assert.That(r.Place(5, 5, 2, Both), Is.True, "a new column");
        Assert.That(r.Heights.GetHeight(5, 5), Is.EqualTo(2));
        Assert.That(r.Dirty, Is.EqualTo(2));
    }

    [Test]
    public void ARemovedCubeLowersItsColumnToAnyCubeBelowEvenOneWithoutPhysX()
    {
        var r = new Rig(MapCube(2, 2, 1, physX: false));
        r.Place(2, 2, 2, NoPhysX);
        r.Place(2, 2, 3, Both);
        Assert.That(r.Heights.GetHeight(2, 2), Is.EqualTo(3));
        Assert.That(r.Cells.RemoveCube(CubeCell.Key(2, 2, 3)), Is.True);
        Assert.That(r.Heights.GetHeight(2, 2), Is.EqualTo(2), "GetCubeAtCell finds any cube: the walk does not read field6c");
        Assert.That(r.Dirty, Is.EqualTo(2));
    }

    [Test]
    public void TheWalkDownPassesAnAwayCube()
    {
        var r = new Rig();
        r.Place(4, 4, 2, Both);
        r.Place(4, 4, 4, Both);
        Assert.That(r.Cells.SendAway(CubeCell.Key(4, 4, 2), 10000, 0), Is.True);
        Assert.That(r.Heights.GetHeight(4, 4), Is.EqualTo(4), "going away does not touch the heights");
        Assert.That(r.Cells.RemoveCube(CubeCell.Key(4, 4, 4)), Is.True);
        Assert.That(r.Heights.GetHeight(4, 4), Is.EqualTo(0), "GetCubeByKey returns no cube for an away cube, so the walk passes it");
    }

    [Test]
    public void AMapCubeReplacedAndRebuiltLowersThenRaisesItsColumn()
    {
        var r = new Rig(MapCube(3, 3, 2), MapCube(3, 3, 4));
        Assert.That(r.Heights.GetHeight(3, 3), Is.EqualTo(4));
        Assert.That(r.Cells.RemoveCube(CubeCell.Key(3, 3, 4), keep: false), Is.True);
        Assert.That(r.Heights.GetHeight(3, 3), Is.EqualTo(4), "the leave lowers to 2, the rebuild (FUN_1410c2610) raises it again");
        Assert.That(r.Dirty, Is.EqualTo(2));
        Assert.That(r.Cells.RemoveCube(CubeCell.Key(3, 3, 4), keep: true), Is.True);
        Assert.That(r.Heights.GetHeight(3, 3), Is.EqualTo(2));
    }

    [Test]
    public void AMapCubeWithoutGeneratePhysXComingBackRaisesNothing()
    {
        var r = new Rig(MapCube(3, 3, 2), MapCube(3, 3, 4, physX: false));
        Assert.That(r.Heights.GetHeight(3, 3), Is.EqualTo(2));
        Assert.That(r.Cells.RemoveCube(CubeCell.Key(3, 3, 4), keep: false), Is.True);
        Assert.That(r.Heights.GetHeight(3, 3), Is.EqualTo(2));
        Assert.That(r.Dirty, Is.EqualTo(1), "the leave above the top walks down again (dirty), the return has no field6c");
    }

    [Test]
    public void TurningAndGoingAwayDoNotTouchTheHeights()
    {
        var h = RainCubeHeights.Build(new[] { MapCube(1, 1, 3) });
        var cells = new CubeCellMap();
        int key = CubeCell.Key(1, 1, 3);
        foreach (var kind in new[] { CubeChangeKind.Rotated, CubeChangeKind.Away, CubeChangeKind.Back })
            Assert.That(h.Apply(new CubeChange(kind, key, null, 90f), cells, null), Is.False, kind.ToString());
        Assert.That(h.GetHeight(1, 1), Is.EqualTo(3));
    }

    [Test]
    public void ABrokenVibrateCubeLowersItsColumnUntilItsReturnAndAFallLowersItAgain()
    {
        var r = new Rig(MapCube(1, 1, 1), MapCube(1, 1, 3, vibrate: true, id: "crate"));
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(3));
        Assert.That(r.Vibrates.Apply(Cast("crate", 1000), 99, 1000), Is.EqualTo(FieldVibrates.Outcome.Broke));
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(1));
        Assert.That(r.Dirty, Is.EqualTo(1));
        r.Vibrates.Update(5001);
        r.Vibrates.Update(15001);
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(1), "back in view, still dropping in");
        r.Vibrates.Update(15501);
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(3), "the return's end: FindCubeByEntityRef, the cell added");
        Assert.That(r.Dirty, Is.EqualTo(2));
        Assert.That(r.Vibrates.Hide("crate", 20000), Is.EqualTo(FieldVibrates.Outcome.Hidden));
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(1), "StartFall clears the cell too");
        Assert.That(r.Dirty, Is.EqualTo(3));
    }

    [Test]
    public void TheWalkDownSkipsABrokenVibrateCube()
    {
        var r = new Rig(MapCube(1, 1, 1), MapCube(1, 1, 3, vibrate: true, id: "crate"));
        r.Vibrates.Apply(Cast("crate", 1000), 99, 1000);
        Assert.That(r.Place(1, 1, 5, Both), Is.True);
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(5));
        Assert.That(r.Vibrates.BrokenCubeAt(1, 1, 3, r.Cells), Is.True);
        r.Cells.RemoveCube(CubeCell.Key(1, 1, 5));
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(1), "the broken crate's cube at 3 is passed over");
    }

    [Test]
    public void AVibrateObjectWithoutACubeClearsItsCellButItsReturnAddsNothing()
    {
        var r = new Rig(MapCube(1, 1, 1), MapCube(1, 1, 3), Vibrate(1, 1, 3, "door"));
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(3));
        Assert.That(r.Vibrates.Apply(Cast("door", 1000), 99, 1000), Is.EqualTo(FieldVibrates.Outcome.Broke));
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(1), "the client clears the rest cell whatever the entity is (:162-167)");
        Assert.That(r.Vibrates.BrokenCubeAt(1, 1, 3, r.Cells), Is.False, "the cube in its cell is not its entity");
        r.Vibrates.Update(5001);
        r.Vibrates.Update(15001);
        r.Vibrates.Update(15501);
        Assert.That(r.Heights.GetHeight(1, 1), Is.EqualTo(1), "FindCubeByEntityRef finds no cube: the cell stays cleared");
        Assert.That(r.Dirty, Is.EqualTo(1));
    }
}
