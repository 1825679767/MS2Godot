using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The custom trigger string event (GameEventCustomTriggerString::vfunc_4 @0x1403d03a0, commonfiles/gameevent.cpp:5577): the
/// base id, then a CRBMap of key to text (i32 count, then per entry a unicode key and a unicode text, SetAt each). The old code
/// read no body for it, so the event was dropped and the entries after it were lost.</summary>
public class CustomTriggerStringPacketTests
{
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    static ByteWriter Entry(params (string Key, string Text)[] strings)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("CustomTriggerString");
        w.WriteInt(581012);
        w.WriteInt(strings.Length);
        foreach (var (k, t) in strings) { w.WriteUnicodeString(k); w.WriteUnicodeString(t); }
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        return w;
    }

    [Test] public void TheEventKeepsItsStringsInWireOrderAndTheNextEntryIsStillRead()
    {
        var m = GameEventMessage.Read(Reader(Entry(("61000003_ME_003__MAIN__0", "Hello\\nagain"), ("61000003_ME_003__MAIN__1", "$other$"))));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Has.Count.EqualTo(2));
        var e = (CustomTriggerStringEvent)m.EventContexts[0];
        Assert.That(e.Id, Is.EqualTo(581012));
        Assert.That(e.Strings, Is.EqualTo(new KeyValuePair<string, string>[] { new("61000003_ME_003__MAIN__0", "Hello\\nagain"), new("61000003_ME_003__MAIN__1", "$other$") }));
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }

    [Test] public void AnEmptyMapIsAnEventWithoutStrings()
    {
        var m = GameEventMessage.Read(Reader(Entry()));
        Assert.That(m.Truncated, Is.False);
        Assert.That(((CustomTriggerStringEvent)m.EventContexts[0]).Strings, Is.Empty);
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }
}
