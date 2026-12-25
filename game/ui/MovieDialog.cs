using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using FlashPlayer = Ms2.Avm2.Flash.Player;

namespace Ms2Godot.Ui;

/// <summary>A scene whose dialogs share one stage (<see cref="UiStage"/>): drops across dialogs and the drag callbacks.</summary>
public interface IUiStageHost { UiStage UiStage { get; } }

/// <summary>
/// A client window run from its own movie: the movie's ActionScript (the translated code when it is built, else the
/// interpreter) drawn by <see cref="As3View"/>, with the dialog's C++ side in a <see cref="UiController"/>. The movie is
/// placed as GFxMovie places every movie: the stage is the window's viewport at the UI scale
/// (<see cref="UiScale.MovieStage"/>), drawn at <see cref="UiScale.For"/> from <see cref="UiScale.MovieOrigin"/>.
/// </summary>
public partial class MovieDialog : Node2D
{
    public UiHost Host { get; }
    /// <summary>The movie; null once the node is freed (<see cref="UiHost.Release"/>).</summary>
    public FlashPlayer Player { get; private set; }
    public bool Loaded { get; }
    Control clip;
    As3View view;
    public As3View View => view;

    /// <summary>
    /// True when <paramref name="m"/> is live, loaded, and its <see cref="As3View"/> is live and visible in the scene tree
    /// (false when null, freed or released, unloaded, or hidden by <see cref="LayerChanged"/>, <c>Visible = false</c>, or a hidden ancestor).
    /// </summary>
    public static bool IsViewShown(MovieDialog m) =>
        m != null && IsInstanceValid(m) && !m.released && m.Loaded && m.View is { } v && IsInstanceValid(v) && v.IsVisibleInTree();

    /// <summary>
    /// The live movies' controllers (CUIService's dialog registry, m_mapDlg): a movie joins while the tree holds it
    /// and leaves when the tree drops it (the enter and exit below), so the always-on gate reads a list instead of
    /// walking the scene every frame. The head-up strips sit in it too and the gate's own dialog test keeps them
    /// out, as the client's registry holds only dialogs.
    /// </summary>
    public static readonly System.Collections.Generic.List<UiController> Live = new();

    /// <summary>The dialogs in the tree whose window has no movie, for the pad's focus (<see cref="Ms2.Ui.Pad.IPadWindow"/>), in the order they came.</summary>
    internal static readonly System.Collections.Generic.List<MovieDialog> Natives = new();
    /// <summary>The window without a movie as the pad takes it, null for a movie.</summary>
    internal Ms2.Ui.Hud.NativeWindowHost PadWindow => native as Ms2.Ui.Hud.NativeWindowHost;

    static bool ReadWindowEdgeSnap() => Settings.WindowEdgeSnap;
    static Ms2.Formats.Options.WindowAnimationMode ReadWindowAnimation() =>
        Ms2.Formats.Options.WindowMotionOptions.Effective(Settings.WindowAnimation, Settings.ReduceUiMotion);
    static int ReadUiScrollSpeed() => Settings.UiScrollSpeed;

    static void CollectSiblingDialogs(UiController self, System.Collections.Generic.List<DialogRect> dst)
    {
        for (int i = 0; i < Live.Count; i++)
        {
            var c = Live[i];
            if (ReferenceEquals(c, self) || c.IsClosed || c.AlwaysOn || !c.IsDraggable || !c.EntityShown) continue;
            var r = c.DialogBounds();
            if (r.Width > 0f && r.Height > 0f) dst.Add(r);
        }
    }

    /// <summary>
    /// The movie is a GFxMovie of its own, not a UISwfEntity in main.gfx (movie 2): the tooltip (CommonTooltip) and the mouse
    /// cursor movies (gfxmanager.cpp:1133, 1151). CUIService::IsTextFieldFocused asks movie 2 only (GFxManager::IsTextFieldFocused(2),
    /// gfxmanager.cpp:531), so the focus of such a movie is not one the keys wait for and it stays out of
    /// <see cref="OffStageTextFocus"/>. Set before the dialog enters the tree. STILL-OPEN: the movie ids of the loading movie, the
    /// cut-scene swf and the NPC balloon movies are not read; they count as movie 2 and none has an input field today.
    /// </summary>
    public bool OwnMovie { get; init; }

