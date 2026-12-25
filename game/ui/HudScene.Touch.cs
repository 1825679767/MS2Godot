using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using Ms2Godot.Movement;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: the touch controls (docs/touch-controls.md, options <see cref="TouchOptions"/>). A stick on
/// the left, the camera on free space at the right, and the quick slots as round buttons in the right corner. The fingers go
/// through <see cref="TouchReader"/>; what it reads is given to the client's own paths: a slot is its key's press
/// (<see cref="CastKey"/>, as a click on the bar), a held button is the held key, the stick is the move keys, a tap on the field
/// or on a movie is a mouse click there. Nothing casts, moves or picks by itself, and no reach or speed is added.
/// </summary>
public partial class HudScene
{
    const int TouchMouse = TouchReader.MaxFingers, TouchFingers = TouchMouse + 1;   // the last one: the test mouse
    const double TouchSlotSeconds = 0.1, TouchAreaSeconds = 1.5, TouchKeySeconds = 1.0;
    const float TouchPinchMm = 4f, TouchPickMm = 7f, TouchPadAxis = 0.5f;

    static readonly TouchKeys touchKeys = new();     // read by the static KeyIdDown
    readonly TouchLayout touchLayout = new();
    readonly TouchSlot[] touchSlots = NewTouchSlots();
    readonly int[] touchSlotKey = new int[TouchLayout.Slots], touchButtonKey = new int[TouchLayout.Buttons];
    readonly double[] touchSlotKeyAt = new double[TouchLayout.Slots], touchButtonKeyAt = new double[TouchLayout.Buttons];
    readonly ulong[] touchPressFrame = new ulong[TouchKeys.Sources], touchPressStep = new ulong[TouchKeys.Sources];
    readonly TouchOwner[] touchOwner = new TouchOwner[TouchFingers];
    readonly Vector2[] touchFrom = new Vector2[TouchFingers];
    readonly int[] touchChain = new int[TouchOptions.ChainSteps];
    int touchChainPlace = -1;               // -1 for no chain
    readonly List<HitCandidate> touchEnemies = new();
    TouchReader touchReader;
    TouchView touchView;
    CanvasLayer touchLayer;

    int touchRevision = -1;                 // of Settings.TouchRevision
    bool touchOn, touchUp, touchHidden;     // the option wants them; they are up; a key or the pad hid them
    bool touchTurns;                        // a finger may turn the camera
    bool touchMouseMode;                    // the option is "on": the mouse is a finger too
    bool touchMouseOff;                     // the engine's own mouse from touch is off while they are up
    bool touchSynth, touchMouseSeen;
    AsDisplayObject touchHidBar;            // the original bar while it is hidden
    object touchBarSlot;                    // its first slot then
    uint touchDown;                         // the fingers on the screen
    int touchUiFinger = -1;                 // the finger that is the mouse now
    bool touchUiControl;                    // it landed on one of the engine's controls, whose buttons take the touch itself and not that mouse
    bool touchUiList;                       // and that one opens a list, which the mouse would close again
    Vector2 touchClickAt;
    bool touchRests;                        // the mouse rests on an icon with no finger on it
    bool touchListTap;                      // the finger that is the mouse went down on an icon with a list: a tap, no press
    bool touchClickDown;                    // a tap's click goes up at the next tick
    float touchDpi, touchPinch;
    Vector2 touchSize;
    TouchFloor touchFloor;
    Vector4 touchInsets;
    double touchSlotWait, touchAreaWait;
    int touchReasons = -1, touchActionCode = -1, touchWindows;
    bool touchDrop;

    bool touchCasting;                      // a touch's cast runs its press now
    Vector2 touchCastAim, touchAimStored;
    CastRecord touchAimRecord;

    int touchTarget;                        // the marked monster, 0 for none
    Vector3 touchTargetAt;

    Player touchPlayer;                     // what the fingers went down on: a change lets go of them
    Net.LiveSession touchSession;
    int touchField, touchCamera;
    bool touchDead, touchRiding;
    Vector3 touchAt;

    static TouchSlot[] NewTouchSlots()
    {
        var a = new TouchSlot[TouchLayout.Slots];
        for (int i = 0; i < a.Length; i++) a[i] = new TouchSlot();
        return a;
    }

    // ---- the fingers ----

    /// <summary>First in <see cref="_Input"/>: true when the event was a finger's on the touch controls. A key or the pad hides
    /// them, a finger shows them again.</summary>
    bool TouchInputEvent(InputEvent e, Viewport vp)
    {
        if (touchSynth) return false;
        if (As3View.FingerMouse != null && e is InputEventMouse && e.Device != InputEvent.DeviceIdEmulation) As3View.FingerMouse = null;
        if (!touchOn && touchDown == 0) return PinchAlone(e, vp);
        switch (e)
        {
            case InputEventScreenTouch t:
                if ((uint)t.Index >= TouchMouse) return false;
                return t.Pressed ? TouchBegin(t.Index, t.Position, vp) : TouchEnd(t.Index, t.Position, t.Canceled, vp);
            case InputEventScreenDrag d:
                return (uint)d.Index < TouchMouse && TouchMove(d.Index, d.Position, vp);
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb when touchMouseMode && mb.Device != InputEvent.DeviceIdEmulation:
                if (mb.Pressed) return TouchBegin(TouchMouse, mb.Position, vp);
                touchMouseSeen = false;
                return TouchEnd(TouchMouse, mb.Position, false, vp);
            case InputEventMouseMotion mm when touchMouseMode && mm.Device != InputEvent.DeviceIdEmulation:
                return (touchDown & 1u << TouchMouse) != 0 && TouchMove(TouchMouse, mm.Position, vp);
            case InputEventKey { Pressed: true, Echo: false } k when touchUp && k.Keycode is not (Key.None or Key.Back or Key.Volumedown
                or Key.Volumeup or Key.Volumemute) && k.Device != InputEvent.DeviceIdEmulation && !TouchTyping:
            case InputEventJoypadButton { Pressed: true } when touchUp:
                touchHidden = true;
                break;
            case InputEventJoypadMotion j when touchUp && Mathf.Abs(j.AxisValue) > TouchPadAxis:
                touchHidden = true;
                break;
        }
        return false;
    }

    /// <summary>A field that takes text has the keys: a phone's own keyboard sends its delete and enter as real ones.</summary>
    static bool TouchTyping => InputBlock.TextFieldFocused() || As3View.FocusedInputField(out _) != null;

