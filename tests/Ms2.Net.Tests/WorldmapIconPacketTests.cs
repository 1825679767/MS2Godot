using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The world map icon event (GameEventWorldmapIcon::vfunc_4 @0x1403c8370, commonfiles/gameevent.cpp:3564-3569): the base
/// id, then the icon xml as a wide string. The old code skipped the body without keeping it.</summary>
public class WorldmapIconPacketTests
{
    // the Maple2 server's KR row 500009, value1 unescaped
    const string Xml = "<ms><v fieldID=\"02000423\" iconFrame=\"mushking\" eventStr=\"s_world_WorldmapIcon_mushking_appear\" offsetX=\"-20\" offsetY=\"-40\" scale=\"1.3\" /></ms>";

    static ByteReader Reader(ByteWriter w) => new(w.Buffer.AsSpan(0, w.Length).ToArray());

    [Test] public void TheEventKeepsItsXmlAndTheNextEntryIsStillRead()
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("WorldmapIcon"); w.WriteInt(500009); w.WriteUnicodeString(Xml);
        w.WriteUnicodeString("FinishPayback"); w.WriteInt(77);
        var m = GameEventMessage.Read(Reader(w));
        Assert.That(m.Truncated, Is.False);
        Assert.That(m.EventContexts, Is.EqualTo(new object[] { new WorldmapIconEvent(500009, Xml), new FinishPaybackEvent(77) }));
    }
}
