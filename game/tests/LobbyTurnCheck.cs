using System.Collections.Generic;
using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/lobby_turn.tscn, no game data) of the lobby preview turn through LobbyFieldScene's input path,
/// as UICameraEditDialog turns the target (vfunc_36 press, vfunc_38 move, vfunc_35 release, uicameraeditdialog.cpp:334-429):
/// - a right-button drag 100 pixels to the right turns the preview +70.3125 degrees of Godot yaw (180/256 degrees a pixel,
///   the client's rotation z is Godot's yaw), 256 pixels turn it 180;
/// - the angle comes from the press point, not the sum of the motion events (a motion's Relative is not read);
/// - a second press keeps the angle the first drag left and turns from it;
/// - a move left of the press point turns the other way, wrapping once below 0;
/// - motion with no press, and a left-button drag, do not turn;
/// - a right press while the UI holds the cursor (the sampled flag, a shown message box) starts no drag, and a move after it
///   does not turn; a held drag goes on when the flag comes up mid-drag; a right release over the UI keeps the drag (vfunc_35
///   returns before it ends it) and a release off the UI ends it; a left press over the UI ends a held drag (vfunc_33);
/// - a quick second right press (WM_RBUTTONDBLCLK under the window class's CS_DBLCLKS) starts no drag;
/// - a new preview faces the spawn point's way again, and one asked to (a category of the create page opened);
/// - the window losing its focus ends a held drag, and the flow keeps the focus for the lobby;
/// - the fitting pose's change blends as the KFM says.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class LobbyTurnCheck : Node
{
    /// <summary>The lobby scene without its field load: only the preview and its turn.</summary>
    partial class Probe : LobbyFieldScene
    {
        public override void _Ready() { }
        public bool Blocked;
        protected override bool TurnPressBlocked() => Blocked;
        public void Show() => ShowPreview(new Node3D(), null);
        public void Feed(InputEvent e) => TurnPreviewInput(e);
        public void FaceSpawn() => FacePreview();
        public float YawDeg => preview == null ? float.NaN : Mathf.RadToDeg(preview.Rotation.Y);
    }

    /// <summary>The flow keeps the focus the mouse and keys are read by in every scene, the lobby's without a HUD too.</summary>
    static void CheckFocusMirror(List<string> fails)
    {
        bool was = Ms2Godot.Movement.MoveInput.WindowFocused;
        var flow = new Ms2Godot.Flow.GameFlow();
        flow.Notification((int)NotificationWMWindowFocusOut);
        if (Ms2Godot.Movement.MoveInput.WindowFocused) fails.Add("the focus lost is not seen");
        flow.Notification((int)NotificationWMWindowFocusIn);
        if (!Ms2Godot.Movement.MoveInput.WindowFocused) fails.Add("the focus back is not seen");
        flow.Free();
        Ms2Godot.Movement.MoveInput.WindowFocused = was;
    }

    /// <summary>The fitting pose's change (<see cref="Ms2Godot.Ui.Create.PosePlayer"/>): a BLEND of 0.2 s holds the new sequence's
    /// first frame while the old one eases out, then plays it; a held body keeps the blend.</summary>
    void CheckPoseBlend(List<string> fails)
    {
        var node = new Node3D { Name = "Posed" };
        var anim = new AnimationPlayer { CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual };
        node.AddChild(anim);
        AddChild(node);
        var lib = new AnimationLibrary();
        foreach (var (name, from) in new[] { ("a", 10f), ("b", 0f) })
        {
            var clip = new Animation { Length = 1 };
            int t = clip.AddTrack(Animation.TrackType.Position3D);
            clip.TrackSetPath(t, "../Posed");
            clip.PositionTrackInsertKey(t, 0, new Vector3(from, 0, 0));
            clip.PositionTrackInsertKey(t, 1, new Vector3(from + 10, 0, 0));
            lib.AddAnimation(name, clip);
        }
        anim.AddAnimationLibrary("", lib);
        var poses = new Ms2Godot.Ui.Create.PosePlayer();
        void Step(float dt) { poses.Tick(anim, dt); anim.Advance(dt); }
        void Is(bool ok, string what) { if (!ok) fails.Add($"pose blend, {what}: {anim.AssignedAnimation} at {anim.CurrentAnimationPosition:F3}, x {node.Position.X:F2}"); }

        poses.Play(anim, "a", null);
        Step(0.5f);
        Is(!poses.Holding && Mathf.IsEqualApprox((float)anim.CurrentAnimationPosition, 0.5f), "a cut plays at once");
        poses.Play(anim, "b", new Ms2.Formats.Model.KfmFile.Transition(Ms2.Formats.Model.KfmFile.TransitionType.Blend, 0.2f));
        Step(0.1f);
        Is(poses.Holding && anim.CurrentAnimationPosition == 0 && node.Position.X is > 0.5f and < 16.5f, "the first frame is held while the old pose eases out");
        anim.SpeedScale = 0;
        for (int i = 0; i < 5; i++) Step(0.1f);
        Is(poses.Holding, "a body that stands still keeps the blend");
        anim.SpeedScale = 1;
        Step(0.15f);
        Is(!poses.Holding, "the blend is over");
        Step(0.3f);
        Is(anim.CurrentAnimationPosition > 0.29f, "the new pose plays");
        node.Free();
    }

    public override void _Ready()
    {
        var fails = new List<string>();
        var p = new Probe { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(p);
        p.Show();

        void Press(MouseButton button, bool down, float x) =>
            p.Feed(new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = new Vector2(x, 400) });
        // Relative is set to a wrong value on purpose: the turn must follow the absolute x from the press point
        void MoveTo(float x) => p.Feed(new InputEventMouseMotion { Position = new Vector2(x, 400), Relative = new Vector2(1, 0) });
        void Expect(float deg, string what)
        {
            float got = p.YawDeg;
            float diff = Mathf.PosMod(got - deg + 180f, 360f) - 180f;
            if (float.IsNaN(got) || Mathf.Abs(diff) > 0.01f) fails.Add($"{what}: yaw {got:F4}, expected {deg:F4}");
        }

        Expect(0, "new preview");
        MoveTo(600);
        Expect(0, "motion with no press");
        Press(MouseButton.Left, true, 500); MoveTo(600); Press(MouseButton.Left, false, 600);
        Expect(0, "left-button drag");

        Press(MouseButton.Right, true, 500);
        MoveTo(600);
        Expect(70.3125f, "right drag 100 px right");
        MoveTo(756);
        Expect(180f, "right drag 256 px right");
        Press(MouseButton.Right, false, 756);
        MoveTo(900);
        Expect(180f, "motion after the release");

        Press(MouseButton.Right, true, 100);
        MoveTo(0);
        Expect(180f - 70.3125f, "second drag 100 px left from the kept angle");
        Press(MouseButton.Right, false, 0);

        p.Show();
        Expect(0, "a new preview after a turn");
        Press(MouseButton.Right, true, 400);
        MoveTo(300);
        Expect(360f - 70.3125f, "drag left of the press point from 0 (wrap)");
        Press(MouseButton.Right, false, 300);

        // the UI holds the cursor: no drag starts
        p.Show();
        p.Blocked = true;
        Press(MouseButton.Right, true, 500); MoveTo(600);
        Expect(0, "right press over the UI");
        Press(MouseButton.Right, false, 600);
        p.Blocked = false;
        MoveTo(700);
        Expect(0, "motion after a blocked press");
        // a drag held when the flag comes up goes on, and its release ends it (a new preview: this check starts at 0 whatever
        // the checks above left)
        p.Show();
        Press(MouseButton.Right, true, 500);
        p.Blocked = true;
        MoveTo(600);
        Expect(70.3125f, "held drag over the UI");
        Press(MouseButton.Right, false, 600);
        MoveTo(700);
        Expect(140.625f, "release over the UI keeps the drag");
        p.Blocked = false;
        Press(MouseButton.Right, false, 700);
        MoveTo(800);
        Expect(140.625f, "release off the UI ends the drag");
        // a left press over the UI ends a held drag, a left press off the UI does not
        p.Show();
        Press(MouseButton.Right, true, 500);
        Press(MouseButton.Left, true, 500);
        MoveTo(600);
        Expect(70.3125f, "left press off the UI leaves the drag");
        p.Blocked = true;
        Press(MouseButton.Left, true, 600);
        MoveTo(700);
        Expect(70.3125f, "left press over the UI ends the drag");
        p.Blocked = false;
        Press(MouseButton.Right, false, 700);
        // a quick second press
        p.Show();
        p.Feed(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, DoubleClick = true, Position = new Vector2(500, 400) });
        MoveTo(600);
        Expect(0, "double-click press");
        Press(MouseButton.Right, false, 600);

        // the window loses its focus under a drag: the button's release never comes, a move after it turns nothing
        p.Show();
        Press(MouseButton.Right, true, 500);
        MoveTo(600);
        p.Notification((int)NotificationWMWindowFocusOut);
        MoveTo(700);
        Expect(70.3125f, "a move after the window lost its focus");
        // the way the spawn point faces again (a category opened), then a held drag goes on from its press
        p.FaceSpawn();
        Expect(0, "facing the spawn point's way");
        Press(MouseButton.Right, true, 500);
        MoveTo(600);
        p.FaceSpawn();
        MoveTo(601);
        Expect(101 * 180f / 256f, "a held drag after it");
        Press(MouseButton.Right, false, 601);
        CheckFocusMirror(fails);
        CheckPoseBlend(fails);

        foreach (var f in fails) GD.PrintErr("lobby turn: " + f);
        GD.Print(fails.Count == 0 ? "lobby turn: all hold" : $"lobby turn: {fails.Count} failed");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
