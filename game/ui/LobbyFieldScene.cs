using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// A lobby field (CSceneStateMulti: the character select and character create maps of table/lobbyfield.xml) with one
/// preview character in it. The camera is the field's Camera0 entity; the preview stands where
/// TCreateCharInfo::ApplyToPC / FUN_14107b7e0 put it: WorldService::FUN_141bd0dd0, the position and rotation of the first
/// spawn point entity of the field (SpawnPointPC).
/// </summary>
public partial class LobbyFieldScene : Field
{
    protected Vector3 spawnPos;
    protected Vector3 spawnFace = Vector3.Back;
    protected Node3D preview;

    /// <summary>Live and scripted checks: the preview's yaw about the up axis in degrees (0 before a turn; NaN with no preview).</summary>
    public float PreviewYawDegrees => preview == null ? float.NaN : Mathf.RadToDeg(preview.Rotation.Y);
    readonly PreviewTurn turn;

    public LobbyFieldScene() => turn = new() { SetCursor = t => MouseCursorLayer.Cursor?.ChangeType(t) };   // GetMouseCursor(6)->ChangeType

    protected override bool SpawnsLocalPlayer => false;

    /// <summary>The camera and the spawn point of a built lobby field.</summary>
    protected void PlaceLobby(FieldMap map)
    {
        PlaceCamera(map);
        var sp = map.Entities.FirstOrDefault(e => e.ModelName == "SpawnPointPC");
        if (sp != null)
        {
            spawnPos = FieldBuilder.ToGodotPoint(sp.Position);
            double yaw = sp.RotationDeg.Z * Math.PI / 180;
            spawnFace = FieldBuilder.ToGodotPoint(new Vec3(Math.Sin(yaw), -Math.Cos(yaw), 0));
        }
    }

    /// <summary>The field's Camera0 entity: a Gamebryo camera looks along its local +X with +Y up; the FOV is vertical.</summary>
    void PlaceCamera(FieldMap map)
    {
        var e = map.Entities.FirstOrDefault(x => x.ModelName == "Camera" && x.Name == "Camera0") ?? map.Entities.FirstOrDefault(x => x.ModelName == "Camera");
        if (e == null || camera == null) return;
        var t = e.Transform;
        var origin = t.Apply(new Vec3(0, 0, 0));
        var eye = FieldBuilder.ToGodotPoint(origin);
        var dir = FieldBuilder.ToGodotPoint(t.Apply(new Vec3(1, 0, 0))) - eye;
        var up = FieldBuilder.ToGodotPoint(t.Apply(new Vec3(0, 1, 0))) - eye;
        camera.Fov = (float)e.Number("FOV", 40);
        camera.Near = 10;
        RasterOrigin();   // the frustum window follows the new near plane and FOV
        camera.LookAtFromPosition(eye, eye + dir.Normalized(), up.LengthSquared() > 1e-6f ? up.Normalized() : Vector3.Up);
        GD.Print($"camera {e.Name}: eye {eye} dir {dir.Normalized()} fov {camera.Fov}");
    }

    /// <summary>Replaces the preview character (ReleasePreviewPC, then the new one at the spawn point, idle).</summary>
    /// <param name="keepTurn">The same character in new clothes (the client re-equips the one PC for an item or colour change):
    /// the way the player turned it stays, and the new body takes over the old one's place, pose and the pose's time within the frame, so the
    /// change shows no frame with both bodies, none at the spawn point above the ground, and none in the bind pose. A new
    /// character (as the client spawns one for a new job, gender or random look) faces the spawn point's way.</param>
    protected void ShowPreview(Node3D visual, AnimationPlayer anim, bool keepTurn = false)
    {
        var old = preview;
        var at = spawnPos;
        bool pending = true;
        string pose = "idle";
        double poseAt = 0;
        if (keepTurn && old != null)
        {
            at = old.GlobalPosition;
            pending = snapPending;
            if (previewAnim != null && GodotObject.IsInstanceValid(previewAnim) && (string)previewAnim.CurrentAnimation is { Length: > 0 } now && anim?.HasAnimation(now) == true)
                (pose, poseAt) = (now, previewAnim.CurrentAnimationPosition);
        }
        else turn.Reset();
        ClearPreview();
        if (visual == null) return;
        preview = new Node3D { Name = "Preview" };
        preview.AddChild(visual);
        AddChild(preview);
        preview.GlobalPosition = at;
        visual.Rotation = new Vector3(0, Mathf.Atan2(spawnFace.X, spawnFace.Z), 0);
        preview.Rotation = new Vector3(0, turn.YawRadians, 0);
        previewAnim = anim;
        if (anim != null)
        {
            anim.Play(pose);
            anim.Seek(poseAt, true);   // the pose is evaluated now, not at the next process
        }
        snapPending = pending;
        if (snapPending && SnapPreview()) snapPending = false;   // FUN_14107b7e0 casts at once; a field whose ground is not in yet snaps in the physics frame
    }

