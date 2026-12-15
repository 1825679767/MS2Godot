using Godot;

namespace Ms2Godot;

/// <summary>
/// The client's outline click (PostProcessingService::CreateOutlineClick @0x1416a9e20, postprocessingservice.cpp:2752-2770):
/// the outlined objects alone, drawn into texture 10 with their own depth buffer (NiRenderTargetGroup::Create(buffer, renderer,
/// true, true)), cleared to black. MS2OutlinePreProcessor::PreRenderProcessList (@0x1414d3360, ms2outlinepreprocessor.cpp:105-153)
/// swaps every outlined render object's material for the outline material, which writes the colour its POutlineColor extra
/// data holds (FUN_1414d37a0, :162: colour index 0, 1, 2 -> red, green, blue), and draws the local player's objects
/// (CollectOutlineTargets, :219-) in black, so the player in front of an outlined object covers it in the mask.
/// Here a full-size viewport that follows the main camera draws visual layer <see cref="Layer"/>, where world/FieldOutlines
/// puts the outlined objects' copies; Ms2Bloom blurs the target and composites it (OutlineRenderStep). The main camera does
/// not draw the layer (<see cref="Field.MainCullMask"/>).
/// It is drawn only while something is outlined (<see cref="SetActive"/>): the client's step 0x11 is active only while an
/// object is (SetStepActive(0x11, any), :139), so with nothing outlined neither the mask nor the composite costs a frame.
/// A disabled viewport keeps its colour, depth and 3D buffers, so while nothing is outlined it is shrunk to <see cref="Idle"/>
/// and sized back to the window when an object is outlined again.
/// </summary>
public partial class OutlinePass : SubViewport
{
    public const int Layer = 18;
    public const uint Bit = 1u << (Layer - 1);
    /// <summary>The size kept while nothing is outlined.</summary>
    public static readonly Vector2I Idle = new(2, 2);

    Camera3D src, cam;

    public static OutlinePass Attach(Node parent, Camera3D main)
    {
        main.CullMask &= ~Bit;
        var vp = new OutlinePass { Name = "OutlinePass", src = main, TransparentBg = false, Size = Idle, RenderTargetUpdateMode = UpdateMode.Disabled, Msaa3D = Viewport.Msaa.Disabled };
        vp.cam = new Camera3D { CullMask = Bit, Current = true, Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Disabled } };
        vp.cam.AddToGroup(GammaGuard.Exempt);   // the mask keeps its own values (0 or 1 per channel), read by Ms2Bloom
        vp.AddChild(vp.cam);
        vp.target = vp.GetTexture().GetRid();
        parent.AddChild(vp);
        vp.SetProcess(false);
        return vp;
    }

    /// <summary>Main thread: whether the mask is drawn from the next frame on, set by world/FieldOutlines when the first copy
    /// comes and the last goes.</summary>
    public bool Active => active;
    bool active;

    /// <summary>Render thread: whether the mask is drawn in the frame being drawn (read by Ms2Bloom); see <see cref="PassDrawnFlag"/>.</summary>
    public bool Drawn => drawnFlag.Drawn;

    readonly PassDrawnFlag drawnFlag = new();

    // a viewport out of the tree is not drawn: the render side stops reading the mask while the pass is away, and reads it
    // again from the first frame it is drawn after coming back (Active stays as world/FieldOutlines set it)
    public override void _ExitTree() { if (active) drawnFlag.QueueOff(); }
    public override void _EnterTree() { if (active) drawnFlag.QueueOn(); }

    public override void _Process(double delta)
    {
        var size = RendererSettings.PassSize(GetParent().GetViewport());   // full size, as the client's texture 10
        if (size.X > 8 && size != Size) Size = size;
        cam.GlobalTransform = src.GlobalTransform;
        cam.Fov = src.Fov; cam.Near = src.Near; cam.Far = src.Far;
        cam.KeepAspect = src.KeepAspect;
        cam.Projection = src.Projection; cam.Size = src.Size; cam.FrustumOffset = src.FrustumOffset;
    }

    public void SetActive(bool active)
    {
        if (active == this.active) return;
        if (active) _Process(0);   // the first drawn frame has the window's size and the camera's place
        this.active = active;
        if (!active) drawnFlag.QueueOff();   // the render thread stops reading the mask before it goes idle
        RenderTargetUpdateMode = active ? UpdateMode.Always : UpdateMode.Disabled;
        SetProcess(active);
        if (active) drawnFlag.QueueOn();   // read from the first frame that draws it
        else Size = Idle;   // after Ms2Bloom stops reading it (the render-side flag is off first)
    }

    /// <summary>The viewport texture's id, taken on the main thread at <see cref="Attach"/>: it stays the same for the viewport's
    /// life (resizes keep it), and Viewport.GetTexture may not be called on the render thread (a separate render thread).</summary>
    Rid target;

    /// <summary>The target as a rendering device texture (render thread).</summary>
    public Rid Texture() => RenderingServer.TextureGetRdTexture(target);
}
