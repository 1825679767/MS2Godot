using Ms2.Quest;

namespace Ms2.Ui.Items;

public sealed partial class ItemTooltip
{
    /// <summary>
    /// FUN_1409cd5b0 (astooltip.cpp:1715), "itemMerge": a non-empty <see cref="MergeOptionDescription"/> after
    /// s_tooltip_itemoption_kinds_merge.
    /// </summary>
    void SetItemMerge(Item item)
    {
        string s = MergeOptionDescription(item);
        if (s.Length != 0) Data["itemMerge"] = Common("s_tooltip_itemoption_kinds_merge") + s;     // StringFormat("{0}{1}")
    }

    /// <summary>A merge stone, whose tooltip has its option ranges: subtype 2 (FUN_1409c9170). The GMS2 data's stones are subtype
    /// 22 without a param1 (<see cref="ItemMergeOptionTable"/>).</summary>
    static bool IsMergeStone(ItemData d) => d.Subtype == 2 || ItemMergeOptionTable.IsGms2Stone(d);

    /// <summary>
    /// FUN_1409cb7b0 (astooltip.cpp:1425), a merge stone's "itemMerge": the range (s_tooltip_itemmerge_option_range: the
    /// name, the least and the most) of its slot's first stat option and of its first special option, a rate as a percentage,
    /// each in an option row without its markup, in s_tooltip_itemoption_kinds_merge_step (step 0). Nothing without a row.
    /// </summary>
    void SetMergeStone(ItemData d)
    {
        var slot = Tables.MergeOptions.Find(null, d);
        if (slot == null) return;
        const string Range = "s_tooltip_itemmerge_option_range";                   // the GMS2 data has one for rates and one for values
        var o = Tables.ItemOptions;
        var rows = new System.Text.StringBuilder();
        void Add(ItemMergeOptionTable.Option option, bool rate, string name)
        {
            string Value(int v) => rate ? RatePercent(v / 1000f) : IntText(v);
            if (ItemMergeOptionTable.IsSet(option.FirstMin, option.FirstMax))
                rows.Append(StatusRow(CommonF(Tables.Common(Range) != null ? Range : rate ? Range + "_f" : Range + "_v", name, Value(option.FirstMin), Value(option.FirstMax))));
        }
        if (slot.FirstOrDefault(x => x.Stat != -1) is { } stat) Add(stat, o.IsStatRate(stat.Stat), Tables.StatName(stat.Stat));
        if (slot.FirstOrDefault(x => x.Special != 0) is { } special) Add(special, o.IsSpecialRate(special.Special), Tables.SpecialAbilityName(special.Special));
        if (rows.Length == 0) return;
        Data["itemMerge"] = CommonF("s_tooltip_itemoption_kinds_merge_step", 0, StripTags(rows.ToString())).TrimEnd();
    }

    /// <summary>StripTags (@unit_14083bab0_localizedtexthelpers.cpp:319): the text without its "&lt;...&gt;" parts; an unclosed one stays.</summary>
    static string StripTags(string s)
    {
        for (int open; (open = s.IndexOf('<')) >= 0;)
        {
            int close = s.IndexOf('>', open + 1);
            if (close < 0) break;
            s = s.Remove(open, close - open + 1);
        }
        return s;
    }

    /// <summary>
    /// CItemMergeOptionTable::GetMergeOptionDescription(item, 1) @0x1405c1090 (itemmergeoptiontable.cpp:608), "" without
    /// options: the group 4 stats, then the group 4 specials, in their map order: the value text (FUN_140631600 /
    /// FUN_140631830, a skill tier its tier lines), wrapped when the value lies in the slot option's top range
    /// (FUN_1405c0870 / FUN_1405c0a70) in 0x48d (s_word_stat_max) at the whole range's max (FUN_1405c0c70 / FUN_1405c0e80),
    /// then in s_word_stat_max_color; each through FormatRandomOptionValue / FormatRandomSpecialOptionValue with group 4;
    /// the text is TrimRight'd. The slot is FindMergeData(item id, merge id). The tooltip's merge block and the merge revert
    /// dialog (uiitemmergerevertdialog.cpp:198) use it. A GMS2 record has five merge steps (groups 4-8), each with its own merge id and
    /// label. STILL-OPEN: the debug-mode merge id tag.
    /// </summary>
    public string MergeOptionDescription(Item item)
    {
        var text = new System.Text.StringBuilder();
        foreach (var (group, stat, special, v, line) in MergeLines(item)) text.Append(OptionRow(item, group, stat, special, v, line));
        return text.ToString().TrimEnd();
    }

    /// <summary>The merge options of an item, step by step, each with its marked text (<see cref="MergeMark"/>).</summary>
    IEnumerable<(int Group, int Stat, int Special, OptionValue Value, string Line)> MergeLines(Item item)
    {
        var opt = item?.Record?.Options;
        foreach (int group in ItemOptionReader.MergeGroups(opt))
        {
            if (!ItemOptionReader.Any(opt, group)) continue;
            var slot = Tables.MergeOptions.Find(item.Data, Tables.Items.Get(opt.MergeIdOf(group)));
            foreach (var (stat, special, v) in ItemOptionReader.Group(opt, group))
                yield return (group, stat, special, v,
                    MergeMark(slot, o => stat != -1 ? o.Stat == stat : o.Special == special, v, OptionText(stat, special, v, item.Data)));
        }
    }

    /// <summary>Each check takes the first slot option of the stat (or special) whose range is set, as the client's loops
    /// pass over an unset one: in the top range, the max mark at the whole range's max and the max colour. The GMS2 client marks and colours
    /// only the whole range's max.</summary>
    string MergeMark(IReadOnlyList<ItemMergeOptionTable.Option> slot, Func<ItemMergeOptionTable.Option, bool> match, OptionValue option, string line)
    {
        if (slot == null) return line;
        int v = option.Units;
        var top = slot.FirstOrDefault(o => match(o) && ItemMergeOptionTable.IsSet(o.SecondMin, o.SecondMax));
        if (top == null || v < top.SecondMin || v > top.SecondMax) return line;
        var whole = slot.FirstOrDefault(o => match(o) && ItemMergeOptionTable.IsSet(o.FirstMin, o.FirstMax));
        if (option.Global && whole?.FirstMax != v) return line;
        if (whole != null && whole.FirstMax == v) line = ClientFormat.Format(Common("s_word_stat_max"), line);
        return CommonF("s_word_stat_max_color", line);
    }
}
