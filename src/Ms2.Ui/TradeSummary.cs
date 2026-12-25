using System.Globalization;
using System.Text;
using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>
/// The trade summary box (this port's own feature, not in the client): before the final trade confirm (SendTradeMode13) the
/// player sees what they give and get, the items with their counts, enchant and limit break levels and the mesos, with a
/// line when the other side changed its offer since the player first locked, and one when the player gets nothing. Built
/// from the trade window's own state only (the slots the server filled and the side mesos of mode 10), so it works on any
/// server. The texts are this port's own English.
/// </summary>
public static class TradeSummary
{
    /// <summary>One offered item: what identifies it for the change check.</summary>
    public readonly record struct Entry(int ItemId, uint Count, int Enchant, int LimitBreak, int Rarity, long Uid)
    {
        public static Entry Of(Item item) =>
            new(item.ItemId, item.Count, item.EnchantLevel, item.UnlimitedEnchantLevel, item.Rarity, item.Uid);
    }

    /// <summary>One side's offer: its items in slot order (empty slots left out) and its mesos.</summary>
    public sealed record Offer(IReadOnlyList<Entry> Items, long Meso)
    {
        public static readonly Offer Empty = new(Array.Empty<Entry>(), 0);

        public bool IsEmpty => Items.Count == 0 && Meso == 0;

        public static Offer Of(IEnumerable<Item> slots, long meso) =>
            new(slots.Where(i => i != null).Select(Entry.Of).ToArray(), meso);
    }

    public const string Title = "Check the trade before you confirm.";
    public const string GiveHeader = "You give";
    public const string GetHeader = "You get";
    public const string NothingLine = "Nothing";
    public const string ChangedWarning = "The other side changed its offer since you first locked.";
    public const string GetNothingWarning = "You get nothing in this trade.";
    public const string NoRoomWarning = "Your bag is too full for all of this. What does not fit may be lost.";
    public const string NewTag = "(new)";
    public const string RemovedHeader = "No longer offered:";

    const string HeaderColor = "#ffd200";
    const string WarnColor = "#ff6464";

    /// <summary>The offer changed: another item set (slot order aside, so a re-added item in another slot is the same
    /// offer) or other mesos.</summary>
    public static bool Changed(Offer atLock, Offer now)
    {
        if (atLock == null || now == null) return false;
        if (atLock.Meso != now.Meso) return true;
        return Missing(atLock.Items, now.Items).Count > 0 || Missing(now.Items, atLock.Items).Count > 0;
    }

    /// <summary>The entries of <paramref name="from"/> that <paramref name="other"/> does not hold (as a multiset).</summary>
    public static List<Entry> Missing(IReadOnlyList<Entry> from, IReadOnlyList<Entry> other)
    {
        var left = other.ToList();
        var missing = new List<Entry>();
        foreach (var e in from)
        {
            int i = left.IndexOf(e);
            if (i >= 0) left.RemoveAt(i);
            else missing.Add(e);
        }
        return missing;
    }

    /// <summary>The box's line budget: the message box wraps its text at about 38 characters a line, 22 px a line, and
    /// at 1280x720 (the UI scales with the window, so at every size) holds 29 lines with its Yes and No on the screen
    /// (TradeSummaryBoxTests measures the real box).</summary>
    public const int MaxLines = 28;
    /// <summary>The characters a line is counted at: fewer than the box fits, so a row is never counted shorter than it
    /// wraps (the item table's longest names, 70 characters, wrap to 2 lines and count 3).</summary>
    public const int CharsPerLine = 34;
    /// <summary>The "no longer offered" line names items while it stays within this many lines.</summary>
    public const int RemovedLines = 4;

