using System;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.Ui.Create;

namespace Ms2Godot.Ui;

/// <summary>
/// Persistent root-level gamepad host for front-end scenes (Launcher, Login, Server List, Character Select, Character
/// Create) and their modal overlays (<see cref="MessageBoxLayer"/>, <see cref="FrontEndOptions"/>).
/// <para>Original client: MS2InputService::OnTick (@0x140d8a880, ms2inputservice.cpp:153-210) is only enabled after a
/// character's CharacterOption.xml loads, and in this port <see cref="HudScene.TickPad"/> only runs inside a field.</para>
/// <para>Intentional improvement over original: activates when <see cref="PadPoll.Enabled"/> is true or when any joypad
/// button/stick input arrives on pad 0 in a front-end scene, yields completely to <see cref="HudScene"/> once in a field,
/// and does nothing (0 B/frame) for keyboard/mouse-only sessions.</para>
/// <para>It is also the one place that opens an on-screen keyboard for a text field, whatever draws the field: for a gamepad
/// (<see cref="PadVirtualKeyboard"/>) and, where the display server has a keyboard (android, web), for every field the player taps
/// (<see cref="KeyboardAsk"/>). Godot's own controls would open that keyboard at each focus and each key, so they are told not to.
/// Such a keyboard lies over the picture, so the picture goes up while it would cover a field that no large window moves.</para>
/// </summary>
public partial class FrontEndPadLayer : Node
{
    const int PadCursorKind = 10;   // ToggleCursorMode @0x140d8bd00

    static FrontEndPadLayer instance;
    static bool queued;
    static Window queuedRoot;
    static readonly bool Headless = DisplayServer.GetName() == "headless";
    /// <inheritdoc cref="SystemKeyboard.Path"/>
    internal static OskPath Osk => SystemKeyboard.Path;

    int controlVersion;         // a Godot text control's KeyboardVersion
    readonly KeyboardAsk ask = new();
    Vector2 pressAt;
    float pressLift;            // how far a large window stood up for the keyboard then: it comes down as its field loses the focus, and stands at another height for the next
    ulong pressFrame, pressMs;
    bool watchesFocus;
    Control leftControl;        // the text control a finger was put down beside: loses the focus on the next frame
    readonly KeyboardLift lift = new();
    readonly FrontEndPad frontEnd = new();
    readonly PadVirtualKeyboard osk;
    bool padSeen;
    bool activeInFrontEnd;
    bool cursorShown;
    uint pendingFirstButtons;
    As3View oskView;
    Control oskControl;
    Func<PadVirtualKeyboard.Target> readOskTarget;

    const int SteamHideGraceFrames = 3;

    public FrontEndPadLayer()
    {
        // Steam's keyboard rides out the one empty-focus frame of a Tab between fields instead of closing and reopening
        osk = new PadVirtualKeyboard(ShowVirtualKeyboard, HideVirtualKeyboard, Osk == OskPath.Steam ? SteamHideGraceFrames : 0);
        readOskTarget = ReadOskTarget;
    }

    /// <summary>True once joypad input has been observed in a front-end scene during this session.</summary>
    public static bool PadSeenInFrontEnd => instance is { padSeen: true };

    /// <summary>Whether the OS virtual keyboard is currently requested shown for a focused text field in pad mode.</summary>
    public static bool VirtualKeyboardShown => instance is { osk.Shown: true };

    /// <summary>The display server has a keyboard of its own (a phone's): it opens for a field without a pad too.</summary>
    internal static bool NativeKeyboard => Osk == OskPath.Native;

    /// <summary>Count of VirtualKeyboardShow / VirtualKeyboardHide calls made by this host (for scene checks).</summary>
    public int VirtualKeyboardShowCount { get; private set; }
    public int VirtualKeyboardHideCount { get; private set; }

    /// <summary>The live front-end pad host instance, or null before ensured.</summary>
    public static FrontEndPadLayer Instance => instance;

    /// <summary>True while the front-end pad host is in the scene tree (0 interop fast-path check for input hooks).</summary>
    internal static bool InTree { get; private set; }

