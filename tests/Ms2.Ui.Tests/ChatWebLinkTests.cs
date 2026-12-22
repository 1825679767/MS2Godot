using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Web addresses in players' chat lines (<see cref="ChatWebLinks"/>): which runs become links and what the link
/// carries.</summary>
public class ChatWebLinkTests
{
    static readonly Regex Field = new("href='event:" + ChatWebLinks.Event + ",([^']*)'");

    static string[] Addresses(string html) =>
        Field.Matches(html).Select(m => ChatWebLinks.Address(m.Groups[1].Value)).ToArray();

    [Test]
    public void HttpAndHttpsAddressesBecomeLinksWithoutTheSentencePunctuation()
    {
        string html = ChatWebLinks.Linkify("see https://example.com/a. and (http://Example.org/x_(y)) or HTTPS://example.net/q?a=1&b=2!");
        Assert.That(Addresses(html), Is.EqualTo(new[] { "https://example.com/a", "http://example.org/x_(y)", "https://example.net/q?a=1&b=2" }));
        Assert.That(html, Does.Contain("<u>https://example.com/a</u></a>. and ("), "the shown text is the address as typed");
        Assert.That(html, Does.Contain("<u>http://Example.org/x_(y)</u></a>)"));
    }

    [Test]
    public void CommasAmpersandsAndPercentsRoundTripThroughTheLinkField()
    {
        string html = ChatWebLinks.Linkify("go https://example.com/a,b?q=x%2Cy&n=1 now");
        var field = Field.Match(html).Groups[1].Value;
        Assert.That(field, Does.Not.Contain(",").And.Not.Contain("&"), "a comma would split the link's fields");
        Assert.That(ChatWebLinks.Address(field), Is.EqualTo("https://example.com/a,b?q=x%2Cy&n=1"));
        // a quote ends the address, so it never reaches the link
        Assert.That(Addresses(ChatWebLinks.Linkify("'https://example.com/q'")), Is.EqualTo(new[] { "https://example.com/q" }));
    }

    [Test]
    public void OtherSchemesAndPartsOfWordsStayText()
    {
        foreach (var text in new[]
                 {
                     "javascript://example.com/%0Aalert(1)", "file:///etc/passwd", "ftp://example.com/f", "xhttp://example.com",
                     "myhttps://example.com", "http://", "https:// spaced", "data://text",
                 })
            Assert.That(ChatWebLinks.Linkify(text), Is.EqualTo(text), text);
        Assert.That(ChatWebLinks.Address(ChatWebLinks.Encode("javascript:alert(1)")), Is.Null);
        Assert.That(ChatWebLinks.Address(ChatWebLinks.Encode("file:///etc/passwd")), Is.Null);
        Assert.That(ChatWebLinks.Address(""), Is.Null);
    }

    [Test]
    public void KeptTagsAndEscapedBracketsAreNotPartOfAnAddress()
    {
        const string item = "<a href='event:itemTooltip,1,3,1,15000001,3'>[http://inside.example]</a>";
        const string emote = "<img src='img://x/http://img.example' width='16' height='16'/>";
        string html = ChatWebLinks.Linkify($"{item} {emote} &lt;http://a.example/b&gt; http://c.example/d");
        Assert.That(html, Does.StartWith(item + " " + emote + " &lt;"));
        Assert.That(Addresses(html), Is.EqualTo(new[] { "http://a.example/b", "http://c.example/d" }));
        Assert.That(html, Does.Contain("<u>http://a.example/b</u></a>&gt; "));
    }

    [Test]
    public void TextWithoutAnAddressIsTheSameString()
    {
        const string text = "hello there, no address here: just text";
        Assert.That(ChatWebLinks.Linkify(text), Is.SameAs(text));
        const string notWeb = "see ftp://example.com";
        Assert.That(ChatWebLinks.Linkify(notWeb), Is.SameAs(notWeb));
    }

    [Test]
    public void ALongRunStaysText()
    {
        string longRun = "https://example.com/" + new string('a', ChatWebLinks.MaxLength);
        Assert.That(ChatWebLinks.Linkify(longRun), Is.EqualTo(longRun));
    }

