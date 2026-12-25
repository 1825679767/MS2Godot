using Godot;
using Ms2.Ui;

namespace Ms2Godot.Movement;

/// <summary>
/// Keyboard state for the local player, by the client's key actions (guideentity: moveUp 0x30d41 ... jump 0x493e1,
/// walkPress 0x493ea), read through the key table (<see cref="ActionKeyDown"/>). With table/default/defaultkey.xml arrows
/// move, C and Alt jump, comma holds walk, period holds crawl, and W, A, S and D are skill slot keys (500002, 500005, 500006, 500007), so a
/// skill on one of them is not also a move (a move held in the skill's input window would cancel it at "combo",
/// <see cref="Ms2.Ui.Skills.SkillSwingCancel"/>). The upper HUD's input-mode dialog (UIKeySettingSelectDialog) loads
/// table/default/defaultmousecontrolkey.xml instead: W, S, A, D move, Space and Alt jump, the arrows are unbound.
/// </summary>
public static class MoveInput
{
    /// <summary>
    /// Unk_PCMove reads the own player's keys (IsKeyDown @0x141682f80, IsActionKeyDown @0x141682fe0) through
    /// FUN_141683ef0 (@0x141683ef0), which gives nothing while CInputKeyHandler::FUN_14116d7a0(0xf) holds: while a text
    /// field has the focus (a movie's or an engine control's) or under a field move's loading screen
    /// (<see cref="Ms2.Ui.InputBlock"/>) the movement and jump keys are ignored.
    /// </summary>
    public static Func<bool> Blocked = () => Ui.UiFocus.IsTyping || Ms2.Ui.InputBlock.OwnKeysBlocked;

    /// <summary>The same block for the own construction guide's move buffer (<see cref="ReadGuide"/>): FUN_141683ef0 with the
    /// guide as its owner, whose terms leave out the own pc's cube mode 1 (<see cref="Ms2.Ui.InputBlock.GuideKeysBlocked"/>).</summary>
    public static Func<bool> GuideBlocked = () => Ui.UiFocus.IsTyping || Ms2.Ui.InputBlock.GuideKeysBlocked;

    /// <summary>The same block for the own mount's move buffer, which the move keys read while the pc rides (<see cref="Read"/>):
    /// FUN_141683ef0 with the ridee as its owner (<see cref="Ms2.Ui.InputBlock.RideeKeysBlocked"/>: the mount's own stun, not
    /// the rider's).</summary>
    public static Func<bool> RideBlocked = () => Ui.UiFocus.IsTyping || Ms2.Ui.InputBlock.RideeKeysBlocked;

    public struct State
    {
        public Vector2 Move;      // x = right, y = forward (camera relative), each -1 / 0 / 1
        public bool Jump;         // held
        public bool Walk;         // walkPress held
        public bool Crawl;        // the crawl action (0x493e5) held: no pad key binds it (DefaultXboxKey.xml has no row)
    }

    /// <summary>The --gamepad switch: the pad is read as with the pad option (gamepad/bGamePadUse) on (<see cref="PadPoll"/>).</summary>
    public static bool GamePad;

    static Func<long, bool?> actionKeyDown;

    /// <summary>Unk_PCMove::IsActionKeyDown: a key the key table binds to the action is down (CKeyTable::IsActionKeyDown over
    /// NiInputKeyboard::KeyIsDown). The HUD sets it to its model's key table: null (no HUD) or a null result (the HUD has
    /// no key table yet) reads DefaultKey.xml's keys. Replacing or clearing the reader drops any stored opposite-key order.</summary>
    public static Func<long, bool?> ActionKeyDown
    {
        get => actionKeyDown;
        set { actionKeyDown = value; ClearKeyOrder(); }
    }

    static bool DefaultKeyDown(long action)
    {
        static bool K(Key k) => Input.IsPhysicalKeyPressed(k);
        return action switch
        {
            KeyTable.MoveUpAction => K(Key.Up), KeyTable.MoveDownAction => K(Key.Down),
            KeyTable.MoveLeftAction => K(Key.Left), KeyTable.MoveRightAction => K(Key.Right),
            KeyTable.JumpAction => K(Key.C) || K(Key.Alt), KeyTable.WalkAction => K(Key.Comma),
            KeyTable.CrawlAction => K(Key.Period),
            KeyTable.InteractAction => K(Key.Space),
            _ => false,
        };
    }

    static bool windowFocused = true;