    static void DetachRootExit()
    {
        if (queuedRoot != null && IsInstanceValid(queuedRoot))
            queuedRoot.TreeExiting -= OnRootExiting;
        queuedRoot = null;
    }

    static void OnRootExiting()
    {
        DetachRootExit();
        if (!queued || instance == null || !IsInstanceValid(instance) || instance.IsInsideTree()) return;
        queued = false;
        InTree = false;
        var layer = instance;
        instance = null;
        layer.Free();
    }

    /// <summary>Ensures the persistent front-end pad host exists under the scene tree root.</summary>
    public static FrontEndPadLayer Ensure(Node any)
    {
        if (instance != null && IsInstanceValid(instance)) return instance;
        if (any?.GetTree()?.Root is not { } root || !root.IsInsideTree()) return null;
        instance = new FrontEndPadLayer { Name = "FrontEndPadLayer", ProcessMode = ProcessModeEnum.Always };
        queued = true;
        DetachRootExit();
        queuedRoot = root;
        root.TreeExiting += OnRootExiting;
        root.CallDeferred(Node.MethodName.AddChild, instance);
        return instance;
    }

    public override void _EnterTree()
    {
        InTree = true;
        queued = false;
        DetachRootExit();
        WatchFocus();
    }

    public override void _ExitTree()
    {
        InTree = false;
        queued = false;
        DetachRootExit();
        pendingFirstButtons = 0;
        osk.Sync(false, null, readOskTarget);
        ask.Clear();
        oskView = null;
        oskControl = leftControl = null;
        if (watchesFocus) GetTree().Root.GuiFocusChanged -= OnControlFocus;
        watchesFocus = false;
        if (lift.Clear()) ApplyLift();
        if (cursorShown) ShowPadCursor(false);
        ReleaseHeldClicks();
        if (instance == this) instance = null;
    }

    /// <summary>From now on this host alone opens the display server's keyboard. The signal comes before the control hears of its focus.</summary>
    internal void WatchFocus()
    {
        if (!NativeKeyboard || watchesFocus || !IsInsideTree()) return;
        watchesFocus = true;
        GetTree().Root.GuiFocusChanged += OnControlFocus;
        if (FocusedTextControl() is { } now) OnControlFocus(now);
    }

    static void OnControlFocus(Control c)
    {
        if (c is LineEdit line) line.VirtualKeyboardEnabled = false;
        else if (c is TextEdit text) text.VirtualKeyboardEnabled = false;
    }

    /// <summary>The player asked to type into the field that has the focus: a press on the frame around it, or a button for it.</summary>
    public static void AskKeyboard() { if (NativeKeyboard && instance is { } layer) (layer.askFrame, layer.askMs) = (Engine.GetProcessFrames(), Time.GetTicksMsec()); }
    ulong askFrame, askMs;

    /// <summary>The game changed the text of the Godot control being typed in: the keyboard's copy is old.</summary>
    public static void ControlTextChanged() { if (instance is { } layer) layer.controlVersion++; }

    /// <summary>A finger or the left button went down or up. The release comes from where the press was made: the window may stand at the next
    /// field's height by then, so the height stays the press's.</summary>
    void NotePress(Vector2 at, bool pressed)
    {
        // for the box, not for the field behind it
        if (MessageBoxLayer.Instance?.Shown == true && As3View.FocusedInputField(out var view) != null && !MessageBoxLayer.Draws(view)) return;
        if (pressed) pressLift = PhoneWindows.LiftNow;
        (pressAt, pressFrame, pressMs) = (at, Engine.GetProcessFrames(), Time.GetTicksMsec());
    }