    [Test]
    public void TheConfirmTextShowsTheWholeAddressAsText()
    {
        string text = ChatWebLinks.ConfirmText("https://example.com/a?b=1&c=<2>");
        Assert.That(text, Does.EndWith("https://example.com/a?b=1&amp;c=&lt;2&gt;"));
    }

    // the address the box shows and the browser gets for a typed one, null when the line keeps it as text
    static string Linked(string typed) => Addresses(ChatWebLinks.Linkify("a " + typed + " b")).SingleOrDefault();

    /// <summary>A host written in another alphabet is shown and opened in its ASCII form, so a Cyrillic "a" cannot pass for
    /// a Latin one.</summary>
    [TestCase("https://\u0430pple.com/login", "https://xn--pple-43d.com/login", "xn--pple-43d.com")]
    [TestCase("https://\uFF45xample.com/", "https://example.com/", "example.com")]
    [TestCase("https://example\u3002com/", "https://example.com/", "example.com")]
    [TestCase("https://XN--pple-43d.com/", "https://xn--pple-43d.com/", "xn--pple-43d.com")]
    public void ALookAlikeHostIsShownInItsAsciiForm(string typed, string opens, string site)
    {
        string target = Linked(typed);
        Assert.That(target, Is.EqualTo(opens));
        Assert.That(ChatWebLinks.ConfirmText(target), Does.Contain("Site: " + site + "\n").And.EndWith(opens));
        Assert.That(WebPage.Target(target), Is.EqualTo(target), "the browser gets exactly what the box shows");
    }

    /// <summary>A character that looks like '/', ':', '?', '#' or '.' inside the host does not end the site early: the line
    /// stays text, or the box shows the whole host in ASCII.</summary>
    [Test]
    public void ALookAlikeSeparatorDoesNotCutTheSiteShort()
    {
        foreach (char look in "\uFF0F\u2215\u2044\u29F8\uFF1A\u2236\uA789\uFF1F\uFF03\u2024\uFF3C")
        {
            string target = Linked("https://www.google.com" + look + "login.evil.example/x");
            if (target == null) continue;
            string site = ChatWebLinks.ConfirmText(target).Split('\n').Single(l => l.StartsWith("Site: "));
            Assert.That(target.All(c => c is > ' ' and <= '~'), $"U+{(int)look:X4}: {target}");
            Assert.That(site, Does.EndWith(".evil.example"), $"U+{(int)look:X4}");
            Assert.That(site, Does.Not.StartWith("Site: www.google.com/").And.Not.Contain(":443").And.Not.Contain("?").And.Not.Contain("#"));
        }
    }

    [Test]
    public void AnAddressWithUserInfoStaysText()
    {
        foreach (var typed in new[]
                 {
                     "https://www.google.com@evil.example/x", "https://www.google.com&#64;evil.example/x", "https://www.google.com&#x40;evil.example/x",
                     "https://www.google.com:443@evil.example/x", "https://@evil.example/x", "https://www.google.com%40evil.example/x",
                     "https://www.google.com%2F@evil.example/x", "https://www.google.com\uFF20evil.example/x",
                 })
        {
            string line = "a " + typed + " b";
            Assert.That(ChatWebLinks.Linkify(line), Is.EqualTo(line), typed);
            Assert.That(ChatWebLinks.Address(ChatWebLinks.Encode(System.Net.WebUtility.HtmlDecode(typed))), Is.Null, typed);
        }
        Assert.That(Linked("https://video.example/@name?to=a@b.example"), Is.EqualTo("https://video.example/@name?to=a@b.example"),
            "an @ after the host is part of the page");
    }

