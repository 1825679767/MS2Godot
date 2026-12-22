using System.Text;
using System.Text.RegularExpressions;

namespace Ms2.Ui.Hud;

/// <summary>
/// CWebBrowserService (webbrowserservice.cpp): the maview and web api addresses, the address prefixes they expand, the allow
/// list of addresses an in-game browser may show, and the browser manager half, which hands the browser calls to a page backend
/// (<see cref="Pages"/>). The client keeps these in one
/// singleton (g_strMaviewURL, g_strWebApiURL, m_aAllowedURLs); the host keeps one instance for the process.
/// </summary>
public sealed class WebBrowserService
{
    /// <summary>g_strMaviewURL's start value in the client (webbrowserservice.cpp:29), a host inside the developer's network.
    /// Not used here: an address the server never sent stays empty (<see cref="MaviewUrl"/>).</summary>
    public const string DefaultMaviewUrl = "http://ms2plan:8000";
    /// <summary>g_strWebApiURL's start value in the client (webbrowserservice.cpp:28); not used here, as
    /// <see cref="DefaultMaviewUrl"/>.</summary>
    public const string DefaultWebApiUrl = "http://ms2plan:8002";

    /// <summary>g_strMaviewURL: the "maview:" and "search:" prefixes expand to it; OpenBrowser's start page. Empty until the
    /// server sends one: the client starts at <see cref="DefaultMaviewUrl"/>, which no player can reach, so a page on it would
    /// open a dead address.</summary>
    public string MaviewUrl { get; private set; } = "";
    /// <summary>g_strWebApiURL: the "api:" prefix expands to it. Empty until the server sends one, as <see cref="MaviewUrl"/>.</summary>
    public string WebApiUrl { get; private set; } = "";

    /// <summary>Where the one line per prefix goes when an address cannot expand (its base is empty).</summary>
    public Action<string> Log = Console.WriteLine;
    bool loggedMaview, loggedApi;

    /// <summary>The client region (DAT_143ab0248: 0 KR, 1 JP, 2 NA) for <see cref="IsAllowedUrl"/>.</summary>
    public Func<int> Region = () => 0;

    readonly List<Regex> allowed = new();
    readonly HashSet<string> allowedPatterns = new();
    /// <summary>How many patterns the allow list holds (m_aAllowedURLs.GetCount()).</summary>
    public int AllowedCount => allowed.Count;

    /// <summary>CSceneStateGame::OnServerEnter (scenestategame.cpp:2127-2135): the three trailing strings are the maview
    /// address, the web api address and the space-separated allow-list patterns.</summary>
    public void ServerEnter(string maviewUrl, string webApiUrl, string allowedUrls)
    {
        SetMaviewUrl(maviewUrl);
        SetWebApiUrl(webApiUrl);
        AddAllowedUrls(allowedUrls);
    }

    /// <summary>SetMaviewUrl (@0x141b77e50): an empty address keeps the one held.</summary>
    public void SetMaviewUrl(string url) { if (!string.IsNullOrEmpty(url)) MaviewUrl = url; }

    /// <summary>SetWebApiUrl (@0x141b77e90): an empty address keeps the one held.</summary>
    public void SetWebApiUrl(string url) { if (!string.IsNullOrEmpty(url)) WebApiUrl = url; }

    /// <summary>AddAllowedUrls (@0x141b77ed0): each space-separated token is one pattern (CStringT::Tokenize skips runs of
    /// spaces). The client adds the patterns again at every server entry; one match is enough (IsAllowedURL), so a pattern already
    /// held is not added a second time here.</summary>
    public void AddAllowedUrls(string urls)
    {
        if (string.IsNullOrEmpty(urls)) return;
        foreach (string pattern in urls.Split(' ', StringSplitOptions.RemoveEmptyEntries)) AddAllowedUrl(pattern);
    }

    /// <summary>AddAllowedURL (@0x141b77fa0): CAtlRegExp::Parse(pattern, FALSE), case-insensitive. A pattern that does not
    /// parse is not added (the client asserts, line 146, and goes on). True when the list holds the pattern.</summary>
    public bool AddAllowedUrl(string pattern)
    {
        if (allowedPatterns.Contains(pattern)) return true;
        var re = AtlRegExp.Parse(pattern);
        if (re == null) return false;
        allowed.Add(re);
        allowedPatterns.Add(pattern);
        return true;
    }

    /// <summary>IsAllowedURL (@0x141b78090): every address in the NA and JP regions; otherwise one allow-list pattern must
    /// match it (MatchURL @0x141b78140, CAtlRegExp::Match).</summary>
    public bool IsAllowedUrl(string url)
    {
        int region = Region();
        if (region == 2 || region == 1) return true;
        if (url == null) return false;
        foreach (var re in allowed)
            if (AtlRegExp.Match(re, url)) return true;
        return false;
    }

