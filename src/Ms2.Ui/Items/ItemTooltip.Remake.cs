using System.Text;
using Ms2.Quest;

namespace Ms2.Ui.Items;

/// <summary>
/// The Change Attributes option texts (commonfiles/itemremakescrolldata.cpp, Unk_RemakeStat) and the high-roll text of its
/// confirm box (FUN_1409e4950, astooltip.cpp:5272).
/// </summary>
public sealed partial class ItemTooltip
{
    /// <summary>
    /// The option names of a group (Unk_OptionTextMap, by insertion row): the stats by GetStatName in their map order, then the
    /// specials by FUN_14081d380 (itemremakescrolldata.cpp:722-737, :872-886). A pet in group 2 takes
    /// <see cref="PetGroupNames"/> (FUN_1405cb900).
    /// </summary>
    List<string> RemakeOptionNames(Item item, int group)
    {
        var names = new List<string>();
        var options = item.Record?.Options;
        if (ItemOptionReader.IsGlobal(options))
        {
            foreach (var (stat, special, _) in ShownOptions(item, options, group)) names.Add(stat != -1 ? Tables.StatOption(stat) : Tables.ItemOptions.SpecialOption(special));
            return names;
        }
        if (options == null || group < 0 || group >= options.Stat.Length) return names;
        if (item.Data.IsPetItem && group == 2) return PetGroupNames(options, group);
        foreach (int s in AtlMapOrder(options.Stat[group].Keys)) names.Add(Tables.StatOption(s));
        foreach (int s in AtlMapOrder(options.Special[group].Keys)) names.Add(Tables.ItemOptions.SpecialOption(s));
        return names;
    }

    /// <summary>
    /// GetOptionText (@0x140617ef0, itemremakescrolldata.cpp:706): one row per option of the group. A value at its range's top is
    /// wrapped in s_word_stat_max (0x48d); with <paramref name="final"/> the value also carries its range
    /// (s_itemremake_option_with_range, the _r twin in tenths for a rate); a top or high roll
    /// (IsHighRollValue) row is s_tooltip_itemoption_stat_row_best, else s_tooltip_itemoption_stat_row. Unlike the tooltip, no
    /// stat is skipped for HasStat. <paramref name="count"/> is the number of rows. On a GMS2 record the _r twin goes with an option that holds a
    /// rate, and the range has its own ends (<see cref="ItemOptionTables.Gms2RollRange"/>).
    /// </summary>
    internal string RemakeOptionText(Item item, int group, bool final, out int count)
    {
        count = 0;
        var options = item?.Record?.Options;
        if (options == null || group < 0 || group >= options.Stat.Length) return "";
        var o = Tables.ItemOptions;
        string best = Common("s_word_stat_max");                          // 0x48d
        string rowBest = Common("s_tooltip_itemoption_stat_row_best");
        string row = Common("s_tooltip_itemoption_stat_row");
        string range = final ? Common("s_itemremake_option_with_range") : "";
        string rangeR = final ? Common("s_itemremake_option_with_range_r") : "";
        var text = new StringBuilder();
        foreach (var name in RemakeOptionNames(item, group))
        {
            int stat = o.FindStatByName(name);
            int special = stat != -1 ? 0 : o.FindSpecialByName(name);    // FUN_14081d260
            if (stat == -1 && special == 0) continue;
            if (ItemOptionReader.Of(options, group, stat, special) is not { } option) continue;
            int v = option.Value;
            string value = OptionText(stat, special, option, item.Data); // FUN_140631600, FUN_140631830
            if (option.Global)
            {
                var (min, max) = o.Gms2RollRange(item.Data, item.Rarity, stat, special);
                bool top = AtRangeTop(item, stat, special, option);
                if (top) value = ClientFormat.Format(best, value);
                if (final) value = ClientFormat.Format(option.HasRate ? rangeR : range, value, min, max);
                text.Append(ClientFormat.Format(top || o.Gms2HighRoll(item.Data, item.Rarity, stat, special, option.Amount) ? rowBest : row, value));
                count++;
                continue;
            }
            bool rate = stat != -1 ? o.IsStatRate(stat) : o.IsSpecialRate(special);   // IsStatKindTwo, FUN_14081dcd0
            var r = o.RandomOptionRange(item.Data, item.Rarity, stat, special);
            bool isBest = r.Last == v;
            if (isBest) value = ClientFormat.Format(best, value);
            string shown = range.Length == 0 ? value
                : rate ? ClientFormat.Format(rangeR, value, (float)(r.First / 10.0), (float)(r.Last / 10.0))
                : ClientFormat.Format(range, value, r.First, r.Last);
            bool high = isBest || o.IsHighRoll(item.Data, item.Rarity, stat, special, v);
            text.Append(ClientFormat.Format(high ? rowBest : row, shown));
            count++;
        }
        return text.ToString();
    }

