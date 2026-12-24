namespace Ms2.Ui.Phone;

/// <summary>Where a long word of a Latin alphabet can be broken when no line holds it: after a hyphen or a stroke that it has, or
/// before the last consonant in front of a vowel, which is the common rule of German and Portuguese. Letters that make one sound stay
/// together. Other scripts break anywhere and are left alone.</summary>
public static class WordBreak
{
    const string Vowels = "aeiouyäöüáàâãéêíóôõú";
    // the last consonants that go to the next line as one
    static readonly string[] Units = ["schl", "schm", "schn", "schr", "schw", "sch", "ch", "ck", "ph", "th", "qu", "lh", "nh", "bl", "br", "cl", "cr", "dr", "fl", "fr", "gl", "gr", "pl", "pr", "tr"];
    const int Least = 3;        // letters on either side

    static bool IsVowel(char c) => Vowels.Contains(char.ToLowerInvariant(c));

    /// <summary>The word can be broken before this letter.</summary>
    static bool CanBreak(string word, int at)
    {
        if (at < Least || word.Length - at < Least) return false;
        if (word[at - 1] is '-' or '/') return true;
        int vowel = at;
        while (vowel < word.Length && !IsVowel(word[vowel])) { if (!char.IsLetter(word[vowel])) return false; vowel++; }
        if (vowel == at || vowel == word.Length) return false;
        int first = at;
        while (first > 0 && !IsVowel(word[first - 1])) { if (!char.IsLetter(word[first - 1])) return false; first--; }
        if (first == 0) return false;
        int unit = 1;
        foreach (var u in Units)
            if (u.Length > unit && vowel - first >= u.Length && string.Compare(word, vowel - u.Length, u, 0, u.Length, StringComparison.OrdinalIgnoreCase) == 0) unit = u.Length;
        return at == vowel - unit;
    }

    /// <summary>The word in as few pieces as fit, evenly long when two do; whole when it fits or has no place to break.</summary>
    public static IReadOnlyList<string> Pieces(string word, Func<string, bool> fits, Func<string, double> width)
    {
        var pieces = new List<string>();
        while (!fits(word) && word.All(c => c < 0x2e80))
        {
            int best = -1;
            double least = double.MaxValue;
            bool both = false;
            for (int i = Least; i <= word.Length - Least; i++)
            {
                if (!CanBreak(word, i) || !fits(Head(word, i))) continue;
                bool two = fits(word[i..]);
                double w = Math.Max(width(Head(word, i)), width(word[i..]));
                if (word[i - 1] is '-' or '/') w /= 4;      // its own mark comes first
                if (two ? !both || w < least : !both) (best, least, both) = (i, w, two);
            }
            if (best < 0) break;
            pieces.Add(Head(word, best));
            word = word[best..];
        }
        pieces.Add(word);
        return pieces;
    }

    static string Head(string word, int at) => word[at - 1] is '-' or '/' ? word[..at] : word[..at] + "-";
}
