using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Pad;
using Ms2Godot.Movement;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: the windows drawn by the engine used with the pad alone (<see cref="PadFocus"/>). A window that
/// opens while the pad is the device in use gets the focus; the mouse, a finger or a key hides the mark and gives the buttons back to
/// the field, the pad's next press only brings it back. While it shows, the d-pad, the shoulders and triggers, the four face buttons, the
/// right stick's press and its up and down belong to the window (<see cref="PadInput.WindowFocus"/>); the left stick walks on. The
/// movies' windows stay with the cursor mode, which also rests the focus.
/// </summary>
public partial class HudScene
{
    readonly PadFocus padFocus = new();
    PadFocusView padFocusView;
    CanvasLayer padFocusLayer;
    // the windows that can have the focus now, and those of the frame before
    readonly List<IPadWindow> padWindows = new(), padWindowsBefore = new();
    IPadWindow padFocusReturn;      // the window a question took the focus from
    MovieDialog padFocusMovie;      // the dialog of the focused window
    bool padInUse, padFocusResting;
    Vector2I padFocusMouse;
    Func<string, Texture2D> padFocusImage;

    /// <summary>The device of the keys the pad's buttons send (<see cref="SendPadKey"/>): they are no use of the keyboard.</summary>
    const int PadKeyDevice = 0x70616400;

    /// <summary>The focus of the pad, for the checks.</summary>
    internal PadFocus PadWindowFocus => padFocus;

