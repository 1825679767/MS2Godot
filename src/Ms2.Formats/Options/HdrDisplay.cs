using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Opt-in HDR display output policy and highlight shoulder math, shared by Settings, ExperimentalOptionPage,
/// HdrOutput, Ms2Bloom and PtTone (pure C#, no engine reference). The original D3D9 client rendered to an 8-bit SDR
/// surface (PostProcessingService::CreateRenderTargetSurface @0x1416a3cd0, postprocessingservice.cpp:1518-1556);
/// this mode is an opt-in improvement on top of Godot 4.8's HDR swapchain output (default off). When off or when
/// the display reports no HDR, <see cref="EffectiveHeadroom"/> returns 1 so SDR output is unchanged.
/// </summary>
public static class HdrDisplay
{
    /// <summary>Peak brightness slider bounds, step and default, in nits (cd/m^2).</summary>
    public const float PeakMinNits = 200f, PeakMaxNits = 2000f, PeakStepNits = 50f, DefaultPeakNits = 1000f;

    /// <summary>Paper-white (SDR and UI reference white) slider bounds, step and default, in nits (cd/m^2).</summary>
    public const float PaperWhiteMinNits = 80f, PaperWhiteMaxNits = 400f, PaperWhiteStepNits = 10f, DefaultPaperWhiteNits = 200f;

    /// <summary>Clamps <paramref name="nits"/> into the peak brightness range; non-finite values return the default.</summary>
    public static float ClampPeak(float nits) =>
        float.IsFinite(nits) ? Math.Clamp(nits, PeakMinNits, PeakMaxNits) : DefaultPeakNits;

    /// <summary>Clamps <paramref name="nits"/> into the paper-white range; non-finite values return the default.</summary>
    public static float ClampPaperWhite(float nits) =>
        float.IsFinite(nits) ? Math.Clamp(nits, PaperWhiteMinNits, PaperWhiteMaxNits) : DefaultPaperWhiteNits;

    /// <summary>Snaps a slider reading to <paramref name="step"/> within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static float Snap(float value, float min, float max, float step, float fallback)
    {
        if (!float.IsFinite(value)) return fallback;
        float clamped = Math.Clamp(value, min, max);
        if (!(step > 0f)) return clamped;
        float snapped = min + MathF.Round((clamped - min) / step) * step;
        return Math.Clamp(snapped, min, max);
    }

    /// <summary>
    /// Resolved HDR output state for the main window (<see cref="ResolveState"/>):
    /// <see cref="RequestHdrOutput"/> is what to set on <c>Window.HdrOutputRequested</c>;
    /// <see cref="Active"/> and <see cref="MaxLinear"/> drive shader highlight headroom;
    /// <see cref="Hdr2D"/> is what <c>ms2_hdr_2d</c> must be set to (Godot 4.8 forces linear HDR 2D on the main
    /// viewport whenever <c>Window.HdrOutputRequested</c> is true, even on an SDR monitor or when peak &lt;= paperWhite);
    /// <see cref="WindowsPeakNits"/> and <see cref="WindowsPaperWhiteNits"/> are clamped with peak &gt;= paperWhite for
    /// Windows' <c>DisplayServer.WindowSetHdrOutput*Luminance</c> APIs.
    /// </summary>
    public readonly record struct HdrState(
        bool RequestHdrOutput,
        bool Active,
        float MaxLinear,
        bool Hdr2D,
        float WindowsPeakNits,
        float WindowsPaperWhiteNits);

    /// <summary>Parses [render] hdr_peak_nits or MS2_HDR_PEAK_NITS. Empty/null returns the default with known=true;
    /// finite out-of-range values clamp to [PeakMinNits, PeakMaxNits] with known=false so a warning is logged.</summary>
    public static float ParsePeak(string text, out bool known) =>
        ParseNits(text, PeakMinNits, PeakMaxNits, DefaultPeakNits, out known);

    /// <summary>Parses [render] hdr_paper_white_nits or MS2_HDR_PAPER_WHITE_NITS. Empty/null returns the default with
    /// known=true; finite out-of-range values clamp to [PaperWhiteMinNits, PaperWhiteMaxNits] with known=false.</summary>
    public static float ParsePaperWhite(string text, out bool known) =>
        ParseNits(text, PaperWhiteMinNits, PaperWhiteMaxNits, DefaultPaperWhiteNits, out known);

