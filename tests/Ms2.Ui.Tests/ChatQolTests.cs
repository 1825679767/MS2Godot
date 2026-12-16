using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Chat quality-of-life features: local timestamps, extended font sizes, copy support, and file logging.</summary>
public class ChatQolTests
{
    static readonly DateTime SampleTime = new(2026, 12, 15, 14, 5, 9, DateTimeKind.Local);

    [Test]
    public void WithTimestampInsertsInsideParagraphAndPreservesTextFormat()
    {
        const string normal = "<P><FONT color='#ffffff' size='17'>Alice: hi</FONT></P>";
        Assert.That(ChatHtml.WithTimestamp(normal, SampleTime, ChatTimestampMode.Off, 17), Is.EqualTo(normal));

        string hm = ChatHtml.WithTimestamp(normal, SampleTime, ChatTimestampMode.HourMinute, 17);
        Assert.That(hm, Is.EqualTo($"<P><FONT color='{ChatHtml.TimestampColor}' size='17'>[14:05] </FONT><FONT color='#ffffff' size='17'>Alice: hi</FONT></P>"));

        string hms = ChatHtml.WithTimestamp(normal, SampleTime, ChatTimestampMode.HourMinuteSecond, 17);
        Assert.That(hms, Is.EqualTo($"<P><FONT color='{ChatHtml.TimestampColor}' size='17'>[14:05:09] </FONT><FONT color='#ffffff' size='17'>Alice: hi</FONT></P>"));

        const string super = "<TEXTFORMAT indent='1' tabstops='[1]'><P><FONT color='#ffff00' size='17'>shout</FONT></P></TEXTFORMAT>";
        string superHm = ChatHtml.WithTimestamp(super, SampleTime, ChatTimestampMode.HourMinute, 17);
        Assert.That(superHm, Does.StartWith("<TEXTFORMAT indent='1' tabstops='[1]'><P><FONT color='#b8b8b8' size='17'>[14:05] </FONT>"));
    }

    [Test]
    public void BrowserFormatDisplayLineAppliesTimestampsLiveWithoutPollutingReportHistory()
    {
        var b = new MessengerBrowser { LocalNow = () => SampleTime, ServerTime = () => 100 };
        b.AddLog("<P><FONT color='#ffffff' size='17'>hello</FONT></P>", 1);
        b.ReportLine("Alice", "<P><FONT color='#ffffff' size='17'>hello</FONT></P>", 1);

        var log = b.Logs.Single();
        Assert.That(b.FormatDisplayLine(log, 17), Does.Not.Contain("[14:05]"), "default is off");
        b.SetTimestampMode(ChatTimestampMode.HourMinute);
        Assert.That(b.FormatDisplayLine(log, 17), Does.Contain("[14:05] "));
        b.SetTimestampMode(ChatTimestampMode.HourMinuteSecond);
        Assert.That(b.FormatDisplayLine(log, 17), Does.Contain("[14:05:09] "));
        b.SetTimestampMode(ChatTimestampMode.Off);
        Assert.That(b.FormatDisplayLine(log, 17), Does.Not.Contain("[14:05"));

        // Report history keeps original raw HTML without injected visible timestamps
        Assert.That(b.TimedLogs.Single().Line, Does.Not.Contain("[14:05]"));
    }

    [Test]
    public void ReplaceFontSizeCoversTwelveThroughTwentyFourBothWays()
    {
        string line = "<P><FONT color='#ffffff' size='17'>hello</FONT></P>";
        string big = MessengerBrowser.ReplaceFontSize(24, line);
        Assert.That(big, Is.EqualTo("<P><FONT color='#ffffff' size='24'>hello</FONT></P>"));
        // Resizing back down from 24 to 14 must also match size='24'
        string small = MessengerBrowser.ReplaceFontSize(14, big);
        Assert.That(small, Is.EqualTo("<P><FONT color='#ffffff' size='14'>hello</FONT></P>"));
        // Out-of-range sizes (11, 25) are untouched
        Assert.That(MessengerBrowser.ReplaceFontSize(20, "size='11' size='24' size='25'"), Is.EqualTo("size='11' size='20' size='25'"));
    }

    [Test]
    public void ChatFileLoggerStripsHtmlWritesPerDayOffMainThreadAndCapsSize()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ms2-chatlog-unit-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var logger = new ChatFileLogger(dir, maxFileBytes: 90);
            Assert.That(logger.Enabled, Is.False, "opt-in: disabled by default");

            var day1 = new DateTime(2026, 12, 15, 23, 59, 58, DateTimeKind.Local);
            var day2 = new DateTime(2026, 12, 16, 0, 0, 2, DateTimeKind.Local);

