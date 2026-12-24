using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// The static and the random options the GMS2 client gives an item it makes itself (CItemStatus::GenerateOptions, GMS2_64 @0x1403a1220 ->
/// CItemOptionTable::CreateOption @0x140389310 -> CItemOptionData::Option::MakeRandom @0x14037ef10), all from one Unk_Random. An item's
/// make type picks the source of a group (MakeOptionContext::SelectBuilder @0x1403860e0): 2 the formulas of its option pick row, 1 the first
/// column of its slots' variation table, 0 the option row with its spread.
/// </summary>
public sealed partial class ItemOptionTables
{
    /// <summary>What an option may roll: the least value and rate (a fraction) and what a roll adds to each at most, or, with
    /// <paramref name="Fixed"/>, just the least.</summary>
    readonly record struct MadeRow(int Stat, int Special, int Value, int ValueSpread, float Rate, float RateSpread, bool Fixed = false, int HiddenAdd = 0, int HiddenFactor = 0);

    // The options of the last made items: a shop's or a box's rows are hovered again and again, and the same item, grade and seed always
    // give the same. Shared by the tooltips, so behind a lock; emptied when full.
    readonly Dictionary<(int Id, int Rank, int Seed), List<(int Group, int Stat, int Special, OptionValue Value)>> gms2Made = new();
    const int MadeKept = 256;

    /// <summary>
    /// The options of an item the client makes by its id (CItem::FUN_14052b130 -> CItemStatus::GenerateOptions -> CItemOptionTable::CreateOption,
    /// itemoptiondata_3.cpp:342): the constant options in group 0 and the roll of <see cref="Item.MadeSeed"/> in group 2. A GMS2 item's have the
    /// GMS2 shape and the static group (1) too (GMS2_64 @0x1403a1220). A new record each time.
    /// </summary>
    public Ms2.Net.Packets.ItemOptions MadeOptions(Item item)
    {
        var d = item.Data;
        if (d.IsGms2File)
        {
            var global = Ms2.Net.Packets.ItemOptions.ForGms2();
            foreach (var (group, stat, special, v) in Gms2AllOptions(d, item.Rarity, item.MadeSeed)) ItemOptionReader.Put(global, group, stat, special, v);
            return global;
        }
        var made = new Ms2.Net.Packets.ItemOptions();
        foreach (var (stat, special, v) in ConstantOptionValues(d, item.Rarity)) ItemOptionReader.Put(made, ItemOptionReader.Constant, stat, special, v);
        var (rStat, rSpecial) = RollRandomOptions(d, item.Rarity, item.MadeSeed);
        foreach (var (k, v) in rStat) ItemOptionReader.Set(made, ItemOptionReader.Random, k, 0, v, IsStatRate(k));
        foreach (var (k, v) in rSpecial) ItemOptionReader.Set(made, ItemOptionReader.Random, -1, k, v, IsSpecialRate(k));
        return made;
    }

    /// <summary>All the options of a made GMS2 item, group by group (CItemOptionTable::CreateOption): <see cref="ConstantOptionValues"/>, then
    /// <see cref="Gms2MadeOptions"/>. The list is kept: do not change it.</summary>
    internal List<(int Group, int Stat, int Special, OptionValue Value)> Gms2AllOptions(ItemData d, int rank, int seed)
    {
        var key = (d.Id, rank, seed);
        lock (gms2Made)
            if (gms2Made.TryGetValue(key, out var kept)) return kept;
        var all = new List<(int, int, int, OptionValue)>();
        foreach (var (stat, special, v) in ConstantOptionValues(d, rank)) all.Add((ItemOptionReader.Constant, stat, special, v));
        all.AddRange(Gms2MadeOptions(d, rank, seed));
        lock (gms2Made)
        {
            if (gms2Made.Count >= MadeKept) gms2Made.Clear();
            gms2Made[key] = all;
        }
        return all;
    }