    public MovieDialog(UiAssets assets, UiController controller, UiModel model, Vector2 window, ICharacterFolder folder = null,
        INativeWindowHost native = null)
    {
        var perf = PerfLog.On ? new PerfLog.Steps("open " + controller.Movie) : null;
        // the movies are parsed, and their code and layouts read, once per pack set and shared by every open (the client's
        // loader keeps a movie's definition once loaded); the runtime, player and display list are still made on each open
        var src = assets.Movies;
        if (perf != null && native == null)
        {
            // the same reads and parses Open does, first, so each is timed on its own
            void Prefetch(string key, HashSet<string> seen)
            {
                if (!seen.Add(key) || src.Movie(key) is not { } m) return;
                foreach (var g in m.Imports) Prefetch(System.IO.Path.GetFileNameWithoutExtension(g.Url), seen);
            }
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Prefetch(controller.Movie, keys);
            foreach (var l in controller.Libraries ?? Array.Empty<string>()) Prefetch(l, keys);
            perf.Step("swf-parse+read");
            foreach (var k in keys) src.Abc(k);
            perf.Step("abc-parse");
        }
        // a window without a movie brings its own player: nothing to read, parse or run
        this.native = native;
        var (rt, p) = native != null ? (native.Player.RT, native.Player) : src.Open(controller.Movie, r => r.Budget = 20_000_000, controller.Libraries);
        perf?.Step("layout+abc-load");
        Player = p;
        stageController = controller;
        Resize(window);
        view = new As3View(p, assets) { Rs = native == null && As3View.RsFor(controller.Movie), KeepAtlases = controller.KeepsAtlases };
        if (controller.KeepsAtlases) controller.ReleaseAtlases = () => view?.ReleaseAtlases();
        AddChild(view);
        Place(window);
        perf?.Step("view");
        depthLayer = controller.LoadLayer;
        model.WindowEdgeSnap ??= ReadWindowEdgeSnap;
        model.WindowAnimation ??= ReadWindowAnimation;
        model.UiScrollSpeed ??= ReadUiScrollSpeed;
        model.CollectSiblingDialogs ??= CollectSiblingDialogs;
        Host = new UiHost(p, controller, model) { Folder = folder ?? CharacterFolder.ForChosen(), Mark = perf == null ? null : perf.Step, HoldUnloadedInLoad = true };
        SetClientStage(window);
        Loaded = Host.Load();
        // closed at once inside its own load: its owner subscribes to Unloaded and adds the dialog to the tree only after this
        // constructor, so the event is raised at the end of this step, before the dialog is drawn
        if (Host.UnloadedHeld) Callable.From(Host.RaiseHeldUnloaded).CallDeferred();
        // the atlases the first frame's sync draws, as the load left the display list, are read and decoded on the shared
        // readers while the frame goes on; that sync makes their images (UiAssets.ReadAtlases). A dialog the load shows
        // (VisibleOnLoad) but its controller hid until its data comes (the skill book until its tab packet) names what it
        // draws once shown, kept until the first frame it shows. A dialog the load leaves hidden (a HUD part shown on an
        // event) names none: its atlases are read when it shows.
        if (Loaded && native == null)
        {
            bool shown = As3View.Shows(Host.Entity);
            if (shown || controller.VisibleOnLoad && controller.LoadSetsVisibility)
                atlasReads = assets.ReadAtlases(view.DrawnAtlases(shown ? null : Host.Entity), controller.Movie);
            if (!shown) atlasWaits = AtlasShowFrames;
            readAheadClasses = controller.ReadAheadClasses;
            if (readAheadClasses != null) readAssets = assets;
        }
        foreach (var e in rt.Errors) GD.PushWarning($"[{controller.Movie}] {e}");
        if (perf != null) { openPerf = perf; openedAt = System.Diagnostics.Stopwatch.GetTimestamp(); }
        if (PerfLog.On) lock (Opened) Opened.Add((controller.Movie, new WeakReference<FlashPlayer>(p)));
    }

    /// <summary>MS2_PERF: every movie player made, weakly held, to count the ones still alive after their windows closed.</summary>
    public static readonly List<(string Movie, WeakReference<FlashPlayer> Player)> Opened = new();

    PerfLog.Steps openPerf;
    long openedAt;

    // processed only while an open is being timed (MS2_PERF), its atlases read ahead wait (the first two shown frames) or the
    // read-ahead of its play-time clips' atlases waits for the loading screen to go or counts the frames after their first
    // show: no per-frame call otherwise
    public override void _Ready() => SetProcess(resizePending || openPerf != null || atlasReads != null || readAheadClasses != null);

