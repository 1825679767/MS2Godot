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
        var box = field.getCharBoundaries(field.Text.IndexOf(Typed, StringComparison.Ordinal) + 10);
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
