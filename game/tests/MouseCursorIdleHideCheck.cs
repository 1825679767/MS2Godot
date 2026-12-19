using Godot;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check of the cursor's idle hide (res://tests/mouse_cursor_idle_hide.tscn, GitHub issue riyukuro/MS2Godot#186,
/// <see cref="Ms2.Ui.CursorIdleHide"/>). With the keyboard control type (interface/EnableMouseControl off) in play with nothing
/// open, the cursor hides after the idle time and a motion shows it again at the stage place of the new position, with its
/// type and hover unchanged; a button or the wheel shows it too. With mouse + keyboard it never hides; nor does it while a dialog
/// is open, a button is held, or outside play. Quits with 0 when every case holds, else 1.
/// </summary>
public partial class MouseCursorIdleHideCheck : Node
{
    const double Idle = 0.4;
    int step, failures, checks;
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
        if (Now - startMs > 120_000) { Expect(false, "timed out at step " + step); Finish(); return; }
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
            case 13:  // the HUD leaving ends the idle hide at once
                if (!Layer.IdleHidden) { if (Waited(Idle * 4)) { Expect(false, "did not hide after the button went up"); Finish(); } return; }
                MouseCursorLayer.SetPlaying(null);
                Expect(!Layer.IdleHidden && Shown, "leaving play did not show the cursor");
                Finish(); return;
        }
    }

    int typeBefore;

    void Finish()
    {
        GD.Print($"mouse cursor idle hide: {checks} checks, {failures} failed");
        GetTree().Quit(failures == 0 && checks > 0 ? 0 : 1);
    }
}
