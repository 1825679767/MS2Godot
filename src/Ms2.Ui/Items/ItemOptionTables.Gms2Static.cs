using System.Xml.Linq;

namespace Ms2.Ui.Items;

/// <summary>
/// The GMS2 client's roll range of an item's static group (CItemVariationTable::GetStatRollRange and GetStatRollGrade of group 1, GMS2_64
/// @0x1403b0ab0, @0x1403b1f80), which holds the option of the item's main row. The item's staticMakeType picks the source: 2 the formula of
/// its option pick row (<see cref="Gms2StaticFormula"/>), 0 the row of itemoption/option/static/. No item of the data has 1.
/// </summary>
public sealed partial class ItemOptionTables
{
    /// <summary>A stat (or, with -1, a special) of a static row: the least value (or rate, in thousandths) and what a roll adds to it, and the row's hidden additions
    /// (OptionStatStatic::LoadHidden, GMS2_64 @0x14037d240): <paramref name="HiddenAdd"/> and <paramref name="HiddenFactor"/>, a whole number.</summary>
    sealed record StaticRow(int Stat, int Value, int ValueSpread, int Rate, int RateSpread, int HiddenAdd, int HiddenFactor, int Special = 0);

    /// <summary>The per-install cache's piece of the static rows, each row read when it is asked for (2 MB of XML).</summary>
    const string StaticRowPiece = "itemoptionstatic";
    Rows<List<StaticRow>> staticRows;
    Rows<List<StaticRow>> StaticRows()
    {
        if (Volatile.Read(ref staticRows) is { } rows) return rows;
        rows = StoreOf() is { } store ? new(FromStore(store, StaticRowPiece, IndexStaticRows)) : new(ParseStaticRows());
        return Interlocked.CompareExchange(ref staticRows, rows, null) ?? rows;
    }
    Dictionary<int, byte[]> IndexStaticRows() => Rows<List<StaticRow>>.Index(ParseStaticRows());

    Dictionary<int, List<StaticRow>> ParseStaticRows()
    {
        var rows = new Dictionary<int, List<StaticRow>>();
        foreach (var e in Gms2Rows("itemoption/option/static/"))
        {
            int code = Int(e, "code");
            if (code == 0) continue;
            var list = new List<StaticRow>();
            foreach (var group in Gms2RandomValues(e).GroupBy(v => (v.Stat, v.Special)))
            {
                int value = 0, valueSpread = 0, rate = 0, rateSpread = 0;
                foreach (var v in group)
                {
                    bool isRate = IsRate(v);
                    int spread = SpreadOf(v, isRate);
                    if (isRate) (rate, rateSpread) = (v.Min, spread); else (value, valueSpread) = (v.Min, spread);
                }
                var (add, factor) = Hidden(e, group.Key.Stat);
                list.Add(new StaticRow(group.Key.Stat, value, valueSpread, rate, rateSpread, add, factor, group.Key.Special));
            }
            if (list.Count > 0) rows.TryAdd(StaticKey(code, Int(e, "grade")), list);
        }
        return rows;
    }

    /// <summary>The value is a rate (in thousandths): what its attribute says, not the option's usual kind.</summary>
    bool IsRate(RandomValue v) => (v.Stat != -1 ? IsStatRate(v.Stat) : IsSpecialRate(v.Special)) != v.OtherKind;

    /// <summary>What a roll adds to the least value of a row.</summary>
    int SpreadOf(RandomValue v, bool rate) => v.HasRange ? v.Max - v.Min : Gms2Spread(v.Stat != -1 ? StatOptionName(v.Stat) : SpecialOption(v.Special), v.Min, rate);

