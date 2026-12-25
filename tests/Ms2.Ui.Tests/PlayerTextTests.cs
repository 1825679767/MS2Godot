using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Text another player wrote is shown as typed in every html field: a modified client's markup in a motto, a memo, a title
/// or a name never becomes a link or an event (needs the game data). The probe markup is a web link and an event link; a field
/// that drew either as a link, or opened a page, fails.
/// </summary>
[NonParallelizable]
[DataFixture]
public class PlayerTextTests
{
    internal const string Markup = "<a href='event:externalWeb,https://other.example/x'>click</a>";

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    static UiModel NewModel() => new(GameTables.Shared(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f) };

    static readonly System.Text.RegularExpressions.Regex Anchor = new(
        @"<a\s[^>]*href\s*=\s*['""]event:(?<kind>[A-Za-z]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The event of every live anchor (a real "&lt;a href='event:..'&gt;", not the escaped text of one) in the html
    /// of the text fields under the root.</summary>
    internal static List<string> LinkEvents(AsDisplayObject root)
    {
        var all = new List<string>();
        void Walk(AsDisplayObject o)
        {
            if (o is AsTextField t && t.IsHtml)
                foreach (System.Text.RegularExpressions.Match m in Anchor.Matches(t.htmlText ?? "")) all.Add(m.Groups["kind"].Value);
            if (o is AsContainer c) foreach (var k in c.Children) Walk(k);
        }
        Walk(root);
        return all;
    }

    /// <summary>The events that open a page or are not the dialog's own: any anchor but the chat's own kinds.</summary>
    internal static List<string> Foreign(AsDisplayObject root) =>
        LinkEvents(root).Where(k => k is "externalWeb" or "webPage").ToList();

    /// <summary>The text fields under the root that show the probe text as typed (markup characters in the text).</summary>
    internal static List<AsTextField> TypedFields(AsDisplayObject root)
    {
        var all = new List<AsTextField>();
        void Walk(AsDisplayObject o)
        {
            if (o is AsTextField t && t.Text.Contains("<a href", StringComparison.Ordinal)) all.Add(t);
            if (o is AsContainer c) foreach (var k in c.Children) Walk(k);
        }
        Walk(root);
        return all;
    }

    sealed class CountingTooltips : ITooltipMovie
    {
        public readonly List<string> Calls = new();
        public void Call(string method, object[] args) => Calls.Add(method);
    }

    [TearDown]
    public void Drop()
    {
        UiHost.Tooltips = null;
    }

    /// <summary>A line from another player, as the server sends it.</summary>
    static ChatMessage Line(int type, string text, string name = "Other") =>
        new(1, 2, name, false, 0, text, type, false, 0, "", 0, 0, 0);

    static AsTextField FindText(AsDisplayObject o, string text)
    {
        if (o is AsTextField t && t.Text.Contains(text, StringComparison.Ordinal)) return t;
        if (o is AsContainer c) foreach (var k in c.Children) if (FindText(k, text) is { } r) return r;
        return null;
    }

    static void ClickWord(UiHost h, AsTextField field, string word)
    {
        int at = field.Text.IndexOf(word, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), "the word is drawn");
        var box = field.getCharBoundaries(at + 1);
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        h.Player.Click(gx, gy);
        for (int i = 0; i < 3; i++) h.Player.Tick();
    }

