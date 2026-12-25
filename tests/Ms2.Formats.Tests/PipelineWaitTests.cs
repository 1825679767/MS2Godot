using Ms2Godot;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The loading screen's wait on the pipeline compiles (game/scripts/PipelineWait.cs), driven with made-up bits and
/// a clock of 16 ms a frame.</summary>
public class PipelineWaitTests
{
    [Test]
    public void NoCompileWaitsForNothing()
    {
        var w = new PipelineWait();
        Assert.That(w.Step(false, 0), Is.False, "a load whose pipelines all come from the cache is not held");
        Assert.That(w.Seen, Is.False);
        Assert.That(w.Capped, Is.False);
    }

    [Test]
    public void EndsAfterTheIdleFrames()
    {
        var w = new PipelineWait();
        int f = 0;
        for (; f < 5; f++) Assert.That(w.Step(true, f * 16), Is.True, $"frame {f} compiles");
        for (int i = 1; i < PipelineWait.QuietFrames; i++, f++) Assert.That(w.Step(false, f * 16), Is.True, $"idle frame {i}");
        Assert.That(w.Step(false, f * 16), Is.False, "the last idle frame lets go");
        Assert.That(w.Capped, Is.False);
        Assert.That(w.Compiling, Is.EqualTo(5));
    }

    [Test]
    public void ACompileRestartsTheIdleCount()
    {
        var w = new PipelineWait();
        w.Step(true, 0);
        for (int i = 1; i < PipelineWait.QuietFrames; i++) w.Step(false, i * 16);
        Assert.That(w.Step(true, 200), Is.True, "a new specialization starts the idle frames over");
        for (int i = 1; i < PipelineWait.QuietFrames; i++) Assert.That(w.Step(false, 200 + i * 16), Is.True);
        Assert.That(w.Step(false, 400), Is.False);
    }

    [Test]
    public void CapsOnFrames()
    {
        var w = new PipelineWait();
        bool on = true;
        int f = 0;
        while (on && f < 1000) on = w.Step(true, f++ * 1.0);
        Assert.That(f, Is.EqualTo(PipelineWait.CapFrames), "compiles every frame end at the frame cap");
        Assert.That(w.Capped, Is.True);
    }

    [Test]
    public void CapsOnTime()
    {
        var w = new PipelineWait();
        Assert.That(w.Step(true, 0), Is.True);
        Assert.That(w.Step(true, PipelineWait.CapMs - 1), Is.True);
        Assert.That(w.Step(true, PipelineWait.CapMs), Is.False, "slow frames end at the time cap");
        Assert.That(w.Capped, Is.True);
    }

    [Test]
    public void OwnCaps()
    {
        var w = new PipelineWait(1000, 20000);
        int f = 0;
        bool on = true;
        while (on && f < 5000) on = w.Step(true, f++ * 16.0);
        Assert.That(f, Is.EqualTo(1000), "the frame cap given, not the loading screen's");
        Assert.That(w.Capped, Is.True);
        var t = new PipelineWait(1000, 20000);
        Assert.That(t.Step(true, PipelineWait.CapMs + 1), Is.True, "past the loading screen's time cap");
        Assert.That(t.Step(true, 20000), Is.False);
        Assert.That(t.Capped, Is.True);
    }

    [Test]
    public void FromFirstDrawReadsTheIdleFrames()
    {
        var w = new PipelineWait(1800, 30000);
        for (int i = 1; i < PipelineWait.QuietFrames; i++) Assert.That(w.StepFromFirstDraw(false, i * 16), Is.True, $"frame {i} before the field drew");
        Assert.That(w.StepFromFirstDraw(false, 160), Is.False, "no compile in the first idle frames: nothing to wait for");
    }

    [Test]
    public void RestartAfterUndrawnFramesWaitsAgain()
    {
        var w = new PipelineWait(1800, 30000);
        w.StepFromFirstDraw(true, 0);
        // minimized: no frame is drawn, so none compiles; each undrawn frame starts the wait over
        for (int i = 0; i < 3 * PipelineWait.QuietFrames; i++) w.Restart();
        Assert.That(w.Frames, Is.Zero);
        Assert.That(w.Seen, Is.False);
        for (int i = 1; i < PipelineWait.QuietFrames; i++) Assert.That(w.StepFromFirstDraw(false, i * 16), Is.True, $"drawn again, frame {i}");
        Assert.That(w.StepFromFirstDraw(true, 200), Is.True, "the compiles start once drawn");
        for (int i = 1; i < PipelineWait.QuietFrames; i++) Assert.That(w.StepFromFirstDraw(false, 200 + i * 16), Is.True);
        Assert.That(w.StepFromFirstDraw(false, 400), Is.False);
        Assert.That(w.Compiling, Is.EqualTo(1));
    }

    [Test]
    public void RestartKeepsTheOwnCaps()
    {
        var w = new PipelineWait(1000, 20000);
        w.Step(true, 0);
        w.Restart();
        int f = 0;
        bool on = true;
        while (on && f < 5000) on = w.Step(true, f++ * 16.0);
        Assert.That(f, Is.EqualTo(1000), "the caps given at the start, after a restart");
    }
}