    /// <summary>
    /// ExpandUrlPrefix (@0x141b794e0, webbrowserservice.cpp:474): "maview:" becomes the maview address, "api:" the web api
    /// address, "search:" the maview address plus "/search?q=", "external:" nothing; the rest of the text follows. Any other
    /// address comes back unchanged; a null one gives null (the client leaves its output alone).
    /// A "maview:", "search:" or "api:" address whose base the server never sent gives null, so nothing opens (the client
    /// would expand it to its unreachable start host); the first such address of each base is logged once.
    /// The client copies the rest with strcpy_s into 200 chars: a rest of 200 chars or more ends in the invalid parameter
    /// handler, which is the crash dump handler (minidump.cpp:94). Here the whole rest is kept and nothing ends.
    /// </summary>
    public string ExpandUrlPrefix(string url)
    {
        if (url == null) return null;
        if (url.StartsWith("maview:", StringComparison.Ordinal)) return MaviewUrl.Length == 0 ? NoBase(url, ref loggedMaview) : MaviewUrl + url.Substring(7);
        if (url.StartsWith("api:", StringComparison.Ordinal)) return WebApiUrl.Length == 0 ? NoBase(url, ref loggedApi) : WebApiUrl + url.Substring(4);
        if (url.StartsWith("search:", StringComparison.Ordinal)) return MaviewUrl.Length == 0 ? NoBase(url, ref loggedMaview) : MaviewUrl + "/search?q=" + url.Substring(7);
        if (url.StartsWith("external:", StringComparison.Ordinal)) return url.Substring(9);
        return url;
    }

    string NoBase(string url, ref bool logged)
    {
        if (!logged)
        {
            logged = true;
            Log?.Invoke("web: " + url + " not opened, the server sent no address for its prefix");
        }
        return null;
    }

    /// <summary>CWebBrowserService::kMaxBrowsers (cwebbrowserservice.h:51): IsValidIndex (@0x141b79730) takes 0 to 6.</summary>
    public const int MaxBrowsers = 7;

    /// <summary>The page backend that draws the browsers (COffscreenWebBrowser); null when none is installed, and then no page
    /// shows inside the client (the host sends addresses to the system browser instead).</summary>
    public IWebPages Pages;

    readonly Action<string>[] navigated = new Action<string>[MaxBrowsers];

    static bool IsValidIndex(int id) => (uint)id < MaxBrowsers;

    /// <summary>
    /// OpenBrowser (@0x141b781e0): the page (the maview home when null), the login info (token, window type) and the browser
    /// created or sent to the page, then focused. An index outside 0 to 6 does nothing. With no page and no maview address
    /// from the server the browser opens blank (the client would load its unreachable start host).
    /// </summary>
    public void OpenBrowser(int id, string page, string token, int windowType)
    {
        if (!IsValidIndex(id)) return;
        Pages?.Open(id, page ?? MaviewUrl, token ?? "", windowType);
    }

    /// <summary>Navigate (@0x141b786f0): the browser loads the address.</summary>
    public void Navigate(int id, string url)
    {
        if (IsValidIndex(id)) Pages?.Navigate(id, url ?? "");
    }

    /// <summary>FUN_141b78760 (@0x141b78760), a browser button: 0 sends it to the maview home (the feature 0x5c test around it is
    /// empty); else COffscreenWebBrowser::Navigate (offscreenwebbrowser.cpp:229): 1 forward, 2 back, 3 reload. Home does
    /// nothing while the server has sent no maview address.</summary>
    public void Command(int id, int kind)
    {
        if (!IsValidIndex(id)) return;
        if (kind == 0) { if (MaviewUrl.Length > 0) Navigate(id, MaviewUrl); }
        else Pages?.Command(id, kind);
    }

    /// <summary>ShowBrowser (@0x141b78840): the browser's focus follows the dialog's.</summary>
    public void ShowBrowser(int id, bool show)
    {
        if (IsValidIndex(id)) Pages?.Show(id, show);
    }

    /// <summary>ResizeBrowser (@0x141b788b0): SetViewSize.</summary>
    public void ResizeBrowser(int id, int width, int height)
    {
        if (IsValidIndex(id)) Pages?.Resize(id, width, height);
    }

    /// <summary>SetBrowserWindowType (@0x141b78af0): the window type the next requests carry.</summary>
    public void SetBrowserWindowType(int id, int windowType)
    {
        if (IsValidIndex(id)) Pages?.SetWindowType(id, windowType);
    }