            // Disabled logger writes nothing and does not create the directory
            logger.Enqueue(day1, "<P><FONT color='#ffffff' size='17'>ignored while off</FONT></P>");
            logger.Flush();
            Assert.That(Directory.Exists(dir), Is.False, "no directory created while disabled");

            // Enable and log across two days with HTML tags + entities
            logger.Enabled = true;
            logger.Enqueue(day1, "<P><img src='export_common_icon_whisper'/><a href='event:userSelect,Alice,1,2'><FONT color='#ffffff' size='17'>Alice</FONT></a>: &lt;hi&gt; &amp; &quot;yo&quot;</P>");
            logger.Enqueue(day2, "<P><FONT color='#ffff00' size='17'>Next day line</FONT></P>");
            logger.Flush();

            Assert.That(logger.LastWriteThreadId, Is.Not.EqualTo(0));
            Assert.That(logger.LastWriteThreadId, Is.Not.EqualTo(Environment.CurrentManagedThreadId), "writes happen off the main thread");

            string p1 = logger.PathForDay(day1);
            string p2 = logger.PathForDay(day2);
            Assert.That(File.Exists(p1), Is.True, "day 1 log file created");
            Assert.That(File.Exists(p2), Is.True, "day 2 log file created");
            Assert.That(File.ReadAllText(p1), Is.EqualTo("[23:59:58] Alice: <hi> & \"yo\"\n"));
            Assert.That(File.ReadAllText(p2), Is.EqualTo("[00:00:02] Next day line\n"));

            // Per-day byte cap is strictly enforced
            for (int i = 0; i < 20; i++)
                logger.Enqueue(day2, $"<P><FONT size='17'>Extra line {i} that should stop once the cap is reached</FONT></P>");
            logger.Flush();
            Assert.That(new FileInfo(p2).Length, Is.LessThanOrEqualTo(90), "daily file respects maxFileBytes cap");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Test]
    public void ChatHtmlReplaceFontSizeAndSteadyStateLoggerAllocateZeroBytes()
    {
        const string sample = "<P><FONT color='#ffffff' size='17'>Alice: hello world</FONT></P>";
        // Warm up JIT and static arrays
        Assert.That(ChatHtml.ReplaceFontSize(17, sample), Is.SameAs(sample));

        // Least of up to 5 windows: Release builds show a one-time 24 B in the first window
        long replaceAlloc = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 200; i++)
                _ = ChatHtml.ReplaceFontSize(17, sample);
        });
        Assert.That(replaceAlloc, Is.EqualTo(0), "ChatHtml.ReplaceFontSize allocates 0 B when line already uses the target size");

        // Steady-state ChatFileLogger main-thread allocation: 0 B/msg when OFF and when ON after queue capacity is primed
        string dir = Path.Combine(Path.GetTempPath(), "ms2-chatlog-alloc-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var logger = new ChatFileLogger(dir, maxFileBytes: 1024 * 1024);
            long offAlloc = Ms2Godot.Tests.Alloc.Least(() =>
            {
                for (int i = 0; i < 200; i++) logger.Enqueue(SampleTime, sample);
            });
            Assert.That(offAlloc, Is.EqualTo(0), "disabled ChatFileLogger allocates 0 B on main thread");

            logger.Enabled = true;
            // Prime worker thread + queue backing array capacity once
            for (int i = 0; i < 256; i++) logger.Enqueue(SampleTime, sample);
            logger.Flush();

            long onAlloc = Ms2Godot.Tests.Alloc.Least(() =>
            {
                long onBefore = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 200; i++) logger.Enqueue(SampleTime, sample);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - onBefore;
                logger.Flush();
                return bytes;
            });
            Assert.That(onAlloc, Is.EqualTo(0), "steady-state enabled ChatFileLogger allocates 0 B/msg on main thread");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}

/// <summary>Chat QoL tests over the real UI movies and game data (KMS restore and GMS2).</summary>
[DataFixture]
public class ChatQolMovieTests
{
    static readonly DateTime SampleTime = new(2026, 12, 15, 14, 5, 9, DateTimeKind.Local);

    [Test, GameData]
    public void ChatTimestampsShowOnUserAndSystemLinesAndToggleLive()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        c.Browser.LocalNow = () => SampleTime;
        var output = (AsObject)h.Child("m_textOutput");
        string Text() => Rt.ToString(h.Get(output, "text"));

        c.Browser.OnUserChat(new ChatMessage(11, 22, "Alice", false, 0, "hello world", 0, false, 0, "", 0, 0, 0));
        c.Browser.AddSystemLine("System notice here", TalkKind.SystemNotice);
        c.Browser.Process();
        for (int i = 0; i < 3; i++) h.Player.Tick();

