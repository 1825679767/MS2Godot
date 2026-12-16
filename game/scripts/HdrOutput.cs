using System;
using Godot;
using Ms2.Formats.Options;

namespace Ms2Godot;

/// <summary>
/// Opt-in HDR display output controller (default off). Uses Godot 4.8's window HDR APIs
/// (<see cref="Window.HdrOutputRequested"/>, <see cref="DisplayServer.WindowSetHdrOutputMaxLuminance"/>,
/// <see cref="DisplayServer.WindowSetHdrOutputReferenceLuminance"/>, <see cref="Window.GetOutputMaxLinearValue"/>)
/// to enable HDR output on supported Vulkan/D3D12 displays (Windows and Linux Wayland) and fall back cleanly to SDR
/// when the display server, driver or monitor does not report HDR support (including Linux X11).
/// When off or fallen back to SDR, <see cref="MaxLinear"/> stays 1.0 and <c>ms2_hdr_2d</c> stays 0.0, keeping SDR
/// rendering bit-identical. No per-frame polling: luminance changes arrive via <see cref="Window.OutputMaxLinearValueChanged"/>.
/// </summary>
public static class HdrOutput
{
    static readonly StringName Hdr2DParam = "ms2_hdr_2d";

    static Window Root => (Engine.GetMainLoop() as SceneTree)?.Root;

    // Volatile float written on main thread (Apply / OutputMaxLinearValueChanged) and read on render thread (Ms2Bloom / PtEncode).
    static volatile float maxLinear = 1f;
    static volatile bool active;
    static Window watchedRoot;
    static string lastLog;

    /// <summary>Whether HDR display output is currently active with headroom above paper white.</summary>
    public static bool Active => active;

    /// <summary>Effective linear headroom ceiling (1.0 in SDR or fallback; &gt; 1.0 when HDR output is active).</summary>
    public static float MaxLinear => maxLinear;

    /// <summary>Whether the current display server and main window report HDR output support.</summary>
    public static bool IsSupported()
    {
        if (DisplayServer.GetName() == "headless") return false;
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

        if (!want)
        {
            if (!headless && DisplayServer.HasFeature(DisplayServer.Feature.HdrOutput))
            {
                if (root.HdrOutputRequested) root.HdrOutputRequested = false;
                if (OperatingSystem.IsWindows())
                {
                    DisplayServer.WindowSetHdrOutputMaxLuminance(-1f);
                    DisplayServer.WindowSetHdrOutputReferenceLuminance(-1f);
                }
            }
            SetState(1f, false, false, null);
            return;
        }

        if (headless)
        {
            SetState(1f, false, false, "hdr: requested in headless mode; falling back to SDR");
            return;
        }

        Watch(root);

        if (!DisplayServer.HasFeature(DisplayServer.Feature.HdrOutput))
        {
            SetState(1f, false, false, $"hdr: requested, display server '{DisplayServer.GetName()}' does not support HDR; falling back to SDR");
            return;
        }

        if (!root.HdrOutputRequested) root.HdrOutputRequested = true;
        if (OperatingSystem.IsWindows())
        {
            DisplayServer.WindowSetHdrOutputMaxLuminance(peak);
            DisplayServer.WindowSetHdrOutputReferenceLuminance(paperWhite);
        }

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
        float eff = HdrDisplay.EffectiveHeadroom(true, enabled, osMax, peak, paperWhite);
        bool isHdr = eff > 1f;
        // Godot internally forces main viewport UseHdr2D while HDR output is enabled; keep canvas shaders aligned.
        bool hdr2d = isHdr || (enabled && root.UseHdr2D);
        string msg = isHdr
            ? $"hdr: active (maxLinear {eff:F2}, osMax {osMax:F2}, peak {peak:F0} nits, paperWhite {paperWhite:F0} nits)"
            : $"hdr: requested, display reports no HDR (supported={DisplayServer.WindowIsHdrOutputSupported()}, enabled={enabled}, osMax={osMax:F2}); falling back to SDR";
        SetState(eff, isHdr, hdr2d, msg);
    }

    static void SetState(float eff, bool isHdr, bool hdr2d, string log)
    {
        maxLinear = eff;
        active = isHdr;
        if (DisplayServer.GetName() != "headless")
            RenderingServer.GlobalShaderParameterSet(Hdr2DParam, hdr2d ? 1f : 0f);
        if (log != null && log != lastLog)
        {
            lastLog = log;
            GD.Print(log);
        }
    }

    /// <summary>Updates the global <c>ms2_hdr_2d</c> shader parameter directly (for HDR 2D verification scenes).</summary>
    internal static void SetHdr2DGlobal(bool hdr2d)
    {
        if (DisplayServer.GetName() != "headless")
            RenderingServer.GlobalShaderParameterSet(Hdr2DParam, hdr2d ? 1f : 0f);
    }
}
