using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The client's software cursor, GFxMovieMouseCursor (movie 6, CommonMouseCursor.gfx, gfxmanager.cpp:91, 521), which
/// GFxManager loads once for the run after the tooltip movie (Initialize :137, LoadMouseCursorMovie :1151). Its cursor clip
/// follows the stage's mouse over everything else. Here it is a node under the tree's root that outlives scene changes, as
/// <see cref="TooltipLayer"/>, drawn above every other layer. It takes no keys or clicks (the clip is
/// InteractiveObjectEx.setHitTestDisable), and the mouse position reaches it (vfunc_14 WM_MOUSEMOVE).
/// ASMouseCursor::SetCursorMode (asmousecursor.cpp:53-79): while the window is active (vfunc_19, mode 1) the system cursor
/// is hidden and the clip draws it; when inactive (vfunc_20, mode 2) the system cursor shows and the clip hides. The system
/// cursor is hidden only once the clip is known, so a movie that fails to load never leaves the window without a cursor.
/// A Godot window shown over the game (a file dialog where the platform has no native one, an option list) takes mode 2 too
/// (<see cref="PopupShown"/>).
/// With the keyboard control type the cursor also hides after a few seconds without the mouse (<see cref="CursorIdleHide"/>).
/// </summary>
public partial class MouseCursorLayer : CanvasLayer
{
    static MouseCursorLayer instance;

    MouseCursorController controller;
    MovieDialog movie;
    As3View view;
    UiAssets assets;
    /// <summary>The system cursor option's drawing while it runs (<see cref="SystemCursor"/>), then null.</summary>
    SystemCursor drawing;
    /// <summary>The drawn shapes by cursor type, their hotspots and the screen scale they were drawn at (null before).</summary>
    Image[] shapes;
    Vector2[] hotspots;
    float shapesScale, shapesCursorScale = 1f;
    /// <summary>The OS cursor's shape now (-1: the OS arrow), the controller's revision last read, and whether the movie's
    /// talk art is hidden.</summary>
    int customType = -1, seenRevision = int.MinValue;
    bool artHidden;
    Viewport sizeSource;
    bool active = true;
    /// <summary>The Godot windows in the tree (each one's visibility moves the cursor mode), with each one's TreeExiting
    /// handler.</summary>
    readonly Dictionary<Window, Action> windows = new();
    /// <summary>The idle hide (<see cref="CursorIdleHide"/>): the cursor is hidden for lack of mouse input, the time of the last
    /// mouse input and its position, and the check's timer.</summary>
    bool idleHidden;
    /// <summary>The player uses a finger: a phone has no cursor, and the drawn hand would stay where the finger left. The next move
    /// or button of a real mouse, or of the pad's cursor, shows it again.</summary>
    bool fingerUsed = TouchDisplay.Device;
    ulong lastMouseMs;
    Vector2 lastMousePos = new(float.NaN, float.NaN);
    Godot.Timer idleTimer;
    /// <summary>Set while a field is played: asks whether a dialog, popup menu or message box is open (the mouse is needed
    /// there). Null on every other screen (login, server, character), where the cursor never hides.</summary>
    static Func<bool> uiOpenWhilePlaying;
    /// <summary>Seconds without the mouse before the cursor hides (<see cref="CursorIdleHide.IdleSeconds"/>; a check shortens it).</summary>
    public static double IdleSeconds = CursorIdleHide.IdleSeconds;

    public static MouseCursorLayer Instance => instance;
    /// <summary>The cursor is hidden for lack of mouse input (<see cref="CursorIdleHide"/>).</summary>
    public bool IdleHidden => idleHidden;

    /// <summary>The HUD that set <paramref name="uiOpen"/> leaves: the idle hide ends unless another HUD has set its own.</summary>
    public static void ClearPlaying(Func<bool> uiOpen)
    {
        if (uiOpenWhilePlaying == uiOpen) SetPlaying(null);
    }