    // the atlases the open reads ahead; the ones the first sync of the shown dialog (the view, a child, processes after
    // this node) did not take are let go at the next frame, or when the dialog leaves the tree first. A dialog shown later
    // lets them go after AtlasShowFrames frames still hidden.
    UiAssets.AtlasReads atlasReads;
    bool atlasFrame;
    int atlasWaits;

    /// <summary>The frames a dialog its controller hid at its load keeps its read atlases for its first shown frame: about
    /// two seconds at 30 fps, past a server reply's round trip (the skill book's tab packet).</summary>
    public const int AtlasShowFrames = 60;

    // UiController.ReadAheadClasses: the atlases of the clips the movie makes during play, read ahead once no loading screen
    // covers the field (off the load's readers and disk) and kept for the first clip's show; the ones it did not take (another
    // state's: a frame no first show reached) are let go AtlasShowFrames after it, at once when it took them all, or when the
    // movie leaves the tree first. Until the first show takes one, no frame processes the movie for them (ClassAtlasTaken
    // starts the count): a chat balloon can show at any time of the field's stay, so its read atlases wait for it (at most
    // AtlasesWaiting of them decoded), and the house marks' movie is made only in a field with a sale post
    IReadOnlyList<string> readAheadClasses;
    UiAssets readAssets;
    UiAssets.AtlasReads classReads;
    int classWaits = AtlasShowFrames;

    /// <summary>The atlases the clips of <paramref name="classes"/> can draw (<see cref="As3View.ClassAtlases"/>).</summary>
    public List<string> ClassAtlases(IEnumerable<string> classes) => view.ClassAtlases(classes);

    /// <summary>The read-ahead of <see cref="UiController.ReadAheadClasses"/>'s atlases (null before it starts and once let
    /// go): the check's view.</summary>
    internal UiAssets.AtlasReads ClassAtlasReads => classReads;

    // a frame took one of the play-time clips' read atlases (UiAssets.TakeAtlasRead, main thread): with none left they go
    // now, else the frames count AtlasShowFrames for the rest
    void ClassAtlasTaken()
    {
        if (classReads == null) return;
        if (classReads.AllGone) DropClassReads();
        else SetProcess(true);
    }

    void DropClassReads()
    {
        if (classReads == null) return;
        classReads.OnTaken = null;
        UiAssets.DropAtlasReads(classReads);
        classReads = null;
    }

    public override void _Process(double delta)
    {
        if (resizePending) DeliverResize();         // the parent processes before its view, which advances the movie
        if (readAheadClasses != null && !World.FieldContents.CoverUp)
        {
            classReads = readAssets.ReadAtlases(view.ClassAtlases(readAheadClasses), stageController.Movie);
            if (classReads != null) classReads.OnTaken = ClassAtlasTaken;
            readAheadClasses = null;
            readAssets = null;
        }
        else if (classReads != null && classReads.Taken > 0 && --classWaits == 0) DropClassReads();
        if (atlasReads != null)
        {
            bool hidden = !atlasFrame && atlasWaits > 0 && !As3View.Shows(Host.Entity);
            if (atlasFrame || hidden && --atlasWaits == 0) { UiAssets.DropAtlasReads(atlasReads); atlasReads = null; }
            else if (!hidden) atlasFrame = true;
        }
        SetProcess(atlasReads != null || readAheadClasses != null || classReads is { Taken: > 0 });
        if (openPerf == null) return;
        // the first frame after the open: the time until this node is processed; the view (a child, processed after it)
        // then ticks and syncs its display list ("first-sync"), and the frame is drawn ("to-drawn": from the end of that
        // sync to the frame's post-draw, the whole frame's draw, not this dialog's alone)
        var perf = openPerf;
        openPerf = null;
        perf.Extra("to-first-frame", System.Diagnostics.Stopwatch.GetElapsedTime(openedAt).TotalMilliseconds);
        // the stall recorder's frame of that first frame and whether the loading screen covers it: an open inside a field's load is no frame of play
        perf.Note($"(frame {StallRecorder.CurrentFrame}{(World.FieldContents.CoverUp ? ", covered" : "")})");
        view.NextProcessMs = ms =>
        {
            perf.Extra("first-sync", ms);
            long synced = System.Diagnostics.Stopwatch.GetTimestamp();
            Action drawn = null;
            drawn = () =>
            {
                RenderingServer.FramePostDraw -= drawn;
                perf.Extra("to-drawn", System.Diagnostics.Stopwatch.GetElapsedTime(synced).TotalMilliseconds);
                perf.Done();
            };
            RenderingServer.FramePostDraw += drawn;
        };
    }

