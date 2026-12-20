using System.Collections.Generic;
using Godot;

namespace Ms2Godot;

/// <summary>
/// The client's shimmer click (PostProcessingService::CreateShimmerClick, postprocessingservice.cpp:2776-2805): texture 6, a
/// full-screen target cleared to (0.5, 0.5, 0), into which MS2ShimmerSortProcessor::PreRenderProcessList
/// (unit_14150c5e0.cpp:86-185) draws the shimmer meshes with MS2ShimmerMaterial, blended with their own alpha property
/// (SRCALPHA / INVSRCALPHA: colour and opacity), z tested and not z written. In the field's fastshimmer mode 0 the scene's
/// other objects first draw (0.5, 0.5, 0) there with depth, so a haze behind them is hidden
/// (MS2DefaultShimmerValueMaterial, ms2defaultshimmervaluematerial.cpp:208-216).
/// Here a full-size viewport that follows the main camera draws the shimmer layer (<see cref="Field.ShimmerLayer"/>), which
/// the main camera leaves out; Ms2Bloom's final pass reads the target after the transparents and the bloom, so what lies
/// behind a haze, a transparent or the bloom too, is bent, and overlapping hazes blend into one value before the offset.
/// Mode 0's occluders are the field camera's view depth of the frame before (<see cref="Occlude"/>), which
/// ms2_shimmer.gdshaderinc tests each haze fragment against.
/// The click is drawn only while the option is on (<see cref="Enabled"/>) and a shimmer mesh is on screen: each one carries
/// a visibility notifier on <see cref="WatchBit"/>, a layer only the field camera draws (<see cref="Watch"/>). In fastshimmer
/// mode 1 one of them must also pass the near test (<see cref="Near"/>): the client counts the objects that pass it and with
/// none sets gfEnableShimmerRender false (unit_14150c5e0.cpp:100-136), so the final pass does no shimmer work. Otherwise the
/// viewport is not updated, shrunk to <see cref="Idle"/>, and Ms2Bloom runs none of the shimmer's passes, so a field with no
/// haze in view, or in mode 1 none near, costs nothing.
/// </summary>
public partial class ShimmerPass : SubViewport
{
    /// <summary>The cull bit of the shimmer meshes' visibility notifiers: the field camera draws it, the shimmer camera and the
    /// UI views (0xFFFFF masks) do not.</summary>
    public const uint WatchBit = 1u << 21;
    /// <summary>The size kept while nothing is drawn.</summary>
    public static readonly Vector2I Idle = new(2, 2);

    static readonly List<ShimmerPass> live = new();
    static readonly HashSet<ShimmerWatch> seen = new();   // the notifiers on screen
    static readonly StringName DepthParam = "ms2_shimmer_depth", PxParam = "ms2_shimmer_px", PyParam = "ms2_shimmer_py", PwParam = "ms2_shimmer_pw";

    Camera3D src, cam;
    bool enabled;
    bool active;
    volatile bool occlude;

