using System.Collections.Generic;
using System.IO;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/screen_reader.tscn, with the <c>MS2_TTS_LOG</c> test hook): the screen reader option on, the
/// login screen as the game opens it. The reader takes the login window and speaks its intro and first control; Tab moves
/// the focus on and speaks the next control, Shift+Tab moves it back, and the keys go through the engine's input as a
/// keyboard's do. A pad D-pad press moves the focus as Tab does (the front end turns it into Tab; in the field HudScene hands
/// the pad to <see cref="ScreenReaderLayer.PadKey"/>). Keys typed into a Godot text field or into the movie's own field stay
/// that field's: letters, Space and the arrows reach the text and the reader's focus does not move. Ctrl+Tab with no HUD
/// game menu up is not the reader's. While the window is unchanged the reader's frame (<see cref="ScreenReaderLayer"/>'s
/// _Process, with its window poll) allocates nothing. Turning the option off removes the layer, also when it is turned on
/// and off again within one frame. Quits with 0 when all of that holds, else 1.
/// <para>With <c>-- --at</c> (a system screen reader's AT-SPI bus running) the lines are not spoken by the game voice: the
/// focused control is published as the focused accessibility element instead, and each step waits 240 frames so an
/// AT-SPI client polling the tree sees every focus change.</para>
/// </summary>
public partial class ScreenReaderCheck : Node
{
    public override void _Ready()
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        if (!packs.Exists("Xml", "table/loginbgbgm.xml")) Flow.GameFlow.SelectLoginBackdrop(packs, null, _ => 0);
        MessageBoxLayer.Ensure(this);   // as GameFlow._Ready: the run's layers, then the login scene
        TooltipLayer.Ensure(this);
        Settings.ScreenReader = true;
        ScreenReaderLayer.Sync();
        var driver = new ScreenReaderDriver { At = System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--at") >= 0 };
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, driver);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, Flow.GameFlow.LoginScene);
    }
}

/// <summary>The check's steps; under the tree's root, so it outlives the scene change to the login screen.</summary>
public partial class ScreenReaderDriver : Node
{
    public bool At;
    readonly List<string> fails = new();
    string logPath;
    int frames, step, mark, start, hold, seen, tabIndex, waited, typedAt;
    LineEdit edit;
    Ms2.Avm2.Flash.AsTextField field;
    string fieldText;
    string checks;
    const int AtHold = 240;