    FieldPress PressOn(object field)
    {
        ulong now = Engine.GetProcessFrames();
        if (askFrame != 0 && (now - askFrame <= KeyboardAsk.CarryFrames || Time.GetTicksMsec() - askMs <= KeyboardAsk.PressMs)) return FieldPress.On;
        if (pressFrame == 0) return FieldPress.None;
        ulong ms = Time.GetTicksMsec() - pressMs;
        if (ask.Press(field, FieldPress.Beside, now - pressFrame, ms) == FieldPress.None) return FieldPress.None;     // long over
        var r = FieldRect(field);
        r = r.Grow(r.Size.Y / 2);       // a movie's field has a frame that takes the press too
        return ask.Press(field, r.HasPoint(pressAt) || r.HasPoint(pressAt + new Vector2(0, pressLift - PhoneWindows.LiftNow)) ? FieldPress.On : FieldPress.Beside, now - pressFrame, ms);
    }

    public override void _Input(InputEvent e)
    {
        if (NativeKeyboard && e is InputEventScreenTouch touch)
        {
            NotePress(touch.Position, touch.Pressed);
            if (touch.Pressed) leftControl = FocusedTextControl() is { } ctrl && !Covers(ctrl, touch.Position) ? ctrl : null;
            return;
        }
        // with large windows a finger's press comes a frame after the finger: a keyboard opened before it moved the window away from it
        if (NativeKeyboard && e is InputEventMouseButton { Device: (int)InputEvent.DeviceIdEmulation, ButtonIndex: MouseButton.Left, Pressed: true } press)
        {
            if (FocusedTextControl() is { } ctrl && Covers(ctrl, press.Position)) controlVersion++;
            return;
        }
        if (NativeKeyboard && e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
        {
            NotePress(mouse.Position, mouse.Pressed);
            return;
        }
        if (e is InputEventJoypadButton { Device: 0 } jb)
        {
            var cur = GetTree().CurrentScene;
            if (jb.Pressed)
            {
                ActivateOnPadInput();
                if (IsFrontEndScene(cur))
                {
                    int key = GamePadKeys.KeyOfButton((int)jb.ButtonIndex, PadPoll.Kind);
                    if (key > 0) pendingFirstButtons |= PadInput.ButtonBit(key);
                }
            }
            ConsumeOnLauncher(cur);
        }
        else if (e is InputEventJoypadMotion { Device: 0 } jm)
        {
            bool isTrigger = jm.Axis is JoyAxis.TriggerLeft or JoyAxis.TriggerRight;
            bool active = isTrigger
                ? GamePadKeys.AnalogDown(jm.AxisValue)
                : MathF.Abs(jm.AxisValue) >= PadInput.DeadZone;
            var cur = GetTree().CurrentScene;
            if (active)
            {
                ActivateOnPadInput();
                if (isTrigger && IsFrontEndScene(cur))
                    pendingFirstButtons |= PadInput.ButtonBit(jm.Axis == JoyAxis.TriggerLeft ? GamePadKeys.L2 : GamePadKeys.R2);
            }
            ConsumeOnLauncher(cur);
        }
    }

    /// <summary>A movie's or a native window's field hears of a press itself. A Godot text control keeps the focus when the press is
    /// beside it (<see cref="leftControl"/>), and a press on it may ask for a keyboard the player closed (<see cref="controlVersion"/>).</summary>
    static bool Covers(Control ctrl, Vector2 at)
    {
        Control field = ctrl.GetParent() is SpinBox box ? box : ctrl;     // its arrows belong to it
        return (field.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, field.Size)).HasPoint(at);
    }

    Control FocusedTextControl() => GetViewport()?.GuiGetFocusOwner() is Control c && c is LineEdit or TextEdit ? c : null;

    static bool IsFrontEndScene(Node scene) =>
        scene is LauncherScene or LoginScene or CharacterListScene or CharacterCreateScene;