    /// <summary>The HUD tells the layer a field is being played (<paramref name="uiOpen"/> answers whether a dialog, popup menu
    /// or message box is open) or, with null, that it is not: the idle hide runs only in play, and a hidden cursor comes back
    /// at once.</summary>
    public static void SetPlaying(Func<bool> uiOpen)
    {
        uiOpenWhilePlaying = uiOpen;
        if (instance != null && IsInstanceValid(instance)) instance.ShowAgain();   // leaving: shown again; entering: the idle time starts
    }
    public MouseCursorController Controller => controller;
    /// <summary>The cursor movie (for checks).</summary>
    public MovieDialog Movie => movie;
    /// <summary>The layer's movie while it is made (the HUD restores it with its own, <see cref="HudScene.AddRootLayers"/>).</summary>
    public static MovieDialog LayerMovie => instance != null && IsInstanceValid(instance) ? instance.movie : null;

    /// <summary>The cursor movie's controller once its cursor clip is known, else null.</summary>
    public static MouseCursorController Cursor =>
        instance != null && IsInstanceValid(instance) && instance.controller is { Ready: true } c ? c : null;

    /// <summary>The layer, made under the tree's root the first time it is asked for (null without client data).</summary>
    public static MouseCursorLayer Ensure(Node any)
    {
        if (instance != null && IsInstanceValid(instance)) return instance;
        var dataDir = Settings.DataDir;
        if (string.IsNullOrEmpty(dataDir)) return null;
        instance = new MouseCursorLayer { Name = "MouseCursorLayer", Layer = UiCanvasOrder.MouseCursor, ProcessMode = ProcessModeEnum.Always };
        instance.Build(UiAssets.Shared(PackSet.Shared(dataDir)), any.GetTree().Root);
        any.GetTree().Root.CallDeferred(Node.MethodName.AddChild, instance);
        return instance;
    }

