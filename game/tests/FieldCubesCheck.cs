using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/field_cubes.tscn) of the house's run-time cube layer (world/FieldCubes) on the house map
/// (62000000_UGC, 625 floor cubes at z 0, x and y -24..0), built as Field builds a house (FieldBuilder.IndexCubes):
/// a preset cube placed on the floor is drawn and a ground ray (groups 0x389) hits its body at its top; turned 90 degrees it
/// is still hit and its node is turned; replaced by another preset it is hit; a NIF item gets its NIF shapes; a nurturing
/// nest function cube is drawn (its preset), an InstallNPC one is not; a shimmer item's shimmer mesh draws on the shimmer layer; removed, the
/// ray falls to the floor under it. A placed cube at a floor key takes the floor cube's draws and shapes (a ray hits the
/// placed body) and a remove without keep brings them back. The area rule (CubeCellMap.SetHome, area 10) turns the outer
/// floor tiles off (a ray at (-24, -24) misses, its draws are folded) and keeps the inner ones, with three wall boxes;
/// area 25 turns them back. Freed, no field body is left.
/// A remove and an away report the collider change movement reads (WorldService::FUN_141bc8e00).
/// MS2_CUBES_OFF: no FieldCubes layer (the failing-before shape: the cube map changes and nothing collides).
/// MS2_CUBES_PERF=N: then a FrameProbe over the house, 0 cubes, then N placed cubes (LoadCubes as on entry), with the add
/// and remove ms. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when every check holds, else 1.
/// </summary>
public partial class FieldCubesCheck : Node3D
{
    const string MapName = "62000000_UGC";
    // presets with generatePhysX (a 150 cube box) and a NIF asset without, in both data sets
    const int Preset = 50100101, Preset2 = 50100151, NifItem = 50200701;
    // a door function cube with a generated box (generatePhysX): ZeroPhysics 1, FirstPhysics 0, SecondPhysics 1
    const int Door = 50400081;
    // a nurturing nest (a function cube with a NIF preset) and an InstallNPC function cube (a fan with a preset), in both data sets
    const int Nest = 50400341, Maid = 50300007;
    // a placed item whose model has a shimmer mesh (the six sf monitors 50200346-50200351, in both data sets)
    const int ShimmerItem = 50200346;
    const uint GroundGroups = 0x389;
    const float Top = 150f;   // a cube's top above its entity

    readonly List<string> fails = new();
    readonly RayQuery ray = RayQuery.CastRay();
    readonly List<(string Name, Action Act, Action Verify)> steps = new();
    PackSet packs;
    readonly Recorder fx = new();
    string regenerate, remove;

    /// <summary>The field's effect service as FieldCubes calls it: the one-shot effects it inserts.</summary>
    sealed class Recorder : IRegionSkillEffects
    {
        public readonly List<(string Effect, Xform At)> Inserted = new();
        public bool Has(string effect) => true;
        public int Spawn(string effect, Xform at, bool always, int randomIndex) => 0;
        public void Insert(string effect, Xform at, bool always, int randomIndex) => Inserted.Add((effect, at));
        public void FadeOut(int handle, float seconds) { }
    }
    FieldBuilder fb;
    Node3D world;
    Movement.CubeGrid grid;
    CubeCellMap cells;
    FieldCubes cubes;
    int step = -1, wait;
    // a step that waits on time, not frames (the 200 ms turn of a rotate answer)
    ulong settleAt;
    float turnedAtAnswer = float.NaN;
    bool off;
    int perf;
    FieldBody placedBody;
    int perfPhase, perfFrames;
    Stopwatch sw = new();

    static int Key(int x, int y, int z) => CubeCell.Key(x, y, z);
    static CubeItemInfo Item(int id) => new() { ItemId = id };
    static bool Exists(int id) => true;

