using Godot;

namespace Ms2Godot.Ui;

/// <summary>
/// The mouse buttons as keys (<see cref="Ms2.Ui.MouseKeys"/>): the client's key table binds actions to the middle, side and extra
/// buttons, reads them held through IsKeyDown (a mouse id is the NiInputMouse button id - 200, ms2inputservice.cpp:415-423) and
/// takes them in the options' key editor (FindActiveKey(0) polls every key id). Here a press or release of one of these buttons also
/// goes through the HUD's key reads as a key event of a pseudo key (<see cref="MouseKeyEvent"/>), so every edge read of an action
/// (cast, quick slot, dialog keys, the key editor) sees it like a keyboard key; the held read is <see cref="KeyIdDown"/>.
/// </summary>
public partial class HudScene
{
    /// <summary>The pseudo physical key a mouse key id (0xca..0xcf) stands for in the key reads: a key no key id maps to otherwise
    /// (the launch keys, which have no id in the client's keyboard table).</summary>
    static Key MousePseudoKey(int index) => index switch
    {
        0 => Key.Launch5, 1 => Key.Launch6, 2 => Key.Launch7, 3 => Key.Launch8, 4 => Key.Launch9, _ => Key.Launcha,
    };

    /// <summary>The pseudo physical key of a wheel key id (<see cref="Ms2.Formats.Options.WheelKeys"/>, index from its first id):
    /// more launch keys, apart from the buttons' ones.</summary>
    static Key WheelPseudoKey(int index) => index switch
    {
        0 => Key.Launchb, 1 => Key.Launchc, 2 => Key.Launchd, 3 => Key.Launche, 4 => Key.Launchf, _ => Key.Launch0,
    };

    /// <summary>The key is one of the pseudo keys a mouse key button's or a wheel key's event carries (<see cref="MouseKeyEvent"/>,
    /// <see cref="WheelKeyInput"/>): not a typed key, so a focused chat input does not take it.</summary>
    internal static bool IsMousePseudoKey(Key key) => key is Key.Launch5 or Key.Launch6 or Key.Launch7
        or Key.Launchb or Key.Launchc or Key.Launchd or Key.Launche or Key.Launchf or Key.Launch0;

    /// <summary>The Godot mouse button of a client mouse key id: the middle button (0xca) and the two side buttons (0xcb, 0xcc).
    /// null for any other id: the extra buttons 0xcd..0xcf have no Godot button, and 0xc8 and 0xc9 (left, right) are no key.</summary>
    internal static MouseButton? MouseButtonOfId(int id) => id switch
    {
        0xca => MouseButton.Middle, 0xcb => MouseButton.Xbutton1, 0xcc => MouseButton.Xbutton2, _ => null,
    };

    /// <summary>The client key id of a Godot mouse button (the inverse of <see cref="MouseButtonOfId"/>), 0 for a button that is no key.</summary>
    internal static int MouseKeyIdOf(MouseButton button) => button switch
    {
        MouseButton.Middle => 0xca, MouseButton.Xbutton1 => 0xcb, MouseButton.Xbutton2 => 0xcc, _ => 0,
    };

    /// <summary>The key event of a press or release of a mouse key button; null for another button. The mouse event itself goes on
    /// unchanged (the camera and the field read it as before).</summary>
    internal static InputEventKey MouseKeyEvent(InputEventMouseButton b)
    {
        int id = MouseKeyIdOf(b.ButtonIndex);
        if (id == 0) return null;
        var pseudo = MousePseudoKey(id - Ms2.Ui.MouseKeys.FirstNamedId);
        return new InputEventKey { PhysicalKeycode = pseudo, Keycode = pseudo, Pressed = b.Pressed, Echo = false };
    }

    /// <summary>The scene's key reads run on the key event of a mouse key button first; true when they took it (the mouse event is
    /// then handled too).</summary>
    bool MouseKeyInput(InputEvent e)
    {
        if (Ms2.Ui.InputBlock.SceneHeld || e is not InputEventMouseButton b) return false;   // no hotkey runs under the loading cover
        if (b.Pressed && !Ms2Godot.Movement.MoveInput.IsAppActive) return false;
        if (b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown) return WheelKeyInput(b);
        using var k = MouseKeyEvent(b);
        if (k == null) return false;
        _Input(k);
        return GetViewport() is { } vp && IsInstanceValid(vp) && vp.IsInputHandled();
    }

    // ---- the wheel keys: Ctrl, Shift or Alt with a wheel notch (our addition, Ms2.Formats.Options.WheelKeys) ----

    /// <summary>The wheel key whose press went out (0 for none): it reads held until <see cref="TickWheelKey"/> sends its release,
    /// once a whole frame and a physics step have run with it down.</summary>
    static int wheelKeyDown;
    /// <summary>The held wheel key has been through one <see cref="TickWheelKey"/>: every reader of that frame saw it down.</summary>
    static bool wheelKeyFrameSeen;
    /// <summary><see cref="Engine.GetPhysicsFrames"/> at the press: the release waits until a physics step has run after it.</summary>
    static ulong wheelKeyPhysicsFrame;

