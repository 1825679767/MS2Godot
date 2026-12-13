using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The Design Lab console's packet: Ugd i16 0x1e then the script through WriteString (the client's own writer: a u16
/// character count, then one byte per character).</summary>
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
    public void TheLengthIsTheCharacterCountWithOneByteEach()
    {
        // U+00E9, 'a' and U+3042: three characters, three bytes, the last kept as its low byte
        Assert.That(BytesOf(new UgdScriptRequest("\u00e9a\u3042")), Is.EqualTo(new byte[] { 0x1e, 0, 3, 0, 0xe9, 0x61, 0x42 }));
    }

    [Test]
    public void The65535CharacterScriptFillsTheLengthField()
    {
        var b = BytesOf(new UgdScriptRequest(new string('x', 65535)));
        Assert.That(b[..4], Is.EqualTo(new byte[] { 0x1e, 0, 0xff, 0xff }));
        Assert.That(b, Has.Length.EqualTo(4 + 65535));
    }
}
