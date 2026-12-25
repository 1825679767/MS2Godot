using System.Text.Json.Nodes;

namespace Ms2.Avm2.Flash;

[AsClass("flash.display.DisplayObject", "flash.events.EventDispatcher")]
public class AsDisplayObject : AsEventDispatcher
{
    public AsContainer Parent;
    public string InstanceName;
    Mat matrix = Mat.Identity;
    Cx color = Cx.Identity;
    bool isVisible = true;
    JsonObject symbol;
    SymbolScope scope;
    int depth = int.MinValue;
    string blend = "normal";
    JsonArray placeFilters;

    /// <summary>
    /// The state few display objects ever have (a clip depth, a script mask, script filters, a scroll rect, a scale-9 grid set by
    /// script, 3D, topmost, the accessibility and soft keyboard members), kept out of the object until a value other than
    /// the default is set: most objects a movie builds are timeline shapes, clips and text fields that never use any of it.
    /// </summary>
    protected sealed class RareState
    {
        public int? ClipDepth;
        public AsDisplayObject MaskObject, MaskOwner;
        public object ScriptFilters, OpaqueBackground, FocusRect;
        public RectD? ScrollRect;
        public int TopmostLevel;
        public double[,] Held3x3;
        public bool Is3D, Scale9Set, NeedsSoftKeyboard;
        public double Z, ScaleZ = 1, RotX, RotY, RotZ;
        public RectD Scale9Own;
        public AsObject AccessibilityProperties, AccessibilityImplementation, ContextMenu, SoftKeyboardArea;
        public bool? TabEnabledSet;
        public int TabIndex = -1;
    }
    RareState rare;
    /// <summary>The rare state, made on the first set of a non-default value.</summary>
    protected RareState Rare => rare ??= new RareState();
    /// <summary>The rare state when any was set, else null (reads take the default then).</summary>
    protected RareState RareOrNull => rare;

    // The state the renderer reads is set through these properties, which mark the object when the value changes
    // (see MarkChanged). A matrix, symbol or blend change also changes what the descendants are drawn through (their
    // screen scale, a scale-9 grid, the blend they inherit), so it marks the subtree as a whole.
    // A timeline child whose clip holds its moves back (AsMovieClip.MovesHeld) takes them before either is read or set.
    public Mat Matrix
    {
        get { if (MovesDue) TakeMoves(); return matrix; }
        set { if (MovesDue) TakeMoves(); if (!Same(matrix, value)) { matrix = value; MarkChanged(true); } }
    }
    public Cx Color
    {
        get { if (MovesDue) TakeMoves(); return color; }
        set { if (MovesDue) TakeMoves(); if (color != value) { color = value; MarkChanged(); } }
    }
    /// <summary>The timeline moves of the frames its clip passed unseen are not applied to this object yet (<see cref="AsMovieClip.MovesHeld"/>).</summary>
    internal bool MovesDue;
    void TakeMoves()
    {
        MovesDue = false;
        (Parent as AsMovieClip)?.SettleMoves();
    }
    /// <summary>
    /// This object, or one under it, is or was the script mask or the hit area of an object that may be elsewhere: its place
    /// counts even while it is hidden, so no clip above it holds its timeline moves back. Set on every ancestor, never cleared.
    /// </summary>
    internal bool Lent { get; private set; }
    internal void MarkLent() { for (var o = this; o != null && !o.Lent; o = o.DrawnParent) o.Lent = true; }
    public bool IsVisible { get => isVisible; set { if (isVisible != value) { isVisible = value; MarkChanged(); } } }
    /// <summary>
    /// The host placed this object, and all it can draw, outside the stage: the view and the mouse pass over it as over a
    /// hidden one and its clips hold their moves (<see cref="AsMovieClip.MovesHeld"/>), but it plays on, and scripts find it
    /// as visible as they left it. Whoever sets it clears it before the object can reach the stage again.
    /// </summary>
    public bool OffStage { get => offStage; set { if (offStage != value) { offStage = value; MarkChanged(); } } }
    bool offStage;
    /// <summary>The symbol this object draws (shape, text, sprite timeline), with the scope its ids resolve in.</summary>
    public JsonObject Symbol { get => symbol; set { if (symbol != value) { symbol = value; MarkChanged(true); } } }
    public SymbolScope Scope { get => scope; set { if (scope != value) { scope = value; MarkChanged(); } } }
    /// <summary>Timeline placement that created it (null for objects made by code) and its depth.</summary>
    public JsonObject Placement;
    /// <summary>The depth; the parent's clip masks reach by depth, so the parent is marked too.</summary>
    public int Depth { get => depth; set { if (depth != value) { depth = value; MarkChanged(); Parent?.MarkChanged(); } } }
    public int? ClipDepth { get => rare?.ClipDepth; set { if (ClipDepth != value) { Rare.ClipDepth = value; Parent?.Children.ClipDepthChanged(); MarkChanged(); Parent?.MarkChanged(); } } }
    public bool MatrixLocked, ColorLocked;
    /// <summary>The script mask; the old and the new mask object are marked as well (a mask object is not drawn).</summary>
    public AsDisplayObject MaskObject
    {
        get => rare?.MaskObject;
        set { var old = MaskObject; if (old == value) return; old?.MarkChanged(); Rare.MaskObject = value; value?.MarkChanged(); MarkChanged(true); }
    }
    /// <summary>The display object this one is the script mask of (DisplayObject::IsUsedAsMask).</summary>
    public AsDisplayObject MaskOwner { get => rare?.MaskOwner; set { if (value != null || rare != null) Rare.MaskOwner = value; if (value != null) MarkLent(); } }
    /// <summary>
    /// DisplayObject.scrollRect, kept as set. In the client (Scaleform) a window shifts and clips what the object draws:
    /// SetScrollRect 0x1425f5a70 (sfr_gfx_06.cpp:1723) stores it, and SetMatrix 0x1425f5010 (sfr_gfx_06.cpp:1583-1597)
    /// draws the object with the matrix translated by (-x, -y) and clipped to (0, 0, w, h) of its own space. GetMatrix
    /// 0x1425f2210 and the world matrix leave the scroll out, so x, y, localToGlobal and the bounds read as without a
    /// window. The mouse walk (TransformPointToLocalAndCheckBounds 0x1425f74f0, sfr_gfx_06.cpp:1831) tests the point
    /// against the window's size before the scroll, then hands the children the point with the scroll added. The getter
    /// (0x142452a80, sfr_as3_07.cpp:1682) rounds each value to a whole pixel (IRound); a script mask and a window exclude
    /// each other (SetMask 0x1425f4a10, sfr_gfx_06.cpp:1449).
    /// Not drawn here: no movie of either data set sets it (0 of 1357 KMS movies, 0 of 1335 GMS2 movies), so the view
    /// neither shifts nor clips by it. Only the hit test's size check (Player) reads it; the scroll shift and the getter
    /// rounding are not ported.
    /// </summary>
    public RectD? ScrollRect { get => rare?.ScrollRect; set { if (value != null || rare != null) Rare.ScrollRect = value; } }
    public object Filters { get => rare?.ScriptFilters; set { if (Filters != value) { Rare.ScriptFilters = value; MarkChanged(); } } }
    /// <summary>The filters of the timeline placement that made the object (PlaceObject3's filter list), for the renderer.</summary>
    public JsonArray PlaceFilters { get => placeFilters; set { if (placeFilters != value) { placeFilters = value; MarkChanged(); } } }
    public string Blend { get => blend; set { if (blend != value) { blend = value; MarkChanged(true); } } }

    static bool Same(Mat a, Mat b) => a.A == b.A && a.B == b.B && a.C == b.C && a.D == b.D && a.Tx == b.Tx && a.Ty == b.Ty;

    // ---- change marks (the renderer's sync skips what is unmarked) ---------------------------------------------------
    // The port of the client's per-node change bits (Render::Change_*, render_constants.h:60): MovieImpl::Advance
    // (sfr_gfx_01i.cpp:3869) updates the render nodes every frame, and MovieImpl::Capture(onChangeOnly) (:4142) takes a
    // snapshot only when RenderContext.HasChanges(). Own stands for a node's own bits (Change_Matrix, Change_CxForm,
    // Change_Visible, Change_Shape, Change_IsMask; Change_ChildInsert / Change_ChildRemove on the parent). Deep stands for
    // the states a subtree inherits (Change_State_Scale9, Change_State_BlendMode, Change_State_MaskNode), and is also set
    // for a matrix, since text is laid out at the screen scale. Subtree marks the ancestors of a marked object, so the
    // sync reaches it from the stage. The sync redoes the whole of an Own object, so the bits are not split further.

    [Flags] enum Marks : byte { Own = 1, Subtree = 2, Deep = 4 }
    Marks marks = Marks.Own | Marks.Subtree | Marks.Deep;      // a new object is drawn in full the first time
    /// <summary>The object a mark goes up to when there is no parent: the button whose state this object is.</summary>
    internal AsDisplayObject MarkOwner;
    /// <summary>The object above this one in the drawn tree: its parent, or the button whose state it is (<see cref="MarkOwner"/>).</summary>
    public AsDisplayObject DrawnParent => Parent ?? MarkOwner;

    /// <summary>This object's own drawn state changed since the renderer last cleared the marks.</summary>
    public bool ChangedSelf => (marks & Marks.Own) != 0;
    /// <summary>This object or something under it changed (every ancestor of a marked object has this).</summary>
    public bool ChangedBelow => (marks & Marks.Subtree) != 0;
    /// <summary>Everything under this object is to be drawn again (its matrix, symbol or blend changed, or it was added).</summary>
    public bool ChangedDeep => (marks & Marks.Deep) != 0;

    /// <summary>
    /// Marks the object changed (and, with <paramref name="deep"/>, everything under it) and every ancestor as having a
    /// change below; the walk up stops at the first ancestor already marked, so a frame's marks cost O(depth) once.
    /// </summary>
    public void MarkChanged(bool deep = false)
    {
        Changes++;
        if (Class?.Runtime is { } rt) { rt.DisplayMarks++; if (rt.TimelineDepth == 0) rt.Touches++; }
        marks |= deep ? Marks.Own | Marks.Subtree | Marks.Deep : Marks.Own | Marks.Subtree;
        for (var p = Parent ?? MarkOwner; p != null && (p.marks & Marks.Subtree) == 0; p = p.Parent ?? p.MarkOwner) p.marks |= Marks.Subtree;
        BoundsChanged();
    }

    /// <summary>Counts the marks made on any display object (a renderer with nothing new since its last pass reads it unchanged).</summary>
    public static long Changes;

    /// <summary>The renderer has drawn this object's current state.</summary>
    public void ClearMarks() => marks = 0;
    /// <summary>Set to <see cref="Player"/>'s current advance epoch when this object or a descendant is a playing multi-frame clip.</summary>
    internal uint AdvanceEpoch;
    /// <summary>
    /// Set when the object may have reached a script: a container getter handed it out (getChildAt, removeChildAt,
    /// getChildByName, getObjectsUnderPoint) or an event was dispatched with it as the target. A timeline shape without the
    /// mark has no script reference, so its clip can place it again when the timeline comes back to its placement
    /// (<see cref="AsMovieClip.Spares"/>).
    /// </summary>
    internal bool Seen;
    public bool CacheAsBitmapFlag;
    /// <summary>InteractiveObjectEx.setHitTestDisable: point tests skip the object (counted in the runtime's HitMarks).</summary>
    public bool HitTestDisabled { get => hitTestDisabled; set { if (hitTestDisabled != value) { hitTestDisabled = value; if (Class?.Runtime is { } rt) rt.HitMarks++; } } }
    bool hitTestDisabled;
    /// <summary>
    /// DisplayObject::Mask_ExecutionAborted: one of this object's listeners threw during a dispatch (EventDispatcher::Dispatch,
    /// sfr_as3_09.cpp, sets it on the phase's object when DispatchSingleEvent returns false). Never cleared; the movie's
    /// advance skips this object's own timeline from then on (MovieImpl's advance loop, sfr_gfx_01i.cpp), its children
    /// still advance. The client sets the same flag after an ignored exception of a frame script or a timer
    /// (sfr_as3_17d.cpp, sfr_as3_18.cpp); those paths do not set it here.
    /// </summary>
    public bool ExecutionAborted;
    /// <summary>Free slot for the renderer (its node for this object).</summary>
    public object Tag;
    public int TopmostLevel
    {
        get => rare?.TopmostLevel ?? 0;
        set
        {
            var old = TopmostLevel;
            if (old == value) return;
            Rare.TopmostLevel = value;
            if (old == 0) System.Threading.Interlocked.Increment(ref topmostLevelCount);
            else if (value == 0) System.Threading.Interlocked.Decrement(ref topmostLevelCount);
        }
    }
    static int topmostLevelCount;
    /// <summary>How many objects (of every movie) have a topmost level: none lets the mouse walk skip looking for them. An object
    /// dropped while it has one keeps the count up, which only costs that look.</summary>
    internal static int TopmostLevelCount => System.Threading.Volatile.Read(ref topmostLevelCount);

    [AsCtor] void Ctor(object[] a) { }

    // held timeline moves come before the lock that keeps later ones out
    public void ScriptMoved() { if (MovesDue) TakeMoves(); MatrixLocked = true; }
    public void ScriptColored() { if (MovesDue) TakeMoves(); ColorLocked = true; }
    public Player P => RT.Player;

    [As] public string name { get => InstanceName ?? ""; set => InstanceName = value; }
    [As] public AsContainer parent => Parent;
    [As] public AsDisplayObject root
    {
        get
        {
            if (this is AsStage) return this;
            AsDisplayObject r = this;
            while (r.Parent != null && r.Parent is not AsStage && r.Parent is not AsLoader) r = r.Parent;
            return r.Parent != null || r == P?.Root ? r : null;
        }
    }
    [As] public AsStage stage { get { for (AsDisplayObject o = this; o != null; o = o.Parent) if (o is AsStage s) return s; return null; } }
    public bool OnStage => stage != null;

