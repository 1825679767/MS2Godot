using Godot;
using Ms2.Ui;

namespace Ms2Godot.Movement;

/// <summary>
/// The game pad's per-frame read into <see cref="PadInput.Shared"/> (NiInputGamePad's update, polled only while the pad option is
/// on: MS2InputService::SetGamePadEnabled, ms2inputservice.cpp:601): polls the active connected joypad chosen by
/// <see cref="PadDevicePicker"/> (MS2InputService::DetectGamePad @0x140d8be40, ms2inputservice.cpp:669-712), its buttons by
/// their key slot (<see cref="GamePadKeys"/>), the triggers by the client's analog threshold, the sticks as -127..127
/// (<see cref="PadInput.AxisValue"/>). Once per process frame whoever asks first (the HUD's frame, the own player's move read),
/// so a press is seen in one frame only. The active pad pulled (Godot's joy_connection_changed) falls back to another connected
/// pad or reads as no pad, the cursor mode kept. 0 B per frame; with the option off nothing past the option check.
/// </summary>
public static class PadPoll
{
    static ulong polledFrame = ulong.MaxValue;
    static bool hooked;
    static int vibrationFeature = -1;
    static readonly System.Collections.Generic.List<PadDevicePicker.DeviceInfo> padScratch = new(4);
    static readonly PadDevicePicker picker = new(ReadConnectedPads);
    static readonly System.Action<int, float, float, float> startVibration = Input.StartJoyVibration;
    static readonly System.Action<int> stopVibration = Input.StopJoyVibration;
    static readonly System.Func<int> activeDeviceFn = () => picker.HasRealPad ? picker.ActiveDevice : -1;
    static readonly System.Func<double> rumbleClock = () => Time.GetTicksMsec() * 0.001;

    /// <summary>The pad is read: the pad option, or the --gamepad switch (<see cref="MoveInput.GamePad"/>).</summary>
    public static bool Enabled => MoveInput.GamePad || GameOptions.GamePad.Use;

    static System.Collections.Generic.IReadOnlyList<PadDevicePicker.DeviceInfo> ReadConnectedPads()
    {
        padScratch.Clear();
        var raw = Input.GetConnectedJoypads();
        using var owner = (Godot.Collections.Array)raw;
        for (int i = 0; i < raw.Count; i++)
        {
            int id = raw[i];
            padScratch.Add(new PadDevicePicker.DeviceInfo(id, Input.GetJoyName(id), Input.IsJoyKnown(id)));
        }
        return padScratch;
    }

    /// <summary>The active joypad device id currently polled, or -1 when no pad is connected.</summary>
    public static int ActiveDevice { get { Hook(); return picker.ActiveDevice; } }

    /// <summary>True when at least one real joypad is currently connected.</summary>
    public static bool HasConnectedPad { get { Hook(); return picker.HasRealPad; } }

    /// <summary>The layout of the active connected pad for <see cref="GamePadKeys"/>' face buttons, updated when any pad
    /// connects, disconnects, or takes input.</summary>
    public static int Kind
    {
        get { Hook(); return picker.LayoutKind; }
    }

    /// <summary>The make of the active pad (<see cref="PadModels"/>: its USB ids, GUID and name), <see cref="PadModel.None"/> while no pad is connected. Worked out again only when
    /// a pad connects or disconnects or another pad becomes the active one; 0 B otherwise.</summary>
    public static PadModel Model
    {
        get
        {
            if (ShotModel != PadModel.None) return ShotModel;
            Hook();
            int dev = picker.HasRealPad ? picker.ActiveDevice : -1;
            if (dev != modelDevice || modelStale)
            {
                modelDevice = dev;
                modelStale = false;
                model = dev < 0 ? PadModel.None : ModelOf(dev);
            }
            return model;
        }
    }

    /// <summary>A shot's pad make (<c>--pad-shot-model</c>, a headless run has no pad): the model <see cref="Model"/> reports, <see cref="PadModel.None"/> = the connected pad.</summary>
    public static PadModel ShotModel;

    static PadModel model;
    static int modelDevice = -1;
    static bool modelStale;

