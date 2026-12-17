using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/spawn_entry_fall.tscn, game data) for GitHub issue #200 and the spawn/entry fall family:
/// - Real map 02000208_IN (Humblis's Hideout): when the pre-bind Player has already fallen onto the steel stairs
///   (Grounded == true, hitOwner != 0) before FieldAddUser arrives, LiveSession.PlaceAtAddUser with both the server's
///   (374, 0, 1975) and retail's (374, 0, 1950) keeps the raised point (CheckCapsuleOverlap hits the adjacent stair
///   step), resets the stale ground contact (GameObjectController ctor m_nCollisionFlags = 0, empty hit report,
///   scenestategame.cpp:11119, pcbase.cpp:914-916), and lets the body fall immediately back onto the stairs (Y ~ 1766)
///   instead of freezing in mid-air at Y = 2000 / 1975.
/// - Sample of other elevated + capsule-overlapped entries from the whole-list sweep (02000035_in SpawnPointPC0,
///   02000371_bf Portal_entrance_PlayerFall100): none stays frozen in mid-air after PlaceAtAddUser.
/// - RemoteLayer.SpawnPoint capsule overlap uses 0x289 (CPhysXHelper::CheckCapsuleOverlap @0x14168a770,
///   physxhelper.cpp:554): a group-8 water volume does not block the snap down to a water surface, while group-0 solids do.
/// - Same-field UserMoveByPortal from a grounded state into mid-air clears pre-warp ground contact so frame 1 stays in
///   MoveState.Fall (does not enter MoveState.Land in mid-air) and falls to the floor.
/// - Player.ResetMotion clears Grounded, hitOwner and breakable marker state cleanly.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SpawnEntryFallCheck : Node3D
{
    readonly List<string> fails = new();
    PackSet packs;
    ModelBuilder builder;
    FlatLibrary flats;
    AssetIndex assets;
    MethodInfo stepPlayer;
    MethodInfo placeAtAddUser;
    FieldInfo selfAddAtField;
    FieldInfo remoteField;
    FieldInfo hitOwnerField;
    FieldInfo hitBreakableField;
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
        selfAddAtField = typeof(LiveSession).GetField("selfAddAt", BindingFlags.Instance | BindingFlags.NonPublic);
        remoteField = typeof(LiveSession).GetField("remote", BindingFlags.Instance | BindingFlags.NonPublic);
        hitOwnerField = typeof(Player).GetField("hitOwner", BindingFlags.Instance | BindingFlags.NonPublic);
        hitBreakableField = typeof(Player).GetField("hitBreakable", BindingFlags.Instance | BindingFlags.NonPublic);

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
                SetupStageForMap("02000035_in");
                return;
            }
            if (phase == 1)
            {
                // 2. Elevated + stair-overlapped SpawnPointPC0 in 02000035_in (-450, 75, 900) above floor ~700
                pc.GlobalPosition = new Vector3(-450, 905, -75);
                StepPc(60);
                Expect(pc.Grounded, $"02000035 pre-bind expected grounded, got y={pc.GlobalPosition.Y:0.#}");
                float floorY = pc.GlobalPosition.Y;
                CallPlaceAtAddUser(new System.Numerics.Vector3(-450, 75, 900));
                float placedY = pc.GlobalPosition.Y;
                StepPc(60);
                GD.Print($"spawn entry fall: 02000035 spawn <-450,75,900> placed y={placedY:0.#} -> landed y={pc.GlobalPosition.Y:0.#} (floor {floorY:0.#})");
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y - floorY) < 5f,
                    $"02000035 spawn stayed at y={pc.GlobalPosition.Y:0.#}, want floor {floorY:0.#}");

                phase = 2;
                SetupStageForMap("02000371_bf");
                return;
            }
            if (phase == 2)
            {
                // 3. Elevated + overlapped portal 100 in 02000371_bf (600, -1000, 2800) above floor ~2700
                pc.GlobalPosition = new Vector3(600, 2805, 1000);
                StepPc(60);
                Expect(pc.Grounded, $"02000371 pre-bind expected grounded, got y={pc.GlobalPosition.Y:0.#}");
                float floorY = pc.GlobalPosition.Y;
                CallPlaceAtAddUser(new System.Numerics.Vector3(600, -1000, 2800));
                float placedY = pc.GlobalPosition.Y;
                StepPc(60);
                GD.Print($"spawn entry fall: 02000371 portal100 <600,-1000,2800> placed y={placedY:0.#} -> landed y={pc.GlobalPosition.Y:0.#} (floor {floorY:0.#})");
                Expect(pc.Grounded && Mathf.Abs(pc.GlobalPosition.Y - floorY) < 5f,
                    $"02000371 portal100 stayed at y={pc.GlobalPosition.Y:0.#}, want floor {floorY:0.#}");

                phase = 3;
                SetupSyntheticStage();
                return;
            }
            if (phase == 3)
            {
                // 4. RemoteLayer.SpawnPoint mask 0x289 (water group 8 does not block capsule overlap; group 0 solid does)
                var overWater = remote.SpawnPoint(new Vector3(2000, 200, 0));
                var overSolid = remote.SpawnPoint(new Vector3(3000, 200, 0));
                GD.Print($"spawn entry fall: water overlap snap y={overWater.Y:0.#} (want 25), solid overlap snap y={overSolid.Y:0.#} (want 225)");
                Expect(Mathf.Abs(overWater.Y - 25f) < 1f, $"SpawnPoint over group-8 water volume gave y={overWater.Y:0.#}, want 25 (0x289 excludes water)");
                Expect(Mathf.Abs(overSolid.Y - 225f) < 1f, $"SpawnPoint over group-0 solid volume gave y={overSolid.Y:0.#}, want 225");

                // 5. ResetMotion clears Grounded, hitOwner, hitBreakable and lets mid-air placement fall immediately
                pc.GlobalPosition = new Vector3(0, 5, 0);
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