    /// <summary>DisplayObjectBase::Mask_Unloaded (sfr_gfx_06.cpp:900-910, OnEventUnload): set when the timeline or
    /// Loader.unload removes the object, cleared when AddChild / InsertByDepth puts it back (sfr_as3_16z.cpp:151, :173;
    /// AvmDisplayObj::OnAdded, sfr_as3_18.cpp:3598). AS3 removeChild does not set it (AvmDisplayObjContainer::RemoveChild,
    /// sfr_as3_18.cpp:3367-3399).</summary>
    internal bool Unloaded;

    internal static void MarkUnloaded(AsDisplayObject o)
    {
        if (o.OnStage) return;
        o.Unloaded = true;
        if (o is AsContainer c)
            for (int i = 0; i < c.Children.Count; i++) MarkUnloaded(c.Children[i]);
    }

    internal static void ClearUnloaded(AsDisplayObject o)
    {
        o.Unloaded = false;
        if (o is AsContainer c)
            for (int i = 0; i < c.Children.Count; i++) ClearUnloaded(c.Children[i]);
    }

    // What the setters do with a value that is no finite number is the client's (DisplayObjectBase, sfr_gfx_06.cpp): x, y, z
    // ignore NaN and take an infinity as 0 (:1186, :1203, :1220); the scales ignore all three (:1238, :1272, :1306); width and
    // height ignore NaN and -infinity and take +infinity as 0 (:1142, :1099); alpha ignores NaN (:1020). The rotations ignore
    // NaN (:1334, :1366, :1382), and an infinite one gives a matrix that is not valid, which is not set.
    [As] public double x { get => GetX(); set { if (double.IsNaN(value)) return; SetX(value); } }
    [As] public double y { get => GetY(); set { if (double.IsNaN(value)) return; SetY(value); } }
    // DisplayObject::xGet / xSet go through the virtual GetX / SetX (sfr_as3_07.cpp:963); a text field overrides them
    // (TextField::GetX, sfr_gfx_03e.cpp:760; TextField::SetX, sfr_gfx_03f.cpp:861).
    protected virtual double GetX() => Matrix.Tx;
    protected virtual double GetY() => Matrix.Ty;
    protected virtual void SetX(double v) { if (double.IsNaN(v)) return; if (double.IsInfinity(v)) v = 0; var m = Matrix; m.Tx = v; Matrix = m; ScriptMoved(); }
    protected virtual void SetY(double v) { if (double.IsNaN(v)) return; if (double.IsInfinity(v)) v = 0; var m = Matrix; m.Ty = v; Matrix = m; ScriptMoved(); }
    /// <summary>Runs after the scaleX, scaleY or rotation setter: a text field marks its position for recomputing
    /// (TextField::SetXScale / SetYScale / SetRotation set Flags_NeedUpdateGeomData, sfr_gfx_03f.cpp:882 / :911 / :422).</summary>
    protected virtual void ScaledOrRotated() { }
    // The 3x3 of the last matrix3D set, kept until a rotation, scale or z setter runs: those call UpdateTransform3D
    // (sfr_gfx_06.cpp:1903-1920), which rebuilds M34 from the properties and so replaces it. Is3D is the node flag
    // SetMatrix3D sets and Clear3D clears.
    internal double[,] Held3x3 { get => rare?.Held3x3; set { if (value != null || rare != null) Rare.Held3x3 = value; } }
    internal bool Is3D { get => rare?.Is3D ?? false; set { if (value || rare != null) Rare.Is3D = value; } }
    // The four setters below make the node 3D even at the default value: UpdateTransform3D runs unconditionally (sfr_gfx_06.cpp:1220-1233).
    [As] public double z { get => rare?.Z ?? 0; set { if (double.IsNaN(value)) return; var r = Rare; r.Z = double.IsInfinity(value) ? 0 : value; r.Held3x3 = null; r.Is3D = true; } }
    [As] public double scaleX
    {
        get { var s = Math.Sqrt(Matrix.A * Matrix.A + Matrix.B * Matrix.B); return Matrix.A * Matrix.D - Matrix.B * Matrix.C < 0 && Matrix.A < 0 ? -s : s; }
        set { if (!double.IsFinite(value)) return; var m = Matrix; (m.A, m.B) = ScaleColumn(m.A, m.B, value); Matrix = m; Held3x3 = null; ScriptMoved(); ScaledOrRotated(); }
    }
    [As] public double scaleY
    {
        get => Math.Sqrt(Matrix.C * Matrix.C + Matrix.D * Matrix.D);
        set { if (!double.IsFinite(value)) return; var m = Matrix; (m.D, m.C) = ScaleColumn(m.D, m.C, value); Matrix = m; Held3x3 = null; ScriptMoved(); ScaledOrRotated(); }
    }
    /// <summary>
    /// A column of the 2x2 (<paramref name="along"/> on the diagonal, <paramref name="across"/> off it) set to length
    /// <paramref name="value"/> with its direction kept: the scale setters' cos/sin of the held rotation, as the direction's
    /// own ratios. DisplayObjectBase::SetXScale / SetYScale (@0x1425f6760, sfr_gfx_06.cpp:1238) scale the stored matrix
    /// through ASCharacter_MatrixScaleAndRotate2x2 (:144) by the rotation's delta (0 for a scale set), so a mirrored column
    /// (along &lt; 0, across 0) keeps across exactly 0; cos/sin of atan2(0, -1) = pi left scale x 1.2e-16 there (a mask set
    /// billions of pixels wide was then no longer axis-aligned). A zero column takes the rotation 0; a length past the
    /// double range takes the trigonometric form.
    /// </summary>
    static (double Along, double Across) ScaleColumn(double along, double across, double value)
    {
        double cur = Math.Sqrt(along * along + across * across);
        if (cur == 0) return (value, 0);
        if (!double.IsFinite(cur)) { double rot = Math.Atan2(across, along); return (value * Math.Cos(rot), value * Math.Sin(rot)); }
        return (value * (along / cur), value * (across / cur));
    }
    [As] public double scaleZ { get => rare?.ScaleZ ?? 1; set { if (!double.IsFinite(value)) return; var r = Rare; r.ScaleZ = value; r.Held3x3 = null; r.Is3D = true; } }
    [As] public double rotation
    {
        get => Math.Atan2(Matrix.B, Matrix.A) * 180 / Math.PI;
        set
        {
            if (!double.IsFinite(value)) return;
            double sx = scaleX, sy = scaleY, r = value * Math.PI / 180;
            var m = Matrix; m.A = sx * Math.Cos(r); m.B = sx * Math.Sin(r); m.C = -sy * Math.Sin(r); m.D = sy * Math.Cos(r); Matrix = m; Held3x3 = null; ScriptMoved(); ScaledOrRotated();
        }
    }
    [As] public double rotationX { get => rare?.RotX ?? 0; set { if (!double.IsFinite(value)) return; var r = Rare; r.RotX = value; r.Held3x3 = null; r.Is3D = true; } }
    [As] public double rotationY { get => rare?.RotY ?? 0; set { if (!double.IsFinite(value)) return; var r = Rare; r.RotY = value; r.Held3x3 = null; r.Is3D = true; } }
    [As] public double rotationZ { get => rare?.RotZ ?? 0; set { if (double.IsFinite(value) && (value != 0 || rare != null)) Rare.RotZ = value; } }
    [As] public double alpha { get => Color.Am; set { if (double.IsNaN(value)) return; Color = Color with { Am = value }; ScriptColored(); } }
    /// <summary>
    /// DisplayObject::visibleSet -> Sprite::SetVisible -> SetVisibleFlag (sfr_as3_07.cpp:5333, sfr_gfx_05b.cpp:1065): unlike
    /// alpha, x, y, the scales and rotation (SetAcceptAnimMoves(false), sfr_gfx_06.cpp), it does not stop the timeline's moves.
    /// </summary>
    [As] public bool visible { get => IsVisible; set => SetVisible(value); }
    /// <summary>
    /// InteractiveObject::Mask_NoAdvanceGlobal (gfx_interactiveobject.h:54): set on a sprite or button hidden while the movie
    /// has noInvisibleAdvance on (<see cref="Player.NoInvisibleAdvance"/>), and handed down to the interactive objects under
    /// it. A clip with it set is off the advance list (Sprite::CheckAdvanceStatus @0x1425da750): its timeline holds its
    /// frame until it is shown again. enterFrame still reaches it (the event chains, not the advance list, send it).
    /// </summary>
    internal bool NoAdvanceGlobal;
    /// <summary>DisplayObjectBase::SetVisible: the visible flag only. Sprites and buttons also stop or restart their advance.</summary>
    public virtual void SetVisible(bool visible) => IsVisible = visible;
    /// <summary>InteractiveObject::PropagateNoAdvanceGlobalFlag (@0x14251f5c0): nothing under a plain object.</summary>
    internal virtual void PropagateNoAdvanceGlobal() { }
    /// <summary>The advance list update after <see cref="NoAdvanceGlobal"/> changed (ModifyOptimizedPlayListLocal).</summary>
    internal virtual void AdvanceStatusChanged() { }
    /// <summary>
    /// Sprite::SetVisible (@0x1425dd1a0) and Button::SetVisible (@0x1425df670): the flag, then with the movie's
    /// noInvisibleAdvance a hidden object stops advancing and a shown one starts again. The state goes down to the children
    /// only when the parent's own is clear; showing a clip clears its children's too, a hidden child's included.
    /// </summary>
    protected void SetVisibleNoAdvance(bool visible)
    {
        IsVisible = visible;
        bool noAdvance = !visible && P is { NoInvisibleAdvance: true };
        if (noAdvance == NoAdvanceGlobal) return;
        NoAdvanceGlobal = noAdvance;
        AdvanceStatusChanged();
        if (Parent != null && !Parent.NoAdvanceGlobal) PropagateNoAdvanceGlobal();
    }
    /// <summary>The parent's state to one child and down from it (Sprite::PropagateNoAdvanceGlobalFlag @0x1425dc3e0).</summary>
    protected void PropagateNoAdvanceTo(AsDisplayObject child)
    {
        if (child is not AsInteractiveObject) return;
        child.NoAdvanceGlobal = NoAdvanceGlobal;
        child.PropagateNoAdvanceGlobal();
        child.AdvanceStatusChanged();
    }
    [As] public string blendMode { get => Blend; set => Blend = value ?? "normal"; }
    [As] public bool cacheAsBitmap { get => CacheAsBitmapFlag; set => CacheAsBitmapFlag = value; }
    [As] public object opaqueBackground { get => rare?.OpaqueBackground; set { if (value != null || rare != null) Rare.OpaqueBackground = value; } }
    /// <summary>
    /// DisplayObject.filters, by value as Flash keeps it: the set stores copies of the list and its filters (null or an
    /// empty list clears them, the placement's too: Common.deleteAllFilters ends in filters = null), the get hands back
    /// copies (changing the array or a filter in it changes nothing drawn until it is set again) and, before script set
    /// any, the placement's filters, so reading, changing and setting the list back keeps them.
    /// </summary>
    [As] public object filters
    {
        get => Filters is AsArray a ? AsBitmapFilter.CopyList(RT, a.Items) : AsBitmapFilter.FromPlacement(RT, PlaceFilters);
        set => Filters = AsBitmapFilter.CopyList(RT, (value as AsArray)?.Items);
    }
    [As] public AsDisplayObject mask
    {
        get => MaskObject;
        set
        {
            // the same mask again changes nothing but the clip depths, which a timeline may have placed anew
            if (value != null && value != this && MaskObject == value) { ResetClipDepth(); value.ResetClipDepth(); }
            else SetMask(value);
        }
    }
    /// <summary>
    /// DisplayObject::SetMask @0x1425f4a10 (sfr_gfx_06.cpp:1441, maskSet sfr_as3_07.cpp:3135) with SetMaskOwner
    /// @0x1425f4d00 (:1496): a script mask overrides the timeline's (both lose their clip depth), and an object has one
    /// mask or is the mask of one object, never both. So the scroll window goes, an object that was a mask leaves its owner,
    /// a mask that served another object leaves that one unmasked, and the mask loses a mask of its own.
    /// An object as its own mask makes the client call SetMask and SetMaskOwner in turn without end; here it has no mask.
    /// </summary>
    void SetMask(AsDisplayObject value)
    {
        ResetClipDepth();
        if (value != null)
        {
            ScrollRect = null;
            value.ResetClipDepth();
        }
        if (MaskObject is { } old) { old.MaskOwner = null; MaskObject = null; }
        MaskOwner?.SetMask(null);
        if (value == null || value == this) return;
        value.MaskOwner?.SetMask(null);
        if (value.MaskObject != null) value.SetMask(null);
        MaskObject = value;
        value.MaskOwner = this;
    }
    /// <summary>DisplayObject::ResetClipDepth @0x1425f3ca0 (sfr_gfx_06.cpp:944): a timeline mask becomes a plain child.</summary>
    void ResetClipDepth() { if (ClipDepth is not (null or 0)) ClipDepth = null; }
    [As] public AsRectangle scrollRect
    {
        get => ScrollRect is { } r ? AsRectangle.New(RT, r) : null;
        // SetScrollRect @0x1425f5a70 (sfr_gfx_06.cpp:1723): any set takes the script mask off, and a mask gets no window
        set
        {
            if (MaskObject != null) SetMask(null);
            if (MaskOwner == null) ScrollRect = value == null ? null : value.R;
        }
    }
    /// <summary>DisplayObject::scale9GridGet (sfr_as3_07.cpp:1617): a new Rectangle of the node's grid, null without one. A
    /// symbol's DefineScale9Grid is that grid from the start, until a setter replaces it (scale9GridSet, sfr_as3_07.cpp:1833).</summary>
    [As] public AsRectangle scale9Grid
    {
        get
        {
            // a new Rectangle per get, null for an empty grid (sfr_as3_07.cpp:1617-1630)
            var g = rare is { Scale9Set: true } r ? r.Scale9Own : Symbol?["scale9"] is JsonObject o ? SymbolScope.Rect(o) : default;
            return g.W <= 0 || g.H <= 0 ? null : AsRectangle.New(RT, g);
        }
        // scale9GridSet copies the rectangle (sfr_as3_07.cpp:1833-1848); null clears
        set { var r = Rare; r.Scale9Own = value == null ? default : value.R; r.Scale9Set = true; }
    }
    [As] public AsTransform transform
    {
        get { var t = (AsTransform)RT.GetClass("flash.geom.Transform").Construct(this); return t; }
        set { if (value?.Owner != null) { Matrix = value.Owner.Matrix; Color = value.Owner.Color; ScriptMoved(); ScriptColored(); } }
    }
    [As] public AsObject loaderInfo => P?.LoaderInfoFor(this);
    [As] public AsObject accessibilityProperties { get => rare?.AccessibilityProperties; set { if (value != null || rare != null) Rare.AccessibilityProperties = value; } }

