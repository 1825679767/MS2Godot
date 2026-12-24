using System.Text;
using Ms2.Quest;

namespace Ms2.Ui.Items;

/// <summary>
/// The GMS2 client's option rows, for a record with nine option groups (<see cref="ItemOptionReader.IsGlobal"/>). A KMS record never
/// comes here. The original: astooltip.cpp of the global version, GMS2_64 @0x14052c0f0 and @0x14052c450 (one row), @0x14052c7b0 and
/// @0x14052cc90 (a pet's), the "itemStatus" and pet window texts, @0x140535c30 on (the comparison) and @0x140b5c420 (the sums).
/// </summary>
public sealed partial class ItemTooltip
{
    /// <summary>The record is read by the GMS2 rules.</summary>
    static bool GlobalRecord(Ms2.Net.Packets.EquipItem rec) => ItemOptionReader.IsGlobal(rec?.Options);

    /// <summary>
    /// The text of one option of a stat (or, with <paramref name="stat"/> -1, of a special ability). GMS2 (FUN_140631600 / FUN_140631830 of the
    /// global version): the rate in percent in the rate text, else the value in the value text, "" for an option with neither. KMS:
    /// <see cref="StatValue"/> / <see cref="SpecialValue"/>.
    /// </summary>
    internal string OptionText(int stat, int special, OptionValue v, ItemData data)
    {
        if (!v.Global) return stat != -1 ? StatValue(stat, v.Value) : SpecialValue(special, v.Value, data);
        if (!v.IsSet) return "";
        var o = Tables.ItemOptions;
        if (stat == -1 && Skills.SkillTierOptionTable.IsTierAbility(special)) return SkillTierText(special, (int)v.TextValue, data, v.HasRate);
        string text = v.HasRate ? stat != -1 ? o.StatRateText(stat) : o.SpecialRateText(special)
            : stat != -1 ? o.StatFlatText(stat) : o.SpecialFlatText(special);
        return v.HasRate ? ClientFormat.Format(text, v.Rate * 100.0f) : ClientFormat.Format(text, v.Value);
    }

    /// <summary>The option is at the top of its roll range. The client asks for less than a millionth between the two floats; here a
    /// rate has half a shown digit, so 0.012 * 100 counts as the table's 1.2, and a value next to nothing: 7 is not the top of a range
    /// that ends at 7.04. An option without a range has no top.</summary>
    bool AtRangeTop(Item item, int stat, int special, OptionValue v) =>
        IsTop(Tables.ItemOptions.Gms2RollRange(item.Data, item.Rarity, stat, special).Max, v);

    static bool IsTop(float max, OptionValue v) => max > 0 && MathF.Abs(max - v.TextValue) < (v.HasRate ? 0.05f : 0.001f);

    /// <summary>One option in its row (FormatRandomOptionValue / FormatRandomSpecialOptionValue), by the record's rules.</summary>
    string OptionRow(Item item, int group, int stat, int special, OptionValue v, string text)
    {
        if (!v.Global) return RandomOptionRow(item, group, stat, special, v.Value, text);
        if (group >= ItemOptionReader.Merge) return StatusRow(ClientFormat.Format(Label(true, group, item), text));
        if (group != ItemOptionReader.Random) return StatusRow(text);
        if (AtRangeTop(item, stat, special, v))
            return ClientFormat.Format(Common("s_tooltip_itemoption_stat_row_best"), ClientFormat.Format(Common("s_word_stat_max"), text));
        return Tables.ItemOptions.Gms2HighRoll(item.Data, item.Rarity, stat, special, v.Amount)
            ? ClientFormat.Format(Common("s_tooltip_itemoption_stat_row_best"), text) : StatusRow(text);
    }

    /// <summary>GetOptionKindLabel: the text a group's rows are set in (<see cref="ItemOptionReader.LabelKey"/>).</summary>
    string Label(bool global, int group, Item item)
    {
        string key = ItemOptionReader.LabelKey(global, group, item.Data.IsPetItem);
        return key.Length == 0 ? "" : Common(key);
    }

    /// <summary>
    /// A group's options in the order the GMS2 client shows them: the map order, a pet's random ones in the order of the pet variation
    /// table (<see cref="ItemOptionTables.Gms2PetOrder"/>). The client keys those by their place and so drops all but one of the options the
    /// table has no row for; here they all follow at the end.
    /// </summary>
    IEnumerable<(int Stat, int Special, OptionValue Value)> ShownOptions(Item item, Ms2.Net.Packets.ItemOptions options, int group)
    {
        var rows = ItemOptionReader.Group(options, group);
        return item.Data.IsPetItem && group == ItemOptionReader.Random
            ? rows.OrderBy(r => Tables.ItemOptions.Gms2PetOrder(r.Stat, r.Special, r.Value)) : rows;
    }