    readonly UiController stageController;

    /// <summary>Effective layout size and horizontal offset for this movie (centered safe-zone on ultrawide when enabled;
    /// full viewport for loading screens, screen masks, cutscenes and own movies).</summary>
    (Vector2 Window, float OffsetX) LayoutWindow(Vector2 w) =>
        OwnMovie || stageController.FullViewportOverlay ? (w, 0f) : UiScale.SafeHudWindow(w);

    /// <summary>The scale this movie is drawn at (<see cref="UiController.StageScale"/>): the one of the player's UI scale for most
    /// movies.</summary>
    float Scale(Vector2 window) => stageController.StageScale(window.X, window.Y, UiScale.For(window));

    void Resize(Vector2 window)
    {
        var (lw, _) = LayoutWindow(window);
        var stage = MovieStage(lw);
        Player.StageW = stage.X;
        Player.StageH = stage.Y;
    }

    /// <summary>The movie's stage and the scale it is drawn at are the ones <paramref name="window"/> gives now. False when the
    /// UI scale was changed since the last layout: the old stage at the new scale would not cover the window.</summary>
    public bool Fits(Vector2 window)
    {
        var (lw, _) = LayoutWindow(window);
        var stage = MovieStage(lw);
        return Player.StageW == stage.X && Player.StageH == stage.Y && pcScale == MovieScale(lw);
    }

    Vector2 window;

    /// <summary>
    /// The stage origin goes at <see cref="UiScale.MovieOrigin"/> (plus any ultrawide HUD safe-zone offset) in the viewport,
    /// through whatever canvas layer the dialog is added to, so every hosted movie is placed once. When an ultrawide HUD
    /// safe-zone is active (<c>ox &gt; 0</c>), a mouse-transparent <see cref="clip"/> <see cref="Control"/> is created lazily
    /// to clip off-stage parked panels (e.g. collapsed side drawers at <c>x &lt; 0</c>) to the centered safe band. When
    /// <c>ox &lt;= 0</c> (16:9 / default / OwnMovie / FullViewportOverlay), <see cref="view"/> stays a direct child with no
    /// extra Control node.
    /// </summary>
    void Place(Vector2 window)
    {
        this.window = window;
        var (lw, ox) = LayoutWindow(window);
        pcScale = MovieScale(lw);
        pcOrigin = UiScale.MovieOrigin + new Vector2(ox, 0f);
        view.StageScale = fit is { } f ? f.Scale : pcScale;
        if (ox > 0f && fit == null)
        {
            if (clip == null)
            {
                clip = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
                AddChild(clip);
            }
            if (view.GetParent() != clip)
            {
                if (view.IsInsideTree()) view.Reparent(clip, keepGlobalTransform: false);
                else { view.GetParent()?.RemoveChild(view); clip.AddChild(view); }
            }
            clip.ClipContents = true;
            clip.Size = lw;
            view.ClipRect = new Rect2(ox, 0f, lw.X, lw.Y);
        }
        else
        {
            if (clip != null)
            {
                if (view.GetParent() == clip)
                {
                    if (view.IsInsideTree()) view.Reparent(this, keepGlobalTransform: false);
                    else { clip.RemoveChild(view); AddChild(view); }
                }
                if (clip.GetParent() == this) RemoveChild(clip);
                clip.Free();
                clip = null;
            }
            view.ClipRect = null;
        }
        if (IsInsideTree())
        {
            var inv = GetCanvasTransform().AffineInverse();
            if (clip != null) clip.GlobalPosition = inv * new Vector2(ox, 0f);
            view.GlobalPosition = inv * (fit is { } p ? new Vector2(p.X, p.Y) : pcOrigin);
        }
    }