    // ---- geometry -----------------------------------------------------------------------------------------

    /// <summary>Bounds of this object's own content and children, in its own coordinates.</summary>
    public virtual RectD LocalBounds()
    {
        var r = RectD.None;
        if (Symbol?["bounds"] is JsonObject b) r = SymbolScope.Rect(b);
        return r;
    }

    bool boundsKept;
    long boundsSizes;
    RectD boundsMemo;

    /// <summary>
    /// <see cref="LocalBounds"/>, kept per object until one of its inputs changes, so that a container's bounds, which hold
    /// all of its descendants', are made again only along the path of a change. Every input of LocalBounds clears it:
    /// a mark (<see cref="MarkChanged"/>: the matrix, symbol, child list, a button state, a text box, a bitmap's data) and a
    /// graphics path (<see cref="BoundsChanged"/>); a bitmap data's size, which has no owner to clear, moves
    /// <see cref="BoundsMemo.Sizes"/>, which ends every kept answer. A kept container answer holds kept answers of all its
    /// children (they are made with it), so the clearing walk up stops at the first ancestor with none kept.
    /// </summary>
    internal RectD MemoBounds()
    {
        if (BoundsMemo.Off) return LocalBounds();
        long sizes = BoundsMemo.Sizes;
        if (!boundsKept || boundsSizes != sizes)
        {
            boundsMemo = LocalBounds(); boundsSizes = sizes; boundsKept = true;
            BoundsMemo.Made++;
        }
        return boundsMemo;
    }

    /// <summary>The stage point is in the object's bounds and in those of its script mask. From the kept bounds, without a shape test.</summary>
    public bool CoversPoint(double gx, double gy)
    {
        var (lx, ly) = GlobalToLocal(gx, gy);
        return MemoBounds().Contains(lx, ly) && (MaskObject is not { } m || m.CoversPoint(gx, gy));
    }

    /// <summary>Ends the kept bounds of this object and of every ancestor holding them (the parent, or the button whose
    /// state this is, and both when a state object also has a parent).</summary>
    internal void BoundsChanged()
    {
        for (var o = this; o != null && o.boundsKept; o = o.Parent ?? o.MarkOwner)
        {
            o.boundsKept = false;
            if (o.Parent != null) o.MarkOwner?.BoundsChanged();
        }
    }

    public Mat ToGlobalMatrix()
    {
        var m = Matrix;
        for (var p = Parent; p != null; p = p.Parent) m = m.Then(p.Matrix);
        return m;
    }

    public (double X, double Y) LocalToGlobal(double x, double y) => ToGlobalMatrix().Apply(x, y);
    public (double X, double Y) GlobalToLocal(double x, double y) => ToGlobalMatrix().Inverse().Apply(x, y);

    public RectD GetBounds(AsDisplayObject space)
    {
        var lb = LocalBounds();
        if (lb.IsEmpty) return lb;
        var toGlobal = ToGlobalMatrix();
        var m = space == null ? toGlobal : toGlobal.Then(space.ToGlobalMatrix().Inverse());
        return m.Apply(lb);
    }

    [As] public AsRectangle getBounds(AsDisplayObject targetCoordinateSpace)
    {
        var r = GetBounds(targetCoordinateSpace ?? this);
        if (r.IsEmpty) { var (x0, y0) = (targetCoordinateSpace == null ? Mat.Identity : ToGlobalMatrix().Then(targetCoordinateSpace.ToGlobalMatrix().Inverse())).Apply(0, 0); return AsRectangle.New(RT, x0, y0, 0, 0); }
        return AsRectangle.New(RT, r);
    }
    [As] public AsRectangle getRect(AsDisplayObject targetCoordinateSpace) => getBounds(targetCoordinateSpace);

    RectD BoundsInParent() { var lb = LocalBounds(); return lb.IsEmpty ? lb : Matrix.Apply(lb); }

    /// <summary>A size as Scaleform answers it: DisplayObjectBase::GetWidth / GetHeight (@0x1425f2a40 / @0x1425f1f60,
    /// sfr_gfx_06.cpp:634-638 / :466-470) take the float bounds in twips, floor their size and turn it into pixels; the AS3
    /// getters (sfr_as3_07.cpp:957 widthGet, :891 heightGet) hand that on. A scaled symbol's size can be a fraction of a twip
    /// over a whole one (a 60 px frame at scale 1.567 = 94.02 px, 94 px in Scaleform), which CLIK lists measure their cells
    /// with. The float cast is the client's RectF: a size a hair under a whole twip from double rounding stays whole.</summary>
    internal static double WholeTwips(double px) => Math.Floor((double)(float)(px * 20.0)) / 20.0;

    [As] public double width
    {
        get { var r = BoundsInParent(); return r.IsEmpty ? 0 : WholeTwips(r.W); }
        set
        {
            var lb = LocalBounds(); if (lb.IsEmpty || lb.W == 0 || double.IsNaN(value) || double.IsNegativeInfinity(value)) return;
            if (double.IsPositiveInfinity(value)) value = 0;
            double rot = rotation; double sy = scaleY;
            scaleX = value / lb.W;
            if (rot != 0) { rotation = rot; }
            _ = sy;
        }
    }
    [As] public double height
    {
        get { var r = BoundsInParent(); return r.IsEmpty ? 0 : WholeTwips(r.H); }
        set { var lb = LocalBounds(); if (lb.IsEmpty || lb.H == 0 || double.IsNaN(value) || double.IsNegativeInfinity(value)) return; scaleY = double.IsPositiveInfinity(value) ? 0 : value / lb.H; }
    }

    [As] public AsPoint localToGlobal(AsPoint p) { var (x, y) = LocalToGlobal(p.x, p.y); return AsPoint.New(RT, x, y); }
    [As] public AsPoint globalToLocal(AsPoint p) { var (x, y) = GlobalToLocal(p.x, p.y); return AsPoint.New(RT, x, y); }
    [As] public double mouseX => GlobalToLocal(P?.MouseX ?? 0, P?.MouseY ?? 0).X;
    [As] public double mouseY => GlobalToLocal(P?.MouseX ?? 0, P?.MouseY ?? 0).Y;

    [As] public bool hitTestPoint(double x, double y, bool shapeFlag = false) => GetBounds(null).Contains(x, y);
    [As] public bool hitTestObject(AsDisplayObject o)
    {
        if (o == null) return false;
        var a = GetBounds(null); var b = o.GetBounds(null);
        return !a.IsEmpty && !b.IsEmpty && a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;
    }

    /// <summary>Whether the point (stage coordinates) is on this object's own drawn content (not its children).</summary>
    public virtual bool HitsContent(double gx, double gy)
    {
        var lb = base_LocalContent();
        if (lb.IsEmpty) return false;
        var (lx, ly) = GlobalToLocal(gx, gy);
        return lb.Contains(lx, ly);
    }
    protected virtual RectD base_LocalContent() => Symbol?["bounds"] is JsonObject b ? SymbolScope.Rect(b) : RectD.None;

    public bool EffectivelyVisible { get { for (AsDisplayObject o = this; o != null; o = o.Parent) if (!o.IsVisible) return false; return true; } }

    public override string DefaultString() => "[object " + (Class?.LocalName ?? "DisplayObject") + "]";
}

[AsClass("flash.display.InteractiveObject", "flash.display.DisplayObject")]
public class AsInteractiveObject : AsDisplayObject
{
    [As] public bool mouseEnabled { get; set; } = true;
    [As] public bool doubleClickEnabled { get; set; }
    public bool? TabEnabledSet { get => RareOrNull?.TabEnabledSet; set { if (value != null || RareOrNull != null) Rare.TabEnabledSet = value; } }
    [As] public bool tabEnabled { get => TabEnabledSet ?? DefaultTabEnabled; set => TabEnabledSet = value; }
    protected virtual bool DefaultTabEnabled => false;
    [As] public int tabIndex { get => RareOrNull?.TabIndex ?? -1; set { if (value != -1 || RareOrNull != null) Rare.TabIndex = value; } }
    [As] public object focusRect { get => RareOrNull?.FocusRect; set { if (value != null || RareOrNull != null) Rare.FocusRect = value; } }
    [As] public AsObject contextMenu { get => RareOrNull?.ContextMenu; set { if (value != null || RareOrNull != null) Rare.ContextMenu = value; } }
    [As] public AsObject accessibilityImplementation { get => RareOrNull?.AccessibilityImplementation; set { if (value != null || RareOrNull != null) Rare.AccessibilityImplementation = value; } }
    [As] public bool needsSoftKeyboard { get => RareOrNull?.NeedsSoftKeyboard ?? false; set { if (value || RareOrNull != null) Rare.NeedsSoftKeyboard = value; } }
    [As] public AsObject softKeyboardInputAreaOfInterest { get => RareOrNull?.SoftKeyboardArea; set { if (value != null || RareOrNull != null) Rare.SoftKeyboardArea = value; } }
    [As] public bool requestSoftKeyboard() => false;
}

[AsClass("flash.display.DisplayObjectContainer", "flash.display.InteractiveObject")]
public class AsContainer : AsInteractiveObject
{
    /// <summary>The children in display order; every change to the list marks this container (and an added child in full).</summary>
    public readonly ChildList Children;
    public AsContainer() { Children = new ChildList(this); }
    [As] public bool mouseChildren { get; set; } = true;
    [As] public bool tabChildren { get; set; } = true;
    [As] public int numChildren => Children.Count;
    [As] public AsObject textSnapshot => null;

    public override RectD LocalBounds()
    {
        // before a child's bounds are kept: the moves mark the children, which would end them again under this answer
        (this as AsMovieClip)?.SettleMoves();
        var r = base.LocalBounds();
        if (this is AsMovieClip || this is AsSprite) r = OwnGraphicsBounds();
        foreach (var c in Children)
        {
            var cb = c.MemoBounds();
            if (cb.IsEmpty) continue;
            r = r.Union(c.Matrix.Apply(cb));
        }
        return r;
    }

    protected virtual RectD OwnGraphicsBounds() => RectD.None;

    /// <summary>
    /// What this object shows, in its own coordinates: <see cref="LocalBounds"/> without the hidden children and the timeline masks, and
    /// with every child a clip-depth mask covers cut to the mask's rectangle. A scrolled panel keeps all of its content under a mask, so
    /// its full bounds (what the movie's width and height read) are the content's, not the window's. UI layout only: it walks the
    /// subtree every call, and hit tests keep using the full bounds.
    /// </summary>
    public RectD VisibleBounds()
    {
        var r = base.LocalBounds();
        if (this is AsMovieClip || this is AsSprite) r = OwnGraphicsBounds();
        // the renderer's mask rules (As3View.SyncChildren): a timeline mask is a child with a clip depth that was not added by script
        // (Depth int.MinValue), and its range ends at the first child deeper than the clip depth
        RectD mask = RectD.None;
        int maskEnd = 0;
        bool inMask = false;
        for (int i = 0; i < Children.Count; i++)
        {
            var k = Children[i];
            if (k == null) continue;
            if (inMask && k.Depth > maskEnd) inMask = false;
            if (k.ClipDepth is > 0 and var clip && k.Depth != int.MinValue)
            {
                mask = k.Matrix.Apply(k is AsContainer kc ? kc.VisibleBounds() : k.LocalBounds());
                maskEnd = clip;
                inMask = true;
                continue;
            }
            if (!k.IsVisible || k.MaskOwner != null) continue;
            var kb = k is AsContainer cc ? cc.VisibleBounds() : k.LocalBounds();
            if (kb.IsEmpty) continue;
            kb = k.Matrix.Apply(kb);
            if (inMask)
            {
                double x0 = Math.Max(kb.X, mask.X), y0 = Math.Max(kb.Y, mask.Y), x1 = Math.Min(kb.X + kb.W, mask.X + mask.W), y1 = Math.Min(kb.Y + kb.H, mask.Y + mask.H);
                if (mask.IsEmpty || x1 <= x0 || y1 <= y0) continue;
                kb = new RectD(x0, y0, x1 - x0, y1 - y0);
            }
            r = r.Union(kb);
        }
        return r;
    }

    [As] public AsDisplayObject addChild(AsDisplayObject child) => addChildAt(child, child?.Parent == this ? Children.Count - 1 : Children.Count);

