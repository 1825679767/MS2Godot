using System;

namespace Ms2.Ui;

/// <summary>
/// The game pad's side of MS2InputService (ms2inputservice.cpp): one frame's pad state (NiInputGamePad's buttons and stick axes,
/// current and last) and the key reads the key table and the own player make over it. Key ids as <see cref="GamePadKeys"/>:
/// 0x92..0xa1 are the pad's buttons (NiInputGamePad::Button = key - 0x92), 0xa3..0xaa the sticks' directions (IsKeyDown
/// @0x140d8c920, :899-971: 0xa3 / 0xa4 the left stick's axis 0x10001 below / above 0, 0xa5 / 0xa6 its axis 0x10002 (below 0 is
/// up), 0xa7..0xaa the right stick's 0x20001 / 0x20002 the same way), and a combo key packs two pad keys
/// (<see cref="KeyTable.MakeCombineKey"/>, mode 0xf0 / 0xf1). The axes are NiInputGamePad's -127..127 (<see cref="AxisValue"/>).
/// One per process (<see cref="Shared"/>), as the client's singleton; the HUD fills it once per frame (<see cref="Update"/>).
/// </summary>
public sealed class PadInput
{
    /// <summary>The process's pad state (TSingleton&lt;MS2InputService&gt;).</summary>
    public static readonly PadInput Shared = new();

    public const int LeftStickLeft = 0xa3, LeftStickRight = 0xa4, LeftStickUp = 0xa5, LeftStickDown = 0xa6;
    public const int RightStickLeft = 0xa7, RightStickRight = 0xa8, RightStickUp = 0xa9, RightStickDown = 0xaa;

    /// <summary>The setting rows of the pad's own keys (DefaultXboxKey.xml / DefaultPSKey.xml type 3): the left and right
    /// click of the pad cursor (0xc3506 / 0xc3505, OnTick :167-196) and the cursor mode switch (0xc3507, :197-202).</summary>
    public const long LeftClickSetting = 0xc3506, RightClickSetting = 0xc3505, CursorModeSetting = 0xc3507;

    /// <summary>A Godot stick value inside this radius on its axis reads 0. NiInputGamePad keeps its dead zone in the engine
    /// (not in the client's code); this keeps a resting stick from reading as a direction. The pad dead zone option sets it
    /// (<see cref="Ms2.Formats.Options.PadOptions.DeadZoneOf"/>); <see cref="DefaultDeadZone"/> without it.</summary>
    public static float DeadZone = DefaultDeadZone;

    /// <summary>The dead zone before the option.</summary>
    public const float DefaultDeadZone = Ms2.Formats.Options.PadOptions.DefaultDeadZone;

    /// <summary>
    /// Right-stick Y scroll cadence in cursor mode (intentional improvement over MS2InputService::OnTick @0x140d8a880,
    /// ms2inputservice.cpp:158-200, which emits no mouse wheel): one notch immediately on deflection, then repeats after
    /// <see cref="ScrollInitialDelay"/> at an interval scaled by stick deflection from <see cref="ScrollSlowInterval"/>
    /// (just past <see cref="DeadZone"/>) down to <see cref="ScrollFastInterval"/> (full deflection).
    /// </summary>
    public const float ScrollInitialDelay = 0.22f, ScrollSlowInterval = 0.22f, ScrollFastInterval = 0.06f;

    /// <summary>
    /// Shoulder-held cursor speed multipliers in cursor mode (intentional improvement over MS2InputService::OnTick
    /// @0x140d8a880, ms2inputservice.cpp:162-166, which moves at a single fixed sensitivity): holding R1 speeds the cursor
    /// up, holding L1 slows it down for precise aiming, and holding both or neither keeps 1.0x.
    /// </summary>
    public const float CursorFastScale = 2.25f, CursorPreciseScale = 0.35f;

