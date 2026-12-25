using Ms2.Ui.DebugInfo;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The bug-report text a tester copies: every field's line, the log filter (a credential line never reaches the text, a
/// path is cut to its last name), the line cap, the log's ring and the data set / build version readers. No data set.
/// </summary>
public class DebugInfoTests
{
    static DebugInfoReport Sample() => new()
    {
        Commit = "a1b2c3d4e5f6", Dirty = false,
        Engine = "4.8.stable.mono", Os = "Linux 7.3", Renderer = "NVIDIA RTX (forward_plus, vulkan)",
        WindowWidth = 1920, WindowHeight = 1080,
        DataSet = "KMS restore", PatchVersion = "2026.11.3",
        Profile = "KMS",
        InField = true, MapId = 2000062, MapName = "Henesys", Channel = 3,
        X = 1234.56f, Y = -78.04f, Z = 150f, FacingDeg = 270f,
        CameraYawDeg = 12.34f, CameraPitchDeg = 55f, CameraDistance = 640.5f, Fps = 143.96f,
        Log = new[] { "line one", "line two" },
    };

    static string Text(DebugInfoReport r, params string[] secrets) => DebugInfoText.Build(r, secrets);
    static string Text(DebugInfoReport r, string[] secrets, string[] servers) => DebugInfoText.Build(r, secrets, servers);

    static string Value(string text, string key)
    {
        foreach (var l in text.Split('\n'))
            if (l.StartsWith(key + ": ", StringComparison.Ordinal)) return l[(key.Length + 2)..];
        return null;
    }

    [Test]
    public void EveryFieldHasItsKeyValueLine()
    {
        string t = Text(Sample());
        Assert.That(Value(t, "build"), Is.EqualTo("a1b2c3d4e5f6"));
        Assert.That(Value(t, "godot"), Is.EqualTo("4.8.stable.mono"));
        Assert.That(Value(t, "os"), Is.EqualTo("Linux 7.3"));
        Assert.That(Value(t, "renderer"), Is.EqualTo("NVIDIA RTX (forward_plus, vulkan)"));
        Assert.That(Value(t, "window"), Is.EqualTo("1920x1080"));
        Assert.That(Value(t, "data"), Is.EqualTo("KMS restore"));
        Assert.That(Value(t, "patch"), Is.EqualTo("2026.11.3"));
        Assert.That(Value(t, "protocol"), Is.EqualTo("KMS"));
        Assert.That(Value(t, "host"), Is.Null, "the text names no server");
        Assert.That(Value(t, "map"), Is.EqualTo("2000062 Henesys"));
        Assert.That(Value(t, "channel"), Is.EqualTo("3"));
        Assert.That(Value(t, "position"), Is.EqualTo("1234.6, -78.0, 150.0"));
        Assert.That(Value(t, "facing"), Is.EqualTo("270.0"));
        Assert.That(Value(t, "camera"), Is.EqualTo("yaw 12.3 pitch 55.0 distance 640.5"));
        Assert.That(Value(t, "fps"), Is.EqualTo("144.0"));
        Assert.That(t, Does.Contain("log:\nline one\nline two\n"));
    }

    [Test]
    public void ADirtyBuildSaysSo()
    {
        var r = Sample(); r.Dirty = true;
        Assert.That(Value(Text(r), "build"), Is.EqualTo("a1b2c3d4e5f6 (modified)"));
    }

    [Test]
    public void AMissingCommitReadsUnknown()
    {
        var r = Sample(); r.Commit = null; r.Dirty = true;
        Assert.That(Value(Text(r), "build"), Is.EqualTo("unknown"));
    }

    [Test]
    public void NoPatchPackageReadsNone()
    {
        var r = Sample(); r.PatchVersion = null;
        Assert.That(Value(Text(r), "patch"), Is.EqualTo("none"));
    }

    [Test]
    public void OfflineSaysProtocolOffline()
    {
        var r = Sample(); r.Profile = null;
        string t = Text(r);
        Assert.That(Value(t, "protocol"), Is.EqualTo("offline"));
        Assert.That(Value(t, "host"), Is.Null);
    }

    // the text is pasted into public issues: no server address in it, whatever the player typed or the server sent