    /// <summary>
    /// <see cref="OptionDescription"/> of a nine group record. The constant and the static group share one block, with the static label; the main
    /// row's stat (<see cref="ItemData.HasStat"/>) is left out of the constant group, and its static row comes first. The additional effects
    /// are rows of the same block. Then the random and the title block; the merge steps are the tooltip's "itemMerge" instead.
    /// Not here: the pet talents' level lock, which the client leaves out with its feature 0x102 (PetEvolution01, on in the data).
    /// </summary>
    string GlobalOptionDescription(Item item, Ms2.Net.Packets.ItemOptions options, bool status)
    {
        var d = item.Data;
        var petRow = d.IsPetItem ? Tables.Pets.Find((uint)d.PetId) : null;
        var blocks = new StringBuilder[ItemOptionReader.Merge];
        for (int i = 0; i < blocks.Length; i++) blocks[i] = new StringBuilder();
        for (int group = 0; group < blocks.Length; group++)
        {
            var block = blocks[Math.Max(group, ItemOptionReader.Static)];
            foreach (var (stat, special, v) in ShownOptions(item, options, group))
            {
                bool main = stat != -1 && d.HasStat(stat);
                if (group == ItemOptionReader.Constant && main) continue;
                if (group == ItemOptionReader.Constant && petRow != null) { PetConstantRow(block, item, stat, special, v, petRow.ConstantOptionFactor); continue; }
                string row = OptionRow(item, group, stat, special, v, OptionText(stat, special, v, d));
                if (group == ItemOptionReader.Static && main) block.Insert(0, row);
                else block.Append(row);
            }
        }
        if (status)
        {
            if (d.IsPetItem && (Flags & 0x10000) != 0) blocks[ItemOptionReader.Random].Append(StatusRow(CommonF("s_pet_item_option_count", 1)));
            foreach (var name in VisibleAdditionalEffectNames(d)) blocks[ItemOptionReader.Static].Append(StatusRow(name));
        }
        string separator = Common("s_tooltip_itemoption_kinds_space");
        var text = new StringBuilder();
        for (int group = 0; group < blocks.Length; group++)
        {
            if (blocks[group].Length == 0) continue;
            if (text.Length != 0) text.Append(separator);
            text.Append(ClientFormat.Format(Label(true, group, item), blocks[group].ToString()));
        }
        return text.ToString();
    }

    /// <summary>What a pet's constant option grows by per pet level on the GMS2 client: the option times the pet row's constantOptionFactor,
    /// rounded down (@0x14054a0b8, @0x14054a23d, @0x14054acae). A rate and a special ability are multiplied in single precision, a stat's whole
    /// number in double.</summary>
    internal static float PetStep(OptionValue v, bool stat, float factor)
    {
        if (stat && !v.HasRate) return (long)((double)v.Value * factor + 0.000001);
        float product = v.Amount * factor;
        return MathF.Floor((float)(product + 0.000001));
    }

    /// <summary>A pet's constant option: it grows by <see cref="PetStep"/> per pet level, and a second line has the base, the most and the
    /// step, for a rate as percentages. (For a special ability's value the client writes its rate as the base, which is 0; here it is the value.)</summary>
    void PetConstantRow(StringBuilder into, Item item, int stat, int special, OptionValue v, float factor)
    {
        if (!v.IsSet) return;
        int levels = (item.Record?.PetLevel ?? 0) - 1, all = (int)Tables.PetMaxLevel - 1;
        float step = PetStep(v, stat != -1, factor), max = v.Amount + step * all, shown = v.Amount + step * levels;
        string text = OptionText(stat, special, v.HasRate ? v with { Rate = shown } : v with { Value = (int)shown }, item.Data);
        string Number(float n) => v.HasRate ? RatePercent(n) : stat != -1 ? IntText((int)n) : ClientFormat.Format("{0:0.1f}", n);
        into.Append(OptionRow(item, ItemOptionReader.Constant, stat, special, v, text));
        into.Append(ClientFormat.Format(Common("s_tooltip_itemoption_stat_row_pet_constant_desc"), Number(v.Amount), Number(max), Number(step)));
    }

    /// <summary>What an item counts for: each stat's and each special ability's value and rate.</summary>
    sealed class GlobalSum
    {
        /// <summary>The GMS2 client's special abilities are 1 to 0xb3 (KMS has more).</summary>
        public const int Specials = 0xb4;
        public readonly long[] Stat = new long[0x23], Special = new long[Specials];
        public readonly float[] StatRate = new float[0x23], SpecialRate = new float[Specials];

        public void Add(int stat, int special, long value, float rate)
        {
            if (stat != -1 ? (uint)stat >= 0x23 : special is < 1 or >= Specials) return;
            if (stat != -1) { Stat[stat] += value; StatRate[stat] += rate; }
            else { Special[special] += value; SpecialRate[special] += rate; }
        }
    }