    [As] public AsDisplayObject addChildAt(AsDisplayObject child, int index)
    {
        if (child == null) throw RT.TypeError("Error #2007: Parameter child must be non-null.");
        if (child == this) throw RT.ArgumentError("Error #2024: An object cannot be added as a child of itself.");
        for (var p = Parent; p != null; p = p.Parent) if (p == child) throw RT.ArgumentError("Error #2150: An object cannot be added as a child to one of it's children.");
        if (index < 0 || index > Children.Count) throw RT.RangeError("Error #2006: The supplied index is out of bounds.");
        if (child.Parent == this)
        {
            Children.Remove(child);
            Children.Insert(Math.Min(index, Children.Count), child);
            return child;
        }
        child.Parent?.RemoveChildInternal(child, true);
        Children.Insert(index, child);
        child.Parent = this;
        ClearUnloaded(child);
        child.Send("flash.events.Event", "added", true);
        if (OnStage) P?.AddedToStage(child);
        return child;
    }

    /// <summary>Puts a timeline child in depth order among the other timeline children: before the first one of a greater
    /// depth. A script-added child (Depth int.MinValue here) never counts, as DisplayList::FindDisplayIndex skips the
    /// client's INVALID_DEPTH (-1) on every path (sfr_gfx_06c.cpp:73; timeline depths are never below 0).</summary>
    public void InsertByDepth(AsDisplayObject child)
    {
        int idx = Children.Count;
        for (int i = 0; i < Children.Count; i++)
            if (Children[i].Depth != int.MinValue && Children[i].Depth > child.Depth) { idx = i; break; }
        Children.Insert(idx, child);
        child.Parent = this;
        ClearUnloaded(child);
    }

    /// <summary>
    /// AvmDisplayObjContainer::RemoveChild / RemoveChildAt (@0x142522570, @0x1425226a0): the entry leaves the display list
    /// first, then "removed" goes to the child (bubbling through the old parent, which it still names) and
    /// "removedFromStage" down its branch (AvmDisplayObj::OnRemoved @0x14251ace0), and only then is the parent cleared.
    /// A "removed" listener so sees the container without the child (numChildren already one less), unlike Flash Player.
    /// A child not in the list (FindDisplayIndex below 0) returns with no events and its parent left alone, so a listener
    /// that removes the child again, or adds it elsewhere, does not send "removed" a second time.
    /// </summary>
    internal void RemoveChildInternal(AsDisplayObject child, bool events)
    {
        bool onStage = OnStage;
        if (!Children.Remove(child)) return;
        if (events)
        {
            child.Send("flash.events.Event", "removed", true);
            if (onStage) P?.RemovedFromStage(child);
        }
        child.Parent = null;
        if (P?.Focus == child || (P?.Focus is AsDisplayObject f && IsAncestorOf(child, f))) P?.ClearFocusSilently();
    }

    static bool IsAncestorOf(AsDisplayObject a, AsDisplayObject d) { for (var p = d.Parent; p != null; p = p.Parent) if (p == a) return true; return false; }

    /// <summary>
    /// GFx DisplayObjectContainer::removeChild @0x142451dc0: a null child is TypeError 2007; a child of another container
    /// is returned unchanged with no error (AvmDisplayObjContainer::RemoveChild @0x142522570 finds no index and returns),
    /// where Flash Player throws ArgumentError 2025. Movies rely on it (MessageBox.popDown removes the box from both popup
    /// canvases).
    /// </summary>
    [As] public AsDisplayObject removeChild(AsDisplayObject child)
    {
        if (child == null) throw RT.TypeError("Error #2007: Parameter child must be non-null.");
        if (child.Parent == this) RemoveChildInternal(child, true);
        return child;
    }

    [As] public AsDisplayObject removeChildAt(int index)
    {
        if (index < 0 || index >= Children.Count) throw RT.RangeError("Error #2006: The supplied index is out of bounds.");
        var c = Children[index]; c.Seen = true; RemoveChildInternal(c, true); return c;
    }

    [As] public void removeChildren(int beginIndex = 0, int endIndex = int.MaxValue)
    {
        endIndex = Math.Min(endIndex, Children.Count - 1);
        for (int i = endIndex; i >= beginIndex; i--) RemoveChildInternal(Children[i], true);
    }

    [As] public AsDisplayObject getChildAt(int index)
    {
        if (index < 0 || index >= Children.Count) throw RT.RangeError("Error #2006: The supplied index is out of bounds.");
        var c = Children[index]; c.Seen = true; return c;
    }
    [As] public AsDisplayObject getChildByName(string name)
    {
        var c = Children.FirstOrDefault(c => c.InstanceName == name);
        if (c != null) c.Seen = true;
        return c;
    }
    [As] public int getChildIndex(AsDisplayObject child)
    {
        int i = Children.IndexOf(child);
        if (i < 0) throw RT.ArgumentError("Error #2025: The supplied DisplayObject must be a child of the caller.");
        return i;
    }
    /// <summary>
    /// GFx DisplayObjectContainer::setChildIndex @0x142452d20 (sfr_as3_07.cpp:4408): a negative index is 0, then
    /// AvmDisplayObjContainer::SetChildIndex (sfr_as3_19.cpp:3017) moves the child only when the index is below the child
    /// count and the child is in this container's list; else nothing, where Flash Player throws ArgumentError 2025 or
    /// RangeError 2006. ShopPriceButton.updatePrice calls it on its strike line with the line itself as the child. A null
    /// child keeps the error it had (the thunk's null handling is not read).
    /// </summary>
    [As] public void setChildIndex(AsDisplayObject child, int index)
    {
        if (child == null) throw RT.ArgumentError("Error #2025: The supplied DisplayObject must be a child of the caller.");
        if (index < 0) index = 0;
        if (index >= Children.Count || child.Parent != this) return;
        Children.Remove(child); Children.Insert(index, child);
    }
    [As] public void swapChildren(AsDisplayObject a, AsDisplayObject b)
    {
        int i = getChildIndex(a), j = getChildIndex(b);
        Children[i] = b; Children[j] = a;
    }
    [As] public void swapChildrenAt(int i, int j) { var a = getChildAt(i); var b = getChildAt(j); Children[i] = b; Children[j] = a; }
    [As] public bool contains(AsDisplayObject child) { for (var o = child; o != null; o = o.Parent) if (o == this) return true; return false; }
    [As] public AsArray getObjectsUnderPoint(AsPoint p) => new(RT, P?.ObjectsUnder(this, p.x, p.y) ?? new List<object>());
    [As] public bool areInaccessibleObjectsUnderPoint(AsPoint p) => false;
    [As] public void stopAllMovieClips() { }
}

[AsClass("flash.display.Sprite", "flash.display.DisplayObjectContainer")]
public class AsSprite : AsContainer
{
    AsGraphics graphicsObj;
    [As] public AsGraphics graphics => graphicsObj ??= AsGraphics.For(RT, this);
    public AsGraphics GraphicsOrNull => graphicsObj;
    [As] public bool buttonMode { get; set; }
    [As] public bool useHandCursor { get; set; } = true;
    public AsSprite HitAreaObject;
    [As] public AsSprite hitArea { get => HitAreaObject; set { if (HitAreaObject != null) HitAreaObject.IsHitAreaOf = null; HitAreaObject = value; if (value != null) { value.IsHitAreaOf = this; value.MarkLent(); } } }
    public AsSprite IsHitAreaOf;
    /// <summary>
    /// Sprite::dropTargetGet (sfr_as3_07.cpp:3619): the topmost entity under the last mouse position with every object
    /// tested and this sprite ignored (MovieImpl::GetTopMostEntity(mouse, 0, true, this)), or null. A movie on a shared
    /// stage (<see cref="Player.DropStage"/>) asks that stage, which searches every movie on it.
    /// </summary>
    [As] public AsDisplayObject dropTarget => P == null ? null
        : P.DropStage != null ? P.DropStage.DropTarget(P, this) : P.GetTopMostEntity(P.MouseX, P.MouseY, true, this);
    [As] public AsObject soundTransform { get; set; }
    [As] public void startDrag(bool lockCenter = false, AsRectangle bounds = null) => P?.StartDrag(this, lockCenter, bounds?.R);
    [As] public void stopDrag() => P?.StopDrag(this);
    [As] public void startTouchDrag(int id, bool lockCenter = false, AsRectangle bounds = null) { }
    [As] public void stopTouchDrag(int id) { }
    protected override bool DefaultTabEnabled => buttonMode;
    protected override RectD OwnGraphicsBounds() => graphicsObj?.Bounds ?? RectD.None;
    public override void SetVisible(bool visible) => SetVisibleNoAdvance(visible);
    internal override void PropagateNoAdvanceGlobal()
    {
        var c = Children;
        for (int i = 0; i < c.Count; i++) PropagateNoAdvanceTo(c[i]);
    }
    /// <summary>The script drawing by its filled paths, as Sprite::PointTestLocal tests it with HitTest_TestShape
    /// (DrawingContext::DefPointTestLocal @0x1425ff270): the mouse walk, script masks, hit areas and
    /// getObjectsUnderPoint (sfr_as3_18.cpp:1261) all test the shape, so a transparent corner of a drawn shape is not hit.</summary>
    public override bool HitsContent(double gx, double gy)
    {
        if (graphicsObj is { HasDrawing: true })
        {
            var (lx, ly) = GlobalToLocal(gx, gy);
            if (graphicsObj.Drawing.PointTest(lx, ly, true)) return true;
        }
        return false;
    }
}

/// <summary>A movie clip: a sprite with a timeline from the movie's layout (frames, labels, placements, frame scripts).</summary>
[AsClass("flash.display.MovieClip", "flash.display.Sprite", Dynamic = true)]
public class AsMovieClip : AsSprite
{
    Timeline tl;
    bool playing = true;
    internal bool TrackedPlaying;
    /// <summary>True when this clip's timeline advances each frame (MovieImpl::AdvanceFrame's optimized play list criterion),
    /// unless a listener of it threw (<see cref="AsDisplayObject.ExecutionAborted"/>: the advance loop skips it).</summary>
    internal bool CanAdvance => playing && !ExecutionAborted && !NoAdvanceGlobal && tl != null && tl.Frames > 1;
    void TrackPlaying() { if (CanAdvance) P?.RegisterPlaying(this); }
    // a clip shown again goes back on the advance list from the frame it held; a hidden one leaves it on the next advance
    internal override void AdvanceStatusChanged() => TrackPlaying();

    /// <summary>The clip's timeline: the player sets it once, before the first frame build. A clip given a timeline with
    /// other placements forgets the objects placed by the old one (<see cref="Live"/> is by the old placement index): they
    /// stay its children, and the new timeline places its own.</summary>
    public Timeline TL
    {
        get => tl;
        set
        {
            SettleMoves();
            if (live != null && !ReferenceEquals(tl?.Placements, value?.Placements)) live = null;
            tl = value;
            TrackPlaying();
        }
    }
    public int Frame;                       // 0-based
    public bool Playing { get => playing; set { if (playing != value && Class?.Runtime is { } rt) rt.Touches++; playing = value; TrackPlaying(); } }
    // made at the first addFrameScript: most clips of a built movie have none (a tooltip builds a few hundred clips per hover)
    Dictionary<int, AsFunction> frameScripts;
    /// <summary>The frame scripts by 0-based frame (addFrameScript).</summary>
    public Dictionary<int, AsFunction> FrameScripts => frameScripts ??= new();
    /// <summary>Frame <paramref name="frame"/>'s script, without making the table for a clip that has none.</summary>
    internal bool FrameScript(int frame, out AsFunction fn)
    {
        if (frameScripts != null) return frameScripts.TryGetValue(frame, out fn);
        fn = null;
        return false;
    }
    Dictionary<int, string> scriptLabels;
    /// <summary>The error label of frame <paramref name="frame"/>'s script ("Class@frame", 1-based), made once.</summary>
    internal string ScriptLabel(int frame)
    {
        scriptLabels ??= new();
        if (!scriptLabels.TryGetValue(frame, out var s)) scriptLabels[frame] = s = $"{Class.Name}@{frame + 1}";
        return s;
    }
    // the timeline's placed objects by placement index (TL.Placements order), null where none is placed: one slot per
    // placement, made at the timeline's first frame build (a map by placement made a dictionary, its entries and its
    // buckets per clip, some 4% of the bytes a tooltip open allocates)
    AsDisplayObject[] live;
    /// <summary>The timeline's placed objects by placement index, null when no frame was built.</summary>
    internal AsDisplayObject[] Live => live;
    /// <summary><see cref="Live"/> with a slot for each of the timeline's <paramref name="placements"/> (made at the first
    /// frame build, no regrowth while a frame places them).</summary>
    internal AsDisplayObject[] LiveFor(int placements)
    {
        if (live == null || live.Length < placements) Array.Resize(ref live, placements);
        return live;
    }
    /// <summary>
    /// The plain timeline shapes this clip's timeline removed that no script can hold (<see cref="AsDisplayObject.Seen"/>
    /// unset, no name, no drawing API used), by placement: when the timeline comes back to the placement the clip places the
    /// same shape again instead of making a new one (a looping digit clip swaps a shape every frame). Made at the first one.
    /// </summary>
    internal Dictionary<JsonObject, AsShape> Spares;
    /// <summary>
    /// The clip runs where nothing draws it (it or an ancestor is hidden) and its frames only move and colour the same
    /// children (<see cref="Timeline.MovesOnly"/>): the frame counts on, but the moves wait. Each moved child has
    /// <see cref="AsDisplayObject.MovesDue"/> set, so the first read or write of its matrix or colour, a change of the child
    /// list, a goto and the first tick the clip can be seen again apply them, with the values the frames would have left.
    /// </summary>
    internal bool MovesHeld;
    /// <summary>The held frames went past the last one: a child that keeps its matrix at the first frames has the last frame's.</summary>
    internal bool HeldPastEnd;
    /// <summary>Applies the held moves (no effect when none are held).</summary>
    internal void SettleMoves() { if (MovesHeld) Player.ApplyHeldMoves(this); }
    public bool TimelineBuilt;
    public int LastScriptFrame = -1;
    internal bool ScriptQueued;             // in the player's scriptQueue (Flag_NeedExecuteFrame set)