    uint buttons, lastButtons;                       // bit (key - 0x92)
    int lh, lv, rh, rv, lastLh, lastLv, lastRh, lastRv;
    int mh, mv, lastMh, lastMv;                      // the left stick's round dead zone values (SetLeftStickRound), the move's
    bool leftDown, rightDown;                        // m_nLeftDown / m_nRightDown
    bool releaseLeft, releaseRight;                  // a held click a Clear let go, its up not given yet
    float cursorRestX, cursorRestY;
    int scrollDir;                                   // -1 down, +1 up, 0 centred
    float scrollWait;                                // seconds until next repeat wheel notch

    /// <summary>A pad is there (m_spGamePad): with none every key reads up.</summary>
    public bool Present { get; private set; }

    /// <summary>g_bAppActive: the gated reads give nothing while the window has no focus.</summary>
    public bool AppActive = true;

    /// <summary>The key table the gated reads ask for a modifier's action (GetKeyTable()).</summary>
    public KeyTable Keys;

    /// <summary>m_nCursorMode: the left stick moves the mouse cursor (<see cref="TickCursor"/>).</summary>
    public bool CursorMode { get; private set; }

    /// <summary>Port extension: the pad radial menu (<see cref="PadRadial"/>) is up. Its keys (the held button, the right stick
    /// that picks and the d-pad left and right that turn pages) read up for the gated reads, so the camera, the d-pad's
    /// actions and the button's own action stay still while it is open.</summary>
    public bool RadialOpen;

    /// <summary>A key the open radial menu takes (<see cref="RadialOpen"/>).</summary>
    public static bool IsRadialKey(int key) => key is PadRadial.Button or GamePadKeys.DpadLeft or GamePadKeys.DpadRight
        or RightStickLeft or RightStickRight or RightStickUp or RightStickDown;

    /// <summary>Port extension: a window drawn by the engine has the pad's focus (<see cref="Pad.PadFocus"/>). The keys it is used with
    /// read up for the gated reads, so they reach no quick slot, menu or attack; the left stick still walks. A key that is still held
    /// when the focus goes stays taken until it is up, so the press that closed the window does nothing in the field.</summary>
    public bool WindowFocus
    {
        get => windowFocus;
        set
        {
            if (windowFocus && !value) { heldBack |= buttons & WindowButtons; stickBack |= rv != 0; }
            windowFocus = value;
        }
    }
    bool windowFocus, stickBack;
    uint heldBack, waits;

    /// <summary>An open window's mark is hidden and the next press only brings it back: that press is the window's from its first
    /// read on, which is the own player's move and comes before the window's.</summary>
    /// <param name="any">Any of the window's buttons brings it; else, with <paramref name="next"/>, only the one for the next window.</param>
    public void WindowWaits(bool any, bool next) => waits = any ? WindowButtons : next ? ButtonBit(GamePadKeys.RightStick) : 0;

    // every button but the left stick's press, start and select: those are the game's radial menu, pad menu and cursor mode
    static readonly uint WindowButtons = 0xffffu & ~(ButtonBit(GamePadKeys.LeftStick) | ButtonBit(GamePadKeys.Start) | ButtonBit(GamePadKeys.Select));

    /// <summary>A key a window with the focus takes now (<see cref="WindowFocus"/>), also as one of a combo's two.</summary>
    bool WindowTakes(int key)
    {
        if (!windowFocus && heldBack == 0 && !stickBack) return false;
        if (IsComboKey(key, out int first, out int second)) return WindowTakes(first) || WindowTakes(second);
        uint bit = ButtonBit(key);
        return ((windowFocus ? WindowButtons : heldBack) & bit) != 0 || (windowFocus || stickBack) && key is RightStickUp or RightStickDown;
    }

    /// <summary>m_nHeldKey: the modifier (L1, L2, R1, R2) the gated press read last saw held, -1 for none.</summary>
    public int HeldModifier { get; private set; } = -1;

