using System.Globalization;
using Ms2.Formats.Pack;
using Ms2.Ui;

namespace Ms2.Formats.World;

/// <summary>
/// The loading screen tips (CLoadingDescriptionTable: string/&lt;lang&gt;/loadingdescription.xml, &lt;tip id locale startTime endTime
/// text&gt;). GetRandomTip picks one of the tips whose period holds now ("0-0-0-0-0-0" = always), at random. LoadXml
/// (0x14144eab0) reads each text, turns "\n" into a line break and resolves its object words
/// (CReservedWordTable::ReplaceObjectWords) once, as it loads.
/// </summary>
public sealed class LoadingTipTable
{
    readonly List<(DateTime? start, DateTime? end, string text)> tips = new();
    public int Count => tips.Count;

    /// <param name="locale">The data's region (LobbyFeatures.LocaleOf); rows of another locale are skipped.</param>
    /// <param name="words">The reserved word table the texts are resolved with; null leaves them as written.</param>
    public LoadingTipTable(PackSet packs, GameStrings text, ReservedWords words = null, string locale = "KR")
    {
        var seen = new HashSet<string>();
        // each file's tips are folded by id as the client folds them (FUN_14028faa0: the higher feature wins, an own-locale row
        // beats an empty one), then the preferred language's row of an id wins over the next file's
        foreach (var file in text.RowFiles("loadingdescription", "tip"))
            foreach (var t in FeatureElements.Collect(packs, file, e => (string)e.Attribute("id") ?? "",
                         e => (string)e.Attribute("feature") ?? "", e => (string)e.Attribute("locale") ?? ""))
            {
                var loc = (string)t.Attribute("locale");
                if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, locale, StringComparison.OrdinalIgnoreCase)) continue;
                var id = (string)t.Attribute("id");
                if (id == null || !seen.Add(id)) continue;
                var s = (string)t.Attribute("text");
                if (string.IsNullOrEmpty(s)) continue;
                tips.Add((Time((string)t.Attribute("startTime")), Time((string)t.Attribute("endTime")), Resolve(s.Replace("\\n", "\n"), words)));
            }
    }

    /// <summary>Tips given as (startTime, endTime, text) rows in the data's "yyyy-M-d-H-m-s" form (made-up rows, for tests).</summary>
    public LoadingTipTable(IEnumerable<(string Start, string End, string Text)> rows)
    {
        foreach (var (start, end, text) in rows) tips.Add((Time(start), Time(end), text));
    }

    static string Resolve(string s, ReservedWords words) => words == null ? s : words.ReplaceObjectWords(s);

    static DateTime? Time(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var p = s.Split('-').Select(x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0).ToArray();
        if (p.Length < 3 || p[0] == 0) return null;
        try { return new DateTime(p[0], p[1], p[2], p.Length > 3 ? p[3] : 0, p.Length > 4 ? p[4] : 0, p.Length > 5 ? p[5] : 0); }
        catch { return null; }
    }

    public IEnumerable<string> Candidates(DateTime now) =>
        tips.Where(t => (t.start == null || now >= t.start) && (t.end == null || now <= t.end)).Select(t => t.text);

    /// <summary>GetRandomTip: <paramref name="now"/> is CMsTime now(_time64(0)) (loadingdescription.cpp:134-150), the PC's
    /// clock read in the server's zone, which the caller gives (this assembly has no zone); null = the PC's clock and zone.</summary>
    public string Pick(Random rng, DateTime? now = null)
    {
        var c = Candidates(now ?? DateTime.Now).ToList();
        if (c.Count == 0) return "";
        int at = rng.Next(c.Count);
        if (!TouchWords.On) return c[at];
        // ours, for a finger: a tip about a key or a click it has not gives way to another one
        var first = TouchWords.Swapped(c[at]);
        for (var tip = first; ; tip = TouchWords.Swapped(c[at = rng.Next(c.Count)]))
        {
            if (!TouchWords.NamesMouse(tip) && !TouchWords.NamesKey(tip)) return tip;
            c.RemoveAt(at);
            if (c.Count == 0) return first;
        }
    }
}
