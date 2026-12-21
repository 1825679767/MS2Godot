using System.Net;
using System.Text;

namespace Ms2.Ui.Hud;

/// <summary>
/// Web addresses in another player's chat line as links (our own addition; the client shows them as plain text). Only
/// http and https addresses become links, and a click never opens anything by itself: the chat window asks first with the
/// full address in a box (<see cref="MessengerController"/>), and only its OK hands the address to the system browser.
/// The link is an "event:" link like the client's own chat links, so the click takes the same TextEvent.LINK path (the
/// movie forwards a name it does not know as "hyperLinkLeft" with the whole link text, <see cref="Prefix"/>); its one
/// field is the address with the characters a link field or an html attribute cannot hold written as %XX
/// (<see cref="Encode"/>), read back by <see cref="Address"/>. The client's ban lists run first and are kept: a name the
/// URL ban list masks (banUrl.xml, FilterReservedWords: .com, .net, .org ... on Korean data, none on GMS2) leaves no
/// valid address, so that run stays text as the filter left it.
/// </summary>
public static class ChatWebLinks
{
    /// <summary>The link event name: 'event:chatWebLink,{encoded address}'.</summary>
    public const string Event = "chatWebLink";

    /// <summary>The link text the movie forwards (as "hyperLinkLeft", the name it gives every link it does not know) up to
    /// the encoded address.</summary>
    public const string Prefix = Event + ",";

    /// <summary>Longer runs stay plain text.</summary>
    public const int MaxLength = 2048;

    /// <summary>
    /// <paramref name="html"/> (a player's chat text after <see cref="PlayerText.Chat"/>: its only tags are the kept item
    /// links and emoticons, every other "&lt;" and "&gt;" is an entity) with each http or https address outside those tags
    /// wrapped in an underlined <see cref="Event"/> link. Text without "://" comes back as the same string.
    /// </summary>
    public static string Linkify(string html)
    {
        if (string.IsNullOrEmpty(html) || html.IndexOf("://", StringComparison.Ordinal) < 0) return html ?? "";
        StringBuilder sb = null;
        int copied = 0, i = 0;
        while (i < html.Length)
        {
            char c = html[i];
            if (c == '<') { i = SkipTag(html, i); continue; }
            if ((c == 'h' || c == 'H') && (i == 0 || !char.IsLetterOrDigit(html[i - 1])) && SchemeLength(html, i) is int scheme and > 0)
            {
                int end = RunEnd(html, i + scheme);
                end = TrimEnd(html, i + scheme, end);
                if (end - i <= MaxLength && end > i + scheme)
                {
                    string run = html.Substring(i, end - i);
                    string address = WebUtility.HtmlDecode(run);
                    if (WebPage.Target(address) != null && Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Host.Length > 0)
                    {
                        sb ??= new StringBuilder(html.Length + 64);
                        sb.Append(html, copied, i - copied);
                        sb.Append("<a href='event:").Append(Event).Append(',').Append(Encode(address)).Append("'><u>")
                            .Append(run).Append("</u></a>");
                        copied = end;
                    }
                }
                i = Math.Max(end, i + 1);
                continue;
            }
            i++;
        }
        if (sb == null) return html;
        sb.Append(html, copied, html.Length - copied);
        return sb.ToString();
    }

    /// <summary>The address a <see cref="Event"/> link field carries, ready for the browser (<see cref="WebPage.Target"/>),
    /// or null when it is not an http or https address.</summary>
    public static string Address(string field)
    {
        if (string.IsNullOrEmpty(field)) return null;
        string address;
        try { address = Uri.UnescapeDataString(field); }
        catch (UriFormatException) { return null; }
        return WebPage.Target(address);
    }

    /// <summary>The link field for <paramref name="address"/>: '%', ',', quotes, '&amp;', angle brackets, spaces and
    /// control characters as %XX, everything else as it is (<see cref="Address"/> reads it back exactly).</summary>
    public static string Encode(string address)
    {
        var sb = new StringBuilder(address.Length + 8);
        foreach (char c in address)
        {
            if (c is '%' or ',' or '\'' or '"' or '&' or '<' or '>' or ' ' || char.IsControl(c))
                sb.Append('%').Append(((int)c & 0xff).ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>The message the confirm box shows: our question and the full address (html: the address as entities).</summary>
    public static string ConfirmText(string target) =>
        "Open this address in your web browser?\n\n" + WebUtility.HtmlEncode(target ?? "");

    // "http://" or "https://" at i (any case): its length, else 0
    static int SchemeLength(string s, int i)
    {
        if (string.Compare(s, i, "https://", 0, 8, StringComparison.OrdinalIgnoreCase) == 0) return 8;
        if (string.Compare(s, i, "http://", 0, 7, StringComparison.OrdinalIgnoreCase) == 0) return 7;
        return 0;
    }

    // past a kept tag: an anchor through its "</a>", any other tag through its '>'
    static int SkipTag(string s, int i)
    {
        if (i + 2 < s.Length && (s[i + 1] == 'a' || s[i + 1] == 'A') && char.IsWhiteSpace(s[i + 2]))
        {
            int close = s.IndexOf("</a>", i, StringComparison.OrdinalIgnoreCase);
            return close < 0 ? s.Length : close + 4;
        }
        int gt = s.IndexOf('>', i);
        return gt < 0 ? s.Length : gt + 1;
    }

    // the address ends at white space, a tag, a quote, or an escaped angle bracket
    static int RunEnd(string s, int i)
    {
        for (; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"' or '\'') break;
            if (c == '&' && (string.Compare(s, i, "&lt;", 0, 4, StringComparison.OrdinalIgnoreCase) == 0
                || string.Compare(s, i, "&gt;", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)) break;
        }
        return i;
    }

    // a sentence's closing punctuation is not part of the address; a ')' only while it closes more than the address opened
    static int TrimEnd(string s, int start, int end)
    {
        while (end > start)
        {
            char c = s[end - 1];
            if (c is '.' or ',' or ';' or ':' or '!' or '?' or ']' or '}') { end--; continue; }
            if (c == ')' && Count(s, start, end, ')') > Count(s, start, end, '(')) { end--; continue; }
            break;
        }
        return end;
    }

    static int Count(string s, int start, int end, char c)
    {
        int n = 0;
        for (int i = start; i < end; i++) if (s[i] == c) n++;
        return n;
    }
}
