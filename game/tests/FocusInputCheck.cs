using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/focus_input.tscn, game data) of window focus gating and held-key clearing
/// (windowservice.cpp:793-843 g_bAppActive; ms2inputservice.cpp:236, :265, :321, :341):
/// - while focused, MoveInput.Read(), MoveInput.ActionDown(), and HudScene.KeyIdDown() reflect held keyboard/mouse keys;
/// - on NotificationApplicationFocusOut and NotificationWMWindowFocusOut, MoveInput.Read() returns zero,
///   MoveInput.ActionDown() and HudScene.KeyIdDown() return false (even while physical keys remain pressed),
///   and held pickup/attack/fishing keys are cleared so returning focus does not leave them stuck.
/// Quits 0 when all hold, else 1.
/// </summary>
public partial class FocusInputCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FocusInputDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class FocusInputDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    readonly List<string> fails = new();
    bool ran;
    int ticks;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static void PressKey(Key k, bool down)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down, Echo = false });
        Input.FlushBufferedEvents();
    }

    static void PressMouse(MouseButton b, bool down)
    {
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = down });
        Input.FlushBufferedEvents();
    }

    static Key FirstKeyOfAction(KeyTable table, int action, Key fallback)
    {
        var godotKeyOfId = typeof(HudScene).GetMethod("GodotKeyOfId", PrivateStatic)!;
        foreach (int dik in table.KeysOfAction(action))
            if (godotKeyOfId.Invoke(null, new object[] { dik }) is Key k) return k;
        return fallback;
    }

    public override void _Process(double delta)
    {
        if (ran) return;
        if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete)
        {
            if (++ticks > 1200) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        ran = true;

        var hudModel = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
        var keyIdDown = typeof(HudScene).GetMethod("KeyIdDown", PrivateStatic)!;
        var trackPickup = typeof(HudScene).GetMethod("TrackPickupKey", Private)!;
        var trackFishing = typeof(HudScene).GetMethod("TrackFishingKey", Private)!;
        var fishingField = typeof(HudScene).GetField("fishingFloat", Private)!;
        var sessionProp = typeof(LiveSession).GetProperty("Instance")!;
        var prevSession = sessionProp.GetValue(null);
        var session = new LiveSession();
        sessionProp.SetValue(null, session);

        Key moveKey = FirstKeyOfAction(hudModel.Keys, (int)KeyTable.MoveUpAction, Key.Up);
        Key jumpKey = FirstKeyOfAction(hudModel.Keys, (int)KeyTable.JumpAction, Key.C);
        Key pickupKey = FirstKeyOfAction(hudModel.Keys, 0x493e3, Key.Z);
        Key attackKey = FirstKeyOfAction(hudModel.Keys, 0x49401, Key.X);
        Key fishKey = FirstKeyOfAction(hudModel.Keys, FishingFloatDialogController.ActionKey, Key.Space);
        int moveDik = (int)typeof(HudScene).GetMethod("IdOfGodotKey", PrivateStatic)!.Invoke(null, new object[] { moveKey })!;

        // Minimal fishing float dialog opened via UiHost? We test ActionKeyEvent release directly via a FishingFloatDialogController
        // with a closed-flag / host check by testing TrackFishingKey + keyFishingHeld reset via a real MovieDialog or controller.
        var fishCtrl = new FishingFloatDialogController();
        MovieDialog fishMovie = null;
        try
        {
            var assets = (UiAssets)typeof(HudScene).GetField("assets", Private)!.GetValue(hud);
            fishMovie = new MovieDialog(assets, fishCtrl, hudModel, new Vector2(1280, 720));
            hud.AddChild(fishMovie);
            fishingField.SetValue(hud, fishCtrl);

            // Focused baseline
            PressKey(moveKey, true);
            PressKey(jumpKey, true);
            PressMouse(MouseButton.Middle, true);
            var focusedMove = MoveInput.Read();
            Check(focusedMove.Move != Vector2.Zero, $"focused MoveInput.Read().Move was zero with {moveKey} held");
            Check(focusedMove.Jump, $"focused MoveInput.Read().Jump was false with {jumpKey} held");
            Check(MoveInput.ActionDown(KeyTable.MoveUpAction), "focused MoveInput.ActionDown(MoveUp) was false");
            Check((bool)keyIdDown.Invoke(null, new object[] { moveDik })!, "focused KeyIdDown(move) was false");
            Check((bool)keyIdDown.Invoke(null, new object[] { 0xca })!, "focused KeyIdDown(Middle mouse) was false");

            // Hold pickup, attack, and fishing keys
            trackPickup.Invoke(hud, new object[] { new InputEventKey { Keycode = pickupKey, PhysicalKeycode = pickupKey, Pressed = true } });
            trackPickup.Invoke(hud, new object[] { new InputEventKey { Keycode = attackKey, PhysicalKeycode = attackKey, Pressed = true } });
            trackFishing.Invoke(hud, new object[] { new InputEventKey { Keycode = fishKey, PhysicalKeycode = fishKey, Pressed = true } });
            Check(session.PickupKeyHeld, "PickupKeyHeld did not become true on press");
            Check(session.AttackKeyHeld, "AttackKeyHeld did not become true on press");

            // 1. ApplicationFocusOut must gate movement, KeyIdDown, and clear held pickup/attack/fishing
            hud._Notification((int)Node.NotificationApplicationFocusOut);
            var unfocusedMove = MoveInput.Read();
            Check(unfocusedMove.Move == Vector2.Zero, $"ApplicationFocusOut MoveInput.Read().Move was {unfocusedMove.Move}, want zero");
            Check(!unfocusedMove.Jump, "ApplicationFocusOut MoveInput.Read().Jump stayed true");
            Check(!MoveInput.ActionDown(KeyTable.MoveUpAction), "ApplicationFocusOut MoveInput.ActionDown stayed true");
            Check(!(bool)keyIdDown.Invoke(null, new object[] { moveDik })!, "ApplicationFocusOut KeyIdDown(move) stayed true");
            Check(!(bool)keyIdDown.Invoke(null, new object[] { 0xca })!, "ApplicationFocusOut KeyIdDown(Middle mouse) stayed true");
            Check(!session.PickupKeyHeld, "ApplicationFocusOut left PickupKeyHeld stuck true");
            Check(!session.AttackKeyHeld, "ApplicationFocusOut left AttackKeyHeld stuck true");
            var keyFishField = typeof(HudScene).GetField("keyFishingHeld", Private);
            Check(keyFishField != null && keyFishField.GetValue(hud) is false, "ApplicationFocusOut did not clear keyFishingHeld");

            // Unfocused mouse-key press, modifier press, and pad cursor must all be gated while inactive
            var mouseKeyInput = typeof(HudScene).GetMethod("MouseKeyInput", Private)!;
            var trackKeySides = typeof(HudScene).GetMethod("TrackKeySides", PrivateStatic)!;
            var keySidesField = typeof(HudScene).GetField("keySides", PrivateStatic)!;
            Check(!(bool)mouseKeyInput.Invoke(hud, new object[] { new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = true } })!,
                "unfocused MouseKeyInput handled a middle-mouse press");
            trackKeySides.Invoke(null, new object[] { new InputEventKey { Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Location = KeyLocation.Left, Pressed = true } });
            var ks = (KeySides)keySidesField.GetValue(null)!;
            Check(!ks.Pressed(0x2a), "unfocused TrackKeySides recorded a left Shift press");
            var padTest = new PadInput();
            padTest.Update(true, PadInput.ButtonBit(GamePadKeys.Select), 0, 0, 0, 0);
            padTest.TickCursor(0.25f, 0.25f, 1f, GamePadKeys.LeftStick, GamePadKeys.RightStick, GamePadKeys.Select);
            padTest.AppActive = MoveInput.IsAppActive;
            padTest.Update(true, PadInput.ButtonBit(GamePadKeys.LeftStick), 100, -50, 0, 0);
            var step = padTest.TickCursor(0.25f, 0.25f, 1f, GamePadKeys.LeftStick, GamePadKeys.RightStick, GamePadKeys.Select);
            Check(step.Dx == 0 && step.Dy == 0 && !step.LeftDown, "unfocused PadInput.TickCursor moved or clicked");

            // Regain focus: physical move key works again, cleared pickup/attack stay false
            hud._Notification((int)Node.NotificationApplicationFocusIn);
            var refocusedMove = MoveInput.Read();
            Check(refocusedMove.Move != Vector2.Zero, "ApplicationFocusIn did not restore MoveInput.Read().Move");
            Check((bool)keyIdDown.Invoke(null, new object[] { moveDik })!, "ApplicationFocusIn did not restore KeyIdDown(move)");
            Check(!session.PickupKeyHeld, "PickupKeyHeld became true again after ApplicationFocusIn");
            Check(!session.AttackKeyHeld, "AttackKeyHeld became true again after ApplicationFocusIn");

            // 2. WMWindowFocusOut also gates movement/KeyIdDown and clears held pickup/attack
            trackPickup.Invoke(hud, new object[] { new InputEventKey { Keycode = pickupKey, PhysicalKeycode = pickupKey, Pressed = true } });
            trackPickup.Invoke(hud, new object[] { new InputEventKey { Keycode = attackKey, PhysicalKeycode = attackKey, Pressed = true } });
            Check(session.PickupKeyHeld && session.AttackKeyHeld, "re-pressed pickup/attack did not set held flags");

            hud._Notification((int)Node.NotificationWMWindowFocusOut);
            var wmOutMove = MoveInput.Read();
            Check(wmOutMove.Move == Vector2.Zero, $"WMWindowFocusOut MoveInput.Read().Move was {wmOutMove.Move}, want zero");
            Check(!(bool)keyIdDown.Invoke(null, new object[] { moveDik })!, "WMWindowFocusOut KeyIdDown(move) stayed true");
            Check(!session.PickupKeyHeld, "WMWindowFocusOut left PickupKeyHeld stuck true");
            Check(!session.AttackKeyHeld, "WMWindowFocusOut left AttackKeyHeld stuck true");

            hud._Notification((int)Node.NotificationWMWindowFocusIn);
            Check(MoveInput.Read().Move != Vector2.Zero, "WMWindowFocusIn did not restore MoveInput.Read().Move");
        }
        finally
        {
            PressKey(moveKey, false);
            PressKey(jumpKey, false);
            PressMouse(MouseButton.Middle, false);
            fishingField.SetValue(hud, null);
            if (fishMovie != null) { fishMovie.Host.Unload(); fishMovie.QueueFree(); }
            sessionProp.SetValue(null, prevSession);
            hud._Notification((int)Node.NotificationApplicationFocusIn);
        }
        Done();
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("focus input: FAIL " + f);
        GD.Print(fails.Count == 0 ? "focus input: PASS" : $"focus input: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
