using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Chat timestamp config parsing, canonical names, and local-time prefix formatting.</summary>
public class ChatTimestampFormatTests
{
    [Test]
    public void ParseAndNameCoverAllModesAndRejectUnknown()
    {
        Assert.That(ChatTimestampFormat.Parse(null, out var k0), Is.EqualTo(ChatTimestampMode.Off));
        Assert.That(k0, Is.True);
        Assert.That(ChatTimestampFormat.Parse("off", out var k1), Is.EqualTo(ChatTimestampMode.Off));
        Assert.That(k1, Is.True);
        Assert.That(ChatTimestampFormat.Parse("hh:mm", out var k2), Is.EqualTo(ChatTimestampMode.HourMinute));
        Assert.That(k2, Is.True);
        Assert.That(ChatTimestampFormat.Parse("HH:MM:SS", out var k3), Is.EqualTo(ChatTimestampMode.HourMinuteSecond));
        Assert.That(k3, Is.True);
        Assert.That(ChatTimestampFormat.Parse("bogus", out var k4), Is.EqualTo(ChatTimestampMode.Off));
        Assert.That(k4, Is.False);

        Assert.That(ChatTimestampFormat.Name(ChatTimestampMode.Off), Is.EqualTo("off"));
        Assert.That(ChatTimestampFormat.Name(ChatTimestampMode.HourMinute), Is.EqualTo("hh:mm"));
        Assert.That(ChatTimestampFormat.Name(ChatTimestampMode.HourMinuteSecond), Is.EqualTo("hh:mm:ss"));
    }

    [Test]
    public void FormatPrefixUsesLocalTimeAndEmptyWhenOff()
    {
        var t = new DateTime(2026, 12, 15, 9, 5, 7, DateTimeKind.Local);
        Assert.That(ChatTimestampFormat.FormatPrefix(t, ChatTimestampMode.Off), Is.EqualTo(""));
        Assert.That(ChatTimestampFormat.FormatPrefix(t, ChatTimestampMode.HourMinute), Is.EqualTo("[09:05] "));
        Assert.That(ChatTimestampFormat.FormatPrefix(t, ChatTimestampMode.HourMinuteSecond), Is.EqualTo("[09:05:07] "));
    }
}
