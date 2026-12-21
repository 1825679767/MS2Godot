namespace Ms2.Formats.Options;

/// <summary>
/// The UI drawn at the screen's pixels ([render] ui_native_res, MS2_UI_NATIVE_RES; our own option, the client draws into a
/// back buffer of the chosen resolution): while the game window shows a smaller emulated resolution, the 2D is rasterized at
/// the screen's pixels with its layout kept in the chosen resolution's units, and the 3D world keeps being drawn at the
/// chosen resolution. The engine sizes the root's 3D buffers from its render target (the screen's pixels then), so the 3D
/// scale carries the content ratio (chosen size over render target size). Engine-free so the sizes are tested without it.
/// </summary>
public static class UiRaster
{
    /// <summary>The engine's lowest 3D scale.</summary>
    public const float MinEngineScale = 0.1f;

    /// <summary>The content ratio for a stretch of <paramref name="stretch"/> screen pixels per layout unit: 1 / stretch,
    /// never above 1 (a screen smaller than the content draws the 3D at the screen's size, as the old downscaled image
    /// showed) and 1 for no stretch.</summary>
    public static float ContentRatio(float stretch) =>
        float.IsFinite(stretch) && stretch > 1f ? 1f / stretch : 1f;

    /// <summary>The root's 3D scale after the content ratio moves from <paramref name="oldRatio"/> to
    /// <paramref name="newRatio"/>: the chosen scale (<paramref name="current"/> over the old ratio) times the new one.</summary>
    public static float Rescale3D(float current, float oldRatio, float newRatio) =>
        oldRatio > 0f ? current / oldRatio * newRatio : current * newRatio;

    /// <summary>The chosen 3D scale on the root: the engine's <paramref name="engineScale"/> without the content ratio.</summary>
    public static float ChosenScale(float engineScale, float ratio) => ratio > 0f ? engineScale / ratio : engineScale;

    /// <summary>Whether a window of <paramref name="windowW"/> x <paramref name="windowH"/> draws the 2D at its own pixels for
    /// a content of <paramref name="contentW"/> x <paramref name="contentH"/>: only when the stretch (the smaller side ratio,
    /// the kept aspect) is above 1. A window no larger than the content keeps the stretched content image.</summary>
    public static bool DrawsNative(int windowW, int windowH, int contentW, int contentH) =>
        contentW > 0 && contentH > 0 && System.MathF.Min(windowW / (float)contentW, windowH / (float)contentH) > 1f;

    /// <summary>The window size the post passes step their blurs by: a render target of the stretched root's size
    /// (<paramref name="stretched"/>) in layout units, any other target as it is.</summary>
    public static (int W, int H) BlurWindow(int targetW, int targetH, int stretchedW, int stretchedH, float ratio)
    {
        if (ratio >= 1f || stretchedW <= 0 || targetW != stretchedW || targetH != stretchedH) return (targetW, targetH);
        return ((int)System.MathF.Round(targetW * ratio), (int)System.MathF.Round(targetH * ratio));
    }

    /// <summary>A stretched root's render target in pixels from the size its texture reports (<paramref name="reported"/>):
    /// the engine reports a canvas items root's texture as its size times the stretch (ViewportTexture::get_size, rounded
    /// up), and that size already is the screen's, so the stretch (<paramref name="scaleX"/>, <paramref name="scaleY"/>) is
    /// divided out again. A viewport stretch reports the content size itself (no stretch transform), as does no stretch.</summary>
    public static (int W, int H) RootTarget(int reportedW, int reportedH, float scaleX, float scaleY) =>
        (Unstretch(reportedW, scaleX), Unstretch(reportedH, scaleY));

    static int Unstretch(int reported, float scale) =>
        float.IsFinite(scale) && scale > 1f ? (int)System.MathF.Floor(reported / scale + 1e-3f) : reported;

    /// <summary>A readable font's oversampling (its cached size over its ramp size) at a UI raster scale of
    /// <paramref name="rasterScale"/>: the glyphs are rasterized at the screen's pixels.</summary>
    public static float ReadableOversampling(float cached, float ramp, float rasterScale) =>
        (ramp > 0f ? cached / ramp : 1f) * (rasterScale > 1f ? rasterScale : 1f);
}
