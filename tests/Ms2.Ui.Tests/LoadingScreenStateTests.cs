using NUnit.Framework;
using Step = Ms2.Ui.LoadingScreenState.StopStep;

namespace Ms2.Ui.Tests;

/// <summary>
/// A stop and a fade of the loading screen belong to the start before them (UILoadingProgress::StartProgress / StopProgress,
/// uiloadingprogress.cpp:85-122): what the last field's screen still had running neither takes down the next move's screen nor
/// leaves it without a stop.
/// </summary>
public class LoadingScreenStateTests
{
    [Test]
    public void TheScreenIsUpFromItsStartToTheEndOfItsFade()
    {
        var s = new LoadingScreenState();
        Assert.That((s.Active, s.Stopping), Is.EqualTo((false, false)));
        s.Start();
        Assert.That((s.Active, s.Stopping), Is.EqualTo((true, false)));
        Assert.That(s.Stop(true, out int t), Is.EqualTo(Step.Fade));
        Assert.That((s.Active, s.Stopping), Is.EqualTo((true, true)));
        Assert.That(s.FadeDue(t), Is.True);
        Assert.That(s.FadeEnded(), Is.True);
        Assert.That((s.Active, s.Stopping), Is.EqualTo((false, false)));
    }

    [Test]
    public void AStopOfAScreenThatIsNotUpSaysSo()
    {
        var s = new LoadingScreenState();
        Assert.That(s.Stop(true, out _), Is.EqualTo(Step.NotUp));
        s.Start();
        s.Stop(false, out _);
        s.FadeEnded();
        Assert.That(s.Stop(false, out _), Is.EqualTo(Step.NotUp));
    }

    [Test]
    public void ASecondFadeIsNoneAndAStopWithoutAFadeCutsTheFadeShort()
    {
        var s = new LoadingScreenState();
        s.Start();
        s.Stop(true, out int fade);
        Assert.That(s.Stop(true, out _), Is.EqualTo(Step.None));
        Assert.That(s.Stop(false, out _), Is.EqualTo(Step.Now));
        Assert.That(s.FadeDue(fade), Is.False, "the fade that waited for its frame is dropped");
        Assert.That(s.FadeEnded(), Is.True);
    }

    [Test]
    public void AFadeThatEndsAfterTheNextStartLeavesTheNewScreenUp()
    {
        var s = new LoadingScreenState();
        s.Start();
        s.Stop(true, out int t);
        s.FadeDue(t);
        s.Start();                      // the next move, in the fade
        Assert.That(s.FadeEnded(), Is.False);
        Assert.That((s.Active, s.Stopping), Is.EqualTo((true, false)));
        Assert.That(s.Stop(true, out t), Is.EqualTo(Step.Fade), "the next field still has a screen to stop");
        Assert.That(s.FadeEnded(), Is.False, "nor does it end the new stop, whose own fade has not begun");
        Assert.That(s.FadeDue(t), Is.True);
        Assert.That(s.FadeEnded(), Is.True);
    }

    [Test]
    public void AStopThatWaitsForItsFrameIsNotDueAfterTheNextStart()
    {
        var s = new LoadingScreenState();
        s.Start();
        s.Stop(true, out int t);
        s.Start();
        Assert.That(s.FadeDue(t), Is.False);
        Assert.That((s.Active, s.Stopping), Is.EqualTo((true, false)));
    }

    [Test]
    public void AMoveDropsAStopWhoseFadeHasNotBegun()
    {
        var s = new LoadingScreenState();
        s.Start();
        s.Stop(true, out int t);
        s.CancelStop();
        Assert.That((s.Active, s.Stopping), Is.EqualTo((true, false)));
        Assert.That(s.FadeDue(t), Is.False);
    }

    [Test]
    public void AMoveLetsAFadeThatHasBegunRunOut()
    {
        var s = new LoadingScreenState();
        s.Start();
        s.Stop(true, out int t);
        s.FadeDue(t);
        s.CancelStop();
        Assert.That((s.Active, s.Stopping), Is.EqualTo((true, true)));
        Assert.That(s.FadeEnded(), Is.True);
        s.CancelStop();                 // no screen: nothing to drop
        Assert.That((s.Active, s.Stopping), Is.EqualTo((false, false)));
    }
}
