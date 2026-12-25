using Ms2.Net.Packets;

namespace Ms2.Ui.Items;

/// <summary>
/// One option of an item. A KMS record has one int per option, which for a rate option is the rate in thousandths. A GMS2 record
/// has a value and a rate beside each other (StatOption / SpecialOption: HasValue, HasRate); the rate is a fraction, 0.012 for 1.2 %.
/// </summary>
public readonly record struct OptionValue(int Value, float Rate, bool Global)
{
    /// <summary>BaseOption::HasRate: the rate is not 0. On the GMS2 client (StatOption::HasRate, GMS2_64 @0x1402391d0) it is above 0.</summary>
    public bool HasRate => Global ? Rate > 1.1920929e-7f : MathF.Abs(Rate) >= 1e-6f;
    /// <summary>The option counts. On the GMS2 client a value below 0 does not (StatOption::HasValue, GMS2_64 @0x1402391c0).</summary>
    public bool IsSet => (Global ? Value > 0 : Value != 0) || HasRate;
    /// <summary>GetTextValue: what the option's text shows, the rate in percent, else the value.</summary>
    public float TextValue => HasRate ? Rate * 100.0f : Value;
    /// <summary>GetAmount: the rate, else the value.</summary>
    public float Amount => HasRate ? Rate : Value;
    /// <summary>The option as our tables and the KMS records count it: a rate in thousandths, else the value.</summary>
    public int Units => HasRate ? (int)MathF.Round(Rate * 1000.0f) : Value;
}

/// <summary>
/// The one place that reads and writes the options of an item record (<see cref="ItemOptions"/>, <see cref="ItemEnchant"/>,
/// <see cref="ItemLimitBreak"/>): the tooltip, its comparison, the attribute windows, the merge, the pet evolution and the worn
/// equipment's sums all go through it, so none of them can drop a rate or a group.
/// <para>The groups: 0 constant, 1 static, 2 random, 3 title, 4 the merge step; a GMS2 record has five merge steps (4-8).</para>
/// </summary>
public static class ItemOptionReader
{
    public const int Constant = 0, Static = 1, Random = 2, Title = 3, Merge = 4;

    /// <summary>A GMS2 record: nine groups with rates of their own.</summary>
    public static bool IsGlobal(ItemOptions o) => o != null && o.Stat.Length > 5;

    /// <summary>Feature 0xcc, "EnchantReformation01" (0xe1 in the global client).</summary>
    public const int EnchantReformation = 0xcc;
    /// <summary>
    /// The enchant broke the item, so its level does not count until it is restored (CItemEnchantInfo::FUN_14058c8a0): in the global client
    /// (@0x140360840) without <see cref="EnchantReformation"/> an item whose enchant history has an item id, in the Korean one (@0x14058c8a0) never.
    /// </summary>
    public static bool IsDamaged(EquipItem rec, UiModel model) => MayBeDamaged(rec) && !model.IsFeatureEnabled(EnchantReformation);
    /// <inheritdoc cref="IsDamaged(EquipItem, UiModel)"/>
    public static bool IsDamaged(EquipItem rec, Func<int, bool> featureOn) => MayBeDamaged(rec) && !featureOn(EnchantReformation);
    static bool MayBeDamaged(EquipItem rec) => rec?.Enchant is { HistoryItemId: not 0 } && IsGlobal(rec.Options);

    /// <summary>The option of a stat in a group; null when the group has none.</summary>
    public static OptionValue? Stat(ItemOptions o, int group, int stat) => o == null ? null : Read(o.Stat, o.StatRate, group, stat, IsGlobal(o));
    /// <summary>The option of a special ability in a group; null when the group has none.</summary>
    public static OptionValue? Special(ItemOptions o, int group, int special) => o == null ? null : Read(o.Special, o.SpecialRate, group, special, IsGlobal(o));
    /// <summary>The option of a stat (or, with <paramref name="stat"/> -1, of a special ability).</summary>
    public static OptionValue? Of(ItemOptions o, int group, int stat, int special) => stat != -1 ? Stat(o, group, stat) : Special(o, group, special);

    static OptionValue? Read(Dictionary<int, int>[] values, Dictionary<int, float>[] rates, int group, int id, bool global)
    {
        if ((uint)group >= (uint)values.Length || !values[group].TryGetValue(id, out int v)) return null;
        return new(v, group < rates.Length && rates[group].TryGetValue(id, out float r) ? r : 0f, global);
    }

    /// <summary>A group's options in the client's map order (<see cref="ItemTooltip.AtlMapOrder"/>), the stats first; a stat has
    /// special 0, a special ability stat -1.</summary>
    public static IEnumerable<(int Stat, int Special, OptionValue Value)> Group(ItemOptions o, int group)
    {
        if (o == null || (uint)group >= (uint)o.Stat.Length) yield break;
        foreach (int s in ItemTooltip.AtlMapOrder(o.Stat[group].Keys)) yield return (s, 0, Stat(o, group, s).Value);
        foreach (int s in ItemTooltip.AtlMapOrder(o.Special[group].Keys)) yield return (-1, s, Special(o, group, s).Value);
    }

