using System.Xml.Linq;

namespace Ms2.Ui.Items;

/// <summary>
/// The GMS2 client's roll range of an item's static group (CItemVariationTable::GetStatRollRange and GetStatRollGrade of group 1, GMS2_64
/// @0x1403b0ab0, @0x1403b1f80), which holds the option of the item's main row. The item's staticMakeType picks the source: 2 the formula of
/// its option pick row (<see cref="Gms2StaticFormula"/>), 0 the row of itemoption/option/static/. No item of the data has 1.
/// </summary>
public sealed partial class ItemOptionTables
{
    /// <summary>A stat of a static row: the least value (or rate, in thousandths) and what a roll adds to it, and the row's hidden additions
    /// (OptionStatStatic::LoadHidden, GMS2_64 @0x14037d240): <paramref name="HiddenAdd"/> and <paramref name="HiddenFactor"/>, a whole number.</summary>
    sealed record StaticRow(int Stat, int Value, int ValueSpread, int Rate, int RateSpread, int HiddenAdd, int HiddenFactor);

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
            if (code == 0 || !FeatureOn(e)) continue;
            var list = new List<StaticRow>();
            foreach (var group in Gms2RandomValues(e).Where(v => v.Stat != -1).GroupBy(v => v.Stat))
            {
                int value = 0, valueSpread = 0, rate = 0, rateSpread = 0;
                foreach (var v in group)
                {
                    bool isRate = IsStatRate(v.Stat) != v.OtherKind;
                    int spread = v.HasRange ? v.Max - v.Min : Gms2Spread(StatOptionName(v.Stat), v.Min, isRate);
                    if (isRate) (rate, rateSpread) = (v.Min, spread); else (value, valueSpread) = (v.Min, spread);
                }
                string hidden = HiddenName(group.Key);
                list.Add(new StaticRow(group.Key, value, valueSpread, rate, rateSpread,
                    hidden == null ? 0 : Int(e, "hidden" + hidden + "add_value_base"), hidden is null or "bap" ? 0 : (int)Number(e, hidden + "calibrationfactor_rate_base")));
            }
            if (list.Count > 0) rows.TryAdd(StaticKey(code, Int(e, "grade")), list);
        }
        return rows;

        static double Number(XElement e, string name) => double.TryParse((string)e.Attribute(name), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double x) ? x : 0;
    }

    /// <summary>The name a stat's hidden additions have in the rows (GetHiddenValue, GMS2_64 @0x14037d2f0), null for a stat without.</summary>
    static string HiddenName(int stat) => stat switch { 4 => "hp", 0x14 => "ndd", 0x1b or 0x1c => "wap", 0x21 => "bap", _ => null };

    /// <summary>CItemOptionData::AddHidden (GMS2_64 @0x1403869b0, @0x140386e40): a whole number that is not 0 takes the row's hidden factor and
    /// addition, while the stat's HiddenStatAdd features are on.</summary>
    float AddHidden(StaticRow row, float amount)
    {
        long whole = (long)amount;
        if (amount - whole > 0.000001f) return amount;
        if (whole == 0 || HiddenName(row.Stat) is not { } name || !HiddenOn(name is "hp" or "ndd" ? "HiddenStatAdd02" : "HiddenStatAdd01")) return whole;
        if (row.HiddenFactor > 0) whole *= row.HiddenFactor;
        return whole + row.HiddenAdd;
    }

    bool HiddenOn(string own) => LobbyFeatures.IsEnabledByName(packs, own) || LobbyFeatures.IsEnabledByName(packs, "HiddenStatAdd03")
        || LobbyFeatures.IsEnabledByName(packs, "HiddenStatAdd04");

    /// <summary>The stats an option pick row gives the static group (static_value of table/itemoptionpick.xml), by optionPickID and grade: a
    /// name with a formula number that is not 0. No row has a static_rate of a main stat.</summary>
    HashSet<(int Id, int Grade, int Stat)> staticFormulas;
    bool HasStaticFormula(int id, int grade, int stat)
    {
        var all = Volatile.Read(ref staticFormulas);
        if (all == null)
        {
            all = new();
            foreach (var e in Root("table/itemoptionpick.xml")?.Elements("itemOptionPick") ?? Enumerable.Empty<XElement>())
            {
                var tokens = ((string)e.Attribute("static_value") ?? "").Split(',');
                for (int i = 0; i + 1 < tokens.Length; i += 2)
                    if (tokens[i].Length != 0 && FindStatByName(tokens[i]) is var s and not -1 && ItemData.Atoi(tokens[i + 1]) != 0)
                        all.Add((Int(e, "optionPickID"), Int(e, "itemGrade"), s));
            }
            Volatile.Write(ref staticFormulas, all);
        }
        return all.Contains((id, grade, stat));
    }

    /// <summary>GetStatRollRange of the static group: the least and the most of a stat, in what its text shows (a rate in percent). (0, 0) when
    /// nothing says.</summary>
    public (float Min, float Max) Gms2StaticRange(ItemData d, int rank, int stat)
    {
        if (d == null) return (0, 0);
        if (d.StaticMakeType == 2)
        {
            if (!HasStaticFormula(d.OptionId, rank, stat)) return (0, 0);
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
        if (d.StaticMakeType == 2) return amount >= Gms2StaticRange(d, rank, stat).Max;
        if (d.StaticMakeType != 0 || StaticRowOf(d, rank, stat) is not { } row) return false;
        float top = row.Value > 0 || row.ValueSpread > 0 ? row.Value + row.ValueSpread : (row.Rate + row.RateSpread) * 0.001f;
        return Thousandths(amount) >= Thousandths(AddHidden(row, top));
    }

    StaticRow StaticRowOf(ItemData d, int rank, int stat) =>
        d.StaticId != 0 && StaticRows().TryGetValue(StaticKey(d.StaticId, rank), out var rows) ? rows.Find(r => r.Stat == stat) : null;
}
