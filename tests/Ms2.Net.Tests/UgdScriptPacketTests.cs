using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The Design Lab console's packet: Ugd i16 0x1e then the script as a narrow string (the client's narrow string: a u16
/// byte length, then the bytes).</summary>
public class UgdScriptPacketTests
{
    static byte[] BytesOf(IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    [Test]
    public void TheScriptGoesOutOnTheUgdOpcodeAfterI16x1e()
    {
        var p = new UgdScriptRequest("print(1)");
        Assert.That(p.Op, Is.EqualTo(Outbound.Ugd));
        Assert.That(BytesOf(p), Is.EqualTo(new byte[] { 0x1e, 0, 8, 0, (byte)'p', (byte)'r', (byte)'i', (byte)'n', (byte)'t', (byte)'(', (byte)'1', (byte)')' }));
    }

    [Test]
    public void AnEmptyScriptIsTheOpcodeAndAZeroLength() =>
        Assert.That(BytesOf(new UgdScriptRequest("")), Is.EqualTo(new byte[] { 0x1e, 0, 0, 0 }));

    [Test]
    public void TheLengthIsTheUtf8ByteCountAndTheBytesAreUtf8()
    {
        // 'e' with an acute accent is two bytes (C3 A9): a character count would write 1
        Assert.That(BytesOf(new UgdScriptRequest("\u00e9")), Is.EqualTo(new byte[] { 0x1e, 0, 2, 0, 0xC3, 0xA9 }));
        // a Hangul syllable is three bytes (EA B0 80)
        Assert.That(BytesOf(new UgdScriptRequest("\uAC00")), Is.EqualTo(new byte[] { 0x1e, 0, 3, 0, 0xEA, 0xB0, 0x80 }));
    }

    [Test]
    public void AKoreanScriptReadsBackThroughTheServersStringReader()
    {
        // the Maple2 server reads the packet as i16, then ReadString (a u16 byte length, UTF-8)
        const string text = "-- \uAC00\uB098\ub2e4\nprint('\uD55C\uAE00')";
        var r = new ByteReader(BytesOf(new UgdScriptRequest(text)));
        Assert.That(r.ReadShort(), Is.EqualTo(UgdScriptRequest.ScriptCommand));
        Assert.That(r.ReadString(), Is.EqualTo(text));
        Assert.That(r.Available, Is.EqualTo(0));
    }

    [Test]
    public void RawBytesAreSentUnchanged()
    {
        var raw = new byte[] { 0xEA, 0xB0, 0x80, (byte)'x' };
        Assert.That(BytesOf(new UgdScriptRequest(raw)), Is.EqualTo(new byte[] { 0x1e, 0, 4, 0, 0xEA, 0xB0, 0x80, (byte)'x' }));
    }

    [Test]
    public void The65535ByteScriptFillsTheLengthField()
    {
        var b = BytesOf(new UgdScriptRequest(new byte[65535]));
        Assert.That(b[..4], Is.EqualTo(new byte[] { 0x1e, 0, 0xff, 0xff }));
        Assert.That(b, Has.Length.EqualTo(4 + 65535));
    }

    [Test]
    public void AScriptThatDoesNotFitTheLengthIsRefusedNotWrapped() =>
        Assert.Throws<InvalidOperationException>(() => BytesOf(new UgdScriptRequest(new byte[65536])));
}