    [TestCase("play.example.org:9000")]
    [TestCase("192.168.1.20:9000")]
    [TestCase("203.0.113.7:9000")]
    public void TheTextHasNoHostKeyWhateverTheServerAddressIs(string address)
    {
        var r = Sample();
        r.Log = new[] { "live: login at " + address };
        string t = Text(r, null, new[] { address });
        Assert.That(Value(t, "host"), Is.Null);
        Assert.That(t, Does.Not.Contain(address.Split(':')[0]));
        Assert.That(Value(t, "protocol"), Is.EqualTo("KMS"), "online still says its protocol");
    }

    [Test]
    public void LogLinesWithTheLoginHostAndTheGameServerKeepTheRestOfTheLine()
    {
        var lines = DebugInfoText.FilterLog(new[]
        {
            "live: server list 2 server(s), login at Play.Example.org:9000",
            "live: game entry connects to 198.51.100.9:21001",
            "live: GameToGame to 10.1.2.3:21002 field 2000062 kind 1",
            "live: login connect timed out (play.example.org:9000)",
            "live: return connects to [2001:db8::5]:9000",
            "play.example.org resolved; other.example.net did not",
            "web host 203.0.113.7.",
        }, servers: new[] { "play.example.org:9000", "198.51.100.9", "10.1.2.3", "2001:db8::5", "203.0.113.7" });
        Assert.That(lines, Is.EqualTo(new[]
        {
            "live: server list 2 server(s), login at <server>",
            "live: game entry connects to <server>",
            "live: GameToGame to <server> field 2000062 kind 1",
            "live: login connect timed out (<server>)",
            "live: return connects to <server>",
            "<server> resolved; other.example.net did not",
            "web host <server>.",
        }));
    }

    [Test]
    public void ABuiltTextHidesTheServersInItsLogToo()
    {
        var r = Sample();
        r.Log = new[] { "live: GameToGame connects to 198.51.100.9:21001 (attempt 1)" };
        string t = Text(r, null, new[] { "198.51.100.9" });
        Assert.That(t, Does.Contain("log:\nlive: GameToGame connects to <server> (attempt 1)\n"));
    }

    [Test]
    public void ServerNamesMatchAsWholeWordsOnly()
    {
        var lines = DebugInfoText.FilterLog(new[] { "a.example.org b-a.example.org a.example.org.uk x.a.example.org 12:30:45" },
            servers: new[] { "a.example.org" });
        Assert.That(lines, Is.EqualTo(new[] { "<server> b-a.example.org a.example.org.uk x.a.example.org 12:30:45" }));
    }

    [Test]
    public void WithoutServersTheLinesAreAsBefore()
    {
        Assert.That(DebugInfoText.FilterLog(new[] { "login at play.example.org:9000" }, servers: new string[] { null, "" }),
            Is.EqualTo(new[] { "login at play.example.org:9000" }));
    }

    // the web host comes as a web address, with or without a port: its host goes, the scheme stays an ordinary word
    [Test]
    public void AWebHostAddressHidesItsHost()
    {
        var lines = DebugInfoText.FilterLog(new[]
        {
            "live: web host http://play.example.org, uploads on",
            "live: web host http://198.51.100.9:8080, uploads on",
            "game at 198.51.100.9:9100, see the http notes",
            "live: web host http://[2001:db8::5]:8080 and [2001:db8::5]:9100",
        }, servers: new[] { "http://play.example.org", "http://198.51.100.9:8080", "http://[2001:db8::5]:8080" });
        Assert.That(lines, Is.EqualTo(new[]
        {
            "live: web host http://<server>, uploads on",
            "live: web host http://<server>, uploads on",
            "game at <server>, see the http notes",
            "live: web host http://<server> and <server>",
        }));
    }

    // a one-word server name ("server", "maple" in a hosts file) would take ordinary words: it goes only with its port
    [Test]
    public void AOneWordServerNameGoesOnlyWithItsPort()
    {
        var lines = DebugInfoText.FilterLog(new[]
        {
            "live: the picked server has no address",
            "live: login connect timed out (maple:9000)",
        }, servers: new[] { "server", "maple:9000" });
        Assert.That(lines, Is.EqualTo(new[]
        {
            "live: the picked server has no address",
            "live: login connect timed out (<server>)",
        }));
    }