    /// <summary>The window focus mirror for WM_ACTIVATE (windowservice.cpp:793-843, g_bAppActive): updated by GameFlow and HudScene on
    /// ApplicationFocusIn/Out and WMWindowFocusIn/Out, combined with <see cref="Ms2.Formats.Options.SoundMix.AppActive"/>.
    /// Losing focus clears any stored opposite-key order immediately even if no <see cref="Read"/> runs while unfocused.</summary>
    internal static bool WindowFocused { get => windowFocused; set { windowFocused = value; if (!value) ClearKeyOrder(); } }

    /// <summary>Clears any stored opposite-key press order (called on key-preset swaps, focus loss, or pad handoff).</summary>
    public static void ClearKeyOrder() { keyOrder.Clear(); guideKeyOrder.Clear(); }

    /// <summary>g_bAppActive: true while the application and main window have focus. MS2InputService::IsKeyDownGated,
    /// WasKeyPressedGated, WasKeyReleasedGated, IsMouseButtonDown and GetLeftStickMoveDir (ms2inputservice.cpp:236, :265,
    /// :321, :341, :789) all return false / zero while g_bAppActive == 0.</summary>
    public static bool IsAppActive => Ms2.Formats.Options.SoundMix.Shared.AppActive && windowFocused;

    /// <summary>A key the key table binds to the action is down (<see cref="ActionKeyDown"/>): the move, jump and walk reads here
    /// and the action key's poll (FieldContents) read it, so a preset or rebind moves every one of them.</summary>
    public static bool ActionDown(long action) => IsAppActive && (ActionKeyDown?.Invoke(action) ?? DefaultKeyDown(action));

    /// <summary>
    /// CInputKeyHandler::IsActionKeyPressed (@0x14116dd30) over CKeyTable::IsActionKeyPressed (@0x14142c4b0): a key the key table
    /// binds to the action went down in this key event (the engine's key events are its "pressed this frame": the HUD gives the
    /// event's client key id to the table's walk). The HUD sets it to its model's key table: null (no HUD) or a null result (no
    /// key table yet) reads DefaultKey.xml's keys, as <see cref="ActionKeyDown"/> does.
    /// </summary>
    public static Func<long, InputEventKey, bool?> ActionKeyPressed;

    static bool DefaultKeyPressed(long action, InputEventKey e)
    {
        Key key = action switch
        {
            KeyTable.MoveUpAction => Key.Up, KeyTable.MoveDownAction => Key.Down,
            KeyTable.MoveLeftAction => Key.Left, KeyTable.MoveRightAction => Key.Right,
            KeyTable.JumpAction => Key.C, KeyTable.WalkAction => Key.Comma,
            KeyTable.CrawlAction => Key.Period,
            KeyTable.InteractAction => Key.Space,
            _ => Key.None,
        };
        return key != Key.None && e.PhysicalKeycode == key;
    }

    /// <summary>The edge read: the key event <paramref name="e"/> is a fresh press (not an echo) of a key the key table binds to
    /// the action (<see cref="ActionKeyPressed"/>); DefaultKey.xml's keys without a table answer (it has no cancel row: Esc is its system row, a fixed key read by the callers).</summary>
    public static bool ActionPressed(long action, InputEventKey e) =>
        IsAppActive && e is { Pressed: true, Echo: false } && (ActionKeyPressed?.Invoke(action, e) ?? DefaultKeyPressed(action, e));

    /// <summary>
    /// Unk_PCMove::GetMoveDirection (@0x141683290, unit_141682f80.cpp:313-317) gives no direction while the guide holds
    /// PlayerControl or PlayerMove (CGuideManager::IsRestricted 0x15 / 0x14): no key, pad or click move.
    /// </summary>
    public static bool GuideHoldsMove() => Ms2.Ui.Guide.GuideManager.Current is { } g
        && (g.IsRestricted(Ms2.Ui.Guide.GuideLimit.PlayerControl) || g.IsRestricted(Ms2.Ui.Guide.GuideLimit.PlayerMove));

    /// <summary>The jump action (0x493e1) reads through Unk_PCMove::FUN_1416840c0 (unit_141682f80.cpp:528-536), which
    /// CGuideManager::IsSkillRestricted (@0x14138c930, guideentity_1b.cpp:547-556) stops: PlayerControl holds it,
    /// PlayerMove holds only the move actions.</summary>
    static bool GuideHoldsJump() => Ms2.Ui.Guide.GuideManager.Current?.IsSkillRestricted(JumpAction) == true;

