using Ms2.Formats.Tables;

namespace Ms2.Ui.Items;

/// <summary>
/// The ranges of an item's static options that the GMS2 client computes in its Lua chunk (CLua::CalcOptionRange, GMS2_64 @0x1403d85f0): the
/// functions static_value_wapmax and static_value_ndd (with their additions _addwap and _addndd), static_value_hp, static_value_par,
/// static_value_mar and static_value_map of the global data's precompiled chunk, ported by hand for
/// a locale that is not KR (the KR branches keep the attack and defence of a level 60 item without the addition). The arguments are the
/// item's optionRandom, equip subtype, recommended job, option level factor, rarity and level limit. The ends are cut to whole numbers, as
/// the caller does. Only the stats a main row can show are here: the values of _pap and the rates of _abp are not.
/// </summary>
static class Gms2StaticFormula
{
    /// <summary>The least and the most of <paramref name="stat"/>; (0, 0) where the chunk has no function or its tables no entry (an error in
    /// the chunk, which leaves the caller's zeros).</summary>
    public static (long Min, long Max) Range(int stat, in ItemOptionFormula.Item item, int random, int rank, int itemLevel)
    {
        double level = item.LevelFactor;
        int slot = item.EquipSubtype;
        if (rank is < 1 or > 6) return (0, 0);
        switch (stat)
        {
            case 0x1c: return Weapon(slot, level, random, rank, itemLevel);
            case 0x14: return Defense(slot, item.Job, level, random, rank, itemLevel);
            case 4:
            {
                double v = Math.Max(-7e-05 * Math.Pow(level, 3) + 0.0162 * Math.Pow(level, 2) + 0.1656 * level - 0.5098, 1);
                double min = Round(slot == 22 ? v * 1.8 : v, 0);
                return Ends(min, min + HpSpread(min), random);
            }
            case 0x19:
            {
                double min = Round(Resist(level), 0);
                return Ends(min, min + ResistSpread(min), random);
            }
            case 0x1a:
            {
                double min = Round(slot == 40 ? Resist(level) : Resist(level) * AccGrade[rank], 0);
                return Ends(min, min + ResistSpread(min), random);
            }
            case 0x18:
            {
                if (slot is not (> 29 and < 50 or > 49 and < 60)) return (0, 0);
                double v = -3.8e-06 * Math.Pow(level, 3) + 0.0009 * Math.Pow(level, 2) + 0.0294 * level;
                double min = Round(slot > 49 ? v * 1.8 : v, 0);
                return Ends(min, min + 3, random);
            }
            default: return (0, 0);
        }
    }

    /// <summary>The chunk's round: FLOAT_EPSILON is 1e-6.</summary>
    static double Round(double v, int digits)
    {
        double scale = Math.Pow(10, digits);
        return Math.Floor(v * scale + 0.5 + 1e-6) / scale;
    }

    /// <summary>An item with an optionRandom has one number, that percentage of the most; the others the whole range.</summary>
    static (long, long) Ends(double min, double max, int random)
    {
        if (random == 0) return ((long)min, (long)max);
        long one = (long)Round(max * (random / 100.0), 0);
        return (one, one);
    }

    const double UpgradeFactor = 0.06;
    static readonly double[] ArmorGrade = { 0, 0.1, 0.12, 0.14, 0.16, 0.18, 0.2 };      // staticArmorGradeCoefficient, staticWapmaxCoefficient
    static readonly double[] AccGrade = { 0, 0.4, 0.55, 0.7, 0.85, 1, 1 };              // staticAccGradeCoefficient, staticGradeCoefficient

    /// <summary>weaponSlotCoefficient, weaponAttackSpeedCoefficient and the first number of weaponSlotDeviation.</summary>
    static readonly Dictionary<int, (double Slot, double Speed, double Deviation)> Weapons = new()
    {
        [30] = (1, 0.95, 0.05), [31] = (1.03, 1.05, 0.15), [32] = (0.95, 1, 0.02), [33] = (0.92, 1.1, 0.05), [34] = (0.95, 1, 0.15),
        [50] = (1.1, 0.95, 0.1), [51] = (1.03, 1.05, 0.05), [52] = (1.2, 1, 0.05), [53] = (1.05, 0.9, 0.1), [54] = (1.045, 0.975, 0.1),
        [55] = (1.13, 1.05, 0.05), [56] = (0.96, 0.95, 0.1),
    };

