namespace Ms2.Ui.Items;

/// <summary>
/// The item level: CItem::UpdateItemLevel (@0x1405290b0, commonfiles/item.cpp:1544) with the CItemData formulas it reads
/// (itemdata.cpp:1670-1830), and the worn total PC::vfunc_126 (@0x141655230, client/ms2/pc.cpp:4172) adds into the record's
/// m_3cc / m_3d0, the Gear Score row of the character window.
/// </summary>
public static class ItemLevels
{
    /// <summary>
    /// UpdateItemLevel: (CItem m_b0, m_b4), the total and the additional level. Not an equipment item (FUN_14053cbc0, type
    /// 1): (0, 0). Else the base (FUN_14053f0d0 of the rarity), the additional FUN_14053f390(base, enchant level) and, with a
    /// plus (unlimited enchant) level, Lua CalcUnlimitedEnchantItemLevel(plus, unlimitedEnchantMaxGrade, equip subtype) on top
    /// (<see cref="UnlimitedEnchantLevel"/> unless <paramref name="unlimitedEnchant"/> is given); the total is additional + base.
    /// The GMS2 client's UpdateItemLevel (GMS2 exe @0x14033b4a0) has no CItemData formulas: base and additional are the two
    /// results of the script's <see cref="Script"/>, asked with the item's own rarity (+0x64), not the data's rank.
    /// </summary>
    public static (int Total, int Additional)? Of(Item item, Func<int, int, int, int> unlimitedEnchant = null)
    {
        var d = item.Data;
        if (d.Type != 1) return (0, 0);
        int nBase, additional;
        if (d.IsGms2File) (nBase, additional) = Script(d.GearScore, item.Rarity, d.EquipSubtype, item.EnchantLevel);
        else
        {
            nBase = Base(d, item.Rarity);
            additional = Additional(d, nBase, item.EnchantLevel);
        }
        int plus = item.UnlimitedEnchantLevel;
        if (plus > 0)
        {
            additional += (unlimitedEnchant ?? UnlimitedEnchantLevel)(plus, d.UnlimitedEnchantMaxGrade, d.EquipSubtype);
        }
        return (additional + nBase, additional);
    }

    static readonly double[] UnlimitedRange = { 0, 0.2, 0.41, 0.71, 1.02, 1.43, 1.94, 2.55, 3.26, 4.08 };
    static readonly double[] UnlimitedCoefficient = { 0.02, 0.02, 0.03, 0.03, 0.04, 0.05, 0.06, 0.07, 0.08, 0.1 };

    /// <summary>
    /// CLua::CalcUnlimitedEnchantItemLevel (commonfiles/luautil.cpp:1181, called from item.cpp:1562): the client chunk's
    /// calcUnlimitedEnchantItemLevel(plus, maxGrade, subtype) (Data/lua/Precompiled.m2d luapack64.o, source lines
    /// 1229-1246; the last two arguments are unused): base 42147.909, q = floor(plus / 10), coef =
    /// unlimitedEnchantItemLevelCoefficientRange[q] + unlimitedEnchantItemLevelCoefficient[q] * (plus - q * 10), and
    /// base * additionalItemLevelCoefficientNA[15] (2) + base * coef, truncated by lua_tointeger. From plus 100 the tables
    /// have no row, the call fails and CLua returns 0.
    /// </summary>
    public static int UnlimitedEnchantLevel(int plus, int maxGrade, int subtype)
    {
        const double baseLevel = 42147.909;
        double q = Math.Floor(plus / 10.0);
        if (q < 0 || q >= UnlimitedRange.Length) return 0;
        double r = plus - q * 10;
        double coef = UnlimitedRange[(int)q] + UnlimitedCoefficient[(int)q] * r;
        return (int)(baseLevel * 2 + baseLevel * coef);
    }

    /// <summary>The GMS2 script's levelScoreFactorNA: the rows that are not 0.</summary>
    static double GearFactor(int gear) => gear switch
    {
        57 => 2.899, 60 => 3.4442, 67 => 12.538, 70 => 14.15, 80 => 45.91, 90 => 140.13, _ => 0.0,
    };