    static float ParseNits(string text, float min, float max, float fallback, out bool known)
    {
        if (string.IsNullOrWhiteSpace(text)) { known = true; return fallback; }
        if (float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v))
        {
            if (v >= min && v <= max) { known = true; return v; }
            known = false;
            return Math.Clamp(v, min, max);
        }
        known = false;
        return fallback;
    }

    /// <summary>
    /// Computes the complete window/shader HDR state from settings and display/renderer capabilities.
    /// Never requests HDR when <paramref name="hasRenderingDevice"/> is false (e.g. gl_compatibility) or when the
    /// display server lacks HDR support (e.g. Linux X11). Whenever <see cref="HdrState.RequestHdrOutput"/> is true,
    /// <see cref="HdrState.Hdr2D"/> is also true so 2D canvas shaders match Godot 4.8's linear HDR 2D framebuffer even
    /// when the current monitor is SDR or <paramref name="peakNits"/> &lt;= <paramref name="paperWhiteNits"/>.
    /// For Windows luminance APIs, <see cref="HdrState.WindowsPeakNits"/> is clamped to at least
    /// <see cref="HdrState.WindowsPaperWhiteNits"/> so max luminance is never below reference white.
    /// </summary>
    public static HdrState ResolveState(
        bool requested,
        bool hasRenderingDevice,
        bool displaySupportsHdr,
        bool windowHdrEnabled,
        float osMaxLinear,
        float peakNits,
        float paperWhiteNits,
        bool viewportUseHdr2D = false)
    {
        float clampedPeak = ClampPeak(peakNits);
        float clampedPaper = ClampPaperWhite(paperWhiteNits);
        float winPeak = MathF.Max(clampedPeak, clampedPaper);
        if (!requested || !hasRenderingDevice || !displaySupportsHdr)
            return new HdrState(false, false, 1f, viewportUseHdr2D, winPeak, clampedPaper);

        float eff = EffectiveHeadroom(true, windowHdrEnabled, osMaxLinear, clampedPeak, clampedPaper);
        // Godot 4.8's Window::set_hdr_output_requested(true) forces RenderingServer viewport_set_use_hdr_2d(true)
        // unconditionally on the main viewport regardless of windowHdrEnabled or peak/paperWhite ratio.
        return new HdrState(true, eff > 1f, eff, true, winPeak, clampedPaper);
    }

    /// <summary>
    /// Effective linear headroom above paper white (1.0 = SDR / paper white). Returns 1.0 whenever HDR is not requested,
    /// the display does not report HDR output enabled, or the OS reports no headroom above 1.0. Otherwise returns the
    /// configured peak/paper-white ratio bounded to [1.0, osMaxLinear], so highlights never clip past display peak.
    /// </summary>
    public static float EffectiveHeadroom(bool requested, bool displayHdrEnabled, float osMaxLinear, float peakNits, float paperWhiteNits)
    {
        if (!requested || !displayHdrEnabled || !float.IsFinite(osMaxLinear) || osMaxLinear <= 1f) return 1f;
        float userRatio = ClampPeak(peakNits) / ClampPaperWhite(paperWhiteNits);
        if (userRatio <= 1f) return 1f;
        return Math.Clamp(userRatio, 1f, osMaxLinear);
    }

    /// <summary>
    /// Smooth C1 highlight shoulder above paper white (1.0), matching Ms2Bloom's hdr_finish GLSL:
    /// values in [0, 1] pass through unchanged (keeping the original SDR look at paper white), and values above 1.0
    /// roll smoothly into (1.0, maxLinear) via 1 + h * ex / (ex + h) with h = maxLinear - 1.
    /// When <paramref name="maxLinear"/> &lt;= 1.0 (SDR), returns <paramref name="linear"/> unmodified (matching Ms2Bloom's
    /// SDR path where the 8-bit swapchain clips at 1.0).
    /// </summary>
    public static float ExtendHighlightLinear(float linear, float maxLinear)
    {
        if (!float.IsFinite(maxLinear) || maxLinear <= 1f) return linear;
        if (linear <= 0f) return 0f;
        if (linear <= 1f) return linear;
        float head = maxLinear - 1f;
        float ex = linear - 1f;
        return 1f + head * ex / (ex + head);
    }

    /// <summary>sRGB gamma-to-linear transfer extended continuously above 1.0, matching Ms2Bloom's to_linear.</summary>
    public static float GammaToLinear(float c)
    {
        if (c <= 0f) return 0f;
        return c < 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }

    /// <summary>Ms2Bloom's final gamma-to-linear + HDR highlight finish on one channel.</summary>
    public static float FinishChannel(float gamma, float maxLinear)
    {
        float lin = GammaToLinear(gamma);
        return maxLinear > 1f ? ExtendHighlightLinear(lin, maxLinear) : lin;
    }
}
