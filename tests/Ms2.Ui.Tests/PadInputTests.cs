using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The game pad's key reads (MS2InputService over NiInputGamePad, ms2inputservice.cpp): the stick keys' edges, the combo keys,
/// the modifier gate of the gated reads over DefaultXboxKey.xml's bindings, the left stick's move direction and the cursor mode.
/// </summary>
[DataFixture]
public class PadInputTests
{
    const int L2 = GamePadKeys.L2, R1 = GamePadKeys.R1, L1 = GamePadKeys.L1;
    const int DpadLeft = GamePadKeys.DpadLeft, DpadRight = GamePadKeys.DpadRight, South = GamePadKeys.South;
    const int Select = GamePadKeys.Select, LeftStick = GamePadKeys.LeftStick, RightStick = GamePadKeys.RightStick;

    static uint Bits(params int[] keys)
    {
        uint b = 0;
        foreach (int k in keys) b |= PadInput.ButtonBit(k);
        return b;
    }

    static PadInput Pad(KeyTable keys = null) => new PadInput { Keys = keys };

    static KeyTable XboxKeys()
    {
        var k = new KeyTable(new PackSet(DataSets.Dir()), "en");
        Assert.That(k.LoadDefaultPadKeys(1), Is.True, "DefaultXboxKey.xml");
        return k;
    }

    [TestCase(0f, 0)]
    [TestCase(0.19f, 0)]
    [TestCase(-0.19f, 0)]
    [TestCase(0.5f, 64)]
    [TestCase(1f, 127)]
    [TestCase(-1f, -127)]
    public void AxisValueHasADeadZoneAndTheClientsRange(float godot, int expect) =>
        Assert.That(PadInput.AxisValue(godot), Is.EqualTo(expect));

    [Test]
    public void CameraPadInvertNamesTheRightStickUpAndDown()
    {
        // the Camera page's pad invert swaps these two key ids (Ms2.Formats.Options.CameraSensitivity.PadKey)
        Assert.That(Ms2.Formats.Options.CameraSensitivity.RightStickUp, Is.EqualTo(PadInput.RightStickUp));
        Assert.That(Ms2.Formats.Options.CameraSensitivity.RightStickDown, Is.EqualTo(PadInput.RightStickDown));
    }

    [Test]
    public void StickKeyPressNeedsTheStickCentredTheFrameBefore()
    {
        var p = Pad();
        p.Update(true, 0, 0, -60, 0, 0);
        Assert.That(p.IsKeyDown(PadInput.LeftStickUp), Is.True);
        Assert.That(p.WasKeyPressed(PadInput.LeftStickUp), Is.True);
        Assert.That(p.IsKeyDown(PadInput.LeftStickDown), Is.False);
        p.Update(true, 0, 0, -90, 0, 0);
        Assert.That(p.WasKeyPressed(PadInput.LeftStickUp), Is.False, "held");
        p.Update(true, 0, 0, 70, 0, 0);
        Assert.That(p.IsKeyDown(PadInput.LeftStickDown), Is.True);
        Assert.That(p.WasKeyPressed(PadInput.LeftStickDown), Is.False, "the last value was not 0");
        Assert.That(p.WasKeyReleased(PadInput.LeftStickUp), Is.False, "released only to 0");
        p.Update(true, 0, 0, 0, 0, 0);
        Assert.That(p.WasKeyReleased(PadInput.LeftStickDown), Is.True);
        p.Update(true, 0, 0, 0, 0, 50);
        Assert.That(p.WasKeyPressed(PadInput.RightStickDown), Is.True);
        Assert.That(p.WasKeyPressed(PadInput.RightStickUp), Is.False);
    }

    [Test]
    public void ButtonEdgesAndNoPadReadsUp()
    {
        var p = Pad();
        p.Update(true, Bits(South), 0, 0, 0, 0);
        Assert.That(p.WasKeyPressed(South), Is.True);
        p.Update(true, Bits(South), 0, 0, 0, 0);
        Assert.That(p.WasKeyPressed(South), Is.False);
        Assert.That(p.IsKeyDown(South), Is.True);
        p.Update(true, 0, 0, 0, 0, 0);
        Assert.That(p.WasKeyReleased(South), Is.True);
        p.Update(false, Bits(South), 0, 0, 0, 0);
        Assert.That(p.IsKeyDown(South), Is.False);
        Assert.That(p.Present, Is.False);
    }

