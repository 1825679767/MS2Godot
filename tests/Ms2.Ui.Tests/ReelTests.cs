using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class ReelTests
{
    const double Tick = 1000 / Reel.Fps;

    [Test]
    public void AReelRunsAFrameATickAndStandsAtItsEnd()
    {
        var r = new Reel(3);
        Assert.That((r.Frame, r.Moving, r.Step(1000)), Is.EqualTo((3, false, false)));
        r.Play(16, 19);
        var seen = new List<int> { r.Frame };
        for (int i = 0; i < 5; i++) { r.Step(Tick); seen.Add(r.Frame); }
        Assert.That(seen, Is.EqualTo(new[] { 16, 17, 18, 19, 19, 19 }));
        Assert.That(r.Moving, Is.False);
    }

    [Test]
    public void ALongFrameSkipsAndALoopBeginsAgain()
    {
        var r = new Reel();
        r.Play(10, 19);
        Assert.That(r.Step(Tick / 2), Is.False, "half a movie frame shows nothing new");
        r.Step(Tick / 2 + 4 * Tick);
        Assert.That(r.Frame, Is.EqualTo(15));
        r.Step(1000);
        Assert.That((r.Frame, r.Moving), Is.EqualTo((19, false)));

        r.Play(0, 39, loop: true);
        for (int i = 0; i < 4000; i++) r.Step(Tick);
        Assert.That((r.Frame, r.Moving), Is.EqualTo((0, true)), "4000 frames are 100 rounds of 40");
        r.Step(41 * Tick);
        Assert.That(r.Frame, Is.EqualTo(1));
        r.Stop(7);
        Assert.That((r.Frame, r.Moving, r.Step(50)), Is.EqualTo((7, false, false)));
    }
}
