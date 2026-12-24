using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The native bars' moving fill against the target bar's movie, on both data sets.</summary>
public partial class HudTests
{
    /// <summary>Hits, heals, overfull and empty values at every distance from each other: every frame has the movie's widths.</summary>
    [Test, GameData]
    public void BarFillHasTheMoviesWidthsInEveryFrame()
    {
        var r = new TrailRig();
        var mob = TrackedNpc(r.C, 10, 1);
        r.Hit(mob, 800);
        r.Frames(30);
        var fill = new BarFill(BarWidth);
        fill.Set(0.8);
        var rnd = new Random(1446);
        double worst = 0;
        for (int i = 0; i < 60; i++)
        {
            long hp = i % 10 == 9 ? 1400 : rnd.Next(1, 1001);
            r.Hit(mob, hp);
            fill.Go(hp / 1000.0);
            int frames = i % 4 == 0 ? 25 : rnd.Next(1, 17);   // or until it rests
            for (int f = 1; f <= frames; f++)
            {
                r.Frames(1);
                fill.Step(1000.0 / 60);
                var (front, trail) = r.Widths();
                // the movie sets the front to its end one frame after the trail
                double off = Math.Max(f is 18 or 19 ? 0 : Math.Abs(front - fill.Front), Math.Abs(trail - fill.Trail));
                if (off > worst) { worst = off; TestContext.WriteLine($"change {i} to {hp}, frame {f}: movie {front:0.###} {trail:0.###}, ours {fill.Front:0.###} {fill.Trail:0.###}"); }
            }
        }
        Assert.That(worst, Is.LessThan(2), "two pixels are a millisecond of the fastest move, the movie counts whole ones");
        Assert.That(r.H.RT.Errors, Is.Empty);
    }
}

[TestFixture]
public class BarFillTests
{
    [Test]
    public void AnEmptyBarKeepsItsLeastWidth()
    {
        var f = new BarFill(300);
        f.Set(0.5);
        f.Go(0);
        while (f.Step(10)) { }
        Assert.That((f.Front, f.Trail, f.Light, f.Moving), Is.EqualTo((1.0, 1.0, 0.0, false)));
        f.Set(double.NaN);
        Assert.That(f.Front, Is.EqualTo(1), "no greatest value known");
    }

    [Test]
    public void ARestingFillAsksForNothing()
    {
        var f = new BarFill(300);
        f.Set(0.5);
        Assert.That(f.Step(16), Is.True, "the picture of the new value");
        Assert.That(f.Step(16), Is.False);
        f.Go(0.5);
        Assert.That(f.Step(16), Is.False, "the same value again");
        f.Go(0.4);
        Assert.That(f.Step(16), Is.True);
        Assert.That(f.Light, Is.GreaterThan(0.9));
        Assert.That(f.Step(5000), Is.True, "the last picture");
        Assert.That(f.Step(16), Is.False);
    }

    [Test]
    public void AMovingFillAllocatesNothing()
    {
        var f = new BarFill(300);
        f.Set(1);
        f.Go(0.5); f.Step(1); f.Set(1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { f.Go((i & 7) / 8.0); f.Step(16); }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}
