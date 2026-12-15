using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Render check (res://tests/pass_first_frame.tscn, no game data; needs a GPU and the project's separate render thread):
/// the shimmer and outline targets are read by Ms2Bloom on the render thread only from the frame their viewports are
/// drawn in. The render thread draws a frame while the main thread runs the next one, so a pass turned on during that
/// next frame (a shimmer mesh coming on screen at a skill's start, an outline added) must not reach the frame being drawn:
/// its target has not been drawn yet, and the shimmer's bends the whole picture by the full perturbation (0.01 of the
/// view) for that one frame.
/// Likewise a pass turned off during that next frame must still be read in the frame being drawn, which draws its target.
/// The check holds the render thread inside a view's frame (a compositor effect before the bloom waits), turns the pass on
/// or off from the main thread meanwhile, lets the frame finish and compares it with the same view drawn with the pass off.
/// With the pass on, the shimmer must bend the top half (the shimmer mesh) and nothing below it, and the outline must
/// show around an outlined object in the bottom half. An undrawn outline mask is zero and outlines nothing, so the outline's
/// turn-on frame looks the same either way; its turn-off frame is the one that shows a wrong read (the outline missing).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PassFirstFrameCheck : Node
{
    const int W = 512, H = 256;
    int failures;
    int mainThread;

    SubViewport vp;
    PassFirstFrameGate gate;
    Callable armGate;
    ShimmerPass shimmer;
    OutlinePass outline;
    Ms2Bloom bloom;

    public override async void _Ready()
    {
        mainThread = System.Environment.CurrentManagedThreadId;
        bool separate = OS.HasFeature("render_thread_fixes_2");
        GD.Print("pass_first_frame: patched engine (separate render thread by default): " + separate);
        vp = new SubViewport { Size = new Vector2I(W, H), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Disabled };
        vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black } });
        AddChild(vp);
        var cam = new Camera3D { Name = "Cam", Current = true, Fov = 40, Position = new Vector3(0, 0, 10) };
        vp.AddChild(cam);
        shimmer = ShimmerPass.Attach(vp, cam);
        outline = OutlinePass.Attach(vp, cam);
        gate = new PassFirstFrameGate { MainThread = mainThread };
        armGate = Callable.From(() => { gate.Armed = true; });
        cam.Compositor = new Compositor { CompositorEffects = new Godot.Collections.Array<CompositorEffect> { gate, (bloom = new Ms2Bloom { BloomScale = 0, Shimmer = shimmer, Outline = outline }) } };

        // white upright stripes across the view: a sideways bend moves their edges
        var white = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.White };
        for (float x = -6.5f; x <= 6.5f; x += 1.3f)
            vp.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(0.4f, 9f) }, MaterialOverride = white, Position = new Vector3(x, 0, 0) });
        // a shimmer mesh over the top half, drawn 0 (a full bend up-left) into the shimmer target
        var black = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Black };
        var haze = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(20f, 4f) }, MaterialOverride = black, Position = new Vector3(0, 2.2f, 1f), Layers = Field.ShimmerLayer };
        vp.AddChild(haze);
        ShimmerPass.Watch(haze, haze.Mesh.GetAabb());

        for (int i = 0; i < 20 && ShimmerPass.Seen == 0; i++) await Frames(1);
        Expect(ShimmerPass.Seen > 0, "the shimmer mesh's notifier reported it on screen");
        await Frames(4);
        var off = Grab();   // the view with the shimmer option off (the pass never drawn)

        // the race: the pass goes on while the render thread is inside the view's frame
        Expect(await ChangeInsideFrame(() => shimmer.Enabled = true), "the render thread was held inside the frame");
        var first = Grab();
        Compare("shimmer, the frame being drawn as it goes on", first, off, top: false, bottom: false);
        vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        await Frames(4);
        Compare("shimmer, drawn frames after", Grab(), off, top: true, bottom: false);

        Expect(await ChangeInsideFrame(() => shimmer.Enabled = false), "the render thread was held inside the frame (shimmer off)");
        Compare("shimmer, the frame being drawn as it goes off", Grab(), off, top: true, bottom: false);
        vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        await Frames(4);
        Compare("shimmer off again", Grab(), off, top: false, bottom: false);

        // the outline mask the same way, with an object on the outline layer (only the mask draws it) in the bottom half
        var red = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Red };
        vp.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(6f, 1.6f) }, MaterialOverride = red, Position = new Vector3(0, -2.4f, 0), Layers = OutlinePass.Bit });
        await Frames(2);
        Expect(await ChangeInsideFrame(() => outline.SetActive(true)), "the render thread was held inside the frame (outline)");
        Compare("outline, the frame being drawn as it goes on", Grab(), off, top: false, bottom: false);
        vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        await Frames(4);
        Compare("outline, drawn frames after", Grab(), off, top: false, bottom: true);
        Expect(await ChangeInsideFrame(() => outline.SetActive(false)), "the render thread was held inside the frame (outline off)");
        Compare("outline, the frame being drawn as it goes off", Grab(), off, top: false, bottom: true);
        vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        await Frames(4);
        Compare("outline off again", Grab(), off, top: false, bottom: false);

        cam.Compositor = null;
        bloom.Release();   // the bloom's render-thread resources, as the field frees them when it leaves
        await Frames(2);

        GD.Print(failures == 0 ? "pass_first_frame: ALL OK" : $"pass_first_frame: {failures} FAILED");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    /// <summary>Draws the view once with the gate armed; in the next main frame (the render thread then inside the view's
    /// frame) runs <paramref name="change"/> and lets the frame finish. The view is not drawn again until set back.</summary>
    async System.Threading.Tasks.Task<bool> ChangeInsideFrame(System.Action change)
    {
        gate.Entered.Reset(); gate.Release.Reset(); gate.SameThread = false;
        vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        // armed from the render thread's command queue, after the update mode: a draw of the view already queued or in
        // flight does not open the gate, only the frame drawn once (the one grabbed) does
        RenderingServer.CallOnRenderThread(armGate);
        // the view's frame is drawn after the main frame it was queued in has ended; look for the render thread inside it at
        // the start of each main frame (before that frame waits for the previous draw to finish)
        bool held = false;
        for (int i = 0; i < 6 && !held; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            held = gate.Entered.Wait(1000);
        }
        held &= !gate.SameThread;
        if (gate.SameThread) GD.PrintErr("pass_first_frame: the render callback ran on the main thread (no separate render thread)");
        change();
        gate.Release.Set();
        await Frames(3);
        return held;
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    Image Grab() => vp.GetTexture().GetImage();

    /// <summary>Counts the pixels of each half that differ from <paramref name="reference"/>; <paramref name="top"/> and
    /// <paramref name="bottom"/> say whether that half should differ (bent) or match.</summary>
    void Compare(string what, Image img, Image reference, bool top, bool bottom)
    {
        int diffTop = 0, diffBottom = 0;
        for (int y = 4; y < H - 4; y++)
        {
            if (y > H / 2 - 24 && y < H / 2 + 24) continue;   // the haze's lower edge
            for (int x = 4; x < W - 4; x++)
            {
                var a = img.GetPixel(x, y); var b = reference.GetPixel(x, y);
                if (Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B) <= 0.1f) continue;
                if (y < H / 2) diffTop++; else diffBottom++;
            }
        }
        bool ok = (diffTop > 0) == top && (diffBottom > 0) == bottom;
        GD.Print($"pass_first_frame: {what}: top {diffTop} px moved (want {(top ? "some" : "none")}), bottom {diffBottom} px moved (want {(bottom ? "some" : "none")}) {(ok ? "ok" : "FAIL")}");
        if (!ok) failures++;
    }

    void Expect(bool ok, string what)
    {
        if (ok) return;
        GD.PrintErr("FAIL " + what);
        failures++;
    }
}
