using System.Globalization;
using System.Text;

namespace Ms2.Ui.Hud;

/// <summary>A chat line without its markup, for places that show one line in one colour.</summary>
public static class ChatPlainText
{
    /// <summary>The text and the colour (0xRRGGBB) most of its letters have, white without one.</summary>
    public static (string Text, uint Color) Read(string html)
    {
        var text = new StringBuilder();
        var open = new Stack<uint>();
        var letters = new Dictionary<uint, int>();
        uint now = 0xFFFFFF;
        html ??= "";
        for (int i = 0; i < html.Length;)
        {
            char c = html[i];
            if (c == '<' && html.IndexOf('>', i) is var end and > 0)
            {
                var tag = html.AsSpan(i + 1, end - i - 1);
                if (tag.StartsWith("font", StringComparison.OrdinalIgnoreCase)) { open.Push(now); now = ColorOf(tag) ?? now; }
                else if (tag.StartsWith("/font", StringComparison.OrdinalIgnoreCase)) { if (open.Count > 0) now = open.Pop(); }
                else if (tag.StartsWith("br", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("/p", StringComparison.OrdinalIgnoreCase)) Space(text);
                i = end + 1;
                continue;
            }
            if (c == '&' && Entity(html, i, out char meant, out int length)) (c, i) = (meant, i + length);
            else i++;
            if (char.IsWhiteSpace(c)) { Space(text); continue; }
            text.Append(c);
            letters[now] = letters.GetValueOrDefault(now) + 1;
        }
        (uint color, int most) = (0xFFFFFFu, 0);
        foreach (var (rgb, n) in letters) if (n > most) (color, most) = (rgb, n);
        return (text.ToString().TrimEnd(), color);
    }

    /// <summary>The first line of a text, without its markup.</summary>
    public static string FirstLine(string html)
    {
        html ??= "";
        int end = html.Length;
        foreach (string stop in new[] { "\\n", "\n", "<br", "<BR" })
            if (html.IndexOf(stop, StringComparison.Ordinal) is var at and > 0) end = Math.Min(end, at);
        return Read(html[..end]).Text;
    }

    static void Space(StringBuilder text) { if (text.Length > 0 && text[^1] != ' ') text.Append(' '); }

    static uint? ColorOf(ReadOnlySpan<char> tag)
    {
        int at = tag.IndexOf("color", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var rest = tag[at..];
        int sharp = rest.IndexOf('#');
        return sharp > 0 && rest.Length >= sharp + 7
            && uint.TryParse(rest.Slice(sharp + 1, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb) ? rgb : null;
    }

    static bool Entity(string html, int at, out char meant, out int length)
    {
        foreach (var (name, c) in Entities)
            if (string.CompareOrdinal(html, at, name, 0, name.Length) == 0) { (meant, length) = (c, name.Length); return true; }
        (meant, length) = ('&', 1);
        return false;
    }

    static readonly (string, char)[] Entities = [("&lt;", '<'), ("&gt;", '>'), ("&amp;", '&'), ("&quot;", '"'), ("&apos;", '\''), ("&nbsp;", ' ')];
}