    bool TouchBegin(int f, Vector2 at, Viewport vp)
    {
        touchDown |= 1u << f;
        touchFrom[f] = at;
        if (BeginPinch(f, at))
        {
            touchOwner[f] = TouchOwner.Ui;
            vp.SetInputAsHandled();
            return true;
        }
        FingerBesideCompactList(f, at, vp);
        if (!touchUp)
        {
            // not up: the finger is the mouse, as without the controls; it also brings them back once it is lifted. After a key the
            // player taps for them and cannot see what of the HUD will be there: only a window takes that tap.
            bool wakes = TouchWaits && !FingerOnWindow(vp, at);
            touchHidden = false;
            touchOwner[f] = TouchOwner.None;
            if (f == TouchMouse || !touchMouseOff) return false;
            touchOwner[f] = wakes ? TouchOwner.Wakes : TouchOwner.Ui;
        }
        else touchOwner[f] = f == TouchMouse ? MouseOwner(vp, at) : TouchOwnerAt(vp, at);
        if (touchOwner[f] == TouchOwner.Ui && f != TouchMouse && PhoneWindows.Active)
        {
            touchOwner[f] = TouchOwner.None;        // the windows read their own fingers
            return false;
        }
        switch (touchOwner[f])
        {
            case TouchOwner.Controls:
                TouchMouseAway(vp);
                touchReader.Down(f, at.X, at.Y, Time.GetTicksMsec());
                break;
            case TouchOwner.Ui:
                if (f == TouchMouse) return false;      // the real mouse is there already
                if (touchUiFinger < 0)
                {
                    EndTouchClick(vp);
                    touchUiFinger = f;
                    var control = MouseMove.ControlAt(vp, at);
                    touchUiControl = control != null;
                    touchUiList = MouseMove.FingerOpensList(vp, control);
                    touchListTap = touchUp && TouchListIcon(vp, at) >= 0;
                    if (touchListTap) break;
                    if (!TouchListAt(at)) TouchMouseAway(vp);
                    at = TouchClickSpot(vp, at);
                    SendTouchMouse(vp, at, MouseButtonMask.Left);
                    if (!touchUiList) SendTouchButton(vp, at, true);
                    if (touchUiControl) return true;
                }
                break;
            case TouchOwner.Own:
                touchSpots[f] = TouchSpotAt(at);
                break;
            case TouchOwner.Action:
                if (touchActionFinger < 0) { touchActionFinger = f; HoldFishing(true); }
                break;
            case TouchOwner.Scroll:
                if (touchScrollFinger < 0) (touchScrollFinger, touchScrolling, touchScrollY, touchScrollMovie) = (f, false, at.Y, TouchChatAt(at));
                break;
        }
        vp.SetInputAsHandled();
        return true;
    }

    bool TouchMove(int f, Vector2 at, Viewport vp)
    {
        if ((touchDown & 1u << f) == 0) return false;
        if (MovePinch(f, at)) { vp.SetInputAsHandled(); return true; }
        switch (touchOwner[f])
        {
            case TouchOwner.None:
                return false;
            case TouchOwner.Own when touchSpots[f] == CompactSpot.Map && touchOpen == TouchOpen.Map:
                break;      // no stick on the large map
            case TouchOwner.Either or TouchOwner.Own:
                if (!TouchSlipped(f, at)) break;
                touchOwner[f] = TouchOwner.Controls;
                TouchMouseAway(vp);
                double now = Time.GetTicksMsec();
                if (touchUp) touchReader.Down(f, touchFrom[f].X, touchFrom[f].Y, now);
                touchReader.Move(f, at.X, at.Y, now);
                break;
            case TouchOwner.Controls:
                touchReader.Move(f, at.X, at.Y, Time.GetTicksMsec());
                break;
            case TouchOwner.Ui:
                if (f == TouchMouse) return false;
                if (f == touchUiFinger && !touchListTap)
                {
                    SendTouchMouse(vp, at, MouseButtonMask.Left);
                    if (touchUiControl) return true;
                }
                break;
            case TouchOwner.Scroll:
                if (f != touchScrollFinger) break;
                touchScrolling |= TouchSlipped(f, at);
                if (touchScrolling) ScrollTouchChat(at.Y);
                break;
        }
        vp.SetInputAsHandled();
        return true;
    }

    bool TouchEnd(int f, Vector2 at, bool lost, Viewport vp)
    {
        if ((touchDown & 1u << f) == 0) return false;
        touchDown &= ~(1u << f);
        if (EndPinch(f)) { vp.SetInputAsHandled(); return true; }
        TapBesideCompactList(f, at, lost);
        switch (touchOwner[f])
        {
            case TouchOwner.None:
                return false;
            case TouchOwner.Either:
                if (!lost && touchUp) TouchClick(vp, at);
                break;
            case TouchOwner.Own:
                if (!lost && touchUp && !TouchSlipped(f, at)) TapTouchSpot(touchSpots[f]);
                break;
            case TouchOwner.Controls:
                touchReader.Up(f, at.X, at.Y, Time.GetTicksMsec(), lost);
                break;
            case TouchOwner.Ui:
                if (f == TouchMouse) return false;
                if (f != touchUiFinger) break;
                touchUiFinger = -1;
                if (touchListTap)
                {
                    if (!lost && touchUp && !TouchSlipped(f, at)) TouchClick(vp, touchFrom[f]);
                    touchListTap = false;
                    break;
                }
                if (!touchUiList) SendTouchButton(vp, TouchClickSpot(vp, lost ? touchFrom[f] : at), false, lost);
                if (touchUiControl) return true;
                if (!TouchBuffAt(touchFrom[f])) break;
                touchRests = true;      // a buff's tooltip goes with the finger
                TouchMouseAway(vp);
                break;
            case TouchOwner.Action:
                if (f == touchActionFinger) { touchActionFinger = -1; HoldFishing(false); }
                break;
            case TouchOwner.Scroll:
                if (f != touchScrollFinger) break;
                touchScrollFinger = -1;
                if (!touchScrolling && !lost && touchUp) TouchClick(vp, at);
                break;
        }
        vp.SetInputAsHandled();
        return true;
    }

    /// <summary>The finger moved further than one that holds still does.</summary>
    bool TouchSlipped(int f, Vector2 at)
    {
        float slip = TouchReader.SlipMm * touchLayout.PxPerMm;
        return at.DistanceSquaredTo(touchFrom[f]) > slip * slip;
    }

    TouchOwner TouchOwnerAt(Viewport vp, Vector2 at) => PhoneWindows.TakesFingers ? TouchOwner.Ui :
        TouchRoute.Of(TouchLayerAt(vp, at), MouseMove.ControlTakesMouse(vp, at), touchLayout.Hit(at.X, at.Y) != TouchButton.None && !CompactListAt(at),
            touchLayout.InStickZone(at.X) && at.Y > touchLayout.Height * 0.45f && !touchReader.StickHeld, TouchPieceAt(at), FishingFloatShown,
            TouchSpotAt(at) != CompactSpot.None);

