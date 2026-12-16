using System;
using System.Collections.Generic;
using System.IO;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class SceneGameHotkeysTests
{
    [Test]
    public void CtrlT_TogglesUiHiddenSubSceneAndPreservesLayerFlags()
    {
        var layers = new MovieLayers();
        layers.SetVisible(CommonDepth.Emoticon, false);
        var events = new List<(int Layer, bool On)>();
        layers.Changed += (l, on) => events.Add((l, on));

        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(layers.InFieldSubScene, Is.True);
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.True);

        bool handled = SceneGameHotkeys.TryHandle(
            SceneGameHotkeys.ToggleUiKey, leftCtrlDown: true, leftAltDown: false, inputBlocked: false,
            region: 0, gmLevel: 0, isKeyBoundToAction: null, layers: layers, toggleCursor: null, takeScreenshot: null);

        Assert.That(handled, Is.True);
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.UiHidden));
        Assert.That(layers.InFieldSubScene, Is.False);
        Assert.That(layers.MoviesVisible, Is.False);
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.False);
        Assert.That(layers.IsVisible(CommonDepth.ScreenMask), Is.False);
        Assert.That(events, Has.Some.EqualTo((CommonDepth.Dialog, false)));
        Assert.That(events, Has.None.EqualTo((CommonDepth.Emoticon, false)));

        handled = SceneGameHotkeys.TryHandle(
            SceneGameHotkeys.ToggleUiKey, leftCtrlDown: true, leftAltDown: false, inputBlocked: false,
            region: 0, gmLevel: 0, isKeyBoundToAction: null, layers: layers, toggleCursor: null, takeScreenshot: null);

        Assert.That(handled, Is.True);
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(layers.InFieldSubScene, Is.True);
        Assert.That(layers.MoviesVisible, Is.True);
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.True);
        Assert.That(layers.IsVisible(CommonDepth.Emoticon), Is.False);
    }

    [Test]
    public void CtrlT_DoesNotLeaveTalkOrBeautyShopSubScene()
    {
        var layers = new MovieLayers();
        layers.EnterSubScene(SubSceneId.BeautyShop);

        bool handled = SceneGameHotkeys.TryHandle(
            SceneGameHotkeys.ToggleUiKey, leftCtrlDown: true, leftAltDown: false, inputBlocked: false,
            region: 0, gmLevel: 0, isKeyBoundToAction: null, layers: layers, toggleCursor: null, takeScreenshot: null);

        Assert.That(handled, Is.True);
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.BeautyShop));
        Assert.That(layers.MoviesVisible, Is.True);
    }

    [Test]
    public void CtrlU_CyclesVisibleStepForAllRegionsAndGmLevels()
    {
        var layers = new MovieLayers();

        // Region 2 (NA) non-GM player (gm 0): steps to 1 (Damage, KillCount, UpperHpBar, ScreenMask)
        // Intentionally drops retail's uiscenegame.cpp:259 region-2 GM gate so every player can cycle.
        Assert.That(SceneGameHotkeys.TryHandle(
            SceneGameHotkeys.CycleVisibleStepKey, true, false, false,
            SceneGameHotkeys.NaRegion, 0, null, layers, null, null), Is.True);
        Assert.That(layers.VisibleStep, Is.EqualTo(1));
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.False);
        Assert.That(layers.IsVisible(CommonDepth.Damage), Is.True);
        Assert.That(layers.IsVisible(CommonDepth.KillCount), Is.True);
        Assert.That(layers.IsVisible(CommonDepth.UpperHpBar), Is.True);
        Assert.That(layers.IsVisible(CommonDepth.ScreenMask), Is.True);

        // Region 2 GM (gm 0x34): steps to 2 (Damage, ScreenMask)
        Assert.That(SceneGameHotkeys.TryHandle(
            SceneGameHotkeys.CycleVisibleStepKey, true, false, false,
            SceneGameHotkeys.NaRegion, SceneGameHotkeys.NaCycleMinGmLevel, null, layers, null, null), Is.True);
        Assert.That(layers.VisibleStep, Is.EqualTo(2));
        Assert.That(layers.IsVisible(CommonDepth.Damage), Is.True);
        Assert.That(layers.IsVisible(CommonDepth.UpperHpBar), Is.False);
        Assert.That(layers.IsVisible(CommonDepth.ScreenMask), Is.True);

        // KR (region 0): step 3 (ScreenMask only)
        SceneGameHotkeys.TryHandle(SceneGameHotkeys.CycleVisibleStepKey, true, false, false, 0, 0, null, layers, null, null);
        Assert.That(layers.VisibleStep, Is.EqualTo(3));
        Assert.That(layers.IsVisible(CommonDepth.Damage), Is.False);
        Assert.That(layers.IsVisible(CommonDepth.ScreenMask), Is.True);

        // wrap to step 0 (all visible)
        SceneGameHotkeys.TryHandle(SceneGameHotkeys.CycleVisibleStepKey, true, false, false, SceneGameHotkeys.NaRegion, 0, null, layers, null, null);
        Assert.That(layers.VisibleStep, Is.EqualTo(0));
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.True);
    }

    [Test]
    public void CtrlAltU_TogglesCursorWithoutSteppingVisibility()
    {
        var layers = new MovieLayers();
        int toggles = 0;

        bool handled = SceneGameHotkeys.TryHandle(
            SceneGameHotkeys.CycleVisibleStepKey, leftCtrlDown: true, leftAltDown: true, inputBlocked: false,
            region: 2, gmLevel: 0, isKeyBoundToAction: null, layers: layers, toggleCursor: () => toggles++, takeScreenshot: null);

        Assert.That(handled, Is.True);
        Assert.That(toggles, Is.EqualTo(1));
        Assert.That(layers.VisibleStep, Is.EqualTo(0));
    }

    [Test]
    public void ScreenshotAction_FiresWithoutCtrlAndRespectsInputBlock()
    {
        Func<int, long, bool> isBound = (k, a) => k == 0x37 && a == SceneGameHotkeys.ScreenshotAction;
        int shots = 0;

        // Blocked while input is blocked (typing in chat)
        Assert.That(SceneGameHotkeys.TryHandle(0x37, false, false, true, 0, 0, isBound, null, null, () => shots++), Is.False);
        // Not triggered when Left Ctrl is held (uiscenegame.cpp:270 else if)
        Assert.That(SceneGameHotkeys.TryHandle(0x37, true, false, false, 0, 0, isBound, null, null, () => shots++), Is.False);
        // Triggered on unbound key -> false
        Assert.That(SceneGameHotkeys.TryHandle(0x1e, false, false, false, 0, 0, isBound, null, null, () => shots++), Is.False);
        // Triggered on bound screenshot key -> true
        Assert.That(SceneGameHotkeys.TryHandle(0x37, false, false, false, 0, 0, isBound, null, null, () => shots++), Is.True);
        Assert.That(shots, Is.EqualTo(1));
    }

    [Test]
    public void FormatScreenshotFileName_MatchesClientTimestamp()
    {
        string jpg = SceneGameHotkeys.FormatScreenshotFileName(new DateTime(2026, 12, 7, 9, 5, 3), 4);
        Assert.That(jpg, Is.EqualTo("20261207_090503_04.jpg"));
        string png = SceneGameHotkeys.FormatScreenshotFileName(new DateTime(2026, 12, 7, 9, 5, 3), 4, png: true);
        Assert.That(png, Is.EqualTo("20261207_090503_04.png"));
    }

    [Test]
    public void UiHidden_RestoresMoviesVisibleOnCutSceneTalkAndOtherSubScenes()
    {
        // EnterUiHidden -> EnterCutScene (b538): UISceneGameScreenShot::vfunc_49 restores SetMoviesVisible(1)
        var layers = new MovieLayers();
        layers.EnterUiHidden();
        Assert.That(layers.MoviesVisible, Is.False);
        layers.EnterCutScene();
        Assert.That(layers.MoviesVisible, Is.True);
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.CutScene));
        Assert.That(layers.IsVisible(CommonDepth.SystemText), Is.True);
        Assert.That(layers.IsVisible(CommonDepth.ChatBalloon), Is.True);
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.False);
        layers.LeaveCutScene();
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Field));
        Assert.That(layers.IsVisible(CommonDepth.Dialog), Is.True);

        // EnterUiHidden -> EnterTalk: restores MoviesVisible and talk layers
        layers.EnterUiHidden();
        Assert.That(layers.MoviesVisible, Is.False);
        layers.EnterTalk();
        Assert.That(layers.MoviesVisible, Is.True);
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Talk));
        Assert.That(layers.IsVisible(CommonDepth.CinematicDialog), Is.True);
        layers.LeaveTalk();
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.Field));

        // EnterUiHidden -> EnterSubScene(BeautyShop): restores MoviesVisible
        layers.EnterUiHidden();
        Assert.That(layers.MoviesVisible, Is.False);
        layers.EnterSubScene(SubSceneId.BeautyShop);
        Assert.That(layers.MoviesVisible, Is.True);
        Assert.That(layers.CurrentSubScene, Is.EqualTo(SubSceneId.BeautyShop));
    }

    [Test, GameData]
    public void UiHiddenAndCutScene_ComposeWithTriggerVisibleUi()
    {
        // Trigger-hidden UI stays hidden via AS3 root visible, while Ctrl+T-hidden UI comes back on EnterCutScene
        var m = HudTests.Model();
        var exp = new ExpBarController();
        HudTests.Load(exp, m);
        var movies = new UiController[] { exp };
        Assert.That(TriggerVisibleUi.Visible(exp), Is.EqualTo(1));

        TriggerVisibleUi.Apply(0, exp.TypeName, movies, null);
        Assert.That(TriggerVisibleUi.Visible(exp), Is.EqualTo(0));

        var layers = new MovieLayers();
        layers.EnterUiHidden();
        Assert.That(layers.MoviesVisible, Is.False);
        layers.EnterCutScene();
        Assert.That(layers.MoviesVisible, Is.True);
        Assert.That(layers.IsVisible(CommonDepth.SystemText), Is.True);
        Assert.That(TriggerVisibleUi.Visible(exp), Is.EqualTo(0), "trigger-hidden UI must remain hidden");
    }

    [Test]
    public void PhotoStudioScreenshotRoutesThroughOffThreadGameScreenshot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        string src = File.ReadAllText(Path.Combine(dir.FullName, "game/ui/HudScene.PhotoStudio.cs"));
        Assert.That(src, Does.Contain("TakeGameScreenshot()"),
            "Photo Studio must delegate to off-thread TakeGameScreenshot with client timestamp naming");
        Assert.That(src, Does.Not.Contain(".SavePng("), "no synchronous main-thread PNG write in Photo Studio");
        Assert.That(src, Does.Not.Contain(".SaveJpg("), "no synchronous main-thread JPEG write in Photo Studio");
    }
}
