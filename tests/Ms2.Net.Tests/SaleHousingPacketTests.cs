using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The housing sale event (GameEventSaleHousing::vfunc_4 @0x1403c39d0, commonfiles/gameevent.cpp:2459-2471): the base id, a
/// count, then per sale cube the housing filter (i16), the price type (i16, both sign-extended) and the rate (i32). The old code
/// skipped the body without keeping it.</summary>
public class SaleHousingPacketTests
{
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    static ByteWriter Entry(params (short Filter, short Type, int Rate)[] cubes)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("SaleHousing");
        w.WriteInt(160113);
        w.WriteInt(cubes.Length);
        foreach (var c in cubes) { w.WriteShort(c.Filter); w.WriteShort(c.Type); w.WriteInt(c.Rate); }
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        return w;
    }

    [Test] public void TheEventKeepsItsCubesInWireOrderAndTheNextEntryIsStillRead()
    {
        var m = GameEventMessage.Read(Reader(Entry((100, 1, 9000), (100, 3, 9000), (200, 1, 9000), (94, 1, 5000))));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Has.Count.EqualTo(2));
        var e = (SaleHousingEvent)m.EventContexts[0];
        Assert.That(e.Id, Is.EqualTo(160113));
        Assert.That(e.Cubes, Is.EqualTo(new[] { new SaleCube(100, 1, 9000), new SaleCube(100, 3, 9000), new SaleCube(200, 1, 9000), new SaleCube(94, 1, 5000) }));
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }

    [Test] public void TheShortFieldsAreSignExtendedAndAnEmptyEventHasNoCubes()
    {
        var m = GameEventMessage.Read(Reader(Entry((-2, -1, -5))));
        Assert.That(((SaleHousingEvent)m.EventContexts[0]).Cubes, Is.EqualTo(new[] { new SaleCube(-2, -1, -5) }));
        m = GameEventMessage.Read(Reader(Entry()));
        Assert.That(m.Truncated, Is.False);
        Assert.That(((SaleHousingEvent)m.EventContexts[0]).Cubes, Is.Empty);
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }
}