    /// <summary>UIMainPlayerInfo::ShowModifiedKeySelect(key, on) (ms2inputservice.cpp:277-308): the held modifier changed.</summary>
    public event Action<int, bool> ModifiedKeySelect;

    /// <summary>One frame's read of the pad: the current state becomes the last (NiInputGamePad's per-frame update).
    /// <paramref name="pressedButtons"/> has bit (key - 0x92) set per held button; the axes are -127..127.
    /// With <paramref name="present"/> false (the pad pulled) the state is cleared as <see cref="Clear"/> does, the cursor mode kept.</summary>
    public void Update(bool present, uint pressedButtons, int leftH, int leftV, int rightH, int rightV)
    {
        heldBack &= buttons;    // of a key that was up already a frame ago nothing is left to keep back
        stickBack &= rv != 0;
        lastButtons = buttons; lastLh = lh; lastLv = lv; lastRh = rh; lastRv = rv; lastMh = mh; lastMv = mv;
        if (!present) { Clear(keepCursorMode: true); return; }
        Present = true;
        buttons = pressedButtons;
        heldBack |= buttons & ~lastButtons & waits;
        lh = leftH; lv = leftV; rh = rightH; rv = rightV;
        mh = leftH; mv = leftV;   // until SetLeftStickRound gives the round values, the move's values are the axis values
    }

    /// <summary>
    /// The left stick's move values with a round dead zone (not in the original; the movement option "original stick dead zone"
    /// off): the Godot stick (-1..1) reads 0 only while its distance from the centre is inside <see cref="DeadZone"/>, so the
    /// direction turns smoothly through the axes. The per-axis dead zone (<see cref="AxisValue"/>) zeroes the smaller axis below
    /// <see cref="DeadZone"/>, which snaps every direction within about 11.5 degrees of an axis onto it. Call after
    /// <see cref="Update"/> in the same frame; the axis values (stick keys, cursor, scroll, the sign flip test) stay per axis.
    /// </summary>
    public void SetLeftStickRound(float h, float v)
    {
        if (!Present) return;
        if (!(h * h + v * v >= DeadZone * DeadZone)) { mh = mv = 0; return; }
        mh = Math.Clamp((int)MathF.Round(h * 127f), -127, 127);
        mv = Math.Clamp((int)MathF.Round(v * 127f), -127, 127);
    }

    /// <summary>Merges button bits latched before the first poll frame into the current frame's button mask so a press
    /// that arrived and released while the front-end pad host's deferred add was pending is not dropped.</summary>
    public void MergePressedButtons(uint bits)
    {
        if (bits == 0) return;
        Present = true;
        buttons |= bits;
    }

    /// <summary>
    /// No pad (SetGamePadEnabled(false) clears m_spGamePad): every key up, no edges, the cursor mode off. A click the cursor mode
    /// still holds is left for its up (<see cref="TakeClickRelease"/>), so the control that got the down gets its up. A pulled pad
    /// keeps the cursor mode (<paramref name="keepCursorMode"/>): the client's m_nCursorMode changes only in ToggleCursorMode, so
    /// the mode is back when the pad is.
    /// </summary>
    public void Clear(bool keepCursorMode = false)
    {
        Present = false;
        buttons = lastButtons = heldBack = waits = 0;
        stickBack = false;
        lh = lv = rh = rv = lastLh = lastLv = lastRh = lastRv = 0;
        mh = mv = lastMh = lastMv = 0;
        LetGoClicks();
        if (!keepCursorMode) CursorMode = false;
        cursorRestX = cursorRestY = 0;
        scrollDir = 0; scrollWait = 0;
        if (HeldModifier != -1) { int k = HeldModifier; HeldModifier = -1; ModifiedKeySelect?.Invoke(k, false); }
    }