    /// <summary>The wheel key id of a notch: its direction under exactly one held modifier; 0 for any other event. A notch the pad's
    /// cursor scroll makes (<see cref="PadWheelSending"/>) is no key.</summary>
    internal static int WheelKeyIdOf(InputEventMouseButton b) =>
        !b.Pressed || PadWheelSending || b.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown) ? 0
        : Ms2.Formats.Options.WheelKeys.IdOfNotch(b.ButtonIndex == MouseButton.WheelUp, b.CtrlPressed, b.ShiftPressed, b.AltPressed);

    /// <summary>The wheel key is bound to an action in the key table.</summary>
    bool WheelKeyBound(int id) => hudModel?.Keys is { } keys && keys.GetKeyAction(id) != 0;

    /// <summary>
    /// A wheel notch under Ctrl, Shift or Alt is the press of its wheel key when that key is bound, or when a key edit is reading a
    /// key (the options' key list, the skill window's hot key field): the scene's key reads run on its pseudo key's event, and it reads
    /// held (<see cref="KeyIdDown"/>) until <see cref="TickWheelKey"/> lets it go. A bound key acts only where the wheel would reach
    /// the field: not over a window (which scrolls), not while a text field has the focus, not while a window or the build
    /// palette holds the wheel (<see cref="Ms2.Ui.InputBlock.WheelHeld"/>). Any other notch goes on
    /// unchanged, so an unbound modifier + wheel zooms and scrolls as before. One press per key and frame; a bound key's notch is
    /// marked handled, so the field does not zoom on it.
    /// </summary>
    bool WheelKeyInput(InputEventMouseButton b)
    {
        int id = WheelKeyIdOf(b);
        if (id == 0) return false;
        bool capture = (ViewShown(optionMovie) && optionDialog is { IsEditingKey: true })
            || (SkillCompactOpen && ViewShown(skillCompactMovie) && skillCompact.CapturingKey);
        if (!capture)
        {
            if (!WheelKeyBound(id)) return false;
            var vp0 = GetViewport();
            if (As3View.AnyMouseOverUi(vp0) || Ms2.Ui.InputBlock.TextFieldFocused()) return false;
            if (Ms2.Ui.InputBlock.WheelHeld(Ms2Godot.Net.LiveSession.Instance?.CubeKeys)) return false;
        }
        // a second notch before a frame has run with the key down: it is already down; a notch after that is a new press
        if (wheelKeyDown != id || wheelKeyFrameSeen)
        {
            if (wheelKeyDown != 0) SendWheelKey(wheelKeyDown, false);
            wheelKeyDown = id;
            wheelKeyFrameSeen = false;
            wheelKeyPhysicsFrame = Engine.GetPhysicsFrames();
            SendWheelKey(id, true);
        }
        else if (capture) return true;
        if (!capture)
        {
            // a bound key takes the notch: no zoom (Field._UnhandledInput), no scroll, also when only a held read uses the key
            if (GetViewport() is { } vh && IsInstanceValid(vh)) vh.SetInputAsHandled();
            return true;
        }
        return GetViewport() is { } vp && IsInstanceValid(vp) && vp.IsInputHandled();
    }

    void SendWheelKey(int id, bool pressed)
    {
        var pseudo = WheelPseudoKey(id - Ms2.Formats.Options.WheelKeys.FirstId);
        using var k = new InputEventKey { PhysicalKeycode = pseudo, Keycode = pseudo, Pressed = pressed, Echo = false };
        _Input(k);
    }

    /// <summary>
    /// Each frame: the held wheel key goes up once it has been held through a whole frame (the notch comes in before the frame's
    /// processing, so the press frame's later process readers and nodes with a higher process priority see it too) and through a
    /// physics step (a physics reader sees it also above the physics rate). Nothing to do (and no allocation) while none is down.
    /// </summary>
    void TickWheelKey()
    {
        if (wheelKeyDown == 0) return;
        if (!wheelKeyFrameSeen) { wheelKeyFrameSeen = true; return; }
        if (Engine.GetPhysicsFrames() == wheelKeyPhysicsFrame) return;
        ReleaseWheelKey();
    }

    /// <summary>The held wheel key goes up now (the app loses the focus). Nothing to do while none is down.</summary>
    void ReleaseWheelKey()
    {
        if (wheelKeyDown == 0) return;
        int id = wheelKeyDown;
        wheelKeyDown = 0;
        SendWheelKey(id, false);
    }

    /// <summary>The wheel key state is dropped without a release (the scene leaves, the app loses the focus): nothing reads it held.</summary>
    static void ClearWheelKey() => wheelKeyDown = 0;
}
