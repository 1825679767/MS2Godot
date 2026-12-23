using System.Runtime.CompilerServices;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What <see cref="TestData"/> keeps: a test that opens its own pack set gives it back, and its movies with it, before its fixture ends.</summary>
[DataFixture]
public class TestDataTests
{
    [Test, GameData]
    public void APackSetATestOpensForItselfGoesWithItsMoviesOnceTheTestDropsIt()
    {
        var (packs, source) = Open();
        for (int i = 0; i < 5 && (packs.IsAlive || source.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Assert.That(packs.IsAlive, Is.False, "the pack set");
        Assert.That(source.IsAlive, Is.False, "its movies");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Packs, WeakReference Source) Open()
    {
        var packs = new PackSet(DataSets.Dir());
        var src = TestData.Movies(packs);
        Assert.That(TestData.Movies(packs), Is.SameAs(src), "one source per fixture and pack set");
        Assert.That(src.Movie("uicutscenemovie"), Is.Not.Null);
        return (new WeakReference(packs), new WeakReference(src));
    }

    [Test, GameData]
    public void PerFixtureMakesOneForTheRunningFixture()
    {
        int made = 0;
        object Get() => TestData.PerFixture(typeof(TestDataTests), () => { made++; return new object(); });
        Assert.That(Get(), Is.SameAs(Get()));
        Assert.That(made, Is.EqualTo(1));
    }
}
