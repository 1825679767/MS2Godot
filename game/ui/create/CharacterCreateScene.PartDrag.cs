using Godot;
using Ms2.Formats.Model;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Create;

/// <summary>
/// The preview character of the create page for the drags of the edit item's part (<see cref="AvatarDragHost"/>, the beauty shop's
/// too), and its pose: UICharacterCreateDialog puts the character into the fitting state when a category opens
/// (<see cref="CharacterCreateController.PoseAsked"/>), and a pony tail is dragged in that state's idle only.
/// </summary>
public partial class CharacterCreateScene
{
    /// <summary>The preview character as the drags' host.</summary>
    sealed class PreviewDragHost : AvatarDragHost
    {
        readonly CharacterCreateScene scene;
        AnimationPlayer held;

        public PreviewDragHost(CharacterCreateScene scene) => this.scene = scene;

        protected override Viewport View => scene.GetViewport();
        protected override Node3D Visual => scene.PreviewVisual;
        protected override Net.EquipApplier ApplierOf(Node3D visual) => scene.create?.Look.DressedBy;
        public override ItemDragInput Input { get; } = new();
        public override bool BoxUp => MessageBoxLayer.Instance?.Drawn == true || scene.GuideMovieShown;
        public override bool CameraTurning => scene.TurningPreview;
        public override bool InFittingPose => scene.pose is { Active: true, Sub: WaitingSelectState.SubIdle };

        public override void HoldPose(bool hold)
        {
            // the body that was held is let go, whichever one is there now
            if (held != null && IsInstanceValid(held)) held.SpeedScale = 1;
            held = null;
            if (!hold || scene.PreviewAnim is not { } anim || !IsInstanceValid(anim)) return;
            anim.SpeedScale = 0;
            held = anim;
        }
    }

    PreviewDragHost partDragHost;
    readonly WaitingSelectState pose = new();

    /// <summary>The preview's body.</summary>
    Node3D PreviewVisual => preview != null && IsInstanceValid(preview) && preview.GetChildCount() > 0 ? preview.GetChild(0) as Node3D : null;

    void SetUpPartDrag()
    {
        create.DragHost = partDragHost = new PreviewDragHost(this);
        create.DragSpeeds = AvatarDragHost.Speeds(assets.Packs);
        create.Reshaped += RedrawPart;
        create.PoseAsked += AskPose;
        create.FaceAsked += FacePreview;
        if (Interacts != null) Interacts.Player = () => PreviewVisual;   // the part's mark is an outline on this body
    }

    protected override void FocusLost()
    {
        base.FocusLost();
        partDragHost?.Input.Release();   // the button's release goes to the other window
    }

    void LeavePartDrag()
    {
        create?.StopDrag();
        partDragHost?.Release();
        partDragHost = null;
    }

    /// <summary>The dragged part at its new place, on the body as it is.</summary>
    void RedrawPart()
    {
        if (PreviewVisual is { } v) create.Look.DressedBy?.Reapply(v, create.Look.Equips(), reshaped: true);
        partDragHost?.Redressed();
    }

    /// <summary>The preview was built again.</summary>
    void PreviewDressed()
    {
        partDragHost?.Redressed();
        blend.Reset();   // the new body goes on in the pose itself (ShowPreview)
        if (PreviewAnim is { } anim) anim.AnimationFinished += _ => PlayPose(pose.OnEndOfSequence());   // EndOfSequence @0x1417ff470
    }

    /// <summary>StateMachine::Enter(0xe) when the character is not in it, then the sub-state asked for.</summary>
    void AskPose(int sub)
    {
        if (!pose.Active) PlayPose(pose.Enter());
        if (sub != 0) PlayPose(pose.SetSub(sub, PreviewAnim?.CurrentAnimation));
    }

