using System;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>The mouse cursor led by a pad alone, for the checks of windows that have no places for it: only
/// InputEventJoypadButton and InputEventJoypadMotion are sent.</summary>
static class PadHand
{
    /// <summary>How near the cursor has to come, in pixels of the window.</summary>
    const float Near = 9;

    static void Send(JoyButton b, bool down) => Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down });
    static void Lean(JoyAxis axis, float v) => Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = axis, AxisValue = v });
    static Vector2 Cursor => DisplayServer.MouseGetPosition() - DisplayServer.WindowGetPosition();

    /// <summary>Switches the pad on or off with its cursor mode; what the options were before comes back.</summary>
    public static async Task Use(Node check, bool on)
    {
        if (on) (MoveInput.GamePad, GameOptions.GamePad.Use) = (true, true);
        if (PadInput.Shared.CursorMode != on)
        {
            Send(JoyButton.Back, true); await Frames(check, 3);
            Send(JoyButton.Back, false); await Frames(check, 3);
        }
        if (!on) (MoveInput.GamePad, GameOptions.GamePad.Use) = (false, false);
        await Frames(check, 3);
    }

    /// <summary>Leads the cursor to a pixel of the window and presses there; false when it does not get there.</summary>
    public static async Task<bool> Click(Node check, Vector2 at)
    {
        bool there = false;
        for (int i = 0; i < 1500 && !there; i++)
        {
            var way = at - Cursor;
            there = Mathf.Abs(way.X) < Near && Mathf.Abs(way.Y) < Near;
            Send(JoyButton.LeftShoulder, !there && way.Length() < 90);
            Lean(JoyAxis.LeftX, there ? 0 : Push(way.X));
            Lean(JoyAxis.LeftY, there ? 0 : Push(way.Y));
            await Frames(check, 1);
        }
        await Frames(check, 3);
        if (!there) return false;
        Send(JoyButton.LeftStick, true); await Frames(check, 3);
        Send(JoyButton.LeftStick, false); await Frames(check, 3);
        return true;

        static float Push(float way) => Mathf.Abs(way) < Near ? 0 : Mathf.Sign(way) * Mathf.Clamp(Mathf.Abs(way) / 300f, 0.3f, 1f);
    }

    static async Task Frames(Node check, int n) { for (int i = 0; i < n; i++) await check.ToSignal(check.GetTree(), SceneTree.SignalName.ProcessFrame); }
}