    static PadModel ModelOf(int device)
    {
        int vendor = -1, product = -1;
        var info = Input.GetJoyInfo(device);
        using var owner = info;
        if (info.TryGetValue("vendor_id", out var v) && int.TryParse(v.ToString(), out int vid)) vendor = vid;
        if (info.TryGetValue("product_id", out var p) && int.TryParse(p.ToString(), out int pid)) product = pid;
        // the engine adds xinput_index for an XInput (Xbox 360 / One protocol) pad on Windows only (drivers/sdl/joypad_sdl.cpp)
        return PadModels.Identify(Input.GetJoyName(device), Input.GetJoyGuid(device), vendor, product, info.ContainsKey("xinput_index"));
    }

    /// <summary>MS2InputService::GetPadKind through <see cref="PadDevicePicker.DetectedKind"/>: <see cref="PadKinds.None"/>
    /// when disabled, feature 0xb5 is off, or no real pad is connected; otherwise the active pad's kind.</summary>
    public static int DetectedKind(bool padFeature)
    {
        Hook();
        return picker.DetectedKind(Enabled, padFeature);
    }

    /// <summary>DetectGamePad with the polling just turned on (the key setting question of the global client, 0x140682cc0): the active pad's
    /// kind whatever the pad option says. Godot lists the pads all the time, so nothing is turned on here.</summary>
    public static int SearchKind(bool padFeature)
    {
        Hook();
        return picker.DetectedKind(true, padFeature);
    }

    /// <summary>Switches the active device when input arrives from another connected joypad. Returns true when
    /// <see cref="Kind"/> changed. 0 B on the hot path when <paramref name="device"/> is already active.</summary>
    public static bool NoteActivity(int device)
    {
        Hook();
        return picker.OnActivity(device);
    }

