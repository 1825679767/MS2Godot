using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>
/// The client's tooltip movie, GFxMovieTooltip (movie 5, CommonTooltip.gfx, gfxmanager.cpp:91), which GFxManager loads
/// once for the run beside the main movie: every dialog's TooltipManager sends its "Tooltip" calls there
/// (<see cref="UiHost.Tooltips"/>) and the movie draws the tooltips over all the UI. Here it is a node under the tree's
/// root that outlives scene changes, as <see cref="MessageBoxLayer"/>. It takes no keys; the mouse position and the left
/// button reach it (GFxMovieTooltip::vfunc_14).
/// </summary>
public partial class TooltipLayer : CanvasLayer
{
    static TooltipLayer instance;

    TooltipController controller;
    MovieDialog movie;
    UiAssets layerAssets;
    UiModel layerModel;   // the movie's model, whose tables follow our language switch
    As3View view;
    Viewport sizeSource;
    ItemTooltipCanvas items;      // the item tooltips drawn without the movie
    NativeWindowArt itemArt;
    Task<NativeWindowArt> itemArtStarted;
    Task moviesWarm;              // the movie archives' indexes, opened for either kind of tooltip
    bool itemArtBroken;           // the player's UI packs lack a part of them

    public static TooltipLayer Instance => instance;
    public TooltipController Controller => controller;
    public MovieDialog Movie => movie;

    /// <summary>The layer, made under the tree's root the first time it is asked for (null without client data).</summary>
    public static TooltipLayer Ensure(Node any)
    {
        if (instance != null && IsInstanceValid(instance)) return instance;
        var dataDir = Settings.DataDir;
        if (string.IsNullOrEmpty(dataDir)) return null;
        // over every dialog layer, as the client's tooltip depth (37) is: the HUD, the guide, the message box, the system lines
        // and the npc talk (whose reward slots show item tooltips); under the cursor (UiCanvasOrder)
        instance = new TooltipLayer { Name = "TooltipLayer", Layer = UiCanvasOrder.Tooltip, ProcessMode = ProcessModeEnum.Always };
        instance.Build(UiAssets.Shared(PackSet.Shared(dataDir)), any.GetTree().Root);
        any.GetTree().Root.CallDeferred(Node.MethodName.AddChild, instance);
        return instance;
    }