    // a socket error can name the endpoint in its IPv6 form
    [Test]
    public void AnIpv4ServerInItsIpv6FormGoesWhole()
    {
        Assert.That(DebugInfoText.FilterLog(new[] { "Connection refused [::ffff:10.1.2.3]:9100" }, servers: new[] { "10.1.2.3" }),
            Is.EqualTo(new[] { "Connection refused [<server>]:9100" }));
    }

    [Test]
    public void OutsideAFieldTheFieldLinesSayNotInAField()
    {
        var r = Sample(); r.InField = false;
        string t = Text(r);
        Assert.That(Value(t, "map"), Is.EqualTo("not in a field"));
        Assert.That(Value(t, "position"), Is.Null);
        Assert.That(Value(t, "camera"), Is.Null);
    }

    [Test]
    public void AMapWithoutANameShowsItsId()
    {
        var r = Sample(); r.MapName = "";
        Assert.That(Value(Text(r), "map"), Is.EqualTo("2000062"));
    }

    [Test]
    public void NumbersIgnoreTheCulture()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.That(Value(Text(Sample()), "position"), Is.EqualTo("1234.6, -78.0, 150.0"));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Test]
    public void ABlankValueReadsUnknownAndNeverBreaksTheLine()
    {
        var r = Sample(); r.Renderer = "a\nb"; r.Os = "  ";
        string t = Text(r);
        Assert.That(Value(t, "renderer"), Is.EqualTo("a b"));
        Assert.That(Value(t, "os"), Is.EqualTo("unknown"));
    }

    // ---- the log filter ------------------------------------------------------------------------------------------

    [TestCase("login password=hunter2 sent")]
    public void APasswordLineNeverAppears(string line) => AssertDropped(line);
    [TestCase("Auth token: abc123")]
    [TestCase("session key 12ab")]
    [TestCase("SessionKey=77")]
    [TestCase("Login ticket received")]
    [TestCase("account id 5551234 entered")]
    [TestCase("Authorization: Bearer xyz")]
    [TestCase("api_key=zz")]
    [TestCase("hash 0123456789abcdef0123456789abcdef0123 done")]
    public void ACredentialLineNeverAppears(string line) => AssertDropped(line);

    static void AssertDropped(string line)
    {
        var r = Sample();
        r.Log = new[] { "before", line, "after" };
        string t = Text(r);
        Assert.That(t, Does.Not.Contain(line));
        Assert.That(t, Does.Contain("before\nafter\n"));
    }

    [Test]
    public void ALineWithAKnownSecretIsDroppedWhateverItsCase()
    {
        var r = Sample();
        r.Log = new[] { "hello", "welcome Tester42 to the field", "bye" };
        string t = Text(r, "tester42");
        Assert.That(t, Does.Not.Contain("Tester42"));
        Assert.That(t, Does.Contain("hello\nbye\n"));
    }

    [Test]
    public void AShortSecretMatchesOnlyAsAWholeWord()
    {
        var r = Sample();
        r.Log = new[] { "loaded table", "user ab entered", "ab" };
        string t = Text(r, "ab");
        Assert.That(t, Does.Contain("loaded table\n"));
        Assert.That(t, Does.Not.Contain("user ab"));
    }

    [Test]
    public void ABlankSecretDropsNothing()
    {
        var r = Sample();
        string t = Text(r, "", null, "  ");
        Assert.That(t, Does.Contain("line one\nline two\n"));
    }

    [Test]
    public void AnAbsolutePathIsCutToItsLastName()
    {
        var r = Sample();
        r.Log = new[]
        {
            "loading /opt/games/MapleStory2/Data/Xml/table/map.xml now",
            @"opened C:\Users\someone\Documents\MS2\GameOption.xml ok",
            "scene ui/hud.tscn ready",
            "ratio 3/4 shown",
        };
        string t = Text(r);
        Assert.That(t, Does.Contain("loading <path>/map.xml now"));
        Assert.That(t, Does.Contain("opened <path>/GameOption.xml ok"));
        Assert.That(t, Does.Contain("scene ui/hud.tscn ready"));
        Assert.That(t, Does.Contain("ratio 3/4 shown"));
        Assert.That(t, Does.Not.Contain("someone"));
    }

    [Test]
    public void AResourceOrWebAddressIsNoPath()
    {
        var kept = DebugInfoText.FilterLog(new[]
        {
            "scene res://ui/hud.tscn loaded",
            "saved user://settings.cfg",
            "fetch https://cdn.example.org/a/b.png done",
        });
        Assert.That(kept, Is.EqualTo(new[]
        {
            "scene res://ui/hud.tscn loaded",
            "saved user://settings.cfg",
            "fetch https://cdn.example.org/a/b.png done",
        }));
    }

    [Test]
    public void AWindowsPathWithSpacesIsCutWhole()
    {
        var kept = DebugInfoText.FilterLog(new[]
        {
            @"opened C:\Users\Jane Doe\AppData\Roaming\Godot\app_userdata\MS2\log.txt ok",
            @"data at D:\Program Files (x86)\MapleStory2\Data\Xml.m2d",
        });
        Assert.That(kept, Is.EqualTo(new[] { "opened <path>/log.txt ok", "data at <path>/Xml.m2d" }));
    }

    [Test]
    public void AShareOrFileUriIsCut()
    {
        var kept = DebugInfoText.FilterLog(new[]
        {
            @"read \\homenas\games\MS2\Data\Xml.m2d",
            "read //homenas/games/MS2/Data/Xml.m2d",
            "open file:///C:/Users/jane/Documents/shot.png",
        });
        Assert.That(kept, Is.EqualTo(new[] { "read <path>/Xml.m2d", "read <path>/Xml.m2d", "open <path>/shot.png" }));
    }

    [Test]
    public void AUsersOwnFolderKeepsNoName()
    {
        var kept = DebugInfoText.FilterLog(new[] { "cwd /home/jane", @"cwd C:\Users\jane", "copy /a/b.txt to /c/d.txt", "frames 120 / 60" });
        Assert.That(kept, Is.EqualTo(new[] { "cwd <path>/", "cwd <path>/", "copy <path>/b.txt to <path>/d.txt", "frames 120 / 60" }));
    }

    [Test]
    public void TheOwnCharacterNamesDropTheLoginLine()
    {
        var r = Sample();
        r.Log = new[] { "live: logged in, 2 character(s): Kestrelwing, Ab", "live: entered map 2000062", "live: Ab waved" };
        string t = Text(r, "Kestrelwing", "Ab");
        Assert.That(t, Does.Not.Contain("Kestrelwing"));
        Assert.That(t, Does.Not.Contain("Ab waved"));
        Assert.That(t, Does.Contain("live: entered map 2000062"));
    }

    [Test]
    public void ALongLineIsCut()
    {
        var r = Sample();
        r.Log = new[] { new string('x', 1000) };
        var kept = DebugInfoText.FilterLog(r.Log);
        Assert.That(kept[0].Length, Is.EqualTo(DebugInfoText.MaxLineLength + 3));
        Assert.That(kept[0], Does.EndWith("..."));
    }

    // ---- the line cap --------------------------------------------------------------------------------------------

    [Test]
    public void OnlyTheNewestThirtyLinesAreKeptOldestFirst()
    {
        var lines = Enumerable.Range(1, 100).Select(i => "n" + i).ToList();
        var kept = DebugInfoText.FilterLog(lines);
        Assert.That(kept, Has.Count.EqualTo(30));
        Assert.That(kept[0], Is.EqualTo("n71"));
        Assert.That(kept[^1], Is.EqualTo("n100"));
    }

    [Test]
    public void TheCapCountsOnlyLinesThatPassTheFilter()
    {
        var lines = new List<string>();
        for (int i = 1; i <= 40; i++) { lines.Add("ok" + i); lines.Add("password " + i); }
        var kept = DebugInfoText.FilterLog(lines);
        Assert.That(kept, Has.Count.EqualTo(30));
        Assert.That(kept, Has.None.Contain("password"));
        Assert.That(kept[^1], Is.EqualTo("ok40"));
        Assert.That(kept[0], Is.EqualTo("ok11"));
    }

    [Test]
    public void AMessageOfSeveralLinesIsSeveralLogLines()
    {
        var kept = DebugInfoText.FilterLog(new[] { "one\ntwo\n", "three" });
        Assert.That(kept, Is.EqualTo(new[] { "one", "two", "three" }));
        var cut = DebugInfoText.FilterLog(new[] { "a\npassword b\nc" });
        Assert.That(cut, Is.EqualTo(new[] { "a", "c" }), "a credential line inside a message goes alone");
    }

    [Test]
    public void BlankLinesAreSkippedAndNoLogIsAnEmptyList()
    {
        Assert.That(DebugInfoText.FilterLog(new[] { "", "  ", "a" }), Is.EqualTo(new[] { "a" }));
        Assert.That(DebugInfoText.FilterLog(null), Is.Empty);
    }

    // ---- the ring ------------------------------------------------------------------------------------------------

    [Test]
    public void TheRingKeepsTheNewestInOrder()
    {
        var tail = new LogTail(5);
        for (int i = 1; i <= 3; i++) tail.Add("a" + i);
        Assert.That(tail.Snapshot(), Is.EqualTo(new[] { "a1", "a2", "a3" }));
        for (int i = 4; i <= 12; i++) tail.Add("a" + i);
        Assert.That(tail.Snapshot(), Is.EqualTo(new[] { "a8", "a9", "a10", "a11", "a12" }));
    }

    [Test]
    public void TheRingTakesLinesFromManyThreads()
    {
        var tail = new LogTail(50);
        Parallel.For(0, 8, t => { for (int i = 0; i < 1000; i++) tail.Add($"t{t}-{i}"); });
        Assert.That(tail.Snapshot(), Has.Count.EqualTo(50));
    }

    // ---- data set, patch marker, build version, folder, command ----------------------------------------------------

    [TestCase("KR", false, "KMS")]
    [TestCase("KR", true, "KMS restore")]
    [TestCase("NA", false, "GMS2")]
    [TestCase("NA", true, "GMS2")]
    [TestCase("", false, "")]
    [TestCase("CN", false, "CMS2")]
    [TestCase("CN", true, "CMS2")]
    [TestCase("JP", false, "JP")]
    public void TheDataSetNameFollowsTheLocale(string locale, bool patched, string expected) =>
        Assert.That(DebugInfoText.DataSetName(locale, patched), Is.EqualTo(expected));

    [TestCase("1.0.0+abc123", "abc123", false)]
    [TestCase("1.0.0+abc123-dirty", "abc123", true)]
    [TestCase("1.0.0", "", false)]
    [TestCase("", "", false)]
    [TestCase(null, "", false)]
    public void TheBuildVersionSplitsIntoShaAndDirty(string version, string sha, bool dirty) =>
        Assert.That(DebugInfoText.SplitBuildVersion(version), Is.EqualTo((sha, dirty)));

    // M3: a public address printed in the log does not reach a public issue

    [Test]
    public void PublicAddressesInLogLinesAreMasked()
    {
        var lines = DebugInfoText.FilterLog(new[]
        {
            "endpoint 203.0.113.7:9000 refused",
            "connect to [2001:db8::1]:20001 failed",
            "socket error for 2001:db8::1: timed out",
            "web host 198.51.100.4.",
            "from 192.168.0.12 to 127.0.0.1 and 10.0.0.2 and fe80::1 and ::1",
            "at 12:30:45 build 1.2.3 field 2000062",
            "play.example.org resolved",
        });
        Assert.That(lines, Is.EqualTo(new[]
        {
            "endpoint <public address>:9000 refused",
            "connect to [<public address>]:20001 failed",
            "socket error for <public address>: timed out",
            "web host <public address>.",
            "from 192.168.0.12 to 127.0.0.1 and 10.0.0.2 and fe80::1 and ::1",
            "at 12:30:45 build 1.2.3 field 2000062",
            "play.example.org resolved",
        }));
    }

    // the edges the old host-line cases held, now on a log line: the 172.16/12 bound, an IPv4 in IPv6 form, a long IPv6
    [TestCase("to 172.32.0.1:9000", "to <public address>:9000")]
    [TestCase("to 172.31.255.1", "to 172.31.255.1")]
    [TestCase("to ::ffff:203.0.113.7", "to <public address>")]
    [TestCase("to 2606:4700:4700::1111", "to <public address>")]
    [TestCase("to 169.254.10.10 and fd12:3456:789a::1", "to 169.254.10.10 and fd12:3456:789a::1")]
    public void AddressEdgesInALogLine(string line, string shown) =>
        Assert.That(DebugInfoText.FilterLog(new[] { line }), Is.EqualTo(new[] { shown }));

    // M2: a verbose log switch means chat and names may be in the log lines: none are copied

    [Test]
    public void AVerboseLogSwitchLeavesTheLogLinesOut()
    {
        var r = Sample(); r.VerboseLog = true;
        r.Log = new[] { "chat: Somebody: hello", "live: recall user x" };
        string t = Text(r);
        Assert.That(t, Does.Not.Contain("Somebody").And.Not.Contain("recall"));
        Assert.That(t, Does.Contain("log: left out").And.Contain("verbose"));
        Assert.That(Value(t, "fps"), Is.EqualTo("144.0"), "the other lines stay");
    }

    [Test]
    public void WithoutAVerboseSwitchTheLogLinesAreKept()
    {
        string t = Text(Sample());
        Assert.That(t, Does.Contain("log:\nline one\nline two\n"));
    }

    [Test]
    public void TheDebugInfoCommandRunsTheHostOnceWithAnyCase()
    {
        var u = new UserCommands();
        int copied = 0, unported = 0;
        var hooks = new UserCommands.Hooks { CopyDebugInfo = () => copied++, Unported = (_, _) => { unported++; return 1; } };
        Assert.That(u.Execute("/debuginfo", hooks), Is.EqualTo(1));
        Assert.That(u.Execute("/DebugInfo extra words", hooks), Is.EqualTo(1));
        Assert.That(copied, Is.EqualTo(2));
        Assert.That(unported, Is.EqualTo(0));
        Assert.That(u.Execute("/debuginfo", new UserCommands.Hooks()), Is.EqualTo(1), "1 without the host");
    }

    /// <summary>The options page's system text: every system line, no field, log or account line, and a home folder path or a
    /// public address in a value never reaches it.</summary>
    [Test]
    public void SystemReportHasTheSystemLinesOnlyAndNoPathsOrAddresses()
    {
        var r = Sample();
        r.Renderer = "NVIDIA GeForce RTX 3060";
        r.GpuDriver = "nvidia 580.95";
        r.RenderPath = "forward_plus, vulkan";
        r.ScreenMode = "fullscreen";
        r.ScreenWidth = 2560; r.ScreenHeight = 1440;
        r.UiScalePercent = 125;
        r.Os = "Linux 7.3 /Users/alice/Library/godot";
        r.Engine = "4.8 from 203.0.113.9:9000";
        string t = DebugInfoText.BuildSystem(r);
        Assert.That(Value(t, "build"), Is.EqualTo("a1b2c3d4e5f6"));
        Assert.That(Value(t, "gpu"), Is.EqualTo("NVIDIA GeForce RTX 3060"));
        Assert.That(Value(t, "driver"), Is.EqualTo("nvidia 580.95"));
        Assert.That(Value(t, "render"), Is.EqualTo("forward_plus, vulkan"));
        Assert.That(Value(t, "data"), Is.EqualTo("KMS restore"));
        Assert.That(Value(t, "patch"), Is.EqualTo("2026.11.3"));
        Assert.That(Value(t, "screen mode"), Is.EqualTo("fullscreen"));
        Assert.That(Value(t, "window"), Is.EqualTo("1920x1080"));
        Assert.That(Value(t, "screen"), Is.EqualTo("2560x1440"));
        Assert.That(Value(t, "ui scale"), Is.EqualTo("125 %"));
        Assert.That(t, Does.Not.Contain("alice"));
        Assert.That(t, Does.Not.Contain("/Users"));
        Assert.That(t, Does.Not.Contain("203.0.113.9"));
        foreach (var key in new[] { "map", "channel", "position", "camera", "protocol", "log" })
            Assert.That(Value(t, key), Is.Null, key + " stays out of the system text");
        Assert.That(t, Does.Not.Contain("line one"));
    }

    [Test]
    public void SystemReportEmptyValuesReadUnknown()
    {
        string t = DebugInfoText.BuildSystem(new DebugInfoReport());
        Assert.That(Value(t, "build"), Is.EqualTo("unknown"));
        Assert.That(Value(t, "driver"), Is.EqualTo("unknown"));
        Assert.That(Value(t, "patch"), Is.EqualTo("none"));
        Assert.That(Value(t, "ui scale"), Is.EqualTo("unknown"));
    }
}
