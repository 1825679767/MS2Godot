using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Both startup loading screens (SetupScreen and PipelineWarmup) share StartupBackdrop for the cover image
/// and bottom-anchored progress bar, instead of duplicating backdrop code or using a plain black cover.
/// </summary>
public class StartupBackdropSiteTests
{
    static string Read(string rel) => File.ReadAllText(Path.Combine(GameDir(), rel)).Replace("\r\n", "\n");

    [Test]
    public void SetupScreenAndPipelineWarmupShareStartupBackdrop()
    {
        string setup = Read("scripts/SetupScreen.cs");
        string warmup = Read("scripts/PipelineWarmup.cs");

        Assert.That(setup, Does.Contain("new StartupBackdrop("));
        Assert.That(setup, Does.Contain("StartupBackdrop.MakeFormPanel()"));
        Assert.That(setup, Does.Not.Contain("new ProgressBar"), "progress bar lives in StartupBackdrop");

        Assert.That(warmup, Does.Contain("new StartupBackdrop("));
        Assert.That(warmup, Does.Not.Contain("Colors.Black"), "warmup uses StartupBackdrop, not a black ColorRect");
        Assert.That(warmup, Does.Not.Contain("new ColorRect"), "warmup uses StartupBackdrop, not its own backdrop");
    }

    [Test]
    public void StartupBackdropFillsWithCoverAspectAndAnchorsProgressToBottom()
    {
        string code = Read("scripts/StartupBackdrop.cs");
        Assert.That(code, Does.Contain("CoverPath = \"res://branding/ms2-cover.png\""));
        Assert.That(code, Does.Contain("StretchModeEnum.KeepAspectCovered"));
        Assert.That(code, Does.Contain("AnchorTop = 1f"));
        Assert.That(code, Does.Contain("AnchorBottom = 1f"));
        Assert.That(code, Does.Contain("GrowVertical = GrowDirection.Begin"));
    }

    [Test]
    public void TipsAreWiredOnBothScreensAboveTheBar()
    {
        string setup = Read("scripts/SetupScreen.cs");
        string warmup = Read("scripts/PipelineWarmup.cs");
        string backdrop = Read("scripts/StartupBackdrop.cs");

        Assert.That(setup, Does.Contain("backdrop.SetTipPacks(packs)"));
        Assert.That(warmup, Does.Contain("backdrop.SetTipPacks(packs)"));
        Assert.That(backdrop, Does.Contain("World.FieldContents.PickTip(packs)"));
        Assert.That(backdrop, Does.Contain("LoadingTipRotator"));

        int tipAdd = backdrop.IndexOf("bandBox.AddChild(TipLabel);", StringComparison.Ordinal);
        int phaseAdd = backdrop.IndexOf("bandBox.AddChild(PhaseLabel);", StringComparison.Ordinal);
        int barAdd = backdrop.IndexOf("bandBox.AddChild(ProgressBar);", StringComparison.Ordinal);
        Assert.That(new[] { tipAdd, phaseAdd, barAdd }, Is.Ordered.Ascending.And.All.GreaterThan(0),
            "TipLabel sits above PhaseLabel and ProgressBar inside the bottom band");
    }

    [Test]
    public void LoadingBackdropUses3dLogoCubeAndFreesResourcesOnExit()
    {
        string backdrop = Read("scripts/StartupBackdrop.cs");
        string cube = Read("scripts/StartupLogoCube.cs");

        Assert.That(backdrop, Does.Contain("NoCubeCoverPath = \"res://branding/ms2-cover-nocube.png\""));
        Assert.That(backdrop, Does.Contain("new StartupLogoCube("));
        Assert.That(backdrop, Does.Contain("LogoCube.ReleaseResources();"));

        Assert.That(cube, Does.Contain("OwnWorld3D = true"));
        Assert.That(cube, Does.Contain("TransparentBg = true"));
        Assert.That(cube, Does.Contain("ProjectionType.Orthogonal"));
        Assert.That(cube, Does.Contain("GammaGuard.Exempt"));
        Assert.That(cube, Does.Contain("ReleaseResources()"));
        Assert.That(cube, Does.Contain("StartupBackdrop.NoteCubeElapsed(elapsed);"),
            "cube updates shared motion clock live so PipelineWarmup inherits elapsed pose while SetupScreen is still in-tree");
    }

    [Test]
    public void SetupScreenReloadsGameOptionsAfterSavingFirstRunSettings()
    {
        string setup = Read("scripts/SetupScreen.cs");
        int onStart = setup.IndexOf("void OnStart()", StringComparison.Ordinal);
        Assert.That(onStart, Is.GreaterThan(0));
        int nextMethod = setup.IndexOf("void PrepareUiCode(", onStart, StringComparison.Ordinal);
        string body = setup[onStart..nextMethod];

        int save = body.IndexOf("Settings.Save(dataDir, showNifRow ? nifPath : null)", StringComparison.Ordinal);
        int load = body.IndexOf("GameOptions.Load();", StringComparison.Ordinal);
        int prep = body.IndexOf("PrepareUiCode(true)", StringComparison.Ordinal);
        Assert.That(new[] { save, load, prep }, Is.Ordered.Ascending.And.All.GreaterThan(0),
            "OnStart must call GameOptions.Load() after Settings.Save succeeds and before PrepareUiCode reads language/tips");
        int state = body.IndexOf("Settings.SaveQuickSetupState(", StringComparison.Ordinal);
        int quick = body.IndexOf("ThenQuickSetup(() => PrepareUiCode(true))", StringComparison.Ordinal);
        Assert.That(new[] { save, state, quick }, Is.Ordered.Ascending.And.All.GreaterThan(0),
            "the first Start stores the quick setup as pending after the settings file is written, and the quick setup runs before PrepareUiCode");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Fail("source tree not found");
        return null!;
    }
}
