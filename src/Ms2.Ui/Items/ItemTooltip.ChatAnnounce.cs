using Ms2.Quest;

namespace Ms2.Ui.Items;

public sealed partial class ItemTooltip
{
    /// <summary>
    /// FUN_140615ca0 (itemremakescrolldata.cpp:230) on group 2 then FUN_140d2b8f0 (unit_140d2a7e0_chatlinkhelpers.cpp:327): the
    /// item's group 2 options whose value is the top of their roll range (stats, then specials, each in map order) and that the
    /// filter ("kind_id|kind_id...", kind 0 a stat, 1 a special) asks for, each in s_word_stat_max, joined with ", ", then
    /// wrapped in s_word_stat_max_color. A filter that names nothing, or an item without options, wraps an empty text.
    /// </summary>
    public string MaxStatLines(Item item, string filter)
    {
        string label = Common("s_word_stat_max");
        var lines = new System.Text.StringBuilder();
        var options = item?.Record?.Options;
        if (options != null)
        {
            var wanted = new List<(int Kind, int Id)>();
            foreach (var entry in SplitTokens(filter ?? "", '|'))
            {
                var ids = SplitTokens(entry, '_');
                if (ids.Count < 2) continue;
                wanted.Add((ParseInt(ids[0]), ParseInt(ids[1])));
            }
            int remaining = wanted.Count;
            var o = Tables.ItemOptions;
            var rows = new List<(int Kind, int Id, int Value)>();
            var stats = options.Stat[2];
            foreach (int stat in AtlMapOrder(stats.Keys))
                if (o.RandomOptionRange(item.Data, item.Rarity, stat, 0).Last == stats[stat]) rows.Add((0, stat, stats[stat]));
            var specials = options.Special[2];
            foreach (int special in AtlMapOrder(specials.Keys))
                if (o.RandomOptionRange(item.Data, item.Rarity, -1, special).Last == specials[special]) rows.Add((1, special, specials[special]));
            foreach (var row in rows)
            {
                if (remaining <= 0) break;
                if (!wanted.Contains((row.Kind, row.Id))) continue;
                remaining--;
                if (lines.Length > 0) lines.Append(", ");
                if (row.Kind == 0) lines.Append(ClientFormat.Format(label, StatValue(row.Id, row.Value)));
                else lines.Append(ClientFormat.Format(label, SpecialValue(row.Id, row.Value, null)));       // FUN_140631830(id, value, 0): no item limit on the jobs
            }
        }
        return CommonF("s_word_stat_max_color", lines.ToString());
    }

    /// <summary>
    /// CItemMergeOptionTable::GetMergeOptionDescription(item, 0) (itemmergeoptiontable.cpp:608, FUN_140d2bff0): flag 0 returns the
    /// first group 4 option's line (its value text, with the max mark and colour) as soon as it is made, without the random
    /// option rows; "" for an item without group 4 options. <see cref="MergeOptionDescription"/> is the flag 1 text.
    /// </summary>
    public string MergeOptionFirstLine(Item item)
    {
        var opt = item?.Record?.Options;
        if (opt == null) return "";
        var slot = Tables.MergeOptions.Find(item.Data, Tables.Items.Get(opt.MergeId));
        var stats = opt.Stat[4];
        foreach (int stat in AtlMapOrder(stats.Keys))
        {
            int v = stats[stat];
            return MergeMark(slot, o => o.Stat == stat, v, StatValue(stat, v));
        }
        var specials = opt.Special[4];
        foreach (int special in AtlMapOrder(specials.Keys))
        {
            int v = specials[special];
            return MergeMark(slot, o => o.Special == special, v, SpecialValue(special, v, item.Data));
        }
        return "";
    }

    /// <summary>FUN_14025a680 (commonstringtable.cpp:1044): CStringW::Tokenize, so empty fields are dropped.</summary>
    internal static List<string> SplitTokens(string text, char separator) =>
        text.Split(separator, StringSplitOptions.RemoveEmptyEntries).ToList();

    /// <summary>FUN_1407181a0: the text read as a number, 0 when it is not one.</summary>
    internal static int ParseInt(string text) => int.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : 0;
}
