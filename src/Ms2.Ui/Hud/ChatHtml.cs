using System.Globalization;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// TextToHtml (texttohtml.cpp), the html of a user's chat line: FUN_14183f310 (:419) and its helpers. The format strings
/// are common strings (FUN_14028dee0: <see cref="ClientFormat.Format"/> of GetStringCommon(id)); the colours are
/// s_color0 .. s_color24 (<see cref="GameTables.ChatColor"/>).
/// </summary>
public static class ChatHtml
{
    // texttohtml.cpp:40-53
    public const string IconMegaphone2 = "export_common_icon_megaphone2", IconMegaphone3 = "export_common_icon_megaphone3",
        IconMegaphone5 = "export_common_icon_megaphone5", IconMegaphone6 = "export_common_icon_megaphone6",
        IconMoveToHouse = "export_common_icon_movetohouse", IconOxQuiz = "export_common_icon_ox_quiz",
        IconReturn = "export_common_icon_return", IconSystem = "export_common_icon_system", IconWhisper = "export_common_icon_whisper";

    /// <summary>The megaphone picture of a row of the talk target list, null for a channel without one.</summary>
    public static string MegaphoneOf(string frame) => frame switch
    {
        null => null,
        "world" => IconMegaphone3,
        "channel" => IconMegaphone2,
        "guildMegaphone" => IconMegaphone5,
        _ => IconMegaphone6,
    };

    /// <summary>CFeatureManager ids FUN_14183f310 tests: 0xde picks the chat formats without the gender argument.</summary>
    public const int ChatFormatFeature = 0xde;

    /// <summary>The local player FUN_14183f310 compares and the features it tests.</summary>
    public sealed class Context
    {
        public GameTables Tables = GameTables.Empty;
        /// <summary>The local player's name (vfunc_77); null without one.</summary>
        public string LocalName;
        public Func<int, bool> FeatureEnabled = _ => false;
        /// <summary>CClubClientManager::GetClubName (@0x140b15150, texttohtml.cpp:571); wired to <see cref="ClubBook.GetClubName"/>.</summary>
        public Func<long, string> ClubName = _ => "";
        /// <summary>FUN_14083bdc0(CMsTime(t), true, "/", ":"): the wedding line's date and time (the client language's order).</summary>
        public Func<long, string> DateText = unix => MailTexts.DateString(unix, 0);
        /// <summary>Streamer mode: masks sender names and hides whisper / guild chat text.</summary>
        public bool StreamerMode;
        /// <summary>Web addresses in a player's chat text become links that ask before they open (<see cref="ChatWebLinks"/>;
        /// our own addition, on by default in the settings; off draws the line as the client does).</summary>
        public bool WebLinks;
        /// <summary>How the local player's name is marked in what others write (<see cref="ChatNameMark"/>; our own addition).</summary>
        public int NameMark;
        /// <summary>Optional local-time prefix on formatted chat lines (off by default, matching texttohtml.cpp).</summary>
        public ChatTimestampMode TimestampMode;
        /// <summary>Local time used when <see cref="TimestampMode"/> is enabled (defaults to <see cref="DateTime.Now"/>).</summary>
        public DateTime? LocalTime;
    }

    /// <summary>Muted grey used for the optional chat timestamp prefix so channel colours stay primary.</summary>
    public const string TimestampColor = "#b8b8b8";

    static string F(Context c, int id, params object[] args) => ClientFormat.Format(c.Tables.Common(id), args);

