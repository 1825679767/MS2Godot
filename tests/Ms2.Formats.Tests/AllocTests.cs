using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The allocation guards' measurement (tests/Shared/Alloc.cs) itself: a per-call allocation shows however the
/// windows fall, a one-time allocation in one window does not.</summary>
public class AllocTests
{
    static object sink;

    [Test]
    public void APerCallAllocationShowsInTheLeastWindow()
    {
        long least = Alloc.Least(() => { for (int i = 0; i < 1000; i++) sink = new byte[1]; });
        Assert.That(least, Is.GreaterThanOrEqualTo(1000 * 25), "1000 one-byte arrays");
    }

    [Test]
    public void AOneTimeAllocationInOneWindowDoesNot()
    {
        bool done = false;
        long least = Alloc.Least(() => { if (!done) { done = true; sink = new byte[4096]; } });
        Assert.That(least, Is.Zero);
    }

    [Test]
    public void OneTimeAllocationsInTwoWindowsDoNot()
    {
        int window = 0;
        Assert.That(Alloc.Least(() => { if (++window <= 2) sink = new byte[4096]; }), Is.Zero);
    }

    [Test]
    public void AListThatGrowsShows()
    {
        var list = new System.Collections.Generic.List<int>();
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 1000; i++) list.Add(i); }), Is.GreaterThan(4000));
    }

    [Test]
    public void APerCallAllocationShowsInEveryPart()
    {
        int parts = 0;
        long least = Alloc.LeastOfParts(5, k => { parts++; for (int i = 0; i < 200; i++) sink = new object(); });
        Assert.That((parts, least >= 200 * 24), Is.EqualTo((5, true)), $"{least} B");
    }

    [Test]
    public void AOneTimeAllocationInOnePartDoesNot()
    {
        long least = Alloc.LeastOfParts(5, k => { if (k == 2) sink = new byte[4096]; });
        Assert.That(least, Is.Zero);
    }
}