    [Test]
    public void ComboKeyIsTheSecondKeyPressedWithTheFirstHeld()
    {
        int combo = KeyTable.MakeCombineKey(L2, DpadLeft, 0xf0);
        Assert.That(combo, Is.EqualTo(0xf00603));
        var p = Pad();
        Assert.That(p.IsComboKeyDown(DpadLeft), Is.EqualTo(0), "not a combo");
        p.Update(true, Bits(DpadLeft), 0, 0, 0, 0);
        Assert.That(p.WasComboKeyPressed(combo), Is.EqualTo(-1), "the second without the first");
        p.Update(true, Bits(L2), 0, 0, 0, 0);
        p.Update(true, Bits(L2, DpadLeft), 0, 0, 0, 0);
        Assert.That(p.WasComboKeyPressed(combo), Is.EqualTo(1));
        Assert.That(p.IsComboKeyDown(combo), Is.EqualTo(1));
        p.Update(true, 0, 0, 0, 0, 0);
        Assert.That(p.WasComboKeyReleased(combo), Is.EqualTo(1));
    }

    [Test]
    public void StickSignFlipDropsOneFrame()
    {
        var p = Pad();
        p.Update(true, 0, 80, 0, 0, 0);
        Assert.That(p.StickKeptSign(), Is.True);
        p.Update(true, 0, -80, 0, 0, 0);
        Assert.That(p.StickKeptSign(), Is.False);
        p.Update(true, 0, -80, 0, 0, 0);
        Assert.That(p.StickKeptSign(), Is.True);
    }

    [Test]
    public void LeftStickDirectionIsUnitLengthWithUpForward()
    {
        var p = Pad();
        p.Update(true, 0, 0, 0, 0, 0);
        Assert.That(p.LeftStickMoveDir(out _, out _), Is.False);
        p.Update(true, 0, 0, -127, 0, 0);
        Assert.That(p.LeftStickMoveDir(out float x, out float y), Is.True);
        Assert.That((x, y), Is.EqualTo((0f, 1f)));
        p.Update(true, 0, 60, 60, 0, 0);
        p.LeftStickMoveDir(out x, out y);
        Assert.That(x, Is.EqualTo(0.7071f).Within(1e-3f));
        Assert.That(y, Is.EqualTo(-0.7071f).Within(1e-3f));
        Assert.That(p.LeftStickXPercent, Is.EqualTo(47));   // (int)(60 / 127 * 100)
    }

