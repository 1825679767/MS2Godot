using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The vibrate registry (WorldService m_5e8, worldservice_1.cpp:6819-6866) on the data: every map's MS2Vibrate
/// entities against what registers.</summary>
[DataFixture]
public class FieldVibratesDataTests
{
    static Ms2.Formats.Pack.PackSet Packs()
    {
        var d = DataSets.Dir();
        return new Ms2.Formats.Pack.PackSet(d);
    }

    /// <summary>The Thief intro's vault door (52000128_qd: the safe door at y 1400, in front of the wall cubes at y 1500,
    /// which are not Enabled; the trigger skill 7001 breaks it) registers, and the entries come in key order.</summary>
    [Test]
    [GameData]
    public void TheVaultDoorRegistersInKeyOrder()
    {
        var packs = Packs();
        var map = FieldMap.Load(packs, new FlatLibrary(packs), "52000128_qd");
        var v = new FieldVibrates();
        Assert.That(v.AttachField(map.Entities, 0), Is.GreaterThan(0));
        var wall = v.Sorted.Where(e => e.Entity.ModelName == "ry_in_prop_safedoor_A01_").ToList();
        Assert.That(wall.Count, Is.EqualTo(1));
        Assert.That(wall[0].Size.X > 0 && wall[0].Size.Y > 0 && wall[0].Size.Z > 0, Is.True);
        Assert.That(map.Entities.Where(e => e.ModelName == "ry_wall_metal_A01_" && e.Position.Y == 1500).Any(FieldVibrates.Registers), Is.False);
        for (int i = 1; i < v.Sorted.Count; i++)
            Assert.That(string.CompareOrdinal(v.Sorted[i - 1].Name, v.Sorted[i].Name), Is.LessThan(0));
        Assert.That(v.Find(wall[0].Name), Is.SameAs(wall[0]));
    }