    /// <summary>CloseBrowser (@0x141b784f0): the load stopped, the focus dropped, the browser closed and its slot freed.</summary>
    public void CloseBrowser(int id)
    {
        if (!IsValidIndex(id)) return;
        navigated[id] = null;
        Pages?.Close(id);
    }

    /// <summary>SetBrowserKeyboard (m_bKeyboard): the notice's and the visitors book's pages take no keys.</summary>
    public void SetBrowserKeyboard(int id, bool on)
    {
        if (IsValidIndex(id)) Pages?.SetKeyboard(id, on);
    }

    /// <summary>COffscreenWebBrowser::SetOnNavigate: who hears the addresses the browser goes to.</summary>
    public void SetOnNavigate(int id, Action<string> onNavigate)
    {
        if (IsValidIndex(id)) navigated[id] = onNavigate;
    }

    /// <summary>The backend's report that browser <paramref name="id"/> went to <paramref name="url"/> (OnBeforeBrowse's
    /// OnNavigate call).</summary>
    public void OnNavigated(int id, string url)
    {
        if (IsValidIndex(id)) navigated[id]?.Invoke(url);
    }
}

/// <summary>
/// The in-client page renderer CWebBrowserService drives (COffscreenWebBrowser per browser id). Ids are 0 to 6; the window type
/// is the one the requests carry (0 visitors book, 1 full size, 2 small size).
/// </summary>
public interface IWebPages
{
    void Open(int id, string page, string token, int windowType);
    void Navigate(int id, string url);
    /// <summary>1 forward, 2 back, 3 reload.</summary>
    void Command(int id, int kind);
    void SetWindowType(int id, int windowType);
    void Show(int id, bool show);
    void Resize(int id, int width, int height);
    void Close(int id);
    /// <summary>SetBrowserKeyboard: whether the browser takes key events.</summary>
    void SetKeyboard(int id, bool on) { }
}

/// <summary>
/// ATL::CAtlRegExp (atlrx.h) for the allow list: the ATL grammar is rewritten as a .NET pattern with the same meaning.
/// Parse(pattern, FALSE) lowercases the pattern and Match lowercases the input (Strlwr, ASCII); "{...}" is a capturing group
/// and "(...)" a plain one; "|" joins two single expressions, not two sequences (AltE -> E '|' AltE); "^" anchors only as
/// the first character and "$" only as the last; "\a \b \c \d \h \n \q \w \z" are the ATL abbreviations; "\" before
/// anything else is that character itself; "\N" is the N-th "{}" group, counted from 0. An unanchored Match starts at
/// each character but never at the end of a non-empty input (RE_ADVANCE stops there).
/// STILL-OPEN: "!" (ParseNot, a zero-width call whose success/failure meaning is not traced) and a stray closing
/// bracket (the client stops parsing there without an error) make the pattern rejected here rather than guessed.
/// </summary>
public static class AtlRegExp
{
    static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    /// <summary>The ATL abbreviations (CAtlRECharTraitsA::GetAbbrevs). ParseAbbrev reads one expression (ParseE), so
    /// "\q" is only its double-quoted half.</summary>
    static string Abbrev(char c) => c switch
    {
        'a' => "(?:[a-zA-Z0-9])",
        'b' => "(?:[ \\t])",
        'c' => "(?:[a-zA-Z])",
        'd' => "(?:[0-9])",
        'h' => "(?:[0-9a-fA-F])",
        'n' => "(?:\\r|(?:\\r?\\n))",
        'q' => "(?:\"[^\"]*\")",
        'w' => "(?:[a-zA-Z]+)",
        'z' => "(?:[0-9]+)",
        _ => null,
    };