    public override void _EnterTree()
    {
        if (released) return;            // a released dialog put back in the tree (its parent moved) joins nothing again
        left = false;
        bool fits = Fits(window);        // the UI scale may have changed while the movie was out of the tree (a loading screen carried over)
        Place(window);
        for (var n = GetParent(); n != null; n = n.GetParent())
            if (n is IUiStageHost h && h.UiStage != null) { stage = h.UiStage; break; }
        if (stage != null) stage.Add(Host, view.StageMouse, DrawOrder, view.IsVisibleInTree, ToLayerFront);
        if (raised >= 0) stage?.SwapLayer(Player, raised);
        if (native != null) Natives.Add(this);
        if (stage != null) native?.Join(stage);
        else if (!OwnMovie) OffStageTextFocus.Add(Host.Player, view.IsVisibleInTree);   // a layer outside the scene's stage (the message box)
        if (!OwnMovie) Open.Add(this);
        if (Host?.Controller is { } c) { Live.Add(c); c.Unloaded += ControllerUnloaded; }   // CUIService's registry: in while the tree holds it
        ShowView();
        MovieLayerHost.Layers.Changed += LayerChanged;
        view.Hidden += ViewHidden;
        if (fits) return;
        Relayout(window);
        resizePending = true;            // Place above already took the new scale, so the relayout may not see a change
        SetProcess(true);
    }

    /// <summary>The movie's view is hidden (the dialog, its layer or the view itself): the tooltips it opened close, as on
    /// its close; one the delay option still holds would else show over nothing.</summary>
    void ViewHidden()
    {
        native?.Reset();
        Host?.DestroyOwnedTooltips();
    }

    INativeWindowHost native;

    public override void _ExitTree()
    {
        UiAssets.DropAtlasReads(atlasReads);
        atlasReads = null;
        DropClassReads();
        Leave();
    }

    /// <summary>Out of the registries the enter put it in (once per stay in the tree: a released dialog leaves them at
    /// its release, while its nodes are still in the tree).</summary>
    void Leave()
    {
        if (left) return;
        left = true;
        native?.Reset();
        Open.Remove(this);
        Natives.Remove(this);
        Player.CancelDrag();             // closed mid-drag: no capture left behind
        stage?.Remove(Host);
        stage = null;
        OffStageTextFocus.Remove(Host.Player);
        if (Host?.Controller is { } c) { Live.Remove(c); c.Unloaded -= ControllerUnloaded; }
        Host?.DestroyOwnedTooltips();
        MovieLayerHost.Layers.Changed -= LayerChanged;
        view.Hidden -= ViewHidden;
    }

    bool left = true, released;

    /// <summary>
    /// The dialog's close finished and its controller unloaded (<see cref="UiController.Unloaded"/>): the movie goes.
    /// UIDialog::vfunc_67 (uidialog.cpp:607) unloads the movie at once with the tween off or Instant window animation
    /// (FUN_1422dc080), else at the close tween's end (OnEndClose, uidialog.cpp:893); both are UISwfEntity::Unload, so a
    /// closed dialog is never drawn or hit again and the Escape walk finds it gone. A host that drops its movie on Unloaded
    /// itself is unchanged (its handler, or this one, runs first; the other finds the dialog released). A host with no
    /// handler of its own (the enchant choice window, GitHub issue #209) left the closed movie on screen, its X and Escape
    /// seemingly dead and Escape opening the game menu.
    /// </summary>
    void ControllerUnloaded()
    {
        if (released) return;
        Host.Unload();
        QueueFree();
    }

    /// <summary>True once <see cref="QueueFree"/> took the dialog: it is out of every registry and no longer drawn, hit or
    /// advanced, while its nodes are freed over the next frames.</summary>
    public bool Released => released;

    /// <summary>
    /// Frees the dialog: at once it leaves the registries (the dialog list, the stage, the focus, the layers), stops
    /// drawing, taking input and advancing; its nodes then go over the next frames, a share of each frame's time
    /// (<see cref="SpreadFree"/>), instead of all at the end of this frame (a bag of a full page is about 2100 nodes,
    /// about 8-11 ms to take out of the tree and delete). Out of the tree it is the engine's free at the frame's end.
    /// A caller holding the dialog as a <see cref="Node"/> gets the engine's free.
    /// A host's pre-free of a movie its close already released (or the engine already freed) does nothing.
    /// </summary>
    public new void QueueFree()
    {
        if (released || !IsInstanceValid(this) || IsQueuedForDeletion()) return;
        if (!IsInsideTree()) { base.QueueFree(); return; }
        bool wasShown = view.IsVisibleInTree();
        released = true;
        Leave();
        view.Retire();
        // its own per-frame work ends too: a queued stage resize is not sent into the closed movie, the atlas and class
        // reads are let go, and the open's first-frame line is not written for a dialog closed before its first frame
        resizePending = false;
        readAheadClasses = null;
        readAssets = null;
        UiAssets.DropAtlasReads(atlasReads);
        atlasReads = null;
        DropClassReads();
        openPerf = null;
        SetProcess(false);
        // the parts beside the view (an avatar, a video and its sound, an overlay) are small: they leave the tree whole
        // now, so their exit (their event handlers, the video's sound) runs at once, and go at this frame's end
        for (int i = GetChildCount() - 1; i >= 0; i--)
        {
            var c = GetChild(i);
            if (c == view || c == clip) continue;
            RemoveChild(c);
            c.QueueFree();
        }
        // hidden on the server alone: the node visibility walk (Visible = false) notified every canvas item below, about
        // 0.5 us a node, most of a release's cost. The nodes stay visible in the tree, so a redraw queued before the release
        // still runs while the queue frees them: the draws that reach a child guard against a freed one (TextNode.AlignLine,
        // the text field's _Draw), and the view runs its hidden work here (HideReleased)
        RenderingServer.CanvasItemSetVisible(GetCanvasItem(), false);
        view.HideReleased(wasShown);
        SpreadFree.Add(this, 1 + (clip != null ? 1 : 0) + view.NodeCount());
    }

