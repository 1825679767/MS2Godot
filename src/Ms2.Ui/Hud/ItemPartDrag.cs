using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>The mouse as the item controllers read it (NiInputMouse: held, pressed and released since the last frame, the wheel's
/// notches), fed from the scene's mouse events. <see cref="Version"/> changes with every event, so a frame without one does nothing.</summary>
public sealed class ItemDragInput
{
    public float X { get; private set; }
    public float Y { get; private set; }
    public bool Left { get; private set; }
    public bool Right { get; private set; }
    /// <summary>The place a button went down at: a press is picked there, whatever moves came after it in the same frame.</summary>
    public float PressX { get; private set; }
    public float PressY { get; private set; }
    internal bool LeftPressed, RightPressed;
    internal float Wheel;
    public int Version { get; private set; }

    public void Move(float x, float y)
    {
        if (x == X && y == Y) return;
        X = x; Y = y; Version++;
    }

    public void Button(bool left, bool down, float x, float y)
    {
        X = x; Y = y; Version++;
        if (left) { Left = down; LeftPressed |= down; } else { Right = down; RightPressed |= down; }
        if (down) { PressX = x; PressY = y; }
    }

    /// <summary>A wheel turn in notches, up positive.</summary>
    public void Scroll(float notches) { Wheel += notches; Version++; }

    /// <summary>The window lost its focus or the field went: no button is held any more.</summary>
    public void Release()
    {
        if (!Left && !Right && !LeftPressed && !RightPressed && Wheel == 0) return;
        Left = Right = LeftPressed = RightPressed = false; Wheel = 0; Version++;
    }

    internal void Taken() { LeftPressed = RightPressed = false; Wheel = 0; }
}

/// <summary>A point picked on the avatar: the mesh, the point and the surface's normal in the body skeleton's space, the texture place.</summary>
public struct ItemDragHit
{
    public string Mesh;
    /// <summary>Which model of the item the mesh belongs to (its asset index).</summary>
    public int Part;
    /// <summary>Which pony part of a hair the mesh belongs to, less than 0 for a mesh of no pony part.</summary>
    public int Pony;
    public Vec3 Point, Normal;
    public float U, V;
}

/// <summary>How strong a part is marked (CItemCustomizeController::vfunc_39 @0x141412500): under the cursor or dragged.</summary>
public enum ItemDragMark { None, Hover, Drag }

/// <summary>What the item controllers need of the drawn own avatar and the screen. Points and rays are in the body skeleton's space.</summary>
public interface IItemDragHost
{
    ItemDragInput Input { get; }
    /// <summary>Changes when a pick under a resting cursor may give another answer (the camera moved, the body turned or was redressed).</summary>
    int ViewStamp { get; }
    /// <summary>CUIService::FUN_141adbd10: the pointer is over the UI movie, or the UI is blocked.</summary>
    bool OverUi { get; }
    /// <summary>FUN_14151f6e0 is 0: a message box is up.</summary>
    bool BoxUp { get; }
    /// <summary>UICameraEditDialog::IsDragging: the camera window turns the avatar now.</summary>
    bool CameraTurning { get; }
    /// <summary>A Ctrl key is held (IsKeyDown(0x1d)).</summary>
    bool Ctrl { get; }
    /// <summary>The nearest of the item's meshes under the cursor. <paramref name="names"/>: only meshes of these names; null: any.</summary>
    bool PickPart(EquipSlot slot, IReadOnlyList<string> names, float x, float y, out ItemDragHit hit);
    /// <summary>PickUVAndPosition on the drawn mesh of a name (FUN_141167cf0): false when there is no such mesh or it is not under the point.</summary>
    bool PickSurface(string mesh, float x, float y, out ItemDragHit hit);
    /// <summary>The control map of a drawn mesh at a texture place (the pick shader's blue channel, MRTShaderPickerMaterial): the
    /// mesh's first shader map, 0..1; 0 for a mesh without one.</summary>
    float SurfaceControl(string mesh, float u, float v);
    /// <summary>The space a pony part of the worn hair is placed in (its attach node); false when the hair draws no such part.</summary>
    bool PonySpace(int pony, out Xform attach);
    /// <summary>PC::FUN_14166dc50 is "Equip_Change_Idle_A": the avatar stands in its fitting pose, the one a pony part can be moved in.</summary>
    bool InFittingPose { get; }
    /// <summary>GameObject::FUN_14123d7a0("TailController"): the avatar's animation stands still, or goes on.</summary>
    void HoldPose(bool hold);
    /// <summary>The game time in seconds (CMainSystem::GetGameTime).</summary>
    double Time { get; }
    /// <summary>Draws the face's makeup at a size of its own for the moment, its floats as they are.</summary>
    void DrawDecalSize(float size);
    /// <summary>The avatar draws a mesh of this name.</summary>
    bool HasSurface(string mesh);
    /// <summary>The ray through a screen point, its direction a unit vector.</summary>
    bool Ray(float x, float y, out Vec3 origin, out Vec3 dir);
    /// <summary>The screen place of a model's first root (FUN_141202480, WorldPtToScreenPt).</summary>
    bool RootOnScreen(EquipSlot slot, int part, out float x, out float y);
    /// <summary>The place of the model's last mesh (its world translate).</summary>
    bool MeshOrigin(EquipSlot slot, out Vec3 origin);
    /// <summary>The space a model's first root is placed in (its attach node).</summary>
    bool AttachSpace(EquipSlot slot, int part, out Xform attach);
    /// <summary>CEquipModel::SetHighlight on the item: its outline on (all of it, or one mesh) or off.</summary>
    void Mark(EquipSlot slot, string mesh, ItemDragMark mark);
}

/// <summary>What a drag tells the open window (IItemCustomizeEventListener, uibeautyshopstyledialog.h:32-46).</summary>
public interface IItemDragListener
{
    /// <summary>vfunc_0: the wheel turned over the part.</summary>
    void OnPartWheel() { }
    /// <summary>vfunc_1: a drag of the place began.</summary>
    void OnPartDragStarted(int itemId) { }
    /// <summary>vfunc_2: a size of the part changed.</summary>
    void OnPartSized(int itemId, float value, int index) { }
    /// <summary>vfunc_3: the part was turned (degrees, not wrapped).</summary>
    void OnPartTurned(int itemId, float degrees) { }
}

/// <summary>The constants of the drags (Client::Constants, clientconstants.h:276-281): a wheel notch as a share of a part's size
/// range, and the degrees a pixel turns a makeup by.</summary>
public sealed record ItemDragSpeeds(float WheelItem = 0.1f, float WheelMorph = 0.1f, float WheelMakeup = 0.1f, float TurnMakeup = 1f);

/// <summary>A window's Customize as the item controllers use it (EditItems, customize.cpp:300-360): the edit item as it is worn, its
/// appearance floats, who hears of a drag. The beauty windows' (<see cref="BeautyCustomize"/>) edits the worn items of the session,
/// character creation's edits items that are only ids and values.</summary>
public interface IItemDragEdit
{
    /// <summary>The edit item as the body wears it, null when it does not.</summary>
    EquipItem WornEditItem();
    /// <summary>What tells the edit item from another one, 0 for none.</summary>
    long EditItemUid { get; }
    /// <summary>Changes the worn edit item's appearance floats; <paramref name="edit"/> says whether it changed any.</summary>
    bool ReshapeEditItem(Func<float[], bool> edit);
    /// <summary>The open window (SetListener), null for none.</summary>
    IItemDragListener DragListener { get; }
    ItemDragSpeeds DragSpeeds { get; }
    /// <summary>A cap is worn and drawn.</summary>
    bool CapShows { get; }
}

/// <summary>
/// The avatar drag of the edit item (CItemCustomizeController, itemcustomizecontroller_1.cpp:200-615, run by EditItems::Update
/// @0x140ccb230, customize.cpp:325-342): the part under the cursor is marked, the left button drags its place, the right button
/// turns it, the wheel sizes it. What a drag does to the item's appearance floats is the kind's (<see cref="CapDrag"/> and the
/// others); the floats are written through <see cref="IItemDragEdit.ReshapeEditItem"/>, so the avatar redraws the item, the
/// window sees the change and the confirm packet carries it.
/// <para>Differences, both on purpose: the client picks every frame, here a pick runs only when the mouse, the camera, the
/// body or the worn item changed (an idle breath under a resting cursor does not move the mark); and a button let go over the UI
/// ends the drag, where the client misses the release (EditItems::Update returns before the controller there).</para>
/// </summary>
public abstract class ItemPartDrag
{
    protected readonly IItemDragHost Host;
    protected readonly IItemDragEdit Customize;
    protected readonly ItemCustomizeModel Model;
    readonly EquipSlot slot;
    readonly int itemId;
    readonly long uid;

    int seenInput = -1, seenView = -1;
    bool hover, moving, turning, closed;
    float cursorX, cursorY, anchorX, anchorY;
    ItemDragMark mark;
    string marked;

    protected ItemPartDrag(IItemDragEdit customize, IItemDragHost host, ItemCustomizeModel model)
    {
        Customize = customize; Host = host; Model = model;
        var worn = customize.WornEditItem();
        slot = worn?.Slot ?? 0; itemId = worn?.Id ?? 0; uid = worn?.Uid ?? 0;
        host.Input.Taken();   // a press or a notch from before this item was picked is not its own
    }

    /// <summary>The controller of the worn edit item (FUN_1414131e0, itemcustomizecontroller_1b.cpp:85-184), null when nothing of it
    /// can be dragged or sized.</summary>
    public static ItemPartDrag Of(IItemDragEdit customize, IItemDragHost host, ItemCustomizeModel model)
    {
        if (host == null || model == null || customize.WornEditItem() == null) return null;
        ItemPartDrag d = model.Type switch
        {
            ItemCustomizeModel.Kind.Cap when model.Rotation => new CapDrag(customize, host, model),
            ItemCustomizeModel.Kind.Decal => new MakeupDrag(customize, host, model),
            ItemCustomizeModel.Kind.Hair when !model.Morph => new PonyDrag(customize, host, model),
            ItemCustomizeModel.Kind.Hair or ItemCustomizeModel.Kind.Cap => new MorphDrag(customize, host, model),
            _ => null,
        };
        return d is { Interactive: true } ? d : null;
    }

    /// <summary>How many picks ran (a test reads that an idle frame makes none).</summary>
    public int Picks { get; private set; }

    /// <summary>CItemCustomizeController::GetDragging: the cursor is on the part, or drags or turns it. The camera window is off
    /// then (UIItemEditDialog::vfunc_15 @0x1419bcd90).</summary>
    public bool Dragging => hover || moving || turning;
    /// <summary>The left button's drag runs.</summary>
    public bool Moving => moving;
    /// <summary>The right button's turn runs.</summary>
    public bool Turning => turning;

    /// <summary>IsInteractive (@0x141414760): one of the two buttons or the wheel is used.</summary>
    bool Interactive => UsesLeft || UsesRight || UsesWheel;
    protected abstract bool UsesLeft { get; }
    protected abstract bool UsesRight { get; }
    protected virtual bool UsesWheel => Model.Scale;
    /// <summary>One wheel notch as a share of the size range (vfunc_40).</summary>
    protected virtual float WheelStep => 0.1f;
    /// <summary>The meshes that can be grabbed (m_aPartNames), null for all of the item's.</summary>
    protected virtual IReadOnlyList<string> PartNames => null;
    /// <summary>The meshes a left drag moves the part over (m_aMeshNames), null for a drag without a surface.</summary>
    protected virtual IReadOnlyList<string> SurfaceNames => null;
    /// <summary>The whole item is marked, not only the mesh under the cursor (a model with the position flag, vfunc_39 :532-535).</summary>
    protected virtual bool MarksWhole => Model.Translation;
    /// <summary>The part is marked under the cursor at all.</summary>
    protected virtual bool Marks => true;
    /// <summary>A left drag moves the part's own place by what the cursor moves (GetMode, :378-412); false: the cursor's.</summary>
    protected virtual bool KeepsDistance => true;
    /// <summary>The part can be grabbed now.</summary>
    protected virtual bool Available => true;
    /// <summary>vfunc_3: what the controller sets on the worn item as it takes it.</summary>
    public virtual void Open() { }
    /// <summary>What goes on without the mouse, before the frame's other work.</summary>
    protected virtual void Tick() { }
    /// <summary>The controller closes: what still goes on ends now.</summary>
    protected virtual void Settle() { }
    protected EquipSlot Slot => slot;

    /// <summary>A press at a screen point would take the part (the scripted live run looks for such a point).</summary>
    public bool IsOver(float x, float y) => !closed && Worn && Available && Pick(x, y, out _);

    /// <summary>The item this controller was made for is still worn: the server may have taken it off or put another in its slot,
    /// which the pick by slot would find.</summary>
    bool Worn => Customize.EditItemUid == uid && Customize.WornEditItem() != null;

    protected virtual bool Pick(float x, float y, out ItemDragHit hit) => Host.PickPart(slot, PartNames, x, y, out hit);
    /// <summary>vfunc_30: a left drag begins at the picked point. False: there is nothing to drag.</summary>
    protected virtual bool Begin(in ItemDragHit hit) => true;
    /// <summary>vfunc_31: a left drag of a part that has no surface to move over.</summary>
    protected virtual void DragFree(float x, float y) { }
    /// <summary>vfunc_32: a left drag to a point of the surface.</summary>
    protected virtual void DragOver(in ItemDragHit surface, float x, float y) { }
    /// <summary>vfunc_33: the left drag ended.</summary>
    protected virtual void End() { }
    /// <summary>vfunc_34 / vfunc_35 / vfunc_36: the right drag begins, goes on and ends.</summary>
    protected virtual void BeginTurn(float x) { }
    protected virtual void DragTurn(float x) { }
    protected virtual void EndTurn() { }
    /// <summary>The slider the wheel sizes for the picked part.</summary>
    protected virtual int WheelSlider(in ItemDragHit hit) => 0;
    protected virtual float WheelSign => 1f;

    /// <summary>The worn item's appearance floats now, null when the item is no longer worn.</summary>
    protected float[] Floats => Customize.WornEditItem()?.Appearance;

    /// <summary>Writes the worn item's floats; a write that changes none redraws nothing.</summary>
    protected bool Write(Func<float[], bool> edit) => Customize.ReshapeEditItem(edit);

    IItemDragListener Listener => Customize.DragListener;
    protected void Started() => Listener?.OnPartDragStarted(itemId);
    protected void Turned(float degrees) => Listener?.OnPartTurned(itemId, degrees);

    /// <summary>Sets floats at <paramref name="at"/>; false when they all were these already.</summary>
    protected static bool Put(float[] app, int at, float a, float b, float c)
    {
        if (app.Length < at + 3 || !float.IsFinite(a) || !float.IsFinite(b) || !float.IsFinite(c)) return false;
        if (app[at] == a && app[at + 1] == b && app[at + 2] == c) return false;
        app[at] = a; app[at + 1] = b; app[at + 2] = c;
        return true;
    }

    /// <summary>EditItems::Update for this item, once per frame while its window is shown.</summary>
    public void Update()
    {
        if (closed) return;
        Tick();
        var i = Host.Input;
        if (moving || turning)
        {
            if (!Worn) { Stop(); return; }
            if (Host.BoxUp) Stop();   // vfunc_38 (:352-357): a box up ends the drag
        }
        int view = Host.ViewStamp;
        // a button that went down and up within one frame leaves its drag to be ended here
        bool letGo = moving && !i.Left || turning && !i.Right;
        if (i.Version == seenInput && view == seenView && !letGo) return;
        bool moved = i.Version != seenInput;
        seenInput = i.Version; seenView = view;
        Step(i, moved);
        i.Taken();
    }

    void Step(ItemDragInput i, bool moved)
    {
        bool over = Host.OverUi;
        if (moving && (!i.Left || i.LeftPressed)) EndMove();
        if (turning && !i.Right) { EndTurn(); turning = false; }
        if (over || Host.BoxUp)
        {
            hover = false;
            Show(moving ? ItemDragMark.Drag : ItemDragMark.None, marked);
            return;
        }
        if (Host.CameraTurning)   // EditItems::Update leaves the controller alone; the press turns the avatar, not the part
        {
            hover = false;
            Show(ItemDragMark.None, null);
            return;
        }
        // vfunc_38 (@0x141411b20): a left drag needs no pick; a turn goes on beside the wheel and a left drag begun after it
        ItemDragHit hit = default;
        bool press = !moving && (i.LeftPressed || !turning && i.RightPressed);
        float x = press ? i.PressX : i.X, y = press ? i.PressY : i.Y;
        bool on = false;
        if (!moving && (!turning || i.LeftPressed || i.Wheel != 0))
        {
            Picks++;
            on = Worn && Available && Pick(x, y, out hit);
        }
        if (!moving && !turning) hover = on;
        if (i.Wheel != 0 && (on || moving)) Wheel(hit, i.Wheel);
        if (moving) Move(i.X, i.Y);
        else if (on && i.LeftPressed && UsesLeft) BeginMove(hit, i);
        if (turning) { if (moved) DragTurn(i.X); }
        else if (on && !moving && i.RightPressed && UsesRight)
        {
            turning = true;
            BeginTurn(i.PressX);
            if (i.X != i.PressX) DragTurn(i.X);
        }
        Show(moving ? ItemDragMark.Drag : Dragging ? ItemDragMark.Hover : ItemDragMark.None, MarksWhole ? null : hit.Mesh ?? marked);
    }

    /// <summary>BeginDrag (@0x141411c70, :378-412): the drag moves the part's own place on the screen by what the cursor moves.</summary>
    void BeginMove(in ItemDragHit hit, ItemDragInput i)
    {
        cursorX = i.PressX; cursorY = i.PressY;
        if (!KeepsDistance || !Host.RootOnScreen(slot, hit.Part, out anchorX, out anchorY)) { anchorX = cursorX; anchorY = cursorY; }
        if (!Begin(hit)) return;
        moving = true;
        Started();
        Move(i.X, i.Y);
    }

    /// <summary>UpdateDrag (@0x141411f50, :414-466): the first surface under the moved place; without one the part stays.</summary>
    void Move(float x, float y)
    {
        var names = SurfaceNames;
        bool any = false;
        if (names != null)
            for (int n = 0; n < names.Count; n++)
            {
                if (!Host.HasSurface(names[n])) continue;
                any = true;
                Picks++;
                if (!Host.PickSurface(names[n], anchorX + x - cursorX, anchorY + y - cursorY, out var s)) continue;
                DragOver(s, x, y);
                return;
            }
        if (!any) DragFree(x, y);
    }

    void EndMove() { moving = false; End(); }

    void Wheel(in ItemDragHit hit, float notches)
    {
        Listener?.OnPartWheel();
        if (!UsesWheel) return;
        int slider = WheelSlider(hit);
        if (slider < 0) return;
        var app = Floats;
        var r = Model.RangeAt(slider);
        float span = r.Max - r.Min;
        if (app == null || !(span > 0)) return;   // GetWheelDelta (@0x1414116b0, :282-296)
        float before = Model.GetSize(app, slider), to = before + WheelSign * notches * WheelStep * span;
        if (!Write(a => Model.SetRawSize(a, slider, Math.Clamp(to, r.Min, r.Max)) && Model.GetSize(a, slider) != before)) return;
        Listener?.OnPartSized(itemId, Model.GetSize(Floats, slider), slider);
    }

    void Show(ItemDragMark to, string mesh)
    {
        if (!Marks) return;
        if (to == ItemDragMark.None) mesh = null;
        if (to == mark && mesh == marked) return;
        mark = to; marked = mesh;
        Host.Mark(slot, mesh, to);
    }

    /// <summary>Ends a running drag where it stands and takes the mark off (a box, a reset, another edit item, the window's close,
    /// the field left).</summary>
    public void Stop()
    {
        if (moving) EndMove();
        if (turning) { EndTurn(); turning = false; }
        hover = false;
        Show(ItemDragMark.None, null);
        seenInput = seenView = -1;
        Host.Input.Taken();
    }

    /// <summary>CItemCustomizeController::Close: the item is no longer the edit item.</summary>
    public void Close()
    {
        if (closed) return;
        Stop();
        closed = true;
        Settle();
    }
}

/// <summary>
/// CCapRotationController (caprotationcontroller.cpp): the left button turns a hat freely within its model's limits, or moves a
/// hat that sits on the hair over the hair (with Ctrl it turns instead); the right button turns it by a sideways drag. The
/// wheel sizes no hat that turns. The floats are CCapExtraData's: position 6-8, rotation in degrees 9-11, m_f58 12.
/// <para>A hat that sits on the hair can be grabbed by each of its named meshes; the client's search keeps the last of them only,
/// which leaves a part of KMS 11301150 and 11320044 without an answer.</para>
/// </summary>
public sealed class CapDrag : ItemPartDrag
{
    /// <summary>vfunc_28 (@0x140b00960, :230-256), the hats that sit on the hair: what can be grabbed and what it moves over.</summary>
    public static readonly IReadOnlyList<string> AttachParts = new[] { "CP", "CP:0", "CP:1", "CP:2", "CPA:0", "Editable Mesh" };
    public static readonly IReadOnlyList<string> HairMeshes = new[] { "HR", "HR1", "HR2", "HR:0", "HR:1", "HR:2", "HR0:0", "HR1:1" };
    /// <summary>m_fSpeed: degrees per pixel of the sideways drag.</summary>
    public const float TurnSpeed = 0.5f;
    const int Place = 6, Turn = 9, Size = 12;

    Vec3 picked;
    double radius;
    double[] startRotation;
    (float X, float Y, float Z) current;
    float turnStart;

    public CapDrag(IItemDragEdit customize, IItemDragHost host, ItemCustomizeModel model)
        : base(customize, host, model) => KeepRotation();

    protected override bool UsesLeft => true;
    protected override bool UsesRight => Model.Rotation;
    protected override bool UsesWheel => false;
    protected override IReadOnlyList<string> PartNames => Model.CapAttach ? AttachParts : null;
    protected override IReadOnlyList<string> SurfaceNames => Model.CapAttach ? HairMeshes : null;

    (float X, float Y, float Z) Euler => Floats is { Length: > Turn + 2 } a ? (a[Turn], a[Turn + 1], a[Turn + 2]) : default;
    (float X, float Y, float Z) Min => (Model.TurnMin.X, Model.TurnMin.Y, Model.TurnMin.Z);
    (float X, float Y, float Z) Max => (Model.TurnMax.X, Model.TurnMax.Y, Model.TurnMax.Z);

    /// <summary>UpdateRotationMatrix (@0x140b020d0, :488-494): the rotation the next free turn starts from.</summary>
    void KeepRotation() { var e = Euler; startRotation = DummyWorld.EulerXyz(e.X, e.Y, e.Z); }

    /// <summary>vfunc_30 (@0x140b00d30, :258-274).</summary>
    protected override bool Begin(in ItemDragHit hit)
    {
        if (!Host.MeshOrigin(Slot, out var centre)) return false;
        var d = hit.Point - centre;
        radius = ItemDragMath.Length(d);
        picked = ItemDragMath.Unit(d);
        current = Euler;
        KeepRotation();   // a preset or a reset may have turned the hat since the last drag
        return true;
    }

    /// <summary>vfunc_31 (@0x140b00f20, :277-317).</summary>
    protected override void DragFree(float x, float y)
    {
        if (!Host.Ray(x, y, out var origin, out var dir) || !Host.MeshOrigin(Slot, out var centre)
            || !ItemDragMath.RaySphere(origin, dir, centre, radius, out var hit)) return;
        SetEuler(ItemDragMath.FreeTurn(picked, ItemDragMath.Unit(hit - centre), startRotation, current, Min, Max));
    }

    /// <summary>vfunc_32 (@0x140b01310, :320-384).</summary>
    protected override void DragOver(in ItemDragHit surface, float x, float y)
    {
        if (Host.Ctrl) { DragFree(x, y); return; }
        if (ItemDragMath.PlaceOnSurface(surface.Point, surface.Normal) is not { } world || !Host.AttachSpace(Slot, 0, out var attach)) return;
        var local = attach.Inverse().Compose(world);
        var e = ItemDragMath.ToEulerXyz(local.R);
        float size = (float)local.S;
        Write(a =>
        {
            bool set = Put(a, Place, (float)local.T.X, (float)local.T.Y, (float)local.T.Z) | Put(a, Turn, e.X, e.Y, e.Z);
            if (set && a.Length > Size) a[Size] = size;   // pData->m_fScale (:373)
            return set;
        });
    }

    /// <summary>vfunc_33 (@0x140b01870, :387-396).</summary>
    protected override void End() => KeepRotation();

    /// <summary>vfunc_34 (@0x140b01920, :398-403).</summary>
    protected override void BeginTurn(float x) { turnStart = x; current = Euler; }

    /// <summary>vfunc_35 (@0x140b019a0, :405-429): half a degree a pixel, to the left turns up.</summary>
    protected override void DragTurn(float x)
    {
        float yaw = current.Z + (turnStart - x) * TurnSpeed;
        SetEuler((current.X, current.Y, ItemDragMath.WrapAngle(yaw, Min.Z, Max.Z)));
        Turned(yaw);
    }

    protected override void EndTurn() => KeepRotation();

    void SetEuler((float X, float Y, float Z) e) => Write(a => Put(a, Turn, e.X, e.Y, e.Z));
}

/// <summary>
/// CPonyTailController (ponytailphysxhelper.cpp:380-880): the left button moves a hair's pony part over the hair, wherever the
/// hair's control map lets it be; a second part follows on the other side of the head; the wheel sizes both. The floats are
/// CHairExtraData's: per part the scale, the position and the rotation in degrees. The avatar stands still while a part is dragged.
/// <para>The client keeps the drag's place in the models and writes the floats at the release (vfunc_33, :706-728); here they
/// are written as the part moves, which draws the same and gives the same floats.</para>
/// </summary>
public sealed class PonyDrag : ItemPartDrag
{
    /// <summary>vfunc_28 (@0x141692a90, :475-481): what can be grabbed and what it moves over.</summary>
    public static readonly IReadOnlyList<string> Parts = new[] { "HR_Pony" };
    public static readonly IReadOnlyList<string> HairMeshes = new[] { "HR" };
    const int PartFloats = 7, MaxParts = 2;

    int first;
    bool held;

    public PonyDrag(IItemDragEdit customize, IItemDragHost host, ItemCustomizeModel model) : base(customize, host, model) { }

    protected override bool UsesLeft => Model.Translation;
    protected override bool UsesRight => false;
    protected override float WheelStep => Customize.DragSpeeds.WheelItem;
    /// <summary>A hair under a cap that shows has no controller (:101-111).</summary>
    protected override bool Available => !Customize.CapShows;
    protected override IReadOnlyList<string> PartNames => Parts;
    protected override IReadOnlyList<string> SurfaceNames => HairMeshes;

    /// <summary>vfunc_3 (@0x141691b40, :293-312): both parts take the first one's size, within the hair's range (ReadValues,
    /// itemcustomizecontroller_1.cpp:341-363; SetPartTransform writes both sizes, itemugcmesh.cpp:377-387). A new hair's two
    /// sizes are random ones of the list and can differ.</summary>
    public override void Open()
    {
        if (Model.Ponies.Count == 0) return;
        var r = Model.RangeAt(0);
        Write(a =>
        {
            if (a.Length <= PartFloats) return false;
            float size = Math.Clamp(a[0], Math.Min(r.Min, r.Max), Math.Max(r.Min, r.Max));
            if (!float.IsFinite(size) || (a[0] == size && a[PartFloats] == size)) return false;
            a[0] = a[PartFloats] = size;
            return true;
        });
    }

    /// <summary>vfunc_14 (@0x1416925e0, :416): no size while a part is dragged.</summary>
    protected override int WheelSlider(in ItemDragHit hit) => held ? -1 : 0;

    /// <summary>vfunc_30 (@0x141692db0, :532-577): the grabbed part leads, the other one follows.</summary>
    protected override bool Begin(in ItemDragHit hit)
    {
        if (hit.Pony < 0 || hit.Pony >= Math.Min(MaxParts, Model.Ponies.Count)) return false;
        first = hit.Pony;
        held = true;
        Host.HoldPose(true);
        return true;
    }

    /// <summary>vfunc_32 (@0x141693210, :582-703).</summary>
    protected override void DragOver(in ItemDragHit s, float x, float y)
    {
        if (!Host.InFittingPose || !(Host.SurfaceControl(s.Mesh, s.U, s.V) > Model.Ponies[first].Placeable / 255f)) return;
        Vec3 point = s.Point, normal = s.Normal;
        int second = Model.Ponies.Count > 1 ? 1 - first : -1;
        // the side a zalign 2 part is turned to goes by its place in the item, not by which one leads (:634, :684)
        var lead = Local(first, point, normal);
        var follow = second < 0 ? null
            : Local(second, ItemDragMath.Mirror(point), ItemDragMath.Unit(ItemDragMath.Mirror(point + normal * 10) - ItemDragMath.Mirror(point)));
        if (lead == null && follow == null) return;
        Write(a =>
        {
            bool set = false;
            if (lead is { } l) set |= PutPart(a, first, l);
            if (follow is { } f) set |= PutPart(a, second, f);
            return set;
        });
    }

    /// <summary>GetPartLocalTransform (@0x141694fb0, :811-830): the part's place on its attach node.</summary>
    Xform? Local(int part, Vec3 point, Vec3 normal) =>
        Host.PonySpace(part, out var attach) && ItemDragMath.PlacePony(point, normal, Model.Ponies[part].ZAlign, part == 0) is { } world
            ? attach.Inverse().Compose(world) : null;

    static bool PutPart(float[] a, int part, Xform l)
    {
        var e = ItemDragMath.ToEulerXyz(l.R);
        int at = part * PartFloats;
        return Put(a, at + 1, (float)l.T.X, (float)l.T.Y, (float)l.T.Z) | Put(a, at + 4, e.X, e.Y, e.Z);
    }

    /// <summary>vfunc_33 (@0x141694380, :706-728).</summary>
    protected override void End()
    {
        if (!held) return;
        held = false;
        Host.HoldPose(false);
    }
}

/// <summary>
/// CItemMorphController (itemcustomizecontroller_3.cpp:88-520): a hair or a hat whose mesh has a shape of its own to grow into;
/// nothing is dragged, the wheel sizes the mesh under the cursor, turned the other way round than on every other part.
/// <para>Of two hair meshes behind each other the nearer one is taken; the client takes them in the order of their names.</para>
/// </summary>
public sealed class MorphDrag : ItemPartDrag
{
    /// <summary>vfunc_28 (@0x141417470, :238-252).</summary>
    public static readonly IReadOnlyList<string> HairParts = new[] { "HR:0", "HR0:0", "HR1:1" };
    public static readonly IReadOnlyList<string> CapParts = new[] { "Editable Mesh", "Editable Poly" };

    public MorphDrag(IItemDragEdit customize, IItemDragHost host, ItemCustomizeModel model) : base(customize, host, model) { }

    bool Hair => Model.Type == ItemCustomizeModel.Kind.Hair;
    protected override bool UsesLeft => false;
    protected override bool UsesRight => false;
    protected override bool Available => !Hair || !Customize.CapShows;
    protected override IReadOnlyList<string> PartNames => Hair ? HairParts : CapParts;
    protected override float WheelStep => Customize.DragSpeeds.WheelMorph;
    /// <summary>vfunc_41 (@0x1414175e0, :261-269).</summary>
    protected override float WheelSign => -1f;
    /// <summary>FindMorphController (@0x141417ea0, :377-461): the second hair mesh has the second size.</summary>
    protected override int WheelSlider(in ItemDragHit hit) => hit.Mesh == "HR1:1" ? 1 : 0;
}

/// <summary>
/// CMakeupController (makeupcontroller.cpp): the left button moves a face decal over the face, the right button turns it by a
/// sideways drag, the wheel sizes it. The whole face takes the mouse and nothing is marked. The floats are CDecalExtraData's: the
/// place on the face's texture from its middle, the size and the angle in radians.
/// </summary>
public sealed class MakeupDrag : ItemPartDrag
{
    /// <summary>vfunc_28 (@0x141476d50): the face's skin takes the mouse and carries the decal.</summary>
    public const string FaceMesh = "FA_Skin";
    static readonly IReadOnlyList<string> Faces = new[] { FaceMesh };
    /// <summary>vfunc_33 (@0x141476f40): the size the decal shrinks to when it is let go, and how long it takes there and back.</summary>
    public const float BounceSize = 0.8f, BounceSeconds = 0.35f;
    const int X = 0, Size = 2, Angle = 3;
    const float Pi = 3.1415927f;

    float startX, startAngle;
    double bounceStart = double.NaN;

    public MakeupDrag(IItemDragEdit customize, IItemDragHost host, ItemCustomizeModel model) : base(customize, host, model) { }

    protected override bool UsesLeft => Model.Translation;
    protected override bool UsesRight => Model.Rotation;
    protected override bool Marks => false;
    protected override bool KeepsDistance => false;
    protected override float WheelStep => Customize.DragSpeeds.WheelMakeup;
    protected override IReadOnlyList<string> SurfaceNames => Faces;
    protected override bool Pick(float x, float y, out ItemDragHit hit) => Host.PickSurface(FaceMesh, x, y, out hit);

    /// <summary>vfunc_32 (@0x141476ec0).</summary>
    protected override void DragOver(in ItemDragHit s, float x, float y)
    {
        float u = s.U - 0.5f, v = s.V - 0.5f;
        Write(a =>
        {
            if (a.Length <= Angle || !float.IsFinite(u) || !float.IsFinite(v) || a[X] == u && a[X + 1] == v) return false;
            a[X] = u; a[X + 1] = v;
            return true;
        });
    }

    /// <summary>vfunc_33 (@0x141476f40): the decal bounces where it was put.</summary>
    protected override void End() => bounceStart = Host.Time;

    /// <summary>CScaleModifier::Update (@0x14170b610, scalemodifier.cpp:33-57) over the size the item has.</summary>
    protected override void Tick()
    {
        if (double.IsNaN(bounceStart) || Floats is not { Length: > Size } a) return;
        float t = (float)(Host.Time - bounceStart), half = BounceSeconds * 0.5f, ratio = 0;
        if (t < 0 || t > BounceSeconds) bounceStart = double.NaN;
        else ratio = t < half ? CubeGuide.EaseOut(t / half) : 1f - CubeGuide.EaseOut((t - half) / half);
        Host.DrawDecalSize(a[Size] * (1f + ratio * (BounceSize - 1f)));
    }

    protected override void Settle()
    {
        if (double.IsNaN(bounceStart)) return;
        bounceStart = double.NaN;
        if (Floats is { Length: > Size } a) Host.DrawDecalSize(a[Size]);
    }

    /// <summary>vfunc_34 (@0x141477590).</summary>
    protected override void BeginTurn(float x) { startX = x; startAngle = Model.Degree(Floats); }

    /// <summary>vfunc_35 (@0x141477640): the angle grows past a full turn, as the client's does.</summary>
    protected override void DragTurn(float x)
    {
        float radians = (startAngle + (x - startX) * Customize.DragSpeeds.TurnMakeup) * Pi / 180f;
        if (Write(a =>
        {
            if (a.Length <= Angle || a[Angle] == radians) return false;
            a[Angle] = radians;
            return true;
        })) Turned(radians * 180f / Pi);
    }
}
