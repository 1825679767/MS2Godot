using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;

namespace Ms2Godot.Ui;

/// <summary>
/// The game pad in the field (MS2InputService over NiInputGamePad, read each frame into <see cref="PadInput.Shared"/> by
/// <see cref="PadPoll"/>): the pad keys pressed this frame by the gated read go to the pad menu bar, the cancel action, the
/// field's action key rows and the own casts as a keyboard key does; the held pickup and attack actions; the cursor mode
/// (MS2InputService::OnTick, ToggleCursorMode). The move and jump are the own player's (<see cref="MoveInput"/>), the held
/// casts and the camera zoom read the pad through <see cref="KeyIdDown"/>.
/// </summary>
public partial class HudScene
{
    readonly List<int> padPressed = new();
    bool padPickupHeld, padAttackHeld, padCursorShown;
    bool keyPickupHeld, keyAttackHeld;   // the keyboard's levels of the same actions (TrackPickupKey); the live state is the OR

    /// <summary>The cancel action (DefaultXboxKey 300041: the right face button): CInputKeyHandler::IsEscapePressed
    /// (WasKeyPressedGated(1) || IsActionKeyPressed(0x49409)) takes it as the Escape key.</summary>
    const long CancelAction = 0x49409;

    /// <summary>The mouse cursor's type in the pad's cursor mode (ToggleCursorMode @0x140d8bd00: ChangeType(10), then locked).</summary>
    const int PadCursorKind = 10;

    /// <summary>One frame of the pad (UISceneGame::vfunc_13's action rows and MyPC's cast keys read its presses). With the pad
    /// option off and nothing of the pad's left to give back (a pad state, a held click, the pad cursor, a held action) it reads
    /// nothing. The pad cursor follows the cursor mode each frame (shown while the pad is there in the mode), so a HUD that starts
    /// in the mode, a pulled pad and the option going off all land on the right cursor.</summary>
    void TickPad(double delta)
    {
        var shared = PadInput.Shared;
        if (!PadPoll.Enabled && !shared.Present && !shared.CursorMode && !shared.ClickPending
            && !PadRumble.Shared.Active && !PadRumble.Shared.Rumbling
            && !padCursorShown && !padPickupHeld && !padAttackHeld && !(minimapSide?.PadTabHeld == true)
            && !padRadial.IsOpen && padFocus.Window == null) return;
        var pad = PadPoll.Poll(hudModel?.Keys);
        bool photoBlocked = Ms2.Ui.InputBlock.PhotoModeActive;
        bool cursorBlocked = photoBlocked || !MoveInput.IsAppActive;
        if (pad.Present && !cursorBlocked) PadCursor(pad, delta);
        else
        {
            if (cursorBlocked) pad.LetGoClicks();
            ReleasePadClicks(pad);
        }
        bool cursor = pad.Present && pad.CursorMode && !photoBlocked;
        if (cursor != padCursorShown) ShowPadCursor(cursor);
        TickPadRadial(pad, delta);   // before the pressed keys go out: the menu's keys reach nothing else
        TickPadFocus(pad, delta);    // the same for a window with the pad's focus
        if (pad.Present && !Ms2.Ui.InputBlock.SceneHeld && hudModel?.Keys != null)
        {
            pad.PressedKeys(padPressed);
            for (int i = 0; i < padPressed.Count; i++) PadKeyPressed(padPressed[i]);
        }
        MinimapPad(pad);
        PadHeldActions(pad);
    }

    /// <summary>The held shoulder button changed (<see cref="PadInput.ModifiedKeySelect"/>): the main player info's box over the quick
    /// slots (UIMainPlayerInfo::ShowModifiedKeySelect @0x1419f22a0).</summary>
    void PadModifiedKeySelect(int key, bool on) => playerInfo?.ShowModifiedKeySelect(key, on);

    /// <summary>The ups of the clicks the cursor mode held when the pad went (pulled, the option off, the HUD's exit), at the
    /// mouse, so the control that got the down (a dragged window or slot) lets go.</summary>
    static void ReleasePadClicks(PadInput pad)
    {
        if (!pad.TakeClickRelease(out bool left, out bool right)) return;
        var at = MouseInWindow();
        if (left) SendPadClick(MouseButton.Left, false, at);
        if (right) SendPadClick(MouseButton.Right, false, at);
    }

    static Vector2I MouseInWindow() => DisplayServer.MouseGetPosition() - DisplayServer.WindowGetPosition();