    /// <summary>Handles an active joypad event arriving while this node's deferred add to the scene tree is still
    /// pending: marks pad active, latches button bits for the first <see cref="_Process"/> tick so same-frame taps are
    /// not dropped, and consumes the event on <see cref="LauncherScene"/>.</summary>
    internal void HandleFirstInput(Node scene, InputEvent e)
    {
        if (e is InputEventJoypadButton { Device: 0 } jb)
        {
            if (jb.Pressed)
            {
                ActivateOnPadInput();
                int key = GamePadKeys.KeyOfButton((int)jb.ButtonIndex, PadPoll.Kind);
                if (key > 0) pendingFirstButtons |= PadInput.ButtonBit(key);
            }
            if (scene is LauncherScene && scene.GetViewport() is { } vp) vp.SetInputAsHandled();
        }
        else if (e is InputEventJoypadMotion { Device: 0 } jm)
        {
            bool active = jm.Axis is JoyAxis.TriggerLeft or JoyAxis.TriggerRight
                ? GamePadKeys.AnalogDown(jm.AxisValue)
                : MathF.Abs(jm.AxisValue) >= PadInput.DeadZone;
            if (active)
            {
                ActivateOnPadInput();
                if (jm.Axis == JoyAxis.TriggerLeft) pendingFirstButtons |= PadInput.ButtonBit(GamePadKeys.L2);
                else if (jm.Axis == JoyAxis.TriggerRight) pendingFirstButtons |= PadInput.ButtonBit(GamePadKeys.R2);
            }
            if (scene is LauncherScene && scene.GetViewport() is { } vp) vp.SetInputAsHandled();
        }
    }

    void ActivateOnPadInput()
    {
        if (!padSeen)
        {
            padSeen = true;
            PadPoll.Watch();
        }
    }

    // On LauncherScene (native Godot Controls), Godot's default ui_up/down/left/right bindings react to joypad D-pad
    // directly while ui_accept does not bind JoyButton.A; consume joypad events here so FrontEndPadLayer is the single
    // driver of both native focus navigation and virtual cursor mode without double-stepping.
    void ConsumeOnLauncher(Node cur)
    {
        if (cur is LauncherScene && GetViewport() is { } vp)
            vp.SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        var scene = GetTree().CurrentScene;
        if (scene is HudScene hud)
        {
            pendingFirstButtons = 0;
            if (activeInFrontEnd) LeaveFrontEnd();
            var shared = PadInput.Shared;
            bool padInUse = PadPoll.Enabled && shared.Present;
            // the HUD's pad ignores its keys while a field has focus (UiFocus.IsTyping), so South there is free to reopen;
            // the bar, a drawn message box and photo mode take the key before that check, so they keep it
            if (padInUse && !shared.CursorMode && !hud.PadKeysTakenBeforeTyping
                && shared.WasKeyPressed(GamePadKeys.KeyOfButton(0, PadPoll.Kind)))
                ReopenSteamKeyboard();
            // a device with its own keyboard shows it for every field, with the touch controls up or not
            SyncVirtualKeyboard(padInUse);
            return;
        }
        bool isFrontEnd = IsFrontEndScene(scene);
        bool loadingCoverUp = Ms2.Ui.FieldMoveCover.Up;
        bool loadingOrGame = Flow.GameFlow.CurrentSceneId == Ms2.Ui.Hud.QuitFlow.LoadingSceneId
            || Flow.GameFlow.CurrentSceneId == Ms2.Ui.Hud.QuitFlow.GameSceneId;
        if (FrontEndPad.ShouldLeaveFrontEnd(activeInFrontEnd, isFrontEnd, scene == null, loadingCoverUp, loadingOrGame))
        {
            pendingFirstButtons = 0;
            LeaveFrontEnd();
            CloseKeyboard();
            return;
        }
        // Only run front-end pad polling on actual front-end scenes while not transitioning into Loading/Game;
        // never during scene-change null frames (e.g. HudScene -> HudScene must preserve PadInput.Shared.CursorMode)
        // or the loading-cover frames while CharacterListScene is still current.
        if (!FrontEndPad.ShouldPollFrontEnd(isFrontEnd, loadingCoverUp, loadingOrGame))
        {
            pendingFirstButtons = 0;
            if (activeInFrontEnd) ReleaseHeldClicks(keepHeldDirection: true);
            CloseKeyboard();
            return;
        }

        if (!PadPoll.Enabled && !padSeen && !cursorShown && !frontEnd.HasHeldClick && (NativeKeyboard || !osk.Shown))
        {
            pendingFirstButtons = 0;
            if (NativeKeyboard) SyncVirtualKeyboard(false);
            return;
        }

        var pad = PadPoll.Poll(null, forcePoll: true);
        if (pendingFirstButtons != 0)
        {
            pad.MergePressedButtons(pendingFirstButtons);
            pendingFirstButtons = 0;
        }
        activeInFrontEnd = true;

        var gp = GameOptions.GamePad;
        var step = frontEnd.Tick(pad, PadPoll.Kind, gp.SensitivityH, gp.SensitivityV, (float)(delta * 60.0));
        if (!pad.Present) ReleasePadClicks(pad);

        bool cursor = pad.Present && pad.CursorMode;
        if (cursor != cursorShown) ShowPadCursor(cursor);

        ApplyCursor(step.Cursor);
        // South (A) on the field Steam's keyboard is already shown for opens it again (it closes itself on its Enter, its
        // close button or B) and is not also Enter; Start and the keyboard's own Enter still submit
        if (step.South && ReopenSteamKeyboard()) step.Confirm = false;
        ApplyNavigation(scene, step);
        SyncVirtualKeyboard(pad.Present);
    }

