using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pad_input.tscn, game data) of the game pad in the field through Godot's joypad input
/// (Input.ParseInputEvent of InputEventJoypadMotion / InputEventJoypadButton on pad 0), with the pad option on and no --gamepad
/// switch, over DefaultXboxKey.xml (MS2InputService over NiInputGamePad, ms2inputservice.cpp; CKeyTable's gated reads):
/// - the game scene's start with the pad on loads the pad file over a saved key table without pad rows (UISceneGamePlay::vfunc_11);
/// - the left stick pushed up is a forward move of the own player (<see cref="MoveInput.Read"/>);
/// - the stick's round dead zone (the default; the movement option "original stick dead zone" off) keeps a small sideways part
///   near an axis and moves at a corner just past the dead zone, where the per-axis one (the option on) snaps and stays still,
///   and a flick to the other side is still dropped for a frame;
/// - the bottom face button reads down as its key id (the held casts' and camera's key read, HudScene.KeyIdDown);
/// - GitHub issue #128: the pad row check logs its decision; a PlayStation pad over the Xbox rows with another pad key changed
///   gets the PlayStation face rows and keeps that change, and back (KeyTable.LoadDefaultPadKeysIfUnset);
/// - the right d-pad button with the left trigger held is the quick slot combo, not the inventory's row: the inventory stays shut;
/// - the right d-pad button alone opens the inventory (400001);
/// - the select button switches the cursor mode and its cursor, type 10 (ToggleCursorMode, ms2inputservice.cpp:643/649); the pad
///   option page's save in the cursor mode puts the hand back (gameoptiongamepad.cpp:195-201); select again leaves the mode;
/// - the keyboard's and the pad's held attack / pickup are apart: a pad release keeps a held key's level, a pad pickup held over
///   the field's leave (the live state's clear) is put back;
/// - a pulled pad (Godot's joy_connection_changed) gives a held pad click its mouse up and keeps the cursor mode, the pad cursor
///   hidden until the pad is back; the pad's connect writes its line to the log (PadPoll, name, GUID, known, kind, mapping);
/// - the HUD's exit in the cursor mode unlocks the cursor and shows the hand; the next HUD shows the pad cursor again, and the
///   option going off leaves the mode with the hand, unlocked;
/// - with a chosen character and the option off, the pad option read allocates nothing.
/// Run with `-- --options-file &lt;file&gt;` (tools/scenes/scenes.tsv gives a fresh one): the check sets options and loads a test
/// character's files beside that file, never in the shared user folder. Quits 0 when all hold, 1 on a failure, 2 without
/// --options-file.
/// </summary>
public partial class PadInputCheck : Node
{
    public override void _Ready()
    {
        bool optionsFile = false;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--options-file") optionsFile = true;
        if (!optionsFile)
        {
            GD.Print("pad input: FAIL no --options-file after \"--\": the check would write the shared user option files");
            GetTree().Quit(2);
            return;
        }
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PadInputDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PadInputDriver : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
    readonly List<string> fails = new();
    HudScene hud;
    int ticks, step, wait;
    int stickStep = -1;
    bool prevOriginalStick;
    bool prevUse;
    LiveSession session;
    HudScene oldHud;
    Key attackKey;
    int exitType = -2;
    bool exitUnlocked;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static void Axis(JoyAxis a, float v) =>
        Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = a, AxisValue = v });

    static void Button(JoyButton b, bool down) =>
        Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down, Pressure = down ? 1f : 0f });

    static void Pulled(bool on) => Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 0, on);

    void KeyboardAttack(bool down) => typeof(HudScene).GetMethod("TrackPickupKey", Private)!.Invoke(hud,
        new object[] { new InputEventKey { Keycode = attackKey, PhysicalKeycode = attackKey, Pressed = down } });

    static int CursorType => MouseCursorLayer.Cursor?.GetCursorType() ?? -1;

    // the cursor takes a type change: unlocked (a locked cursor keeps its type); the hand again after
    static bool CursorUnlocked()
    {
        var c = MouseCursorLayer.Cursor;
        if (c == null) return false;
        c.ChangeType(MouseCursorController.Interact);
        bool unlocked = c.GetCursorType() == MouseCursorController.Interact;
        c.ChangeType(MouseCursorController.Hand);
        return unlocked;
    }

    void SetSession(LiveSession ls) => typeof(LiveSession).GetProperty("Instance")!.SetValue(null, ls);

    /// <summary>With a chosen character and the pad option off, the option check the per-frame readers make (the HUD's pad tick,
    /// each move read) allocates nothing and makes no Godot call: 1000 reads, 0 B.</summary>
    void OffPathAllocatesNothing()
    {
        var prev = Ms2Godot.Flow.Session.Chosen;
        Ms2Godot.Flow.Session.Chosen = new Ms2.Net.Packets.CharacterEntry
        {
            User = new Ms2.Net.Packets.UserBlock { AccountId = 5002, CharacterId = 7002, Name = "pad", Level = 1, JobCode = 10, Gender = 1 },
        };
        try
        {
            var stored = GameOptions.GamePad;   // the character's files read here, once (beside the --options-file)
            bool use = stored.Use;
            stored.Use = false;
            try
            {
                bool any = false;
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) any |= PadPoll.Enabled || GameOptions.GamePad.Use;
                long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
                Check(!any, "the pad option read on with the option off");
                Check(bytes == 0, $"1000 pad option reads with the option off allocated {bytes} B");
            }
            finally { stored.Use = use; }
        }
        finally { Ms2Godot.Flow.Session.Chosen = prev; }
    }

    // the pad row check's log lines, beside the HUD's own log line
    static List<string> WatchPadCheck(KeyTable keys)
    {
        var lines = new List<string>();
        var log = keys.PadCheckLog;
        keys.PadCheckLog = line => { lines.Add(line); log?.Invoke(line); };
        return lines;
    }

    // GitHub issue #128: the Xbox rows with North changed: a PlayStation pad gets the PlayStation face rows (Cross jumps, Square
    // interacts, Circle cancels) and North stays; an Xbox pad again gets the Xbox face rows back
    void FaceRowsFollowThePad()
    {
        var keys = ((UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud)).Keys;
        var log = keys.PadCheckLog;
        var logged = WatchPadCheck(keys);
        if (keys.PadLayoutKind() != PadKinds.XInput || !keys.TryGetBinding(GamePadKeys.North, out var north))
        {
            Check(false, $"the pad file at the start is not the Xbox one (layout {keys.PadLayoutKind()})");
            keys.PadCheckLog = log;
            return;
        }
        keys.SetBinding(GamePadKeys.North, north.Type, 300002, north.Slot, north.Priority);
        bool toDual = keys.LoadDefaultPadKeysIfUnset(PadKinds.Dual);
        Check(toDual && keys.GetKeyAction(GamePadKeys.KeyOfButton(0, PadKinds.Dual)) == 300001
            && keys.GetKeyAction(GamePadKeys.KeyOfButton(2, PadKinds.Dual)) == 300002
            && keys.GetKeyAction(GamePadKeys.KeyOfButton(1, PadKinds.Dual)) == 300041,
            "a PlayStation pad over the Xbox rows with North changed did not get the PlayStation face rows");
        Check(keys.GetKeyAction(GamePadKeys.North) == 300002, "the face rows' load lost the changed North");
        bool toXbox = keys.LoadDefaultPadKeysIfUnset(PadKinds.XInput);
        Check(toXbox && keys.PadLayoutKind() == PadKinds.XInput, "an Xbox pad again did not get the Xbox face rows back");
        keys.SetBinding(GamePadKeys.North, north.Type, north.Code, north.Slot, north.Priority);
        Check(logged.Count == 2 && logged[0].Contains("rows xbox layout (other keys changed)")
            && logged[1].Contains("rows playstation layout (other keys changed)"), $"the pad row check's log lines: {string.Join(" | ", logged)}");
        keys.PadCheckLog = log;
    }

    static bool KeyIdDown(int id) => (bool)typeof(HudScene).GetMethod("KeyIdDown", PrivateStatic)!.Invoke(null, new object[] { id })!;

    public override void _Process(double delta)
    {
        if (hud == null)
        {
            if (GetTree().CurrentScene is HudScene h && h != oldHud && h.IsInsideTree() && Field.LoadComplete) { hud = h; wait = 30; }
            else if (++ticks > 1200) { Check(false, "timed out waiting for HudScene"); Done(); }
            return;
        }
        if (wait > 0) { wait--; return; }
        wait = 3;   // the buffered input reaches Input's state in the next frame; the HUD's frame reads it after
        if (stickStep >= 0) { StickDeadZone(); return; }
        switch (step++)
        {
            case 0:
                prevUse = GameOptions.GamePad.Use;
                MoveInput.GamePad = false;
                GameOptions.GamePad.Use = true;
                // a saved key table without pad rows (keyboard jump and attack keys), then the game scene's start with the pad option on
                var model = (UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
                var saved = new Ms2.Net.Packets.ServerKeyTable();
                saved.Apply(new Maple2.PacketLib.Tools.ByteReader(Ms2.Net.Packets.ServerKeyTable.Write(0, false,
                    new[] { new Ms2.Net.Packets.KeyBinding(46, 2, 300001, 0, 0), new Ms2.Net.Packets.KeyBinding(45, 2, 300033, 0, 0) }, 0,
                    System.Array.Empty<IReadOnlyList<(int, Ms2.Net.Packets.QuickSlotEntry)>>())));
                model.Keys.Apply(saved);
                Check(model.Keys.FindKeyByActionAndPriority(KeyTable.PadMarkerAction, 2) == 0, "the saved table has a pad key");
                var logged = WatchPadCheck(model.Keys);
                typeof(HudScene).GetMethod("EnterScenePad", Private)?.Invoke(hud, null);
                Check(model.Keys.FindKeyByActionAndPriority(KeyTable.PadMarkerAction, 2) != 0,
                    "the game scene's start with the pad on loaded no pad key file over a saved table without pad rows");
                Check(logged.Count == 1 && logged[0].StartsWith("pad keys: pad kind ") && logged[0].Contains(", rows none,")
                    && logged[0].EndsWith("the pad file's rows loaded"), $"the pad row check's log line: {string.Join(" | ", logged)}");
                if (hud.InventoryOpen) typeof(HudScene).GetMethod("ToggleInventory", Private)!.Invoke(hud, null);
                Axis(JoyAxis.LeftY, -1f);
                break;
            case 1:
                var s = MoveInput.Read();
                Check(s.Move.Y > 0.5f && Mathf.Abs(s.Move.X) < 0.01f, $"left stick up: move {s.Move}, want forward");
                prevOriginalStick = Settings.OriginalStickDeadzone;
                Settings.OriginalStickDeadzone = false;
                Axis(JoyAxis.LeftX, 0.15f);   // mostly up, a little right
                Axis(JoyAxis.LeftY, -0.9f);
                stickStep = 0;
                break;
            case 2:
                Check(MoveInput.Read().Move == Vector2.Zero, "the stick let go still moves");
                Check(KeyIdDown(GamePadKeys.South), "the bottom face button does not read down as key 0x9b");
                Button(JoyButton.A, false);
                FaceRowsFollowThePad();
                Axis(JoyAxis.TriggerLeft, 1f);
                break;
            case 3:
                Button(JoyButton.DpadRight, true);
                break;
            case 4:
                Check(!hud.InventoryOpen, "the right d-pad button with the left trigger held opened the inventory");
                Button(JoyButton.DpadRight, false);
                Axis(JoyAxis.TriggerLeft, 0f);
                break;
            case 5:
                Button(JoyButton.DpadRight, true);
                break;
            case 6:
                Check(hud.InventoryOpen, "the right d-pad button alone did not open the inventory");
                Button(JoyButton.DpadRight, false);
                Button(JoyButton.Back, true);
                break;
            case 7:
                Button(JoyButton.Back, false);
                Check(PadInput.Shared.CursorMode, "the select button did not switch the cursor mode on");
                Check(MouseCursorLayer.Cursor?.GetCursorType() == 10,
                    $"the cursor mode's cursor is type {MouseCursorLayer.Cursor?.GetCursorType()}, want the pad cursor 10");
                // the pad option page's save in the cursor mode: the cursor is unlocked and shows the hand, the mode stays on
                typeof(HudScene).GetMethod("EnsureOptionHost", Private)!.Invoke(hud, null);
                var host = (GameOptionHost)typeof(HudScene).GetField("optionHost", Private)!.GetValue(hud);
                host.ResetPadCursorIfCursorMode();
                Check(MouseCursorLayer.Cursor?.GetCursorType() == MouseCursorController.Hand && PadInput.Shared.CursorMode,
                    $"the pad page's save in the cursor mode left cursor type {MouseCursorLayer.Cursor?.GetCursorType()}");
                break;
            case 8:
                Button(JoyButton.Back, true);
                break;
            case 9:
                Button(JoyButton.Back, false);
                Check(!PadInput.Shared.CursorMode, "the select button did not switch the cursor mode off");
                // the held attack: the keyboard's key held, the pad's button tapped
                var keys = ((UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud)).Keys;
                foreach (int id in keys.KeysOfAction(0x49401))
                    if (typeof(HudScene).GetMethod("GodotKeyOfId", PrivateStatic)!.Invoke(null, new object[] { id }) is Key k) { attackKey = k; break; }
                Check(attackKey != Key.None, "no keyboard key on the attack action");
                session = new LiveSession();
                SetSession(session);
                KeyboardAttack(true);
                Check(session.AttackKeyHeld, "the attack key held is not the live state's");
                Button(JoyButton.Y, true);
                break;
            case 10:
                Check(session.AttackKeyHeld, "the pad attack button held is not the live state's");
                Button(JoyButton.Y, false);
                break;
            case 11:
                Check(session.AttackKeyHeld, "the pad attack button's release dropped the held attack key");
                KeyboardAttack(false);
                Check(!session.AttackKeyHeld, "the attack key's release left the attack held");
                Button(JoyButton.RightShoulder, true);
                break;
            case 12:
                Check(session.PickupKeyHeld, "the pad pickup button held is not the live state's");
                session.PickupKeyHeld = false;   // the field's leave (LiveSession's drop layer exit)
                break;
            case 13:
                Check(session.PickupKeyHeld, "the pad pickup button held over the field's leave was lost");
                Button(JoyButton.RightShoulder, false);
                break;
            case 14:
                Check(!session.PickupKeyHeld, "the pad pickup button's release left the pickup held");
                SetSession(null);
                session.Free();
                session = null;
                Button(JoyButton.Back, true);
                break;
            case 15:
                Button(JoyButton.Back, false);
                Check(PadInput.Shared.CursorMode && CursorType == 10, $"cursor mode again: mode {PadInput.Shared.CursorMode}, type {CursorType}");
                Button(JoyButton.LeftStick, true);   // the left click row's button (800006)
                break;
            case 16:
                Check(Input.IsMouseButtonPressed(MouseButton.Left), "the left click row's button did not press the left mouse button");
                Pulled(false);
                break;
            case 17:
                Check(!Input.IsMouseButtonPressed(MouseButton.Left), "the pad pulled with its click held left the left mouse button down");
                Check(PadInput.Shared.CursorMode, "the pad pulled left the cursor mode (the client keeps it)");
                Check(CursorType == MouseCursorController.Hand, $"the pad pulled still shows cursor type {CursorType}");
                Button(JoyButton.LeftStick, false);
                Pulled(true);
                break;
            case 18:
                Check(PadInput.Shared.CursorMode && CursorType == 10, $"the pad back: mode {PadInput.Shared.CursorMode}, type {CursorType}");
                Check(PadPoll.LastConnectLine is { } line && line.StartsWith("pad 0 connected: name='") && line.Contains(" known=")
                    && line.Contains(" kind=") && line.Contains(" mapping="), $"the pad's connect line: {PadPoll.LastConnectLine}");
                // the HUD goes (a log out, a scene change) in the cursor mode, a new one comes
                oldHud = hud;
                oldHud.TreeExited += () => { exitType = CursorType; exitUnlocked = CursorUnlocked(); };
                hud = null;
                ticks = 0;
                GetTree().ChangeSceneToFile("res://ui/hud.tscn");
                break;
            case 19:
                Check(exitType == MouseCursorController.Hand && exitUnlocked,
                    $"the HUD's exit in the cursor mode left cursor type {exitType}, unlocked {exitUnlocked}");
                Check(PadInput.Shared.CursorMode && CursorType == 10, $"the next HUD in the cursor mode: mode {PadInput.Shared.CursorMode}, type {CursorType}");
                GameOptions.GamePad.Use = false;   // the pad option off
                break;
            case 20:
                Check(!PadInput.Shared.CursorMode, "the option off kept the cursor mode");
                Check(CursorType == MouseCursorController.Hand && CursorUnlocked(),
                    $"the option off after a HUD change left cursor type {CursorType}");
                OffPathAllocatesNothing();
                Done();
                break;
        }
    }

    /// <summary>The round and per-axis stick dead zones through Godot's joypad axes (PadPoll, MoveInput.ReadPad); then the
    /// stick let go and the bottom face button down, as step 1 leaves them for step 2.</summary>
    void StickDeadZone()
    {
        Vector2 Read(bool original)
        {
            Settings.OriginalStickDeadzone = original;
            var m = MoveInput.Read().Move;
            Settings.OriginalStickDeadzone = false;
            return m;
        }
        switch (stickStep++)
        {
            case 0:
            {
                Vector2 round = Read(false), axis = Read(true);
                GD.Print($"pad input: stick (0.15, -0.9): round move {round}, per-axis move {axis}");
                Check(Mathf.Abs(round.X - 0.164f) < 0.02f && round.Y > 0.98f, $"round dead zone near an axis: move {round}, want (0.164, 0.986)");
                Check(axis == new Vector2(0, 1), $"per-axis dead zone near an axis: move {axis}, want (0, 1)");
                Axis(JoyAxis.LeftX, 0.16f);   // a corner just past the round dead zone, each axis under the per-axis one
                Axis(JoyAxis.LeftY, 0.16f);
                break;
            }
            case 1:
            {
                Vector2 round = Read(false), axis = Read(true);
                GD.Print($"pad input: stick (0.16, 0.16): round move {round}, per-axis move {axis}");
                Check(Mathf.Abs(round.X - 0.7071f) < 0.01f && Mathf.Abs(round.Y + 0.7071f) < 0.01f,
                    $"round dead zone at a corner: move {round}, want (0.707, -0.707)");
                Check(axis == Vector2.Zero, $"per-axis dead zone at a corner: move {axis}, want none");
                Axis(JoyAxis.LeftX, 1f);
                Axis(JoyAxis.LeftY, 0f);
                break;
            }
            case 2:
                Check(Read(false).X > 0.99f, "stick right: no right move");
                Axis(JoyAxis.LeftX, -1f);   // a flick to the left in one frame
                Input.FlushBufferedEvents();
                wait = 0;   // the next frame is the first the pad reads the stick left (PadPoll reads once a frame, this one is read)
                break;
            case 3:
            {
                var flickRound1 = Read(false);
                var flickRound2 = Read(false);
                var flickAxis1 = Read(true);
                var flickAxis2 = Read(true);
                GD.Print($"pad input: flick right to left: round {flickRound1}/{flickRound2}, per-axis {flickAxis1}/{flickAxis2}");
                Check(flickRound1 == Vector2.Zero && flickRound2 == Vector2.Zero,
                    $"round dead zone: repeated reads on flick frame moved {flickRound1} / {flickRound2}, want dropped");
                Check(flickAxis1 == Vector2.Zero && flickAxis2 == Vector2.Zero,
                    $"per-axis dead zone: repeated reads on flick frame moved {flickAxis1} / {flickAxis2}, want dropped");
                break;
            }
            case 4:
            {
                var nextRound = Read(false);
                var nextAxis = Read(true);
                GD.Print($"pad input: flick right to left: later frame round {nextRound}, per-axis {nextAxis}");
                Check(nextRound.X < -0.99f && nextAxis.X < -0.99f,
                    $"after the flick moves round {nextRound} / per-axis {nextAxis}, want left");
                Settings.OriginalStickDeadzone = prevOriginalStick;
                Axis(JoyAxis.LeftX, 0f);
                Button(JoyButton.A, true);
                stickStep = -1;
                break;
            }
        }
    }

    void Done()
    {
        if (session != null) { SetSession(null); session.Free(); session = null; }
        GameOptions.GamePad.Use = prevUse;
        foreach (var f in fails) GD.PrintErr("pad input: " + f);
        GD.Print(fails.Count == 0 ? "pad input: PASS" : $"pad input: FAIL ({fails.Count})");
        SetProcess(false);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
