using static Ms2.Ui.Items.Gms2StaticFormula;

namespace Ms2.Ui.Items;

/// <summary>
/// The constant options an option pick row (table/itemoptionpick.xml, constant_value) gives an item on the GMS2 client. The client asks its
/// Lua chunk (BuildLuaOption::GetValueRange, GMS2_64 @0x140383340; CLua::CalcOptionRange @0x1403d85f0) and takes the first number: the functions
/// constant_value_wapmin, constant_value_wapmax (with the addition _addwap), constant_value_ndd (_addndd), constant_value_hp,
/// constant_value_cap, constant_value_str, constant_value_dex, constant_value_int, constant_value_luk, constant_value_map,
/// constant_value_mar and constant_value_par of the global data's precompiled chunk, ported by hand for a locale that is neither KR nor CN.
/// The arguments are the item's optionRandom, the row's formula number, the equip subtype, the recommended job, the option level factor,
/// the rarity, the level limit and whether the item names more than one job.
/// </summary>
static class Gms2ConstantFormula
{
    /// <summary>The value of <paramref name="stat"/>; 0 where the chunk has no function, its tables no entry (an error in the chunk leaves the
    /// caller's zero), or the row no formula number.</summary>
    public static long Value(int stat, uint luaIndex, in Ms2.Formats.Tables.ItemOptionFormula.Item item, int random, int rank, int itemLevel)
    {
        if (luaIndex == 0 || rank is < 1 or > 6) return 0;
        double level = item.LevelFactor;
        int slot = item.EquipSubtype, job = item.Job;
        return (long)(stat switch
        {
            0 => Main(slot, job, itemLevel, job is 10 or 20 or 90),
            1 => Main(slot, job, itemLevel, job is 50 or 60 or 100),
            2 => Main(slot, job, itemLevel, job is 30 or 40 or 110 || (job == 100 && item.ManyJobs)),
            3 => Main(slot, job, itemLevel, job is 70 or 80),
            4 => Hp(slot, level, rank, itemLevel),
            0x11 => slot is > 29 and < 40 ? OneHandCap[rank] : slot is > 39 and < 60 ? OneHandCap[rank] * 2 : 0,
            0x14 => Defense(luaIndex, slot, job, level, random, rank, itemLevel),
            0x18 => SpellBook(level, rank),
            0x19 => slot switch
            {
                18 => Round(Math.Max(3 + 1 * (level - 12) / 1.5 * AccGrade[rank], 0), 0),
                19 => Round(Math.Max(3 + 1.5 * (level - 12) / 1.5 * AccGrade[rank], 0), 0),
                40 => Shield[rank],
                _ => 0,
            },
            0x1a => slot switch
            {
                12 => Round(Math.Max((4.5 + 1 * (level - 12)) / 1.5 * AccGrade[rank], 0), 0),
                20 => Round(Math.Max((4 + 1.5 * (level - 12)) / 1.5 * AccGrade[rank], 0), 0),
                40 or 41 => Shield[rank],
                _ => 0,
            },
            0x1b => Weapon(luaIndex, slot, level, random, rank, itemLevel, -1),
            0x1c => Weapon(luaIndex, slot, level, random, rank, itemLevel, 1),
            _ => 0,
        });
    }

    static readonly double[] ItemGrade = { 0, 0.9, 0.98, 1.06, 1.14, 1.21, 1.4 };       // weaponGradeCoefficient[1], [2], armorConstantGradeCoefficient[1]
    static readonly double[] ItemGrade2 = { 0, 1, 1.1, 1.2, 1.3, 1.45, 1.6 };           // armorConstantGradeCoefficient[2]
    static readonly double[] AccGrade = { 0, 1, 1.1, 1.2, 1.3, 1.4, 1.4 };              // accConstantGradeCoefficient
    static readonly double[] BookGrade = { 0, 0.925, 1.0175, 1.11, 1.2025, 1.2825, 1.2825 };    // weaponGradeDoombookMAPCorrection
    static readonly double[] HpGrade = { 0, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8 };             // weaponGradeHPCorrection
    static readonly int[] OneHandCap = { 0, 6, 7, 8, 9, 10, 10 };                       // weaponCapSlotGradeValue[1]; [2] is twice this
    static readonly int[] Shield = { 0, 2, 4, 7, 9, 12, 12 };