    /// <summary>The GMS2 script's itemLevelCoefficient: the equip subtypes' shares; null for a subtype without a row.</summary>
    static double? ScriptSubtypeFactor(int sub) => sub switch
    {
        12 or 18 or 19 or 20 or 21 => 0.2,
        13 => 0.21,
        14 => 0.32,
        15 => 0.3,
        16 or 17 => 0.06,
        22 => 0.62,
        >= 30 and <= 34 or 40 or 41 or >= 50 and <= 56 => 1.0,
        _ => null,
    };

    static readonly double[] ScriptRates = { 0.02, 0.04, 0.06, 0.08, 0.1, 0.14, 0.18, 0.23, 0.29, 0.44, 0.74, 1.05, 1.36, 1.68, 2.0 };

    /// <summary>
    /// The GMS2 client's CLua::CalcItemLevel (GMS2 exe @0x1403d5660): the script's calcItemLevel(gear, grade, subtype, enchant,
    /// limit level) (Data/lua/Precompiled.m2d luapack64.o, source lines 1800-2075) as it runs for the locale NA, where the
    /// limit level's three branches (under 60, under 70, the rest) are the same. The base: from grade 4 with gear 50 up
    /// (2 + levelScoreFactorNA[gear]) * 1030 * rankScoreFactor[grade] * itemLevelCoefficient[subtype], else
    /// (gear * 10 + (grade - 1) * 5) * itemLevelCoefficient[subtype], and 0 without a gear score. The additional level: the base,
    /// not yet truncated, * additionalItemLevelCoefficientNA[enchant] from grade 4 up, else * additionalItemLevelCoefficient[enchant],
    /// the enchant clipped to 0..15. Both truncated by the wrapper; (0, 0) where a table has no row (the call fails).
    /// </summary>
    public static (int Base, int Additional) Script(int gear, int grade, int subtype, int enchant)
    {
        double level = 0;
        if (gear > 0)
        {
            if (ScriptSubtypeFactor(subtype) is not { } share) return (0, 0);
            if (grade > 3 && gear >= 50)
            {
                if (gear > 99 || grade > 6) return (0, 0);
                level = (2 + GearFactor(gear)) * 1030 * (grade switch { 4 => 0.558, 5 => 1.2, _ => 1.9 }) * share;
            }
            else level = (gear * 10.0 + Math.Max((grade - 1) * 5.0, 0)) * share;
        }
        enchant = Math.Clamp(enchant, 0, 15);
        double rate = enchant == 0 ? 0 : (grade >= 4 ? HighRates : ScriptRates)[enchant - 1];
        return ((int)level, (int)(level * rate));
    }

    /// <summary>
    /// CItemData::FUN_14053f0d0 (itemdata.cpp:1670): the base level of a grade (the data's rank when set). gearScore 1-69:
    /// (gear * 10 + (grade - 1) * 5) * factor, and from grade 4 with gear 50 up that doubled per grade over 3 plus
    /// (gear - 50) * 100 * factor; gearScore 70 up: (2 + the gear's base) * 1030 * the grade's rate * factor. 0 for no gearScore.
    /// A GMS2 item: <see cref="Script"/>'s base of the grade as given, without an enchant, as the GMS2 tooltip's level row
    /// asks it when the item has no level (GMS2 exe @0x1405444f0).
    /// </summary>
    public static int Base(ItemData d, int grade)
    {
        if (d.IsGms2File) return Script(d.GearScore, grade, d.EquipSubtype, 0).Base;
        int gear = d.GearScore;
        if (d.Rank != 0) grade = d.Rank;
        int sub = d.EquipSubtype;
        double r = 0.0;
        if (0 < gear)
        {
            if (gear < 0x46)
            {
                r = (gear * 10 + (grade - 1) * 5) * SubtypeFactor(sub);
                if (grade >= 4 && gear >= 0x32)
                    r = r * 2.0 * (grade - 3) + (gear - 0x32) * 100 * SubtypeFactor(sub);
            }
            else
            {
                double gearBase = gear switch
                {
                    0x43 => 4.41, 0x46 => 5.2, 0x50 => 19.537, 0x51 => 71.334, 0x52 => 80.0, 0x5a => 61.35, _ => 0.0,
                };
                double rate = grade switch { 4 => 0.558, 5 => 1.2, 6 => 1.9, _ => 0.0 };
                r = (2.0 + gearBase) * 1030.0 * rate * SubtypeFactor(sub);
            }
        }
        return (int)r;
    }

