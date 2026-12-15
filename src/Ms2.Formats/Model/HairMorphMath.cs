using System.Xml.Linq;

namespace Ms2.Formats.Model;

/// <summary>
/// The hair morph of CNifModel::vfunc_10 (@0x141565ae0, nifmodel.cpp:195-207; CKfmModel::vfunc_10, kfmmodel.cpp:454-473, the
/// same on a kfm's roots): when the model's item is a hair (FUN_14053cfd0, the model's first group type 1), every root takes
/// SetMorphWeight(root, "HR:0", GetPartScale(0)), SetMorphWeight(root, "HR0:0", GetPartScale(0)) and
/// SetMorphWeight(root, "HR1:1", GetPartScale(1)). It runs when the model loads (vfunc_6, nifmodel.cpp:157) and when a part
/// scale changes (vfunc_16, nifmodel.cpp:312), not per frame. SetMorphWeight
/// (unit_1411673f0_equipmodelpartscenehelpers.cpp:135-156) gives every target of the first mesh of that name the weight, so
/// the mesh is drawn at <see cref="CapPlacementMath.MorphedPositions"/> of the weight.
/// </summary>
public static class HairMorphMath
{
    /// <summary>The part scale index a mesh name takes (0: "HR:0" and "HR0:0", 1: "HR1:1"), -1 for any other name.</summary>
    public static int PartOf(string meshName) => meshName switch
    {
        "HR:0" or "HR0:0" => 0,
        "HR1:1" => 1,
        _ => -1,
    };

    /// <summary>
    /// GetPartScale (@0x141422340, itemugcmesh.cpp:321-345) of a hair: the item's CHairExtraData m_fScale[<paramref name="index"/>].
    /// The item defaults first (CHairExtraData::vfunc_4 @0x14059aaa0, itemextradata.cpp:588-621): scale i is a value of the
    /// slot's i-th &lt;scale&gt; list (ModelFloatList::GetRandomValue, 1 for a missing or empty list) picked by
    /// <paramref name="pick"/> (<see cref="HairPlacement.Pick"/>). The packet (vfunc_6 @0x14059af30, itemextradata.cpp:658-687)
    /// replaces it with its float i * 7 (Appearance[0] and Appearance[7]) only when the item's customize sets scale
    /// (m_bUseScale), and not at all when a float is NaN or infinite. A negative scale is 0 (ClampScales @0x14059aa20).
    /// </summary>
    public static float PartScale(XElement slot, XElement customize, float[] appearance, int index, HairPlacement.Pick pick = default)
    {
        if (index is < 0 or > 1) return 1f;
        var list = slot?.Elements("scale").ElementAtOrDefault(index);
        double scale = HairPlacement.Nth((string)list?.Attribute("value"), index == 0 ? pick.Scale : pick.Scale1);
        if (appearance != null && appearance.Length >= 14 && HairPlacement.AllFinite(appearance) && HairPlacement.UsesScale(customize))
            scale = appearance[index * 7];
        return scale < 0 ? 0f : (float)scale;
    }

    /// <summary>The positions of a hair morph mesh at part scale <paramref name="weight"/> (SetMorphWeight: target 0 plus every
    /// target times the weight).</summary>
    public static float[] MorphedPositions(MorphAnim morph, float weight) => CapPlacementMath.MorphedPositions(morph, weight);
}