    [As] public int currentFrame => Frame + 1;
    [As] public int totalFrames => Math.Max(1, TL?.Frames ?? 1);
    [As] public int framesLoaded => totalFrames;
    [As] public string currentLabel { get { string l = null; if (TL != null) foreach (var (f, n) in TL.Labels) if (f <= Frame) l = n; return l; } }
    [As] public string currentFrameLabel { get { if (TL != null) foreach (var (f, n) in TL.Labels) if (f == Frame) return n; return null; } }
    /// <summary>A new array per read (AS code may change it), filled without an iterator or regrowth. Its FrameLabels are
    /// the timeline's own, made once per movie and keyed by its shared label list (<see cref="Player.FrameLabels"/>):
    /// CLIK reads the labels at every state change of a button and when each component is made.</summary>
    [As] public AsArray currentLabels
    {
        get
        {
            var a = new AsArray(RT);
            if (TL?.Labels is { Count: > 0 } ls)
            {
                var p = RT.Player;
                if (p == null || !p.FrameLabels.TryGetValue(ls, out var labels) || labels.Length != ls.Count)
                {
                    labels = new AsFrameLabel[ls.Count];
                    for (int i = 0; i < labels.Length; i++) labels[i] = AsFrameLabel.New(RT, ls[i].Name, ls[i].Frame + 1);
                    if (p != null) p.FrameLabels[ls] = labels;
                }
                a.Items.Capacity = labels.Length;
                foreach (var l in labels) a.Items.Add(l);
            }
            return a;
        }
    }
    [As] public AsObject currentScene => AsScene.New(RT, "Scene 1", currentLabels, totalFrames);
    [As] public AsArray scenes => new(RT, new object[] { currentScene });
    [As] public bool enabled { get; set; } = true;
    [As] public bool trackAsMenu { get; set; }
    [As] public bool isPlaying => Playing;

    [As] public void play() => Playing = true;
    [As] public void stop() => Playing = false;
    // MovieClip::gotoAndStop/gotoAndPlay (@0x14244e1d0/@0x14244e0e0, GotoFrameAndRun sfr_as3_07.cpp:1789): when the frame
    // differs, the clip's pending AL_Frame entries are dropped (FUN_142522490) and the frame changes; then the frame
    // actions are queued (FUN_142520080, FrameCounter::QueueFrameActions) and run at once, even for the current frame,
    // so the target frame's script runs between frameConstructed and exitFrame. A label that is not found returns first.
    [As] public void gotoAndStop(object frame, string scene = null) { if (Goto(frame)) { Playing = false; P.RunFrameActions(); } }
    [As] public void gotoAndPlay(object frame, string scene = null) { if (Goto(frame)) { Playing = true; P.RunFrameActions(); } }
    // MovieClip::nextFrame/prevFrame (sfr_as3_07.cpp:3339/3225): Sprite::GotoFrame and the stopped state only; the new
    // frame's script runs with the next frame actions. STILL-OPEN: nextFrame tests frame < GetLoadingFrame(), not the count.
    [As] public void nextFrame() { Playing = false; if (Frame + 1 < totalFrames) P.GotoFrame(this, Frame + 1); }
    [As] public void prevFrame() { Playing = false; if (Frame > 0) P.GotoFrame(this, Frame - 1); }
    [As] public void nextScene() { }
    [As] public void prevScene() { }

    bool Goto(object frame)
    {
        int f;
        if (frame is string s && !double.TryParse(s, out _))
        {
            var hit = TL?.Labels.FirstOrDefault(l => l.Name == s);
            if (hit == null || hit.Value.Name == null)
            {
                // Flash throws #2109 here; Scaleform (what the game ran) logs it and leaves the clip where it is
                P?.Warn($"frame label {s} not found in {Class.Name}");
                return false;
            }
            f = hit.Value.Frame;
        }
        // STILL-OPEN: the client returns when the frame does not convert (Convert2UInt32); here it is clamped
        else f = Rt.ToInt32(frame) - 1;
        f = Math.Clamp(f, 0, totalFrames - 1);
        if (f != Frame) { P.DropFrameActions(this); P.GotoFrame(this, f); }
        return true;
    }

    /// <summary>addFrameScript(frame, fn, frame, fn, ...): frames are 0-based.</summary>
    [As] public void addFrameScript(params object[] a)
    {
        for (int i = 0; i + 1 < a.Length; i += 2)
        {
            int f = Rt.ToInt32(a[i]);
            if (a[i + 1] is AsFunction fn) FrameScripts[f] = fn; else FrameScripts.Remove(f);
        }
    }
}

/// <summary>A sprite symbol's timeline from the layout JSON.</summary>
public sealed class Timeline
{
    public int Frames;
    /// <summary>Read once per layout timeline and shared by every clip of it: never changed.</summary>
    public List<(int Frame, string Name)> Labels;
    /// <summary>Read once per layout timeline and shared by every clip of it: never changed.</summary>
    public List<JsonObject> Placements;
    public SymbolScope Scope;

    public Timeline() { Labels = new(); Placements = new(); }

    // a layout timeline's clip takes the shared lists (field initializers made two lists per clip only to drop them)
    Timeline(SymbolScope scope, Parts r) { Scope = scope; Frames = r.Frames; Labels = r.Labels; Placements = r.Placements; Tracks = r.Tracks; MovesOnly = r.MovesOnly; }

    public static Timeline From(JsonObject tl, SymbolScope scope)
    {
        if (tl == null) return new Timeline { Scope = scope, Frames = 1 };
        return new Timeline(scope, ReadCache.GetValue(tl, Read));
    }

    // each clip of a symbol used to copy the labels and placements into new lists (7 MB of a 26 s tooltip hover sweep)
    sealed record Parts(int Frames, List<(int Frame, string Name)> Labels, List<JsonObject> Placements, Track[] Tracks, bool MovesOnly);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsonObject, Parts> ReadCache = new();

    static Parts Read(JsonObject tl)
    {
        var labels = new List<(int Frame, string Name)>();
        var placements = new List<JsonObject>();
        if (tl["labels"] is JsonArray la) foreach (var l in la) labels.Add((J.Iv(l["frame"]), (string)l["name"]));
        if (tl["children"] is JsonArray ch) foreach (var c in ch) placements.Add((JsonObject)c);
        int frames = J.I(tl["frames"]) ?? 1;
        var tracks = Compile(tl);
        return new Parts(frames, labels, placements, tracks, OnlyMoves(tracks, frames));
    }

    /// <summary>Every placement is there from the first frame to the last and its moves set nothing but matrices and colour
    /// transforms: no frame places or removes an object, and a frame's outcome does not depend on the frames before it
    /// (but for the matrix a placement keeps, see <see cref="AsMovieClip.HeldPastEnd"/>).</summary>
    public readonly bool MovesOnly;

    static bool OnlyMoves(Track[] tracks, int frames)
    {
        foreach (var t in tracks) if (t.First > 0 || t.Last < frames - 1 || t.HasExtras) return false;
        return tracks.Length > 0;
    }

    /// <summary>Per placement (in <see cref="Placements"/> order): its frame span and its moves, read once per layout timeline.</summary>
    public Track[] Tracks = Array.Empty<Track>();

    static Track[] Compile(JsonObject tl)
    {
        if (tl["children"] is not JsonArray ch) return Array.Empty<Track>();
        var r = new Track[ch.Count];
        for (int i = 0; i < r.Length; i++) r[i] = new Track((JsonObject)ch[i]);
        return r;
    }

    /// <summary>
    /// A placement's frame span and its timeline moves (the PlaceObject moves of later frames), with the move frames as
    /// ints and each move's matrix and colour transform parsed on first use, so a playing clip's frame does not walk the
    /// layout JSON.
    /// </summary>
    public sealed class Track
    {
        public readonly int First, Last;            // Last = int.MaxValue: shown to the end
        public readonly JsonObject[] Moves;         // null: the placement has no moves list
        readonly int[] frames;
        readonly bool sorted;
        readonly Mat[] mats;
        readonly Cx[] colors;
        readonly byte[] state;                      // 1 parsed, 2 sets the matrix, 4 sets the colour
        readonly int[] matFrom, colFrom;            // per move: the last move up to it (list order) that sets the matrix / the colour, -1 none
        readonly Mat? placeMat;                     // the placement's own matrix for a rebuild; null keeps the matrix
        readonly Cx placeColor;                     // the placement's own colour transform for a rebuild (identity when it has none)
        // filters, blend mode and ratio: per move the last move up to it (list order) that sets each, -1 none; null when no
        // move of the placement sets any of the three (most placements), then the player leaves them as placed
        readonly int[] filtFrom, blendFrom, ratioFrom;
        readonly string[] blends;
        readonly float[] ratios;
        readonly JsonArray placeFilters;
        readonly string placeBlend;
        readonly float placeRatio;
        /// <summary>A move of the placement sets its filters, blend mode or ratio (see <see cref="ResolveExtras"/>).</summary>
        public bool HasExtras => filtFrom != null;

        public Track(JsonObject pl)
        {
            First = J.Iv(pl["first"]);
            Last = pl["last"] is JsonNode l ? J.Iv(l) : int.MaxValue;
            if (pl["moves"] is not JsonArray mv) return;
            Moves = new JsonObject[mv.Count]; frames = new int[mv.Count]; sorted = true;
            matFrom = new int[mv.Count]; colFrom = new int[mv.Count];
            int lm = -1, lc = -1;
            for (int i = 0; i < Moves.Length; i++)
            {
                Moves[i] = (JsonObject)mv[i]; frames[i] = J.Iv(Moves[i]["frame"]);
                if (i > 0 && frames[i] < frames[i - 1]) sorted = false;
                if (SetsMatrix(Moves[i])) lm = i;
                if (SetsColor(Moves[i])) lc = i;
                matFrom[i] = lm; colFrom[i] = lc;
            }
            mats = new Mat[Moves.Length]; colors = new Cx[Moves.Length]; state = new byte[Moves.Length];
            bool extras = false;
            foreach (var x in Moves) if (x.ContainsKey("filters") || x.ContainsKey("blend") || x.ContainsKey("ratio")) { extras = true; break; }
            if (extras)
            {
                filtFrom = new int[Moves.Length]; blendFrom = new int[Moves.Length]; ratioFrom = new int[Moves.Length];
                blends = new string[Moves.Length]; ratios = new float[Moves.Length];
                int lf = -1, lb = -1, lr = -1;
                for (int i = 0; i < Moves.Length; i++)
                {
                    if (Moves[i].ContainsKey("filters")) lf = i;
                    if (Moves[i]["blend"] is JsonNode b) { lb = i; blends[i] = Player.BlendName(b); }
                    if (Moves[i]["ratio"] is JsonNode r) { lr = i; ratios[i] = RatioOf(r); }
                    filtFrom[i] = lf; blendFrom[i] = lb; ratioFrom[i] = lr;
                }
                placeFilters = pl["filters"] as JsonArray;
                placeBlend = pl["blend"] is JsonNode pb ? Player.BlendName(pb) : "normal";
                placeRatio = pl["ratio"] is JsonNode pr ? RatioOf(pr) : 0f;
            }
            // the same rule as a placement applied again (Player.ApplyPlacement, initial: false)
            if (pl["matrix"] is JsonObject pm) placeMat = SymbolScope.Matrix(pm);
            else if ((bool?)pl["hasMatrix"] == true) placeMat = Mat.Identity;
            placeColor = pl["color"] is JsonObject pc ? SymbolScope.Color(pc) : Cx.Identity;
        }

        // PlaceObject2 with PlaceFlagHasMatrix: the layout writes an identity matrix as null (LayoutJson Mx), so null = identity
        static bool SetsMatrix(JsonObject mv) => (bool?)mv["hasMatrix"] != false;
        static bool SetsColor(JsonObject mv) => mv["color"] is JsonObject;

        /// <summary>
        /// The matrix and colour transform the timeline gives this placement at frame <paramref name="f"/>, however the clip got
        /// there: each field comes from the latest move up to <paramref name="f"/> that sets it, else from the placement itself
        /// (<paramref name="m"/> null: the placement keeps the matrix). Scaleform's Sprite::GotoFrame (@0x1425db6b0,
        /// sfr_gfx_05b.cpp:1088) applies the skipped frames as one TimelineSnapshot (rebuilt from frame 0 when going back), and
        /// PlaceObject2Tag::AddToTimelineSnapshot (@0x1425d5b90, sfr_gfx_05.cpp:161) and PlaceObject3Tag's (@0x1425d5e40) merge a
        /// move into the snapshot with Tags.Union, so a move that leaves a field out keeps the one an earlier frame set.
        /// False when no move is at or before <paramref name="f"/> (the placement alone).
        /// </summary>
        public bool Resolve(int f, out Mat? m, out Cx c)
        {
            int km = -1, kc = -1;
            if (sorted)
            {
                int k = MoveAt(f);
                if (k < 0) { m = null; c = default; return false; }
                km = matFrom[k]; kc = colFrom[k];
            }
            else
            {
                bool any = false;
                for (int i = 0; i < frames.Length; i++)
                {
                    if (frames[i] > f) continue;
                    any = true;
                    if (matFrom[i] == i) km = i;
                    if (colFrom[i] == i) kc = i;
                }
                if (!any) { m = null; c = default; return false; }
            }
            if (km >= 0) Get(km, out m, out _); else m = placeMat;
            if (kc >= 0) { Get(kc, out _, out var cc); c = cc.Value; } else c = placeColor;
            return true;
        }