    /// <summary>The group has an option.</summary>
    public static bool Any(ItemOptions o, int group) => o != null && (uint)group < (uint)o.Stat.Length && (o.Stat[group].Count > 0 || o.Special[group].Count > 0);

    /// <summary>The merge steps' groups of a record: 4, and on GMS2 up to 8.</summary>
    public static IEnumerable<int> MergeGroups(ItemOptions o) => Enumerable.Range(Merge, Math.Max(0, (o?.Stat.Length ?? 0) - Merge));

    /// <summary>The groups that count into an item's stats: all, but on GMS2 the title group only when the record says so
    /// (<see cref="ItemOptions.TitleActive"/>).</summary>
    public static bool Counts(ItemOptions o, int group) => group != Title || !IsGlobal(o) || o.TitleActive;

    /// <summary>The enchant's option of a stat, and the limit break's of a stat and of a special ability.</summary>
    public static OptionValue Enchant(EquipItem rec, int stat) =>
        Read(rec?.Enchant?.Options, rec?.Enchant?.OptionRates, stat, IsGlobal(rec?.Options));
    /// <inheritdoc cref="Enchant"/>
    public static OptionValue LimitBreak(EquipItem rec, int stat) =>
        Read(rec?.LimitBreak?.Stat, rec?.LimitBreak?.StatRate, stat, IsGlobal(rec?.Options));
    /// <inheritdoc cref="Enchant"/>
    public static OptionValue LimitBreakSpecial(EquipItem rec, int special) =>
        Read(rec?.LimitBreak?.Special, rec?.LimitBreak?.SpecialRate, special, IsGlobal(rec?.Options));

    static OptionValue Read(Dictionary<int, int> values, Dictionary<int, float> rates, int id, bool global) =>
        new(values != null && values.TryGetValue(id, out int v) ? v : 0, rates != null && rates.TryGetValue(id, out float r) ? r : 0f, global);

    /// <summary>Sets an option given as our tables count it (<see cref="OptionValue.Units"/>): on a GMS2 record a rate option
    /// (<paramref name="rate"/>) becomes a rate, else the number is stored as it is.</summary>
    public static void Set(ItemOptions o, int group, int stat, int special, int units, bool rate)
    {
        bool asRate = rate && IsGlobal(o);
        (stat != -1 ? o.Stat : o.Special)[group][stat != -1 ? stat : special] = asRate ? 0 : units;
        if (IsGlobal(o)) (stat != -1 ? o.StatRate : o.SpecialRate)[group][stat != -1 ? stat : special] = asRate ? units / 1000.0f : 0f;
    }

    /// <summary>CItemOption::CopyGroup2From (@0x1405cc480) and its like: the group becomes the other's, every option with its rate.</summary>
    public static void CopyGroup(ItemOptions from, ItemOptions to, int group)
    {
        if (from == null || to == null || group >= from.Stat.Length || group >= to.Stat.Length) return;
        to.Stat[group].Clear(); to.Special[group].Clear();
        if (IsGlobal(to)) { to.StatRate[group].Clear(); to.SpecialRate[group].Clear(); }
        foreach (var (stat, special, v) in Group(from, group)) Put(to, group, stat, special, v);
    }

    /// <summary>Sets an option with its value and its rate; a record without rates gets the <see cref="OptionValue.Units"/>.</summary>
    public static void Put(ItemOptions o, int group, int stat, int special, OptionValue v)
    {
        int id = stat != -1 ? stat : special;
        (stat != -1 ? o.Stat : o.Special)[group][id] = IsGlobal(o) ? v.Value : v.Units;
        if (IsGlobal(o)) (stat != -1 ? o.StatRate : o.SpecialRate)[group][id] = v.Rate;
    }

    /// <summary>A new empty record of the same shape.</summary>
    public static ItemOptions SameShape(ItemOptions o) => IsGlobal(o) ? ItemOptions.ForGms2() : new ItemOptions();

    /// <summary>
    /// s_wsKindLabel (KMS FUN_1409e5480, GMS2_64 @0x14210f650) and GetOptionKindLabel (KMS astooltip.cpp:5380, GMS2_64 @0x14054dca0): the common
    /// text a group's rows are set in, "" for none. KMS leaves the static and the title group without one, which hides their rows. A
    /// pet has its own constant (on GMS2 also static) and random label.
    /// </summary>
    public static string LabelKey(bool global, int group, bool pet) => group switch
    {
        Constant when pet => "s_tooltip_itemoption_kinds_constant_pet",
        Static when pet && global => "s_tooltip_itemoption_kinds_constant_pet",
        Random when pet => "s_tooltip_itemoption_kinds_random_pet",
        Constant => "s_tooltip_itemoption_kinds_constant",
        Static when global => "s_tooltip_itemoption_kinds_static",
        Random => "s_tooltip_itemoption_kinds_random",
        Title when global => "s_tooltip_itemoption_kinds_title",
        Merge => "s_tooltip_itemoption_kinds_merge_1step",
        > Merge and <= 8 when global => $"s_tooltip_itemoption_kinds_merge_{group - 3}step",
        _ => "",
    };
}
