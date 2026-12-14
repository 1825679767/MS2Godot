using System.Collections.Generic;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// COptimizer's update switch (<see cref="OptimizerUpdate"/>): IsUpdateEnabled (optimizer.cpp:639-650) = the field's
/// showHitEffect and m_nUpdateOn; AddSuppressor/RemoveSuppressor (:615-637) from CNpc::vfunc_10/vfunc_14
/// (unit_14108e1e0_npcactorandvibrate.cpp:535-537, :614).
/// </summary>
public class OptimizerUpdateTests
{
    [Test]
    public void ClassThreeOrFourBossTurnsTheUpdateOffUntilTheSetEmpties()
    {
        var o = new OptimizerUpdate();
        Assert.That(o.Enabled, Is.True);
        o.BossAdded(1, 5);
        Assert.That(o.Enabled, Is.True, "a class 5 boss only suppresses");
        Assert.That(o.Suppressed, Is.True);
        o.BossAdded(2, 3);
        Assert.That(o.Enabled, Is.False, "class 3");
        o.BossRemoved(2);
        Assert.That(o.Enabled, Is.False, "the class 5 boss is still in the set");
        o.BossRemoved(1);
        Assert.That(o.Enabled, Is.True, "the set is empty");
        Assert.That(o.Suppressed, Is.False);
        o.BossAdded(3, 4);
        Assert.That(o.Enabled, Is.False, "class 4");
        o.BossRemoved(3);
        Assert.That(o.Enabled, Is.True);
    }

    [Test]
    public void RemovalOfAnUnknownKeyKeepsTheSwitch()
    {
        var o = new OptimizerUpdate();
        o.BossRemoved(9);
        Assert.That(o.Enabled, Is.True, "an empty set: RemoveSuppressor does nothing");
        o.BossAdded(1, 3);
        o.BossRemoved(9);
        Assert.That(o.Enabled, Is.False, "another key: the set is not empty");
        o.BossAdded(1, 3);
        o.BossRemoved(1);
        Assert.That(o.Enabled, Is.True, "a set: the same entity twice is one entry");
    }

    /// <summary>SetSuppressed (optimizer.cpp:576) for the players' hide: AddSuppressor calls it when the set was empty,
    /// RemoveSuppressor when it empties (:615, :625); the boss in between and an unknown key call nothing.</summary>
    [Test]
    public void TheFirstBossInAndTheLastOutSetSuppressed()
    {
        var calls = new List<bool>();
        var o = new OptimizerUpdate { SuppressedChanged = calls.Add };
        o.BossRemoved(9);
        o.BossAdded(1, 5);
        o.BossAdded(2, 3);
        o.BossRemoved(9);
        o.BossRemoved(1);
        Assert.That(calls, Is.EqualTo(new[] { true }));
        o.BossRemoved(2);
        o.BossRemoved(2);
        Assert.That(calls, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void FieldShowHitEffectZeroKeepsItOff()
    {
        var o = new OptimizerUpdate { FieldShowHitEffect = false };
        Assert.That(o.Enabled, Is.False);
        o.BossAdded(1, 3); o.BossRemoved(1);
        Assert.That(o.Enabled, Is.False, "m_nUpdateOn back on, m_nUpdateOn2 still off");
    }

    [Test]
    public void EntityKeySeparatesTheSpawnsOfOneObjectId()
    {
        Assert.That(OptimizerUpdate.EntityKey(7, 0), Is.Not.EqualTo(OptimizerUpdate.EntityKey(7, 1)));
        Assert.That(OptimizerUpdate.EntityKey(-1, 0), Is.Not.EqualTo(OptimizerUpdate.EntityKey(0, 1)));
    }
}
