using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pad_device.tscn, game data) that gamepad polling follows the active connected device
/// rather than hardcoding device 0 (MS2InputService::DetectGamePad @0x140d8be40, ms2inputservice.cpp:669-710):
/// - disconnecting device 0 and connecting device 1 polls stick motion and buttons from device 1;
/// - MoveInput.Read(), HudScene.KeyIdDown(), and HudScene.PadKeyDown() all read device 1;
/// - disconnecting device 1 clears PadInput.Shared.Present.
/// Run with `-- --options-file &lt;file&gt;`. Quits 0 on pass, 1 on fail, 2 without --options-file.
/// </summary>
public partial class PadDeviceCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") optionsFile = true;
        if (!optionsFile)
        {
            GD.Print("pad device: FAIL no --options-file after \"--\"");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PadDeviceDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PadDeviceDriver : Node
{
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    readonly List<string> fails = new();
    int ticks, step;
    bool prevUse;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static void Axis(int dev, JoyAxis a, float v) =>
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = dev, Axis = a, AxisValue = v });

    static void Button(int dev, JoyButton b, bool down) =>
        Input.ParseInputEvent(new InputEventJoypadButton { Device = dev, ButtonIndex = b, Pressed = down });

    public override void _Process(double delta)
    {
        if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete)
        {
            if (++ticks > 1200) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }

        if (step == 0)
        {
            prevUse = GameOptions.GamePad.Use;
            GameOptions.GamePad.Use = true;
            PadPoll.Watch();
            // Device 0 disconnected, device 1 connected
            Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 0, false);
            Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 1, true);
            Axis(1, JoyAxis.LeftY, -0.9f);
            Button(1, JoyButton.A, true);
            Input.FlushBufferedEvents();
            step = 1;
            return;
        }

        if (step == 1)
        {
            var move = MoveInput.Read();
            var keyIdDown = typeof(HudScene).GetMethod("KeyIdDown", PrivateStatic)!;
            bool southKeyId = (bool)keyIdDown.Invoke(null, new object[] { GamePadKeys.South })!;
            bool southCompact = HudScene.PadKeyDown(GamePadKeys.South);
            Check(PadInput.Shared.Present, "PadInput.Shared.Present was false with device 1 connected");
            Check(move.Move != Vector2.Zero, $"MoveInput.Read().Move was {move.Move} with device 1 stick held up");
            Check(southKeyId, "HudScene.KeyIdDown(South) was false with device 1 A pressed");
            Check(southCompact, "HudScene.PadKeyDown(South) was false with device 1 A pressed");

            // Release and disconnect device 1
            Axis(1, JoyAxis.LeftY, 0f);
            Button(1, JoyButton.A, false);
            Input.FlushBufferedEvents();
            Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 1, false);
            step = 2;
            return;
        }

        if (step == 2)
        {
            PadPoll.Poll();
            Check(!PadInput.Shared.Present, "PadInput.Shared.Present stayed true after device 1 disconnected");
            GameOptions.GamePad.Use = prevUse;
            Done();
        }
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("pad device: FAIL " + f);
        GD.Print(fails.Count == 0 ? "pad device: PASS" : $"pad device: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
