using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/lobby_preview_swap.tscn, no game data) of the lobby preview's change of look: the character
/// select and create pages put new clothes on the same character (the client re-equips one PC), and the first frame after a
/// change must show no flash:
/// - after the swap call there is exactly one preview body in the tree (a queued free leaves the old one drawn with the new);
/// - the new body stands where the old one stood on the ground (not back at the spawn point above it until the next physics frame);
/// - a new character (no keepTurn) is on the ground at once as well, where the ground is in;
/// - the new body's idle pose is evaluated at the old one's idle time within the call (not the bind pose until the next process);
/// - the way the player turned the character stays.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class LobbyPreviewSwapCheck : Node
{
    partial class Probe : LobbyFieldScene
    {
        public override void _Ready() { spawnPos = new Vector3(0, 50, 0); }
        public Node3D Part;
        public AnimationPlayer Anim;
        public void Show(bool keep)
        {
            var visual = new Node3D { Name = "Visual" };
            var model = new Node3D { Name = "Model" };
            Part = new Node3D { Name = "Part" };
            model.AddChild(Part);
            var ap = new AnimationPlayer { Name = "AnimationPlayer" };
            model.AddChild(ap);
            visual.AddChild(model);
            var a = new Animation { Length = 1f, LoopMode = Animation.LoopModeEnum.Linear };
            int t = a.AddTrack(Animation.TrackType.Position3D);
            a.TrackSetPath(t, "Part");
            a.PositionTrackInsertKey(t, 0.0, Vector3.Zero);
            a.PositionTrackInsertKey(t, 1.0, new Vector3(10, 0, 0));
            var lib = new AnimationLibrary();
            lib.AddAnimation("idle", a);
            ap.AddAnimationLibrary("", lib);
            ap.RootNode = ap.GetPathTo(model);
            Anim = ap;
            ShowPreview(visual, ap, keep);
        }
        public int Bodies => GetChildren().Count(c => c is Node3D);   // a second one is renamed by the engine, so not by name
        public Vector3 At => preview?.GlobalPosition ?? new Vector3(float.NaN, 0, 0);
        public void Feed(InputEvent e) => TurnPreviewInput(e);
        public void Teleport(Vector3 p) { if (preview != null) preview.GlobalPosition = p; }
    }

    public override void _Ready()
    {
        var fails = new List<string>();
        var ground = new StaticBody3D();
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(200, 1, 200) }, Position = new Vector3(0, -0.5f, 0) });
        AddChild(ground);
        var p = new Probe();
        AddChild(p);

        p.Show(false);
        if (p.Bodies != 1) fails.Add($"first: {p.Bodies} bodies");
        if (Mathf.Abs(p.At.Y - 1f) > 0.001f) fails.Add($"new character at y {p.At.Y}, expected 1 (the ground's hit point, 1 up)");

        // the player turned the character, it was seeked into its idle, and it stands somewhere the snap put it
        p.Feed(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = new Vector2(500, 400) });
        p.Feed(new InputEventMouseMotion { Position = new Vector2(600, 400), Relative = new Vector2(1, 0) });
        p.Feed(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = new Vector2(600, 400) });
        float yaw = p.PreviewYawDegrees;
        p.Anim.Seek(0.4, true);
        p.Teleport(new Vector3(3, 1, 7));

        p.Show(true);
        if (p.Bodies != 1) fails.Add($"swap: {p.Bodies} bodies in the tree right after the call");
        var at = p.At;
        if (!at.IsEqualApprox(new Vector3(3, 1, 7))) fails.Add($"swap: at {at}, the old body stood at (3, 1, 7)");
        if (Mathf.Abs(p.PreviewYawDegrees - yaw) > 0.001f) fails.Add($"swap: yaw {p.PreviewYawDegrees}, was {yaw}");
        if (Mathf.Abs(p.Anim.CurrentAnimationPosition - 0.4) > 0.01) fails.Add($"swap: idle time {p.Anim.CurrentAnimationPosition}, was 0.4");
        if (Mathf.Abs(p.Part.Position.X - 4f) > 0.05f) fails.Add($"swap: pose x {p.Part.Position.X} right after the call, expected 4 (not the bind pose)");

        p.Show(false);
        if (p.Bodies != 1) fails.Add($"new character: {p.Bodies} bodies");
        if (Mathf.Abs(p.At.Y - 1f) > 0.001f || Mathf.Abs(p.At.X) > 0.001f) fails.Add($"new character at {p.At}, expected the spawn point's ground (0, 1, 0)");
        if (Mathf.Abs(p.PreviewYawDegrees) > 0.001f) fails.Add($"new character yaw {p.PreviewYawDegrees}, expected 0");

        GD.Print("lobby preview swap: " + (fails.Count == 0 ? "ok" : string.Join("; ", fails)));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
