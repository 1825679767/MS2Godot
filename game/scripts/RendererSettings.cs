using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// The renderer's multisampling and vsync from the graphic options (and the settings file's anisotropic filtering and
/// screen-space antialiasing, <see cref="Settings.Anisotropic"/> and <see cref="Settings.ScreenAa"/>), as MS2RenderService::CreateRendererSized
/// (ms2renderservice.cpp:601-609) creates the renderer with them: m_eDX9FBFormat = GetMultisampleValue(multisamplingIdx)
/// (graphicoptiontable.cpp:178-192) and m_bVSync. The client's world is drawn into an offscreen target made with the
/// renderer's multisample type (PostProcessingService::CreateOffscreenTarget, postprocessingservice.cpp:1494-1555), which
/// here is the root viewport's 3D buffer. Its glow target and the post textures (:2520-2540), the model views
/// (renderedtexturerenderclick.cpp:252-257) and the movie targets are made with MULTISAMPLE_NONE, so GlowPass and the
/// avatar / portrait / ridee views keep Msaa.Disabled.
/// </summary>
public static class RendererSettings
{
    static Window Root => (Engine.GetMainLoop() as SceneTree)?.Root;

    /// <summary>The viewport multisampling of a framebuffer mode (<see cref="GraphicOptionTable.MultisampleCount"/>), at most
    /// the 8 samples Godot has.</summary>
    public static Viewport.Msaa Msaa(int fbMode) => GraphicOptionTable.MultisampleCount(fbMode) switch
    {
        >= 8 => Viewport.Msaa.Msaa8X,
        >= 4 => Viewport.Msaa.Msaa4X,
        >= 2 => Viewport.Msaa.Msaa2X,
        _ => Viewport.Msaa.Disabled,
    };

    /// <summary>The world viewport's multisampling from a framebuffer mode.</summary>
    public static void ApplyMultisample(Viewport world, int fbMode)
    {
        if (world != null) world.Msaa3D = Msaa(fbMode);
    }

