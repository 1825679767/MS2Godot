using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/diagonal_release.tscn) of the 50 ms diagonal hold (Unk_PCMove::UpdateMoveDirection,
/// unit_141682f80.cpp:454-490, Player.DiagonalHold) and the crisp diagonal release option (Experimental -> Movement,
/// <see cref="Settings.CrispDiagonalRelease"/>). The own pc runs on a flat floor holding up+right, then lets go of up; at
/// 30, 60, 144 and 400 frames a second it counts how long the move stays diagonal:
/// - option off (the original): the diagonal is kept for 50 ms (within one frame) at every rate;
/// - option on: not one frame, and the cast aim's hold (PlayerSkill reads the same timer) never starts.
/// Then it lets go of both keys one frame apart and prints the facing the pc ends with (the hold's purpose: the original ends
/// facing the diagonal). Quits 0 when every case holds, else 1.
/// </summary>
public partial class DiagonalReleaseCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    FieldInfo prevInput, diagHold;
    int frames;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(40000, 100, 40000) } });
        AddChild(sb);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-18000, -5000, -18000);
        pc.BoundsMax = new Vector3(18000, 5000, 18000);
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        step = typeof(Player).GetMethod("Step", Private);
        prevInput = typeof(Player).GetField("prevInput", Private);
        diagHold = typeof(Player).GetField("diagHold", Private);
    }

    void Steps(int n, float dt)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)dt }); pc.Anim.Advance(dt); }
    }

    public override void _Process(double delta)
    {
        if (++frames < 5) return;
        SetProcess(false);
        bool was = Settings.CrispDiagonalRelease;
        try { Run(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Settings.CrispDiagonalRelease = was;
        GD.Print($"diagonal release: {(fails.Count == 0 ? "PASS" : "FAIL " + fails.Count + "\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        foreach (bool crisp in new[] { false, true })
            foreach (int fps in new[] { 30, 60, 144, 400 })
                One(crisp, fps);
        AnalogMirrorDoesNotArm();
    }

    void Start(float dt)
    {
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        Steps((int)(0.5f / dt), dt);
        pc.Input2 = new Vector2(1, 1);
        Steps((int)(0.5f / dt), dt);
    }

    void One(bool crisp, int fps)
    {
        float dt = 1f / fps;
        Settings.CrispDiagonalRelease = crisp;
        string what = $"{(crisp ? "crisp" : "original")} {fps} fps";

        // let go of up: count the frames the move stays the diagonal
        Start(dt);
        pc.Input2 = new Vector2(1, 0);
        int held = 0;
        bool armed = false;
        for (int i = 0; i < fps; i++)
        {
            Steps(1, dt);
            if ((float)diagHold.GetValue(pc) > 0) armed = true;
            if ((Vector2)prevInput.GetValue(pc) == new Vector2(1, 1)) held++;
            else break;
        }
        float heldMs = held * dt * 1000f;
        if (crisp)
        {
            if (held != 0) fails.Add($"{what}: the diagonal stayed {held} frames ({heldMs:0.#} ms), want 0");
            if (armed) fails.Add($"{what}: the diagonal hold timer started (the cast aim would read it)");
        }
        else if (Mathf.Abs(heldMs - 50f) > dt * 1000f + 0.01f)
            fails.Add($"{what}: the diagonal stayed {held} frames ({heldMs:0.#} ms), want 50 ms within one frame");

        // let go of both keys one frame apart: the facing the pc ends with
        Start(dt);
        pc.Input2 = new Vector2(1, 0);
        Steps(1, dt);
        pc.Input2 = Vector2.Zero;
        Steps((int)(1f / dt), dt);
        float wantFacing = crisp ? 90f : 135f;
        if (Mathf.Abs(Mathf.Wrap(pc.FacingRotZ - wantFacing, -180f, 180f)) > 1f)
            fails.Add($"{what}: ending facing {pc.FacingRotZ:0.#} deg, want {wantFacing:0}");
        GD.Print($"diagonal release: {what}: diagonal kept {held} frames = {heldMs:0.#} ms; up let go one frame before right: facing {pc.FacingRotZ:0.#} deg");
    }

    /// <summary>With CrispDiagonalRelease off, a mirrored analog stick sweep across an axis ((127, 1) -> (127, -1) unit
    /// vector, identical X and negated Y) must not arm the keyboard 50 ms diagonal hold.</summary>
    void AnalogMirrorDoesNotArm()
    {
        float dt = 1f / 60f;
        Settings.CrispDiagonalRelease = false;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        Steps(30, dt);
        float len = Mathf.Sqrt(127f * 127f + 1f);
        var before = new Vector2(127f / len, 1f / len);
        var after = new Vector2(127f / len, -1f / len);
        pc.Input2 = before;
        Steps(5, dt);
        pc.Input2 = after;
        Steps(1, dt);
        float hold = (float)diagHold.GetValue(pc);
        var applied = (Vector2)prevInput.GetValue(pc);
        if (hold > 0f || applied != after)
            fails.Add($"analog mirror across axis: diagHold={hold:0.###}, applied={applied}, want 0 and {after}");
        GD.Print($"diagonal release: analog mirror across axis: diagHold={hold:0.###}, applied={applied}");
    }
}
