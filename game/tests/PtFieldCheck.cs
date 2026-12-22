using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ms2.Formats.World;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check run (res://tests/pt_field.tscn, with game data) of the path tracer's field state over field changes, window
/// resizes, toggles and effect lights. It needs the engine's path tracing switch on ([rendering] pathtracing/enabled=true
/// in an override.cfg next to project.godot) and a GPU <see cref="PathTracer.Active"/> accepts; else it prints SKIP and
/// quits with 2. It opens the HUD offline in its start field (<c>--field</c>), then, after <c>--</c>:
/// <list type="number">
/// <item>raster: path tracing off, <c>--pt-swaps=N</c> (10) field changes (HudScene.SwapField), each settled
/// <c>--pt-settle=s</c> (6) seconds, then a full garbage collection and 10 frames, one row each with the rendering
/// server's texture, buffer and video memory;</item>
/// <item>traced: the same with path tracing on. FAIL when the texture memory grows more over the traced changes than over
/// the raster ones plus 10 MB, or when more than one encode pass holds its GPU resources (<see cref="PtEncode.Live"/>).
/// The buffer and video memory are printed, not checked (the engine's acceleration structures are its own);</item>
/// <item>resize: the window 1280x720 to 1600x900 and back: FAIL unless the encode starts its history again at each size
/// (<see cref="PtEncode.Restarts"/>);</item>
/// <item>wait: the field's first traced frame, at most 300 s after the last change (the hit shaders and pipelines compile on
/// a first run);</item>
/// <item>toggles: path tracing off, on and off in one frame, five times, then on again: FAIL when more encode passes hold
/// GPU resources once the render thread has run than before (a pass released before its render-thread setup ran);</item>
/// <item>compile: with the field traced, a new blended shader every 10 frames, whose raster pipelines compile in the
/// background: FAIL when no compile was seen, when a frame was not traced, or when the encode missed a traced frame
/// (more than two of the 120: the counters are read at the frame's edges) or started its history again;</item>
/// <item>light burst: effect lights started, dimmed and ended as a skill burst does, for <c>--pt-burst=s</c> (4) seconds:
/// FAIL when the path tracer's copies of the field's lights make more Godot light nodes than lights were started.</item>
/// </list>
/// Quits with 0 when every step passed, else 1.
/// </summary>
public partial class PtFieldCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        Settings.PathTracing = false;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PtFieldDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The run's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class PtFieldDriver : Node
{
    enum Step { Start, Raster, Traced, Wait, Resize, Toggles, Compile, Burst, Done }

    const double TextureSlackMb = 10;
    int swaps = 10;
    double settleSec = 6, burstSec = 4;
    HudScene hud;
    Step step = Step.Start;
    int swapsDone, failures, frames;
    Field waitingFor;
    ulong loadedAt;
    double t;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<long> rasterTex = new(), tracedTex = new();
    int restartsBefore, liveBefore;
    int collectWait = -1;
    int burstStarts, lightNodes;
    readonly List<FieldLight> burstLights = new();
    int burstPhase;
    double burstAt;

    public override void _Ready()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a.StartsWith("--pt-swaps=", StringComparison.Ordinal)) swaps = int.Parse(a["--pt-swaps=".Length..], CultureInfo.InvariantCulture);
            else if (a.StartsWith("--pt-settle=", StringComparison.Ordinal)) settleSec = double.Parse(a["--pt-settle=".Length..], CultureInfo.InvariantCulture);
            else if (a.StartsWith("--pt-burst=", StringComparison.Ordinal)) burstSec = double.Parse(a["--pt-burst=".Length..], CultureInfo.InvariantCulture);
        }
        GetTree().NodeAdded += n => { if (n is OmniLight3D or SpotLight3D) lightNodes++; };
        GD.Print($"pt field: swaps {swaps}, settle {settleSec}s, burst {burstSec}s, adapter {RenderingServer.GetVideoAdapterName()}");
    }

    static Field CurrentField(SceneTree tree) => tree.GetFirstNodeInGroup(Field.Group) as Field;

    /// <summary>The field after the last change has loaded and stood the settle time.</summary>
    bool Settled()
    {
        var f = CurrentField(GetTree());
        if (f == null || f == waitingFor || !f.IsLoaded || !Field.LoadComplete) { loadedAt = 0; return false; }
        if (loadedAt == 0) loadedAt = Time.GetTicksMsec();
        return Time.GetTicksMsec() - loadedAt >= settleSec * 1000;
    }

    static (long tex, long buf, long vmem) Memory() => (
        (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed),
        (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.BufferMemUsed),
        (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed));

    static double Mb(long b) => b / 1048576.0;

    void Fail(string why)
    {
        failures++;
        GD.Print("pt field: FAIL " + why);
    }

    public override void _Process(double delta)
    {
        t += delta;
        if (Time.GetTicksMsec() - startMs > 1_800_000) { Fail($"timed out at {step}"); Finish(); return; }
        switch (step)
        {
            case Step.Start:
                if (GetTree().CurrentScene is not HudScene h || !Settled()) return;
                hud = h;
                if (PathTracer.Refusal.Length > 0)
                {
                    GD.Print("pt field: SKIP " + PathTracer.Refusal);
                    GetTree().Quit(2);
                    SetProcess(false);
                    return;
                }
                step = Step.Raster;
                Swap();
                return;
            case Step.Raster:
            case Step.Traced:
                if (!Settled()) return;
                if (collectWait < 0)
                {
                    // the old field's textures go when the GC finalizes their wrappers: collect first so both runs read the
                    // memory still held, not a sawtooth of pending finalizers
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    collectWait = 10;
                }
                if (--collectWait > 0) return;
                collectWait = -1;
                Row(step == Step.Raster ? rasterTex : tracedTex);
                if (swapsDone < swaps) { Swap(); return; }
                if (step == Step.Raster)
                {
                    Settings.PathTracing = true;
                    step = Step.Traced;
                    swapsDone = 0;
                    Swap();
                    return;
                }
                CheckTraced();
                step = Step.Wait;
                t = 0;
                return;
            case Step.Wait:
                // the engine rasterizes until the traced hit shaders and pipelines of the field are built
                if (PathTracer.Read(GetViewport(), PathTracer.Counter.Traced) != 1)
                {
                    if (t < 300) return;
                    Fail($"the field was not traced within {t:F0} s (not ready {PathTracer.NotReady()}, pending surfaces {PathTracer.Read(GetViewport(), PathTracer.Counter.PendingSurfaces)}, instances {PathTracer.Read(GetViewport(), PathTracer.Counter.TlasInstances)})");
                    Finish();
                    return;
                }
                GD.Print(FormattableString.Invariant($"pt field: traced {t:F1} s after the last change settled"));
                step = Step.Resize;
                t = 0;
                frames = 0;
                restartsBefore = PtEncode.Restarts;
                GetTree().Root.Size = new Vector2I(1600, 900);
                return;
            case Step.Resize:
                frames++;
                if (frames == 30) GetTree().Root.Size = new Vector2I(1280, 720);
                if (frames < 60) return;
                int restarts = PtEncode.Restarts - restartsBefore;
                GD.Print($"pt field: resize history restarts {restarts}");
                if (restarts < 2) Fail($"resize: {restarts} history restarts over two size changes");
                step = Step.Toggles;
                frames = 0;
                return;
            case Step.Toggles:
                var f = CurrentField(GetTree());
                if (frames == 0) liveBefore = PtEncode.Live;
                if (frames < 5)
                {
                    f.PtSet(false);
                    f.PtSet(true);
                    f.PtSet(false);
                }
                else if (frames == 5) f.PtSet(true);
                frames++;
                if (frames < 40) return;
                GD.Print($"pt field: encode passes live before toggles {liveBefore}, after {PtEncode.Live}");
                if (PtEncode.Live != liveBefore) Fail($"toggles: {PtEncode.Live} encode passes hold GPU resources, {liveBefore} before");
                step = Step.Compile;
                t = 0;
                frames = 0;
                return;
            case Step.Compile:
                if (t < 3 || !Compile()) return;   // traced again after the toggles
                step = Step.Burst;
                t = 0;
                burstAt = 0;
                lightNodes = 0;
                return;
            case Step.Burst:
                if (t < 3) return;   // the traced lights are set up
                Burst();
                return;
        }
    }

    int compiling, rasterized, encodedBefore;

    /// <summary>120 frames with new blended shaders on every 10th up to the 100th; true when they are over.</summary>
    bool Compile()
    {
        if (frames == 0) { restartsBefore = PtEncode.Restarts; encodedBefore = PtEncode.Encoded; }
        if (frames % 10 == 0 && frames < 100)
            for (int i = 0; i < 8; i++) AddBlendedShader(i);
        if (PathTracer.PipelinesCompiling) compiling++;
        if (PathTracer.Read(GetViewport(), PathTracer.Counter.Traced) != 1) rasterized++;
        if (++frames < 120) return false;
        int stopped = PtEncode.Restarts - restartsBefore, encoded = PtEncode.Encoded - encodedBefore;
        GD.Print($"pt field: compile seen on {compiling} of {frames} frames, {rasterized} rasterized, {encoded} encoded (not ready {PathTracer.NotReady()}), encode started again {stopped} times");
        if (compiling == 0) Fail("compile: no compile was seen, the step proves nothing");
        if (rasterized > 0) Fail($"compile: {rasterized} frames were rasterized");
        if (encoded < frames - rasterized - 2) Fail($"compile: {frames - rasterized} frames were traced and {encoded} encoded");
        if (stopped > 0) Fail($"compile: the encode stopped on a traced frame, its history started again {stopped} times");
        return true;
    }

    readonly long run = DateTime.UtcNow.Ticks % 1000000;
    int shaders;

    /// <summary>A small quad in view with a shader of its own. Its source differs in every run: a source the driver's
    /// disk cache knows compiles between two frames and the step would see nothing.</summary>
    void AddBlendedShader(int place)
    {
        var camera = GetViewport().GetCamera3D();
        string seed = FormattableString.Invariant($"{run}.0 + {++shaders}.0");
        var quad = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(10, 10) },
            MaterialOverride = new ShaderMaterial
            {
                Shader = new Shader
                {
                    Code = "shader_type spatial;\nrender_mode unshaded, blend_add;\nvoid fragment() {\n" +
                        "float v = " + seed + ";\nfor (int i = 0; i < 24; i++) v = fract(sin(v * 12.9898 + UV.x) * 43758.5453) + cos(v + UV.y);\n" +
                        "ALBEDO = vec3(abs(v) * 0.01);\nALPHA = 0.01;\n}",
                },
            },
        };
        CurrentField(GetTree()).AddChild(quad);
        quad.GlobalPosition = camera.GlobalPosition - camera.GlobalBasis.Z * 300 + camera.GlobalBasis.X * (place * 12 - 42);
    }

    void Swap()
    {
        waitingFor = CurrentField(GetTree());
        loadedAt = 0;
        swapsDone++;
        hud.SwapField();
    }

    void Row(List<long> into)
    {
        var (tex, buf, vmem) = Memory();
        into.Add(tex);
        GD.Print(FormattableString.Invariant(
            $"pt field: {(step == Step.Raster ? "raster" : "traced")} swap {swapsDone} tex_mb {Mb(tex):F1} buf_mb {Mb(buf):F1} vmem_mb {Mb(vmem):F1} encode_live {PtEncode.Live}"));
    }

    void CheckTraced()
    {
        double raster = Mb(rasterTex[^1] - rasterTex[0]), traced = Mb(tracedTex[^1] - tracedTex[0]);
        GD.Print(FormattableString.Invariant($"pt field: texture growth raster {raster:F1} MB, traced {traced:F1} MB over {swaps - 1} changes"));
        if (traced > raster + TextureSlackMb) Fail(FormattableString.Invariant($"swaps: traced texture growth {traced:F1} MB > raster {raster:F1} + {TextureSlackMb} MB"));
        if (PtEncode.Live != 1) Fail($"swaps: {PtEncode.Live} encode passes hold GPU resources after {swaps} changes, 1 expected");
    }

    /// <summary>Every 0.2 s: two effect lights start, then dim, then end; the light nodes made are counted.</summary>
    void Burst()
    {
        if (t - 3 > burstSec)
        {
            foreach (var l in burstLights) FieldLights.End(l);
            burstLights.Clear();
            GD.Print($"pt field: light burst {burstStarts} effect lights started, {lightNodes} light nodes made");
            if (lightNodes > burstStarts) Fail($"burst: {lightNodes} light nodes made for {burstStarts} started lights");
            Finish();
            return;
        }
        if (t - burstAt < 0.2) return;
        burstAt = t;
        switch (burstPhase++ % 3)
        {
            case 0:
                for (int i = 0; i < 2; i++)
                {
                    var p = new EffectLightParam { Diffuse = new[] { 1f, 0.6f, 0.2f }, Dimmer = 1, Range = 600, Constant = 1, Linear = 0.01f };
                    var l = FieldLights.Start(p, new Ms2.Formats.Model.Vec3(i * 150, 0, 150));
                    if (l == null) continue;
                    burstLights.Add(l);
                    burstStarts++;
                }
                break;
            case 1:
                foreach (var l in burstLights) FieldLights.SetDimmer(l, 0.5f);
                break;
            default:
                foreach (var l in burstLights) FieldLights.End(l);
                burstLights.Clear();
                break;
        }
    }

    void Finish()
    {
        GD.Print("pt field: " + (failures == 0 ? "OK" : $"FAIL {failures}"));
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
        step = Step.Done;
    }
}
