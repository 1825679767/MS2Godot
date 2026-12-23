using System.Xml.Linq;

namespace Ms2.Formats.World;

/// <summary>
/// The values of a type="screenMasking" effect part: the ones every post effect has (<see cref="EffectPostParam"/>) and
/// ScreenMaskingEffectParam::vfunc_1's (@0x140dca130, screenmaskingeffectparam.cpp:39-45) blendingMin, blendingMax and texture.
/// The effect built from it (ScreenMaskingEffect's constructor @0x140dca1b0, :54-66) takes a blendingMin only above 0 and a
/// blendingMax only below 1.
/// </summary>
public sealed class EffectScreenMaskParam : EffectPostParam
{
    /// <summary>The texture's file under Image/ScreenMask (title_make_ch.tga when absent).</summary>
    public string Texture = "title_make_ch.tga";
    public float BlendingMin, BlendingMax = 1f;

    /// <summary>ScreenMaskingEffect::m_fBlendMin: the param's blendingMin when above 0, else 0.</summary>
    public override float EffectiveMin => BlendingMin > 0f ? BlendingMin : 0f;
    /// <summary>ScreenMaskingEffect::m_fBlendMax: the param's blendingMax when below 1, else 1.</summary>
    public override float EffectiveMax => BlendingMax < 1f ? BlendingMax : 1f;
    public override bool ZeroAtStart => true;

    public static EffectScreenMaskParam Read(XElement e)
    {
        var p = new EffectScreenMaskParam();
        p.ReadShared(e);
        p.BlendingMin = F(e, "blendingMin", 0);
        p.BlendingMax = F(e, "blendingMax", 1);
        if ((string)e.Attribute("texture") is { } t) p.Texture = t;
        return p;
    }
}
