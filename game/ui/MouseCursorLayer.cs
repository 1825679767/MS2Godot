using Godot;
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
/// </summary>
public partial class MouseCursorLayer : CanvasLayer
{
    static MouseCursorLayer instance;

    MouseCursorController controller;
    MovieDialog movie;
    As3View view;
    Viewport sizeSource;
    bool active = true;
    /// <summary>The Godot windows in the tree (each one's visibility moves the cursor mode), with each one's TreeExiting
    /// handler.</summary>
    readonly Dictionary<Window, Action> windows = new();

    public static MouseCursorLayer Instance => instance;
    public MouseCursorController Controller => controller;
    /// <summary>The cursor movie (for checks).</summary>
    public MovieDialog Movie => movie;

    /// <summary>The cursor movie's controller once its cursor clip is known, else null.</summary>
    public static MouseCursorController Cursor =>
        instance != null && IsInstanceValid(instance) && instance.controller is { Ready: true } c ? c : null;

    /// <summary>The layer, made under the tree's root the first time it is asked for (null without client data).</summary>
    public static MouseCursorLayer Ensure(Node any)
    {
        if (instance != null && IsInstanceValid(instance)) return instance;
        var dataDir = Settings.DataDir;
        if (string.IsNullOrEmpty(dataDir)) return null;
        instance = new MouseCursorLayer { Name = "MouseCursorLayer", Layer = 100, ProcessMode = ProcessModeEnum.Always };
        instance.Build(UiAssets.Shared(PackSet.Shared(dataDir)), any.GetTree().Root);
        any.GetTree().Root.CallDeferred(Node.MethodName.AddChild, instance);
        return instance;
    }

    void Build(UiAssets assets, Window root)
    {
        UiCode.Load(Settings.DataDir);
        controller = new MouseCursorController();
        controller.CursorReady += ApplyMode;
        movie = new MovieDialog(assets, controller, new UiModel(GameTables.Shared(assets.Packs, assets.Language)), root.Size) { OwnMovie = true };
        view = movie.View;
        view?.SetProcessUnhandledInput(false);      // no keys or clicks
        AddChild(movie);
        UiHost.MouseCursor = controller;
    }

    // Godot re-enables _UnhandledInput on C# nodes when they finish _Ready; disable it here after view is ready.
    public override void _Ready() => view?.SetProcessUnhandledInput(false);

    public override void _EnterTree()
    {
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        GetTree().NodeAdded += NodeAdded;
        foreach (var n in GetTree().Root.FindChildren("*", nameof(Window), true, false)) TrackWindow(n);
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
        GetTree().NodeAdded -= NodeAdded;
        foreach (var (w, exiting) in windows)
            if (IsInstanceValid(w)) { w.VisibilityChanged -= ApplyMode; w.TreeExiting -= exiting; }
        windows.Clear();
        if (UiHost.MouseCursor == controller) UiHost.MouseCursor = null;
        if (instance == this) instance = null;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    /// <summary>GFxManager::ResizeMovies covers this movie as the tooltip's (<see cref="TooltipLayer"/>).</summary>
    void Relayout()
    {
        if (movie == null || MovieDialog.SceneResizes) return;
        MovieDialog.Restore(new[] { movie }, GetViewport().GetVisibleRect().Size);
    }

    /// <summary>vfunc_19 / vfunc_20: the window became active (mode 1) or inactive (mode 2).</summary>
    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusIn) { active = true; ApplyMode(); }
        else if (what == NotificationApplicationFocusOut) { active = false; ApplyMode(); }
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
    void ApplyMode()
    {
        bool soft = active && controller is { Ready: true } && !PopupShown;
        if (movie != null) movie.Visible = soft;
        Input.MouseMode = soft ? Input.MouseModeEnum.Hidden : Input.MouseModeEnum.Visible;
    }

    /// <summary>vfunc_14 WM_MOUSEMOVE: the mouse in stage units; the event goes on to the rest of the UI. A left press and release
    /// play the cursor's down and up (main.gfx's DelegateMouseCursor, <see cref="MouseCursorController.MouseDown"/>), on a dialog
    /// or on the field alike; the event goes on too.</summary>
    public override void _Input(InputEvent e)
    {
        if (view == null || !view.IsInsideTree()) return;
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            if (mb.Pressed) controller.MouseDown(); else controller.MouseUp();
            return;
        }
        if (e is not InputEventMouseMotion mm) return;
        var p = view.GetGlobalTransformWithCanvas().AffineInverse() * mm.Position;
        movie.Player.MouseMove(p.X, p.Y);
    }
}
