using System.Numerics;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The vibrate objects (WorldService m_5e8 and m_468, CEntityVibrator) and the tag pass's vibrate loop.</summary>
public class FieldVibratesTests
{
    static FieldEntity Entity(string id, params (string Key, string Value)[] props)
    {
        var flat = new FlatModel { Name = "ry_in_prop_safedoor_A01_" };
        flat.Mixins.Add("MS2Vibrate");
        flat.Props["Enabled"] = "True";
        flat.Props["ShapeDimensions"] = "150, 150, 150";
        var raw = new XEntity { Id = id, ModelName = flat.Name, Name = id };
        raw.Props["Position"] = "0, -100, 0";
        raw.Props["SoundMaterial"] = "7";
        raw.Props["brokenDefence"] = "50";
        raw.Props["brokenTick"] = "4000";
        raw.Props["resetTimer"] = "10000";
        raw.Props["frequency"] = "2";
        raw.Props["amp"] = "10";
        raw.Props["duration"] = "1";
        raw.Props["dampingstarttime"] = "0.5";
        foreach (var (k, v) in props) raw.Props[k] = v;
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    sealed class Log
    {
        public readonly List<string> Lines = new();
        public float Random = 0.5f;
        /// <summary>Also log the CMIS actor's removal and making (off: the older tests' lines stay as they were).</summary>
        public bool Actors;
        /// <summary>Also log the NifAsset sets.</summary>
        public bool Models;
        public FieldVibrates Field(params FieldEntity[] e)
        {
            var v = new FieldVibrates { Random01 = () => Random, RandomBit = () => 1 };
            if (Models) v.ModelSet = x => Lines.Add($"model {x.Name} {x.Asset}");
            if (Actors)
            {
                v.ActorRemoved = x => Lines.Add($"remove {x.Name}");
                v.ActorMade = x => Lines.Add($"make {x.Name}");
            }
            v.CollisionSet = (x, on) => Lines.Add($"collide {x.Name} {on}");
            v.Faded = (x, show, s) => Lines.Add($"fade {x.Name} {show} {s}");
            v.VisibleSet = (x, show) => Lines.Add($"visible {x.Name} {show}");
            v.EffectPlayed = (x, p) => Lines.Add($"effect {x.Name} '{p}'");
            v.AttachField(e, 0);
            return v;
        }
    }

    static Vibrate Cast(string name, int serial, byte mode = 0, byte flag = 0) =>
        new(mode, name, 1, 70000065, 1, 0, 0, default, serial, "", "", flag);

    [Test]
    public void OnlyEnabledSizedObjectsRegisterKeyedByTheirLowercaseId()
    {
        var v = new Log().Field(Entity("AB12"), Entity("off", ("Enabled", "False")), Entity("flat", ("ShapeDimensions", "0, 0, 0")));
        Assert.That(v.Count, Is.EqualTo(1));
        Assert.That(v.Find("ab12")?.HitSound, Is.EqualTo(7));
        Assert.That(v.Find("AB12"), Is.Null, "the lookup is the name as sent, against the lowercase keys");
    }

    [Test]
    public void AnOffenceAboveTheDefenceBreaksTheObjectUntilItsReturn()
    {
        var log = new Log();
        var v = log.Field(Entity("door"));
        Assert.That(v.Apply(Cast("door", 1000), 99, 1000), Is.EqualTo(FieldVibrates.Outcome.Broke));
        Assert.That(log.Lines, Is.EqualTo(new[] { "collide door False", "effect door ''" }));
        log.Lines.Clear();
        Assert.That(v.Apply(Cast("door", 1100), 99, 1100), Is.EqualTo(FieldVibrates.Outcome.StillBroken));
        v.Update(5000);
        Assert.That(log.Lines, Is.Empty, "not past start + brokenTick");
        v.Update(5001);
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade door False 0.1" }), "hidden after brokenTick when resetTimer is set");
        log.Lines.Clear();
        v.Update(15001);
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade door True 0" }), "back after brokenTick + resetTimer, dropping in");
        log.Lines.Clear();
        v.Update(15501);
        Assert.That(log.Lines, Is.EqualTo(new[] { "collide door True" }), "the drop's 500 ms done: the collision back");
        Assert.That(v.Running, Is.Zero);
    }

    /// <summary>
    /// A wall that stays broken (brokenTick 6000, resetTimer 999999999, as the cubes a trigger skill box breaks to open a
    /// way) stays broken for two minutes after its break, whatever the server tick: below 2^31, and in the last
    /// brokenTick + resetTimer ms before 2^32, where the unsigned sum start + brokenTick + resetTimer wraps (the server
    /// tick is the machine's uptime, so that is 11.6 days of every 49.7). It hides once after brokenTick.
    /// </summary>
    [TestCase(643317000u)]
    [TestCase(2147473647u)]
    [TestCase(3294961297u)]
    [TestCase(3794967296u)]
    [TestCase(4294957296u)]
    public void ALongBrokenWallStaysBrokenWhenTheServerTickIsNearTheWrap(uint serial)
    {
        var log = new Log();
        var v = log.Field(Entity("wall", ("brokenDefence", "80"), ("brokenTick", "6000"), ("resetTimer", "999999999")));
        Assert.That(v.Apply(Cast("wall", unchecked((int)serial)), 81, serial), Is.EqualTo(FieldVibrates.Outcome.Broke));
        log.Lines.Clear();
        for (uint t = 16; t <= 120000; t += 16) v.Update(unchecked(serial + t));
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade wall False 0.1" }), "hidden after brokenTick, never back in two minutes");
        Assert.That(v.Running, Is.EqualTo(1));
    }

    /// <summary>A break whose return falls past the 32-bit wrap of the server tick hides and returns on time.</summary>
    [Test]
    public void ABreakAcrossTheTickWrapReturnsOnTime()
    {
        var log = new Log();
        var v = log.Field(Entity("door"));
        uint start = uint.MaxValue - 5000;   // the wrap 5001 ms after the break; brokenTick 4000, resetTimer 10000
        Assert.That(v.Apply(Cast("door", unchecked((int)start)), 99, start), Is.EqualTo(FieldVibrates.Outcome.Broke));
        log.Lines.Clear();
        v.Update(unchecked(start + 16));
        v.Update(unchecked(start + 4000));
        Assert.That(log.Lines, Is.Empty, "not past start + brokenTick");
        v.Update(unchecked(start + 4001));
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade door False 0.1" }));
        log.Lines.Clear();
        v.Update(unchecked(start + 14000));
        Assert.That(log.Lines, Is.Empty, "past the wrap, not yet start + brokenTick + resetTimer");
        v.Update(unchecked(start + 14001));
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade door True 0" }));
        log.Lines.Clear();
        v.Update(unchecked(start + 14501));
        Assert.That(log.Lines, Is.EqualTo(new[] { "collide door True" }), "the drop's 500 ms done across the wrap");
        Assert.That(v.Running, Is.Zero);
    }

    /// <summary>A shake that starts just before the 32-bit wrap of the server tick runs its whole duration.</summary>
    [Test]
    public void AShakeAcrossTheTickWrapRunsItsDuration()
    {
        var log = new Log { Random = 0.25f };
        var v = log.Field(Entity("door"));
        var e = v.Find("door");
        uint start = uint.MaxValue - 300;   // duration 1 s: the end is past the wrap
        Assert.That(v.Apply(Cast("door", unchecked((int)start)), 50, start), Is.EqualTo(FieldVibrates.Outcome.Shook));
        v.Update(unchecked(start + 100));
        Assert.That(e.Offset, Is.Not.EqualTo(Vector3.Zero), "shaking before the wrap");
        v.Update(unchecked(start + 600));
        Assert.That(v.Running, Is.EqualTo(1), "still shaking after the wrap");
        v.Update(unchecked(start + 1000));
        Assert.That(e.Offset, Is.EqualTo(Vector3.Zero));
        Assert.That(v.Running, Is.Zero);
    }

    [Test]
    public void AnOffenceAtTheDefenceShakesAndComesBackToRest()
    {
        // the phase a quarter turn: the first offset is positive, a sign change from the start's, so a direction is drawn
        var log = new Log { Random = 0.25f };
        var v = log.Field(Entity("door"));
        var e = v.Find("door");
        Assert.That(v.Apply(Cast("door", 1000), 50, 2000), Is.EqualTo(FieldVibrates.Outcome.Shook));
        Assert.That(log.Lines, Is.EqualTo(new[] { "effect door ''" }), "no break: the collision stays");
        v.Update(2100);
        Assert.That(e.Offset, Is.Not.EqualTo(Vector3.Zero));
        Assert.That(e.Offset.Z, Is.Zero, "the shake is flat");
        v.Update(3000);
        Assert.That(e.Offset, Is.EqualTo(Vector3.Zero));
        Assert.That(v.Running, Is.Zero);
    }

    [Test]
    public void NoSkillRowDoesNothing()
    {
        var log = new Log();
        var v = log.Field(Entity("door"));
        Assert.That(v.Apply(Cast("door", 1000), null, 1000), Is.EqualTo(FieldVibrates.Outcome.NoSkill));
        Assert.That(v.Apply(Cast("nothing", 1000), 99, 1000), Is.EqualTo(FieldVibrates.Outcome.NotFound));
        Assert.That(log.Lines, Is.Empty);
    }

    [Test]
    public void HideDropsTheObjectUntilShowLetsItReturn()
    {
        var log = new Log();
        var v = log.Field(Entity("door"));
        Assert.That(v.Hide("door", 1000), Is.EqualTo(FieldVibrates.Outcome.Hidden));
        Assert.That(log.Lines, Is.EqualTo(new[] { "collide door False", "fade door False 0.1" }));
        log.Lines.Clear();
        v.Update(60000);
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade door False 0.1" }), "past brokenTick the hide runs again; held: no return");
        log.Lines.Clear();
        Assert.That(v.Show("door"), Is.EqualTo(FieldVibrates.Outcome.Shown));
        v.Update(60001);
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade door True 0" }));
        Assert.That(v.Show("other"), Is.EqualTo(FieldVibrates.Outcome.NotFound));
    }

    [Test]
    public void PacketsBeforeTheFieldsEntitiesWaitForThem()
    {
        var log = new Log();
        var v = log.Field();
        v.Clear();
        Assert.That(v.Apply(Cast("door", 1000), 99, 1000), Is.EqualTo(FieldVibrates.Outcome.Held));
        Assert.That(v.AttachField(new[] { Entity("door") }, 1000), Is.EqualTo(1));
        Assert.That(log.Lines, Is.EqualTo(new[] { "collide door False", "effect door ''" }));
        Assert.That(v.Holding, Is.False);
    }

    [Test]
    public void ModeTwoSetsTheVisibility()
    {
        var log = new Log();
        var v = log.Field(Entity("door"));
        Assert.That(v.Apply(Cast("door", 0, mode: 2, flag: 2), 0, 0), Is.EqualTo(FieldVibrates.Outcome.Visibility));
        Assert.That(v.Apply(Cast("door", 0, mode: 2, flag: 1), 0, 0), Is.EqualTo(FieldVibrates.Outcome.Visibility));
        Assert.That(log.Lines, Is.EqualTo(new[] { "visible door False", "visible door True" }));
    }

    static readonly Dictionary<string, string> WoodFire = new() { ["wood"] = "fire.xml" };

    /// <summary>The cast ctor (entityvibrator.cpp:186-215): the object's XmlFilePath effect, then the motion's effect for the
    /// object's materialTag when the motion's tag map holds it; another material, or a motion without a map, plays only the
    /// first. The shake plays them as a break does.</summary>
    [Test]
    public void TheMotionsEffectForTheObjectsMaterialPlaysAfterItsOwnEffect()
    {
        var log = new Log();
        var v = log.Field(Entity("door", ("XmlFilePath", "own.xml"), ("materialTag", "wood")), Entity("bush", ("materialTag", "grass")),
                          Entity("bare"));
        Assert.That(v.Apply(Cast("door", 1000), 99, 1000, 0, WoodFire), Is.EqualTo(FieldVibrates.Outcome.Broke));
        Assert.That(v.Apply(Cast("bush", 1000), 0, 1000, 0, WoodFire), Is.EqualTo(FieldVibrates.Outcome.Shook));
        Assert.That(v.Apply(Cast("bare", 1000), 0, 1000, 0, WoodFire), Is.EqualTo(FieldVibrates.Outcome.Shook));
        Assert.That(log.Lines, Is.EqualTo(new[] { "collide door False", "effect door 'own.xml'", "effect door 'fire.xml'",
                                                  "effect bush ''", "effect bare ''" }));
        log.Lines.Clear();
        var w = log.Field(Entity("door", ("materialTag", "wood")));
        Assert.That(w.Apply(Cast("door", 1000), 0, 1000), Is.EqualTo(FieldVibrates.Outcome.Shook));
        Assert.That(log.Lines, Is.EqualTo(new[] { "effect door ''" }), "no tag map: no material effect");
        log.Lines.Clear();
        var x = log.Field(Entity("door", ("materialTag", "Wood")));
        x.Apply(Cast("door", 1000), 0, 1000, 0, WoodFire);
        Assert.That(log.Lines, Is.EqualTo(new[] { "effect door ''" }), "the map's keys compare case-sensitively (CRBMap)");
    }

    [Test]
    public void APacketHeldBeforeTheFieldKeepsItsTagEffects()
    {
        var log = new Log();
        var v = log.Field();
        v.Clear();
        Assert.That(v.Apply(Cast("door", 1000), 0, 1000, 0, WoodFire), Is.EqualTo(FieldVibrates.Outcome.Held));
        v.AttachField(new[] { Entity("door", ("materialTag", "wood")) }, 1000);
        Assert.That(log.Lines, Is.EqualTo(new[] { "effect door ''", "effect door 'fire.xml'" }));
    }

    static SkillLevelData Level(string tags) =>
        new SkillDataTable(() => new[] { System.Xml.Linq.XDocument.Parse("<ms2><skill id=\"100\"><basic/><level value=\"1\">"
            + "<motion sequenceName=\"A\" " + tags + "><attack point=\"Hit_01\" brokenOffence=\"80\" brokenForce=\"2\"/></motion>"
            + "</level></skill></ms2>") }, (e, n, _) => e.Elements(n).ToList()).GetSkillData(100).GetLevelData(1);

    /// <summary>OnVibrate's record: the motion's strTagEffects with its attack's brokenOffence and brokenForce; past the
    /// level's motions GetMotionData is null (no map); past the motion's attacks the map stays.</summary>
    [Test]
    public void TheCastRecordGivesTheMotionsTagEffects()
    {
        var level = Level("strTagEffects=\"wood=fire.xml,stone=dust.xml\"");
        var (offence, force, tags) = FieldVibrates.Attack(new Vibrate(0, "d", 1, 100, 1, 0, 0, default, 1, "", "", 0), level);
        Assert.That((offence, force), Is.EqualTo(((int?)80, 2f)));
        Assert.That(tags, Is.EquivalentTo(new Dictionary<string, string> { ["wood"] = "fire.xml", ["stone"] = "dust.xml" }));
        Assert.That(FieldVibrates.Attack(new Vibrate(0, "d", 1, 100, 1, 0, 3, default, 1, "", "", 0), level).TagEffects?.Count, Is.EqualTo(2));
        Assert.That(FieldVibrates.Attack(new Vibrate(0, "d", 1, 100, 1, 1, 0, default, 1, "", "", 0), level).TagEffects, Is.Null);
        Assert.That(FieldVibrates.Attack(new Vibrate(0, "d", 1, 100, 1, 0, 0, default, 1, "", "", 0), Level("")).TagEffects, Is.Null);
    }

    /// <summary>FUN_1411cddc0 (entityvibrator.cpp:605-630) and FUN_141bc9560 (worldservice_1.cpp:5100-5130): a model name sets
    /// a Mesh entity's NifAsset to its scene graph URN, before the visibility; an empty name or an entity without the Mesh
    /// model keeps its own.</summary>
    [Test]
    public void AModelNameSetsTheMeshEntitysSceneGraph()
    {
        var log = new Log { Models = true };
        var door = Entity("door");
        door.Flat.Mixins.Add("Mesh");
        var v = log.Field(door, Entity("plain"));
        v.Apply(Cast("door", 1000) with { Bone = "door_open" }, 0, 1000);
        Assert.That(log.Lines, Is.EqualTo(new[] { "effect door ''", "model door urn:gamebryo-scenegraph:door_open" }));
        Assert.That(v.Find("door").Asset, Is.EqualTo("urn:gamebryo-scenegraph:door_open"));
        log.Lines.Clear();
        v.Apply(Cast("door", 0, mode: 2, flag: 2) with { Model = "door_shut" }, 0, 0);
        v.Apply(Cast("door", 0, mode: 2, flag: 1), 0, 0);
        v.Apply(Cast("plain", 0, mode: 2, flag: 0) with { Model = "door_shut" }, 0, 0);
        Assert.That(log.Lines, Is.EqualTo(new[] { "model door urn:gamebryo-scenegraph:door_shut", "visible door False", "visible door True" }));
        Assert.That(v.Find("plain").Asset, Is.Null);
    }

    static SkillHitShape Box(Vector3 at) =>
        SkillHitShape.Pose(new SkillRangeShape { Shape = 1, Width = 400, Distance = 400, Height = 400 }, 0, at, Vector3.Zero);

    [Test]
    public void AnAreaSendsVibrateOncePerRecordAndSkipsABrokenObject()
    {
        var v = new Log().Field(Entity("door"), Entity("far", ("Position", "5000, 5000, 0")));
        var pass = new TombTagPass();
        var hits = new List<VibrateHit>();
        var tag = new TagRecord { BrokenOffence = 99, Id = new TagIdentity(9001, 10200001, 3, 2, 1, 4) };
        Assert.That(pass.RunVibrates(v, Vector3.One, hits), Is.Zero, "no area: no pass");
        pass.Register(tag, Box(Vector3.Zero));
        Assert.That(pass.RunVibrates(v, new Vector3(1, 2, 3), hits), Is.EqualTo(1));
        Assert.That(hits[0], Is.EqualTo(new VibrateHit(new VibrateRequest("door", 9001, 10200001, 3, 2, 1, 4, new Vector3(1, 2, 3)), 7, new Vector3(0, -100, 0), 0)));
        Assert.That(pass.RunVibrates(v, Vector3.One, hits), Is.Zero, "the record already entered it");
        pass.Register(new TagRecord { BrokenOffence = 99, Id = new TagIdentity(9002, 10200001, 3, 2, 1) }, Box(Vector3.Zero));
        v.Apply(Cast("door", 0), 99, 0);
        Assert.That(pass.RunVibrates(v, Vector3.One, hits), Is.Zero, "a broken object is skipped");
    }

    [Test]
    public void AHitSoundTakesTheAreasLevelElseTheWeaponsAtTheShakenPosition()
    {
        // worldservice_1.cpp:9236-9245: PlayHitSound(the area's level, else the worn weapon's tagLevel; the SoundMaterial;
        // relation 1; the entity's Position property, the vibrator's offset included; VolumeMyPcToObject)
        var log = new Log { Random = 0.25f };
        var v = log.Field(Entity("door"));
        var e = v.Find("door");
        Assert.That(v.Apply(Cast("door", 1000), 50, 2000), Is.EqualTo(FieldVibrates.Outcome.Shook));
        v.Update(2100);
        Assert.That(e.Offset, Is.Not.EqualTo(Vector3.Zero));
        var pass = new TombTagPass();
        var hits = new List<VibrateHit>();
        pass.Register(new TagRecord { BrokenOffence = 99, AttackMaterial = 4, Id = new TagIdentity(9001, 10200001, 3, 2, 1) }, Box(Vector3.Zero));
        Assert.That(pass.RunVibrates(v, Vector3.One, hits), Is.EqualTo(1));
        Assert.That(hits[0].Position, Is.EqualTo(new Vector3(0, -100, 0) + e.Offset), "the current position, not the rest one");
        Assert.That((hits[0].HitSound, hits[0].Level, hits[0].AttackMaterial(2)), Is.EqualTo((7, 4, 4)), "the area's level");
        Assert.That(new VibrateHit(hits[0].Request, 7, Vector3.Zero, 0).AttackMaterial(2), Is.EqualTo(2), "no level: the weapon's");
        Assert.That(VibrateHit.Volume(null), Is.EqualTo(0.1f));
    }

    [Test]
    public void AWeaponCubeIsSkippedUntilItsWeaponsRespawnTick()
    {
        // worldservice_1.cpp:9194-9199: FindCubeByEntityRef of the object's entity; a cube whose ObjectWeaponInfo +0x1c (set by
        // ResponseCube 0x11, scenestategame.cpp:10159) is past the server tick (unsigned) is skipped, away or not
        static FieldEntity Cube(string id, int x, bool weapon)
        {
            var e = Entity(id, ("Position", $"{x}, 150, 0"));
            e.Flat.Mixins.Add("MS2CubeProp");
            if (weapon) e.Raw.Props["IsObjectWeapon"] = "True";
            return e;
        }
        var weapon = Cube("w", 150, true);
        var plain = Cube("p", 450, false);
        var v = new Log().Field(weapon, plain);
        var cells = new CubeCellMap();
        foreach (var e in new[] { weapon, plain })
        {
            var at = new Vector3((float)e.Position.X, (float)e.Position.Y, (float)e.Position.Z);
            Assert.That(cells.AddMapCube(RainCubeHeights.Cell(e.Position), at, CubeCellMap.MapTraits(e.Get)), Is.True);
        }
        int key = CubeCell.Key(1, 1, 0);
        var hits = new List<VibrateHit>();
        int Run(int serverTick, CubeCellMap cubes = null)
        {
            var pass = new TombTagPass();
            pass.Register(new TagRecord { BrokenOffence = 99, Id = new TagIdentity(9001, 10200001, 3, 2, 1) }, Box(new Vector3(300, 150, 0)));
            pass.RunVibrates(v, Vector3.One, hits, cubes ?? cells, serverTick);
            return hits.Count(h => h.Request.Name == "w");
        }

        Assert.That((cells.WeaponRespawnTick(key), cells.WeaponRespawnTick(CubeCell.Key(3, 1, 0))), Is.EqualTo(((int?)0, (int?)null)));
        Assert.That(Run(1000), Is.EqualTo(1), "no lift yet: the ctor's 0");
        Assert.That(cells.AwayOnHold(new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 7, key, 15000001, 6000), 1000), Is.True);
        Assert.That(cells.WeaponRespawnTick(key), Is.EqualTo(6000));
        Assert.That(Run(5999), Is.Zero, "the weapon respawns at 6000");
        Assert.That(hits.Count(h => h.Request.Name == "p"), Is.EqualTo(1), "a cube without a weapon is never skipped");
        Assert.That(Run(6000), Is.EqualTo(1), "minTick > tick: not at the tick itself");
        Assert.That(Run(5999, new CubeCellMap()), Is.EqualTo(1), "an entity with no cube is not skipped");

        // the back from away keeps the value: a later server tick under it skips again (a tick read as unsigned)
        cells.TickAway(6000);
        Assert.That((cells.IsAway(key), cells.WeaponRespawnTick(key)), Is.EqualTo((false, (int?)6000)));
        Assert.That(cells.AwayOnHold(new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, 7, key, 15000001, -5), 7000), Is.True);
        Assert.That(Run(7000), Is.Zero, "a negative tick is a large u32");
    }

    [Test]
    public void TheRequestWritesTheVibrateInfo()
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        new VibrateRequest("ab", 9001, 10200001, 3, 2, 1, 4, new Vector3(1, 2, 3)).Write(w);
        var r = new Maple2.PacketLib.Tools.ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        Assert.That((r.ReadString(), r.ReadLong(), r.ReadInt(), r.ReadShort(), r.ReadByte(), r.ReadByte(), r.ReadInt()),
            Is.EqualTo(("ab", 9001L, 10200001, (short)3, (byte)2, (byte)1, 4)));
        Assert.That((r.ReadFloat(), r.ReadFloat(), r.ReadFloat(), r.Available), Is.EqualTo((1f, 2f, 3f, 0)));
    }

    /// <summary>A field log that also keeps the debris bodies the breaks make and answers their pose.</summary>
    sealed class Flights
    {
        public readonly Log Log = new();
        public readonly List<FieldVibrates.Debris> Made = new();
        public readonly List<string> Released = new();
        public FieldVibrates.DebrisPose? Pose;
        public float? Gravity = FieldVibrates.DefaultSceneGravity;
        public int Moves;
        public FieldVibrates Field(params FieldEntity[] e)
        {
            var v = Log.Field(e);
            v.DebrisMade = (x, d) => { Made.Add(d); return true; };
            v.DebrisRead = x => Pose;
            v.DebrisReleased = x => Released.Add(x.Name);
            v.SceneGravity = () => Gravity;
            v.Moved = x => Moves++;
            return v;
        }
    }

    static Vibrate CastAt(string name, int serial, short x, short y, short z) =>
        new(0, name, 1, 70000065, 1, 0, 0, new Vector3S(x, y, z), serial, "", "", 0);

    /// <summary>MakePhysxActor's launch: (side * sin r + back * cos r) * length / (2 sqrt(0.2 / -g)), in units.</summary>
    static Vector3 Launch(Vector3 from, Vector3 rest, float r, float length, float gravity)
    {
        var d = Vector3.Normalize(rest - from);
        var side = Vector3.Normalize(Vector3.Cross(d, Vector3.UnitZ));
        var back = -Vector3.Normalize(Vector3.Cross(side, Vector3.UnitZ));
        float t = MathF.Sqrt(0.2f / (-gravity / 100f));
        var v = (side * MathF.Sin(r) + back * MathF.Cos(r)) * (length / (2 * t)) * 100f;
        return v with { Z = 0 };
    }

    [Test]
    public void ABreakFliesTheObjectAwayFromTheHit()
    {
        var f = new Flights();
        var v = f.Field(Entity("door", ("Rotation", "0, 0, 90")));
        Assert.That(v.Apply(CastAt("door", 1000, 30, 0, 0), 99, 1000), Is.EqualTo(FieldVibrates.Outcome.Broke));
        Assert.That(f.Made, Has.Count.EqualTo(1));
        var d = f.Made[0];
        float r = 0.5f * 1.5707964f * 0.7f;
        var want = Launch(new Vector3(30, 0, 0), new Vector3(0, -100, 0), r, 1.5f, -4000f);
        Assert.That(Vector3.Distance(d.Velocity, want), Is.LessThan(0.01f), $"{d.Velocity} vs {want}");
        Assert.That(d.Velocity.Length(), Is.EqualTo(1.5f / (2 * MathF.Sqrt(0.2f / 40f)) * 100f).Within(0.01f), "1.5 m over twice the fall time");
        Assert.That(Vector3.Dot(d.Velocity, new Vector3(-30, -100, 0)), Is.GreaterThan(0f), "away from the hit");
        Assert.That(d.HalfExtents, Is.EqualTo(new Vector3(74.5f, 74.5f, 74.5f)), "(ShapeDimensions - 1) / 2");
        Assert.That(d.Centre, Is.EqualTo(new Vector3(0, -100, 79.5f)), "raised by the half height and 5 cm");
        Assert.That(d.TurnZ, Is.EqualTo(MathF.PI / 2).Within(1e-5f), "the rest Rotation's z");
        Assert.That(d.Gravity, Is.EqualTo(-4000f));
        Assert.That(f.Log.Lines, Is.EqualTo(new[] { "collide door False", "effect door ''" }));
    }

    [Test]
    public void TheAttacksBrokenForceAndTheObjectsScaleSetTheFlightLength()
    {
        // brokenForce 3 times brokenForceScale 2, in a scene of -1000 units/s^2
        var f = new Flights { Gravity = -1000f };
        var v = f.Field(Entity("door", ("brokenForceScale", "2")), Entity("box", ("brokenForceScale", "0")));
        v.Apply(CastAt("door", 1000, 0, 0, 0), 99, 1000, 3f);
        Assert.That(f.Made[0].Velocity.Length(), Is.EqualTo(6f / (2 * MathF.Sqrt(0.2f / 10f)) * 100f).Within(0.01f));
        // brokenForce 0 takes 1.5; a scale of 0 is not applied
        v.Apply(CastAt("box", 1000, 0, 0, 0), 99, 1000, 0f);
        Assert.That(f.Made[1].Velocity.Length(), Is.EqualTo(1.5f / (2 * MathF.Sqrt(0.2f / 10f)) * 100f).Within(0.01f));
    }

    [Test]
    public void NoPhysXSceneNoFlightAndTheCollisionStays()
    {
        var f = new Flights { Gravity = null };
        var v = f.Field(Entity("door"));
        Assert.That(v.Apply(CastAt("door", 1000, 0, 0, 0), 99, 1000), Is.EqualTo(FieldVibrates.Outcome.Broke));
        Assert.That(f.Made, Is.Empty);
        Assert.That(f.Log.Lines, Is.EqualTo(new[] { "effect door ''" }), "MakePhysxActor does nothing without a scene");
    }

    [Test]
    public void AHitOnTheRestPositionFliesNowhere()
    {
        // the direction from the point to the rest position is zero: UnitCross and Unitize give zero, the speed is zero
        var f = new Flights();
        var v = f.Field(Entity("door"));
        v.Apply(CastAt("door", 1000, 0, -100, 0), 99, 1000);
        Assert.That(f.Made[0].Velocity, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void TheBodyMovesTheObjectUntilItSleepsAndTheTurnStaysUntilTheReturn()
    {
        var f = new Flights();
        var v = f.Field(Entity("door"));
        var e = v.Find("door");
        v.Apply(CastAt("door", 1000, 0, 0, 0), 99, 1000);
        // the body has rolled a quarter turn about x and moved: the entity's base is half the full height down its up axis
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        f.Pose = new FieldVibrates.DebrisPose(new Vector3(10, -300, 80), turn, new Vector3(0, -500, 0), Vector3.Zero);
        v.Update(1100);
        var up = Vector3.Transform(Vector3.UnitZ, turn);
        Assert.That(Vector3.Distance(e.Offset, new Vector3(10, -300, 80) - up * 75f - new Vector3(0, -100, 0)), Is.LessThan(1e-3f));
        Assert.That(e.Turn, Is.EqualTo(turn));
        Assert.That(f.Moves, Is.EqualTo(1));
        // still for 0.4 s (its kinetic energy over its mass under 0.005 m²/s²): released, the entity left where it was
        f.Pose = f.Pose.Value with { Velocity = new Vector3(0, 9, 0), Spin = new Vector3(0, 0, 0.05f) };
        v.Update(1200);
        v.Update(1500);
        Assert.That(f.Released, Is.Empty, "300 ms still");
        v.Update(1600);
        Assert.That(f.Released, Is.EqualTo(new[] { "door" }));
        Assert.That(e.Turn, Is.EqualTo(turn));
        // the return turns it back to rest and drops it in
        v.Update(15001);
        Assert.That(e.Turn, Is.Null);
        v.Update(15501);
        Assert.That((e.Offset, e.Turn), Is.EqualTo((Vector3.Zero, (Quaternion?)null)));
        Assert.That(f.Released, Has.Count.EqualTo(1));
    }

    // the body's sleep is PhysX's default energy test, not the velocity thresholds: 14 cm/s is under
    // NX_DEFAULT_SLEEP_LIN_VEL (0.15 m/s) but over the energy's 0.1 m/s, and a spin counts by the box's inertia about its own axes
    [Test]
    public void TheBodySleepsByItsEnergyWithItsSpinInItsOwnAxes()
    {
        var f = new Flights();
        var v = f.Field(Entity("door"));
        v.Apply(CastAt("door", 1000, 0, 0, 0), 99, 1000);
        f.Pose = new FieldVibrates.DebrisPose(new Vector3(0, -200, 80), Quaternion.Identity, new Vector3(0, 14, 0), Vector3.Zero);
        v.Update(1100);
        v.Update(1600);
        Assert.That(f.Released, Is.Empty, "14 cm/s is awake");
        f.Pose = f.Pose.Value with { Velocity = new Vector3(0, 9.9f, 0) };
        v.Update(1700);
        v.Update(2100);
        Assert.That(f.Released, Is.EqualTo(new[] { "door" }), "under 0.1 m/s for 0.4 s");

        // a rod 4 m long: 0.1 rad/s about its length is asleep, about its middle awake
        f = new Flights();
        v = f.Field(Entity("rod", ("ShapeDimensions", "401, 21, 21")));
        v.Apply(CastAt("rod", 1000, 0, 0, 0), 99, 1000);
        var upright = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);   // its length (x) along the field's z
        f.Pose = new FieldVibrates.DebrisPose(new Vector3(0, -200, 200), Quaternion.Identity, Vector3.Zero, new Vector3(0, 0, 0.1f));
        v.Update(1100);
        v.Update(1600);
        Assert.That(f.Released, Is.Empty, "flat, turning about the field's z: about its middle");
        f.Pose = f.Pose.Value with { Turn = upright };
        v.Update(1700);
        v.Update(2100);
        Assert.That(f.Released, Is.EqualTo(new[] { "rod" }), "upright, turning about the field's z: about its length");
    }

    [Test]
    public void TheBodyGoesThreeSecondsAfterTheCast()
    {
        var f = new Flights();
        var v = f.Field(Entity("door"));
        v.Apply(CastAt("door", 500, 0, 0, 0), 99, 1000);
        f.Pose = new FieldVibrates.DebrisPose(new Vector3(0, -200, 80), Quaternion.Identity, new Vector3(0, -800, 0), Vector3.Zero);
        v.Update(4000);
        Assert.That(f.Released, Is.Empty, "the 3 s run from the ctor's tick, not the serial");
        v.Update(4001);
        Assert.That(f.Released, Is.EqualTo(new[] { "door" }));
    }

    [Test]
    public void AHideOrAFieldLeaveTakesTheBodyAway()
    {
        var f = new Flights();
        var v = f.Field(Entity("door"), Entity("box"));
        v.Apply(CastAt("door", 1000, 0, 0, 0), 99, 1000);
        v.Apply(CastAt("box", 1000, 0, 0, 0), 99, 1000);
        v.Hide("door", 1100);
        Assert.That(f.Released, Is.EqualTo(new[] { "door" }), "the replaced vibrator's body goes with it");
        Assert.That(v.Find("door").Turn, Is.Null);
        v.Clear();
        Assert.That(f.Released, Is.EqualTo(new[] { "door", "box" }));
    }

    // the scene's default filter collides both ways: the debris meets the npc push boxes as they meet it, and keeps the
    // down ray's groups
    [Test]
    public void DebrisMeetsThePushBoxes()
    {
        Assert.That(FieldVibrates.DebrisMask >> NpcDeathPush.BoxGroup & 1, Is.EqualTo(1u));
        Assert.That(NpcDeathPush.BoxMeets(10), Is.True);
        Assert.That(FieldVibrates.DebrisMask & 0x389u, Is.EqualTo(0x389u));
    }

    // no group pair flag and no filter equation: the scene's default filter lets every pair of groups 0-10 collide, so a
    // debris box meets the other debris (10), the pc capsule (2), the npc capsules (4 alive, 5 dead), a broken object's own
    // actors (5) and the field (0, 3, 7, 8, 9), as the npc push box does
    [Test]
    public void DebrisMeetsEveryGroup()
    {
        for (int g = 0; g <= 10; g++)
            Assert.That(FieldVibrates.DebrisMask >> g & 1, Is.EqualTo(1u), $"group {g}");
        Assert.That(FieldVibrates.DebrisMask, Is.EqualTo(NpcDeathPush.BoxMask));
    }

    // MakePhysxActor :343-350: group 5 (unless DisableCollision), then RemovePhysXActor whatever DisableCollision says; the
    // return's end (:281-287) makes the actor again (FUN_1410c5570) before its group 0
    [Test]
    public void ABreakTakesTheObjectsActorOutAndTheReturnMakesItAgain()
    {
        var log = new Log { Actors = true };
        var v = log.Field(Entity("door"), Entity("gate", ("DisableCollision", "True")));
        v.Apply(Cast("door", 1000), 99, 1000);
        v.Apply(Cast("gate", 1000), 99, 1000);
        Assert.That(log.Lines, Is.EqualTo(new[] { "collide door False", "remove door", "effect door ''", "remove gate", "effect gate ''" }));
        v.Update(5001);
        log.Lines.Clear();
        v.Update(15001);
        v.Update(15501);
        Assert.That(log.Lines, Is.EqualTo(new[] { "fade door True 0", "fade gate True 0", "make door", "collide door True", "make gate" }));
    }

    // no PhysX scene: MakePhysxActor returns at :341, before the group and the removal
    [Test]
    public void NoPhysXSceneKeepsTheActor()
    {
        var log = new Log { Actors = true };
        var v = log.Field(Entity("door"));
        v.SceneGravity = () => null;
        v.Apply(Cast("door", 1000), 99, 1000);
        Assert.That(log.Lines, Is.EqualTo(new[] { "effect door ''" }));
    }

    // FUN_141bc92e0 (worldservice_1.cpp:5067-5075): a hide of a broken object puts it back at rest first (RestoreRestPose,
    // :476-486: FUN_1410c5570, then group 0), then the new vibrator's StartFall takes group 5
    [Test]
    public void AHideOfABrokenObjectMakesItsActorBeforeTheFall()
    {
        var log = new Log { Actors = true };
        var v = log.Field(Entity("door"));
        v.Apply(Cast("door", 1000), 99, 1000);
        log.Lines.Clear();
        v.Hide("door", 1100);
        Assert.That(log.Lines, Is.EqualTo(new[] { "make door", "collide door True", "collide door False", "fade door False 0.1" }));
    }

    // entityvibrator.cpp:168-171, :262-264: a break sets the entity's Transparency off when it had it (m_ab, read at the
    // vibrator's make, :544), and the return's fade-in sets it on again; the camera fade reads it (TransparencyOf)
    [Test]
    public void ABreakTurnsTheTransparencyOffUntilTheReturn()
    {
        var log = new Log();
        var see = Entity("door", ("Transparency", "True"));
        var plain = Entity("box");
        var v = log.Field(see, plain);
        Assert.That((v.TransparencyOf(see), v.TransparencyOf(plain), v.TransparencyOf(Entity("other")), v.TransparencyOf(null)),
            Is.EqualTo(((bool?)true, (bool?)false, (bool?)null, (bool?)null)));
        v.Apply(Cast("door", 1000), 50, 1000);
        Assert.That(v.TransparencyOf(see), Is.True, "a shake leaves it");
        v.Update(3000);
        v.Apply(Cast("door", 3000), 99, 3000);
        v.Apply(Cast("box", 3000), 99, 3000);
        Assert.That((v.TransparencyOf(see), v.TransparencyOf(plain)), Is.EqualTo(((bool?)false, (bool?)false)), "broken: off; an object without it writes nothing");
        v.Update(7001);
        Assert.That(v.TransparencyOf(see), Is.False, "hidden, not returned");
        v.Update(17001);
        Assert.That((v.TransparencyOf(see), v.TransparencyOf(plain)), Is.EqualTo(((bool?)true, (bool?)false)), "the return's fade-in");
        v.Clear();
        Assert.That(v.TransparencyOf(see), Is.Null, "the field went");
    }

    // StartFall (:584-586) sets it on when the new vibrator read it on; a vibrator made while it is off (a hide of a broken
    // object: FUN_141bc92e0 makes a new one, whose make reads the value set now) reads it off and writes nothing after, so it
    // stays off through the hide's show and return
    [Test]
    public void TheVibratorReadsTheTransparencySetNow()
    {
        var log = new Log();
        var see = Entity("door", ("Transparency", "True"));
        var v = log.Field(see);
        v.Hide("door", 1000);
        Assert.That(v.TransparencyOf(see), Is.True);
        v.Show("door");
        v.Update(16000);
        v.Update(16600);
        Assert.That(v.Running, Is.Zero);
        v.Apply(Cast("door", 20000), 99, 20000);
        Assert.That(v.TransparencyOf(see), Is.False);
        v.Hide("door", 20100);
        v.Show("door");
        v.Update(40000);
        v.Update(40600);
        Assert.That((v.Running, v.TransparencyOf(see)), Is.EqualTo((0, (bool?)false)), "the hide's vibrator read it off");
    }

    // a cube entity's Transparency is the one set on its cube (SetCachedBoolProperty on the cube's entity), kept with the
    // cube's away timer (CubeCellMap.TransparencySet)
    [Test]
    public void ACubeObjectsTransparencyGoesWithItsCube()
    {
        var log = new Log();
        var see = Entity("door", ("Transparency", "True"), ("Position", "150, 150, 0"));
        see.Flat.Mixins.Add("MS2CubeProp");
        var v = log.Field(see);
        var cells = new CubeCellMap();
        var at = new Vector3(150, 150, 0);
        Assert.That(cells.AddMapCube(RainCubeHeights.Cell(see.Position), at, CubeCellMap.MapTraits(see.Get)), Is.True);
        v.Cells = () => cells;
        int key = CubeCell.Key(1, 1, 0);
        v.Apply(Cast("door", 1000), 99, 1000);
        Assert.That((cells.TransparencySet(key), v.TransparencyOf(see)), Is.EqualTo(((bool?)false, (bool?)false)));
        v.Update(15001);
        Assert.That((cells.TransparencySet(key), v.TransparencyOf(see)), Is.EqualTo(((bool?)true, (bool?)true)));
        cells.SetTransparency(key, false);   // another writer on the cube's entity
        Assert.That(v.TransparencyOf(see), Is.False, "the cube's value is the entity's");
    }
}

