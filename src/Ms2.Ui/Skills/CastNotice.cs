namespace Ms2.Ui.Skills;

/// <summary>
/// CSkillSystem::FUN_141769440 @0x141769440 (skillslot.cpp:2902-3004): the center notice and the system sound a refused cast
/// shows, for every reason the client's switch lists. The notice is FUN_141275260(id, 1, 0) (the stringcommon text of the
/// id, nothing when it is empty) or ShowSystemNotice(BlockFormat(id), 1, 0) (reasons 17 and 19, the same text with no
/// arguments), or ShowSystemNotice(GetStringCommonByKey(key), 1, 0) (reasons 29 and 32). The sounds are the exe's
/// DAT_143aea1c0..0x143aea1e0 strings (skillslot.cpp:294-298). Reasons 0, 1, 12, 13 and the ones past the switch (0x21-0x23
/// among them) show nothing.
/// The reasons from 0x40 on are a GMS2 row's (CSkillSystem::CheckConditions @gms 0x140c42c60, skillsystem_gms2.cpp:499, which
/// shows each notice in place; the ids here are the Korean numbers of the same texts): a missing item, a weapon in a disabled
/// hand and too little hp show nothing there.
/// Reasons 8-10 (an item skill's recovery at full HP / SP / EP) come from <see cref="SkillCast.RecoveryFull"/>.
/// </summary>
public static class CastNotice
{
    public const string NoSpSound = "system_notice_error_sp";                           // DAT_143aea1c0
    public const string NoEpSound = "system_notice_error_ep";                           // DAT_143aea1c8
    public const string NotThisPlaceSound = "system_notice_error_warningNotThisPlace";  // DAT_143aea1d0
    public const string WeaponSound = "system_notice_error_warningWeapon";              // DAT_143aea1d8
    public const string NotThisTimeSound = "system_notice_error_warningNotThisTime";    // DAT_143aea1e0
    public const string NotLearntSound = "notice_battle_failskill_incorect_weapon";     // DAT_143aea1b8
    public const string NotLearntKey = "s_err_not_learn_skill";
    public const string NotEnoughLevelKey = "s_err_not_enough_level";

    /// <summary>A refusal's notice: the stringcommon <see cref="StringId"/>, or the stringcommon <see cref="Key"/> when
    /// the client looks the text up by key, and the system <see cref="Sound"/> (null for none).</summary>
    public readonly record struct Notice(int StringId, string Key, string Sound)
    {
        /// <summary>The reason shows something.</summary>
        public bool Shows => StringId != 0 || Key != null;
    }

    /// <summary>The two notices CSkillSystem::FUN_141764e30 shows before any gate (skillslot.cpp:2086-2106): ShowSystemNotice of the
    /// stringcommon text of the key; only the not-learnt one plays a sound. <see cref="Notice.Shows"/> false for any other key.</summary>
    public static Notice OfKey(string key) => key switch
    {
        NotLearntKey => new(0, key, NotLearntSound),
        NotEnoughLevelKey => new(0, key, null),
        _ => default,
    };

    /// <summary>A refusal's notice is a chat line too (the third argument of ShowSystemNotice): on the GMS2 client each one but too
    /// little sp and ep (skillsystem_gms2.cpp:181-941), on the KMS client none (FUN_141769440, skillslot.cpp:2902-2990).</summary>
    public static bool Logged(int why, bool gms2) => gms2 && why is not (6 or 7);

    /// <summary>The notice of <paramref name="why"/>, in the switch's order; <see cref="Notice.Shows"/> false for a reason the
    /// switch does not list.</summary>
    public static Notice Of(int why) => why switch
    {
        2 => new(0x55, null, null),
        3 => new(0x53, null, null),
        4 => new(0x34, null, null),
        6 => new(0x47, null, NoSpSound),
        7 => new(0x48, null, NoEpSound),
        14 => new(0x59, null, null),
        15 or 16 => new(0x53, null, NotThisPlaceSound),
        17 => new(0x5f, null, NotThisPlaceSound),
        19 => new(0x61, null, NotThisPlaceSound),
        20 => new(0x57, null, null),
        21 => new(0x56, null, null),
        22 => new(0x53, null, null),
        23 => new(0x53, null, NotThisPlaceSound),
        24 or 25 or 26 => new(0x59, null, null),
        5 or 11 => new(0x30, null, null),
        27 => new(0x53, null, NotThisPlaceSound),
        28 => new(0x45d, null, WeaponSound),
        29 => new(0, "s_err_cannot_use_here_pet_trap", NotThisPlaceSound),
        30 or 31 => new(0x59, null, NotThisTimeSound),
        32 => new(0, "s_err_not_allow_pvpField", NotThisPlaceSound),
        18 => new(0x528, null, null),
        8 => new(0x529, null, null),
        9 => new(0x52a, null, null),
        10 => new(0x52b, null, null),
        CastGate.IsDead => new(0x54, null, null),
        CastGate.NeedLevel => new(0xe3, null, null),
        CastGate.NeedGender => new(0x2d, null, null),
        CastGate.NeedJob => new(0x2f, null, null),
        CastGate.NeedAchieve => new(0x5a, null, null),
        CastGate.NeedTarget => new(0x2e, null, null),
        _ => default,
    };
}
