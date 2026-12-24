using System.Globalization;
using System.Net;
using System.Text;

namespace Ms2.Ui.Hud;

/// <summary>
/// Web addresses in another player's chat line as links (our own addition; the client shows them as plain text). Only
/// http and https addresses become links, and a click never opens anything by itself: the chat window asks first with the
/// full address in a box (<see cref="MessengerController"/>), and only its OK hands the address to the system browser.
/// Another player wrote the address, so it may be made to deceive: only one <see cref="Check"/> takes becomes a link, and
/// the box shows, and the browser gets, exactly the ASCII form it returns, with the site on a line of its own.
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

    /// <summary>A longer address (as the box shows it) stays plain text: the confirm box draws this many characters whole on
    /// a 1280x720 screen.</summary>
    public const int MaxLength = 350;

    // the html of a run is longer than its address where a character is an entity ("&amp;")
    const int MaxRun = MaxLength * 5;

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
                if (end - i <= MaxRun && (end = TrimEnd(html, i + scheme, end)) > i + scheme)
                {
                    string run = html.Substring(i, end - i);
                    string address = WebUtility.HtmlDecode(run);
                    if (Check(address) != null)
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

    /// <summary>The address a <see cref="Event"/> link field carries, as <see cref="Check"/> gives it, or null when it does not
    /// take it.</summary>
    public static string Address(string field)
    {
        if (string.IsNullOrEmpty(field)) return null;
        string address;
        try { address = Uri.UnescapeDataString(field); }
        catch (UriFormatException) { return null; }
        return Check(address);
    }

    /// <summary>
    /// <paramref name="address"/> in the one form the box shows and the browser gets, or null when it must stay text. Taken
    /// are http and https addresses of a host name or an IP address. The form is ASCII only: a host in another alphabet is
    /// its "xn--" name, so a look-alike letter shows, and the rest has every other character as %XX. Not taken:
    /// <list type="bullet">
    /// <item>user info or anything that can read as it ("https://www.google.com@evil.example"): an '@' or a '%' before the
    /// path, also in a full width form;</item>
    /// <item>white space, control, direction, zero width, private and unassigned characters, and '\\' (some programs read
    /// it as '/');</item>
    /// <item>a host longer than a name can be, with an empty part, or a number that is not a plain IPv4 address;</item>
    /// <item>an address of the player's own computer or network (<see cref="IsOwnNetwork"/>);</item>
    /// <item>a form longer than <see cref="MaxLength"/>, or one the browser call would change again.</item>
    /// </list>
    /// </summary>
    public static string Check(string address)
    {
        if (string.IsNullOrEmpty(address) || address.Length > MaxLength) return null;
        int scheme = SchemeLength(address, 0);
        if (scheme == 0) return null;
        for (int i = 0; i < address.Length; i++)
        {
            if (address[i] == '\\') return null;
            switch (CharUnicodeInfo.GetUnicodeCategory(address, i))
            {
                case UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse
                    or UnicodeCategory.OtherNotAssigned or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator:
                    return null;
            }
            if (char.IsHighSurrogate(address[i])) i++;
        }
        int path = address.AsSpan(scheme).IndexOfAny('/', '?', '#');
        var authority = path < 0 ? address.AsSpan(scheme) : address.AsSpan(scheme, path);
        if (authority.IndexOfAny("@%\uFF20\uFE6B\uFF05\uFE6A") >= 0) return null;
        try
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.UserInfo.Length > 0) return null;
            string host = u.IdnHost;
            if (u.HostNameType == UriHostNameType.IPv6) host = "[" + host.Trim('[', ']') + "]";
            else if (u.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4) || !IsHostName(host, u.HostNameType)) return null;
            if (IsOwnNetwork(host)) return null;
            string target = u.Scheme + "://" + host + (u.IsDefaultPort ? "" : ":" + u.Port.ToString(CultureInfo.InvariantCulture))
                + u.GetComponents(UriComponents.PathAndQuery | UriComponents.Fragment, UriFormat.UriEscaped);
            if (target.Length > MaxLength || target.AsSpan().IndexOfAnyExceptInRange('!', '~') >= 0) return null;
            return WebPage.Target(target) == target ? target : null;
        }
        catch (Exception e) when (e is UriFormatException or ArgumentException) { return null; }   // a host with no ASCII form
    }

    /// <summary>The player's own computer or network: another player has no page there to show, but a router or a local
    /// program answers to a plain address.</summary>
    static bool IsOwnNetwork(string host)
    {
        if (!IPAddress.TryParse(host, out var ip))
        {
            string name = host.TrimEnd('.');
            return name.IndexOf('.') < 0 || name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        }
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length == 16) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal || ip.Equals(IPAddress.IPv6Any);
        return b[0] is 0 or 10 or 127 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and < 128);
    }

    static bool IsHostName(string host, UriHostNameType type)
    {
        if (host.Length is 0 or > 253) return false;
        int part = 0;
        foreach (char c in host)
        {
            if (c == '.') { if (part == 0) return false; part = 0; continue; }
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_') || ++part > 63) return false;
        }
        // a last part that starts with a digit is an IP address to a browser ("0x7f.1"), so it must be one here too
        return part > 0 && (type == UriHostNameType.IPv4 || !char.IsAsciiDigit(host[^part]));
    }

    /// <summary>The link field for <paramref name="address"/>: '%', ',', quotes, '&amp;', angle brackets, spaces and
    /// control characters as %XX, everything else as it is (<see cref="Address"/> reads it back exactly).</summary>
    public static string Encode(string address)
    {
        var sb = new StringBuilder(address.Length + 8);
        foreach (char c in address)
        {
            if (c is '%' or ',' or '\'' or '"' or '&' or '<' or '>' or ' ' || char.IsControl(c))
                sb.Append(Uri.EscapeDataString(c.ToString()));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>The message the confirm box shows for an address <see cref="Check"/> gave: our question, the site (the host
    /// and a port other than the scheme's own) and the full address (html: both as entities).</summary>
    public static string ConfirmText(string target) =>
        "Open this address in your web browser?\n\nSite: " + WebUtility.HtmlEncode(new Uri(target).Authority) + "\n\n" + WebUtility.HtmlEncode(target);

    // "http://" or "https://" at i (any case): its length, else 0
    static int SchemeLength(string s, int i)
    {
        if (string.Compare(s, i, "https://", 0, 8, StringComparison.OrdinalIgnoreCase) == 0) return 8;
        if (string.Compare(s, i, "http://", 0, 7, StringComparison.OrdinalIgnoreCase) == 0) return 7;
        return 0;
    }

    // past a kept tag: an anchor through its "</a>", any other tag through its '>'
    internal static int SkipTag(string s, int i)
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

    // the ';' at i ends an entity ("&amp;", "&#33;"), so it is part of a character of the address
    static bool ClosesEntity(string s, int start, int i)
    {
        for (int k = i - 1, least = Math.Max(start, i - 10); k >= least; k--)
        {
            if (s[k] == '&') return k < i - 1;
            if (!char.IsAsciiLetterOrDigit(s[k]) && s[k] != '#') return false;
        }
        return false;
    }

    // a sentence's closing punctuation is not part of the address; a ')' only while it closes more than the address opened
    static int TrimEnd(string s, int start, int end)
    {
        int unopened = 0;   // ')' less '(' in the address
        for (int i = start; i < end; i++) unopened += s[i] == ')' ? 1 : s[i] == '(' ? -1 : 0;
        for (; end > start; end--)
        {
            char c = s[end - 1];
            if (c == ';' && ClosesEntity(s, start, end - 1)) break;
            if (c is '.' or ',' or ';' or ':' or '!' or '?' or ']' or '}') continue;
            if (c != ')' || unopened <= 0) break;
            unopened--;
        }
        return end;
    }
}
