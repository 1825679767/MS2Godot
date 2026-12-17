using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The optional meso pickup sum (Experimental meso_pickup_sum): pickups close together add up into one number per picker,
/// the number shown for the earlier part is handed back to be taken away, and a late pickup starts a new sum.
/// </summary>
public class MesoPickupSumTests
{
    static readonly object Me = new(), Other = new();

    [Test]
    public void PickupsWithinTheWindowAddUpAndHandBackTheShownNumber()
    {
        var s = new MesoPickupSum();
        object shownA = new(), shownB = new();
        Assert.That(s.Add(Me, 100, 1000, out var prev, out int gen), Is.EqualTo(100));
        Assert.That(prev, Is.Null, "a first pickup has no number to replace");
        s.SetShown(Me, shownA, 7);
        Assert.That(s.Add(Me, 250, 1500, out prev, out gen), Is.EqualTo(350));
        Assert.That(prev, Is.SameAs(shownA));
        Assert.That(gen, Is.EqualTo(7));
        s.SetShown(Me, shownB, 9);
        // the window runs from the last pickup, so a steady stream keeps one number climbing
        Assert.That(s.Add(Me, 1100, 1500 + MesoPickupSum.WindowMs, out prev, out gen), Is.EqualTo(1450));
        Assert.That(prev, Is.SameAs(shownB));
        Assert.That(gen, Is.EqualTo(9));
    }

    [Test]
    public void APickupAfterTheWindowStartsANewSum()
    {
        var s = new MesoPickupSum();
        s.Add(Me, 100, 0, out _, out _);
        s.SetShown(Me, new object(), 1);
        Assert.That(s.Add(Me, 40, MesoPickupSum.WindowMs + 1, out var prev, out _), Is.EqualTo(40));
        Assert.That(prev, Is.Null, "the earlier number plays out on its own");
    }

    [Test]
    public void APickupWhoseNumberWasNotShownStillAddsUpAndReplacesNothing()
    {
        var s = new MesoPickupSum();
        s.Add(Me, 100, 0, out _, out _);       // not shown (behind the camera, too far, display off): no SetShown
        Assert.That(s.Add(Me, 5, 200, out var prev, out _), Is.EqualTo(105));
        Assert.That(prev, Is.Null);
    }

    [Test]
    public void EachPickerKeepsItsOwnSum()
    {
        var s = new MesoPickupSum();
        s.Add(Me, 100, 0, out _, out _);
        Assert.That(s.Add(Other, 30, 100, out var prev, out _), Is.EqualTo(30));
        Assert.That(prev, Is.Null);
        Assert.That(s.Add(Me, 1, 200, out _, out _), Is.EqualTo(101));
        Assert.That(s.Count, Is.EqualTo(2));
        s.Remove(Other);
        Assert.That(s.Count, Is.EqualTo(1));
        Assert.That(s.Add(Other, 2, 300, out _, out _), Is.EqualTo(2), "a picker that left starts again");
    }

    [Test]
    public void AClockThatWentBackStartsANewSum()
    {
        var s = new MesoPickupSum();
        s.Add(Me, 100, 5000, out _, out _);
        s.SetShown(Me, new object(), 1);
        Assert.That(s.Add(Me, 7, 10, out var prev, out _), Is.EqualTo(7));
        Assert.That(prev, Is.Null);
    }

    [Test]
    public void TheSumStopsAtTheLargestGainNumberAndIgnoresANegativePickup()
    {
        var s = new MesoPickupSum();
        s.Add(Me, int.MaxValue - 5, 0, out _, out _);
        Assert.That(s.Add(Me, 100, 10, out _, out _), Is.EqualTo(int.MaxValue));
        var t = new MesoPickupSum();
        t.Add(Me, 50, 0, out _, out _);
        Assert.That(t.Add(Me, -20, 10, out _, out _), Is.EqualTo(50));
    }

