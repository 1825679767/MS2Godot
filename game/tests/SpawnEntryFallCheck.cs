using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/spawn_entry_fall.tscn, game data) for GitHub issue #200 and the spawn/entry fall family:
/// - Real map 02000208_IN (Humblis's Hideout): when the pre-bind Player has already fallen onto the steel stairs
///   (Grounded == true, hitOwner != 0) before FieldAddUser arrives, LiveSession.PlaceAtAddUser with both the server's
///   (374, 0, 1975) and retail's (374, 0, 1950) keeps the raised point (CheckCapsuleOverlap hits the adjacent stair
///   step), resets the stale ground contact (GameObjectController ctor m_nCollisionFlags = 0, empty hit report,
///   scenestategame.cpp:11119, pcbase.cpp:914-916), and lets the body fall immediately back onto the stairs (Y ~ 1766)
///   instead of freezing in mid-air at Y = 2000 / 1975.
/// - Representative table of 6 additional elevated + capsule-overlapped entries from the whole-list sweep (02000035_in,
///   02000065_bf, 02000080_in, 02000207_bf portal 50, 02000218_bf, 02000371_bf portal 100): none stays frozen in mid-air.
/// - All CPhysXHelper::CheckCapsuleOverlap ports (@0x14168a770, physxhelper.cpp:529-556, mask 0x289, water group 8
///   excluded): RemoteLayer.SpawnPoint, HudScene.CoupleCast CouplePlaceProbe.CapsuleOverlaps, and Player.StartGlide
///   (no +2 offset) ignore group-8 water volumes while rejecting group-0 solids; Player.Overlaps stays 0x389 for
///   GameObjectController::IsCapsuleOverlapping.
/// - Player.RideOn from MoveState.Crawl exits Crawl without clearing fallMarked (saved by MountSyncBegin and restored
///   by MountSyncEnd on RideOff) or carry/hitBreakable (inherited by Ridee::vfunc_10, ridee.cpp:462-476).
/// - Same-field UserMoveByPortal from a grounded state into mid-air clears pre-warp ground contact so frame 1 stays in
///   MoveState.Fall (does not enter MoveState.Land in mid-air) and falls to the floor.
/// - Player.ResetMotion clears Grounded, hitOwner and breakable marker state cleanly.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SpawnEntryFallCheck : Node3D
{
    readonly record struct SweptMapCase(string XBlock, string Label, System.Numerics.Vector3 Ms2Pos, float Tolerance);
    readonly record struct BlindZoneMapCase(string XBlock, string Label, System.Numerics.Vector3 Ms2Pos, float WantSpawnY, float? WantLandY);

    static readonly SweptMapCase[] SweptCases =
    {
        new("02000035_in", "spawn", new(-450, 75, 900), 5f),
        new("02000065_bf", "spawn", new(525, -750, 450), 5f),
        new("02000080_in", "spawn", new(-300, -600, 600), 25f),
        new("02000207_bf", "portal50", new(1950, -1650, 2200), 5f),
        new("02000218_bf", "spawn", new(150, -900, 1650), 5f),
        new("02000371_bf", "portal100", new(600, -1000, 2800), 5f),
    };

    // All 8 swept portals whose ConcavePolygonShape3D floor falls in Godot's [0, 10] UnlimitedRay blind zone
    // (coplanar d = 0 and near-surface d = 2.03..6.26): none may fall through the floor.
    // The three co_fluid_water_D01_ portals (02000204_bf, 02000327_bf, 02000501_bf) omit WantLandY because they snap onto
    // a group-8 water surface (not solid ground), so Player enters water instead of settling with Grounded == true.
    static readonly BlindZoneMapCase[] BlindZoneCases =
    {
        new("02000166_bf", "10_to_02000208", new(-295f, -1975f, 2675f), 2725f, 2701f),
        new("02000204_bf", "01_to_02000067", new(-3450f, 600f, 4425f), 4475f, null),
        new("02000327_bf", "01_Enter", new(-3450f, -300f, 4425f), 4475f, null),
        new("02000501_bf", "01_Enter", new(-3450f, -300f, 4425f), 4475f, null),
        new("52100042_qd", "Portal1000", new(-110f, 2555f, 9425f), 9475f, 9451f),
        new("50000009_dl", "Portal_Type_A0", new(-600f, -450f, 900f), 925f, 924f), // capsule at 947.97 overlaps prop; stays at raised 925 and lands on prop 923.97
        new("50000009_dl", "MS2TriggerPortal0", new(450f, -455f, 930f), 973.74f, 950f),
        new("02000142_bf", "07_to_02000161", new(5025f, 75f, 2850f), 2893.75f, 2870f),
    };

    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    FlatLibrary flats;
    AssetIndex assets;
    int rideId;
    MethodInfo stepPlayer;
    MethodInfo placeAtAddUser;
    MethodInfo overlapsMethod;
    MethodInfo takeCrawlMethod;
    FieldInfo selfAddAtField;
    FieldInfo remoteField;
    FieldInfo hitOwnerField;
    FieldInfo hitBreakableField;
    FieldInfo fallMarkedField;
    FieldInfo footFallMarkedField;
    FieldInfo carryField;
    int phase;
    int waitFrames;

    // Current sub-test nodes, cleaned between phases
    Node3D stage;
    Player pc;
    RemoteLayer remote;
    LiveSession live;

    const float Dt = 1f / 60f;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        flats = new FlatLibrary(packs);
        assets = AssetIndex.For(packs);

        stepPlayer = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        placeAtAddUser = typeof(LiveSession).GetMethod("PlaceAtAddUser", BindingFlags.Instance | BindingFlags.NonPublic);
        overlapsMethod = typeof(Player).GetMethod("Overlaps", BindingFlags.Instance | BindingFlags.NonPublic);
        takeCrawlMethod = typeof(Player).GetMethod("TakeCrawl", BindingFlags.Instance | BindingFlags.NonPublic);
        selfAddAtField = typeof(LiveSession).GetField("selfAddAt", BindingFlags.Instance | BindingFlags.NonPublic);
        remoteField = typeof(LiveSession).GetField("remote", BindingFlags.Instance | BindingFlags.NonPublic);
        hitOwnerField = typeof(Player).GetField("hitOwner", BindingFlags.Instance | BindingFlags.NonPublic);
        hitBreakableField = typeof(Player).GetField("hitBreakable", BindingFlags.Instance | BindingFlags.NonPublic);
        fallMarkedField = typeof(Player).GetField("fallMarked", BindingFlags.Instance | BindingFlags.NonPublic);
        footFallMarkedField = typeof(Player).GetField("footFallMarked", BindingFlags.Instance | BindingFlags.NonPublic);
        carryField = typeof(Player).GetField("carry", BindingFlags.Instance | BindingFlags.NonPublic);

        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int id)) continue;
            try { var m = Mount.Load(packs, builder, id); m.Visual.Free(); rideId = id; break; }
            catch (Exception) { }
        }

        SetupStageForMap("02000208_IN");
    }

    void ClearStage()
    {
        if (stage != null && IsInstanceValid(stage)) { RemoveChild(stage); stage.QueueFree(); }
        stage = null; pc = null; remote = null; live = null;
    }

    void SetupStageForMap(string xblock)
    {
        ClearStage();
        stage = new Node3D { Name = "Stage_" + xblock };
        AddChild(stage);

        var map = FieldMap.Load(packs, flats, xblock);
        var fb = new FieldBuilder(packs, assets, builder);
        var built = fb.Build(map);
        stage.AddChild(built);

        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, new NxController.FaceGrids());
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        pc.Gravity = MoveConfig.FieldGravity(map);
        pc.BoundsMin = new Vector3(-50000, -50000, -50000);
        pc.BoundsMax = new Vector3(50000, 50000, 50000);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        stage.AddChild(pc);

        var field = new FieldStub(packs);
        stage.AddChild(field);
        remote = new RemoteLayer(field, builder, 1);
        remote.SetProcess(false);

        live = new LiveSession();
        live.SetProcess(false);
        stage.AddChild(live);
        remoteField.SetValue(live, remote);
        waitFrames = 0;
    }

    void SetupSyntheticStage()
    {
        ClearStage();
        stage = new Node3D { Name = "Stage_Synth" };
        AddChild(stage);

        // Stone floor at Y = 0 (group 0)
        var floor = new StaticBody3D { CollisionLayer = 1u << 0, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var floorShape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1200, 100, 1200) } };
        FieldBuilder.TagGround(floorShape, "stone");
        floor.AddChild(floorShape);
        stage.AddChild(floor);

        // Water surface at X = 2000, Y = 0 (group 8) + a group-8 water volume beside the ray (X = 2010..2030, Y = 40..80)
        // so the center ray at X = 2000 hits Y = 0 while the capsule (radius 25) at Y = 25..130 overlaps it
        var water = new StaticBody3D { CollisionLayer = 1u << 8, Position = new Vector3(2000, -50, 0) };
        water.SetMeta(FieldBuilder.GroupMeta, 8);
        water.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(600, 100, 600) } });
        stage.AddChild(water);

        var waterVol = new StaticBody3D { CollisionLayer = 1u << 8, Position = new Vector3(2020, 60, 0) };
        waterVol.SetMeta(FieldBuilder.GroupMeta, 8);
        waterVol.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20, 40, 40) } });
        stage.AddChild(waterVol);

        // Solid group-0 obstacle beside the ray (X = 3010..3030, Y = 40..80) above stone floor at Y = 0
        var floor3 = new StaticBody3D { CollisionLayer = 1u << 0, Position = new Vector3(3000, -50, 0) };
        floor3.SetMeta(FieldBuilder.GroupMeta, 0);
        floor3.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(600, 100, 600) } });
        stage.AddChild(floor3);

        var solidVol = new StaticBody3D { CollisionLayer = 1u << 0, Position = new Vector3(3020, 60, 0) };
        solidVol.SetMeta(FieldBuilder.GroupMeta, 0);
        solidVol.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20, 40, 40) } });
        stage.AddChild(solidVol);

        // One-sided ConcavePolygonShape3D walkway at X = 4000, Y = 2700 above a lower floor at Y = 1650 (drop = 1050)
        var meshFloor = new StaticBody3D { CollisionLayer = 1u << 9 };
        meshFloor.SetMeta(FieldBuilder.GroupMeta, 9);
        var mv0 = new Vector3(3900, 2700, 100);
        var mv1 = new Vector3(4100, 2700, 100);
        var mv2 = new Vector3(4100, 2700, -100);
        var mv3 = new Vector3(3900, 2700, -100);
        var meshShape = new ConcavePolygonShape3D { Data = new[] { mv0, mv2, mv1, mv0, mv3, mv2 }, BackfaceCollision = false };
        meshFloor.AddChild(new CollisionShape3D { Shape = meshShape });
        stage.AddChild(meshFloor);

        var lowerFloor = new StaticBody3D { CollisionLayer = 1u << 9, Position = new Vector3(4000, 1600, 0) };
        lowerFloor.SetMeta(FieldBuilder.GroupMeta, 9);
        lowerFloor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(400, 100, 400) } });
        stage.AddChild(lowerFloor);

        // Standalone ConcavePolygonShape3D platform at X = 5000, Y = 2700 with void underneath (for CouplePlaceProbe.EntityBelow)
        var voidMeshFloor = new StaticBody3D { CollisionLayer = 1u << 9 };
        voidMeshFloor.SetMeta(FieldBuilder.GroupMeta, 9);
        var vv0 = new Vector3(4900, 2700, 100);
        var vv1 = new Vector3(5100, 2700, 100);
        var vv2 = new Vector3(5100, 2700, -100);
        var vv3 = new Vector3(4900, 2700, -100);
        var voidMeshShape = new ConcavePolygonShape3D { Data = new[] { vv0, vv2, vv1, vv0, vv3, vv2 }, BackfaceCollision = false };
        voidMeshFloor.AddChild(new CollisionShape3D { Shape = voidMeshShape });
        stage.AddChild(voidMeshFloor);

        // CoupleBlocked-tagged ConcavePolygonShape3D platform at X = 6000, Y = 2700 with void underneath
        var blockedMeshFloor = new StaticBody3D { CollisionLayer = 1u << 9 };
        blockedMeshFloor.SetMeta(FieldBuilder.GroupMeta, 9);
        var bv0 = new Vector3(5900, 2700, 100);
        var bv1 = new Vector3(6100, 2700, 100);
        var bv2 = new Vector3(6100, 2700, -100);
        var bv3 = new Vector3(5900, 2700, -100);
        var blockedMeshCs = new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = new[] { bv0, bv2, bv1, bv0, bv3, bv2 }, BackfaceCollision = false } };
        blockedMeshCs.SetMeta(FieldBuilder.CoupleBlockedMeta, true);
        blockedMeshFloor.AddChild(blockedMeshCs);
        stage.AddChild(blockedMeshFloor);

        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, new NxController.FaceGrids());
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        pc.BoundsMin = new Vector3(-5000, -5000, -5000);
        pc.BoundsMax = new Vector3(5000, 5000, 5000);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        stage.AddChild(pc);

        var field = new FieldStub(packs);
        stage.AddChild(field);
        remote = new RemoteLayer(field, builder, 1);
        remote.SetProcess(false);
        waitFrames = 0;
    }

    void StepPc(int n)
    {
        for (int i = 0; i < n; i++)
        {
            pc.Input2 = Vector2.Zero;
            pc.JumpHeld = false;
            stepPlayer.Invoke(pc, new object[] { (double)Dt });
        }
    }

    void CallPlaceAtAddUser(System.Numerics.Vector3 ms2Pos, float rotZ = 180f)
    {
        selfAddAtField.SetValue(live, (ms2Pos, rotZ, 0));
        placeAtAddUser.Invoke(live, new object[] { pc });
    }

    void Expect(bool ok, string msg)
    {
        if (!ok) fails.Add(msg);
    }

    public override void _PhysicsProcess(double delta)
    {
        waitFrames++;
        if (waitFrames < 3) return;
        try
        {
            if (phase == 0)
            {
                // 1. Real 02000208_IN (Humblis's Hideout): pre-bind fall onto steel stairs, then PlaceAtAddUser
                pc.GlobalPosition = new Vector3(374, 1955, 0);
                StepPc(60);
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y - 1766f) < 5f,
                    $"02000208 pre-bind expected grounded on stair (~1766), got y={pc.GlobalPosition.Y:0.#} grounded={pc.Grounded}");
                ulong preOwner = (ulong)hitOwnerField.GetValue(pc);
                Expect(preOwner != 0, "02000208 pre-bind expected non-zero hitOwner");

                // 1a. Server packet position <374, 0, 1975> -> SpawnPoint returns (374, 2000, 0) -> must fall back to ~1766
                CallPlaceAtAddUser(new System.Numerics.Vector3(374, 0, 1975));
                float placedY = pc.GlobalPosition.Y;
                Expect(Mathf.Abs(placedY - 2000f) < 1f,
                    $"02000208 server add expected raised spawn 2000 (stair overlap), got {placedY:0.#}");
                Expect(!pc.Grounded, "02000208 PlaceAtAddUser must clear Grounded");
                StepPc(60);
                GD.Print($"spawn entry fall: 02000208 server <374,0,1975> placed y={placedY:0.#} -> landed y={pc.GlobalPosition.Y:0.#} grounded={pc.Grounded} state={pc.State}");
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y - 1766f) < 5f,
                    $"02000208 server add stayed at y={pc.GlobalPosition.Y:0.#} (grounded={pc.Grounded}), want ~1766");

                // 1b. Retail packet position <374, 0, 1950> -> SpawnPoint returns (374, 1975, 0) -> must fall back to ~1766
                CallPlaceAtAddUser(new System.Numerics.Vector3(374, 0, 1950));
                float retailPlacedY = pc.GlobalPosition.Y;
                Expect(Mathf.Abs(retailPlacedY - 1975f) < 1f,
                    $"02000208 retail add expected raised spawn 1975 (stair overlap), got {retailPlacedY:0.#}");
                StepPc(60);
                GD.Print($"spawn entry fall: 02000208 retail <374,0,1950> placed y={retailPlacedY:0.#} -> landed y={pc.GlobalPosition.Y:0.#} grounded={pc.Grounded} state={pc.State}");
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y - 1766f) < 5f,
                    $"02000208 retail add stayed at y={pc.GlobalPosition.Y:0.#} (grounded={pc.Grounded}), want ~1766");

                phase = 1;
                SetupStageForMap(SweptCases[0].XBlock);
                return;
            }
            if (phase >= 1 && phase <= SweptCases.Length)
            {
                var c = SweptCases[phase - 1];
                pc.GlobalPosition = new Vector3(c.Ms2Pos.X, c.Ms2Pos.Z + 5f, -c.Ms2Pos.Y);
                StepPc(75);
                Expect(pc.Grounded, $"{c.XBlock} {c.Label} pre-bind expected grounded, got y={pc.GlobalPosition.Y:0.#}");
                float floorY = pc.GlobalPosition.Y;
                CallPlaceAtAddUser(c.Ms2Pos);
                float placedY = pc.GlobalPosition.Y;
                StepPc(75);
                GD.Print($"spawn entry fall: {c.XBlock} {c.Label} <{c.Ms2Pos.X:0},{c.Ms2Pos.Y:0},{c.Ms2Pos.Z:0}> placed y={placedY:0.#} -> landed y={pc.GlobalPosition.Y:0.#} (floor {floorY:0.#})");
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y - floorY) < c.Tolerance,
                    $"{c.XBlock} {c.Label} stayed at y={pc.GlobalPosition.Y:0.#} (grounded={pc.Grounded}), want floor {floorY:0.#}");

                phase++;
                if (phase <= SweptCases.Length) SetupStageForMap(SweptCases[phase - 1].XBlock);
                else SetupStageForMap(BlindZoneCases[0].XBlock);
                return;
            }
            if (phase > SweptCases.Length && phase <= SweptCases.Length + BlindZoneCases.Length)
            {
                var b = BlindZoneCases[phase - SweptCases.Length - 1];
                // Pre-bind arrival sits at Ms2Pos.Z + 5 (like FieldContents.Arrive), which is under the walkway on 02000166_bf
                pc.GlobalPosition = new Vector3(b.Ms2Pos.X, b.Ms2Pos.Z + 5f, -b.Ms2Pos.Y);
                StepPc(10);
                CallPlaceAtAddUser(b.Ms2Pos);
                float placedY = pc.GlobalPosition.Y;
                Expect(Mathf.Abs(placedY - b.WantSpawnY) < 1.5f,
                    $"{b.XBlock} {b.Label} SpawnPoint gave y={placedY:0.##}, want {b.WantSpawnY:0.##} (must hit near/coplanar mesh floor)");
                if (b.WantLandY is { } wantLand)
                {
                    StepPc(40);
                    GD.Print($"spawn entry fall: {b.XBlock} {b.Label} <{b.Ms2Pos.X:0},{b.Ms2Pos.Y:0},{b.Ms2Pos.Z:0}> placed y={placedY:0.##} -> landed y={pc.GlobalPosition.Y:0.##} grounded={pc.Grounded}");
                    Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y - wantLand) < 3f,
                        $"{b.XBlock} {b.Label} landed y={pc.GlobalPosition.Y:0.##} grounded={pc.Grounded}, want ~{wantLand:0.##}");
                }
                else
                {
                    GD.Print($"spawn entry fall: {b.XBlock} {b.Label} <{b.Ms2Pos.X:0},{b.Ms2Pos.Y:0},{b.Ms2Pos.Z:0}> placed y={placedY:0.##} (want {b.WantSpawnY:0.##})");
                }

                phase++;
                int bi = phase - SweptCases.Length - 1;
                if (bi < BlindZoneCases.Length) SetupStageForMap(BlindZoneCases[bi].XBlock);
                else SetupSyntheticStage();
                return;
            }
            if (phase == SweptCases.Length + BlindZoneCases.Length + 1)
            {
                // 3. All CPhysXHelper::CheckCapsuleOverlap ports use 0x289 (water group 8 excluded; group 0 solid blocks)
                var overWater = remote.SpawnPoint(new Vector3(2000, 200, 0));
                var overSolid = remote.SpawnPoint(new Vector3(3000, 200, 0));
                GD.Print($"spawn entry fall: water overlap snap y={overWater.Y:0.#} (want 25), solid overlap snap y={overSolid.Y:0.#} (want 225)");
                Expect(Mathf.Abs(overWater.Y - 25f) < 1f, $"SpawnPoint over group-8 water volume gave y={overWater.Y:0.#}, want 25 (0x289 excludes water)");
                Expect(Mathf.Abs(overSolid.Y - 225f) < 1f, $"SpawnPoint over group-0 solid volume gave y={overSolid.Y:0.#}, want 225");

                // 3a. ConcavePolygonShape3D blind-zone & coplanar checks (d = 0, 2, 6.25, 9.9, >200, and face strictly above at +0.03)
                var meshCoplanar = remote.SpawnPoint(new Vector3(4000, 2675f, 0));
                var meshD2 = remote.SpawnPoint(new Vector3(4000, 2677f, 0));
                var meshD6 = remote.SpawnPoint(new Vector3(4000, 2681.25f, 0));
                var meshD99 = remote.SpawnPoint(new Vector3(4000, 2684.9f, 0));
                var meshStage2 = remote.SpawnPoint(new Vector3(4000, 2880f, 0));
                var meshAbove03 = remote.SpawnPoint(new Vector3(4000, 2674.97f, 0));
                GD.Print($"spawn entry fall: mesh snap d=0:{meshCoplanar.Y:0.##} d=2:{meshD2.Y:0.##} d=6.25:{meshD6.Y:0.##} d=9.9:{meshD99.Y:0.##} stage2:{meshStage2.Y:0.##} above+0.03:{meshAbove03.Y:0.##}");
                Expect(Mathf.Abs(meshCoplanar.Y - 2725f) < 0.5f, $"coplanar mesh snap y={meshCoplanar.Y:0.##}, want 2725");
                Expect(Mathf.Abs(meshD2.Y - 2725f) < 0.5f, $"d=2 mesh snap y={meshD2.Y:0.##}, want 2725");
                Expect(Mathf.Abs(meshD6.Y - 2725f) < 0.5f, $"d=6.25 mesh snap y={meshD6.Y:0.##}, want 2725");
                Expect(Mathf.Abs(meshD99.Y - 2725f) < 0.5f, $"d=9.9 mesh snap y={meshD99.Y:0.##}, want 2725");
                Expect(Mathf.Abs(meshStage2.Y - 2725f) < 0.5f, $"stage-2 mesh snap (d=205) y={meshStage2.Y:0.##}, want 2725");
                Expect(Mathf.Abs(meshAbove03.Y - 1675f) < 0.5f, $"face +0.03 above origin must not snap up (got y={meshAbove03.Y:0.##}, want 1675)");

                // 3b. HudScene.CoupleCast CouplePlaceProbe.CapsuleOverlaps (0x289) and EntityBelow (coplanar mesh over void)
                var probeType = typeof(HudScene).GetNestedType("CouplePlaceProbe", BindingFlags.NonPublic);
                Expect(probeType != null, "CouplePlaceProbe nested type found");
                if (probeType != null)
                {
                    var probe = (ICouplePlaceProbe)Activator.CreateInstance(probeType, GetWorld3D().DirectSpaceState);
                    bool waterOv = probe.CapsuleOverlaps(new System.Numerics.Vector3(2000, 0, 25));
                    bool solidOv = probe.CapsuleOverlaps(new System.Numerics.Vector3(3000, 0, 25));
                    bool belowCoplanar = probe.EntityBelow(new System.Numerics.Vector3(5000, 0, 2700), out bool unblockedFlag);
                    bool belowBlocked = probe.EntityBelow(new System.Numerics.Vector3(6000, 0, 2700), out bool blockedFlag);
                    GD.Print($"spawn entry fall: CouplePlaceProbe water={waterOv} (want False), solid={solidOv} (want True), belowCoplanarMesh={belowCoplanar}/blocked={unblockedFlag} (want True/False), belowBlockedMesh={belowBlocked}/blocked={blockedFlag} (want True/True)");
                    Expect(!waterOv, "CouplePlaceProbe.CapsuleOverlaps must ignore group-8 water (0x289)");
                    Expect(solidOv, "CouplePlaceProbe.CapsuleOverlaps must detect group-0 solid (0x289)");
                    Expect(belowCoplanar && !unblockedFlag, "CouplePlaceProbe.EntityBelow must hit coplanar ConcavePolygonShape3D floor with blocked=False");
                    Expect(belowBlocked && blockedFlag, "CouplePlaceProbe.EntityBelow must report blocked=True on a CoupleBlocked-tagged coplanar mesh");
                }

                // 3c. Player.StartGlide uses CheckCapsuleOverlap (0x289, no +2 offset), while Player.Overlaps stays 0x389
                var glideRow = new GlideData { Id = 1, HeightLimit = 400 };
                pc.GlobalPosition = new Vector3(2000, 25, 0);
                bool overlaps389InWater = (bool)overlapsMethod.Invoke(pc, new object[] { pc.GlobalPosition });
                bool glideInWater = pc.StartGlide(1, 1, glideRow);
                GD.Print($"spawn entry fall: StartGlide in group-8 water={glideInWater} (want True), Overlaps(0x389)={overlaps389InWater} (want True)");
                Expect(overlaps389InWater, "Player.Overlaps (GameObjectController::IsCapsuleOverlapping) must stay 0x389 and see group-8 water");
                Expect(glideInWater && pc.State == Player.MoveState.Glide, "StartGlide must ignore group-8 water (CheckCapsuleOverlap 0x289)");
                pc.ResetMotion();

                pc.GlobalPosition = new Vector3(3000, 25, 0);
                bool glideInSolid = pc.StartGlide(1, 1, glideRow);
                GD.Print($"spawn entry fall: StartGlide in group-0 solid={glideInSolid} (want False)");
                Expect(!glideInSolid && pc.State == Player.MoveState.Idle, "StartGlide must refuse overlap with group-0 solid");

                // 4. PlayerRide.RideOn from Crawl exits Crawl without wiping fallMarked or carry/hitBreakable
                pc.GlobalPosition = new Vector3(0, 5, 0);
                pc.ResetMotion();
                StepPc(20);
                Expect(pc.Grounded, "synth floor expected grounded before Crawl -> RideOn");
                bool crawled = (bool)takeCrawlMethod.Invoke(pc, null);
                Expect(crawled && pc.State == Player.MoveState.Crawl, $"expected Crawl before RideOn, got {pc.State}");
                fallMarkedField.SetValue(pc, true);
                hitBreakableField.SetValue(pc, "platform_1");
                var carry = (PlatformCarry)carryField.GetValue(pc);
                carry.Anchor("platform_1", new Vec3(10, 20, 30));
                Expect(rideId != 0, "found a mount row for RideOn check");
                if (rideId != 0)
                {
                    var mount = Mount.Load(packs, builder, rideId);
                    pc.RideOn(mount);
                    bool footMarked = (bool)footFallMarkedField.GetValue(pc);
                    string keptBreakable = (string)hitBreakableField.GetValue(pc);
                    string keptCarry = carry.Id;
                    GD.Print($"spawn entry fall: RideOn from Crawl footFallMarked={footMarked}, hitBreakable={keptBreakable}, carry={keptCarry}");
                    Expect(footMarked, "RideOn from Crawl must keep fallMarked for MountSyncBegin (footFallMarked)");
                    Expect(keptBreakable == "platform_1", $"RideOn from Crawl must keep hitBreakable (got {keptBreakable ?? "null"})");
                    Expect(keptCarry == "platform_1", $"RideOn from Crawl must keep moving-platform carry (got {keptCarry ?? "null"})");
                    pc.RideOff();
                    bool restoredMarked = (bool)fallMarkedField.GetValue(pc);
                    Expect(restoredMarked, "RideOff after RideOn from Crawl must restore fallMarked via MountSyncEnd");
                }

                // 5. ResetMotion clears Grounded, hitOwner, hitBreakable and lets mid-air placement fall immediately
                pc.GlobalPosition = new Vector3(0, 5, 0);
                pc.ResetMotion();
                StepPc(20);
                Expect(pc.Grounded && (ulong)hitOwnerField.GetValue(pc) != 0, "synth floor expected grounded before ResetMotion");
                hitBreakableField.SetValue(pc, "dummy_breakable");
                pc.GlobalPosition = new Vector3(0, 250, 0);
                pc.ResetMotion();
                Expect(!pc.Grounded, "ResetMotion must clear Grounded");
                Expect((ulong)hitOwnerField.GetValue(pc) == 0, "ResetMotion must clear hitOwner");
                Expect(hitBreakableField.GetValue(pc) == null, "ResetMotion must clear hitBreakable");
                StepPc(40);
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y) < 3f, $"after ResetMotion at y=250 expected landing ~0, got y={pc.GlobalPosition.Y:0.#}");

                // 6. Same-field UserMoveByPortal into mid-air from grounded state stays in Fall on frame 1 (does not Land in air)
                pc.ServerMoveByPortal(new Vector3(0, 0, 250), 0f);
                StepPc(1); // StateSync runs UserMoveByPortal at end of this step -> enters MoveState.Fall at y=250
                Expect(pc.State == Player.MoveState.Fall && !pc.Grounded,
                    $"after UserMoveByPortal into air expected Fall & !Grounded, got state={pc.State} grounded={pc.Grounded}");
                StepPc(1); // frame 1 in air: must stay in Fall (not Land in mid-air) and drop under gravity
                Expect(pc.State == Player.MoveState.Fall && pc.GlobalPosition.Y < 250f,
                    $"frame 1 after portal warp into air expected Fall & descending, got state={pc.State} y={pc.GlobalPosition.Y:0.#}");
                StepPc(45);
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y) < 3f,
                    $"portal warp from y=250 expected landing ~0, got y={pc.GlobalPosition.Y:0.#} grounded={pc.Grounded}");
                GD.Print($"spawn entry fall: portal warp into air stayed Fall on frame 1 and landed y={pc.GlobalPosition.Y:0.#}");

                Done(null);
            }
        }
        catch (Exception ex)
        {
            Done($"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    void Done(string fail)
    {
        if (fail != null) fails.Add(fail);
        SetPhysicsProcess(false);
        ClearStage();
        bool ok = fails.Count == 0;
        GD.Print($"spawn entry fall: {(ok ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