        /// <summary>PlaceObject's ratio field: a U16 read as ratio / 65535 (PlaceObject3Tag::Unpack @0x1425d8a40, sfr_gfx_05.cpp:1001).</summary>
        public static float RatioOf(JsonNode r) => J.Iv(r) / 65535f;

        /// <summary>
        /// The filters, blend mode and ratio the timeline gives this placement at frame <paramref name="f"/> (only when
        /// <see cref="HasExtras"/>): each from the latest move up to <paramref name="f"/> that sets it, else the placement's own
        /// (no filters, the normal blend, ratio 0 when it has none). A goto merges each field from the tag that last set it
        /// (SourceTags::Union, gfx_timelinesnapshot.h:146; SourceTags::Unpack @0x1425d8e30, sfr_gfx_05.cpp:1105) and the
        /// player applies the merged position like a move (DisplayList::MoveDisplayObject @0x1425fa410, sfr_gfx_06c.cpp:291:
        /// SetBlendMode when the tag has one, SetFilters and SetRatio always). Every move in the KMS and GMS2 UI movies that
        /// leaves the filters or a morph's ratio out comes after no move that set them (TimelineMoveFieldsCensusTests), so a
        /// step, which takes only the frame's own tag, ends the same. The filter list is the layout's own array: nothing is
        /// allocated.
        /// </summary>
        public void ResolveExtras(int f, out JsonArray filters, out string blend, out float ratio)
        {
            int kf = -1, kb = -1, kr = -1;
            if (sorted)
            {
                int k = MoveAt(f);
                if (k >= 0) { kf = filtFrom[k]; kb = blendFrom[k]; kr = ratioFrom[k]; }
            }
            else
                for (int i = 0; i < frames.Length; i++)
                {
                    if (frames[i] > f) continue;
                    if (filtFrom[i] == i) kf = i;
                    if (blendFrom[i] == i) kb = i;
                    if (ratioFrom[i] == i) kr = i;
                }
            filters = kf >= 0 ? Moves[kf]["filters"] as JsonArray : placeFilters;
            blend = kb >= 0 ? blends[kb] : placeBlend;
            ratio = kr >= 0 ? ratios[kr] : placeRatio;
        }

        /// <summary>
        /// The filters, blend mode and ratio the moves after frame <paramref name="after"/> up to <paramref name="f"/> give an
        /// object the timeline already holds (only when <see cref="HasExtras"/>): a step runs only that frame's tags and a jump
        /// forward runs the skipped frames' tags as one snapshot and then the frame's own (Sprite::GotoFrame @0x1425db6b0,
        /// sfr_gfx_05b.cpp:1088), each through DisplayList::MoveDisplayObject (@0x1425fa410, sfr_gfx_06c.cpp:291). False when
        /// no move is in that span: nothing moves the object, so a blend mode a script set stays. <paramref name="blend"/>
        /// null: no move in the span sets one (MoveDisplayObject sets it only when the tag has one). The filters and the ratio
        /// are set by every move (a move without them clears them, TreeNode::SetFilters @0x14261d2e0); as no move in the KMS
        /// and GMS2 UI movies leaves them out after one set them (TimelineMoveFieldsCensusTests), they are the ones
        /// <see cref="ResolveExtras"/> gives. Nothing is allocated.
        /// </summary>
        public bool ResolveExtrasSince(int after, int f, out JsonArray filters, out string blend, out float ratio)
        {
            int kb = -1;
            bool any = false;
            if (sorted)
            {
                int k = MoveAt(f);
                if (k >= 0 && frames[k] > after) { any = true; kb = blendFrom[k]; }
            }
            else
                for (int i = 0; i < frames.Length; i++)
                {
                    if (frames[i] > f || frames[i] <= after) continue;
                    any = true;
                    if (blendFrom[i] == i) kb = i;
                }
            if (!any) { filters = null; blend = null; ratio = 0; return false; }
            ResolveExtras(f, out filters, out _, out ratio);
            blend = kb >= 0 && frames[kb] > after ? blends[kb] : null;
            return true;
        }

        public bool AliveAt(int f) => First <= f && f <= Last;

        /// <summary>The last move (in list order) whose frame is at or before <paramref name="f"/>; -1 when none.</summary>
        public int MoveAt(int f)
        {
            if (sorted)
            {
                int lo = 0, hi = frames.Length;             // first index with frame > f
                while (lo < hi) { int m = (lo + hi) >> 1; if (frames[m] <= f) lo = m + 1; else hi = m; }
                return lo - 1;
            }
            int k = -1;
            for (int i = 0; i < frames.Length; i++) if (frames[i] <= f) k = i;
            return k;
        }

        /// <summary>Move <paramref name="k"/>'s matrix (null when it keeps the matrix) and colour transform (null when it keeps it).</summary>
        public void Get(int k, out Mat? m, out Cx? c)
        {
            int s = System.Threading.Volatile.Read(ref state[k]);
            if (s == 0)
            {
                var mv = Moves[k];
                s = 1;
                if (SetsMatrix(mv)) { mats[k] = SymbolScope.Matrix(mv["matrix"]); s |= 2; }
                if (SetsColor(mv)) { colors[k] = SymbolScope.Color((JsonObject)mv["color"]); s |= 4; }
                System.Threading.Volatile.Write(ref state[k], (byte)s);
            }
            m = (s & 2) != 0 ? mats[k] : null;
            c = (s & 4) != 0 ? colors[k] : null;
        }
    }
}

[AsClass("flash.display.Shape", "flash.display.DisplayObject")]
public class AsShape : AsDisplayObject
{
    AsGraphics graphicsObj;
    [As] public AsGraphics graphics => graphicsObj ??= AsGraphics.For(RT, this);
    public AsGraphics GraphicsOrNull => graphicsObj;
    /// <summary>The clip that keeps this shape to place it again (<see cref="AsMovieClip.Spares"/>), while it is kept: a
    /// view may keep the shape's nodes for that showing.</summary>
    public AsMovieClip SpareOf { get; internal set; }
    public override RectD LocalBounds() => base.LocalBounds().Union(graphicsObj?.Bounds ?? RectD.None);
    /// <summary>ShapeObject::PointTestLocal (@0x14251cac0, sfr_as3_18.cpp:3442): the script drawing by its filled paths
    /// first, then the definition (by its bounds here; a definition with fill outlines is tested by
    /// Player.ContentHit).</summary>
    public override bool HitsContent(double gx, double gy)
    {
        var (lx, ly) = GlobalToLocal(gx, gy);
        if (graphicsObj is { HasDrawing: true } && graphicsObj.Drawing.PointTest(lx, ly, true)) return true;
        return base.LocalBounds().Contains(lx, ly);
    }
}

/// <summary>Static text and morph shapes: drawn from their symbol, no API of their own.</summary>
[AsClass("flash.text.StaticText", "flash.display.DisplayObject")]
public class AsStaticText : AsDisplayObject { [As] public string text => ""; }

[AsClass("flash.display.MorphShape", "flash.display.DisplayObject")]
public class AsMorphShape : AsDisplayObject
{
    float ratio;
    /// <summary>
    /// The morph position 0..1 the timeline gives (PlaceObject ratio / 65535, PlaceObject3Tag::Unpack @0x1425d8a40,
    /// sfr_gfx_05.cpp:1001). Only a morph shape takes it (ShapeObject::SetRatio @0x142528da0, sfr_as3_19.cpp:3663; the
    /// base DisplayObjectBase::SetRatio is empty, sfr_as3_19.cpp:9981).
    /// </summary>
    public float Ratio { get => ratio; set { if (ratio != value) { ratio = value; MarkChanged(); } } }
}

[AsClass("flash.display.SimpleButton", "flash.display.InteractiveObject")]
public class AsSimpleButton : AsInteractiveObject
{
    [As] public bool enabled { get; set; } = true;
    [As] public bool useHandCursor { get; set; } = true;
    [As] public bool trackAsMenu { get; set; }
    // the states are drawn under the button without being its children: their marks go up to it (MarkOwner); an object
    // given to several states stays the button's until it is none of them
    AsDisplayObject up, over, down, hit;
    void SetState(ref AsDisplayObject slot, AsDisplayObject value)
    {
        var old = slot;
        if (old == value) return;
        slot = value;
        if (old != null && old.MarkOwner == this && old != up && old != over && old != down && old != hit) old.MarkOwner = null;
        if (value != null) { value.MarkOwner = this; value.MarkChanged(true); if (value.Lent) MarkLent(); }
        MarkChanged();
    }
    [As] public AsDisplayObject upState { get => up; set => SetState(ref up, value); }
    [As] public AsDisplayObject overState { get => over; set => SetState(ref over, value); }
    [As] public AsDisplayObject downState { get => down; set => SetState(ref down, value); }
    [As] public AsDisplayObject hitTestState { get => hit; set => SetState(ref hit, value); }
    [As] public AsObject soundTransform { get; set; }
    string state = "up";
    public string State { get => state; set { if (state != value) { state = value; MarkChanged(); } } }
    protected override bool DefaultTabEnabled => true;
    AsDisplayObject Current => State == "down" ? downState ?? upState : State == "over" ? overState ?? upState : upState;
    public IEnumerable<AsDisplayObject> Drawn => Current == null ? Array.Empty<AsDisplayObject>() : new[] { Current };
    public override RectD LocalBounds() { var c = hitTestState ?? upState; return c == null ? RectD.None : c.Matrix.Apply(c.MemoBounds()); }
    public override void SetVisible(bool visible) => SetVisibleNoAdvance(visible);
    /// <summary>Button::PropagateNoAdvanceGlobalFlag (@0x1425df1a0): to the objects of every state.</summary>
    internal override void PropagateNoAdvanceGlobal()
    {
        if (up != null) PropagateNoAdvanceTo(up);
        if (over != null) PropagateNoAdvanceTo(over);
        if (down != null) PropagateNoAdvanceTo(down);
        if (hit != null) PropagateNoAdvanceTo(hit);
    }
    public override bool HitsContent(double gx, double gy)
    {
        var (lx, ly) = GlobalToLocal(gx, gy);
        return LocalBounds().Contains(lx, ly);
    }
}

[AsClass("flash.display.Stage", "flash.display.DisplayObjectContainer")]
public class AsStage : AsContainer
{
    [As] public int stageWidth { get => (int)(P?.StageW ?? 0); set { } }
    [As] public int stageHeight { get => (int)(P?.StageH ?? 0); set { } }
    [As] public AsInteractiveObject focus { get => P?.Focus as AsInteractiveObject; set => P?.SetFocus(value, null); }
    [As] public string scaleMode { get; set; } = "noScale";
    [As] public string align { get; set; } = "";
    [As] public string quality { get; set; } = "HIGH";
    [As] public double frameRate { get => P?.FrameRate ?? 30; set { } }
    [As] public string displayState { get; set; } = "normal";
    [As] public bool stageFocusRect { get; set; }
    [As] public bool showDefaultContextMenu { get; set; }
    [As] public double fullScreenWidth => P?.StageW ?? 0;
    [As] public double fullScreenHeight => P?.StageH ?? 0;
    [As] public AsRectangle fullScreenSourceRect { get; set; }
    [As] public string colorCorrection { get; set; } = "default";
    [As] public uint color { get; set; }
    [As] public void invalidate() { if (P != null) P.RenderInvalidated = true; }
    [As] public bool isFocusInaccessible() => false;
}

/// <summary>
/// flash.display.Graphics: the client's natives (sfr_as3_07.cpp:986-2160) over a <see cref="Flash.Drawing"/>, the
/// DrawingContext port. Coordinates go to the drawing in twips with the client's float conversions.
/// <para>drawPath, drawTriangles and drawGraphicsData have no client native and draw nothing; no client movie calls
/// them (every movie's ABC, both data sets). drawRoundRectComplex is not exposed.</para>
/// </summary>
[AsClass("flash.display.Graphics")]
public class AsGraphics : AsObject
{
    public AsDisplayObject Owner;
    /// <summary>The recorded paths; bounds, hit test and mesh read it.</summary>
    public readonly Drawing Drawing = new();
    /// <summary>The drawing's bounds in pixels (ComputeBound), none when nothing filled or stroked was drawn.</summary>
    public RectD Bounds => Drawing.Bounds;
    /// <summary>Anything recorded since the last clear.</summary>
    public bool HasDrawing => Drawing.HasPaths;
    public static AsGraphics For(Runtime rt, AsDisplayObject owner) { var g = (AsGraphics)rt.GetClass("flash.display.Graphics").Construct(); g.Owner = owner; return g; }

    // UInt32(double) as MSVC x64 converts it (cvttsd2si to 64 bits, low half): NaN and out of range give 0
    static uint U32(double d) => d is >= -9.2233720368547758E18 and < 9.2233720368547758E18 ? (uint)(long)d : 0;
    const float TanPi8 = 0.41421356f, SinPi4 = 0.70710677f;
    void Changed() => Owner?.MarkChanged();

    /// <summary>@0x1424489d0</summary>
    [As] public void clear() { Drawing.Clear(); Changed(); }
    /// <summary>@0x142448400</summary>
    [As] public void beginFill(uint color, double alpha = 1)
    {
        Drawing.AcquirePath(true);
        Drawing.BeginSolidFill((U32(alpha * 255.0) << 24) | color);
        Changed();
    }
    /// <summary>@0x142448460: a new complex fill read from the arguments, then BeginFill. The fill is made and begun
    /// even when the arguments are not read (fewer than four, or a colour, alpha or ratio list that is not an Array).</summary>
    [As] public void beginGradientFill(params object[] a)
    {
        ReadGradient(a, Drawing.CreateNewComplexFill());
        Drawing.BeginFill();
        Changed();
    }