    /// <summary>
    /// CItemData::FUN_14053f390 (itemdata.cpp:1728): the enchant's additional level. gearScore under 70 (an unsigned
    /// compare): base * the low-gear enchant rate for rank 4 up (the data's rank, so 0 for an item of no fixed rank), else 0;
    /// gearScore 70 up: base * the high-gear enchant rate.
    /// </summary>
    public static int Additional(ItemData d, int nBase, int enchant)
    {
        double b = nBase;
        if ((uint)d.GearScore < 0x46) return d.Rank >= 4 ? (int)(b * LowGearEnchantRate(enchant)) : 0;
        return (int)((int)b * HighGearEnchantRate(enchant));
    }

    /// <summary>CItemData::FUN_14053f430 (itemdata.cpp:1749): the equip subtype's share of the level.</summary>
    public static double SubtypeFactor(int sub) => sub switch
    {
        0xc or 0x12 or 0x13 or 0x14 or 0x15 => 0.2,
        0xd => 0.21,
        0xe => 0.32,
        0xf => 0.3,
        0x10 or 0x11 => 0.06,
        0x16 => 0.62,
        _ => 1.0,
    };

    static readonly double[] LowRates = { 0.02, 0.04, 0.06, 0.08, 0.1, 0.14, 0.18, 0.23, 0.29, 0.35, 0.41, 0.47, 0.53, 0.59, 0.65 };
    static readonly double[] HighRates = { 0.02, 0.04, 0.07, 0.1, 0.14, 0.19, 0.25, 0.32, 0.4, 0.5, 0.64, 0.84, 1.12, 1.5, 2.0 };

    /// <summary>CItemData::FUN_14053f4f0 (itemdata.cpp:1770): enchant levels 1-15, else 0.</summary>
    public static double LowGearEnchantRate(int level) => (uint)(level - 1) < 15u ? LowRates[level - 1] : 0.0;
    /// <summary>CItemData::FUN_14053f620 (itemdata.cpp:1810): enchant levels 1-15, else 0.</summary>
    public static double HighGearEnchantRate(int level) => (uint)(level - 1) < 15u ? HighRates[level - 1] : 0.0;

    /// <summary>
    /// CLua::CalcOHItemAdditionalLevel (@0x140678570, commonfiles/luautil.cpp:1160, called from pc.cpp:4254 for two
    /// one-handed weapons): the client chunk's calcOHItemAdditionalLevel(low, high, low additional, high additional)
    /// (Data/lua/Precompiled.m2d luapack64.o, the pack CLua loads, luautil.cpp:351). With no low level and a high one, half of
    /// each high value; with low &lt; high and a gap (high - low) / high over 0.3, low + low * gap * 0.5 and low * gap * 0.5
    /// (the second from the totals too, as the script has it); with a smaller gap, the two means; else the high values.
    /// The GMS2 chunk (<paramref name="locale"/> NA) takes from each high value instead: gap * (high - low) for a gap over 0.1,
    /// at most half of the high level (then half of the high additional too).
    /// The results are read by lua_tointeger (CLuaContext::Integer, luautil.cpp:169), truncated toward zero.
    /// </summary>
    public static (int Min, int Max) OneHandedAdditionalLevel(uint low, uint high, uint lowMax, uint highMax, string locale)
    {
        double a = low, b = high, c = lowMax, d = highMax;
        static int Int(double v) => (int)(long)v;
        if (locale == "NA")
        {
            double x = 0, y = 0;
            if (a < b && (b - a) / b is var part && 0.1 < part)
            {
                x = (b - a) * part;
                y = (d - c) * part;
            }
            if (b / 2 < x)
            {
                x = b / 2;
                y = d / 2;
            }
            return (Int(b - x), Int(d - y));
        }
        if (a == 0 && 0 < b) return (Int(b / 2), Int(d / 2));
        if (a < b)
        {
            double gap = (b - a) / b;
            if (0.3 < gap) return (Int(a + a * gap * 0.5), Int(a * gap * 0.5));
            return (Int((a + b) / 2), Int((c + d) / 2));
        }
        return (Int(b), Int(d));
    }