    /// <summary>The crawl action (0x493e5) reads through the same FUN_1416840c0 (StateCrawl::vfunc_8, state.cpp:1687, and the
    /// input steps that enter it, stateidle.cpp:281, statewalk.cpp:273): the guide's IsSkillRestricted holds it as it holds the jump.</summary>
    static bool GuideHoldsCrawl() => Ms2.Ui.Guide.GuideManager.Current?.IsSkillRestricted(CrawlAction) == true;

    const int JumpAction = (int)KeyTable.JumpAction, CrawlAction = (int)KeyTable.CrawlAction;

    /// <summary>
    /// A move direction while the app has the focus (g_bAppActive) is a move action key down: Unk_PCMove::IsActionKeyDown (@0x141682fe0,
    /// unit_141682f80.cpp:233-255) calls WorldService::ResetIdleTimer when CKeyTable says the key is down, after the guide's holds
    /// (FUN_1416840c0) and the input block (FUN_141683ef0) let it through; GetMoveDirection (@0x141683290, :313-338) asks for the eight move actions
    /// 0x30d41-0x30d48. The jump key is not read through it. The other users of IsActionKeyDown: the get key (0x493e3) and the attack key (0x49401) are held state in the HUD (TrackPickupKey), the camera zoom actions (300008, 300009) are polled each frame (HudScene.TickCameraZoomKeys). The console and RPG camera modes' zoom reads (consolecameramode.cpp:142, rpgcameramode.cpp:145) have no port, as no field reaches those modes: only a function cube's camera starts them (CFunctionCubeObject::UpdateCameraEffect, functioncubeobject.cpp:976-982), no placed cube in the data takes a camera (ObjectData.Camera), and the map camera runs the follow mode or the boss target mode (CameraMgr::LoadMapCamera, camera.cpp:1860-1899); the FPS and tool smooth modes built on the console mode have their own reads (fpscameramode.cpp:111, toolsmoothcameramode.cpp:134).
    /// While the own pc rides the keys are the mount's Unk_PCMove's (MyPC::vfunc_53 leaves the pc's own move direction alone
    /// then, mypc.cpp:2941-2946; the ridee's states read the ridee's, statewalk.cpp:223), so they read through
    /// <see cref="RideBlocked"/>.
    /// </summary>
    public static State Read() => Read(Ms2.Ui.InputBlock.OwnRiding() ? RideBlocked() : Blocked(), ref keyOrder);

    /// <summary>The own construction guide's read (CConstructionGuideObject's Unk_PCMove, read by its StateFloat): the same keys
    /// through its owner's gate (<see cref="GuideBlocked"/>).</summary>
    public static State ReadGuide() => Read(GuideBlocked(), ref guideKeyOrder);

    /// <summary>The construction guide's move gate is open: <see cref="ReadGuide"/> reads the keys (the app has the focus, no block,
    /// and the guide system lets the pc move).</summary>
    public static bool GuideReads => IsAppActive && !GuideBlocked() && !GuideHoldsMove();

    static State Read(bool blocked, ref OppositeMoveKeys order)
    {
        var s = ReadKeys(blocked, ref order);
        if (s.Move != Vector2.Zero && IsAppActive) Ms2.Net.WorldIdleTimer.Current?.ResetIdleTimer();
        return s;
    }

    /// <summary>The opposite move keys' press order (<see cref="OppositeMoveKeys"/>), kept across reads: one per reader, the own
    /// pc's (<see cref="Read"/>) and the construction guide's (<see cref="ReadGuide"/>), as each has its own Unk_PCMove. In cube
    /// mode 1 the pc's read is blocked and forgets its order each frame while the guide's read keeps its own.</summary>
    static OppositeMoveKeys keyOrder, guideKeyOrder;

    static State ReadKeys(bool blocked, ref OppositeMoveKeys order)
    {
        var s = new State();
        if (!IsAppActive || blocked) { order.Clear(); return s; }
        s.Crawl = ActionDown(CrawlAction);   // DefaultKey.xml binds it to period (keyCode 52), the pad to nothing
        if (PadPoll.Enabled && ReadPad(ref s)) { order.Clear(); return Hold(s); }
        if (ReadTouch(ref s)) { order.Clear(); return Hold(s); }
        // Unk_PCMove::GetMoveDirection: left wins over right, up over down; the option lets the newer key win instead
        var (x, y) = KeyTable.MoveDirection(ActionDown, ref order, Settings.OppositeKeysLastWins);
        s.Move = new Vector2(x, y);
        s.Jump = ActionDown(JumpAction) || (PadPoll.Enabled && PadJump(PadInput.Shared));
        s.Walk = ActionDown(KeyTable.WalkAction);
        return Hold(s);
    }

