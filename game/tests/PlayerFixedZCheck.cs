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
/// - a facing already at its target yaw is not given to vfunc_21 (TurnTowardTargetYaw returns first), so it stays;
/// - the states that face at once (ladder/climb, hold, grab, couple, trigger follow, hold seat, furniture seat) take it too,
///   the seats with their whole rotation's x and y angles kept.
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

        DirectStates();
    }

    object Call(string name, params object[] args) =>
        typeof(Player).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pc, args);

    void Set(string name, object value) =>
        typeof(Player).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(pc, value);

    T Get<T>(string name) => (T)typeof(Player).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pc);

    void ExpectFixed(string what)
    {
        float yaw = Get<float>("yawDeg");   // the facing vfunc_21 set; the visual takes it on the next frame
        Expect(Off(yaw, 90f) < 0.5f, $"fixed 90, {what}: facing {yaw}, want 90");
        Expect(Off(pc.TargetRotZ, -45f) < 0.01f, $"fixed 90, {what}: target yaw {pc.TargetRotZ}, want -45");
    }

    /// <summary>The states that set the facing at once (vfunc_21 with SetTargetYaw or SetRotationAndTargetYaw): the
    /// ladder/climb wall facing (stateladder.cpp:178, pc.cpp:3877), the hold, grab and couple exits (stateholddata.cpp:193,
    /// statedatagrabtarget.cpp:114, statecoupleemotion.cpp:478), the trigger follow (stateemotionidle.cpp:538), the hold
    /// seat (stateholddata.cpp:237) and the furniture seat (stateusefurnituredata.cpp:274), whose whole rotation keeps
    /// its x and y angles and takes the fixed z.</summary>
    void DirectStates()
    {
        fixedZ = 90f;
        // MS2 rotation z -45 = godot direction (sin -45, 0, cos -45)
        Call("FaceNow", new Vector3(Mathf.Sin(Mathf.DegToRad(-45f)), 0, Mathf.Cos(Mathf.DegToRad(-45f))));
        ExpectFixed("climb FaceNow");
        Set("holdEntryYaw", -45f); Call("HoldExit"); ExpectFixed("hold exit");
        Set("grabEntryYaw", -45f); Call("GrabExit"); ExpectFixed("grab exit");
        Set("coupleSavedRotZ", -45f); Call("CoupleExit", Player.MoveState.CoupleEmotion); ExpectFixed("couple exit into 0x96");

        var savedFind = pc.FindNpc;
        pc.FindNpc = id => (new System.Numerics.Vector3(0, 0, 5), -45f, (short)0);
        Set("followNpc", 1);
        Call("TriggerFollowNpcUpdate");
        ExpectFixed("trigger follow npc");
        pc.FindNpc = savedFind;

        // hold seat: x 10 degrees, z -45 (vfunc_21's angles over -57.2957764)
        var (r0, r1, r2) = Ms2.Net.Replay.RemotePcStates.FromEulerXYZ(new System.Numerics.Vector3(10f, 0f, -45f) / -57.2957764f);
        Call("HoldPlace", new System.Numerics.Vector3(0, 0, 5), -45f, r0, r1, r2);
        ExpectFixed("hold seat");
        var q = Get<Quaternion>("nodeTurnRotation");
        var gm = new Basis(new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(0, -1, 0));   // godot -> MS2
        var m = gm * new Basis(q) * gm.Transposed();
        var row0 = new System.Numerics.Vector3(m.X.X, m.Y.X, m.Z.X);
        var row1 = new System.Numerics.Vector3(m.X.Y, m.Y.Y, m.Z.Y);
        var row2 = new System.Numerics.Vector3(m.X.Z, m.Y.Z, m.Z.Z);
        Ms2.Net.Replay.RemotePcStates.EulerXYZ(row0, row1, row2, out var held);
        held *= -57.2957764f;
        Expect(Off(held.Z, 90f) < 0.5f && Off(held.X, 10f) < 0.5f, $"fixed 90, hold seat body rotation: angles {held}, want x 10, z 90");
        Set("nodeTurn", false);

        // furniture seat: x 10 degrees, yaw -45
        var pose = Ms2.Ui.UseFurnitureState.ComputeBonePose(System.Numerics.Vector3.Zero, -45f, System.Numerics.Vector3.Zero, new System.Numerics.Vector3(10f, 0f, 0f));
        Call("FaceFurniture", pose);
        Expect(Off(pose.EulerDeg.Z, -45f) < 0.5f, $"furniture pose yaw {pose.EulerDeg.Z}, want -45");
        Expect(Off(Get<float>("yawDeg"), 90f) < 0.5f, $"fixed 90, furniture seat: facing {Get<float>("yawDeg")}, want 90");
        Expect(Off(pc.TargetRotZ, pose.EulerDeg.Z) < 0.01f, $"fixed 90, furniture seat: target yaw {pc.TargetRotZ}, want {pose.EulerDeg.Z}");
        var b = new Basis(pc.Visual.Quaternion);   // columns = MS2 X, Z, -Y in godot axes (Player.Ms2Rotation)
        var seat = new System.Numerics.Matrix4x4(
            b.X.X, -b.X.Z, b.X.Y, 0,
            -b.Z.X, b.Z.Z, -b.Z.Y, 0,
            b.Y.X, -b.Y.Z, b.Y.Y, 0,
            0, 0, 0, 1);
        var e = Ms2.Ui.UseFurnitureState.EulerXyzDeg(seat);
        Expect(Off(e.Z, 90f) < 0.5f && Off(e.X, pose.EulerDeg.X) < 0.5f && Off(e.Y, pose.EulerDeg.Y) < 0.5f,
            $"fixed 90, furniture seat body rotation: angles {e}, want ({pose.EulerDeg.X}, {pose.EulerDeg.Y}, 90)");
        pc.Visual.Quaternion = Quaternion.Identity;
        fixedZ = 0f;
    }
}
