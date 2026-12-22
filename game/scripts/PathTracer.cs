using Godot;
using Environment = Godot.Environment;

namespace Ms2Godot;

/// <summary>
/// The engine's path tracer, reached by name: the game builds against the stock Godot API, which has none of the path
/// tracing members, so every property and method here goes through Set/Get/Call with cached names. Nothing in this class
/// runs unless <see cref="Settings.PathTracing"/> is on; the names are built on first use.
/// The engine reads its switch (rendering/pathtracing/enabled) once at startup, from the startup file the game writes
/// (<see cref="StartupDisplay"/>), so turning the setting on takes effect at the next start.
/// </summary>
public static class PathTracer
{
    /// <summary>Bits of the rendering server's not-ready reasons.</summary>
    public const int PipelineCompilation = 1, RtShaderCompilation = 2, RtPendingSurfaces = 4, RtStaleGeometry = 8;

    /// <summary>The path tracer's viewport counters (ViewportGetRenderInfo types past the stock three).</summary>
    public enum Counter
    {
        TlasInstances = 3, BlasBuilds, BlasRefits, TrianglesBuilt, TrianglesRefit, DynamicRebakes, DynamicRebakeVertices,
        CapturedMeshes, CapturedVertices, DynamicUpdated, DynamicHeld, DynamicBudgetLimited, PendingSurfaces,
        ScratchUsedKb, ScratchSizeKb, ScratchRollovers, CaptureArenaUsedKb, CaptureArenaSizeKb,
        /// <summary>1 when the viewport's last frame was traced, 0 when the engine rasterized it.</summary>
        Traced,
    }

    /// <summary>Environment.pathtracing_denoiser values.</summary>
    public const int DenoiserNone = 0, DenoiserRayReconstruction = 1;

    /// <summary>RenderingServer.get_pathtracing_denoiser_status()'s status: no plugin, a plugin that cannot run, ready.</summary>
    public const int DenoiserAbsent = 0, DenoiserFailed = 1, DenoiserReady = 2;

    static class Names
    {
        public static readonly StringName Enabled = "pathtracing_enabled";
        public static readonly StringName Denoiser = "pathtracing_denoiser";
        public static readonly StringName MaxBounces = "pathtracing_max_bounces";
        public static readonly StringName Samples = "pathtracing_samples_per_pixel";
        public static readonly StringName SkyShader = "pathtracing_sky_shader_enabled";
        public static readonly StringName DebugMode = "pathtracing_debug_mode";
        public static readonly StringName UseViewport = "use_pathtracing";
        public static readonly StringName NotReady = "get_rendering_not_ready_reasons";
        public static readonly StringName DenoiserStatus = "get_pathtracing_denoiser_status";
        public static readonly StringName DenoiserReset = "pathtracing_denoiser_reset";
    }

    const string EngineSwitch = "rendering/pathtracing/enabled";
    static bool? engineOn, deviceOk;
    static string refusal;
    static bool warned;

    /// <summary>The engine started with its path tracing switch on. GetSetting with a default answers false for an engine
    /// without the setting, as HasSetting did, and is already compiled before any dialog opens (the field's sun atlas
    /// reads settings); HasSetting and its native stub are not.</summary>
    public static bool EngineOn => engineOn ??= ProjectSettings.GetSetting(EngineSwitch, false).AsBool();

    /// <summary>The GPU can run the path tracer (a ray tracing pipeline and ray queries).</summary>
    public static bool DeviceOk => deviceOk ??= RenderingServer.GetRenderingDevice() is { } rd
        && rd.HasFeature(RenderingDevice.Features.RayQuery)
        && ClassDB.ClassHasIntegerConstant("RenderingDevice", PipelineFeature)
        && rd.HasFeature((RenderingDevice.Features)ClassDB.ClassGetIntegerConstant("RenderingDevice", PipelineFeature));

    const string PipelineFeature = "SUPPORTS_RAYTRACING_PIPELINE";

    /// <summary>Why the engine and GPU cannot trace (<see cref="PtGate.Refusal"/>: the switch, the device's features, an
    /// NVIDIA GPU), or empty when they can; decided once.</summary>
    public static string Refusal => refusal ??= PtGate.Refusal(EngineOn, () => DeviceOk, RenderingServer.GetVideoAdapterVendor) ?? "";

    /// <summary>The setting is on and the engine and GPU can trace. Logs once why not when the setting is on.</summary>
    public static bool Active
    {
        get
        {
            if (!Settings.PathTracing) return false;
            if (Refusal.Length > 0 && !warned)
            {
                warned = true;
                GD.Print("path tracing: " + Refusal);
            }
            return Refusal.Length == 0;
        }
    }

    /// <summary>The engine's optional denoiser plugin, as it reported at start (the plugin is loaded once, with the engine's
    /// path tracing switch on): its status (<see cref="DenoiserReady"/> and the rest), whether it runs Ray Reconstruction
    /// and its upscale mode, and its message. Absent on an engine without the plugin interface.</summary>
    public readonly record struct DenoiserPlugin(int Status, bool RayReconstruction, bool Upscale, string Message);

