using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.Options;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Minimap QoL options: toggleable Tab large map (with Escape and focus-loss dismissal) and mouse-wheel map zoom in 0.25
/// increments across [0.5, 2.0] instead of resizing the frame (with Shift+Wheel kept for resizing). Retail behaviour stays
/// the default for both options.
/// </summary>
[DataFixture]
public class MinimapOptionsTests
{
    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    static (MinimapController Controller, UiHost Host) OpenMinimap(string env, Action<MinimapController> configure = null, ICharacterFolder folder = null)
    {
        var packs = TestData.Packs(RcGap.Data(env));
        var (rt, player) = TestData.Movies(packs).Open("uiminimapdialog", r => r.Budget = 30_000_000);
        player.StageW = 1280;
        player.StageH = 720;
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        model.Field.Name = "Tria";
        model.Field.Channels = new[] { 1 };
        model.Field.Channel = 1;
        var info = MinimapInfo.Parse(MapXBlock.Load(packs, "02000001_tw_tria"));
        var c = new MinimapController
        {
            ImageName = info?.ImageEntry ?? "map/minimap/02000001.dds",
            Viewport = info,
            LocalPlayer = () => (new Vec3(0, 0, 0), 0f, false),
        };
        configure?.Invoke(c);
        var host = new UiHost(player, c, model);
        if (folder != null) { host.Folder = folder; host.ClientStageW = 1920; host.ClientStageH = 1080; }
        Assert.That(host.Load(), Is.True, "uiminimapdialog load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 4; i++) player.Tick();
        // Simulate field image loaded (width 512) so OnTabKeyDown and scale changes run on a loaded field
        var fieldClip = host.Obj(("width", 512.0));
        c.OnCallback("onFieldLoadComplete", new object[] { fieldClip });
        c.Layout(player.StageW, player.StageH);
        return (c, host);
    }

    static void DispatchWheel(UiHost h, int delta, bool shift = false)
    {
        var maxPanel = h.Child("m_maxpanel") as AsEventDispatcher;
        Assert.That(maxPanel, Is.Not.Null, "m_maxpanel");
        var e = (AsMouseEvent)h.RT.GetClass("flash.events.MouseEvent").Construct(
            "mouseWheel", Rt.True, Rt.False, 50.0, 50.0, null,
            Rt.False, Rt.False, Rt.Box(shift), Rt.False, Rt.Box(delta));
        h.RT.CallProperty(maxPanel, Name.Public("dispatchEvent"), new object[] { e });
    }

    static void DispatchClick(UiHost h, AsObject target)
    {
        var e = h.RT.GetClass("flash.events.MouseEvent").Construct(
            "click", Rt.True, Rt.False, 0.0, 0.0, null,
            Rt.False, Rt.False, Rt.False, Rt.False, Rt.Box(0));
        h.RT.CallProperty(target, Name.Public("dispatchEvent"), new object[] { e });
    }

    [Test]
    public void StepZoomSnapsAndClampsToQuarterSteps()
    {
        Assert.That(MinimapController.StepZoom(1.0, 1), Is.EqualTo(1.25).Within(1e-6));
        Assert.That(MinimapController.StepZoom(1.25, 1), Is.EqualTo(1.50).Within(1e-6));
        Assert.That(MinimapController.StepZoom(1.50, 1), Is.EqualTo(1.75).Within(1e-6));
        Assert.That(MinimapController.StepZoom(1.75, 1), Is.EqualTo(2.00).Within(1e-6));
        Assert.That(MinimapController.StepZoom(2.00, 1), Is.EqualTo(2.00).Within(1e-6));

        Assert.That(MinimapController.StepZoom(1.0, -1), Is.EqualTo(0.75).Within(1e-6));
        Assert.That(MinimapController.StepZoom(0.75, -1), Is.EqualTo(0.50).Within(1e-6));
        Assert.That(MinimapController.StepZoom(0.50, -1), Is.EqualTo(0.50).Within(1e-6));

        Assert.That(MinimapController.IsFullMapZoom(0.50), Is.True);
        Assert.That(MinimapController.IsFullMapZoom(0.75), Is.False);
    }

    [Test]
    public void ExperimentalOptionPageExposesMinimapOptionsDefaultOff()
    {
        Assert.That(ExperimentalOptionPage.DefaultOf("minimap_tab_toggle"), Is.False);
        Assert.That(ExperimentalOptionPage.DefaultOf("minimap_wheel_zoom"), Is.False);
        var windows = ExperimentalOptionPage.Sections.FirstOrDefault(s => s.Header == "Windows");
        Assert.That(windows.Options, Is.Not.Null);
        Assert.That(windows.Options.Any(o => o.Key == "minimap_tab_toggle"), Is.True);
        Assert.That(windows.Options.Any(o => o.Key == "minimap_wheel_zoom"), Is.True);
        Assert.That(ExperimentalOptionPage.TabOf("minimap_tab_toggle"), Is.EqualTo(OwnOptionTab.Windows));
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TabToggleModeOpensOnPressStaysOpenOnReleaseAndClosesOnSecondPressEscOrUnfocus(string env)
    {
        var (c, h) = OpenMinimap(env, m => m.TabToggleMode = true);
        var layers = new List<int>();
        c.DepthLayerSwapped += layers.Add;

        // First press opens; release keeps it open
        c.TabKeyPoll(pressed: true, released: false, textFieldFocused: false, appActive: true);
        Assert.That(c.TabHeld, Is.True, "first press opens large map");
        c.TabKeyPoll(pressed: false, released: true, textFieldFocused: false, appActive: true);
        Assert.That(c.TabHeld, Is.True, "release does not close in toggle mode");
        Assert.That(layers, Is.EqualTo(new[] { MinimapController.TabDrawLayer }));

        // Second press closes
        c.TabKeyPoll(pressed: true, released: false, textFieldFocused: false, appActive: true);
        Assert.That(c.TabHeld, Is.False, "second press closes large map");
        c.TabKeyPoll(pressed: false, released: true, textFieldFocused: false, appActive: true);
        Assert.That(c.TabHeld, Is.False);
        Assert.That(layers, Is.EqualTo(new[] { MinimapController.TabDrawLayer, c.LoadLayer }));

        // Escape closes when open in toggle mode, returns false when closed
        Assert.That(c.EscapeKey(), Is.False, "Esc does nothing when closed");
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        Assert.That(c.EscapeKey(), Is.True, "Esc closes toggled large map");
        Assert.That(c.TabHeld, Is.False);

        // Unfocus closes when open in toggle mode
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.TabKeyPoll(false, false, false, appActive: false);
        Assert.That(c.TabHeld, Is.False, "window focus loss closes toggled large map");

        // Switching back to Hold mode while toggled open dismisses it
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.TabToggleMode = false;
        Assert.That(c.TabHeld, Is.False, "turning off toggle mode dismisses open map");
        Assert.That(c.EscapeKey(), Is.False, "Esc does not take hold mode");

        Assert.That(h.RT.Errors, Is.Empty);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void WheelZoomZoomsInQuarterStepsWithoutResizingFrameAndShiftWheelResizes(string env)
    {
        var (c, h) = OpenMinimap(env, m => m.WheelZoom = true);
        double w0 = Rt.ToNumber(h.Get(h.Entity, "m_windowWidth"));
        double h0 = Rt.ToNumber(h.Get(h.Entity, "m_windowHeight"));
        Assert.That(c.CurrentZoom, Is.EqualTo(1.0).Within(1e-3));

        // Wheel up 4 times: 1.0 -> 1.25 -> 1.5 -> 1.75 -> 2.0 (clamped), frame size unchanged
        double[] upWant = { 1.25, 1.5, 1.75, 2.0, 2.0 };
        foreach (double want in upWant)
        {
            DispatchWheel(h, +1);
            Assert.That(c.CurrentZoom, Is.EqualTo(want).Within(1e-3));
            Assert.That(c.FullMap, Is.False);
            Assert.That(Rt.ToNumber(h.Get(h.Entity, "m_windowWidth")), Is.EqualTo(w0).Within(0.5), "frame width stays unchanged");
            Assert.That(Rt.ToNumber(h.Get(h.Entity, "m_windowHeight")), Is.EqualTo(h0).Within(0.5), "frame height stays unchanged");
        }

        // Wheel down to 0.50 enters full-map mode
        double[] downWant = { 1.75, 1.5, 1.25, 1.0, 0.75, 0.5, 0.5 };
        foreach (double want in downWant)
        {
            DispatchWheel(h, -1);
            Assert.That(c.CurrentZoom, Is.EqualTo(want).Within(1e-3));
            Assert.That(c.FullMap, Is.EqualTo(want <= 0.5001));
        }

        // Hover zoom buttons also step by 0.25
        var ctrl = h.Get(h.Entity, "m_controller") as AsObject;
        var zoomIn = h.Get(ctrl, "m_zoomin") as AsObject;
        var zoomOut = h.Get(ctrl, "m_zoomout") as AsObject;
        Assert.That(zoomIn, Is.Not.Null);
        Assert.That(zoomOut, Is.Not.Null);
        DispatchClick(h, zoomIn);
        Assert.That(c.CurrentZoom, Is.EqualTo(0.75).Within(1e-3));
        DispatchClick(h, zoomIn);
        Assert.That(c.CurrentZoom, Is.EqualTo(1.0).Within(1e-3));
        DispatchClick(h, zoomIn);
        Assert.That(c.CurrentZoom, Is.EqualTo(1.25).Within(1e-3));

        // Tab open/close preserves fine zoom (does not snap 1.25 to 1.5)
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.TabKeyPoll(false, true, false, true);
        Assert.That(c.TabHeld, Is.False);
        Assert.That(c.CurrentZoom, Is.EqualTo(1.25).Within(1e-3), "fine zoom survives Tab large map");

        // Shift+Wheel still resizes the minimap frame
        DispatchWheel(h, +1, shift: true);
        double hAfterShift = Rt.ToNumber(h.Get(h.Entity, "m_windowHeight"));
        Assert.That(hAfterShift, Is.GreaterThan(h0 + 10), "Shift+Wheel resizes frame");
        Assert.That(c.CurrentZoom, Is.EqualTo(1.25).Within(1e-3), "Shift+Wheel does not change zoom");

        // Turning WheelZoom off restores retail wheel-resize behaviour
        c.WheelZoom = false;
        DispatchWheel(h, +1);
        double hAfterRetail = Rt.ToNumber(h.Get(h.Entity, "m_windowHeight"));
        Assert.That(hAfterRetail, Is.GreaterThan(hAfterShift + 10), "retail wheel resizes when option is off");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void ToggledLargeMapDismissesOnDialogCallbacksMinimizeAndPadTransitions(string env)
    {
        var (c, h) = OpenMinimap(env, m => m.TabToggleMode = true);
        var layers = new List<int>();
        c.DepthLayerSwapped += layers.Add;

        // Opening WorldMap from minimap dismisses toggled large map and restores LoadLayer
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.OnCallback("OnWorldMap", Array.Empty<object>());
        Assert.That(c.TabHeld, Is.False, "OnWorldMap dismisses toggled large map");
        Assert.That(layers[^1], Is.EqualTo(c.LoadLayer));

        // Opening MorePlayers from minimap dismisses toggled large map
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.OnCallback("OnMorePlayers", Array.Empty<object>());
        Assert.That(c.TabHeld, Is.False, "OnMorePlayers dismisses toggled large map");

        // Minimizing minimap while toggled open dismisses large map
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.OnCallback("OnToggleMode", new object[] { true });
        Assert.That(c.TabHeld, Is.False, "OnToggleMode(true) dismisses toggled large map");
        c.OnCallback("OnToggleMode", new object[] { false });

        // DismissToggledTab does not disturb hold mode or a guide hold
        c.GuideMaximize(true);
        Assert.That(c.TabHeld, Is.True);
        c.DismissToggledTab();
        Assert.That(c.TabHeld, Is.True, "DismissToggledTab leaves guide hold intact");
        c.GuideMaximize(false);

        // PadPoll in TabToggleMode: press opens, release keeps open, second press closes; !canShow or !appActive dismisses
        var keys = new KeyTable(TestData.Packs(RcGap.Data(env)), "en");
        Assert.That(keys.LoadDefaultPadKeys(1), Is.True);
        var pad = new PadInput { Keys = keys };
        uint dpadUp = PadInput.ButtonBit(GamePadKeys.DpadUp);

        pad.Update(true, dpadUp, 0, 0, 0, 0);
        c.PadPoll(pad, canShow: true, () => false, appActive: true);
        Assert.That(c.TabHeld, Is.True, "pad press toggles large map open");
        Assert.That(c.PadTabHeld, Is.True);

        pad.Update(true, 0, 0, 0, 0, 0);
        c.PadPoll(pad, canShow: true, () => false, appActive: true);
        Assert.That(c.TabHeld, Is.True, "pad release keeps large map open in toggle mode");

        // Leaving field / opening gamepad menu (canShow = false) dismisses toggled pad large map
        c.PadPoll(pad, canShow: false, () => false, appActive: true);
        Assert.That(c.TabHeld, Is.False, "canShow=false dismisses toggled pad large map");
        Assert.That(c.PadTabHeld, Is.False);

        // App focus loss in PadPoll also dismisses toggled large map
        pad.Update(true, dpadUp, 0, 0, 0, 0);
        c.PadPoll(pad, canShow: true, () => false, appActive: true);
        pad.Update(true, 0, 0, 0, 0, 0);
        c.PadPoll(pad, canShow: true, () => false, appActive: true);
        Assert.That(c.TabHeld, Is.True);
        c.PadPoll(pad, canShow: true, () => false, appActive: false);
        Assert.That(c.TabHeld, Is.False, "appActive=false dismisses toggled large map");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void WheelZoomOffRestoresRetailButtonStateClearsPreTabZoomAndHandlesZoomOutAndRememberState(string env)
    {
        var (c, h) = OpenMinimap(env, m => m.WheelZoom = true);
        var ctrl = h.Get(h.Entity, "m_controller") as AsObject;
        var zoomIn = h.Get(ctrl, "m_zoomin") as AsObject;
        var zoomOut = h.Get(ctrl, "m_zoomout") as AsObject;
        Assert.That(zoomIn, Is.Not.Null);
        Assert.That(zoomOut, Is.Not.Null);

        // Hover m_zoomout click steps down by 0.25 to 0.5 (fullmap)
        DispatchClick(h, zoomOut);
        Assert.That(c.CurrentZoom, Is.EqualTo(0.75).Within(1e-3), "m_zoomout click 1.0 -> 0.75");
        DispatchClick(h, zoomOut);
        Assert.That(c.CurrentZoom, Is.EqualTo(0.5).Within(1e-3), "m_zoomout click 0.75 -> 0.5");
        Assert.That(c.FullMap, Is.True);

        // Zoom up to 1.5 (retail max); under WheelZoom m_zoomin stays enabled (for 1.75/2.0)
        for (int i = 0; i < 4; i++) DispatchWheel(h, +1);
        Assert.That(c.CurrentZoom, Is.EqualTo(1.5).Within(1e-3));
        Assert.That(Rt.ToBoolean(h.Get(zoomIn, "enabled")), Is.True, "WheelZoom enables m_zoomin at 1.5");

        // Turning WheelZoom off at 1.5 restores retail setScale so m_zoomin becomes disabled
        c.WheelZoom = false;
        Assert.That(Rt.ToBoolean(h.Get(zoomIn, "enabled")), Is.False, "retail disables m_zoomin at 1.5");

        // Turning WheelZoom off while Tab large map is open clears saved preTabZoom (1.75) so OnTabKeyUp does not restore >1.5
        c.WheelZoom = true;
        DispatchWheel(h, +1);
        Assert.That(c.CurrentZoom, Is.EqualTo(1.75).Within(1e-3));
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.WheelZoom = false;
        c.TabKeyPoll(false, true, false, true);
        Assert.That(c.TabHeld, Is.False);
        Assert.That(c.CurrentZoom, Is.LessThanOrEqualTo(1.5 + 1e-3), "OnTabKeyUp after WheelZoom=false does not restore >1.5");

        // RememberState fine-zoom round trip across a fresh reload restores 1.75
        var folder = new MemoryFolder();
        var (c1, h1) = OpenMinimap(env, m => { m.RememberState = true; m.WheelZoom = true; }, folder);
        DispatchWheel(h1, +1);
        DispatchWheel(h1, +1);
        DispatchWheel(h1, +1);
        Assert.That(c1.CurrentZoom, Is.EqualTo(1.75).Within(1e-3));
        c1.SaveTransform();

        var (c2, h2) = OpenMinimap(env, m => { m.RememberState = true; m.WheelZoom = true; }, folder);
        Assert.That(c2.CurrentZoom, Is.EqualTo(1.75).Within(1e-3), "RememberState restores fine 1.75 zoom on reload");
        Assert.That(h1.RT.Errors, Is.Empty);
        Assert.That(h2.RT.Errors, Is.Empty);
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void DefaultWheelBehaviorPreservesRetailFrameResize(string env)
    {
        var (c, h) = OpenMinimap(env);
        Assert.That(c.TabToggleMode, Is.False);
        Assert.That(c.WheelZoom, Is.False);
        double h0 = Rt.ToNumber(h.Get(h.Entity, "m_windowHeight"));
        DispatchWheel(h, +1);
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "m_windowHeight")), Is.GreaterThan(h0 + 10), "default wheel resizes frame");
        Assert.That(c.CurrentZoom, Is.EqualTo(1.0).Within(1e-3));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