    /// <summary>
    /// The box text (html, lines joined by br): the title, what the player gives, what the player gets (its mesos with the
    /// fee the window shows), and the warnings. <paramref name="getAtLock"/> is the other side's offer when the player first
    /// locked (null: never locked, no change line); items new since then are tagged, items no longer offered listed on one
    /// line. Identical items stack into one row ("x3"). The whole text keeps to <see cref="MaxLines"/> lines: the item rows
    /// that do not fit end their side in one "and N more" row (the trade window holds them all), so a long offer, the
    /// longest names or a scammer's add and take back churn never push the box's buttons off the screen.
    /// <paramref name="feeNote"/> follows the fee as the window's fee text has it (s_vip_reduce_fee for a VIP), when given.
    /// <paramref name="noRoom"/>: the own bag does not take all of it (<see cref="TradeBagRoom"/>).
    /// </summary>
    public static string Text(Offer give, Offer get, Offer getAtLock, long getFee, Func<Entry, string> name,
        Func<int, uint> rarityColor = null, string feeNote = null, bool noRoom = false)
    {
        give ??= Offer.Empty;
        get ??= Offer.Empty;
        bool changed = Changed(getAtLock, get);
        var added = changed ? Missing(get.Items, getAtLock.Items) : new List<Entry>();
        var removed = changed ? Missing(getAtLock.Items, get.Items) : new List<Entry>();
        long? mesoWas = changed && getAtLock.Meso != get.Meso ? getAtLock.Meso : null;

        var giveRows = Rows(give, null, name, rarityColor);
        var getRows = Rows(get, added, name, rarityColor);
        string giveMeso = MesoLine(give.Meso, 0, null, null);
        string getMeso = MesoLine(get.Meso, getFee, feeNote, mesoWas);
        bool giveNothing = give.IsEmpty, getNothing = get.IsEmpty && mesoWas == null;
        string removedLine = removed.Count > 0 ? RemovedLine(Stack(removed.Select(e => (e, false))), name) : null;
        var tail = new List<string>();
        if (changed || get.IsEmpty || noRoom) tail.Add("");
        if (changed) tail.Add(Color(ChangedWarning, WarnColor));
        if (get.IsEmpty) tail.Add(Color(GetNothingWarning, WarnColor));
        if (noRoom) tail.Add(Color(NoRoomWarning, WarnColor));

        // what the item rows may take: the budget less every other line
        int budget = MaxLines - Lines(Title) - Lines(GiveHeader) - Lines(GetHeader)
                     - (giveNothing ? 1 : 0) - (getNothing ? 1 : 0) - Lines(giveMeso) - Lines(getMeso) - Lines(removedLine)
                     - tail.Sum(Lines);
        int giveNeed = Need(giveRows), getNeed = Need(getRows);
        int giveBudget = budget - getNeed;    // all of the other side shown: this side has the rest
        if (giveNeed + getNeed > budget)
        {
            int half = budget / 2;
            giveBudget = giveNeed <= half ? giveNeed : getNeed <= budget - half ? budget - getNeed : half;
        }

        var lines = new List<string> { Title, Color(GiveHeader, HeaderColor) };
        if (giveNothing) lines.Add(NothingLine);
        Fit(lines, giveRows, giveBudget);
        if (giveMeso != null) lines.Add(giveMeso);
        lines.Add(Color(GetHeader, HeaderColor));
        if (getNothing) lines.Add(NothingLine);
        Fit(lines, getRows, budget - giveBudget);
        if (getMeso != null) lines.Add(getMeso);
        if (removedLine != null) lines.Add(removedLine);
        lines.AddRange(tail);
        return string.Join("<br>", lines);
    }

    /// <summary>"and N more": the rows left out.</summary>
    public static string More(int n) => "and " + n.ToString(CultureInfo.InvariantCulture) + " more";

    /// <summary>The lines <paramref name="html"/> is counted at: its text (tags left out, an entity one character) at
    /// <see cref="CharsPerLine"/> a line, at least 1; 0 for null.</summary>
    public static int Lines(string html)
    {
        if (html == null) return 0;
        int n = 0;
        for (int i = 0; i < html.Length; i++)
        {
            char ch = html[i];
            if (ch == '<' && html.IndexOf('>', i) is int close and >= 0) { i = close; continue; }
            if (ch == '&' && html.IndexOf(';', i) is int semi and >= 0 && semi - i <= 8) i = semi;
            n++;
        }
        return Math.Max(1, (n + CharsPerLine - 1) / CharsPerLine);
    }

    static int Need(List<(string Line, bool New)> rows) => rows.Sum(r => Lines(r.Line));

    /// <summary>The rows within <paramref name="budget"/> lines; when they do not all fit, the first that do and one "and N
    /// more" row (tagged new when a row it stands for is).</summary>
    static void Fit(List<string> lines, List<(string Line, bool New)> rows, int budget)
    {
        if (Need(rows) <= budget)
        {
            foreach (var r in rows) lines.Add(r.Line);
            return;
        }
        int used = 1, shown = 0;    // the more row's line
        while (shown < rows.Count && used + Lines(rows[shown].Line) <= budget) used += Lines(rows[shown++].Line);
        for (int i = 0; i < shown; i++) lines.Add(rows[i].Line);
        bool newLeft = rows.Skip(shown).Any(r => r.New);
        lines.Add(More(rows.Count - shown) + (newLeft ? " " + Color(NewTag, WarnColor) : ""));
    }