    /// <summary>A key or a pad put the controls away while the field is played: the next finger brings them back.</summary>
    bool TouchWaits => touchOn && touchHidden && TouchAllowed();

    static bool FingerOnWindow(Viewport vp, Vector2 at) => PhoneWindows.TakesFingers || MouseMove.ControlTakesMouse(vp, at) || TouchRoute.IsWindow(As3View.TopLayerAt(vp, at));

    /// <summary>The topmost movie's layer under a finger; the whole cell of a menu icon counts as the icon.</summary>
    int TouchLayerAt(Viewport vp, Vector2 at)
    {
        int top = As3View.TopLayerAt(vp, at);
        return top < 0 && TouchMenuCell(at) >= 0 ? CommonDepth.HeadUpDisplay : top;
    }

    /// <summary>Where a finger's click goes: beside a menu icon but in its cell, to the icon's middle.</summary>
    Vector2 TouchClickSpot(Viewport vp, Vector2 at) =>
        TouchMenuCell(at) is >= 0 and var i && As3View.TopLayerAt(vp, at) < 0 ? touchNudges[i].Middle : at;

    /// <summary>The test mouse's owner, decided once per press: the click move may see the press before this scene does.</summary>
    TouchOwner MouseOwner(Viewport vp, Vector2 at)
    {
        if (touchMouseSeen) return touchOwner[TouchMouse];
        touchMouseSeen = true;
        return touchOwner[TouchMouse] = TouchOwnerAt(vp, at);
    }

    /// <summary><see cref="TouchInput.OwnsMouse"/>: the real mouse while it stands for a finger on the controls.</summary>
    bool TouchOwnsMouse(InputEvent e)
    {
        if (!touchUp || !touchMouseMode || e.Device == InputEvent.DeviceIdEmulation) return false;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            return MouseOwner(GetViewport(), mb.Position) is TouchOwner.Controls or TouchOwner.Either or TouchOwner.Own or TouchOwner.Scroll or TouchOwner.Action;
        return e is InputEventMouseButton { ButtonIndex: MouseButton.Left } or InputEventMouseMotion { ButtonMask: MouseButtonMask.Left }
            && touchOwner[TouchMouse] is TouchOwner.Controls or TouchOwner.Either or TouchOwner.Own or TouchOwner.Scroll or TouchOwner.Action;
    }

    static void SendTouchMouse(Viewport vp, Vector2 at, MouseButtonMask mask)
    {
        As3View.FingerMouse = at;
        var p = vp.GetFinalTransform() * at;
        using var m = new InputEventMouseMotion { Device = (int)InputEvent.DeviceIdEmulation, Position = p, GlobalPosition = p, ButtonMask = mask };
        Input.ParseInputEvent(m);
    }

    /// <summary><paramref name="canceled"/>: the finger was lost, not lifted. The button goes up and nothing is clicked.</summary>
    static void SendTouchButton(Viewport vp, Vector2 at, bool down, bool canceled = false)
    {
        var p = vp.GetFinalTransform() * at;
        using var b = new InputEventMouseButton { Device = (int)InputEvent.DeviceIdEmulation, Position = p, GlobalPosition = p,
            ButtonIndex = MouseButton.Left, ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down, Canceled = canceled };
        Input.ParseInputEvent(b);
    }

    /// <summary>A tap that is not the controls' own: a mouse click there, up again at the next tick.</summary>
    void TouchClick(Viewport vp, Vector2 at)
    {
        if (touchUiFinger >= 0) return;     // the mouse is held by another finger
        EndTouchClick(vp);
        if (TouchListIcon(vp, at) is >= 0 and var icon) { TapTouchList(vp, icon); return; }
        if (!TouchListAt(at)) TouchMouseAway(vp);
        PhoneWindows.Pressed(at);
        at = TouchClickSpot(vp, at);
        touchClickAt = at;
        touchClickDown = true;
        SendTouchMouse(vp, at, 0);
        SendTouchButton(vp, at, true);
    }

    void EndTouchClick(Viewport vp)
    {
        if (!touchClickDown) return;
        touchClickDown = false;
        SendTouchButton(vp, touchClickAt, false);
    }

    // ---- the frame ----

    /// <summary>The player plays with the touch controls: they are wanted and no key or pad has hidden them since.</summary>
    public bool TouchPlays => touchOn && !touchHidden;

    /// <summary>Each frame, before the pad and the queued casts. Nothing to do, and no allocation, while the option is off.</summary>
    void TickTouch(double delta)
    {
        if (touchRevision != Settings.TouchRevision) ReadTouchOptions();
        FoldGuide();
        if ((touchPlaced || compactOn) && (!touchOn || touchHidden)) HomeTouchPlaces();
        if (!touchUp) HideBarForTouch(BarStaysAway);
        if (!touchOn && !touchUp && !touchMouseOff && touchView == null) return;
        var vp = GetViewport();
        EndTouchClick(vp);
        if (!MoveInput.IsAppActive) ForgetTouchFingers(vp);
        bool allowed = touchOn && !touchHidden && TouchAllowed();
        if (touchUp && !allowed) StopTouch();
        if (!touchUp)
        {
            // from here the engine moves the mouse to a finger: the place a held one left since the controls went is old. While the
            // controls only wait for a finger it stays theirs, else that finger would be a click as well
            bool waits = TouchWaits;
            if (waits) TakeTouchMouse();
            if (touchMouseOff && touchDown == 0)
            {
                if (!PhoneWindows.Active) As3View.FingerMouse = null;       // the windows' own fingers keep it
                if (!waits) GiveTouchMouse();
            }
            if (!touchOn && touchDown == 0) FreeTouch();
            if (!allowed || touchDown != 0 || Input.IsMouseButtonPressed(MouseButton.Left)) return;
            StartTouch();
        }
        // the large windows give the engine's mouse from touch back when they go
        TakeTouchMouse();
        int windows = As3View.WindowsIn(vp) + FoldedWindows();
        // with the last buff gone nothing is open any more: the next tap is the world's
        if (windows > touchWindows || touchOpen == TouchOpen.Buffs && !TouchHasBuffs) SetTouchOpen(TouchOpen.None);
        RefreshTouchLayout(vp, delta);
        SyncTouchCompact();
        RefreshTouchPlaces(delta);
        RefreshTouchSlots(delta);
        if ((TouchContextChanged(delta) || windows > touchWindows) && touchReader.AnyFinger) touchReader.ReleaseAll();
        if (windows > touchWindows && touchDown != 0) DropWaitingTouches();
        touchWindows = windows;

        touchReader.HoldPage = touchAssigning;     // a skill or an item may be on its way to a slot of the page that shows
        touchReader.Tick(Time.GetTicksMsec());
        while (touchReader.Next(out var e)) DoTouch(e, vp);
        touchKeys.Frame();
        while (touchKeys.NextTapEnd(Engine.GetPhysicsFrames(), out int source, out int key)) SendTouchKeyUp(source, key);

        TickTouchMove();
        touchReader.TakeLook(out float dx, out float dy);
        if (dx != 0f || dy != 0f) Field.Active?.TouchLook(dx, dy, touchLayout.Width);
        touchPinch += touchReader.TakePinch();
        int notches = (int)(touchPinch / TouchPinchMm);
        if (notches != 0) { touchPinch -= notches * TouchPinchMm; Field.Active?.Wheel(notches); }
        TickTouchTarget();
        HideBarForTouch(!TouchBarWanted(delta));
        TickTouchCompact(delta);
        SyncTouchView();
    }