    /// <summary>
    /// FUN_14183f310 (:419): the line's html by its type, at the font size (ReplaceFontSize). The user link is
    /// 'event:userSelect,name,account,character' and the home link 'event:moveToHome,..' the same; the name and text
    /// colours go through <see cref="OwnColor"/>, and after each user line <see cref="FixColor"/> turns the format's
    /// COLOR="#FFFFFE" into the text colour. An unknown type gives "".
    /// </summary>
    public static string Line(Context c, ChatMessage m, string text, uint size)
    {
        var t = c.Tables;
        string rawName = m.Name ?? "";
        bool me = c.LocalName != null && c.LocalName == rawName;                         // FUN_1418426b0
        // the name is another player's text: its markup is shown as typed and cannot end the href (PlayerText)
        string linkName = PlayerText.Attribute(rawName);
        string name = PlayerText.Escape(Ms2.Formats.Options.StreamerMode.ChatSender(rawName, me, c.StreamerMode));
        text = Ms2.Formats.Options.StreamerMode.ChatText(m.Type, text, c.StreamerMode);
        if (c.WebLinks && !m.Common && PlayerText.IsPlayerChatType(m.Type)) text = ChatWebLinks.Linkify(text);
        if (c.NameMark != ChatNameMark.Off && !me && !c.StreamerMode && !m.Common && ChatNameMark.Applies(m.Type))
            text = ChatNameMark.Mark(text, c.LocalName, c.NameMark);
        string user = $"'event:userSelect,{linkName},{(ulong)m.AccountId},{(ulong)m.CharacterId}'";
        string home = $"'event:moveToHome,{linkName},{(ulong)m.AccountId},{(ulong)m.CharacterId}'";
        string img = HasImage(t, m) ? ClientFormat.Format(t.Common("s_html_chat_img"), IconReturn) : "";
        bool chatFormat = c.FeatureEnabled(ChatFormatFeature);
        uint A(int n) => OwnColor(t, m.Gm, me, t.ChatColor(n));
        string result = "";
        switch (m.Type)
        {
            case 0x10:
            {
                uint a = A(6), b = A(18);
                SuperChatIcon(t, m.ItemId, out string icon, out uint iconSize, ref a, ref b);
                result = F(c, 0x67c, iconSize);
                result = chatFormat
                    ? F(c, 0x66e, result, IconMegaphone6, icon, user, a, size, name, img, home, IconMoveToHouse, b, size, text)
                    : F(c, 0x66e, result, IconMegaphone6, icon, user, a, size, name, m.Gender, img, home, IconMoveToHouse, b, size, text);
                result = FixColor(result, b);
                break;
            }
            case 0xb:
            {
                uint a = A(7), b = A(19);
                result = chatFormat
                    ? F(c, 0x66f, IconMegaphone3, user, a, size, name, img, home, IconMoveToHouse, b, size, text)
                    : F(c, 0x66f, IconMegaphone3, user, a, size, name, m.Gender, img, home, IconMoveToHouse, b, size, text);
                result = FixColor(result, b);
                break;
            }
            case 0xc:
            {
                uint a = A(8), b = A(20);
                result = FixColor(F(c, 0x670, IconMegaphone2, user, a, size, name, img, home, IconMoveToHouse, b, size, text), b);
                break;
            }
            case 0: result = UserLine(c, 0x671, user, A(0), A(10), size, name, img, text, true); break;
            case 7: result = UserLine(c, chatFormat ? 0x672 : 0x671, user, A(4), A(16), size, name, img, text, true); break;
            case 0x12:
            {
                uint a = A(5), b = A(17);
                result = FixColor(F(c, 0x67d, IconMegaphone5, user, a, size, name, img, b, size, text), b);
                break;
            }
            case 8: result = UserLine(c, chatFormat ? 0x673 : 0x671, user, A(5), A(17), size, name, img, text, true); break;
            case 1 or 2:
            {
                uint a = A(3), b = A(12);
                result = FixColor(F(c, 0x670, IconMegaphone2, user, a, size, name, img, b, size, text), b);
                break;
            }
            case 4:
            {
                uint a = A(2), b = A(13);
                result = FixColor(F(c, 0x674, IconWhisper, user, a, size, name, img, b, size, text), b);
                break;
            }
            case 3:
            {
                uint a = A(2), b = A(15);
                result = FixColor(F(c, 0x675, IconWhisper, user, a, size, name, img, b, size, text), b);
                break;
            }
            case 5 or 6: result = F(c, 0x676, t.ChatColor(14), size, text); break;
            case 9: result = F(c, 0x677, IconSystem, t.ChatColor(21), size, text); break;
            case 0xf: result = F(c, 0x679, t.ChatColor(21), size, text); break;
            case 0x13: result = UserLine(c, chatFormat ? 0x67e : 0x671, user, A(5), A(17), size, name, img, text, false); break;
            case 0x14:
            {
                uint a = A(9), b = A(24);
                string club = PlayerText.Escape(Ms2.Formats.Options.StreamerMode.ClubName(c.ClubName(m.ClubId), c.StreamerMode));
                result = FixColor(F(c, 0x67a, user, a, size, club, name, img, b, size, text), b);
                break;
            }
            case 0x16:
            {
                // FUN_14025a680(text, parts, ","): CStringW::Tokenize, empty tokens dropped. STILL-OPEN: the client indexes
                // parts 0 and 3..5 unchecked (CAtlArray asserts past the end); a missing part is "" here.
                var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries);
                string P(int i) => i < parts.Length ? parts[i] : "";
                string join = $"'event:joinUGCEvent,{linkName},{(ulong)m.AccountId},{(ulong)m.CharacterId},{PlayerText.Attribute(P(3))},{PlayerText.Attribute(P(4))},{PlayerText.Attribute(P(5))}'";
                result = F(c, 0x67b, user, name, join, IconOxQuiz, PlayerText.Escape(P(0)));
                break;
            }
        }
        result = ReplaceFontSize(size, result);
        if (c.TimestampMode != ChatTimestampMode.Off && result.Length > 0)
            result = WithTimestamp(result, c.LocalTime ?? DateTime.Now, c.TimestampMode, size);
        return result;
    }

    /// <summary>
    /// FUN_141841180 (texttohtml.cpp:588-635), the wedding hall line (type 0x19): the super chat icon of the item
    /// (<see cref="SuperChatIcon"/>, s_color6 / s_color18), 0x67c of its size, then 0x66e (megaphone6, the icon, the user link,
    /// the name, the return icon, the home link, the text; no gender argument) with <see cref="FixColor"/>; then 0x680 of the
    /// size and 0x67f (the icon, the 'event:moveToWeddingHall,id,package,hall,text1,text2' link, the two texts, the date of the
    /// wedding time, the hall's map name) with FixColor appended. The map name is the package's hall field by day or night
    /// (WeddingTable::FindPackage / FindHall, GetFieldId(IsNightTime)); "" when the package or the hall is not in the table.
    /// All at the font size (ReplaceFontSize).
    /// </summary>
    public static string WeddingLine(Context c, ChatMessage m, WeddingChatHall wed, string text, uint size)
    {
        var t = c.Tables;
        string rawName = m.Name ?? "";
        bool me = c.LocalName != null && c.LocalName == rawName;                         // FUN_1418426b0
        string linkName = PlayerText.Attribute(rawName);
        string name = PlayerText.Escape(Ms2.Formats.Options.StreamerMode.ChatSender(rawName, me, c.StreamerMode));
        string user = $"'event:userSelect,{linkName},{(ulong)m.AccountId},{(ulong)m.CharacterId}'";
        string home = $"'event:moveToHome,{linkName},{(ulong)m.AccountId},{(ulong)m.CharacterId}'";
        // the hall link's texts are the server's, kept as another player's text (PlayerText): they cannot end the href
        string hall = $"'event:moveToWeddingHall,{(ulong)wed.Id},{wed.Hall},{wed.Room},{PlayerText.Attribute(wed.Text1 ?? "")},{PlayerText.Attribute(wed.Text2 ?? "")}'";
        string img = HasImage(t, m) ? ClientFormat.Format(t.Common("s_html_chat_img"), IconReturn) : "";
        uint a = OwnColor(t, m.Gm, me, t.ChatColor(6)), b = OwnColor(t, m.Gm, me, t.ChatColor(18));
        SuperChatIcon(t, m.ItemId, out string icon, out uint iconSize, ref a, ref b);
        string body = F(c, 0x67c, iconSize);
        body = FixColor(F(c, 0x66e, body, IconMegaphone6, icon, user, a, size, name, img, home, IconMoveToHouse, b, size, text), b);
        string date = "";
        if (t.WeddingHalls.Find(wed.Hall, wed.Room) is { } h)
            date = t.MapName(WeddingHallTable.IsNight(wed.Time) ? h.NightFieldId : h.FieldId) ?? "";
        string wedText1 = PlayerText.Escape(Ms2.Formats.Options.StreamerMode.PlayerName(wed.Text1, false, c.StreamerMode));
        string wedText2 = PlayerText.Escape(Ms2.Formats.Options.StreamerMode.PlayerName(wed.Text2, false, c.StreamerMode));
        string body2 = F(c, 0x680, iconSize);
        body2 = FixColor(F(c, 0x67f, body2, icon, hall, a, size, wedText1, wedText2, b, size,
            c.DateText(wed.Time), date), b);
        string html = ReplaceFontSize(size, body + body2);
        if (c.TimestampMode != ChatTimestampMode.Off && html.Length > 0)
            html = WithTimestamp(html, c.LocalTime ?? DateTime.Now, c.TimestampMode, size);
        return html;
    }

    static string UserLine(Context c, int id, string user, uint a, uint b, uint size, string name, string img, string text, bool fix)
    {
        string s = F(c, id, user, a, size, name, img, b, size, text);
        return fix ? FixColor(s, b) : s;
    }

    /// <summary>FUN_141842680 (:751): a gm's line (m_34) not from the local player takes s_color23 (chatTextGMColor).</summary>
    public static uint OwnColor(GameTables t, bool gm, bool me, uint color) => gm && !me ? t.ChatColor(23) : color;

    /// <summary>
    /// FUN_141842770 (:771): the return icon after the name, with MentoringDataTable's isShowIcon (m_30) and the line's last
    /// byte (m_4c) set, for the types 0x10, 0xb, 0xc, 0, 0x19, 7, 8, 0x12, 1, 2, 4, 3, 0x13 and 0x14.
    /// </summary>
    public static bool HasImage(GameTables t, ChatMessage m) =>
        t.MentoringShowIcon && m.ShowImage != 0 && m.Type is 0x10 or 0xb or 0xc or 0 or 0x19 or 7 or 8 or 0x12 or 1 or 2 or 4 or 3 or 0x13 or 0x14;

    /// <summary>
    /// FUN_141842560 (@0x141842560, texttohtml.cpp:736): every COLOR="#FFFFFE" (MakeUpper of color="#fffffe") becomes COLOR='#&lt;colour&gt;' (MakeUpper
    /// of color='#%x'), case-sensitive.
    /// </summary>
    public static string FixColor(string html, uint color) =>
        html.Replace("COLOR=\"#FFFFFE\"", ("color='#" + color.ToString("x", CultureInfo.InvariantCulture) + "'").ToUpperInvariant(), StringComparison.Ordinal);

    /// <summary>
    /// FUN_14183eba0 (:350), the super chat icon of the item: icon megaphone6 and size 1; for an item whose function is
    /// "SuperWorldChat", with more than one argument a non-empty argument 0 gives "export_super_icon" + it and argument 1
    /// the size (FUN_1408d1f60: _wtoi, 0 when missing); with more than two, argument 2 read as hex (_wcstoi64 base 16, made
    /// int) is both colours.
    /// </summary>
    public static void SuperChatIcon(GameTables t, int itemId, out string icon, out uint size, ref uint colorA, ref uint colorB)
    {
        size = 1;
        icon = IconMegaphone6;
        var d = t.Items.Get(itemId);
        if (d == null || d.FunctionName != "SuperWorldChat") return;
        var args = d.FunctionArgs;
        if (args.Count > 1)
        {
            if (args[0].Length > 0) icon = "export_super_icon" + args[0];
            size = (uint)Ms2.Ui.Items.ItemData.Atoi(args[1]);
        }
        if (args.Count > 2)
        {
            colorB = (uint)(int)Wcstoi64Hex(args[2]);
            colorA = colorB;
        }
    }

    /// <summary>_wcstoi64(s, NULL, 16): white space, a sign, an optional 0x, hex digits; 0 when none; saturates.</summary>
    public static long Wcstoi64Hex(string s)
    {
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) neg = s[i++] == '-';
        if (i + 1 < s.Length && s[i] == '0' && (s[i + 1] == 'x' || s[i + 1] == 'X') && i + 2 < s.Length && Uri.IsHexDigit(s[i + 2])) i += 2;
        ulong v = 0;
        bool over = false;
        for (; i < s.Length && Uri.IsHexDigit(s[i]); i++)
        {
            if (v > (ulong.MaxValue >> 4)) over = true;
            v = (v << 4) | (uint)Uri.FromHex(s[i]);
        }
        if (neg) return over || v > (ulong)long.MaxValue + 1 ? long.MinValue : -(long)v;
        return over || v > long.MaxValue ? long.MaxValue : (long)v;
    }

    /// <summary>
    /// The chat log kind of a chat type (FUN_141482f00, messengerdata.cpp:849): 0x10 / 0x19 super 0x17, 0xb / 0x16 world
    /// 0x15, 0xc channel 0x16, 8 guild 3, 0x12 guild megaphone 0x18, 7 party 2, 3 / 4 whisper 4, 0xf 0x11, 0x14 club 0x1a,
    /// any other social 1.
    /// </summary>
    public static int Kind(int type) => type switch
    {
        0x10 or 0x19 => 0x17, 0xb or 0x16 => 0x15, 0xc => 0x16, 8 => 3, 0x12 => 0x18, 7 => 2, 3 or 4 => 4, 0xf => 0x11, 0x14 => 0x1a, _ => 1,
    };

    static readonly string[] SingleQuoteSizes = BuildSizeAttrs("size='", "'");
    static readonly string[] DoubleQuoteSizes = BuildSizeAttrs("SIZE=\"", "\"");

    static string[] BuildSizeAttrs(string prefix, string suffix)
    {
        var a = new string[MessengerBrowser.MaxFontSize - MessengerBrowser.MinFontSize + 1];
        for (int i = 0; i < a.Length; i++)
            a[i] = prefix + (MessengerBrowser.MinFontSize + i).ToString(CultureInfo.InvariantCulture) + suffix;
        return a;
    }

    internal static string SingleQuoteSizeAttr(uint size) =>
        size is >= MessengerBrowser.MinFontSize and <= MessengerBrowser.MaxFontSize
            ? SingleQuoteSizes[size - MessengerBrowser.MinFontSize]
            : $"size='{size.ToString(CultureInfo.InvariantCulture)}'";

    /// <summary>ReplaceFontSize (@0x1418423c0, texttohtml.cpp:717): each size='12' .. size='24' and SIZE="12" .. SIZE="24"
    /// becomes the size (intentionally extended from the client's 12..18 so chat font sizes up to 24 scale cleanly).</summary>
    public static string ReplaceFontSize(uint size, string html)
    {
        string sq = SingleQuoteSizeAttr(size);
        string dq = size is >= MessengerBrowser.MinFontSize and <= MessengerBrowser.MaxFontSize
            ? DoubleQuoteSizes[size - MessengerBrowser.MinFontSize]
            : $"SIZE=\"{size.ToString(CultureInfo.InvariantCulture)}\"";
        for (int i = MessengerBrowser.MinFontSize; i <= MessengerBrowser.MaxFontSize; i++)
        {
            if (i == size) continue;
            int idx = i - MessengerBrowser.MinFontSize;
            html = html.Replace(SingleQuoteSizes[idx], sq, StringComparison.Ordinal)
                       .Replace(DoubleQuoteSizes[idx], dq, StringComparison.Ordinal);
        }
        return html;
    }

    /// <summary>
    /// Prepends a local-time timestamp span ("[HH:MM] " or "[HH:MM:SS] ") inside the first paragraph of a chat HTML
    /// line (after any leading &lt;TEXTFORMAT&gt; and &lt;P&gt; opening tags so paragraph formatting such as super-chat
    /// indent/tabStops is preserved and the timestamp sits on the same line as the message). Returns <paramref name="html"/>
    /// unchanged when <paramref name="mode"/> is <see cref="ChatTimestampMode.Off"/>.
    /// </summary>
    public static string WithTimestamp(string html, DateTime localTime, ChatTimestampMode mode, uint size)
    {
        if (mode == ChatTimestampMode.Off || string.IsNullOrEmpty(html)) return html;
        string prefix = ChatTimestampFormat.FormatPrefix(localTime, mode);
        string span = $"<FONT color='{TimestampColor}' {SingleQuoteSizeAttr(size)}>{prefix}</FONT>";
        int at = ParagraphContentStart(html);
        return html.Insert(at, span);
    }

    static int ParagraphContentStart(string html)
    {
        int i = 0;
        while (i < html.Length)
        {
            int ws = i;
            while (ws < html.Length && char.IsWhiteSpace(html[ws])) ws++;
            if (ws >= html.Length || html[ws] != '<') break;
            int close = html.IndexOf('>', ws + 1);
            if (close < 0) break;
            var tag = html.AsSpan(ws + 1, close - ws - 1).TrimStart();
            int nameEnd = 0;
            while (nameEnd < tag.Length && char.IsLetter(tag[nameEnd])) nameEnd++;
            var name = tag[..nameEnd];
            if (name.Equals("P", StringComparison.OrdinalIgnoreCase) || name.Equals("TEXTFORMAT", StringComparison.OrdinalIgnoreCase))
            {
                i = close + 1;
                continue;
            }
            break;
        }
        return i;
    }
}
