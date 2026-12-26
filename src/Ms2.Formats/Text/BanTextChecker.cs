using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Pack;

namespace Ms2.Formats.Text;

/// <summary>
/// The client's text checker (CBanTextChecker): a length and character class scan, then word tables from the locale's
/// string folder (string/&lt;lang&gt;/reserveIDAll.xml, reserveIDAny.xml, reserveWord.xml, banWord.xml, ugcBanWord.xml,
/// startWithWord.xml, banWordAll.xml). Each table entry is "word" or "word,replacement", lower-cased; the lookups lower-case
/// the text as they go and skip &lt;...&gt; tags. Results and messages follow the client: 0 is OK, 1-3 are limit errors
/// (too short, too long, bad character), 5-9 are table hits; the message is a common string id with its {0} filled.
/// </summary>
public sealed class BanTextChecker
{
    /// <summary>The checks of CheckerOption.m_nTypes.</summary>
    [Flags]
    public enum Checks : uint
    {
        Limit = 1, ReserveIdAll = 2, ReserveIdAny = 4, ReserveWord = 8, BanWord = 0x10, UgcBanWord = 0x20, StartWith = 0x40, BanWordAll = 0x80,
    }

    /// <summary>CheckerLimit: length bounds and the character class rules.</summary>
    public readonly record struct Limit(int Min, int Max, bool AllowSpace, bool SkipTrimCheck, bool NoCharCheck, bool WideCountsTwice, bool AllowPunct)
    {
        public bool CharacterName { get; init; }
    }

    /// <summary>The client country (DAT_143ab0248) selects the extra letters ScanLimit accepts.</summary>
    public enum Country { Korea = 0, Region1 = 1, Region2 = 2, Region3 = 3 }

    internal sealed class Node
    {
        public readonly Dictionary<char, Node> Children = new();
        public int Depth;
        public bool WordEnd;
        /// <summary>The table's "word,replacement" text; empty when the entry has none (the filters then mask with '*').</summary>
        public string Replacement = "";
    }

    readonly Node banUrl = new(), banWord = new(), banWordAll = new(), reserveWord = new(), reserveIdAny = new(), ugcBanWord = new(), startWith = new();
    readonly HashSet<string> reserveIdAll = new(StringComparer.Ordinal);
    readonly Dictionary<int, int> charClass = new();
    readonly Func<string, string> commonString;

    public Country ClientCountry = Country.Korea;

    /// <param name="readTable">Returns a table file's xml text by file name (for example "banWord.xml"), or null. "banUrl.xml" is the
    /// Table folder's file (CBanTextChecker::LoadTables @0x140224b20), the others the locale's string folder.</param>
    /// <param name="commonString">Looks up a common string by its key (for example "s_ban_check_err_min_length"), or null.</param>
    public BanTextChecker(Func<string, string> readTable, Func<string, string> commonString = null)
    {
        this.commonString = commonString;
        LoadWords(readTable("banUrl.xml"), banUrl);
        LoadWords(readTable("banWord.xml"), banWord);
        LoadWords(readTable("reserveWord.xml"), reserveWord);
        foreach (var name in Names(readTable("reserveIDAll.xml"))) reserveIdAll.Add(name);
        LoadWords(readTable("reserveIDAny.xml"), reserveIdAny);
        LoadWords(readTable("ugcBanWord.xml"), ugcBanWord);
        LoadWords(readTable("startWithWord.xml"), startWith);
        LoadWords(readTable("banWordAll.xml"), banWordAll);
    }

    /// <summary>The checker over the pack's Xml string folder for <paramref name="lang"/> (en, kr, ...).</summary>
    public static BanTextChecker FromPacks(PackSet packs, string lang)
    {
        lang = World.GameStrings.Folder(packs, lang);
        string Read(string entry)
        {
            entry = entry.ToLowerInvariant();
            return packs.Exists("Xml", entry) ? PackXml.Text(packs.Read("Xml", entry)) : null;
        }
        Dictionary<string, string> strings = null;
        string Common(string key)
        {
            if (strings == null)
            {
                strings = new Dictionary<string, string>();
                var xml = Read($"string/{lang}/stringcommon.xml");
                if (xml != null)
                    foreach (var k in XDocument.Parse(xml).Root.Elements("key"))
                        if ((string)k.Attribute("id") is { } id) strings.TryAdd(id, ((string)k.Attribute("value") ?? "").Replace("\\n", "\n"));
            }
            return strings.GetValueOrDefault(key);
        }
        // GetXmlPath("Table", "banUrl.xml"): the locale folder's file (table/kr/ or table/na/), then the plain path
        string banUrl = TablePath.Resolve(packs, "banUrl.xml");
        return new BanTextChecker(f => f == "banUrl.xml" ? (banUrl == null ? null : Read(banUrl)) : Read($"string/{lang}/{f}"), Common)
        {
            // DAT_143ab0248: the service region of the data (0 KR, 2 NA); it picks the start-with pass and the name letters
            ClientCountry = (Country)Ms2.Ui.LobbyFeatures.RegionOf(packs),
        };
    }