    UiStage stage;

    int depthLayer;

    /// <summary>
    /// The CommonDepth layer the movie is drawn in (m_2c, <see cref="UiController.LoadLayer"/>): the movie is drawn, and hit,
    /// only while that layer is visible (CommonDepth.setVisibleLayer hides the layer sprite with every movie in it). A dialog
    /// the player had open stays open in a hidden layer and is drawn again when the layer comes back. Only the view is
    /// hidden: the dialog's own Visible stays its controller's.
    /// </summary>
    public int DepthLayer
    {
        get => depthLayer;
        set { depthLayer = value; if (IsInsideTree()) ShowView(); }
    }

    bool folded;

    /// <summary>Port extension: put away by the compact touch controls. The movie runs on, but is not drawn and not hit; who hides
    /// and shows the dialog otherwise knows nothing of it.</summary>
    public bool Folded
    {
        get => folded;
        set { if (folded == value) return; folded = value; if (IsInsideTree() && !released) ShowView(); }
    }

    void ShowView() => view.Visible = !folded && MovieLayerHost.Layers.IsVisible(depthLayer);

    /// <summary>The movie would show if it were not <see cref="Folded"/>.</summary>
    public static bool IsShownOrFolded(MovieDialog m) => IsViewShown(m) || m is { folded: true } && IsInstanceValid(m) && m.ShowsUnfolded;

    // the view of a folded one is off by itself, so it is asked of what holds the view
    bool ShowsUnfolded => !released && Loaded && IsVisibleInTree() && MovieLayerHost.Layers.IsVisible(depthLayer);

    /// <summary>The layer for a finger's owner (<see cref="Ms2.Ui.Touch.TouchRoute.LayerOf"/>).</summary>
    public int TouchLayer => Ms2.Ui.Touch.TouchRoute.LayerOf(depthLayer, stageController.AlwaysOn && stageController.ReopenedAtFieldEnter, stageController.IsHudPiece);

    void LayerChanged(int layer, bool on)
    {
        if (layer == depthLayer) ShowView();
    }

    /// <summary>
    /// The stage moved this dialog to the end of its CommonDepth layer (<see cref="UiStage.TopmostLayer"/>): it goes to the
    /// end of its layer's run among its parent's dialogs (<see cref="DialogLayerOrder.ToLayerEnd"/>), so it is drawn and hit in
    /// front of the others of its layer and stays under every dialog of a higher layer.
    /// </summary>
    void ToLayerFront()
    {
        if (GetParent() is { } parent) DialogLayerOrder.ToLayerEnd(parent, this, LayerOf);
    }

    /// <summary>
    /// FUN_1422dc260 (CommonDepth.swapDepthLayer) of an open dialog: the movie goes to the top of <paramref name="layer"/>, drawn
    /// and hit over every dialog of a lower layer and under those of a higher one, and follows that layer's visible.
    /// </summary>
    public void SwapDepthLayer(int layer)
    {
        if (released || Player == null) return;
        DepthLayer = layer;
        Player.HostLayer = layer;
        stage?.SwapLayer(Player, raised >= 0 ? raised : layer);
        if (GetParent() is not { } parent) return;
        parent.MoveChild(this, parent.GetChildCount() - 1);
        DialogLayerOrder.Added(parent, this, LayerOf);
    }

