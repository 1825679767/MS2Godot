using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CBreedingCubeObject::vfunc_2 / vfunc_3 / vfunc_5 / vfunc_10 / ~CBreedingCubeObject (functioncubeobject.cpp:1451-1632):
/// spawned animal entity (m_entPet) lifecycle, visibility (state 0 hides, states 1/2 show), looped animation (Idle_A),
/// rotation on Turn, teardown on Remove/Dispose, and exclusion of kind 7 from AnimatedFunctionCubeTracker.
/// </summary>
public sealed class BreedingAnimalTests
{
    static ObjectData MakeBreedingObject(int spawnNpcId = 50000001, int defaultState = 1, int useKfm = 1)
    {
        var d = new ObjectData();
        d.Cube.Enabled = true;
        d.Cube.ControlType = 7;
        d.Cube.StateChangeAction = 1;
        d.Cube.DefaultState = defaultState;
        d.Cube.UseKfm = useKfm;
        d.Cube.SpawnNpcId = spawnNpcId;
        d.Cube.RecipeId = 50000001;
        d.Cube.Sequences[0] = "";
        d.Cube.Sequences[1] = "Idle_A";
        d.Cube.Sequences[2] = "Idle_A";
        return d;
    }

    [Test]
    public void BreedingCubeExcludedFromAnimatedCubeTrackerAndTracksPetLifecycle()
    {
        var penData = MakeBreedingObject(spawnNpcId: 50000001, defaultState: 0, useKfm: 1);
        Assert.That(AnimatedFunctionCubeTracker.IsAnimatedFunctionCube(penData.Cube), Is.False,
            "CBreedingCubeObject::vfunc_10 drives m_entPet, not the pen cube mesh");

        var cubes = new FunctionCubes();
        using var animTracker = new AnimatedFunctionCubeTracker(cubes);
        using var tracker = new BreedingAnimalTracker(cubes);

        var added = new List<string>();
        var changed = new List<(string Id, bool Visible, string Anim)>();
        var turned = new List<(string Id, float Rot)>();
        var removed = new List<string>();
        tracker.AnimalAdded += e => added.Add(e.CubeId);
        tracker.AnimalStateChanged += e => changed.Add((e.CubeId, e.Visible, e.Animation));
        tracker.AnimalTurned += e => turned.Add((e.CubeId, e.Rotation));
        tracker.AnimalRemoved += e => removed.Add(e.CubeId);

        // Non-breeding cube (kind 8 farming) must not spawn an animal
        var farm = new ObjectData();
        farm.Cube.Enabled = true;
        farm.Cube.ControlType = 8;
        farm.Cube.SpawnNpcId = 50000001;
        cubes.Place(1, 5, farm, 50400191, 100L, Vector3.Zero);
        Assert.That(tracker.Count, Is.Zero);

        // Place kind-7 breeding pen in state 0: spawned hidden (vfunc_2 :1503-1504), not in AnimatedFunctionCubeTracker
        var pen = cubes.Place(10, 5, penData, 50400159, 100L, new Vector3(150, 300, 150), rotation: 90f);
        Assert.That(animTracker.Count, Is.Zero, "breeding pen must not register in AnimatedFunctionCubeTracker");
        Assert.That(tracker.Count, Is.EqualTo(1));
        Assert.That(added, Is.EqualTo(new[] { pen.Id }));
        var entry = tracker.FindById(pen.Id);
        Assert.That(entry, Is.Not.Null);
        Assert.That((entry.NpcId, entry.Visible, entry.Rotation), Is.EqualTo((50000001, false, 90f)));

        // State 1 (growing/fed, moving=true resolves to still state 1 because FirstIngSeq == ""): visible + Idle_A
        cubes.Apply(new FunctionCubeState(pen.Id, 1, true));
        Assert.That((entry.Visible, entry.Animation), Is.EqualTo((true, "Idle_A")));
        Assert.That(changed, Is.EqualTo(new[] { (pen.Id, true, "Idle_A") }));

        // State 2 (available, still Idle_A): stays visible, no redundant restart event when unchanged
        changed.Clear();
        cubes.Apply(new FunctionCubeState(pen.Id, 2, true));
        Assert.That((entry.Visible, entry.Animation), Is.EqualTo((true, "Idle_A")));
        Assert.That(changed, Is.Empty, "same visibility and animation must not restart Idle_A (vfunc_3)");

        // State 0: hides m_entPet (vfunc_10 :1608-1612)
        cubes.Apply(new FunctionCubeState(pen.Id, 0, false));
        Assert.That(entry.Visible, Is.False);
        Assert.That(changed, Has.Count.EqualTo(1));
        Assert.That(changed[0].Visible, Is.False);

        // Turn updates rotation (CBreedingCubeObject::vfunc_5 :1529-1538)
        Assert.That(cubes.Turn(pen.CellKey, 270f), Is.True);
        Assert.That(entry.Rotation, Is.EqualTo(270f));
        Assert.That(turned, Is.EqualTo(new[] { (pen.Id, 270f) }));

        // Remove destroys m_entPet (~CBreedingCubeObject :1451-1459)
        Assert.That(cubes.Remove(pen.Id), Is.True);
        Assert.That(tracker.Count, Is.Zero);
        Assert.That(removed, Is.EqualTo(new[] { pen.Id }));
    }

