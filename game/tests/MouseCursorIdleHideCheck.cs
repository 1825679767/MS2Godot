using Godot;
using Ms2.Ui;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the cursor's idle hide (res://tests/mouse_cursor_idle_hide.tscn, GitHub issue riyukuro/MS2Godot#186,
/// <see cref="Ms2.Ui.CursorIdleHide"/>). With the keyboard control type (interface/EnableMouseControl off) in play with nothing
/// open, the cursor hides after the idle time and a motion shows it again at the stage place of the new position, with its
/// type and hover unchanged; a button or the wheel shows it too. With mouse + keyboard it never hides; nor does it while a dialog
/// is open, a button is held, the pad's cursor mode is on, or outside play. A hidden cursor is shown again by a focus change,
/// by the control type switching, by the pad cursor and by a dialog opening; the hide-UI key and the system cursor option keep
/// their own modes under it; and the idle time starts when a dialog closes, not before. Quits with 0 when every case holds, else 1.
/// </summary>
public partial class MouseCursorIdleHideCheck : Node
{
    const double Idle = 0.4;
    int step, failures, checks, systemType = -1;
    bool done;
    ulong startMs, markMs;
    bool uiOpen;
    (double X, double Y) before;
    static readonly Vector2 PA = new(300, 200), PB = new(700, 450);

    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        startMs = Time.GetTicksMsec();
        MouseCursorLayer.IdleSeconds = Idle;
        MouseCursorLayer.Ensure(this);
        GameOptions.MouseControl.Value = false;     // keyboard control type
    }

    static void Move(Vector2 p) =>
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = new Vector2(1, 1) });

    static (double X, double Y) Mouse()
    {
        var pl = MouseCursorLayer.Instance?.Movie?.Player;
        return pl == null ? (double.NaN, double.NaN) : (pl.MouseX, pl.MouseY);
    }

    static MouseCursorLayer Layer => MouseCursorLayer.Instance;
    static bool Shown => Layer.Movie is { Visible: true };

    void Expect(bool ok, string what) { checks++; if (!ok) { failures++; GD.Print("mouse cursor idle hide: FAIL " + what); } }

    ulong Now => Time.GetTicksMsec();
    bool Waited(double seconds) => (Now - markMs) / 1000.0 >= seconds;
    void Mark() => markMs = Now;

    public override void _Process(double delta)
    {
        if (Now - startMs > 180_000) { Expect(false, "timed out at step " + step); Finish(); return; }
        switch (step)
        {
            case 0:
                if (MouseCursorLayer.Cursor == null) return;
                Move(PA); Mark(); step = 1; return;
            case 1:   // not in play (no HUD): never hides, however long it idles
                if (!Waited(Idle * 3)) return;
                Expect(!Layer.IdleHidden && Shown, "hid outside play");
                MouseCursorLayer.SetPlaying(() => uiOpen);
                uiOpen = true; Move(PB); Mark(); step = 2; return;
            case 2:   // in play, a dialog open: never hides
                if (!Waited(Idle * 3)) return;
                Expect(!Layer.IdleHidden && Shown, "hid with a dialog open");
                uiOpen = false; Move(PA); Mark(); step = 3; return;
            case 3:   // keyboard, in play, nothing open: hides after the idle time, not before
                if (!Waited(Idle * 0.4)) return;
                Expect(!Layer.IdleHidden && Shown, "hid before the idle time");
                step = 4; return;
            case 4:
                if (!Layer.IdleHidden) { if (Waited(Idle * 4)) { Expect(false, "did not hide after the idle time"); Finish(); } return; }
                Expect(!Shown, "the cursor movie is still shown while hidden");
                Expect(Input.MouseMode == Input.MouseModeEnum.Hidden, "the OS cursor shows while hidden");
                before = Mouse();
                Layer.Controller.HoverKind = 1;
                typeBefore = Layer.Controller.GetCursorType();
                Move(PB); step = 5; return;   // motion: shown again at once, at the new place
            case 5:
            {
                Expect(!Layer.IdleHidden && Shown, "a motion did not show the cursor");
                var now = Mouse();
                Expect(now.X > before.X && now.Y > before.Y, $"the stage mouse did not follow the motion while hidden ({before} -> {now})");
                Expect(Layer.Controller.HoverKind == 1 && Layer.Controller.GetCursorType() == typeBefore, "the hover or the cursor type changed");
                Layer.Controller.HoverKind = 0;
                Mark(); step = 6; return;
            }
            case 6:   // hides again; a motion while hidden still moves the stage mouse before it shows; a wheel shows it
                if (!Layer.IdleHidden) { if (Waited(Idle * 4)) { Expect(false, "did not hide a second time"); Finish(); } return; }
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Position = PB });
                step = 7; return;
            case 7:
                Expect(!Layer.IdleHidden && Shown, "the wheel did not show the cursor");
                Mark(); step = 8; return;
            case 8:   // hidden, then a dialog opens (a key): it comes back without a motion
                if (!Layer.IdleHidden) { if (Waited(Idle * 4)) { Expect(false, "did not hide a third time"); Finish(); } return; }
                uiOpen = true; Mark(); step = 9; return;
            case 9:
                if (Layer.IdleHidden) { if (Waited(2)) { Expect(false, "a dialog opening left the cursor hidden"); Finish(); } return; }
                Expect(Shown, "a dialog opened but the cursor is not shown");
                uiOpen = false;
                GameOptions.MouseControl.Value = true;   // mouse + keyboard: never hides
                Move(PA); Mark(); step = 10; return;
            case 10:
                if (!Waited(Idle * 3.5)) return;
                Expect(!Layer.IdleHidden && Shown, "hid with the mouse + keyboard control type");
                GameOptions.MouseControl.Value = false;
                Move(PB); Mark(); step = 11; return;
            case 11:  // a held button: never hides
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = PB });
                step = 12; Mark(); return;
            case 12:
                if (!Waited(Idle * 3.5)) return;
                Expect(!Layer.IdleHidden && Shown, "hid while a button was held");
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = PB });
                step = 13; Mark(); return;
            case 13:  // hidden, the window loses focus: shown at once (and the OS cursor of an inactive window); focus back: shown
                if (!WaitHidden("after the button went up")) return;
                Layer.Notification((int)Node.NotificationApplicationFocusOut);
                Expect(!Layer.IdleHidden, "a focus loss left the cursor hidden");
                Layer.Notification((int)Node.NotificationApplicationFocusIn);
                Expect(!Layer.IdleHidden && Shown && Input.MouseMode == Input.MouseModeEnum.Hidden, "focus back did not give the drawn cursor");
                Mark(); step = 14; return;
            case 14:  // hidden, the control type switches to mouse + keyboard: shown within a recheck
                if (!WaitHidden("after the focus returned")) return;
                GameOptions.MouseControl.Value = true; Mark(); step = 15; return;
            case 15:
                if (!Waited(CursorIdleHide.RecheckSeconds * 3)) return;
                Expect(!Layer.IdleHidden && Shown, "the control type switch left the cursor hidden");
                GameOptions.MouseControl.Value = false; Mark(); step = 16; return;
            case 16:  // hidden, the pad's cursor mode comes on: shown within a recheck, and it stays shown
                if (!WaitHidden("after the control type returned")) return;
                TogglePadCursor();
                Expect(PadInput.Shared.CursorMode, "the pad cursor mode did not come on");
                Mark(); step = 17; return;
            case 17:
                if (!Waited(MouseCursorLayer.IdleSeconds * 3.5)) return;
                Expect(!Layer.IdleHidden && Shown, "the pad cursor mode left the cursor hidden, or it hid again");
                TogglePadCursor();
                Expect(!PadInput.Shared.CursorMode, "the pad cursor mode did not go off");
                Mark(); step = 18; return;
            case 18:  // hidden, the hide-UI key hides and shows the movies: still hidden by the idle time, the OS cursor off
                if (!WaitHidden("after the pad cursor mode went off")) return;
                MovieLayerHost.Layers.SetHudHidden(true);
                Expect(Layer.IdleHidden && !Shown, "the hide-UI key shows the idle hidden cursor");
                MovieLayerHost.Layers.SetHudHidden(false);
                Expect(Layer.IdleHidden && !Shown && Input.MouseMode == Input.MouseModeEnum.Hidden, "showing the UI again showed the idle hidden cursor");
                Move(PA); step = 19; return;
            case 19:
                Expect(!Layer.IdleHidden && Shown, "a motion after the hide-UI key did not show the cursor");
                Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Pressed = true, Position = PB });
                step = 30; return;
            case 30:  // a finger: no cursor where it was, and a mouse's motion brings it back
                Expect(!Shown && Input.MouseMode == Input.MouseModeEnum.Hidden, "a finger on the screen leaves the drawn cursor");
                Input.ParseInputEvent(new InputEventScreenTouch { Index = 0, Pressed = false, Position = PB });
                Move(PB); step = 31; return;
            case 31:
                Expect(Shown, "the mouse after a finger does not show the cursor");
                Move(PA);
                Settings.SystemCursor = true;
                Layer.ApplySystemCursor(); step = 20; return;
            case 20:  // the system cursor option on: its shape shows, the idle hide takes it away and a motion gives it back
                if (Layer.Drawing || Layer.Shapes == null) return;
                Layer.Controller.ChangeType(MouseCursorController.Hand);   // a type with art, so the option's shape is the one set
                Move(PB);                                                  // the drawing took longer than the idle time
                step = 27; return;
            case 27:
                if (Layer.CustomType < 0) { Expect(false, "the system cursor's shape is not set"); Finish(); return; }
                systemType = Layer.CustomType;
                Mark(); step = 21; return;
            case 21:
                if (!WaitHidden("with the system cursor")) return;
                Expect(Layer.CustomType == -1 && !Shown && Input.MouseMode == Input.MouseModeEnum.Hidden,
                    $"the system cursor stayed under the idle hide (shape {Layer.CustomType}, mouse mode {Input.MouseMode})");
                Move(PA); step = 22; return;
            case 22:
                Expect(!Layer.IdleHidden && Layer.CustomType == systemType && Input.MouseMode == Input.MouseModeEnum.Visible,
                    $"a motion did not give the system cursor back (shape {Layer.CustomType} of {systemType}, mouse mode {Input.MouseMode})");
                Settings.SystemCursor = false; Layer.ApplySystemCursor();
                MouseCursorLayer.IdleSeconds = 1.2;                    // longer than a recheck: the time counted from a dialog's close is told apart
                uiOpen = true; Move(PB); Mark(); step = 23; return;
            case 23:  // a dialog open for longer than the idle time, then closed: shown for the idle time after the close, then hidden
                if (!Waited(MouseCursorLayer.IdleSeconds * 2)) return;
                Expect(!Layer.IdleHidden && Shown, "hid with a dialog open");
                uiOpen = false; Mark(); step = 24; return;
            case 24:
                if (!Waited(0.5)) return;
                Expect(!Layer.IdleHidden && Shown, "closing a dialog hid the cursor before the idle time ran");
                step = 25; return;
            case 25:
                if (!WaitHidden("after the dialog closed")) return;
                MouseCursorLayer.IdleSeconds = Idle;
                Mark(); step = 26; return;
            case 26:  // the HUD leaving ends the idle hide at once
                MouseCursorLayer.SetPlaying(null);
                Expect(!Layer.IdleHidden && Shown, "leaving play did not show the cursor");
                Finish(); return;
        }
    }

    int typeBefore;

    bool WaitHidden(string what)
    {
        if (Layer.IdleHidden) return true;
        if (Waited(MouseCursorLayer.IdleSeconds * 4 + 1)) { Expect(false, "did not hide: " + what); Finish(); }
        return false;
    }

    /// <summary>The select button's press, as the HUD's pad poll gives it: the pad's cursor mode switches.</summary>
    static void TogglePadCursor()
    {
        var pad = PadInput.Shared;
        pad.Update(true, PadInput.ButtonBit(GamePadKeys.Select), 0, 0, 0, 0);
        pad.TickCursor(0.25f, 0.25f, 1f, GamePadKeys.LeftStick, GamePadKeys.RightStick, GamePadKeys.Select);
        pad.Update(true, 0, 0, 0, 0, 0);
    }

    void Finish()
    {
        if (done) return;
        done = true;
        Settings.SystemCursor = false;
        PadInput.Shared.Clear();
        GD.Print($"mouse cursor idle hide: {checks} checks, {failures} failed");
        GetTree().Quit(failures == 0 && checks > 0 ? 0 : 1);
    }
}
