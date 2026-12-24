using System.Text;

namespace Ms2.Formats.Text;

/// <summary>
/// The item searches' text form (FUN_1413fa9b0, unit_1413f9810.cpp:522): a Hangul syllable becomes its compatibility jamo
/// (U+AC00 is U+3131 U+314F), so a half typed syllable finds its name; everything else stays. Deliberately not the client's
/// for the other languages: it goes through code page 1361 (Johab), where every character that page lacks is the same '?' and
/// a symbol or Hanja is cut into jamo, so any two names in Thai or simplified Chinese of one length are equal and an accented letter
/// matches every other one. Here a character only matches itself. The text is composed first (NFC), as an accent may come as a
/// character of its own. <see cref="Lower"/> folds the case of every language, the client's (CStringW::MakeLower in the C
/// locale) only A-Z.
/// </summary>
public static class JamoSearchText
{
    // the compatibility letters in the order of a syllable's initial (19), medial (21) and final (27) indices
    const string Initials = "\u3131\u3132\u3134\u3137\u3138\u3139\u3141\u3142\u3143\u3145\u3146\u3147\u3148\u3149\u314a\u314b\u314c\u314d\u314e";
    const string Medials = "\u314f\u3150\u3151\u3152\u3153\u3154\u3155\u3156\u3157\u3158\u3159\u315a\u315b\u315c\u315d\u315e\u315f\u3160\u3161\u3162\u3163";
    const string Finals = "\u3131\u3132\u3133\u3134\u3135\u3136\u3137\u3139\u313a\u313b\u313c\u313d\u313e\u313f\u3140\u3141\u3142\u3144\u3145\u3146\u3147\u3148\u314a\u314b\u314c\u314d\u314e";

    static bool IsSyllable(char c) => c >= 0xac00 && c <= 0xd7a3;

    /// <summary>FUN_1413fa9b0: the text's jamo form; the text itself when it holds no syllable.</summary>
    public static string Of(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (Ascii.IsValid(text)) return text;     // most names of the global data, looked at a block at a time
        text = Composed(text);
        int i = 0;
        while (i < text.Length && !IsSyllable(text[i])) i++;
        if (i == text.Length) return text;
        var sb = new StringBuilder(text.Length * 3).Append(text, 0, i);
        for (; i < text.Length; i++)
        {
            if (!IsSyllable(text[i])) { sb.Append(text[i]); continue; }
            int k = text[i] - 0xac00;
            sb.Append(Initials[k / 588]).Append(Medials[k % 588 / 28]);
            if (k % 28 > 0) sb.Append(Finals[k % 28 - 1]);
        }
        return sb.ToString();
    }

    /// <summary>The text with its combining marks and conjoining jamo composed. A text with half a surrogate pair, which
    /// Normalize refuses, stays as it is.</summary>
    static string Composed(string text)
    {
        bool check = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c < 0x300) continue;     // nothing below combines
            check = true;
            if (!char.IsSurrogate(c)) continue;
            if (!char.IsHighSurrogate(c) || i + 1 == text.Length || !char.IsLowSurrogate(text[i + 1])) return text;
            i++;
        }
        return check && !text.IsNormalized() ? text.Normalize() : text;
    }

    /// <summary>The text in lower case, letter by letter whatever the system's language; the text itself when nothing changes.</summary>
    public static string Lower(string s)
    {
        if (s == null) return "";
        if (Ascii.IsValid(s)) return s.ToLowerInvariant();
        int i = 0;
        while (i < s.Length && char.ToLowerInvariant(s[i]) == s[i]) i++;
        if (i == s.Length) return s;
        var c = s.ToCharArray();
        for (; i < c.Length; i++) c[i] = char.ToLowerInvariant(c[i]);
        return new string(c);
    }
}
