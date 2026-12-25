using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Options;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Windowed check (res://tests/msgbox_fade.tscn) of the message box layer's input grace, close fade and tween steps, with no
/// scene under it. It shows a confirm box (type 1), then a second one over it, as a notice that arrives while the first is open:
/// an Enter at once is dropped (MessageBoxController.InputGraceMs) and the box stays, an Enter after the grace answers it and the
/// first box comes back (the player's own key: no grace on it). An Enter on that one closes the last box: with the close fade on
/// (MS2_MSGBOX_CLOSE_FADE, default on) the layer stays drawn while the box's 100 ms close tween runs, takes no mouse, and hides
/// once the movie's OnEndClose comes; with it off the layer hides at once. It counts the box's distinct (alpha, y) states during
/// the open and the close tweens (the movie runs at 60 fps, see UiController.MovieFrameRate). Args after --: --size WxH,
/// --shots DIR (a shot of the open box, one 50 ms into the close and one at 200 ms), --min-open N and --min-close N (the state counts asked for; 0 skips; a display
/// that drew fewer frames than that in the tween is asked for four states in five frames, never under three, so a tween that
/// snaps still fails), --no-grace (the grace off: the check then fails, as the Enter in the grace answers the box). With the key hints on (MS2_MSGBOX_KEY_HINTS=1) the open box's
/// buttons must end in the hints of the keys that answer them; --type N sets the first box's type. Quits with 0
/// when all of that holds, else 1.
/// </summary>
public partial class MsgBoxFadeCheck : Node
{
    public override void _Ready()
    {
        var driver = new MsgBoxFadeDriver();
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--size" && args[i + 1].Split('x') is [var w, var h]) driver.Size = new Vector2I(int.Parse(w), int.Parse(h));
            if (args[i] == "--shots") driver.ShotDir = args[i + 1];
            if (args[i] == "--min-open") driver.MinOpen = int.Parse(args[i + 1]);
            if (args[i] == "--min-close") driver.MinClose = int.Parse(args[i + 1]);
        }
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--no-grace") driver.NoGrace = true;
            if (args[i] == "--type") driver.FirstType = int.Parse(args[i + 1]);
        }
        Engine.MaxFps = 120;
        if (driver.Size is { } s) ScreenMode.ApplyRequest(new WindowRequest(false, true, s.X, s.Y));
        if (MessageBoxLayer.Ensure(this) == null) { GD.Print("msgbox fade: FAIL no client data (MS2_DATA)"); GetTree().Quit(1); return; }
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, driver);
    }
}

/// <summary>Any answer closes the box, as the dialogs that open one do.</summary>
sealed class FadeCheckListener : IMessageBoxListener
{
    public bool OnMessageBox(MessageBoxController sender, int button, string tag) { MessageBoxQueue.Next(); return true; }
}

public partial class MsgBoxFadeDriver : Node
{
    public Vector2I? Size;
    public string ShotDir;
    public int MinOpen = 10, MinClose = 5;
    /// <summary>--no-grace: the grace set to 0, the run that shows the Enter in the grace reaches the box (it must then fail).</summary>
    public bool NoGrace;
    /// <summary>--type N: the first box's type (default 1, yes/no; 0 is the one-button notice).</summary>
    public int FirstType = 1;
    int stage, frames;
    ulong at;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly HashSet<(double, double)> states = new();
    MessageBoxData first, second;
    int openStates, reopenStates, closeStates;
    int openFrames, closeFrames;     // the frames drawn while the tween runs: the open's 160 + 80 ms, the close's 100 ms
    bool lateShot;
    string labels = "";
    bool shot;