    static IEnumerable<string> Names(string xml)
    {
        if (xml == null) yield break;
        var root = XDocument.Parse(xml).Root;
        if (root == null || root.Name != "ms2") yield break;
        foreach (var k in root.Elements("key"))
        {
            var name = (string)k.Attribute("name");
            if (!string.IsNullOrEmpty(name)) yield return name.ToLowerInvariant();
        }
    }

    static void LoadWords(string xml, Node trie)
    {
        foreach (var name in Names(xml))
        {
            var parts = name.Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is 1 or 2) Insert(trie, parts[0], parts.Length == 2 ? parts[1] : "");
        }
    }

    internal static void Insert(Node trie, string word, string replacement)
    {
        var n = trie;
        foreach (char ch in word)
        {
            if (!n.Children.TryGetValue(ch, out var c)) n.Children[ch] = c = new Node { Depth = n.Depth + 1 };
            n = c;
        }
        n.WordEnd = true;
        n.Replacement = replacement;
    }

    /// <summary>TextFilterUnit::Find: the first position at or after <paramref name="start"/> where a word matches (longest word there).</summary>
    internal static bool Find(Node trie, string s, int start, out int pos, out int len)
    {
        pos = len = 0;
        if (trie.Children.Count == 0) return false;
        for (int i = start; i < s.Length; i++)
        {
            if (s[i] == '<') { i = SkipTag(s, i); continue; }
            if (trie.Children.TryGetValue(char.ToLowerInvariant(s[i]), out var child) && Match(child, s, i, out len)) { pos = i; return true; }
        }
        return false;
    }

    static int SkipTag(string s, int i)
    {
        if (i + 1 < s.Length && s[i + 1] == 'A')
        {
            int end = s.IndexOf("</A>", i, StringComparison.Ordinal);
            return end > 0 ? end - 1 + 4 : i;
        }
        int gt = s.IndexOf('>', i);
        return gt > 0 ? gt : i;
    }

    /// <summary>TextFilterUnit::Match: deepest word first, else this node when it ends a word.</summary>
    static bool Match(Node n, string s, int i, out int len)
    {
        len = 0;
        if (n.Children.Count > 0 && i + 1 < s.Length && n.Children.TryGetValue(char.ToLowerInvariant(s[i + 1]), out var c) && Match(c, s, i + 1, out len))
            return true;
        if (n.WordEnd) { len = n.Depth; return true; }
        return false;
    }

    static bool FindAny(Node trie, string s, out string matched)
    {
        matched = null;
        if (!Find(trie, s, 0, out int pos, out int len)) return false;
        matched = s.Substring(pos, len);
        return true;
    }

    /// <summary>FindStartWithWord: a word at the start of the text or right after a space.</summary>
    bool FindStartWith(string s, out string matched)
    {
        matched = null;
        int start = 0;
        while (Find(startWith, s, start, out int pos, out int len))
        {
            if (pos == start) { matched = s.Substring(pos, len); return true; }
            start = s.IndexOf(' ', pos);
            if (start < 0) break;
            start++;
        }
        return false;
    }

    /// <summary>FindBanWordAll: a table word that is a whole space-separated word of the text.</summary>
    bool FindBanWordAll(string s)
    {
        int total = s.Length, start = 0;
        while (Find(banWordAll, s, start, out int pos, out int len))
        {
            int space = s.IndexOf(' ', pos);
            bool whole = true;
            if (start == pos)
            {
                if (space == -1 && pos + len != total) whole = false;
                else if (space != -1 && pos + len != space) whole = false;
            }
            else
            {
                int prevSpace = s.IndexOf(' ', start);
                if (space - prevSpace - 1 != len) whole = false;
            }
            if (whole) return true;
            start = s.IndexOf(' ', pos);
            if (start < 0) break;
            start++;
        }
        return false;
    }

    /// <summary>The client's GM grade from which the word filters let the text through (DAT_143ab2914 >= 0x32, commonstringtable.cpp:1230).</summary>
    public const int FilterExemptGrade = 0x32;

    /// <summary>The "//qq.com" and "www.qq.com" addresses the URL filter shields: the text is hashed over them and back (BuildUrlHashes
    /// @0x140228740 formats GetUrlHash, a x33 + char sum, with "%d" of the unsigned value read as the 32-bit result).</summary>
    static readonly (string Url, string Hash)[] UrlHashes = { ("//qq.com", UrlHash("//qq.com")), ("www.qq.com", UrlHash("www.qq.com")) };

    static string UrlHash(string url)
    {
        uint h = 0;
        foreach (char ch in url) h = (h << 5) + h + ch;
        return ((int)h).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    readonly Dictionary<uint, string[]> serverWords = new();

    /// <summary>CBanTextChecker::SetBanWords (@0x1402271a0): a chat filtering game event's words, masked to "*" by <see cref="MaskBannedWords"/>
    /// until <see cref="RemoveBanWords"/> of the same key.</summary>
    public void SetBanWords(uint key, IEnumerable<string> words) { lock (serverWords) serverWords[key] = words.ToArray(); }

    /// <summary>CBanTextChecker::RemoveBanWords (@0x140227280).</summary>
    public void RemoveBanWords(uint key) { lock (serverWords) serverWords.Remove(key); }

    static string ReplacementAt(Node trie, string s, int pos, int len)
    {
        var n = NodeAt(trie, s, pos, len);
        return n.Replacement.Length > 0 ? n.Replacement : new string('*', len);
    }

    /// <summary>The node of the word <see cref="Find"/> found at <paramref name="pos"/>.</summary>
    internal static Node NodeAt(Node trie, string s, int pos, int len)
    {
        var n = trie;
        for (int k = 0; k < len; k++) n = n.Children[char.ToLowerInvariant(s[pos + k])];
        return n;
    }

    internal static string Splice(string s, int pos, int len, string replacement) => string.Concat(s.AsSpan(0, pos), replacement, s.AsSpan(pos + len));

    /// <summary>One CAtlString::Tokenize(" ") step from <paramref name="start"/>: the token's length, and the next start (-1 at the end).</summary>
    static int NextToken(string s, ref int start)
    {
        if (start >= 0 && start < s.Length)
        {
            int from = start;
            while (from < s.Length && s[from] == ' ') from++;
            if (from < s.Length)
            {
                int end = from;
                while (end < s.Length && s[end] != ' ') end++;
                start = end + 1;
                return end - from;
            }
        }
        start = -1;
        return 0;
    }

    /// <summary>CBanTextChecker::FilterBanWords (@0x140226cd0): banWord entries replaced by their text (or '*' x length), startWithWord
    /// entries (not for the country 2), then banWordAll entries that are a whole space-separated word. A grade of 0x32 or more is not filtered.
    /// Returns <paramref name="text"/> itself when nothing matches, with no allocation.</summary>
    public string FilterBanWords(string text, int gmGrade = 0)
    {
        if (string.IsNullOrEmpty(text) || gmGrade >= FilterExemptGrade) return text;
        bool startWithOn = ClientCountry != Country.Region2;
        int start = 0;
        while (Find(banWord, text, start, out int pos, out int len))
        {
            var rep = ReplacementAt(banWord, text, pos, len);
            text = Splice(text, pos, len, rep);
            start = pos + rep.Length;
        }
        start = 0;
        while (startWithOn && Find(startWith, text, start, out int pos, out int len))
        {
            text = Splice(text, pos, len, ReplacementAt(startWith, text, pos, len));
            start = text.IndexOf(' ', pos);
            if (start < 0) break;
            start++;
        }
        start = 0;
        while (Find(banWordAll, text, start, out int pos, out int len))
        {
            int tok = start, tokLen = 0;
            while (tok >= 0 && tok <= pos) tokLen = NextToken(text, ref tok);
            if (tokLen == len) text = Splice(text, pos, len, ReplacementAt(banWordAll, text, pos, len));
            start = text.IndexOf(' ', pos);
            if (start < 0) break;
            start++;
        }
        return text;
    }

    /// <summary>CBanTextChecker::MaskBannedWords (@0x140226980): <see cref="FilterBanWords"/>, then CR and LF become '*', "&amp;#" becomes "**" and
    /// every word a chat filtering event set (<see cref="SetBanWords"/>) becomes "*". Returns the text itself when it needs none.</summary>
    public string MaskBannedWords(string text, int gmGrade = 0)
    {
        if (string.IsNullOrEmpty(text)) return text;
        text = FilterBanWords(text, gmGrade);
        if (text.AsSpan().IndexOfAny('\r', '\n') >= 0) text = text.Replace('\r', '*').Replace('\n', '*');
        if (text.Contains("&#", StringComparison.Ordinal)) text = text.Replace("&#", "**", StringComparison.Ordinal);
        if (serverWords.Count > 0)
            lock (serverWords)
                foreach (var words in serverWords.Values)
                    foreach (var w in words)
                        if (w.Length > 0) text = text.Replace(w, "*", StringComparison.Ordinal);
        return text;
    }

    /// <summary>CBanTextChecker::FilterReservedWords (@0x140226b10): the banUrl.xml entries replaced by their text (or '*' x length), with the
    /// qq.com addresses hashed out of the way and back. Not for a grade of 0x32 or more, nor while content 0x3a is shut down
    /// (<paramref name="urlContentShutdown"/>). Returns the text itself when nothing matches, with no allocation.</summary>
    public string FilterReservedWords(string text, int gmGrade = 0, bool urlContentShutdown = false)
    {
        if (string.IsNullOrEmpty(text) || gmGrade >= FilterExemptGrade || urlContentShutdown || banUrl.Children.Count == 0) return text;
        bool hashed = false;
        foreach (var (url, hash) in UrlHashes)
            if (text.Contains(url, StringComparison.Ordinal)) { text = text.Replace(url, hash, StringComparison.Ordinal); hashed = true; }
        int start = 0;
        while (Find(banUrl, text, start, out int pos, out int len))
        {
            var rep = ReplacementAt(banUrl, text, pos, len);
            text = Splice(text, pos, len, rep);
            start = pos + rep.Length;
        }
        if (hashed)
            foreach (var (url, hash) in UrlHashes)
                text = text.Replace(hash, url, StringComparison.Ordinal);
        return text;
    }

    /// <summary>ScanLimit: 0 fits, 1 too short (or spaces only), 2 too long, 3 a character the limit does not allow.</summary>
    public int ScanLimit(string s, Limit limit)
    {
        s ??= "";
        int flags = ClientCountry switch { Country.Korea => 5, Country.Region1 => 6, Country.Region2 => 0x34, Country.Region3 => 0xc, _ => 5 };
        int min = Math.Max(limit.Min, 1);
        if (!limit.SkipTrimCheck)
        {
            var trimmed = s.Trim();
            if (trimmed.Length < min) return 1;
            if (trimmed.Length != s.Length) return 3;
        }
        if (s.Length < min) return 1;
        int extra = 0;
        bool bad = false;
        if (!limit.NoCharCheck)
            for (int i = 0; i < s.Length; i++)
            {
                char prev = i > 0 ? s[i - 1] : '\0', ch = s[i];
                if (limit.AllowSpace && ch == ' ' && prev != ' ') continue;
                if (limit.AllowPunct && ch is '\'' or '-' or '_' or '.') continue;
                if (ch is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z') continue;
                if ((flags & 1) != 0 && ch >= 0xac00 && ch < 0xd7a4) { if (limit.WideCountsTwice) extra++; continue; }
                if (limit.CharacterName && ClientCountry == Country.Korea && ch is >= '\u4e00' and <= '\u9fff') { extra++; continue; }
                if ((flags & 8) != 0 && ch >= 0x4e00 && ch < 0x9faf) { if (limit.WideCountsTwice) extra++; continue; }
                if ((flags & 2) != 0 && charClass.TryGetValue(ch, out int cls)) { if (cls != 0 && limit.WideCountsTwice) extra++; continue; }
                if ((flags & 0x10) != 0 && ch is '\u00c4' or '\u00e4' or '\u00d6' or '\u00f6' or '\u00dc' or '\u00fc' or '\u00df') continue;
                if ((flags & 0x20) != 0 && "\u00aa\u00ba\u00c0\u00c1\u00c2\u00c3\u00c7\u00c9\u00ca\u00cd\u00d3\u00d4\u00d5\u00da\u00dc\u00e0\u00e1\u00e2\u00e3\u00e7\u00e9\u00ea\u00ed\u00f3\u00f4\u00f5\u00fa\u00fc".IndexOf(ch) >= 0) continue;
                bad = true;
            }
        if (s.Length + extra > limit.Max) return 2;
        return bad ? 3 : 0;
    }

    /// <summary>CheckTextOption: the table checks in the client's order; 5 reserved name, 6-8 a word inside, 9 a whole banned word.</summary>
    public int CheckTables(string s, Checks checks, out string matched)
    {
        matched = null;
        s ??= "";
        if (checks.HasFlag(Checks.ReserveIdAll) && reserveIdAll.Contains(s.ToLowerInvariant())) { matched = s.ToLowerInvariant(); return 5; }
        if (checks.HasFlag(Checks.ReserveIdAny) && FindAny(reserveIdAny, s, out matched)) return 6;
        if (checks.HasFlag(Checks.ReserveWord) && FindAny(reserveWord, s, out matched)) return 7;
        if (checks.HasFlag(Checks.BanWord) && FindAny(banWord, s, out matched)) return 8;
        if (checks.HasFlag(Checks.UgcBanWord) && FindAny(ugcBanWord, s, out matched)) return 8;
        if (checks.HasFlag(Checks.StartWith) && FindStartWith(s, out matched)) return 8;
        if (checks.HasFlag(Checks.BanWordAll) && FindBanWordAll(s)) { matched = ""; return 9; }
        return 0;
    }

    /// <summary>An error package's limit texts (GetErrString kinds 5 to 8: the least length, the most length, a bad character with
    /// spaces allowed, a bad character or space); a null key keeps the default text.</summary>
    public sealed record LimitKeys(string MinLength, string MaxLength, string InvalidChar, string InvalidCharSpace);

    /// <summary>CheckTextWithLimit: the limit scan (when the checks include it), then the tables; the message is the client's text.
    /// <paramref name="limitKeys"/> is the checker's own error package for the limit errors (null: the defaults).</summary>
    public int Check(string s, Checks checks, Limit limit, out string message, string anyWordKey = "s_ban_check_err_any_word",
        LimitKeys limitKeys = null)
    {
        message = null;
        if (checks.HasFlag(Checks.Limit))
        {
            int r = ScanLimit(s, limit);
            if (r != 0)
            {
                message = r switch
                {
                    1 => Format(limitKeys?.MinLength ?? "s_ban_check_err_min_length", "Enter at least {0} letters.", Math.Max(limit.Min, 1).ToString()),
                    2 => Format(limitKeys?.MaxLength ?? "s_ban_check_err_max_length", "A maximum of {0} letters can be entered.", Math.Max(limit.Max, 1).ToString()),
                    _ => limit.AllowSpace
                        ? Format(limitKeys?.InvalidChar ?? "s_ban_check_err_invalid_char", "Contains forbidden text.", "")
                        : Format(limitKeys?.InvalidCharSpace ?? "s_ban_check_err_invalid_char_space", "Can't use spaces or special characters.", ""),
                };
                return r;
            }
        }
        int t = CheckTables(s, checks, out var matched);
        if (t != 0)
            // GetOptionErrString (commonstringtable.cpp:469) with bFlag = types & 1 (CheckTextOption, :597): 5 and 9 give
            // kind 1 (0x8b8 all_name) when the limit bit is asked for, else kind 2 (0x8b7 all_word, the club name's 0xd8);
            // 6-8 quote the word found (the checkers' flag is set)
            message = t is 5 or 9
                ? (((uint)checks & 1) != 0
                    ? Format("s_ban_check_err_all_name", "This name cannot be used.", matched)
                    : Format("s_ban_check_err_all_word", "This word cannot be used.", matched))
                : Format(anyWordKey, "Contains a forbidden word ({0}).", matched);
        return t;
    }

    /// <summary>
    /// The character name check (CBanTextChecker::FUN_140225210, called by the create and rename dialogs through
    /// FUN_141276a30): 2 to 12 letters (24 for the long form), no spaces or punctuation, Hangul counting twice,
    /// then every table but the UGC one (types 0xdf).
    /// </summary>
    public int CheckCharacterName(string name, out string message, bool shortForm = true) =>
        Check(name, (Checks)0xdf, new Limit(2, shortForm ? 12 : 24, false, false, false, true, false) { CharacterName = true }, out message);

    /// <summary>CBanTextChecker::CheckClubName (commonstringtable.cpp:988): CheckTypes(0xd8, true): the reserved words, the
    /// banned words, the start-with words and the whole banned words; no limit scan.</summary>
    public int CheckClubName(string name, out string message) => Check(name, (Checks)0xd8, default, out message);

    /// <summary>CBanTextChecker::FUN_1402260c0 (commonstringtable.cpp:952): CheckTypes(0xd8, true), the check of the character
    /// window's motto (UIPCInfoDialog::OnMessage, uipcinfodialog.cpp:647); the same tables as the club name, no limit scan.</summary>
    public int CheckTodayMemo(string memo, out string message) => Check(memo, (Checks)0xd8, default, out message);

    /// <summary>CBanTextChecker::CheckPetName (commonstringtable.cpp:754): CheckTextWithLimit with the options (0x91, true) and the
    /// limit (PetNameLengthMin, PetNameLengthMax, spaces allowed, trim checked, the character check on, a wide character counting
    /// twice, punctuation allowed). The client reads the two lengths from its constants; the caller passes them.</summary>
    public int CheckPetName(string name, int min, int max, out string message) =>
        Check(name, (Checks)0x91, new Limit(min, max, true, false, false, true, true), out message);

    /// <summary>CBanTextChecker::CheckGuildName (commonstringtable.cpp:815): CheckTextWithLimit with the options (0xd9, true) and
    /// the limit (GuildNameLengthMin, GuildNameLengthMax, spaces allowed, trim checked, the character check on, a wide
    /// character counting once, punctuation allowed). The client reads the two lengths from its constants (+0x9d60,
    /// +0x9db8); here the caller passes them.</summary>
    public int CheckGuildName(string name, int min, int max, out string message) =>
        Check(name, (Checks)0xd9, new Limit(min, max, true, false, false, false, true), out message);

    /// <summary>CBanTextChecker::FUN_140225630 (commonstringtable.cpp:805, the item rename and the blueprint name checks): CheckTextWithLimit
    /// with the options (0xf9, true) and the limit (the constants UgcNameLengthMin / UgcNameLengthMax, spaces allowed, trim checked, the character
    /// check on, a wide character counting once, punctuation allowed). The client reads the two lengths from its constants (+0x9ec0,
    /// +0x9f18); here the caller passes them.</summary>
    public int CheckItemName(string name, int min, int max, out string message) =>
        Check(name, (Checks)0xf9, new Limit(min, max, true, false, false, false, true), out message);

    /// <summary>CBanTextChecker::CheckHomeName (@0x1402252f0, commonstringtable.cpp:773): CheckTextWithLimit with the options
    /// (0xd9, true) and the limit (1, 0x10, spaces allowed, trim checked, the character check on, a wide character counting
    /// twice, no punctuation). The home info edit dialog's OnConfirm (uihomeinfoeditdialog.cpp:191) checks the new name with it.</summary>
    public int CheckHomeName(string name, out string message) =>
        Check(name, (Checks)0xd9, new Limit(1, 0x10, true, false, false, true, false), out message);

    /// <summary>CBanTextChecker::CheckMaidProfileField (@0x140225470, commonstringtable.cpp:789): CheckTextWithLimit with the
    /// options (0xd9, true) and the limit (MaidNameLengthMin, MaidNameLengthMax, spaces allowed, trim checked, the character
    /// check on, a wide character counting once, punctuation allowed). The maid dialog checks the name, title and owner name
    /// with it. The client reads the lengths from its constants (+0xa0c0, +0xa118); here the caller passes them.</summary>
    public int CheckMaidProfileField(string text, int min, int max, out string message) =>
        Check(text, (Checks)0xd9, new Limit(min, max, true, false, false, false, true), out message);

    /// <summary>CBanTextChecker::CheckMaidName (@0x140225550, commonstringtable.cpp:797): CheckTextWithLimit with the options
    /// (0xd9, true) and the limit (MaidDescLengthMin, MaidDescLengthMax, spaces allowed, trim checked, no character check, a
    /// wide character counting once, punctuation allowed). The maid dialog checks the other profile fields with it; the
    /// lengths are the constants at +0xa170 and +0xa1c8.</summary>
    public int CheckMaidName(string text, int min, int max, out string message) =>
        Check(text, (Checks)0xd9, new Limit(min, max, true, false, true, false, true), out message);

    /// <summary>CBanTextChecker::CheckGuildGradeName (commonstringtable.cpp:825): CheckTextWithLimit with the options (0xd9, true)
    /// and the limit (1, 7, or 0xf in the NA region, spaces allowed, trim checked, the character check on, a wide character
    /// counting once, punctuation allowed). The guild dialog's OnChangeGrade checks each changed grade name with it.</summary>
    public int CheckGuildGradeName(string name, bool regionNa, out string message) =>
        Check(name, (Checks)0xd9, new Limit(1, regionNa ? 0xf : 7, true, false, false, false, true), out message);

    /// <summary>CBanTextChecker::FUN_1402259b0 (commonstringtable.cpp:843): CheckTextWithLimit with the options (0xd8, true) and
    /// the limit (1, 300, no spaces, trim checked, the character check on, a wide character counting once, no punctuation),
    /// which 0xd8 (no limit bit) leaves unscanned: only the tables. The guild notice's check before its send (CGuildManager::FUN_1413b7c70, kind 1).</summary>
    public int CheckGuildNoticeText(string text, out string message) =>
        Check(text, (Checks)0xd8, new Limit(1, 300, false, false, false, false, false), out message);

    /// <summary>CBanTextChecker::CheckMailTitleText (@0x140225c90, commonstringtable.cpp:869): CheckTextOption with the types 0xd8 and
    /// an error package of kind 3 = 0x8c1 (s_ban_check_title_err_any_word) and kind 4 = 0x8c2; a word hit shows the title text.</summary>
    public int CheckMailTitleText(string title, out string message) =>
        Check(title, (Checks)0xd8, default, out message, "s_ban_check_title_err_any_word");

    /// <summary>CBanTextChecker::FUN_140225f70 (@0x140225f70, commonstringtable.cpp:891): CheckTextOption with the types 0xd8 and
    /// an error package of kind 3 = 0x8bb (s_ban_check_tabname_err_any_word) and kind 4 = 0x8bc; the chat tab name check of the
    /// talk panel setting dialog (uitalkpanelsettingdialog.cpp:288).</summary>
    public int CheckTabName(string name, out string message) =>
        Check(name, (Checks)0xd8, default, out message, "s_ban_check_tabname_err_any_word");

    /// <summary>The title package of CheckMusicTitle: kinds 5 to 8 = 0x8bd to 0x8c0.</summary>
    static readonly LimitKeys TitleLimitKeys = new("s_ban_check_title_err_min_length", "s_ban_check_title_err_max_length",
        "s_ban_check_title_err_invalid_char", "s_ban_check_title_err_invalid_char_space");

    /// <summary>CBanTextChecker::CheckMusicTitle (commonstringtable.cpp:851-866): CheckTextWithLimit with the options (0xd1, true) and the
    /// limit (3, 14, spaces allowed, trim checked, the character check on, a wide character counting once, no punctuation), and the
    /// error package kind 5 = 0x8bd, 6 = 0x8be, 7 = 0x8bf, 8 = 0x8c0, 3 = 0x8c1 (s_ban_check_title_err_any_word), 4 = 0x8c2; kinds 1
    /// and 2 (a whole name or word) keep the defaults. The write music dialog's title check before its make request.</summary>
    public int CheckMusicTitle(string title, out string message) =>
        Check(title, (Checks)0xd1, new Limit(3, 14, true, false, false, false, false), out message, "s_ban_check_title_err_any_word",
            TitleLimitKeys);

    /// <summary>CBanTextChecker::CheckBillboardTitle (@0x140226440, commonstringtable.cpp:902): the options (0xd8, true), kind 3 = 0x8c1
    /// (s_ban_check_title_err_any_word) and kind 4 = 0x8c2; a word hit shows the title text.</summary>
    public int CheckBillboardTitle(string title, out string message) =>
        Check(title, (Checks)0xd8, default, out message, "s_ban_check_title_err_any_word");

    /// <summary>CBanTextChecker::CheckBillboardDescription (@0x140226590, commonstringtable.cpp:913): the same strings and options as
    /// <see cref="CheckContentText"/>.</summary>
    public int CheckBillboardDescription(string description, out string message) => CheckContentText(description, out message);

    /// <summary>CBanTextChecker::CheckContentText (@0x140225de0, commonstringtable.cpp:880): the same with kind 3 = 0x8c3
    /// (s_ban_check_comment_err_any_word) and kind 4 = 0x8c4; a word hit shows the content text.</summary>
    public int CheckContentText(string content, out string message) =>
        Check(content, (Checks)0xd8, default, out message, "s_ban_check_comment_err_any_word");

    /// <summary>CBanTextChecker::CheckAutoDistributeEntryName: the same check as CheckContentText (the skill tab's name).</summary>
    public int CheckAutoDistributeEntryName(string name, out string message) => CheckContentText(name, out message);

    /// <summary>CBanTextChecker::CheckBuddyMemo (@0x140226220, commonstringtable.cpp:964): CheckTypes(0xd8, true), the same
    /// tables as the club name; the friend dialogs' block memo.</summary>
    public int CheckBuddyMemo(string memo, out string message) => Check(memo, (Checks)0xd8, default, out message);

    /// <summary>CBanTextChecker::FUN_140226260 (commonstringtable.cpp:970): CheckTypes(0xd8, true) again; the friend request's
    /// message.</summary>
    public int CheckInviteMessage(string text, out string message) => Check(text, (Checks)0xd8, default, out message);

    /// <summary>CBanTextChecker::FUN_1402262e0 (commonstringtable.cpp:981): CheckTypes(0xd8, true); the party search listing's
    /// title (UIPartySearchRegisterDialog::ValidateAndSendRegistration).</summary>
    public int CheckPartyRecruitTitle(string title, out string message) => Check(title, (Checks)0xd8, default, out message);

    /// <summary>CBanTextChecker::CheckPartySearchText (@0x140226320, commonstringtable.cpp:1010): an empty text passes, else
    /// CheckTextWithLimit with the options (0xdf, true) and the limit (1, 200, spaces allowed, trim checked, the character check
    /// on, a wide character counting once, no punctuation); the party search's text (UIPartySearchDialog::ValidateSearchText).</summary>
    public int CheckPartySearchText(string text, out string message)
    {
        message = null;
        if (string.IsNullOrEmpty(text)) return 0;
        return Check(text, (Checks)0xdf, new Limit(1, 200, true, false, false, false, false), out message);
    }

    /// <summary>CBanTextChecker::FUN_1402261e0 (@0x1402261e0, commonstringtable.cpp:958): CheckTypes(0xf8, true);
    /// the meret/blueprint market search text.</summary>
    public int CheckMarketSearchText(string text, out string message) => Check(text, (Checks)0xf8, default, out message);

    /// <summary>CBanTextChecker::CheckMarketDescription (@0x140226100, commonstringtable.cpp:994): at most 200 characters,
    /// then CheckTypes(0xf8, true); allows spaces and normal punctuation.</summary>
    public int CheckMarketDescription(string description, out string message)
    {
        message = null;
        if (description != null && description.Length > 200) return 2;
        return Check(description, (Checks)0xf8, default, out message);
    }

    /// <summary>CBanTextChecker::CheckMarketProductName (@0x140226160, commonstringtable.cpp:1002): at most tagMax * 3 + 10
    /// characters, then CheckTypes(0xf8, true).</summary>
    public int CheckMarketProductName(string name, int tagMax, out string message)
    {
        message = null;
        int limit = tagMax * 3 + 10;
        if (name != null && name.Length > limit) return 2;
        return Check(name, (Checks)0xf8, default, out message);
    }

    /// <summary>A common string by key (stringcommon.xml), or null.</summary>
    public string CommonString(string key) => commonString?.Invoke(key);

    string Format(string key, string fallback, string arg) => (commonString?.Invoke(key) ?? fallback).Replace("{0}", arg);
}
