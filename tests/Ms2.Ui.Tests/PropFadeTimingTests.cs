using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The camera fade's timing (PropFadeTiming): the original's 300 ms test and 300 ms fades kept when the quick fade
/// is off, and the quick fade's sooner test while the view moves, shorter fades and turns without a jump, at any frame rate.</summary>
public class PropFadeTimingTests
{
    const float Floor = 0.3f;
    static readonly int[] Rates = { 30, 60, 144, 400 };

    /// <summary>The fade's tick as world/FieldFade runs it: frames of 1000/fps ms; the view moves from <paramref name="moveFrom"/>
    /// ms on; the prop comes between the camera and the feet at <paramref name="hitAt"/> ms. Gives the clock of the first test
    /// that sees it.</summary>
    static double FirstTestAfter(bool quick, int fps, double hitAt, double moveFrom)
    {
        double frame = 1000.0 / fps, last = double.NegativeInfinity;
        for (double now = 0; now < 5000; now += frame)
        {
            bool moved = now >= moveFrom;
            if (!PropFadeTiming.TestDue(quick, now, last, moved)) continue;
            last = now;
            if (now >= hitAt) return now;
        }
        return double.NaN;
    }

    [Test]
    public void OriginalTestsEvery300MsMovingOrNot()
    {
        Assert.That(PropFadeTiming.TestDue(false, 299.9, 0, moved: true), Is.False);
        Assert.That(PropFadeTiming.TestDue(false, 300, 0, moved: false), Is.True);
        Assert.That(PropFadeTiming.OutMs(false), Is.EqualTo(300));
        Assert.That(PropFadeTiming.InMs(false), Is.EqualTo(300));
        Assert.That(PropFadeTiming.UpperRay(false, 450), Is.EqualTo(100f), "the original's upper ray ignores the mount");
    }

    [Test]
    public void QuickTestsNoMoreOftenThanTheOriginalWhileStill()
    {
        Assert.That(PropFadeTiming.TestDue(true, 200, 0, moved: false), Is.False);
        Assert.That(PropFadeTiming.TestDue(true, 300, 0, moved: false), Is.True);
        Assert.That(PropFadeTiming.TestDue(true, 79.9, 0, moved: true), Is.False);
        Assert.That(PropFadeTiming.TestDue(true, 80, 0, moved: true), Is.True);
    }

    [Test]
    public void MovedIsPastTwoUnitsOrHalfADegree()
    {
        Assert.That(PropFadeTiming.Moved(3.9f, 3.9f, 1f), Is.False);
        Assert.That(PropFadeTiming.Moved(4.1f, 0, 1f), Is.True);
        Assert.That(PropFadeTiming.Moved(0, 4.1f, 1f), Is.True);
        Assert.That(PropFadeTiming.Moved(0, 0, MathF.Cos(0.3f * MathF.PI / 180)), Is.False);
        Assert.That(PropFadeTiming.Moved(0, 0, MathF.Cos(0.7f * MathF.PI / 180)), Is.True);
    }

    /// <summary>Walking behind a prop: the first test that sees it comes at most 80 ms (plus one frame) after it is in the way
    /// with the quick fade, against up to 300 ms with the original, at 30, 60, 144 and 400 fps; the prop is at its floor
    /// 150 ms later instead of 300.</summary>
    [Test]
    public void QuickSeesAPropSoonerAtEveryFrameRate()
    {
        foreach (int fps in Rates)
        {
            double frame = 1000.0 / fps;
            double worstQuick = 0, worstOrig = 0;
            for (double hitAt = 1000; hitAt < 1400; hitAt += 7)
            {
                worstQuick = Math.Max(worstQuick, FirstTestAfter(true, fps, hitAt, 0) - hitAt);
                worstOrig = Math.Max(worstOrig, FirstTestAfter(false, fps, hitAt, 0) - hitAt);
            }
            Assert.That(worstQuick, Is.LessThanOrEqualTo(PropFadeTiming.QuickTestMs + frame), $"{fps} fps quick");
            Assert.That(worstOrig, Is.GreaterThan(PropFadeTiming.TestMs - 2 * frame - 7), $"{fps} fps original");
            Assert.That(worstQuick + PropFadeTiming.OutMs(true), Is.LessThan(worstOrig + PropFadeTiming.OutMs(false) - 300), $"{fps} fps see-through");
        }
    }

