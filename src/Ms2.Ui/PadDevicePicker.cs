using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>
/// Tracks the single active connected joypad and its <see cref="PadKinds"/> layout, matching
/// MS2InputService::DetectGamePad (@0x140d8be40, ms2inputservice.cpp:669-712):
/// <list type="bullet">
/// <item>When picking among real connected joypads: prefers an XInput-named pad first (client slots 0..3), then a known
/// gamepad (skipping unknown virtual joysticks / accelerometers occupying slot 0), then any connected joypad.</item>
/// <item>The picked active device stays bound until it disconnects or another connected device reports player input
/// (<see cref="OnActivity"/>), and that single active device determines both button/axis reads and <see cref="LayoutKind"/>
/// / <see cref="DetectedKind"/>.</item>
/// <item>Before any connection event when no real joypad is enumerated (synthetic headless input on device 0), keeps
/// device 0 as a synthetic fallback with <see cref="PadKinds.XInput"/> layout and <see cref="HasRealPad"/> false.</item>
/// </list>
/// Zero allocations on the per-frame read path; only refreshes on connection changes or device switches.
/// </summary>
public sealed class PadDevicePicker
{
    public readonly record struct DeviceInfo(int Device, string Name, bool Known);

    readonly Func<IReadOnlyList<DeviceInfo>> enumerate;
    readonly List<DeviceInfo> devices = new(4);
    bool initialized;
    bool syntheticConnected = true;
    int activeDevice = -1;
    int activeKind = PadKinds.XInput;
    bool activeKnown;
    bool hasRealPad;
    int lastMissedDevice = -1;

    public PadDevicePicker(Func<IReadOnlyList<DeviceInfo>> enumerate) => this.enumerate = enumerate;

    void EnsureInit()
    {
        if (initialized) return;
        initialized = true;
        RefreshDevices();
        Pick();
    }

    /// <summary>The active joypad device id to poll, or -1 when no pad is connected.</summary>
    public int ActiveDevice { get { EnsureInit(); return activeDevice; } }

    /// <summary>Whether an active pad (real or synthetic fallback) is currently available to poll.</summary>
    public bool Connected { get { EnsureInit(); return activeDevice >= 0; } }

    /// <summary>Whether at least one real joypad from <see cref="enumerate"/> is connected.</summary>
    public bool HasRealPad { get { EnsureInit(); return hasRealPad; } }

    /// <summary>Face-button layout kind (<see cref="PadKinds.XInput"/> or <see cref="PadKinds.Dual"/>) for the active device
    /// (<see cref="PadKinds.XInput"/> when no real pad is connected).</summary>
    public int LayoutKind { get { EnsureInit(); return hasRealPad ? activeKind : PadKinds.XInput; } }

    /// <summary>MS2InputService::GetPadKind (@0x140d8be40 / :623-626): <see cref="PadKinds.None"/> while disabled,
    /// feature 0xb5 is off, or no real pad is connected; otherwise the active pad's kind.</summary>
    public int DetectedKind(bool enabled, bool featureOn)
    {
        EnsureInit();
        return !enabled || !featureOn || !hasRealPad ? PadKinds.None : activeKind;
    }

    /// <summary>Handles Godot's joy_connection_changed signal for <paramref name="device"/>.</summary>
    public void OnConnection(long device, bool on)
    {
        initialized = true;
        lastMissedDevice = -1;
        int id = (int)device;
        RefreshDevices();
        if (on)
        {
            int added = FindIndex(id);
            if (added >= 0)
            {
                syntheticConnected = false;
                if (!hasRealPad || FindIndex(activeDevice) < 0 || (!activeKnown && devices[added].Known)) Pick();
            }
            else
            {
                // Synthetic connect signal in headless tests (not in GetConnectedJoypads): bind this device id with XInput fallback
                syntheticConnected = true;
                if (!hasRealPad)
                {
                    activeDevice = id;
                    activeKind = PadKinds.XInput;
                    activeKnown = false;
                }
            }
            return;
        }
        // Disconnected
        if (devices.Count == 0)
        {
            hasRealPad = false;
            activeKnown = false;
            if (activeDevice == id)
            {
                syntheticConnected = false;
                activeDevice = -1;
                activeKind = PadKinds.XInput;
            }
            return;
        }
        if (activeDevice == id || FindIndex(activeDevice) < 0) Pick();
    }

