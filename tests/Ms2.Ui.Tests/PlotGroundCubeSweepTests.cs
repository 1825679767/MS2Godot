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
/// The sweep proves the rule against the data, not against itself: every cell a placed cube can reach in a plot (the column
/// over each of its cubes, from the plot's lowest cube up to the group's heightLimit: the build height test HeightOk,
/// FUN_1410d2590; a heightLimit of 0 passes any height) whose first map cube the layer does not keep is an offender.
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
    public void EveryCellAPlacedCubeReachesInAPlotKeepsItsMapCube(string env)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var ugc = new UgcMapTable(packs);
        int fields = 0, plotFields = 0, groundCubes = 0, reachable = 0, offenders = 0, notTaken = 0, aboveLimit = 0, noMap = 0;
        int margin = int.MaxValue;
        var offenderFields = new List<int>();
        bool lithSeen = false;
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("ugcmap/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
                     .OrderBy(e => e, StringComparer.Ordinal))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(entry), out int id)) continue;
            // the field load asks for the file only (UgcMapTable.HasFile); every file has to be a map
            if (UgcMapTable.HasFile(packs, id) != ugc.HasMap(id)) noMap++;
            if (!ugc.HasMap(id)) continue;
            var fd = FieldData.FindById(packs, id);
            string xb = fd == null ? null : FieldData.XBlockOf(packs, id);
            if (string.IsNullOrEmpty(xb)) continue;
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, xb); } catch (Exception) { continue; }
            fields++;
            var cells = new CubeCellMap();
            // each cell's map cube (its first MS2CubeProp, AddMapCube) and its group
            var first = new Dictionary<(int X, int Y, int Z), int>();
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2CubeProp")) continue;
                var at = new Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
                var t = CubeCellMap.MapTraits(e.Get);
                var cell = CubeCell.Of(at);
                if (!cells.AddMapCube(cell, at, t) || !cells.IsMapCubeAt(CubeCell.Key(cell.X, cell.Y, cell.Z))) continue;
                first[(cell.X, cell.Y, cell.Z)] = t.Group;
            }
            var columns = new Dictionary<(int X, int Y), List<(int Z, int Group)>>();
            foreach (var (c, g) in first)
            {
                if (!columns.TryGetValue((c.X, c.Y), out var col)) columns[(c.X, c.Y)] = col = new List<(int, int)>();
                col.Add((c.Z, g));
            }
            bool house = fd.MapType == Hud.HomeMenuEntry.HomeMapType, plots = UgcMapTable.HasFile(packs, id);
            // a plot's columns: its lowest cube per x, y (the ground under the sale post)
            var ground = new Dictionary<(int Group, int X, int Y), int>();
            foreach (var (c, g) in first)
                if (g != 0 && (!ground.TryGetValue((g, c.X, c.Y), out int z0) || c.Z < z0)) ground[(g, c.X, c.Y)] = c.Z;
            if (ground.Count == 0) continue;
            plotFields++;
            groundCubes += ground.Count;
            if (id == Lith) lithSeen = true;
            int fieldOffenders = 0;
            foreach (var ((g, x, y), z0) in ground)
            {
                int limit = ugc.HeightLimitOf(id, g);
                foreach (var (z, cg) in columns[(x, y)])
                {
                    if (z < z0) continue;
                    if (limit > 0 && z > z0 + limit)
                    {
                        // out of the build height: a placed cube never takes it
                        if (cg == 0) { aboveLimit++; margin = Math.Min(margin, z - z0 - limit); }
                        continue;
                    }
                    reachable++;
                    if (!CubeCellMap.KeepsMapCube(house, plots, cg)) fieldOffenders++;
                }
            }
            if (fieldOffenders != 0)
            {
                offenders += fieldOffenders;
                offenderFields.Add(id);
            }
            // the owner's floor at each ground cell: the map cube leaves the cell
            var keys = ground.Select(kv => CubeCell.Key(kv.Key.X, kv.Key.Y, kv.Value)).ToList();
            var load = new LoadCubes(0, keys.Select(k => new ResponseCubePlace(ResponseCubePlace.ModePlace, 0, 0, k,
                Item: new CubeItemInfo { ItemId = Known, Count = 1 })).ToArray());
            Assert.That(cells.Load(load, i => i == Known), Is.EqualTo(keys.Count), $"{xb}: every loaded cube added");
            foreach (int k in keys)
                if (cells.IsMapCubeAt(k)) notTaken++;
        }
        TestContext.Out.WriteLine($"{env}: {fields} fields with a UGC map, {plotFields} with plot cubes, {groundCubes} plot ground cells, "
            + $"{reachable} cells a placed cube reaches, {offenders} not kept ({offenderFields.Count} fields: {string.Join(" ", offenderFields)}), "
            + $"{notTaken} not taken, {aboveLimit} map cubes without a group above the height limit (nearest margin {(margin == int.MaxValue ? 0 : margin)}), "
            + $"{noMap} files that are not a map");
        Assert.That(plotFields, Is.GreaterThan(0));
        Assert.That(lithSeen, Is.True, "Lith Harbor has plots");
        Assert.That(noMap, Is.Zero, "a UGC map file is a map (the load's file lookup)");
        Assert.That(notTaken, Is.Zero, "a loaded cube takes the map cube's cell");
        Assert.That(offenderFields, Is.Empty, "fields whose reachable plot cells hold a map cube the layer does not keep");
    }
}
