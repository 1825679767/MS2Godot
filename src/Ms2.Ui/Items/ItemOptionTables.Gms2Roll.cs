using System.Xml.Linq;

namespace Ms2.Ui.Items;

/// <summary>
/// The GMS2 client's roll ranges (CItemVariationTable, GMS2_64 @0x1403afde0-0x1403b2a00) and what else its option files say
/// about an item's groups. An item's randomMakeType picks the source: 1 the variation table of its slots
/// (table/itemoptionvariation_&lt;x&gt;.xml) times the grade's multiply_factor, 0 the option row itself with the spread of
/// table/itemoptionvariation.xml, 2 a Lua formula (no item of the data has it, and the data's chunk has no random_ function).
/// </summary>
public sealed partial class ItemOptionTables
{
    /// <summary>
    /// CItemVariationTable::GetStatRollRange / GetSpecialRollRange (GMS2_64 @0x1403b0ab0, @0x1403b1590) of the random group: the least and
    /// the most an option can roll, in what its text shows: a value, or a rate in percent rounded to a tenth. (0, 0) when nothing says.
    /// For make type 1 the row named &lt;option&gt;Value wins over &lt;option&gt;Rate, and the item's level limit (a pet's rarity)
    /// picks the columns. A value is not rounded: a factor such as 1.8 gives ends like 7.2.
    /// Two kinds of option have no row in the slots' tables: sgi (only sgi_BossRate exists; every sgi_rate_base has an sgi_target 4 beside it),
    /// and str, dex, int, luk and hp_rgp of a pet.
    /// </summary>
    public (float Min, float Max) Gms2RollRange(ItemData d, int rank, int stat, int special) => Gms2RollRange(d, rank, stat, special, out _);

    /// <inheritdoc cref="Gms2RollRange(ItemData, int, int, int)"/>
    /// <param name="rate">The range is one of rates (its row says so, not the option's usual kind).</param>
    (float Min, float Max) Gms2RollRange(ItemData d, int rank, int stat, int special, out bool rate)
    {
        rate = false;
        if (!TryGetRandom(d, rank, out var r) || r.Grades == null || !r.Grades.TryGetValue(rank, out var grade)) return (0, 0);
        if (d.RandomMakeType == 1)
        {
            if (Gms2Row(d, stat, special, out rate) is not { } row) return (0, 0);
            float low = (float)grade.Factor * (float)row[LowColumn(d)], high = (float)grade.Factor * (float)row[HighColumn(d, rank)];
            return rate ? (Percent(low), Percent(high)) : (low, high);
        }
        if (d.RandomMakeType == 2) return (0, 0);
        foreach (var v in grade.Values)
        {
            if (stat != -1 ? v.Stat != stat : v.Special != special) continue;
            rate = IsRate(v);
            int spread = SpreadOf(v, rate);
            return rate ? (v.Min * 0.1f, (v.Min + spread) * 0.1f) : (v.Min, v.Min + spread);
        }
        return (0, 0);
    }

    /// <summary>
    /// CItemVariationTable::GetStatRollGrade / GetSpecialRollGrade (GMS2_64 @0x1403b1f80, @0x1403b25b0): the option counts among the best
    /// rolls of a level 50 item: from the middle column of its table on (make type 1), else from the top of its range.
    /// <paramref name="amount"/> is the option's rate (a fraction) or value. Two numbers are compared as they are or both in rounded
    /// thousandths (IsRoundedAtLeast): a table's value of a stat and a row's value of a special ability as they are, all others rounded.
    /// </summary>
    public bool Gms2HighRoll(ItemData d, int rank, int stat, int special, float amount)
    {
        if (d == null || (ushort)d.LevelLimit < 50) return false;
        if (!TryGetRandom(d, rank, out var r) || r.Grades == null || !r.Grades.TryGetValue(rank, out var grade)) return false;
        if (d.RandomMakeType == 1)
        {
            if (Gms2Row(d, stat, special, out bool rate) is not { } row) return false;
            float top = (float)grade.Factor * (float)row[!IsPetTable(d) && (ushort)d.LevelLimit >= 70 ? 14 : 6];
            return rate || stat == -1 ? Thousandths(amount) >= Thousandths(top) : amount >= top;
        }
        if (d.RandomMakeType == 2) return false;
        var range = Gms2RollRange(d, rank, stat, special, out bool isRate);
        if (range.Max == 0) return false;
        float most = isRate ? range.Max * 0.01f : range.Max;
        return isRate || stat != -1 ? Thousandths(amount) >= Thousandths(most) : amount >= most;
    }

    static int Thousandths(float rate) => (int)(rate * 1000.0f + 0.5f);
    /// <summary>RoundTenth (itemvariationtable_gms2.cpp): a fraction as a percentage with one decimal.</summary>
    static float Percent(float rate) => Thousandths(rate) * 0.1f;

    static bool IsPetTable(ItemData d) => d.VariationTable == "pet";
    static int LowColumn(ItemData d) => IsPetTable(d) ? 0 : (ushort)d.LevelLimit >= 70 ? 10 : (ushort)d.LevelLimit >= 50 ? 2 : 0;
    static int HighColumn(ItemData d, int rank)
    {
        if (IsPetTable(d) && rank is >= 1 and <= 6) return rank <= 2 ? 4 : 9;
        return (ushort)d.LevelLimit >= 70 ? 17 : (ushort)d.LevelLimit >= 50 ? 9 : 2;
    }

