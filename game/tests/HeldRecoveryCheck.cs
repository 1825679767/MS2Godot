using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/held_recovery.tscn, game data) that keys held through a state that takes the body's input
/// act on the first free frame, with no new press and never before the state ends, at 30, 60, 144 and 400 fps:
/// - a server state that holds the body (a stun, <see cref="Player.ServerStateHold"/>): a move key or the jump key held
///   from before it walks or jumps on the frame the hold ends, and the body does not move while it holds.
/// - StateHit (PC::vfunc_59(0xd), statehit.cpp): with a move key or the jump key held from before the hit, the hit lasts as
///   long as with no key (the held key does not escape it: the escape reads pressed keys, statehit.cpp:179-199), and the
///   body walks or jumps one frame after it leaves the hit (StateIdle::vfunc_8 reads the held keys).
/// The keys are set every frame as MoveInput.Read reads held keys. Quits with 0 when all hold, else 1.
/// </summary>
public partial class HeldRecoveryCheck : Node3D
{
    static readonly int[] Rates = { 30, 60, 144, 400 };
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    readonly NxController.FaceGrids faceGrids = new();
    Player pc;
    Action<double> step;
    bool hold;
    int frame;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(40000, 100, 40000) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        field.AddChild(floor);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-1e6f, -1e6f, -1e6f);
        pc.BoundsMax = new Vector3(1e6f, 1e6f, 1e6f);
        pc.ServerStateHold = () => hold;
        step = (Action<double>)typeof(Player).GetMethod("Step", Private).CreateDelegate(typeof(Action<double>), pc);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frame < 5) return;
        if (frame > 5) return;
        try
        {
            foreach (int fps in Rates)
            {
                StunHold(fps, jump: false);
                StunHold(fps, jump: true);
                Hit(fps);
            }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "held recovery: ok" : $"held recovery: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    void Keys(bool move, bool jump)
    {
        pc.Input2 = move ? new Vector2(0, 1) : Vector2.Zero;
        pc.JumpHeld = jump;
    }

    // the body standing still at the origin, no key, no hold
    void Settle(float dt)
    {
        hold = false;
        pc.GlobalPosition = new Vector3(0, 1, 0);
        pc.ReactIdle();
        for (float t = 0; t < 1f; t += dt) { Keys(false, false); step(dt); }   // time for a jump to come down: the idle lets its arc run on
        if (pc.State != Player.MoveState.Idle) { pc.ReactIdle(); Keys(false, false); step(dt); }
    }

    static float Planar(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    void StunHold(int fps, bool jump)
    {
        float dt = 1f / fps;
        string what = $"{fps} fps stun, {(jump ? "jump" : "move")} held";
        Settle(dt);
        Check(pc.State == Player.MoveState.Idle, $"{what}: not idle before the hold ({pc.State})");
        var at = pc.GlobalPosition;
        hold = true;
        int frames = (int)MathF.Ceiling(0.5f * fps);
        for (int i = 0; i < frames; i++)
        {
            Keys(!jump, jump);
            step(dt);
            if (pc.State != Player.MoveState.Idle || Planar(pc.GlobalPosition, at) > 0.01f || pc.GlobalPosition.Y > at.Y + 0.5f)
            {
                fails.Add($"{what}: acted while the hold ran (frame {i}, {pc.State})");
                return;
            }
        }
        hold = false;
        Keys(!jump, jump);
        step(dt);
        var want = jump ? Player.MoveState.Jump : Player.MoveState.Walk;
        Check(pc.State == want, $"{what}: the first free frame is {pc.State}, want {want}");
        GD.Print($"held recovery: {what}: first free frame {pc.State}");
    }

    // the hit's frames until the body leaves StateHit, the keys held from before the hit; then the frames until it acts
    (int HitFrames, int ActFrames, Player.MoveState Acted) HitRun(float dt, bool move, bool jump)
    {
        Settle(dt);
        Keys(move, jump);
        if (jump) { Keys(false, false); step(dt); Keys(move, jump); }   // the jump key pressed a frame before the hit
        pc.EnterHit(new StateHitData { SpeedRate = 1f }, true);
        int hitFrames = 0, actFrames = 0;
        while (pc.State == Player.MoveState.Hit && hitFrames < 2000) { Keys(move, jump); step(dt); hitFrames++; }
        // back on the ground after a jump started before the hit could not fire: Idle (or Land) waits for the keys
        while (pc.State is Player.MoveState.Idle or Player.MoveState.Land && actFrames < 10 && (move || jump))
        { Keys(move, jump); step(dt); actFrames++; }
        return (hitFrames, actFrames, pc.State);
    }

    void Hit(int fps)
    {
        float dt = 1f / fps;
        var none = HitRun(dt, false, false);
        Check(none.HitFrames > 1 && none.HitFrames < 2000, $"{fps} fps hit: the hit lasted {none.HitFrames} frames");
        foreach (bool jump in new[] { false, true })
        {
            string what = $"{fps} fps hit, {(jump ? "jump" : "move")} held";
            var r = HitRun(dt, !jump, jump);
            // the held key neither shortens the hit nor needs a new press after it
            Check(r.HitFrames == none.HitFrames, $"{what}: the hit lasted {r.HitFrames} frames, {none.HitFrames} with no key");
            var want = jump ? Player.MoveState.Jump : Player.MoveState.Walk;
            Check(r.Acted == want && r.ActFrames <= 1, $"{what}: {r.Acted} {r.ActFrames} frames after the hit, want {want} in 1");
            GD.Print($"held recovery: {what}: hit {r.HitFrames} frames ({r.HitFrames * dt:0.000} s, {none.HitFrames} with no key), {r.Acted} {r.ActFrames} frame(s) after");
        }
    }
}
