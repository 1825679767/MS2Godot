using System;
using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Opt-in HDR display output controller (default off). Uses Godot 4.8's window HDR APIs
/// (<see cref="Window.HdrOutputRequested"/>, <see cref="DisplayServer.WindowSetHdrOutputMaxLuminance"/>,
/// <see cref="DisplayServer.WindowSetHdrOutputReferenceLuminance"/>, <see cref="Window.GetOutputMaxLinearValue"/>)
/// to enable HDR output on supported Vulkan/D3D12 displays (Windows and Linux Wayland) and fall back cleanly to SDR
/// when the display server, renderer or monitor does not report HDR support (including Linux X11 and gl_compatibility).
/// When off or fallen back without a requested HDR swapchain, <see cref="MaxLinear"/> stays 1.0 and <c>ms2_hdr_2d</c>
/// stays 0.0, keeping SDR rendering bit-identical. Whenever Godot 4.8's main viewport is in linear HDR 2D
/// (<see cref="Window.HdrOutputRequested"/> or <see cref="Viewport.UseHdr2D"/>), <c>ms2_hdr_2d</c> is set to 1.0 so
/// sRGB-authored 2D shaders (<see cref="Ui.ColorMap"/>, <c>yuv_video.gdshader</c>, <c>backdrop_stars.gdshader</c>,
/// <see cref="ScreenBrightness"/>) remain accurate at paper white without washout or negative values.
/// No per-frame polling: luminance changes arrive via <see cref="Window.OutputMaxLinearValueChanged"/>.
///
/// Known SDR-clamped / linear-2D paths under HDR output:
/// - <see cref="Ms2Bloom"/> intermediate bloom/bright/DoF quarter targets (MODEs 0, 1, 8, 9) use 8-bit R8G8B8A8Unorm
///   targets (matching the client's D3D9 bloom shape), so fully blurred DoF areas clamp at paper white;
/// - <see cref="GammaGuard"/> fallback LUT (used only if Ms2Bloom fails to initialize) is 8-bit SDR;
/// - Flash 2D <see cref="CanvasItemMaterial"/> add/sub/mul blends (<see cref="Ui.As3View"/>, <see cref="Ui.MovieClipNode"/>,
///   <see cref="Ui.Native.NMenuButton"/>) blend in linear space when Godot's main viewport uses HDR 2D;
/// - 3D shaders that clamp ALBEDO to [0, 1] (<c>character_lit.gdshader</c>, <c>EffectInstance</c>, <c>FieldRain</c>,
///   <c>line_lit.gdshaderinc</c>, <c>field_lit.gdshader</c> alpha_boost) reach HDR only via bloom or additive blending;
/// - <see cref="Ui.CharacterListScene"/> portrait capture SubViewport (<c>UseHdr2D = false</c>) and
///   <see cref="Ms2Bloom.GammaOut"/> UI preview views stay strictly SDR at paper white.
/// </summary>
public static class HdrOutput
{
    static readonly StringName Hdr2DParam = "ms2_hdr_2d";

    static Window Root => (Engine.GetMainLoop() as SceneTree)?.Root;

    // Volatile fields written on main thread (Apply / OutputMaxLinearValueChanged) and read on render thread (Ms2Bloom / PtEncode).
    static volatile float maxLinear = 1f;
    static volatile bool active;
    static volatile bool hdr2dActive;
    static Window watchedRoot;
    static string lastLog;
    const string SaturateEachBlendSetting = "rendering/transparency/saturate_each_blend";
    // project.godot turns it on; SetState writes only on change.
    static bool saturateEachBlend = true;

    /// <summary>Whether HDR display output is currently active with headroom above paper white.</summary>
    public static bool Active => active;

    /// <summary>Whether the main viewport is currently rendering 2D in linear HDR 2D (<c>ms2_hdr_2d == 1</c>).</summary>
    public static bool Hdr2DActive => hdr2dActive;

    /// <summary>Effective linear headroom ceiling (1.0 in SDR or fallback; &gt; 1.0 when HDR output is active).</summary>
    public static float MaxLinear => maxLinear;

    /// <summary>Whether the active renderer has a RenderingDevice supporting HDR output (false on gl_compatibility/headless).</summary>
    static bool HasHdrRenderingDevice()
    {
        var rd = RenderingServer.GetRenderingDevice();
        return rd != null && rd.HasFeature(RenderingDevice.Features.HdrOutput);
    }

    /// <summary>Whether the current display server, rendering device and main window report HDR output support.</summary>
    public static bool IsSupported()
    {
        if (DisplayServer.GetName() == "headless") return false;
        if (!HasHdrRenderingDevice()) return false;
        if (!DisplayServer.HasFeature(DisplayServer.Feature.HdrOutput)) return false;
        return DisplayServer.WindowIsHdrOutputSupported();
    }