    [Test]
    public void PlayerTextRuleEscapesAndKeepsTheRealChatLinks()
    {
        Assert.That(PlayerText.Escape(null), Is.EqualTo(""));
        Assert.That(PlayerText.Escape("<a href='event:x'>y</a>"), Is.EqualTo("&lt;a href='event:x'&gt;y&lt;/a&gt;"));
        Assert.That(PlayerText.Attribute("a'b\"c<d>&"), Is.EqualTo("a&apos;b&quot;c&lt;d&gt;&amp;"));
        string item = "<A HREF=\"event:itemTooltip,uid,3,uid,15000001,3\">[Thing]</A>";
        Assert.That(PlayerText.Chat("see " + item + " now"), Is.EqualTo("see " + item + " now"));
        foreach (var kind in new[] { "achieveTooltip", "billDialog", "searchFromMeratmarket" })
        {
            string link = $"<A HREF=\"event:{kind},1,2\">[x]</A>";
            Assert.That(PlayerText.Chat(link), Is.EqualTo(link), kind);
        }
        // any other event, a tag in the link text, a quote leaving the attribute, an anchor with more attributes
        foreach (var bad in new[]
        {
            Markup, "<A HREF='event:webPage,https://other.example'>[x]</A>", "<A HREF=\"event:itemTooltip,1\"><b>x</b></A>",
            "<A HREF=\"event:itemTooltip,1\" onclick=\"x\">[x]</A>", "<A HREF=\"event:itemTooltip,1'><a href='event:externalWeb,u'>[x]</A>",
            "<b>bold</b>", "<font color='#ff0000'>red</font>",
        })
        {
            string shown = PlayerText.Chat(bad);
            Assert.That(shown, Does.Not.Contain("<a href='event:externalWeb").And.Not.Contain("<b>").And.Not.Contain("<font").And.Not.Contain("<"), bad);
        }
        Assert.That(PlayerText.Chat("<A HREF=\"event:itemTooltip,1\">[x]</A><a href='event:externalWeb,u'>go</a>"),
            Does.Contain("<A HREF=\"event:itemTooltip,1\">[x]</A>").And.Contain("&lt;a href='event:externalWeb,u'&gt;go&lt;/a&gt;"));
        foreach (int t in new[] { 0, 1, 2, 3, 4, 7, 8, 0xb, 0xc, 0x10, 0x12, 0x14, 0x17, 0x19 }) Assert.That(PlayerText.IsPlayerChatType(t), Is.True, "type " + t);
        foreach (int t in new[] { 5, 6, 9, 10, 0xd, 0xe, 0xf, 0x11, 0x13, 0x16, 0x1a }) Assert.That(PlayerText.IsPlayerChatType(t), Is.False, "type " + t);
    }