    /// <summary>
    /// Switches the active device when input arrives from a different connected joypad (e.g. a second controller or a real
    /// pad when a virtual joystick occupies slot 0). Unknown virtual devices cannot steal focus from a known active gamepad.
    /// Returns true when <see cref="LayoutKind"/> changed. Zero allocations on the hot path.
    /// </summary>
    public bool OnActivity(int device)
    {
        EnsureInit();
        if (device < 0 || (device == activeDevice && activeDevice >= 0) || device == lastMissedDevice) return false;
        int prevKind = LayoutKind;
        int idx = FindIndex(device);
        if (idx < 0)
        {
            RefreshDevices();
            idx = FindIndex(device);
            if (idx < 0)
            {
                lastMissedDevice = device;
                return false;
            }
        }
        var d = devices[idx];
        if (activeKnown && !d.Known) return false;
        lastMissedDevice = -1;
        activeDevice = d.Device;
        activeKind = KindOfName(d.Name);
        activeKnown = d.Known;
        hasRealPad = true;
        syntheticConnected = false;
        return LayoutKind != prevKind;
    }

    void RefreshDevices()
    {
        devices.Clear();
        var list = enumerate();
        if (list == null) return;
        for (int i = 0; i < list.Count; i++) devices.Add(list[i]);
    }

    int FindIndex(int device)
    {
        for (int i = 0; i < devices.Count; i++)
            if (devices[i].Device == device) return i;
        return -1;
    }

    void Pick()
    {
        if (devices.Count == 0)
        {
            hasRealPad = false;
            activeKnown = false;
            activeDevice = syntheticConnected ? 0 : -1;
            activeKind = PadKinds.XInput;
            return;
        }
        bool anyKnown = false;
        for (int i = 0; i < devices.Count; i++)
            if (devices[i].Known) { anyKnown = true; break; }
        // Keep current real active device if it is still connected (DetectGamePad: if (m_spGamePad) return;),
        // unless it was an unknown fallback and a known gamepad is now connected.
        bool wasReal = hasRealPad;
        hasRealPad = true;
        syntheticConnected = false;
        int existing = wasReal ? FindIndex(activeDevice) : -1;
        if (existing >= 0 && (devices[existing].Known || !anyKnown))
        {
            activeKind = KindOfName(devices[existing].Name);
            activeKnown = devices[existing].Known;
            return;
        }
        // 1. First known XInput-named pad (DetectGamePad slots 0..3)
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i].Known && PadKinds.IsXInputName(devices[i].Name))
            {
                activeDevice = devices[i].Device;
                activeKind = PadKinds.XInput;
                activeKnown = true;
                return;
            }
        }
        // 2. First known gamepad (skips unknown virtual joysticks / accelerometers on slot 0)
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i].Known)
            {
                activeDevice = devices[i].Device;
                activeKind = KindOfName(devices[i].Name);
                activeKnown = true;
                return;
            }
        }
        // 3. First unknown XInput-named pad
        for (int i = 0; i < devices.Count; i++)
        {
            if (PadKinds.IsXInputName(devices[i].Name))
            {
                activeDevice = devices[i].Device;
                activeKind = PadKinds.XInput;
                activeKnown = false;
                return;
            }
        }
        // 4. First connected joypad of any kind (DirectInput8 fallback)
        activeDevice = devices[0].Device;
        activeKind = KindOfName(devices[0].Name);
        activeKnown = devices[0].Known;
    }

    static int KindOfName(string name) => PadKinds.IsXInputName(name) ? PadKinds.XInput : PadKinds.Dual;
}
