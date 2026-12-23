using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The packets of a new channel that wait for the own character, or for the field that is loaded when it is late.</summary>
public class ChannelEntryHoldTests {
    static RawPacket P(ushort op) => new(op, []);
    const ushort Cubes = 90, OwnPc = 7, Move = 8;

    static void Come(ChannelEntryHold h, params ushort[] ops) {
        foreach (ushort op in ops) h.Keep(P(op), op == OwnPc, op == Move, op == Cubes);
    }

    static ushort[] Take(ChannelEntryHold h) {
        var ops = new List<ushort>();
        while (h.TryTake(out var p)) ops.Add(p.Opcode);
        return ops.ToArray();
    }

    [Test] public void NothingWaitsWithoutAnAnsweredEntryOnAKeptField() {
        var h = new ChannelEntryHold();
        h.Loaded(); h.Ended();
        Assert.That((h.Holds, h.Due), Is.EqualTo((false, false)), "every other field load");
    }

    [Test] public void ThePacketsWaitForTheOwnPcAndComeInOrder() {
        var h = new ChannelEntryHold();
        h.Answered();
        Come(h, 1, Cubes, 2);
        Assert.That((h.Holds, h.Due, Take(h).Length), Is.EqualTo((true, false, 0)));
        Come(h, OwnPc);
        Assert.That((h.Holds, h.Due), Is.EqualTo((false, true)));
        Assert.That(Take(h), Is.EqualTo(new ushort[] { 1, Cubes, 2, OwnPc }));
        Assert.That((h.Holds, h.Due), Is.EqualTo((false, false)), "over");
    }

    [Test] public void ALateOwnPcWaitsForTheLoadedFieldWithEverythingAroundIt() {
        var h = new ChannelEntryHold();
        h.Answered();
        Come(h, 1, Cubes, 2);
        h.Loads(p => p.Opcode == Cubes);
        Come(h, OwnPc, Cubes, 3);
        Assert.That((h.Holds, h.Due), Is.EqualTo((true, false)), "the field still loads");
        h.Loaded();
        Assert.That(Take(h), Is.EqualTo(new ushort[] { 1, 2, OwnPc, 3 }), "the loaded field asks for the cubes itself");
    }

    [Test] public void AnEntryNobodyAnsweredWaitsForTheLoadedFieldToo() {
        var h = new ChannelEntryHold();
        h.Loads(p => p.Opcode == Cubes);
        Come(h, Cubes, 4);
        h.Loaded();
        Assert.That(Take(h), Is.EqualTo(new ushort[] { 4 }));
    }

    [Test] public void AMoveOrTheConnectionsEndWaitsForNothing() {
        var h = new ChannelEntryHold();
        h.Answered(); Come(h, 1, Move);
        Assert.That(Take(h), Is.EqualTo(new ushort[] { 1, Move }));
        h.Loads(_ => false); Come(h, OwnPc, Move);
        Assert.That(Take(h), Is.EqualTo(new ushort[] { OwnPc, Move }));
        h.Answered(); Come(h, 1); h.Ended();
        Assert.That(Take(h), Is.EqualTo(new ushort[] { 1 }));
        h.Answered(); Come(h, 1); h.Clear();
        Assert.That((h.Holds, h.Due, h.Count), Is.EqualTo((false, false, 0)));
    }
}
