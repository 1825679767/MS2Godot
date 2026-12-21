using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/wheel_key.tscn, game data) of the modifier + wheel keys (port extension, Ms2.Formats.Options.WheelKeys,
/// HudScene.MouseKeys) in the offline field, through the viewport's input as a real notch comes in:
/// - a notch under Ctrl whose wheel key is unbound reaches the field's camera zoom (the control: the notch path is live);
/// - a notch under Ctrl with Ctrl+Wheel Up bound to a move action (an action only a held read uses) is the key's press and
///   leaves the camera zoom alone;
/// - the pressed wheel key reads held through the whole next frame (the notch comes in before the frame's processing) and
///   goes up once a physics step has run after the press;
/// - quick slot 1 bound to Shift+Wheel Down labels it with the short form "S+WhDn" (the full name clips on the slot);
///   with <c>--shot-dir DIR</c> on a display (not headless) that slot is saved as
///   wheel-key-&lt;w&gt;x&lt;h&gt;-slot.png. <c>--size WxH</c> sizes the window (with the options file's resolution set to the
///   same size).
/// The bindings are put back at the end. Needs <c>--options-file</c> after "--" (a lane-local GameOption.xml).
/// Quits 0 when all hold, 1 on a failure, 2 without --options-file.
/// </summary>
public partial class WheelKeyCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var size = new Vector2I(1280, 720);
        string shots = null;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--options-file") optionsFile = true;
            if (args[i] == "--shot-dir") shots = args[i + 1];
            if (args[i] == "--size" && args[i + 1].Split('x') is { Length: 2 } wh && int.TryParse(wh[0], out int w) && int.TryParse(wh[1], out int h))
                size = new Vector2I(w, h);
        }
        if (!optionsFile)
        {
            GD.Print("wheel key: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = size;
        // before the HUD in each frame: a notch pushed here comes in ahead of the HUD's frame, as the engine's input does
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new WheelKeyDriver { ShotDir = shots, ProcessPriority = -1000 });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class WheelKeyDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    const int CtrlWheelUp = 0xb3, CtrlWheelDown = 0xb4, ShiftWheelDown = 0xb6;
    public string ShotDir;
    readonly List<string> fails = new();
    readonly List<(int Key, KeyBinding Row)> restore = new();
    HudScene hud;
    KeyTable keys;
    int ticks, step, wait, heldFrames;
    ulong settleAt;
    ulong pressPhysics;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    bool Headless => DisplayServer.GetName() == "headless";

    static bool KeyIdDown(int id) => (bool)typeof(HudScene).GetMethod("KeyIdDown", PrivateStatic)!.Invoke(null, new object[] { id })!;

    static FieldInfo ZoomInput => typeof(Field).GetField("zoomInput", Private)!;

    void Bind(int key, int type, long code, int priority)
    {
        if (keys.TryGetBinding(key, out var row)) restore.Add((key, row));
        Check(keys.SetBinding(key, type, code, 0, priority) || keys.GetKeyAction(key) == code, $"key 0x{key:x} took no binding to 0x{code:x}");
    }

    /// <summary>A wheel notch under Ctrl or Shift over the middle of the field, through the viewport's input (the HUD's _Input,
    /// then the field's _UnhandledInput); returns the field's zoom input it left.</summary>
    int Notch(bool up, bool ctrl, bool shift)
    {
        var vp = GetViewport();
        var at = (Vector2)GetTree().Root.Size * 0.5f;
        using (var move = new InputEventMouseMotion { Position = at, GlobalPosition = at }) vp.PushInput(move);
        Check(!As3View.AnyMouseOverUi(vp), $"the pointer at {vp.GetMousePosition()} is over a window: the check's notches cannot reach the field");
        ZoomInput.SetValue(Field.Active, 0);
        using (var e = new InputEventMouseButton { ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true,
            CtrlPressed = ctrl, ShiftPressed = shift, Position = at, GlobalPosition = at, Factor = 1f }) vp.PushInput(e);
        using (var r = new InputEventMouseButton { ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = false,
            CtrlPressed = ctrl, ShiftPressed = shift, Position = at, GlobalPosition = at }) vp.PushInput(r);
        return (int)ZoomInput.GetValue(Field.Active)!;
    }

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h.IsInsideTree() && Field.LoadComplete && Field.Active != null)
            {
                hud = h;
                wait = 30;
                // the pointer to the middle of the field: the views sample it (every 50 ms) from the input's position when headless,
                // from the display's pointer otherwise
                var at = (Vector2)GetTree().Root.Size * 0.5f;
                if (!Headless) Input.WarpMouse(at);
                using (var move = new InputEventMouseMotion { Position = at, GlobalPosition = at }) Input.ParseInputEvent(move);
                settleAt = Time.GetTicksMsec() + 300;
            }
            else if (++ticks > 1200) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if (wait > 0 || Time.GetTicksMsec() < settleAt) { wait--; return; }
        switch (step++)
        {
            case 0:
            {
                var model = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
                keys = model.Keys;
                Check(keys.GetKeyAction(CtrlWheelUp) == 0 && keys.GetKeyAction(CtrlWheelDown) == 0, "a default table binds a Ctrl wheel key");
                // the control: an unbound Ctrl+Wheel Down notch zooms out, as before the wheel keys
                int zoom = Notch(false, true, false);
                GD.Print($"wheel key: unbound Ctrl+Wheel Down zoom input {zoom}");
                Check(zoom == -1, $"an unbound Ctrl+Wheel Down notch left the zoom input at {zoom}, not -1: the notch does not reach the field");
                Check(!KeyIdDown(CtrlWheelDown), "the unbound Ctrl+Wheel Down reads held");
                int moveKey = keys.FindKeyByActionAndPriority(KeyTable.MoveUpAction, 0);
                Bind(CtrlWheelUp, moveKey > 0 && keys.TryGetBinding(moveKey, out var moveRow) ? moveRow.Type : 1, KeyTable.MoveUpAction, 1);
                wait = 2;
                break;
            }
            case 1:
            {
                int zoom = Notch(true, true, false);
                pressPhysics = Engine.GetPhysicsFrames();
                GD.Print($"wheel key: bound Ctrl+Wheel Up (move up) zoom input {zoom}, held {KeyIdDown(CtrlWheelUp)}");
                Check(zoom == 0, $"a notch on Ctrl+Wheel Up bound to a move action also zoomed the camera (zoom input {zoom})");
                Check(KeyIdDown(CtrlWheelUp), "the bound Ctrl+Wheel Up does not read held after its notch");
                break;
            }
            case 2:
                // the HUD's frame after the notch has run: a reader there, and every reader before the HUD now, sees it held
                Check(KeyIdDown(CtrlWheelUp), "the wheel key went up in the frame of its notch: the next frame's readers never see it held");
                heldFrames = 1;
                step = 3;
                break;
            case 3:
                if (KeyIdDown(CtrlWheelUp))
                {
                    if (++heldFrames > 600) { Check(false, "the wheel key stayed held for 600 frames"); step = 4; }
                    else step = 3;
                    break;
                }
                GD.Print($"wheel key: held {heldFrames} frames, {Engine.GetPhysicsFrames() - pressPhysics} physics steps");
                Check(Engine.GetPhysicsFrames() > pressPhysics, "the wheel key went up before a physics step had run with it held");
                break;
            case 4:
            {
                // quick slot 1 on Shift+Wheel Down: its name on the slot's key label
                int slotKey = keys.FindKeyByQuickSlot(0, 0), type = 1;
                if (slotKey > 0 && keys.TryGetBinding(slotKey, out var row))
                {
                    type = row.Type;
                    restore.Add((slotKey, row));
                    keys.SetBinding(slotKey, row.Type, 0, 0, row.Priority);
                }
                Bind(ShiftWheelDown, type, KeyTable.FirstQuickSlotAction, 0);
                Check(keys.FindKeyByQuickSlot(0, 0) == ShiftWheelDown, "quick slot 1 is not on Shift+Wheel Down");
                Check(keys.GetKeyName(ShiftWheelDown) == "Shift+Wheel Down", $"Shift+Wheel Down is named \"{keys.GetKeyName(ShiftWheelDown)}\"");
                Check(keys.GetSlotKeyLabel(ShiftWheelDown) == "S+WhDn", $"Shift+Wheel Down's slot label is \"{keys.GetSlotKeyLabel(ShiftWheelDown)}\"");
                var info = typeof(HudScene).GetField("playerInfo", Private)!.GetValue(hud);
                info?.GetType().GetMethod("RefreshQuickSlots")!.Invoke(info, null);
                wait = 20;
                break;
            }
            case 5:
                if (ShotDir != null && !Headless)
                {
                    var size = GetTree().Root.Size;
                    string path = $"{ShotDir}/wheel-key-{size.X}x{size.Y}-slot.png";
                    GetViewport().GetTexture().GetImage().SavePng(path);
                    GD.Print($"wheel key: shot {path}");
                }
                Done();
                break;
        }
    }

    void Done()
    {
        for (int i = restore.Count - 1; i >= 0; i--)
        {
            var (key, row) = restore[i];
            keys.SetBinding(key, row.Type, row.Code, row.Slot, row.Priority);
        }
        foreach (var f in fails) GD.PrintErr("wheel key: " + f);
        GD.Print(fails.Count == 0 ? "wheel key: PASS" : $"wheel key: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