    public static ShimmerPass Attach(Node parent, Camera3D main)
    {
        main.CullMask = (main.CullMask & ~Field.ShimmerLayer) | WatchBit;
        var vp = new ShimmerPass { Name = "ShimmerPass", src = main, TransparentBg = false, UseHdr2D = true, Size = Idle, RenderTargetUpdateMode = UpdateMode.Disabled, Msaa3D = Viewport.Msaa.Disabled };
        // the clear colour goes from sRGB to linear in Godot: given as its sRGB value it lands at (0.5, 0.5, 0); the
        // HDR target keeps the values as written (no conversion out)
        vp.cam = new Camera3D
        {
            CullMask = Field.ShimmerLayer,
            Current = true,
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.5f, 0.5f, 0f).LinearToSrgb(),
                AmbientLightSource = Godot.Environment.AmbientSource.Disabled,
            },
        };
        vp.cam.AddToGroup(GammaGuard.Exempt);   // the target keeps its own values, read by Ms2Bloom
        vp.AddChild(vp.cam);
        vp.target = vp.GetTexture().GetRid();
        // the hazes blend SRCALPHA / INVSRCALPHA only, over a (0.5, 0.5, 0) clear, so nothing leaves [0, 1] for the 8-bit
        // transparent pass to saturate; off, the target keeps its precision and skips that pass's two copies
        RendererSettings.SetSaturateEachBlend(vp.GetViewportRid(), false);
        vp.ProcessPriority = 1000;   // after the camera moved this frame
        parent.AddChild(vp);
        vp.SetProcess(false);
        return vp;
    }

    /// <summary>Adds the visibility notifier of a shimmer mesh <paramref name="owner"/> (its local bounds <paramref name="box"/>);
    /// an owner whose bounds grow sets the notifier's Aabb again. A field group passes its instances' origins
    /// (<paramref name="points"/>, in the owner's space) for mode 1's near test.</summary>
    public static ShimmerWatch Watch(Node3D owner, Aabb box, Vector3[] points = null)
    {
        var n = new ShimmerWatch { Name = "ShimmerWatch", Aabb = box, Layers = WatchBit, Points = points };
        n.ScreenEntered += () => See(n, true);
        n.ScreenExited += () => See(n, false);
        n.TreeExiting += () => See(n, false);   // a notifier leaving the tree does not report the exit
        owner.AddChild(n);
        return n;
    }

    static void See(ShimmerWatch w, bool on)
    {
        if (on)
        {
            if (!seen.Add(w)) return;
            w.Place();
            if (nearTest && !anyNear && w.Near()) anyNear = true;
        }
        else
        {
            if (!seen.Remove(w)) return;
            // the one that left may have been the near one: the rest decide now, not at the next Near
            if (anyNear)
            {
                anyNear = false;
                if (nearTest)
                    foreach (var s in seen)
                        if (s.Near()) { anyNear = true; break; }
            }
        }
        foreach (var p in live) p.Refresh();
    }

    // fastshimmer mode 1's near box (Near): the local player's place, FastShimmerRadius squared and FastShimmerHeight, both
    // times the boss scale; and whether a shimmer object on screen lies in it
    static Vector3 nearAt;
    static float nearRadius2, nearHeight;
    static bool anyNear, nearTest;

    /// <summary>Fastshimmer mode 1, each frame with a local player (Field): the near box around <paramref name="player"/>
    /// (MS2ShimmerSortProcessor, unit_14150c5e0.cpp:106-128: across the planar distance under <paramref name="radius"/>, the
    /// height difference under <paramref name="height"/>, ms2_shimmer_far's test), and whether a shimmer object on screen
    /// passes it; with none the target is not drawn (nShimmer 0, :133-136).</summary>
    public static void Near(Vector3 player, float radius, float height)
    {
        nearAt = player;
        nearRadius2 = radius * radius;
        nearHeight = height;
        bool any = false;
        foreach (var w in seen)
            if (w.Near()) { any = true; break; }
        if (any == anyNear) return;
        anyNear = any;
        foreach (var p in live) p.Refresh();
    }

    /// <summary>Whether world point <paramref name="at"/> lies in mode 1's near box as <see cref="Near"/> last set it.</summary>
    public static bool InNearBox(Vector3 at)
    {
        float dx = at.X - nearAt.X, dz = at.Z - nearAt.Z;
        return Mathf.Abs(at.Y - nearAt.Y) < nearHeight && dx * dx + dz * dz < nearRadius2;
    }

    // The world service's combat music trackers (WorldService m_900: AddCombatBgmTracker @0x141bc7ec0 from CNpc::vfunc_10,
    // unit_14108e1e0_npcactorandvibrate.cpp:534; RemoveCombatBgmTracker @0x141bc7f10 at its death :2150 or removal :613): the
    // live boss npcs by object id, whose distance scales fastshimmer mode 1's near box (<see cref="BossNear"/>)
    static readonly Dictionary<int, Node3D> bosses = new();
    static readonly List<int> bossesGone = new();

    /// <summary>A boss npc spawned (AddCombatBgmTracker); entries whose node is gone (a field left) are dropped here.</summary>
    public static void BossAdded(int id, Node3D root)
    {
        foreach (var (k, b) in bosses)
            if (!IsInstanceValid(b)) bossesGone.Add(k);
        foreach (int k in bossesGone) bosses.Remove(k);
        bossesGone.Clear();
        bosses[id] = root;
    }

    /// <summary>A boss npc died or left (RemoveCombatBgmTracker).</summary>
    public static void BossGone(int id) => bosses.Remove(id);

    /// <summary>The world service's update (worldservice_1.cpp:9800-9813): whether a tracked boss is within
    /// <paramref name="distance"/> of <paramref name="at"/> across (GetPlanarDistance, the height left out).</summary>
    public static bool BossNear(Vector3 at, float distance)
    {
        foreach (var b in bosses.Values)
        {
            if (!IsInstanceValid(b) || !b.IsInsideTree()) continue;
            var p = b.GlobalPosition;
            float dx = p.X - at.X, dz = p.Z - at.Z;
            if (dx * dx + dz * dz < distance * distance) return true;
        }
        return false;
    }

    /// <summary>Shimmer meshes on screen now (a check reads it).</summary>
    public static int Seen => seen.Count;

    /// <summary>The ms2_shimmer global is fastshimmer mode 1 (Field.ShimmerShown): the target is drawn only while a shimmer
    /// object on screen passes the near test (<see cref="Near"/>), and the shimmer particle systems test their bound centre
    /// (EffectInstance.WithShimmer); in the other modes every one on screen counts.</summary>
    public static bool NearTest
    {
        get => nearTest;
        set
        {
            if (nearTest == value) return;
            nearTest = value;
            foreach (var p in live) p.Refresh();
        }
    }

    /// <summary>The shimmer option with HDR on (the click runs in the bloom's final pass, which HDR off skips).</summary>
    public bool Enabled
    {
        get => enabled;
        set { enabled = value; Refresh(); }
    }

    /// <summary>Fastshimmer mode 0: the scene hides the hazes behind it (read by Ms2Bloom on the render thread).</summary>
    public bool Occlude
    {
        get => occlude;
        set { occlude = value; rowsValid = false; }
    }

    /// <summary>Main thread: whether the target is drawn from the next frame on (the field's depth, checks).</summary>
    public bool Active => active;

    /// <summary>Render thread: whether the target is drawn in the frame being drawn (read by Ms2Bloom). <see cref="Active"/>
    /// changes on the main thread while the render thread may still draw the frame before it, with the target not drawn.</summary>
    public bool Drawn => drawnFlag.Drawn;

    readonly PassDrawnFlag drawnFlag = new();

    /// <summary>Called on the main thread when <see cref="Active"/> changes (the field asks for the scene depth only then).</summary>
    public System.Action<bool> ActiveChanged;

    /// <summary>Between _EnterTree and _ExitTree: IsInsideTree is still true inside _ExitTree, so a pass leaving while
    /// active would otherwise stay active with the render side still reading its target.</summary>
    bool inTree;

    public override void _EnterTree() { live.Add(this); inTree = true; Refresh(); }

    public override void _ExitTree()
    {
        live.Remove(this);
        inTree = false;
        Refresh();
        if (live.Count == 0) ReleaseDepth();
    }

    void Refresh()
    {
        bool want = enabled && (nearTest ? anyNear : seen.Count > 0) && inTree;
        if (want == active) return;
        if (want)
        {
            rowsValid = false;
            _Process(0);   // the first drawn frame has the window's size and the camera's place
        }
        active = want;
        if (!want) drawnFlag.QueueOff();   // the render thread stops reading the target before it goes idle
        ActiveChanged?.Invoke(want);
        RenderTargetUpdateMode = want ? UpdateMode.Always : UpdateMode.Disabled;
        SetProcess(want);
        if (want) drawnFlag.QueueOn();   // read from the first frame that draws it
        if (!want)
        {
            Size = Idle;   // after Ms2Bloom stops reading it (the render-side flag is off first)
            if (depthOwner == this) ResizeDepth(new Vector2I(1, 1));
        }
    }

    public override void _Process(double delta)
    {
        var size = RendererSettings.PassSize(GetParent().GetViewport());   // full size, as the client's texture 6
        if (size.X > 8 && size != Size) Size = size;
        cam.GlobalTransform = src.GlobalTransform;
        cam.Fov = src.Fov; cam.Near = src.Near; cam.Far = src.Far;
        cam.KeepAspect = src.KeepAspect;
        cam.Projection = src.Projection; cam.Size = src.Size; cam.FrustumOffset = src.FrustumOffset;
        if (occlude) Reproject(Size);
    }

    // fastshimmer mode 0: the field camera's rows of the frame the depth was written in, pushed for this frame's hazes
    Vector4 rowX, rowY, rowW;
    bool rowsValid;

    void Reproject(Vector2I size)
    {
        if (depthOwner != this || depthWant != size)
        {
            depthOwner = this;
            ResizeDepth(size);
            rowsValid = false;
        }
        // the depth texture holds the last frame's view depth (none yet: no row, nothing hidden)
        if (!rowsValid) rowX = rowY = rowW = Vector4.Zero;
        RenderingServer.GlobalShaderParameterSet(PxParam, rowX);
        RenderingServer.GlobalShaderParameterSet(PyParam, rowY);
        RenderingServer.GlobalShaderParameterSet(PwParam, rowW);
        rowsValid = src.Projection != Camera3D.ProjectionType.Orthogonal;
        if (!rowsValid) return;
        var pv = src.GetCameraProjection() * new Projection(src.GlobalTransform.AffineInverse());
        rowX = new Vector4(pv.X.X, pv.Y.X, pv.Z.X, pv.W.X);
        rowY = new Vector4(pv.X.Y, pv.Y.Y, pv.Z.Y, pv.W.Y);
        rowW = new Vector4(pv.X.W, pv.Y.W, pv.Z.W, pv.W.W);
    }

    /// <summary>The viewport texture's id, taken on the main thread at <see cref="Attach"/>: it stays the same for the viewport's
    /// life (resizes keep it), and Viewport.GetTexture may not be called on the render thread (a separate render thread).</summary>
    Rid target;

    /// <summary>The target as a rendering device texture (render thread).</summary>
    public Rid Texture() => RenderingServer.TextureGetRdTexture(target);

    // The view depth texture of mode 0 (one for the process: one field draws at a time). Main thread: the texture the
    // ms2_shimmer_depth global holds, the size asked and the pass that asked; render thread: the device texture and its size.
    static Texture2Drd depthTex;
    static Vector2I depthWant;
    static ShimmerPass depthOwner;
    static Rid depthRd;
    static Vector2I depthSize;
    static Callable resize;

    /// <summary>Main thread: (re)makes the depth texture at <paramref name="size"/> on the render thread, in the order of the
    /// frame's commands. Made there and not in Ms2Bloom's render callback, because setting a Texture2DRD on the render
    /// thread runs the server's pending commands first, which in the middle of a frame's drawing is not safe; here it runs
    /// between commands (the server's queue does not flush inside itself).</summary>
    static void ResizeDepth(Vector2I size)
    {
        if (depthTex == null)
        {
            depthTex = new Texture2Drd();
            // the global takes the texture's id now, on the main thread (a placeholder the render thread replaces in place)
            RenderingServer.GlobalShaderParameterSet(DepthParam, depthTex);
            resize = Callable.From(MakeDepth);
        }
        depthWant = size;
        RenderingServer.CallOnRenderThread(resize);
    }

    /// <summary>Main thread, the last pass gone: the global lets the texture go, then the device texture is freed in order on
    /// the render thread (no cached uniform set keeps it past the field).</summary>
    static void ReleaseDepth()
    {
        if (depthTex == null) return;
        RenderingServer.GlobalShaderParameterSet(DepthParam, default(Variant));
        depthTex.Dispose();   // frees its server texture (Texture2DRD's destructor), queued before the free below
        depthTex = null;
        depthOwner = null;
        depthWant = default;
        RenderingServer.CallOnRenderThread(Callable.From(FreeDepth));
    }

    static void FreeDepth()
    {
        var rd = RenderingServer.GetRenderingDevice();
        if (rd != null && depthRd.IsValid) rd.FreeRid(depthRd);
        depthRd = default;
        depthSize = default;
    }

    static void MakeDepth()
    {
        var rd = RenderingServer.GetRenderingDevice();
        var size = depthWant;
        if (rd == null || depthTex == null || size == depthSize && depthRd.IsValid) return;
        var old = depthRd;
        depthRd = rd.TextureCreate(new RDTextureFormat
        {
            Format = RenderingDevice.DataFormat.R32Sfloat,
            Width = (uint)size.X,
            Height = (uint)size.Y,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit,
        }, new RDTextureView());
        depthSize = size;
        depthTex.TextureRdRid = depthRd;   // the global's texture now views the new one
        if (old.IsValid) rd.FreeRid(old);
    }

    /// <summary>Render thread: the depth texture Ms2Bloom writes this frame's view depth to, and its size.</summary>
    public static Rid DepthTarget(out Vector2I size)
    {
        size = depthSize;
        return depthRd;
    }
}