    static void Press(Key key, bool shift = false)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, ShiftPressed = shift, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, ShiftPressed = shift, Pressed = false });
    }

    static void CtrlTab()
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Tab, PhysicalKeycode = Key.Tab, CtrlPressed = true, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Tab, PhysicalKeycode = Key.Tab, CtrlPressed = true, Pressed = false });
    }

    static void Type(Key key, char ch)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = false });
    }

    // letters, Space and an arrow: what reaches a field is "a b"
    static void TypeLine()
    {
        Type(Key.A, 'a');
        Type(Key.Space, ' ');
        Type(Key.Down, '\0');
        Type(Key.B, 'b');
    }

    static string CheckedStates(ScreenReaderFocus f)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var it in f.Items) sb.Append(f.Reader.Checked(it) switch { true => '1', false => '0', _ => '-' });
        return sb.ToString();
    }

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    string[] Spoken() => logPath != null && File.Exists(logPath) ? File.ReadAllLines(logPath) : System.Array.Empty<string>();

    public override void _Ready()
    {
#if MS2_TESTHOOKS
        logPath = TestHooks.Env(Hook.TTS_LOG);
#endif
        if (string.IsNullOrEmpty(logPath)) { Finish("MS2_TTS_LOG must be set"); return; }
        if (File.Exists(logPath)) File.Delete(logPath);
    }

    void Finish(string fail = null)
    {
        if (fail != null) fails.Add(fail);
        GD.Print($"screen reader check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        frames++;
        if (hold > 0) { hold--; return; }
        var layer = ScreenReaderLayer.Instance;
        var f = layer?.Focus;
        switch (step)
        {
            case 0:   // the login window read: its intro and first control spoken
                if (frames > 1800)
                {
                    var open = new List<string>();
                    foreach (var c in MovieDialog.Live) open.Add($"{c.GetType().Name} closed={c.IsClosed} shown={c.EntityShown} player={c.Host?.Player != null}");
                    Finish($"no window read in {frames} frames (layer {(layer == null ? "missing" : "up")}, reader {(f?.Reader == null ? "none" : "on " + f.Items.Count)}, accessibility {AccessibilityServer.IsSupported()}, screen reader {DisplayServer.AccessibilityScreenReaderActive()}; open: {string.Join(", ", open)})");
                    return;
                }
                if (f?.Reader == null || f.Current == null || (At && !ScreenReaderLayer.FocusedElement(out _))) return;
                if (At && seen++ < AtHold) return;   // let the AT-SPI client see the window first
                Check(f.Items.Count >= 3, $"login window has {f.Items.Count} controls");
                Check(ReferenceEquals(layer.GetParent(), GetTree().Root), "the layer is under the root");
                var said = Spoken();
                if (At) Check(said.Length == 0, "the game voice spoke with a system screen reader running");
                else Check(said.Length >= 1 && said[^1].Contains(f.Describe(f.Current)), $"first control not spoken: {(said.Length == 0 ? "nothing" : said[^1])}");
                mark = said.Length;
                start = f.Index;
                GD.Print($"screen reader: {f.Items.Count} controls, intro '{f.Intro}', first '{f.Describe(f.Current)}'");
                Press(Key.Tab);
                step = 1;
                hold = At ? AtHold : 5;
                return;
            case 1:   // Tab: the next control
                Check(f.Index != start, $"Tab kept the focus at {f.Index}");
                var after = Spoken();
                if (At) Check(ScreenReaderLayer.FocusedElement(out _), "no focused element after Tab");
                else Check(after.Length > mark && f.Current != null && after[^1].Contains(f.Describe(f.Current)), "Tab spoke no control line");
                GD.Print($"screen reader: Tab -> {f.Index} '{(f.Current == null ? "" : f.Describe(f.Current))}'");
                tabIndex = f.Index;
                mark = after.Length;
                Press(Key.Tab, shift: true);
                step = 2;
                hold = At ? AtHold : 5;
                return;
            case 2:   // Shift+Tab: back to the first; then a pad D-pad down
                Check(f.Index == start, $"Shift+Tab went to {f.Index}, not {start}");
                if (!At) Check(Spoken().Length > mark, "Shift+Tab spoke nothing");
                if (At) { step = 9; return; }
                Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadDown, Pressed = true });
                Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.DpadDown, Pressed = false });
                waited = 0;
                step = 3;
                return;
            case 3:   // the pad's D-pad down moved the focus as Tab did; the field's pad path (HudScene) steps back one
                if (f.Index == start && ++waited < 120) return;
                Check(f.Index == tabIndex, $"pad D-pad down went to {f.Index}, not {tabIndex} (after {waited} frames)");
                GD.Print($"screen reader: pad down -> {f.Index} after {waited} frames");
                // in the reader's order (the movie's Tab skips the controls between its fields), from the field
                Check(layer.PadKey(GamePadKeys.DpadUp) && f.Index == tabIndex - 1, $"the field's pad D-pad up went to {f.Index}, not {tabIndex - 1}");
                edit = new LineEdit { Name = "ReaderCheckEdit", Position = new Vector2(8, 8), Size = new Vector2(200, 30) };
                GetTree().Root.AddChild(edit);
                step = 4;
                hold = 2;
                return;
            case 4:   // a Godot text field has the keyboard: the keys are the field's
                edit.GrabFocus();
                typedAt = f.Index;
                TypeLine();
                step = 5;
                hold = 2;
                return;
            case 5:
            {
                Check(edit.Text == "a b", $"the Godot field got '{edit.Text}', not 'a b'");
                Check(f.Index == typedAt, $"typing in a Godot field moved the reader from {typedAt} to {f.Index}");
                edit.QueueFree();
                edit = null;
                // the movie's own field (the one Tab reached): the movie gives it the focus, as a click does
                field = tabIndex >= 0 && tabIndex < f.Items.Count ? f.Reader.InputField(f.Items[tabIndex]) : null;
                if (field == null) { Finish($"control {tabIndex} has no text field"); return; }
                fieldText = field.text ?? "";
                checks = CheckedStates(f);
                f.Reader.Player.SetFocus(field, "mouse");
                step = 6;
                hold = 3;
                return;
            }
            case 6:   // the reader follows the field the movie focused; the keys stay the field's
                Check(f.Index == tabIndex, $"the reader stayed at {f.Index} when the movie focused control {tabIndex}");
                TypeLine();
                step = 7;
                hold = 2;
                return;
            case 7:
                Check(field.text == fieldText + "a b", $"the movie's field got {(field.text ?? "").Length - fieldText.Length} more characters, not 3");
                Check(f.Index == tabIndex, $"typing in the movie's field moved the reader to {f.Index}");
                Check(CheckedStates(f) == checks, $"typing in the movie's field pressed a control ({checks} -> {CheckedStates(f)})");
                CtrlTab();
                step = 8;
                hold = 2;
                return;
            case 8:   // Ctrl+Tab with no HUD game menu up is not the reader's (it goes on to the movie)
                Check(!layer.Engaged, "Ctrl+Tab stepped into a game menu that is not there");
                step = 9;
                return;
            case 9:   // the reader's frame allocates nothing while the window is unchanged
            {
                for (int i = 0; i < 2 * ScreenReaderFocus.PollFrames; i++) layer._Process(0.016);   // warm up
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < 20 * ScreenReaderFocus.PollFrames; i++) layer._Process(0.016);
                double us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMicroseconds / (20 * ScreenReaderFocus.PollFrames);
                long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
                GD.Print($"screen reader: {20 * ScreenReaderFocus.PollFrames} frames allocated {bytes} B, {us:0.0} us a frame");
                Check(bytes == 0, $"the reader's frame allocated {bytes} B over {20 * ScreenReaderFocus.PollFrames} frames");
                Settings.ScreenReader = false;
                ScreenReaderLayer.Sync();
                step = 10;
                return;
            }
            case 10:   // off: the layer is gone; on and off again within one frame leaves none behind
                Check(ScreenReaderLayer.Instance == null && GetTree().Root.GetNodeOrNull("ScreenReaderLayer") == null, "the layer stayed with the option off");
                Settings.ScreenReader = true;
                ScreenReaderLayer.Sync();
                Settings.ScreenReader = false;
                ScreenReaderLayer.Sync();
                step = 11;
                hold = 2;
                return;
            case 11:
                Check(ScreenReaderLayer.Instance == null && GetTree().Root.GetNodeOrNull("ScreenReaderLayer") == null, "on and off in one frame left a layer");
                Finish();
                return;
        }
    }
}
