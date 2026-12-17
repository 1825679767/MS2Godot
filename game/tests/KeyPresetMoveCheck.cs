using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/key_preset_move.tscn, game data) that the own pc's keys follow the HUD's key table
/// (Unk_PCMove::IsActionKeyDown over CKeyTable::IsActionKeyDown; GetMoveDirection @0x141683290, unit_141682f80.cpp:313-342), through
/// Godot's key events (Input.ParseInputEvent of InputEventKey) and the game's reader (<see cref="MoveInput"/>):
/// - the HUD gives <see cref="MoveInput.ActionKeyDown"/> on enter and takes it back on exit;
/// - the key table the input-mode dialog's mouse button loads (DefaultMouseControlKey.xml) walks on W, A, S, D (the arrows do
///   nothing), jumps on Space only, reads the action key (0x493e2: interact, talk, portal) on F and not on Space; opposite keys held
///   give left and up; with the opposite-keys option (Experimental -> Movement) on, the newer key of a held pair moves and letting
///   it go returns to the other, and with it off the order does not matter (left and up);
/// - the keyboard button's table (DefaultKey.xml) walks on the arrows (W does nothing), jumps on C, and reads the action key on Space;
/// - the NPC talk window's keys (Ms2Godot.World.NpcTalk.TalkKeyOf, UITalkCinematic::vfunc_13 @0x141b1a3b0): focus up and down are W and S in the
///   mouse preset (action 0x30d41, 0x30d42) and the arrows in the keyboard preset, and the arrows also move it in both (the fixed
///   WasKeyPressed(0x79, 0x7e) rows); Esc ends it; an echo or a release gives nothing; W does nothing in the keyboard preset;
/// - a reader that has no table answer (null) uses DefaultKey.xml's keys; a reader that maps W to up moves on W alone.
/// Run with `-- --options-file &lt;file&gt;` like the other HUD checks (the HUD may write option files). Quits 0 when all hold, 1 on a
/// failure, 2 without --options-file.
/// </summary>
public partial class KeyPresetMoveCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") optionsFile = true;
        if (!optionsFile)
        {
            GD.Print("key preset move: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new KeyPresetMoveDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class KeyPresetMoveDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    readonly HashSet<Key> held = new();
    HudScene hud;
    UiModel model;
    Func<long, bool?> hudReader;
    Func<long, InputEventKey, bool?> hudPressed;
    int ticks, step, wait;
    int socd = -1;   // the opposite-keys sub-steps after step 4 (-1: not running)
    bool socdWas, padUseWas;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    void Press(params Key[] keys)
    {
        foreach (var k in keys) { held.Add(k); Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = true }); }
    }

    void Release(params Key[] keys)
    {
        foreach (var k in keys) { held.Remove(k); Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = false }); }
    }

    void ReleaseAll()
    {
        foreach (var k in new List<Key>(held)) Release(k);
    }

    static bool Down(long action) => MoveInput.ActionDown(action);

    static InputEventKey Ev(Key k, bool pressed = true, bool echo = false) => new() { PhysicalKeycode = k, Keycode = k, Pressed = pressed, Echo = echo };

    static string Talk(Key k, bool pressed = true, bool echo = false) =>
        (Ms2Godot.World.NpcTalk.TalkKeyOf(Ev(k, pressed, echo))?.ToString() ?? "none");

    void Preset(bool mouse) => Check(model.Keys.LoadDefaultKeys(mouse ? KeyTable.DefaultMouseControlKeyPath : KeyTable.DefaultKeyPath, false),
        "the preset file did not load");   // KeySettingSelectController.SelectMode's call

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h.IsInsideTree() && Field.LoadComplete) { hud = h; wait = 30; }
            else if (++ticks > 1200) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if (wait > 0) { wait--; return; }
        wait = 3;   // the buffered key events reach Input's state in the next frame; the reads after
        try { Step(); }
        catch (Exception e) { Check(false, "exception: " + e); Done(); }
    }

    void Step()
    {
        var s = MoveInput.Read();
        if (socd >= 0) { OppositeKeys(s); return; }
        switch (step++)
        {
            case 0:
                hudReader = MoveInput.ActionKeyDown;
                hudPressed = MoveInput.ActionKeyPressed;
                Check(hudReader != null && hudPressed != null, "the HUD gave MoveInput no key table reads");
                model = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
                Check(model?.Keys is { IsEmpty: false }, "the HUD model has no key table");
                Preset(mouse: true);
                Press(Key.W);
                break;
            case 1:
                Check(s.Move == new Vector2(0, 1), $"mouse preset, W: move {s.Move}, want (0, 1)");
                Release(Key.W); Press(Key.Up);
                break;
            case 2:
                Check(s.Move == Vector2.Zero, $"mouse preset, Up: move {s.Move}, the arrows are unbound there");
                Release(Key.Up); Press(Key.A, Key.D);
                break;
            case 3:
                Check(s.Move == new Vector2(-1, 0), $"mouse preset, A and D: move {s.Move}, want left (-1, 0)");
                Release(Key.A, Key.D); Press(Key.W, Key.S);
                break;
            case 4:
                Check(s.Move == new Vector2(0, 1), $"mouse preset, W and S: move {s.Move}, want up (0, 1)");
                Release(Key.W, Key.S);
                socdWas = Settings.OppositeKeysLastWins;
                Settings.OppositeKeysLastWins = true;
                socd = 0;
                Press(Key.A);
                break;
            case 5:
                Check(s.Jump, "mouse preset, Space does not jump");
                Check(!Down(KeyTable.InteractAction), "mouse preset, Space reads as the action key (it only jumps)");
                Release(Key.Space); Press(Key.C);
                break;
            case 6:
                Check(!s.Jump, "mouse preset, C jumps (Space is its jump key)");
                Release(Key.C); Press(Key.F);
                break;
            case 7:
                Check(Down(KeyTable.InteractAction), "mouse preset, F does not read as the action key");
                Check(!s.Jump, "mouse preset, F jumps");
                Release(Key.F);
                Check(Talk(Key.W) == "Up", $"mouse preset, talk window, W: {Talk(Key.W)}, want Up");
                Check(Talk(Key.S) == "Down", $"mouse preset, talk window, S: {Talk(Key.S)}, want Down");
                Check(Talk(Key.Up) == "Up" && Talk(Key.Down) == "Down", "mouse preset, talk window: the arrows are the fixed focus keys (vfunc_13 WasKeyPressed 0x79, 0x7e)");
                Check(Talk(Key.Escape) == "End", $"mouse preset, talk window, Esc: {Talk(Key.Escape)}, want End");
                Check(Talk(Key.W, echo: true) == "none" && Talk(Key.W, pressed: false) == "none", "talk window: a W echo or release moved the focus");
                Check(Talk(Key.A) == "none", "mouse preset, talk window: A is not a talk key");
                Preset(mouse: false);
                Press(Key.Up);
                break;
            case 8:
                Check(s.Move == new Vector2(0, 1), $"keyboard preset, Up: move {s.Move}, want (0, 1)");
                Check(Talk(Key.Up) == "Up" && Talk(Key.Down) == "Down", "keyboard preset, talk window: the arrows did not give Up and Down");
                Check(Talk(Key.W) == "none" && Talk(Key.S) == "none", $"keyboard preset, talk window: W {Talk(Key.W)}, S {Talk(Key.S)}; they are skill keys there");
                Check(Talk(Key.Escape) == "End", "keyboard preset, talk window: Esc does not end it");
                Release(Key.Up); Press(Key.W);
                break;
            case 9:
                Check(s.Move == Vector2.Zero, $"keyboard preset, W: move {s.Move}, W is a skill key there");
                Release(Key.W); Press(Key.C);
                break;
            case 10:
                Check(s.Jump, "keyboard preset, C does not jump");
                Release(Key.C); Press(Key.Space);
                break;
            case 11:
                Check(Down(KeyTable.InteractAction), "keyboard preset, Space does not read as the action key");
                Release(Key.Space);
                // a reader with no table answer: DefaultKey.xml's keys
                MoveInput.ActionKeyDown = _ => null;
                MoveInput.ActionKeyPressed = (_, _) => null;
                Press(Key.Left);
                break;
            case 12:
                Check(Talk(Key.Up) == "Up" && Talk(Key.Escape) == "End" && Talk(Key.W) == "none", "no table answer, talk window: the default keys (arrows, Esc) did not answer");
                // the fallback itself, through a key that no fixed arm of the talk window covers
                Check(MoveInput.ActionPressed(KeyTable.MoveUpAction, Ev(Key.Up)) && !MoveInput.ActionPressed(KeyTable.MoveUpAction, Ev(Key.W))
                    && MoveInput.ActionPressed(KeyTable.InteractAction, Ev(Key.Space)) && !MoveInput.ActionPressed(KeyTable.InteractAction, Ev(Key.Space, echo: true)),
                    "no table answer: DefaultKey.xml's keys did not answer the edge read");
                Check(s.Move == new Vector2(-1, 0), $"no table answer, Left: move {s.Move}, want the default arrows' (-1, 0)");
                Release(Key.Left);
                // a reader that binds W to up
                MoveInput.ActionKeyDown = a => a == KeyTable.MoveUpAction ? Input.IsPhysicalKeyPressed(Key.W) : false;
                Press(Key.W, Key.Right);
                break;
            case 13:
                Check(s.Move == new Vector2(0, 1), $"a reader with W for up: move {s.Move}, want (0, 1)");
                ReleaseAll();
                MoveInput.ActionKeyDown = hudReader;
                MoveInput.ActionKeyPressed = hudPressed;
                hud.QueueFree();
                break;
            case 14:
                Check(MoveInput.ActionKeyDown == null && MoveInput.ActionKeyPressed == null, "the HUD's exit left its key table reads in MoveInput");
                Done();
                break;
        }
    }

    /// <summary>The opposite-keys option's steps (mouse preset: A left, D right, W up, S down), then back to step 5.</summary>
    void OppositeKeys(MoveInput.State s)
    {
        switch (socd++)
        {
            case 0:
                Check(s.Move == new Vector2(-1, 0), $"last wins, A: move {s.Move}, want (-1, 0)");
                Press(Key.D);
                break;
            case 1:
                Check(s.Move == new Vector2(1, 0), $"last wins, A then D: move {s.Move}, want right (1, 0)");
                Release(Key.D);
                break;
            case 2:
                Check(s.Move == new Vector2(-1, 0), $"last wins, D let go with A held: move {s.Move}, want left (-1, 0)");
                Release(Key.A); Press(Key.W);
                break;
            case 3:
                Press(Key.S);
                break;
            case 4:
                Check(s.Move == new Vector2(0, -1), $"last wins, W then S: move {s.Move}, want down (0, -1)");
                Release(Key.S);
                break;
            case 5:
                Check(s.Move == new Vector2(0, 1), $"last wins, S let go with W held: move {s.Move}, want up (0, 1)");
                Release(Key.W);
                Settings.OppositeKeysLastWins = false;
                Press(Key.D);
                break;
            case 6:
                Press(Key.A);
                break;
            case 7:
                Check(s.Move == new Vector2(-1, 0), $"option off, D then A: move {s.Move}, want left (-1, 0)");
                Release(Key.A);
                break;
            case 8:
                Check(s.Move == new Vector2(1, 0), $"option off, A let go with D held: move {s.Move}, want right (1, 0)");
                Press(Key.A);
                break;
            case 9:
                Check(s.Move == new Vector2(-1, 0), $"option off, D then A again: move {s.Move}, want left (-1, 0) (the original's pick)");
                Release(Key.A, Key.D);
                // focus-out setter clears keyOrder even with no Read() while unfocused
                Settings.OppositeKeysLastWins = true;
                Press(Key.A);
                break;
            case 10:
                Check(s.Move == new Vector2(-1, 0), $"focus-out reset, A: move {s.Move}, want (-1, 0)");
                MoveInput.WindowFocused = false;
                MoveInput.WindowFocused = true;
                Press(Key.D);
                break;
            case 11:
                Check(s.Move == new Vector2(-1, 0), $"focus-out setter reset, A then focus-out/in then D: move {s.Move}, want original (-1, 0)");
                Release(Key.D);
                break;
            case 12:
                Check(s.Move == new Vector2(-1, 0), $"key-table reset, A: move {s.Move}, want (-1, 0)");
                MoveInput.ActionKeyDown = hudReader;
                Press(Key.D);
                break;
            case 13:
                Check(s.Move == new Vector2(-1, 0), $"key-table reset, A then ActionKeyDown reset then D: move {s.Move}, want original (-1, 0)");
                Release(Key.D);
                break;
            case 14:
                Check(s.Move == new Vector2(-1, 0), $"pad handoff, A: move {s.Move}, want (-1, 0)");
                padUseWas = GameOptions.GamePad.Use;
                GameOptions.GamePad.Use = true;
                Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftY, AxisValue = -0.9f });
                break;
            case 15:
                Check(s.Move.Y > 0.5f, $"pad handoff, stick up: move {s.Move}, want forward");
                Press(Key.D);
                Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftY, AxisValue = 0f });
                break;
            case 16:
                Check(s.Move == new Vector2(-1, 0), $"pad handoff reset, A held across stick move then D pressed: move {s.Move}, want original (-1, 0)");
                GameOptions.GamePad.Use = padUseWas;
                Release(Key.A, Key.D);
                Settings.OppositeKeysLastWins = socdWas;
                socd = -1;
                Press(Key.Space);   // step 5's key
                break;
        }
    }

    void Done()
    {
        ReleaseAll();
        foreach (var f in fails) GD.PrintErr("key preset move: " + f);
        GD.Print(fails.Count == 0 ? "key preset move: PASS" : $"key preset move: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
