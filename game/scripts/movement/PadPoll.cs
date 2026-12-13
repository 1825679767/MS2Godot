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
/// </summary>
public static class PadPoll
{
    static ulong polledFrame = ulong.MaxValue;
    static bool hooked, connected = true;   // pad 0 there: unknown until Godot's joy_connection_changed says otherwise

    /// <summary>The pad is read: the pad option, or the --gamepad switch (<see cref="MoveInput.GamePad"/>).</summary>
    public static bool Enabled => MoveInput.GamePad || GameOptions.GamePad.Use;

    static int kind = -1;

    /// <summary>The layout of the connected pads for <see cref="GamePadKeys"/>' face buttons, by the rule of
    /// <c>GameOptionHost.DetectPadKind</c> (so the button read and the key icon agree): <see cref="PadKinds.XInput"/> when a pad's
    /// name says Xbox or XInput, <see cref="PadKinds.Dual"/> when only other pads are there. Read again when a pad connects or leaves.</summary>
    public static int Kind
    {
        get
        {
            if (kind < 0) { Hook(); kind = ReadKind(); }
            return kind;
        }
    }

    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        Input.JoyConnectionChanged += OnJoyConnection;
    }

    static int ReadKind()
    {
        bool other = false;
        foreach (int id in Input.GetConnectedJoypads())
        {
            string name = Input.GetJoyName(id).ToLowerInvariant();
            if (name.Contains("xbox") || name.Contains("xinput")) return PadKinds.XInput;
            other = true;
        }
        return other ? PadKinds.Dual : PadKinds.XInput;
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
        if (device == 0) { connected = on; kind = -1; }
    }

    static bool Down(int key)
    {
        if (key == GamePadKeys.L2) return GamePadKeys.AnalogDown(Input.GetJoyAxis(0, JoyAxis.TriggerLeft));
        if (key == GamePadKeys.R2) return GamePadKeys.AnalogDown(Input.GetJoyAxis(0, JoyAxis.TriggerRight));
        int button = GamePadKeys.ButtonOfKey(key, Kind);
        return button >= 0 && Input.IsJoyButtonPressed(0, (JoyButton)button);
    }
}
