using Ms2.Ui.Phone;
using static Ms2.Ui.Items.ItemTooltipLayout;

namespace Ms2.Ui.Items;

/// <summary>An item on a details panel. It says what the item's tooltip says and takes it from the same members; only the hints for
/// a mouse and a keyboard are left out. What is better or worse than the worn item stands on the attribute's own line.</summary>
public static class ItemSheet
{
    const uint Better = 0x7be04a, Worse = 0xff7a6e, Unmet = 0xff6a5e, Lost = 0xa0a8b4;
    const string Mark = "gauge:";

    /// <param name="under">The line below the name.</param>
    /// <param name="onlyWorn">The heading of the attributes only the worn item has.</param>
    public static void Fill(PhoneSheet sheet, IReadOnlyDictionary<string, object> d, string under, string onlyWorn)
    {
        sheet.Name = PhoneMarkup.Text(Str(d, "itemName"));
        sheet.NameColor = RowColor((int)Num(d, "itemGrade")) ?? PhoneKit.White;
        sheet.Under = under ?? "";
        var facts = Facts(d, out bool unmet);
        if (unmet) sheet.UnderColor = Unmet;
        var limits = PhoneMarkup.Plain(Str(d, "notExchange"), PhoneKit.White);
        sheet.Limit = limits.Count > 0 ? Words(limits[0]) : "";      // the others stand in the list

        var lines = sheet.Lines;
        Stat(lines, Map(d, "statDescription"));
        var status = PhoneMarkup.Titled(Str(d, "itemStatus"), PhoneKit.White);
        Gauge(status, Str(d, "itemEnchantExpString"));
        Changes(status, lines, facts, List(d, "itemCompare"), onlyWorn);
        lines.AddRange(status);
        lines.AddRange(PhoneMarkup.Titled(Str(d, "itemSocket"), PhoneKit.White));
        lines.AddRange(PhoneMarkup.Titled(Str(d, "itemMerge"), PhoneKit.White));
        if (List(d, "itemStatusSet") is { } sets) foreach (object s in sets) Set(lines, ItemTooltipLayout.Text(s));
        else Set(lines, Str(d, "itemStatusSet"));
        var pet = PhoneMarkup.Titled(Str(d, "petEvolution"), PhoneKit.White);
        Gauge(pet, Str(d, "petEvolutionGauge"));
        lines.AddRange(pet);

        // the texts: a line above the first one parts them from the attributes
        int texts = lines.Count;
        foreach (string member in new[] { "itemDescription", "itemGuideDescription", "itemQuestInfo", "extraComment", "itemDamage", "itemLockInfo",
            "ugcItemLimitRegister", "itemUsePeriod", "designOrgItemName", "itemCreateTime" })
            lines.AddRange(PhoneMarkup.Plain(Str(d, member), PhoneKit.White));
        Colours(lines, d);
        Rows(lines, List(d, "itemPackageList"));
        Rows(lines, List(d, "itemBreakIngredientList"));
        lines.AddRange(facts);
        lines.AddRange(limits.Skip(1).Select(l => l with { Runs = Dim(l.Runs) }));
        lines.AddRange(PhoneMarkup.Plain(Str(d, "itemSellPrice"), PhoneKit.White));
        if (texts > 0 && texts < lines.Count) lines[texts] = lines[texts] with { Parted = true };
    }

    static string Words(PhoneLine l) => string.Concat(l.Runs.Select(r => r.Text));

    static PhoneRun[] Dim(IReadOnlyList<PhoneRun> runs) => runs.Select(r => r.Color == PhoneKit.White ? r with { Color = PhoneKit.Quiet } : r).ToArray();

    /// <summary>The item's level, what it asks for and its kind.</summary>
    static List<PhoneLine> Facts(IReadOnlyDictionary<string, object> d, out bool unmet)
    {
        unmet = false;
        var lines = new List<PhoneLine>();
        foreach (object o in List(d, "extraDescription") ?? Array.Empty<object>())
        {
            if (o is not IReadOnlyDictionary<string, object> row) continue;
            bool red = Str(row, "color").TrimStart('#').Equals("ff4040", StringComparison.OrdinalIgnoreCase);
            unmet |= red;
            lines.AddRange(PhoneMarkup.Plain(Str(row, "text"), red ? Unmet : PhoneKit.Quiet));
        }
        return lines;
    }

    static void Stat(List<PhoneLine> lines, IReadOnlyDictionary<string, object> s)
    {
        if (s == null) return;
        if (Num(s, "type") != 2) { lines.AddRange(PhoneMarkup.Plain(Str(s, "text"), PhoneKit.White, PhoneLineKind.Main)); return; }
        string min = Str(s, "min"), max = Str(s, "max");
        lines.Add(new PhoneLine(PhoneLineKind.Main, PhoneMarkup.Text(Str(s, "title")), PhoneKit.White, min == max ? min : min + "~" + max));
    }

