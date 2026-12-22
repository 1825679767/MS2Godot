using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class WebBrowserServiceTests
{
    // ExpandUrlPrefix (@0x141b794e0, webbrowserservice.cpp:474)
    [TestCase("maview:/Rank/PVP", "http://h:1/Rank/PVP")]
    [TestCase("api:/rank/arcade", "http://a:2/rank/arcade")]
    [TestCase("search:guild", "http://h:1/search?q=guild")]
    [TestCase("external:https://x.example/y", "https://x.example/y")]
    [TestCase("https://x.example/maview:/z", "https://x.example/maview:/z")]
    [TestCase("Maview:/x", "Maview:/x")]   // strncmp: the prefix is case-sensitive
    [TestCase("", "")]
    public void PrefixesExpandToTheServerAddresses(string url, string expected)
    {
        var s = new WebBrowserService();
        s.ServerEnter("http://h:1", "http://a:2", "");
        Assert.That(s.ExpandUrlPrefix(url), Is.EqualTo(expected));
    }

    [Test]
    public void DefaultsAndEmptyAddressesKeepTheHeldOnes()
    {
        var s = new WebBrowserService { Log = null };
        s.ServerEnter("http://h:1", "http://a:2", null);
        s.ServerEnter("", null, "");                 // SetMaviewUrl / SetWebApiUrl: only a non-empty address is taken
        Assert.That((s.MaviewUrl, s.WebApiUrl), Is.EqualTo(("http://h:1", "http://a:2")));
        Assert.That(s.ExpandUrlPrefix(null), Is.Null);
    }

    [Test]
    public void AnUnsentBaseExpandsToNothingNotTheDefineHost()
    {
        // the client starts at http://ms2plan:8000 / :8002 (webbrowserservice.cpp:28-29), a host no player reaches
        var logs = new List<string>();
        var s = new WebBrowserService { Log = logs.Add };
        Assert.That((s.MaviewUrl, s.WebApiUrl), Is.EqualTo(("", "")));
        Assert.That(s.ExpandUrlPrefix("maview:/a"), Is.Null);
        Assert.That(s.ExpandUrlPrefix("search:x"), Is.Null);
        Assert.That(s.ExpandUrlPrefix("api:/a"), Is.Null);
        Assert.That(s.ExpandUrlPrefix("maview:/b"), Is.Null);
        Assert.That(logs, Has.Count.EqualTo(2), "one line per base: " + string.Join(" | ", logs));
        Assert.That(s.ExpandUrlPrefix("external:http://x/"), Is.EqualTo("http://x/"));
        Assert.That(s.ExpandUrlPrefix("http://x/"), Is.EqualTo("http://x/"));

        s.ServerEnter("http://h:1", "", "");          // the upstream server sends no api address
        Assert.That(s.ExpandUrlPrefix("maview:/a"), Is.EqualTo("http://h:1/a"));
        Assert.That(s.ExpandUrlPrefix("search:x"), Is.EqualTo("http://h:1/search?q=x"));
        Assert.That(s.ExpandUrlPrefix("api:/a"), Is.Null);
        Assert.That(logs, Has.Count.EqualTo(2));
    }

    [Test]
    public void ALongRestIsKeptWhole()
    {
        // the client's strcpy_s(szRest, 200, ...) ends in the invalid parameter handler for 200+ chars; this keeps it
        var s = new WebBrowserService();
        s.ServerEnter("http://h:1", "", "");
        string rest = "/" + new string('q', 250);
        Assert.That(s.ExpandUrlPrefix("maview:" + rest), Is.EqualTo("http://h:1" + rest));
    }

    [Test]
    public void AllowListPatternsFollowTheAtlGrammar()
    {
        var s = new WebBrowserService();
        Assert.That(s.IsAllowedUrl("http://h/x"), Is.False, "no pattern: nothing is allowed (KR)");
        s.AddAllowedUrls("  ^https?://h(:\\d+)?   \\w.example.com ");   // Tokenize(" ") skips runs of spaces
        Assert.That(s.AllowedCount, Is.EqualTo(2));
        Assert.That(s.IsAllowedUrl("http://h/x"), Is.True);
        Assert.That(s.IsAllowedUrl("HTTPS://H:8080/x"), Is.True, "Parse(pattern, FALSE): case-insensitive");
        Assert.That(s.IsAllowedUrl("ftp://h/x"), Is.False, "^ anchors at the start");
        Assert.That(s.IsAllowedUrl("see www.example.com"), Is.True, "no ^: any start");
        Assert.That(s.IsAllowedUrl("http://other/"), Is.False);
    }

    /// <summary>Each login gives the list again: a pattern already held is not held twice.</summary>
    [Test]
    public void TheAllowListDoesNotGrowWithTheSamePatterns()
    {
        var s = new WebBrowserService();
        for (int login = 0; login < 5; login++) s.AddAllowedUrls("^https?://h   www.example.com ^https?://h");
        Assert.That(s.AllowedCount, Is.EqualTo(2));
        Assert.That(s.AddAllowedUrl("www.example.com"), Is.True, "held is not refused");
        Assert.That(s.AllowedCount, Is.EqualTo(2));
        Assert.That(s.IsAllowedUrl("https://h/x") && s.IsAllowedUrl("www.example.com"), Is.True);
    }

    [TestCase("ab|cd", "acd", true)]      // AltE -> E '|' AltE: a(b|c)d
    [TestCase("ab|cd", "ab", false)]
    [TestCase("{a+}\\0", "aaaa", true)]   // \0 = the first {} group
    [TestCase("a$", "xa", true)]          // $ only as the last char is the end
    [TestCase("a$", "ab", false)]
    [TestCase("a$b", "a$b", true)]        // elsewhere it is itself
    [TestCase("x^y", "x^y", true)]        // ^ past the start is itself
    [TestCase("\\t", "t", true)]          // \ before a non-abbreviation is that char (not a tab)
    [TestCase("[\\t]", "\t", true)]       // ...but \t in a class is a tab (GetEscapedChar)
    [TestCase("[^0-9]z", "5z", false)]
    [TestCase("\\z\\.\\z", "v 12.5", true)]
    [TestCase("\\q", "say \"hi\"", true)]
    [TestCase(".", "", false)]
    [TestCase("^https?://127\\.0\\.0\\.1(:\\d+)?", "http://127.0.0.1:4600/Rank/PVP", true)]   // the Maple2 server's pattern
    [TestCase("^https?://127\\.0\\.0\\.1(:\\d+)?", "http://127.0.0.10/", true)]
    [TestCase("^https?://127\\.0\\.0\\.1(:\\d+)?", "http://127x0.0.1/", false)]
    public void AtlPatternsMatchAsTheClients(string pattern, string input, bool expected)
    {
        var re = AtlRegExp.Parse(pattern);
        Assert.That(re, Is.Not.Null, pattern);
        Assert.That(AtlRegExp.Match(re, input), Is.EqualTo(expected), $"{pattern} on {input}");
    }

    [TestCase("[]")]
    [TestCase("[z-a]")]
    [TestCase("{ab")]
    [TestCase("\\1")]      // no such group yet
    [TestCase("a!b")]      // STILL-OPEN: ParseNot
    [TestCase("ab)c")]     // the client stops parsing at the stray ')'
    [TestCase("")]
    public void PatternsThatDoNotParseAreNotAdded(string pattern)
    {
        var s = new WebBrowserService();
        Assert.That(s.AddAllowedUrl(pattern), Is.False);
        Assert.That(s.AllowedCount, Is.EqualTo(0));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void TheJpAndNaRegionsAllowEveryAddress(int region)
    {
        var s = new WebBrowserService { Region = () => region };
        Assert.That(s.IsAllowedUrl("http://anything/"), Is.True, "IsAllowedURL: IsRegionNA || IsRegionJP");
    }
}
