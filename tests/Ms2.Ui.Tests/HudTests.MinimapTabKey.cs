using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The minimap's held action (minimapExtendView, Tab in the default table): UIMinimapDialog::vfunc_13
/// (uiminimapentity.cpp:1346-1366), OnTabKeyDown (:2054) and OnTabKeyUp (:2039).</summary>
public partial class HudTests
{
    [Test, GameData]
    public void MinimapTabKeyHoldsTheLargeMapWhileTheActionIsDown()
    {
        var (c, h) = NpcMinimap();
        var layers = new List<int>();
        c.DepthLayerSwapped += layers.Add;
        Assert.That(c.TabHeld, Is.False);

        c.TabKeyPoll(pressed: true, released: false, textFieldFocused: false, appActive: true);
        Assert.That(c.TabHeld, Is.True, "a press shows the large map");
        Assert.That(layers, Is.EqualTo(new[] { MinimapController.TabDrawLayer }), "drawn in layer 26 meanwhile");

        c.TabKeyPoll(false, true, false, true);
        Assert.That(c.TabHeld, Is.False, "the release lets it go");
        Assert.That(layers, Is.EqualTo(new[] { MinimapController.TabDrawLayer, c.LoadLayer }), "and back in its own layer");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    static void PadButton(PadInput pad, int key, bool down) => pad.Update(true, down ? PadInput.ButtonBit(key) : 0, 0, 0, 0, 0);

    [Test, GameData]
    public void MinimapPadKeysOfTheActionHoldTheLargeMapInBothPadLayouts()
    {
        // GitHub issue #167: vfunc_13's IsActionKeyPressed / IsActionKeyReleased (keytable.cpp:1079-1105) read every key bound
        // to minimapExtendView, the pad's too. The whole list: each pad key DefaultXboxKey.xml (kind 1) and DefaultPSKey.xml
        // (kind 2) bind to the action.
        var (c, h) = NpcMinimap();
        int checkedKeys = 0;
        foreach (int kind in new[] { 1, 2 })
        {
            var keys = new KeyTable(new Ms2.Formats.Pack.PackSet(DataSets.Dir()), "en");
            Assert.That(keys.LoadDefaultPadKeys(kind), Is.True, $"pad table {kind}");
            var padKeys = keys.KeysOfAction(FieldShortcuts.MinimapExtendViewAction).Where(k => KeyTable.IsGamepadKey(k)).ToList();
            Assert.That(padKeys, Does.Contain(GamePadKeys.DpadUp), $"pad table {kind} binds d-pad up");
            var pad = new PadInput { Keys = keys };
            foreach (int key in padKeys)
            {
                Assert.That(PadInput.ButtonBit(key), Is.Not.Zero, $"pad key {key:x} is a button");
                PadButton(pad, key, true);
                c.PadPoll(pad, canShow: true, () => false);
                Assert.That(c.TabHeld, Is.True, $"table {kind} key {key:x}: the press shows the large map");
                PadButton(pad, key, true);
                c.PadPoll(pad, true, () => false);
                Assert.That(c.TabHeld, Is.True, "held");
                PadButton(pad, key, false);
                c.PadPoll(pad, true, () => false);
                Assert.That(c.TabHeld, Is.False, $"table {kind} key {key:x}: the release lets it go");
                checkedKeys++;
            }
        }
        Assert.That(checkedKeys, Is.GreaterThanOrEqualTo(2));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void MinimapPadPressHasTheKeysGatesAndItsReleaseAlwaysLetsGo()
    {
        var (c, _) = NpcMinimap();
        var keys = new KeyTable(new Ms2.Formats.Pack.PackSet(DataSets.Dir()), "en");
        Assert.That(keys.LoadDefaultPadKeys(1), Is.True);
        var pad = new PadInput { Keys = keys };
        int typingReads = 0;
        bool Typing() { typingReads++; return true; }

        PadButton(pad, GamePadKeys.DpadUp, true);
        c.PadPoll(pad, canShow: false, () => false);
        Assert.That(c.TabHeld, Is.False, "no show while a dialog took the key, under a loading cover or out of the field");
        PadButton(pad, GamePadKeys.DpadUp, false);
        PadButton(pad, GamePadKeys.DpadUp, true);
        c.PadPoll(pad, true, Typing);
        Assert.That(c.TabHeld, Is.False, "no show with a text field focused");

        PadButton(pad, GamePadKeys.DpadUp, false);
        PadButton(pad, GamePadKeys.DpadUp, true);
        c.PadPoll(pad, true, () => false);
        Assert.That(c.TabHeld, Is.True);
        typingReads = 0;
        PadButton(pad, GamePadKeys.DpadUp, true);
        c.PadPoll(pad, true, Typing);
        Assert.That(typingReads, Is.Zero, "the focus is read only on a press");
        PadButton(pad, GamePadKeys.DpadUp, false);
        c.PadPoll(pad, canShow: false, Typing);
        Assert.That(c.TabHeld, Is.False, "a release lets go whatever the gates");

        pad.Clear();
        Assert.DoesNotThrow(() => c.PadPoll(pad, true, () => false));
        Assert.That(c.TabHeld, Is.False, "no pad, nothing read");
    }

    [Test, GameData]
    public void MinimapPadDisconnectLetsGoOfThePadHoldWithoutTouchingKeyboardOrGuideHold()
    {
        var (c, _) = NpcMinimap();
        var keys = new KeyTable(new Ms2.Formats.Pack.PackSet(DataSets.Dir()), "en");
        Assert.That(keys.LoadDefaultPadKeys(1), Is.True);
        var pad = new PadInput { Keys = keys };

        PadButton(pad, GamePadKeys.DpadUp, true);
        c.PadPoll(pad, canShow: true, () => false);
        Assert.That(c.TabHeld, Is.True);

        // pad disconnected or option turned off while d-pad up is held: PadInput.Clear zeroes buttons without a release edge
        pad.Clear();
        c.PadPoll(pad, canShow: true, () => false);
        Assert.That(c.TabHeld, Is.False, "pad disconnect releases the pad-held large map");

        // keyboard hold is untouched when the pad disconnects
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        pad.Clear();
        c.PadPoll(pad, canShow: true, () => false);
        Assert.That(c.TabHeld, Is.True, "pad disconnect does not clear a keyboard hold");
        c.TabKeyPoll(false, true, false, true);

        // guide hold is untouched when the pad disconnects
        c.GuideMaximize(true);
        pad.Clear();
        c.PadPoll(pad, canShow: true, () => false);
        Assert.That(c.TabHeld, Is.True, "pad disconnect does not clear a guide hold");
        c.GuideMaximize(false);
    }

    [Test, GameData]
    public void MinimapTabKeyIsIgnoredInATextFieldAndLetGoWhenTheWindowIsInactive()
    {
        var (c, _) = NpcMinimap();
        c.TabKeyPoll(true, false, textFieldFocused: true, appActive: true);
        Assert.That(c.TabHeld, Is.False, "a press with a text field focused does nothing");

        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        c.TabKeyPoll(false, false, false, appActive: false);
        Assert.That(c.TabHeld, Is.False, "the window lost the focus with the key held");
        c.TabKeyPoll(false, true, false, true);
        Assert.That(c.TabHeld, Is.False, "a release without a hold does nothing");
    }

    [Test, GameData]
    public void MinimapTabKeyNeedsAMovieAndAMinimap()
    {
        var (forced, _) = NpcMinimap(m => m.MinimapInvisible = true);
        forced.TabKeyPoll(true, false, false, true);
        Assert.That(forced.TabHeld, Is.False, "a field with no minimap stays small (m_forceMinimize)");

        var none = new MinimapController();
        Assert.DoesNotThrow(() => none.TabKeyPoll(true, false, false, true), "no movie, nothing to do");
        Assert.That(none.TabHeld, Is.False);
    }

    [Test, GameData]
    public void MinimapGuideHoldKeepsTheLargeMapAgainstTheKey()
    {
        var (c, _) = NpcMinimap();
        c.GuideMaximize(true);
        Assert.That(c.TabHeld, Is.True);
        c.TabKeyPoll(false, true, false, true);
        Assert.That(c.TabHeld, Is.True, "the key's release does not let go of the guide's hold (m_1fb)");
        c.GuideMaximize(false);
        Assert.That(c.TabHeld, Is.False);
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True, "the key works again after the guide's hold");
    }

    [Test, GameData]
    public void MinimapLargeMapIsBiggerThanTheSmallOneAfterTheLayout()
    {
        // vfunc_43 (uiminimapentity.cpp:1336) runs changeStageSize, which sizes the large map from the stage; without it the
        // movie's large size is its small one and the held key changes nothing visible.
        var (c, h) = NpcMinimap();
        double WindowHeight() => Rt.ToNumber(h.Get(h.Entity, "m_windowHeight"));
        c.Layout(h.Player.StageW, h.Player.StageH);
        double small = WindowHeight();
        c.TabKeyPoll(true, false, false, true);
        Assert.That(c.TabHeld, Is.True);
        double large = WindowHeight();
        Assert.That(large, Is.GreaterThan(small + 50), "the large map is drawn bigger than the small one");
        Assert.That(large, Is.EqualTo(h.Player.StageH * 0.8).Within(2), "at 0.8 of the stage height");
        c.TabKeyPoll(false, true, false, true);
        Assert.That(WindowHeight(), Is.EqualTo(small).Within(1), "and the small one again after the release");
        c.TabKeyPoll(true, false, false, true);
        c.Layout(h.Player.StageW, h.Player.StageH);
        Assert.That(c.TabHeld, Is.False, "a layout lets the held map go (vfunc_43 m_1fa off)");
        Assert.That(WindowHeight(), Is.EqualTo(small).Within(1));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void MinimapResizeWithTheTabKeyHeldPutsTheDepthLayerBack()
    {
        // vfunc_18 (uiminimapentity.cpp:1368) on a resize runs ChangeStageSize (:2226), whose first call is OnTabKeyUp: the layer goes
        // back to the load one, so the small map is not left drawn over the other HUD windows, and a later release does nothing.
        var (c, h) = NpcMinimap();
        c.Layout(h.Player.StageW, h.Player.StageH);
        var layers = new List<int>();
        c.DepthLayerSwapped += layers.Add;
        c.TabKeyPoll(true, false, false, true);
        Assert.That(layers, Is.EqualTo(new[] { MinimapController.TabDrawLayer }));
        c.Layout(h.Player.StageW, h.Player.StageH);
        Assert.That(c.TabHeld, Is.False);
        Assert.That(layers, Is.EqualTo(new[] { MinimapController.TabDrawLayer, c.LoadLayer }), "the resize puts the layer back");
        c.TabKeyPoll(false, true, false, true);
        Assert.That(layers, Has.Count.EqualTo(2), "the release after it swaps nothing");
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