    [Test]
    public void ClearEndsEverySumAndKeepsTheLastTime()
    {
        var s = new MesoPickupSum();
        s.Add(Me, 100, 0, out _, out _);
        s.Add(Other, 100, 400, out _, out _);
        Assert.That(s.LastAt, Is.EqualTo(400));
        s.Clear();
        Assert.That(s.Count, Is.EqualTo(0));
        Assert.That(s.Add(Me, 3, 500, out var prev, out _), Is.EqualTo(3));
        Assert.That(prev, Is.Null);
    }

    /// <summary>Warm (the run back from the free stack, Add and SetShown run once), a pickup of a known picker allocates
    /// nothing; the loop runs fully optimised and the least of up to five passes counts, as Release tiering and OSR may
    /// allocate once in the first pass.</summary>
    [Test]
    public void APickupOfAKnownPickerAllocatesNothing()
    {
        var s = new MesoPickupSum();
        object shown = new();
        s.Add(Me, 1, 0, out _, out _);
        s.Clear();
        s.Add(Me, 1, 0, out _, out _);         // the run comes back from the free stack
        double t = 0;
        MeasureKnownPicker(s, shown, ref t, 64);
        long least = long.MaxValue;
        for (int pass = 0; pass < 5 && least > 0; pass++) least = System.Math.Min(least, MeasureKnownPicker(s, shown, ref t, 1000));
        Assert.That(least, Is.EqualTo(0));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    static long MeasureKnownPicker(MesoPickupSum s, object shown, ref double t, int count)
    {
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++) { s.Add(Me, 1, t += 10, out _, out _); s.SetShown(Me, shown, i); }
        return System.GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>A picker whose last pickup is older than the window lets go of its run while others still pick up: a
    /// player who left in a steady loot stream is not kept until the next lull.</summary>
    [Test]
    public void PruneLetsGoOfPickersPastTheWindowOnly()
    {
        var s = new MesoPickupSum();
        object a = new(), b = new(), c = new();
        s.Add(a, 10, 0, out _, out _);
        s.Add(b, 10, 500, out _, out _);
        s.Add(c, 10, 1000, out _, out _);
        s.PruneExpired(MesoPickupSum.WindowMs);
        Assert.That(s.Count, Is.EqualTo(3), "a run at the window's edge stays");
        s.PruneExpired(MesoPickupSum.WindowMs + 300);
        Assert.That(s.Count, Is.EqualTo(2), "a's run is past the window");
        Assert.That(s.Add(b, 5, MesoPickupSum.WindowMs + 300, out _, out _), Is.EqualTo(15), "b still adds up");
        Assert.That(s.Add(a, 5, MesoPickupSum.WindowMs + 300, out var prev, out _), Is.EqualTo(5), "a starts again");
        Assert.That(prev, Is.Null);
        s.PruneExpired(10_000);
        Assert.That(s.Count, Is.EqualTo(0));
    }

    /// <summary>A prune that lets go of runs and one that finds nothing to let go allocate nothing.</summary>
    [Test]
    public void PruneAllocatesNothing()
    {
        var s = new MesoPickupSum();
        object a = new(), b = new();
        double t = 0;
        MeasurePrune(s, a, b, ref t, 64);
        long least = long.MaxValue;
        for (int pass = 0; pass < 5 && least > 0; pass++) least = System.Math.Min(least, MeasurePrune(s, a, b, ref t, 500));
        Assert.That(least, Is.EqualTo(0));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    static long MeasurePrune(MesoPickupSum s, object a, object b, ref double t, int count)
    {
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++)
        {
            s.Add(a, 1, t, out _, out _);
            s.Add(b, 1, t + MesoPickupSum.WindowMs, out _, out _);
            s.PruneExpired(t + MesoPickupSum.WindowMs);         // nothing past the window
            s.PruneExpired(t + MesoPickupSum.WindowMs + 1);     // a goes back to the free stack
            t += 3 * MesoPickupSum.WindowMs;
        }
        return System.GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
