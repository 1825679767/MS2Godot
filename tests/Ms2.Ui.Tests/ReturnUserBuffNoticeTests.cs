using Ms2.Net.Packets;
using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>GameEventItemBuffCli::ShowReturnUserBuffNotice (gameeventcli.cpp:720-727) over the ItemBuff event's body (gameevent.cpp:961).</summary>
public class ReturnUserBuffNoticeTests
{
    [Test]
    public void ARunningReturnUserEventWritesItsLineOnlyForAPlayerWithTheValue()
    {
        var w = new ByteWriter();
        w.WriteByte(0); w.WriteInt(2);
        w.WriteUnicodeString("ItemBuff"); w.WriteInt(7); w.WriteInt(0x140);
        w.WriteUnicodeString("ItemBuff"); w.WriteInt(8); w.WriteInt(0x141);
        var m = GameEventMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(m.EventContexts.OfType<ItemBuffEvent>().ToArray(), Is.EqualTo(new[] { new ItemBuffEvent(7, 0x140), new ItemBuffEvent(8, 0x141) }));
        var held = new HeldEventContexts<ItemBuffEvent>(e => e.Id);
        held.Apply(m);

        var values = new GameEventUserValues(() => 100);
        Assert.That(ReturnUserBuffNotice.Lines(held.All, values), Is.EqualTo(0), "no value: the default is false");
        values.Apply(new GameEventUserValueMessage(0, 0, new[] { new GameEventVariable(0x140, 0, "0", 1000), new GameEventVariable(0x141, 0, "1", 1000) }));
        Assert.That(ReturnUserBuffNotice.Lines(held.All, values), Is.EqualTo(0), "the value is false");
        values.Apply(new GameEventUserValueMessage(0, 0, new[] { new GameEventVariable(0x140, 0, "1", 1000), new GameEventVariable(0x141, 0, "1", 1000) }));
        Assert.That(ReturnUserBuffNotice.Lines(held.All, values), Is.EqualTo(1), "only the 0x140 event");
    }
}