    [Test]
    public void ControlDirectionAndHiddenCharactersKeepTheRunAsText()
    {
        foreach (var typed in new[]
                 {
                     "https://example.com/\u202Egnp.exe", "https://example.com/&#8238;gnp.exe", "https://exam\u200Bple.com/", "https://exam\u00ADple.com/",
                     "https://example.com/\u2066a\u2069", "https://example.com/\uFEFF", "https://example.com/&#10;Site:x", "https://example.com/&#0;",
                     "https://example.com/\uE000", "https://example.com/\uD800", "https:\\\\example.com\\@evil.example", "https://example.com\\@evil.example/",
                 })
        {
            string line = "a " + typed + " b";
            Assert.That(ChatWebLinks.Linkify(line), Is.EqualTo(line), typed);
        }
        foreach (var bad in new[] { "https://example.com/\u202Egnp.exe", "https://example.com/\n", " https://example.com/", "https://example.com/a b", "https://example.com\\x" })
            Assert.That(ChatWebLinks.Address(Uri.EscapeDataString(bad)), Is.Null, bad);
    }

    [Test]
    public void TheSiteLineShowsThePortAndANumericHostAsItIs()
    {
        Assert.That(ChatWebLinks.ConfirmText(Linked("https://example.com:8443/a")), Does.Contain("Site: example.com:8443\n"));
        Assert.That(ChatWebLinks.ConfirmText(Linked("https://www.google.com.evil.example/a")), Does.Contain("Site: www.google.com.evil.example\n"));
        foreach (var number in new[] { "http://3405803777/", "http://0xCB007101/", "http://203.0.28929/", "http://0313.0.0161.1/" })
            Assert.That(Linked(number), Is.EqualTo("http://203.0.113.1/").Or.Null, number);
        Assert.That(ChatWebLinks.ConfirmText(Linked("http://[2001:db8::1]:81/")), Does.Contain("Site: [2001:db8::1]:81\n"));
    }

    [Test]
    public void AnAddressOfThePlayersOwnNetworkStaysText()
    {
        foreach (var host in new[]
                 {
                     "localhost", "localhost:8080", "LOCALHOST", "localhost.", "app.localhost", "router", "printer.local", "nas.local.",
                     "127.0.0.1", "127.1", "0.0.0.0", "10.0.0.1", "172.16.0.1", "172.31.255.1", "192.168.0.1:8080", "169.254.1.1", "100.64.0.1",
                     "3232235777", "0xC0A80101", "192.168.257", "0300.0250.1.1", "[::1]", "[::]", "[fe80::1]", "[fd00::1]", "[::ffff:192.168.1.1]",
                 })
        {
            string line = "a http://" + host + "/setup?x=1 b";
            Assert.That(ChatWebLinks.Linkify(line), Is.EqualTo(line), host);
            Assert.That(ChatWebLinks.Address(ChatWebLinks.Encode("http://" + host + "/")), Is.Null, host);
        }
        foreach (var open in new[] { "http://172.32.0.1/", "http://100.128.0.1/", "http://192.169.0.1/", "http://localhost.example/", "http://[2001:db8::1]/" })
            Assert.That(Linked(open), Is.EqualTo(open), open);
    }

    [Test]
    public void AnAddressTooLongForTheBoxStaysText()
    {
        string host = "https://" + string.Join(".", Enumerable.Repeat(new string('a', 60), 5)) + ".example/";
        Assert.That(ChatWebLinks.Linkify(host), Is.EqualTo(host), "longer than a host name can be");
        // each letter becomes nine characters in the address the box shows
        string path = "https://example.com/" + new string('\uAC00', ChatWebLinks.MaxLength / 9 + 1);
        Assert.That(ChatWebLinks.Linkify(path), Is.EqualTo(path));
        string longest = "https://example.com/" + new string('a', ChatWebLinks.MaxLength - 20);
        Assert.That(Linked(longest), Is.EqualTo(longest));
        Assert.That(Linked(longest + "a"), Is.Null);
        // the rest of a run that is too long does not start a link of its own
        string two = longest + "/https://evil.example/";
        Assert.That(ChatWebLinks.Linkify(two), Is.EqualTo(two));
    }

