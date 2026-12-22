using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;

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
        Visible = !MovieLayerHost.Layers.MoviesHidden;
        Relayout();
    }

    /// <summary>The hide-UI key hid or showed every movie (<see cref="MovieLayers.MoviesHiddenChanged"/>), the tooltip movie with
    /// them: GFxManager::FUN_1422aed30 (gfxmanager.cpp:418-428) walks the map LoadTooltipMovie put it in. The layer's visible is
    /// the movie's own, apart from the tooltip's shown state.</summary>
    void MoviesHiddenChanged(bool hidden) => Visible = !hidden;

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
        if (movie == null || MovieDialog.SceneResizes) return;
        MovieDialog.Restore(new[] { movie }, GetViewport().GetVisibleRect().Size);
    }

    /// <summary>The viewport point at the middle of a shown tooltip's enabled close button (the one setTooltipClose enables
    /// for a pinned tooltip), or null. For the live checks.</summary>
    public Vector2? CloseButtonPoint()
    {
        if (view == null || !view.IsInsideTree()) return null;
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
        movie.Player.MouseMove(p.X, p.Y);
        if (me is InputEventMouseButton b) movie.Player.MouseButton(b.Pressed);
    }
}
