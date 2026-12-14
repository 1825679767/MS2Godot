using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_fixed_z.tscn) of the own pc's fixed Z rotation, PCBase::vfunc_21 (@0x14166bb60,
/// pcbase.cpp:930-936): with a fixed Z rotation on the own buff list (TryGetFixedZRotation, not 0)
/// - a facing set at once (vfunc_21 with SetTargetYaw, the local camera mode's and the trigger's) faces the fixed rotation and
///   keeps its own target yaw;
/// - the per-frame turn toward the target yaw (PCBase::TurnTowardTargetYaw @0x14166d630, pcbase.cpp:1390-1416, from
///   PCBase::vfunc_68) keeps facing the fixed rotation, frame after frame;
/// - once the rotation is gone the pc turns from it toward its target yaw at the turn speed, not at once;
/// - a facing already at its target yaw is not given to vfunc_21 (TurnTowardTargetYaw returns first), so it stays.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerFixedZCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    int frames;
    float fixedZ;
    const float Dt = 1f / 60;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(sb);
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
        pc.GlobalPosition = new Vector3(0, 5, 0);
        Player.OwnFixedZRotation = () => fixedZ;
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    static float Off(float a, float b) => Mathf.Abs(Mathf.Wrap(a - b, -180f, 180f));

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { Run(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Player.OwnFixedZRotation = () => 0f;
        SetProcess(false);
        GD.Print($"player fixed z: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        Steps(30);
        // no fixed rotation: the facing turns to the target yaw
        pc.FaceRotZ(0f);
        pc.TurnToRotZ(30f);
        Steps(60);
        Expect(Off(pc.FacingRotZ, 30f) < 0.5f, $"no fixed rotation: facing {pc.FacingRotZ}, want 30");

        // a fixed rotation of 90: a facing given at once takes it, the target yaw keeps its own
        fixedZ = 90f;
        pc.FaceRotZ(-120f);
        Expect(Off(pc.FacingRotZ, 90f) < 0.5f, $"fixed 90, FaceRotZ(-120): facing {pc.FacingRotZ}, want 90");
        Expect(Off(pc.TargetRotZ, -120f) < 0.01f, $"fixed 90, FaceRotZ(-120): target yaw {pc.TargetRotZ}, want -120");
        pc.SetRotZ(10f);
        Expect(Off(pc.FacingRotZ, 90f) < 0.5f, $"fixed 90, SetRotZ(10): facing {pc.FacingRotZ}, want 90");
        pc.Face(new Vector3(-1, 0, 0));
        Expect(Off(pc.FacingRotZ, 90f) < 0.5f, $"fixed 90, Face(-x): facing {pc.FacingRotZ}, want 90");

        // the per-frame turn keeps facing it
        pc.TurnToRotZ(-60f);
        for (int i = 0; i < 6; i++)
        {
            Steps(10);
            Expect(Off(pc.FacingRotZ, 90f) < 0.5f, $"fixed 90, turning to -60, frame {10 * (i + 1)}: facing {pc.FacingRotZ}, want 90");
        }

        // gone: the pc turns from 90 toward -60 at the turn speed
        fixedZ = 0f;
        Steps(1);
        float one = pc.FacingRotZ;
        float stepDeg = MoveConfig.TurnSpeedDeg * Dt;
        Expect(Off(one, 90f) > 0.01f && Off(one, 90f) <= stepDeg + 0.5f, $"fixed gone, 1 frame: facing {one}, want one turn step ({stepDeg}) from 90");
        Steps(240);
        Expect(Off(pc.FacingRotZ, -60f) < 0.5f, $"fixed gone, 240 frames: facing {pc.FacingRotZ}, want -60");

        // at its target yaw already: TurnTowardTargetYaw returns before vfunc_21, the facing stays
        fixedZ = 45f;
        Steps(30);
        Expect(Off(pc.FacingRotZ, -60f) < 0.5f, $"fixed 45 at the target yaw: facing {pc.FacingRotZ}, want -60 (no vfunc_21)");
        fixedZ = 0f;
    }
}
