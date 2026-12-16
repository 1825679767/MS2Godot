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

    /// <summary>The key is one of the pseudo keys a mouse key button's event carries (<see cref="MouseKeyEvent"/>): not a typed key,
    /// so a focused chat input does not take it.</summary>
    internal static bool IsMousePseudoKey(Key key) => key is Key.Launch5 or Key.Launch6 or Key.Launch7;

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
        if (Ms2.Ui.FieldMoveCover.Up || e is not InputEventMouseButton b) return false;   // no hotkey runs under the loading cover
        if (b.Pressed && !Ms2Godot.Movement.MoveInput.IsAppActive) return false;
        using var k = MouseKeyEvent(b);
        if (k == null) return false;
        _Input(k);
        return GetViewport() is { } vp && IsInstanceValid(vp) && vp.IsInputHandled();
    }
}
