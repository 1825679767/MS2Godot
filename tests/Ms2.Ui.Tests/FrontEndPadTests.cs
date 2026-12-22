using System;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Front-end gamepad state machine (<see cref="FrontEndPad"/>):
/// Xbox and PlayStation Confirm/Cancel/Tab mapping, D-pad &amp; left-stick navigation repeat, cursor mode with South/L3
/// clicks, right-stick wheel, shoulder speed, held-click release on pad pull or mode exit, and 0 B/frame allocation.
/// </summary>
public class FrontEndPadTests
{
    static uint Bits(params int[] keys)
    {
        uint b = 0;
        foreach (int k in keys) b |= PadInput.ButtonBit(k);
        return b;
    }

    [TestCase(PadKinds.XInput)]
    [TestCase(PadKinds.Dual)]
    public void ConfirmCancelAndTabMapToPhysicalSouthEastWestOnBothLayouts(int kind)
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        int south = GamePadKeys.KeyOfButton(0, kind);
        int east = GamePadKeys.KeyOfButton(1, kind);
        int west = GamePadKeys.KeyOfButton(2, kind);

        pad.Update(true, Bits(south), 0, 0, 0, 0);
        var s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Confirm, s.Cancel, s.TabNext), Is.EqualTo((true, false, false)), "South confirms");
        Assert.That(s.South, Is.True, "South alone is told apart (it reopens Steam's keyboard on a focused field)");

        pad.Update(true, Bits(east), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Confirm, s.Cancel, s.TabNext), Is.EqualTo((false, true, false)), "East cancels");

        pad.Update(true, Bits(west), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Confirm, s.Cancel, s.TabNext), Is.EqualTo((false, false, true)), "West tabs");

        pad.Update(true, Bits(GamePadKeys.Start), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Confirm, s.South), Is.EqualTo((true, false)), "Start also confirms, but is not South");
    }

    [Test]
    public void DpadAndLeftStickRepeatNavigationOutsideCursorMode()
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();

        // Immediate step on first press
        pad.Update(true, Bits(GamePadKeys.DpadDown), 0, 0, 0, 0);
        var s = fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f);
        Assert.That((s.NavX, s.NavY), Is.EqualTo((0, 1)));

        // Held through initial delay: no repeat before 0.30 s, then repeats every 0.12 s
        int repeats = 0;
        for (int i = 0; i < 60; i++)
        {
            pad.Update(true, Bits(GamePadKeys.DpadDown), 0, 0, 0, 0);
            repeats += fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavY;
        }
        Assert.That(repeats, Is.InRange(5, 7), "1 s held at 60 fps repeats ~6 times after 0.30 s delay");

        // Release and push left stick left: immediate -1 NavX
        pad.Update(true, 0, 0, 0, 0, 0);
        Assert.That(fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavY, Is.EqualTo(0));
        pad.Update(true, 0, -100, 0, 0, 0);
        Assert.That(fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavX, Is.EqualTo(-1));
    }

    /// <summary>A direction still held after frames without a poll (the character list reloads its scene after a step) is no new
    /// press; it repeats only after the full delay, and a new press steps at once.</summary>
    [Test]
    public void ADirectionHeldOverAPauseIsNotANewPress()
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        int Frame(uint bits)
        {
            pad.Update(true, bits, 0, 0, 0, 0);
            return fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavY;
        }
        uint down = Bits(GamePadKeys.DpadDown);
        Assert.That(Frame(down), Is.EqualTo(1));
        fe.Pause();
        int early = 0;
        for (int i = 0; i < 15; i++) early += Frame(down);   // 0.25 s
        Assert.That(early, Is.EqualTo(0));
        int later = 0;
        for (int i = 0; i < 6; i++) later += Frame(down);    // past 0.30 s
        Assert.That(later, Is.EqualTo(1));
        fe.Pause();
        Assert.That(Frame(0), Is.EqualTo(0));
        Assert.That(Frame(down), Is.EqualTo(1));
    }

    /// <summary>A tap whose release is only seen after long frames (a step on the character list builds a scene) is one step.</summary>
    [Test]
    public void ATapDuringLongFramesIsOneStep()
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        int steps = 0;
        foreach (float frames60 in new[] { 1f, 60f, 45f })   // the press, then two frames of 1 s and 0.75 s
        {
            pad.Update(true, Bits(GamePadKeys.DpadDown), 0, 0, 0, 0);
            steps += fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, frames60).NavY;
        }
        pad.Update(true, 0, 0, 0, 0, 0);
        steps += fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f).NavY;
        Assert.That(steps, Is.EqualTo(1));
    }

    [TestCase(PadKinds.XInput)]
    [TestCase(PadKinds.Dual)]
    public void CursorModeMovesScrollsClicksWithSouthAndReleasesOnExitOrPull(int kind)
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        int south = GamePadKeys.KeyOfButton(0, kind);
        int east = GamePadKeys.KeyOfButton(1, kind);

        // Select enters cursor mode
        pad.Update(true, Bits(GamePadKeys.Select), 0, 0, 0, 0);
        var s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That(s.Cursor.Toggled && pad.CursorMode, Is.True);

        // Left stick moves cursor (no NavX/NavY), right stick Y scrolls, South presses left mouse, East still cancels
        pad.Update(true, Bits(south, east), 100, -40, 0, -127);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That((s.Cursor.Dx, s.Cursor.Dy), Is.EqualTo((25, -10)));
        Assert.That(s.Cursor.Wheel, Is.EqualTo(1));
        Assert.That(s.Cursor.LeftDown, Is.True, "South clicks left mouse in front-end cursor mode");
        Assert.That((s.NavX, s.NavY, s.Confirm, s.Cancel), Is.EqualTo((0, 0, false, true)));
        Assert.That(fe.HasHeldClick, Is.True);

        // Toggling cursor mode off while South is still held emits LeftUp cleanly
        pad.Update(true, Bits(south, GamePadKeys.Select), 0, 0, 0, 0);
        s = fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        Assert.That(!pad.CursorMode && s.Cursor.LeftUp && !fe.HasHeldClick, Is.True);

        // Re-enter cursor mode, hold South, pull pad: LeftUp emitted cleanly
        pad.Update(true, 0, 0, 0, 0, 0);
        fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        pad.Update(true, Bits(GamePadKeys.Select), 0, 0, 0, 0);
        fe.Tick(pad, kind, 0.25f, 0.25f, 1f);
        pad.Update(true, Bits(south), 0, 0, 0, 0);
        Assert.That(fe.Tick(pad, kind, 0.25f, 0.25f, 1f).Cursor.LeftDown, Is.True);
        pad.Update(false, 0, 0, 0, 0, 0);
        Assert.That(fe.Tick(pad, kind, 0.25f, 0.25f, 1f).Cursor.LeftUp, Is.True, "pulled pad releases South click");
    }

    [Test]
    public void ShouldLeaveFrontEndTearsDownOnLoadingOrNonFrontEndButPreservesHudReload()
    {
        // Active on a front-end scene -> stay
        Assert.That(FrontEndPad.ShouldLeaveFrontEnd(true, isFrontEndScene: true, isNullScene: false, loadingCoverUp: false, loadingOrGameState: false), Is.False);
        // Active on a front-end scene with Loading cover raised or Loading/Game state -> tear down immediately
        Assert.That(FrontEndPad.ShouldLeaveFrontEnd(true, isFrontEndScene: true, isNullScene: false, loadingCoverUp: true, loadingOrGameState: false), Is.True);
        Assert.That(FrontEndPad.ShouldLeaveFrontEnd(true, isFrontEndScene: false, isNullScene: true, loadingCoverUp: false, loadingOrGameState: true), Is.True);
        // Active and entered a non-front-end scene (e.g. LoadingScene or custom scene) -> tear down
        Assert.That(FrontEndPad.ShouldLeaveFrontEnd(true, isFrontEndScene: false, isNullScene: false, loadingCoverUp: false, loadingOrGameState: false), Is.True);
        // 1-frame null reload inside front-end (e.g. CharacterListScene map crossfade) -> stay
        Assert.That(FrontEndPad.ShouldLeaveFrontEnd(true, isFrontEndScene: false, isNullScene: true, loadingCoverUp: false, loadingOrGameState: false), Is.False);
        // HudScene -> HudScene reload (activeInFrontEnd == false) -> never tear down HUD cursor mode
        Assert.That(FrontEndPad.ShouldLeaveFrontEnd(false, isFrontEndScene: false, isNullScene: true, loadingCoverUp: false, loadingOrGameState: true), Is.False);
        Assert.That(FrontEndPad.ShouldLeaveFrontEnd(false, isFrontEndScene: false, isNullScene: false, loadingCoverUp: true, loadingOrGameState: true), Is.False);
    }

    [Test]
    public void LoadingCoverFramesWhileFrontEndSceneMountedLeaveOnceAndKeepPadPollOff()
    {
        // Active in CharacterListScene before loading starts
        bool activeInFrontEnd = true;
        int leaveCalls = 0;
        int pollCalls = 0;

        // Step 6 frames under Loading cover while CharacterListScene stays CurrentScene (isFrontEndScene == true)
        for (int frame = 0; frame < 6; frame++)
        {
            bool coverUp = frame >= 1;   // frame 0: loadingOrGame set first; frames 1..5: cover also up
            bool loadingOrGame = true;
            if (FrontEndPad.ShouldLeaveFrontEnd(activeInFrontEnd, isFrontEndScene: true, isNullScene: false, coverUp, loadingOrGame))
            {
                leaveCalls++;
                activeInFrontEnd = false;
                continue;
            }
            if (!FrontEndPad.ShouldPollFrontEnd(isFrontEndScene: true, coverUp, loadingOrGame))
                continue;
            pollCalls++;
            activeInFrontEnd = true;
        }

        Assert.That(leaveCalls, Is.EqualTo(1), "LeaveFrontEnd must run exactly once on the first loading frame");
        Assert.That(pollCalls, Is.EqualTo(0), "PadPoll must stay off on every loading frame while CharacterListScene is still mounted");
        Assert.That(activeInFrontEnd, Is.False);
        // Normal front-end frame (no loading cover, not loading/game) still polls
        Assert.That(FrontEndPad.ShouldPollFrontEnd(isFrontEndScene: true, loadingCoverUp: false, loadingOrGameState: false), Is.True);
        // Loading cover alone (even before scene id switches) also keeps polling off
        Assert.That(FrontEndPad.ShouldPollFrontEnd(isFrontEndScene: true, loadingCoverUp: true, loadingOrGameState: false), Is.False);
    }

    [Test]
    public void StepCategoryIndexFollowsMouseSelectedCategory()
    {
        // Mouse clicked category 4, pad fallback was still 0 -> D-pad Right goes to 5 (not 1)
        Assert.That(FrontEndPad.StepCategoryIndex(controllerCategory: 4, fallbackCategory: 0, delta: 1, count: 7), Is.EqualTo(5));
        // Wrap around from 6 -> 0 and 0 -> 6
        Assert.That(FrontEndPad.StepCategoryIndex(controllerCategory: 6, fallbackCategory: 0, delta: 1, count: 7), Is.EqualTo(0));
        Assert.That(FrontEndPad.StepCategoryIndex(controllerCategory: 0, fallbackCategory: 3, delta: -1, count: 7), Is.EqualTo(6));
        // Before controller knows category (< 0), uses fallback
        Assert.That(FrontEndPad.StepCategoryIndex(controllerCategory: -1, fallbackCategory: 2, delta: 1, count: 7), Is.EqualTo(3));
    }

    [Test]
    public void FrontEndPadTickAllocatesNothing()
    {
        var pad = new PadInput();
        var fe = new FrontEndPad();
        uint down = Bits(GamePadKeys.DpadDown);
        pad.Update(true, down, 60, -40, 0, -100);
        fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int sum = 0;
        for (int i = 0; i < 1000; i++)
        {
            pad.Update(true, down, 60, -40, 0, -100);
            var s = fe.Tick(pad, PadKinds.XInput, 0.25f, 0.25f, 1f);
            sum += s.NavX + s.NavY + s.Cursor.Dx + s.Cursor.Wheel;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(sum, Is.Not.EqualTo(0));
        Assert.That(bytes, Is.EqualTo(0), "FrontEndPad.Tick must allocate 0 B/frame");
    }

    [Test]
    public void MergePressedButtonsPreservesLatchedRisingEdge()
    {
        var pad = new PadInput();
        uint down = Bits(GamePadKeys.DpadDown);

        // Button pressed and released before first poll frame: Update sees 0 held, MergePressedButtons supplies rising edge
        pad.Update(true, 0, 0, 0, 0, 0);
        pad.MergePressedButtons(down);
        Assert.That(pad.Present, Is.True);
        Assert.That(pad.IsKeyDown(GamePadKeys.DpadDown), Is.True);
        Assert.That(pad.WasKeyPressed(GamePadKeys.DpadDown), Is.True, "latched press must produce rising edge on first tick");

        // Next frame with button up releases cleanly
        pad.Update(true, 0, 0, 0, 0, 0);
        Assert.That(pad.IsKeyDown(GamePadKeys.DpadDown), Is.False);
        Assert.That(pad.WasKeyPressed(GamePadKeys.DpadDown), Is.False);

        // Button still held on first poll frame: merging is idempotent (single rising edge, no double-press)
        var pad2 = new PadInput();
        pad2.Update(true, down, 0, 0, 0, 0);
        pad2.MergePressedButtons(down);
        Assert.That(pad2.WasKeyPressed(GamePadKeys.DpadDown), Is.True);
        pad2.Update(true, down, 0, 0, 0, 0);
        Assert.That(pad2.WasKeyPressed(GamePadKeys.DpadDown), Is.False);
    }

    [Test]
    public void FrontEndPadLayerIsAttachedLazilyAcrossFlowHudAndFrontEndScenes()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "MS2Godot.sln not found");
        string root = dir!.FullName;

        string flow = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "game", "flow", "GameFlow.cs"));
        Assert.That(flow, Does.Not.Contain("FrontEndPadLayer.Ensure("),
            "GameFlow must not eagerly create FrontEndPadLayer before a pad is connected or used");

        string hud = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "game", "ui", "HudScene.cs"));
        Assert.That(hud, Does.Contain("if (Ms2Godot.Movement.PadPoll.Enabled || Ms2Godot.Movement.PadPoll.HasConnectedPad)"),
            "HudScene must gate FrontEndPadLayer.Ensure on pad enabled or connected");
        Assert.That(hud, Does.Contain("if (connected) FrontEndPadLayer.Ensure(this);"),
            "HudScene.OnJoyConnection must lazily create FrontEndPadLayer on pad connect");
        Assert.That(hud, Does.Contain("if (!FrontEndPadLayer.InTree && FrontEndPadLayer.Instance == null)"),
            "HudScene._Input must guard Ensure with InTree/Instance check to avoid per-event IsInstanceValid interop");

        string watch = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "game", "ui", "FrontEndPadWatch.cs"));
        Assert.That(watch, Does.Contain("Input.JoyConnectionChanged -= OnJoyConnection"),
            "FrontEndPadWatch must unhook JoyConnectionChanged");
        Assert.That(watch, Does.Contain("GameOptions.GamepadEnabledChanged += OnGamepadEnabled"),
            "FrontEndPadWatch must hook GamepadEnabledChanged on front-end scenes");
        Assert.That(watch, Does.Contain("GameOptions.GamepadEnabledChanged -= OnGamepadEnabled"),
            "FrontEndPadWatch must unhook GamepadEnabledChanged");
        Assert.That(watch, Does.Contain("scene.TreeExiting += OnWatchedSceneExiting"),
            "FrontEndPadWatch must unhook on watched scene exit");
        Assert.That(watch, Does.Contain("if (FrontEndPadLayer.InTree) return;"),
            "FrontEndPadWatch.OnInput must guard on InTree so presses during pending CallDeferred are still latched");

        string layer = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "game", "ui", "FrontEndPadLayer.cs"));
        Assert.That(layer, Does.Contain("root.TreeExiting += OnRootExiting"),
            "FrontEndPadLayer.Ensure must clean up on root.TreeExiting if quit occurs while CallDeferred is pending");
        Assert.That(layer, Does.Contain("MergePressedButtons(pendingFirstButtons)"),
            "FrontEndPadLayer._Process must merge latched first-frame button presses");

        foreach (string rel in new[]
        {
            System.IO.Path.Combine("game", "ui", "LauncherScene.cs"),
            System.IO.Path.Combine("game", "ui", "LoginScene.cs"),
            System.IO.Path.Combine("game", "ui", "CharacterListScene.cs"),
            System.IO.Path.Combine("game", "ui", "create", "CharacterCreateScene.cs"),
        })
        {
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(root, rel));
            Assert.That(src, Does.Not.Contain("FrontEndPadLayer.Ensure("), $"{rel} must use FrontEndPadWatch instead of eager Ensure");
            Assert.That(src, Does.Contain("FrontEndPadWatch.Attach(this)"), $"{rel} must attach FrontEndPadWatch");
            Assert.That(src, Does.Contain("FrontEndPadWatch.OnInput(this, e)"), $"{rel} must forward _Input to FrontEndPadWatch");
        }
    }
}
