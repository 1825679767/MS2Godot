using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Look;

namespace Ms2Godot.Ui;

/// <summary>
/// A drawn body for the drags of a worn part (<see cref="ItemPartDrag"/>): the picks on its meshes, the part's mark (the outline of
/// the client's CEquipModel::SetHighlight) and the mouse. The own avatar of a field and character creation's preview say which body,
/// what holds its pose and what else takes the mouse. No cursor picture belongs to it: the client's item controllers never change the
/// cursor.
/// </summary>
public abstract class AvatarDragHost : IItemDragHost
{
    readonly List<MeshInstance3D> marked = new();
    int stamp, looks, looksSeen = -1;
    bool over;
    Transform3D camera, body;
    float fov;
    (EquipSlot Slot, string Mesh)? mark;
    System.WeakReference<World.FieldInteractDraws> markedIn;

    /// <summary>The viewport the body is drawn in, for its camera and the movies over it.</summary>
    protected abstract Viewport View { get; }
    /// <summary>The body, null while there is none (a field change).</summary>
    protected abstract Node3D Visual { get; }
    /// <summary>What dressed the body.</summary>
    protected virtual Net.EquipApplier ApplierOf(Node3D visual) => PlayerLook.ApplierOf(visual);
    public abstract ItemDragInput Input { get; }
    public abstract bool BoxUp { get; }
    public abstract bool CameraTurning { get; }
    public abstract bool InFittingPose { get; }
    public abstract void HoldPose(bool hold);

    /// <summary>The body was dressed again, or a worn part of it changed.</summary>
    public void Redressed() => looks++;

    /// <summary>The window closed: the pose and the mark are let go.</summary>
    public virtual void Release() { HoldPose(false); Mark(0, null, ItemDragMark.None); }

    public bool OverUi => As3View.AnyMouseOverUi(View);   // CUIService::FUN_141adbd10
    public bool Ctrl => Godot.Input.IsKeyPressed(Key.Ctrl);

    public int ViewStamp
    {
        get
        {
            if (View?.GetCamera3D() is not { } cam || Visual is not { } v) return stamp;
            var c = cam.GlobalTransform; var b = v.GlobalTransform;
            bool o = OverUi;
            if (c == camera && b == body && cam.Fov == fov && looks == looksSeen && o == over) return stamp;
            bool redressed = looks != looksSeen;
            (camera, body, fov, looksSeen, over) = (c, b, cam.Fov, looks, o);
            if (redressed && mark is { } m) Outline(m.Slot, m.Mesh);   // the marked part may have been built again
            return ++stamp;
        }
    }

    /// <summary>The body as it is drawn; false while there is none (a field change).</summary>
    bool Body(out Node3D visual, out Net.EquipApplier equip, out Skeleton3D skel)
    {
        equip = null; skel = null;
        visual = Visual;
        if (visual == null) return false;
        equip = ApplierOf(visual);
        skel = equip?.SkeletonOf(visual);
        return skel != null;
    }

    bool Ray(Skeleton3D skel, float x, float y, out Vector3 origin, out Vector3 dir)
    {
        origin = dir = default;
        if (View?.GetCamera3D() is not { } cam) return false;
        var at = new Vector2(x, y);
        var inv = skel.GlobalTransform.AffineInverse();
        origin = inv * cam.ProjectRayOrigin(at);
        dir = (inv.Basis * cam.ProjectRayNormal(at)).Normalized();
        return true;
    }

    public bool PickPart(EquipSlot slot, IReadOnlyList<string> names, float x, float y, out ItemDragHit hit)
    {
        hit = default;
        return Body(out var v, out var e, out var s) && Ray(s, x, y, out var o, out var d) && e.PickPart(v, slot, names, o, d, out hit);
    }

    public bool PickSurface(string mesh, float x, float y, out ItemDragHit hit)
    {
        hit = default;
        return Body(out var v, out var e, out var s) && Ray(s, x, y, out var o, out var d) && e.PickNamed(v, mesh, o, d, out hit);
    }

    public float SurfaceControl(string mesh, float u, float v) => Body(out var b, out var e, out _) ? e.ControlAt(b, mesh, u, v) : 0;

    public bool PonySpace(int pony, out Xform attach)
    {
        attach = Xform.Identity;
        return Body(out var v, out var e, out _) && e.PonySpace(v, pony, out var t) && ToXform(t, out attach);
    }

    public double Time => Godot.Time.GetTicksUsec() * 1e-6;
    public void DrawDecalSize(float size) { if (Body(out var v, out var e, out _)) e.DrawDecalSize(v, size); }

