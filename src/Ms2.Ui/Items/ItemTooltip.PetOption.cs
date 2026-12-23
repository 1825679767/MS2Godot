using System.Text;
using Ms2.Quest;

namespace Ms2.Ui.Items;

public sealed partial class ItemTooltip
{
    /// <summary>GetOptionKindLabel (astooltip.cpp:5380): a pet item's kind 0 and kind 2 have their own labels.</summary>
    string OptionKindLabel(int kind, Item item)
    {
        if (item.Data.IsPetItem && kind == 0) return Common("s_tooltip_itemoption_kinds_constant_pet");
        if (item.Data.IsPetItem && kind == 2) return Common("s_tooltip_itemoption_kinds_random_pet");
        return KindLabel(kind);
    }

    /// <summary>
    /// FUN_1409e34e0 (astooltip.cpp:5107): the option text of an item, the pet window's stat box (PetInfoStat::vfunc_3). Per option
    /// kind 0, 2, 3 and 4 the rows of its stat and special options (looked up again by name, as <see cref="SetItemStatusOptions"/>);
    /// a kind 0 stat the data has is skipped. A pet's kind 0 rows grow with its level: the rate is floor(value * the pet row's
    /// constantOptionFactor), the value shown is value + rate * (level - 1), and each row is followed by
    /// s_tooltip_itemoption_stat_row_pet_constant_desc with the base, the value at PetMaxLevel and the rate. The kinds (not 4) are
    /// joined with s_tooltip_itemoption_kinds_space, each in its label (<see cref="OptionKindLabel"/>); "" without options.
    /// A pet's kind 2 rows are in display order (<see cref="PetGroupNames"/>, CItemOption::FUN_1405cb900, astooltip.cpp:5136).
    /// With <paramref name="status"/> it is the item tooltip's block (FUN_1409c9170 :1102-1282, <see cref="SetItemStatusOptions"/>):
    /// an item without a record has no options but still has its additional effect rows, a pet's kind 2 gets the option count
    /// row s_pet_item_option_count (flag 0x10000, FUN_14072fd00 answers 1; :1257-1264), and the shown additional effects are
    /// kind 0 rows (:1266-1281).
    /// </summary>
    public string OptionDescription(Item item, bool status = false)
    {
        if (item?.Data == null) return "";
        var options = RecordOf(item).Options;
        if (options == null && !status) return "";
        var d = item.Data;
        var o = Tables.ItemOptions;
        bool pet = d.IsPetItem;
        var petRow = pet ? Tables.Pets.Find((uint)d.PetId) : null;
        int petLevel = item.Record?.PetLevel ?? 0;
        var kinds = new StringBuilder[5];
        for (int i = 0; i < 5; i++)
        {
            kinds[i] = new StringBuilder();
            if (i == 1) continue;
            var stats = options?.Stat[i] ?? new Dictionary<int, int>();
            var specials = options?.Special[i] ?? new Dictionary<int, int>();
            var texts = pet && i == 2 && options != null ? PetGroupNames(options, i) : new List<string>();
            if (!(pet && i == 2 && options != null))
            {
                foreach (int s in AtlMapOrder(stats.Keys)) texts.Add(Tables.StatOption(s));
                foreach (int s in AtlMapOrder(specials.Keys)) texts.Add(o.SpecialOption(s));
            }
            bool constantPet = i == 0 && petRow != null;
            void EmptyPetRow(int kind, int stat, int special)       // !BaseOption::HasValue (:1162, :1223): the four texts stay empty
            {
                kinds[kind].Append(RandomOptionRow(item, kind, stat, special, 0, ""));
                kinds[kind].Append(ClientFormat.Format(Common("s_tooltip_itemoption_stat_row_pet_constant_desc"), "", "", ""));
            }
            foreach (var name in texts)
            {
                int stat = o.FindStatByName(name);
                if (stat != -1)
                {
                    if (!stats.TryGetValue(stat, out int v)) continue;
                    if (i == 0 && d.HasStat(stat)) continue;
                    if (!constantPet)
                    {
                        kinds[i].Append(RandomOptionRow(item, i, stat, 0, v, StatValue(stat, v)));
                        continue;
                    }
                    if (v == 0) { EmptyPetRow(i, stat, 0); continue; }
                    float rate = (float)Math.Floor((double)ScaleValue(v, petRow.ConstantOptionFactor));
                    long max = (long)(v + rate * (float)(Tables.PetMaxLevel - 1));
                    int shown = (int)(v + rate * (float)(petLevel - 1));
                    kinds[i].Append(RandomOptionRow(item, i, stat, 0, v, StatValue(stat, shown)));
                    kinds[i].Append(ClientFormat.Format(Common("s_tooltip_itemoption_stat_row_pet_constant_desc"), v, (int)max, (int)rate));
                    continue;
                }
                int special = o.FindSpecialByName(name);
                if (special == 0 || !specials.TryGetValue(special, out int sv)) continue;
                if (!constantPet)
                {
                    kinds[i].Append(RandomOptionRow(item, i, -1, special, sv, SpecialValue(special, sv, d)));
                    continue;
                }
                if (sv == 0) { EmptyPetRow(i, -1, special); continue; }
                float srate = (float)Math.Floor((double)(int)(sv * (double)petRow.ConstantOptionFactor + 1e-06));   // FUN_1406198a0
                float smax = sv + srate * (float)(Tables.PetMaxLevel - 1);
                int sshown = (int)(sv + srate * (float)(petLevel - 1));
                kinds[i].Append(RandomOptionRow(item, i, -1, special, sv, SpecialValue(special, sshown, d)));
                kinds[i].Append(ClientFormat.Format(Common("s_tooltip_itemoption_stat_row_pet_constant_desc"),
                    ClientFormat.Format("{0:0.1f}", (float)sv), ClientFormat.Format("{0:0.1f}", smax), ClientFormat.Format("{0:0.1f}", srate)));
            }
        }
        if (status)
        {
            if (pet && (Flags & 0x10000) != 0) kinds[2].Append(StatusRow(CommonF("s_pet_item_option_count", 1)));
            foreach (var name in VisibleAdditionalEffectNames(d)) kinds[0].Append(StatusRow(name));
        }
        string separator = Common("s_tooltip_itemoption_kinds_space");   // s_wsText0xbf5
        var text = new StringBuilder();
        for (int k = 0; k < 5; k++)
        {
            if (k == 4 || kinds[k].Length == 0) continue;                // FUN_1409e5450: kind 4
            if (separator.Length != 0 && text.Length != 0) text.Append(separator);
            text.Append(ClientFormat.Format(OptionKindLabel(k, item), kinds[k].ToString()));
        }
        return text.ToString();
    }
}
