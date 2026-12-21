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

    /// <summary>
    /// The box text (html, lines joined by br): the title, what the player gives, what the player gets (its mesos with the
    /// fee the window shows), and the warnings. <paramref name="getAtLock"/> is the other side's offer when the player first
    /// locked (null: never locked, no change line); items new since then are tagged, items no longer offered listed.
    /// </summary>
    public static string Text(Offer give, Offer get, Offer getAtLock, long getFee, Func<Entry, string> name,
        Func<int, uint> rarityColor = null)
    {
        give ??= Offer.Empty;
        get ??= Offer.Empty;
        bool changed = Changed(getAtLock, get);
        var added = changed ? Missing(get.Items, getAtLock.Items) : new List<Entry>();
        var removed = changed ? Missing(getAtLock.Items, get.Items) : new List<Entry>();
        var lines = new List<string> { Title, "" };

        lines.Add(Color(GiveHeader, HeaderColor));
        Side(lines, give, 0, null, name, rarityColor, mesoChangedFrom: null);

        lines.Add("");
        lines.Add(Color(GetHeader, HeaderColor));
        Side(lines, get, getFee, added, name, rarityColor, changed && getAtLock.Meso != get.Meso ? getAtLock.Meso : null);
        if (removed.Count > 0)
        {
            lines.Add(Color(RemovedHeader, WarnColor));
            foreach (var e in removed) lines.Add(Color(ItemLine(e, name, null), WarnColor));
        }

        if (changed || get.IsEmpty) lines.Add("");
        if (changed) lines.Add(Color(ChangedWarning, WarnColor));
        if (get.IsEmpty) lines.Add(Color(GetNothingWarning, WarnColor));
        return string.Join("<br>", lines);
    }

    static void Side(List<string> lines, Offer offer, long fee, List<Entry> added, Func<Entry, string> name,
        Func<int, uint> rarityColor, long? mesoChangedFrom)
    {
        if (offer.IsEmpty && mesoChangedFrom == null)
        {
            lines.Add(NothingLine);
            return;
        }
        var tagged = added?.ToList();
        foreach (var e in offer.Items)
        {
            string line = ItemLine(e, name, rarityColor);
            int i = tagged?.IndexOf(e) ?? -1;
            if (i >= 0)
            {
                tagged.RemoveAt(i);
                line += " " + Color(NewTag, WarnColor);
            }
            lines.Add(line);
        }
        if (offer.Meso != 0 || mesoChangedFrom != null)
        {
            string line = Mesos(offer.Meso);
            if (fee > 0) line += " (fee " + Group(fee) + ")";
            if (mesoChangedFrom is long was) line += " " + Color("(was " + Group(was) + ")", WarnColor);
            lines.Add(line);
        }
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
