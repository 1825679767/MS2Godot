using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Look;

namespace Ms2Godot.Ui;

/// <summary>
/// The own avatar and the mouse for the drags of a worn part (<see cref="ItemPartDrag"/>) of the hat edit, beauty shop and dye
/// windows: the scene's mouse events, the picks on the drawn body and the part's mark (the outline of the client's
/// CEquipModel::SetHighlight). No cursor picture belongs to it: the client's item controllers never change the cursor.
/// </summary>
public partial class HudScene
{
    /// <summary>The mouse of the drags; one for all three windows (one is open at a time).</summary>
    readonly ItemDragInput itemDragInput = new();

    /// <summary>One of the windows that drag a part is open.</summary>
    bool ItemDragWindowOpen => itemEditFlow.IsOpen || beautyFlow.IsOpen || itemColoringFlow.IsOpen;

    /// <summary>The mouse events of the scene's _Input for the drags; the event stays unhandled, as the client's controllers read
    /// the mouse themselves (NiInputMouse) beside every other reader.</summary>
    void ItemDragMouse(InputEvent e)
    {
        if (e is not InputEventMouse || !ItemDragWindowOpen) return;
        if (e is InputEventMouseMotion mm) { itemDragInput.Move(mm.Position.X, mm.Position.Y); return; }
        if (e is not InputEventMouseButton b) return;
        switch (b.ButtonIndex)
        {
            case MouseButton.Left:
            case MouseButton.Right:
                if (b.Pressed && !Ms2Godot.Movement.MoveInput.IsAppActive) return;
                itemDragInput.Button(b.ButtonIndex == MouseButton.Left, b.Pressed, b.Position.X, b.Position.Y);
                break;
            case MouseButton.WheelUp when b.Pressed: itemDragInput.Scroll(b.Factor > 0 ? b.Factor : 1); break;
            case MouseButton.WheelDown when b.Pressed: itemDragInput.Scroll(b.Factor > 0 ? -b.Factor : -1); break;
        }
    }

    sealed class AvatarDragHost : IItemDragHost
    {
        readonly HudScene hud;
        readonly Ms2Godot.Net.LiveSession live;
        readonly List<MeshInstance3D> marked = new();
        int stamp, looks, looksSeen = -1;
        bool over;
        Transform3D camera, body;
        float fov;
        (EquipSlot Slot, string Mesh)? mark;
        System.WeakReference<World.FieldInteractDraws> markedIn;

        public AvatarDragHost(HudScene hud, Ms2Godot.Net.LiveSession live) { this.hud = hud; this.live = live; live.OwnLookChanged += Redressed; live.OwnLookReshaped += Redressed; }

        public Ms2Godot.Net.LiveSession Live => live;

        void Redressed() => looks++;

        /// <summary>The window closed: nothing listens any more.</summary>
        public void Release() { HoldPose(false); Mark(0, null, ItemDragMark.None); live.OwnLookChanged -= Redressed; live.OwnLookReshaped -= Redressed; }

        public ItemDragInput Input => hud.itemDragInput;
        public bool OverUi => As3View.AnyMouseOverUi(hud.GetViewport());   // CUIService::FUN_141adbd10
        public bool BoxUp => !MessageBoxQueue.IsIdle;
        public bool CameraTurning => hud.cameraEdit is { IsClosed: false, Dragging: true };
        public bool Ctrl => Godot.Input.IsKeyPressed(Key.Ctrl);

        public int ViewStamp
        {
            get
            {
                if (hud.GetViewport()?.GetCamera3D() is not { } cam || Visual is not { } v) return stamp;
                var c = cam.GlobalTransform; var b = v.GlobalTransform;
                bool o = OverUi;
                if (c == camera && b == body && cam.Fov == fov && looks == looksSeen && o == over) return stamp;
                bool redressed = looks != looksSeen;
                (camera, body, fov, looksSeen, over) = (c, b, cam.Fov, looks, o);
                if (redressed && mark is { } m) Outline(m.Slot, m.Mesh);   // the marked part may have been built again
                return ++stamp;
            }
        }

        Node3D Visual => hud.OwnPlayer()?.Visual is { } v && IsInstanceValid(v) ? v : null;

        /// <summary>The own body as it is drawn; false while there is none (a field change).</summary>
        bool Body(out Node3D visual, out Net.EquipApplier equip, out Skeleton3D skel)
        {
            equip = null; skel = null;
            visual = Visual;
            if (visual == null) return false;
            equip = PlayerLook.ApplierOf(visual);
            skel = equip?.SkeletonOf(visual);
            return skel != null;
        }

        bool Ray(Skeleton3D skel, float x, float y, out Vector3 origin, out Vector3 dir)
        {
            origin = dir = default;
            if (hud.GetViewport()?.GetCamera3D() is not { } cam) return false;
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

        public bool InFittingPose => hud.OwnPlayer() is { } p && IsInstanceValid(p) && p.WaitingSelect is { Active: true, Sub: WaitingSelectState.SubIdle };

        System.WeakReference<Player> held;

        public void HoldPose(bool hold)
        {
            // the body that was held is let go, whichever one is there now (a field change makes a new one)
            if (held != null && held.TryGetTarget(out var was) && IsInstanceValid(was)) was.SetAnimationPaused(false, Player.AnimationPause.PartDrag);
            held = null;
            if (!hold || hud.OwnPlayer() is not { } p || !IsInstanceValid(p)) return;
            p.SetAnimationPaused(true, Player.AnimationPause.PartDrag);
            held = new(p);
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
                || hud.GetViewport()?.GetCamera3D() is not { } cam) return false;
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
    }

    /// <summary>The drags' host of one window's Customize.</summary>
    IItemDragHost CreateItemDragHost(Ms2Godot.Net.LiveSession live)
    {
        itemDragHost?.Release();
        return itemDragHost = new AvatarDragHost(this, live);
    }

    AvatarDragHost itemDragHost;

    /// <summary>The drags' speeds of the client's constants (table/constants.xml, clientconstants.h:276-281).</summary>
    ItemDragSpeeds ItemDragConstants()
    {
        var c = Ms2.Ui.FeatureElements.Constants(assets.Packs);
        return new ItemDragSpeeds(c.Float("CustomizingWheelSpeed_Item", 0.1f), c.Float("CustomizingWheelSpeed_Morph", 0.1f),
            c.Float("CustomizingWheelSpeed_Makeup", 0.1f), c.Float("CustomizingRotationSpeed_Makeup", 1f));
    }

    /// <summary>The last window that drags a part closed: its host lets go of the session, and no button stays held for the next.</summary>
    void ReleaseItemDrag()
    {
        itemDragInput.Release();
        if (itemDragHost is { } host) { host.Release(); host.Live.OwnEditPageLeft(); }
        itemDragHost = null;
    }
}