    /// <summary>
    /// Port extension, not in the client: a large window of a touch screen covers the screen, so one of a layer under the HUD's (the
    /// treasure map, the gamble) is drawn and hit among the dialogs of <paramref name="layer"/> while it is open; -1 puts it back.
    /// Its own layer is kept and still says when it is shown.
    /// </summary>
    public void Raise(int layer)
    {
        if (raised == layer) return;
        raised = layer;
        if (released || Player == null) return;
        stage?.SwapLayer(Player, layer >= 0 ? layer : Player.HostLayer);
        if (GetParent() is not { } parent) return;
        parent.MoveChild(this, parent.GetChildCount() - 1);
        DialogLayerOrder.Added(parent, this, LayerOf);
    }
    int raised = -1;

    /// <summary>A movie's CommonDepth layer (its movie's host layer: the dialogs' and the other main.gfx movies'), a
    /// <see cref="DepthSlot"/>'s layer; -1 for every other node and the movies of the other root movies.</summary>
    internal static int LayerOf(Node n) => n is MovieDialog d ? (d.released ? -1 : d.raised >= 0 ? d.raised : d.Player?.HostLayer ?? -1) : n is DepthSlot s ? s.Layer : -1;

    public override void _Notification(int what)
    {
        // added to a parent: it joins the end of its layer's run (msLoader.loadSwf adds the loader at its layer's end)
        if (what == NotificationParented && GetParent() is { } parent) DialogLayerOrder.Added(parent, this, LayerOf);
        // a parent or its canvas layer shown again sets each canvas item's server visibility from its node's: a released
        // dialog stays hidden while the queue frees it
        else if (what == NotificationVisibilityChanged && released) RenderingServer.CanvasItemSetVisible(GetCanvasItem(), false);
        // freed: the closed movie goes (its player, runtime and view), while a handler or a kept controller that still holds
        // this dialog or its host holds only them (the client keeps the dialog object with no swf, uiswfentity.cpp:248). A
        // dialog freed while in the tree gets this before its exit (the script's predelete runs before the node leaves its
        // parent), so it leaves the registries here, while it still has its movie.
        else if (what == NotificationPredelete) { Leave(); Host?.Release(); native?.Release(); native = null; Player = null; view = null; }
    }

    /// <summary>
    /// Where this dialog is drawn among the others: its canvas layer, then its place among the dialogs in that layer in tree
    /// order (Godot draws a layer's children in tree order).
    /// </summary>
    int DrawOrder()
    {
        Node n = this;
        while (n != null && n is not CanvasLayer) n = n.GetParent();
        if (n is not CanvasLayer layer) return 0;
        int rank = 0, found = -1;
        void Walk(Node x)
        {
            foreach (var c in x.GetChildren())
            {
                if (found >= 0) return;
                if (c == this) { found = rank; return; }
                if (c is MovieDialog) { rank++; continue; }
                Walk(c);
            }
        }
        Walk(layer);
        return layer.Layer * 100_000 + Math.Max(found, 0);
    }

    /// <summary>The client size times the UI scale (DAT_143af62d4 times FUN_141276490), a dialog's saved rates' base.</summary>
    void SetClientStage(Vector2 window)
    {
        var (lw, _) = LayoutWindow(window);
        var s = lw / MovieScale(lw);
        Host.ClientStageW = s.X;
        Host.ClientStageH = s.Y;
    }

    /// <summary>
    /// The window was resized: the new viewport with its queued Event.RESIZE (<see cref="ResizeViewport"/>; the loading screen
    /// puts its bands, picture and progress on the new stage from it), then the controller's vfunc_18 with the stage before
    /// and after (UIDialog keeps its position's ratio, then the layout).
    /// </summary>
    public void Relayout(Vector2 window)
    {
        if (released) return;            // closed: no stage left to resize
        var before = ResizeViewport(window);
        Host.Controller.Resize(before.W, before.H, Player.StageW, Player.StageH);
    }