    /// <summary>The pattern as a .NET regex, or null when it does not parse (or uses a form this port does not take).</summary>
    public static Regex Parse(string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return null;   // ParseRE on "" sets no error but adds nothing; nothing to match with
        string p = LowerAscii(pattern);
        var t = new Translator(p);
        string body = t.Translate();
        if (body == null) return null;
        try { return new Regex(body, RegexOptions.CultureInvariant | RegexOptions.Singleline, Timeout); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>CAtlRegExp::Match on <paramref name="input"/> (lowercased like the client's case-insensitive form).</summary>
    public static bool Match(Regex re, string input)
    {
        string s = LowerAscii(input);
        try
        {
            var m = re.Match(s);
            return m.Success && (m.Index < s.Length || s.Length == 0);
        }
        catch (RegexMatchTimeoutException) { return false; }
    }

    static string LowerAscii(string s)
    {
        int i = 0;
        while (i < s.Length && (s[i] < 'A' || s[i] > 'Z')) i++;
        if (i == s.Length) return s;
        var sb = new StringBuilder(s);
        for (; i < sb.Length; i++) if (sb[i] >= 'A' && sb[i] <= 'Z') sb[i] = (char)(sb[i] + 32);
        return sb.ToString();
    }

    sealed class Translator
    {
        readonly string s;
        int pos, groups;
        bool failed;
        public Translator(string s) { this.s = s; }

        public string Translate()
        {
            var sb = new StringBuilder();
            if (s[0] == '^') { sb.Append('^'); pos = 1; }
            string re = ParseRE();
            if (failed || re == null || pos != s.Length) return null;   // a stray ')' '}' ']' stops the client's parse early
            return sb.Append(re).ToString();
        }

        // RE -> AltE RE | AltE
        string ParseRE()
        {
            var sb = new StringBuilder();
            bool any = false;
            while (!failed && pos < s.Length)
            {
                string alt = ParseAltE();
                if (alt == null) break;
                sb.Append(alt); any = true;
            }
            return failed || !any ? null : sb.ToString();
        }

        // AltE -> E | E '|' AltE
        string ParseAltE()
        {
            string e = ParseE();
            if (e == null) return null;
            if (pos < s.Length && s[pos] == '|')
            {
                pos++;
                string rest = ParseAltE();
                if (rest == null) { failed = true; return null; }
                return "(?:" + e + "|" + rest + ")";
            }
            return e;
        }

        // E -> SE (RepeatOp '?'?)?
        string ParseE()
        {
            string se = ParseSE();
            if (se == null) return null;
            if (pos < s.Length && (s[pos] == '*' || s[pos] == '+' || s[pos] == '?'))
            {
                char op = s[pos++];
                bool lazy = pos < s.Length && s[pos] == '?';
                if (lazy) pos++;
                return "(?:" + se + ")" + op + (lazy ? "?" : "");
            }
            return se;
        }

        string ParseSE()
        {
            if (pos >= s.Length) return null;
            char c = s[pos];
            switch (c)
            {
                case '{':
                {
                    pos++; groups++;
                    string re = ParseRE();
                    if (re == null || pos >= s.Length || s[pos] != '}') { failed = true; return null; }
                    pos++;
                    return "(" + re + ")";
                }
                case '(':
                {
                    pos++;
                    string re = ParseRE();
                    if (re == null || pos >= s.Length || s[pos] != ')') { failed = true; return null; }
                    pos++;
                    return "(?:" + re + ")";
                }
                case '[': pos++; return ParseCharClass();
                case '\\': pos++; return ParseEscape();
                case '!': failed = true; return null;   // STILL-OPEN: ParseNot
                case '}': case ']': case ')': return null;
                case '.': pos++; return ".";
                case '$' when pos == s.Length - 1: pos++; return "\\z";
                default: pos++; return Regex.Escape(c.ToString());
            }
        }

        string ParseEscape()
        {
            if (pos >= s.Length) { failed = true; return null; }
            char c = s[pos];
            if (c >= '0' && c <= '9')
            {
                int start = pos;
                while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
                if (!int.TryParse(s.AsSpan(start, pos - start), out int n) || n >= groups) { failed = true; return null; }
                return "\\" + (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            pos++;
            return Abbrev(c) ?? Regex.Escape(c.ToString());
        }

        // CharClass -> '[' '^'? CharSet ']'; CharItem -> Char('-'Char)?, "\t" a tab, "\x" the character x
        string ParseCharClass()
        {
            var sb = new StringBuilder("[");
            if (pos < s.Length && s[pos] == ']') { failed = true; return null; }
            if (pos < s.Length && s[pos] == '^') { sb.Append('^'); pos++; }
            if (pos >= s.Length || s[pos] == ']') { failed = true; return null; }
            while (pos < s.Length && s[pos] != ']')
            {
                char lo = ClassChar();
                char hi = lo;
                if (pos < s.Length && s[pos] == '-')
                {
                    pos++;
                    if (pos >= s.Length || s[pos] == ']') { failed = true; return null; }
                    hi = s[pos++];
                    if (hi < lo) { failed = true; return null; }
                }
                sb.Append(ClassEscape(lo));
                if (hi != lo) sb.Append('-').Append(ClassEscape(hi));
            }
            if (pos >= s.Length) { failed = true; return null; }
            pos++;
            return sb.Append(']').ToString();
        }

        char ClassChar()
        {
            if (s[pos] == '\\' && pos + 1 < s.Length)
            {
                pos += 2;
                return s[pos - 1] == 't' ? '\t' : s[pos - 1];
            }
            return s[pos++];
        }

        static string ClassEscape(char c) => c is '\\' or ']' or '[' or '^' or '-' ? "\\" + c : c == '\t' ? "\\t" : c.ToString();
    }
}
