using Godot;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// Which words the texts use (<see cref="TouchWords"/>): the ones for a finger while the last input was one, the client's own
/// after a mouse, a key or a pad. Only while the large windows are on: without them a long touch opens no menu, so the words
/// would be wrong. The window's own signal tells it, which comes before every node's input: the touch controls keep their
/// fingers to themselves.
/// </summary>
public partial class PhoneWindows
{
    const float PadRest = 0.5f;

    Window heard;           // the window listened to

    void FollowWords(bool on)
    {
        if (on == (heard != null)) return;
        if (on)
        {
            heard = GetTree().Root;
            heard.WindowInput += ReadLastInput;
            TouchWords.On = TouchDisplay.Device;
        }
        else
        {
            if (IsInstanceValid(heard)) heard.WindowInput -= ReadLastInput;
            heard = null;
            TouchWords.On = false;
        }
    }

    static void ReadLastInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventScreenTouch { Pressed: true }: TouchWords.On = true; break;
            case InputEventMouse m when m.Device != InputEvent.DeviceIdEmulation:
            case InputEventJoypadButton:
            case InputEventJoypadMotion { AxisValue: > PadRest or < -PadRest }:
                TouchWords.On = false;
                break;
            // the phone's own keys and its keyboard, which types into a field, are no keyboard's
            case InputEventKey { Pressed: true, Echo: false } k when TouchWords.On && k.Device != InputEvent.DeviceIdEmulation
                    && k.Keycode is not (Key.None or Key.Back or Key.Volumedown or Key.Volumeup or Key.Volumemute)
                    && !InputBlock.TextFieldFocused() && As3View.FocusedInputField(out _) == null:
                TouchWords.On = false;
                break;
        }
    }
}
