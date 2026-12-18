namespace Ms2.Ui;

/// <summary>
/// The float of a fishing guide (CFishingGuideObject, class 0x06200064): which kfm model it wears and which sequence it plays.
/// <list type="bullet">
/// <item>The model is picked once, when the guide object is made: CFishingGuideObject::vfunc_124 (@0x1410a4480,
/// cubecraft_1.cpp:966-993) reads the owner's PC::GetMasteryGrade(1) (fishing) and names the model
/// <c>urn:gamebryo-animation:Eff_fishing_float_?01</c>: grades 1-4 A, 5-8 B, 9-12 C, 13-15 D, 16-18 E, 19-21 F. Any other
/// grade names no model, so the guide has no body (nothing is drawn).</item>
/// <item>The guide's StateFishingFloat plays a sequence by its sub state (StateFishingFloat::vfunc_9,
/// statefishingdata.cpp:610-620): 0x7a float_Idle_A, 0x7b float_Fishing_A, 0x7c float_End_A. All six kfms carry the A01 kf
/// files. The guide is made at the owner's feet position with no scale set (the kfm's own scale).</item>
/// </list>
/// STILL-OPEN: CFishingGuideObject::vfunc_24 (@0x1410a41c0, cubecraft_1.cpp:1124) hides the float and effects A/B on the
/// owner's vfunc_25 flag; what that flag means is not recovered, so the float shows by <see cref="Shown"/> only.
/// </summary>
public static class FishingFloatModel
{
    /// <summary>The fishing mastery type PC::GetMasteryGrade is asked for (cubecraft_1.cpp:972).</summary>
    public const int MasteryType = 1;

    /// <summary>The lowest and highest fishing grade that picks a model (:975-990).</summary>
    public const int FirstGrade = 1, LastGrade = 21;

    static readonly string[] Names =
    {
        "Eff_fishing_float_A01", "Eff_fishing_float_B01", "Eff_fishing_float_C01",
        "Eff_fishing_float_D01", "Eff_fishing_float_E01", "Eff_fishing_float_F01",
    };

    /// <summary>The float's kfm name (no extension) for a fishing grade; null when the client names none (grade outside 1..21).</summary>
    public static string NameOf(int grade) => grade switch
    {
        >= 1 and <= 4 => Names[0],
        >= 5 and <= 8 => Names[1],
        >= 9 and <= 12 => Names[2],
        >= 13 and <= 15 => Names[3],
        >= 16 and <= 18 => Names[4],
        >= 19 and <= 21 => Names[5],
        _ => null,
    };

    /// <summary>Every model name the client can pick, for the whole-list check.</summary>
    public static System.Collections.Generic.IReadOnlyList<string> AllNames => Names;

    /// <summary>The sequence the guide's sub state plays (StateFishingFloat::vfunc_9, statefishingdata.cpp:610-620); the idle
    /// one for a sub state outside 0x7a..0x7c (the guide enters at 0x7a).</summary>
    public static string SequenceOf(int guideSub) => guideSub switch
    {
        FishingState.FloatFishing => "float_Fishing_A",
        FishingState.FloatEnd => "float_End_A",
        _ => "float_Idle_A",
    };

    /// <summary>The dummy the line ends on: the float's "End_Point01" (CFishingGuideObject::FUN_1410a5690, cubecraft_1.cpp:1218-1219).</summary>
    public const string EndPoint = "End_Point01";

    /// <summary>Whether the float is drawn: the guide's own shown flag (FUN_1410a4cb0 shows it, vfunc_11 hides it,
    /// cubecraft_1.cpp:1030, :1073-1086, :1167) or the owner already left the cast sub state 0x75 (the float is shown when the owner
    /// is in StateFishing and not in 0x75).</summary>
    public static bool Shown(bool guideVisible, bool hasOwner, int ownerSub) =>
        guideVisible || (hasOwner && ownerSub != FishingState.SubStart);
}
