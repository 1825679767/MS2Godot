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

    [Test]
    public void APickupOfAKnownPickerAllocatesNothing()
    {
        var s = new MesoPickupSum();
        object shown = new();
        s.Add(Me, 1, 0, out _, out _);
        s.Clear();
        s.Add(Me, 1, 0, out _, out _);         // the run comes back from the free stack
        double t = 0;
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            s.Add(Me, 1, t += 10, out _, out _);
            s.SetShown(Me, shown, i);
        }
        Assert.That(System.GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
    }
}