    /// <summary>The value of the bar in a text, at the right of the line the bar belongs to.</summary>
    static void Gauge(List<PhoneLine> lines, string value)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            string words = Words(lines[i]);
            int at = words.IndexOf(Mark, StringComparison.Ordinal);
            if (at < 0) continue;
            if (words.Trim() == Mark)
            {
                if (i > 0 && value.Length > 0) lines[i - 1] = lines[i - 1] with { Right = value };
                lines.RemoveAt(i);
            }
            else lines[i] = new PhoneLine(lines[i].Kind, words.Remove(at, Mark.Length).Trim(), lines[i].Runs[0].Color, value);
            return;
        }
    }

    /// <summary>Puts each change on the line of its attribute. What gets less without a line, the worn item alone has.</summary>
    static void Changes(List<PhoneLine> status, List<PhoneLine> before, List<PhoneLine> facts, IReadOnlyList<object> rows, string onlyWorn)
    {
        if (rows == null) return;
        List<PhoneLine> lost = new(), more = new();
        foreach (object o in rows)
        {
            if (o is not IReadOnlyDictionary<string, object> row) continue;
            bool up = Yes(row, "up");
            string name = PhoneMarkup.Text(Str(row, "statName")), number = Str(row, "statValue") is { Length: > 0 } v ? v : Str(row, "statRate");
            number = (up ? "+" : "-") + number;
            uint color = up ? Better : Worse;
            if (On(status) || On(before) || On(facts)) continue;
            (up ? more : lost).Add(new PhoneLine(PhoneLineKind.Main, name, Lost, number, color));

            bool On(List<PhoneLine> lines)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Kind != PhoneLineKind.Main && lines != facts || lines[i].Right != null || !Names(Words(lines[i]), name)) continue;
                    lines[i] = lines[i] with { Right = number, RightColor = color };
                    return true;
                }
                return false;
            }
        }
        if (lost.Count + more.Count == 0) return;
        // below the attributes, above what enchanting gives
        int at = status.FindIndex(1 < status.Count ? 1 : 0, l => l.Kind == PhoneLineKind.Head && l.Runs[0].Color != PhoneKit.White && !Bonus(l));
        if (at < 0) at = status.Count;
        if (lost.Count > 0) lost.Insert(0, new PhoneLine(PhoneLineKind.Small, onlyWorn, PhoneKit.Quiet));
        status.InsertRange(at, more.Concat(lost));
    }

    /// <summary>The bonus attributes' own colour.</summary>
    static bool Bonus(PhoneLine l) => l.Runs[0].Color == 0x91a8ff;

    /// <summary>Whether a line is this attribute's: its name, then a number.</summary>
    static bool Names(string line, string name)
    {
        if (name.Length == 0 || !line.StartsWith(name, StringComparison.Ordinal)) return false;
        for (int i = name.Length; i < line.Length; i++)
        {
            char c = line[i];
            if (c is ' ' or ':' or '\u00a0') continue;
            return c is '+' or '-' || char.IsDigit(c);
        }
        return false;
    }

    /// <summary>A set: its name, its pieces as one text and what each number of them gives.</summary>
    static void Set(List<PhoneLine> into, string html)
    {
        var all = PhoneMarkup.Titled(html, PhoneKit.White);
        int i = 0;
        for (; i < all.Count && !Titles(i); i++)
            if (all[i].Kind == PhoneLineKind.Small && i > 0) break; else into.Add(all[i] with { Kind = PhoneLineKind.Head });
        var pieces = new List<PhoneRun>();
        for (; i < all.Count && all[i].Kind != PhoneLineKind.Main && !Titles(i); i++) Join(pieces, all[i].Runs, ", ");
        if (pieces.Count > 0) into.Add(new PhoneLine(PhoneLineKind.Small, pieces));
        while (i < all.Count)
        {
            var given = new List<PhoneRun>(all[i++].Runs);
            string between = ": ";
            for (; i < all.Count && all[i].Kind == PhoneLineKind.Main; i++, between = ", ") Join(given, all[i].Runs, between);
            into.Add(new PhoneLine(PhoneLineKind.Small, given));
        }

        // a line with rows below it, after the name
        bool Titles(int n) => n > 0 && n + 1 < all.Count && all[n].Kind != PhoneLineKind.Main && all[n + 1].Kind == PhoneLineKind.Main;
    }

    static void Join(List<PhoneRun> into, IReadOnlyList<PhoneRun> runs, string between)
    {
        if (into.Count > 0) into[^1] = into[^1] with { Text = into[^1].Text + between };
        foreach (var r in runs)
            if (into.Count > 0 && into[^1].Color == r.Color) into[^1] = r with { Text = into[^1].Text + r.Text }; else into.Add(r);
    }

    static void Colours(List<PhoneLine> lines, IReadOnlyDictionary<string, object> d)
    {
        if (Map(d, "customizeColorData") is { } data)
        {
            uint? paint = Map(data, "color") is { } c && c.ContainsKey("visibleColor") ? (uint)Num(c, "visibleColor") & 0xffffff : null;
            uint? second = Map(data, "color") is { } both && both.ContainsKey("visibleColor2") ? (uint)Num(both, "visibleColor2") & 0xffffff : null;
            string desc = PhoneMarkup.Text(Str(data, "desc"));
            if (paint != null || desc.Length > 0)
                lines.Add(new PhoneLine(PhoneLineKind.Socket, desc, PhoneKit.White, icon: paint == null ? null : "") { Paint = paint, Paint2 = second });
        }
        lines.AddRange(PhoneMarkup.Plain(Str(d, "customizeColor"), PhoneKit.White));
    }

    static void Rows(List<PhoneLine> lines, IReadOnlyList<object> rows)
    {
        if (rows == null) return;
        foreach (object o in rows)
            if (o is IReadOnlyDictionary<string, object> row)
                lines.Add(new PhoneLine(PhoneLineKind.Socket, PhoneMarkup.Text(Str(row, "itemName")), RowColor((int)Num(row, "itemGrade")) ?? PhoneKit.White,
                    icon: Str(row, "iconPath")));
    }
}
