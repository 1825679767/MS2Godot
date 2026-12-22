using Ms2.Net.Packets;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A lift the server adds (mode 3) has no entity, and mode 4 destroys a lift through its entity: WorldService's
/// DestroyLiftByName (worldservice_1.cpp:4451-4456) ends in DestroyEntity(0), which does nothing (mainsystem.cpp:432-439).
/// The state changes of a field lift are FieldObjectStatesTests' and LiftableRecordedTests'.
/// </summary>
public class RcLiftStateTests
{
    [Test]
    public void ModeFourLeavesALiftWithoutAnEntity()
    {
        var lifts = new LiftableObjects();
        var removed = new List<string>();
        lifts.Removed = removed.Add;
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeAdd,
            new[] { new LiftableEntry("lift_a", false, 30001, 0, "qa", "qb", "qc", "qd", false) }));
        Assert.That(lifts.Count, Is.EqualTo(1));
        Assert.That(lifts.Find("lift_a").HasEntity, Is.False, "a mode-3 lift has no entity");
        lifts.Apply(new LiftableUpdate(LiftableUpdate.ModeRemove, Array.Empty<LiftableEntry>(), "lift_a"));
        Assert.That(lifts.Find("lift_a"), Is.Not.Null, "the record stays");
        Assert.That(removed, Is.Empty);
    }
}
