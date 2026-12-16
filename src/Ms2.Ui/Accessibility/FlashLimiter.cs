using System;
using Ms2.Formats.World;

namespace Ms2.Ui.Accessibility;

/// <summary>
/// Accessibility flash limiter ("Reduce flashing" option, default off; deliberate improvement over the original client).
/// Caps full-screen bright flashes to a gentle maximum relative-luminance change per frame without hiding combat
/// telegraphs, damage indicators (DamageEffect / PcColorBoost), or CameraShakes (already governed by the retail
/// vibrateEffect toggle).
///
/// Full-screen / bright flash paths clamped:
/// 1. ScreenMaskingEffect (post step 8, posteffectparam.cpp:49-79, 212-371; screenmaskingeffectparam.cpp:44-131;
///    screenmaskingrenderstep.cpp:49-111): ScreenMaskEffectNode caps peak bright mask alpha and rate-limits luminance step.
/// 2. TalkCinematic screenEffectMovie (scriptcontent.cpp:268-270; cinematiccomponent.cpp:323-328): bright white cutscene
///    flashes (e.g. mask_white fadeout 10) are suppressed while dark/black fades are preserved.
/// 3. ChaosLightEffect (type 0xe, chaoslighttransitiondata.cpp:114-351; uichaoslightdialog.cpp:349-560;
///    ms2glowmaterial.cpp:174-185): replaces hard 3Hz+ accelerating on/off strobing in UpdateBlink with a gentle 0.5Hz
///    smooth modulation (0.60..1.00) so the boss/status rim telegraph remains clearly visible, caps extreme Fresnel boost,
///    and rate-limits per-frame RGB luminance changes.
/// 4. CLightEffect (type 9, lighteffectparam.cpp:363-456): smoothly ramps sudden high-dimmer effect point lights in/out
///    instead of instant single-frame brightness spikes.
///
/// All state types are value-type structs with zero per-frame heap allocation.
/// </summary>
public static class FlashLimiter
{
    /// <summary>Minimum mean texture luminance (0..1) considered a bright flash mask (dark/black fades stay untouched).</summary>
    public const float BrightMaskThreshold = 0.5f;

    /// <summary>Maximum full-screen luminance change per second when ReduceFlashing is enabled (0.45/s = 0.0075/frame at 60 fps,
    /// strictly below WCAG 2.3.1's 3 general flashes/s threshold even under worst-case oscillation).</summary>
    public const float MaxLuminanceDeltaPerSec = 0.45f;

    /// <summary>Sustained multi-flash excursion budget (cumulative bright-mask |dL|) and slower decay rate (0.25/s &lt; 0.45/s)
    /// so repeated back-to-back flashes throttle further after an initial burst while still fading smoothly back to 0.</summary>
    public const float FlashBudgetCap = 0.30f;
    public const float FlashBudgetDecayPerSec = 0.25f;

    /// <summary>Maximum opacity (0..1) of a full-screen bright white flash overlay when ReduceFlashing is enabled.</summary>
    public const float MaxBrightMaskAlpha = 0.35f;

    /// <summary>Maximum Fresnel boost for ChaosLightEffect when ReduceFlashing is enabled (keeps rim telegraph visible without full-screen bloom blowout).</summary>
    public const float MaxChaosBoost = 8.0f;

    /// <summary>Maximum RGB luminance change per second for ChaosLightEffect when ReduceFlashing is enabled.</summary>
    public const float MaxChaosLuminanceDeltaPerSec = 0.45f;

    /// <summary>Maximum dimmer intensity and ramp rate for sudden CLightEffect point-light bursts.</summary>
    public const float MaxEffectLightDimmer = 1.5f;
    public const float EffectLightRampPerSec = 1.8f;

    /// <summary>ITU-R BT.709 relative luminance for RGB channels.</summary>
    public static float Luminance(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;

    /// <summary>Effective display luminance of a full-screen mask overlay with <paramref name="maskLuminance"/> and
    /// <paramref name="blend"/> (0..1) composited over a background of <paramref name="backgroundLuminance"/>.</summary>
    public static float CompositeLuminance(float backgroundLuminance, float maskLuminance, float blend)
    {
        float a = Math.Clamp(blend, 0f, 1f);
        return backgroundLuminance * (1f - a) + maskLuminance * a;
    }

    /// <summary>Alpha-weighted mean relative luminance (0..1) of an RGBA8 screen-mask image. Computed once on texture load.</summary>
    public static float MeanMaskLuminance(ReadOnlySpan<byte> rgba)
    {
        if (rgba.Length < 4) return 0f;
        double sumLum = 0, sumAlpha = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            float a = rgba[i + 3] / 255f;
            if (a <= 0f) continue;
            float l = Luminance(rgba[i] / 255f, rgba[i + 1] / 255f, rgba[i + 2] / 255f);
            sumLum += l * a;
            sumAlpha += a;
        }
        return sumAlpha > 1e-6 ? (float)(sumLum / sumAlpha) : 0f;
    }

