using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Whole-list sweep of markup handling across every chat type (UserChat 0x1D, UIMessengerBrowser::vfunc_84,
/// uimessenger.cpp:2829) and every system notice / banner / box / balloon path (CSceneStateGame::OnNotice,
/// scenestategame.cpp:9216; UIMessengerBrowser::FUN_141a247c0, uimessenger.cpp:3247; UISystemText::ShowMessage,
/// uisystemtext.cpp:233; UITopLayerNotify::ShowMessage, uitoplayernotify.cpp:97; UIMessageBox::ShowMessage,
/// uimessagebox.cpp:564; Scaleform StyledText::ParseHtml, sfr_render_05i.cpp:155,526,788,1089).
/// </summary>
[DataFixture]
public class ChatMarkupSweepTests
{
    static (MessengerController C, UiHost H, UiModel M) OpenChat()
    {
        var packs = TestData.Packs(DataSets.Dir());
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var m = new UiModel(GameTables.Shared(packs, lang)) { HasLocalPlayer = true };
        m.Player.Name = "Hero";
        var browser = new MessengerBrowser { Model = m, LocalCharacterId = () => 99, FeatureEnabled = f => f == ChatHtml.ChatFormatFeature };
        browser.ShowSystemNotice = (t, _, log) => { if (log) browser.AddSystemLine(t, TalkKind.SystemNotice); };
        var c = new MessengerController(m.Tables.DefaultMessengers[0], "messengerdialog0.xml", true, browser);
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (c, h, m);
    }

    static AsTextField OutputField(UiHost h)
    {
        var area = h.Child("m_textOutput");
        Assert.That(area, Is.Not.Null, "m_textOutput");
        var tf = h.Get(area, "textField") as AsTextField;
        Assert.That(tf, Is.Not.Null, "m_textOutput.textField");
        return tf;
    }

    static HtmlFormat[] ParseRenderHtml(AsTextField tf, out string plain)
    {
        string html = FieldTextSource.Html(tf);
        Assert.That(html, Is.Not.Null, "field renders as html");
        var (text, formats) = HtmlText.Parse(html, multiline: true, newLine: '\n', literalNewLines: true);
        plain = text;
        return formats;
    }

    static void AssertWordBold(AsTextField tf, string word, bool expectedBold, string label)
    {
        var formats = ParseRenderHtml(tf, out string plain);
        int at = plain.IndexOf(word, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), $"{label}: expected '{word}' in '{plain}'");
        for (int i = 0; i < word.Length; i++)
            Assert.That(formats[at + i].Bold, Is.EqualTo(expectedBold),
                $"{label}: char '{word[i]}' at +{i} bold={formats[at + i].Bold}, expected {expectedBold}");
    }

    static NoticeMessage RawNotice(ushort flags, string text, ushort arg = 0, int top = 0) =>
        new(4, flags, new StringIdText(false, 0, 0, Array.Empty<string>(), text), arg, top);

    static ChatMessage RawChat(int type, string text, string name = "Other", bool gm = false) =>
        new(1, 2, name, false, 0, text, type, gm, 0, "", 0, 0, 0);

    /// <summary>
    /// OnNotice (0x71, flags 0 / 1 / 0x101 / 0x200 / 0x400): server HTML markup renders in the chat log
    /// (B/I/U/FONT), unknown tags are stripped as Scaleform does (sfr_render_05i.cpp:1089), and entity-encoded
    /// &amp;lt;b&amp;gt; renders as literal &lt;b&gt; (SGMLParser::ParseContent, sfr_render_05i.cpp:526).
    /// </summary>
    [Test]
    [GameData]
    public void NoticeChatPathsRenderServerMarkupAndDecodeEntitiesLiterally()
    {
        var (c, h, _) = OpenChat();
        var notices = new NoticeController
        {
            Tables = c.Browser.Model.Tables,
            ChatLine = c.Browser.AddSystemLine,
            ShowMessage = (_, _, _) => { },
            TopLayerNotify = (_, _) => { },
        };

        foreach (ushort flags in new ushort[] { 0, 1, 0x101, 0x200, 0x400 })
        {
            string tag = $"F{flags:x}";
            notices.OnNotice(RawNotice(flags,
                $"<b>{tag}Bold</b> <i>{tag}It</i> <u>{tag}Un</u> <font color='#ff0000'>{tag}Red</font> <unknown>{tag}Unk</unknown> &lt;b&gt;{tag}Lit&lt;/b&gt;"));
        }
        c.Browser.Process();
        for (int i = 0; i < 3; i++) h.Player.Tick();

        var tf = OutputField(h);
        var formats = ParseRenderHtml(tf, out string plain);

        foreach (ushort flags in new ushort[] { 0, 1, 0x101, 0x200, 0x400 })
        {
            string tag = $"F{flags:x}";
            AssertWordBold(tf, $"{tag}Bold", true, $"notice 0x{flags:x}");

            int itAt = plain.IndexOf($"{tag}It", StringComparison.Ordinal);
            Assert.That(itAt, Is.GreaterThanOrEqualTo(0), $"notice 0x{flags:x} italic present");
            Assert.That(formats[itAt].Italic, Is.True, $"notice 0x{flags:x} italic");

            int unAt = plain.IndexOf($"{tag}Un", StringComparison.Ordinal);
            Assert.That(unAt, Is.GreaterThanOrEqualTo(0), $"notice 0x{flags:x} underline present");
            Assert.That(formats[unAt].Underline, Is.True, $"notice 0x{flags:x} underline");

            int redAt = plain.IndexOf($"{tag}Red", StringComparison.Ordinal);
            Assert.That(redAt, Is.GreaterThanOrEqualTo(0), $"notice 0x{flags:x} font color present");
            Assert.That(formats[redAt].Color, Is.EqualTo(0xff0000u), $"notice 0x{flags:x} red color");

            // Unknown tag: stripped by SGML parser, content rendered plain
            Assert.That(plain, Does.Contain($"{tag}Unk").And.Not.Contain("<unknown>"), $"notice 0x{flags:x} unknown tag");
            AssertWordBold(tf, $"{tag}Unk", false, $"notice 0x{flags:x} unknown plain");

            // Entity-encoded &lt;b&gt; must stay literal text (never bold)
            Assert.That(plain, Does.Contain($"<b>{tag}Lit</b>"), $"notice 0x{flags:x} literal entities");
            AssertWordBold(tf, $"<b>{tag}Lit</b>", false, $"notice 0x{flags:x} literal not bold");
        }
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// Whole-list sweep of every UserChat type (0..0x1a): player chat types keep raw/typed &lt;b&gt; literal
    /// (never bold), while server chat types (Notice 9, NoticeAlert 0x11/0x1a, MeretNoticeAlert 0xd/0xe,
    /// System 0x13) render &lt;b&gt; bold and strip unknown tags just like UIMessengerBrowser::vfunc_84.
    /// </summary>
    [Test]
    [GameData]
    public void EveryUserChatTypeMatchesClientMarkupRule()
    {
        var (c, h, _) = OpenChat();
        c.Browser.ClubName = _ => "TestClub";

        // Verify ChatBalloon and WhisperNotify sinks receive escaped text for player chat types
        var balloonTexts = new List<(int Type, string Text)>();
        var whisperTexts = new List<string>();
        c.Browser.ChatBalloon = (_, text, type) => balloonTexts.Add((type, text));
        c.Browser.WhisperNotify = (_, text, _) => whisperTexts.Add(text);

        // Player chat types that format into the chat log (normal, whisper from/to, party, guild, world,
        // channel, super, guild megaphone, club). Types 1/2 use s_html_chat_channel (0x670) with 9 args (no home link)
        // just like texttohtml.cpp:505, so test them separately via ChatHtml.Line. Both raw <b> and send-escaped &lt;b&gt; must stay literal.
        int[] playerLogged = { 0, 3, 4, 7, 8, 0xb, 0xc, 0x10, 0x12, 0x14 };
        foreach (int type in playerLogged)
        {
            c.Browser.OnUserChat(RawChat(type, $"<b>P{type:x}Raw</b> &lt;b&gt;P{type:x}Esc&lt;/b&gt; <unknown>P{type:x}Unk</unknown>"));
        }

        // Player chat types 1 and 2 (legacy channel chat: texttohtml.cpp:505 passes 9 args to 0x670):
        // verify OnUserChat escapes them before ChatBalloon AND ChatHtml.Line carries escaped entities with no bold formatting.
        var legacyCtx = new ChatHtml.Context { Tables = c.Browser.Model.Tables, FeatureEnabled = f => f == ChatHtml.ChatFormatFeature };
        foreach (int type in new[] { 1, 2 })
        {
            string raw = $"<b>P{type:x}Raw</b> &lt;b&gt;P{type:x}Esc&lt;/b&gt;";
            c.Browser.OnUserChat(RawChat(type, raw));
            Assert.That(balloonTexts.Any(b => b.Type == type && b.Text == $"&lt;b&gt;P{type:x}Raw&lt;/b&gt; &lt;b&gt;P{type:x}Esc&lt;/b&gt;"),
                Is.True, $"type {type} balloon escaped");
            string html = ChatHtml.Line(legacyCtx, RawChat(type, raw), PlayerText.Chat(raw), 17);
            Assert.That(html, Does.Contain($"&lt;b&gt;P{type:x}Raw&lt;/b&gt;").And.Not.Contain($"<b>P{type:x}Raw</b>"), $"type {type} ChatHtml.Line escaped");
            var (_, legacyFormats) = HtmlText.Parse(html, multiline: true, newLine: '\n', literalNewLines: true);
            Assert.That(legacyFormats.Any(f => f.Bold), Is.False, $"type {type} ChatHtml.Line has no bold runs");
        }

        // Player chat types 0x17 (RPS balloon) and 0x19 (wedding) also go through PlayerText.Chat
        Assert.That(PlayerText.IsPlayerChatType(0x17), Is.True);
        Assert.That(PlayerText.IsPlayerChatType(0x19), Is.True);
        c.Browser.OnUserChat(RawChat(0x17, "<b>RpsRaw</b>"));
        Assert.That(balloonTexts.Any(b => b.Type == 0x17 && b.Text == "&lt;b&gt;RpsRaw&lt;/b&gt;"), Is.True, "type 0x17 balloon escaped");
        Assert.That(balloonTexts.Any(b => b.Type == 0 && b.Text.Contains("&lt;b&gt;P0Raw&lt;/b&gt;")), Is.True, "type 0 balloon escaped");
        Assert.That(whisperTexts, Has.Some.Contains("&lt;b&gt;P3Raw&lt;/b&gt;"), "whisper notify escaped");

        // Server-authored UserChat types that reach the chat log (Notice 9, MeretNoticeAlert 0xd/0xe,
        // NoticeAlert 0x11/0x1a, System 0x13).
        int[] serverLogged = { 9, 0xd, 0xe, 0x11, 0x13, 0x1a };
        foreach (int type in serverLogged)
        {
            c.Browser.OnUserChat(RawChat(type, $"<b>S{type:x}Bold</b> <unknown>S{type:x}Unk</unknown> &lt;b&gt;S{type:x}Lit&lt;/b&gt;"));
        }

        // Group chat: exercise real GroupMessengerBrowserController.QueueTalkLog and AddNoticeLine on a loaded window.
        {
            var packs = TestData.Packs(DataSets.Dir());
            var movies = TestData.Movies(packs);
            var gmModel = c.Browser.Model;
            var groupHosts = new Dictionary<GroupMessengerController, UiHost>();
            UiHost OpenGroupMovie(UiController ctrl)
            {
                var (rt, p) = movies.Open(ctrl.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
                p.StageW = 1280; p.StageH = 720;
                var gh = new UiHost(p, ctrl, gmModel);
                Assert.That(gh.Load(), Is.True, ctrl.Movie + " load: " + string.Join("; ", rt.Errors));
                for (int i = 0; i < 10; i++) p.Tick();
                return gh;
            }
            var gb = new GroupMessengerBrowserController
            {
                Common = id => gmModel.Tables.Common(id) ?? "",
                LocalName = () => "Hero",
                LocalCharacterId = () => 99,
            };
            gb.Names.Model = gmModel;
            gb.Names.ServerTime = () => 0;
            gb.Book.Common = gb.Common;
            gb.Book.Send = _ => { };
            gb.Book.LocalName = gb.LocalName;
            gb.Book.Messenger = () => gb;
            gb.Book.ShownBox = () => null;
            gb.Book.ShowBox = _ => { };
            gb.OpenWindow = w => { groupHosts[w] = OpenGroupMovie(w); return true; };
            gb.Book.AddChat(new GroupChat { Oid = 1 }.With(99));
            var gbh = OpenGroupMovie(gb);
            gb.OpenJoinedChatWindows();
            gb.QueueTalkLog(1, "Other", "<b>GroupPlayer</b>");
            gb.AddNoticeLine(1, "System", "<b>GroupNotice</b> <unknown>GrpUnk</unknown> &lt;b&gt;GrpLit&lt;/b&gt;");
            gb.Process();
            var gwh = groupHosts[gb.FindWindowByGroupId(1)];
            for (int i = 0; i < 10; i++) gwh.Player.Tick();
            var groupFields = TooltipTests.TextFields(gwh.Player.Root);
            var playerTf = groupFields.FirstOrDefault(t => (t.Text ?? "").Contains("<b>GroupPlayer</b>"));
            Assert.That(playerTf, Is.Not.Null, "group chat player <b> stays literal");
            AssertWordBold(playerTf, "<b>GroupPlayer</b>", false, "group chat player not bold");
            var noticeTf = groupFields.FirstOrDefault(t => (t.Text ?? "").Contains("GroupNotice"));
            Assert.That(noticeTf, Is.Not.Null, "group chat system notice displayed");
            AssertWordBold(noticeTf, "GroupNotice", true, "group chat system notice bold");
            Assert.That(noticeTf.Text, Does.Not.Contain("<b>GroupNotice</b>").And.Contain("GrpUnk").And.Contain("<b>GrpLit</b>"));
            AssertWordBold(noticeTf, "<b>GrpLit</b>", false, "group chat notice literal entity not bold");
            Assert.That(gbh.RT.Errors, Is.Empty);
            Assert.That(gwh.RT.Errors, Is.Empty);
        }

        c.Browser.Process();
        for (int i = 0; i < 3; i++) h.Player.Tick();

        var tf = OutputField(h);
        ParseRenderHtml(tf, out string plain);

        foreach (int type in playerLogged)
        {
            string label = $"player chat 0x{type:x}";
            Assert.That(plain, Does.Contain($"<b>P{type:x}Raw</b>"), label);
            Assert.That(plain, Does.Contain($"<b>P{type:x}Esc</b>"), label);
            Assert.That(plain, Does.Contain($"<unknown>P{type:x}Unk</unknown>"), label);
            AssertWordBold(tf, $"<b>P{type:x}Raw</b>", false, label + " raw not bold");
            AssertWordBold(tf, $"<b>P{type:x}Esc</b>", false, label + " esc not bold");
        }

        foreach (int type in serverLogged)
        {
            string label = $"server chat 0x{type:x}";
            AssertWordBold(tf, $"S{type:x}Bold", true, label + " bold");
            Assert.That(plain, Does.Not.Contain($"<b>S{type:x}Bold</b>"), label + " no raw <b>");
            Assert.That(plain, Does.Contain($"S{type:x}Unk").And.Not.Contain($"<unknown>S{type:x}Unk</unknown>"), label + " unknown stripped");
            Assert.That(plain, Does.Contain($"<b>S{type:x}Lit</b>"), label + " entity literal");
            AssertWordBold(tf, $"<b>S{type:x}Lit</b>", false, label + " entity not bold");
        }

        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// On-screen notice movies (UISystemText Gm/Emergency/Warning2/Info, UITopLayerNotify, UIMessageBox):
    /// verify how each movie handles server HTML markup (&lt;b&gt; / &lt;font&gt; / unknown tags / entities).
    /// </summary>
    [Test]
    [GameData]
    public void NoticeMoviesRenderServerMarkup()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var movies = TestData.Movies(packs);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var m = new UiModel(GameTables.Shared(packs, lang)) { HasLocalPlayer = true };

        // 1. UISystemText (flags 4 Gm, 0x10 Emergency, 0x400 Warning2, UserChat Info)
        {
            var sys = new SystemTextController { TickMs = () => 0u };
            var (rt, p) = movies.Open(sys.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            var h = new UiHost(p, sys, m);
            Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
            for (int i = 0; i < 3; i++) p.Tick();

            const string probe = "<b>SysBold</b> <unknown>SysUnk</unknown> &lt;b&gt;SysLit&lt;/b&gt;";
            var cases = new (int Type, int Opt, string Clip, bool ExpectHtml)[]
            {
                (SystemTextController.Info, 0, "m_gameInfoMessage", false),
                (SystemTextController.Warning2, 0, "m_gameWarnMessage2", false),
                (SystemTextController.Gm, 0, "m_gmMessage", true),
                (SystemTextController.Emergency, 3000, "m_emergency", false),
            };
            foreach (var (type, opt, clipName, expectHtml) in cases)
            {
                sys.ShowMessage(probe, type, opt);
                for (int i = 0; i < 4; i++) p.Tick();
                var clip = h.Child(clipName) as AsDisplayObject;
                Assert.That(clip, Is.Not.Null, clipName);
                var tfs = TooltipTests.TextFields(clip).Where(t => (t.Text ?? "").Contains("SysBold")).ToList();
                Assert.That(tfs, Is.Not.Empty, $"{clipName} should display SysBold");
                var tf = tfs[0];
                Assert.That(tf.IsHtml, Is.EqualTo(expectHtml), clipName);
                if (expectHtml)
                {
                    AssertWordBold(tf, "SysBold", true, clipName);
                    Assert.That(tf.Text, Does.Not.Contain("<b>SysBold</b>").And.Contain("SysUnk").And.Contain("<b>SysLit</b>"), clipName);
                }
                else
                {
                    Assert.That(tf.Text, Is.EqualTo(probe), $"{clipName} plain .text should keep raw server text");
                }
            }
            Assert.That(rt.Errors, Is.Empty);
        }

        // 2. UITopLayerNotify (flags 0x200: the movie's own AS3 writes .text; the companion chat line uses htmlText)
        {
            const string topProbe = "<b>TopBold</b> <unknown>TopUnk</unknown> &lt;b&gt;TopLit&lt;/b&gt;";
            var top = new TopLayerNotifyController();
            Player p = null;
            UiHost h = null;
            top.LoadMovie = () =>
            {
                var (rt, player) = movies.Open(top.Movie, r => r.Budget = 20_000_000);
                p = player; p.StageW = 1280; p.StageH = 720;
                h = new UiHost(p, top, m);
                Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
            };
            top.UnloadMovie = () => h?.Unload();
            top.ShowMessage(topProbe, 3000);
            for (int i = 0; i < 4; i++) p.Tick();
            var tfs = TooltipTests.TextFields(p.Stage).Where(t => (t.Text ?? "").Contains("TopBold")).ToList();
            Assert.That(tfs, Is.Not.Empty, "uitoplayernotify should display TopBold");
            Assert.That(tfs[0].IsHtml, Is.False, "uitoplayernotify movie writes plain .text");
            Assert.That(tfs[0].Text, Is.EqualTo(topProbe), "uitoplayernotify plain .text should keep raw server text");
            Assert.That(h.RT.Errors, Is.Empty);
        }

        // 3. UIMessageBox (flags 0x40 / 0x80: renders server HTML such as <FONT> and <b>)
        {
            var boxCtrl = new MessageBoxController { PlaySound = _ => { } };
            var (rt, p) = movies.Open(boxCtrl.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            var h = new UiHost(p, boxCtrl, m);
            Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
            for (int i = 0; i < 3; i++) p.Tick();
            boxCtrl.ShowMessage(new MessageBoxData(0) { Msg = "<b>BoxBold</b> <unknown>BoxUnk</unknown> &lt;b&gt;BoxLit&lt;/b&gt;" });
            for (int i = 0; i < 4; i++) p.Tick();
            var tfs = TooltipTests.TextFields(p.Stage).Where(t => (t.Text ?? "").Contains("BoxBold")).ToList();
            Assert.That(tfs, Is.Not.Empty, "uimessagebox should display BoxBold");
            var tf = tfs[0];
            Assert.That(tf.IsHtml, Is.True, $"uimessagebox field '{tf.InstanceName}' IsHtml (Text='{tf.Text}')");
            AssertWordBold(tf, "BoxBold", true, "uimessagebox");
            Assert.That(tf.Text, Does.Not.Contain("<b>BoxBold</b>").And.Contain("BoxUnk").And.Contain("<b>BoxLit</b>"));
            Assert.That(rt.Errors, Is.Empty);
        }
    }

    /// <summary>Populated chat window (MessengerBrowser.Process + MessengerController.Process) allocates 0 B on idle frames in Release.</summary>
    [Test]
    [GameData]
    public void IdleChatProcessAllocatesZeroBytes()
    {
        var (c, _, _) = OpenChat();
        c.Browser.AddSystemLine("<b>20 results for 'tria':</b>", TalkKind.SystemNotice);
        c.Browser.OnUserChat(RawChat(0, "<b>literal</b>"));
        c.Browser.Process();
        c.Process();
        long alloc = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                c.Browser.Process();
                c.Process();
            }
        });
        Assert.That(alloc, Is.EqualTo(0));
    }
}