    /// <summary>
    /// FUN_142441010 (@0x142441010, sfr_as3_06.cpp:2743): the gradient arguments into <paramref name="fill"/>. The type
    /// must be "linear" or "radial"; the colour, alpha and ratio lists must be Arrays; the matrix (a flash.geom.Matrix,
    /// identity otherwise) is in pixels. The spread method is read and not used: every gradient pads (the texture is
    /// clamped). A radial gradient with a focal ratio other than 0 is a focal one. The fill's matrix maps twips to
    /// the gradient's unit square.
    /// </summary>
    void ReadGradient(object[] a, ComplexFill fill)
    {
        if (a.Length < 4) return;
        string type = Rt.ToString(a[0]);
        if (type != "linear" && type != "radial")
            throw Class.Runtime.MakeError("ArgumentError", "Error #2008: Parameter type must be one of the accepted values.", 2008);
        if (a[1] is not AsArray colors || a[2] is not AsArray alphas || a[3] is not AsArray ratios) return;
        Mat m = a.Length > 4 && a[4] is AsMatrix mx ? mx.M : Mat.Identity;
        bool linearRGB = false;
        float focal = 0;
        if (a.Length > 5)
        {
            _ = Rt.ToString(a[5]);   // spreadMethod: read but not used
            if (a.Length > 6)
            {
                linearRGB = Rt.ToString(a[6]) == "linearRGB";
                if (a.Length > 7)
                {
                    focal = (float)Rt.ToNumber(a[7]);
                    if (float.IsNaN(focal)) focal = 0;
                    else if (focal < -1) focal = -1;
                    else if (focal > 1) focal = 1;
                }
            }
        }
        var gt = type == "radial" ? (focal != 0 ? GradientType.FocalPoint : GradientType.Radial) : GradientType.Linear;
        int n = colors.Items.Count;
        var g = new GradientData(gt, n, linearRGB) { FocalRatio = focal };
        fill.Gradient = g;
        for (int i = 0; i < n; i++)
        {
            uint color = Rt.ToUint32(colors.Items[i]);
            uint alpha = Math.Min(U32(Rt.ToNumber(At(alphas, i)) * 255.0), 255u);
            float r = (float)Rt.ToNumber(At(ratios, i));
            r = r < 255.0f ? r : 255.0f;   // Alg::Min, then Alg::Max: NaN gives 255
            r = 0.0f < r ? r : 0.0f;
            g.Ratios[i] = (byte)r;
            g.Colors[i] = (color & 0xFFFFFF) | (alpha << 24);
        }
        Drawing.AcquirePath(true);
        Changed();
        // matF: the matrix in floats with its translation in twips
        float sx = (float)m.A, shy = (float)m.B, shx = (float)m.C, sy = (float)m.D;
        float tx = (float)(m.Tx * 20.0), ty = (float)(m.Ty * 20.0);
        var (isx, ishx, itx, ishy, isy, ity) = ComplexFill.Inverse(sx, shx, tx, shy, sy, ty);
        // ImageMatrix = identity, AppendScaling(1/32768), AppendTranslation(0.5, 0 or 0.5), Prepend(matF.GetInverse())
        const float k = 1.0f / 32768.0f;
        float ox = 0.5f, oy = gt == GradientType.Linear ? 0.0f : 0.5f;
        fill.Sx = k * isx; fill.Shx = k * ishx; fill.Tx = k * itx + ox;
        fill.Shy = k * ishy; fill.Sy = k * isy; fill.Ty = k * ity + oy;
    }

    // Array::At past the end reads undefined
    static object At(AsArray arr, int i) => i < arr.Items.Count ? arr.Items[i] : Rt.Undef;

    /// <summary>@0x1424482e0: nothing without a bitmap; the matrix (identity when none) places the bitmap in pixels.</summary>
    [As] public void beginBitmapFill(params object[] a)
    {
        if (a.Length == 0 || a[0] is not AsBitmapData bmp) return;
        Mat m = a.Length > 1 && a[1] is AsMatrix mx ? mx.M : Mat.Identity;
        bool repeat = a.Length <= 2 || Rt.ToBoolean(a[2]);
        bool smooth = a.Length > 3 && Rt.ToBoolean(a[3]);
        Drawing.AcquirePath(true);
        Drawing.BeginBitmapFill(bmp, repeat, smooth, (float)m.A, (float)m.C, (float)m.Tx, (float)m.B, (float)m.D, (float)m.Ty);
        Changed();
    }
    /// <summary>@0x14244b9f0</summary>
    [As] public void endFill() { Drawing.AcquirePath(true); Drawing.EndFill(); Changed(); }
    /// <summary>@0x14244f9e0: a zero alpha ends the line; a width of 0 or less is a hairline.</summary>
    [As] public void lineStyle(params object[] a)
    {
        if (a.Length == 0) return;
        float thickness = (float)Rt.ToNumber(a[0]);
        uint rgb = a.Length > 1 ? Rt.ToUint32(a[1]) : 0;
        float alpha = a.Length > 2 ? (float)Rt.ToNumber(a[2]) : 1.0f;
        bool hinting = a.Length > 3 && Rt.ToBoolean(a[3]);
        uint scaling = 0, caps = 0, joints = 0;
        if (a.Length > 4)
            scaling = Rt.ToString(a[4]) switch { "vertical" => 4u, "horizontal" => 2u, "none" => 6u, _ => 0u };
        if (a.Length > 5)
            caps = Rt.ToString(a[5]) switch { "none" => 0x140u, "square" => 0x280u, _ => 0u };
        if (a.Length > 6)
            joints = Rt.ToString(a[6]) switch { "miter" => 0x20u, "bevel" => 0x10u, _ => 0u };
        float miter = a.Length > 7 ? (float)Rt.ToNumber(a[7]) : 3.0f;
        Drawing.ChangeLineStyle(thickness * 20.0f, (U32(alpha * 255.0f) << 24) | (rgb & 0xFFFFFF), hinting, scaling, caps, joints, miter);
        Changed();
    }
    /// <summary>@0x14244f9a0: the line style takes a gradient read as beginGradientFill reads it (a line style that
    /// was not just set is added again first).</summary>
    [As] public void lineGradientStyle(params object[] a) { ReadGradient(a, Drawing.CreateLineComplexFill()); Changed(); }
    /// <summary>@0x1424508c0</summary>
    [As] public void moveTo(double x, double y) { Drawing.AcquirePath(false); Drawing.MoveTo((float)(x * 20.0), (float)(y * 20.0)); Changed(); }
    /// <summary>@0x14244fdd0</summary>
    [As] public void lineTo(double x, double y) { Drawing.LineTo((float)(x * 20.0), (float)(y * 20.0)); Changed(); }
    /// <summary>@0x142449b70</summary>
    [As] public void curveTo(double cx, double cy, double x, double y)
    {
        Drawing.CurveTo((float)cx * 20.0f, (float)cy * 20.0f, (float)x * 20.0f, (float)y * 20.0f);
        Changed();
    }

    /// <summary>@0x14244a900: four lines around the rectangle, from and back to its corner.</summary>
    [As] public void drawRect(double x, double y, double w, double h)
    {
        if (double.IsNaN(w)) throw InvalidArgument("width");
        if (double.IsNaN(h)) throw InvalidArgument("height");
        float x1 = (float)(x * 20.0), x2 = (float)((x + w) * 20.0), y1 = (float)(y * 20.0), y2 = (float)((y + h) * 20.0);
        Drawing.MoveTo(x1, y1);
        Drawing.LineTo(x2, y1);
        Drawing.LineTo(x2, y2);
        Drawing.LineTo(x1, y2);
        Drawing.LineTo(x1, y1);
        Changed();
    }

    /// <summary>@0x14244aae0: elliptic corners with radii clamped to half the size; the path is not closed by the
    /// native (a fill closes it).</summary>
    [As] public void drawRoundRect(double x, double y, double w, double h, double ew, double eh = double.NaN)
    {
        if (double.IsNaN(w)) throw InvalidArgument("width");
        if (double.IsNaN(h)) throw InvalidArgument("height");
        if (double.IsNaN(ew)) throw InvalidArgument("ellipseWidth");
        if (double.IsNaN(eh)) eh = ew;
        var d = Drawing;
        float fx = (float)x, fy = (float)y;
        float fx1 = fx + (float)w, fy1 = fy + (float)h;
        float hw = (float)w * 0.5f, hh = (float)h * 0.5f;
        float rx = MathF.Min((float)ew * 0.5f, hw), ry = MathF.Min((float)eh * 0.5f, hh);
        float cx = fx1 - rx, cy = fy1 - ry;
        d.MoveTo(fx1 * 20f, (fy1 - ry) * 20f);
        d.CurveTo((cx + rx) * 20f, (TanPi8 * ry + cy) * 20f, (SinPi4 * rx + cx) * 20f, (SinPi4 * ry + cy) * 20f);
        d.CurveTo((TanPi8 * rx + cx) * 20f, (cy + ry) * 20f, cx * 20f, (cy + ry) * 20f);
        d.LineTo((fx + rx) * 20f, fy1 * 20f);
        cx = fx + rx;
        d.CurveTo((-TanPi8 * rx + cx) * 20f, (cy + ry) * 20f, (-SinPi4 * rx + cx) * 20f, (SinPi4 * ry + cy) * 20f);
        d.CurveTo((cx - rx) * 20f, (TanPi8 * ry + cy) * 20f, (cx - rx) * 20f, cy * 20f);
        d.LineTo(fx * 20f, (fy + ry) * 20f);
        cy = fy + ry;
        d.CurveTo((cx - rx) * 20f, (-TanPi8 * ry + cy) * 20f, (-SinPi4 * rx + cx) * 20f, (-SinPi4 * ry + cy) * 20f);
        d.CurveTo((-TanPi8 * rx + cx) * 20f, (cy - ry) * 20f, cx * 20f, (cy - ry) * 20f);
        d.LineTo((fx1 - rx) * 20f, fy * 20f);
        cx = fx1 - rx;
        d.CurveTo((TanPi8 * rx + cx) * 20f, (cy - ry) * 20f, (SinPi4 * rx + cx) * 20f, (-SinPi4 * ry + cy) * 20f);
        d.CurveTo((cx + rx) * 20f, (-TanPi8 * ry + cy) * 20f, (cx + rx) * 20f, cy * 20f);
        Changed();
    }

    /// <summary>@0x14244a2e0</summary>
    [As] public void drawCircle(double x, double y, double r) { Ellipse((float)x, (float)y, (float)r, (float)r); Changed(); }

    /// <summary>@0x14244a5c0: the ellipse in the box, centre and radii in float.</summary>
    [As] public void drawEllipse(double x, double y, double w, double h)
    {
        float rx = (float)w * 0.5f, ry = (float)h * 0.5f;
        Ellipse((float)x + rx, (float)y + ry, rx, ry);
        Changed();
    }

    // GraphicsDrawEllipse (sfr_as3_07.cpp:1983): eight quadratic curves with control points on the 45 degree tangents
    void Ellipse(float cx, float cy, float rx, float ry)
    {
        var d = Drawing;
        d.MoveTo((cx + rx) * 20f, cy * 20f);
        d.CurveTo((cx + rx) * 20f, (cy + TanPi8 * ry) * 20f, (cx + SinPi4 * rx) * 20f, (cy + SinPi4 * ry) * 20f);
        d.CurveTo((cx + TanPi8 * rx) * 20f, (cy + ry) * 20f, cx * 20f, (cy + ry) * 20f);
        d.CurveTo((cx - TanPi8 * rx) * 20f, (cy + ry) * 20f, (cx - SinPi4 * rx) * 20f, (cy + SinPi4 * ry) * 20f);
        d.CurveTo((cx - rx) * 20f, (cy + TanPi8 * ry) * 20f, (cx - rx) * 20f, cy * 20f);
        d.CurveTo((cx - rx) * 20f, (cy - TanPi8 * ry) * 20f, (cx - SinPi4 * rx) * 20f, (cy - SinPi4 * ry) * 20f);
        d.CurveTo((cx - TanPi8 * rx) * 20f, (cy - ry) * 20f, cx * 20f, (cy - ry) * 20f);
        d.CurveTo((cx + TanPi8 * rx) * 20f, (cy - ry) * 20f, (cx + SinPi4 * rx) * 20f, (cy - SinPi4 * ry) * 20f);
        d.CurveTo((cx + rx) * 20f, (cy - TanPi8 * ry) * 20f, (cx + rx) * 20f, cy * 20f);
    }

    // VM::eInvalidArgumentError
    AsThrow InvalidArgument(string name) => Class.Runtime.MakeError("ArgumentError", $"Error #1508: The value specified for argument {name} is invalid.", 1508);

    [As] public void drawPath(params object[] a) { }
    [As] public void drawTriangles(params object[] a) { }
    [As] public void drawGraphicsData(params object[] a) { }
    /// <summary>No client native: the other drawing is copied.</summary>
    [As] public void copyFrom(AsGraphics g) { Drawing.CopyFrom(g.Drawing); Changed(); }
}

