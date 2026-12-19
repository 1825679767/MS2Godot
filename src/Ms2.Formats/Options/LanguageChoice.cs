using System.Globalization;

namespace Ms2.Formats.Options;

/// <summary>
/// The language a data set runs in. The client has one region (its "-locale", DAT_143ab0248) and applies the saved languageIndex
/// unchecked (CGameOption::LoadLanguageOption gameoption.cpp:1821-1849), so it has no case of one options file used with the data of
/// two regions; ours does. The pick belongs to the region the data is (KR, NA, ...): it is kept beside the options file as
/// "&lt;region&gt;=&lt;index&gt;" lines (<see cref="Parse"/>, <see cref="Format"/>), and a data set with no pick of its own asks
/// (<see cref="Decide"/>) instead of inheriting the index another region's data was run with. What is offered is the region's
/// table/gameoptionlocale.xml row (CLocaleLanguage::GetLocaleData @0x14064f070) limited to the languages the data has strings for.
/// </summary>
public static class LanguageChoice
{
    /// <summary>The languages this data set offers: the row's languages that have a string folder in the data; a missing row offers
    /// every language with strings; none left offers the region's own.</summary>
    public static int[] Offered(GameOptionLocale.Row row, int region, Func<int, bool> hasStrings)
    {
        var list = new List<int>();
        if (row == null || row.Languages.Length == 0)
        {
            for (int l = 0; l < 8; l++) if (hasStrings(l)) list.Add(l);
        }
        else
        {
            foreach (var code in row.Languages)
            {
                int l = GameOptionLocale.LanguageByCode(code, -1);
                if (l >= 0 && !list.Contains(l) && hasStrings(l)) list.Add(l);
            }
        }
        if (list.Count == 0) list.Add(region);
        return list.ToArray();
    }

    /// <summary>The pick a fresh options file would hold, when offered: the NA region's follows the system UI language
    /// (gameoption.cpp:1840-1844, GetLanguageFromLangId @0x1406518d0), any other the region's own language (Unk_LgState reset
    /// gameoptionstruct.cpp:2466-2490); else the first offered.</summary>
    public static int Preselect(int region, int[] offered, int windowsLangId)
    {
        int pick = region == 2 ? GameOptionLocale.LanguageFromLangId(windowsLangId) : region;
        return Array.IndexOf(offered, pick) >= 0 ? pick : offered[0];
    }

    /// <param name="Language">The language to run with.</param>
    /// <param name="Ask">The player has not chosen on this data set: show the pick (<see cref="Language"/> is the preselection).</param>
    /// <param name="Record">Keep <see cref="Language"/> as this data set's pick without asking.</param>
    /// <summary>The language index the KMS row (and so a KMS run's options file) holds.</summary>
    const int KoreanIndex = 0;

    public readonly record struct Decision(int Language, bool Ask, bool Record);

    /// <summary>What a data set starts with. <paramref name="chosen"/> is its recorded pick (null when none); a recorded pick the data
    /// no longer offers counts as none. A data set offering one language has nothing to ask. An install from before the picks
    /// (no pick file, an options file the player's own) keeps a saved language that is the data's own pick, and is asked once,
    /// starting on its saved language, otherwise.</summary>
    public static Decision Decide(int[] offered, int preselected, int? chosen, bool pickFileExists, bool optionsFileSaved, int saved)
    {
        if (chosen is { } c && Array.IndexOf(offered, c) >= 0) return new Decision(c, false, false);
        if (offered.Length == 1) return new Decision(offered[0], false, true);
        if (!pickFileExists && optionsFileSaved)
        {
            // an install from before the picks: its saved index is kept only where it is what the data would pick anyway; any other
            // one (a KMS run's Korean index meeting a global copy that also offers Korean, or a language the player did choose) is
            // asked once, starting on the saved language when the data offers it, so no choice is lost and none is carried across regions
            if (saved == preselected) return new Decision(saved, false, true);
            // (the Korean index is what a KMS run saves, so on a global copy it is no sign of a choice made there: not preselected)
            if (saved != KoreanIndex && Array.IndexOf(offered, saved) >= 0) return new Decision(saved, true, false);
        }
        return new Decision(preselected, true, false);
    }

    /// <summary>The pick file's text: one "&lt;region code&gt;=&lt;language index&gt;" per line.</summary>
    public static Dictionary<string, int> Parse(string text)
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0 || !int.TryParse(line[(eq + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int index)) continue;
            d[line[..eq].Trim().ToUpperInvariant()] = index;
        }
        return d;
    }

    public static string Format(Dictionary<string, int> picks) =>
        string.Concat(picks.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value.ToString(CultureInfo.InvariantCulture) + "\n"));

    /// <summary>The name a language is shown with in its own tongue (the pick screen's buttons).</summary>
    public static string NativeName(int language) => language switch
    {
        0 => "\uD55C\uAD6D\uC5B4",   // Korean
        1 => "\u65E5\u672C\u8A9E",   // Japanese
        2 => "English",
        3 => "\u4E2D\u6587",           // Chinese
        4 => "Français",
        5 => "Deutsch",
        6 => "Português",
        7 => "Español",
        _ => GameOptionLocale.LanguageCode(language),
    };
}