    void ReadTouchOptions()
    {
        touchRevision = Settings.TouchRevision;
        bool was = touchOn;
        touchOn = TouchOptions.Wanted(Settings.TouchMode, TouchDisplay.Device);
        touchMouseMode = Settings.TouchMode == TouchOptions.Mode.On;
        bool turned = touchTurns;
        touchTurns = touchOn && Settings.TouchCameraDrag;
        if (turned && !touchTurns) Field.Active?.TouchLookBack();
        if (!touchOn) return;
        if (!was) touchHidden = !touchMouseMode && Input.GetConnectedJoypads().Count > 0;
        touchReader ??= new TouchReader(touchLayout);
        touchReader.KeepPage = Settings.TouchKeepPage;
        touchReader.CameraDrag = Settings.TouchCameraDrag;
        bool any = false;
        for (int i = 0; i < touchChain.Length; i++) any |= (touchChain[i] = Settings.TouchChain(i) - 1) >= 0;
        touchChainPlace = any ? Settings.TouchChainPlace - 1 : -1;
        touchReader.PageReturns = Settings.TouchPageReturn;
        touchSize = Vector2.Zero;       // resolves the layout again
        touchSlotWait = 0;
        if (touchView != null) touchView.Modulate = new Color(1f, 1f, 1f, Settings.TouchOpacity / 100f);
    }

    /// <summary>The field is played now: no window mode, scene, photo mode, text input, message box or cover in front.</summary>
    bool TouchAllowed() =>
        hudModel?.Keys != null && hudModel.Tables != null && playerInfo != null && MoveInput.IsAppActive && !InputBlock.PhotoModeActive
        && !FieldMoveCover.Up && !GamePadMenuShown && !UiFocus.IsTyping && MessageBoxLayer.Instance is not { Drawn: true }
        && InputBlock.ActionKeys && !observerActionKeysDisabled && !stateObserver.Active && MovieLayerHost.Layers.InFieldScene
        && !MovieLayerHost.Layers.HudHidden && MovieLayerHost.Layers.CurrentSubScene != SubSceneId.UiHidden && IsInsideTree()
        && TouchPlayerNow() != null;

    Player TouchPlayerNow()
    {
        if (player != null && IsInstanceValid(player) && player.IsInsideTree()) return player;
        return GetTree().GetFirstNodeInGroup(Player.Group) as Player;
    }

    void StartTouch()
    {
        if (touchView == null)
        {
            touchLayer = new CanvasLayer { Name = "TouchLayer", Layer = UiCanvasOrder.Touch };
            AddChild(touchLayer);
            touchView = new TouchView(touchLayout, touchReader, touchSlots, assets) { Modulate = new Color(1f, 1f, 1f, Settings.TouchOpacity / 100f) };
            touchLayer.AddChild(touchView);
            touchLayer.AddChild(touchCorner = new TouchCorner(assets));
        }
        touchView.Visible = touchCorner.Visible = true;
        UiStage.OutsideSlot = TouchDropSlot;
        touchUp = true;
        touchMouseSeen = false;
        TakeTouchMouse();
        TouchInput.Reset();
        TouchInput.Active = true;
        TouchInput.OwnsMouse = TouchOwnsMouse;
        touchSize = Vector2.Zero;
        touchSlotWait = 0;
        touchPinch = 0f;
        touchActionCode = -1;
        TouchContextChanged(0);
    }

    /// <summary>The controls go away: every key they hold goes up. A finger still down keeps its owner until it is lifted.</summary>
    void StopTouch()
    {
        touchUp = false;
        TouchMouseAway(GetViewport());
        As3View.FingerMouse = null;
        touchReader.ReleaseAll();
        while (touchReader.Next(out _)) { }
        for (int i = 0; i < TouchKeys.Sources; i++)
            if (touchKeys.KeyOf(i) != 0) SendTouchKeyUp(i, touchKeys.Release(i));
        TouchInput.Reset();
        touchAimRecord = null;
        touchTarget = 0;
        HideBarForTouch(BarStaysAway);
        if (touchView != null) touchView.Visible = touchCorner.Visible = false;
        UiStage.OutsideSlot = null;
        // what is open closes; the places stay for a moment's pause
        SetTouchOpen(TouchOpen.None);
        SyncTouchCompact();
    }

    /// <summary>The engine's own mouse from touch is off for the controls, also when a phone's windows had turned it off before.</summary>
    void TakeTouchMouse()
    {
        touchMouseOff = true;
        if (Input.EmulateMouseFromTouch) Input.EmulateMouseFromTouch = false;
    }

    void GiveTouchMouse()
    {
        touchMouseOff = false;
        PhoneWindows.EngineMouseBack();
    }

    void FreeTouch()
    {
        if (touchLayer != null && IsInstanceValid(touchLayer)) touchLayer.QueueFree();
        touchLayer = null;
        touchView = null;
        touchCorner = null;
    }

    void ExitTouch()
    {
        if (touchUp) StopTouch();
        HomeTouchPlaces(layout: false);
        touchKeys.Clear();
        var vp = GetViewport();
        if (touchClickDown) SendTouchButton(vp, touchClickAt, false, true);
        touchClickDown = false;
        ForgetTouchFingers(vp);
        As3View.FingerMouse = null;
        if (touchMouseOff) GiveTouchMouse();
    }

    /// <summary>The app lost the focus or the scene ends: the lifts may never come.</summary>
    void ForgetTouchFingers(Viewport vp)
    {
        ForgetPinch();
        if (touchDown == 0) return;
        if (touchUiFinger >= 0 && !touchListTap && !touchUiList) SendTouchButton(vp, touchFrom[touchUiFinger], false, true);
        (touchUiFinger, touchListTap) = (-1, false);
        touchScrollFinger = -1;
        if (touchActionFinger >= 0) HoldFishing(false);
        touchActionFinger = -1;
        touchDown = 0;
        touchMouseSeen = false;
    }