    /// <summary>The clicks the cursor mode holds are let go: their ups wait in <see cref="TakeClickRelease"/>.</summary>
    public void LetGoClicks()
    {
        releaseLeft |= leftDown; releaseRight |= rightDown;
        leftDown = rightDown = false;
    }

    /// <summary>The mouse buttons a <see cref="Clear"/> let go while the cursor mode held them down: each is given once.</summary>
    public bool TakeClickRelease(out bool left, out bool right)
    {
        left = releaseLeft; right = releaseRight;
        releaseLeft = releaseRight = false;
        return left || right;
    }

    /// <summary>A click is held, or one a <see cref="Clear"/> let go still waits for its up (<see cref="TakeClickRelease"/>).</summary>
    public bool ClickPending => leftDown || rightDown || releaseLeft || releaseRight;

    /// <summary>NiInputGamePad's stick value of a Godot axis value (-1..1): 0 inside <see cref="DeadZone"/>, else -127..127.</summary>
    public static int AxisValue(float godot)
    {
        if (!(Math.Abs(godot) >= DeadZone)) return 0;
        return Math.Clamp((int)MathF.Round(godot * 127f), -127, 127);
    }

    /// <summary>The bit of a button key for <see cref="Update"/>; 0 for a key that is no button.</summary>
    public static uint ButtonBit(int key) => key > 0x91 && key < 0xa2 ? 1u << (key - 0x92) : 0;

    static bool IsButton(int key) => key > 0x91 && key < 0xa2;

    // the axis a stick key reads (current, last) and its side (-1 below 0, 1 above)
    bool StickAxis(int key, out int now, out int last, out int sign)
    {
        sign = (key & 1) == 1 ? -1 : 1;   // 0xa3, 0xa5, 0xa7, 0xa9 below 0
        switch (key)
        {
            case 0xa3: case 0xa4: now = lh; last = lastLh; return true;
            case 0xa5: case 0xa6: now = lv; last = lastLv; return true;
            case 0xa7: case 0xa8: now = rh; last = lastRh; return true;
            case 0xa9: case 0xaa: now = rv; last = lastRv; return true;
        }
        now = last = 0;
        return false;
    }

    /// <summary>MS2InputService::IsKeyDown's pad part (@0x140d8c920, :928-966): a button held, or a stick off centre to the key's side.</summary>
    public bool IsKeyDown(int key)
    {
        if (!Present) return false;
        if (IsButton(key)) return (buttons & ButtonBit(key)) != 0;
        return StickAxis(key, out int now, out _, out int sign) && now * sign > 0;
    }

    /// <summary>WasKeyPressed's pad part (@0x140d8cd50, :1000-1069): a button went down this frame, or a stick that was centred
    /// last frame is off to the key's side now.</summary>
    public bool WasKeyPressed(int key)
    {
        if (!Present) return false;
        if (IsButton(key)) { uint b = ButtonBit(key); return (buttons & b) != 0 && (lastButtons & b) == 0; }
        return StickAxis(key, out int now, out int last, out int sign) && last == 0 && now * sign > 0;
    }

    /// <summary>WasKeyReleased's pad part (@0x140d8d2d0): a button went up this frame, or a stick that was off to the key's side
    /// last frame is centred now.</summary>
    public bool WasKeyReleased(int key)
    {
        if (!Present) return false;
        if (IsButton(key)) { uint b = ButtonBit(key); return (buttons & b) == 0 && (lastButtons & b) != 0; }
        return StickAxis(key, out int now, out int last, out int sign) && last * sign > 0 && now == 0;
    }

    /// <summary>A combo key's two keys (Unk_PackedKey: byte 2 0xf0 / 0xf1, byte 1 the first key - 0x91, byte 0 the second).</summary>
    public static bool IsComboKey(int key, out int first, out int second)
    {
        int mode = (key >> 16) & 0xff;
        first = ((key >> 8) & 0xff) + 0x91;
        second = (key & 0xff) + 0x91;
        return mode == 0xf0 || mode == 0xf1;
    }

