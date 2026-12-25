using System;
using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Movement;

namespace Ms2Godot.Ui;

/// <summary>
/// The fingers on the windows (<see cref="WindowFinger"/>): while the large windows are on, the engine's own mouse from touch is
/// off and every finger the touch controls do not take comes here. What the windows get is mouse input at the point the finger
/// stands for, through the same dispatch as a mouse. Behind a phone's window the screen is dark and takes nothing: a press there
/// reaches the window as a press beside it, which closes its open lists.
/// </summary>
public partial class PhoneWindows
{
    static PhoneWindows instance;
    static readonly Vector2 Nowhere = new(-1000f, -1000f);

    WindowFinger finger;
    FingerMenu menu;
    MovieDialog under, front;       // the lowest of the lit windows, and the front one
    bool fingersOn;                 // the touches come here
    bool mouseOff;                  // the engine's mouse from touch was turned off here
    bool crossDown;                 // it was on the cross of the talk behind the window
    bool outsideDown;               // a press beside the windows was taken: its release is too
    bool onControl;                 // the finger landed on one of the engine's own controls
    bool onList;                    // and that one opens a list, on the touch alone
    MouseButtonMask held;

    /// <summary>A phone's window is up: all of the screen is its own, and nothing behind it takes the mouse.</summary>
    public static bool Covers => instance?.Lit != null;

    /// <summary>A window has a phone's screen for itself (<see cref="Covers"/>; a tablet's leaves the rest as it is).</summary>
    public static bool HasScreen => form == WindowForm.Phone && Covers;

    /// <summary>The lowest lit window's view, null when none is up.</summary>
    As3View Lit => under != null && IsInstanceValid(under) && !under.Released && under.Phone is { Shown: true } ? under.View : null;

    void StartFingers()
    {
        instance = this;
        finger = new WindowFinger(PlaceAt);
    }

    /// <summary>Not before: the engine turns a node's input on when it is ready.</summary>
    public override void _Ready() => SetProcessInput(false);

    void EndFingers()
    {
        if (instance == this) instance = null;
        LetGo();
        if (mouseOff) { mouseOff = false; Input.EmulateMouseFromTouch = true; }
    }

    /// <summary>Each frame: takes the touches over, or gives them back to the engine, and sends what the fingers did.</summary>
    void TickFingers()
    {
        // before the first movie (the setup, the server list) there are only the engine's own controls, and the engine knows a finger on them
        if (!Active || !As3View.AnyInTree)
        {
            if (!fingersOn) return;
            fingersOn = byFinger = false;
            FollowWords(false);
            As3View.FingerMouse = null;
            LetGo();
            SetProcessInput(false);
            // the touch controls turn it off again when they want it so
            if (mouseOff) Input.EmulateMouseFromTouch = true;
            mouseOff = false;
            return;
        }
        // the touch controls turn it on again when they go
        if (Input.EmulateMouseFromTouch) { Input.EmulateMouseFromTouch = false; mouseOff = true; }
        if (!fingersOn) { fingersOn = true; SetProcessInput(true); FollowWords(true); }
        if (!finger.Busy) return;
        finger.PxPerMm = screen.PxPerMm;
        finger.Tick(Time.GetTicksMsec());
        Send();
    }

    /// <summary>The touch controls want the engine's own mouse from touch no longer off. It stays off while the fingers come here: on for
    /// the moment until the next frame, a finger that lands in it would press twice.</summary>
    public static void EngineMouseBack()
    {
        if (instance is { fingersOn: true } windows) windows.mouseOff = true;
        else Input.EmulateMouseFromTouch = true;
    }

    void Send()
    {
        var vp = GetViewport();
        while (finger.Next(out var e)) Deliver(vp, e);
    }

    /// <summary>The front window changed: a finger that is down was meant for the old one.</summary>
    void FrontChanged()
    {
        menu?.Close();
        if (finger is { Moving: true }) { finger.ReleaseAll(); Send(); }
    }

