using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's steps for the drags of a worn part (MS2_LIVE_COMBAT_STEP), after a talk that opened the hat edit, beauty shop or
/// dye window; the mouse goes through the scene's _Input, as a player's does:
/// partdrag:look:&lt;tag&gt; waits for a window and logs its drag and the item's floats; partdrag:hover:&lt;slot&gt; puts the cursor on the
/// worn item of an equip slot (its number); partdrag:left|right:&lt;slot&gt;:&lt;dx&gt;:&lt;dy&gt;:&lt;tag&gt; drags it by so many pixels;
/// partdrag:wheel:&lt;slot&gt;:&lt;notches&gt; turns the wheel over it; partdrag:save|reset|close:&lt;tag&gt; raise the window's callbacks;
/// partdrag:dyepick:&lt;slot&gt; chooses the worn item of a slot in the dye window;
/// partdrag:worn:&lt;slot&gt; logs the floats of the own items worn in it, without a window; partdrag:others:&lt;slot&gt; logs those of the other players.
/// </summary>
public partial class LiveSession
{
    static string Floats(EquipItem w) => w?.Appearance == null ? "none" : string.Join(" ", w.Appearance.Select(f => f.ToString("0.###", CultureInfo.InvariantCulture)));

    internal async Task<bool> PartDragStep(string step, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("partdrag:", StringComparison.Ordinal)) return false;
        var a = step.Split(':');
        if (player?.GetTree().CurrentScene is not Ms2Godot.Ui.HudScene hud) { check($"{step}: the HUD", false); return true; }
        string tag = a.Length > 2 ? a[^1] : "look";
        switch (a[1])
        {
            case "look":
                await until(() => hud.PartDragWindow != null, 60 * 20);
                check($"{step}: a window that drags a part opened", hud.PartDragWindow != null);
                await frames(240);
                GD.Print($"live: partdrag look: {hud.PartDragLine()}");
                shot($"partdrag_{tag}.png");
                break;
            case "worn":
            {
                var slot = (EquipSlot)int.Parse(a[2], CultureInfo.InvariantCulture);
                foreach (var w in Me.Outfit2.Concat(Me.Equips).Where(e => e.Slot == slot))
                    GD.Print($"live: partdrag worn {slot}: item {w.Id} floats [{Floats(w)}]");
                shot($"partdrag_worn{a[2]}.png");
                break;
            }
            case "others":
            {
                var slot = (EquipSlot)int.Parse(a[2], CultureInfo.InvariantCulture);
                foreach (var (id, w) in remote?.WornInSlot(slot) ?? Enumerable.Empty<(int, EquipItem)>())
                    GD.Print($"live: partdrag others: pc {id} {slot}: item {w?.Id} floats [{Floats(w)}]");
                shot($"partdrag_others_{tag}.png");
                break;
            }
            case "dyepick":
            {
                var slot = (EquipSlot)int.Parse(a[2], CultureInfo.InvariantCulture);
                bool ok = hud.PartDragDyePick(slot);
                check($"{step}: a listed item", ok);
                await frames(90);
                GD.Print($"live: partdrag dyepick: {ok}, {hud.PartDragLine()}");
                shot($"partdrag_dyepick{a[2]}.png");
                break;
            }
            case "hover":
            case "left":
            case "right":
            case "wheel":
            {
                var slot = (EquipSlot)int.Parse(a[2], CultureInfo.InvariantCulture);
                var at = hud.PartDragPoint(slot);
                check($"{step}: the part is on the screen", at != null);
                if (at is not { } p) { shot($"partdrag_{a[1]}_none.png"); break; }
                Input.WarpMouse(p);
                Motion(p - new Vector2(1, 0), p);
                await frames(5);
                GD.Print($"live: partdrag {a[1]} at {p}: {hud.PartDragLine()}");
                if (a[1] == "hover") { shot("partdrag_hover.png"); break; }
                if (a[1] == "wheel")
                {
                    int n = int.Parse(a[3], CultureInfo.InvariantCulture);
                    for (int i = 0; i < Math.Abs(n); i++)
                    {
                        var wheel = n > 0 ? MouseButton.WheelUp : MouseButton.WheelDown;
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = wheel, Pressed = true, Factor = 1, Position = p, GlobalPosition = p });
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = wheel, Pressed = false, Position = p, GlobalPosition = p });
                        await frames(3);
                    }
                }
                else
                {
                    var button = a[1] == "left" ? MouseButton.Left : MouseButton.Right;
                    var by = new Vector2(float.Parse(a[3], CultureInfo.InvariantCulture), float.Parse(a[4], CultureInfo.InvariantCulture));
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = p, GlobalPosition = p });
                    await frames(2);
                    var from = p;
                    for (int i = 1; i <= 12; i++)
                    {
                        var to = p + by * i / 12f;
                        Motion(from, to);
                        from = to;
                        await frames(2);
                    }
                    GD.Print($"live: partdrag {a[1]} held: {hud.PartDragLine()}, {hud.CameraEditLine()}");
                    shot($"partdrag_{tag}_held.png");
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = from, GlobalPosition = from });
                }
                await frames(30);
                GD.Print($"live: partdrag {a[1]} done: {hud.PartDragLine()}, {hud.CameraEditLine()}");
                shot($"partdrag_{tag}.png");
                break;
            }
            case "save":
            case "reset":
            case "close":
            {
                bool ok = hud.PartDragCallback(a[1]);
                await frames(90);
                if (a[1] == "close" && !Ms2.Ui.Hud.MessageBoxQueue.IsIdle)
                {
                    GD.Print("live: partdrag close: the leave box answered yes");
                    shot($"partdrag_{tag}_box.png");
                    Ms2.Ui.Hud.MessageBoxQueue.Layer?.ProcessKey("enter");
                    await frames(60);
                }
                GD.Print($"live: partdrag {a[1]}: callback {ok}, {hud.PartDragLine()}");
                shot($"partdrag_{tag}.png");
                break;
            }
            default:
                check($"{step}: a known partdrag step", false);
                break;
        }
        return true;

        static void Motion(Vector2 from, Vector2 to) =>
            Input.ParseInputEvent(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = to - from });
    }
}
