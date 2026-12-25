#if MS2_DEVTOOLS
using System;
using System.Text.Json.Nodes;
using Godot;
using Ms2.Devtools;

namespace Ms2Godot;

public partial class DevEndpoint
{
    /// <summary>
    /// input {touch, x, y, finger, ms, tox, toy}: a finger as a touch screen sends it, never a mouse. "tap" goes down and is lifted
    /// after ms (80; a long press is a longer one), "drag" goes from x, y to tox, toy in ms (300), a step each frame, and is lifted
    /// there; "down", "move" and "up" are its parts, for one finger that holds while another taps. Answers at once: the finger is
    /// lifted later, over the frames, as a real one is.
    /// </summary>
    JsonNode Touch(Request r, string what)
    {
        int finger = r.GetInt("finger");
        if (finger is < 0 or > 9) throw new ArgumentException("finger is 0 to 9");
        var at = new Vector2((float)r.GetDouble("x"), (float)r.GetDouble("y"));
        var to = new Vector2((float)r.GetDouble("tox", at.X), (float)r.GetDouble("toy", at.Y));
        switch (what)
        {
            case "down" or "true": Finger(finger, at, true); break;
            case "up" or "false": Finger(finger, at, false); break;
            case "move": FingerMoves(finger, at); break;
            case "tap": Tap(finger, at, Math.Clamp(r.GetInt("ms", 80), 1, 10000)); break;
            case "drag": Drag(finger, at, to, Math.Clamp(r.GetInt("ms", 300), 1, 10000)); break;
            default: throw new ArgumentException("unknown touch " + what);
        }
        return new JsonObject { ["sent"] = "touch " + what, ["finger"] = finger, ["at"] = Struct(at) };
    }

    // a parsed touch is read as window pixels, as a parsed mouse event is
    void Finger(int finger, Vector2 at, bool down) =>
        Godot.Input.ParseInputEvent(new InputEventScreenTouch { Index = finger, Position = GetViewport().GetFinalTransform() * at, Pressed = down });

    void FingerMoves(int finger, Vector2 at) =>
        Godot.Input.ParseInputEvent(new InputEventScreenDrag { Index = finger, Position = GetViewport().GetFinalTransform() * at });

    async void Tap(int finger, Vector2 at, int ms)
    {
        Finger(finger, at, true);
        await ToSignal(GetTree().CreateTimer(ms / 1000.0), SceneTreeTimer.SignalName.Timeout);
        if (IsInsideTree()) Finger(finger, at, false);
    }

    async void Drag(int finger, Vector2 from, Vector2 to, int ms)
    {
        Finger(finger, from, true);
        ulong start = Time.GetTicksMsec();
        for (float part = 0f; part < 1f;)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInsideTree()) return;
            part = Math.Min(1f, (Time.GetTicksMsec() - start) / (float)ms);
            FingerMoves(finger, from.Lerp(to, part));
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (IsInsideTree()) Finger(finger, to, false);
    }
}
#endif