    /// <summary>Which device is in use, from every event the scene gets.</summary>
    void PadFocusInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventJoypadButton { Pressed: true }: padInUse = true; return;
            case InputEventJoypadMotion m: if (Mathf.Abs(m.AxisValue) >= PadInput.DeadZone) padInUse = true; return;
            case InputEventMouseMotion m: if (m.Relative == Vector2.Zero) return; break;
            case InputEventKey k: if (!k.Pressed || k.Device == PadKeyDevice) return; break;
            case InputEventMouseButton or InputEventScreenTouch or InputEventScreenDrag: break;
            default: return;
        }
        padInUse = false;
        HidePadFocus();
    }

    void HidePadFocus()
    {
        padFocusResting = false;
        if (!padFocus.Shown) return;
        padFocus.Hide();
        PadInput.Shared.WindowFocus = false;
        SyncPadFocusView();
    }

    /// <summary>The focus may be used: no mode in which the pad's buttons are another thing's, and the windows are seen.</summary>
    bool PadFocusAllowed(PadInput pad) =>
        pad.Present && hudModel?.Keys != null && pad.AppActive && MoveInput.IsAppActive && !pad.CursorMode && !padRadial.IsOpen
        && !Ms2.Ui.InputBlock.PhotoModeActive && !Ms2.Ui.InputBlock.SceneHeld && !GamePadMenuShown && !PadKeyCaptured
        && ScreenReaderLayer.Instance is not { Engaged: true } && !MovieLayerHost.Layers.HudHidden
        && MovieLayerHost.Layers.CurrentSubScene != SubSceneId.UiHidden
        && MessageBoxLayer.Instance is not { Drawn: true, Controller.DrawnNative: false };

    /// <summary>One frame of the focus, before the pressed keys go out: what the window takes reaches nothing else.</summary>
    void TickPadFocus(PadInput pad, double delta)
    {
        if (!pad.Present && padFocus.Window == null) return;
        if (!PadFocusAllowed(pad))
        {
            if (padFocus.Shown) { HidePadFocus(); padFocusResting = true; }
            pad.WindowFocus = false;
            if (!pad.Present) { padFocus.Leave(); padWindows.Clear(); }
            return;
        }
        // the mouse over a box does not come through the scene
        var mouse = DisplayServer.MouseGetPosition();
        if (mouse != padFocusMouse)
        {
            padFocusMouse = mouse;
            if (padFocus.Shown) { padInUse = false; HidePadFocus(); }
        }
        bool pressed = PadFocusPressed(pad);
        padInUse |= pressed;
        FindPadWindows(pressed);
        if (padFocusResting) { padFocusResting = false; padFocus.Show(); }

        bool next = pad.WasKeyPressed(GamePadKeys.RightStick);
        if (padFocus.Window == null || !padFocus.Shown)
        {
            // a press only brings the mark back, or with the button for the next window into the first one
            if (padFocus.Window != null && pressed) padFocus.Show();
            else if (next && padWindows.Count > 0) padFocus.Enter(padWindows[0]);
            pad.WindowFocus = padFocus.Shown;
            SyncPadFocusView();
            return;
        }
        pad.WindowFocus = true;
        if (next && !padFocus.Window.TakesAll) NextPadWindow();
        if (padFocus.Window != null)
        {
            PadFocusButtons(pad);
            padFocus.Tick(PadAxis(pad, GamePadKeys.DpadLeft, GamePadKeys.DpadRight), PadAxis(pad, GamePadKeys.DpadUp, GamePadKeys.DpadDown),
                PadAxis(pad, PadInput.RightStickUp, PadInput.RightStickDown), delta);
        }
        pad.WindowFocus = padFocus.Shown;
        SyncPadFocusView();
    }

    static int PadAxis(PadInput pad, int less, int more) => (pad.IsKeyDown(more) ? 1 : 0) - (pad.IsKeyDown(less) ? 1 : 0);

    static bool PadFocusPressed(PadInput pad)
    {
        for (int key = GamePadKeys.DpadUp; key <= GamePadKeys.East; key++) if (pad.WasKeyPressed(key)) return true;
        return pad.WasKeyPressed(GamePadKeys.RightStick);
    }

    /// <summary>The open windows in the order they came, and which of them the focus goes to by itself.</summary>
    void FindPadWindows(bool pressed)
    {
        padWindowsBefore.Clear();
        padWindowsBefore.AddRange(padWindows);
        padWindows.Clear();
        IPadWindow opened = null, question = null;
        var all = MovieDialog.Natives;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].PadWindow is not IPadWindow { TakesPad: true } w || !MovieDialog.IsViewShown(all[i])) continue;
            padWindows.Add(w);
            if (w.TakesAll) question = w;
            else if (w.EntersByItself && !padWindowsBefore.Contains(w)) opened = w;
        }
        var now = padFocus.Window;
        if (question != null)
        {
            if (now == question) return;
            if (now != null) padFocusReturn = now;
            else if (opened != null) padFocusReturn = opened;
            // a press that came before the mark shows only brings it, so it never answers
            padFocus.Enter(question, padInUse && !pressed);
        }
        else if (opened != null && padInUse) { padFocusReturn = padFocusRound = null; padFocus.Enter(opened); }
        else if (now != null && !padWindows.Contains(now))
        {
            var to = padFocusReturn != null && padWindows.Contains(padFocusReturn) ? padFocusReturn : now.TakesAll ? null : LastPadWindow();
            padFocusReturn = null;
            padFocus.Enter(to, padFocus.Shown);
        }
    }

    IPadWindow LastPadWindow()
    {
        for (int i = padWindows.Count - 1; i >= 0; i--) if (padWindows[i].EntersByItself) return padWindows[i];
        return null;
    }

    // the window the way through the open ones began in
    IPadWindow padFocusRound;

    /// <summary>The next open window; once round none has the focus, and the buttons are the field's with the windows open.</summary>
    void NextPadWindow()
    {
        var now = padFocus.Window;
        if (padFocusRound == null || !padWindows.Contains(padFocusRound)) padFocusRound = now;
        var next = padWindows[(padWindows.IndexOf(now) + 1) % padWindows.Count];
        var round = padFocusRound;
        padFocus.Enter(next == round ? null : next);
        if (next == round) padFocusRound = null;
    }

    void PadFocusButtons(PadInput pad)
    {
        var keys = hudModel.Keys;
        int kind = PadPoll.Kind;
        int cancel = PadCancelKey(keys), confirm = PadConfirmKey(kind, cancel), menu = GamePadKeys.KeyOfButton(3, kind), lift = GamePadKeys.KeyOfButton(2, kind);
        if (pad.WasKeyPressed(confirm)) padFocus.Act(PadAct.Confirm);
        else if (pad.WasKeyPressed(cancel)) PadFocusCancel(keys);
        else if (pad.WasKeyPressed(menu)) padFocus.Act(PadAct.Menu);
        else if (pad.WasKeyPressed(lift))
        {
            // in a question this button is the original's Enter (UIMessageBox::vfunc_13)
            if (padFocus.Window.TakesAll) MessageBoxLayer.Instance?.PadAction(keys.GetKeyAction(lift));
            else padFocus.Act(PadAct.Lift);
        }
        else if (pad.WasKeyPressed(GamePadKeys.L1)) padFocus.Act(PadAct.TabBefore);
        else if (pad.WasKeyPressed(GamePadKeys.R1)) padFocus.Act(PadAct.TabAfter);
        else if (pad.WasKeyPressed(GamePadKeys.L2)) padFocus.Act(PadAct.CategoryBefore);
        else if (pad.WasKeyPressed(GamePadKeys.R2)) padFocus.Act(PadAct.CategoryAfter);
    }

    /// <summary>The face button bound to the cancel action (<see cref="CancelAction"/>), else the right one.</summary>
    static int PadCancelKey(KeyTable keys) =>
        keys.FindKeyByActionAndPriority(CancelAction, 2) is >= GamePadKeys.North and <= GamePadKeys.East and var key ? key : GamePadKeys.KeyOfButton(1, PadPoll.Kind);
    /// <summary>The lower face button, or the right one for a player whose lower one cancels.</summary>
    static int PadConfirmKey(int kind, int cancel) =>
        GamePadKeys.KeyOfButton(0, kind) is var south && south != cancel ? south : GamePadKeys.KeyOfButton(1, kind);

    // what is inside the window closes first; then the window, as the original's cancel closes it
    void PadFocusCancel(KeyTable keys)
    {
        if (padFocus.Act(PadAct.Cancel)) return;
        if (padFocus.Window.TakesAll) MessageBoxLayer.Instance?.PadAction(CancelAction);
        else SendPadKey(Key.Escape);
    }

    void ExitPadFocus()
    {
        padFocus.Leave();
        padWindows.Clear();
        padFocusReturn = padFocusRound = null;
        padFocusResting = false;
        PadInput.Shared.WindowFocus = false;
        SyncPadFocusView();
    }

    // ---- what is seen of it

    void SyncPadFocusView()
    {
        if (!padFocus.Shown) { padFocusView?.Off(); return; }
        if (padFocusMovie?.PadWindow != padFocus.Window)
        {
            padFocusMovie = null;
            foreach (var m in MovieDialog.Natives) if (m.PadWindow == padFocus.Window) padFocusMovie = m;
        }
        if (padFocusMovie is not { PadWindow: { } window } || !IsInstanceValid(padFocusMovie)) { padFocusView?.Off(); return; }
        if (padFocusView == null || !IsInstanceValid(padFocusView))
        {
            padFocusLayer = new CanvasLayer { Name = "PadFocusLayer", Layer = UiCanvasOrder.PadFocus };
            AddChild(padFocusLayer);
            padFocusView = new PadFocusView(padFocus, assets, PadGlyphOf);
            padFocusLayer.AddChild(padFocusView);
        }
        var place = padFocusMovie.View.GetGlobalTransformWithCanvas();
        padFocusView.Sync(place * OnStage(window.PanelOnStage),
            padFocus.On && ((IPadWindow)window).MarkOf(padFocus.At) is var at ? place * OnStage(window.OnStage(at.X, at.Y, at.Width, at.Height)) : default, padWindows.Count, padFocusImage ??= path => padFocusMovie.View.ResolveImage(path));
    }

    static Rect2 OnStage((double X, double Y, double Width, double Height) r) => new((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    /// <summary>The pictures of the buttons a label stands for: one, or the pair of a side each.</summary>
    (string, string) PadGlyphOf(PadSign sign)
    {
        var keys = hudModel.Keys;
        int kind = PadPoll.Kind, cancel = PadCancelKey(keys);
        return sign switch
        {
            PadSign.Confirm => (keys.PadGlyph(PadConfirmKey(kind, cancel)), null),
            PadSign.Adjust => (keys.PadGlyph(GamePadKeys.DpadLeft), keys.PadGlyph(GamePadKeys.DpadRight)),
            PadSign.Cancel => (keys.PadGlyph(cancel), null),
            PadSign.Menu => (keys.PadGlyph(GamePadKeys.KeyOfButton(3, kind)), null),
            PadSign.Lift => (keys.PadGlyph(GamePadKeys.KeyOfButton(2, kind)), null),
            PadSign.Tabs => (keys.PadGlyph(GamePadKeys.L1), keys.PadGlyph(GamePadKeys.R1)),
            PadSign.Categories => (keys.PadGlyph(GamePadKeys.L2), keys.PadGlyph(GamePadKeys.R2)),
            _ => (keys.PadGlyph(GamePadKeys.RightStick), null),
        };
    }

    /// <summary>The quick slots a window's list offers for its item or skill, as a drop on them.</summary>
    void PadQuickSlots(NativeWindowHost window, IDragSlotOwner c)
    {
        if (playerInfo is not { } keys) return;
        window.QuickSlots = MainPlayerInfoController.SlotCount;
        window.QuickFree = i => !keys.IsFixedOrBound(i);
        window.QuickName = keys.SlotDisplayName;
        window.PutQuick = (quick, slot) =>
            keys.SlotDroppedOn(FormattableString.Invariant($"{MainPlayerInfoController.SlotBag}.{quick}"), slot, c);
    }
}
