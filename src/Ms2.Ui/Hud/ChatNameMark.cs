using System.Text;

namespace Ms2.Ui.Hud;

/// <summary>
/// The player's own name in what other players write in chat: whether a line calls the player, and the mark its html gets.
/// Our own addition (the client draws such a line as any other). Every chat window shows the html that
/// <see cref="ChatHtml.Line"/> makes, so one mark there serves them all.
/// </summary>
public static class ChatNameMark
{
    /// <summary>Lines stay as the client draws them.</summary>
    public const int Off = 0;
    /// <summary>The name alone is drawn in <see cref="Color"/> (default).</summary>
    public const int Name = 1;
    /// <summary>The whole text of the line is drawn in <see cref="Color"/>.</summary>
    public const int Line = 2;

    /// <summary>The mark's colour, unlike each chat colour of the client's data (table/colorconstants.xml).</summary>
    public const string Color = "#FF8000";

    /// <summary>The shortest name that is looked for: one letter alone is a word of its own too often.</summary>
    public const int MinLength = 2;

    const string Open = "<font color='" + Color + "'>", Close = "</font>";

    // What may follow a Korean name within its word: nim or ssi, or the i of a name that ends in a consonant, then a particle:
    // a ya i ga eun neun eul reul ui do man rang irang wa gwa hante ege kke hago kkeseo hanteseo egeseo buteo kkaji cheoreom
    // boda yo. Other letters make it another word.
    static readonly string[] Honorifics = { "\uB2D8", "\uC528", "\uC774" };
    static readonly string[] Particles =
    {
        "\uC544", "\uC57C", "\uC774", "\uAC00", "\uC740", "\uB294", "\uC744", "\uB97C", "\uC758", "\uB3C4", "\uB9CC",
        "\uB791", "\uC774\uB791", "\uC640", "\uACFC", "\uD55C\uD14C", "\uC5D0\uAC8C", "\uAED8", "\uD558\uACE0",
        "\uAED8\uC11C", "\uD55C\uD14C\uC11C", "\uC5D0\uAC8C\uC11C", "\uBD80\uD130", "\uAE4C\uC9C0", "\uCC98\uB7FC", "\uBCF4\uB2E4", "\uC694",
    };

    /// <summary>A stored mode: 0..2 or off, name, line; anything else is the default.</summary>
    public static int Parse(string value) => value?.Trim().ToLowerInvariant() switch
    {
        "0" or "off" => Off,
        "2" or "line" => Line,
        _ => Name,
    };

    /// <summary>Whether a line of this chat type by another player can call the player: what players write, but not the
    /// player's own sent whisper (type 4).</summary>
    public static bool Applies(int type) => type != 4 && PlayerText.IsPlayerChatType(type);

    /// <summary>Whether <paramref name="html"/> (a player's chat text after <see cref="PlayerText.Chat"/>) has the name as a
    /// word of its own, outside its tags and links.</summary>
    public static bool Names(string html, string name)
    {
        string shown = Shown(name);
        return shown != null && html != null && Find(html, shown, 0) >= 0;
    }

    /// <summary><paramref name="html"/> with the mark of <paramref name="mode"/>; the same string when it does not name the
    /// player.</summary>
    public static string Mark(string html, string name, int mode)
    {
        if (mode is not (Name or Line) || html == null || Shown(name) is not { } shown) return html;
        int at = Find(html, shown, 0);
        if (at < 0) return html;
        if (mode == Line) return Open + html + Close;
        var sb = new StringBuilder(html.Length + 64);
        int copied = 0;
        for (; at >= 0; at = Find(html, shown, copied))
        {
            sb.Append(html, copied, at - copied).Append(Open).Append(html, at, shown.Length).Append(Close);
            copied = at + shown.Length;
        }
        return sb.Append(html, copied, html.Length - copied).ToString();
    }

    // the name as a chat line's html has it
    static string Shown(string name) => name is { Length: >= MinLength } ? PlayerText.Escape(name) : null;

    static int Find(string s, string name, int i)
    {
        while (i < s.Length)
        {
            if (s[i] == '<') { i = ChatWebLinks.SkipTag(s, i); continue; }
            if (string.Compare(s, i, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0 && IsWord(s, i, i + name.Length)) return i;
            i = s[i] == '&' ? SkipEntity(s, i) : i + 1;
        }
        return -1;
    }

    // past "&lt;" and the like, whose letters are none of the text; a lone '&' is one character
    static int SkipEntity(string s, int i)
    {
        int end = i + 1;
        while (end < s.Length && end - i <= 8 && (char.IsAsciiLetterOrDigit(s[end]) || s[end] == '#')) end++;
        return end < s.Length && end > i + 1 && s[end] == ';' ? end + 1 : i + 1;
    }

    static bool IsWord(string s, int start, int end)
    {
        if (start > 0 && char.IsLetterOrDigit(s[start - 1]) && (IsHangul(s[start]) || !IsHangul(s[start - 1]))) return false;
        if (end >= s.Length || !char.IsLetterOrDigit(s[end])) return true;
        if (!IsHangul(s[end])) return false;
        if (!IsHangul(s[end - 1])) return true;      // a Latin name with a Korean ending right behind it
        int stop = end;
        while (stop < s.Length && char.IsLetterOrDigit(s[stop])) stop++;
        var rest = s.AsSpan(end, stop - end);
        foreach (string h in Honorifics)
            if (rest.StartsWith(h, StringComparison.Ordinal)) { rest = rest[h.Length..]; break; }
        if (rest.IsEmpty) return true;
        foreach (string p in Particles)
            if (rest.SequenceEqual(p)) return true;
        return false;
    }

    static bool IsHangul(char c) => c is >= '\uAC00' and <= '\uD7A3' or >= '\u3131' and <= '\u318E';
}