    /// <summary>A line of brackets or of repeated schemes is read in one pass.</summary>
    [TestCase("https://example.com/?a&amp;")]
    [TestCase("https://example.com/?a&amp;.")]
    [TestCase("https://example.com/&#33;")]
    public void AnEntityAtTheEndOfAnAddressStaysWhole(string text)
    {
        string html = ChatWebLinks.Linkify(text);
        Assert.That(html, Does.Contain("<u>"));
        Assert.That(html, Does.Contain(text.TrimEnd('.') + "</u></a>"), "the line reads as it was written");
    }

    [Test]
    public void ALongRunOfPunctuationIsReadInOnePass()
    {
        foreach (var run in new[] { "https://a.example/" + new string(')', 40000), "https://" + new string(')', 40000), string.Concat(Enumerable.Repeat("http://)", 5000)) })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string html = ChatWebLinks.Linkify(run);
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(100));
            Assert.That(html, Is.EqualTo(run));
        }
        Assert.That(Linked("https://example.com/a_(b)))"), Is.EqualTo("https://example.com/a_(b)"));
        Assert.That(Linked("https://example.com/a_(b).)"), Is.EqualTo("https://example.com/a_(b)"));
    }

    /// <summary>A chat line without an address costs nothing: no copy, no allocation (Release).</summary>
    [Test]
    public void ALineWithoutAnAddressAllocatesNothing()
    {
        const string text = "a normal chat line with words, commas and a colon: but no address";
        long least = long.MaxValue;
        for (int round = 0; round < 5; round++)   // the least of a few rounds: the first ones carry the JIT's tiering
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) ChatWebLinks.Linkify(text);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
    }
}

/// <summary>The links in the real chat window movie: a click asks first, OK opens, Cancel and the option off do nothing
/// (needs MS2_DATA).</summary>
[NonParallelizable]
[DataFixture]
public class ChatWebLinkMovieTests
{
    static AsTextField FindText(AsDisplayObject o, string text)
    {
        if (o is AsTextField t && t.Text.Contains(text, StringComparison.Ordinal)) return t;
        if (o is AsContainer c) foreach (var k in c.Children) if (FindText(k, text) is { } r) return r;
        return null;
    }

    static void ClickOn(UiHost h, string text)
    {
        var field = FindText(h.Player.Root, text);
        Assert.That(field, Is.Not.Null, "the chat line is drawn");
        int at = field.Text.IndexOf(text, StringComparison.Ordinal);
        var box = field.getCharBoundaries(at + 10);
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        h.Player.Click(gx, gy);
        for (int i = 0; i < 3; i++) h.Player.Tick();
    }

    const string Typed = "https://example.com/a,b?q=1&r=%2F";

    static ChatMessage Line(string text, int type = 0) => new(11, 22, "Alice", false, 0, text, type, false, 0, "", 0, 0, 0);