        string offText = Text();
        Assert.That(offText, Does.Contain("hello world").And.Contain("System notice here"));
        Assert.That(offText, Does.Not.Contain("[14:05]"), "off by default");

        // Toggle to [HH:MM] live: both existing user and system lines immediately show [14:05]
        c.Browser.SetTimestampMode(ChatTimestampMode.HourMinute);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        string hmText = Text();
        Assert.That(hmText, Does.Contain("[14:05] ").And.Not.Contain("[14:05:09]"));
        Assert.That(hmText.Split("[14:05] ").Length - 1, Is.GreaterThanOrEqualTo(2), "both user and system line prefixed");

        // Toggle to [HH:MM:SS] live
        c.Browser.SetTimestampMode(ChatTimestampMode.HourMinuteSecond);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        string hmsText = Text();
        Assert.That(hmsText, Does.Contain("[14:05:09] "));
        Assert.That(hmsText.Split("[14:05:09] ").Length - 1, Is.GreaterThanOrEqualTo(2));

        // Direct ChatHtml.Line also supports TimestampMode on Context
        var ctx = new ChatHtml.Context { Tables = c.Model.Tables, TimestampMode = ChatTimestampMode.HourMinute, LocalTime = SampleTime };
        string direct = ChatHtml.Line(ctx, new ChatMessage(11, 22, "Bob", false, 0, "direct", 0, false, 0, "", 0, 0, 0), "direct", 17);
        Assert.That(direct, Does.Contain("[14:05] ").And.Contain("direct"));