[AsClass("flash.display.BitmapData")]
public class AsBitmapData : AsObject
{
    // a bitmap's point test reads its size: a change is counted in the runtime's HitMarks
    [As] public int width { get => w; set { if (w != value) { w = value; Sized(); } } }
    [As] public int height { get => h; set { if (h != value) { h = value; Sized(); } } }
    int w, h;
    void Sized() { if (Class?.Runtime is { } rt) rt.HitMarks++; BoundsMemo.Sizes++; }
    [As] public bool transparent { get; set; } = true;
    public string Source;    // image entry when known
    /// <summary>An image resource of a movie placed on a timeline (see Player.Instantiate): its scope and character id, or the
    /// export name it is placed by (<see cref="ImageName"/>, looked up from the scope's movie).</summary>
    public SymbolScope ImageScope;
    public int ImageId;
    public string ImageName;
    [AsCtor] void Ctor(object[] a) { width = a.Length > 0 ? Rt.ToInt32(a[0]) : 0; height = a.Length > 1 ? Rt.ToInt32(a[1]) : 0; transparent = a.Length < 3 || Rt.ToBoolean(a[2]); }
    [As] public AsRectangle rect => AsRectangle.New(Class.Runtime, 0, 0, width, height);
    [As] public void dispose() { }
    [As] public void draw(params object[] a) { }
    [As] public void fillRect(params object[] a) { }
    [As] public void copyPixels(params object[] a) { }
    [As] public void applyFilter(params object[] a) { }
    [As] public void colorTransform(params object[] a) { }
    [As] public void @lock() { }
    [As] public void unlock(params object[] a) { }
    [As] public uint getPixel(int x, int y) => 0;
    [As] public uint getPixel32(int x, int y) => 0;
    [As] public void setPixel(int x, int y, uint c) { }
    [As] public void setPixel32(int x, int y, uint c) { }
    [As] public AsBitmapData clone() { var b = (AsBitmapData)Class.Construct(Rt.Box(width), Rt.Box(height)); b.Source = Source; b.ImageScope = ImageScope; b.ImageId = ImageId; b.ImageName = ImageName; return b; }
}

[AsClass("flash.display.Bitmap", "flash.display.DisplayObject")]
public class AsBitmap : AsDisplayObject
{
    AsBitmapData data;
    [As] public AsBitmapData bitmapData { get => data; set { if (data != value) { data = value; MarkChanged(); } } }
    [As] public bool smoothing { get; set; }
    [As] public string pixelSnapping { get; set; } = "auto";
    [AsCtor] void Ctor(object[] a) { bitmapData = a.Length > 0 ? a[0] as AsBitmapData : null; }
    public override RectD LocalBounds() => bitmapData == null ? RectD.None : new RectD(0, 0, bitmapData.width, bitmapData.height);

    /// <summary>
    /// A bitmap with an image is hit inside the image's rectangle from its origin (AvmBitmap::GetTopMostMouseEntity
    /// @0x14250f660, sfr_as3_18.cpp:5881, and AvmBitmap::PointTestLocal @0x14251c9f0, sfr_as3_18.cpp:3476); the hit goes
    /// to its interactive parent. Without an image it takes no hit; an image whose size is unknown (0 x 0 here) has
    /// none loaded.
    /// </summary>
    public override bool HitsContent(double gx, double gy)
    {
        if (bitmapData is not { width: > 0, height: > 0 } bd) return false;
        var (lx, ly) = GlobalToLocal(gx, gy);
        return lx >= 0 && ly >= 0 && lx <= bd.width && ly <= bd.height;
    }
}

[AsClass("flash.display.FrameLabel", "flash.events.EventDispatcher")]
public class AsFrameLabel : AsEventDispatcher
{
    string labelName;
    int labelFrame;
    /// <summary>Read-only, as in Flash (FrameLabel has no setters): every clip of a timeline gives the same FrameLabels to every read of its labels.</summary>
    [As] public string name => labelName;
    [As] public int frame => labelFrame;
    [AsCtor] void Ctor(object[] a) { labelName = a.Length > 0 ? Rt.ToString(a[0]) : null; labelFrame = a.Length > 1 ? Rt.ToInt32(a[1]) : 0; }
    public static AsFrameLabel New(Runtime rt, string n, int f) => (AsFrameLabel)rt.GetClass("flash.display.FrameLabel").Construct(n, Rt.Box(f));
}

[AsClass("flash.display.Scene")]
public class AsScene : AsObject
{
    [As] public string name { get; set; }
    [As] public AsArray labels { get; set; }
    [As] public int numFrames { get; set; }
    public static AsScene New(Runtime rt, string n, AsArray l, int f) { var s = (AsScene)rt.GetClass("flash.display.Scene").Construct(); s.name = n; s.labels = l; s.numFrames = f; return s; }
}

[AsClass("flash.display.LoaderInfo", "flash.events.EventDispatcher")]
public class AsLoaderInfo : AsEventDispatcher
{
    [As] public string url { get; set; } = "";
    [As] public string loaderURL => url;
    [As] public AsObject parameters { get; set; }
    [As] public double bytesLoaded { get; set; }
    [As] public double bytesTotal { get; set; }
    [As] public AsDisplayObject content { get; set; }
    [As] public AsObject loader { get; set; }
    [As] public double frameRate => P?.HeaderFrameRate ?? 30;
    [As] public double width => P?.StageW ?? 0;
    [As] public double height => P?.StageH ?? 0;
    [As] public int swfVersion => 10;
    [As] public int actionScriptVersion => 3;
    [As] public string contentType => "application/x-shockwave-flash";
    [As] public AsObject applicationDomain => (AsObject)Class.Runtime.GetClass("flash.system.ApplicationDomain")?.GetPublic("currentDomain");
    [As] public AsObject sharedEvents => Class.Runtime.GetClass("flash.events.EventDispatcher").Construct();
    [As] public AsObject uncaughtErrorEvents => Class.Runtime.GetClass("flash.events.EventDispatcher").Construct();
    Player P => Class.Runtime.Player;
}

/// <summary>Loader: the movies load images and other movies (icons, portraits) by URL; the player's resolver decides what that gives.</summary>
[AsClass("flash.display.Loader", "flash.display.DisplayObjectContainer")]
public class AsLoader : AsContainer
{
    AsLoaderInfo info;
    [As] public AsLoaderInfo contentLoaderInfo => info ??= NewInfo();
    AsLoaderInfo NewInfo() { var i = (AsLoaderInfo)RT.GetClass("flash.display.LoaderInfo").Construct(); i.loader = this; return i; }
    /// <summary>Loader::contentGet (@0x142448f50, sfr_as3_07.cpp:4130): the first child, null without one.</summary>
    [As] public AsDisplayObject content => Children.Count > 0 ? Children[0] : null;
    [As] public void load(AsObject request, AsObject context = null) => P?.LoadInto(this, request?.GetPublic("url") is string u ? u : null);
    [As] public void loadBytes(params object[] a) { }
    internal AsLoaderInfo InfoIfAny => info;
    /// <summary>Loader::unload: MovieRoot::UnloadMovie with dropAll false (see <see cref="Player.UnloadMovie"/>).</summary>
    [As] public void unload() { if (P is { } p) p.UnloadMovie(this, false); else foreach (var c in Children.ToList()) { RemoveChildInternal(c, true); MarkUnloaded(c); } }
    /// <summary>
    /// Loader::unloadAndStop (sfr_as3_07.cpp:5160 -> MovieRoot::UnloadMovie(dropAll: true), sfr_as3_19.cpp:8453): the content
    /// hears "unload", leaves the stage and is stopped (its listeners and queued frame actions: ForceShutdown). Only when the
    /// content is a movie whose definition loses its last user do that definition's timers go (ShutdownTimersForMovieDef):
    /// an image loader's unload stops no timer. See <see cref="Player.UnloadMovie"/> for what stays STILL-OPEN.
    /// </summary>
    [As] public void unloadAndStop(bool gc = true) { if (P is { } p) p.UnloadMovie(this, true); else unload(); }
    /// <summary>Loader::close (@0x142448b80, sfr_as3_07.cpp) is UnloadMovie with dropAll false, the same as unload.</summary>
    [As] public void close() => unload();
}

[AsClass("flash.display.BlendMode")]
public class AsBlendMode : AsObject
{
    [As] public const string ADD = "add", ALPHA = "alpha", DARKEN = "darken", DIFFERENCE = "difference", ERASE = "erase", HARDLIGHT = "hardlight",
        INVERT = "invert", LAYER = "layer", LIGHTEN = "lighten", MULTIPLY = "multiply", NORMAL = "normal", OVERLAY = "overlay", SCREEN = "screen",
        SHADER = "shader", SUBTRACT = "subtract";
}

[AsClass("flash.display.StageAlign")]
public class AsStageAlign : AsObject { [As] public const string BOTTOM = "B", BOTTOM_LEFT = "BL", BOTTOM_RIGHT = "BR", LEFT = "L", RIGHT = "R", TOP = "T", TOP_LEFT = "TL", TOP_RIGHT = "TR"; }

[AsClass("flash.display.StageScaleMode")]
public class AsStageScaleMode : AsObject { [As] public const string EXACT_FIT = "exactFit", NO_BORDER = "noBorder", NO_SCALE = "noScale", SHOW_ALL = "showAll"; }

[AsClass("flash.display.StageQuality")]
public class AsStageQuality : AsObject { [As] public const string BEST = "best", HIGH = "high", LOW = "low", MEDIUM = "medium"; }

[AsClass("flash.display.StageDisplayState")]
public class AsStageDisplayState : AsObject { [As] public const string FULL_SCREEN = "fullScreen", FULL_SCREEN_INTERACTIVE = "fullScreenInteractive", NORMAL = "normal"; }

[AsClass("flash.display.PixelSnapping")]
public class AsPixelSnapping : AsObject { [As] public const string ALWAYS = "always", AUTO = "auto", NEVER = "never"; }

[AsClass("flash.display.GradientType")]
public class AsGradientType : AsObject { [As] public const string LINEAR = "linear", RADIAL = "radial"; }

[AsClass("flash.display.SpreadMethod")]
public class AsSpreadMethod : AsObject { [As] public const string PAD = "pad", REFLECT = "reflect", REPEAT = "repeat"; }

[AsClass("flash.display.LineScaleMode")]
public class AsLineScaleMode : AsObject { [As] public const string HORIZONTAL = "horizontal", NONE = "none", NORMAL = "normal", VERTICAL = "vertical"; }

[AsClass("flash.display.CapsStyle")]
public class AsCapsStyle : AsObject { [As] public const string NONE = "none", ROUND = "round", SQUARE = "square"; }

[AsClass("flash.display.JointStyle")]
public class AsJointStyle : AsObject { [As] public const string BEVEL = "bevel", MITER = "miter", ROUND = "round"; }

[AsClass("flash.display.InterpolationMethod")]
public class AsInterpolationMethod : AsObject { [As] public const string LINEAR_RGB = "linearRGB", RGB = "rgb"; }

/// <summary>Shared state of the kept bounds (<see cref="AsDisplayObject.MemoBounds"/>).</summary>
internal static class BoundsMemo
{
    /// <summary>Counts the bitmap data size changes: a kept answer made at another count is made again (a bitmap data
    /// does not know the bitmaps that show it). Process-wide, so a change on one thread only ends answers early elsewhere.</summary>
    internal static long Sizes;
    /// <summary>Tests only: the answers made for keeping, on this thread.</summary>
    [ThreadStatic] internal static long Made;
    /// <summary>Tests only: no kept answers, for the reference answers (per thread, so a test that sets it does not affect fixtures running beside it).</summary>
    [ThreadStatic] internal static bool Off;
}

/// <summary>
/// A container's children: a list whose changes mark the container (its child order or membership changed) and a child
/// that comes in (everything under it is drawn again where it now is). Enumerates without allocating.
/// </summary>
public sealed class ChildList : IList<AsDisplayObject>, IReadOnlyList<AsDisplayObject>
{
    readonly List<AsDisplayObject> items = new();
    readonly AsContainer owner;
    internal ChildList(AsContainer owner) { this.owner = owner; }

    int version, clipVersion = -1;
    bool hasClipDepth;
    /// <summary>
    /// Whether a child has a clip depth (is a timeline mask), read again only after the list or a clip depth changed: the mouse
    /// walk asks it of every container it enters, and almost none has a mask child.
    /// </summary>
    internal bool HasClipDepth
    {
        get
        {
            if (clipVersion == version) return hasClipDepth;
            bool any = false;
            for (int i = 0; i < items.Count && !any; i++) any = items[i]?.ClipDepth is > 0;
            hasClipDepth = any; clipVersion = version;
            return any;
        }
    }
    /// <summary>A child's clip depth changed: <see cref="HasClipDepth"/> reads the list again (children always have this list's owner as their parent).</summary>
    internal void ClipDepthChanged() => version++;

    public int Count => items.Count;
    public bool IsReadOnly => false;
    public AsDisplayObject this[int index]
    {
        get => items[index];
        set { if (items[index] == value) return; Leaving(); items[index] = value; version++; owner.MarkChanged(); Entered(value); }
    }
    public void Add(AsDisplayObject item) { items.Add(item); version++; owner.MarkChanged(); Entered(item); }
    public void Insert(int index, AsDisplayObject item) { items.Insert(index, item); version++; owner.MarkChanged(); Entered(item); }
    public bool Remove(AsDisplayObject item) { Leaving(); if (!items.Remove(item)) return false; version++; owner.MarkChanged(); return true; }
    public void RemoveAt(int index) { Leaving(); items.RemoveAt(index); version++; owner.MarkChanged(); }
    public void Clear() { if (items.Count == 0) return; Leaving(); items.Clear(); version++; owner.MarkChanged(); }
    // a child that leaves takes the timeline moves its clip held back (it finds the clip by its parent)
    void Leaving() => (owner as AsMovieClip)?.SettleMoves();
    void Entered(AsDisplayObject item)
    {
        if (item == null) return;
        item.MarkChanged(true);
        if (item.Lent) owner.MarkLent();
    }
    public int IndexOf(AsDisplayObject item) => items.IndexOf(item);
    public bool Contains(AsDisplayObject item) => items.Contains(item);
    public void CopyTo(AsDisplayObject[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);
    public List<AsDisplayObject>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<AsDisplayObject> IEnumerable<AsDisplayObject>.GetEnumerator() => items.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => items.GetEnumerator();
}
