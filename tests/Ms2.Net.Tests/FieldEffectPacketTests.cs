using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The field effect event (GameEventFieldEffect::vfunc_4 @0x1403d3a20, commonfiles/gameevent.cpp:6292, then
/// FieldEffectContext::Read @0x140405610, gameeventcontext.cpp:2149): the base id, a u8 count of i32 field ids and the effect XML.
/// The old code skipped the body without keeping it.</summary>
public class FieldEffectPacketTests
{
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    static ByteWriter Entry(params int[] fields)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("FieldEffect");
        w.WriteInt(832001);
        w.WriteByte((byte)fields.Length);
        foreach (int f in fields) w.WriteInt(f);
        w.WriteUnicodeString("BG/weather/Eff_JustSnow.xml");
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        return w;
    }

    [Test] public void TheEventKeepsItsFieldsAndEffectAndTheNextEntryIsStillRead()
    {
        var m = GameEventMessage.Read(Reader(Entry(2000001, 2020041)));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Has.Count.EqualTo(2));
        var e = (FieldEffectEvent)m.EventContexts[0];
        Assert.That((e.Id, e.Effect), Is.EqualTo((832001, "BG/weather/Eff_JustSnow.xml")));
        Assert.That(e.FieldIds, Is.EqualTo(new[] { 2000001, 2020041 }));
        Assert.That((e.HasField(2020041), e.HasField(2000064)), Is.EqualTo((true, false)));
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }

    [Test] public void AnEventWithoutFieldsDressesNone()
    {
        var m = GameEventMessage.Read(Reader(Entry()));
        Assert.That(m.Truncated, Is.False);
        var e = (FieldEffectEvent)m.EventContexts[0];
        Assert.That(e.FieldIds, Is.Empty);
        Assert.That(e.HasField(0), Is.False);
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }
}