    /// <summary>
    /// GFxManager::ResizeMovies (gfxmanager.cpp:158) for this movie, the device-restore step every movie takes first: the
    /// stage size before the resize is kept (UpdateStageSize, :164, read back by FUN_1422b0840), then GFxMovie::vfunc_7
    /// (gfxmovie.cpp:146) gives the movie the new viewport, (-1, -1, w + 2, h + 2) at its scale. MovieImpl::SetViewport
    /// (sfr_gfx_01i.cpp:1240-1256) calls the AS3 root's NotifyOnResize when the viewport changed (the movies run with
    /// SM_NoScale, gfxmovie.cpp:129), which queues the stage's Event.RESIZE; it is dispatched when the movie next advances
    /// (Event_Resize, sfr_as3_17d.cpp:1167), so after the dialogs' vfunc_17 and layout. Here it is queued to this node's
    /// next process, which runs before the movie's view ticks (<see cref="DeliverResize"/>). Returns the stage before the
    /// resize for the dialog's <see cref="RestoreDevice"/>.
    /// STILL-OPEN: the AS3 root's NotifyOnResize body is not in the restored source; the queueing is Scaleform's.
    /// </summary>
    public (double W, double H) ResizeViewport(Vector2 window)
    {
        var before = (Player.StageW, Player.StageH);
        if (released) return before;     // closed: no stage left to resize
        var from = this.window;
        float drawn = pcScale;
        Resize(window);
        Place(window);
        // SetViewport notifies a changed viewport or scale; the widest shape setting changes the stage in the same window
        bool changed = window != from || pcScale != drawn || before != (Player.StageW, Player.StageH);
        SetClientStage(window);
        if (changed) { resizePending = true; SetProcess(true); }
        return before;
    }

    bool resizePending;

    /// <summary>The queued stage Event.RESIZE (<see cref="ResizeViewport"/>), dispatched before the movie's next advance.</summary>
    void DeliverResize()
    {
        resizePending = false;
        if (Player.Stage is not { } st) return;
        var rt = Player.RT;
        rt.Guard("resize", () => st.Dispatch((AsEvent)rt.GetClass("flash.events.Event").Construct(AsEvent.RESIZE)));
    }

    /// <summary>
    /// The scene that resizes every movie itself while it runs (the HUD, <see cref="Restore"/> over its movies and the
    /// message box, tooltip and cursor layers'); the layers resize their own movie only while there is none.
    /// </summary>
    public static Node SceneResizer;

    /// <summary>True while <see cref="SceneResizer"/> is a live scene in the tree.</summary>
    public static bool SceneResizes => SceneResizer != null && GodotObject.IsInstanceValid(SceneResizer) && SceneResizer.IsInsideTree();

    /// <summary>
    /// The device restore over a set of movies, in the client's order (GFxService::vfunc_17, gfxservice.cpp:101): every
    /// movie's new viewport (GFxManager::ResizeMovies, gfxmanager.cpp:158, <see cref="ResizeViewport"/>), then every
    /// dialog's vfunc_17 (UISwfEntityManager::vfunc_5, uiswfentitymanager.cpp:483), then every entity's layout (vfunc_1,
    /// :413).
    /// </summary>
    public static void Restore(IReadOnlyList<MovieDialog> movies, Vector2 window)
    {
        var before = new (double W, double H)[movies.Count];
        for (int i = 0; i < movies.Count; i++) before[i] = movies[i].ResizeViewport(window);
        for (int i = 0; i < movies.Count; i++) movies[i].RestoreDevice(before[i]);
        for (int i = 0; i < movies.Count; i++) movies[i].LayoutLoaded();
    }

    /// <summary>UISwfEntityManager::vfunc_5 (uiswfentitymanager.cpp:483): the dialog's vfunc_17 with the stage cached
    /// before the resize (<see cref="UiController.RestoreDevice"/>).</summary>
    public void RestoreDevice((double W, double H) before) =>
        Host.Controller.RestoreDevice(before.W, before.H, Player.StageW, Player.StageH);

    /// <summary>UISwfEntityManager::vfunc_1 (uiswfentitymanager.cpp:413), after every dialog's vfunc_17: each loaded entity's
    /// layout, FUN_1422dc450.</summary>
    public void LayoutLoaded()
    {
        Host.Controller.LayoutAndClear(Player.StageW, Player.StageH);
        LaidOut?.Invoke();
    }

    /// <summary>The movie was laid out after a restore (<see cref="LayoutLoaded"/>), by whichever scene or layer ran it.</summary>
    public event System.Action LaidOut;

    /// <summary>The view's <see cref="As3View.FrameSpeed"/>.</summary>
    public double FrameSpeed { get => view.FrameSpeed; set => view.FrameSpeed = value; }

    /// <summary>The movie's next frames now (a shot steps the timeline instead of waiting for real time).</summary>
    public void Step(int frames)
    {
        for (int i = 0; i < frames; i++) Player.Tick();
        view.Sync();
    }
}
