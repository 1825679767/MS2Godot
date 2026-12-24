using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The idle frame cap (<see cref="IdleFrameCap"/>): it comes after the chosen minutes with no input and nothing going
/// on, leaves with the first input, and never raises a cap.</summary>
public class IdleFrameCapTests
{
    const long Minute = 60_000;

    [Test]
    public void ItComesAfterTheMinutesAndLeavesWithTheFirstInput()
    {
        var cap = new IdleFrameCap(0);
        Assert.That(cap.Check(5 * Minute - 1, 5, false), Is.False);
        Assert.That(cap.Check(5 * Minute, 5, false), Is.True);
        Assert.That(cap.Idle, Is.True);
        Assert.That(cap.Check(6 * Minute, 5, false), Is.False, "no change");
        Assert.That(cap.Wake(6 * Minute), Is.True);
        Assert.That(cap.Idle, Is.False);
        Assert.That(cap.Check(11 * Minute - 1, 5, false), Is.False, "the wait starts over");
        Assert.That(cap.Check(11 * Minute, 5, false), Is.True);
    }

    [Test]
    public void SomethingGoingOnLiftsItAndStartsTheWaitOver()
    {
        var cap = new IdleFrameCap(0);
        Assert.That(cap.Check(20 * Minute, 5, true), Is.False);
        Assert.That(cap.Check(21 * Minute, 5, false), Is.False);
        Assert.That(cap.Check(25 * Minute, 5, false), Is.True);
        Assert.That(cap.Check(26 * Minute, 5, true), Is.True, "a fight starts");
        Assert.That(cap.Idle, Is.False);
    }

    [Test]
    public void OffNeverComesAndLiftsOneInForce()
    {
        var cap = new IdleFrameCap(0);
        Assert.That(cap.Check(600 * Minute, 0, false), Is.False);
        Assert.That(cap.Check(605 * Minute, 5, false), Is.True);
        Assert.That(cap.Check(606 * Minute, 0, false), Is.True);
        Assert.That(cap.Idle, Is.False);
    }

    [Test]
    public void ASlowRideIsAMoveToo()
    {
        var cap = new IdleFrameCap(0);
        cap.Moved(100, 20, 0);
        Assert.That(cap.Moved(100, 20, 0.4), Is.False);
        int moves = 0;
        for (int s = 1; s <= 60; s++) if (cap.Moved(100 + 0.2 * s, 20, 0)) moves++;   // 0.2 m a second for a minute
        Assert.That(moves, Is.EqualTo(20));
        for (int s = 0; s < 60; s++) Assert.That(cap.Moved(112 + 0.3 * (s % 2), 20, 0), Is.False, "swaying in one place");
    }

    [TestCase(0, false, true, 15)]
    [TestCase(144, false, true, 15)]
    [TestCase(10, false, true, 10)]
    [TestCase(0, true, false, 15)]
    public void ItNeverRaisesACap(int fg, bool bgOn, bool focused, int want) =>
        Assert.That(FrameLimiter.EffectiveMaxFps(fg, bgOn, 30, focused, false, null, idle: true), Is.EqualTo(want));

    [Test]
    public void ALowerBackgroundCapStays() =>
        Assert.That(FrameLimiter.EffectiveMaxFps(0, true, 10, false, false, null, idle: true), Is.EqualTo(10));

    [Test]
    public void ABenchmarkCapWins() => Assert.That(FrameLimiter.EffectiveMaxFps(60, false, 30, true, false, 0, idle: true), Is.EqualTo(0));

    [TestCase("off", 0, true)]
    [TestCase("5", 5, true)]
    [TestCase("10", 10, true)]
    [TestCase("7", 0, false)]
    [TestCase("x", 0, false)]
    public void TheStoredTextIsRead(string text, int minutes, bool known)
    {
        Assert.That(IdleFrameCap.Parse(text, out bool k), Is.EqualTo(minutes));
        Assert.That(k, Is.EqualTo(known));
    }
}
