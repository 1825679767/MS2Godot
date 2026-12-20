#if MS2_TESTHOOKS
using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's home camera steps (MS2_LIVE_COMBAT_STEP): homecam:&lt;shot name&gt; prints the camera mode the field runs, the one the
/// player's fall return reports and the shown camera's pose, then shoots; freecam:on and freecam:off are the home menu's free camera
/// option (the camera mode and the help dialog); camkeys:&lt;key&gt;:&lt;frames&gt; holds W, A, S or D for that many frames; zoomkeys:&lt;in|out&gt;:&lt;frames&gt; holds the key bound to the zoom action;
/// camwheel:&lt;in|out&gt;:&lt;notches&gt; turns the mouse wheel that many notches at (640, 300);
/// keyaction:&lt;Godot key&gt;:&lt;action&gt; presses that physical key and reports whether the key table's action reads as held;
/// textfocus:&lt;on|off&gt; presses Enter for the chat input and prints the text field focus;
/// homeopt:&lt;mode&gt;:&lt;index&gt; sends RequestCube 0x33 (backdrop), 0x34 (light) or 0x36 (camera) with that row index, as the home
/// inside option dialog does, and waits for the answer.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> HomeCameraStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        string Pose()
        {
            var cam = triggerField?.GetViewport()?.GetCamera3D();
            if (cam == null) return "no camera";
            var p = cam.GlobalPosition; var f = -cam.GlobalTransform.Basis.Z;
            return $"eye ({p.X:F0}, {p.Y:F0}, {p.Z:F0}) looking ({f.X:F2}, {f.Y:F2}, {f.Z:F2})";
        }
        if (step.StartsWith("homecam:"))
        {
            await frames(30);
            GD.Print($"live: combat {step}: field camera mode {CameraModeId}, fall return reports {player?.CameraModeType?.Invoke()}, {Pose()}");
            shot(step[8..] + ".png");
            return true;
        }
        if (step.StartsWith("freecam:"))
        {
            bool on = step[8..] == "on";
            SetFreeCamera(on);
            hud.SetCameraModeHelp(on);
            await frames(30);
            GD.Print($"live: combat {step}: field camera mode {CameraModeId}, fall return reports {player?.CameraModeType?.Invoke()}, {Pose()}");
            check($"{step}: camera mode {(on ? 6 : 17)}", CameraModeId == (on ? 6 : 17));
            shot($"freecam_{step[8..]}.png");
            return true;
        }
        if (step.StartsWith("camkeys:"))
        {
            var parts = step[8..].Split(':');
            var key = parts[0].ToUpperInvariant() switch { "W" => Key.W, "A" => Key.A, "S" => Key.S, _ => Key.D };
            int n = int.Parse(parts[1]);
            string before = Pose();
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            await frames(n);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(2);
            GD.Print($"live: combat {step}: before {before}; after {Pose()}");
            return true;
        }
        if (step.StartsWith("zoomkeys:"))
        {
            // zoomkeys:<in|out>:<frames>: the key the key table binds to the zoom action, held for that many frames
            var parts = step[9..].Split(':');
            bool zoomIn = parts[0] == "in";
            int n = int.Parse(parts[1]);
            if (hud.ZoomKey(zoomIn) is not { } key) { check($"{step}: a key is bound", false); return true; }
            string before = Pose();
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            await frames(n);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(60);
            GD.Print($"live: combat {step}: key {key}; before {before}; after {Pose()}");
            return true;
        }
        if (step.StartsWith("camwheel:"))
        {
            // camwheel:<in|out>:<notches>: that many mouse wheel notches at (640, 300) through Godot's input, 0.15 s apart,
            // as a player zooms the camera (the original client's shots take theirs the same way)
            var parts = step[9..].Split(':');
            var b = parts[0] == "in" ? MouseButton.WheelUp : MouseButton.WheelDown;
            int n = int.Parse(parts[1]);
            var at = new Vector2(640, 300);
            string before = Pose();
            for (int i = 0; i < n; i++)
            {
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Position = at, GlobalPosition = at });
                await frames(2);
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Position = at, GlobalPosition = at });
                await frames(7);
            }
            await frames(60);
            GD.Print($"live: combat {step}: before {before}; after {Pose()}");
            return true;
        }
        if (step.StartsWith("keyaction:"))
        {
            // keyaction:<Godot key>:<action>: press the physical key, read the action's held state, let go
            var parts = step[10..].Split(':');
            var key = Enum.Parse<Key>(parts[0]);
            long action = long.Parse(parts[1]);
            bool idle = hud.ActionHeld(action);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            await frames(5);
            bool held = hud.ActionHeld(action);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(5);
            GD.Print($"live: combat {step}: action {action} held before the press {idle}, while {key} is down {held}, after {hud.ActionHeld(action)}; keys bound: {hud.ActionKeysText(action)}");
            check($"{step}: pressing {key} holds action {action}", !idle && held);
            return true;
        }
        if (step.StartsWith("textfocus:"))
        {
            // textfocus:on|off: Enter opens (or sends and closes) the chat input; prints whether a text field has the focus
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true });
            await frames(2);
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = false });
            await frames(20);
            GD.Print($"live: combat {step}: text field focused {Ms2.Ui.InputBlock.TextFieldFocused()}");
            return true;
        }
        if (step.StartsWith("homeopt:"))
        {
            var parts = step[8..].Split(':');
            byte mode = byte.Parse(parts[0]), index = byte.Parse(parts[1]);
            string before = Pose();
            SendHomeInsideOption(mode, index);
            await frames(120);
            GD.Print($"live: combat {step}: cube map bg {CubeMap.Background} light {CubeMap.Lighting} camera {CubeMap.Camera}; field camera mode {CameraModeId}; before {before}; after {Pose()}");
            shot($"homeopt_{mode}_{index}.png");
            return true;
        }
        return false;
    }
}
#endif
