using System;
using Godot;

namespace Ms2Godot.Movement;

/// <summary>What the touch controls (HudScene.Touch) give the movement and the mouse handling: the stick and who owns a press.
/// Not in the client, which has no touch input. Everything here is idle while the controls are off.</summary>
public static class TouchInput
{
    /// <summary>The on-screen controls take fingers now.</summary>
    public static bool Active;

    /// <summary>The stick's direction (x right, y forward, unit length; zero in its middle) and its lean in percent on the
    /// farther axis, as <see cref="Ms2.Ui.PadInput.LeftStickPercent(bool)"/> gives the pad's.</summary>
    public static Vector2 Move;
    public static int Percent;

    /// <summary>True when the event is a mouse event the controls own (a finger's click on the interface, or the test mouse
    /// that stands for a finger): the click move does not read it.</summary>
    public static Func<InputEvent, bool> OwnsMouse;

    public static void Reset()
    {
        Active = false;
        Move = Vector2.Zero;
        Percent = 0;
        OwnsMouse = null;
    }
}