    /// <summary>The alpha at a time is the same at every frame rate: it reads the clock, not the frame count.</summary>
    [Test]
    public void AlphaFollowsTheClockNotTheFrames()
    {
        foreach (int fps in Rates)
        {
            double frame = 1000.0 / fps;
            float at75 = 0;
            for (double now = 0; now <= 75 + 1e-9; now += frame)
                at75 = PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(now, PropFadeTiming.QuickOutMs), Floor);
            double sampled = Math.Floor(75 / frame + 1e-9) * frame;
            Assert.That(at75, Is.EqualTo(1f - (float)(sampled / 150)).Within(1e-5f), $"{fps} fps");
        }
        Assert.That(PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(75, 150), Floor), Is.EqualTo(0.5f).Within(1e-6f));
        Assert.That(PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(140, 150), Floor), Is.EqualTo(Floor), "held at the floor");
        Assert.That(PropFadeTiming.InAlpha(PropFadeTiming.Ratio(0, 250), Floor), Is.EqualTo(Floor));
    }

    /// <summary>A turn either way goes on from the alpha shown: half way out, back in starts at that alpha, not at the floor
    /// (the original's restarted timer drops it to the floor), and half way in, out again starts at that alpha.</summary>
    [Test]
    public void QuickTurnsHaveNoJump()
    {
        float halfOut = PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(50, 150), Floor);   // 0.667
        double inStart = PropFadeTiming.StartIn(1000, halfOut, PropFadeTiming.QuickInMs);
        Assert.That(PropFadeTiming.InAlpha(PropFadeTiming.Ratio(1000 - inStart, PropFadeTiming.QuickInMs), Floor), Is.EqualTo(halfOut).Within(1e-5f));
        // the original's fade-in restarts at 0 and shows the floor
        Assert.That(PropFadeTiming.InAlpha(PropFadeTiming.Ratio(0, PropFadeTiming.FadeMs), Floor), Is.EqualTo(Floor));

        float halfIn = 0.65f;
        double outStart = PropFadeTiming.StartOut(2000, halfIn, PropFadeTiming.QuickOutMs);
        Assert.That(PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(2000 - outStart, PropFadeTiming.QuickOutMs), Floor), Is.EqualTo(halfIn).Within(1e-5f));
        // and it goes on down: 10 ms later it is lower
        Assert.That(PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(2010 - outStart, PropFadeTiming.QuickOutMs), Floor), Is.LessThan(halfIn));
    }

    [Test]
    public void UpperRayReachesUpATallMount()
    {
        Assert.That(PropFadeTiming.UpperRay(true, 0), Is.EqualTo(100f));
        Assert.That(PropFadeTiming.UpperRay(true, 100), Is.EqualTo(100f));
        Assert.That(PropFadeTiming.UpperRay(true, 450), Is.EqualTo(337.5f));
    }

    [TestCase(0f)]
    [TestCase(0.0001f)]
    [TestCase(0.3f)]
    [TestCase(0.7f)]
    public void AFadeOutEndsAtItsObjectsOwnFloor(float floor)
    {
        // between two frames the time runs over: the value drawn last was above the floor, the end sets the floor itself
        float last = PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(0.2 * PropFadeTiming.OutMs(true), PropFadeTiming.OutMs(true)), floor);
        Assert.That(last, Is.GreaterThan(floor));
        Assert.That(PropFadeTiming.EndOut(last, floor), Is.True);
        Assert.That(PropFadeTiming.EndOut(floor, floor), Is.False);   // and once there it is not set again
        // nothing is left to draw of an object at 0 or 0.0001; every other strength of the maps is seen
        Assert.That(PropFadeTiming.Drawn(floor), Is.EqualTo(floor > 0.001f));
    }

    [Test]
    public void ATickAllocatesNothing()
    {
        double sink = 0;
        for (int i = 0; i < 100; i++) sink += Step(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) sink += Step(i);
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(alloc, Is.Zero);
        Assert.That(sink, Is.Not.NaN);

        static double Step(int i)
        {
            bool due = PropFadeTiming.TestDue(true, i * 16.7, i * 16.7 - 90, PropFadeTiming.Moved(i, 0, 1f));
            float a = PropFadeTiming.OutAlpha(PropFadeTiming.Ratio(i % 200, PropFadeTiming.OutMs(true)), Floor);
            return (due ? 1 : 0) + a + PropFadeTiming.StartIn(i, a, PropFadeTiming.InMs(true)) + PropFadeTiming.UpperRay(true, i);
        }
    }
}
