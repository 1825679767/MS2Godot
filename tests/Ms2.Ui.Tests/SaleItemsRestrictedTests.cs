using System;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The SaleItemsRestricted game events (commonfiles/gameevent.cpp:3872-3900) as the set the shop's sell check reads
/// (uishopdialog.cpp:2109-2112).</summary>
public class SaleItemsRestrictedTests
{
    static GameEventMessage Events(byte kind, params SaleItemsRestrictedEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e };

    static GameEventMessage Removed(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    [Test]
    public void AnItemIsRestrictedWhileTheLastEventListsIt()
    {
        var s = new SaleItemsRestricted();
        Assert.That(s.IsRestricted(10), Is.False);
        s.Apply(Events(0, new SaleItemsRestrictedEvent(1, new[] { 0, 10, 11 })));
        Assert.That((s.IsRestricted(10), s.IsRestricted(11), s.IsRestricted(0)), Is.EqualTo((true, true, false)), "id 0 is left out");
        s.Apply(Events(1, new SaleItemsRestrictedEvent(2, Array.Empty<int>())));
        Assert.That(s.IsRestricted(10), Is.True, "an event with no ids changes nothing");
        s.Apply(Events(1, new SaleItemsRestrictedEvent(3, new[] { 12 })));
        Assert.That((s.IsRestricted(10), s.IsRestricted(12)), Is.EqualTo((false, true)), "one set for all events: the later replaces it");
        s.Apply(Events(1, new SaleItemsRestrictedEvent(3, new[] { 13 })));
        Assert.That(s.IsRestricted(13), Is.False, "an id already held is not started again");
        s.Apply(Events(3, new SaleItemsRestrictedEvent(3, new[] { 13 })));
        Assert.That((s.IsRestricted(12), s.IsRestricted(13)), Is.EqualTo((false, true)), "an update ends the old one and starts the new");
        s.Apply(Removed(99));
        Assert.That(s.IsRestricted(13), Is.True);
        s.Apply(Removed(1));
        Assert.That(s.IsRestricted(13), Is.False, "the end of any of them empties the set");
    }

    [Test]
    public void ClearEndsEveryEvent()
    {
        var s = new SaleItemsRestricted();
        s.Apply(Events(0, new SaleItemsRestrictedEvent(1, new[] { 10 })));
        s.Clear();
        Assert.That(s.IsRestricted(10), Is.False);
        s.Apply(Events(0, new SaleItemsRestrictedEvent(1, new[] { 10 })));
        Assert.That(s.IsRestricted(10), Is.True, "cleared ids start again");
    }
}