    static DenoiserPlugin? denoiserPlugin;

    public static DenoiserPlugin Denoiser => denoiserPlugin ??= ReadDenoiser();

    static DenoiserPlugin ReadDenoiser()
    {
        var rs = RenderingServer.Singleton;
        if (!rs.HasMethod(Names.DenoiserStatus)) return new DenoiserPlugin(DenoiserAbsent, false, false, "");
        var d = rs.Call(Names.DenoiserStatus).AsGodotDictionary();
        var p = new DenoiserPlugin(d["status"].AsInt32(), d["ray_reconstruction"].AsBool(), d["upscale"].AsBool(), d["message"].AsString());
        if (p.Status != DenoiserAbsent) GD.Print($"path tracing denoiser plugin: {d["name"].AsString()} status {p.Status} rr {p.RayReconstruction} upscale {p.Upscale} {p.Message}");
        return p;
    }

    /// <summary>The plugin is ready and runs Ray Reconstruction.</summary>
    public static bool RayReconstructionReady => Denoiser is { Status: DenoiserReady, RayReconstruction: true };

    /// <summary>The denoiser a traced field uses: Ray Reconstruction when <see cref="Settings.PtRayReconstruction"/> is on
    /// and the plugin runs it, else none.</summary>
    public static int DenoiserFor(bool rayReconstruction) => rayReconstruction && RayReconstructionReady ? DenoiserRayReconstruction : DenoiserNone;

    /// <summary>Ray Reconstruction upscales (<see cref="Settings.PtRrUpscale"/>, the plugin's upscale mode) for
    /// <paramref name="denoiser"/>.</summary>
    public static bool UpscaleFor(int denoiser, bool upscale) => denoiser == DenoiserRayReconstruction && upscale && Denoiser.Upscale;

    /// <summary>The denoiser drops its history (a new field, a camera cut); nothing without the plugin interface.</summary>
    public static void ResetDenoiser()
    {
        if (Denoiser.Status == DenoiserReady) RenderingServer.Singleton.Call(Names.DenoiserReset);
    }

    /// <summary>Turns tracing on or off for an environment with <paramref name="denoiser"/> (<see cref="DenoiserFor"/>); one
    /// sample per pixel unless <paramref name="samples"/> asks for more (stills).</summary>
    public static void Enable(Environment env, bool on, int bounces = 3, int samples = 1, int denoiser = DenoiserNone)
    {
        if (on)
        {
            env.Set(Names.Denoiser, denoiser);
            env.Set(Names.MaxBounces, bounces);
            env.Set(Names.Samples, samples);
        }
        env.Set(Names.Enabled, on);
    }

    public static bool IsEnabled(Environment env) => env.Get(Names.Enabled).AsBool();

    public static void SetSamples(Environment env, int samples) => env.Set(Names.Samples, samples);

    public static void SetBounces(Environment env, int bounces) => env.Set(Names.MaxBounces, bounces);

    /// <summary>Whether the environment's sky shader is traced as the miss radiance (else its radiance map is).</summary>
    public static void SetSkyShader(Environment env, bool on) => env.Set(Names.SkyShader, on);

    public static void SetDebugMode(Environment env, int mode) => env.Set(Names.DebugMode, mode);

    /// <summary>A viewport traces when its world's environment does; false keeps it rasterized (sub-viewports).</summary>
    public static void SetViewport(Viewport vp, bool on) => vp.Set(Names.UseViewport, on);

    /// <summary>The rendering server's not-ready reason bits (<see cref="RtShaderCompilation"/> and the rest).</summary>
    public static int NotReady() => RenderingServer.Singleton.Call(Names.NotReady).AsInt32();

    static bool? hasNotReady;

    /// <summary>A pipeline compile is in flight (<see cref="PipelineCompilation"/>); false on an engine without the
    /// not-ready reasons. A render-thread round trip: read it at most once a frame.</summary>
    public static bool PipelinesCompiling =>
        (hasNotReady ??= RenderingServer.Singleton.HasMethod(Names.NotReady)) && (NotReady() & PipelineCompilation) != 0;

    /// <summary>The traced hit shaders are built: the field's lights and sky can switch to their traced forms.</summary>
    public static bool ShadersReady => (NotReady() & RtShaderCompilation) == 0;

    public static long Read(Viewport vp, Counter c) => Read(vp.GetViewportRid(), c);

    /// <summary>A viewport's counter. From the main thread a render-thread round trip.</summary>
    public static long Read(Rid vp, Counter c) =>
        RenderingServer.ViewportGetRenderInfo(vp, RenderingServer.ViewportRenderInfoType.Visible, (RenderingServer.ViewportRenderInfo)(int)c);
}
