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
    /// The pose of pony part <paramref name="index"/> of <paramref name="asset"/> (a slot's &lt;asset pony="1"&gt;), from the
    /// hair item's Appearance floats (per part: scale, position xyz, rotation xyz) when it has 14, else the asset's
    /// &lt;custom&gt; and the slot's &lt;scale&gt; min.
    /// </summary>
    public static Pose Of(XElement asset, XElement customize, float[] appearance, int index)
    {
        if (appearance != null && appearance.Length >= 14)
        {
            int o = index * 7;
            return new Pose(new Vec3(appearance[o + 1], appearance[o + 2], appearance[o + 3]),
                new Vec3(appearance[o + 4], appearance[o + 5], appearance[o + 6]), appearance[0]);
        }
        var custom = asset.Element("custom");
        var sc = asset.Parent?.Element("scale");
        double scale = double.TryParse((string)sc?.Attribute("min"), NumberStyles.Float, CultureInfo.InvariantCulture, out double mn) ? mn : 1;
        return new Pose(Vec((string)custom?.Attribute("position")), Vec((string)custom?.Attribute("rotation")), scale);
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
