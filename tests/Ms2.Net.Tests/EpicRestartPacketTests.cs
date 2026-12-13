using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The epic restart event (GameEventEpicRestart, gameevent.cpp:2476-2540, SetEpicRestart @0x14047c020): the event id, the end time and the
/// fields the restart may not start from (the third text, split at commas). The old reader skipped all of it and the game menu's entry had nothing to read.</summary>
public class EpicRestartPacketTests {
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    static ByteWriter Entry(int id, long end, string first, string second, string excluded) {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("EpicRestart");
        w.WriteInt(id); w.WriteLong(end);
        w.WriteUnicodeString(first); w.WriteUnicodeString(second); w.WriteUnicodeString(excluded);
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        return w;
    }

    [Test] public void TheEventKeepsItsIdEndAndExcludedFieldsAndTheNextEntryIsStillRead() {
        var m = GameEventMessage.Read(Reader(Entry(21, 1_800_000_000, "3,4", "5", "2000001, 2000002,x,2000003")));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Has.Count.EqualTo(2));
        var e = (EpicRestartEvent) m.EventContexts[0];
        Assert.That((e.Id, e.EndTime), Is.EqualTo((21, 1_800_000_000L)));
        Assert.That(e.ExcludedFields, Is.EqualTo(new uint[] { 2000001, 2000002, 2000003 }), "XmlSplit keeps the numbers");
        Assert.That(e.FieldAllowed(2000002), Is.False);
        Assert.That(e.FieldAllowed(2000004), Is.True);
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }

    [Test] public void AnEmptyExcludedTextAllowsEveryField() {
        var m = GameEventMessage.Read(Reader(Entry(2, 0, "", "", "")));
        var e = (EpicRestartEvent) m.EventContexts[0];
        Assert.That(e.ExcludedFields, Is.Empty);
        Assert.That(e.FieldAllowed(2000001), Is.True);
    }
}
