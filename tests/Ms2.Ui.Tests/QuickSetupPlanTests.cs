using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The first-run quick setup's rules (<see cref="QuickSetupPlan"/>).</summary>
public class QuickSetupPlanTests
{
    [Test]
    public void FirstLaunchIsPendingAndDoneOrSkipNeverShowsAgain()
    {
        Assert.That(QuickSetupPlan.StateAfterStart(hadSettingsFile: false, ""), Is.EqualTo(QuickSetupPlan.Pending));
        Assert.That(QuickSetupPlan.ShouldShow(QuickSetupPlan.StateAfterStart(false, "")), Is.True, "first launch shows");
        // a player with a settings file (every install before this change too) never gets it by itself
        Assert.That(QuickSetupPlan.StateAfterStart(hadSettingsFile: true, ""), Is.EqualTo(""));
        Assert.That(QuickSetupPlan.ShouldShow(QuickSetupPlan.StateAfterStart(true, "")), Is.False);
        Assert.That(QuickSetupPlan.StateAfterStart(true, QuickSetupPlan.Done), Is.EqualTo(QuickSetupPlan.Done));
        Assert.That(QuickSetupPlan.ShouldShow(QuickSetupPlan.Done), Is.False, "done or skipped: never again");
        // quit mid-way: still pending at the next launch
        Assert.That(QuickSetupPlan.StateAfterStart(true, QuickSetupPlan.Pending), Is.EqualTo(QuickSetupPlan.Pending));
        Assert.That(QuickSetupPlan.ShouldShow(null), Is.False);
    }

    [Test]
    public void ScreenModeListMapsToTheStoredModes()
    {
        Assert.That(QuickSetupPlan.ModeLabels, Has.Length.EqualTo(3));
        // GameOption.Graphic.ScreenMode: 0 full screen, 1 window, 2 full window
        Assert.That(new[] { 0, 1, 2 }.Select(QuickSetupPlan.ScreenModeOf), Is.EqualTo(new[] { 1, 2, 0 }));
        foreach (int mode in new[] { 0, 1, 2 })
            Assert.That(QuickSetupPlan.ScreenModeOf(QuickSetupPlan.IndexOfScreenMode(mode)), Is.EqualTo(mode));
        Assert.That(QuickSetupPlan.ScreenModeOf(-1), Is.EqualTo(1));
        Assert.That(QuickSetupPlan.IndexOfScreenMode(7), Is.EqualTo(0));
    }

    [Test]
    public void SizesAreUsableUniqueSortedAndTakeTheLastRow()
    {
        var modes = new[]
        {
            new DisplayMode(1920, 1080, 32),   // 0
            new DisplayMode(800, 600, 32),     // 1: too small
            new DisplayMode(1280, 720, 32),    // 2
            new DisplayMode(1920, 1080, 16),   // 3: 16-bit
            new DisplayMode(1280, 800, 32),    // 4
            new DisplayMode(1920, 1080, 32),   // 5: same size again (another format)
        };
        var rows = QuickSetupPlan.Sizes(modes);
        Assert.That(rows.Select(r => (r.Width, r.Height, r.Row)),
            Is.EqualTo(new[] { (1280, 720, 2), (1280, 800, 4), (1920, 1080, 5) }));
        Assert.That(QuickSetupPlan.IndexOfSize(rows, 1280, 800, 0), Is.EqualTo(1));
        Assert.That(QuickSetupPlan.IndexOfSize(rows, 1600, 900, 2), Is.EqualTo(0), "unknown size: the stored row");
        Assert.That(QuickSetupPlan.IndexOfSize(rows, 1600, 900, 99), Is.EqualTo(2), "else the largest");
        Assert.That(QuickSetupPlan.IndexOfSize(QuickSetupPlan.Sizes(null), 1, 1, 0), Is.EqualTo(-1));
    }

    [Test]
    public void ScaleStepsCoverTheUiScaleRange()
    {
        Assert.That(QuickSetupPlan.ScaleSteps[0], Is.EqualTo(GameOption.Interface.MinExperimentalScale));
        Assert.That(QuickSetupPlan.ScaleSteps[^1], Is.EqualTo(GameOption.Interface.MaxExperimentalScale));
        Assert.That(QuickSetupPlan.ScaleSteps[QuickSetupPlan.NearestScaleStep(GameOption.Interface.DefaultExperimentalScale)],
            Is.EqualTo(GameOption.Interface.DefaultExperimentalScale));
        Assert.That(QuickSetupPlan.ScaleSteps[QuickSetupPlan.NearestScaleStep(125)], Is.EqualTo(120), "tie: the lower step");
        Assert.That(QuickSetupPlan.ScaleSteps[QuickSetupPlan.NearestScaleStep(133)], Is.EqualTo(130));
        Assert.That(QuickSetupPlan.ScaleSteps[QuickSetupPlan.NearestScaleStep(400)], Is.EqualTo(200));
    }

    [Test]
    public void SteamDeckPreselectsThePadWithSteamDeckPrompts()
    {
        foreach (var v in new[] { "1", "true", "yes" }) Assert.That(QuickSetupPlan.SteamDeckEnv(v), Is.True, v);
        foreach (var v in new[] { null, "", "0", "false", "FALSE" }) Assert.That(QuickSetupPlan.SteamDeckEnv(v), Is.False, v ?? "null");

        Assert.That(QuickSetupPlan.Preselect(true, PadModel.None, false, PadPromptStyle.Original),
            Is.EqualTo((true, PadPromptStyle.SteamDeck)), "the Steam Deck variable");
        Assert.That(QuickSetupPlan.Preselect(false, PadModel.SteamDeck, false, PadPromptStyle.Xbox),
            Is.EqualTo((true, PadPromptStyle.SteamDeck)), "a Steam Deck pad");
        Assert.That(QuickSetupPlan.Preselect(false, PadModel.None, false, PadPromptStyle.Original),
            Is.EqualTo((false, PadPromptStyle.Original)), "no pad: keyboard, prompts unchanged");
        Assert.That(QuickSetupPlan.Preselect(false, PadModel.DualSense, false, PadPromptStyle.Auto),
            Is.EqualTo((true, PadPromptStyle.Auto)), "a connected pad");
        Assert.That(QuickSetupPlan.Preselect(false, PadModel.None, true, PadPromptStyle.Generic),
            Is.EqualTo((true, PadPromptStyle.Generic)), "the stored pad default");
        Assert.That(QuickSetupPlan.InputLabels, Has.Length.EqualTo(2));
    }
}
