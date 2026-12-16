using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// Engine-free choices, normalization, and config serialization for the existing <c>[render]</c> image-quality
/// settings (<c>anisotropic</c>, <c>screen_aa</c>, <c>fsr_sharpness</c>) surfaced on <see cref="ExperimentalOptionPage"/>.
/// Defaults match today's engine settings (4x anisotropic filtering, screen-space AA off, FSR sharpness 0.2).
/// </summary>
public static class RenderFilterOptions
{
    public const int DefaultAnisotropic = 4;
    public static readonly string[] AnisotropicLabels = { "Off", "2x", "4x", "8x", "16x" };
    public static readonly int[] AnisotropicValues = { 0, 2, 4, 8, 16 };

    public const int ScreenAaOff = 0, ScreenAaSmaa = 1, ScreenAaFxaa = 2;
    public const int DefaultScreenAa = ScreenAaOff;
    public static readonly string[] ScreenAaLabels = { "Off", "SMAA", "FXAA" };
    public static readonly int[] ScreenAaValues = { ScreenAaOff, ScreenAaSmaa, ScreenAaFxaa };

    /// <summary>FSR 1 sharpness encoded in tenths (0..20 for 0.0..2.0; AMD default 0.2 = 2).</summary>
    public const int MinFsrSharpnessSteps = 0, MaxFsrSharpnessSteps = 20, DefaultFsrSharpnessSteps = 2;

    /// <summary>Normalizes an anisotropic tap count to a supported preset (0, 2, 4, 8, 16); defaults to 4.</summary>
    public static int NormalizeAnisotropic(int level) => level switch
    {
        0 or 2 or 4 or 8 or 16 => level,
        1 => 0,
        _ => DefaultAnisotropic,
    };

    /// <summary>Config text written to <c>[render] anisotropic</c> (accepted by <c>Settings.ParseAnisotropic</c>).</summary>
    public static string AnisotropicConfigText(int level) => NormalizeAnisotropic(level) switch
    {
        0 => "off",
        int n => n.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Normalizes a screen-space AA enum index (0 off, 1 smaa, 2 fxaa).</summary>
    public static int NormalizeScreenAa(int mode) => mode is ScreenAaSmaa or ScreenAaFxaa ? mode : ScreenAaOff;

    /// <summary>Config text written to <c>[render] screen_aa</c> (<c>"off"</c>, <c>"smaa"</c>, or <c>"fxaa"</c>).</summary>
    public static string ScreenAaConfigName(int mode) => NormalizeScreenAa(mode) switch
    {
        ScreenAaSmaa => "smaa",
        ScreenAaFxaa => "fxaa",
        _ => "off",
    };

    /// <summary>Converts a float FSR sharpness (0.0..2.0) to 0.1-unit slider steps (0..20).</summary>
    public static int FsrSharpnessToSteps(float sharpness) =>
        Math.Clamp((int)MathF.Round(sharpness * 10f), MinFsrSharpnessSteps, MaxFsrSharpnessSteps);

    /// <summary>Converts 0.1-unit slider steps (0..20) back to float FSR sharpness (0.0..2.0).</summary>
    public static float StepsToFsrSharpness(int steps) =>
        Math.Clamp(steps, MinFsrSharpnessSteps, MaxFsrSharpnessSteps) / 10f;

    /// <summary>Config text written to <c>[render] fsr_sharpness</c> (e.g. <c>"0.2"</c>).</summary>
    public static string FsrSharpnessConfigText(int steps) =>
        StepsToFsrSharpness(steps).ToString("0.0", CultureInfo.InvariantCulture);
}
