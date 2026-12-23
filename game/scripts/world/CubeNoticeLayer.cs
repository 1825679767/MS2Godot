using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.World;

/// <summary>
/// The live field's notice cube popups (UIUGCCubeNoticePopup, one movie per shown notice cube, layer 7) over the player's
/// placed cubes: CubeMapInformationService::FUN_1410c8e40 (cubemapinformationservice_3.cpp:3767-3806) each frame with the
/// pc's position, then each popup's vfunc_15 places its movie over the cube.
/// </summary>
public sealed partial class CubeNoticeLayer : CanvasLayer
{
    readonly UiAssets assets;
    readonly GameTables tables;
    readonly Dictionary<CubeNoticePopup, (UgcCubeNoticePopupController Controller, MovieDialog Movie)> movies = new();
    CubeNotices notices;
    CubeCellMap cells;
    Camera3D camera;
    Viewport sizeSource;
    Vector2 size = new(1280, 720);
    float u = 1;
    readonly Func<System.Numerics.Vector3, System.Numerics.Vector2?> project;   // made once: a method group per call allocates

    /// <summary>The local player (the pc FUN_1410c8e40 measures from).</summary>
    public Player Viewer;

    public CubeNoticeLayer(UiAssets assets)
    {
        this.assets = assets;
        tables = GameTables.Shared(assets.Packs, GameOptions.StringLanguage);
        Name = "CubeNotices";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.ChatBalloon);
        MovieLayerHost.Bind(this, CommonDepth.ChatBalloon);   // UIUGCCubeNoticePopup ctor (uiugccubenoticepopup.cpp:62): LoadSwf(7, 0, 0)
        project = Project;
    }
    public CubeNoticeLayer() { project = Project; }

    void Bind(CubeCellMap c)
    {
        Unbind();
        cells = c;
        notices = new CubeNotices(c) { Opened = (_, p) => Open(p), Closed = (_, p) => Drop(p) };
    }

    void Unbind()
    {
        if (notices == null) return;
        notices.Dispose();
        foreach (var kv in movies) kv.Value.Movie.QueueFree();
        movies.Clear();
        notices = null;
        cells = null;
    }

    void Open(CubeNoticePopup p)
    {
        if (movies.ContainsKey(p)) return;
        try
        {
            var c = new UgcCubeNoticePopupController(p);
            var m = new MovieDialog(assets, c, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720)) { Visible = false };
            AddChild(m);
            m.Relayout(size);
            movies[p] = (c, m);
        }
        catch (Exception e) { GD.PushWarning("cube notice movie: " + e.Message); }
    }

#if MS2_TESTHOOKS
    /// <summary>For the live home steps: the texts of the popups drawn now.</summary>
    internal System.Collections.Generic.IEnumerable<string> ShownScripted()
    {
        foreach (var p in movies.Keys)
            if (p.Visible) yield return p.Text;
    }
#endif

    void Drop(CubeNoticePopup p)
    {
        if (!movies.Remove(p, out var x)) return;
        x.Movie.QueueFree();
    }

    public override void _EnterTree()
    {
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        UiScale.Changed += Relayout;
        Relayout();
    }

    public override void _ExitTree()
    {
        if (sizeSource != null) { sizeSource.SizeChanged -= Relayout; sizeSource = null; }
        UiScale.Changed -= Relayout;
        Unbind();
    }

    void Relayout()
    {
        size = GetViewport().GetVisibleRect().Size;
        u = UiScale.For(size);
        foreach (var x in movies.Values) x.Movie.Relayout(size);
    }

    public override void _Process(double delta)
    {
        var grid = Viewer != null && IsInstanceValid(Viewer) ? Viewer.Cubes?.Cells : null;
        if (grid != cells) { if (grid == null) Unbind(); else Bind(grid); }
        if (notices == null) return;
        bool hasPc = Viewer != null && IsInstanceValid(Viewer);
        System.Numerics.Vector3? pc = null;
        if (hasPc) { var g = Viewer.GlobalPosition; pc = new System.Numerics.Vector3(g.X, -g.Z, g.Y); }
        notices.Tick(pc);
        if (movies.Count == 0) return;
        camera ??= GetViewport().GetCamera3D();
        foreach (var (p, x) in movies)
        {
            // the root's size is only read for a popup Frame may place (shown and on)
            var (w, h) = p.Shown && p.On ? x.Controller.Size() : (0, 0);
            p.Frame(hasPc, project, 1f / u, w, h);
            if (x.Movie.Visible != p.Visible) x.Movie.Visible = p.Visible;
            if (p.Visible) x.Controller.Place(p.Position.X, p.Position.Y);
        }
    }

    /// <summary>CameraMgr FUN_140af0700: the MS2 point on the screen, null behind the camera.</summary>
    System.Numerics.Vector2? Project(System.Numerics.Vector3 at)
    {
        if (camera == null) return null;
        var g = new Vector3(at.X, at.Z, -at.Y);
        if (camera.IsPositionBehind(g)) return null;
        var s = camera.UnprojectPosition(g);
        return new System.Numerics.Vector2(s.X, s.Y);
    }
}
