using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The map load of the whole-data sweeps tells a map the data lacks from one the reader failed on once.</summary>
public class SweepMapTests
{
    [Test]
    public void AMapThatFailsOnceIsNamedAndOneThatAlwaysFailsIsLeftOut()
    {
        int calls = 0;
        var named = Assert.Throws<AssertionException>(() => SweepMap.Try("a_map", () => calls++ == 0 ? throw new IOException("cut off") : new FieldMap(), out _));
        Assert.That(named.Message, Does.Contain("a_map").And.Contain("cut off"));
        Assert.That(SweepMap.Try("b_map", () => throw new IOException("gone"), out var none), Is.False);
        Assert.That(none, Is.Null);
        Assert.That(SweepMap.Try("c_map", () => new FieldMap(), out var map), Is.True);
        Assert.That(map, Is.Not.Null);
    }
}
