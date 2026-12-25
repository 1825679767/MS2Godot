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
    /// <summary>The window's size against the smallest one: how near the cursor has to come goes with it.</summary>
    static float Scale(Node check) => Mathf.Max(1, check.GetViewport().GetVisibleRect().Size.Y / 720f);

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
        // on a busy computer the display tells of the last steps some frames late and a slow frame makes a long step: only a cursor that
        // rests at its place counts, and one that went past it takes single steps with a rest after each
        bool there = false, single = false;
        for (int i = 0; i < 1500 && !there; i++)
        {
            var way = at - Cursor;
            bool near = Close(way);
            Send(JoyButton.LeftShoulder, !near && way.Length() < 90 * Scale(check));
            Lean(JoyAxis.LeftX, near ? 0 : Push(way.X));
            Lean(JoyAxis.LeftY, near ? 0 : Push(way.Y));
            await Frames(check, 1);
            if (!near && !single) continue;
            Lean(JoyAxis.LeftX, 0);
            Lean(JoyAxis.LeftY, 0);
            await Frames(check, near ? 12 : 6);
            there = near && Close(at - Cursor);
            single |= near && !there;
        }
        Send(JoyButton.LeftShoulder, false);
        if (!there) return false;
        Send(JoyButton.LeftStick, true); await Frames(check, 3);
        Send(JoyButton.LeftStick, false); await Frames(check, 3);
        return true;

        float Near() => 9 * Scale(check);
        bool Close(Vector2 way) => Mathf.Abs(way.X) < Near() && Mathf.Abs(way.Y) < Near();
        float Push(float way) => Mathf.Abs(way) < Near() ? 0 : Mathf.Sign(way) * Mathf.Clamp(Mathf.Abs(way) / 300f, 0.3f, 1f);
    }

    static async Task Frames(Node check, int n) { for (int i = 0; i < n; i++) await check.ToSignal(check.GetTree(), SceneTree.SignalName.ProcessFrame); }
}
