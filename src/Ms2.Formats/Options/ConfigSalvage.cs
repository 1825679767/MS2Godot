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