    /// <summary>The hidden addition and factor an option row has for a stat (OptionStatStatic::LoadHidden, GMS2_64 @0x14037d240). The factor counts
    /// as a whole number (cvttss2si @0x14037d330).</summary>
    static (int Add, int Factor) Hidden(XElement e, int stat)
    {
        if (HiddenName(stat) is not { } name) return (0, 0);
        double factor = 0;
        if (name != "bap")
            double.TryParse((string)e.Attribute(name + "calibrationfactor_rate_base"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out factor);
        return (Int(e, "hidden" + name + "add_value_base"), (int)factor);
    }

    /// <summary>The name a stat's hidden additions have in the rows (GetHiddenValue, GMS2_64 @0x14037d2f0), null for a stat without.</summary>
    static string HiddenName(int stat) => stat switch { 4 => "hp", 0x14 => "ndd", 0x1b or 0x1c => "wap", 0x21 => "bap", _ => null };

    /// <summary>CItemOptionData::AddHidden (GMS2_64 @0x1403869b0, @0x140386e40): a whole number above 0 (an option has no other) takes the row's hidden factor and
    /// addition, while the stat's HiddenStatAdd features are on.</summary>
    float AddHidden(StaticRow row, float amount)
    {
        long whole = (long)amount;
        if (amount - whole > 0.000001f) return amount;
        return AddHidden(row.Stat, whole, row.HiddenAdd, row.HiddenFactor);
    }

    long AddHidden(int stat, long value, int add, int factor)
    {
        if (value <= 0 || HiddenName(stat) is not { } name || !HiddenOn(name is "hp" or "ndd" ? "HiddenStatAdd02" : "HiddenStatAdd01")) return value;
        return (factor > 0 ? value * factor : value) + add;
    }

    bool HiddenOn(string own) => LobbyFeatures.IsEnabledByName(packs, own) || LobbyFeatures.IsEnabledByName(packs, "HiddenStatAdd03")
        || LobbyFeatures.IsEnabledByName(packs, "HiddenStatAdd04");

    /// <summary>The stats an option pick row gives the static group (static_value, then static_rate of table/itemoptionpick.xml), by
    /// optionPickID and grade: a name with a formula number that is not 0. No row has a special.</summary>
    List<(int Stat, bool Rate)> StaticFormulas(int id, int grade)
    {
        _ = picks.Value;
        return staticFormulas.GetValueOrDefault((id, grade));
    }

    // Filled by ParsePicks, before picks.Value is published.
    readonly Dictionary<(int Id, int Grade), List<(int Stat, bool Rate)>> staticFormulas = new();

    List<(int Stat, bool Rate)> ReadStaticFormulas(XElement e)
    {
        var list = new List<(int, bool)>();
        foreach (bool rate in new[] { false, true })
        {
            var tokens = ((string)e.Attribute(rate ? "static_rate" : "static_value") ?? "").Split(',');
            for (int i = 0; i + 1 < tokens.Length; i += 2)
                if (tokens[i].Length != 0 && FindStatByName(tokens[i]) is var s and not -1 && ItemData.Atoi(tokens[i + 1]) != 0) list.Add((s, rate));
        }
        return list;
    }

    /// <summary>GetStatRollRange of the static group: the least and the most of a stat, in what its text shows (a rate in percent). (0, 0) when
    /// nothing says.</summary>
    public (float Min, float Max) Gms2StaticRange(ItemData d, int rank, int stat)
    {
        if (d == null) return (0, 0);
        if (d.StaticMakeType == 2)
        {
            var formulas = StaticFormulas(d.OptionId, rank);
            int at = formulas?.FindIndex(f => f.Stat == stat) ?? -1;
            if (at < 0) return (0, 0);
            if (formulas[at].Rate)
            {
                // the client leaves the fraction here (@0x1403b0ab0), which its text would show as 0.1%
                var (least, most) = Gms2StaticFormula.RateRange(stat, ItemOptionConstantFormula.Of(d), d.OptionRandom);
                return (Percent(least), Percent(most));
            }
            var (min, max) = Gms2StaticFormula.Range(stat, ItemOptionConstantFormula.Of(d), d.OptionRandom, rank, (ushort)d.LevelLimit);
            return (min, max);
        }
        if (d.StaticMakeType != 0 || StaticRowOf(d, rank, stat) is not { } row) return (0, 0);
        return row.Value > 0 || row.ValueSpread > 0 ? (AddHidden(row, row.Value), AddHidden(row, row.Value + row.ValueSpread))
            : row.Rate > 0 || row.RateSpread > 0 ? (AddHidden(row, row.Rate * 0.1f), AddHidden(row, (row.Rate + row.RateSpread) * 0.1f)) : (0, 0);
    }

    /// <summary>GetStatRollGrade of the static group: a level 50 item's option at the top of its range. <paramref name="amount"/> is the
    /// option's rate (a fraction) or value.</summary>
    public bool Gms2StaticHigh(ItemData d, int rank, int stat, float amount)
    {
        if (d == null || (ushort)d.LevelLimit < 50) return false;
        if (d.StaticMakeType == 2)
        {
            if (StaticFormulas(d.OptionId, rank)?.Contains((stat, true)) == true)
                return amount >= Gms2StaticFormula.RateRange(stat, ItemOptionConstantFormula.Of(d), d.OptionRandom).Max;
            return amount >= Gms2StaticRange(d, rank, stat).Max;
        }
        if (d.StaticMakeType != 0 || StaticRowOf(d, rank, stat) is not { } row) return false;
        float top = row.Value > 0 || row.ValueSpread > 0 ? row.Value + row.ValueSpread : (row.Rate + row.RateSpread) * 0.001f;
        return Thousandths(amount) >= Thousandths(AddHidden(row, top));
    }

    StaticRow StaticRowOf(ItemData d, int rank, int stat) =>
        d.StaticId != 0 && StaticRows().TryGetValue(StaticKey(d.StaticId, rank), out var rows) ? rows.Find(r => r.Stat == stat) : null;
}
