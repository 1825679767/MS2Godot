using System.Collections.Generic;
using System.IO;
using Godot;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/screen_reader.tscn, with the <c>MS2_TTS_LOG</c> test hook): the screen reader option on, the
/// login screen as the game opens it. The reader takes the login window and speaks its intro and first control; Tab moves
/// the focus on and speaks the next control, Shift+Tab moves it back, and the keys go through the engine's input as a
/// keyboard's do. While the window is unchanged the reader's frame (<see cref="ScreenReaderLayer"/>'s _Process, with its
/// window poll) allocates nothing. Turning the option off removes the layer. Quits with 0 when all of that holds, else 1.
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
    int frames, step, mark, start, hold, seen;
    const int AtHold = 240;

    static void Press(Key key, bool shift = false)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, ShiftPressed = shift, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, ShiftPressed = shift, Pressed = false });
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
                hold = At ? AtHold : 0;
                return;
            case 1:   // Tab: the next control
                Check(f.Index != start, $"Tab kept the focus at {f.Index}");
                var after = Spoken();
                if (At) Check(ScreenReaderLayer.FocusedElement(out _), "no focused element after Tab");
                else Check(after.Length > mark && f.Current != null && after[^1].Contains(f.Describe(f.Current)), "Tab spoke no control line");
                GD.Print($"screen reader: Tab -> {f.Index} '{(f.Current == null ? "" : f.Describe(f.Current))}'");
                mark = after.Length;
                Press(Key.Tab, shift: true);
                step = 2;
                hold = At ? AtHold : 0;
                return;
            case 2:   // Shift+Tab: back to the first
                Check(f.Index == start, $"Shift+Tab went to {f.Index}, not {start}");
                if (!At) Check(Spoken().Length > mark, "Shift+Tab spoke nothing");
                step = 3;
                return;
            case 3:   // the reader's frame allocates nothing while the window is unchanged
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
                step = 4;
                return;
            }
            case 4:   // off: the layer is gone
                Check(ScreenReaderLayer.Instance == null && GetTree().Root.GetNodeOrNull("ScreenReaderLayer") == null, "the layer stayed with the option off");
                Finish();
                return;
        }
    }
}