    /// <summary>"No longer offered: A x1, B x2 and N more", naming the items that fit in <see cref="RemovedLines"/>
    /// lines (at least the count: "No longer offered: N items").</summary>
    static string RemovedLine(List<(Entry Entry, bool New)> rows, Func<Entry, string> name)
    {
        var names = rows.Select(r => ItemLine(r.Entry, name, null)).ToList();
        for (int k = names.Count; k > 0; k--)
        {
            string line = RemovedHeader + " " + string.Join(", ", names.Take(k)) + (k < names.Count ? " " + More(names.Count - k) : "");
            if (Lines(line) <= RemovedLines) return Color(line, WarnColor);
        }
        return Color(RemovedHeader + " " + rows.Count.ToString(CultureInfo.InvariantCulture) + (rows.Count == 1 ? " item" : " items"), WarnColor);
    }

    /// <summary>Identical entries (item, levels, rarity and the new tag) as one row with their counts summed, in first-seen
    /// order.</summary>
    static List<(Entry Entry, bool New)> Stack(IEnumerable<(Entry Entry, bool New)> items)
    {
        var rows = new List<(Entry Entry, bool New)>();
        foreach (var (e, isNew) in items)
        {
            int i = rows.FindIndex(r => r.New == isNew && r.Entry.ItemId == e.ItemId && r.Entry.Enchant == e.Enchant
                                        && r.Entry.LimitBreak == e.LimitBreak && r.Entry.Rarity == e.Rarity);
            if (i < 0) rows.Add((e, isNew));
            else rows[i] = (rows[i].Entry with { Count = rows[i].Entry.Count + e.Count }, isNew);
        }
        return rows;
    }

    /// <summary>A side's item rows, stacked, the ones in <paramref name="added"/> tagged new.</summary>
    static List<(string Line, bool New)> Rows(Offer offer, List<Entry> added, Func<Entry, string> name, Func<int, uint> rarityColor)
    {
        var tagged = added?.ToList();
        return Stack(offer.Items.Select(e =>
            {
                int i = tagged?.IndexOf(e) ?? -1;
                if (i >= 0) tagged.RemoveAt(i);
                return (e, i >= 0);
            }))
            .Select(r => (ItemLine(r.Entry, name, rarityColor) + (r.New ? " " + Color(NewTag, WarnColor) : ""), r.New))
            .ToList();
    }

    /// <summary>The side's mesos with the fee (and its note) and what they were; null for no mesos and no change.</summary>
    static string MesoLine(long meso, long fee, string feeNote, long? was)
    {
        if (meso == 0 && was == null) return null;
        string line = Mesos(meso);
        if (fee > 0) line += " (fee " + Group(fee) + ")" + (string.IsNullOrEmpty(feeNote) ? "" : " " + feeNote);
        if (was is long w) line += " " + Color("(was " + Group(w) + ")", WarnColor);
        return line;
    }

    /// <summary>"Name x3 +12, limit break 2": the count always, the levels when above 0.</summary>
    public static string ItemLine(Entry e, Func<Entry, string> name, Func<int, uint> rarityColor)
    {
        string n = PlayerText.Escape(name?.Invoke(e) ?? "");
        if (n.Length == 0) n = "Item " + e.ItemId.ToString(CultureInfo.InvariantCulture);
        if (rarityColor != null) n = Color(n, "#" + (rarityColor(e.Rarity) & 0xffffff).ToString("x6", CultureInfo.InvariantCulture));
        var sb = new StringBuilder(n);
        sb.Append(" x").Append(e.Count.ToString(CultureInfo.InvariantCulture));
        if (e.Enchant > 0) sb.Append(" +").Append(e.Enchant.ToString(CultureInfo.InvariantCulture));
        if (e.LimitBreak > 0) sb.Append(e.Enchant > 0 ? ", " : " ").Append("limit break ").Append(e.LimitBreak.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    public static string Mesos(long meso) => Group(meso) + " mesos";

    static string Group(long n) => NumberText.Group(n.ToString(CultureInfo.InvariantCulture));

    static string Color(string text, string color) => $"<font color='{color}'>{text}</font>";
}