    /// <summary>The HUD's exit (log out, a scene change): the cursor layer and the pad state outlive it, so the pad cursor is
    /// unlocked and shows the hand (the lobby's hover cursors work again; the next HUD shows it again while the mode is on), a
    /// held click gets its up and the pad's held actions go from the live state.</summary>
    void ExitPad()
    {
        PadPoll.StopRumble();
        ClosePadRadial();
        ExitPadFocus();
        PadInput.Shared.ModifiedKeySelect -= PadModifiedKeySelect;
        if (padCursorShown) ShowPadCursor(false);
        var pad = PadInput.Shared;
        pad.LetGoClicks();
        ReleasePadClicks(pad);
        if (Net.LiveSession.Instance is { } live)
        {
            if (padPickupHeld) live.PickupKeyHeld = keyPickupHeld;
            if (padAttackHeld) live.AttackKeyHeld = keyAttackHeld;
        }
        padPickupHeld = padAttackHeld = false;
        minimapSide?.PadPoll(null, false, null);
    }

    /// <summary>
    /// A pad key pressed this frame (a button, a stick direction or a combo key, <see cref="PadInput.PressedKeys"/>): only the box keys of an open box while a key field reads the pad (<see cref="PadKeyCaptured"/>); else the radial menu's cancel, then the bar first
    /// (UIGamePadMenuDialog::vfunc_13), then the cancel action as Escape, then the open talk window's focus keys (UITalkCinematic::vfunc_13), then the field's action key rows by the key's binding
    /// (ExecuteActionKey, as <see cref="FieldShortcutKey"/>), then the own cast (MyPC::vfunc_104 over the key, as
    /// <see cref="CastKeys"/>: a dialog's short key casts nothing).
    /// </summary>
    bool PadKeyPressed(int id)
    {
        if (id == 0) return false;
        var keys = hudModel.Keys;
        if (Ms2.Ui.InputBlock.PhotoModeActive)
        {
            if (!Ms2.Ui.Hud.PhotoModeState.AllowPadButton(true, keys.GetKeyAction(id), CancelAction)) return false;
            SendPadKey(Key.Escape);
            return true;
        }
        if (PadKeyCaptured)
        {
            // the key field binds the press; its own question box (the replace question, a notice) takes the box keys
            if (MessageBoxLayer.Instance is { Drawn: true } box) box.PadAction(keys.GetKeyAction(id));
            return true;
        }
        if (padRadial.IsOpen && keys.GetKeyAction(id) == CancelAction) { ClosePadRadial(); return true; }   // the radial menu's cancel
        if (GamePadMenuShown && gamePadMenu.KeyPressed(id)) return true;
        if (ScreenReaderLayer.Instance?.PadKey(id) == true) return true;   // the screen reader's window (option)
        if (MessageBoxLayer.Instance is { Drawn: true } mb && mb.PadAction(keys.GetKeyAction(id))) return true;
        if (UiFocus.IsTyping) return false;
        if (keys.GetKeyAction(id) == CancelAction) { SendPadKey(Key.Escape); return true; }
        if (Ms2Godot.World.NpcTalk.Current?.PadKey(id, keys) == true) return true;   // the open talk window's focus up and down
        bool actions = Ms2.Ui.InputBlock.ActionKeys && !observerActionKeysDisabled;   // FUN_141431fc0
        if (actions && MovieLayerHost.Layers.InFieldScene && FieldShortcutKeyId(id)) return true;
        if (stateObserver.Active) return false;
        bool tweenOnly = OwnKeysBlockedByStateFlagsOnly();   // the casts are off, the slot tween is not (as CastKeys)
        if (!tweenOnly && Ms2.Ui.InputBlock.OwnKeysBlocked) return false;
        if (tweenOnly || keys.IsShortKey(id)) { TweenPressedSlots(id); return false; }   // the slot's tween comes before the short key check
        return CastKey(id) == true;
    }

    /// <summary>A key press and release through Godot's input, so the dialogs' key handlers see it as the keyboard's.</summary>
    static void SendPadKey(Key k)
    {
        Input.ParseInputEvent(new InputEventKey { Device = PadKeyDevice, Keycode = k, PhysicalKeycode = k, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Device = PadKeyDevice, Keycode = k, PhysicalKeycode = k, Pressed = false });
    }