    void PlayPose(WaitingSelectState.SubResult r)
    {
        if (!r.Changed || r.AnimName == null || PreviewAnim is not { } anim || !IsInstanceValid(anim) || !anim.HasAnimation(r.AnimName)) return;
        if (r.RestartIfSame) anim.Stop(keepState: true);
        else if (anim.CurrentAnimation == r.AnimName) return;
        // the KFM's transition from the sequence it stands in, the ended one too (CAnimationManager::PlayAnimation, bForce false)
        string from = anim.AssignedAnimation;
        var tr = SequenceStart.Cuts(from, r.AnimName, r.RestartIfSame) ? null : create.Look.Transition(from, r.AnimName);
        blend.Play(anim, r.AnimName, tr);
    }

    readonly PosePlayer blend = new();

    /// <summary>UICharacterCreateDialog::vfunc_15 (@0x1418e2e90): the camera window is off while the cursor is on the edit item's part.</summary>
    protected override bool TurnPressBlocked() => base.TurnPressBlocked() || create?.PartDragging == true;

    // ---- scripted shots (--drag-shots) ----

    bool dragShots;
    Vector2 dragAt, dragBy;
    System.Threading.Tasks.TaskCompletionSource dragsDone;
    const int DragStart = 150;

    /// <summary>Scripted live runs: the drags of --drag-shots on the open look page, with their pictures; ended when both are done.</summary>
    public static System.Threading.Tasks.Task DragPartsScripted(string dir)
    {
        if (current is not { create: not null } c) return System.Threading.Tasks.Task.CompletedTask;
        if (gender != 1) c.create.OnCallback("onChangeGender", new object[] { 1.0 });   // the hairs with tails are hers
        (c.shotDir, c.dragShots, c.frame, c.dragsDone) = (dir, true, 0, new());
        return c.dragsDone.Task;
    }