    public override void _Ready()
    {
        off = System.Environment.GetEnvironmentVariable("MS2_CUBES_OFF") != null;
        int.TryParse(System.Environment.GetEnvironmentVariable("MS2_CUBES_PERF"), out perf);
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var flats = new FlatLibrary(packs);
        var map = FieldMap.Load(packs, flats, MapName);
        var t = Stopwatch.StartNew();
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder) { IndexCubes = true };
        foreach (var _ in fb.BuildSteps(map)) { }
        double buildMs = t.Elapsed.TotalMilliseconds;
        world = fb.World;
        AddChild(world);
        grid = Movement.CubeGrid.From(map);
        cells = grid.Cells;
        cells.InstallObjectOf = Net.LiveSession.InstallObjectOf;
        if (!off) AddChild(cubes = new FieldCubes(fb, cells, flats, Net.LiveSession.ItemDataOf));
        regenerate = GameTables.Shared(packs, "en").CommonResource(CubeCellMap.RegenerateEffectKey);
        remove = GameTables.Shared(packs, "en").CommonResource(CubeCellMap.RemoveEffectKey);
        cubes?.Bind(fx, regenerate, remove);
        GD.Print($"field cubes: {MapName} build {buildMs:F0} ms, map cubes indexed {fb.MapCubes.Count}, f2b8 keys {cells.MapCellKeys.Count}{(off ? ", layer OFF" : "")}");
        Steps();
    }

    void Steps()
    {
        int floor = Key(-3, -3, 0), outer = Key(-24, -24, 0), late = Key(-20, -20, 0);
        int on = Key(-5, -5, 1), nif = Key(-8, -5, 1);
        steps.Add(("index", () => { }, () =>
        {
            Expect(fb.MapCubes.Count == cells.MapCellKeys.Count, $"map cubes indexed {fb.MapCubes.Count}, f2b8 keys {cells.MapCellKeys.Count}");
            ExpectTop(-5, -5, 0, null, "floor before any cube");
        }));
        steps.Add(("place", () => cells.Place(on, Item(Preset), Exists, 0), () =>
        {
            ExpectTop(-5, -5, 1, cubes?.BodyAt(on), "placed preset");
            Expect(cubes?.NodeAt(on) is { Visible: true }, "placed preset has a visible node");
            placedBody = cubes?.BodyAt(on);
        }));
        // the construction guide's click pick (CameraMgr FUN_140af0850 with bFrontOnly): a ray down onto the placed cube finds
        // it; one from inside the cube up through its top meets only the back of that face and finds nothing of it
        steps.Add(("pick", () => { }, () =>
        {
            if (cubes == null) return;
            Expect(PickedAt(new Vector3(-750f, 2000f, 750f), Vector3.Down, -5, -5, out string down), $"click pick down onto the placed cube finds it; records{down}");
            Expect(!PickedAt(new Vector3(-750f, 225f, 750f), Vector3.Up, -5, -5, out string up), $"click pick from inside the placed cube up finds no back face of it; records{up}");
        }));
        // FUN_1410c2840: the collision takes the new rotation, the drawn cube turns from the old one over 200 ms
        // (CCubeMotionManager::AddRotate), so in the frame of the answer it still faces the old way
        steps.Add(("rotate", () =>
        {
            cells.Rotate(on, 90);
            turnedAtAnswer = cubes?.NodeAt(on)?.Transform.Basis.X.Y ?? float.NaN;
        }, () =>
        {
            ExpectTop(-5, -5, 1, cubes?.BodyAt(on), "turned preset");
            Expect(Mathf.Abs(turnedAtAnswer) < 0.01f, $"turned node faces the old way in the answer's frame (basis x.y {turnedAtAnswer})");
        }));
        steps.Add(("rotate settles", () => settleAt = Time.GetTicksMsec() + 300, () =>
        {
            var b = cubes?.NodeAt(on)?.Transform.Basis ?? Basis.Identity;
            Expect(Mathf.Abs(b.X.Y) > 0.99f, $"turned node basis x {b.X} after the 200 ms turn");
        }));
        // a replace is a new entity: CCubeMotionManager::Update finds no entity for the old turn and drops it
        // (cubemotionmanager.cpp:241-327), so a cube replaced mid-turn stands at its own rotation, not the old turn's end
        bool turningAfterReplace = true;
        steps.Add(("replace mid-turn", () =>
        {
            cells.Rotate(on, 180);
            cells.Replace(on, Item(Preset2), Exists, 0);
            turningAfterReplace = cubes?.IsTurning(on) ?? false;
            settleAt = Time.GetTicksMsec() + 300;
        }, () =>
        {
            Expect(!turningAfterReplace, "IsTurning is false immediately after mid-turn replace");
            var b = cubes?.NodeAt(on)?.Transform.Basis ?? new Basis(Vector3.Up, 1f);
            Expect(b.X.X > 0.99f && Mathf.Abs(b.X.Y) < 0.01f, $"cube replaced mid-turn stands at rotation 0 (basis x {b.X})");
        }));
        // Unk_CmRotate (@0x14115e2c0, cubemotionmanager.cpp:105-106): 0 -> 270 wraps from 0 to 360 so the drawn cube turns
        // clockwise through ~300 deg (basis x.x > 0, x.y < 0) instead of counterclockwise through ~180 deg
        Basis midClockwiseBasis = default;
        bool turningAtStart = false, turningAfterEnd = true;
        steps.Add(("rotate 0 to 270 clockwise", () =>
        {
            cells.Rotate(on, 270);
            turningAtStart = cubes?.IsTurning(on) ?? false;
            cubes?._Process(0.05);
            midClockwiseBasis = cubes?.NodeAt(on)?.Transform.Basis ?? Basis.Identity;
            cubes?._Process(0.20);
            turningAfterEnd = cubes?.IsTurning(on) ?? true;
        }, () =>
        {
            Expect(turningAtStart, "IsTurning is true right after 0 -> 270 rotate answer");
            Expect(midClockwiseBasis.X.X > 0.2f && midClockwiseBasis.X.Y < -0.5f,
                $"0 -> 270 mid-turn at 50 ms turns clockwise through ~300 deg (basis x {midClockwiseBasis.X})");
            Expect(!turningAfterEnd, "IsTurning is false after 200 ms turn settles");
            var b = cubes?.NodeAt(on)?.Transform.Basis ?? Basis.Identity;
            Expect(Mathf.Abs(b.X.X) < 0.01f && b.X.Y < -0.99f, $"0 -> 270 settles at 270 deg (basis x {b.X})");
        }));
        // the build mode's mark on the cube it points at (CCubeMotionManager::AddScale, cubecraft_2.cpp:896-913), Chinese files only
        float halfWay = 0f, turnedSize = 0f, mapSize = 0f;
        steps.Add(("scale of the pointed cube", () =>
        {
            if (cubes == null) return;
            cubes.Scales.Add(on, 0.95f);
            cubes.Scales.Add(floor, 0.95f);
            cubes._Process(0.1);
            halfWay = SizeOf(on);
            cubes._Process(0.1);
            cells.Rotate(on, 180);
            cubes._Process(0.2);
            turnedSize = SizeOf(on);
            mapSize = MapSizeOf(floor);
            cubes.Scales.Add(on, 1f);
            cubes.Scales.Add(floor, 1f);
            cubes._Process(0.2);
            cells.Rotate(on, 270);
            cubes._Process(0.2);
        }, () =>
        {
            Expect(halfWay is > 0.95f and < 0.96f, $"the placed cube shrinks over 200 ms (size {halfWay} at 100 ms)");
            Expect(Mathf.Abs(turnedSize - 0.95f) < 1e-3f, $"a turn keeps the size (size {turnedSize})");
            Expect(Mathf.Abs(mapSize - 0.95f) < 1e-3f, $"the map's cube shrinks too (size {mapSize})");
            Expect(Mathf.Abs(SizeOf(on) - 1f) < 1e-3f && Mathf.Abs(MapSizeOf(floor) - 1f) < 1e-3f, $"both back at their size ({SizeOf(on)}, {MapSizeOf(floor)})");
            Expect(cubes?.Scales.Count == 0, "no scale left in flight");
        }));
        steps.Add(("nif", () => cells.Place(nif, Item(NifItem), Exists, 0), () =>
        {
            var body = cubes?.BodyAt(nif);
            Expect(cubes?.NodeAt(nif) != null, "NIF item drawn");
            Expect(body is { ShapeCount: > 0 }, $"NIF item shapes {body?.ShapeCount ?? 0}");
            if (body != null) Expect((body.CollisionLayer & GroundGroups) != 0, $"NIF item layer {body.CollisionLayer}");
        }));
        int nest = Key(-11, -5, 1), maid = Key(-14, -5, 1);
        steps.Add(("function cubes", () => { cells.Place(nest, Item(Nest), Exists, 0); cells.Place(maid, Item(Maid), Exists, 0); }, () =>
        {
            Expect(cubes?.NodeAt(nest) is { Visible: true }, "nest function cube drawn (its preset)");
            var mc = Net.LiveSession.InstallObjectOf(Maid)?.Object.Cube;
            Expect(cubes?.NodeAt(maid) == null, $"InstallNPC function cube not drawn (control type {mc?.ControlType}, enabled {mc?.Enabled})");
        }));
        steps.Add(("function cubes remove", () => { cells.RemoveCube(nest, true); cells.RemoveCube(maid, true); }, () =>
            Expect(cubes?.NodeAt(nest) == null, "removed nest has no node")));
        // a generated door's still state puts its box in group 9 or 5 (FUN_141227cd0, functioncubeobject.cpp:988-1001): closed
        // (ZeroPhysics 1) collides, open (FirstPhysics 0) no query takes it; the made door keeps its own group
        int door = Key(-11, -8, 1);
        string doorId = $"4_{door}";
        steps.Add(("generated door", () => cells.Place(door, Item(Door), Exists, 0), () =>
        {
            var body = cubes?.BodyAt(door);
            Expect(body is { ShapeCount: > 0 } && body.CollisionLayer != 0, $"door box layer {body?.CollisionLayer}");
        }));
        steps.Add(("door opened", () => cells.Functions.Apply(new Ms2.Net.Packets.FunctionCubeState(doorId, 1, false)), () =>
            Expect(cubes?.BodyAt(door)?.CollisionLayer == 0u, $"open door box layer {cubes?.BodyAt(door)?.CollisionLayer}")));
        steps.Add(("door closed", () => cells.Functions.Apply(new Ms2.Net.Packets.FunctionCubeState(doorId, 0, false)), () =>
            Expect(cubes?.BodyAt(door)?.CollisionLayer == 1u << 9, $"closed door box layer {cubes?.BodyAt(door)?.CollisionLayer}")));
        steps.Add(("door remove", () => cells.RemoveCube(door, true), () => Expect(cubes?.BodyAt(door) == null, "removed door has no box")));
        // a placed cube's shimmer mesh draws as a field entity's: on the shimmer layer only, with its ShimmerWatch; its glow
        // map's mask joins the glow pass on the same copy (GitHub issue #191: the glow click walks the visible array,
        // SetUseMS2List(0), postprocessingservice.cpp:2834; the monitors' shimmer meshes have a glow map)
        int monitor = Key(-17, -5, 1);
        steps.Add(("shimmer", () => cells.Place(monitor, Item(ShimmerItem), Exists, 0), () =>
        {
            int shims = 0, watched = 0, glows = 0;
            var shimMms = new List<MultiMesh>();
            if (cubes?.NodeAt(monitor) is { } n)
            {
                for (int i = 0; i < n.GetChildCount(); i++)
                    if (n.GetChild(i) is MultiMeshInstance3D { Layers: Field.ShimmerLayer } mi)
                    {
                        shims++;
                        shimMms.Add(mi.Multimesh);
                        for (int k = 0; k < mi.GetChildCount(); k++) if (mi.GetChild(k) is ShimmerWatch) watched++;
                    }
                for (int i = 0; i < n.GetChildCount(); i++)
                    if (n.GetChild(i) is MultiMeshInstance3D { Layers: GlowPass.Bit } g && shimMms.Contains(g.Multimesh)) glows++;
            }
            Expect(shims > 0 && watched == shims, $"placed shimmer item {ShimmerItem}: {shims} shimmer draws, {watched} watched");
            Expect(glows == shims, $"placed shimmer item {ShimmerItem}: {glows} glow draws on its {shims} shimmer copies");
        }));
        steps.Add(("shimmer remove", () => cells.RemoveCube(monitor, true), () =>
            Expect(cubes?.NodeAt(monitor) == null, "removed shimmer item has no node")));
        steps.Add(("replace", () => cells.Replace(on, Item(Preset2), Exists, 0), () =>
        {
            ExpectTop(-5, -5, 1, cubes?.BodyAt(on), "replaced preset");
            Expect(cubes?.NodeAt(on) != null, "replaced preset drawn");
        }));
        steps.Add(("remove", () => { Movement.SceneChange.Read(); cells.RemoveCube(on, true); }, () =>
        {
            Expect(Movement.SceneChange.Read(), "the remove reports the collider change");   // WorldService::FUN_141bc8e00 (cubemapinformationservice_3.cpp:1362)
            Expect(cubes?.BodyAt(on) == null && cubes?.NodeAt(on) == null, "removed cube has no body or node");
            ExpectTop(-5, -5, 0, null, "floor after the remove (the ray misses the cube)");
        }));
        steps.Add(("floor replace", () => cells.Replace(floor, Item(Preset), Exists, 0), () =>
        {
            ExpectTop(-3, -3, 0, cubes?.BodyAt(floor), "placed cube at a floor key");
            Expect(MapDrawn(floor) == false, "floor cube's draws folded");
            Expect(GroundOff(floor, true), "floor cube's npc ground shapes off while a placed cube holds the key");
            Expect(cubes?.MapOwnColliding(floor) == false, "floor cube's own shapes off");
        }));
        steps.Add(("floor restore", () => cells.RemoveCube(floor, false), () =>
        {
            Expect(cubes?.BodyAt(floor) == null, "no placed body after the restore");
            // FUN_1410be0c0 / FUN_1410d0e30: the rebuilt entity collides with a 150 box of its own (the map cube's shapes stay off)
            Expect(cubes?.RebuiltAt(floor) != null, "the rebuilt floor cube has a body");
            ExpectTop(-3, -3, 0, cubes?.RebuiltAt(floor), "floor cube back (its rebuilt body)");
            Expect(cubes?.MapOwnColliding(floor) == false, "the map cube's own shapes stay off after the rebuild");
            Expect(MapDrawn(floor) == true, "floor cube's draws back");
            Expect(GroundOff(floor, false), "floor cube's npc ground shapes back");
        }));
        // FUN_1410caf20 / FUN_1410c9db0 (a lifted weapon cube, ResponseCube 0x11 / 0x1b): away, the cube's draws fold and a cube
        // that is not ground leaves collision; at its tick both come back
        int awayKey = Key(-2, -2, 0);
        bool awayCollides = false;
        steps.Add(("away", () => { fx.Inserted.Clear(); awayCollides = cells.AwayCollides(awayKey); Movement.SceneChange.Read(); cells.SendAway(awayKey, 100, 0); }, () =>
        {
            Expect(Movement.SceneChange.Read(), "the away reports the collider change (SetEntityCollisionGroup's refresh)");
            Expect(cubes == null || cubes.MapAway(awayKey), "away cube marked");
            Expect(MapDrawn(awayKey) == false, "away cube's draws folded");
            Expect(cubes?.MapColliding(awayKey) == awayCollides, $"away cube collides {cubes?.MapColliding(awayKey)}, ground {awayCollides}");
            Expect(!cells.HasCubeAtKey(awayKey), "away cube missed by HasCubeAtKey");
        }));
        steps.Add(("back", () => cells.TickAway(100), () =>
        {
            Expect(MapDrawn(awayKey) == true, "back cube drawn");
            Expect(cubes?.MapColliding(awayKey) == true, "back cube collides");
            ExpectTop(-2, -2, 0, null, "back cube's top");
            Expect(cells.HasCubeAtKey(awayKey), "back cube found by HasCubeAtKey");
            // FUN_1410c9db0 :3652-3658: a ground cube's return plays regenerate_Cube at its entity
            var want = fb.MapCubes[awayKey].Entity.Transform;
            Expect(!string.IsNullOrEmpty(regenerate), $"regenerate_Cube effect {regenerate}");
            Expect(fx.Inserted.Count == (awayCollides ? 1 : 0) && (!awayCollides || (fx.Inserted[0].Effect == regenerate && fx.Inserted[0].At.T.Equals(want.T))),
                $"return effect {fx.Inserted.Count}: {(fx.Inserted.Count > 0 ? fx.Inserted[0].Effect : "none")}");
        }));
        // a placed cube goes away too: its node hidden and, unless ground, its body out of collision; back, both return
        int placedKey = Key(-6, -6, 1);
        bool placedCollides = false;
        steps.Add(("placed", () => cells.Place(placedKey, Item(Preset), Exists, 0), () => ExpectTop(-6, -6, 1, cubes?.BodyAt(placedKey), "placed cube to send away")));
        steps.Add(("placed away", () => { placedCollides = cells.AwayCollides(placedKey); cells.SendAway(placedKey, 300, 200); }, () =>
        {
            Expect(cubes?.NodeAt(placedKey) is { Visible: false }, "away placed cube hidden");
            Expect(cubes?.PlacedColliding(placedKey) == placedCollides, $"away placed cube collides {cubes?.PlacedColliding(placedKey)}, ground {placedCollides}");
            if (!placedCollides) ExpectTop(-6, -6, 0, null, "the floor under the away placed cube");
        }));
        steps.Add(("placed back", () => cells.TickAway(300), () =>
        {
            Expect(cubes?.NodeAt(placedKey) is { Visible: true }, "back placed cube drawn");
            Expect(cubes?.PlacedColliding(placedKey) == true, "back placed cube collides");
            ExpectTop(-6, -6, 1, cubes?.BodyAt(placedKey), "back placed cube's top");
        }));
        // a remove takes the away with the cube: the rebuilt map cube is a new entity, drawn and colliding
        steps.Add(("placed remove away", () => { cells.SendAway(placedKey, 500, 400); cells.RemoveCube(placedKey, true); }, () =>
        {
            Expect(cubes?.NodeAt(placedKey) == null && !cells.IsAway(placedKey), "removed away placed cube gone with its away");
        }));
        int againKey = Key(-1, -2, 0);
        steps.Add(("map remove away", () => { cells.SendAway(againKey, 500, 400); cells.RemoveCube(againKey, false); }, () =>
        {
            Expect(cubes == null || !cubes.MapAway(againKey), "rebuilt map cube not away");
            Expect(MapDrawn(againKey) == true, "rebuilt map cube drawn");
            Expect(cubes?.MapColliding(againKey) == true, "rebuilt map cube collides");
        }));
        // a 0x1b before the layer attaches (the field still loading): the cube is hidden when it does
        int lateKey = Key(-4, -4, 0);
        steps.Add(("away before attach", () =>
        {
            if (cubes != null) RemoveChild(cubes);
            cells.SendAway(lateKey, 700, 600);
            if (cubes != null) AddChild(cubes);
        }, () =>
        {
            Expect(cubes == null || cubes.MapAway(lateKey), "cube away before the attach marked");
            Expect(MapDrawn(lateKey) == false, "cube away before the attach not drawn");
        }));
        steps.Add(("back after attach", () => cells.TickAway(700), () => Expect(MapDrawn(lateKey) == true, "cube away before the attach drawn again")));
        steps.Add(("shrink", () => cells.SetHome(1, 10, 5, true), () =>
        {
            Expect(Down(-24, -24) == null, "outer tile out of collision");
            Expect(MapDrawn(outer) == false, "outer tile's draws folded");
            ExpectTop(-1, -1, 0, null, "inner tile");
            Expect(MapDrawn(Key(-1, -1, 0)) == true, "inner tile drawn");
            Expect(cubes?.Walls is { ShapeCount: 3 }, $"walls {cubes?.Walls?.ShapeCount ?? 0}");
            Expect(GroundUnder(-24, -24) == null, "outer tile out of the npc ground");
            Expect(GroundOff(outer, true), "outer tile's npc ground shapes off");
            Expect(GroundUnder(-1, -1) != null, "inner tile in the npc ground");
            Expect(cubes?.RebuiltAt(floor) is { CollisionLayer: not 0 }, "the rebuilt cube inside the area still collides");
        }));
        steps.Add(("out-of-area place", () => cells.Replace(late, Item(Preset), Exists, 0), () =>
        {
            // FUN_1410d0e30: a cube made at an f2b8 key outside the area is not drawn, its collision stays
            Expect(cubes?.NodeAt(late) is { Visible: false }, "out-of-area cube hidden");
            ExpectTop(-20, -20, 0, cubes?.BodyAt(late), "out-of-area cube collides");
            Expect(GroundOff(late, true), "the map cube at the key has no npc ground while the placed cube holds it");
        }));
        steps.Add(("out-of-area restore", () => cells.RemoveCube(late, false), () =>
        {
            // FUN_1410be0c0 rebuilds the map cube; FUN_1410d0e30 (:3741-3753) leaves it undrawn outside the area, colliding
            Expect(cubes?.BodyAt(late) == null, "no placed body after the out-of-area restore");
            Expect(MapDrawn(late) == false, "rebuilt out-of-area floor cube not drawn");
            ExpectTop(-20, -20, 0, cubes?.RebuiltAt(late), "rebuilt out-of-area floor cube collides");
            Expect(GroundUnder(-20, -20) != null, "rebuilt out-of-area floor cube in the npc ground");
        }));
        steps.Add(("out-of-area place again", () => cells.Replace(late, Item(Preset), Exists, 0), () =>
        {
            Expect(cubes?.RebuiltAt(late) == null, "the rebuilt body leaves when a placed cube takes the key again");
            Expect(cubes?.NodeAt(late) is { Visible: false }, "out-of-area cube hidden again");
            ExpectTop(-20, -20, 0, cubes?.BodyAt(late), "out-of-area cube collides again");
        }));
        steps.Add(("reapply", () => cells.ApplyArea(), () =>
        {
            Expect(Down(-20, -20) == null, "out-of-area cube out of collision after the next area rule");
        }));
        steps.Add(("grow", () => cells.SetHome(1, 25, 5, true), () =>
        {
            ExpectTop(-24, -24, 0, null, "outer tile back");
            Expect(MapDrawn(outer) == true, "outer tile drawn again");
            ExpectTop(-20, -20, 0, cubes?.BodyAt(late), "placed cube back in collision");
            Expect(cubes?.NodeAt(late) is { Visible: true }, "placed cube drawn again");
        }));
        // the area and away writes after a state's: an open door (group 5) the area rule takes out and brings back
        // (FUN_1410c3670, :4757-4778: 5 out, PropCollisionGroup in) and one sent away and back (FUN_1410caf20 :3153-3156,
        // FUN_1410c9db0 :3666-3670) collides again: the write puts it back in its own group, not in the open state's 5
        int edgeDoor = Key(-22, -21, 0);
        string edgeDoorId = $"4_{edgeDoor}";
        steps.Add(("edge door opened", () =>
        {
            cells.Replace(edgeDoor, Item(Door), Exists, 0);
            cells.Functions.Apply(new Ms2.Net.Packets.FunctionCubeState(edgeDoorId, 1, false));
        }, () => Expect(cubes?.BodyAt(edgeDoor)?.CollisionLayer == 0u, $"open edge door box layer {cubes?.BodyAt(edgeDoor)?.CollisionLayer}")));
        steps.Add(("edge door out of area", () => cells.SetHome(1, 10, 5, true), () =>
            Expect(cubes?.PlacedColliding(edgeDoor) == false, $"edge door out of the area collides {cubes?.PlacedColliding(edgeDoor)}")));
        steps.Add(("edge door back in area", () => cells.SetHome(1, 25, 5, true), () =>
            Expect(cubes?.BodyAt(edgeDoor)?.CollisionLayer == 1u << 9, $"open door after the area round trip box layer {cubes?.BodyAt(edgeDoor)?.CollisionLayer}")));
        bool edgeAwayCollides = true;
        uint? reopenedLayer = null;
        steps.Add(("edge door away", () =>
        {
            cells.Functions.Apply(new Ms2.Net.Packets.FunctionCubeState(edgeDoorId, 1, false));
            reopenedLayer = cubes?.BodyAt(edgeDoor)?.CollisionLayer;
            edgeAwayCollides = cells.AwayCollides(edgeDoor);
            cells.SendAway(edgeDoor, 900, 800);
        }, () =>
        {
            Expect(reopenedLayer == 0u, $"reopened edge door box layer {reopenedLayer}");
            Expect(!edgeAwayCollides, "the door is not ground (its away takes it out of collision)");
            Expect(cubes?.PlacedColliding(edgeDoor) == false, $"away edge door collides {cubes?.PlacedColliding(edgeDoor)}");
        }));
        steps.Add(("edge door back", () => cells.TickAway(900), () =>
            Expect(cubes?.BodyAt(edgeDoor)?.CollisionLayer == 1u << 9, $"open door after the away round trip box layer {cubes?.BodyAt(edgeDoor)?.CollisionLayer}")));
        steps.Add(("edge door remove", () => cells.RemoveCube(edgeDoor, false), () => Expect(cubes?.BodyAt(edgeDoor) == null, "removed edge door has no box")));
        // FUN_1410c2a90 (a plot release, ResponseCube 5 flag 0) takes each placed cube of the group through FUN_1410c1910,
        // which plays remove_Cube at the cube's entity (:5226-5230); a cube of another plot stays and plays none
        const int ReleasedPlot = 7, OtherPlot = 8;
        int[] releasedKeys = { Key(-7, -7, 1), Key(-7, -8, 1) };
        int otherKey = Key(-8, -7, 1);
        var releasedAt = new List<Vector3>();
        steps.Add(("plot cubes", () =>
        {
            foreach (int k in releasedKeys) cells.Place(k, Item(Preset), Exists, 0, ReleasedPlot, 1);
            cells.Place(otherKey, Item(Preset), Exists, 0, OtherPlot, 1);
        }, () =>
        {
            foreach (int k in releasedKeys) { Expect(cubes?.NodeAt(k) != null, $"plot cube {k:x} placed"); if (cubes?.NodeAt(k) is { } n) releasedAt.Add(n.Transform.Origin); }
            Expect(cubes?.NodeAt(otherKey) != null, "other plot's cube placed");
        }));
        int cleared = 0;
        steps.Add(("plot release", () => { fx.Inserted.Clear(); cleared = cells.ClearPlotCubes(ReleasedPlot, _ => true); }, () =>
        {
            Expect(!string.IsNullOrEmpty(remove), $"remove_Cube effect {remove}");
            Expect(cleared == releasedKeys.Length, $"plot release cleared {cleared}");
            foreach (int k in releasedKeys) Expect(cubes?.NodeAt(k) == null, $"released cube {k:x} gone");
            Expect(cubes?.NodeAt(otherKey) != null, "other plot's cube stays");
            int hits = 0;
            foreach (var (effect, at) in fx.Inserted)
                if (effect == remove && releasedAt.Exists(o => o.DistanceTo(ModelBuilder.ToGodot(at).Origin) < 0.01f)) hits++;
            Expect(fx.Inserted.Count == releasedKeys.Length && hits == releasedKeys.Length,
                $"remove effects {fx.Inserted.Count}, at the released cubes {hits}: {(fx.Inserted.Count > 0 ? fx.Inserted[0].Effect : "none")}");
        }));
        // FUN_1410cc160's frames stand at MS2 points: drawn, each frame (a 150 square) is centred on its point in the field's
        // world (the field's World turns MS2 axes into Godot's), not at the raw MS2 numbers, and the instance transform is
        // the mesh's whole placement (the model's 76 up node offset is not added: NiInstancingUtilities::ComputeWorldBound)
        PlotBuildGuideDraws guides = null;
        Node3D guideSet = null;
        var guideAt = new System.Numerics.Vector3(-750f, 750f, 150f);
        steps.Add(("build guides", () =>
        {
            AddChild(guides = new PlotBuildGuideDraws(fb));
            guideSet = guides.Guides.Draw([new PlotBuildGuides.Guide(guideAt, 90f, 0f)]) as Node3D;
        }, () =>
        {
            Expect(guideSet is { Visible: true } && guideSet.IsInsideTree(), "build guide frames drawn in the tree");
            var want = world.GlobalTransform * new Vector3(guideAt.X, guideAt.Y, guideAt.Z);
            int copies = 0, near = 0;
            if (guideSet != null)
                foreach (var child in guideSet.GetChildren())
                    if (child is MultiMeshInstance3D { Multimesh: { InstanceCount: > 0 } mm } mmi)
                    {
                        copies++;
                        var box = mmi.GlobalTransform * InstanceRows.Transform(mm, 0) * mm.Mesh.GetAabb();
                        var at = box.GetCenter();
                        if (at.DistanceTo(want) < 5f) near++;
                        else GD.Print($"field cubes:   build guide copy centred at {at}, want {want}");
                    }
            Expect(copies > 0 && near == copies, $"build guide copies {copies}, centred on the frame's world point {near}");
        }));

        if (perf > 0) PerfSteps();
    }

    void PerfSteps()
    {
        steps.Add(("perf 0", () =>
        {
            var cam = new Camera3D { Far = 40000 };
            AddChild(cam);
            cam.LookAtFromPosition(new Vector3(-1800 + 2600, 3000, 1800 + 2600), new Vector3(-1800, 0, 1800));
            cam.Current = true;
            AddChild(new FrameProbe());
            perfPhase = 1; perfFrames = 0;
        }, () => { }));
    }

    void PerfAdd()
    {
        var list = new List<ResponseCubePlace>(perf);
        for (int z = 1; z <= 8 && list.Count < perf; z++)
            for (int x = -24; x <= 0 && list.Count < perf; x++)
                for (int y = -24; y <= 0 && list.Count < perf; y++)
                    list.Add(new ResponseCubePlace(0, 0, 0, Key(x, y, z), Item: Item((x + y) % 2 == 0 ? Preset : NifItem), Rotation: 90 * ((x - y) & 3)));
        var load = new LoadCubes(0, list);
        double objects0 = Performance.GetMonitor(Performance.Monitor.ObjectCount);
        long bytes0 = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        int added = cells.Load(load, Exists);
        double ms = sw.Elapsed.TotalMilliseconds;
        GD.Print($"field cubes perf: LoadCubes {added} cubes in {ms:F1} ms ({ms * 1000 / Math.Max(1, added):F0} us/cube), "
            + $"{(GC.GetAllocatedBytesForCurrentThread() - bytes0) / 1024} KB, objects +{Performance.GetMonitor(Performance.Monitor.ObjectCount) - objects0:F0}, "
            + $"placed {cubes?.Count}, not drawn function {cubes?.FunctionCubes} no item {cubes?.NoItem} no model {cubes?.NoModel}, field bodies {FieldBodies.Live}");
    }

    void PerfRemove()
    {
        var keys = new List<int>(cells.PlacedKeys);
        sw.Restart();
        foreach (int k in keys) cells.RemoveCube(k, true);
        double ms = sw.Elapsed.TotalMilliseconds;
        GD.Print($"field cubes perf: removed {keys.Count} cubes in {ms:F1} ms ({ms * 1000 / Math.Max(1, keys.Count):F0} us/cube), placed {cubes?.Count}, field bodies {FieldBodies.Live}");
    }

    public override void _Process(double delta)
    {
        if (perfPhase > 0)
        {
            // FrameProbe prints its 120-frame windows after its 300-frame warm-up: two windows per phase
            if (++perfFrames < 300 + 240 + 2) return;
            perfFrames = 0;
            GD.Print($"field cubes perf: draw calls {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):F0}, "
                + $"objects drawn {Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame):F0}, nodes {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):F0}");
            if (perfPhase == 1) { GD.Print("field cubes perf: --- above 0 placed, below the placed cubes ---"); PerfAdd(); perfPhase = 2; ResetProbe(); return; }
            PerfRemove();
            perfPhase = 0;
            Finish();
            return;
        }
        if (wait > 0) { wait--; return; }
        if (settleAt != 0 && Time.GetTicksMsec() < settleAt) return;
        settleAt = 0;
        if (step >= 0 && step < steps.Count)
        {
            try { steps[step].Verify(); }
            catch (Exception e) { fails.Add($"{steps[step].Name}: {e.InnerException ?? e}"); }
        }
        step++;
        if (step >= steps.Count) { if (perfPhase == 0) Finish(); return; }
        GD.Print($"field cubes: step {steps[step].Name}");
        try { steps[step].Act(); }
        catch (Exception e) { fails.Add($"{steps[step].Name}: {e.InnerException ?? e}"); }
        wait = 3;   // the bodies' changes are in the space from the next physics step
    }

    void ResetProbe()
    {
        for (int i = GetChildCount() - 1; i >= 0; i--)
            if (GetChild(i) is FrameProbe p) { RemoveChild(p); p.Free(); }
        AddChild(new FrameProbe());
    }

    RayQuery.Hit? Down(int x, int y)
    {
        // from below the home's ceiling (walls of height 5: its bottom at 1050), which the ground groups meet too
        var at = FieldBuilder.ToGodotPoint(new Vec3(x * CubeCell.Size, y * CubeCell.Size, 0));
        return ray.Nearest(GetWorld3D().DirectSpaceState, at + Vector3.Up * 1000, at + Vector3.Down * 1000, default, GroundGroups);
    }

    /// <summary>The npc ground (the server's collider) under the cell's centre: the first surface of a down ray, null when none.</summary>
    Vector3? GroundUnder(int x, int y)
    {
        var at = FieldBuilder.ToGodotPoint(new Vec3(x * CubeCell.Size, y * CubeCell.Size, 0));
        return NpcGroundSpace.Hit(GetWorld3D(), at + Vector3.Up * 1000, at + Vector3.Down * 1000);
    }

    /// <summary>Every npc ground shape of the map cube at the key is turned off (or on); false for a cube with none.</summary>
    bool GroundOff(int key, bool off)
    {
        if (!fb.MapCubes.TryGetValue(key, out var c) || c.Ground.Count == 0) return false;
        foreach (int g in c.Ground) if (fb.NpcGround.ShapeDisabled(g) != off) return false;
        return true;
    }

    /// <summary>A down ray at the cell's centre hits the top of a cube in layer z (the given body when not null, else a body
    /// that is not a placed cube's).</summary>
    void ExpectTop(int x, int y, int z, FieldBody body, string what)
    {
        var h = Down(x, y);
        float want = z * CubeCell.Size + Top;
        if (h is not { } hit) { fails.Add($"{what}: no hit at ({x}, {y})"); return; }
        var col = GodotObject.InstanceFromId(hit.ColliderId);
        if (Mathf.Abs(hit.Position.Y - want) > 1f) fails.Add($"{what}: hit at height {hit.Position.Y:F1}, want {want}");
        if (body != null && col != body) fails.Add($"{what}: hit {col} not the cube's body");
        if (body == null && col is FieldBody f && cubes != null && IsPlacedBody(f)) fails.Add($"{what}: hit a placed cube's body");
        GD.Print($"field cubes:   {what}: hit height {hit.Position.Y:F1} group {(col is FieldBody g ? g.Group : -1)} shape {hit.Shape}");
    }

    bool IsPlacedBody(FieldBody f)
    {
        foreach (int k in cells.PlacedKeys) if (cubes.BodyAt(k) == f) return true;
        return false;
    }

    /// <summary>The map cube's first draw instance has a basis (drawn) or a folded one (hidden); null without draws.</summary>
    // the map cube is indexed with draws and FieldCubes has not folded them (a MultiMesh instance is not read back headless)
    float SizeOf(int key) => cubes?.NodeAt(key)?.Transform.Basis.X.Length() ?? 0f;

    // the first instance of the map's cube against the size the build gave it
    float MapSizeOf(int key)
    {
        if (cubes?.MapCubeDraws(key) is not { Count: > 0 } draws) return 0f;
        var (mm, at, xf) = draws[0];
        return InstanceRows.Transform(mm, at).Basis.X.Length() / xf.Basis.X.Length();
    }

    bool? MapDrawn(int key)
    {
        if (!fb.MapCubes.TryGetValue(key, out var c) || c.Draws.Count == 0) return null;
        return cubes?.MapDrawn(key) ?? true;
    }

    // a pick record of the placed cube on cell (cx, cy, 1): its mesh translate on that cell, above the floor's top
    bool PickedAt(Vector3 from, Vector3 dir, int cx, int cy, out string seen)
    {
        seen = "";
        bool found = false;
        foreach (var h in cubes.PickCubes(from, dir))
        {
            seen += $" ({h.MeshOrigin.X:0},{h.MeshOrigin.Y:0},{h.MeshOrigin.Z:0})";
            if (Mathf.Abs(h.MeshOrigin.X - cx * CubeCell.Size) < 76f && Mathf.Abs(h.MeshOrigin.Y - cy * CubeCell.Size) < 76f && h.MeshOrigin.Z > 75f)
                found = true;
        }
        return found;
    }

    void Expect(bool ok, string what)
    {
        if (!ok) fails.Add(what);
        else GD.Print($"field cubes:   ok {what}");
    }

    void Finish()
    {
        SetProcess(false);
        int drawn = cubes?.Count ?? 0;
        if (cubes != null)
        {
            // ~CCubeMotionManager (cubemotionmanager.cpp:224-230): exiting the tree drops turns in flight and stops _Process
            int exitKey = 0;
            foreach (int k in cells.PlacedKeys) { if (cubes.NodeAt(k) != null) { exitKey = k; break; } }
            if (exitKey != 0)
            {
                cells.TryRotation(exitKey, out float r);
                cells.Rotate(exitKey, (r + 270f) % 360f);
                Expect(cubes.IsTurning(exitKey), "IsTurning is true before FieldCubes._ExitTree");
            }
            RemoveChild(cubes);
            if (exitKey != 0) Expect(!cubes.IsTurning(exitKey), "IsTurning is false after FieldCubes._ExitTree");
            Expect(!cubes.IsProcessing(), "FieldCubes stops processing after _ExitTree");
            cubes.Free();
        }
        RemoveChild(world);
        world.Free();
        world = null;
        ColliderGroups.Clear();
        if (FieldBodies.Live != 0) fails.Add($"{FieldBodies.Live} field bodies left after the field was freed");
        GD.Print($"field cubes: placed left {drawn}; {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
