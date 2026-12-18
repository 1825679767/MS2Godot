using System.Numerics;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The plots' own ground cubes (the map's MS2CubeProp entities with a CubeSalableGroup) of every field with a UGC map file:
/// a LoadCubes cube at one of their cells takes the cell (OnLoadCubes mode 0's FUN_1410c1910 with 0, scenestategame.cpp:10857-10897),
/// so the field layer has to keep those map cubes with their draws (<see cref="CubeCellMap.KeepsMapCube"/>). A field that
/// does not would draw the owner's floor cube and the plot's ground cube in the same place, the two flickering in turn.
/// </summary>
[DataFixture]
public class PlotGroundCubeSweepTests
{
    const int Lith = 2000062;
    const int Known = 50100001;

    [Test]
    public void AHouseKeepsEveryMapCubeAndAPlotFieldItsPlotCubes()
    {
        Assert.That(CubeCellMap.KeepsMapCube(house: true, plotField: false, group: 0), Is.True, "a house's map cube");
        Assert.That(CubeCellMap.KeepsMapCube(house: false, plotField: true, group: 2), Is.True, "a plot's ground cube in a town");
        Assert.That(CubeCellMap.KeepsMapCube(house: false, plotField: true, group: 0), Is.False, "a town's other map cube");
        Assert.That(CubeCellMap.KeepsMapCube(house: false, plotField: false, group: 2), Is.False, "a field without plots or a house");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryPlotGroundCubeIsKeptAndALoadedCubeTakesItsCell(string env)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var ugc = new UgcMapTable(packs);
        int fields = 0, plotFields = 0, groundCubes = 0, notKept = 0, notTaken = 0, otherKept = 0;
        var notKeptFields = new List<int>();
        bool lithSeen = false;
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("ugcmap/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(e => e, StringComparer.Ordinal))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(entry), out int id) || !ugc.HasMap(id)) continue;
            var fd = FieldData.FindById(packs, id);
            string xb = fd == null ? null : FieldData.XBlockOf(packs, id);
            if (string.IsNullOrEmpty(xb)) continue;
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, xb); } catch (Exception) { continue; }
            fields++;
            var cells = new CubeCellMap();
            var keys = new List<int>();
            bool house = fd.MapType == Hud.HomeMenuEntry.HomeMapType, plots = ugc.HasMap(id);
            int fieldNotKept = 0;
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2CubeProp")) continue;
                var at = new Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
                var t = CubeCellMap.MapTraits(e.Get);
                var cell = CubeCell.Of(at);
                // the first cube of a cell is the map's (AddMapCube); a plot cube is one with a group
                if (!cells.AddMapCube(cell, at, t) || !cells.IsMapCubeAt(CubeCell.Key(cell.X, cell.Y, cell.Z))) continue;
                bool kept = CubeCellMap.KeepsMapCube(house, plots, t.Group);
                if (t.Group == 0)
                {
                    if (kept && !house) otherKept++;
                    continue;
                }
                keys.Add(CubeCell.Key(cell.X, cell.Y, cell.Z));
                if (!kept) fieldNotKept++;
            }
            if (keys.Count == 0) continue;
            plotFields++;
            groundCubes += keys.Count;
            if (id == Lith) lithSeen = true;
            if (fieldNotKept != 0)
            {
                notKept += fieldNotKept;
                notKeptFields.Add(id);
            }
            // the owner's floor at each ground cell: the map cube leaves the cell
            var load = new LoadCubes(0, keys.Select(k => new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, k,
                Item: new CubeItemInfo { ItemId = Known, Count = 1 })).ToArray());
            Assert.That(cells.Load(load, i => i == Known), Is.EqualTo(keys.Count), $"{xb}: every loaded cube added");
            foreach (int k in keys)
                if (cells.IsMapCubeAt(k)) notTaken++;
        }
        TestContext.Out.WriteLine($"{env}: {fields} fields with a UGC map, {plotFields} with plot ground cubes, {groundCubes} ground cubes, "
            + $"{notKept} not kept with their draws ({notKeptFields.Count} fields: {string.Join(" ", notKeptFields)}), {notTaken} not taken, "
            + $"{otherKept} other map cubes kept outside a house");
        Assert.That(plotFields, Is.GreaterThan(0));
        Assert.That(lithSeen, Is.True, "Lith Harbor has plots");
        Assert.That(notTaken, Is.Zero, "a loaded cube takes the map cube's cell");
        Assert.That(notKeptFields, Is.Empty, "fields whose plot ground cubes would draw under the owner's cubes");
        Assert.That(otherKept, Is.Zero, "a plot field keeps only its plots' cubes");
    }
}
