using System.Text;

namespace Ms2.Formats.Options;

/// <summary>
/// Cuts the text of a damaged settings file (the engine's ConfigFile form: <c>[section]</c>, <c>key=value</c>, <c>;</c>
/// comments, values over several lines) into its entries, so each can be read on its own. The engine's reader stops at the
/// first error and gives nothing after it.
/// </summary>
public static class ConfigSalvage
{
    /// <summary>The longest entry looked for, so an opening quote or bracket without its end costs no more than this per line.</summary>
    const int MaxEntry = 1 << 16;

    /// <summary>The file's bytes as text: UTF-8 with bad bytes replaced, without a byte order mark.</summary>
    public static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');

    /// <summary>True for a file that has a NUL byte: no save writes one, a write that was cut off by a power loss can leave
    /// them. The engine's reader skips them and reports no error.</summary>
    public static bool HasNul(ReadOnlySpan<byte> bytes) => bytes.IndexOf((byte)0) >= 0;

    /// <summary>
    /// Offers every entry to <paramref name="take"/> as (section, the entry's text) in the file's order. An entry whose value
    /// has an open quote or bracket at the line's end is offered up to where that closes; when it never closes or
    /// <paramref name="take"/> refuses it (false), its first line is offered alone and the lines after it are read as entries
    /// of their own. Lines that are neither a section nor an entry are left out. Returns how many entries were taken.
    /// </summary>
    public static int Read(string text, Func<string, string, bool> take)
    {
        int taken = 0;
        string section = "";
        for (int at = 0; at < text.Length;)
        {
            int end = LineEnd(text, at);
            var line = text.AsSpan(at, end - at).Trim();
            int next = end + 1;
            if (line.Length == 0 || line[0] == ';')
            {
            }
            else if (line[0] == '[')
            {
                int close = line.IndexOf(']');
                if (close > 1) section = line[1..close].Trim().ToString();
            }
            else if (line.IndexOf('=') > 0)
            {
                int whole = EntryEnd(text, at);
                if (whole > end && take(section, text[at..whole].Trim()))
                {
                    taken++;
                    next = whole + 1;
                }
                else if (take(section, line.ToString())) taken++;
            }
            at = next;
        }
        return taken;
    }

    /// <summary>True for a one-line <c>key=value</c> entry with a value whose quotes and brackets close.</summary>
    public static bool IsWholeLine(string entry)
    {
        int eq = entry.IndexOf('=');
        return eq > 0 && !string.IsNullOrWhiteSpace(entry[(eq + 1)..]) && entry.AsSpan().IndexOfAny('\n', '\r', '\0') < 0
            && EntryEnd(entry, 0) == entry.Length;
    }

    /// <summary>True for a section name of plain characters, which every reader of the file takes for the same name.</summary>
    public static bool IsPlainSection(string section) => section.Length > 0 && section.AsSpan().IndexOfAnyExcept(NameChars) < 0;

    /// <summary>
    /// Takes a one-line <c>key=value</c> entry whose value is a number, true, false or one quoted text, the only values the
    /// settings are saved as; <paramref name="plain"/> is the entry without a comment after the value. The engine's reader also
    /// takes constructor calls there (<c>Object(...)</c>, <c>Resource(...)</c>): one with a script in it runs that script as soon
    /// as the file is loaded, so a file from somebody else may hold nothing but plain entries.
    /// </summary>
    public static bool TryPlainEntry(string entry, out string plain)
    {
        plain = null;
        int eq = entry.IndexOf('=');
        if (eq <= 0) return false;
        var key = entry.AsSpan(0, eq).Trim();
        var value = entry.AsSpan(eq + 1).Trim();
        if (key.Length == 0 || key.IndexOfAnyExcept(NameChars) >= 0 || value.Length == 0) return false;
        int end;
        if (value[0] == '"')
        {
            end = 1;
            while (end < value.Length && value[end] != '"')
            {
                if (char.IsControl(value[end])) return false;
                end += value[end] == '\\' ? 2 : 1;
            }
            if (end >= value.Length) return false;
            end++;
        }
        else
        {
            int comment = value.IndexOf(';');
            end = (comment < 0 ? value : value[..comment]).TrimEnd().Length;
            var word = value[..end];
            if (word is not ("true" or "false") && !IsNumber(word)) return false;
        }
        var rest = value[end..].TrimStart();
        if (rest.Length > 0 && rest[0] != ';') return false;
        plain = string.Concat(key, "=", value[..end]);
        return true;
    }

    static readonly System.Buffers.SearchValues<char> NameChars =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-./");

    /// <summary>A number as the engine's reader takes it: digits with a minus, a fraction and an exponent.</summary>
    static bool IsNumber(ReadOnlySpan<char> word)
    {
        int i = word.Length > 0 && word[0] == '-' ? 1 : 0;
        if (!Digits(word, ref i)) return false;
        if (i < word.Length && word[i] == '.')
        {
            i++;
            Digits(word, ref i);
        }
        if (i < word.Length && word[i] is ('e' or 'E'))
        {
            i++;
            if (i < word.Length && word[i] is ('+' or '-')) i++;
            if (!Digits(word, ref i)) return false;
        }
        return i == word.Length;

        static bool Digits(ReadOnlySpan<char> word, ref int i)
        {
            int from = i;
            while (i < word.Length && char.IsAsciiDigit(word[i])) i++;
            return i > from;
        }
    }

    static bool IsBreak(char c) => c is '\n' or '\r' or '\0';

    static int LineEnd(string text, int at)
    {
        while (at < text.Length && !IsBreak(text[at])) at++;
        return at;
    }

    /// <summary>Where the entry that starts at <paramref name="at"/> ends: the first line end outside quotes and brackets, or
    /// -1 when there is none.</summary>
    static int EntryEnd(string text, int at)
    {
        int depth = 0;
        bool quoted = false;
        int stop = (int)Math.Min(text.Length, (long)at + MaxEntry);
        for (int i = at; i < stop; i++)
        {
            char c = text[i];
            if (c == '\0') return quoted || depth > 0 ? -1 : i;
            if (quoted)
            {
                if (c == '\\') i++;
                else if (c == '"') quoted = false;
                continue;
            }
            switch (c)
            {
                case '"': quoted = true; break;
                case '[' or '{' or '(': depth++; break;
                case ']' or '}' or ')': if (depth > 0) depth--; break;
                case '\n' or '\r': if (depth == 0) return i; break;
            }
        }
        return stop == text.Length && !quoted && depth == 0 ? stop : -1;
    }
}