    void CloseKeyboard()
    {
        ask.Clear();
        if (!osk.Shown) return;
        osk.Sync(false, null, readOskTarget);
        if (lift.Clear()) ApplyLift();
    }

    static readonly StringName Submit = "ui_text_submit";

    void SyncVirtualKeyboard(bool padInUse)
    {
        if (leftControl != null)
        {
            if (IsInstanceValid(leftControl) && leftControl.HasFocus()) leftControl.ReleaseFocus();
            leftControl = null;
        }
        if (!NativeKeyboard)
        {
            if (padInUse || osk.Shown) osk.Sync(padInUse, padInUse ? ReadFocusOwner() : null, readOskTarget);
        }
        else
        {
            object focused = ReadFocusOwner();
            // before the focus is looked at: Enter may have moved it already, and the next field's entry is a new one
            if (osk.Shown && !shownLines && Input.IsActionJustPressed(Submit)) ask.Enter();
            ask.Look(focused, Time.GetTicksMsec());
            bool opens = ask.IsNew(focused) && (padInUse || oskView?.GetParent() is MovieDialog { Host.Controller.OpensKeyboard: true });
            var owner = ask.Tick(focused, focused == null ? FieldPress.None : PressOn(focused), opens);
            if (owner != null && (!osk.Shown || SystemKeyboard.Height <= 0f) && SystemKeyboard.HardwareKeyboard)     // one the player closed counts as away
            {
                ask.Quiet();
                owner = null;
            }
            if (owner != null || osk.Shown && !ask.Carries) osk.Sync(true, owner, readOskTarget);
            osk.Follow(owner, KeyboardVersion(owner), readOskTarget);
            TickLift();
        }
        oskView = null;
        oskControl = null;
    }

    /// <summary>Changes when the display server's keyboard has to be shown again for <paramref name="field"/>.</summary>
    int KeyboardVersion(object field) => field is Ms2.Avm2.Flash.AsTextField tf ? KeyboardVersion(tf) : controlVersion;

    /// <inheritdoc cref="KeyboardVersion(object)"/>
    internal static int KeyboardVersion(Ms2.Avm2.Flash.AsTextField field) => Ms2.Ui.Hud.NativeTextField.Of(field)?.KeyboardVersion ?? field.KeyboardVersion;

    /// <summary>Moves the whole picture up while the keyboard would cover the field. A large window goes up by itself
    /// (<see cref="PhoneWindows.Lifts"/>).</summary>
    void TickLift()
    {
        var root = GetTree().Root;
        float height = osk.Shown && !PhoneWindows.Lifts(oskView) ? TouchDisplay.Keyboard(root) : 0f;
        if (height <= 0f)
        {
            if (lift.Clear()) ApplyLift();
            return;
        }
        var field = FieldRect(osk.ShownOwner);
        if (field.Size.Y <= 0f) return;
        if (lift.Tick(field.Position.Y, field.End.Y, root.GetVisibleRect().Size.Y, height)) ApplyLift();
    }

