using System.Globalization;
using System.Xml.Linq;

namespace Ms2.Formats.Model;

/// <summary>
/// Where a pony hair part's self node sits under its target node: CKfmModel::FUN_141440bc0 (@0x141440bc0,
/// kfmmodel.cpp:942-967) sets every self node's translate to the hair data's m_aPt1[index], its rotate to
/// FromEulerAnglesXYZ(m_aPt2[index]) in degrees and its scale to m_fScale[0].
/// </summary>
public static class HairPlacement
{
    /// <summary>A pony part's self node local: position, Euler XYZ in degrees, uniform scale.</summary>
    public readonly record struct Pose(Vec3 Position, Vec3 RotationDeg, double Scale);

    /// <summary>
    /// The pose of pony part <paramref name="index"/> of <paramref name="asset"/> (a slot's &lt;asset pony="1"&gt;).
    /// The item defaults first (CHairExtraData::vfunc_4 @0x14059aaa0, itemextradata.cpp:588-621): the part's &lt;custom&gt;
    /// position and rotation, and scale 0 a value of the slot's first &lt;scale&gt; list (1 when it has none; negative
    /// clamps to 0, ClampScales @0x14059aa20). Then the packet (vfunc_6 @0x14059af30, itemextradata.cpp:658-687): its
    /// floats (per part: scale, position xyz, rotation xyz) replace the scale only when the item's customize sets scale
    /// (m_bUseScale), and the position and rotation only when it sets translation (m_bUsePt1 = m_bUsePt2;
    /// ItemModelHead::Load, itemdatastruct.cpp:930-957; the GMS2 data writes these as customize/HR scale and pony). A packet
    /// with a NaN or infinite value changes nothing (FUN_14059d190 / FUN_14059d150, itemextradata.cpp:860-876).
    /// So a hair without translation keeps its authored tail even when the packet carries zero positions. The packet holds
    /// two parts; a part index outside 0-1 keeps the item's place.
    /// STILL-OPEN: the client picks the &lt;custom&gt; entry and the scale value with rand(); this takes the first of each.
    /// </summary>
    public static Pose Of(XElement asset, XElement customize, float[] appearance, int index)
    {
        var custom = asset.Element("custom");
        var pos = Vec((string)custom?.Attribute("position"));
        var rot = Vec((string)custom?.Attribute("rotation"));
        double scale = FirstValue((string)asset.Parent?.Element("scale")?.Attribute("value"));
        if (appearance != null && appearance.Length >= 14 && AllFinite(appearance))
        {
            int o = index * 7;
            if (UsesScale(customize)) scale = appearance[0];
            if (UsesTranslation(customize) && index is >= 0 and < 2)
            {
                pos = new Vec3(appearance[o + 1], appearance[o + 2], appearance[o + 3]);
                rot = new Vec3(appearance[o + 4], appearance[o + 5], appearance[o + 6]);
            }
        }
        return new Pose(pos, rot, scale < 0 ? 0 : scale);
    }

    /// <summary>ItemModelHead scale (FUN_140547130): customize scale, or GMS2's customize/HR scale.</summary>
    public static bool UsesScale(XElement customize) =>
        Flag(customize?.Attribute("scale")) || Flag(customize?.Element("HR")?.Attribute("scale"));

    /// <summary>ItemModelHead translation (FUN_140547170): customize translation, or GMS2's customize/HR pony.</summary>
    public static bool UsesTranslation(XElement customize) =>
        Flag(customize?.Attribute("translation")) || Flag(customize?.Element("HR")?.Attribute("pony"));

    static bool Flag(XAttribute a) => a != null && ((string)a == "1" || string.Equals((string)a, "true", StringComparison.OrdinalIgnoreCase));

    static bool AllFinite(float[] a)
    {
        for (int i = 0; i < 14; i++) if (!float.IsFinite(a[i])) return false;
        return true;
    }

    static double FirstValue(string s)
    {
        string first = (s ?? "").Split(',')[0].Trim();
        return double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 1;
    }

    static Vec3 Vec(string s)
    {
        var v = new double[3];
        var parts = (s ?? "").Split(',');
        for (int i = 0; i < 3 && i < parts.Length; i++)
            double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
        return new Vec3(v[0], v[1], v[2]);
    }
}