/// <summary>Every skill attack's brokenForce on the data sets, the flight length a break of it gives.</summary>
[DataFixture]
public class FieldVibrateFlightDataTests
{
    [Test]
    [GameData]
    public void EveryBreakingAttackFliesTheObjectByItsBrokenForce()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var t = GameTables.Shared(packs, "en");
        int breaking = 0, forced = 0;
        var forces = new SortedDictionary<float, int>();
        foreach (var skill in t.Skills.Skills.Values)
            foreach (var level in skill.Levels)
                foreach (var motion in level.Motions)
                    foreach (var a in motion.Attacks)
                    {
                        if (a.BrokenOffence <= 0) continue;
                        breaking++;
                        if (a.BrokenForce != 0) forced++;
                        forces[a.BrokenForce] = forces.GetValueOrDefault(a.BrokenForce) + 1;
                        var made = new List<FieldVibrates.Debris>();
                        var v = new FieldVibrates { Random01 = () => 0.5f, DebrisMade = (_, d) => { made.Add(d); return true; } };
                        var door = new FlatModel { Name = "door" };
                        door.Mixins.Add("MS2Vibrate");
                        door.Props["Enabled"] = "True";
                        door.Props["ShapeDimensions"] = "150, 150, 150";
                        door.Props["brokenTick"] = "4000";
                        v.AttachField(new[] { new FieldEntity { Raw = new XEntity { Id = "d", ModelName = "door", Name = "d" }, Flat = door } }, 0);
                        var cast = new Vibrate(0, "d", 1, (int)skill.Id, 1, 0, 0, new Vector3S(0, 100, 0), 1, "", "", 0);
                        Assert.That(v.Apply(cast, a.BrokenOffence, 0, a.BrokenForce), Is.EqualTo(FieldVibrates.Outcome.Broke), $"skill {skill.Id}");
                        float length = a.BrokenForce != 0 ? a.BrokenForce : 1.5f;
                        Assert.That(made[0].Velocity.Length(), Is.EqualTo(length / (2 * MathF.Sqrt(0.2f / 40f)) * 100f).Within(0.05f),
                            $"skill {skill.Id} brokenForce {a.BrokenForce}");
                    }
        TestContext.Out.WriteLine($"{DataSets.Name}: {breaking} breaking attacks, {forced} with a brokenForce; by force: "
            + string.Join(", ", forces.Select(kv => $"{kv.Key}x{kv.Value}")));
        Assert.That(breaking, Is.GreaterThan(0));
        Assert.That(forced, Is.GreaterThan(0), "some attacks set their own flight length");
    }
}