    void LetGo()
    {
        menu?.Close();
        if (finger is { Busy: true }) { finger.ReleaseAll(); if (IsInsideTree()) Send(); }
        outsideDown = crossDown = false;
    }

    /// <summary>On the cross of the talk behind the window it opened. Such a window (the enchant window) has no cross of its own, for
    /// the original's player leaves it with a key: here that cross is the back key.</summary>
    bool OnTalkCross(Vector2 at)
    {
        if (front?.Phone is { Own: true }) return false;       // it covers the talk, and has a cross
        if (talkBehind == null || Gone(talkBehind) || talkBehind.Host.Controller is not TalkCinematicController { Native: Ms2.Ui.Phone.TalkPhoneWindow talk }) return false;
        talk.Settle();
        if (talk.Bar.Find("close") is not { } cross) return false;
        var p = at * ((float)ScreenMode.PixelSize(GetWindow()).X / GetViewport().GetVisibleRect().Size.X);
        return p.X >= cross.Box.X && p.X < cross.Box.Right && p.Y >= cross.Box.Y && p.Y < cross.Box.Bottom;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest) GoBack();
        else if (what is (int)NotificationApplicationFocusOut or (int)NotificationApplicationPaused) LetGo();
    }

    /// <summary>The back key: true when the small menu was open, and is closed by it.</summary>
    public static bool CloseMenu()
    {
        if (instance?.menu is not { Visible: true } m) return false;
        m.Close();
        return true;
    }

    /// <summary>After the scene's own <c>_Input</c>: the touches the controls left, and a real mouse beside the lit windows.</summary>
    public override void _Input(InputEvent e)
    {
        if (finger == null || !Active) return;
        double now = Time.GetTicksMsec();
        switch (e)
        {
            // a finger on one of the engine's controls goes on to it too, as with the engine's own mouse from touch: a button takes the
            // touch alone and leaves a mouse that stands for one unread, a text field the other way round
            case InputEventScreenTouch t:
                if (menu is { Visible: true })
                {
                    onControl = false;
                    if (t.Pressed) menu.Press(t.Index, t.Position);
                    else if (menu.Lift(t.Index, t.Position, t.Canceled) is var pick and > 0)
                    {
                        var at = menu.At;
                        if (pick == FingerMenu.DoubleClick) finger.DoubleClick(at.X, at.Y, now);
                        else finger.RightClick(at.X, at.Y);
                    }
                }
                else if (t.Pressed)
                {
                    finger.PxPerMm = screen.PxPerMm;
                    // once a finger and not for each point tried: it can walk the whole scene
                    if (!finger.AnyFinger)
                    {
                        var c = MouseMove.ControlAt(GetViewport(), t.Position);
                        onControl = c != null;
                        onList = MouseMove.FingerOpensList(GetViewport(), c);
                    }
                    finger.Down(t.Index, t.Position.X, t.Position.Y, now);
                }
                else finger.Up(t.Index, t.Position.X, t.Position.Y, now, t.Canceled);
                if (onControl) return;
                break;
            case InputEventScreenDrag d:
                if (menu is { Visible: true }) break;
                finger.Move(d.Index, d.Position.X, d.Position.Y, now);
                if (onControl) return;
                break;
            case InputEventMouse { Device: not (int)InputEvent.DeviceIdEmulation } m when byFinger && m is not InputEventMouseButton:
                byFinger = false;
                As3View.FingerMouse = null;
                return;
            case InputEventMouseButton { Device: not (int)InputEvent.DeviceIdEmulation } b:
                byFinger = false;
                As3View.FingerMouse = null;
                if (b.Pressed ? Lit == null || MouseMove.ControlTakesMouse(GetViewport(), b.Position) || !Beside(b.Position) : !outsideDown) return;
                if (b.Pressed && b.ButtonIndex == MouseButton.Left) As3View.PressBeside(GetViewport(), b.Position, Lit);
                outsideDown = b.Pressed;
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The point is on the dark part of the screen, on none of the lit windows and nothing over them; with only a popup
    /// menu open, anywhere beside it.</summary>
    bool Beside(Vector2 at)
    {
        return Floor is { } floor && As3View.TopAt(GetViewport(), at, floor) == null;
    }

    static readonly FingerPlace RawPlace = new(FingerHit.None, FingerSpot.Raw);

    /// <summary>What the finger finds at a point of the screen.</summary>
    FingerPlace PlaceAt(float x, float y)
    {
        var vp = GetViewport();
        var at = new Vector2(x, y);
        if (onControl) return RawPlace;
        var floor = Floor;
        var top = As3View.TopAt(vp, at, floor);
        if (top == null) return floor != null ? new(FingerHit.None, FingerSpot.Plain) : RawPlace;
        if (top.GetParent() is not MovieDialog { Released: false, Phone: { Shown: true, Form: not WindowForm.Pc } } d) return RawPlace;
        var p = top.ToStage(at);
        float unit = top.PixelsPerUnit;
        var look = d.LookAt(p.X, p.Y);
        return new(look.Hit, look.Spot, (float)look.Row * unit, unit, look.Double, look.Right, look.Off);
    }

    void Deliver(Viewport vp, FingerEvent e)
    {
        var at = new Vector2(e.X, e.Y);
        switch (e.Act)
        {
            case FingerAct.Move:
                SendMouse(vp, held == 0 && !onControl && Beside(at) ? Nowhere : at);
                break;
            case FingerAct.Press:
                if (!onControl && Beside(at))
                {
                    outsideDown = true;
                    crossDown = OnTalkCross(at);
                    As3View.PressBeside(vp, at, Floor);
                    break;
                }
                SendMouse(vp, at);
                if (onControl && onList) break;
                SendButton(vp, at, MouseButton.Left, true, false);
                break;
            case FingerAct.Release or FingerAct.Cancel:
                if (outsideDown)
                {
                    bool leaves = crossDown && e.Act == FingerAct.Release && OnTalkCross(at);
                    outsideDown = crossDown = false;
                    if (leaves) GoBack();
                    break;
                }
                if (onControl && onList) break;
                SendButton(vp, at, MouseButton.Left, false, e.Act == FingerAct.Cancel);
                break;
            case FingerAct.RightPress:
                SendButton(vp, at, MouseButton.Right, true, false);
                break;
            case FingerAct.RightRelease or FingerAct.RightCancel:
                SendButton(vp, at, MouseButton.Right, false, e.Act == FingerAct.RightCancel);
                break;
            case FingerAct.Wheel:
                As3View.TopAt(vp, at, Floor)?.FingerWheel(at, e.N);
                break;
            case FingerAct.Away:
                SendMouse(vp, Nowhere);
                break;
            case FingerAct.Menu:
                var place = PlaceAt(e.X, e.Y);
                if (!place.Double && !place.Right) break;
                if (menu == null) AddChild(menu = new FingerMenu());
                finger.ReleaseAll();        // one that landed since: its lift goes to the menu
                menu.Open(at, place.Double, place.Right, screen.PxPerMm, area);
                break;
        }
    }

    void SendMouse(Viewport vp, Vector2 at)
    {
        if (at != Nowhere) (fingerAt, byFinger) = (at, true);
        As3View.FingerMouse = at;           // what is let go lands where the finger is, not where a pointer was left
        var p = vp.GetFinalTransform() * at;
        using var m = new InputEventMouseMotion { Device = (int)InputEvent.DeviceIdEmulation, Position = p, GlobalPosition = p, ButtonMask = held };
        Input.ParseInputEvent(m);
    }

    void SendButton(Viewport vp, Vector2 at, MouseButton button, bool down, bool canceled)
    {
        var mask = button == MouseButton.Left ? MouseButtonMask.Left : MouseButtonMask.Right;
        held = down ? held | mask : held & ~mask;
        var p = vp.GetFinalTransform() * at;
        using var b = new InputEventMouseButton { Device = (int)InputEvent.DeviceIdEmulation, Position = p, GlobalPosition = p,
            ButtonIndex = button, ButtonMask = held, Pressed = down, Canceled = canceled };
        Input.ParseInputEvent(b);
    }
}