    static void Enter()
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = false });
    }

    void Finish(bool ok, string what)
    {
        GD.Print("msgbox fade: " + (ok ? "OK " : "FAIL ") + what);
        SetProcess(false);
        GetTree().Quit(ok ? 0 : 1);
    }

    static ulong Now => Time.GetTicksMsec();

    AsDisplayObject closing;     // the last box's clip, held across its close (MovieBox is null once the controller is idle)
    static bool Native => MessageBoxLayer.Instance.Controller.DrawnNative;
    static AsDisplayObject NativeBox => MessageBoxLayer.NativeLayer?.Host?.Entity as AsDisplayObject;
    bool Standing => Native ? NativeBox is { visible: true } : closing?.OnStage == true;

    void Sample(MessageBoxLayer layer)
    {
        var c = Native ? NativeBox : closing ?? layer.Controller.MovieBox() as AsDisplayObject;
        if (c != null) states.Add((System.Math.Round(c.alpha, 4), System.Math.Round(c.y, 2)));
    }

    void Shot(string name)
    {
        if (ShotDir == null) return;
        System.IO.Directory.CreateDirectory(ShotDir);
        var size = Size ?? (Vector2I)GetViewport().GetVisibleRect().Size;
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(ShotDir, $"{name}-{size.X}x{size.Y}.png"));
    }

    public override void _Process(double delta)
    {
        if (Now - startMs > 60_000) { Finish(false, $"timed out at stage {stage}"); return; }
        var layer = MessageBoxLayer.Instance;
        if (layer == null || !layer.IsInsideTree()) return;
        var ctl = layer.Controller;
        switch (stage)
        {
            case 0:     // the first box, opened by nothing on screen: no grace
                if (++frames < 20) return;
                if (NoGrace) ctl.InputGraceMs = 0;
                first = MessageBoxQueue.Create(FirstType, "Confirm the first box?", new FadeCheckListener(), "first");
                MessageBoxQueue.Show(first);
                if (!ctl.InputGuarded && !NoGrace) { Finish(false, "a box that no input brought is not guarded"); return; }
                states.Clear(); at = Now; stage = 1;
                return;
            case 1:     // its open tween (160 + 80 ms)
                Sample(layer);
                if (Now - at < 400) return;
                openStates = states.Count;
                if (!layer.Drawn) { Finish(false, "the first box is not drawn"); return; }
                second = MessageBoxQueue.Create(1, "A notice over it", new FadeCheckListener(), "second");
                MessageBoxQueue.Show(second);
                if (!ReferenceEquals(ctl.CurrentBox, second)) { Finish(false, "the second box did not take over"); return; }
                if (!ctl.InputGuarded && !NoGrace) { Finish(false, "the box that took over is not guarded"); return; }
                Enter();        // Input buffers it: the layer sees it on the next frame
                at = Now; frames = 0; stage = 2;
                return;
            case 2:
                if (++frames < 2) return;
                if (Now - at >= MessageBoxController.DefaultInputGraceMs) { Finish(false, "the frames ran past the grace; the check proves nothing"); return; }
                if (!ReferenceEquals(ctl.CurrentBox, second)) { Finish(false, "an Enter in the grace answered the box that took over"); return; }
                stage = 3;
                return;
            case 3:     // past the grace, an Enter answers it; the first comes back from the queue
                if (Now - at < 300) return;
                if (ctl.InputGuarded) { Finish(false, "the box is still guarded 300 ms on"); return; }
                Enter();
                at = Now; frames = 0; stage = 4;
                return;
            case 4:
                if (++frames < 3) return;
                if (!ReferenceEquals(ctl.CurrentBox, first)) { Finish(false, $"the Enter after the grace did not answer the box that took over (box {(ReferenceEquals(ctl.CurrentBox, second) ? "second" : ReferenceEquals(ctl.CurrentBox, first) ? "first" : "other")})"); return; }
                if (!ctl.InputGuarded && !NoGrace && Now - at < MessageBoxController.DefaultInputGraceMs) { Finish(false, "the box that came back takes a second Enter"); return; }
                at = Now; stage = 5; states.Clear();
                Sample(layer);
                return;
            case 5:     // the first box's open tween again, warm (the first open also builds the movie's box)
                Sample(layer);
                if (Now - at <= 240) openFrames++;
                if (Now - at < 400) return;
                reopenStates = states.Count;
                if (Native == Settings.OriginalInventory) { Finish(false, $"the box is drawn {(Native ? "by the native window" : "by the movie")}, against the option"); return; }
                closing = layer.Controller.MovieBox() as AsDisplayObject;
                Shot(Settings.MsgBoxKeyHints ? "open-key-hints" : "open");
                labels = string.Join(" | ", new[] { 0, 1, 2 }.Select(i => layer.ButtonLabel(i) ?? "-"));
                if (Settings.MsgBoxKeyHints && !HintsOn(labels.Split(" | "), first)) { Finish(false, $"the key hints are not on the buttons ({labels})"); return; }
                Enter();       // the last box closes
                frames = 0; stage = 6;
                return;
            case 6:
                if (!ctl.IsIdle) { if (++frames > 10) Finish(false, "the Enter did not close the last box"); return; }
                if (Settings.MsgBoxCloseFade)
                {
                    if (!ctl.Fading || !LayerVisible(layer)) { Finish(false, "the layer hid before the close fade"); return; }
                    if (layer.Controller != null && (Native ? MessageBoxLayer.NativeLayer : MessageBoxLayer.LayerMovie)?.View is { } v && v.IsProcessingUnhandledInput()) { Finish(false, "the fading box takes the mouse"); return; }
                }
                else if (ctl.Fading || LayerVisible(layer)) { Finish(false, "the box did not hide at once with the option off"); return; }
                else if (Standing) { Finish(false, "the box is still on the stage with the option off (its close tween would draw)"); return; }
                states.Clear(); at = Now; shot = false; stage = 7;
                Sample(layer);
                return;
            case 7:
                if (!shot && Now - at >= 50) { shot = true; Shot(Settings.MsgBoxCloseFade ? "close-fade-on" : "close-fade-off"); }
                if (ctl.Fading)
                {
                    Sample(layer);
                    if (Now - at <= 100) closeFrames++;
                    if (Now - at > MessageBoxController.CloseFadeLimitMs + 100) { Finish(false, "the fade outlived its limit"); return; }
                    return;
                }
                if (!Settings.MsgBoxCloseFade && Standing) { Finish(false, "the box came back on the stage with the option off"); return; }
                if (Now - at < 200) return;
                if (!lateShot) { lateShot = true; Shot(Settings.MsgBoxCloseFade ? "close-fade-on-200ms" : "close-fade-off-200ms"); return; }
                closeStates = states.Count;
                if (LayerVisible(layer)) { Finish(false, "the layer is still drawn after the fade"); return; }
                if (Standing) { Finish(false, "the closed box is still on the stage after the fade"); return; }
                int askOpen = Asked(MinOpen, openFrames), askClose = Asked(MinClose, closeFrames);
                bool ok = reopenStates >= askOpen && (!Settings.MsgBoxCloseFade || closeStates >= askClose);
                Finish(ok, $"grace held, fade={Settings.MsgBoxCloseFade} open tween states {openStates} first, {reopenStates} warm (asked {askOpen}, {openFrames} frames), close tween states {closeStates} (asked {askClose}, {closeFrames} frames), labels {labels}, fps {Engine.GetFramesPerSecond()}");
                return;
        }
    }

    /// <summary>The states to ask for: <paramref name="min"/>, or fewer when the display drew too few frames to show that many.</summary>
    static int Asked(int min, int frames) => min == 0 ? 0 : System.Math.Min(min, System.Math.Max(3, (frames * 4 + 4) / 5));

    /// <summary>Each button ends with the hints of the keys that answer it (MessageBoxData.EnterButton, EscapeButton).</summary>
    static bool HintsOn(string[] labels, MessageBoxData box)
    {
        for (int i = 0; i < 3; i++)
        {
            string hint = (i == box.EnterButton ? " [Enter]" : "") + (i == box.EscapeButton ? " [Esc]" : "");
            if (hint.Length == 0) continue;
            string label = i < labels.Length ? labels[i] : "";
            // A button both keys answer may be cut back to " [Enter]" when the full hint would wrap its label.
            if (!label.EndsWith(hint, StringComparison.Ordinal)
                && !(hint == " [Enter] [Esc]" && label.EndsWith(" [Enter]", StringComparison.Ordinal))) return false;
        }
        return box.EnterButton >= 0;
    }

    /// <summary>The box movie's root is drawn (MessageBoxController hides it with SetShown(false) or at the fade's end). The
    /// box clips sit on the stage's popup canvases, not under it: <see cref="AsDisplayObject.OnStage"/> tells those.</summary>
    static bool LayerVisible(MessageBoxLayer layer) => (Native ? NativeBox : MessageBoxLayer.LayerMovie?.Host?.Entity as AsDisplayObject) is { visible: true };
}