    /// <summary>IsComboKeyDown (@0x140d8b600, :501-516): 0 for a key that is no combo, 1 when its first and second keys are
    /// down, else -1.</summary>
    public int IsComboKeyDown(int key)
    {
        if (!IsComboKey(key, out int first, out int second)) return 0;
        return IsKeyDown(first) && IsKeyDown(second) ? 1 : -1;
    }

    /// <summary>WasComboKeyPressed (@0x140d8b6a0): the first key down and the second pressed this frame.</summary>
    public int WasComboKeyPressed(int key)
    {
        if (!IsComboKey(key, out int first, out int second)) return 0;
        return IsKeyDown(first) && WasKeyPressed(second) ? 1 : -1;
    }

    /// <summary>WasComboKeyReleased (@0x140d8b740): both keys released this frame.</summary>
    public int WasComboKeyReleased(int key)
    {
        if (!IsComboKey(key, out int first, out int second)) return 0;
        return WasKeyReleased(first) && WasKeyReleased(second) ? 1 : -1;
    }

    // keytable FUN_141430b10: the modifier's action is one of the prefix-only rows (800001-800003)
    bool ModifierActsAlone(int modifier)
    {
        long action = Keys?.GetKeyAction(modifier) ?? 0;
        return action != 0 && !KeyTable.IsPrefixOnlyAction(action);
    }

    /// <summary>
    /// IsKeyDownGated (@0x140d8ac50, :234-259) for a pad key: a held combo is down; else, unless <paramref name="allowGroup"/>,
    /// while a modifier (L1 0x96 .. R2 0x99, the first held one) is held a pad button reads up, but for that modifier itself when
    /// its own action is not a prefix-only row; else the key as it is.
    /// </summary>
    public bool IsKeyDownGated(int key, bool allowGroup = false)
    {
        if (!AppActive) return false;
        if (CursorMode && (key == RightStickUp || key == RightStickDown)) return false;
        if (RadialOpen && IsRadialKey(key) || WindowTakes(key)) return false;
        if (IsComboKeyDown(key) == 1) return true;
        if (!allowGroup && IsButton(key))
        {
            for (int m = GamePadKeys.L1; m <= GamePadKeys.R2; m++)
            {
                if (!IsKeyDown(m) || WindowTakes(m)) continue;
                return m == key && ModifierActsAlone(m);
            }
        }
        return IsKeyDown(key);
    }

    /// <summary>
    /// WasKeyPressedGated (@0x140d8ad60, :263-315) for a pad key: a combo pressed; else while a modifier is held a pad button
    /// reads no press but the modifier's own press when its action is not a prefix-only row. The first held modifier is kept
    /// (m_nHeldKey): a change raises <see cref="ModifiedKeySelect"/> off for the old one and on for the new one, and a
    /// modifier let go before the held one is found raises it off.
    /// </summary>
    public bool WasKeyPressedGated(int key)
    {
        if (!AppActive) return false;
        if (CursorMode && (key == RightStickUp || key == RightStickDown)) return false;
        if (RadialOpen && IsRadialKey(key) || WindowTakes(key)) return false;
        if (WasComboKeyPressed(key) == 1) return true;
        if (IsButton(key))
        {
            for (int m = GamePadKeys.L1; m <= GamePadKeys.R2; m++)
            {
                if (IsKeyDown(m) && !WindowTakes(m))
                {
                    if (HeldModifier != m)
                    {
                        if (HeldModifier != -1) { int old = HeldModifier; HeldModifier = -1; ModifiedKeySelect?.Invoke(old, false); }
                        HeldModifier = m;
                        ModifiedKeySelect?.Invoke(m, true);
                    }
                    return m == key && ModifierActsAlone(m) && WasKeyPressed(m);
                }
                if (HeldModifier == m) { HeldModifier = -1; ModifiedKeySelect?.Invoke(m, false); }
            }
        }
        return WasKeyPressed(key);
    }

