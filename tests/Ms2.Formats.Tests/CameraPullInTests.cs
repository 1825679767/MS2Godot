using System;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The smooth camera collision option's arm (CameraPullIn): pulled in front of an obstacle, never past it, back once clear.</summary>
public class CameraPullInTests
{
    const float Full = 700f;

    /// <summary>The arm after <paramref name="seconds"/> at <paramref name="fps"/> against a wall that leaves <paramref name="rest"/>
    /// in front of it and <paramref name="clear"/> to it.</summary>
    static float After(ref CameraPullIn p, int fps, float seconds, float full, float rest, float clear)
    {
        float arm = full;
        int frames = (int)MathF.Round(seconds * fps);
        for (int i = 0; i < frames; i++) arm = p.Step(full, rest, clear, 1f / fps);
        return arm;
    }

    [Test]
    public void NothingInTheWayKeepsTheFullArm()
    {
        var p = new CameraPullIn();
        Assert.That(p.Step(Full, float.MaxValue, float.MaxValue, 1f / 60), Is.EqualTo(Full));
        Assert.That(p.Held, Is.False);
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void AWallPullsTheArmInFastAndNeverPastIt(int fps)
    {
        var p = new CameraPullIn();
        float first = p.Step(Full, 300f, 310f, 1f / fps);
        Assert.That(first, Is.LessThanOrEqualTo(310f), "the first frame already ends in front of the wall");
        float arm = After(ref p, fps, 0.25f, Full, 300f, 310f);
        Assert.That(arm, Is.EqualTo(300f).Within(0.2f), "rests in front of the wall within 5 time constants");
        Assert.That(p.Held, Is.True);
    }

    [TestCase(30), TestCase(60), TestCase(144), TestCase(400)]
    public void TheReturnTakesTheSameTimeAtAnyFrameRate(int fps)
    {
        var p = new CameraPullIn();
        After(ref p, fps, 1f, Full, 300f, 310f);
        float arm = After(ref p, fps, 0.5f, Full, float.MaxValue, float.MaxValue);
        // 1 - e^-2 of the way back after two time constants
        float want = Full - (Full - 300f) * MathF.Exp(-2f);
        Assert.That(arm, Is.EqualTo(want).Within(0.5f));
        Assert.That(After(ref p, fps, 2f, Full, float.MaxValue, float.MaxValue), Is.EqualTo(Full), "back at the full arm");
        Assert.That(p.Held, Is.False, "settled: the shown eye is the eased one again");
    }

    [Test]
    public void TheReturnNeverJumpsOut()
    {
        var p = new CameraPullIn();
        After(ref p, 60, 1f, Full, 300f, 310f);
        float last = 300f;
        for (int i = 0; i < 240; i++)
        {
            float arm = p.Step(Full, float.MaxValue, float.MaxValue, 1f / 60);
            Assert.That(arm - last, Is.LessThan(30f), $"frame {i}: a step of {arm - last}");
            last = arm;
        }
    }

    [Test]
    public void AZoomInWhilePulledShortensAtOnce()
    {
        var p = new CameraPullIn();
        After(ref p, 60, 1f, Full, 300f, 310f);
        Assert.That(p.Step(200f, 300f, 310f, 1f / 60), Is.EqualTo(200f));
    }

    [Test]
    public void AWallThatComesNearerCapsTheArmAtOnce()
    {
        var p = new CameraPullIn();
        After(ref p, 60, 1f, Full, 300f, 310f);
        Assert.That(p.Step(Full, 100f, 110f, 1f / 60), Is.LessThanOrEqualTo(110f));
    }

    [Test]
    public void ResetStartsFromTheFullArm()
    {
        var p = new CameraPullIn();
        After(ref p, 60, 1f, Full, 300f, 310f);
        p.Reset();
        Assert.That(p.Held, Is.False);
        Assert.That(p.Step(Full, float.MaxValue, float.MaxValue, 1f / 60), Is.EqualTo(Full));
    }

    [Test]
    public void AStepAllocatesNothing()
    {
        var p = new CameraPullIn();
        long Run()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) p.Step(Full, i % 200 < 100 ? 300f : float.MaxValue, 310f + i % 3, 1f / 60);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.EqualTo(0), "the least of up to 5 windows");
    }
}