    /// <summary>A chat line of another player that carries a web link: drawn as the typed text, and a click on it opens nothing.</summary>
    [TestCase(0)]
    [GameData]
    public void ChatLineMarkupIsShownAsTextAndOpensNothing(int type)
    {
        var (c, h, m, _, _) = HudTests.ChatWindow();
        var opened = new List<string>();
        m.OpenExternalWeb = opened.Add;
        m.OpenWebPage = opened.Add;
        c.Browser.OnUserChat(Line(type, "hi " + Markup + " there"));
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Foreign(h.Player.Root), Is.Empty, "no web link in any field");
        var field = FindText(h.Player.Root, "click");
        Assert.That(field, Is.Not.Null, "the line is drawn");
        Assert.That(field.Text, Does.Contain("<a href='event:externalWeb"), "the markup is the text");
        ClickWord(h, field, "click");
        Assert.That(opened, Is.Empty, "a click opens nothing");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The server's item link in a player's line stays a link: one click, one tooltip.</summary>
    [Test]
    [GameData]
    public void ChatItemLinkOfAPlayerLineStillOpensItsTooltip()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        var tips = new CountingTooltips();
        UiHost.Tooltips = tips;
        c.Browser.OnItemLinks(new ChatItemLinks(new[] { new EquipItem { Id = 15000001, Uid = 101, Rarity = 3, Amount = 1 } }));
        c.Browser.OnUserChat(Line(0, "look <A HREF=\"event:itemTooltip,101,3,101,15000001,3\">[Thing]</A> and " + Markup));
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var field = FindText(h.Player.Root, "[Thing]");
        Assert.That(field, Is.Not.Null);
        Assert.That(Foreign(h.Player.Root), Is.Empty);
        Assert.That(LinkEvents(h.Player.Root), Does.Contain("itemTooltip"), "the item link is live");
        ClickWord(h, field, "[Thing]");
        Assert.That(tips.Calls.Count(x => x == "createTooltip"), Is.EqualTo(1));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>A name with a quote and markup does not end the link's attribute, so it cannot add an event of its own.</summary>
    [Test]
    [GameData]
    public void ChatNameCannotLeaveItsLinkAttribute()
    {
        var (c, h, m, _, _) = HudTests.ChatWindow();
        var opened = new List<string>();
        m.OpenExternalWeb = opened.Add;
        m.OpenWebPage = opened.Add;
        string name = "x'><a href='event:externalWeb,https://other.example/n'>pwn</a><a href='";
        c.Browser.OnUserChat(Line(0, "plain words", name));
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Foreign(h.Player.Root), Is.Empty);
        var field = FindText(h.Player.Root, "plain words");
        Assert.That(field, Is.Not.Null);
        ClickWord(h, field, "pwn");
        Assert.That(opened, Is.Empty);
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AMottoTooltipDrawsAsTyped()
    {
        Packs();
        var me = UiFixture.Character();
        var c = new MyInfoController { Record = () => { var i = me.ToPcInfo(0); i.Motto = Markup; return i; }, StatPoints = me.StatPoints };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, NewModel());
        Assert.That(h.Load(), Is.True);
        for (int i = 0; i < 10; i++) { p.Tick(); c.Process(i * 16); }
        string text = Rt.ToString(h.Get(h.Get(h.Child("m_todayMemoBtn"), "_tooltipData"), "text"));
        Assert.That(text, Does.Not.Contain("<a "));
        var tip = TooltipTests.DrawStage(AsTooltip.Text(text));
        Assert.That(Foreign(tip.Stage), Is.Empty);
        Assert.That(TypedFields(tip.Stage), Is.Not.Empty, "the markup is drawn as text");
    }

    [Test]
    [GameData]
    public void AMinimapPlayerTooltipDrawsAsTyped()
    {
        var tables = GameTables.Shared(Packs(), "en");
        string tip = MinimapController.OtherPlayerTip(tables, new MinimapController.OtherPlayer { Name = Markup, TodayMemo = Markup });
        var p = TooltipTests.DrawStage(AsTooltip.Text(tip));
        Assert.That(Foreign(p.Stage), Is.Empty);
        Assert.That(TypedFields(p.Stage), Is.Not.Empty);
    }

    /// <summary>The balloon over a head and the guild megaphone notice take the receive-point text: another player's markup
    /// is the typed text, a real item link stays a link.</summary>
    [Test]
    public void BalloonAndMegaphoneGetTheShownAsTypedText()
    {
        var seen = new List<string>();
        var notices = new List<string>();
        var b = new MessengerBrowser
        {
            ChatBalloon = (n, t, type) => seen.Add(t),
            ShowSystemNotice = (t, _, _) => notices.Add(t),
        };
        string item = "<A HREF=\"event:itemTooltip,1,2,3\">[x]</A>";
        b.OnUserChat(Line(0, Markup + item));
        b.OnUserChat(Line(0x12, Markup + item, "a<b>n"));
        Assert.That(seen, Has.Count.EqualTo(2));
        foreach (var t in seen) Assert.That(t, Does.Contain("&lt;a href='event:externalWeb"));
        foreach (var t in seen) Assert.That(t, Does.Not.Contain("<a ").And.Contain(item));
        Assert.That(notices, Is.Not.Empty);
        foreach (var n in notices) Assert.That(n, Does.Not.Contain("<a ").And.Not.Contain("<b>"));
    }

    /// <summary>The rock-paper-scissors line (0x17) is a player's text the server gives back to the whole field, and it shows
    /// only in the speaker's balloon, an html field: a link or a picture in it is the typed text.</summary>
    [Test]
    public void TheRockPaperScissorsLineIsShownAsTypedInTheBalloon()
    {
        var seen = new List<string>();
        var b = new MessengerBrowser { ChatBalloon = (n, t, type) => seen.Add(t) };
        b.OnUserChat(Line(0x17, Markup + "<img src='x'>"));
        Assert.That(seen, Has.Count.EqualTo(1));
        Assert.That(seen[0], Does.Not.Contain("<a ").And.Not.Contain("<img"));
        Assert.That(seen[0], Does.Contain("&lt;a href='event:externalWeb").And.Contain("&lt;img src='x'&gt;"));
    }

    /// <summary>UIMessenger::TypeEmoticon (@0x141a10010, client/ms2/uimessenger.cpp:1448) and
    /// UIGroupMessenger::SendEmoticonImage (@0x14194afc0, client/ms2/uigroupmessenger.cpp:936) send an inline
    /// img://emoticon:&lt;id&gt; tag. PlayerText.Chat keeps only those exact single-quoted client forms with bounded
    /// dimensions unescaped and escapes every non-client img form, attribute, oversized size, or nested tag.</summary>
    [Test]
    public void ChatKeepsEmoticonStickerTagsAndEscapesOtherImages()
    {
        string sized = "<img src='img://emoticon:101001' vspace='-3' width='48' height='48' />";
        string unsized = "<img src='img://emoticon:200' vspace='-3'  />";
        Assert.That(PlayerText.Chat(sized), Is.EqualTo(sized));
        Assert.That(PlayerText.Chat(unsized), Is.EqualTo(unsized));
        Assert.That(PlayerText.Chat("hi " + sized + " <img src='http://other.example/x.png' />"),
            Is.EqualTo("hi " + sized + " &lt;img src='http://other.example/x.png' /&gt;"));

        foreach (var bad in new[]
        {
            "<img src='img://icon:item/1.png' />",
            "<img src='img://ugc:1/2.png' />",
            "<img src='img://emoticon:abc' vspace='-3' />",
            "<img src='img://emoticon:100/../../x' vspace='-3' />",
            "<img src='img://emoticon:100' onerror='x' />",
            "<img src='img://emoticon:100' vspace='bad' />",
            "<img src='img://emoticon:100\"' />",
            "<img src='img://emoticon:101001'>",
            "<img src='img://emoticon:101001' />",
            "<IMG SRC=\"img://emoticon:42\" vspace=\"0\" width=\"32\" height=\"32\">",
            "<img src=\"img://emoticon:42\" vspace=\"-3\" width=\"48\" height=\"48\" />",
            "<img src='img://emoticon:101001' vspace='-3' width='48' width='9999' />",
            "<img src='img://emoticon:101001' height='48' width='48' vspace='-3' />",
            "<img src='img://emoticon:101001' vspace='-3' width='-50' height='-50' />",
            "<img src='img://emoticon:101001' vspace='-3' width='999' height='999' />",
            "<img src='img://emoticon:101001' vspace='999' />",
            "<img src='img://emoticon:101001' vspace='-101' />",
            "<img src='img://emoticon:101001' vspace='-3' width='257' height='48' />",
            "<img src='img://emoticon:9999999999' vspace='-3'  />",
            "<img src='img://emoticon:101001' vspace='-3\"' />",
            "<img src='img://emoticon:100' vspace='-3' <script>>",
        })
        {
            Assert.That(PlayerText.Chat(bad), Does.Not.Contain("<img").And.Not.Contain("<IMG").And.Not.Contain("<"), bad);
        }

        // Nested anchor wrapping an emoticon tag: the anchor must be escaped so zero live <a> links survive
        string wrapped = "<a href='event:itemTooltip,1'><img src='img://emoticon:100' vspace='-3'  /></a>";
        string escapedWrapped = PlayerText.Chat(wrapped);
        Assert.That(escapedWrapped, Does.Not.Contain("<a").And.Not.Contain("</a>"));
        Assert.That(escapedWrapped, Does.Contain("&lt;a href='event:itemTooltip,1'&gt;")
            .And.Contain("<img src='img://emoticon:100' vspace='-3'  />")
            .And.Contain("&lt;/a&gt;"));
    }

    /// <summary>Every emoticon entry in ChatEmoticonTable emits a tag via TypeEmoticon/SendEmoticonImage that
    /// PlayerText.Chat passes unescaped across both KMS and GMS2 data sets.</summary>
    [Test]
    [GameData]
    public void ChatKeepsEveryClientEmoticonTableTagUnescaped()
    {
        var table = HudTests.Model().Tables.ChatEmoticonData;
        var all = table.Emoticons.ToList();
        Assert.That(all, Is.Not.Empty);
        foreach (var emo in all)
        {
            string size = emo.Width != 0 || emo.Height != 0 ? $"width='{emo.Width}' height='{emo.Height}'" : "";
            string tag = $"<img src='img://emoticon:{emo.Id}' vspace='{emo.VSpace}' {size} />";
            Assert.That(PlayerText.Chat(tag), Is.EqualTo(tag), $"emoticon {emo.Id}");
        }
    }

    /// <summary>An emoticon sticker sent in a player's chat line stays an inline img tag in the chat window rather than
    /// showing raw &lt;img src='img://emoticon:...'&gt; markup as text.</summary>
    [Test]
    [GameData]
    public void ChatEmoticonStickerRendersAsInlineImageNotRawTag()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        string sticker = "<img src='img://emoticon:101001' vspace='-3' width='48' height='48' />";
        c.Browser.OnUserChat(Line(0, sticker));
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();

        var rawTag = FindText(h.Player.Root, "<img");
        Assert.That(rawTag, Is.Null, "the emoticon sticker tag must not be escaped into visible text");

        var htmlFields = new List<AsTextField>();
        void Walk(AsDisplayObject o)
        {
            if (o is AsTextField t && t.IsHtml && (t.htmlText ?? "").Contains("img://emoticon:101001", StringComparison.Ordinal))
                htmlFields.Add(t);
            if (o is AsContainer k) foreach (var ch in k.Children) Walk(ch);
        }
        Walk(h.Player.Root);
        Assert.That(htmlFields, Is.Not.Empty, "the chat field keeps the live img://emoticon:101001 tag in htmlText");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// UIPartyDPSDialog::vfunc_28 (uipartydialog.cpp:1342-1368) and UIChaosDPSDialog::vfunc_28 (uichaosdpsdialog.cpp:238-264)
    /// format s_partydps_notice_history_* / s_chaosdps_notice_history_* (containing &lt;b&gt;...&lt;/b&gt;) and send them via
    /// CommandChat kind 7 (party chat). UIMessengerBrowser::vfunc_84 (uimessenger.cpp:2837,2957) preserves &lt;b&gt; tags so the
    /// chat field renders them bold with no literal &lt;b&gt; tags, while arbitrary &lt;b&gt; or other HTML in player chat stays escaped.
    /// </summary>
    [Test]
    [GameData("kms", "gms2")]
    public void PartyAndChaosDpsNoticeRendersBoldInPartyChatNotLiteralTags()
    {
        var (c, h, m, _, _) = HudTests.ChatWindow();
        var t = m.Tables;
        string mode0 = t.Common(BattleRecordManager.ModeKey(0));

        // Build real Party DPS and Chaos DPS notice lines from the active GameTables (both KMS and GMS2 data sets)
        string BuildNotice(string prefixKey) =>
            Ms2.Quest.ClientFormat.Format(t.Common(prefixKey + "_notice_history_prefix"), 12, 51, 32, mode0)
            + Ms2.Quest.ClientFormat.Format(t.Common(prefixKey + "_notice_history_row"), 1, "Alpha", "12,345")
            + Ms2.Quest.ClientFormat.Format(t.Common(prefixKey + "_notice_history_row"), 2, "Beta", "0")
            + Ms2.Quest.ClientFormat.Format(t.Common(prefixKey + "_notice_history_total_time"), "00:00:51");

        foreach (string key in new[] { "s_partydps", "s_chaosdps" })
        {
            string notice = BuildNotice(key);
            Assert.That(notice, Does.Contain("<b>").And.Contain("</b>"), key + " template carries bold tags");

            // 1. Party chat (type 7): bold renders as HTML <B>, no literal <b> or </b> in visible text
            c.Browser.OnUserChat(Line(7, notice, "Alpha"));
            c.Browser.Process();
            for (int i = 0; i < 5; i++) h.Player.Tick();

            Assert.That(FindText(h.Player.Root, "<b>"), Is.Null, key + ": literal <b> must not appear in party chat");
            Assert.That(FindText(h.Player.Root, "</b>"), Is.Null, key + ": literal </b> must not appear in party chat");
            var field = FindText(h.Player.Root, "12,345");
            Assert.That(field, Is.Not.Null, key + ": DPS summary must be drawn in chat");
            Assert.That(field.htmlText, Does.Contain("<B>").Or.Contain("<b>"), key + ": bold tag preserved in htmlText");
            int idx = field.Text.IndexOf("1. Alpha", StringComparison.Ordinal);
            Assert.That(idx, Is.GreaterThanOrEqualTo(0), key + ": ranked row visible");
            Assert.That(Rt.ToBoolean(field.getTextFormat(idx, idx + "1. Alpha".Length).bold), Is.True, key + ": ranked row rendered bold");
        }

        // 2. Arbitrary <b>bold</b> in party chat (type 7) stays escaped (shown literally, not bold)
        c.Browser.OnUserChat(Line(7, "plain <b>NotBold</b> text", "Alpha"));
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var rawBold = FindText(h.Player.Root, "<b>NotBold</b>");
        Assert.That(rawBold, Is.Not.Null, "arbitrary <b> in party chat must stay escaped");

        // 3. Same DPS notice sent on normal chat (type 0) stays escaped
        string nonPartyNotice = BuildNotice("s_partydps");
        c.Browser.OnUserChat(Line(0, nonPartyNotice, "Gamma"));
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(FindText(h.Player.Root, "<b>"), Is.Not.Null, "DPS notice markup outside party chat must stay escaped");

        // 4. Forged DPS notice injecting an anchor or image tag inside a member name stays escaped
        string forged = Ms2.Quest.ClientFormat.Format(t.Common("s_partydps_notice_history_prefix"), 12, 51, 32, mode0)
            + Ms2.Quest.ClientFormat.Format(t.Common("s_partydps_notice_history_row"), 1, Markup, "99")
            + Ms2.Quest.ClientFormat.Format(t.Common("s_partydps_notice_history_total_time"), "00:00:10");
        c.Browser.OnUserChat(Line(7, forged, "Alpha"));
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Foreign(h.Player.Root), Is.Empty, "forged DPS notice must never create a live link");

        // 5. Player typing a DPS notice string into chat input escapes < and > on the send side (FUN_141842320)
        string typed = MessengerController.Escape(BuildNotice("s_partydps"));
        Assert.That(typed, Does.Not.Contain("<b>").And.Contain("&lt;b&gt;"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    public void IsDpsNoticeAcceptsOnlyExactTemplateBoldStructure()
    {
        const string p = "<b>Meter - {3}</b> [{0:02d}:{1:02d}:{2:02d}]";
        const string r = "[<b>{0}. {1}</b> — {2}]";
        const string tt = " <b>Elapsed Time:</b> {0}";

        // 0 rows, 1 row, 10 rows (with and without leading space before total_time)
        Assert.That(PlayerText.IsDpsNotice("<b>Meter - Total Damage</b> [12:01:02]<b>Elapsed Time:</b> 00:00:10", p, r, tt), Is.True);
        Assert.That(PlayerText.IsDpsNotice("<b>Meter - Total Damage</b> [12:01:02][<b>1. Hero</b> — 12,345] <b>Elapsed Time:</b> 00:00:10", p, r, tt), Is.True);
        var tenRows = string.Concat(Enumerable.Range(1, 10).Select(i => $"[<b>{i}. P{i}</b> — {i * 100}]"));
        Assert.That(PlayerText.IsDpsNotice($"<b>Meter - DPS</b> [01:02:03]{tenRows}<b>Elapsed Time:</b> 00:01:23", p, r, tt), Is.True);

        // 11 rows, arbitrary <b>, injected link/img/font, trailing text, or non-plain template rejected
        var elevenRows = tenRows + "[<b>11. P11</b> — 1100]";
        Assert.That(PlayerText.IsDpsNotice($"<b>Meter - DPS</b> [01:02:03]{elevenRows}<b>Elapsed Time:</b> 00:01:23", p, r, tt), Is.False);
        Assert.That(PlayerText.IsDpsNotice("<b>bold</b>", p, r, tt), Is.False);
        Assert.That(PlayerText.IsDpsNotice("<b>Meter - Total Damage</b> [12:01:02][<b>1. <a href='event:externalWeb,x'>x</a></b> — 0]<b>Elapsed Time:</b> 00:00:10", p, r, tt), Is.False);
        Assert.That(PlayerText.IsDpsNotice("<b>Meter - Total Damage</b> [12:01:02][<b>1. Hero</b> — 0]<b>Elapsed Time:</b> 00:00:10 <img src='x'/>", p, r, tt), Is.False);
        Assert.That(PlayerText.IsDpsNotice("<b>Meter - Total Damage</b> [12:01:02]<b>Elapsed Time:</b> 00:00:10", "<b onclick='x'>Meter - {3}</b> [{0:02d}:{1:02d}:{2:02d}]", r, tt), Is.False);
    }

    [Test]
    [GameData("kms", "gms2")]
    public void IsDpsNoticeMatchesAllSevenModesOnBothDataSets()
    {
        var t = HudTests.Model().Tables;
        foreach (string key in new[] { "s_partydps", "s_chaosdps" })
            for (int mode = 0; mode < 7; mode++)
            {
                string modeName = t.Common(BattleRecordManager.ModeKey(mode));
                string notice = Ms2.Quest.ClientFormat.Format(t.Common(key + "_notice_history_prefix"), 9, 8, 7, modeName)
                    + Ms2.Quest.ClientFormat.Format(t.Common(key + "_notice_history_row"), 1, "Hero", mode is 4 or 5 ? "75.00%" : "1,234")
                    + Ms2.Quest.ClientFormat.Format(t.Common(key + "_notice_history_total_time"), "00:02:03");
                Assert.That(PlayerText.IsDpsNotice(notice, t), Is.True, $"{key} mode {mode}: {notice}");
            }
    }
}