    static (long, long) Weapon(int slot, double level, int random, int rank, int itemLevel)
    {
        if (!Weapons.TryGetValue(slot, out var w)) return (0, 0);
        double at = 5;
        for (int i = 2; i <= level; i++) at += i > 49 ? at * UpgradeFactor : Math.Max(i / 30.0 * 20 - 0.8, 0);
        var speed = slot == 54 ? Weapons[52] : w;                                       // a scepter counts as a staff here
        double most = Round(at * speed.Slot / speed.Speed, 1);
        double Top(int grade) => Math.Max(most * ArmorGrade[grade] * (1 + w.Deviation), 2);
        double add = itemLevel > 49 && rank > 3 ? Math.Max(Round(Top(rank) + Top(4) * (rank - 4), 0), 0) : 0;
        double max = Top(rank) + add;
        return Ends(Math.Max(max * 0.78, 1), max, random);
    }

    /// <summary>armorConstantSlotCoefficient by equip subtype.</summary>
    static readonly Dictionary<int, double> ArmorSlot = new()
    {
        [12] = 0.05, [13] = 0.21, [14] = 0.32, [15] = 0.3, [16] = 0.06, [17] = 0.06, [18] = 0.05, [19] = 0.05, [20] = 0.05, [21] = 0.05,
        [22] = 0.62, [41] = 0.15,
    };

    /// <summary>armorConstantJobCoefficient by job.</summary>
    static readonly Dictionary<int, double> ArmorJob = new()
    {
        [0] = 0.8, [1] = 0.9, [10] = 1.1, [20] = 1, [30] = 0.9, [40] = 0.88, [50] = 0.93, [60] = 0.95, [70] = 0.95, [80] = 0.9, [90] = 0.97,
        [100] = 1, [110] = 0.9,
    };

    /// <summary>weaponGradeAddndd&lt;level&gt;NA by the item's level band (below 60, 70, 80, 90, from 90 on), of the rarities 4 to 6.</summary>
    static readonly double[][] AddDefense =
    {
        new[] { 0.9846, 1.426, 1.795 }, new[] { 2.016, 2.22, 2.442 }, new[] { 3.174, 3.084, 3.129 }, new[] { 4.7672, 4.2895, 4.0858 },
        new[] { 6.9675, 5.947, 5.4043 },
    };

    static (long, long) Defense(int slot, int job, double level, int random, int rank, int itemLevel)
    {
        if (!ArmorSlot.TryGetValue(slot, out double slotFactor)) return (0, 0);
        bool accessory = slot is 12 or 18 or 19 or 20;
        double jobFactor = 0;
        if (!accessory && !ArmorJob.TryGetValue(slot == 21 ? 0 : job, out jobFactor)) return (0, 0);
        double at = 9;
        for (int i = 2; i <= level; i++) at += i > 49 ? at * UpgradeFactor : Math.Max(1 + i / 10.0 * 4, 0);
        double Top(int grade) => accessory ? Math.Max(Round(at * slotFactor * AccGrade[grade], 0), 0)
            : Math.Max(Round(at * slotFactor * jobFactor * ArmorGrade[grade], 0), 4);
        double add = 0;
        if (itemLevel > 49 && rank > 3)
        {
            var by = AddDefense[Math.Clamp(itemLevel / 10 - 5, 0, 4)];
            double v = Top(rank) * by[rank - 4] + Top(4) * by[0] * (rank - 4);
            add = Math.Max(Round(random == 0 ? v : v * (random / 100.0), 0), 0);
        }
        double max = Top(rank);
        if (random != 0)
        {
            long one = (long)(Round(max * (random / 100.0), 0) + add);
            return (one, one);
        }
        double min = max < 466 ? Round(max * Math.Max(0.0598 * Math.Log(max) + 0.432, 0.5), 0) : Math.Max(Round(max * 0.8, 0), 1);
        return ((long)(min + add), (long)(max + add));
    }

    static double Resist(double level) => 1e-05 * Math.Pow(level, 3) - 0.003 * Math.Pow(level, 2) + 0.367 * level + 4.8841;
    static int ResistSpread(double min) => min < 5 ? 3 : min == 5 ? 4 : 5;

    static readonly int[] HpBands = { 7, 9, 11, 14, 16, 20, 22, 25, 28, 32, 37, 42, 46, 53, 63, 75 };
    static int HpSpread(double min)
    {
        int band = 0;
        while (band < HpBands.Length && min >= HpBands[band]) band++;
        return 4 + band;
    }
}
