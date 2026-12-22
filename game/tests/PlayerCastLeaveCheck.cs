using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_cast_leave.tscn): a state the server or a key puts the own pc in while its cast runs ends
/// the cast. The client's vfunc_59 leaves StateSkill with its vfunc_5 (stateskill.cpp:502-571), whatever the next state is:
/// - the hold (0x20), the trigger emotion (0x35), the npc follow (0x46), the wedding emotion (0x47) and the portal warp
///   (vfunc_59(5), mypc.cpp:2747-2748) leave no cast sequence, held key or attached actor behind, and the state id is theirs;
/// - so do the climb skill (vfunc_59(0x1d), stateskill.cpp:2055-2059) and the climb after a ride-off (mypc.cpp:3522-3528);
/// - a dead pc refuses each of them, and the same state again without force is refused: the cast then stays as it was.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerCastLeaveCheck : Node3D
{
    const string CastSequence = "Thief_Hold_Attack_01_A";
    const int Target = 4711;
    // the climb wall: a column of cubes whose face is 75 before the pc's place, out of the other ways' reach
    static readonly Vector3 WallAt = new(900, 0, -150);
    const int WallCubes = 4;
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    int frames;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var ground = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(ground);
        for (int i = 0; i < WallCubes; i++)
        {
            var cube = new StaticBody3D { Position = WallAt + new Vector3(0, (i + 0.5f) * MoveConfig.CubeSize, 0) };
            cube.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One * MoveConfig.CubeSize } });
            AddChild(cube);
        }
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.Live = true;
        pc.BoundsMin = new Vector3(-2000, -2000, -1000);
        pc.BoundsMax = new Vector3(2000, 2000, 1000);
        pc.FindNpc = id => id == Target ? (new System.Numerics.Vector3(100, 0, 0), 0f, (short)0) : null;
        pc.HoldLookup = (id, node) => new HoldTarget { Kind = HoldKind.Npc, NpcId = 23000001, HasNode = true, NodePosition = new System.Numerics.Vector3(100, 0, 0) };
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { 1.0 / 60 }); pc.Anim.Advance(1.0 / 60); }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { Leaves(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        SetProcess(false);
        GD.Print($"player cast leave: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Cast(string what)
    {
        Expect(pc.PlaySkillSequence(CastSequence, 1, default, pc.FacingRotZ), $"{what}: the cast did not play");
        Steps(2);
        Expect(pc.SkillSequence != null && pc.ClientStateId == 0x10, $"{what}: no cast runs, state {pc.ClientStateId:x}");
    }

    void Leaves()
    {
        var emotion = new TriggerEmotionData(new[] { "Emotion_Hello_A" }, 0, 0, 0, false);
        var wedding = new WeddingEmotionPayload(false, 0, "Emotion_Hello_A", false, true, 60000, false);
        var ways = new (string Name, int State, Action Enter, bool SameStateKeeps)[]
        {
            ("hold", 0x20, () => pc.HoldOn(Target, "Dummy"), false),
            ("trigger emotion", 0x35, () => pc.EnterTriggerEmotion(emotion), true),
            ("npc follow", 0x46, () => pc.EnterTriggerFollowNpc(Target), true),
            ("wedding emotion", 0x47, () => pc.EnterWeddingEmotion(wedding, null), true),
        };
        foreach (var (name, state, enter, sameStateKeeps) in ways)
        {
            Reset();
            Cast(name);
            pc.DeadFlag = true;
            enter();
            Expect(pc.SkillSequence != null, $"{name}: refused for a dead pc, yet the cast ended");
            pc.DeadFlag = false;
            enter();
            Expect(pc.SkillSequence == null && pc.SkillAttachId == 0, $"{name}: the cast still runs ({pc.SkillSequence})");
            Expect(pc.ClientStateId == state, $"{name}: state {pc.ClientStateId:x}, want {state:x}");
            Steps(2);
            Expect(pc.SkillSequence == null && pc.ClientStateId == state, $"{name}: two frames later state {pc.ClientStateId:x}, cast {pc.SkillSequence}");
            if (!sameStateKeeps) continue;
            var before = pc.CurrentAnim;
            enter();
            Expect(pc.ClientStateId == state && pc.CurrentAnim == before, $"{name}: the same state again: state {pc.ClientStateId:x}, {pc.CurrentAnim}");
        }

        Reset();
        Cast("portal warp");
        int warps = pc.PortalWarps;
        pc.ServerMoveByPortal(new Vector3(600, 0, 300), 90f, true);
        Expect(pc.SkillSequence != null, "portal warp: the packet alone moved nothing yet, but the cast ended");
        Steps(1);
        Expect(pc.PortalWarps == warps + 1, "portal warp: not applied");
        Expect(pc.SkillSequence == null && pc.ClientStateId != 0x10, $"portal warp: the cast still runs ({pc.SkillSequence}), state {pc.ClientStateId:x}");
        Steps(60);
        Expect(pc.ClientStateId == 1, $"portal warp: state {pc.ClientStateId:x} a second later, want idle");

        var climbs = new (string Name, Func<bool> Enter)[]
        {
            ("climb skill", () => pc.StartClimbSkill()),
            ("climb after a ride-off", pc.TryAutoClimbAfterRideOff),
        };
        foreach (var (name, enter) in climbs)
        {
            pc.Cubes = new CubeGrid();
            Reset();
            for (int i = 0; i < WallCubes; i++)
            {
                var ms2 = CubeGrid.Ms2(WallAt + new Vector3(0, i * MoveConfig.CubeSize, 0));
                pc.Cubes.Cells.AddMapCube(CubeGrid.Key(ms2), new System.Numerics.Vector3(ms2.X, ms2.Y, ms2.Z));
            }
            pc.GlobalPosition = WallAt + new Vector3(0, 5, 110);
            pc.SetRotZ(180);
            Cast(name);
            pc.DeadFlag = true;
            Expect(!enter() && pc.SkillSequence != null, $"{name}: refused for a dead pc, yet the cast ended");
            pc.DeadFlag = false;
            Expect(enter(), $"{name}: no wall to climb");
            Expect(pc.SkillSequence == null && pc.ClientStateId == 0x1d, $"{name}: the cast still runs ({pc.SkillSequence}), state {pc.ClientStateId:x}");
            Steps(2);
            Expect(pc.SkillSequence == null && pc.ClientStateId == 0x1d, $"{name}: two frames later state {pc.ClientStateId:x}, cast {pc.SkillSequence}");
        }
    }

    /// <summary>Back to idle on the ground, out of the way's state.</summary>
    void Reset()
    {
        typeof(Player).GetMethod("Enter", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pc, new object[] { Player.MoveState.Idle });
        pc.CancelSkillSequence();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        Steps(30);
        Expect(pc.ClientStateId == 1, $"reset: state {pc.ClientStateId:x}");
    }
}
