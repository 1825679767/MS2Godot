namespace Ms2.Ui;

/// <summary>
/// The float of a fishing guide (CFishingGuideObject, class 0x06200064): which kfm model it wears and which sequence it plays.
/// <list type="bullet">
/// <item>The model names are CommonResource members: CommonResource::LoadMembers (commonresource.cpp:222-233) fills
/// m_strFishingFloatAsset[1..21] from FISHING_FLOAT_ASSET_BEGINNER (grades 1-4), _INTERMEDIATE (5-8), _EXPERT (9-12), _MASTER
/// (13-15), _PRO (16-18) and _CHAMPION (19-21), see <see cref="AssetKeys"/>. CFishingGuideObject::vfunc_124 (@0x1410a4480,
/// cubecraft_1.cpp:966-993) only picks the band: it reads the owner's PC::GetMasteryGrade(1) (fishing) and takes that grade's
/// entry (<see cref="BandOf"/>); any other grade names no model, so the guide has no body (nothing is drawn). The value is the
/// kfm asset (<c>urn:gamebryo-animation:Eff_fishing_float_?01</c> in the shipped data), see <see cref="KfmNameOf"/>.</item>
/// <item>The guide's StateFishingFloat plays a sequence by its sub state (StateFishingFloat::vfunc_9,
/// statefishingdata.cpp:610-620): 0x7a float_Idle_A, 0x7b float_Fishing_A, 0x7c float_End_A; no other sub plays anything.
/// All six kfms carry the A01 kf files. The guide is made at the owner's feet position with no scale set (the kfm's own scale).</item>
/// </list>
/// CFishingGuideObject::vfunc_24 (@0x1410a5120, cubecraft_1.cpp:1124-1160) copies the owner's vfunc_25 (GameObject m_unk_40,
/// gameobject.h:103) - the optimizer's hide of that PC (PC::vfunc_24, pc.cpp:2708-2735) - and, while the optimizer hides
/// models (COptimizer::FUN_140ddcc90() == 0), hides the float and its effects A (the line) and B with it, and shows them
/// again once the PC is shown; see <see cref="Shown"/>. The own PC is never hidden that way.
/// </summary>
public static class FishingFloatModel
{
    /// <summary>The fishing mastery type PC::GetMasteryGrade is asked for (cubecraft_1.cpp:972).</summary>
    public const int MasteryType = 1;

    /// <summary>PC::GetMasteryGrade(1) for a field user other than the own one (cubecraft_1.cpp:972): the grade of the fishing
    /// entry of the user's mastery block, 0 when the user is not in the field (null block) or the block is too short to hold
    /// the fishing entry.</summary>
    public static int GradeOfBlock(Items.MasteryRecipeTable table, int[] block) =>
        table != null && block != null && (uint)MasteryType < (uint)block.Length ? table.Grade(MasteryType, (uint)block[MasteryType]) : 0;

    /// <summary>The lowest and highest fishing grade that picks a model (:975-990).</summary>
    public const int FirstGrade = 1, LastGrade = 21;

    /// <summary>The commonResource keys of the six bands (commonresource.cpp:222-233), lowest grades first.</summary>
    public static readonly string[] AssetKeys =
    {
        "FISHING_FLOAT_ASSET_BEGINNER", "FISHING_FLOAT_ASSET_INTERMEDIATE", "FISHING_FLOAT_ASSET_EXPERT",
        "FISHING_FLOAT_ASSET_MASTER", "FISHING_FLOAT_ASSET_PRO", "FISHING_FLOAT_ASSET_CHAMPION",
    };

    /// <summary>The band (index into <see cref="AssetKeys"/>) of a fishing grade; -1 when the client names none (grade outside 1..21).</summary>
    public static int BandOf(int grade) => grade switch
    {
        >= 1 and <= 4 => 0,
        >= 5 and <= 8 => 1,
        >= 9 and <= 12 => 2,
        >= 13 and <= 15 => 3,
        >= 16 and <= 18 => 4,
        >= 19 and <= 21 => 5,
        _ => -1,
    };

    /// <summary>The commonResource key of a fishing grade's float; null when the client names none.</summary>
    public static string AssetKeyOf(int grade) => BandOf(grade) is var b and >= 0 ? AssetKeys[b] : null;

    /// <summary>The kfm name (no extension) a commonResource value names: the value without its "urn:gamebryo-animation:" prefix
    /// (the asset URN, as the item kfm names are read); null when the value is empty.</summary>
    public static string KfmNameOf(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string name = value.Trim().Replace("urn:gamebryo-animation:", "").Replace("urn:", "");
        int dot = name.LastIndexOf('.');
        return dot > 0 && name.EndsWith(".kfm", System.StringComparison.OrdinalIgnoreCase) ? name[..dot] : name;
    }

    /// <summary>The float's kfm name for a fishing grade, read through <paramref name="commonResource"/> (the table's value of a key);
    /// null when the grade names no band or the table has no value for it.</summary>
    public static string NameOf(int grade, System.Func<string, string> commonResource) =>
        AssetKeyOf(grade) is { } key ? KfmNameOf(commonResource?.Invoke(key)) : null;

    /// <summary>The sequence the guide's sub state plays (StateFishingFloat::vfunc_9, statefishingdata.cpp:610-620); null for a sub
    /// state outside 0x7a..0x7c, where the client plays nothing and the float keeps its current sequence.</summary>
    public static string SequenceOf(int guideSub) => guideSub switch
    {
        FishingState.FloatIdle => "float_Idle_A",
        FishingState.FloatFishing => "float_Fishing_A",
        FishingState.FloatEnd => "float_End_A",
        _ => null,
    };

    /// <summary>The dummy the line ends on: the float's "End_Point01" (CFishingGuideObject::FUN_1410a5690, cubecraft_1.cpp:1218-1219).</summary>
    public const string EndPoint = "End_Point01";

    /// <summary>Whether the float is drawn: the guide's own shown flag (FUN_1410a4cb0 shows it, vfunc_11 hides it,
    /// cubecraft_1.cpp:1030, :1073-1086, :1167) or the owner already left the cast sub state 0x75 (the float is shown when the owner
    /// is in StateFishing and not in 0x75). A float whose owner the optimizer hides is not drawn (<paramref name="ownerHidden"/>,
    /// CFishingGuideObject::vfunc_24, cubecraft_1.cpp:1137-1146), and its line with it.</summary>
    public static bool Shown(bool guideVisible, bool hasOwner, int ownerSub, bool ownerHidden = false) =>
        !ownerHidden && (guideVisible || (hasOwner && ownerSub != FishingState.SubStart));
}