    /// <summary>A window opened: a finger that had yet to be a tap, the stick or a scroll was meant for what was there before, so
    /// its lift is no click on the window.</summary>
    void DropWaitingTouches()
    {
        for (int f = 0; f < TouchMouse; f++)
            if ((touchDown & 1u << f) != 0 && touchOwner[f] is TouchOwner.Either or TouchOwner.Own or TouchOwner.Scroll) touchOwner[f] = TouchOwner.Ui;
        touchScrollFinger = -1;
    }

    bool TouchContextChanged(double delta)
    {
        var me = TouchPlayerNow();
        var live = Net.LiveSession.Instance;
        int fieldId = live?.Portals?.FieldId ?? 0, cam = Field.Active?.CameraModeType ?? 0;
        var at = me.GlobalPosition;
        float jump = Mathf.Max(PadRadialTeleportJump, PadRadialTeleportSpeed * (float)delta);
        bool changed = me != touchPlayer || live != touchSession || fieldId != touchField || cam != touchCamera || me.IsDead != touchDead
            || (me.Mount != null) != touchRiding || at.DistanceSquaredTo(touchAt) > jump * jump;
        (touchPlayer, touchSession, touchField, touchCamera, touchDead, touchRiding, touchAt) = (me, live, fieldId, cam, me.IsDead, me.Mount != null, at);
        return changed;
    }

    void RefreshTouchLayout(Viewport vp, double delta)
    {
        var size = vp.GetVisibleRect().Size;
        touchAreaWait -= delta;
        if (size == touchSize && touchAreaWait > 0) return;
        touchAreaWait = TouchAreaSeconds;
        var (_, dpi, insets) = TouchDisplay.Read(vp);
        // a place of its own and not the measured one: the buttons must not move when an icon comes or goes
        float unit = gameMenuMovie is { Released: false, View: { } menu } ? Mathf.Abs(menu.GetGlobalTransformWithCanvas().Scale.X) : 0f;
        bool compact = TouchCompactWanted(size, dpi);
        var floor = new TouchFloor(unit, Settings.TouchMenuSide == TouchOptions.MenuSide.Stick, UiScale.SafeHudWindow(size).OffsetX);
        if (compact && minimapSide?.Native != null) floor = floor with { MapWidth = TouchMapW, MapBottom = TouchMapH + TouchMapBar };
        if (size == touchSize && dpi == touchDpi && insets == touchInsets && floor == touchFloor) return;
        (touchSize, touchDpi, touchInsets, touchFloor) = (size, dpi, insets, floor);
        if (touchReader.AnyFinger) touchReader.ReleaseAll();
        if (compact != touchLayout.IsCompact)
        {
            HomeTouchPlaces();
            touchReader.FirstPage();
        }
        SetTouchOpen(TouchOpen.None);
        touchLayout.Resolve(size.X, size.Y, dpi, Settings.TouchSize, Settings.TouchLeftHanded, insets.X, insets.Y, insets.Z, insets.W, floor, compact);
        touchSettle = TouchSettleSeconds;       // the map and the bars take their new size a moment later
        touchReader.ChainPlace = Math.Min(touchChainPlace, touchLayout.PagePlaces - 1);
        touchSlotWait = 0;
        for (var b = TouchButton.Slot1; b <= TouchButton.Slot8; b++) touchLayout.Show(b, true);
        touchLayout.Show(TouchButton.NextTarget, true);
        touchLayout.Show(TouchButton.Page, true);
    }

    // ---- the slots and buttons ----

    void RefreshTouchSlots(double delta)
    {
        int reasons = playerInfo.SlotReasonsVersion;
        touchSlotWait -= delta;
        if (touchSlotWait > 0 && reasons == touchReasons)
        {
            foreach (var t in touchSlots) if (t.Cool > 0f) t.Cool = Mathf.Max(0f, t.Cool - (float)delta);
            return;
        }
        touchSlotWait = TouchSlotSeconds;
        touchReasons = reasons;
        var w = RefreshSlotWorld();
        bool changed = false;
        for (int i = 0; i < TouchLayout.Slots; i++)
        {
            var t = touchSlots[i];
            var e = playerInfo.ShownEntry(i);
            bool item = e.ItemId != 0, empty = e.SkillId == 0 && !item;
            uint id = item || empty ? 0 : SkillSlotState.EffectiveSkillIdOf(w, (uint)e.SkillId);
            int level = id == 0 ? 0 : w.Jobs.SkillLevel(id);
            if (t.Empty != empty || t.SkillId != e.SkillId || t.ItemId != e.ItemId || t.ItemUid != e.ItemUid || t.Effective != id || t.Level != level
                || !t.IconAsked)
            {
                changed |= t.Icon != null || t.SkillId != e.SkillId || t.ItemId != e.ItemId || t.Effective != id;
                (t.Empty, t.IsItem, t.SkillId, t.ItemId, t.ItemUid, t.Effective, t.Level) = (empty, item, e.SkillId, e.ItemId, e.ItemUid, id, level);
                var had = t.Icon;
                t.IconAsked = true;
                t.IconOff = default;
                t.Icon = empty ? null : touchView.IconOf(playerInfo.SlotIconName(i), item, out t.IconOff);
                changed |= had != t.Icon;
                t.Skill = id == 0 ? default : TouchSkills.Of(w.Tables.GetSkillData(id), level, hudModel.Tables.MagicPaths);
                touchReader.Uses[i] = empty ? TouchUse.Empty : item ? TouchUse.Press : t.Skill.Use;
            }
            int count = -1;
            float cool = 0f, total = 0f;
            if (item)
            {
                count = SkillSlotState.ItemCountOf(w, (uint)e.SkillId, e.ItemId, e.ItemUid, false);
                if (count > 0 && t.Count <= 0) t.IconAsked = false;   // the bag's own item may have a look of its own
                if (SkillSlotState.ItemSlotCooldown(w, (uint)e.SkillId) is { } c) (cool, total) = c;
            }
            else if (id != 0 && w.Tables.GetSkillData(id) is { } s)
            {
                if (s.RechargeMaxCount > 0) count = w.RechargeRemain(s);
                if (s.Condition.UseCoolDownShowUI && w.RechargeRemain(s) == 0 && (cool = w.CooldownRemain(id, 1)) > 0f)
                {
                    var (sum, byItem) = w.CooldownTotal(id);
                    total = byItem ? sum : w.Jobs.LevelData(id)?.Cooldown ?? 0f;
                }
            }
            var why = empty ? SlotDisableReason.None : playerInfo.SlotReason(i);
            changed |= t.Count != count || t.Reason != why;
            (t.Count, t.Reason, t.Cool, t.CoolTotal) = (count, why, Mathf.Max(0f, cool), total);
        }
        changed |= RefreshTouchButtons();
        if (changed) touchView.SlotVersion++;
    }