    /// <summary>Starts the connection watch (the game scene's build): the pads already there get their mapping and log line now.</summary>
    public static void Watch() => Hook();

    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        WireRumble();
        Input.JoyConnectionChanged += OnJoyConnection;
        var raw = Input.GetConnectedJoypads();
        using var owner = (Godot.Collections.Array)raw;
        for (int i = 0; i < raw.Count; i++) Map(raw[i]);
    }

    static void WireRumble()
    {
        var r = PadRumble.Shared;
        r.StartSink = startVibration;
        r.StopSink = stopVibration;
        r.ActiveDevice = activeDeviceFn;
        r.Clock = rumbleClock;
    }

    static void SyncRumbleGates()
    {
        if (vibrationFeature < 0) vibrationFeature = GameOptions.FeatureEnabled(PadRumble.VibrationFeature) ? 1 : 0;
        var r = PadRumble.Shared;
        r.FeatureEnabled = vibrationFeature == 1;
        r.PadEnabled = Enabled;
        r.VibrationEnabled = GameOptions.GamePad.Vibration;
        r.Strength = Ms2.Formats.Options.PadOptions.RumbleOf(Settings.PadRumbleStrength);   // 1 by default, 0 = off
        r.AppActive = MoveInput.IsAppActive;
    }

    /// <summary>MS2InputService::StartRumbleFor (@0x140d8b3e0, ms2inputservice.cpp:460-481) gated by feature 0xc3,
    /// gamepad enable, GameOptions.GamePad.Vibration, and window focus.</summary>
    public static bool StartRumbleFor(double seconds)
    {
        Hook();
        SyncRumbleGates();
        return PadRumble.Shared.StartRumbleFor(seconds);
    }

    /// <summary>Unk_SkillPauseEvent::StartPause's vibration call (stateskill.cpp:258-266): rumbles for
    /// <c>shakeDuration * GamePadRumbleMultiple</c>.</summary>
    public static bool StartSkillShakeRumble(float shakeDuration)
    {
        if (!(shakeDuration > 0f)) return false;
        Hook();
        SyncRumbleGates();
        return PadRumble.Shared.StartForSkillShake(shakeDuration);
    }

    /// <summary>MS2InputService::StopRumble (@0x140d8b560, ms2inputservice.cpp:485-493).</summary>
    public static void StopRumble() => PadRumble.Shared.StopRumble();

    public static PadInput Poll(KeyTable keys = null, bool forcePoll = false)
    {
        var pad = PadInput.Shared;
        if (keys != null) pad.Keys = keys;
        PadInput.DeadZone = Ms2.Formats.Options.PadOptions.DeadZoneOf(Settings.PadDeadZone);   // the option, live (0.2 by default)
        // the option off: nothing read, the state cleared once (the cursor mode with it, also one a pulled pad kept)
        if (!Enabled)
        {
            if (PadRumble.Shared.Active || PadRumble.Shared.Rumbling) PadRumble.Shared.StopRumble();
            if (!forcePoll)
            {
                if (pad.Present || pad.CursorMode) pad.Clear();
                return pad;
            }
        }
        pad.AppActive = MoveInput.IsAppActive;   // g_bAppActive
        if (PadRumble.Shared.Active || PadRumble.Shared.Rumbling)
        {
            SyncRumbleGates();
            PadRumble.Shared.Update(Time.GetTicksMsec() * 0.001);
        }
        ulong frame = Engine.GetProcessFrames();
        if (frame == polledFrame) return pad;
        polledFrame = frame;
        Hook();
        int dev = picker.ActiveDevice;
        if (dev < 0) { pad.Update(false, 0, 0, 0, 0, 0); return pad; }   // pulled: up, the cursor mode kept
        uint bits = 0;
        for (int key = GamePadKeys.DpadUp; key <= GamePadKeys.Select; key++)
            if (Down(dev, key)) bits |= PadInput.ButtonBit(key);
        float lx = Input.GetJoyAxis(dev, JoyAxis.LeftX), ly = Input.GetJoyAxis(dev, JoyAxis.LeftY);
        pad.Update(true, bits, PadInput.AxisValue(lx), PadInput.AxisValue(ly),
            PadInput.AxisValue(Input.GetJoyAxis(dev, JoyAxis.RightX)), PadInput.AxisValue(Input.GetJoyAxis(dev, JoyAxis.RightY)));
        pad.SetLeftStickRound(lx, ly);   // the move's round dead zone values (MoveInput: unless the original stick dead zone option)
        return pad;
    }

    static void OnJoyConnection(long device, bool on)
    {
        if (!on && (int)device == PadRumble.Shared.RumblingDevice) PadRumble.Shared.StopRumble();
        picker.OnConnection(device, on);
        modelStale = true;
        if (on) Map((int)device);
    }

    /// <summary>A pad Godot does not know gets the DualShock raw order on Windows (<see cref="PadMapping"/>, GitHub issue #128), then
    /// its connect line goes to the log: name, GUID, known, the joypad info, the kind and how its buttons are mapped.</summary>
    static void Map(int device)
    {
        string name = Input.GetJoyName(device), guid = Input.GetJoyGuid(device);
        bool known = Input.IsJoyKnown(device), windows = OS.GetName() == "Windows";
        if (PadMapping.NeedsDualShockMapping(known, windows, guid, name))
        {
            Input.AddJoyMapping(PadMapping.DualShockLine(guid, name), true);
            mappedGuids.Add(guid);
        }
        // the row stays in Godot's mapping list: the same pad plugged in again finds it there and comes known (Input's
        // joy_connection_changed), so the line names the row added here
        string mapping = !string.IsNullOrEmpty(guid) && mappedGuids.Contains(guid) ? PadMapping.DualShock
            : PadMapping.MappingOf(known, windows, guid, name);
        var info = new System.Collections.Generic.List<(string, string)>();
        foreach (var (key, value) in Input.GetJoyInfo(device)) info.Add((key.ToString(), value.ToString()));
        LastConnectLine = PadMapping.ConnectLine(device, name, guid, known, info, picker.LayoutKind, mapping);
        GD.Print(LastConnectLine);
    }

    static readonly System.Collections.Generic.HashSet<string> mappedGuids = new();

    /// <summary>The last pad connect line <see cref="Map"/> wrote to the log (null before a pad came).</summary>
    public static string LastConnectLine { get; private set; }

    /// <summary>Whether pad key <paramref name="key"/> is currently held on the active joypad.</summary>
    internal static bool KeyDown(int key)
    {
        Hook();
        int dev = picker.ActiveDevice;
        return dev >= 0 && Down(dev, key);
    }

    static bool Down(int dev, int key)
    {
        if (key == GamePadKeys.L2) return GamePadKeys.AnalogDown(Input.GetJoyAxis(dev, JoyAxis.TriggerLeft));
        if (key == GamePadKeys.R2) return GamePadKeys.AnalogDown(Input.GetJoyAxis(dev, JoyAxis.TriggerRight));
        int button = GamePadKeys.ButtonOfKey(key, picker.LayoutKind);
        return button >= 0 && Input.IsJoyButtonPressed(dev, (JoyButton)button);
    }
}