    /// <summary>The window's vsync. In the client vsync clears COptimizer's frame limit (ms2renderservice.cpp:607-609); here
    /// the player's explicit frame limit option stays governed by <see cref="ApplyFrameLimit"/>.</summary>
    public static void ApplyVsync(bool on)
    {
        if (DisplayServer.GetName() == "headless") return;
        DisplayServer.WindowSetVsyncMode(on ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
    }

    static bool windowFocused = true, windowMinimized, idle;
    static int? perfFpsOverride;

    /// <summary>Records the perf benchmark FPS cap (MS2_PERF_MAXFPS) so user/background caps never override perf runs.</summary>
    public static void SetPerfFpsOverride(int fps)
    {
        perfFpsOverride = fps;
        ApplyFrameLimit();
    }

    /// <summary>Updates window focus / minimized state and applies the foreground or background frame limit at once.</summary>
    public static void SetWindowActivity(bool focused, bool minimized)
    {
        if (windowFocused == focused && windowMinimized == minimized) return;
        windowFocused = focused;
        windowMinimized = minimized;
        ApplyFrameLimit();
    }

    /// <summary>Nobody plays (<see cref="IdleFrameCapHost"/>), or somebody does again: the idle cap goes on or off at once.</summary>
    public static void SetIdle(bool on)
    {
        if (idle == on) return;
        idle = on;
        ApplyFrameLimit();
    }

    /// <summary>Applies <see cref="FrameLimiter.EffectiveMaxFps"/> to <see cref="Engine.MaxFps"/> (zero allocation).</summary>
    public static void ApplyFrameLimit()
    {
        int target = FrameLimiter.EffectiveMaxFps(
            Settings.FrameLimit, Settings.BgFrameLimitOn, Settings.BgFrameLimit,
            windowFocused, windowMinimized, perfFpsOverride, idle);
        if (Engine.MaxFps != target) Engine.MaxFps = target;
    }

    static readonly StringName SaturateEachBlendMethod = "viewport_set_saturate_each_blend";
    static int saturateEachBlendBound = -1;   // -1 not looked up yet, 0 the engine lacks it, 1 present

    /// <summary>Turns the 8-bit transparent pass (project setting rendering/transparency/saturate_each_blend: each blend clamps to
    /// [0, 1] as in the client's A8R8G8B8 target) on or off for one viewport; it is on by default. The engine's
    /// RenderingServer.viewport_set_saturate_each_blend is called by name, so an engine without it skips this. The setting
    /// itself stays as the project file has it, which keeps its pipelines precompiled.</summary>
    public static void SetSaturateEachBlend(Rid viewport, bool enable)
    {
        var rs = RenderingServer.Singleton;
        if (saturateEachBlendBound < 0) saturateEachBlendBound = rs.HasMethod(SaturateEachBlendMethod) ? 1 : 0;
        if (saturateEachBlendBound == 1) rs.Call(SaturateEachBlendMethod, viewport, enable);
    }

    /// <summary>The size the 3D world is drawn at in <paramref name="parent"/>: the window's size, scaled down while FSR is on.
    /// The glow, outline and shimmer passes use it, so their textures line up with the scene Ms2Bloom reads; their sampling
    /// steps stay in window pixels (see Ms2Bloom).</summary>
    public static Vector2I PassSize(Viewport parent)
    {
        var window = (Vector2I)parent.GetVisibleRect().Size;
        if (parent.Scaling3DMode != Viewport.Scaling3DModeEnum.Fsr) return window;
        // the root's scale carries the content ratio (ScreenMode.ContentRatio) while its visible rect is in layout units
        float scale = parent == Root ? UiRaster.ChosenScale(parent.Scaling3DScale, ScreenMode.ContentRatio) : parent.Scaling3DScale;
        var (w, h) = Ms2.Formats.Options.FsrScaling.InternalSize(window.X, window.Y, scale);
        return new Vector2I(w, h);
    }

    /// <summary>
    /// FSR 1 resolution scaling (<see cref="Settings.Fsr"/>) on the viewport the world is drawn in: the 3D image is rendered
    /// at the scale and upscaled by the engine's FSR 1 on its way to the window, and the 2D layers drawn over it (the HUD,
    /// names, damage numbers) keep the window's pixels. With the setting off nothing is touched (the engine's own bilinear
    /// mode at scale 1); turning it off again puts those two back. While path tracing runs the setting is ignored (the
    /// traced image is drawn at window size; PtDriver also restores the scale as it turns off), so the scale stays 1.
    /// Safe at any time: the viewport reallocates its 3D buffers at the next frame.
    /// </summary>
    public static void ApplyFsr(Viewport vp = null)
    {
        vp ??= Root;
        if (vp == null) return;
        float scale = Settings.Fsr;
        bool want = FsrScaling.IsOn(scale);
        if (want && PathTracer.Active)
        {
            if (!fsrIgnoredLogged) GD.Print("renderer: fsr " + FsrScaling.Name(scale) + " ignored while path tracing runs");
            fsrIgnoredLogged = true;
            want = false;
        }
        // the root's 3D buffers follow its render target, the screen's pixels while the UI is drawn there (ScreenMode.ContentRatio)
        float ratio = vp == Root ? ScreenMode.ContentRatio : 1f;
        if (want)
        {
            vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Fsr;
            vp.Scaling3DScale = scale * ratio;
            vp.FsrSharpness = Settings.FsrSharpness;
        }
        else if (vp.Scaling3DMode == Viewport.Scaling3DModeEnum.Fsr)
        {
            vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
            vp.Scaling3DScale = ratio;
        }
    }
    static bool fsrIgnoredLogged;

    /// <summary>Applies <see cref="Settings.Anisotropic"/> to the world viewport at once.</summary>
    public static void ApplyAnisotropic(Viewport vp = null)
    {
        vp ??= Root;
        if (vp != null) vp.AnisotropicFilteringLevel = Settings.Anisotropic;
    }

    /// <summary>Applies <see cref="Settings.ScreenAa"/> to the world viewport at once.</summary>
    public static void ApplyScreenAa(Viewport vp = null)
    {
        vp ??= Root;
        if (vp != null) vp.ScreenSpaceAA = Settings.ScreenAa;
    }

    static readonly StringName CbModeParam = "ms2_cb_mode";
    static readonly StringName FxOpacityParam = "ms2_fx_opacity";

    /// <summary>Pushes <see cref="Settings.ColourBlind"/> to the global shader uniform <c>ms2_cb_mode</c> (used only by
    /// enemy danger effects with <c>cb_danger</c> set) and notifies live <see cref="Ui.DamageText"/> instances. One shader
    /// parameter update on change; zero per-frame work.</summary>
    public static void ApplyColourBlind()
    {
        RenderingServer.GlobalShaderParameterSet(CbModeParam, (int)Settings.ColourBlind);
        Settings.NotifyColourBlindChanged();
    }

    /// <summary>Pushes <see cref="Settings.PartyEffectOpacity"/>, <see cref="Settings.OtherEffectOpacity"/> and
    /// <see cref="Settings.KeepPartySupportZones"/> to the global shader uniform <c>ms2_fx_opacity</c>. One shader parameter
    /// update on change; zero per-frame work and zero material duplication.</summary>
    public static void ApplyEffectOpacity()
    {
        var (p, o, ps, os) = EffectOpacityOptions.ShaderVector(Settings.PartyEffectOpacity, Settings.OtherEffectOpacity, Settings.KeepPartySupportZones);
        RenderingServer.GlobalShaderParameterSet(FxOpacityParam, new Vector4(p, o, ps, os));
    }

    /// <summary>CreateRendererSized at startup: the saved option's multisampling on the root viewport and its vsync.</summary>
    public static void ApplyAtStartup()
    {
        var root = Root;
        if (root == null) return;
        var g = GameOptions.Current.GraphicOption;
        ApplyMultisample(root, GraphicOptionTable.GetMultisampleValue(g.MultisamplingIndex));
        ApplyVsync(g.Vsync);
        // the settings file's extras beyond the client's options; their defaults are the engine's own (4x, no pass)
        root.AnisotropicFilteringLevel = Settings.Anisotropic;
        root.ScreenSpaceAA = Settings.ScreenAa;
        ApplyFsr(root);
        HdrOutput.Apply(root);
        ApplyFrameLimit();
        ApplyColourBlind();
        ApplyEffectOpacity();
        GD.Print($"renderer: multisampling {g.MultisamplingIndex} ({root.Msaa3D}), vsync {(g.Vsync ? "on" : "off")}, " +
                 $"anisotropic {root.AnisotropicFilteringLevel}, screen aa {root.ScreenSpaceAA}, " +
                 $"3D scale {(root.Scaling3DMode == Viewport.Scaling3DModeEnum.Fsr ? $"fsr {FsrScaling.Name(UiRaster.ChosenScale(root.Scaling3DScale, ScreenMode.ContentRatio))} sharpness {root.FsrSharpness}" : "off")}, " +
                 $"hdr {(HdrOutput.Active ? $"on (maxLinear {HdrOutput.MaxLinear:F2})" : Settings.HdrOutput ? "requested (sdr fallback)" : "off")}, " +
                 $"max fps {(Engine.MaxFps > 0 ? Engine.MaxFps.ToString() : "off")}");
    }
}