        // Toggle back to Off: timestamps disappear
        c.Browser.SetTimestampMode(ChatTimestampMode.Off);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(Text(), Does.Not.Contain("[14:05"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ChatFontSizeTwentyFourScalesLineHeightWrappingScrollAndRoundTrips()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        c.Browser.Global = true;
        var output = (AsObject)h.Child("m_textOutput");
        var tf = (AsTextField)h.Get(output, "textField");

        // Add enough long lines so wrapping and scrolling visibly change between 14 and 24
        for (int i = 0; i < 12; i++)
            c.Browser.AddSystemLine($"Message {i}: a longer chat line that wraps inside the chat pane when scaled up", TalkKind.SystemNotice);
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();

        c.Browser.GlobalScreen.FontSize = 14;
        c.Browser.SetFontSize(14);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        int lines14 = tf.numLines;
        double lineH14 = tf.getLineMetrics(0).height;
        int maxScroll14 = tf.maxScrollV;

        c.Browser.GlobalScreen.FontSize = 24;
        c.Browser.SetFontSize(24);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        int lines24 = tf.numLines;
        double lineH24 = tf.getLineMetrics(0).height;
        int maxScroll24 = tf.maxScrollV;

        Assert.That(lineH24, Is.GreaterThan(lineH14 * 1.4), "line height grows at 24pt");
        Assert.That(lines24, Is.GreaterThan(lines14), "long lines wrap into more lines at 24pt");
        Assert.That(maxScroll24, Is.GreaterThan(maxScroll14), "maxScrollV grows with larger wrapped lines");
        Assert.That(tf.scrollV, Is.EqualTo(maxScroll24), "output stays scrolled to bottom");
        Assert.That(c.Browser.Logs.Last().Msg, Does.Contain("size='24'"));

        // Changing back down from 24 to 17 works cleanly and restores metrics
        c.Browser.GlobalScreen.FontSize = 17;
        c.Browser.SetFontSize(17);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(c.Browser.Logs.Last().Msg, Does.Contain("size='17'").And.Not.Contain("size='24'"));
        Assert.That(tf.getLineMetrics(0).height, Is.LessThan(lineH24));

        // TalkPanelSettingDialog slider accepts 24, applies it, and saves to messengerdialog0.xml
        var dialog = new TalkPanelSettingController { Browser = c.Browser };
        c.Browser.NewTabMode = 1;
        c.Browser.NewTabWindow = c;
        var (rt, p) = TestData.Movies(TestData.Packs(DataSets.Dir())).Open(dialog.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var dh = new UiHost(p, dialog, c.Model);
        Assert.That(dh.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 20; i++) p.Tick();
        var slider = dh.Child("m_sliderFontsize", dh.Child("m_settingMenu"));
        Assert.That(Rt.ToNumber(dh.Get(slider, "maximum")), Is.EqualTo(24));
        dh.Set(slider, "value", 24);
        Assert.That(dialog.Apply(c.CurrentTab.Name), Is.EqualTo(1));
        Assert.That(c.Browser.GlobalScreen.FontSize, Is.EqualTo(24));
        Assert.That(c.Browser.Logs.Last().Msg, Does.Contain("size='24'"));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    sealed class TestClipboard : ITextClipboard
    {
        public string Text = "";
        public string GetText() => Text;
        public void SetText(string text) => Text = text;
    }

    [Test, GameData]
    public void ChatCopyMenuCopiesLineAndPreservesNameAndItemLinkClicks()
    {
        var (c, h, _, _, _) = HudTests.ChatWindow();
        var packs = TestData.Packs(DataSets.Dir());
        var movies = TestData.Movies(packs);
        var cb = new TestClipboard();
        h.Player.Clipboard = cb;

        // Open real UIPopUpMenu controller over its movie
        var popup = new PopupMenuController { SelfCharacterId = 1, WorldToMovie = _ => (10f, 20f) };
        var (_, pp) = movies.Open(popup.Movie, r => r.Budget = 20_000_000);
        pp.StageW = 1920; pp.StageH = 1080; pp.Translate = k => k.TrimStart('$'); pp.Clipboard = cb;
        var ph = new UiHost(pp, popup, c.Model);
        Assert.That(ph.Load(), Is.True);

        c.Browser.OpenUserMenu = (x, y, acc, cid, name, hist) =>
            popup.OpenForChatUser(x, y, acc, cid, name, hist, c.Model.Player, c.Browser.CopyEnabled ? c.Browser.LastMenuLineText : null);
        c.Browser.OpenCopyMenu = (x, y, line) => popup.OpenForCopyLine(x, y, line);

        // Add a user chat line with an item link and a system line
        c.Browser.OnItemLinks(new ChatItemLinks(new[] { new EquipItem { Id = 15000001, Uid = 505, Rarity = 3, Amount = 1 } }));
        string itemLink = c.Browser.ItemLink(15000001, 3, 505);
        c.Browser.OnUserChat(new ChatMessage(11, 22, "Alice", false, 0, $"check {itemLink} please", 0, false, 0, "", 0, 0, 0));
        c.Browser.AddSystemLine("System line to copy", TalkKind.SystemNotice);
        c.Browser.Process();
        for (int i = 0; i < 5; i++) h.Player.Tick();

        var output = (AsObject)h.Child("m_textOutput");
        var tf = (AsTextField)h.Get(output, "textField");

        (double X, double Y) PointOf(string sub)
        {
            int idx = tf.Text.IndexOf(sub, StringComparison.Ordinal);
            Assert.That(idx, Is.GreaterThanOrEqualTo(0), "found " + sub);
            var box = tf.getCharBoundaries(idx + sub.Length / 2);
            return tf.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        }

        void RightClick(double gx, double gy)
        {
            h.Player.MouseMove(gx, gy);
            h.Player.MouseButton(true, Player.RightButton);
            h.Player.MouseButton(false, Player.RightButton);
            for (int i = 0; i < 3; i++) h.Player.Tick();
        }

        // Default (CopyEnabled == false): right-clicking body does nothing; right-clicking Alice has no Copy entry
        var (sysX, sysY) = PointOf("System line to copy");
        RightClick(sysX, sysY);
        Assert.That(popup.IsClosed, Is.True, "default off: right-clicking chat text opens nothing");

        var (aliceX, aliceY) = PointOf("Alice");
        RightClick(aliceX, aliceY);
        Assert.That(popup.IsClosed, Is.False, "right-clicking Alice opens user menu");
        Assert.That(popup.Items, Does.Not.Contain(PopupMenuController.CopyMessage), "default off: no Copy entry");
        popup.ClosePopup();

        // Turn CopyEnabled on live: right-clicking Alice includes Copy and copies the full line
        c.Browser.CopyEnabled = true;
        RightClick(aliceX, aliceY);
        Assert.That(popup.IsClosed, Is.False);
        Assert.That(popup.Items, Does.Contain(PopupMenuController.CopyMessage));
        popup.ItemClick(PopupMenuController.CopyMessage);
        Assert.That(cb.Text, Does.Contain("Alice").And.Contain("please"));
        popup.ClosePopup();

        // Right-clicking system line opens Copy menu and copies the system line
        RightClick(sysX, sysY);
        Assert.That(popup.IsClosed, Is.False);
        Assert.That(popup.Items, Is.EqualTo(new[] { PopupMenuController.CopyMessage }));
        popup.ItemClick(PopupMenuController.CopyMessage);
        Assert.That(cb.Text, Is.EqualTo("System line to copy"));
        popup.ClosePopup();

        // Clicking names (left click -> whisper) and item links (right click -> preview, not Copy) still work identically
        h.Player.Click(aliceX, aliceY);
        for (int i = 0; i < 3; i++) h.Player.Tick();
        Assert.That(Rt.ToString(h.Get(h.Child("m_textInput"), "text")), Does.Contain("Alice"), "left-clicking name still starts whisper");

        int previews = 0;
        c.IsPreviewHudOn = () => true;
        c.PreviewItem = _ => previews++;
        var (itemX, itemY) = PointOf("[");
        // Find the '[' belonging to the item link after "check "
        int checkAt = tf.Text.IndexOf("check ", StringComparison.Ordinal);
        int bracketAt = tf.Text.IndexOf('[', checkAt);
        var ibox = tf.getCharBoundaries(bracketAt + 2);
        (itemX, itemY) = tf.LocalToGlobal(ibox.x + ibox.width / 2, ibox.y + ibox.height / 2);
        RightClick(itemX, itemY);
        Assert.That(previews, Is.EqualTo(1), "right-clicking item link still triggers item preview");
        Assert.That(popup.IsClosed, Is.True, "right-clicking item link does not open Copy popup");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ChatFileLoggerLogsOnlyShownChannelsAndNeverDuplicatesOnRedraw()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ms2-chatlog-movie-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (c, h, _, _, _) = HudTests.ChatWindow();
            c.Browser.LocalNow = () => SampleTime;
            using var logger = new ChatFileLogger(dir);
            c.Browser.FileLogger = logger;

            // Default OFF: nothing written
            c.Browser.OnUserChat(new ChatMessage(11, 22, "Alice", false, 0, "before enable", 0, false, 0, "", 0, 0, 0));
            c.Browser.Process();
            logger.Flush();
            Assert.That(Directory.Exists(dir), Is.False, "disabled by default");

            // Turn ON and hide Whisper + Guild in the current chat tab
            logger.Enabled = true;
            c.CurrentTab.Panel.Set("Subject", "whisper", 0);
            c.CurrentTab.Panel.Set("Subject", "guild", 0);

            c.Browser.OnUserChat(new ChatMessage(11, 22, "Alice", false, 0, "normal visible", 0, false, 0, "", 0, 0, 0));
            c.Browser.OnUserChat(new ChatMessage(12, 23, "Bob", false, 0, "whisper hidden", 4, false, 0, "", 0, 0, 0));
            c.Browser.OnUserChat(new ChatMessage(13, 24, "Cara", false, 0, "party visible", 7, false, 0, "", 0, 0, 0));
            c.Browser.OnUserChat(new ChatMessage(14, 25, "Dan", false, 0, "guild hidden", 8, false, 0, "", 0, 0, 0));
            c.Browser.AddSystemLine("system visible", TalkKind.SystemNotice);
            c.Browser.Process();
            logger.Flush();

            string logPath = logger.PathForDay(SampleTime);
            Assert.That(File.Exists(logPath), Is.True);
            string first = File.ReadAllText(logPath);
            Assert.That(first, Does.Contain("[14:05:09] ").And.Contain("normal visible").And.Contain("party visible").And.Contain("system visible"));
            Assert.That(first, Does.Not.Contain("whisper hidden").And.Not.Contain("guild hidden"), "channels filtered out of the chat window are not logged");
            Assert.That(first, Does.Not.Contain("<FONT").And.Not.Contain("<P>").And.Not.Contain("<a "), "HTML tags are stripped");

            // Re-enable Whisper and Guild in the tab: new whisper/guild lines are now logged; redraws do not duplicate earlier lines
            c.CurrentTab.Panel.Set("Subject", "whisper", 1);
            c.CurrentTab.Panel.Set("Subject", "guild", 1);
            c.Browser.SetTimestampMode(ChatTimestampMode.HourMinute);
            c.Browser.SetFontSize(22);
            c.Browser.OnUserChat(new ChatMessage(12, 23, "Bob", false, 0, "whisper shown", 4, false, 0, "", 0, 0, 0));
            c.Browser.OnUserChat(new ChatMessage(14, 25, "Dan", false, 0, "guild shown", 8, false, 0, "", 0, 0, 0));
            c.Browser.Process();
            logger.Flush();

            string second = File.ReadAllText(logPath);
            Assert.That(second, Does.Contain("whisper shown").And.Contain("guild shown"));
            Assert.That(second.Split("normal visible").Length - 1, Is.EqualTo(1), "redraws do not duplicate already-logged lines");
            Assert.That(h.RT.Errors, Is.Empty);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