    /// <summary>The item's variation row of an option: its Value row, else its Rate row (<paramref name="rate"/>); null without one.</summary>
    double[] Gms2Row(ItemData d, int stat, int special, out bool rate)
    {
        rate = false;
        if (stat != -1 ? (uint)stat >= 0x23 : (uint)special >= 0xcf) return null;
        // the two names of each option are kept: a tooltip asks for them twice a row
        ref var names = ref rowNames[stat != -1 ? stat : 0x23 + special];
        if (names == null)
        {
            string name = stat != -1 ? StatOptionName(stat) : SpecialOption(special);
            names = name.Length == 0 ? new[] { "", "" } : new[] { name + "Value", name + "Rate" };
        }
        if (names[0].Length == 0) return null;
        var rows = Gms2Variations(d.VariationTable);
        if (rows.TryGetValue(names[0], out var row)) return row;
        return (rate = rows.TryGetValue(names[1], out row)) ? row : null;
    }
    readonly string[][] rowNames = new string[0x23 + 0xcf][];

    /// <summary>A row of the GMS2 table/itemoptionvariation.xml: the band of a value (or a rate, in thousandths) and what a roll adds to it.</summary>
    readonly record struct SpreadBand(double Min, double Max, double Spread);
    Dictionary<string, (List<SpreadBand> Values, List<SpreadBand> Rates)> gms2Spreads;

    /// <summary>GetValueVariation / GetRateVariation (GMS2_64 @0x1403b0850, @0x1403b0710): the spread of the first band that holds the
    /// value, else of the last band; 0 for a value under 1 or a rate under 0.01.</summary>
    int Gms2Spread(string name, int value, bool rate)
    {
        if (value < (rate ? 10 : 1)) return 0;
        var all = Volatile.Read(ref gms2Spreads);
        if (all == null)
        {
            all = new(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Root("table/itemoptionvariation.xml")?.Elements("option") ?? Enumerable.Empty<XElement>())
            {
                string option = (string)e.Attribute("OptionName") ?? "";
                if (!all.TryGetValue(option, out var bands)) all[option] = bands = (new(), new());
                if (Band(e, "OptionValue", 1) is { } v) bands.Values.Add(v);
                if (Band(e, "OptionRate", 1000) is { } r) bands.Rates.Add(r);
            }
            Volatile.Write(ref gms2Spreads, all);
        }
        if (!all.TryGetValue(name, out var of)) return 0;
        var list = rate ? of.Rates : of.Values;
        if (list.Count == 0) return 0;
        foreach (var b in list)
            if (b.Min <= value && b.Max >= value) return (int)b.Spread;
        return (int)list[^1].Spread;

        static SpreadBand? Band(XElement e, string prefix, double scale)
        {
            double? N(string part) => double.TryParse((string)e.Attribute(prefix + part), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double x) ? Math.Round(x * scale, 3) : null;
            return N("Min") is { } min && N("Max") is { } max && N("Variation") is { } spread ? new SpreadBand(min, max, spread) : null;
        }
    }

    /// <summary>
    /// The order of a pet's bonus rows on the GMS2 client (CItemOption::FUN_1405cb900 with table 3): the place of the option's Rate or
    /// Value row in table/itemoptionvariation_pet.xml, int.MaxValue for one without a row.
    /// </summary>
    public int Gms2PetOrder(int stat, int special, OptionValue v)
    {
        string name = stat != -1 ? StatOptionName(stat) : SpecialOption(special);
        string row = v.HasRate ? name + "Rate" : v.Value != 0 ? name + "Value" : "";
        var order = petOrder ??= ReadOrder();
        return order.TryGetValue(row, out int at) ? at : int.MaxValue;

        Dictionary<string, int> ReadOrder()
        {
            var read = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Root("table/itemoptionvariation_pet.xml")?.Elements("option") ?? Enumerable.Empty<XElement>())
                read.TryAdd((string)e.Attribute("name") ?? "", read.Count);
            return read;
        }
    }
    Dictionary<string, int> petOrder;

    /// <summary>
    /// How many options of the static group (1) an item of this rarity gets on the GMS2 data: optionNumPick of its row in
    /// itemoption/option/static/ (the code is the item file's &lt;option static&gt;), 0 without one. The least and the most are equal in
    /// every row, so there is one number.
    /// </summary>
    public int StaticPickCount(ItemData d, int rank)
    {
        return d == null || d.StaticId == 0 ? 0 : StaticPicksOf().GetValueOrDefault(StaticKey(d.StaticId, rank));
    }

    Dictionary<int, int> StaticPicksOf()
    {
        var picks = Volatile.Read(ref staticPicks);
        if (picks == null)
            Volatile.Write(ref staticPicks, picks = StoreOf() is { } store ? FromStore(store, StaticPickPiece, ParseStaticPicks) : ParseStaticPicks());
        return picks.Rows;
    }
    StaticPicks staticPicks;

    /// <summary>The per-install cache's piece of the static pick counts: 2 MB of XML for one number per code and grade.</summary>
    const string StaticPickPiece = "itemoptionstaticpick";
    sealed class StaticPicks { public Dictionary<int, int> Rows = new(); }
    static int StaticKey(int code, int grade) => code * 10 + grade;

    StaticPicks ParseStaticPicks()
    {
        var picks = new StaticPicks();
        foreach (var e in Gms2Rows("itemoption/option/static/"))
        {
            var pick = ((string)e.Attribute("optionNumPick") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            picks.Rows.TryAdd(StaticKey(Int(e, "code"), Int(e, "grade")), pick.Length == 0 ? 0 : ItemData.Atoi(pick[^1]));
        }
        return picks;
    }
}