    bool RefreshTouchButtons()
    {
        int dash = -1;
        for (int i = touchLayout.PagePlaces; i < TouchLayout.Slots && dash < 0; i++)
            if (!touchSlots[i].Empty && !touchSlots[i].IsItem && touchSlots[i].Skill.Aim == TouchAim.Move) dash = i;
        int item1 = TouchItemSlot(0, -1), item2 = TouchItemSlot(1, item1), chain = touchReader.ChainPlace >= 0 ? TouchChainSlot() : -1;
        if (touchLayout.IsCompact && item1 < 0) (item1, item2) = (item2, -1);     // one button for both: never none while there is an item
        bool changed = dash != touchView.DashSlot || item1 != touchView.ItemSlot[0] || item2 != touchView.ItemSlot[1] || chain != touchView.ChainSlot;
        (touchView.DashSlot, touchView.ItemSlot[0], touchView.ItemSlot[1], touchView.ChainSlot) = (dash, item1, item2, chain);

        bool drop = Net.LiveSession.Instance?.DropInReach == true;
        int code = GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents fc && Net.LiveSession.Instance is { } ls
            ? ls.ActionKeyCode(fc.CurrentAction) : ActionTooltipController.NoAction;
        if (code != touchActionCode || drop != touchDrop)
        {
            (touchActionCode, touchDrop) = (code, drop);
            touchView.InteractText = code != ActionTooltipController.NoAction ? ActionTooltipCaption() : drop ? hudModel.Keys.ActionName(KeyActionPickup) : "";
            changed = true;
        }
        bool talk = code != ActionTooltipController.NoAction;
        TouchButtonKey(TouchButton.Attack, KeyActionAttack);
        TouchButtonKey(TouchButton.Jump, KeyActionJump);
        TouchButtonKey(TouchButton.Interact, talk || !drop ? KeyActionInteract : KeyActionPickup);
        touchLayout.Show(TouchButton.Attack, touchButtonKey[(int)TouchButton.Attack] != 0);
        touchLayout.Show(TouchButton.Jump, touchButtonKey[(int)TouchButton.Jump] != 0);
        touchLayout.Show(TouchButton.Interact, (talk || drop) && touchButtonKey[(int)TouchButton.Interact] != 0);
        touchLayout.Show(TouchButton.Dash, dash >= 0);
        touchLayout.Show(TouchButton.Item1, item1 >= 0);
        touchLayout.Show(TouchButton.Item2, item2 >= 0);
        return changed;
    }

    const long KeyActionAttack = 0x49401, KeyActionJump = 0x493e1, KeyActionInteract = 0x493e2, KeyActionPickup = 0x493e3;

    /// <summary>The slot of a small button: the player's, or by itself the first slot with an item after <paramref name="after"/>.</summary>
    int TouchItemSlot(int button, int after)
    {
        int set = Settings.TouchItem(button);
        if (set != TouchOptions.ItemAuto) return set == TouchOptions.ItemOff || touchSlots[set - 1].Empty ? -1 : set - 1;
        for (int i = after + 1; i < TouchLayout.Slots; i++) if (touchSlots[i].IsItem) return i;
        return -1;
    }

    /// <summary>The chain's slot now: the first of its steps that can be used, else the first that holds something, so a press
    /// gives that one's own refusal. -1 with every step empty.</summary>
    int TouchChainSlot()
    {
        int first = -1;
        foreach (int s in touchChain)
        {
            if (s < 0 || touchSlots[s].Empty) continue;
            if (first < 0) first = s;
            if (playerInfo.SlotReason(s) != SlotDisableReason.None || touchSlots[s].Cool > 0f) continue;
            int key = TouchSlotKey(s);
            if (touchSlots[s].IsItem || key == 0 || PeekKey(key) is { Level: not null, Why: 0 }) return s;
        }
        return first;
    }

    int TouchSlotKey(int slot)
    {
        long action = KeyTable.FirstQuickSlotAction + slot;
        if (touchSlotKey[slot] != 0 && hudModel.Keys.IsKeyBoundToAction(touchSlotKey[slot], action)) return touchSlotKey[slot];
        double now = Time.GetTicksMsec();
        if (now < touchSlotKeyAt[slot]) return 0;
        touchSlotKeyAt[slot] = now + TouchKeySeconds * 1000;
        return touchSlotKey[slot] = FindTouchKey(action, false);
    }

    void TouchButtonKey(TouchButton b, long action)
    {
        int had = touchButtonKey[(int)b];
        if (had != 0 && hudModel.Keys.IsKeyBoundToAction(had, action)) return;
        double now = Time.GetTicksMsec();
        if (had == 0 && now < touchButtonKeyAt[(int)b]) return;
        touchButtonKeyAt[(int)b] = now + TouchKeySeconds * 1000;
        touchButtonKey[(int)b] = FindTouchKey(action, true);
    }

    /// <summary>A key bound to the action: one of the keyboard's that is not a modifier, else a modifier, else (but for
    /// <paramref name="keyboard"/>) any. 0 for none.</summary>
    int FindTouchKey(long action, bool keyboard)
    {
        int best = 0, rank = 0;
        foreach (int k in hudModel.Keys.KeysOfAction(action))
        {
            int r = GodotKeyOfId(k) == null ? keyboard ? 0 : 1 : k is 29 or 157 or 42 or 54 or 56 or 184 ? 2 : 3;
            if (r > rank) (best, rank) = (k, r);
        }
        return best;
    }

    /// <summary>The skill window and the bag give things to the slots.</summary>
    bool SlotsTakeDrags => skillBookMovie != null || InventoryOpen;

    /// <summary>They are dragged onto the original bar's slots too. Not on a phone: there the window covers the screen, and has its own way to a slot.</summary>
    bool BarTakesDrags => SlotsTakeDrags && PhoneWindows.Form != WindowForm.Phone;

    /// <summary>A phone's controls pause while a text is typed, a talk runs or a message box is up: the original bar does not come up
    /// in their place.</summary>
    bool BarStaysAway => TouchPlays && touchLayout.IsCompact && !BarTakesDrags;

