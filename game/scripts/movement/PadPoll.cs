using Godot;
using Ms2.Ui;

namespace Ms2Godot.Movement;

/// <summary>
/// The game pad's per-frame read into <see cref="PadInput.Shared"/> (NiInputGamePad's update, polled only while the pad option is
/// on: MS2InputService::SetGamePadEnabled, ms2inputservice.cpp:601): Godot's pad 0, its buttons by their key slot
/// (<see cref="GamePadKeys"/>), the triggers by the client's analog threshold, the sticks as -127..127 (<see cref="PadInput.AxisValue"/>).
/// Once per process frame whoever asks first (the HUD's frame, the own player's move read), so a press is seen in one frame only.
/// Pad 0 pulled (Godot's joy_connection_changed) reads as no pad, the cursor mode kept. 0 B per frame; with the option off
/// nothing past the option check.
/// STILL-OPEN: the client reads the one pad DetectGamePad picked (an XInput pad first, else DirectInput) and that pad decides the
/// kind; here pad 0 is read while the kind follows all the connected pads, so with mixed pads one pad can be read with the other's
/// face-button layout.
/// </summary>
public static class PadPoll
{
    static ulong polledFrame = ulong.MaxValue;
    static bool hooked, connected = true;   // pad 0 there: unknown until Godot's joy_connection_changed says otherwise

    /// <summary>The pad is read: the pad option, or the --gamepad switch (<see cref="MoveInput.GamePad"/>).</summary>
    public static bool Enabled => MoveInput.GamePad || GameOptions.GamePad.Use;

    static readonly PadKindCache kinds = new(PadNames);

    static System.Collections.Generic.IEnumerable<string> PadNames()
    {
        foreach (int id in Input.GetConnectedJoypads()) yield return Input.GetJoyName(id);
    }

    /// <summary>The layout of the connected pads for <see cref="GamePadKeys"/>' face buttons (<see cref="PadKindCache"/>, the rule of
    /// <c>GameOptionHost.DetectPadKind</c>), read again when any pad connects or leaves.</summary>
    public static int Kind
    {
        get { Hook(); return kinds.Kind; }
    }

    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        Input.JoyConnectionChanged += OnJoyConnection;
    }

    public static PadInput Poll(KeyTable keys = null)
    {
        var pad = PadInput.Shared;
        if (keys != null) pad.Keys = keys;
        // the option off: nothing read, the state cleared once (the cursor mode with it, also one a pulled pad kept)
        if (!Enabled) { if (pad.Present || pad.CursorMode) pad.Clear(); return pad; }
        pad.AppActive = Ms2.Formats.Options.SoundMix.Shared.AppActive;   // g_bAppActive
        ulong frame = Engine.GetProcessFrames();
        if (frame == polledFrame) return pad;
        polledFrame = frame;
        Hook();
        if (!connected) { pad.Update(false, 0, 0, 0, 0, 0); return pad; }   // pulled: up, the cursor mode kept
        uint bits = 0;
        for (int key = GamePadKeys.DpadUp; key <= GamePadKeys.Select; key++)
            if (Down(key)) bits |= PadInput.ButtonBit(key);
        pad.Update(true, bits,
            PadInput.AxisValue(Input.GetJoyAxis(0, JoyAxis.LeftX)), PadInput.AxisValue(Input.GetJoyAxis(0, JoyAxis.LeftY)),
            PadInput.AxisValue(Input.GetJoyAxis(0, JoyAxis.RightX)), PadInput.AxisValue(Input.GetJoyAxis(0, JoyAxis.RightY)));
        return pad;
    }

    static void OnJoyConnection(long device, bool on)
    {
        kinds.OnConnection(device, on);   // any pad joining or leaving can change the kind
        if (device == 0) connected = on;
    }

    static bool Down(int key)
    {
        if (key == GamePadKeys.L2) return GamePadKeys.AnalogDown(Input.GetJoyAxis(0, JoyAxis.TriggerLeft));
        if (key == GamePadKeys.R2) return GamePadKeys.AnalogDown(Input.GetJoyAxis(0, JoyAxis.TriggerRight));
        int button = GamePadKeys.ButtonOfKey(key, Kind);
        return button >= 0 && Input.IsJoyButtonPressed(0, (JoyButton)button);
    }
}
