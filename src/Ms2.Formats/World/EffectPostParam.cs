using System;
using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Formats.World;

/// <summary>
/// The values the full-screen post effect parts share (monochrome 4, radialBlur 5, screenMasking 0x12, gaussianBlur 0x13,
/// postShimmer 0x14): CPostEffectParam::vfunc_1 (@0x140dbcc40, posteffectparam.cpp:49-79) for useFade, fadeStartDuration,
/// fadeEndDuration, holdDuration and the two interpolators (linear 1, log 2, exp 3, linear when absent or unknown), and
/// CEffectParam::vfunc_1 (effectservice.cpp:653-656) for loop. Each kind runs one number from <see cref="EffectiveMin"/> to
/// <see cref="EffectiveMax"/> with the fade.
/// </summary>
public abstract class EffectPostParam
{
    public bool UseFade, Loop;
    public float FadeStart, FadeEnd, Hold;
    public int FadeStartInterpolator = 1, FadeEndInterpolator = 1;
    /// <summary>The part's startDelay, the effect starts that many seconds after the request (CEffect, effectservice.cpp:365).</summary>
    public float StartDelay;
    /// <summary>The part's duration attribute; with useFade the client replaces it by fade start + fade end + hold.</summary>
    public float Duration;

    /// <summary>The kind's value with no fade (the start of the fade in, the end of the fade out).</summary>
    public abstract float EffectiveMin { get; }
    /// <summary>The kind's value while it holds.</summary>
    public abstract float EffectiveMax { get; }
    /// <summary>The kind's start sets its value to 0 until the first change (ScreenMaskingEffect::vfunc_1, PostShimmerEffect::vfunc_1
    /// @0x140c8fc40); the others start at the value of their first state.</summary>
    public virtual bool ZeroAtStart => false;

    /// <summary>
    /// Whether CreateEffect makes the part for <paramref name="owner"/>: CPostEffectParam::vfunc_7 (@0x140dbcf00,
    /// posteffectparam.cpp:91-98) refuses a target of kind 3 (another PC) besides CEffectParam::vfunc_7's filters
    /// (<see cref="EffectPart.SkippedFor"/>): another player's form or skill never changes the own screen. A loop is made only for a
    /// <paramref name="kept"/> effect, whose id can stop it: for an insert that keeps none (m_bFlag34 set, as NoticeMessage starts;
    /// FUN_1411a49c0, the kept insert, clears it) CreateEffect logs that a loop must be stopped by its caller and gives no effect
    /// (effectservice.cpp:347-352).
    /// </summary>
    public static bool Makes(EffectPart part, in EffectOwner owner, bool kept) =>
        part.Post is { } post && (kept || !post.Loop) && !part.SkippedFor(owner) && owner.Kind != 3;

    private protected void ReadShared(XElement e)
    {
        UseFade = EffectTable.B((string)e.Attribute("useFade"), false);
        Loop = EffectTable.B((string)e.Attribute("loop"), false);
        FadeStart = F(e, "fadeStartDuration", 0);
        FadeEnd = F(e, "fadeEndDuration", 0);
        Hold = F(e, "holdDuration", 0);
        StartDelay = F(e, "startDelay", 0);
        Duration = F(e, "duration", 0);
        FadeStartInterpolator = Interpolator((string)e.Attribute("fadeStartInterpolator"));
        FadeEndInterpolator = Interpolator((string)e.Attribute("fadeEndInterpolator"));
    }

    private protected static float F(XElement e, string name, float absent) =>
        float.TryParse((string)e.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : absent;

    /// <summary>The interpolator name (lower-cased) to its number; 1 for an absent or unknown name (posteffectparam.cpp:56-79).</summary>
    static int Interpolator(string s) => s?.ToLowerInvariant() switch { "log" => 2, "exp" => 3, _ => 1 };
}

/// <summary>
/// A monochrome, radialBlur, gaussianBlur or postShimmer part, the post effects that change the picture of the 3D view itself:
/// <list type="bullet">
/// <item>monochrome: the colour's share, saturationMin 0 and saturationMax 1 when absent (monochromeeffectparam.cpp:37-43); 1 is
/// the full colour, 0 grey, and a little below 0 turns the colours over.</item>
/// <item>radialBlur: the reach of the samples, distMin 0 and distMax 1 (radialblureffectparam.cpp).</item>
/// <item>gaussianBlur: the spacing of the samples, offsetMin 0 and offsetMax 1 (gaussianblureffectparam.cpp:46-51).</item>
/// <item>postShimmer: the strength, blendingMin (used only above 0) and blendingMax (used only below 1), the texture's scroll
/// per second moveX and moveY and the texture under Image/ScreenMask, shimmer.tga (postshimmerrenderstep.cpp:238-262).</item>
/// </list>
/// </summary>
public sealed class EffectScreenPassParam : EffectPostParam
{
    /// <summary>The part's kind, one of the four (<see cref="EffectSkipTable.TypeMonochrome"/> ..).</summary>
    public int Kind;
    public float Min, Max = 1f;
    public float MoveX, MoveY;
    public string Texture = "shimmer.tga";

    public override float EffectiveMin => Kind == EffectSkipTable.TypePostShimmer && !(Min > 0f) ? 0f : Min;
    public override float EffectiveMax => Kind == EffectSkipTable.TypePostShimmer && !(Max < 1f) ? 1f : Max;
    public override bool ZeroAtStart => Kind == EffectSkipTable.TypePostShimmer;

    public static bool IsKind(int typeId) => typeId is EffectSkipTable.TypeMonochrome or EffectSkipTable.TypeRadialBlur
        or EffectSkipTable.TypeGaussianBlur or EffectSkipTable.TypePostShimmer;

    public static EffectScreenPassParam Read(int kind, XElement e)
    {
        var p = new EffectScreenPassParam { Kind = kind };
        p.ReadShared(e);
        string name = kind switch
        {
            EffectSkipTable.TypeMonochrome => "saturation",
            EffectSkipTable.TypeRadialBlur => "dist",
            EffectSkipTable.TypeGaussianBlur => "offset",
            _ => "blending",
        };
        p.Min = F(e, name + "Min", 0);
        p.Max = F(e, name + "Max", 1);
        p.MoveX = F(e, "moveX", 0);
        p.MoveY = F(e, "moveY", 0);
        if ((string)e.Attribute("texture") is { } t) p.Texture = t;
        return p;
    }
}