    /// <summary>The guide's holds over a read (GuideHoldsMove, GuideHoldsJump, GuideHoldsCrawl).</summary>
    static State Hold(State s)
    {
        if (GuideHoldsMove()) s.Move = Vector2.Zero;
        if (s.Jump && GuideHoldsJump()) s.Jump = false;
        if (s.Crawl && GuideHoldsCrawl()) s.Crawl = false;
        return s;
    }

    /// <summary>
    /// Unk_PCMove::GetMoveDirection's pad part (@0x141683290, unit_141682f80.cpp:340-396) over <see cref="PadInput.Shared"/>: out of
    /// the cursor mode, with the left stick off centre the direction is the stick's, analog and unit length (GetLeftStickMoveDir),
    /// none in a frame its sign flips (FUN_140d8c550); at the left stick option's percent or less it walks (StateWalk with feature
    /// 0xd6: max(|x%|, |y%|) &lt;= gamePadLStickMoveSensitivity, default the GamePadStickMoveValue constant). In the cursor mode
    /// the stick moves the cursor, so a pad move key held (FindKeyByActionAndPriority(move, 2)) gives no direction; otherwise the
    /// keyboard's. The jump is the jump action's pad key (DefaultXboxKey 300001: the bottom face button) or the keyboard's.
    /// False leaves the read to the keyboard.
    /// </summary>
    static bool ReadPad(ref State s)
    {
        var pad = PadPoll.Poll();
        if (!pad.Present) return false;
        bool round = !Settings.OriginalStickDeadzone;   // the round dead zone (PadInput.SetLeftStickRound), not in the original
        bool kept = pad.StickKept(round);
        bool keyJump = ActionDown(JumpAction);
        if (pad.CursorMode)
        {
            if (!PadMoveKeyDown(pad)) return false;
            s.Jump = keyJump || PadJump(pad);
            return true;
        }
        if (!pad.LeftStickMoveDir(round, out float x, out float y)) return false;
        s.Move = kept ? new Vector2(x, y) : Vector2.Zero;
        int pct = pad.LeftStickPercent(round);
        s.Walk = (StickWalks && pct <= GameOptions.GamePad.LStick) || ActionDown(KeyTable.WalkAction);
        s.Jump = keyJump || PadJump(pad);
        return true;
    }

    /// <summary>The touch controls' stick (<see cref="TouchInput"/>, not in the client), read as the pad's left stick: its unit
    /// direction, and at the left stick option's percent of lean or less it walks.</summary>
    static bool ReadTouch(ref State s)
    {
        if (!TouchInput.Active || TouchInput.Move == Vector2.Zero) return false;
        s.Move = TouchInput.Move;
        s.Walk = (StickWalks && TouchInput.Percent <= GameOptions.GamePad.LStick) || ActionDown(KeyTable.WalkAction);
        s.Jump = ActionDown(JumpAction);
        return true;
    }

    static int stickWalks = -1;

    /// <summary>Feature 0xd6 (GamePadLStickMoveSensitivity): without it the stick always runs. Read once.</summary>
    static bool StickWalks => (stickWalks < 0 ? stickWalks = GameOptions.FeatureEnabled(0xd6) ? 1 : 0 : stickWalks) == 1;

    static readonly long[] MoveActions = { 0x30d41, 0x30d42, 0x30d43, 0x30d44 };

    static bool PadMoveKeyDown(PadInput pad)
    {
        if (pad.Keys == null) return pad.LeftStickXPercent != 0 || pad.LeftStickYPercent != 0;
        foreach (long a in MoveActions)
            if (pad.Keys.FindKeyByActionAndPriority(a, 2) is var k and not 0 && pad.IsKeyDownGated(k)) return true;
        return false;
    }

    /// <summary>The jump action's pad key held (the pad's table row; with no table the bottom face button, its default).</summary>
    static bool PadJump(PadInput pad) =>
        pad.Present && (pad.Keys != null ? pad.IsActionKeyDown(JumpAction) : pad.IsKeyDown(Ms2.Ui.GamePadKeys.South));
}