    /// <summary>Applies <see cref="Settings.HdrOutput"/>, <see cref="Settings.HdrPeakNits"/> and
    /// <see cref="Settings.HdrPaperWhiteNits"/> to the main window (live, no restart required).</summary>
    public static void Apply(Window root = null)
    {
        root ??= Root;
        if (root == null) return;
        bool headless = DisplayServer.GetName() == "headless";
        bool want = Settings.HdrOutput;
        float peak = Settings.HdrPeakNits;
        float paperWhite = Settings.HdrPaperWhiteNits;
        bool hasRd = !headless && HasHdrRenderingDevice();
        bool dsHdr = !headless && DisplayServer.HasFeature(DisplayServer.Feature.HdrOutput);

        if (!want)
        {
            if (hasRd && dsHdr)
            {
                if (root.HdrOutputRequested) root.HdrOutputRequested = false;
                if (OperatingSystem.IsWindows())
                {
                    DisplayServer.WindowSetHdrOutputMaxLuminance(-1f);
                    DisplayServer.WindowSetHdrOutputReferenceLuminance(-1f);
                }
            }
            SetState(1f, false, !headless && root.UseHdr2D, null);
            return;
        }

        if (headless)
        {
            SetState(1f, false, false, "hdr: requested in headless mode; falling back to SDR");
            return;
        }

        if (!hasRd)
        {
            if (root.HdrOutputRequested) root.HdrOutputRequested = false;
            SetState(1f, false, root.UseHdr2D, "hdr: requested, active renderer has no HDR RenderingDevice; falling back to SDR");
            return;
        }

        if (!dsHdr)
        {
            SetState(1f, false, root.UseHdr2D, $"hdr: requested, display server '{DisplayServer.GetName()}' does not support HDR; falling back to SDR");
            return;
        }

        Watch(root);
        if (!root.HdrOutputRequested) root.HdrOutputRequested = true;
        RefreshFromWindow(root, peak, paperWhite);
    }

    static void Watch(Window root)
    {
        if (ReferenceEquals(watchedRoot, root) && GodotObject.IsInstanceValid(watchedRoot)) return;
        if (watchedRoot != null && GodotObject.IsInstanceValid(watchedRoot))
            watchedRoot.OutputMaxLinearValueChanged -= OnOutputMaxLinearValueChanged;
        watchedRoot = root;
        watchedRoot.OutputMaxLinearValueChanged += OnOutputMaxLinearValueChanged;
    }

    static void OnOutputMaxLinearValueChanged(double outputMaxLinearValue)
    {
        var root = Root;
        if (root == null || !Settings.HdrOutput) return;
        RefreshFromWindow(root, Settings.HdrPeakNits, Settings.HdrPaperWhiteNits);
    }

    static void RefreshFromWindow(Window root, float peak, float paperWhite)
    {
        bool enabled = DisplayServer.WindowIsHdrOutputEnabled();
        float osMax = enabled ? root.GetOutputMaxLinearValue() : 1f;
        var state = HdrDisplay.ResolveState(true, true, true, enabled, osMax, peak, paperWhite, root.UseHdr2D);

        if (OperatingSystem.IsWindows())
        {
            // Clamp Windows peak >= paperWhite so DisplayServer never receives max < reference.
            DisplayServer.WindowSetHdrOutputMaxLuminance(state.WindowsPeakNits);
            DisplayServer.WindowSetHdrOutputReferenceLuminance(state.WindowsPaperWhiteNits);
            enabled = DisplayServer.WindowIsHdrOutputEnabled();
            osMax = enabled ? root.GetOutputMaxLinearValue() : 1f;
            state = HdrDisplay.ResolveState(true, true, true, enabled, osMax, peak, paperWhite, root.UseHdr2D);
        }

        // Godot 4.8 forces linear HDR 2D on the main viewport whenever HdrOutputRequested is true,
        // without changing root.UseHdr2D; mirror that exact linear-2D state into ms2_hdr_2d.
        bool hdr2d = state.Hdr2D || root.HdrOutputRequested || root.UseHdr2D;
        string msg = state.Active
            ? $"hdr: active (maxLinear {state.MaxLinear:F2}, osMax {osMax:F2}, peak {state.WindowsPeakNits:F0} nits, paperWhite {state.WindowsPaperWhiteNits:F0} nits)"
            : $"hdr: requested, display reports no HDR or headroom (supported={DisplayServer.WindowIsHdrOutputSupported()}, enabled={enabled}, osMax={osMax:F2}); falling back to SDR (hdr2d={hdr2d})";
        SetState(state.MaxLinear, state.Active, hdr2d, msg);
    }

    static void SetState(float eff, bool isHdr, bool hdr2d, string log)
    {
        maxLinear = eff;
        active = isHdr;
        hdr2dActive = hdr2d;
        if (DisplayServer.GetName() != "headless")
            RenderingServer.GlobalShaderParameterSet(Hdr2DParam, hdr2d ? 1f : 0f);
        // The client blends effects into an 8-bit target, so every blend saturates to [0,1]; the
        // transparent pass matches that in SDR. HDR output keeps scene values above 1 on purpose.
        bool saturate = !isHdr;
        if (saturate != saturateEachBlend)
        {
            saturateEachBlend = saturate;
            ProjectSettings.SetSetting(SaturateEachBlendSetting, saturate);
        }
        if (log != null && log != lastLog)
        {
            lastLog = log;
            GD.Print(log);
        }
    }

    /// <summary>Updates the global <c>ms2_hdr_2d</c> shader parameter directly (for HDR 2D verification scenes).</summary>
    internal static void SetHdr2DGlobal(bool hdr2d)
    {
        hdr2dActive = hdr2d;
        if (DisplayServer.GetName() != "headless")
            RenderingServer.GlobalShaderParameterSet(Hdr2DParam, hdr2d ? 1f : 0f);
    }
}
