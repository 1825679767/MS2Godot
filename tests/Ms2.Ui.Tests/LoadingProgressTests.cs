using System;
using System.IO;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Staged loading progress and smooth reveal fade-out (EntityWorldManager::LoadMap, worldservice_1.cpp:3320-3383;
/// UILoadingProgress::SetProgress / StopProgress, uiloadingprogress.cpp:115-146).
/// </summary>
public class LoadingProgressTests
{
    static string GameDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        return Path.Combine(dir!.FullName, "game");
    }

    [Test]
    public void ProgressScaleAdvancesMonotonicallyAcrossStaticAndContentsPhases()
    {
        int prev = -1;
        for (int i = 0; i <= 100; i += 10)
        {
            int s = LoadingProgressController.StaticProgress(i, 100);
            Assert.That(s, Is.GreaterThanOrEqualTo(prev));
            prev = s;
        }
        Assert.That(prev, Is.EqualTo(LoadingProgressController.StaticProgressWeight));

        for (int i = 0; i <= 65; i += 5)
        {
            int c = LoadingProgressController.ContentsProgress(i, 65);
            Assert.That(c, Is.GreaterThanOrEqualTo(prev));
            prev = c;
        }
        Assert.That(prev, Is.EqualTo(LoadingProgressController.StaticProgressWeight + LoadingProgressController.ContentsProgressWeight));
        Assert.That(LoadingProgressController.ProgressScaleTotal, Is.GreaterThan(prev));
    }

    [Test]
    public void ClampRevealDeltaPreventsFirstFrameFadeSnap()
    {
        // A 300 ms final load/settle frame must not advance a 500 ms fade by 60% in one frame
        double clamped = LoadingProgressController.ClampRevealDelta(0.300);
        Assert.That(clamped, Is.EqualTo(LoadingProgressController.MaxRevealStepSeconds).Within(1e-9));
        Assert.That(clamped / 0.500, Is.LessThan(0.10), "single reveal frame must advance less than 10% of the 500 ms fade");

        // Normal 60 fps frame passes through unchanged
        Assert.That(LoadingProgressController.ClampRevealDelta(0.016), Is.EqualTo(0.016).Within(1e-9));
        Assert.That(LoadingProgressController.ClampRevealDelta(0.0), Is.EqualTo(0.0));
        Assert.That(LoadingProgressController.ClampRevealDelta(-0.1), Is.EqualTo(0.0));
    }

    [Test]
    public void FieldLoadOffloadsXBlockSlicesContentsAndClampsRevealFade()
    {
        var game = GameDir();
        var field = File.ReadAllText(Path.Combine(game, "scripts", "Field.cs"));
        Assert.That(field, Does.Contain("FieldMap.Load(packs, f, fieldName)"),
            "staged load must parse XBlock off the main thread");
        Assert.That(field, Does.Contain("while (!loadTask.IsCompleted) await NextFrame();"),
            "main thread must pump frames while XBlock parses");
        Assert.That(field, Does.Contain("await contents.PrepareAsync("),
            "FieldContents heavy setup must be time-sliced behind Budget()");
        Assert.That(field, Does.Contain("contents.FinishStart("),
            "cover adoption and arrival run after Restore()");

        var movie = File.ReadAllText(Path.Combine(game, "ui", "LoadingMovie.cs"));
        Assert.That(movie, Does.Contain("DrawnFrame.Next(GetTree())"),
            "LoadingMovie.Stop(true) must wait for a clean drawn frame before firing stopProgress(1)");
        Assert.That(movie, Does.Contain("MaxRevealStepSeconds"),
            "LoadingMovie must clamp As3View advance delta during the reveal fade-out");
    }
}