    /// <summary>WasKeyReleasedGated (@0x140d8af70, :319-335): a combo released; else no pad button release while a modifier is held.</summary>
    public bool WasKeyReleasedGated(int key)
    {
        if (!AppActive) return false;
        if (CursorMode && (key == RightStickUp || key == RightStickDown)) return false;
        if (RadialOpen && IsRadialKey(key) || WindowTakes(key)) return false;
        if (WasComboKeyReleased(key) == 1) return true;
        if (IsButton(key))
            for (int m = GamePadKeys.L1; m <= GamePadKeys.R2; m++)
                if (IsKeyDown(m) && !WindowTakes(m)) return false;
        return WasKeyReleased(key);
    }

    /// <summary>CKeyTable::IsActionKeyDown (keytable.cpp:1037-1048) over the pad: a pad key bound to the action is down (gated).</summary>
    public bool IsActionKeyDown(long action) => Present && Keys != null && Keys.IsActionKeyDown(action, isDownGated ??= k => IsKeyDownGated(k));

    /// <summary>CKeyTable::IsActionKeyPressed (keytable.cpp:1080-1092) over the pad.</summary>
    public bool IsActionKeyPressed(long action) => Present && Keys != null && Keys.IsActionKeyDown(action, wasPressedGated ??= WasKeyPressedGated);

    /// <summary>CKeyTable::IsActionKeyReleased (keytable.cpp:1094-1105) over the pad: a pad key bound to the action went up this
    /// frame (WasKeyReleasedGated).</summary>
    public bool IsActionKeyReleased(long action) => Present && Keys != null && Keys.IsActionKeyDown(action, wasReleasedGated ??= WasKeyReleasedGated);

    Func<int, bool> isDownGated, wasPressedGated, wasReleasedGated;

    readonly System.Collections.Generic.List<int> boundPadKeys = new();

    /// <summary>
    /// The pad keys with an action pressed this frame, by the gated read (<see cref="WasKeyPressedGated"/>), into
    /// <paramref name="into"/> (cleared first): UISceneGame::vfunc_13's action rows (IsActionKeyPressed) and MyPC's cast keys
    /// (mypc.cpp:1775-1810) read these. While L2 is held its d-pad press gives the L2 combo key, not the bare d-pad key, and L2
    /// itself (a prefix-only row, 800001) gives nothing. 0 B once the lists have grown.
    /// </summary>
    public void PressedKeys(System.Collections.Generic.List<int> into)
    {
        into.Clear();
        if (!Present || !AppActive || Keys == null) return;
        Keys.GetBoundPadKeys(boundPadKeys);
        for (int i = 0; i < boundPadKeys.Count; i++)
            if (WasKeyPressedGated(boundPadKeys[i])) into.Add(boundPadKeys[i]);
    }

    /// <summary>GetLeftStickXPercent / YPercent (@0x140d8c4d0 / @0x140d8c450): the left stick's axis as (int)(v / 127 * 100).</summary>
    public int LeftStickXPercent => Present ? (int)(lh / 127f * 100f) : 0;
    public int LeftStickYPercent => Present ? (int)(lv / 127f * 100f) : 0;

    /// <summary>Port extension: the right stick as -1..1, x to the right and y up (the radial menu's pick).</summary>
    public float RightStickX => Present ? rh / 127f : 0f;
    public float RightStickY => Present ? -rv / 127f : 0f;

    /// <summary>The walk test's stick percent (StateWalk with feature 0xd6: max(|x%|, |y%|)): of the axis values, or with
    /// <paramref name="round"/> of the round dead zone values (<see cref="SetLeftStickRound"/>). The values are not rescaled,
    /// so the walk and run threshold is at the same stick deflection in both.</summary>
    public int LeftStickPercent(bool round)
    {
        if (!Present) return 0;
        int h = round ? mh : lh, v = round ? mv : lv;
        return Math.Max(Math.Abs((int)(h / 127f * 100f)), Math.Abs((int)(v / 127f * 100f)));
    }

