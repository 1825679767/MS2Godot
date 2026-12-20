using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The game menu popup event (GameEventGameMenuPopup::vfunc_4 @0x1403bf3c0, commonfiles/gameevent.cpp:1482): the base id, the
/// menu id (i16, sign-extended into the int m_d0) and the popup text. The old code skipped the body without keeping it.</summary>
public class GameMenuPopupPacketTests
{
    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    static ByteWriter Entry(short menuId, string text)
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("GameMenuPopup");
        w.WriteInt(41);
        w.WriteShort(menuId);
        w.WriteUnicodeString(text);
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        return w;
    }

    [Test] public void TheEventKeepsItsMenuAndTextAndTheNextEntryIsStillRead()
    {
        var m = GameEventMessage.Read(Reader(Entry(7, "Sale!")));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Has.Count.EqualTo(2));
        Assert.That(m.EventContexts[0], Is.EqualTo(new GameMenuPopupEvent(41, 7, "Sale!")));
        Assert.That(m.EventContexts[1], Is.EqualTo(new FinishPaybackEvent(77)));
    }

    [Test] public void TheMenuIdIsSignExtended()
    {
        var m = GameEventMessage.Read(Reader(Entry(-2, "")));
        Assert.That(m.EventContexts[0], Is.EqualTo(new GameMenuPopupEvent(41, -2, "")));
    }
}