    /// <summary>
    /// GetMainOptionText (GMS2_64 @0x140393b60, itemremakescrolldata.cpp): the row of the static group's first option, in map order, whose
    /// stat the item's main row shows (<see cref="Gms2ItemRules.IsMainStat"/>), as <see cref="RemakeOptionText(Item, int, bool, out int)"/>
    /// writes one with its range; "" without such an option. The KMS client has no such row.
    /// </summary>
    internal string RemakeMainOptionText(Item item)
    {
        if (item?.Data?.Gms2 is not { } rules || !GlobalRecord(item.Record)) return "";
        const int Static = 1;
        var options = item.Record.Options;
        var o = Tables.ItemOptions;
        foreach (int stat in AtlMapOrder(options.Stat[Static].Keys))
        {
            if (!rules.IsMainStat(stat) || ItemOptionReader.Of(options, Static, stat, 0) is not { } option) continue;
            string value = OptionText(stat, 0, option, item.Data);
            var (min, max) = o.Gms2StaticRange(item.Data, item.Rarity, stat);
            bool top = IsTop(max, option);
            if (top) value = ClientFormat.Format(Common("s_word_stat_max"), value);
            value = ClientFormat.Format(Common(option.HasRate ? "s_itemremake_option_with_range_r" : "s_itemremake_option_with_range"), value, min, max);
            bool best = top || o.Gms2StaticHigh(item.Data, item.Rarity, stat, option.Amount);
            return ClientFormat.Format(Common(best ? "s_tooltip_itemoption_stat_row_best" : "s_tooltip_itemoption_stat_row"), value);
        }
        return "";
    }

    /// <summary>
    /// CItemOption::FUN_1405cb900 (@0x1405cb900, itemoptiondata_1.cpp:156): the names of a group keyed by display order (a CRBMap,
    /// read back in key order; a later name of the same order replaces the earlier one). A stat's order is GetDisplayOrder of its
    /// special key (FUN_14081d480) when it has a value, of 0 without; a special's is GetDisplayOrder of its own id.
    /// </summary>
    internal List<string> PetGroupNames(Ms2.Net.Packets.ItemOptions options, int group)
    {
        var byOrder = new SortedDictionary<uint, string>();
        var stats = options.Stat[group] ?? new Dictionary<int, int>();
        var specials = options.Special[group] ?? new Dictionary<int, int>();
        foreach (int s in AtlMapOrder(stats.Keys))
            byOrder[ItemOptionTables.DisplayOrder(stats[s] != 0 ? ItemOptionTables.StatSpecialKey(s) : 0)] = Tables.StatOption(s);
        foreach (int s in AtlMapOrder(specials.Keys))
            byOrder[ItemOptionTables.DisplayOrder(s)] = Tables.ItemOptions.SpecialOption(s);
        return byOrder.Values.ToList();
    }

    /// <summary>FormatOptionText (@0x140617e50, :698): the option text inside the common text <paramref name="key"/>.</summary>
    internal string RemakeOptionText(string key, Item item, int group, bool final, out int count) =>
        ClientFormat.Format(Common(key), RemakeOptionText(item, group, final, out count));

    /// <summary>
    /// Unk_RemakeStat::FUN_140619290 (@0x140619290, :854): the <paramref name="option"/>-th option of the group as a lock:
    /// <paramref name="index"/> 0 and the stat id for a stat, 1 and the special id for a special. False for a negative or missing
    /// row, or a name that is neither.
    /// </summary>
    internal bool RemakeOptionLock(Item item, int group, int option, out int index, out int value)
    {
        index = value = 0;
        if (item?.Record?.Options == null || option < 0) return false;
        var names = RemakeOptionNames(item, group);
        if (option >= names.Count || string.IsNullOrEmpty(names[option])) return false;
        var o = Tables.ItemOptions;
        int stat = o.FindStatByName(names[option]);
        if (stat != -1) { index = 0; value = stat; return true; }
        int special = o.FindSpecialByName(names[option]);
        if (special != 0) { index = 1; value = special; return true; }
        return false;
    }

    /// <summary>
    /// FUN_1409e4950 (@0x1409e4950, astooltip.cpp:5272): the group 2 rows (FormatRandomOptionValue / its special twin) inside
    /// s_tooltip_itemoption_kinds_random_nohead, empty without rows; <paramref name="best"/> is set when a row is a high roll
    /// (IsHighRollValue). A pet takes the display order (<see cref="PetGroupNames"/>).
    /// </summary>
    internal string RemakeHighRollText(Item item, out bool best)
    {
        best = false;
        var options = item?.Record?.Options;
        if (item?.Data == null || options == null || options.Stat.Length <= 2) return "";
        var o = Tables.ItemOptions;
        var text = new StringBuilder();
        foreach (var name in RemakeOptionNames(item, 2))
        {
            int stat = o.FindStatByName(name), special = stat != -1 ? 0 : o.FindSpecialByName(name);
            if (stat == -1 && special == 0) continue;
            if (ItemOptionReader.Of(options, ItemOptionReader.Random, stat, special) is not { } v) continue;
            if (v.Global ? o.Gms2HighRoll(item.Data, item.Rarity, stat, special, v.Amount) : o.IsHighRoll(item.Data, item.Rarity, stat, special, v.Value)) best = true;
            text.Append(OptionRow(item, ItemOptionReader.Random, stat, special, v, OptionText(stat, special, v, item.Data)));
        }
        return text.Length == 0 ? "" : ClientFormat.Format(Common("s_tooltip_itemoption_kinds_random_nohead"), text.ToString());
    }
}