    /// <summary>The value and the rate of an option; one of a record without rates holds a rate option in thousandths.</summary>
    (long Value, float Rate) Split(int stat, int special, OptionValue v)
    {
        if (v.Global) return (v.Value, v.Rate);
        bool rate = stat != -1 ? Tables.ItemOptions.IsStatRate(stat) : Tables.ItemOptions.IsSpecialRate(special);
        return rate ? (0, v.Value / 1000.0f) : (v.Value, 0);
    }

    /// <summary>The blocks an item is compared by. On the GMS2 client a made item (a preview, a shop row) has its options here too.</summary>
    Ms2.Net.Packets.EquipItem StatusOf(Item item) => item.Data.IsGms2File ? RecordOf(item) : item.Record;

    /// <summary>
    /// The sums of the GMS2 comparison (GMS2_64 @0x140b5c420): per item the options of every counting group, values to values and rates to rates, with
    /// the enchant's and the limit break's. The attack and stat 0x14 instead grow by the enchant's and the limit break's rate, whose flat values
    /// do not count. Then the sockets' gems. The limit break's special abilities count as on KMS.
    /// </summary>
    GlobalSum SumGlobal(List<Item> items)
    {
        var sum = new GlobalSum();
        foreach (var it in items)
        {
            var rec = StatusOf(it);
            if (rec == null) continue;
            var one = new GlobalSum();
            for (int group = 0; group < rec.Options.Stat.Length; group++)
            {
                if (!ItemOptionReader.Counts(rec.Options, group)) continue;
                foreach (var (stat, special, v) in ItemOptionReader.Group(rec.Options, group))
                {
                    var (value, rate) = Split(stat, special, v);
                    one.Add(stat, special, value, rate);
                }
            }
            foreach (int stat in rec.Enchant.Options.Keys.Union(rec.LimitBreak.Stat.Keys))
            {
                if ((uint)stat >= 0x23) continue;
                OptionValue enchant = ItemOptionReader.Enchant(rec, stat), limit = ItemOptionReader.LimitBreak(rec, stat);
                if (IsRatioStat(stat)) one.Stat[stat] = (long)((float)one.Stat[stat] * (limit.Rate + enchant.Rate + 1.0f));
                else one.Add(stat, 0, enchant.Value + limit.Value, enchant.Rate + limit.Rate);
            }
            foreach (int special in rec.LimitBreak.Special.Keys)
            {
                var v = ItemOptionReader.LimitBreakSpecial(rec, special);
                one.Add(-1, special, v.Value, v.Rate);
            }
            for (int s = 0; s < 0x23; s++) sum.Add(s, 0, one.Stat[s], one.StatRate[s]);
            for (int s = 1; s < GlobalSum.Specials; s++) sum.Add(-1, s, one.Special[s], one.SpecialRate[s]);
            foreach (var gem in SocketGems(rec.Socket))
                foreach (var (stat, special, v) in Tables.ItemOptions.ConstantOptionValues(gem, gem.Rank))
                {
                    var (value, rate) = Split(stat, special, v);
                    sum.Add(stat, special, value, rate);
                }
        }
        return sum;
    }

    /// <summary>
    /// The rows of the GMS2 comparison (@0x1405368bf on): a stat, then a special ability, has a row for its rate change and one for its value
    /// change. The attack is one stat, the mean of the minimum and the maximum. The rates are compared in tenths of a percent, each side rounded
    /// half up; the attack's mean keeps its half tenth.
    /// </summary>
    void GlobalCompareRows(Item item, List<Item> replaced, List<object> rows)
    {
        GlobalSum now = SumGlobal(new List<Item> { item }), old = SumGlobal(replaced);
        static int Tenths(float a, float b) => (int)(a * 1000.0f + 0.5f) - (int)(b * 1000.0f + 0.5f);
        void Rows(string name, float rate, long value)
        {
            if (rate != 0) rows.Add(CompareRow(name, "statRate", RatePercent(Math.Abs(rate) * 0.001f), rate > 0));
            if (value != 0) rows.Add(CompareRow(name, "statValue", IntText((int)Math.Abs(value)), value > 0));
        }
        foreach (int s in CompareStatOrderGms2)
        {
            float rate = Tenths(now.StatRate[s], old.StatRate[s]);
            long value = now.Stat[s] - old.Stat[s];
            if (s == 0x1c)
            {
                rate = (rate + Tenths(now.StatRate[0x1b], old.StatRate[0x1b])) * 0.5f;
                value = (long)((value + now.Stat[0x1b] - old.Stat[0x1b]) * 0.5f);
            }
            Rows(Tables.StatName(s), rate, value);
        }
        for (int s = 1; s < GlobalSum.Specials; s++)
        {
            string name = Tables.SpecialAbilityName(s);
            if (!string.IsNullOrEmpty(name)) Rows(name, Tenths(now.SpecialRate[s], old.SpecialRate[s]), now.Special[s] - old.Special[s]);
        }
    }
}