    /// <summary>The held pickup and attack actions from the pad, kept apart from the keyboard's (<see cref="TrackPickupKey"/>):
    /// the live state is either one held, so a pad release does not drop a held key and a key-up not a held button. A pad hold
    /// the live state lost (the field's leave clears the pickup) is put back, as the client's level read of the button would.</summary>
    void PadHeldActions(PadInput pad)
    {
        bool blocked = Ms2.Ui.InputBlock.PhotoModeActive || Ms2.Ui.InputBlock.RequestsHeld || PadKeyCaptured;
        // While in cursor mode, R1 serves as the fast-cursor modifier so pickup is suppressed until cursor mode ends.
        bool pick = !blocked && pad.Present && !pad.CursorMode && pad.IsActionKeyDown(PickupAction);
        bool attack = !blocked && pad.Present && pad.IsActionKeyDown(AttackAction);
        if (Net.LiveSession.Instance is not { } live) { padPickupHeld = pick; padAttackHeld = attack; return; }
        if (pick != padPickupHeld || (pick && !live.PickupKeyHeld)) { padPickupHeld = pick; live.PickupKeyHeld = keyPickupHeld || pick; }
        if (attack != padAttackHeld || (attack && !live.AttackKeyHeld)) { padAttackHeld = attack; live.AttackKeyHeld = keyAttackHeld || attack; }
    }

    /// <summary>
    /// MS2InputService::OnTick's cursor mode (@0x140d8a880, :153-210) over the pad rows' buttons (FindKeyByActionAndPriority with
    /// priority 2, GetGamePadButtonForSetting): the left stick moves the mouse cursor, the left / right click rows' buttons press
    /// and release the mouse buttons at it, the cursor row's button switches the mode (ToggleCursorMode).
    /// </summary>
    void PadCursor(PadInput pad, double delta)
    {
        var keys = hudModel?.Keys;
        if (keys == null) return;
        var gp = GameOptions.GamePad;
        var s = pad.TickCursor(gp.SensitivityH, gp.SensitivityV, (float)(delta * 60.0),
            keys.FindKeyByActionAndPriority(PadInput.LeftClickSetting, 2),
            keys.FindKeyByActionAndPriority(PadInput.RightClickSetting, 2),
            keys.FindKeyByActionAndPriority(PadInput.CursorModeSetting, 2));
        if (s.Dx == 0 && s.Dy == 0 && !s.LeftDown && !s.LeftUp && !s.RightDown && !s.RightUp && s.Wheel == 0) return;
        var size = DisplayServer.WindowGetSize();
        var at = MouseInWindow();
        if (s.Dx != 0 || s.Dy != 0)
        {
            at = new Vector2I(Mathf.Clamp(at.X + s.Dx, 0, Mathf.Max(0, size.X - 1)), Mathf.Clamp(at.Y + s.Dy, 0, Mathf.Max(0, size.Y - 1)));
            Input.WarpMouse(at);   // CWindowService::MoveCursor
        }
        if (s.LeftDown || s.LeftUp) SendPadClick(MouseButton.Left, s.LeftDown, at);     // WM_LBUTTONDOWN / UP
        if (s.RightDown || s.RightUp) SendPadClick(MouseButton.Right, s.RightDown, at); // WM_RBUTTONDOWN / UP
        if (s.Wheel != 0) SendPadWheel(s.Wheel, at);
    }

    static void SendPadClick(MouseButton b, bool down, Vector2 at)
    {
        var mask = !down ? 0 : b == MouseButton.Left ? MouseButtonMask.Left : MouseButtonMask.Right;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = down, Position = at, GlobalPosition = at, ButtonMask = mask });
    }

    /// <summary>True while <see cref="SendPadWheel"/> is dispatching a cursor-mode right-stick wheel event so world input
    /// (<see cref="Field"/>, housing cube lift) ignores it while UI views scroll; physical mouse wheel is unaffected.</summary>
    internal static bool PadWheelSending { get; private set; }

    /// <summary>Mouse wheel notches from the right stick Y in cursor mode (improvement over MS2InputService::OnTick @0x140d8a880).</summary>
    static void SendPadWheel(int wheel, Vector2 at)
    {
        var b = wheel > 0 ? MouseButton.WheelUp : MouseButton.WheelDown;
        int count = System.Math.Abs(wheel);
        PadWheelSending = true;
        try
        {
            for (int i = 0; i < count; i++)
            {
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Factor = 1f, Position = at, GlobalPosition = at });
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Factor = 1f, Position = at, GlobalPosition = at });
            }
            Input.FlushBufferedEvents();
        }
        finally { PadWheelSending = false; }
    }

    /// <summary>ToggleCursorMode's cursor (ms2inputservice.cpp:635-660): on, the pad's cursor type, locked; off, unlocked, the hand.</summary>
    void ShowPadCursor(bool on)
    {
        padCursorShown = on;
        if (MouseCursorLayer.Cursor is not { } c) return;
        if (on) { c.ChangeType(PadCursorKind); c.Lock(); }
        else { c.Unlock(); c.ChangeType(MouseCursorController.Hand); }
    }
}