    /// <summary>The options of the static and the random group (the option record's groups 1 and 2) of a made GMS2 item, each group's stats
    /// first, in the client's map order. The constant group is <see cref="ConstantOptionValues"/>; the client uses no random number for it.</summary>
    public List<(int Group, int Stat, int Special, OptionValue Value)> Gms2MadeOptions(ItemData d, int rank, int seed = 0)
    {
        var made = new List<(int, int, int, OptionValue)>();
        if (d is not { IsGms2File: true }) return made;
        var rng = DropRandom.Seeded(seed);
        var (rows, count) = Gms2StaticGroup(d, rank);
        Make(ItemOptionReader.Static, rows, count, ref rng);
        (rows, count) = Gms2RandomGroup(d, rank);
        Make(ItemOptionReader.Random, rows, count, ref rng);
        return made;

        void Make(int group, List<MadeRow> from, int most, ref DropRandom rng)
        {
            if (from == null) return;
            var stats = new Dictionary<int, OptionValue>();
            var specials = new Dictionary<int, OptionValue>();
            MakeGms2Group(from, most, armor: group == ItemOptionReader.Random && d.VariationTable == "armor", stats, specials, ref rng);
            foreach (int s in ItemTooltip.AtlMapOrder(stats.Keys)) made.Add((group, s, 0, stats[s]));
            foreach (int s in ItemTooltip.AtlMapOrder(specials.Keys)) made.Add((group, -1, s, specials[s]));
        }
    }

    /// <summary>One of the three kinds of option files has a row of the code and grade. The client keeps them all in one table, so a group without
    /// options of its own still takes its number for the count (CItemOptionTable::MakeGroup, GMS2_64 @0x14038d490).</summary>
    bool HasGms2Row(int code, int grade) =>
        StaticPicksOf().ContainsKey(StaticKey(code, grade)) || (Randoms().TryGetValue(code, out var random) && random.Grades?.ContainsKey(grade) == true)
        || (Constants().TryGetValue(code, out var constant) && constant.Exists(c => c.Grade == grade));

    /// <summary>The rows of an item's static group and how many it gets; null without a row of just this grade.</summary>
    (List<MadeRow> Rows, int Count) Gms2StaticGroup(ItemData d, int rank)
    {
        if (d.StaticMakeType == 2)
        {
            if (StaticFormulas(d.OptionId, rank) is not { } formulas) return default;
            var of = ItemOptionConstantFormula.Of(d);
            var made = new List<MadeRow>(formulas.Count);
            foreach (var (stat, rate) in formulas)
            {
                if (rate)
                {
                    var (low, high) = Gms2StaticFormula.RateRange(stat, of, d.OptionRandom);
                    made.Add(new MadeRow(stat, 0, 0, 0, low, high - low));
                }
                else
                {
                    var (low, high) = Gms2StaticFormula.Range(stat, of, d.OptionRandom, rank, (ushort)d.LevelLimit);
                    made.Add(new MadeRow(stat, 0, (int)low, (int)(high - low), 0, 0));
                }
            }
            return (made, made.Count);                  // Option::GetPickRange: the group of a pick row has every row
        }
        // no static group of the data has make type 1
        if (d.StaticMakeType != 0 || d.StaticId == 0) return default;
        if (!StaticRows().TryGetValue(StaticKey(d.StaticId, rank), out var rows))
            return HasGms2Row(d.StaticId, rank) ? (new(), 0) : default;
        var list = new List<MadeRow>(rows.Count);
        foreach (var r in rows)
            list.Add(new MadeRow(r.Stat, r.Special, r.Value, r.ValueSpread, r.Rate / 1000.0f, r.RateSpread / 1000.0f, HiddenAdd: r.HiddenAdd, HiddenFactor: r.HiddenFactor));
        return (list, StaticPickCount(d, rank));
    }