    [Test]
    public void BreedingAnimalTrackerBackfillsExistingPensAndClearsOnDispose()
    {
        var cubes = new FunctionCubes();
        var pen = cubes.Place(20, 5, MakeBreedingObject(spawnNpcId: 50000002, defaultState: 1, useKfm: 0),
            50400160, 100L, new Vector3(300, 0, 150), rotation: 180f);

        var removed = new List<string>();
        using (var tracker = new BreedingAnimalTracker(cubes))
        {
            tracker.AnimalRemoved += e => removed.Add(e.CubeId);
            Assert.That(tracker.Count, Is.EqualTo(1));
            var e = tracker.FindById(pen.Id);
            Assert.That((e.NpcId, e.Visible, e.Animation), Is.EqualTo((50000002, true, "Idle_A")),
                "CBreedingCubeObject::vfunc_10 plays Idle_A on m_entPet even when pen UseKfm == 0");
        }
        Assert.That(removed, Is.EqualTo(new[] { pen.Id }));
    }
}

/// <summary>
/// Whole-list sweep of all 15 installable breeding pens on KMS restore and GMS2 data: verifies every pen resolves a
/// valid NpcTable row with KFM, positive scale, and spawns a visible animal in BreedingAnimalTracker.
/// </summary>
[DataFixture]
public sealed class BreedingAnimalDataSweepTests
{
    static List<int> AllItemIds(PackSet packs, ItemDataTable table)
    {
        var ids = new List<int>();
        var names = packs.List("Xml");
        var files = new List<int>();
        foreach (var name in names)
        {
            string n = name.Replace('\\', '/');
            if (!n.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase) || !n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            string num = n["itemdata/".Length..^".xml".Length];
            if (num.Length > 0 && int.TryParse(num, NumberStyles.None, CultureInfo.InvariantCulture, out int f)) files.Add(f);
        }
        if (files.Count > 0)
        {
            files.Sort();
            foreach (int file in files)
            {
                using var r = XmlRows.Open(packs.Read("Xml", $"itemdata/{file:000}.xml"));
                r.MoveToContent();
                if (r.IsEmptyElement) continue;
                r.Read();
                while (r.NodeType != System.Xml.XmlNodeType.EndElement && !r.EOF)
                {
                    if (r.NodeType != System.Xml.XmlNodeType.Element) { r.Read(); continue; }
                    if (r.LocalName != "item" || r.NamespaceURI.Length != 0) { r.Skip(); continue; }
                    var e = (XElement)XNode.ReadFrom(r);
                    if (int.TryParse((string)e.Attribute("id"), out int id) && table.Get(id) != null) ids.Add(id);
                }
            }
        }
        else
        {
            foreach (int id in PerItemFiles.Index(names).Keys)
                if (table.Get(id) != null) ids.Add(id);
        }
        ids.Sort();
        return ids;
    }

    [Test]
    [GameData]
    public void EveryInstallableBreedingPenResolvesValidAnimalNpcAndSpawnsVisiblePet()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var npcs = NpcTable.For(packs, "en");
        var allIds = AllItemIds(packs, tables.Items);

        int pens = 0;
        var failures = new List<string>();
        foreach (int id in allIds)
        {
            var item = tables.Items.Get(id);
            if (item == null || item.InstallObjCode == 0) continue;
            var obj = tables.ObjectDataOf(item.InstallObjCode);
            if (obj == null || !obj.Cube.Enabled || obj.Cube.ControlType != 7) continue;
            pens++;

            if (AnimatedFunctionCubeTracker.IsAnimatedFunctionCube(obj.Cube))
                failures.Add($"item {id}: kind 7 must be excluded from AnimatedFunctionCubeTracker");

            int npcId = obj.Cube.SpawnNpcId;
            if (npcId <= 0) { failures.Add($"item {id}: missing SpawnNpcId"); continue; }
            var row = npcs.Find(npcId);
            if (row == null) { failures.Add($"item {id}: NpcTable missing npc {npcId}"); continue; }
            if (string.IsNullOrEmpty(row.Kfm)) failures.Add($"item {id}: npc {npcId} has empty Kfm");
            if (row.Scale <= 0f) failures.Add($"item {id}: npc {npcId} has non-positive Scale {row.Scale}");

            var cubes = new FunctionCubes();
            using var tracker = new BreedingAnimalTracker(cubes);
            var placed = cubes.Place(CubeCell.Key(1, 1, 1), item.Subtype, obj, id, 100L, new Vector3(150, 150, 150));
            var entry = tracker.FindById(placed.Id);
            if (entry == null) { failures.Add($"item {id}: BreedingAnimalTracker did not track {placed.Id}"); continue; }
            if (entry.NpcId != npcId) failures.Add($"item {id}: NpcId {entry.NpcId} != {npcId}");

            cubes.Apply(new FunctionCubeState(placed.Id, 2, true));
            if (!entry.Visible) failures.Add($"item {id}: animal not visible in state 2");
            if (string.IsNullOrEmpty(entry.Animation)) failures.Add($"item {id}: empty animation in state 2");
        }

        TestContext.Out.WriteLine($"Breeding pen animal sweep: pens={pens}, failures={failures.Count}");
        Assert.That(pens, Is.EqualTo(15), "all 15 installable breeding pens present");
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }
}
