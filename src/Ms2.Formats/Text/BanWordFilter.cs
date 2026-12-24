namespace Ms2.Formats.Text;

/// <summary>
/// One word filter of the server's own ban word list (CBannedWordFilter's TextFilterUnit, commonfiles/dynamicbanwordmanager.cpp:59-66):
/// the lookup of <see cref="BanTextChecker"/> (lower-cased, the longest word at a position, tags skipped) with its own rule for a hit.
/// </summary>
public sealed class BanWordFilter
{
    /// <summary>FilterText's results: 0 no word, 1 the text was changed, 2 the line is not shown.</summary>
    public enum Result { None = 0, Replaced = 1, Dropped = 2 }

    readonly BanTextChecker.Node words = new();

    /// <summary>Adds a word, lower-cased; the same word again takes the later replacement. An empty <paramref name="replacement"/>
    /// drops the whole line. A word without text matches nothing.</summary>
    public void Insert(string word, string replacement)
    {
        if (string.IsNullOrEmpty(word)) return;
        BanTextChecker.Insert(words, word.ToLowerInvariant(), replacement ?? "");
    }

    /// <summary>
    /// CBannedWordFilter::FilterText (@0x140349230): each word from the start on is replaced and the search goes on after its
    /// replacement; a word without a replacement ends it with <see cref="Result.Dropped"/>. <paramref name="result"/> is the text
    /// itself unless it was changed.
    /// </summary>
    public Result Filter(string text, out string result)
    {
        result = text;
        if (string.IsNullOrEmpty(text)) return Result.None;
        string s = text;
        bool changed = false;
        for (int start = 0; BanTextChecker.Find(words, s, start, out int pos, out int len); changed = true)
        {
            string replacement = BanTextChecker.NodeAt(words, s, pos, len).Replacement;
            if (replacement.Length == 0) return Result.Dropped;
            s = BanTextChecker.Splice(s, pos, len, replacement);
            start = pos + replacement.Length;
        }
        if (!changed) return Result.None;
        result = s;
        return Result.Replaced;
    }
}
