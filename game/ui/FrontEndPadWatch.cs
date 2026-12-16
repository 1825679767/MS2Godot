using System;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;

namespace Ms2Godot.Ui;

/// <summary>
/// Lightweight non-Node watcher for lazy <see cref="FrontEndPadLayer"/> creation. While no real joypad is connected
/// and <see cref="PadPoll.Enabled"/> is false, front-end scenes attach here instead of eagerly constructing the
/// <see cref="FrontEndPadLayer"/> <see cref="Node"/>; the moment a pad connects (<see cref="Input.JoyConnectionChanged"/>)
/// or pad input arrives (<see cref="OnInput"/>), <see cref="FrontEndPadLayer.Ensure"/> creates and attaches the layer.
/// </summary>
public static class FrontEndPadWatch
{
    static bool joyHooked;
    static SceneTree watchedTree;

    /// <summary>True when a pad is already active/connected or the layer was already created.</summary>
    public static bool ShouldCreateNow() =>
        FrontEndPadLayer.Instance != null || PadPoll.Enabled || PadPoll.HasConnectedPad;

    /// <summary>Attaches lazy pad watching to a front-end scene; creates <see cref="FrontEndPadLayer"/> immediately
    /// only if a pad is already connected, pad polling is enabled, or the layer already exists.</summary>
    public static void Attach(Node scene)
    {
        if (scene == null) return;
        watchedTree = scene.GetTree();
        if (ShouldCreateNow())
        {
            FrontEndPadLayer.Ensure(scene);
            return;
        }
        HookJoyConnection();
    }

    static void HookJoyConnection()
    {
        if (joyHooked) return;
        joyHooked = true;
        Input.JoyConnectionChanged += OnJoyConnection;
    }

    internal static void OnJoyConnection(long device, bool connected)
    {
        if (!connected) return;
        if (watchedTree?.CurrentScene is { } cur && GodotObject.IsInstanceValid(cur))
            FrontEndPadLayer.Ensure(cur);
    }

    /// <summary>True when <paramref name="e"/> is an active joypad press or stick/trigger motion past the dead zone.</summary>
    public static bool IsActivePadEvent(InputEvent e)
    {
        if (e is InputEventJoypadButton { Device: 0, Pressed: true }) return true;
        if (e is InputEventJoypadMotion { Device: 0 } jm)
        {
            return jm.Axis is JoyAxis.TriggerLeft or JoyAxis.TriggerRight
                ? GamePadKeys.AnalogDown(jm.AxisValue)
                : MathF.Abs(jm.AxisValue) >= PadInput.DeadZone;
        }
        return false;
    }

    /// <summary>Called from front-end scenes' <c>_Input</c>: creates <see cref="FrontEndPadLayer"/> lazily on the first
    /// active joypad event and forwards that event so the first press is never lost while <c>CallDeferred</c> is pending.
    /// Zero allocations on keyboard/mouse events or once the layer exists.</summary>
    public static void OnInput(Node scene, InputEvent e)
    {
        if (FrontEndPadLayer.Instance != null) return;
        if (!IsActivePadEvent(e)) return;
        var layer = FrontEndPadLayer.Ensure(scene);
        layer?.HandleFirstInput(scene, e);
    }
}