    /// <summary>The original bar (slots, page arrows and number, minimise buttons) goes while the round slots show, and comes back
    /// with the skill window or the bag, which drag onto its slots. The movie shows the other bar itself when the pad's option
    /// changes, so only the bar in use comes back.</summary>
    void HideBarForTouch(bool hide)
    {
        if (!hide && touchHidBar == null) return;
        // the bar's slots tell a new movie or a change of bar
        if (hide && touchHidBar is { IsVisible: false } && touchBarSlot == playerInfo?.SlotObject(0)) return;
        var now = playerInfo?.SkillBar as AsDisplayObject;
        if (hide)
        {
            touchBarSlot = playerInfo?.SlotObject(0);
            if (now != null) now.IsVisible = false;
            touchHidBar = now;
            return;
        }
        if (now != null && now == touchHidBar) now.IsVisible = true;
        touchHidBar = null;
        touchBarSlot = null;
    }

    // ---- what the fingers did ----

    void DoTouch(in TouchEvent e, Viewport vp)
    {
        switch (e.Act)
        {
            case TouchAct.FieldTap when touchOpen != TouchOpen.None: SetTouchOpen(TouchOpen.None); break;
            case TouchAct.FieldTap: TouchFieldTap(vp, new Vector2(e.X, e.Y)); break;
            case TouchAct.FieldHold: TouchFieldHold(new Vector2(e.X, e.Y)); break;
            case TouchAct.SlotUse: PressTouchSlot(e.Slot == touchReader.ChainPlace ? TouchChainSlot() : e.Slot, e.Slot, new Vector2(e.X, e.Y), true); break;
            case TouchAct.SlotDown: PressTouchSlot(e.Slot, e.Slot, new Vector2(e.X, e.Y), false); break;
            case TouchAct.SlotUp: LetGoTouchKey(e.Slot); break;
            case TouchAct.SlotOff: playerInfo?.RemoveSlot(e.Slot); break;
            case TouchAct.ButtonDown:
                if (e.Button == TouchButton.Dash)
                {
                    if (touchView.DashSlot >= 0) PressTouchSlot(touchView.DashSlot, TouchKeys.SourceOf(TouchButton.Dash), Vector2.Zero, false);
                }
                else if (touchButtonKey[(int)e.Button] is not 0 and int k)
                {
                    HoldTouchKey(TouchKeys.SourceOf(e.Button), k);
                    SendTouchKey(k, true);
                }
                break;
            case TouchAct.ButtonUp: LetGoTouchKey(TouchKeys.SourceOf(e.Button)); break;
            case TouchAct.ButtonTap:
                if (e.Button == TouchButton.NextTarget) NextTouchTarget();
                else if (e.Button is TouchButton.Item1 or TouchButton.Item2 && touchView.ItemSlot[e.Button - TouchButton.Item1] is >= 0 and int s)
                    PressTouchSlot(s, TouchKeys.SourceOf(e.Button), Vector2.Zero, true);
                break;
            case TouchAct.ButtonLong:       // the second item; without one the first
                if ((touchView.ItemSlot[1] >= 0 ? touchView.ItemSlot[1] : touchView.ItemSlot[0]) is >= 0 and int held)
                    PressTouchSlot(held, TouchKeys.SourceOf(TouchButton.Item2), Vector2.Zero, true);
                break;
        }
    }

    void HoldTouchKey(int source, int key)
    {
        if (touchKeys.KeyOf(source) is not 0 and int old) SendTouchKeyUp(source, touchKeys.Release(source));
        touchKeys.Press(source, key);
        touchPressFrame[source] = Engine.GetProcessFrames();
        touchPressStep[source] = Engine.GetPhysicsFrames();
    }

    /// <summary>The finger is off: the key goes up, but a press of this frame is held on as a tap, so each held-key reader sees it.</summary>
    void LetGoTouchKey(int source)
    {
        int key = touchKeys.KeyOf(source);
        if (key == 0) return;
        if (touchPressFrame[source] == Engine.GetProcessFrames() || touchPressStep[source] == Engine.GetPhysicsFrames())
        {
            touchKeys.Tap(source, key, touchPressStep[source]);
            return;
        }
        SendTouchKeyUp(source, touchKeys.Release(source));
    }

    void SendTouchKeyUp(int source, int key)
    {
        if (source >= TouchLayout.Slots && source != TouchKeys.SourceOf(TouchButton.Dash) && source < TouchKeys.SourceOf(TouchButton.Item1))
            SendTouchKey(key, false);
    }