    [Test]
    [GameData]
    public void AClickOnAnAddressAsksFirstAndOnlyOkOpensIt()
    {
        var (c, h, m, _, _) = HudTests.ChatWindow();
        var boxes = new List<MessageBoxData>();
        var opened = new List<string>();
        c.Browser.ShowBox = boxes.Add;
        m.OpenExternalWeb = opened.Add;
        c.Browser.OnUserChat(Line($"look {Typed} now"));
        c.Browser.Process();
        for (int i = 0; i < 3; i++) h.Player.Tick();
        ClickOn(h, Typed);
        Assert.That(boxes, Has.Count.EqualTo(1), "one box per click");
        Assert.That(opened, Is.Empty, "nothing opens before the answer");
        Assert.That(boxes[0].Msg, Does.Contain("https://example.com/a,b?q=1&amp;r=%2F"), "the box shows the whole address");
        Assert.That(boxes[0].Callback(1, boxes[0]), Is.True);
        Assert.That(opened, Is.Empty, "Cancel opens nothing");
        boxes[0].Callback(0, boxes[0]);
        Assert.That(opened, Is.EqualTo(new[] { "https://example.com/a,b?q=1&r=%2F" }), "OK opens the address");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The message box layer with its real movie, as the queue's layer until disposed.</summary>
    sealed class BoxLayer : IDisposable
    {
        readonly MessageBoxController before = MessageBoxQueue.Layer;
        public readonly MessageBoxController Box = new() { PlaySound = _ => { } };
        public readonly UiHost Host;

        public BoxLayer(UiModel m)
        {
            var (rt, p) = TestData.Movies(TestData.Packs(DataSets.Dir())).Open(Box.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            Host = new UiHost(p, Box, m);
            Assert.That(Host.Load(), Is.True, string.Join("; ", rt.Errors));
            MessageBoxQueue.Layer = Box; // parallel-ok: only the NonParallelizable fixture around it makes one
            MessageBoxQueue.Clear(0);
        }

        public void Tick() { for (int i = 0; i < 20; i++) Host.Player.Tick(); }

        public void Dispose()
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = before; // parallel-ok: only the NonParallelizable fixture around it makes one
        }
    }

    [Test]
    [GameData]
    public void EnterDoesNotAnswerTheBoxAndEscapeCancelsIt([Values] bool buttonTexts)
    {
        var texts = MessageBoxData.CommonByKey;
        try
        {
            MessageBoxData.CommonByKey = buttonTexts ? k => k : _ => "";   // without the texts the box still has a Cancel
            EnterAndEscape();
        }
        finally { MessageBoxData.CommonByKey = texts; }
    }

    static void EnterAndEscape()
    {
        var (c, h, m, _, _) = HudTests.ChatWindow();
        var opened = new List<string>();
        m.OpenExternalWeb = opened.Add;
        using var layer = new BoxLayer(m);
        c.Browser.OnUserChat(Line($"look {Typed} now"));
        c.Browser.Process();
        for (int i = 0; i < 3; i++) h.Player.Tick();
        ClickOn(h, Typed);
        layer.Tick();
        Assert.That(layer.Box.IsIdle, Is.False);
        layer.Box.ProcessKey("enter");
        layer.Tick();
        Assert.That(opened, Is.Empty, "Enter opens nothing");
        Assert.That(layer.Box.IsIdle, Is.False, "the box stays");
        layer.Box.ProcessAction(KeyTable.ConfirmAction);
        layer.Box.ProcessAction(KeyTable.InteractAction);
        layer.Tick();
        Assert.That(opened, Is.Empty);
        Assert.That(layer.Box.IsIdle, Is.False);
        layer.Box.ProcessKey("escape");
        layer.Tick();
        Assert.That(layer.Box.IsIdle, Is.True, "Escape closes it");
        Assert.That(opened, Is.Empty);
    }

    /// <summary>The box draws the address character for character: nothing in it is read as markup or as a text code.</summary>
    [Test]
    [GameData]
    public void TheBoxDrawsTheAddressCharacterForCharacter()
    {
        var (_, _, m, _, _) = HudTests.ChatWindow();
        using var layer = new BoxLayer(m);
        foreach (string typed in new[] { "https://example.com/it's?a=1&b=<b>x</b>&amp;c=\"2\"", "https://example.com/$item:1$/{0}/[b]%0A%3Cbr%3E", "https://example.com/#&lt;br&gt;" })
        {
            string target = ChatWebLinks.Check(typed);
            Assert.That(target, Is.Not.Null, typed);
            var box = MessageBoxQueue.Create(1, ChatWebLinks.ConfirmText(target), null, "");
            box.SetButtonLabels("OK", "Cancel", "");
            MessageBoxQueue.Show(box);
            layer.Tick();
            var field = TooltipTests.TextFields(layer.Host.Player.Stage).First(t => (t.Text ?? "").Contains("Open this address"));
            Assert.That(field.Text.Replace('\r', '\n').TrimEnd(), Is.EqualTo("Open this address in your web browser?\n\nSite: example.com\n\n" + target));
            MessageBoxQueue.Clear(0);
            layer.Tick();
        }
    }

    [Test]
    [GameData]
    public void ASecondClickWhileTheBoxIsOpenAsksNoSecondTime()
    {
        var (c, h, m, _, _) = HudTests.ChatWindow();
        using var layer = new BoxLayer(m);
        c.Browser.OnUserChat(Line($"look {Typed} now"));
        c.Browser.Process();
        for (int i = 0; i < 3; i++) h.Player.Tick();
        ClickOn(h, Typed);
        var first = MessageBoxQueue.Current();
        ClickOn(h, Typed);
        Assert.That(MessageBoxQueue.Current(), Is.SameAs(first));
        Assert.That(MessageBoxQueue.Count, Is.EqualTo(0), "no second box waits");
        // another box over it: the first still waits, so a click adds none
        MessageBoxQueue.Show(new MessageBoxData(0) { Msg = "notice" });
        ClickOn(h, Typed);
        Assert.That(MessageBoxQueue.Count, Is.EqualTo(1));
        MessageBoxQueue.Clear(0);
        layer.Tick();
        ClickOn(h, Typed);
        Assert.That(MessageBoxQueue.Current()?.Msg, Does.Contain("Site: example.com"), "once it is gone a click asks again");
    }

    /// <summary>The longest address a link can carry is drawn whole in the box: the text field holds every line and the
    /// buttons and the box stay on a 1280x720 stage.</summary>
    [Test]
    [GameData]
    public void TheLongestAddressIsDrawnWholeInTheBox()
    {
        var (_, _, m, _, _) = HudTests.ChatWindow();
        using var layer = new BoxLayer(m);
        string start = "https://" + string.Join(".", Enumerable.Repeat(new string('w', 60), 4)) + ".example/";
        foreach (string target in new[] { start + new string('W', Math.Max(0, ChatWebLinks.MaxLength - start.Length)), "https://example.com/" + new string('W', ChatWebLinks.MaxLength - 20) })
        {
            var box = MessageBoxQueue.Create(1, ChatWebLinks.ConfirmText(target), null, "");
            box.SetButtonPreset(2);
            MessageBoxQueue.Show(box);
            layer.Tick();
            var field = TooltipTests.TextFields(layer.Host.Player.Stage).First(t => (t.Text ?? "").Contains("Open this address"));
            var clip = (AsDisplayObject)layer.Box.MovieBox();
            var ok = ((AsDisplayObject)layer.Host.Child("m_button0", clip)).GetBounds(null);
            var text = field.GetBounds(null);
            var last = field.getCharBoundaries(field.Text.TrimEnd().Length - 1);
            TestContext.Out.WriteLine($"{target.Length} chars: {field.numLines} lines, text {field.textHeight}, field {text.X},{text.Y} {text.W}x{text.H}, ok {ok.X},{ok.Y} {ok.W}x{ok.H}, last char {last?.y}+{last?.height}, scroll {field.maxScrollV}");
            Assert.That(field.Text, Does.EndWith(target));
            Assert.That(field.maxScrollV, Is.EqualTo(1), "no line is scrolled out");
            Assert.That(last, Is.Not.Null);
            var (_, bottom) = field.LocalToGlobal(last.x, last.y + last.height);
            Assert.That(bottom, Is.LessThanOrEqualTo(ok.Y), "the last line is above the buttons");
            Assert.That(text.Y, Is.GreaterThanOrEqualTo(0));
            Assert.That(ok.Y + ok.H, Is.LessThanOrEqualTo(720));
            MessageBoxQueue.Clear(0);
            layer.Tick();
        }
    }

    [Test]
    [GameData]
    public void TheOptionOffDrawsTheLineAsTextAndAClickAsksNothing()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        var boxes = new List<MessageBoxData>();
        c.Browser.ShowBox = boxes.Add;
        c.Browser.OnUserChat(Line($"look {Typed} now"));
        c.Browser.Process();
        Assert.That(c.Browser.Logs.Last().Msg, Does.Contain("event:" + ChatWebLinks.Event));
        c.Browser.SetWebLinks(false);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(c.Browser.Logs.Last().Msg, Does.Not.Contain(ChatWebLinks.Event), "the kept line is drawn again without it");
        ClickOn(h, Typed);
        Assert.That(boxes, Is.Empty);
        c.Browser.SetWebLinks(true);
        Assert.That(c.Browser.Logs.Last().Msg, Does.Contain("event:" + ChatWebLinks.Event), "and with it again");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ARightClickOnAnAddressOffersTheLineToCopy()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        var lines = new List<string>();
        var boxes = new List<MessageBoxData>();
        c.Browser.ShowBox = boxes.Add;
        c.Browser.OpenCopyMenu = (_, _, line) => lines.Add(line);
        c.Browser.CopyEnabled = true;
        c.Browser.OnUserChat(Line($"look {Typed} now"));
        c.Browser.Process();
        for (int i = 0; i < 3; i++) h.Player.Tick();
        var field = FindText(h.Player.Root, Typed);
        int at = field.Text.IndexOf(Typed, StringComparison.Ordinal) + 10;
        var format = (AsTextFormat)field.getTextFormat(at, at + 1);
        Assert.That(Rt.ToString(format.url), Does.StartWith("event:" + ChatWebLinks.Prefix), "the click lands on the link");
        var box = field.getCharBoundaries(at);
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        h.Player.MouseMove(gx, gy);
        h.Player.MouseButton(true, Player.RightButton);
        h.Player.MouseButton(false, Player.RightButton);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.Contain(Typed), "the line as text, with the address as typed");
        Assert.That(boxes, Is.Empty, "a right click opens nothing");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void StreamerModeHidesAnAddressWithTheRestOfAHiddenLine()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        bool streamer = false;
        c.Browser.StreamerMode = () => streamer;
        c.Browser.OnUserChat(Line($"whisper {Typed}", 4));
        c.Browser.OnUserChat(Line($"guild {Typed}", 8));
        c.Browser.OnUserChat(Line($"normal {Typed}"));
        c.Browser.Process();
        var logs = c.Browser.Logs.TakeLast(3).Select(l => l.Msg).ToArray();
        Assert.That(logs, Has.All.Contain("event:" + ChatWebLinks.Event));
        streamer = true;
        c.Browser.RefreshStreamerMode();
        logs = c.Browser.Logs.TakeLast(3).Select(l => l.Msg).ToArray();
        Assert.That(logs[0], Does.Not.Contain("example.com"), "a hidden whisper hides its address");
        Assert.That(logs[1], Does.Not.Contain("example.com"), "a hidden guild line hides its address");
        Assert.That(logs[2], Does.Contain("event:" + ChatWebLinks.Event), "a shown line keeps its link");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The client's URL ban list (banUrl.xml, FilterReservedWords) masks its names before the line is drawn: a masked
    /// address is no longer an address and stays text, an address the list leaves alone is a link.</summary>
    [Test]
    [GameData]
    public void AnAddressTheUrlBanListMasksStaysText()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        c.Browser.Checker = new Ms2.Formats.Text.BanTextChecker(file => file == "banUrl.xml"
            ? "<?xml version=\"1.0\" encoding=\"utf-8\"?><ms2><key id=\"7\" name=\".com\" /></ms2>" : null);
        c.Browser.OnUserChat(Line("see https://example.com/a and https://guide.example/b"));
        c.Browser.Process();
        string html = c.Browser.Logs.Last().Msg;
        Assert.That(Regex.Matches(html, "event:" + ChatWebLinks.Event).Count, Is.EqualTo(1), html);
        Assert.That(html, Does.Contain("example****/a"), "the masked address is drawn as the filter left it");
        Assert.That(html, Does.Contain("<u>https://guide.example/b</u>"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ServerTextIsNotLinked()
    {
        var (c, _, _, _, _) = HudTests.ChatWindow();
        // a line the server builds from its common text table is not a player's text
        var ctx = new ChatHtml.Context { Tables = c.Model.Tables, WebLinks = true };
        var common = new ChatMessage(11, 22, "Alice", true, 1, "", 0, false, 0, "", 0, 0, 0);
        Assert.That(ChatHtml.Line(ctx, common, $"text {Typed}", 17), Does.Not.Contain(ChatWebLinks.Event));
        Assert.That(ChatHtml.Line(ctx, Line(""), $"text {Typed}", 17), Does.Contain(ChatWebLinks.Event));
    }
}