    /// <summary>
    /// Whether this frame's move keeps its direction: with <paramref name="round"/> false the original's test
    /// (<see cref="StickKeptSign"/>: dropped in a frame an axis changed sign); with it true the move is dropped only when the
    /// round dead zone direction turned back by more than a right angle since the last frame (a flick across, which the
    /// original drops too), not when it crosses an axis while turning, which the round values do without passing 0.
    /// Both paths compare only this frame's and the last <see cref="Update"/>'s stick values without mutating state, so
    /// repeated reads in the same frame agree.
    /// </summary>
    public bool StickKept(bool round) =>
        round ? Present && (long)lastMh * mh + (long)lastMv * mv >= 0 : StickKeptSign();

    /// <summary>
    /// FUN_140d8c550 (@0x140d8c550, :831-850), with feature 0xb5: false when the left stick's H or V value changed sign from
    /// the last <see cref="Update"/> frame (the move direction is dropped for that frame), true otherwise. Compares against
    /// <c>lastLh</c>/<c>lastLv</c> updated once per frame in <see cref="Update"/> rather than mutating on read, so a second
    /// read in the same frame sees the same result.
    /// </summary>
    public bool StickKeptSign() =>
        Present && (long)lastLh * lh >= 0 && (long)lastLv * lv >= 0;

    /// <summary>
    /// Unk_PCMove's left stick direction (GetLeftStickMoveDir, unit_141682f80.cpp:380-396): the stick's H and V as a unit
    /// vector, here in the movement's axes (x right, y forward: the client's x = -H with x+ left, y = -V with y+ up). False with
    /// the stick centred.
    /// </summary>
    public bool LeftStickMoveDir(out float x, out float y) => LeftStickMoveDir(false, out x, out y);

    /// <summary><see cref="LeftStickMoveDir(out float, out float)"/> of the axis values, or with <paramref name="round"/> of
    /// the round dead zone values (<see cref="SetLeftStickRound"/>).</summary>
    public bool LeftStickMoveDir(bool round, out float x, out float y)
    {
        x = y = 0;
        int h = round ? mh : lh, v = round ? mv : lv;
        if (!Present || (h == 0 && v == 0)) return false;
        float len = MathF.Sqrt((float)h * h + (float)v * v);
        x = h / len;
        y = -v / len;
        return true;
    }

    /// <summary>One <see cref="TickCursor"/> step: the cursor's move in pixels, mouse clicks, wheel notches and mode toggle.</summary>
    public struct CursorStep
    {
        public int Dx, Dy;
        public bool LeftDown, LeftUp, RightDown, RightUp;   // WM_LBUTTONDOWN 0x201 / UP 0x202, WM_RBUTTONDOWN 0x204 / UP 0x205
        public int Wheel;                                    // positive = WheelUp notches, negative = WheelDown notches (right stick Y in cursor mode)
        public bool Toggled;                                 // ToggleCursorMode ran: CursorMode is the new mode
    }

    /// <summary>
    /// Cursor speed multiplier while in cursor mode: R1 accelerates (<see cref="CursorFastScale"/>), L1 slows for fine
    /// aiming (<see cref="CursorPreciseScale"/>), and both or neither keep 1.0x. A shoulder assigned to left/right click or
    /// cursor-mode toggle is excluded so custom bindings do not double-act.
    /// </summary>
    public float CursorSpeedScale(int leftKey = 0, int rightKey = 0, int modeKey = 0)
    {
        if (!Present || !CursorMode) return 1f;
        bool fast = GamePadKeys.R1 != leftKey && GamePadKeys.R1 != rightKey && GamePadKeys.R1 != modeKey && IsKeyDown(GamePadKeys.R1);
        bool slow = GamePadKeys.L1 != leftKey && GamePadKeys.L1 != rightKey && GamePadKeys.L1 != modeKey && IsKeyDown(GamePadKeys.L1);
        if (fast == slow) return 1f;
        return fast ? CursorFastScale : CursorPreciseScale;
    }