    void Mouse(Vector2 at) => Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });

    void Press(MouseButton button, bool down, Vector2 at) =>
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = at, GlobalPosition = at });

    /// <summary>Of the points of a scan at which <paramref name="takes"/> says yes, one with yes all around it and nearest their
    /// middle; null without one.</summary>
    Vector2? InnerPoint(Func<float, float, bool> takes, out int count)
    {
        const int Step = 15;
        var size = GetViewport().GetVisibleRect().Size;
        var hits = new HashSet<Vector2I>();
        var sum = Vector2.Zero;
        for (int y = 1; y * Step < size.Y; y++)
            for (int x = 1; x * Step < size.X; x++)
                if (takes(x * Step, y * Step)) { hits.Add(new Vector2I(x, y)); sum += new Vector2(x, y); }
        count = hits.Count;
        if (count == 0) return null;
        var middle = sum / count;
        var best = hits.OrderByDescending(p => Around(p)).ThenBy(p => ((Vector2)p).DistanceSquaredTo(middle)).First();
        return (Vector2)best * Step;

        int Around(Vector2I p)
        {
            int n = 0;
            for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) if (hits.Contains(p + new Vector2I(x, y))) n++;
            return n;
        }
    }

    /// <summary>Whether the tail under edit may be put on the hair here: the drag's own conditions, off the tails themselves.</summary>
    bool TailMayBeHere(float x, float y) =>
        create.Drag?.IsOver(x, y) != true && partDragHost.PickSurface(PonyDrag.HairMeshes[0], x, y, out var h)
        && create.Look.DragModel(create.EditItem).Ponies is { Count: > 0 } p
        && partDragHost.SurfaceControl(h.Mesh, h.U, h.V) > p[0].Placeable / 255f;

    string DragLine()
    {
        var look = create.Look;
        var worn = look.Items.FirstOrDefault(kv => kv.Value == create.EditItem);
        string floats = worn.Value == 0 ? "none" : string.Join(" ", look.ValuesOf(worn.Value).Appearance(worn.Key)
            .Select(f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
        return $"controller {create.Drag?.GetType().Name ?? "none"} dragging {create.PartDragging} moving {create.Drag?.Moving} turning {create.Drag?.Turning}"
            + $" item {create.EditItem} pose {PreviewAnim?.CurrentAnimation} speed {PreviewAnim?.SpeedScale} yaw {preview?.RotationDegrees.Y:0.#} floats [{floats}]";
    }

    /// <summary>
    /// --drag-shots: the makeup and then a hair with a tail (else the first editable one) moved, turned and sized on the character with
    /// the mouse (for the hair the character is turned first), with a picture before, under the drag and after it.
    /// </summary>
    void DragShots()
    {
        const int Length = 170;
        int part = (frame - DragStart) / Length, step = (frame - DragStart) % Length;
        if (frame < DragStart) return;
        if (part == 2)
        {
            if (dragsDone is { } done) { (shotDir, dragShots, dragsDone) = (null, false, null); done.SetResult(); return; }
            packs.Dispose(); GetTree().Quit(0); return;
        }
        string name = part == 0 ? "makeup" : "hair";
        if (step == 0) { Mouse(new Vector2(2, 2)); ClickCategory(part == 0 ? 2 : 0); }
        if (step == 20) PickEditable();
        // the hair's control map lets a tail be at the back of the head only: the character is turned first, as a player has to
        var head = new Vector2(GetViewport().GetVisibleRect().Size.Y * 0.70f, GetViewport().GetVisibleRect().Size.Y * 0.32f);
        if (part == 1 && step == 30) Press(MouseButton.Right, true, head);
        if (part == 1 && step is > 30 and <= 40) Mouse(head + new Vector2((step - 30) * 20, 0));
        if (part == 1 && step == 42) Press(MouseButton.Right, false, head + new Vector2(200, 0));
        if (step == 50) { Save($"create_drag_{name}_1_before.png"); GD.Print($"drag shots: {name} before: {DragLine()}"); }
        if (step == 51)
        {
            var size = GetViewport().GetVisibleRect().Size;
            var at = InnerPoint((x, y) => create.Drag?.IsOver(x, y) == true, out int over);
            // the makeup to a cheek; a tail to where the hair's control map lets it be
            int free = 0;
            var to = part == 0 ? new Vector2(size.Y * 0.64f, size.Y * 0.48f) : InnerPoint(TailMayBeHere, out free) ?? size / 2;
            GD.Print($"drag shots: {name} taken at {at} ({over} points), moved to {to} ({free} points of the hair take a tail), pose {pose.Active} {pose.Sub:x}");
            dragAt = at ?? size / 2;
            dragBy = (to - dragAt) / 10;
            Mouse(dragAt);
        }
        if (step == 55) { GD.Print($"drag shots: {name} over it: {DragLine()}"); Save($"create_drag_{name}_2_over.png"); }
        if (step == 56) Press(MouseButton.Left, true, dragAt);
        if (step is > 56 and <= 66) Mouse(dragAt += dragBy);
        if (step == 70) { GD.Print($"drag shots: {name} under the drag: {DragLine()}"); Save($"create_drag_{name}_3_moving.png"); }
        if (step == 71) Press(MouseButton.Left, false, dragAt);
        if (step == 74)
        {
            // the part moves on with the pose after the drag: a right button beside it would turn the character
            var at = InnerPoint((x, y) => create.Drag?.IsOver(x, y) == true, out int over);
            GD.Print($"drag shots: {name} is at {at} ({over} points)");
            Mouse(dragAt = at ?? dragAt);
        }
        if (step == 75) Press(MouseButton.Right, true, dragAt);
        if (step is > 75 and <= 85) Mouse(dragAt += new Vector2(3, 0));
        if (step == 86) Press(MouseButton.Right, false, dragAt);
        if (step is 90 or 92)
        {
            var wheel = part == 0 ? MouseButton.WheelUp : MouseButton.WheelDown;
            Press(wheel, true, dragAt);
            Press(wheel, false, dragAt);
        }
        if (step == 100) Mouse(new Vector2(2, 2));
        if (step == 130) { GD.Print($"drag shots: {name} after: {DragLine()}"); Save($"create_drag_{name}_4_after.png"); }
    }
}
