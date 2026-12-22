using System.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary><see cref="GameOptionReapply"/>: options read back in the middle of a run are put in force as the options dialog
/// and the startup do it, and only what changed is.</summary>
public class GameOptionReapplyTests
{
    static (GameOption Before, GameOptionDialogTests.FakeHost Host) Setup()
    {
        var before = new GameOption(2);
        before.GraphicOption.ScreenMode = 1;
        before.GraphicOption.ResolutionIndex = 1;
        (before.GraphicOption.Width, before.GraphicOption.Height) = (1024, 768);
        var h = new GameOptionDialogTests.FakeHost();
        h.Opt.GraphicOption = before.GraphicOption.Clone();
        return (before, h);
    }

    static bool Apply(GameOptionDialogTests.FakeHost h, GameOption before, bool mouse = false, bool fresh = false) =>
        GameOptionReapply.Apply(h, before, mouse, fresh, 1920, 1080);

    [Test]
    public void ChangedGraphicSettingsAreApplied()
    {
        var (before, h) = Setup();
        var g = h.Opt.GraphicOption;
        g.ResolutionIndex = 2;
        (g.Width, g.Height) = (1280, 720);
        g.Quality = 1;
        g.DisplayHdr = !g.DisplayHdr;
        g.DisplayShimmer = !g.DisplayShimmer;
        g.EffectStep = 1;
        g.ShadowLevel = 0;
        g.MultisamplingIndex = 2;
        g.Vsync = !g.Vsync;
        g.ShowFrameRate = !g.ShowFrameRate;
        g.ShowEnchantEffect = !g.ShowEnchantEffect;

        Assert.That(Apply(h, before), Is.False);
        Assert.That(h.Windows, Is.EqualTo(new[] { new WindowRequest(false, false, 1280, 720) }));
        Assert.That(h.Log, Is.EqualTo(new[]
        {
            "quality 1", "hdr " + g.DisplayHdr, "shimmer " + g.DisplayShimmer, "effect 1", "shadow 0", "multisample 30000",
            "vsync " + g.Vsync, "fps " + g.ShowFrameRate, "enchant " + g.ShowEnchantEffect, "instrument",
        }));
    }

    static GraphicOptionPage.DisplayState DisplayOf(GameOption.Graphic g, int monitor = -1) =>
        new(g.ScreenMode, g.ResolutionIndex, g.Width, g.Height, monitor);

    /// <summary>An imported display the player does not keep: the window and the stored option are the ones before it, the
    /// other imported options stay.</summary>
    [Test]
    public void AnImportedDisplayGoesBack()
    {
        var (before, h) = Setup();
        var g = h.Opt.GraphicOption;
        g.ScreenMode = 0;
        g.ResolutionIndex = 2;
        (g.Width, g.Height) = (1280, 720);
        g.Brightness = before.GraphicOption.Brightness + 1;
        Apply(h, before);
        var prev = DisplayOf(before.GraphicOption);
        Assert.That(GameOptionReapply.DisplayChanged(prev, DisplayOf(g)), Is.True);
        h.Windows.Clear();
        h.Log.Clear();

        GameOptionReapply.RevertWindow(h, prev);
        Assert.That(h.Windows.Single(), Is.EqualTo(new WindowRequest(false, false, 1024, 768)));
        Assert.That(DisplayOf(h.Opt.GraphicOption), Is.EqualTo(prev));
        Assert.That(h.Opt.GraphicOption.Brightness, Is.EqualTo(before.GraphicOption.Brightness + 1));
        Assert.That(h.Log, Does.Contain("save"));
    }

    [Test]
    public void OnlyAVisibleDisplayChangeIsAskedAbout()
    {
        var was = new GraphicOptionPage.DisplayState(1, 3, 1280, 720, 0);
        Assert.That(GameOptionReapply.DisplayChanged(was, was with { ResolutionIndex = 5 }), Is.False, "another list's row of the same size");
        Assert.That(GameOptionReapply.DisplayChanged(was, was with { ScreenMode = 2 }), Is.True);
        Assert.That(GameOptionReapply.DisplayChanged(was, was with { Height = 800 }), Is.True);
        Assert.That(GameOptionReapply.DisplayChanged(was, was with { Monitor = 1 }), Is.True);
    }

    [Test]
    public void SameOptionsTouchNeitherTheWindowNorTheFile()
    {
        var (before, h) = Setup();
        Apply(h, before, mouse: h.MouseControlFlag.Value);
        Assert.That(h.Windows, Is.Empty);
        Assert.That(h.Log, Is.EqualTo(new[] { "fps " + before.GraphicOption.ShowFrameRate, "instrument" }));
    }

    [Test]
    public void FullWindowIsAppliedAtTheStoredSize()
    {
        var (before, h) = Setup();
        h.Opt.GraphicOption.ScreenMode = 2;
        Apply(h, before);
        Assert.That(h.Windows.Single(), Is.EqualTo(new WindowRequest(true, true, 1024, 768)));
    }

    /// <summary>A backup from another display: a size this one does not have falls back as the client's startup does.</summary>
    [Test]
    public void SizeTheDisplayLacksFallsBack()
    {
        var (before, h) = Setup();
        (h.Opt.GraphicOption.Width, h.Opt.GraphicOption.Height) = (3840, 2160);
        Apply(h, before);
        Assert.That(h.Windows.Single(), Is.EqualTo(new WindowRequest(false, false, 1024, 768)));
    }

    [Test]
    public void SoundVolumesAreApplied()
    {
        var (before, h) = Setup();
        h.Opt.SoundOption.MainSoundStep = 3;
        h.Opt.SoundOption.BgmSoundStep = 1;
        Apply(h, before);
        var expected = SoundVolumes.From(h.Opt.SoundOption, h.Playing, h.Active);
        Assert.That(h.Volumes.MainVolume, Is.EqualTo(expected.MainVolume));
        Assert.That(h.Volumes.Category, Is.EqualTo(expected.Category));
        Assert.That(h.Volumes.MainVolume, Is.Not.EqualTo(SoundVolumes.From(before.SoundOption, h.Playing, h.Active).MainVolume));
    }

    [Test]
    public void GamePagesAreApplied()
    {
        var (before, h) = Setup();
        h.Opt.CameraOption.VibrateEffect = !before.CameraOption.VibrateEffect;
        h.Opt.InterfaceOption.UIScale = 0.8f;
        h.Opt.StatusOption.DisplayExpValue = !before.StatusOption.DisplayExpValue;
        h.Opt.CommunityOption.DisableSingleRiding = !before.CommunityOption.DisableSingleRiding;
        h.MouseControlFlag.Value = true;
        Apply(h, before, mouse: false);
        foreach (var line in new[] { "camera", "interface", "uiscale 0.8", "mouse True", "status", "ride " + h.Opt.CommunityOption.DisableSingleRiding })
            Assert.That(h.Log, Does.Contain(line));
    }

    /// <summary>A missing or outdated file starts as the first start does: a full window at the desktop size, saved.</summary>
    [Test]
    public void OutdatedFileStartsFreshAndIsSaved()
    {
        var (before, h) = Setup();
        Assert.That(Apply(h, before, fresh: true), Is.True);
        Assert.That(h.Windows.Single(), Is.EqualTo(new WindowRequest(true, true, 1920, 1080)));
        Assert.That(h.Opt.GraphicOption.ScreenMode, Is.EqualTo(2));
        Assert.That(h.Log.Last(), Is.EqualTo("save"));
    }
}
