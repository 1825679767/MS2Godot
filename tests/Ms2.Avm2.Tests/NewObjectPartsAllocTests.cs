using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The parts a new object takes that hold nothing of its own (GitHub issue #12, a tooltip builds some hundred objects per
/// hover): a class without slots shares the empty slot array, a clip of a layout timeline takes the timeline's shared
/// lists (two new lists per clip were made only to be dropped), and a rest parameter's array is copied once.
/// </summary>
public class NewObjectPartsAllocTests
{
    [Test]
    public void AClassWithoutSlotsSharesTheEmptySlotArray()
    {
        var t = new TraitTable();
        Assert.That(t.NewSlots(), Is.SameAs(Array.Empty<object>()));
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 1000; i++) t.NewSlots(); }), Is.EqualTo(0));
    }

    [Test]
    public void ALayoutTimelineClipTakesOnlyItsTimeline()
    {
        var tl = new JsonObject
        {
            ["frames"] = 3,
            ["labels"] = new JsonArray(new JsonObject { ["frame"] = 1, ["name"] = "over" }),
            ["children"] = new JsonArray(),
        };
        var first = Timeline.From(tl, null);
        var direct = new Timeline();
        Assert.That(direct.Labels, Is.Not.Null.And.Empty, "a timeline made directly starts with its own lists");
        Assert.That(direct.Placements, Is.Not.Null.And.Empty);
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        var next = Timeline.From(tl, null);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
        b0 = GC.GetAllocatedBytesForCurrentThread();
        var bare = Timeline.From(null, null);
        long bareBytes = GC.GetAllocatedBytesForCurrentThread() - b0;
        TestContext.WriteLine($"clip timeline: {bytes} B (one with its own lists {bareBytes} B)");
        Assert.That(next.Labels, Is.SameAs(first.Labels));
        Assert.That(next.Placements, Is.SameAs(first.Placements));
        Assert.That(next.Labels, Is.EqualTo(new[] { (1, "over") }));
        Assert.That(next.Frames, Is.EqualTo(3));
        Assert.That(bare.Frames, Is.EqualTo(1));
        Assert.That(bytes, Is.LessThan(bareBytes), "the shared timeline makes no lists");
    }

    [Test]
    public void ARestArrayHoldsTheArgumentsPastTheParameters()
    {
        var rt = new Runtime();
        var a = AsArray.Of(rt, new object[] { 1, "x", 3.5 }.AsSpan(1));
        Assert.That(a.Items, Is.EqualTo(new object[] { "x", 3.5 }));
        Assert.That(a.Class, Is.SameAs(rt.ArrayClass));
        Assert.That(AsArray.Of(rt, ReadOnlySpan<object>.Empty).Length, Is.EqualTo(0));
    }
}
