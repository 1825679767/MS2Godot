namespace Ms2.Ui;

/// <summary>
/// The outline of a trigger effect nif on an npc (bOutline of PCBase::FUN_141678ad0, pcbase.cpp:4303-4311): every render object of
/// the nif gets the outline width <see cref="Width"/> and the colour <see cref="Red"/>, <see cref="Green"/>, <see cref="Blue"/>
/// (FUN_141b70cb0, util.cpp:1044-1058: the width and colour extra data). MS2RenderListProcessor::RenderOutlines
/// (ms2renderlistprocessor.cpp:381-429) draws a mesh with a width above 0 once with OutlineMaterial on its back faces, then as it is.
/// </summary>
public static class NpcEffectOutline
{
    public const float Width = 3f;
    public const float Red = 1f, Green = 0.95f, Blue = 0.5058f;

    /// <summary>
    /// ExtractOutline's offset (ms2materialnodelibrary.cpp:699-713): the projected normal's xy as a unit vector times
    /// <paramref name="width"/> * 2, added to the clip position's xy before the divide; no offset for a normal that projects to a point.
    /// </summary>
    public static (float X, float Y) ClipOffset(float projNormalX, float projNormalY, float width)
    {
        float len = MathF.Sqrt(projNormalX * projNormalX + projNormalY * projNormalY);
        return len > 0.00001f ? (width * projNormalX / len * 2f, width * projNormalY / len * 2f) : (0f, 0f);
    }
}
