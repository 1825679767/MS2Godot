using Ms2.Formats.Model;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>Which of the two things a mesh record's second byte means: the original's animation flag
/// (TriggerObjectMesh::vfunc_2, triggeractioncli.cpp:643-686) or the map's MinimapInVisible.</summary>
public class TriggerMeshFlagsTests
{
    [Test]
    public void TheMapsOwnValueNeverStopsAMesh()
    {
        var f = new TriggerMeshFlags();
        Assert.That(f.Heard(true, 1), Is.False);
        Assert.That(f.Heard(false, 0), Is.False);
        Assert.That(f.Animates, Is.False);
    }

    [TestCase(true, 0)]    // a mesh the map marks, not animated yet
    [TestCase(false, 1)]   // a mesh the script animated
    public void ARecordThatDiffersShowsTheAnimationFlag(bool mapValue, byte flag)
    {
        var f = new TriggerMeshFlags();
        f.Heard(true, 1);
        Assert.That(f.Heard(mapValue, flag), Is.True);
        Assert.That(f.Animates, Is.True);
        Assert.That(f.Heard(mapValue, flag), Is.False, "told once");
        f.Heard(true, 1);
        Assert.That(f.Animates, Is.True, "a later equal value does not take it back");
        f.Clear();
        Assert.That(f.Animates, Is.False);
    }

    [Test]
    public void AClampedControllerStandsAtItsFirstValueAtTimeZero()
    {
        var c = new FloatAnim { Start = 1f, Stop = 3f, KeyType = 1, Times = [1f, 3f], Values = [0.25f, 0.75f] };
        Assert.That(c.ClampedAt(0f), Is.EqualTo(0.25f));
        Assert.That(c.ClampedAt(2f), Is.EqualTo(0.5f).Within(1e-6f));
        Assert.That(c.ClampedAt(99f), Is.EqualTo(0.75f));
    }
}
