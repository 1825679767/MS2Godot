namespace Ms2.Ui;

/// <summary>
/// Scale-invariant label and shadow metrics for plain (non-readability) Flash text fields drawn through a Godot Label at
/// Scaleform's glyph-cache ramp size (<c>GlyphCache::SnapFontSizeToRamp</c>).
/// <para>
/// A non-readability label renders at <c>fontSize = ramp</c> and cancels the accumulated scale with
/// <c>scale = (rasterScale / sx, rasterScale / sy)</c> where <c>rasterScale = size * sy / ramp</c>. Algebraically
/// <c>sy</c> cancels out: <c>scaleY = size / ramp</c> and <c>scaleX = sx == sy ? scaleY : scaleY * (sy / sx)</c>, and a
/// drop shadow's offset in label pixels (<c>dist * sy / rasterScale</c>) is <c>dist * ramp / size</c>. Computing those
/// directly avoids floating-point ULP drift across uniform zoom steps (such as the world map's 11 zoom levels), so steps
/// within the same ramp step leave the label's scale, size, line spacing and text layout untouched and repeat visits to a
/// ramp hit the shared line-layout cache bit-for-bit.
/// </para>
/// </summary>
public static class TextRescale
{
    /// <summary>Label scale (field units per label pixel) for a field of font size <paramref name="size"/> drawn at
    /// <paramref name="ramp"/> under accumulated scale (<paramref name="sx"/>, <paramref name="sy"/>).</summary>
    public static (float X, float Y) LabelScale(float size, float ramp, float sx, float sy, bool readable, float rasterScale)
    {
        if (readable) return (rasterScale / sx, rasterScale / sy);
        float ky = size / ramp;
        return sx == sy ? (ky, ky) : (ky * (sy / sx), ky);
    }

    /// <summary>Factor converting a filter distance in field units to label pixels: <c>scale / rasterScale</c>, simplified
    /// to <c>ramp / size</c> for plain unshrunk text when the filter's scale matches the field's accumulated screen scale
    /// (<paramref name="scale"/> == <paramref name="screenScale"/>), so uniform zoom steps inside one ramp produce
    /// bit-identical offsets while parent-clip filters forwarded onto scaled child clips keep <c>scale / rasterScale</c>.</summary>
    public static float ShadowDistanceFactor(
        float size, int fontSize, int builtRamp, bool readable, float scale, float screenScale, float rasterScale) =>
        !readable && fontSize == builtRamp && scale == screenScale ? builtRamp / size : scale / rasterScale;

    /// <summary>Quantized raster blur key matching <c>GlyphShadow</c>'s cache key (<c>MathF.Round(blur * ramp / screen, 3)</c>).</summary>
    public static float ShadowBlurKey(float blur, int shadowRamp, float screen) =>
        screen > 0 ? MathF.Round(blur * shadowRamp / screen, 3) : 0;
}
