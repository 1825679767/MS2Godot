using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/cutscene_hold.tscn, with game data: the quit drops the own skill sets), GitHub issue #32:
/// - A click walk that is running when a state flag lands on the own pc (a cutscene's key layer) is held, not dropped: the pc
///   states skip the move vector while PCBase::vfunc_63 is 0 (StateWalk::vfunc_3, statewalk.cpp:169; vfunc_8, :218) and
///   CMouseController::FUN_140ad3040 (unit_140ad1860_mousecontroller.cpp:700-757) keeps m_vMove, so the walk goes on to the
///   clicked point once the flag is gone. While held the controller gives the pc no direction.
/// - The character quit (LeaveCharacter) gives back the cinematic key mode and the cut scene movie's layer: the layers were
///   taken for a pc that is gone. Its talk lines and their voice go too (CUIService::FUN_141adb900, uiservice.cpp:1327-1329):
///   none waits for the next character's first cut scene.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class CutsceneHoldCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        var visual = new Node3D();
        var anim = new AnimationPlayer();
        visual.AddChild(anim);
        var runner = Player.Create(visual, anim, new Movement.NxController.FaceGrids());
        AddChild(runner);
        runner.SetProcess(false);
        runner.SetPhysicsProcess(false);
        runner.ScriptDriven = true;
        var cam = new Camera3D();
        AddChild(cam);
        var mm = new Movement.MouseMove(runner, cam);
        AddChild(mm);

        mm.Go(runner.GlobalPosition + new Vector3(500, 0, 0));
        mm._Process(0.016);
        Check(mm.Moving && runner.MouseInput != Vector2.Zero, "the click walk did not start");

        // the key layer lands: held, not dropped
        runner.AddStateFlags(Ms2.Ui.KeyInputLayers.MoveStateFlag);
        for (int i = 0; i < 5; i++) mm._Process(0.016);
        Check(mm.Moving, "the walk was dropped by the lock");
        Check(runner.MouseInput == Vector2.Zero, $"the lock left the pc a direction {runner.MouseInput}");

        // the flag goes: the walk goes on
        runner.RemoveStateFlags(Ms2.Ui.KeyInputLayers.MoveStateFlag);
        mm._Process(0.016);
        Check(mm.Moving && runner.MouseInput != Vector2.Zero, "the walk did not resume after the lock");

        // the quit gives the key layers back
        var ls = new LiveSession();
        AddChild(ls);
        ((System.Threading.CancellationTokenSource)typeof(LiveSession).GetField("exitCts", Private).GetValue(ls)).Cancel();
        Ms2.Ui.KeyInput.Shared.LocalPcFlag = _ => { };
        ls.Cinematic.Apply(new CinematicPacket.KeyMode(true));
        ls.Movie.Start("Common/a.usm", 7);
        Check(Ms2.Ui.KeyInput.Shared.MoveHeld && ls.Cinematic.KeyMode && ls.Movie.IsPlaying, "the cutscene layers were not taken");
        ls.Cinematic.Talks.Add(new CinematicPacket.Talk(0, "11000001", "line", 5000, 0));
        typeof(LiveSession).GetMethod("LeaveCharacter", Private).Invoke(ls, null);
        Check(ls.Cinematic.Talks.Count == 0, "the quit left a cut scene talk line");
        Check(!ls.Cinematic.KeyMode, "the quit left the cinematic key mode");
        Check(!ls.Movie.IsPlaying, "the quit left the cut scene movie");
        Check(!Ms2.Ui.KeyInput.Shared.MoveHeld, "the quit left the move channel held");

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "cutscene hold: ok" : $"cutscene hold: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
