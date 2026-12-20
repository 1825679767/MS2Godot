using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The design sale event (GameEventSaleUGCDesign, a GameEventSale, commonfiles/gameevent.cpp:2259-2282): the base id and
/// the rate (i32). The server sends it as "SaleUgcDesign", the class is found in any case. The old code read the body without
/// keeping it.</summary>
public class SaleUgcDesignPacketTests
{
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    [TestCase("SaleUgcDesign")]
    [TestCase("SaleUGCDesign")]
    public void TheEventKeepsItsRateForTheGameRule(string name)
    {
        var w = new ByteWriter();
        w.WriteByte(3); w.WriteInt(2);
        w.WriteUnicodeString(name); w.WriteInt(150711); w.WriteInt(8000);
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        var m = GameEventMessage.Read(Reader(w));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.GameRuleSaleEvents, Is.EqualTo(new[] { new GameRuleSaleEvent(GameRuleSaleKind.UgcDesign, 150711, 8000) }));
        Assert.That(m.Names, Is.EqualTo(new[] { (150711, name), (77, "FinishPayback") }));
        Assert.That(m.EventContexts, Is.EqualTo(new object[] { new FinishPaybackEvent(77) }));
    }
}
