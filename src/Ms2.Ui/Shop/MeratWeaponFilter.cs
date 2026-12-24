using Ms2.Formats.World;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The weapon filter of the market's rows and preview figures (WeaponType::FUN_140ebb780, uimeratmarketcommon.cpp:101): two weapon
/// categories and the test an item has to pass. With both categories 0, which is all the Korean client ever has (its constructor
/// sets none), an item passes when its job recommendation and its gender fit the player.
/// The global client (constructor @0x1407f05a0, preset @0x1407f0700, test @0x1407f0860) fills the categories for a player of job group 1, the beginner,
/// who may hold the weapon of any class: the equip subtypes of the weapons in the left hand and in the right hand. With one set, a
/// weapon has to be of that subtype and no job is asked.
/// </summary>
public readonly record struct MeratWeaponFilter(int LeftHand, int RightHand, ItemModelTable Models)
{
    const int Beginner = 1;

    /// <summary>The global client's filter for a player of <paramref name="jobGroup"/> with these items in the hands (equip slots 4
    /// and 5), null for an empty hand.</summary>
    public static MeratWeaponFilter ForGlobal(int jobGroup, ItemData leftHand, ItemData rightHand, ItemModelTable models) =>
        jobGroup == Beginner ? new(leftHand?.EquipSubtype ?? 0, rightHand?.EquipSubtype ?? 0, models) : default;

    /// <summary>Whether a category is set.</summary>
    public bool HasCategory => LeftHand > 0 || RightHand > 0;

    /// <summary>Whether <paramref name="d"/> passes for a player of this gender and job group.</summary>
    public bool Passes(int gender, int jobGroup, ItemData d)
    {
        if (d == null) return false;
        if (!HasCategory) return d.IsJobRecommended(jobGroup) && d.IsGenderAllowed(gender);
        return Fits(LeftHand, gender, d) || Fits(RightHand, gender, d);
    }

    /// <summary>FUN_14053cae0 (itemdata.cpp:644) with a category: a weapon of another subtype fails, everything else goes by its gender.</summary>
    bool Fits(int category, int gender, ItemData d) =>
        category > 0 && !(WornEquipment.IsWeapon(d, Models) && d.EquipSubtype != category) && d.IsGenderAllowed(gender);
}