    /// <summary>
    /// PC::vfunc_126's sum for layer 0, the worn items by their slot (m_68): items <paramref name="canUse"/> passes
    /// (PC::CanUseItem, which tests CItem::FUN_140528980 first, so its second test here is the same: <see cref="Usable"/>)
    /// give (m_b0, m_b4);
    /// slot 4 and slot 5 are kept aside, each one-handed weapon there (FUN_14053d510, subtype 0x1f / 0x22) counted; the
    /// others add up. Then by that count: none, the slot 5 levels are added; one (or more than two), they are added divided
    /// by <paramref name="divisor"/> (BothHandGearScorePenaltyDiv), in float as the exe adds them to the unsigned sums; two,
    /// Lua CalcOHItemAdditionalLevel(low, high, low max, high max) of the two hands' levels is added, here
    /// <paramref name="oneHanded"/>, by default <see cref="OneHandedAdditionalLevel"/> with the data's <paramref name="locale"/>. Null when an item level is not known
    /// or a given <paramref name="oneHanded"/> returns null.
    /// The GMS2 client (PC::vfunc_126 @0x140a4ad70, locale NA) divides nothing: with a one-handed weapon in slot 5, or one in
    /// slot 4 while slot 5 gives no level, the script's level of the pair is added (slot 4's minimum only counts as one-handed, its
    /// maximum always); else slot 5's levels.
    /// </summary>
    public static (uint Total, uint Additional)? Worn(IReadOnlyDictionary<int, Item> layer0, float divisor, string locale, Func<Item, bool> canUse,
        Func<int, int, int, int> unlimitedEnchant = null, Func<uint, uint, uint, uint, (int Min, int Max)?> oneHanded = null)
    {
        uint min = 0, max = 0, slot4Min = 0, slot5Min = 0, slot4Max = 0, slot5Max = 0;
        int oneHandedCount = 0;
        bool right = false, left = false;
        foreach (var (slot, item) in layer0)
        {
            if (item == null || !canUse(item)) continue;
            if (Of(item, unlimitedEnchant) is not var (total, additional)) return null;
            uint nMin = (uint)total, nMax = (uint)additional;
            if (slot == 4)
            {
                slot4Min = nMin; slot4Max = nMax;
                if (item.Data.EquipSubtype is 0x1f or 0x22) { oneHandedCount++; right = true; }
            }
            else if (slot == 5)
            {
                slot5Min = nMin; slot5Max = nMax;
                if (item.Data.EquipSubtype is 0x1f or 0x22) { oneHandedCount++; left = true; }
            }
            else
            {
                min += nMin;
                max += nMax;
            }
        }
        if (locale == "NA")
        {
            oneHandedCount = left || right && slot5Min == 0 ? 2 : 0;
            if (!right) slot4Min = 0;
        }
        switch (oneHandedCount)
        {
            case 0:
                min += slot5Min;
                max += slot5Max;
                break;
            case 2:
                if ((oneHanded ?? ((lo, hi, loMax, hiMax) => OneHandedAdditionalLevel(lo, hi, loMax, hiMax, locale)))(Math.Min(slot4Min, slot5Min), Math.Max(slot4Min, slot5Min), Math.Min(slot4Max, slot5Max),
                        Math.Max(slot4Max, slot5Max)) is not var (addMin, addMax))
                    return null;
                min += (uint)addMin;
                max += (uint)addMax;
                break;
            default:
                min = (uint)((float)min + (float)slot5Min / divisor);
                max = (uint)((float)max + (float)slot5Max / divisor);
                break;
        }
        return (min, max);
    }

    /// <summary>CItem::FUN_140528980 (item.cpp:1717-1738): not expired (unless pet or maid summon) and valid music score.</summary>
    public static bool Usable(Item item, long now) =>
        ItemUse.IsUsable(item, item.ExpiryTime > 0 && item.ExpiryTime <= now);
}