    /// <summary>True when a screen-mask texture is bright enough to cause a blinding full-screen flash.</summary>
    public static bool IsBrightMask(float meanLuminance) => meanLuminance >= BrightMaskThreshold;

    /// <summary>True when a TalkCinematic screenEffectMovie name is a bright/white flash (e.g. "mask_white").</summary>
    public static bool IsBrightCinematicMovie(string movie)
    {
        if (string.IsNullOrEmpty(movie)) return false;
        return movie.Contains("white", StringComparison.OrdinalIgnoreCase)
            || movie.Contains("flash", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Filters a TalkCinematic screen effect when <paramref name="reduceFlashing"/> is enabled: suppresses bright white
    /// flash movies (e.g. mask_white fadeout 10) while passing dark/black fades through unchanged. Returns true when a
    /// screen effect should still be sent to the movie.
    /// </summary>
    public static bool ClampCinematicScreenEffect(string movie, string action, int value, bool reduceFlashing,
        out string outMovie, out string outAction, out int outValue)
    {
        if (string.IsNullOrEmpty(movie))
        {
            outMovie = ""; outAction = ""; outValue = 0;
            return false;
        }
        if (reduceFlashing && IsBrightCinematicMovie(movie))
        {
            outMovie = ""; outAction = ""; outValue = 0;
            return false;
        }
        outMovie = movie;
        outAction = action ?? "";
        outValue = value;
        return true;
    }

    /// <summary>Smoothly steps a CLightEffect point-light dimmer toward <paramref name="targetDimmer"/> (capped to
    /// <see cref="MaxEffectLightDimmer"/>) when <paramref name="reduceFlashing"/> is enabled; returns
    /// <paramref name="targetDimmer"/> immediately when off.</summary>
    public static float EffectLightDimmer(float currentDimmer, float targetDimmer, float dt, bool reduceFlashing)
    {
        if (!reduceFlashing) return targetDimmer;
        float capped = MathF.Min(MathF.Max(0f, targetDimmer), MaxEffectLightDimmer);
        float maxStep = EffectLightRampPerSec * Math.Clamp(dt, 0f, 0.1f);
        return MoveTowards(currentDimmer, capped, maxStep);
    }

    /// <summary>Per-effect value-type limiter for <see cref="Ms2.Ui.Hud.ScreenMaskEffect"/>. Zero per-frame allocation.</summary>
    public struct ScreenMaskLimiter
    {
        float currentBlend;
        float lastMaskLum;
        float excursionDebt;
        bool initialized;

        /// <summary>True while a bright mask is still smoothly fading down to 0 after the underlying effect ended.</summary>
        public bool Active => currentBlend > 1e-4f;

        /// <summary>Last returned blend value (0..1).</summary>
        public float Current => currentBlend;

        /// <summary>Current accumulated multi-flash excursion debt (0 .. <see cref="FlashBudgetCap"/>).</summary>
        public float ExcursionDebt => excursionDebt;

        /// <summary>Carries luminance state over from a replaced outgoing <see cref="ScreenMaskLimiter"/> so consecutive
        /// bright masks never hard-cut to 0 in a single frame. Transitions between dark and bright masks reset blend to 0
        /// (preventing frame-0 bright or inverted-dark pops) while preserving accumulated excursion debt.</summary>
        public void CarryFrom(in ScreenMaskLimiter prev, float nextMaskLuminance)
        {
            lastMaskLum = nextMaskLuminance;
            excursionDebt = prev.excursionDebt;
            initialized = true;
            if (!IsBrightMask(prev.lastMaskLum) || !IsBrightMask(nextMaskLuminance))
            {
                currentBlend = 0f;
                return;
            }
            float prevEffLum = prev.currentBlend * MathF.Max(prev.lastMaskLum, 0.1f);
            float denom = MathF.Max(nextMaskLuminance, 0.1f);
            currentBlend = Math.Clamp(prevEffLum / denom, 0f, MaxBrightMaskAlpha);
        }

        /// <summary>Steps one frame: passes raw blend through unchanged when off or for dark masks; caps peak alpha and
        /// rate-limits luminance delta per frame (plus a slower-decaying multi-flash excursion budget that throttles
        /// sustained rising flashes) for bright masks when <paramref name="reduceFlashing"/> is enabled.</summary>
        public float Step(float rawBlend, float maskLuminance, float dt, bool reduceFlashing)
        {
            float clampedRaw = Math.Clamp(rawBlend, 0f, 1f);
            lastMaskLum = maskLuminance;
            if (!reduceFlashing || !IsBrightMask(maskLuminance))
            {
                currentBlend = clampedRaw;
                if (!reduceFlashing) excursionDebt = 0f;
                initialized = true;
                return currentBlend;
            }
            if (!initialized)
            {
                currentBlend = 0f;
                excursionDebt = 0f;
                initialized = true;
            }
            float clampedDt = Math.Clamp(dt, 0f, 0.1f);
            excursionDebt = MathF.Max(0f, excursionDebt - FlashBudgetDecayPerSec * clampedDt);
            float target = MathF.Min(clampedRaw, MaxBrightMaskAlpha);
            float maxDelta = MaxLuminanceDeltaPerSec * clampedDt;
            if (target > currentBlend)
            {
                // Rising bright flash: once sustained excursion debt fills FlashBudgetCap, throttle rising rate to
                // FlashBudgetDecayPerSec (never blocking downward fade back to scene baseline).
                float remainingBudget = MathF.Max(0f, FlashBudgetCap - excursionDebt);
                maxDelta = MathF.Min(maxDelta, remainingBudget);
            }
            float denom = MathF.Max(maskLuminance, 0.1f);
            float maxBlendStep = maxDelta / denom;
            float next = MoveTowards(currentBlend, target, maxBlendStep);
            excursionDebt = MathF.Min(FlashBudgetCap, excursionDebt + MathF.Abs(next - currentBlend) * denom);
            currentBlend = next;
            return currentBlend;
        }
    }

    /// <summary>Per-effect value-type limiter for <see cref="ChaosLightRun"/>. Zero per-frame allocation.</summary>
    public struct ChaosLightLimiter
    {
        float curR, curG, curB;
        bool initialized;

        /// <summary>
        /// Limits one frame of ChaosLightEffect: when <paramref name="reduceFlashing"/> is false returns
        /// <paramref name="rawLayer"/> unchanged. When true, replaces hard 3Hz+ on/off strobing with a gentle 0.5Hz
        /// modulation (0.60..1.00 of <paramref name="unblinkedTarget"/> so the rim telegraph stays clearly visible),
        /// caps extreme Fresnel boost to <see cref="MaxChaosBoost"/>, and rate-limits per-frame RGB luminance changes.
        /// </summary>
        public ChaosLightValues Step(in ChaosLightValues rawLayer, in ChaosLightValues unblinkedTarget, bool blinking,
            double elapsedSeconds, float dt, bool reduceFlashing)
        {
            if (!reduceFlashing)
            {
                curR = rawLayer.R; curG = rawLayer.G; curB = rawLayer.B;
                initialized = true;
                return rawLayer;
            }
            var desired = blinking ? unblinkedTarget : rawLayer;
            if (blinking)
            {
                // Gentle 0.5 Hz pulse between 0.60 and 1.00: keeps the telegraph clearly readable without 3Hz+ strobe
                float pulse = 0.80f + 0.20f * MathF.Sin((float)elapsedSeconds * MathF.PI);
                desired.R *= pulse;
                desired.G *= pulse;
                desired.B *= pulse;
            }
            desired.Boost = MathF.Min(desired.Boost, MaxChaosBoost);

            if (!initialized)
            {
                curR = 0f; curG = 0f; curB = 0f;
                initialized = true;
            }
            float curLum = Luminance(curR, curG, curB);
            float dstLum = Luminance(desired.R, desired.G, desired.B);
            float maxDelta = MaxChaosLuminanceDeltaPerSec * Math.Clamp(dt, 0f, 0.1f);
            float diff = MathF.Abs(dstLum - curLum);
            if (diff > maxDelta && diff > 1e-6f)
            {
                float frac = maxDelta / diff;
                curR += (desired.R - curR) * frac;
                curG += (desired.G - curG) * frac;
                curB += (desired.B - curB) * frac;
            }
            else
            {
                curR = desired.R;
                curG = desired.G;
                curB = desired.B;
            }
            desired.R = curR;
            desired.G = curG;
            desired.B = curB;
            return desired;
        }
    }

    static float MoveTowards(float current, float target, float maxDelta)
    {
        float d = target - current;
        if (MathF.Abs(d) <= maxDelta) return target;
        return current + MathF.CopySign(maxDelta, d);
    }
}