    bool snapPending;
    AnimationPlayer previewAnim;
    /// <summary>The preview's animation player; null without a preview.</summary>
    protected AnimationPlayer PreviewAnim => previewAnim;
    /// <summary>The right button turns the preview now.</summary>
    protected bool TurningPreview => turn.Dragging;
    const uint GroundGroups = 0x389;   // CPhysXHelper::RayCastFixedDirection with no mask: groups 0x389

    /// <summary>
    /// FUN_14107b7e0: RayCastFixedDirection from the spawn point straight down with no length limit (m_maxDist 0 is
    /// FLT_MAX in CastRay); on a hit the character goes to the hit point, 1 unit up. Run once the physics space is in.
    /// </summary>
    public override void _PhysicsProcess(double delta)
    {
        base._PhysicsProcess(delta);
        if (!snapPending || preview == null) return;
        snapPending = false;   // one try, as before: a field with no ground leaves the preview at the spawn point
        SnapPreview();
    }

    /// <summary>The ground cast: true when the preview went to the ground.</summary>
    bool SnapPreview()
    {
        if (preview == null || !IsInsideTree()) return false;
        // RayQuery.CastDownUnlimited: one-sided on mesh faces as CastRay is, the down groups, and a mesh floor within 10 of
        // the spawn point is hit too (one ray of 1,000,000 passes through it in Godot's physics)
        if (RayQuery.CastDownUnlimited(GetWorld3D().DirectSpaceState, spawnPos, GroundGroups) is not { } hit) return false;
        preview.GlobalPosition = hit.Position + Vector3.Up;
        return true;
    }

    /// <summary>Takes the preview out of the tree at once: a queued free leaves it drawn until the frame's end.</summary>
    protected void ClearPreview()
    {
        if (preview != null)
        {
            if (preview.GetParent() is { } parent) parent.RemoveChild(preview);
            preview.QueueFree();
        }
        preview = null;
        previewAnim = null;
    }

    /// <summary>The preview faces the spawn point's way again (<see cref="PreviewTurn.Face"/>).</summary>
    protected void FacePreview()
    {
        turn.Face();
        if (preview != null) preview.Rotation = Vector3.Zero;
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut) FocusLost();
    }

    /// <summary>The window lost its focus: no button is held any more.</summary>
    protected virtual void FocusLost() => turn.Drop();

    /// <summary>
    /// UICameraEditDialog::FUN_1418de260 (@0x1418de260) for the lobby's dialog: CUIService::FUN_141adbd10 is the UI movie's
    /// sampled cursor-over-UI flag (<see cref="As3View.AnyMouseOverUi"/>) or the wheel hold (m_n124, a window's skill
    /// channel: <see cref="Ms2.Ui.KeyInputLayers"/>), which no lobby window takes. A shown message box stops the turn too:
    /// ours, as the create scene's _Input holds its keys while a box is shown.
    /// </summary>
    protected virtual bool TurnPressBlocked() => MessageBoxLayer.Instance?.Drawn == true || As3View.AnyMouseOverUi(GetViewport());

    /// <summary>
    /// A right-button drag turns the preview about its vertical axis (<see cref="PreviewTurn"/>, UICameraEditDialog
    /// vfunc_36 / vfunc_38 / vfunc_35, uicameraeditdialog.cpp:334-429). Called from the scene's _Input, which sees the press
    /// over the dialog's window too, and leaves the event unhandled. Nothing runs per frame: only the mouse events of a drag
    /// do work. The client entity's rotation z is Godot's yaw, so the sign is plus.
    /// </summary>
    protected void TurnPreviewInput(InputEvent e)
    {
        if (e is InputEventMouseButton b)
        {
            // the window class has CS_DBLCLKS (style 0xb, windowservice.cpp:912-937), so a quick second right press arrives as
            // WM_RBUTTONDBLCLK, which is not the press slot (vfunc_37): it starts no drag. The over-UI gate is sampled only for
            // the two buttons the dialog reads (vfunc_36 right press, vfunc_35 right release, vfunc_33 left press); a move of a
            // held drag is not gated (vfunc_38)
            int button = (int)b.ButtonIndex;
            if (button != PreviewTurn.RightButton && button != PreviewTurn.LeftButton) return;
            if (b.Pressed && button == PreviewTurn.RightButton && b.DoubleClick) return;
            if (button == PreviewTurn.LeftButton && (!b.Pressed || !turn.Dragging)) return;
            turn.Button(button, b.Pressed, b.Position.X, TurnPressBlocked(), preview != null);
        }
        else if (e is InputEventMouseMotion m && turn.Dragging)
        {
            turn.Move(m.Position.X);
            if (preview != null) preview.Rotation = new Vector3(0, turn.YawRadians, 0);
        }
    }
}