    public bool HasSurface(string mesh) => Body(out var v, out var e, out _) && e.HasNamed(v, mesh);

    public bool Ray(float x, float y, out Vec3 origin, out Vec3 dir)
    {
        origin = dir = default;
        if (!Body(out _, out _, out var s) || !Ray(s, x, y, out Vector3 o, out Vector3 d)) return false;
        origin = new Vec3(o.X, o.Y, o.Z); dir = new Vec3(d.X, d.Y, d.Z);
        return true;
    }

    public bool RootOnScreen(EquipSlot slot, int part, out float x, out float y)
    {
        x = y = 0;
        if (!Body(out var v, out var e, out var s) || !e.RootOrigin(v, slot, part, out var at)
            || View?.GetCamera3D() is not { } cam) return false;
        var world = s.GlobalTransform * at;
        if (cam.IsPositionBehind(world)) return false;
        var p = cam.UnprojectPosition(world);
        x = p.X; y = p.Y;
        return true;
    }

    public bool MeshOrigin(EquipSlot slot, out Vec3 origin)
    {
        origin = default;
        if (!Body(out var v, out var e, out _) || !e.MeshOrigin(v, slot, out var o)) return false;
        origin = new Vec3(o.X, o.Y, o.Z);
        return true;
    }

    public bool AttachSpace(EquipSlot slot, int part, out Xform attach)
    {
        attach = Xform.Identity;
        return Body(out var v, out var e, out _) && e.AttachSpace(v, slot, part, out var t) && ToXform(t, out attach);
    }

    static bool ToXform(Transform3D t, out Xform attach)
    {
        attach = Xform.Identity;
        float size = t.Basis.X.Length();
        if (!(size > 0)) return false;
        var b = t.Basis;
        attach = new Xform(new Vec3(t.Origin.X, t.Origin.Y, t.Origin.Z),
            new double[] { b.X.X / size, b.Y.X / size, b.Z.X / size, b.X.Y / size, b.Y.Y / size, b.Z.Y / size, b.X.Z / size, b.Y.Z / size, b.Z.Z / size }, size);
        return true;
    }

    public void Mark(EquipSlot slot, string mesh, ItemDragMark to)
    {
        mark = to == ItemDragMark.None ? null : (slot, mesh);
        Outline(slot, mesh);
    }

    void Outline(EquipSlot slot, string mesh)
    {
        marked.Clear();
        var draws = Field.Active?.Interacts;
        if (mark != null && Body(out var v, out var e, out _)) e.CollectMeshes(v, slot, mesh, marked);
        // the field the mark was put in may be gone: its own Detach took the mark along
        if (draws != null && (marked.Count > 0 || markedIn != null && markedIn.TryGetTarget(out var was) && was == draws)) draws.MarkOwn(marked);
        markedIn = marked.Count > 0 && draws != null ? new System.WeakReference<World.FieldInteractDraws>(draws) : null;
        marked.Clear();
    }

    /// <summary>One mouse event for the drags; the event stays unhandled, as the client's controllers read the mouse themselves
    /// (NiInputMouse) beside every other reader.</summary>
    public static void Feed(ItemDragInput input, InputEvent e)
    {
        if (e is InputEventMouseMotion mm) { input.Move(mm.Position.X, mm.Position.Y); return; }
        if (e is not InputEventMouseButton b) return;
        switch (b.ButtonIndex)
        {
            case MouseButton.Left:
            case MouseButton.Right:
                if (b.Pressed && !Ms2Godot.Movement.MoveInput.IsAppActive) return;
                input.Button(b.ButtonIndex == MouseButton.Left, b.Pressed, b.Position.X, b.Position.Y);
                break;
            case MouseButton.WheelUp when b.Pressed: input.Scroll(b.Factor > 0 ? b.Factor : 1); break;
            case MouseButton.WheelDown when b.Pressed: input.Scroll(b.Factor > 0 ? -b.Factor : -1); break;
        }
    }

    /// <summary>The drags' speeds of the client's constants (table/constants.xml, clientconstants.h:276-281).</summary>
    public static ItemDragSpeeds Speeds(Ms2.Formats.Pack.PackSet packs)
    {
        var c = Ms2.Ui.FeatureElements.Constants(packs);
        return new ItemDragSpeeds(c.Float("CustomizingWheelSpeed_Item", 0.1f), c.Float("CustomizingWheelSpeed_Morph", 0.1f),
            c.Float("CustomizingWheelSpeed_Makeup", 0.1f), c.Float("CustomizingRotationSpeed_Makeup", 1f));
    }
}