    /// <summary>The action's key as an event, for the reads that go by events (the attack, the pick up, the talk).</summary>
    void SendTouchKey(int id, bool pressed)
    {
        if (GodotKeyOfId(id) is not { } key) return;
        touchSynth = true;
        try
        {
            using var k = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = pressed, Echo = false };
            _Input(k);
        }
        finally { touchSynth = false; }
    }

    /// <summary>A slot's use, by its key as a click on the bar does it, or by the slot itself when it has no key.</summary>
    void PressTouchSlot(int slot, int source, Vector2 aim, bool tap)
    {
        if (slot < 0) return;
        touchSlotWait = 0;
        int key = TouchSlotKey(slot);
        if (key == 0) { playerInfo.UseSlot(slot); return; }
        if (tap) touchKeys.Tap(source, key, Engine.GetPhysicsFrames());
        else HoldTouchKey(source, key);
        if (InputBlock.ClickedKeyBlocked) return;
        touchCasting = true;
        touchCastAim = aim;
        try { CastKey(key); }
        finally { touchCasting = false; }
        if (framePressFrame == Engine.GetProcessFrames() && framePress != null)
        {
            if (framePress != touchAimRecord) touchAimStored = aim != Vector2.Zero ? aim : TouchTargetAim(framePress);
            touchAimRecord = framePress;
        }
    }

    /// <summary>The direction a finger gives the cast (x right, y away from the camera), zero for the move keys': the drag it was
    /// let go with, the drag of the finger that still holds the slot, or with neither the marked monster's.</summary>
    Vector2 TouchAimOf(CastRecord r)
    {
        if (!touchUp) return Vector2.Zero;
        if (touchCasting)
        {
            touchAimRecord = r;
            return touchAimStored = touchCastAim != Vector2.Zero ? touchCastAim : TouchTargetAim(r);
        }
        if (r == touchAimRecord) return touchAimStored;
        if (touchReader.AimSlot >= 0 && touchKeys.KeyOf(touchReader.AimSlot) != 0 && (touchReader.AimX != 0f || touchReader.AimY != 0f))
            return new Vector2(touchReader.AimX, touchReader.AimY);
        return touchKeys.Any ? TouchTargetAim(r) : Vector2.Zero;
    }

    Vector2 TouchTargetAim(CastRecord r)
    {
        if (touchTarget == 0 || touchReader.StickHeld || touchPlayer == null || r?.Skill == null) return Vector2.Zero;
        foreach (var t in touchSlots)
            if (t.Effective == r.Skill.Id && t.Skill.Aim is TouchAim.Move or TouchAim.Self) return Vector2.Zero;
        var d = touchTargetAt - touchPlayer.GlobalPosition;
        var v = new Vector2(d.Dot(touchPlayer.WorldDir(Vector2.Right)), d.Dot(touchPlayer.WorldDir(Vector2.Down)));   // Down is (0, 1): ahead
        return v.LengthSquared() < 1f ? Vector2.Zero : v.Normalized();
    }

    /// <summary>The stick is the move keys. While a channel or a charge runs and the stick is free, its finger's drag turns.</summary>
    void TickTouchMove()
    {
        var move = Vector2.Zero;
        int percent = 0;
        int s = touchReader.AimSlot;
        if (touchReader.StickHeld)
        {
            move = new Vector2(touchReader.StickX, touchReader.StickY);
            percent = Mathf.RoundToInt(Mathf.Max(Mathf.Abs(move.X), Mathf.Abs(move.Y)) * touchReader.StickLean * 100f);
        }
        else if (s >= 0 && touchReader.Uses[s] == TouchUse.Held && touchKeys.KeyOf(s) != 0 && OwnSkillStateRuns())
        {
            move = new Vector2(touchReader.AimX, touchReader.AimY);
            percent = move == Vector2.Zero ? 0 : 100;
        }
        TouchInput.Move = move;
        TouchInput.Percent = percent;
    }

    // ---- the marked monster ----

    /// <summary>A tap on the field: the monster there is marked; a tap on anything else takes the mark away. On a phone another player
    /// there opens the menu, which the mouse has on its other button; else the tap is the mouse's click.</summary>
    void TouchFieldTap(Viewport vp, Vector2 at)
    {
        int beside = TouchEnemyAt(at, out bool under);
        touchTarget = TouchRoute.Marked(under ? beside : 0, beside, beside != 0 && !under && Field.Active?.MousePicksAt(at) == true);
        if (touchTarget == 0 && !TouchPlayerTap(at)) TouchClick(vp, at);
    }

    /// <summary>A finger held on the field: the right mouse button there, also in a fight, where a tap opens no menu. On a phone it means
    /// the player a tap there means.</summary>
    void TouchFieldHold(Vector2 at)
    {
        PhoneWindows.Pressed(at);
        OnFieldRightMouseDown(at, PhoneMenuChosen && FieldPopupAllowed(out var me, out var camera) ? TouchPlayerAt(at, me, camera) : 0);
    }

    ReadOnlySpan<HitCandidate> TouchEnemies()
    {
        touchEnemies.Clear();
        FillHitObjects(touchPlayer);
        SkillHit.Query(CollectionsMarshal.AsSpan(hitObjects), 1, 0, touchEnemies, (slotField?.PkMode ?? 0) != 0);
        return CollectionsMarshal.AsSpan(touchEnemies);
    }

    static Vector3 TouchWorld(System.Numerics.Vector3 p) => new(p.X, p.Z, -p.Y);

    /// <summary>The point on the ground under a monster's body box: where the mark is drawn and the aim goes.</summary>
    static Vector3 TouchSpot(in HitCandidate c) => TouchWorld(new(c.Body.Center.X, c.Body.Center.Y, c.Position.Z));

    /// <summary>The monster nearest to the finger, no more than <see cref="TouchPickMm"/> beside its body, else 0;
    /// <paramref name="under"/>: the finger is on the body.</summary>
    int TouchEnemyAt(Vector2 at, out bool under)
    {
        under = false;
        if (FrameCamera() is not { } cam) return 0;
        float best = TouchPickMm * touchLayout.PxPerMm;
        int id = 0;
        var side = cam.GlobalBasis.X;
        foreach (ref readonly var c in TouchEnemies())
        {
            if (c.Hidden || c.Dead) continue;
            SkillHit.BodyLine(c, out var low, out var high);
            Vector3 foot = TouchWorld(low), head = TouchWorld(high);
            if (cam.IsPositionBehind(foot) || cam.IsPositionBehind(head)) continue;
            Vector2 a = cam.UnprojectPosition(foot), b = cam.UnprojectPosition(head);
            float wide = a.DistanceTo(cam.UnprojectPosition(foot + side * Mathf.Max(c.Body.Extents.X, c.Body.Extents.Y)));
            float d = at.DistanceTo(Geometry2D.GetClosestPointToSegment(at, a, b)) - wide;      // below 0 on the body
            if (d < best) (best, id) = (d, c.Id);
        }
        under = id != 0 && best <= 0f;
        return id;
    }

    /// <summary>The button marks the next monster on the screen by distance: the nearest one farther than the marked, else the
    /// nearest.</summary>
    void NextTouchTarget()
    {
        if (FrameCamera() is not { } cam || touchPlayer == null) return;
        var me = touchPlayer.GlobalPosition;
        float mine = touchTarget != 0 ? touchTargetAt.DistanceSquaredTo(me) : -1f, near = float.MaxValue, next = float.MaxValue;
        int nearId = 0, nextId = 0;
        foreach (ref readonly var c in TouchEnemies())
        {
            if (c.Hidden || c.Dead) continue;
            var p = TouchSpot(c);
            if (cam.IsPositionBehind(p)) continue;
            var s = cam.UnprojectPosition(p);
            if (s.X < 0f || s.Y < 0f || s.X > touchLayout.Width || s.Y > touchLayout.Height) continue;
            float d = p.DistanceSquaredTo(me);
            if (d < near) (near, nearId) = (d, c.Id);
            if (c.Id != touchTarget && d >= mine && d < next) (next, nextId) = (d, c.Id);
        }
        touchTarget = nextId != 0 ? nextId : nearId;
    }

    void TickTouchTarget()
    {
        touchView.HasTarget = false;
        if (touchTarget == 0) return;
        foreach (ref readonly var c in TouchEnemies())
        {
            if (c.Id != touchTarget) continue;
            if (c.Dead || c.Hidden) break;
            touchTargetAt = TouchSpot(c);
            touchView.HasTarget = true;
            touchView.TargetAt = touchTargetAt;
            touchView.TargetRadius = Mathf.Max(40f, Mathf.Max(c.Body.Extents.X, c.Body.Extents.Y) * 1.2f);
            return;
        }
        touchTarget = 0;
    }

    void SyncTouchView()
    {
        touchView.Camera = FrameCamera();
        touchView.PlayerAt = touchPlayer.GlobalPosition;
        var aim = new Vector2(touchReader.AimX, touchReader.AimY);
        touchView.AimDirection = touchReader.CanCancel && aim != Vector2.Zero ? touchPlayer.WorldDir(aim) : Vector3.Zero;
        touchView.Sync();
    }
}