    void Build(UiAssets assets, Window root)
    {
        UiCode.Load(Settings.DataDir);
        this.assets = assets;
        controller = new MouseCursorController { Scale = CursorSizeOptions.Factor(Settings.CursorSize) };
        controller.CursorReady += ApplySystemCursor;
        movie = new MovieDialog(assets, controller, StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language))), root.Size) { OwnMovie = true };
        movie.LaidOut += MovieLaidOut;
        view = movie.View;
        view?.SetProcessUnhandledInput(false);      // no keys or clicks
        AddChild(movie);
        ApplyMode();        // the clip can get known while the movie is made, before there is a movie to hide
        UiHost.MouseCursor = controller;
    }

    // Godot re-enables _UnhandledInput on C# nodes when they finish _Ready; disable it here after view is ready.
    public override void _Ready()
    {
        view?.SetProcessUnhandledInput(false);
        SetProcess(false);
    }

    public override void _EnterTree()
    {
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        UiScale.Changed += Relayout;
        GetTree().NodeAdded += NodeAdded;
        MovieLayerHost.Layers.MoviesHiddenChanged += MoviesHiddenChanged;
        foreach (var n in GetTree().Root.FindChildren("*", nameof(Window), true, false)) TrackWindow(n);
        idleTimer = new Godot.Timer { OneShot = true, Autostart = true, WaitTime = IdleSeconds };
        idleTimer.Timeout += IdleCheck;
        AddChild(idleTimer);
        lastMouseMs = Time.GetTicksMsec();
        Relayout();
    }

    /// <summary>
    /// GFxManager::HandleWindowMessage (gfxmanager.cpp:942-956) hands every window message to the movies from the last loaded
    /// one back, and the cursor movie, the last, answers WM_MOUSEMOVE first (GFxMovieMouseCursor::vfunc_14 @0x1422f2bd0); the
    /// stop after a taken message (FUN_1422be3a0) applies only to movie 2. Input goes through the root's children from the
    /// last back, so the layer stays the root's last child: a scene added later, or the message box layer (which takes the
    /// mouse inside a shown box and stops it), would otherwise see the motion first and the cursor would freeze under a box.
    /// </summary>
    void KeepLast(Node n)
    {
        if (n.GetParent() == GetParent() && n != this) CallDeferred(MethodName.MoveLast);
    }

    /// <summary>The tree's one hook: a node entering the tree (<see cref="KeepLast"/>, <see cref="TrackWindow"/>). Nothing is
    /// hooked on the tree's NodeRemoved: handing every leaving node to C# made a wrapper for each native one (an effect's
    /// meshes) and compiled its class's wrapper constructor in the middle of play; a window's own TreeExiting drops it.</summary>
    void NodeAdded(Node n)
    {
        KeepLast(n);
        TrackWindow(n);
    }

    /// <summary>Moves the layer after every other child of the root (the message box layer calls this after it moves itself).</summary>
    public void MoveLast()
    {
        if (GetParent() is { } p && GetIndex() != p.GetChildCount() - 1) p.MoveChild(this, -1);
    }

    public override void _ExitTree()
    {
        if (sizeSource != null) { sizeSource.SizeChanged -= Relayout; sizeSource = null; }
        UiScale.Changed -= Relayout;
        GetTree().NodeAdded -= NodeAdded;
        MovieLayerHost.Layers.MoviesHiddenChanged -= MoviesHiddenChanged;
        foreach (var (w, exiting) in windows)
            if (IsInstanceValid(w)) { w.VisibilityChanged -= ApplyMode; w.TreeExiting -= exiting; }
        windows.Clear();
        if (UiHost.MouseCursor == controller) UiHost.MouseCursor = null;
        if (instance == this) instance = null;
        idleHidden = false;
        SetCustom(-1);
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    /// <summary>GFxManager::ResizeMovies covers this movie as the tooltip's (<see cref="TooltipLayer"/>): under the HUD the
    /// HUD's resize restores it with its own movies, after a window resize or a UI scale change; in another scene the layer
    /// restores it alone, on either.</summary>
    void Relayout()
    {
        if (movie == null || MovieDialog.SceneResizes) return;
        MovieDialog.Restore(new[] { movie }, GetViewport().GetVisibleRect().Size);
    }

    /// <summary>The cursor movie was restored (by the layer or the HUD): with the system cursor option, its shapes are drawn
    /// again when the screen scale changed (<see cref="ApplySystemCursor"/>). The clip stands in stage units, so a mouse at
    /// rest is taken again at the new scale: the clip stays under it and does not wait for the next motion.</summary>
    void MovieLaidOut()
    {
        TakeMouse(lastMousePos);
        if (Settings.SystemCursor) ApplySystemCursor();
    }

    /// <summary>vfunc_19 / vfunc_20: the window became active (mode 1) or inactive (mode 2), by the application's focus or
    /// the window's own. Losing it, or the mouse leaving the window, ends the last hover check's pick
    /// (<see cref="MouseLeft"/>).</summary>
    public override void _Notification(int what)
    {
        if (what is (int)NotificationApplicationFocusIn or (int)NotificationWMWindowFocusIn) { active = true; ShowAgain(); }
        else if (what is (int)NotificationApplicationFocusOut or (int)NotificationWMWindowFocusOut) { active = false; MouseLeft(); ShowAgain(); }
        else if (what == NotificationWMMouseExit) MouseLeft();
    }

    /// <summary>The mouse is no longer over the game: no pick under it, so a release does not keep the interact cursor
    /// (<see cref="MouseCursorController.KeepOnRelease"/>).</summary>
    public static void MouseLeft()
    {
        if (Cursor is { } c) c.HoverKind = 0;
    }

    /// <summary>A Godot window (Window and its kinds: FileDialog, PopupMenu, a tooltip panel) entering the tree: its showing
    /// and hiding apply the cursor mode again, and it is dropped as it leaves (its TreeExiting).</summary>
    void TrackWindow(Node n)
    {
        if (n is not Window w || w == GetTree().Root || windows.ContainsKey(w)) return;
        Action exiting = null;
        exiting = () => UntrackWindow(w, exiting);
        windows.Add(w, exiting);
        w.VisibilityChanged += ApplyMode;
        w.TreeExiting += exiting;
    }

    /// <summary>A tracked window leaving the tree: both its handlers come off here, once. When the layer leaves first,
    /// <see cref="_ExitTree"/> takes them off every window instead and empties the list, so nothing is unhooked twice (Godot's
    /// "disconnect a nonexistent connection" on quit).</summary>
    void UntrackWindow(Window w, Action exiting)
    {
        if (!windows.Remove(w)) return;
        w.VisibilityChanged -= ApplyMode;
        w.TreeExiting -= exiting;
        ApplyMode();
    }

    /// <summary>
    /// Whether a Godot window is shown. The root draws an embedded window on its sub-window canvas (layer 1024), above this
    /// layer (100), and a window of its own is another OS window: either way the clip would be under it or outside it, with the
    /// system cursor hidden (GitHub issue #125: the image upload's file dialog had no cursor). The client's only windows of
    /// this kind are the OS's modal dialogs (CFileDialog::DoModal, the upload's open file), under which its own window is
    /// inactive (vfunc_20, mode 2): the system cursor shows while one is up.
    /// </summary>
    public bool PopupShown
    {
        get
        {
            foreach (var w in windows.Keys) if (IsInstanceValid(w) && w.Visible) return true;
            return false;
        }
    }

    /// <summary>SetCursorMode: mode 1 hides the system cursor and shows the clip; mode 2 the other way round. Before the clip is
    /// known, and while a Godot window is shown (<see cref="PopupShown"/>), the system cursor stays.</summary>
    /// <summary>The hide-UI key hid or showed every movie (<see cref="MovieLayers.MoviesHiddenChanged"/>): the cursor movie's
    /// GFxMovieMouseCursor::vfunc_5 (gfxmoviemousecursor.cpp:128-135).</summary>
    void MoviesHiddenChanged(bool hidden) => ApplyMode();

    bool padMarks;

    /// <summary>The pad's mark is in a window (<see cref="PadFocusView"/>): the resting mouse's picture beside it would point at another
    /// place. The mouse takes the mark away when it moves, and has its picture again.</summary>
    public static void PadMarks(bool on)
    {
        if (instance == null || !IsInstanceValid(instance) || instance.padMarks == on) return;
        instance.padMarks = on;
        instance.ApplyMode();
    }

    void ApplyMode()
    {
        bool ready = controller is { Ready: true };
        bool system = Settings.SystemCursor && shapes != null && ready;
        int type = system ? controller.GetCursorType() : -1;
        if (system && (type < 0 || type >= shapes.Length || shapes[type] == null)) system = false;   // a type with no art: the movie
        if (system) seenRevision = controller.Revision;
        var m = SystemCursorShapes.Mode(active, ready, PopupShown, system, type, MovieLayerHost.Layers.MoviesHidden, idleHidden || fingerUsed || padMarks);
        if (movie != null) movie.Visible = m.Movie;
        var mode = m.HideOs ? Input.MouseModeEnum.Hidden : Input.MouseModeEnum.Visible;
        if (Input.MouseMode != mode) Input.MouseMode = mode;
        HideTalkArt(system && m.Movie);
        SetCustom(m.Custom ? type : -1);
        SetProcess(Settings.SystemCursor && shapes != null);
    }

    /// <summary>
    /// The idle hide's timer (<see cref="CursorIdleHide"/>): a shown cursor hides once <see cref="IdleSeconds"/> have passed
    /// since the last mouse input while <see cref="HideAllowed"/>. The cursor is shown at once on mouse use (a motion, button
    /// or wheel, <see cref="_Input"/>) and when the window changes focus or the HUD leaves; it is re-shown within
    /// <see cref="CursorIdleHide.RecheckSeconds"/> (this check polls while it is hidden) when a dialog, popup menu, message
    /// box or window opens, a mouse button goes down, the control type switches to mouse + keyboard or the pad cursor appears.
    /// While the rule does not hold in play the idle time restarts at each poll, so it counts from the end of the block (a
    /// closed dialog does not hide the cursor at once). Hiding moves nothing: the stage mouse, the hover pick and the tooltip
    /// follow the motion as before, only the drawing is off. One check per timer fire, no allocation.
    /// </summary>
    void IdleCheck()
    {
        bool allowed = HideAllowed(), was = idleHidden;
        if (!allowed) { idleHidden = false; lastMouseMs = Time.GetTicksMsec(); }
        double next = CursorIdleHide.NextCheck(idleHidden, allowed, (double)(Time.GetTicksMsec() - lastMouseMs), IdleSeconds, out bool hide);
        if (hide) idleHidden = true;
        if (idleHidden != was) ApplyMode();
        // outside play (login, server, character) nothing ends a block soon: look again at the idle time's pace
        idleTimer.Start(uiOpenWhilePlaying == null ? IdleSeconds : System.Math.Min(next, IdleSeconds));
    }

    bool HideAllowed() => uiOpenWhilePlaying != null && CursorIdleHide.Allowed(GameOptions.MouseControl.Value, active, true,
        uiOpenWhilePlaying(), PopupShown, Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right)
        || Input.IsMouseButtonPressed(MouseButton.Middle), PadInput.Shared.CursorMode);

    /// <summary>The mouse was used (or the window changed): the idle time starts again, and a hidden cursor is drawn at the
    /// stage mouse's place, which it followed all along.</summary>
    void ShowAgain()
    {
        lastMouseMs = Time.GetTicksMsec();
        idleHidden = false;
        ApplyMode();
    }

    /// <summary>
    /// The system cursor option (<see cref="Settings.SystemCursor"/>) switched, or the cursor clip became known: on, the
    /// shapes are drawn (again when the screen scale changed since, <see cref="SystemCursor"/>) and the mode applies once they
    /// are; off, the drawn cursor comes back.
    /// </summary>
    public void ApplySystemCursor()
    {
        if (!Settings.SystemCursor || controller is not { Ready: true } || view == null)
        {
            DropDrawing();
            shapes = null;
            ApplyMode();
            return;
        }
        float scale = ScreenScale();
        if (drawing == null && (shapes == null || !Mathf.IsEqualApprox(shapesScale, scale) || shapesCursorScale != controller.Scale) && IsInsideTree())
        {
            drawing = new SystemCursor(assets, GetViewport().GetVisibleRect().Size, scale, controller.Scale);
            drawing.Finished += ShapesDrawn;
            AddChild(drawing);
        }
        ApplyMode();
    }

    /// <summary>The cursor size option changed (<see cref="Settings.CursorSize"/>): the clip takes the new scale at once, and
    /// with the system cursor option the shapes are drawn again at it.</summary>
    public void ApplyCursorSize()
    {
        if (controller == null) return;
        controller.Scale = CursorSizeOptions.Factor(Settings.CursorSize);
        if (Settings.SystemCursor) ApplySystemCursor();
    }

    /// <summary>The clip scale the system cursor's shapes were drawn at (for checks).</summary>
    public float ShapesCursorScale => shapesCursorScale;

    /// <summary>The scale from stage units to screen pixels the shown cursor movie has (the window's stretch included).</summary>
    /// The window's content stretch is in its final transform (GetScreenTransform leaves it out: a 1920x1080 window over the
    /// 1280x720 base drew the shapes at two thirds of the shown cursor's size).
    float ScreenScale() => view.IsInsideTree() ? (view.GetViewport().GetFinalTransform() * view.GetGlobalTransformWithCanvas()).Scale.X : view.StageScale;

    void ShapesDrawn()
    {
        if (drawing is not { Done: true } d) return;
        shapes = d.Shapes;
        hotspots = d.Hotspots;
        shapesScale = d.ScreenScale;
        shapesCursorScale = d.CursorScale;
        DropDrawing();
        customType = -2;            // the images changed: set again
        ApplyMode();
        if (!Mathf.IsEqualApprox(shapesScale, ScreenScale()) || shapesCursorScale != controller.Scale) ApplySystemCursor();   // resized while it drew
    }

    void DropDrawing()
    {
        if (drawing == null) return;
        drawing.Finished -= ShapesDrawn;
        drawing.QueueFree();
        drawing = null;
    }

    /// <summary>The system cursor's shape follows the cursor type: the controller's revision tells when one of its calls came
    /// (<see cref="MouseCursorController.Revision"/>), and only then is the clip asked (no call per frame otherwise).</summary>
    public override void _Process(double delta)
    {
        if (controller == null || controller.Revision == seenRevision) return;
        seenRevision = controller.Revision;
        if (!Mathf.IsEqualApprox(shapesScale, ScreenScale())) ApplySystemCursor();
        else ApplyMode();
    }

    /// <summary>The OS cursor shows the drawn shape of <paramref name="type"/> (-1: the OS arrow).</summary>
    void SetCustom(int type)
    {
        if (type == customType) return;
        customType = type;
        if (type < 0 || shapes == null) Input.SetCustomMouseCursor(null);
        else Input.SetCustomMouseCursor(shapes[type], Input.CursorShape.Arrow, hotspots[type]);
    }

    /// <summary>With the system cursor on, talk and interact keep the movie for the hint beside the cursor (m_talk's bg and
    /// textField), and m_talk's art, which the OS cursor draws, is hidden; shown again otherwise.</summary>
    void HideTalkArt(bool hide)
    {
        if (!hide && !artHidden) return;
        artHidden = hide;
        if (movie?.Player?.Stage is not { } stage || Find(stage, "m_talk") is not Ms2.Avm2.Flash.AsContainer talk) return;
        for (int i = 0; i < talk.numChildren; i++)
        {
            var c = talk.getChildAt(i);
            if (System.Array.IndexOf(SystemCursor.HintParts, c.name) < 0 && c.visible == hide) c.visible = !hide;
        }
    }

    /// <summary>The first display object named <paramref name="name"/> under <paramref name="o"/>, depth first.</summary>
    public static Ms2.Avm2.Flash.AsDisplayObject Find(Ms2.Avm2.Flash.AsDisplayObject o, string name)
    {
        if (o.name == name) return o;
        if (o is Ms2.Avm2.Flash.AsContainer dc)
            for (int i = 0; i < dc.numChildren; i++)
                if (Find(dc.getChildAt(i), name) is { } f) return f;
        return null;
    }

    /// <summary>The system cursor's shapes (for checks): null before they are drawn or with the option off.</summary>
    public Image[] Shapes => shapes;
    /// <summary>Each shape's hotspot (for checks).</summary>
    public Vector2[] Hotspots => hotspots;
    /// <summary>The cursor type the OS cursor shows now (-1: the OS arrow), for checks.</summary>
    public int CustomType => customType;
    /// <summary>The system cursor's drawing is running.</summary>
    public bool Drawing => drawing != null;
    /// <summary>The screen scale the shapes were drawn at, and the shown cursor movie's now (for checks).</summary>
    public float ShapesScale => shapesScale;
    public float ShownScale => ScreenScale();

    /// <summary>vfunc_14 WM_MOUSEMOVE: the mouse in stage units; the event goes on to the rest of the UI. A left press and release
    /// play the cursor's down and up (main.gfx's DelegateMouseCursor, <see cref="MouseCursorController.MouseDown"/>), on a dialog
    /// or on the field alike; the event goes on too.</summary>
    public override void _Input(InputEvent e)
    {
        // the engine sends a mouse for the first finger too, before the touch itself
        if (e is InputEventScreenTouch or InputEventScreenDrag) UseFinger(true);
        else if (fingerUsed && e is InputEventMouse && e.Device != InputEvent.DeviceIdEmulation) UseFinger(false);
        // idle hide: a motion to a new place, any button or the wheel is the mouse in use (pad and key events are not)
        if (e is InputEventMouseButton || (e is InputEventMouseMotion m0 && m0.Position != lastMousePos))
        {
            if (e is InputEventMouseMotion m1) lastMousePos = m1.Position;
            lastMouseMs = Time.GetTicksMsec();
            if (idleHidden) ShowAgain();
        }
        if (view == null || !view.IsInsideTree()) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            if (mb.Pressed) controller.MouseDown(); else controller.MouseUp();
            return;
        }
        if (e is not InputEventMouseMotion mm) return;
        TakeMouse(mm.Position);
    }

    void UseFinger(bool finger)
    {
        if (finger == fingerUsed) return;
        fingerUsed = finger;
        ApplyMode();
    }

    /// <summary>The mouse at <paramref name="at"/> in the window (NaN: it has not moved yet), in stage units, to the movie.</summary>
    void TakeMouse(Vector2 at)
    {
        if (!at.IsFinite() || view == null || !view.IsInsideTree() || movie.Player == null) return;
        var p = view.GetGlobalTransformWithCanvas().AffineInverse() * at;
        movie.Player.MouseMove(p.X, p.Y);
    }
}
