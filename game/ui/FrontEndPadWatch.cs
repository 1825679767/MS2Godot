using System;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;

namespace Ms2Godot.Ui;

/// <summary>
/// Lightweight non-Node watcher for lazy <see cref="FrontEndPadLayer"/> creation. While no real joypad is connected
/// and <see cref="PadPoll.Enabled"/> is false, front-end scenes attach here instead of eagerly constructing the
/// <see cref="FrontEndPadLayer"/> <see cref="Node"/>; the moment a pad connects (<see cref="Input.JoyConnectionChanged"/>),
/// gamepad polling is enabled (<see cref="GameOptions.GamepadEnabledChanged"/>), or pad input arrives
/// (<see cref="OnInput"/>), <see cref="FrontEndPadLayer.Ensure"/> creates and attaches the layer and this watcher unhooks.
/// Also unhooks cleanly when the watched front-end scene leaves the tree.
/// </summary>
public static class FrontEndPadWatch
{
    static bool signalsHooked;
    static Node watchedScene;
    static SceneTree watchedTree;

    /// <summary>True while signal hooks (<see cref="Input.JoyConnectionChanged"/>, <see cref="GameOptions.GamepadEnabledChanged"/>) are active.</summary>
    internal static bool IsWatching => signalsHooked;

    /// <summary>True when a pad is already active/connected or the layer was already created.</summary>
    public static bool ShouldCreateNow() =>
        FrontEndPadLayer.Instance != null || PadPoll.Enabled || PadPoll.HasConnectedPad;

    /// <summary>Attaches lazy pad watching to a front-end scene; creates <see cref="FrontEndPadLayer"/> immediately
    /// only if a pad is already connected, pad polling is enabled, or the layer already exists.</summary>
    public static void Attach(Node scene)
    {
        Detach();
        if (scene == null) return;
        if (ShouldCreateNow())
        {
            FrontEndPadLayer.Ensure(scene);
            return;
        }
        watchedScene = scene;
        watchedTree = scene.GetTree();
        scene.TreeExiting += OnWatchedSceneExiting;
        HookSignals();
    }

    /// <summary>Unhooks all scene and global pad watch signals and drops scene/tree references.</summary>
    public static void Detach()
    {
        if (watchedScene != null && GodotObject.IsInstanceValid(watchedScene))
            watchedScene.TreeExiting -= OnWatchedSceneExiting;
        watchedScene = null;
        watchedTree = null;
        UnhookSignals();
    }

    static void OnWatchedSceneExiting() => Detach();

    static void HookSignals()
    {
        if (signalsHooked) return;
        signalsHooked = true;
        Input.JoyConnectionChanged += OnJoyConnection;
        GameOptions.GamepadEnabledChanged += OnGamepadEnabled;
    }

    static void UnhookSignals()
    {
        if (!signalsHooked) return;
        signalsHooked = false;
        Input.JoyConnectionChanged -= OnJoyConnection;
        GameOptions.GamepadEnabledChanged -= OnGamepadEnabled;
    }

    internal static void OnJoyConnection(long device, bool connected)
    {
        if (!connected) return;
        EnsureFromWatched();
    }

    static void OnGamepadEnabled(bool use)
    {
        if (use) EnsureFromWatched();
    }

    static void EnsureFromWatched()
    {
        var target = watchedScene != null && GodotObject.IsInstanceValid(watchedScene)
            ? watchedScene
            : (watchedTree != null && GodotObject.IsInstanceValid(watchedTree) ? watchedTree.CurrentScene : null);
        if (target != null && GodotObject.IsInstanceValid(target) && FrontEndPadLayer.Ensure(target) != null)
            Detach();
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

    /// <summary>Called from front-end scenes' <c>_Input</c>: while <see cref="FrontEndPadLayer"/> is not yet in the
    /// scene tree, creates it lazily on the first active joypad event, detaches the watch signals, and latches the
    /// press in <see cref="FrontEndPadLayer.HandleFirstInput"/> so same-frame press+release taps are not lost while
    /// <c>CallDeferred(AddChild)</c> is pending. Zero allocations on keyboard/mouse events or once in tree.</summary>
    public static void OnInput(Node scene, InputEvent e)
    {
        if (FrontEndPadLayer.InTree) return;
        if (!IsActivePadEvent(e))
        {
            if (scene is LauncherScene && FrontEndPadLayer.Instance != null
                && (e is InputEventJoypadButton { Device: 0 } || e is InputEventJoypadMotion { Device: 0 })
                && scene.GetViewport() is { } vp)
                vp.SetInputAsHandled();
            return;
        }
        var layer = FrontEndPadLayer.Ensure(scene);
        if (layer != null) Detach();
        layer?.HandleFirstInput(scene, e);
    }
}
