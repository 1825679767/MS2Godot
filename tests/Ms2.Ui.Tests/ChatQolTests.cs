using Ms2.Avm2;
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
}
