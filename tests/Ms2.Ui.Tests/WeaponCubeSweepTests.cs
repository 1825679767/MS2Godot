using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every object weapon cube of every map (an MS2CubeProp entity with IsObjectWeapon) on the data: the count, the active distance
/// (ObjectWeaponActiveDistance, 150 when the entity leaves it unset) and the pullable flag (IsVisible), read through
/// <see cref="CubeCellMap.MapTraits"/>, and what <see cref="PullObjectWeapon"/> and <see cref="MouseInteract.FindWeapon"/> make of
/// each: a visible cube in the cell near the pc and in range is picked by the key and by the mouse, a hidden one by neither.
/// </summary>
[DataFixture]
public class WeaponCubeSweepTests
{
    [Test]
    [GameData]
    public void EveryWeaponCubeOfEveryMapIsPickedByItsRangeAndItsFlag()
    {
        var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        int maps = 0, unreadable = 0, mapsWith = 0, weapons = 0, shadowed = 0, grouped = 0, hidden = 0, ranged = 0, picked = 0, outOfReach = 0;
        int offGrid = 0, refusedByRange = 0, noItemCode = 0;
        float minRange = float.MaxValue, maxRange = 0;
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, name, out map)) { unreadable++; continue; }
            maps++;
            var cells = new CubeCellMap();
            var cubes = new List<(int Key, Vector3 At, CubeTraits Traits)>();
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2CubeProp")) continue;
                var p = e.Position;
                var at = new Vector3((float)p.X, (float)p.Y, (float)p.Z);
                var t = CubeCellMap.MapTraits(e.Get);
                var cell = CubeCell.Of(at);
                // the map keeps the first cube of a cell (AddMapCube): a later weapon in a taken cell is not a cube of the map
                if (!cells.AddMapCube(cell, at, t))
                {
                    if (t.Weapon) shadowed++;
                    continue;
                }
                if (t.Weapon) cubes.Add((CubeCell.Key(cell.X, cell.Y, cell.Z), at, t));
            }
            if (cubes.Count == 0) continue;
            mapsWith++;
            Assert.That(cells.WeaponKeys, Is.EqualTo(cubes.Select(c => c.Key).ToList()), $"{name}: the weapon keys in the map's order");
            foreach (var (key, at, t) in cubes)
            {
                weapons++;
                // Cube::GetWorldPosition (ugcmapoptions.cpp:530-534): the cell times 150, what the key's range and the mouse's
                // sphere use (actionkeyobject.cpp:1876, mouseinteract.cpp:690)
                var corner = CubeCell.Position(at);
                if (at != corner) offGrid++;
                if (!cells.PullSends(key)) noItemCode++;
                if (t.Group != 0) grouped++;
                if (!t.Pullable) hidden++;
                if (t.ActiveDistance != CubeCell.WeaponDefaultDistance) ranged++;
                minRange = Math.Min(minRange, t.ActiveDistance);
                maxRange = Math.Max(maxRange, t.ActiveDistance);
                Assert.That(t.ActiveDistance, Is.GreaterThan(0f), $"{name} cube {key:x}: an active distance");
                bool pullable = t.Pullable && t.Group == 0;
                Assert.That(cells.TryPullableWeapon(key, out var pos, out var range), Is.EqualTo(pullable), $"{name} cube {key:x}");
                if (pullable) Assert.That(pos, Is.EqualTo(CubeCell.Position(at)), $"{name} cube {key:x}: the cell's corner");
                Assert.That(cells.IsWeaponCube(key), Is.True, $"{name} cube {key:x}: a hold answer names it");

                // the mouse picks it by its sphere from outside, whatever the range; a hidden or grouped cube by no ray
                int hit = MouseInteract.FindWeapon(cells, new Vec3(corner.X, corner.Y - 5000, corner.Z + 75), new Vec3(0, 1, 0), out _);
                if (pullable) Assert.That(hit, Is.Not.EqualTo(-1), $"{name} cube {key:x}: the mouse pick");
                else Assert.That(hit, Is.Not.EqualTo(key), $"{name} cube {key:x}: refused by the mouse pick");

                // the key from points whose near cell (GetCellInFrontOfActor with 0, CubeCell.InFrontOf, which goes one cell
                // down at a negative x or y) is the cube's: from the one nearest the cube's corner it is picked when in range,
                // never when hidden or while an item is held; from the farthest it is picked only when its range reaches
                var alone = new CubeCellMap();
                alone.AddMapCube(CubeCell.Of(at), at, t);
                if (!Stands(CubeCell.Of(at), corner, out var from, out var high)) { outOfReach++; continue; }
                int found = PullObjectWeapon.Find(false, 1, from, 0f, alone);
                bool inRange = Vector3.Distance(corner, from) <= range;
                if (pullable && inRange) { Assert.That(found, Is.EqualTo(key), $"{name} cube {key:x}: the key picks it"); picked++; }
                else Assert.That(found, Is.EqualTo(-1), $"{name} cube {key:x}: refused");
                Assert.That(PullObjectWeapon.Find(true, 1, from, 0f, alone), Is.EqualTo(-1), $"{name} cube {key:x}: refused while an item is held");
                if (pullable)
                {
                    bool reach = Vector3.Distance(corner, high) <= range;
                    if (!reach) refusedByRange++;
                    Assert.That(PullObjectWeapon.Find(false, 1, high, 0f, alone), Is.EqualTo(reach ? key : -1), $"{name} cube {key:x}: its range from the cell's far point");
                    // lifted: away until the answer's tick, refused by the key and the mouse; back at the tick, picked again
                    var hold = new Ms2.Net.Packets.ResponseCubeHeldItem(Ms2.Net.Packets.ResponseCubeHeldItem.ModeHold, 0, 1, key, 1, 30000);
                    Assert.That(alone.AwayOnHold(hold, 0), Is.True, $"{name} cube {key:x}: a hold sends it away");
                    Assert.That(PullObjectWeapon.Find(false, 1, from, 0f, alone), Is.EqualTo(-1), $"{name} cube {key:x}: away");
                    Assert.That(MouseInteract.FindWeapon(alone, new Vec3(corner.X, corner.Y - 5000, corner.Z + 75), new Vec3(0, 1, 0), out _), Is.EqualTo(-1), $"{name} cube {key:x}: away from the mouse");
                    Assert.That(alone.TickAway(30000), Is.EqualTo(1), $"{name} cube {key:x}: back at its tick");
                    if (inRange) Assert.That(PullObjectWeapon.Find(false, 1, from, 0f, alone), Is.EqualTo(key), $"{name} cube {key:x}: picked again");
                }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {maps} maps ({unreadable} unreadable), {mapsWith} with weapon cubes, {weapons} weapon cubes " +
            $"({hidden} hidden, {grouped} grouped, {ranged} with their own range {minRange}..{maxRange}, {shadowed} lost to an earlier cube of their cell), " +
            $"{picked} picked by the key, {refusedByRange} refused by their range from the cell's far point, {outOfReach} not stood at, " +
            $"{offGrid} off their cell's corner, {noItemCode} without ObjectWeaponItemCode");
        Assert.That(weapons, Is.GreaterThan(0), "the data has weapon cubes");
        // every weapon cube's model carries ObjectWeaponItemCode (flat default "0"), so the client sends the lift for each
        Assert.That(noItemCode, Is.EqualTo(0), "weapon cubes without ObjectWeaponItemCode");
        Assert.That(refusedByRange, Is.GreaterThan(0), "the range refuses some cubes from the cell's far point");
        Assert.That(outOfReach, Is.EqualTo(0), "cubes with no point whose near cell is theirs");
        // the counts the data holds today (a changed number is a data change to look at, not a failure of the pick)
        // kms: the dev client's own data has 286 maps with weapon cubes, the restored data and the Chinese one more; the cubes are the same 8507
        if (LobbyFeatures.LocaleOf(packs) == "NA") Assert.That((mapsWith, weapons), Is.EqualTo((282, 8472)), "maps with weapon cubes, weapon cubes");
        else
        {
            Assert.That(mapsWith, Is.EqualTo(286).Or.EqualTo(287), "maps with weapon cubes");
            Assert.That(weapons, Is.EqualTo(8507), "weapon cubes");
        }
        Assert.That(maxRange, Is.EqualTo(900f), "the largest active distance");
        Assert.That(minRange, Is.EqualTo(75f), "the smallest active distance");
    }

    /// <summary>
    /// Every trigger cube of every map (TriggerObjects.KindOf: MS2TriggerCube). The trigger cube event sets its entity's IsVisible
    /// (TriggerObjectCube::vfunc_2, FUN_140b60e10, triggeractioncli.cpp:818-822), the flag the key's pull
    /// (PullObjectWeaponAction::FUN_140959eb0, actionkeyobject.cpp:1873-1875) and the mouse pick (mouseinteract.cpp:680-683) read.
    /// The field passes it to the map cube of the entity's cell (<see cref="CubeCellMap.SetVisible"/>), so each trigger cube must
    /// be the map cube of its own cell (the first MS2CubeProp there): a hide then refuses exactly that weapon cube, a show takes it back.
    /// </summary>
    [Test]
    [GameData]
    public void EveryTriggerCubeIsItsCellsMapCubeAndItsEventSwitchesThePick()
    {
        var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        int trigger = 0, notOwn = 0, weapons = 0, switched = 0, shownByEvent = 0, grouped = 0;
        var bad = new List<string>();
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, name, out map)) { continue; }
            var cells = new CubeCellMap();
            var owner = new Dictionary<int, FieldEntity>();
            foreach (var e in map.Entities)
                if (e.HasMixin("MS2CubeProp"))
                {
                    var at = new Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
                    if (cells.AddMapCube(CubeCell.Of(at), at, CubeCellMap.MapTraits(e.Get))) owner[CubeCell.Key(at)] = e;
                }
            foreach (var e in map.Entities)
            {
                if (Ms2.Net.Packets.TriggerObjects.KindOf(e.HasMixin) != Ms2.Net.Packets.TriggerObjectKind.Cube) continue;
                trigger++;
                var at = new Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
                int key = CubeCell.Key(at);
                if (!owner.TryGetValue(key, out var o) || !ReferenceEquals(o, e))
                {
                    notOwn++;
                    if (bad.Count < 20) bad.Add($"{name} trigger cube {e.Number("TriggerObjectID")}");
                    continue;
                }
                var t = CubeCellMap.MapTraits(e.Get);
                if (!t.Weapon) continue;
                weapons++;
                if (t.Group != 0) { grouped++; continue; }
                var corner = CubeCell.Position(at);
                var from = new Vec3(corner.X, corner.Y - 5000, corner.Z + 75);
                if (!t.Pullable) shownByEvent++;
                cells.SetVisible(key, false);
                Assert.That(cells.TryPullableWeapon(key, out _, out _), Is.False, $"{name} cube {key:x}: hidden by the event");
                Assert.That(MouseInteract.FindWeapon(cells, from, new Vec3(0, 1, 0), out _), Is.Not.EqualTo(key), $"{name} cube {key:x}: hidden from the mouse");
                Assert.That(cells.IsWeaponCube(key), Is.True, $"{name} cube {key:x}: a hold answer still names it");
                cells.SetVisible(key, true);
                Assert.That(cells.TryPullableWeapon(key, out _, out _), Is.True, $"{name} cube {key:x}: shown by the event");
                Assert.That(MouseInteract.FindWeapon(cells, from, new Vec3(0, 1, 0), out _), Is.Not.EqualTo(-1), $"{name} cube {key:x}: the mouse pick");
                switched++;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {trigger} trigger cubes, {notOwn} not their cell's map cube, {weapons} weapon cubes " +
            $"({grouped} grouped, {switched} switched by the events, {shownByEvent} of them hidden by their own data)");
        Assert.That(bad, Is.Empty, "trigger cubes whose cell holds another map cube");
        Assert.That(switched, Is.GreaterThan(0), "the data has trigger weapon cubes");
    }

    static readonly float[] Offsets = { -149f, -75f, -74f, 0f, 74f, 75f, 149f };
    static readonly float[] Heights = { -149f, -1f, 0f, 1f, 149f };

    /// <summary>Of the points around <paramref name="corner"/> whose near cell (CubeCell.InFrontOf with snap 0) is
    /// <paramref name="cell"/>, the nearest to the corner and the farthest from it; false when none is.</summary>
    static bool Stands((int X, int Y, int Z) cell, Vector3 corner, out Vector3 nearest, out Vector3 farthest)
    {
        nearest = farthest = default;
        float best = float.MaxValue, worst = -1f;
        foreach (var dx in Offsets)
            foreach (var dy in Offsets)
                foreach (var dz in Heights)
                {
                    var p = corner + new Vector3(dx, dy, dz);
                    if (CubeCell.Of(CubeCell.InFrontOf(p, 0f, 0f, 0)) != cell) continue;
                    float d = Vector3.Distance(p, corner);
                    if (d < best) { best = d; nearest = p; }
                    if (d > worst) { worst = d; farthest = p; }
                }
        return worst >= 0f;
    }
}