    /// <summary>
    /// MS2InputService::OnTick's pad part (@0x140d8a880, :153-210). In cursor mode the left stick moves the cursor by
    /// (int)(H * sensitivityH), (int)(V * sensitivityV) (CWindowService::MoveCursor, relative), the buttons of the click rows
    /// post the left / right button down on their press and up on their release at the cursor (PostMouseMove), and (extending
    /// the original client) the right stick Y emits mouse wheel notches (<see cref="CursorStep.Wheel"/>) so scrollable UI lists,
    /// bags, shops, option panes, chat scrollback and world map zoom work without a mouse; outside cursor mode the right stick
    /// keeps its camera zoom bindings unchanged. Then the cursor row's button press toggles the mode (ToggleCursorMode
    /// @0x140d8bd00). The client steps once per its frame; here a step is scaled by <paramref name="frames60"/> (elapsed time in
    /// 1/60 s), its fraction carried to the next frame, so the speed does not grow with the frame rate. The keys are the rows'
    /// pad buttons (<see cref="KeyTable.FindKeyByActionAndPriority"/> with priority 2); 0 is none.
    /// </summary>
    public CursorStep TickCursor(float sensitivityH, float sensitivityV, float frames60, int leftKey, int rightKey, int modeKey)
    {
        var s = new CursorStep();
        if (!Present || !AppActive) return s;
        if (CursorMode)
        {
            float speed = CursorSpeedScale(leftKey, rightKey, modeKey);
            cursorRestX += lh * sensitivityH * speed * frames60;
            cursorRestY += lv * sensitivityV * speed * frames60;
            s.Dx = (int)cursorRestX; cursorRestX -= s.Dx;
            s.Dy = (int)cursorRestY; cursorRestY -= s.Dy;
            if (leftDown) { if (WasKeyReleased(leftKey) && IsButton(leftKey)) { s.LeftUp = true; leftDown = false; } }
            else if (IsButton(leftKey) && WasKeyPressed(leftKey)) { s.LeftDown = true; leftDown = true; }
            if (rightDown) { if (WasKeyReleased(rightKey) && IsButton(rightKey)) { s.RightUp = true; rightDown = false; } }
            else if (IsButton(rightKey) && WasKeyPressed(rightKey)) { s.RightDown = true; rightDown = true; }
            s.Wheel = TickCursorWheel(frames60 / 60f);
        }
        if (IsButton(modeKey) && WasKeyPressed(modeKey))
        {
            CursorMode = !CursorMode;
            cursorRestX = cursorRestY = 0;
            scrollDir = 0; scrollWait = 0;
            s.Toggled = true;
        }
        return s;
    }

    int TickCursorWheel(float dt)
    {
        if (rv == 0) { scrollDir = 0; scrollWait = 0; return 0; }
        int dir = rv < 0 ? 1 : -1;
        if (dir != scrollDir)
        {
            scrollDir = dir;
            scrollWait = ScrollInitialDelay;
            return dir;
        }
        if (dt <= 0f) return 0;
        scrollWait -= dt;
        if (scrollWait > 0f) return 0;
        float mag = Math.Abs(rv) / 127f;
        float t = Math.Clamp((mag - DeadZone) / (1f - DeadZone), 0f, 1f);
        float interval = ScrollSlowInterval + (ScrollFastInterval - ScrollSlowInterval) * t;
        int notches = 0;
        while (scrollWait <= 0f && notches < 4)
        {
            notches++;
            scrollWait += interval;
        }
        if (scrollWait < 0f) scrollWait = 0f;
        return dir * notches;
    }
}