    /// <summary>weaponGradeAddwap&lt;level&gt;NA by the item's level band (below 60, 70, 80, 90, from 90 on), of the rarities 4 to 6.</summary>
    static readonly double[][] AddAttack =
    {
        new[] { 0.9828, 1.4215, 1.7975 }, new[] { 2.0159, 2.2145, 2.4356 }, new[] { 3.1675, 3.0833, 3.1261 }, new[] { 4.76, 4.2835, 4.0804 },
        new[] { 6.9602, 5.9416, 5.399 },
    };

    /// <summary>str, dex, int or luk: of an item for its job the whole, of one for every job a part, by the item's level.</summary>
    static double Main(int slot, int job, int itemLevel, bool own)
    {
        if (!own && job != 0) return 0;
        double all = slot == 22 ? 1.8 : 1;                                              // an overall counts for the two pieces
        if (itemLevel < 51) return Round(all * (itemLevel - 20) / (own ? 3 : 6), 0);
        double v = 2.0 * itemLevel - 90;
        return Round(slot == 22 ? all * v / (own ? 2 : 6) : own ? v : v / 3, 0);
    }

    static double Hp(int slot, double level, int rank, int itemLevel)
    {
        if (slot is 12 or 18 or 19 or 20 or 21)
        {
            if (level <= 50) return 0;
            if (rank < 4) return Round((level - 50) / 2 * 13, 0);
            double from = itemLevel < 60 ? 50 : 53 + (level / 10 - 6) * 6;
            return Round((rank == 4 ? 360 : rank == 5 ? 600 : 757.44) * 0.6 * Math.Pow(1 + 0.06, level - from), 0);
        }
        bool twoHands = slot is > 49 and < 60;
        if (!twoHands && slot is not (> 30 and < 40)) return 0;
        if (level <= 5) return twoHands ? 2 : 1;
        if (!Weapons.TryGetValue(slot, out var w)) return 0;
        double less = 6.56 * HpGrade[rank] * w.Hp;
        return Round(1.2884 * level - (twoHands ? less * 2 : less), 0);
    }

    static double SpellBook(double level, int rank)
    {
        if (level < 58) return Round(Round(0.5502 * level + 0.1806, 0) * BookGrade[rank], 0);
        return Round((0.2751 * (level % 2 == 1 ? level - 1 : level) + 16.136) * BookGrade[rank], 0);
    }

    /// <summary>The second formula's weaponSlotDeviation is twice the first's for every weapon.</summary>
    static double Weapon(uint luaIndex, int slot, double level, int random, int rank, int itemLevel, int side)
    {
        if (luaIndex > 2 || !Weapons.TryGetValue(slot, out var w)) return 0;
        double at = Round(AttackAt(level) * w.Slot / w.Speed, 1), deviation = w.Deviation * luaIndex, spread = 1 + side * deviation, add = 0;
        if (itemLevel > 49 && rank > 3)
        {
            double Middle(int grade) => (Round(at * ItemGrade[grade] * (1 - deviation), 0) + Round(at * ItemGrade[grade] * (1 + deviation), 0)) / 2;
            var by = AddAttack[LevelBand(itemLevel)];
            add = Math.Max(Round(Middle(rank) * by[rank - 4] + Middle(4) * by[0] * (rank - 4), 0), 0);
        }
        double value = at * ItemGrade[rank] * spread;
        if (itemLevel < 60) return Round(value, 0) + add;
        if (itemLevel >= 70 && random > 0) return Round(value * (random / 100.0), 0) + Round(add * spread * (random / 100.0), 0);
        return Round(value, 0) + Round(add * spread, 0);
    }

    static double Defense(uint luaIndex, int slot, int job, double level, int random, int rank, int itemLevel)
    {
        if (luaIndex > 2 || !ArmorSlot.TryGetValue(slot, out double slotFactor) || !ArmorJob.TryGetValue(slot == 21 ? 0 : job, out double jobFactor)) return 0;
        var grades = luaIndex == 1 ? ItemGrade : ItemGrade2;
        double at = DefenseAt(level) * slotFactor * jobFactor, add = 0;
        if (itemLevel > 49 && rank > 3)
        {
            var by = AddDefense[LevelBand(itemLevel)];
            add = Math.Max(Round(Round(at * grades[rank], 0) * by[rank - 4] + Round(at * grades[4], 0) * by[0] * (rank - 4), 0), 0);
        }
        if (slot != 21 && itemLevel >= 70 && random > 0)
            return Round(at * grades[rank] * (random / 100.0), 0) + Round(add * (random / 100.0), 0);
        return Round(at * grades[rank], 0) + add;
    }
}
