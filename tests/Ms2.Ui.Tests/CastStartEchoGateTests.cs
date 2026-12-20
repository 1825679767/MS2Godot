using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The once-per-cast insert of the no-sequence cast-start effect for a server that sends each SkillUse twice.</summary>
public class CastStartEchoGateTests
{
    [Test]
    public void TheFirstEchoInsertsAndItsRepeatDoesNot()
    {
        var gate = new CastStartEchoGate();
        Assert.That(gate.Take(7, 0, false), Is.True);
        Assert.That(gate.Take(7, 0, false), Is.False);
    }

    [Test]
    public void ANewCastIdOrAnotherMotionInserts()
    {
        var gate = new CastStartEchoGate();
        Assert.That(gate.Take(7, 0, false), Is.True);
        Assert.That(gate.Take(7, 1, false), Is.True);
        Assert.That(gate.Take(8, 1, false), Is.True);
        Assert.That(gate.Take(8, 1, false), Is.False);
    }

    [Test]
    public void ASyncAlwaysInsertsAndKeepsTheKey()
    {
        var gate = new CastStartEchoGate();
        Assert.That(gate.Take(7, 0, true), Is.True);
        Assert.That(gate.Take(7, 0, false), Is.True, "a sync stores nothing: the first echo of that id still inserts");
        Assert.That(gate.Take(7, 0, true), Is.True);
        Assert.That(gate.Take(7, 0, false), Is.False, "the sync did not clear the key the echo stored");
    }

    [Test]
    public void TwoCastsInARowEachInsertOnceWhenEveryEchoComesTwice()
    {
        var gate = new CastStartEchoGate();
        int inserted = 0;
        foreach (long id in new long[] { 1, 1, 2, 2, 3, 3 }) if (gate.Take(id, 0, false)) inserted++;
        Assert.That(inserted, Is.EqualTo(3));
    }
}
