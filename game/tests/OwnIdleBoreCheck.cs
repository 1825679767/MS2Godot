using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/own_idle_bore.tscn, game data) of the own PC's bore subs (PlayerIdle) with a short bore wait:
/// - StateIdle::UpdateIdleTimers runs only in StateIdle (stateidle.cpp:222-292, 638-670): a server state past the wait
///   picks no bore, and its end is a new StateIdle::vfunc_4 (stateidle.cpp:166-190) whose timer needs a full wait again;
/// - the bore sequence's end (StateIdle::EndOfSequence, stateidle.cpp:458-464) plays the stand through PlayStandAnimation,
///   whose FUN_14166f8f0(0, 1) (stateidle.cpp:529) rests the face;
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class OwnIdleBoreCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    PropertyInfo heldSub;
    int frames;
    const float Dt = 1f / 60;
    const int WaitMs = 500;
    static readonly Func<int, int> FirstBore = _ => 0;
    static readonly Func<bool> Runs = () => true, Stopped = () => false;

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }
    int Held => (int)heldSub.GetValue(pc);
    void Steps(int n) { for (int i = 0; i < n; i++) StepOnce(); }
    void StepOnce() { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }

    public override void _Process(double delta)
    {
        if (++frames != 3) return;
        SetProcess(false);
        try { Setup(); ServerState(); BoreEnd(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "own idle bore: ok" : $"own idle bore: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Setup()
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
        pc.SetFace(Ms2Godot.Look.FaceTexture.For(visual, builder, packs, pc.Gender));
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.BoreWaitingTickMs = WaitMs;
        pc.IdleRandom = FirstBore;
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        heldSub = typeof(Player).GetProperty("HeldIdleSub", BindingFlags.Instance | BindingFlags.NonPublic);
        int bores = pc.Anims.Count(ActionAnims.Act.Bore);
        if (bores == 0) throw new InvalidOperationException("the body has no BORE entries");
        pc.ServerStateRuns = Runs;      // from the start: no bore timer runs before the server state's check
        Steps(20);
        Expect(pc.State == Player.MoveState.Idle, $"setup: state {pc.State}, want Idle");
    }

    /// <summary>A server state twice the wait long picks no bore; its end needs a full wait before the first bore.</summary>
    void ServerState()
    {
        int maxHeld = -1;
        for (int i = 0; i < 2 * WaitMs * 60 / 1000; i++) { StepOnce(); maxHeld = Math.Max(maxHeld, Held); }
        Expect(maxHeld == -1, $"server state: bore sub {maxHeld} picked inside it (want none)");
        pc.ServerStateRuns = Stopped;
        int early = -1;
        for (int i = 0; i < WaitMs * 60 / 1000 - 6; i++) { StepOnce(); early = Math.Max(early, Held); }
        Expect(early == -1, $"server state end: bore sub {early} before a full wait (want none)");
        int late = -1;
        for (int i = 0; i < 12 && late < 0; i++) { StepOnce(); late = Held; }
        Expect(late == 2, $"server state end: sub {late} after a full wait (want bore 2)");
    }

    /// <summary>The bore sequence plays to its end, where the face rests once.</summary>
    void BoreEnd()
    {
        if (Held < 0) { for (int i = 0; i < 120 && Held < 0; i++) StepOnce(); }
        if (Held < 0) { fails.Add("bore end: no bore started"); return; }
        pc.IdleBusy = Runs;     // no second bore after this one (UpdateIdleTimers' cinematic check)
        string seq = pc.CurrentAnim;
        for (int i = 0; i < 60 * 30; i++)
        {
            int rests = pc.FaceRests;
            StepOnce();
            if (Held >= 0) continue;
            Expect(pc.FaceRests == rests + 1, $"bore end ({seq}): face rests {rests} -> {pc.FaceRests} (want +1)");
            GD.Print($"own idle bore: {seq} ended after {i + 1} frames, face rests {rests} -> {pc.FaceRests}");
            return;
        }
        fails.Add($"bore end: {seq} did not end in 30 s");
    }
}