    /// <summary>On the root's canvases together, so that a press still finds what it is over.</summary>
    void ApplyLift() => GetTree().Root.GlobalCanvasTransform = new Transform2D(0f, new Vector2(0f, -(float)lift.Up));

    /// <summary>Where the field stands in the picture, without a lift.</summary>
    Rect2 FieldRect(object owner) =>
        oskView != null && owner is Ms2.Avm2.Flash.AsTextField tf ? oskView.FieldScreenRect(tf)
        : oskControl != null && IsInstanceValid(oskControl) ? oskControl.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, oskControl.Size) : default;

    /// <summary>The focused editable field (an AS3 input field or a native LineEdit/TextEdit), or null; sets
    /// <see cref="oskView"/>/<see cref="oskControl"/> for <see cref="ReadOskTarget"/> (the caller clears them).</summary>
    object ReadFocusOwner()
    {
        oskView = null;
        oskControl = null;
        if (As3View.FocusedInputField(out var view) is { } tf)
        {
            oskView = view;
            return tf;
        }
        if (FocusedTextControl() is { } ctrl)
        {
            if (NativeKeyboard && ctrl is LineEdit { Editable: false } or TextEdit { Editable: false }) return null;
            oskControl = ctrl;
            return ctrl;
        }
        return null;
    }

    /// <summary>
    /// Steam path only: a pad South press while Steam's keyboard is shown for the still-focused field sends its open link
    /// again (one link per press, <see cref="PadVirtualKeyboard.Reopen"/>). Returns whether it did, so the press is not
    /// also forwarded. The display server's own keyboard (android, web) reopens on a tap, and with no keyboard (None) South
    /// keeps its Enter.
    /// </summary>
    bool ReopenSteamKeyboard()
    {
        if (Osk != OskPath.Steam || !osk.Shown) return false;
        bool done = osk.Reopen(ReadFocusOwner(), readOskTarget);
        oskView = null;
        oskControl = null;
        return done;
    }

    PadVirtualKeyboard.Target ReadOskTarget()
    {
        if (oskView != null && oskView.Player?.Focus is Ms2.Avm2.Flash.AsTextField tf)
            return PadVirtualKeyboard.ForTextField(tf);
        if (oskControl is LineEdit le)
        {
            bool number = le.VirtualKeyboardType == LineEdit.VirtualKeyboardTypeEnum.Number || le.GetParent() is SpinBox { MinValue: >= 0, Step: >= 1 };
            return new PadVirtualKeyboard.Target(le, le.Text ?? "", le.Secret, false, le.MaxLength > 0 ? le.MaxLength : -1,
                le.HasSelection() ? le.GetSelectionFromColumn() : le.CaretColumn,
                le.HasSelection() ? le.GetSelectionToColumn() : -1, number, Url: le.VirtualKeyboardType == LineEdit.VirtualKeyboardTypeEnum.Url);
        }
        if (oskControl is TextEdit te)
            return new PadVirtualKeyboard.Target(te, te.Text ?? "", false, true, -1, -1, -1);
        return default;
    }

    void ShowVirtualKeyboard(PadVirtualKeyboard.Target target)
    {
        VirtualKeyboardShowCount++;
        if (Osk == OskPath.None) return;
        var rect = FieldRect(target.Owner);
        if (Osk == OskPath.Steam)
        {
            // the field in window pixels, so the floating keyboard can keep clear of it: the root's screen transform holds the
            // stretch of a content drawn at another size (scale and bars; res://tests/steam_osk.tscn with MS2_OSK_SCREEN)
            var r = GetViewport().GetScreenTransform() * rect;
            OpenSteamLink(OskPlatform.SteamOpenUrl((int)r.Position.X, (int)r.Position.Y, (int)r.Size.X, (int)r.Size.Y,
                OskPlatform.SteamMode(target)));
            return;
        }
        ask.Shown();
        shownLines = target.Multiline;
        SystemKeyboard.Show(target, rect);
    }
    bool shownLines;     // the keyboard is up for a field where Enter is a new line

    void HideVirtualKeyboard()
    {
        VirtualKeyboardHideCount++;
        if (Osk == OskPath.Steam) OpenSteamLink(OskPlatform.SteamCloseUrl);
        else if (Osk == OskPath.Native) SystemKeyboard.Hide();
    }

    /// <summary>Opens a steam:// keyboard link off the main thread, once per focus change (never per frame). The link
    /// carries no field text. With MS2_SHELL_OPEN_LOG set (test runs) the link is appended to that file instead.</summary>
    static void OpenSteamLink(string url)
    {
        GD.Print("osk: steam " + url);
        string log = TestHooks.Env(Hook.SHELL_OPEN_LOG);
        if (!string.IsNullOrEmpty(log)) { System.IO.File.AppendAllText(log, url + "\n"); return; }
        OskPlatform.LaunchDetached(url);
    }

    void LeaveFrontEnd()
    {
        activeInFrontEnd = false;
        ReleaseHeldClicks();
        if (cursorShown) ShowPadCursor(false);
        var shared = PadInput.Shared;
        if (shared.CursorMode || !PadPoll.Enabled) shared.Clear();
    }

    void ReleaseHeldClicks(bool keepHeldDirection = false)
    {
        bool confirmLeft = keepHeldDirection ? frontEnd.Pause() : frontEnd.Reset();
        var pad = PadInput.Shared;
        pad.LetGoClicks();
        bool left = confirmLeft, right = false;
        if (pad.TakeClickRelease(out bool pl, out bool pr)) { left |= pl; right |= pr; }
        if (!left && !right) return;
        var at = CursorPos();
        if (left) SendMouseButton(MouseButton.Left, false, at);
        if (right) SendMouseButton(MouseButton.Right, false, at);
    }

    void ReleasePadClicks(PadInput pad)
    {
        if (!pad.TakeClickRelease(out bool left, out bool right)) return;
        var at = CursorPos();
        if (left) SendMouseButton(MouseButton.Left, false, at);
        if (right) SendMouseButton(MouseButton.Right, false, at);
    }

    void ApplyCursor(in PadInput.CursorStep s)
    {
        if (s.Dx == 0 && s.Dy == 0 && !s.LeftDown && !s.LeftUp && !s.RightDown && !s.RightUp && s.Wheel == 0) return;
        var size = Headless ? (Vector2I)GetViewport().GetVisibleRect().Size : DisplayServer.WindowGetSize();
        var at = CursorPos();
        if (s.Dx != 0 || s.Dy != 0)
        {
            at = new Vector2I(Mathf.Clamp(at.X + s.Dx, 0, Mathf.Max(0, size.X - 1)), Mathf.Clamp(at.Y + s.Dy, 0, Mathf.Max(0, size.Y - 1)));
            if (Headless)
                Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            else
                Input.WarpMouse(at);
        }
        if (s.LeftDown || s.LeftUp) SendMouseButton(MouseButton.Left, s.LeftDown, at);
        if (s.RightDown || s.RightUp) SendMouseButton(MouseButton.Right, s.RightDown, at);
        if (s.Wheel != 0) SendWheel(s.Wheel, at);
    }

    void ApplyNavigation(Node scene, in FrontEndPad.Step s)
    {
        if (!s.Confirm && !s.Cancel && !s.TabNext && s.NavX == 0 && s.NavY == 0) return;

        // 1. Modal message box always has top priority (UIMessageBox::vfunc_13).
        if (MessageBoxLayer.Instance?.Drawn == true)
        {
            if (s.NavX < 0) SendKey(Key.Left);
            else if (s.NavX > 0) SendKey(Key.Right);
            if (s.NavY < 0) SendKey(Key.Up);
            else if (s.NavY > 0) SendKey(Key.Down);
            if (s.TabNext) SendKey(Key.Tab);
            if (s.Confirm) SendKey(Key.Enter);
            if (s.Cancel) SendKey(Key.Escape);
            return;
        }

        // 2. Front-end options dialog (launcher / login / character select).
        if ((scene is LauncherScene { Options.IsViewShown: true }) || (scene is LoginScene { Options.IsViewShown: true }) || (scene is CharacterListScene { Options.IsViewShown: true }))
        {
            if (s.Cancel) SendKey(Key.Escape);
            return;
        }

        // 3. Scene-specific front-end navigation.
        switch (scene)
        {
            case LauncherScene:
                if (s.NavX < 0) SendKey(Key.Left);
                else if (s.NavX > 0) SendKey(Key.Right);
                if (s.NavY < 0) SendKey(Key.Up);
                else if (s.NavY > 0) SendKey(Key.Down);
                if (s.Confirm) SendKey(Key.Enter);
                else if (s.Cancel) SendKey(Key.Escape);
                else if (s.TabNext) SendKey(Key.Tab);
                break;

            case LoginScene login:
                if (login.ServerListOpen)
                {
                    if (s.NavY != 0) login.ServerList.StepServer(s.NavY);
                    if (s.NavX != 0) login.ServerList.StepChannel(s.NavX);
                    if (s.Confirm) SendKey(Key.Enter);
                    else if (s.Cancel) login.ServerList.BackToLogin();
                }
                else
                {
                    if (s.Confirm) SendKey(Key.Enter);
                    else if (s.Cancel) SendKey(Key.Escape);
                    else if (s.TabNext || s.NavY != 0) SendKey(Key.Tab);
                }
                break;

            case CharacterListScene list:
                if (s.NavY != 0) list.PadStepRow(s.NavY);
                if (s.Confirm) SendKey(Key.Enter);
                else if (s.Cancel) SendKey(Key.Escape);
                break;

            case CharacterCreateScene create:
                if (create.GuideMovieShown)
                {
                    if (s.Confirm) SendKey(Key.Enter);
                    else if (s.Cancel) SendKey(Key.Escape);
                }
                else if (CharacterCreateScene.OnCreatePage)
                {
                    if (s.NavX != 0) create.PadStepCategory(s.NavX);
                    if (s.Confirm) SendKey(Key.Enter);
                    else if (s.Cancel) create.PadCancel();
                }
                else
                {
                    if (s.NavX != 0) create.PadStepJob(s.NavX);
                    else if (s.NavY != 0) create.PadStepJob(s.NavY);
                    if (s.Confirm) create.PadConfirm();
                    else if (s.Cancel) create.PadCancel();
                }
                break;
        }
    }

    Vector2I CursorPos() => Headless
        ? (Vector2I)GetViewport().GetMousePosition()
        : DisplayServer.MouseGetPosition() - DisplayServer.WindowGetPosition();

    void ShowPadCursor(bool on)
    {
        cursorShown = on;
        if (MouseCursorLayer.Cursor is not { } c) return;
        if (on) { c.ChangeType(PadCursorKind); c.Lock(); }
        else { c.Unlock(); c.ChangeType(MouseCursorController.Hand); }
    }

    static void SendKey(Key k)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = false });
    }

    static void SendMouseButton(MouseButton b, bool down, Vector2 at)
    {
        var mask = !down ? 0 : b == MouseButton.Left ? MouseButtonMask.Left : MouseButtonMask.Right;
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = down, Position = at, GlobalPosition = at, ButtonMask = mask });
    }

    static void SendWheel(int wheel, Vector2 at)
    {
        var b = wheel > 0 ? MouseButton.WheelUp : MouseButton.WheelDown;
        int count = Math.Abs(wheel);
        for (int i = 0; i < count; i++)
        {
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = true, Factor = 1f, Position = at, GlobalPosition = at });
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = b, Pressed = false, Factor = 1f, Position = at, GlobalPosition = at });
        }
    }
}
