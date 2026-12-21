using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/key_map.tscn) of the key map the HUD reads the key table through (HudScene.GodotKeyOfId), on the
/// data of MS2_DATA (run it on the KMS and on the GMS2 data). The client's key ids are Gamebryo NiInputKeyboard codes, which are
/// the DirectInput codes only up to the numpad; the key table names each of them (string keyname.xml).
/// <list type="bullet">
/// <item>Every id 1..0x90 the key table names with a keyboard key's label maps to the Godot physical key that label says
/// (Page Up is Pageup, F11 and F12, Print Scrn, Pause, Home, End, Insert, Delete, the arrows, the keypad, either Ctrl, Shift
/// and Alt, the Windows keys), and every id the table names with no keyboard label (a mouse button, a game pad button) or does
/// not name maps to no key.</item>
/// <item>The reverse map the hot key field reads (HudScene.IdOfGodotKey) gives, for each of those keys, an id that maps back to it.</item>
/// <item>A key event's id (HudScene.IdOfKey, the hot key field and the cast walk): the left and right Ctrl, Shift, Alt and
/// Windows keys (InputEventKey.Location) give their own ids, a key event with no side gives the left one.</item>
/// <item>The held reads (HudScene.KeyIdDown): with one side of a pair held through the engine's input, the other side's id is
/// not held; after the release neither is.</item>
/// <item>The mouse buttons as keys: the middle and side buttons' key events read as ids 0xca..0xcc and their held read is the
/// button's state.</item>
/// <item>The default bindings: every keyboard id the default table binds to an action maps to a key.</item>
/// </list>
/// Needs MS2_DATA (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class KeyMapCheck : Node
{
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    const int KeyboardIds = 0x91;

    static readonly Dictionary<string, Key> ByLabel = new()
    {
        ["ESC"] = Key.Escape, ["Backspace"] = Key.Backspace, ["Tab"] = Key.Tab, ["Enter"] = Key.Enter, ["Ctrl"] = Key.Ctrl,
        ["Shift"] = Key.Shift, ["Alt"] = Key.Alt, ["Space"] = Key.Space, ["Caps Lock"] = Key.Capslock, ["Scroll Lock"] = Key.Scrolllock,
        ["-"] = Key.Minus, ["="] = Key.Equal, ["["] = Key.Bracketleft, ["]"] = Key.Bracketright, [";"] = Key.Semicolon,
        ["'"] = Key.Apostrophe, ["`"] = Key.Quoteleft, ["\\"] = Key.Backslash, [","] = Key.Comma, ["."] = Key.Period, ["/"] = Key.Slash,
        ["Num *"] = Key.KpMultiply, ["Num -"] = Key.KpSubtract, ["Num +"] = Key.KpAdd, ["Num ."] = Key.KpPeriod, ["Num /"] = Key.KpDivide,
        ["Num Enter"] = Key.KpEnter, ["Print Scrn"] = Key.Print, ["Pause"] = Key.Pause, ["Home"] = Key.Home, ["End"] = Key.End,
        ["Page Up"] = Key.Pageup, ["Page Dn"] = Key.Pagedown, ["Insert"] = Key.Insert, ["Delete"] = Key.Delete,
        ["Up"] = Key.Up, ["Down"] = Key.Down, ["Left"] = Key.Left, ["Right"] = Key.Right, ["Window"] = Key.Meta,
    };

    static Key? KeyOfLabel(string label)
    {
        if (string.IsNullOrEmpty(label)) return null;
        if (ByLabel.TryGetValue(label, out var key)) return key;
        if (label.Length == 1 && char.IsAsciiLetter(label[0])) return Key.A + (char.ToUpperInvariant(label[0]) - 'A');
        if (label.Length == 1 && char.IsAsciiDigit(label[0])) return Key.Key0 + (label[0] - '0');
        if (label.Length == 5 && label.StartsWith("Num ") && char.IsAsciiDigit(label[4])) return Key.Kp0 + (label[4] - '0');
        if (label.Length is 2 or 3 && label[0] == 'F' && int.TryParse(label.AsSpan(1), out int f) && f is >= 1 and <= 12) return Key.F1 + (f - 1);
        return null;
    }

    static T Call<T>(string name, params object[] args) =>
        (T)typeof(HudScene).GetMethod(name, Static)!.Invoke(null, args);

    /// <summary>A key event through the engine's input (its held state) and the HUD's side tracker, as HudScene._Input feeds it.</summary>
    static void Send(MethodInfo track, InputEventKey e)
    {
        Input.ParseInputEvent(e);
        Input.FlushBufferedEvents();
        track?.Invoke(null, new object[] { e });
    }

    public override void _Ready()
    {
        var fails = new List<string>();
        var table = new KeyTable(PackSet.Shared(Settings.DataDir), "en");
        int named = 0, bound = 0;
        for (int id = 0; id < 0xd2; id++)
        {
            if (id is >= 0xca and < 0xd0) continue;       // the mouse keys: checked below
            if (Ms2.Formats.Options.WheelKeys.IsWheelKey(id)) continue;   // the wheel keys: checked below
            string label = table.GetKeyName(id);
            Key? want = id is > 0 and < KeyboardIds ? KeyOfLabel(label) : null;
            Key? got = Call<Key?>("GodotKeyOfId", id);
            if (want != null) named++;
            if (got != want) fails.Add($"id {id} (0x{id:x}) \"{label}\": maps to {got?.ToString() ?? "no key"}, the label means {want?.ToString() ?? "no key"}");
            if (want is { } k && Call<int>("IdOfGodotKey", k) is var back && Call<Key?>("GodotKeyOfId", back) != k)
                fails.Add($"id {id} \"{label}\": the reverse map reads {k} as id {back}, which maps to {Call<Key?>("GodotKeyOfId", back)?.ToString() ?? "no key"}");
        }
        // the mouse buttons as keys (MouseKeys: ids 0xca..0xcc are the middle and the two side buttons, ms2inputservice.cpp:415): a button's
        // key event reads as its id, the id's held read is the button's state, and no keyboard key id reads as a mouse key
        foreach (var (button, id) in new[] { (MouseButton.Middle, 0xca), (MouseButton.Xbutton1, 0xcb), (MouseButton.Xbutton2, 0xcc) })
        {
            var down = Call<InputEventKey>("MouseKeyEvent", new InputEventMouseButton { ButtonIndex = button, Pressed = true });
            var up = Call<InputEventKey>("MouseKeyEvent", new InputEventMouseButton { ButtonIndex = button, Pressed = false });
            int read = down == null ? 0 : Call<int>("IdOfKey", down);
            if (read != id || down == null || !down.Pressed || up == null || up.Pressed)
                fails.Add($"mouse button {button}: its key event reads as id 0x{read:x}, pressed {down?.Pressed}, released {up?.Pressed} (want 0x{id:x}, True, False)");
            if (Call<Key?>("GodotKeyOfId", id) is not { } pseudo || pseudo != down?.PhysicalKeycode)
                fails.Add($"mouse key 0x{id:x} maps to {Call<Key?>("GodotKeyOfId", id)?.ToString() ?? "no key"}, not the key its event carries");
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = true });
            Input.FlushBufferedEvents();
            bool held = Call<bool>("GuideKeyDown", id);
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = false });
            Input.FlushBufferedEvents();
            bool after = Call<bool>("GuideKeyDown", id);
            if (!held || after) fails.Add($"mouse key 0x{id:x} ({button}) held reads {held}, after the release {after} (want True, False)");
        }
        // the extra buttons 0xcd..0xcf have no Godot button: no key, and no read of a launch key as a held key
        for (int id = 0xcd; id < 0xd0; id++)
            if (Call<Key?>("GodotKeyOfId", id) != null || Call<bool>("GuideKeyDown", id))
                fails.Add($"extra mouse key 0x{id:x} maps to {Call<Key?>("GodotKeyOfId", id)?.ToString() ?? "no key"} / held {Call<bool>("GuideKeyDown", id)} (want no key, False)");
        // the walks of the key ids (CastKeys, GlideKeyExit, OwnSkillKeyHeld, the instrument's edges) reach the mouse keys, and only the
        // mouse buttons' key events are the pseudo keys a focused chat leaves alone
        int end = Call<int>("get_KeyIdEnd");
        if (end <= 0xcc) fails.Add($"the key id walks end at 0x{end:x}, before the mouse keys 0xca..0xcc");
        foreach (var id in new[] { 0xca, 0xcb, 0xcc })
            if (Call<Key?>("GodotKeyOfId", id) is not { } pk || !Call<bool>("IsMousePseudoKey", pk))
                fails.Add($"mouse key 0x{id:x}'s key is not a mouse pseudo key");
        for (int id = 1; id < KeyboardIds; id++)
            if (Call<Key?>("GodotKeyOfId", id) is { } kk && Call<bool>("IsMousePseudoKey", kk))
                fails.Add($"keyboard id {id} maps to {kk}, which reads as a mouse pseudo key");
        // the modifier + wheel keys (WheelKeys, ids 0xb3..0xb8): each maps to its own pseudo key, reads back as its id, is no typed key,
        // is named in the key table, and a notch reads as one only under exactly one of Ctrl, Shift and Alt
        var wheelKeys = new HashSet<Key>();
        for (int id = Ms2.Formats.Options.WheelKeys.FirstId; id < Ms2.Formats.Options.WheelKeys.EndId; id++)
        {
            if (Call<Key?>("GodotKeyOfId", id) is not { } wk) { fails.Add($"wheel key 0x{id:x} maps to no key"); continue; }
            if (!wheelKeys.Add(wk) || Call<int>("IdOfGodotKey", wk) != id || !Call<bool>("IsMousePseudoKey", wk))
                fails.Add($"wheel key 0x{id:x} maps to {wk}: shared, read back as 0x{Call<int>("IdOfGodotKey", wk):x}, or a typed key");
            if (table.GetKeyName(id) != Ms2.Formats.Options.WheelKeys.Name(id))
                fails.Add($"wheel key 0x{id:x} is named \"{table.GetKeyName(id)}\" in the key table (want \"{Ms2.Formats.Options.WheelKeys.Name(id)}\")");
            if (Call<bool>("GuideKeyDown", id)) fails.Add($"wheel key 0x{id:x} reads held with no notch");
        }
        foreach (var (up, ctrl, shift, alt, want) in new[] { (true, true, false, false, 0xb3), (false, true, false, false, 0xb4), (true, false, true, false, 0xb5),
            (false, false, true, false, 0xb6), (true, false, false, true, 0xb7), (false, false, false, true, 0xb8), (true, false, false, false, 0), (true, true, true, false, 0) })
        {
            var notch = new InputEventMouseButton { ButtonIndex = up ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true, CtrlPressed = ctrl, ShiftPressed = shift, AltPressed = alt };
            if (Call<int>("WheelKeyIdOf", notch) is var got && got != want)
                fails.Add($"a wheel {(up ? "up" : "down")} notch with ctrl {ctrl} shift {shift} alt {alt} reads as 0x{got:x} (want 0x{want:x})");
        }
        // the per-frame wheel key tick with no wheel key down (every frame of play): 0 B
        var probe = new HudScene();
        try
        {
            var tick = (Action)Delegate.CreateDelegate(typeof(Action), probe,
                typeof(HudScene).GetMethod("TickWheelKey", BindingFlags.NonPublic | BindingFlags.Instance)!);
            tick();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) tick();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            GD.Print($"key map: idle wheel key tick {bytes} B over 10000, {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds * 100:0.000} us each");
            if (bytes != 0) fails.Add($"the idle wheel key tick allocated {bytes} B over 10000 frames");
        }
        finally { probe.Free(); }
        if (Call<InputEventKey>("MouseKeyEvent", new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true }) != null)
            fails.Add("the left mouse button reads as a key (0xc8 has no name)");
        // NiInputKeyboard's KEY_LCONTROL/KEY_RCONTROL, KEY_LSHIFT/KEY_RSHIFT, KEY_LMENU/KEY_RMENU, KEY_LWIN/KEY_RWIN
        foreach (var (key, left, right) in new[] { (Key.Ctrl, 0x1d, 0x6b), (Key.Shift, 0x2a, 0x36), (Key.Alt, 0x38, 0x76), (Key.Meta, 0x82, 0x83) })
        {
            int l = Call<int>("IdOfKey", new InputEventKey { PhysicalKeycode = key, Location = KeyLocation.Left });
            int r = Call<int>("IdOfKey", new InputEventKey { PhysicalKeycode = key, Location = KeyLocation.Right });
            int none = Call<int>("IdOfKey", new InputEventKey { PhysicalKeycode = key });
            if (l != left || r != right || none != left)
                fails.Add($"{key}: left reads as 0x{l:x}, right as 0x{r:x}, no side as 0x{none:x} (want 0x{left:x}, 0x{right:x}, 0x{left:x})");
        }
        // the held reads (HudScene.KeyIdDown; GuideKeyDown reads through it): one side held through the engine's input, the
        // other side's id is not held, and after the release neither is
        var track = typeof(HudScene).GetMethod("TrackKeySides", Static);
        foreach (var (key, left, right) in new[] { (Key.Ctrl, 0x1d, 0x6b), (Key.Shift, 0x2a, 0x36), (Key.Alt, 0x38, 0x76), (Key.Meta, 0x82, 0x83) })
            foreach (var side in new[] { KeyLocation.Left, KeyLocation.Right })
            {
                int own = side == KeyLocation.Left ? left : right, other = side == KeyLocation.Left ? right : left;
                Send(track, new InputEventKey { PhysicalKeycode = key, Location = side, Pressed = true });
                bool ownHeld = Call<bool>("GuideKeyDown", own), otherHeld = Call<bool>("GuideKeyDown", other);
                Send(track, new InputEventKey { PhysicalKeycode = key, Location = side, Pressed = false });
                bool after = Call<bool>("GuideKeyDown", own) || Call<bool>("GuideKeyDown", other);
                if (!ownHeld || otherHeld || after)
                    fails.Add($"{side} {key} held: 0x{own:x} reads {ownHeld}, 0x{other:x} reads {otherHeld}, after the release {after} (want True, False, False)");
            }
        foreach (var b in table.SnapshotBindings())
        {
            if (b.Key <= 0 || b.Key >= KeyboardIds || b.Code == 0) continue;
            bound++;
            if (Call<Key?>("GodotKeyOfId", b.Key) == null) fails.Add($"default binding of id {b.Key} \"{table.GetKeyName(b.Key)}\" (action {b.Code}) maps to no key");
        }
        if (named < 100) fails.Add($"only {named} named keyboard ids swept");
        if (bound < 30) fails.Add($"only {bound} default keyboard bindings swept");
        GD.Print($"key map: {named} named ids, {bound} default bindings, {fails.Count} failures");
        foreach (var f in fails) GD.Print("key map: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
