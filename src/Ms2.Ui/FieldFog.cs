using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Ui;

/// <summary>
/// The field's fog as CFieldDataCli::LoadXBlock (@0x140a56690, fielddatacli.cpp:389-430) reads it from the mapxblock: the depth
/// fog (&lt;fog color near far&gt;) and the height fog (&lt;heightfog color upper lower percentage&gt;). The defaults are the
/// constructor's (fielddatacli.cpp:73-74); a missing height fog element sets the height fog's defaults again (:418-424). The
/// telescope's skip puts this fog back (CInteractTelescopeObject::OnCutSceneSkip, interactobject.cpp:1016-1022).
/// </summary>
public sealed class FieldFog
{
    /// <summary>m_bFog (+0x1fd): a &lt;fog&gt; element was there.</summary>
    public bool Fog;
    /// <summary>m_nFogColor (+0x200), 0xAARRGGBB.</summary>
    public uint FogColor;
    /// <summary>m_fFogNear (+0x204), m_fFogFar (+0x208).</summary>
    public float FogNear = 1000f, FogFar = 10000f;
    /// <summary>m_bHeightFog (+0x20c).</summary>
    public bool HeightFog;
    /// <summary>m_nHeightFogColor (+0x210), 0xAARRGGBB.</summary>
    public uint HeightFogColor;
    /// <summary>m_fHeightFogUpper (+0x214), m_fHeightFogLower (+0x218), m_fHeightFogPercentage (+0x21c).</summary>
    public float HeightFogUpper, HeightFogLower = -500f, HeightFogPercentage = 100f;

    /// <summary>LoadXBlock's fog part on the mapxblock document (its "ms2" root).</summary>
    public static FieldFog Parse(XDocument doc)
    {
        var f = new FieldFog();
        var root = doc?.Root;
        if (root == null || root.Name.LocalName != "ms2") return f;
        if (root.Element("fog") is { } fog)
        {
            f.Fog = true;
            if ((string)fog.Attribute("color") is { } c) f.FogColor = ParseColor(c);
            Attr(fog, "near", ref f.FogNear);
            Attr(fog, "far", ref f.FogFar);
        }
        if (root.Element("heightfog") is { } hf)
        {
            f.HeightFog = true;
            if ((string)hf.Attribute("color") is { } c) f.HeightFogColor = ParseColor(c);
            Attr(hf, "upper", ref f.HeightFogUpper);
            Attr(hf, "lower", ref f.HeightFogLower);
            Attr(hf, "percentage", ref f.HeightFogPercentage);
        }
        else
        {
            f.HeightFog = false;
            f.HeightFogColor = 0;
            f.HeightFogUpper = 0;
            f.HeightFogLower = -500f;
            f.HeightFogPercentage = 100f;
        }
        return f;
    }

    /// <summary>FUN_14028c0d0 (@0x14028c0d0, commonutil.cpp:314-324): "r,g,b" to 0xFFRRGGBB, each part's atoi masked to a byte;
    /// 0 unless the text splits into three parts (FUN_14028c3e0(text, parts, ",", 3)).
    /// STILL-OPEN: FUN_14028c3e0's body is not recovered; "three parts, else 0" is its caller's use of the count, and text with
    /// more commas is taken as failing. Every mapxblock colour has three parts.</summary>
    public static uint ParseColor(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 3) return 0;
        return 0xff000000u | ((uint)Guide.GuideXml.Atoi(parts[0]) & 0xff) << 16 | ((uint)Guide.GuideXml.Atoi(parts[1]) & 0xff) << 8
               | ((uint)Guide.GuideXml.Atoi(parts[2]) & 0xff);
    }

    /// <summary>The colour the game scene clears the colour buffer to, 0xAARRGGBB: opaque black on every field, whether the block has a
    /// fog or not. CSceneStateGame::OnEnter (@0x14170beb0, scenestategame.cpp:1297) calls MS2::SetBackgroundColor(efd::ColorA::BLACK)
    /// and nothing else on the field path sets it again (the fog colour only reaches the fog effect, ApplyEffect::SetFogEffect,
    /// applyeffect.cpp:590-615). The D3D9 captures of the client on a fogged field with a backdrop (the fog colour 0xFFC7EDFF) show the
    /// frame's Clear with Color = 4278190080 (0xFF000000) over the whole 1280x720 target. What shows there is the background movie's
    /// picture, or black where the block names none (bgDay empty).</summary>
    public const uint ClearColor = 0xff000000u;

    /// <summary>The clear colour of a field's frame: <see cref="ClearColor"/> whatever the block's fog says.</summary>
    public static uint Clear(FieldFog fog) => ClearColor;

    /// <summary>The height range the height fog blend takes for SetFogEffect's upper and lower: CalculateHeightFog
    /// (NiStandardMaterialNodeLibrary, MS2 v2525; D3D9 capture VS 0x3c8d0960) tests <c>z &gt; UpperZ</c> first
    /// (HeightFogOut = 1, no fog), then <c>z &gt; LowerZ</c>, else <c>1 - Weight</c>. When <c>upper &lt;= lower</c>,
    /// <c>lower</c> is unreachable and every height above <c>upper</c> has no fog while every height at or below
    /// <c>upper</c> takes the full weight (a step at <c>upper</c>). Normalizing <c>lower</c> to <c>upper</c> keeps the
    /// exact step height at every float magnitude; the shaders evaluate the same branch order so <c>upper == lower</c>
    /// never divides by zero. The data has 14 mapxblocks with <c>upper &lt; lower</c> on both KMS and GMS2 (including
    /// 02000103_bf at -4000/-798, percentage 100), plus telescopes with <c>upper &lt; lower</c> (02020035_bf) and
    /// <c>upper == lower</c> (KMS 02020011_bf).</summary>
    public static (float Upper, float Lower) BlendRange(float upper, float lower) =>
        upper <= lower ? (upper, upper) : (upper, lower);

    /// <summary>The shaders' ms2_hfog global (upper, lower, density) of a height fog: <see cref="BlendRange"/>'s heights and
    /// the percentage as a 0..1 density, from the mapxblock load and SetFogEffect alike. None (off, or a block without one)
    /// is density 0 over the range 1..0.</summary>
    public static (float Upper, float Lower, float Density) HeightFogGlobal(bool on, float upper, float lower, float percentage)
    {
        if (!on) return (1f, 0f, 0f);
        var (u, l) = BlendRange(upper, lower);
        return (u, l, System.Math.Clamp(percentage / 100f, 0f, 1f));
    }

    /// <summary>XmlGetAttr(element, name, float&amp;): the value when the attribute is there, else the one held.</summary>
    static void Attr(XElement e, string name, ref float v)
    {
        if ((string)e.Attribute(name) is { } s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) v = f;
    }
}