    void Build(UiAssets assets, Window root)
    {
        UiCode.Load(Settings.DataDir);
        controller = new TooltipController();
        TooltipDelay.Mode = Settings.TooltipDelay;
        layerAssets = assets;
        layerModel = StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language)));
        movie = new MovieDialog(assets, controller, layerModel, root.Size) { OwnMovie = true };
        view = movie.View;
        view?.SetProcessUnhandledInput(false);      // no keys; the mouse comes through _Input
        AddChild(movie);
        UiHost.Tooltips = controller;
        controller.MovieTooltipsChanged += FollowFilms;
        if (view == null) return;
        previews = new MoviePreviews(view.Player, controller, layerAssets);
        items = new ItemTooltipCanvas(view, assets, ItemMovie, what => { RefuseItemArt(what); controller.NativeToMovie(); });
        items.Tips.On = ItemsReady;
        view.AddChild(items, false, InternalMode.Back);      // over everything the movie shows; the view numbers its own children
        view.FontChanged += items.TextChanged;
        controller.Native = items.Tips;
    }

    const string ItemMovie = "CommonTooltip";

    MoviePreviews previews;       // the pictures of the movie's own tooltips

    /// <summary>The pictures of the movie's own tooltips still on their way, for the checks.</summary>
    internal int PicturesWaiting => previews?.Waiting ?? 0;

    readonly List<AsVideo> videos = new();              // the Videos of the movie's tooltips, the one to play first
    readonly List<MovieVideo> films = new();            // what draws them, made when needed and kept

    /// <summary>The players of the films in the movie's own tooltips, for the checks.</summary>
    internal IReadOnlyList<MovieVideo> Films => films;

    /// <summary>The films of the movie's own tooltips (a VideoTooltip plays its film as it is made, so its Video is there once the
    /// tooltip is). One film runs, the hovered item's of the newest tooltip; any other shows its first picture. Its sound is its stream's
    /// (VideoPlayer.createVideo sets a volume of 1), here under the movie volume.</summary>
    void FollowFilms()
    {
        videos.Clear();
        if (controller.Root is { } root)
            for (int i = root.numChildren - 1; i >= 0; i--)
                if (root.getChildAt(i) is AsContainer tip) MovieVideo.Videos(tip, videos);
        while (films.Count < videos.Count)
        {
            int n = films.Count;
            var film = new MovieVideo(movie, layerAssets.Packs, () => n < videos.Count ? videos[n] : null, SoundBuses.Movie, followStream: true) { OnlyWhileSeen = true };
            film.Player.Hold = n > 0;
            film.Player.ReadsInTurn = true;
            films.Add(film);
            movie.AddChild(film);
        }
        for (int i = 0; i < films.Count; i++)
        {
            bool on = i < videos.Count;
            if (!on) films[i].Sync();       // stops the film that was there
            films[i].SetProcess(on);
            films[i].Player.SetProcess(on);
        }
    }

    /// <summary>The item tooltips the client draws, for the checks.</summary>
    public ItemTooltipCanvas Items => items;

    /// <summary>The pictures of the item tooltips are laid out on a worker once a field is up, not at the first hover.</summary>
    public void PrepareItems()
    {
        moviesWarm ??= Task.Run(layerModel.Tables.WarmMovies);
        if (items != null && !Settings.OriginalInventory && !itemArtBroken && itemArt == null)
            itemArtStarted ??= NativeWindowArt.Start(layerAssets, ItemMovie, ItemTooltipCanvas.Ask);
    }

    /// <summary>The pictures are there or a worker is on them, for the checks.</summary>
    public bool ItemsPrepared => itemArt != null || itemArtStarted != null;

    /// <summary>Asked for each new item tooltip: false when the movie is to draw it, because the player chose the original
    /// windows or because their UI packs lack something of the native ones.</summary>
    bool ItemsReady()
    {
        if (Settings.OriginalInventory || itemArtBroken) return false;
        if (itemArt != null) return true;
        try
        {
            itemArt = NativeWindowArt.Finish(itemArtStarted, layerAssets, ItemMovie, ItemTooltipCanvas.Ask);
            if (itemArt.Pictures.Broken is { } what) RefuseItemArt(what);
            else items.Use(itemArt);
        }
        catch (Exception e) { RefuseItemArt(e.Message); }
        itemArtStarted = null;
        return !itemArtBroken;
    }

    void RefuseItemArt(string what)
    {
        GD.PushWarning($"item tooltip: the original one is shown, the UI packs lack a part of the new one ({what})");
        itemArt?.EndReads();
        itemArt = null;
        itemArtBroken = true;
    }

    /// <summary>The player switched between the original windows and ours: a pinned tooltip on the screen follows, and ours get
    /// their pictures from the worker as after a start with them.</summary>
    public static void OriginalWindowsChanged()
    {
        if (instance == null || !IsInstanceValid(instance)) return;
        if (Settings.OriginalInventory) instance.controller.NativeToMovie();
        else instance.PrepareItems();
    }

    // Godot re-enables _UnhandledInput on C# nodes when they finish _Ready; disable it here after view is ready.
    public override void _Ready() => view?.SetProcessUnhandledInput(false);

    public override void _EnterTree()
    {
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        UiScale.Changed += Relayout;
        MovieLayerHost.Layers.MoviesHiddenChanged += MoviesHiddenChanged;
        GameOptions.LanguageSwitched += FollowLanguage;
        FollowLanguage();   // a switch between Build and the deferred add
        MoviesHiddenChanged(MovieLayerHost.Layers.MoviesHidden);
        Relayout();
    }

    /// <summary>The hide-UI key hid or showed every movie (<see cref="MovieLayers.MoviesHiddenChanged"/>), the tooltip movie with
    /// them: GFxManager::FUN_1422aed30 (gfxmanager.cpp:418-428) walks the map LoadTooltipMovie put it in. The layer's visible is
    /// the movie's own, apart from the tooltip's shown state.</summary>
    void MoviesHiddenChanged(bool hidden)
    {
        Visible = !hidden;
        if (items != null) items.Unseen = hidden;
    }

    /// <summary>Ours: after our language switch the tooltips read the new language's tables (item, skill and buff text), as
    /// the message box layer does (<see cref="MessageBoxLayer"/>); the movie's own text reads the shared assets' language.</summary>
    void FollowLanguage()
    {
        if (layerAssets != null && layerModel != null && layerModel.Tables != GameTables.Shared(layerAssets.Packs, layerAssets.Language))
            layerModel.UseTables(GameTables.Shared(layerAssets.Packs, layerAssets.Language));
    }

    public override void _ExitTree()
    {
        GameOptions.LanguageSwitched -= FollowLanguage;
        MovieLayerHost.Layers.MoviesHiddenChanged -= MoviesHiddenChanged;
        if (sizeSource != null) { sizeSource.SizeChanged -= Relayout; sizeSource = null; }
        UiScale.Changed -= Relayout;
        previews?.Drop();
        if (UiHost.Tooltips == controller) UiHost.Tooltips = null;
        if (instance == this) instance = null;
    }

    /// <summary>The window lost its focus (the application's, or the window's own): a tooltip the delay option still holds
    /// closes rather than showing over another program (<see cref="TooltipController.DropWaiting"/>).</summary>
    public override void _Notification(int what)
    {
        if (what is (int)NotificationApplicationFocusOut or (int)NotificationWMWindowFocusOut) controller?.DropWaiting();
    }

    /// <summary>The layer's movie (CUIService's one tooltip movie), while it is made.</summary>
    public static MovieDialog LayerMovie => instance != null && IsInstanceValid(instance) ? instance.movie : null;

    /// <summary>
    /// GFxManager::ResizeMovies covers this movie as every other (gfxmanager.cpp:158): under the HUD the HUD's resize
    /// restores it with its own movies (<see cref="MovieDialog.SceneResizes"/>); in another scene the layer runs the same
    /// restore on its movie alone (<see cref="MovieDialog.Restore"/>).
    /// </summary>
    void Relayout()
    {
        if (movie == null) return;
        if (!MovieDialog.SceneResizes) MovieDialog.Restore(new[] { movie }, GetViewport().GetVisibleRect().Size);
        // the stage may grow without the view moving: the item tooltips are placed again once the HUD's resize has run too
        if (items?.Tips.Shown.Count > 0) Callable.From(items.Relay).CallDeferred();
    }

    /// <summary>Port extension, not in the client: the tooltips' own scale on a touch screen and the pixels at the screen's sides
    /// they stay out of; 0 for the client's.</summary>
    internal static void SetScale(float scale, float left, float right)
    {
        if (LayerMovie is not { } m) return;
        var sides = scale > 0f ? ((double)left / scale, (double)right / scale) : default;
        if (m.StageScale == scale && instance.controller.Sides == sides) return;
        instance.controller.Sides = sides;
        m.SetStageScale(scale);
        if (instance.items?.Tips.Shown.Count > 0) Callable.From(instance.items.Relay).CallDeferred();
    }

    /// <summary>The viewport point at the middle of a shown tooltip's enabled close button (the one setTooltipClose enables
    /// for a pinned tooltip), or null. For the live checks.</summary>
    public Vector2? CloseButtonPoint()
    {
        if (view == null || !view.IsInsideTree()) return null;
        if (items != null)
            foreach (var t in items.Tips.Shown)
                if (t.Visible && t.HasClose)
                {
                    var b = items.Tips.CloseBox.At(t.X, t.Y);
                    return view.GetGlobalTransformWithCanvas() * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
                }
        var p = movie.Player;
        Vector2? found = null;
        // the movie's own names may sit in a namespace other than public: found by their local name. An item tooltip's
        // button is m_close (TooltipKindsItem), a trophy tooltip's m_exit (TooltipKindsAchieve); setTooltipClose enables it.
        Ms2.Avm2.Flash.AsDisplayObject CloseOf(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            foreach (var local in new[] { "m_close", "m_exit" })
                if (o.Traits.All.FirstOrDefault(b => b.Local == local) is { } slot
                    && p.RT.GetProperty(o, new Ms2.Avm2.Name(local, new[] { slot.Ns })) is Ms2.Avm2.Flash.AsDisplayObject c
                    && c.IsVisible && Ms2.Avm2.Rt.ToBoolean(p.RT.GetProperty(c, Ms2.Avm2.Name.Public("enabled"))))
                    return c;
            return null;
        }
        void Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (found != null || o == null || !o.IsVisible) return;
            if (o.Traits?.All.Any(b => b.Local == "onCloseTooltip") == true && CloseOf(o) is { } close)
            {
                var r = close.getBounds(p.Stage);
                found = view.GetGlobalTransformWithCanvas() * new Vector2((float)(r.x + r.width / 2), (float)(r.y + r.height / 2));
                return;
            }
            if (o is Ms2.Avm2.Flash.AsContainer c)
                for (int i = 0; i < c.numChildren; i++) Walk(c.getChildAt(i));
        }
        Walk(p.Stage);
        return found;
    }

    /// <summary>
    /// vfunc_14 WM_MOUSEMOVE, WM_LBUTTONDOWN and WM_LBUTTONUP (gfxmovietooltip.cpp:107-140): the mouse in stage units and
    /// the left button, so a pinned tooltip's close button takes its click. The event goes on to the rest of the UI:
    /// GFxManager::HandleWindowMessage stops at a movie only for movie 2 (gfxmanager.cpp:953, gfxmovie.cpp:357).
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (view == null || !IsInstanceValid(view) || !view.IsVisibleInTree() || e is not InputEventMouse me) return;
        if (me is InputEventMouseButton mb && mb.ButtonIndex != MouseButton.Left) return;
        var p = view.GetGlobalTransformWithCanvas().AffineInverse() * me.Position;
        if (items?.Tips.Shown.Count > 0) controller.NativeMouse(p.X, p.Y, me is InputEventMouseButton { Pressed: true }, me is InputEventMouseButton { Pressed: false });
        movie.Player.MouseMove(p.X, p.Y);
        if (me is InputEventMouseButton b) movie.Player.MouseButton(b.Pressed);
    }
}
