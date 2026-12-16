using System;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/front_end_pad_lazy.tscn): with no joypad connected and pad polling disabled, neither
/// <see cref="LauncherScene"/> (front end) nor <see cref="HudScene"/> (field) creates <see cref="FrontEndPadLayer"/>.
/// Both scenes lazily create and attach it the moment a joypad connects (<see cref="Input.JoyConnectionChanged"/>)
/// or active joypad input arrives (<see cref="InputEventJoypadButton"/>). Quits with 0 on PASS, 1 on FAIL.
/// </summary>
public partial class FrontEndPadLazyCheck : Node
{
    int failures;

    void Check(bool ok, string what)
    {
        if (ok) { GD.Print("front end pad lazy: ok - " + what); return; }
        failures++;
        GD.PrintErr("front end pad lazy: FAIL - " + what);
    }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception ex) { failures++; GD.PrintErr("front end pad lazy: FAIL exception: " + ex); }
        GD.Print($"front end pad lazy: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task DropLayer()
    {
        if (FrontEndPadLayer.Instance is { } layer && IsInstanceValid(layer))
        {
            layer.GetParent()?.RemoveChild(layer);
            layer.Free();
        }
        await Frames(1);
    }

    async Task Run()
    {
        var root = GetTree().Root;
        bool prevPadUse = GameOptions.GamePad.Use;
        GameOptions.GamePad.Use = false;
        try
        {
            await DropLayer();
            Check(!PadPoll.Enabled && !PadPoll.HasConnectedPad, "precondition: pad polling off and no real pad connected");

            // 1. Front-end scene (LauncherScene): no FrontEndPadLayer on initial entry
            var launcher = new LauncherScene { Name = "Launcher" };
            root.CallDeferred(Node.MethodName.AddChild, launcher);
            await Frames(2);
            GetTree().CurrentScene = launcher;
            await Frames(2);

            Check(FrontEndPadLayer.Instance == null && root.GetNodeOrNull("FrontEndPadLayer") == null,
                "front-end LauncherScene creates no FrontEndPadLayer while no pad is connected and pad polling is off");

            // 2. Front-end pad connect path (JoyConnectionChanged)
            FrontEndPadWatch.OnJoyConnection(0, true);
            await Frames(2);
            Check(FrontEndPadLayer.Instance != null && root.GetNodeOrNull("FrontEndPadLayer") != null,
                "front-end JoyConnectionChanged(connected=true) lazily creates FrontEndPadLayer");

            // 3. Front-end pad input path (InputEventJoypadButton)
            await DropLayer();
            Check(FrontEndPadLayer.Instance == null, "FrontEndPadLayer reset before front-end input test");
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadDown, Pressed = true });
            await Frames(2);
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadDown, Pressed = false });
            await Frames(1);
            Check(FrontEndPadLayer.Instance != null && FrontEndPadLayer.PadSeenInFrontEnd && root.GetNodeOrNull("FrontEndPadLayer") != null,
                "front-end joypad button press lazily creates FrontEndPadLayer and marks PadSeenInFrontEnd");

            // Tear down launcher and reset layer before HudScene checks
            await DropLayer();
            GetTree().CurrentScene = this;
            launcher.QueueFree();
            await Frames(2);

            // 4. Field scene (HudScene): no FrontEndPadLayer on initial offline field load
            var hud = GD.Load<PackedScene>("res://ui/hud.tscn").Instantiate<HudScene>();
            AddChild(hud);
            for (int i = 0; i < 600 && !Field.LoadComplete; i++) await Frames(1);
            await Frames(2);

            Check(Field.LoadComplete, "offline field loaded for HudScene lazy pad check");
            Check(FrontEndPadLayer.Instance == null && root.GetNodeOrNull("FrontEndPadLayer") == null,
                "HudScene field load creates no FrontEndPadLayer while no pad is connected and pad polling is off");

            // 5. HudScene pad connect path (OnJoyConnection)
            var onJoy = typeof(HudScene).GetMethod("OnJoyConnection", BindingFlags.Instance | BindingFlags.NonPublic);
            Check(onJoy != null, "HudScene.OnJoyConnection found");
            onJoy?.Invoke(hud, new object[] { 0L, true });
            await Frames(2);
            Check(FrontEndPadLayer.Instance != null && root.GetNodeOrNull("FrontEndPadLayer") != null,
                "HudScene OnJoyConnection(connected=true) lazily creates FrontEndPadLayer");

            // 6. HudScene pad input path (InputEventJoypadButton)
            await DropLayer();
            Check(FrontEndPadLayer.Instance == null, "FrontEndPadLayer reset before HudScene input test");
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true });
            await Frames(2);
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = false });
            await Frames(1);
            Check(FrontEndPadLayer.Instance != null && root.GetNodeOrNull("FrontEndPadLayer") != null,
                "HudScene joypad button press lazily creates FrontEndPadLayer");

            await DropLayer();
            hud.QueueFree();
            await Frames(2);
        }
        finally
        {
            GameOptions.GamePad.Use = prevPadUse;
        }
    }
}
