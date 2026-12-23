using System;
using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Formats.World;

/// <summary>
/// The values of a type="fog" effect part, from its &lt;fog&gt; element (CFogEffectParam::vfunc_1 @0x141220910,
/// fogeffectparam.cpp:63-79): the depth fog the effect ends on. The near is 100, the far 10000 and the colour 0 without the
/// element; a near or far it does not name keeps those, a colour of fewer than three parts is white.
/// </summary>
public sealed class EffectFogParam
{
    public float Near = 100f, Far = 10000f;
    /// <summary>0xAARRGGBB, the rgb a gamma value as the mapxblock's.</summary>
    public uint Color;

    /// <summary>The fog of an &lt;effect type="fog"&gt; element.</summary>
    public static EffectFogParam Read(XElement effect)
    {
        var p = new EffectFogParam();
        if (effect.Element("fog") is not { } fog) return p;
        // XmlSplit on ",": no empty token, each through atoi; MS2_D3DCOLOR_XRGB takes the low byte
        var c = ((string)fog.Attribute("color") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        p.Color = c.Length < 3 ? 0xffffffffu : FogState.Rgb(EffectTable.Atoi(c[0]), EffectTable.Atoi(c[1]), EffectTable.Atoi(c[2]));
        p.Near = Number((string)fog.Attribute("near"), p.Near);
        p.Far = Number((string)fog.Attribute("far"), p.Far);
        return p;
    }

    public FogState State => new(Near, Far, Color);

    static float Number(string s, float def) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;
}

/// <summary>A depth fog as ApplyEffect::SetFogRange takes it and GetFog (applyeffect.cpp:304-309) gives it back.</summary>
public readonly record struct FogState(float Near, float Far, uint Color)
{
    /// <summary>MS2_D3DCOLOR_XRGB: opaque, the low byte of each part.</summary>
    public static uint Rgb(int r, int g, int b) => 0xff000000u | ((uint)r & 0xff) << 16 | ((uint)g & 0xff) << 8 | ((uint)b & 0xff);

    /// <summary>CFogEffect's step (@0x141220f60, fogeffectparam.cpp:158-170): near, far and each colour byte (cut to a whole
    /// number) on the line from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static FogState Blend(in FogState from, in FogState to, double t)
    {
        double s = 1.0 - t;
        uint a = from.Color, b = to.Color;
        return new FogState((float)(s * from.Near + t * to.Near), (float)(s * from.Far + t * to.Far),
            Rgb((int)(s * (a >> 16 & 0xff) + t * (b >> 16 & 0xff)), (int)(s * (a >> 8 & 0xff) + t * (b >> 8 & 0xff)), (int)(s * (a & 0xff) + t * (b & 0xff))));
    }
}