    /// <summary>The rows of an item's random group and how many it gets; null without a row of just this grade. No item of the data has
    /// make type 2 here, and no option pick row has a random part.</summary>
    (List<MadeRow> Rows, int Count) Gms2RandomGroup(ItemData d, int rank)
    {
        if (d.RandomMakeType is not (0 or 1) || !TryGetRandom(d, rank, out var r) || r.Grades == null || !r.Grades.TryGetValue(rank, out var grade)) return default;
        var list = new List<MadeRow>(grade.Values.Count);
        var table = d.RandomMakeType == 1 ? Gms2Variations(d.VariationTable) : null;
        foreach (var v in grade.Values)
        {
            if (table != null)
            {
                // BuildExtraTableOption::Build (@0x140384410, @0x140384660): column 0 for every item, times the row's multiply_factor
                string name = v.Stat != -1 ? StatOptionName(v.Stat) : SpecialOption(v.Special);
                list.Add(new MadeRow(v.Stat, v.Special, (int)First(name + "Value"), 0, First(name + "Rate"), 0, Fixed: true));
                continue;
            }
            bool rate = IsRate(v);
            int spread = SpreadOf(v, rate);
            list.Add(rate ? new MadeRow(v.Stat, v.Special, 0, 0, v.Min / 1000.0f, spread / 1000.0f) : new MadeRow(v.Stat, v.Special, v.Min, spread, 0, 0));
        }
        return (list, r.PickByGrade.GetValueOrDefault(rank));

        float First(string name) => table.TryGetValue(name, out var row) ? (float)row[0] * (float)grade.Factor : 0;
    }

    /// <summary>
    /// Option::PickRows (GMS2_64 @0x14037fdf0) and BuildOption::BuildRow (@0x140381770): one number for the count (the least and the most are
    /// equal in all the data), one row of the exclusive armor options and one of the special abilities for the whole of their kind, then
    /// <paramref name="count"/> rows by weight (itemOptionProbability.xml is not in the data, so each row's weight is 1), each rolled in turn.
    /// Fewer rows than the count make nothing.
    /// </summary>
    void MakeGms2Group(List<MadeRow> rows, int count, bool armor, Dictionary<int, OptionValue> stats, Dictionary<int, OptionValue> specials, ref DropRandom rng)
    {
        // the pickers hold the rows' places
        var picker = new WeightedPicker<int>();
        var pickerArmor = new WeightedPicker<int>();
        var pickerSpecial = new WeightedPicker<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (armor && IsExclusive(r)) pickerArmor.Register(1, i);
            else if (r.Stat == -1 && SpecialAbilityGroup.Contains(r.Special)) pickerSpecial.Register(1, i);
            else picker.Register(1, i);
        }
        rng.Next();
        if (count <= 0) return;
        if (pickerArmor.IsValid && pickerArmor.Pick(ref rng, out var one)) picker.Register(pickerArmor.Total, one);
        if (pickerSpecial.IsValid && pickerSpecial.Pick(ref rng, out one)) picker.Register(pickerSpecial.Total, one);
        var picked = new List<int>(count);
        if (!picker.PickN(picked, count, ref rng)) return;
        bool exclusive = false, ability = false;        // the group has an exclusive option, a special ability
        foreach (int at in picked)
        {
            var r = rows[at];
            bool isAbility = r.Stat == -1 && SpecialAbilityGroup.Contains(r.Special), isExclusive = armor && IsExclusive(r);
            if ((isExclusive && exclusive) || (isAbility && ability)) continue;
            float rate = r.Fixed ? r.Rate : r.Rate > 0 || r.RateSpread > 0 ? RandomFraction(ref rng) * r.RateSpread + r.Rate : 0;
            long value = r.Fixed ? r.Value : r.Value > 0 || r.ValueSpread > 0 ? r.Value + rng.Next() % (uint)(r.ValueSpread + 1) : 0;
            // a stat has its rate or, without one, its value; a special ability has both
            var v = new OptionValue(r.Stat != -1 && rate > 1.1920929e-7f ? 0 : (int)AddHidden(r.Stat, value, r.HiddenAdd, r.HiddenFactor), rate, true);
            if (!v.IsSet) continue;
            if (r.Stat != -1) stats[r.Stat] = v; else specials[r.Special] = v;
            exclusive |= isExclusive;
            ability |= isAbility;
        }

        bool IsExclusive(in MadeRow r) => IsExclusiveOptionName(r.Stat != -1 ? StatOptionName(r.Stat) : SpecialOption(r.Special));
    }

    /// <summary>FUN_1407680d0 (GMS2_64 @0x1407680d0): a fraction from 0 to under 1 out of the low 23 bits of the next number.</summary>
    static float RandomFraction(ref DropRandom rng) => BitConverter.UInt32BitsToSingle((rng.Next() & 0x7fffff) | 0x3f800000) - 1.0f;
}