    /// <summary>Every map: the MS2Vibrate entities, the ones that register (Enabled and a size), and that each registered
    /// key is its entity id lowercased and found again.</summary>
    [Test]
    [GameData]
    public void EveryMapsVibrateObjectsRegister()
    {
        var packs = Packs();
        var flats = new FlatLibrary(packs);
        int maps = 0, failed = 0, withAny = 0, mixin = 0, registered = 0, disabled = 0, noSize = 0, most = 0;
        string mostMap = "";
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, name); } catch (Exception) { failed++; continue; }
            maps++;
            var v = new FieldVibrates();
            int n = v.AttachField(map.Entities, 0);
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin(FieldVibrates.Model)) continue;
                mixin++;
                if (FieldVibrates.Registers(e))
                {
                    var found = v.Find(e.Raw.Id.ToLowerInvariant());
                    Assert.That(found?.Entity, Is.SameAs(e), $"{name}: {e.Raw.Id}");
                }
                else if (!e.Bool("Enabled")) disabled++;
                else noSize++;
            }
            registered += n;
            if (n > most) { most = n; mostMap = name; }
            if (n > 0) withAny++;
        }
        TestContext.Out.WriteLine($"{maps} maps ({failed} unreadable), {withAny} with vibrate objects; {mixin} MS2Vibrate entities: {registered} registered, {disabled} not Enabled, {noSize} without a size; most on one map {most} ({mostMap})");
        Assert.That(maps, Is.GreaterThan(0));
        Assert.That(registered, Is.GreaterThan(0));
        Assert.That(registered + disabled + noSize, Is.EqualTo(mixin));
    }

    /// <summary>
    /// The whole list for a cast's material effect, model name and collision (entityvibrator.cpp:186-215, :605-630, :345):
    /// every skill motion with a strTagEffects map (the session's table, as OnVibrate's record reads it), and every map's
    /// registered vibrate objects by materialTag, DisableCollision, GeneratePhysX and the Mesh model. Each object whose
    /// materialTag is a key of a motion's map plays that motion's effect after its own when a cast of it shakes it.
    /// </summary>
    [Test]
    [GameData]
    public void EveryVibrateObjectOfATaggedMaterialPlaysTheMotionsEffect()
    {
        var packs = Packs();
        var skills = GameTables.Shared(packs, "en").Skills;
        int tagged = 0;
        var taggedSkills = new HashSet<uint>();
        // per key, the first motion (skill, level, motion order) whose map has it: the cast that shakes an object of that material
        var byKey = new Dictionary<string, (Vibrate Cast, Ms2.Ui.Skills.SkillLevelData Level)>(StringComparer.Ordinal);
        var keyMotions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var skill in skills.Skills.Values.OrderBy(k => k.Id))
            foreach (var level in skill.Levels.OrderBy(l => l.Level))
                for (int m = 0; m < level.Motions.Count; m++)
                {
                    if (level.Motions[m].TagEffects is not { Count: > 0 } map) continue;
                    tagged++;
                    taggedSkills.Add(skill.Id);
                    foreach (var k in map.Keys)
                    {
                        keyMotions[k] = keyMotions.GetValueOrDefault(k) + 1;
                        byKey.TryAdd(k, (new Vibrate(0, "", 1, (int)skill.Id, (short)level.Level, (byte)m, 0, default, 1, "", "", 0), level));
                    }
                }
        TestContext.Out.WriteLine($"{DataSets.Name}: {tagged} motions in {taggedSkills.Count} skills have tag effects, {byKey.Count} keys");
        Assert.That(tagged, Is.GreaterThan(0));

        var flats = new FlatLibrary(packs);
        int maps = 0, mapsMatched = 0, objects = 0, matched = 0, played = 0, noCollision = 0, generated = 0, withMesh = 0;
        var byTag = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var matchedTags = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, entry["xblock/".Length..^".xblock".Length]); } catch (Exception) { continue; }
            maps++;
            var v = new FieldVibrates { Random01 = () => 0.5f, RandomBit = () => 1 };
            if (v.AttachField(map.Entities, 0) == 0) continue;
            string expect = null;
            v.EffectPlayed = (_, fx) => { if (fx == expect) played++; };
            bool any = false;
            foreach (var o in v.Sorted)
            {
                objects++;
                string tag = o.Entity.Get("materialTag") ?? "";
                byTag[tag] = byTag.GetValueOrDefault(tag) + 1;
                if (o.Entity.Bool("DisableCollision")) noCollision++;
                if (o.Entity.Bool("GeneratePhysX")) generated++;
                if (o.Entity.HasMixin("Mesh")) withMesh++;
                if (!byKey.TryGetValue(tag, out var by)) continue;
                var (_, _, tags) = FieldVibrates.Attack(by.Cast, by.Level);
                Assert.That(tags, Is.Not.Null, "the cast record of a tagged motion carries its map");
                expect = tags[tag];
                matched++;
                matchedTags[tag] = matchedTags.GetValueOrDefault(tag) + 1;
                any = true;
                Assert.That(v.Apply(by.Cast with { Entity = o.Name }, 0, 0, 0, tags), Is.Not.EqualTo(FieldVibrates.Outcome.NotFound));
            }
            if (any) mapsMatched++;
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {maps} maps, {objects} registered vibrate objects ({noCollision} DisableCollision, "
            + $"{generated} GeneratePhysX, {withMesh} with the Mesh model); {matched} on {mapsMatched} maps have a material a motion's map "
            + $"names ({string.Join(", ", matchedTags.Select(kv => $"'{kv.Key}' {kv.Value} objects, {keyMotions[kv.Key]} motions, {byKey[kv.Key].Cast.SkillId}"))}); "
            + $"by materialTag: {string.Join(", ", byTag.Select(kv => $"'{kv.Key}' {kv.Value}"))}");
        Assert.That(matched, Is.GreaterThan(0), "objects of a tagged material");
        Assert.That(played, Is.EqualTo(matched), "each plays the motion's effect");
        Assert.That(withMesh, Is.EqualTo(objects), "every vibrate object has the Mesh model a model name needs");
    }

    /// <summary>Every map: the registered vibrate objects that are an object weapon map cube, the ones the tag pass skips
    /// while the weapon waits for its respawn tick (FindCubeByEntityRef's minTick, worldservice_1.cpp:9194-9199), through
    /// <see cref="CubeCellMap.WeaponRespawning"/>. Each one is skipped while its weapon's tick is ahead and hit again after.</summary>
    [Test]
    [GameData]
    public void EveryVibrateObjectOnAWeaponCubeIsSkippedUntilItsRespawnTick()
    {
        var packs = Packs();
        var flats = new FlatLibrary(packs);
        int maps = 0, entries = 0, cubeEntries = 0, weaponEntries = 0;
        var where = new List<string>();
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, name); } catch (Exception) { continue; }
            maps++;
            var v = new FieldVibrates();
            if (v.AttachField(map.Entities, 0) == 0) continue;
            var cells = new CubeCellMap();
            foreach (var e in map.Entities)
            {
                if (!e.HasMixin("MS2CubeProp")) continue;
                var p = e.Position;
                var at = new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z);
                cells.AddMapCube(CubeCell.Of(at), at, CubeCellMap.MapTraits(e.Get));
            }
            foreach (var o in v.Sorted)
            {
                entries++;
                if (!RainCubeHeights.IsCubeEntity(o, cells)) continue;
                cubeEntries++;
                var (x, y, z) = RainCubeHeights.Cell(o.Position);
                int key = CubeCell.Key(x, y, z);
                if (cells.WeaponRespawnTick(key) is not { } tick) continue;
                weaponEntries++;
                if (where.Count < 8) where.Add($"{name}:{o.Name}");
                Assert.That(tick, Is.EqualTo(0), $"{name} {o.Name}: no hold yet");
                Assert.That(cells.WeaponRespawning(o, 1000), Is.False, $"{name} {o.Name}: hit before a hold");
                Assert.That(cells.AwayOnHold(new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 7, key, 15000001, 6000), 1000), Is.True, $"{name} {o.Name}");
                Assert.That(cells.WeaponRespawning(o, 5999), Is.True, $"{name} {o.Name}: skipped before its tick");
                Assert.That(cells.WeaponRespawning(o, 6000), Is.False, $"{name} {o.Name}: hit at its tick");
            }
        }
        TestContext.Out.WriteLine($"{maps} maps; {entries} registered vibrate objects, {cubeEntries} on a map cube, {weaponEntries} on an object weapon cube" +
            (where.Count > 0 ? $" ({string.Join(", ", where)})" : ""));
        Assert.That(maps, Is.GreaterThan(0));
        Assert.That(entries, Is.GreaterThan(0));
    }

    /// <summary>
    /// The whole list for the return of a broken object (entityvibrator.cpp:231-300): every map's registered vibrate object
    /// that can break (brokenTick above 0), broken by a cast whose server tick is 1000 ms before the 32-bit wrap, so that
    /// its return time is past the wrap. Each stays broken up to start + max(brokenTick, 3000) + resetTimer, is back right
    /// after it, and has its collision again (unless DisableCollision) when the 500 ms drop is done. Every return time is
    /// under 2^31 ms, the range the elapsed compare covers.
    /// </summary>
    [Test]
    [GameData]
    public void EveryBreakableObjectReturnsOnTimeAcrossTheTickWrap()
    {
        var packs = Packs();
        var flats = new FlatLibrary(packs);
        const uint start = uint.MaxValue - 999;
        int maps = 0, objects = 0, longWalls = 0;
        long longest = 0;
        string longestAt = "";
        var bad = new List<string>();
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, name); } catch (Exception) { continue; }
            maps++;
            foreach (var e in map.Entities.Where(FieldVibrates.Registers))
            {
                long brokenTick = (long)e.Number("brokenTick"), resetTimer = (long)e.Number("resetTimer");
                long defence = (long)e.Number("brokenDefence");
                if (brokenTick <= 0 || defence >= int.MaxValue) continue;
                long total = Math.Max(brokenTick, 3000) + resetTimer;
                string at = $"{name} {e.Raw.Id} (brokenTick {brokenTick}, resetTimer {resetTimer})";
                objects++;
                if (total >= 86400000) longWalls++;
                if (total > longest) { longest = total; longestAt = at; }
                if (total >= int.MaxValue) { bad.Add($"{at}: return time {total} ms past 2^31"); continue; }
                int collided = 0, shown = 0;
                var v = new FieldVibrates
                {
                    Random01 = () => 0.5f,
                    RandomBit = () => 1,
                    CollisionSet = (_, on) => { if (on) collided++; },
                    Faded = (_, show, _) => { if (show) shown++; },
                };
                v.AttachField(new[] { e }, 0);
                var cast = new Vibrate(1, e.Raw.Id.ToLowerInvariant(), 1, 70000066, 5, 0, 0, default, unchecked((int)start), "", "", 0);
                if (v.Apply(cast, (int)defence + 1, start) != FieldVibrates.Outcome.Broke) { bad.Add($"{at}: did not break"); continue; }
                collided = shown = 0;   // the break's own collision and effect calls
                v.Update(unchecked(start + 16));
                if (total > 17) v.Update(unchecked(start + (uint)(total - 1)));
                if (v.Running != 1 || collided > 0 || shown > 0) { bad.Add($"{at}: back before its return time"); continue; }
                v.Update(unchecked(start + (uint)(total + 1)));
                if (resetTimer > 0 && shown != 1) { bad.Add($"{at}: not shown at its return time"); }
                v.Update(unchecked(start + (uint)(total + 502)));
                if (v.Running != 0 || (!e.Bool("DisableCollision") && collided == 0)) bad.Add($"{at}: no collision after the drop");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {maps} maps, {objects} breakable vibrate objects ({longWalls} away a day or more), longest return {longest} ms ({longestAt})");
        Assert.That(maps, Is.GreaterThan(0));
        Assert.That(objects, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(20)) + (bad.Count > 20 ? $"\n... {bad.Count} in all" : ""));
    }
}