    [Test]
    public void CursorModeMovesByStickTimesSensitivityAndClicks()
    {
        var p = Pad();
        p.Update(true, Bits(Select), 100, 0, 0, 0);
        var s = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        Assert.That(s.Toggled && p.CursorMode, Is.True);
        Assert.That(s.Dx, Is.EqualTo(0), "the switch comes after the move");
        p.Update(true, 0, 100, -40, 0, 0);
        s = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        Assert.That((s.Dx, s.Dy), Is.EqualTo((25, -10)));
        p.Update(true, 0, 100, 0, 0, 0);
        int a = p.TickCursor(0.25f, 0.25f, 0.5f, LeftStick, RightStick, Select).Dx;
        int b = p.TickCursor(0.25f, 0.25f, 0.5f, LeftStick, RightStick, Select).Dx;
        Assert.That(a + b, Is.EqualTo(25), "a frame's fraction is carried");
        p.Update(true, Bits(LeftStick), 0, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).LeftDown, Is.True);
        p.Update(true, 0, 0, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).LeftUp, Is.True);
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        s = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        Assert.That(s.Toggled && !p.CursorMode, Is.True);
        p.Update(true, 0, 100, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Dx, Is.EqualTo(0), "out of the cursor mode");
    }

    [Test]
    public void CursorModeDoesNotMoveClickOrToggleWhileAppInactive()
    {
        var p = Pad();
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Toggled && p.CursorMode, Is.True);

        // App loses focus (g_bAppActive == 0): TickCursor must not move the cursor, click, or toggle CursorMode
        p.AppActive = false;
        p.Update(true, Bits(LeftStick, Select), 120, -80, 0, 0);
        var s = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        Assert.That((s.Dx, s.Dy), Is.EqualTo((0, 0)), "unfocused stick must not move cursor");
        Assert.That((s.LeftDown, s.LeftUp, s.RightDown, s.RightUp, s.Toggled), Is.EqualTo((false, false, false, false, false)));
        Assert.That(p.CursorMode, Is.True, "cursor mode preserved while unfocused");
    }

    [Test]
    public void RightStickYScrollsInCursorModeAndKeepsCameraOutsideCursorMode()
    {
        var p = Pad();
        // Outside cursor mode: right stick Y emits no wheel and keeps its gated key read for camera zoom
        p.Update(true, 0, 0, 0, 0, -127);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel, Is.EqualTo(0));
        Assert.That(p.IsKeyDownGated(PadInput.RightStickUp), Is.True, "camera zoom in stays active outside cursor mode");

        // Enter cursor mode
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Toggled, Is.True);

        // First deflection up: immediate wheel up notch; gated right-stick Y suppressed so 3D camera does not zoom
        p.Update(true, 0, 0, 0, 0, -127);
        Assert.That(p.IsKeyDownGated(PadInput.RightStickUp), Is.False, "right stick Y suppressed from camera zoom in cursor mode");
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel, Is.EqualTo(1));

        // During initial delay, no extra notch; after delay, repeats at fast cadence
        int fastTotal = 0;
        for (int i = 0; i < 60; i++)   // 1 second at 60 fps
        {
            p.Update(true, 0, 0, 0, 0, -127);
            fastTotal += p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel;
        }
        Assert.That(fastTotal, Is.InRange(10, 16), "full deflection repeat rate over 1 s after initial delay");

        // Flip direction to down: immediate wheel down notch, then slower repeat at slight deflection
        p.Update(true, 0, 0, 0, 0, 32);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel, Is.EqualTo(-1));
        int slowTotal = 0;
        for (int i = 0; i < 60; i++)
        {
            p.Update(true, 0, 0, 0, 0, 32);
            slowTotal += p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel;
        }
        Assert.That(-slowTotal, Is.InRange(2, 6), "slight deflection repeats slower than full deflection");
        Assert.That(-slowTotal, Is.LessThan(fastTotal));

        // Centre resets so re-push emits immediately
        p.Update(true, 0, 0, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel, Is.EqualTo(0));
        p.Update(true, 0, 0, 0, 0, 127);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel, Is.EqualTo(-1));

        // Exit cursor mode: wheel stops and gated right stick Y returns for camera zoom
        p.Update(true, Bits(Select), 0, 0, 0, 127);
        p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        Assert.That(p.CursorMode, Is.False);
        p.Update(true, 0, 0, 0, 0, 127);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Wheel, Is.EqualTo(0));
        Assert.That(p.IsKeyDownGated(PadInput.RightStickDown), Is.True, "camera zoom out restored outside cursor mode");
    }

    [Test]
    public void TickCursorWithWheelAllocatesNothing()
    {
        var p = Pad();
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        p.Update(true, 0, 80, -40, 0, -100);
        p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        int sum = 0;
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                p.Update(true, 0, 80, -40, 0, -100);
                var s = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
                sum += s.Dx + s.Dy + s.Wheel;
            }
        });
        Assert.That(sum, Is.Not.EqualTo(0));
        Assert.That(bytes, Is.EqualTo(0), "TickCursor + right-stick wheel must allocate 0 B/frame");
    }

    [Test]
    public void ShoulderHeldCursorSpeedBoostsOnR1AndSlowsOnL1InCursorMode()
    {
        var p = Pad();
        // Outside cursor mode: multiplier is 1x and cursor does not move
        p.Update(true, Bits(R1), 100, 0, 0, 0);
        Assert.That(p.CursorSpeedScale(LeftStick, RightStick, Select), Is.EqualTo(1f));
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Dx, Is.EqualTo(0));

        // Enter cursor mode
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Toggled, Is.True);

        // Normal speed (no shoulder): 100 * 0.25 = 25 px
        p.Update(true, 0, 100, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Dx, Is.EqualTo(25));

        // Fast speed (R1 held): 100 * 0.25 * 2.25 = 56.25 -> 56 px
        p.Update(true, Bits(R1), 100, 0, 0, 0);
        int fast = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Dx;
        Assert.That(fast, Is.EqualTo(56));

        // Reset residual fraction by toggling off/on, then check L1 precise speed: 100 * 0.25 * 0.35 = 8.75 -> 8 px
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        p.Update(true, 0, 0, 0, 0, 0);
        p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        Assert.That(p.CursorMode, Is.True);
        p.Update(true, Bits(L1), 100, 0, 0, 0);
        int slow = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).Dx;
        Assert.That(slow, Is.EqualTo(8));
        Assert.That(slow, Is.LessThan(25));
        Assert.That(fast, Is.GreaterThan(25));

        // Both L1 + R1 held cancel back to 1.0x
        p.Update(true, Bits(L1, R1), 100, 0, 0, 0);
        Assert.That(p.CursorSpeedScale(LeftStick, RightStick, Select), Is.EqualTo(1f));

        // Custom binding guard: if R1 is bound as LeftClick, it does not also boost speed
        p.Update(true, Bits(R1), 100, 0, 0, 0);
        Assert.That(p.CursorSpeedScale(R1, RightStick, Select), Is.EqualTo(1f));
    }

    // cursor mode on, then the left click row's button held: the click's down was posted
    static PadInput PadInCursorModeWithLeftClickHeld()
    {
        var p = Pad();
        p.Update(true, Bits(Select), 0, 0, 0, 0);
        p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        p.Update(true, Bits(LeftStick), 0, 0, 0, 0);
        Assert.That(p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select).LeftDown, Is.True);
        return p;
    }

    [Test]
    public void ClearGivesTheHeldClickItsUpOnce()
    {
        var p = PadInCursorModeWithLeftClickHeld();
        p.Clear();
        Assert.That(p.TakeClickRelease(out bool left, out bool right), Is.True, "the held click has no up after the option went off");
        Assert.That((left, right), Is.EqualTo((true, false)));
        Assert.That(p.TakeClickRelease(out _, out _), Is.False, "the up is given once");
        Assert.That(p.CursorMode, Is.False, "the option off leaves the cursor mode");
    }

    [Test]
    public void PulledPadKeepsTheCursorModeAndGivesTheHeldClickItsUp()
    {
        var p = PadInCursorModeWithLeftClickHeld();
        p.Update(false, 0, 0, 0, 0, 0);
        Assert.That(p.Present, Is.False);
        Assert.That(p.CursorMode, Is.True, "a pulled pad left the cursor mode (the client keeps m_nCursorMode)");
        Assert.That(p.TakeClickRelease(out bool left, out _) && left, Is.True, "the held click has no up after the pad was pulled");
        p.Update(true, 0, 0, 0, 0, 0);
        var s = p.TickCursor(0.25f, 0.25f, 1f, LeftStick, RightStick, Select);
        Assert.That(p.CursorMode && !s.Toggled && !s.LeftUp, Is.True, "back in the cursor mode with the pad, no second up");
    }

    [Test]
    [GameData]
    public void XboxTableHasTheClientsPadRows()
    {
        var k = XboxKeys();
        Assert.That(k.FindKeyByActionAndPriority(0x493e1, 2), Is.EqualTo(South), "jump 300001");
        Assert.That(k.FindKeyByActionAndPriority(0x49409, 2), Is.EqualTo(GamePadKeys.East), "cancel 300041");
        Assert.That(k.FindKeyByActionAndPriority(PadInput.CursorModeSetting, 2), Is.EqualTo(Select));
        Assert.That(k.FindKeyByActionAndPriority(PadInput.LeftClickSetting, 2), Is.EqualTo(LeftStick));
        Assert.That(k.FindKeyByActionAndPriority(PadInput.RightClickSetting, 2), Is.EqualTo(RightStick));
        Assert.That(k.FindKeyByActionAndPriority(0x30d41, 2), Is.EqualTo(PadInput.LeftStickUp), "move up 200001");
        Assert.That(k.GetKeyAction(KeyTable.MakeCombineKey(L2, DpadLeft, 0xf0)), Is.EqualTo(500001));
    }

    // CKeyTable::GetKeyName (keytable.cpp:1339-1369): with feature 0xb5 a game pad key's name is the pad icon html of
    // s_gamepad_key_icon(_combine) in GetPadKindName's layout, which the action tooltip shows without its key box
    [Test]
    [GameData]
    public void PadKeyNameIsThePadIconWithTheGamePadFeature()
    {
        var packs = new PackSet(DataSets.Dir());
        Assert.That(LobbyFeatures.IsEnabledByName(packs, FeatureTable.Names[0xb5 - 1]), Is.True, "feature 0xb5 in the data");
        var k = XboxKeys();
        int kind = PadKinds.XInput;
        k.PadFeature = () => true;
        k.PadKind = () => kind;
        int interact = k.FindKeyByActionAndPriority(ActionTooltipController.ActionKeyCode, 2);
        Assert.That(KeyTable.IsGamepadKey(interact), Is.True, "the interaction action's pad key");
        Assert.That(k.GetKeyName(GamePadKeys.West), Does.StartWith("<Img Src='export_icon_key_xbox_x'"));
        Assert.That(k.GetKeyName(KeyTable.MakeCombineKey(L2, DpadLeft, 0xf0)),
            Does.StartWith("<Img Src='export_icon_key_xbox_lt'").And.Contains("<Img Src='export_icon_key_xbox_dleft'"));
        kind = PadKinds.Dual;
        Assert.That(k.GetKeyName(GamePadKeys.West), Does.StartWith("<Img Src='export_icon_key_dual_x'"));
        Assert.That(k.GetKeyName(0x2d), Is.EqualTo("X"), "a keyboard key keeps its name");
        Assert.That(k.GetKeyName(0), Is.EqualTo(""), "no key");
        k.PadFeature = () => false;
        Assert.That(k.GetKeyName(GamePadKeys.North), Is.EqualTo("Y"), "feature off: the name");
    }

    // The pad icons are the art of a physical button: component_v1.gfx draws export_icon_key_xbox_{a,b,x,y} as the south / east /
    // west / north face button and export_icon_key_dual_{a,b,x,y} as the DualShock's Square / Cross / Circle / Triangle. The SDL
    // JoyButton index of the button each icon shows, per layout (Godot: 0 south, 1 east, 2 west, 3 north; the south one is the
    // Cross, the east the Circle, the west the Square on a DualShock).
    static int ButtonOfIcon(string layout, string icon) => (layout, icon) switch
    {
        ("xbox", "a") => 0, ("xbox", "b") => 1, ("xbox", "x") => 2, ("xbox", "y") => 3,
        ("dual", "b") => 0, ("dual", "x") => 1, ("dual", "a") => 2, ("dual", "y") => 3,
        (_, "back") => 4, (_, "start") => 6, (_, "fa") => 7, (_, "fb") => 8, (_, "lb") => 9, (_, "rb") => 10,
        (_, "dup") => 11, (_, "ddown") => 12, (_, "dleft") => 13, (_, "dright") => 14,
        (_, "lt" or "rt" or "lsleft" or "lsright" or "lsup" or "lsdown" or "rsleft" or "rsright" or "rsup" or "rsdown") => -1,   // axes
        _ => -2,
    };

    static string[] IconsOf(string html)
    {
        var l = new System.Collections.Generic.List<string>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "export_icon_key_(?:xbox|dual)_([a-z]+)"))
            l.Add(m.Groups[1].Value);
        return l.ToArray();
    }

    // Every action with a pad row, both layouts: the button the key table reads for the row (ButtonOfKey) is the button its prompt
    // draws (GetKeyName), for a single key and for each part of a combo
    [TestCase(PadKinds.XInput, "xbox")]
    [TestCase(PadKinds.Dual, "dual")]
    [GameData]
    public void EveryPadBindingsPromptDrawsTheButtonThatIsRead(int kind, string layout)
    {
        var k = new KeyTable(new PackSet(DataSets.Dir()), "en");
        Assert.That(k.LoadDefaultPadKeys(kind), Is.True);
        k.PadFeature = () => true;
        k.PadKind = () => kind;
        var bound = new System.Collections.Generic.List<int>();
        k.GetBoundPadKeys(bound);
        Assert.That(bound.Count, Is.GreaterThan(30), "the default pad table's rows");
        var bad = new System.Collections.Generic.List<string>();
        foreach (int key in bound)
        {
            var parts = key > 0xff
                ? new[] { ((key >> 8) & 0xff) + 0x91, (key & 0xff) + 0x91 }
                : new[] { key };
            var icons = IconsOf(k.GetKeyName(key));
            Assert.That(icons.Length, Is.EqualTo(parts.Length), $"icons of key {key:x}");
            for (int i = 0; i < parts.Length; i++)
            {
                int shown = ButtonOfIcon(layout, icons[i]);
                int read = GamePadKeys.ButtonOfKey(parts[i], kind);
                if (shown != read) bad.Add($"action {k.GetKeyAction(key)} key {key:x} part {parts[i]:x}: reads JoyButton {read}, prompt draws {icons[i]} (JoyButton {shown})");
            }
        }
        Assert.That(bad, Is.Empty, layout);
    }

    // Every bound key of the login's default load, DefaultKey.xml plus the pad file of the kind found then (OnKeyTable mode 0), after
    // the pad is turned on with the pad that is there (SetGamePadEnabled's pad file check): each pad key's prompt draws the button
    // that reads it, each part of a combo too, and each keyboard key keeps its keyboard name. The login kind differing from the pad
    // (pad option off or no pad found at the first login, another pad later) is GitHub issue #128's way to the wrong layout
    [TestCase(PadKinds.XInput, PadKinds.XInput, "xbox")]
    [TestCase(PadKinds.Dual, PadKinds.Dual, "dual")]
    [TestCase(PadKinds.None, PadKinds.Dual, "dual")]
    [TestCase(PadKinds.XInput, PadKinds.Dual, "dual")]
    [TestCase(PadKinds.Dual, PadKinds.XInput, "xbox")]
    [TestCase(PadKinds.None, PadKinds.XInput, "xbox")]
    [GameData]
    public void EveryDefaultBoundKeyPromptsTheButtonThatReadsIt(int kindAtLogin, int padKind, string layout)
    {
        var k = new KeyTable(new PackSet(DataSets.Dir()), "en");
        k.Apply(UiFixture.NewCharacterKeyTable(), () => kindAtLogin);
        k.LoadDefaultPadKeysIfUnset(padKind);
        k.PadFeature = () => true;
        k.PadKind = () => padKind;
        int pad = 0, board = 0;
        var bad = new System.Collections.Generic.List<string>();
        foreach (var b in k.SnapshotBindings())
        {
            if (b.Code == 0) continue;
            var icons = IconsOf(k.GetKeyName(b.Key));
            if (!KeyTable.IsGamepadKey(b.Key))
            {
                board++;
                if (icons.Length != 0 || k.GetKeyName(b.Key).Length == 0) bad.Add($"keyboard key {b.Key:x} action {b.Code}: name '{k.GetKeyName(b.Key)}'");
                continue;
            }
            pad++;
            var parts = b.Key > 0xff ? new[] { ((b.Key >> 8) & 0xff) + 0x91, (b.Key & 0xff) + 0x91 } : new[] { b.Key };
            if (icons.Length != parts.Length) { bad.Add($"pad key {b.Key:x}: {icons.Length} icons for {parts.Length} parts"); continue; }
            for (int i = 0; i < parts.Length; i++)
            {
                int shown = ButtonOfIcon(layout, icons[i]), read = GamePadKeys.ButtonOfKey(parts[i], padKind);
                if (shown != read) bad.Add($"action {b.Code} key {b.Key:x} part {parts[i]:x}: reads JoyButton {read}, prompt draws {icons[i]} (JoyButton {shown})");
            }
        }
        Assert.That(pad, Is.GreaterThan(30), "pad rows");
        Assert.That(board, Is.GreaterThan(30), "keyboard rows");
        Assert.That(bad, Is.Empty, layout);
        Assert.That(GamePadKeys.ButtonOfKey(k.FindKeyByActionAndPriority(ActionTooltipController.ActionKeyCode, 2), padKind), Is.EqualTo(2),
            "interact on the west button (Square / X)");
        Assert.That(GamePadKeys.ButtonOfKey(k.FindKeyByActionAndPriority(0x493e1, 2), padKind), Is.EqualTo(0), "jump on the south (Cross / A)");
        Assert.That(GamePadKeys.ButtonOfKey(k.FindKeyByActionAndPriority(0x49409, 2), padKind), Is.EqualTo(1), "cancel on the east (Circle / B)");
    }

    // GitHub issue #128: on a PlayStation pad the interact prompt named the Circle while the Square did it
    [Test]
    [GameData]
    public void DualShockInteractIsTheSquareAndItsPromptIsTheSquareArt()
    {
        var k = new KeyTable(new PackSet(DataSets.Dir()), "en");
        Assert.That(k.LoadDefaultPadKeys(PadKinds.Dual), Is.True);
        k.PadFeature = () => true;
        k.PadKind = () => PadKinds.Dual;
        int interact = k.FindKeyByActionAndPriority(ActionTooltipController.ActionKeyCode, 2);
        Assert.That(GamePadKeys.ButtonOfKey(interact, PadKinds.Dual), Is.EqualTo(2), "SDL's west button is the Square");
        Assert.That(GamePadKeys.KeyOfButton(2, PadKinds.Dual), Is.EqualTo(interact));
        Assert.That(k.GetKeyName(interact), Does.StartWith("<Img Src='export_icon_key_dual_a'"), "the Square art");
        int jump = k.FindKeyByActionAndPriority(0x493e1, 2), cancel = k.FindKeyByActionAndPriority(0x49409, 2);
        Assert.That(GamePadKeys.ButtonOfKey(jump, PadKinds.Dual), Is.EqualTo(0), "jump: the Cross");
        Assert.That(GamePadKeys.ButtonOfKey(cancel, PadKinds.Dual), Is.EqualTo(1), "cancel: the Circle");
    }

    // The client's own two default tables, read without the icon art: the same action sits on the same physical button on an Xbox
    // pad (DefaultXboxKey, kind 1) and on a PlayStation pad (DefaultPSKey, kind 2), so the JoyButton each reads must be equal
    [TestCase(0x493e1, 0, "jump")]
    [TestCase(0x493e2, 2, "interact")]
    [TestCase(0x49409, 1, "cancel")]
    [GameData]
    public void XboxAndPlayStationDefaultTablesPutAnActionOnTheSameJoyButton(int action, int joyButton, string what)
    {
        int Button(int kind)
        {
            var k = new KeyTable(new PackSet(DataSets.Dir()), "en");
            Assert.That(k.LoadDefaultPadKeys(kind), Is.True);
            int key = k.FindKeyByActionAndPriority(action, 2);
            Assert.That(key, Is.Not.EqualTo(0), $"{what} in the default table of kind {kind}");
            return GamePadKeys.ButtonOfKey(key, kind);
        }
        Assert.That(Button(PadKinds.Dual), Is.EqualTo(Button(PadKinds.XInput)), what);
        Assert.That(Button(PadKinds.XInput), Is.EqualTo(joyButton), what + ": SDL south 0, east 1, west 2");
    }

    // Any pad joining or leaving can change the kind (DetectGamePad runs on every device change): a DualShock first, an Xbox pad
    // beside it afterwards must switch the layout, and the Xbox pad leaving must switch it back
    [Test]
    public void PadKindIsReadAgainWhenAnyPadConnectsOrLeaves()
    {
        var pads = new System.Collections.Generic.List<string> { "PS4 Controller" };
        int reads = 0;
        var cache = new PadKindCache(() => { reads++; return pads; });
        Assert.That(cache.Kind, Is.EqualTo(PadKinds.Dual));
        Assert.That(cache.Kind, Is.EqualTo(PadKinds.Dual));
        Assert.That(reads, Is.EqualTo(1), "kept until a pad event");
        pads.Add("Xbox 360 Controller");
        cache.OnConnection(1, true);
        Assert.That(cache.Kind, Is.EqualTo(PadKinds.XInput), "an Xbox pad as device 1");
        pads.RemoveAt(1);
        cache.OnConnection(1, false);
        Assert.That(cache.Kind, Is.EqualTo(PadKinds.Dual), "device 1 left");
        pads.Clear();
        cache.OnConnection(0, false);
        Assert.That(cache.Kind, Is.EqualTo(PadKinds.XInput), "no pad");
    }

    [Test]
    public void ButtonAndKeyMapsAreInversesInBothLayouts()
    {
        foreach (int kind in new[] { PadKinds.XInput, PadKinds.Dual })
            for (int b = 0; b <= 14; b++)
                if (GamePadKeys.KeyOfButton(b, kind) is var key and not 0)
                    Assert.That(GamePadKeys.ButtonOfKey(key, kind), Is.EqualTo(b), $"kind {kind} button {b}");
    }

    [Test]
    [GameData]
    public void DpadWithL2HeldGivesTheQuickSlotComboNotTheWindowKey()
    {
        var k = XboxKeys();
        var p = Pad(k);
        var pressed = new System.Collections.Generic.List<int>();
        p.Update(true, Bits(L2), 0, 0, 0, 0);
        p.PressedKeys(pressed);
        Assert.That(pressed, Is.Empty, "L2 is a prefix-only row (800001)");
        p.Update(true, Bits(L2, DpadLeft), 0, 0, 0, 0);
        p.PressedKeys(pressed);
        Assert.That(pressed, Is.EqualTo(new[] { KeyTable.MakeCombineKey(L2, DpadLeft, 0xf0) }));
        Assert.That(p.IsKeyDownGated(DpadLeft), Is.False, "the bare d-pad key reads up under the modifier");
        p.Update(true, 0, 0, 0, 0, 0);
        p.Update(true, Bits(DpadRight), 0, 0, 0, 0);
        p.PressedKeys(pressed);
        Assert.That(pressed, Is.EqualTo(new[] { DpadRight }), "the bare d-pad key: its window row (400001)");
    }

    [Test]
    [GameData]
    public void ModifierWithItsOwnActionPressesAloneAndHeldModifierIsReported()
    {
        var k = XboxKeys();
        var p = Pad(k);
        var events = new System.Collections.Generic.List<(int, bool)>();
        p.ModifiedKeySelect += (key, on) => events.Add((key, on));
        var pressed = new System.Collections.Generic.List<int>();
        p.Update(true, Bits(R1), 0, 0, 0, 0);
        p.PressedKeys(pressed);
        Assert.That(pressed, Is.EqualTo(new[] { R1 }), "R1 is pickup (300003), not prefix-only");
        Assert.That(p.IsActionKeyDown(0x493e3), Is.True);
        p.Update(true, 0, 0, 0, 0, 0);
        p.PressedKeys(pressed);
        p.Update(true, Bits(L1), 0, 0, 0, 0);
        p.PressedKeys(pressed);
        Assert.That(pressed, Is.Empty);
        p.Update(true, Bits(L1, South), 0, 0, 0, 0);
        p.PressedKeys(pressed);
        Assert.That(pressed, Is.EqualTo(new[] { KeyTable.MakeCombineKey(L1, South, 0xf0) }));
        Assert.That(p.IsActionKeyDown(0x493e1), Is.False, "no jump while L1 holds South");
        p.Update(true, 0, 0, 0, 0, 0);
        p.PressedKeys(pressed);
        Assert.That(events, Is.EqualTo(new[] { (R1, true), (R1, false), (L1, true), (L1, false) }));
        p.Update(true, Bits(South), 0, 0, 0, 0);
        Assert.That(p.IsActionKeyDown(0x493e1), Is.True, "jump 300001");
    }

    /// <summary>A window drawn by the engine has the focus: its keys reach no gated read, nor do the combos of them; the left stick walks on.</summary>
    [Test]
    public void AWindowWithTheFocusTakesItsKeysOutOfTheField()
    {
        var p = Pad();
        p.WindowFocus = true;
        p.Update(true, Bits(South, DpadLeft, L2, GamePadKeys.Start), 0, -127, 0, 127);
        foreach (int key in new[] { South, DpadLeft, L2, PadInput.RightStickDown })
            Assert.That((p.IsKeyDownGated(key), p.WasKeyPressedGated(key)), Is.EqualTo((false, false)), "key " + key);
        Assert.That(p.IsKeyDownGated(PadInput.LeftStickUp), Is.True);
        Assert.That(p.WasKeyPressed(GamePadKeys.Start) && p.WasKeyPressed(South), Is.True, "the plain reads see all");
        p.Clear();
        p.WindowFocus = false;
        p.Update(true, Bits(South), 0, 0, 0, 0);
        Assert.That(p.WasKeyPressedGated(South), Is.True, "without the focus as before");
    }

    /// <summary>The press that closed the window does nothing in the field while it is still held, nor when it is let go.</summary>
    [Test]
    public void AKeyHeldWhenTheFocusGoesStaysTakenUntilItIsUp()
    {
        var p = Pad();
        p.WindowFocus = true;
        p.Update(true, Bits(South), 0, 0, 0, 0);
        p.WindowFocus = false;
        Assert.That((p.IsKeyDownGated(South), p.WasKeyPressedGated(South)), Is.EqualTo((false, false)));
        p.Update(true, Bits(South, DpadLeft), 0, 0, 0, 0);
        Assert.That((p.IsKeyDownGated(South), p.IsKeyDownGated(DpadLeft)), Is.EqualTo((false, true)), "a key pressed after it counts");
        p.Update(true, 0, 0, 0, 0, 0);
        Assert.That(p.WasKeyReleasedGated(South), Is.False);
        p.Update(true, 0, 0, 0, 0, 0);
        p.Update(true, Bits(South), 0, 0, 0, 0);
        Assert.That(p.WasKeyPressedGated(South), Is.True);
    }

    /// <summary>The press that only brings a window's mark back is the window's from its first read on: the own player reads the pad
    /// before the window does.</summary>
    [Test]
    public void APressAWindowWaitsForIsNoneOfTheField()
    {
        var p = Pad();
        p.Update(true, Bits(DpadLeft), 0, 0, 0, 0);
        p.WindowWaits(true, true);
        p.Update(true, Bits(DpadLeft, South, GamePadKeys.Start), 0, 0, 0, 0);
        Assert.That((p.IsKeyDownGated(South), p.WasKeyPressedGated(South), p.WasKeyPressed(South)), Is.EqualTo((false, false, true)));
        Assert.That((p.IsKeyDownGated(DpadLeft), p.WasKeyPressedGated(GamePadKeys.Start)), Is.EqualTo((true, true)), "held before, and no button of a window");
        p.WindowWaits(false, true);
        p.Update(true, 0, 0, 0, 0, 0);
        p.Update(true, Bits(South, GamePadKeys.RightStick), 0, 0, 0, 0);
        Assert.That((p.WasKeyPressedGated(South), p.WasKeyPressedGated(GamePadKeys.RightStick)), Is.EqualTo((true, false)));
        p.WindowWaits(false, false);
        p.Update(true, 0, 0, 0, 0, 0);
        p.Update(true, Bits(GamePadKeys.RightStick), 0, 0, 0, 0);
        Assert.That(p.WasKeyPressedGated(GamePadKeys.RightStick), Is.True);
    }

    /// <summary>The stick that scrolled a window does not turn the camera when the window closes under it.</summary>
    [Test]
    public void AStickHeldWhenTheFocusGoesStaysTakenUntilItIsCentred()
    {
        var p = Pad();
        p.WindowFocus = true;
        p.Update(true, 0, 0, 0, 0, 127);
        p.WindowFocus = false;
        p.Update(true, 0, 0, 0, 0, 100);
        Assert.That((p.IsKeyDownGated(PadInput.RightStickDown), p.IsKeyDownGated(PadInput.RightStickUp)), Is.EqualTo((false, false)));
        p.Update(true, 0, 0, 0, 0, 0);
        p.Update(true, 0, 0, 0, 0, 127);
        Assert.That(p.IsKeyDownGated(PadInput.RightStickDown), Is.True);
    }
}
