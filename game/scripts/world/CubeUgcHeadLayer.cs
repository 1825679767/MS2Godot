using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.World;

/// <summary>
/// Renders <c>uicubeugchead</c> (UI 0x4e63, layer 2, uicubeugchead.cpp:34-184) labels over trigger-tool and
/// trigger-controlled UGC cubes while the trigger editor (0x4e6b) is open (UICubeUGCHead::CanShowLabel, :79-89).
/// <para>The client keeps one hidden head per cube; here the heads and their movies exist only while a label can show (the
/// editor open, or <see cref="DebugShowAll"/>): the editor's open state change (<see cref="TriggerEditor.Changed"/>) builds
/// them and its close frees them, and the layer does not process while closed, so a field with the editor closed runs
/// nothing per frame. While open, placement uses a flat list and a cached projection delegate (0 B/frame).</para>
/// </summary>
public sealed partial class CubeUgcHeadLayer : CanvasLayer
{
    readonly UiAssets assets;
    readonly GameTables tables;
    readonly List<Entry> entries = new();
    readonly CubeUgcHeadProject project;

    CubeUgcHeads heads;
    CubeCellMap cells;
    Camera3D camera;
    Viewport sizeSource;
    TriggerEditor editor;
    Vector2 size = new(1280, 720);
    float invScale = 1f;
    bool debugShowAll;

    struct Entry
    {
        public CubeUgcHead Head;
        public CubeUgcHeadController Controller;
        public MovieDialog Movie;
    }

    /// <summary>The local player whose placed cube map is tracked.</summary>
    public Player Viewer;

    /// <summary>The session's trigger editor (CUIService::IsDialogOpen(0x4e6b), uicubeugchead.cpp:83).</summary>
    public TriggerEditor Editor
    {
        get => editor;
        set
        {
            if (ReferenceEquals(editor, value)) return;
            if (editor != null && IsInsideTree()) editor.Changed -= Refresh;
            editor = value;
            if (editor != null && IsInsideTree()) editor.Changed += Refresh;
            if (IsInsideTree()) Refresh();
        }
    }

    /// <summary>Global debug switch (g_nDebugUI, uicubeugchead.cpp:86).</summary>
    public bool DebugShowAll
    {
        get => debugShowAll;
        set { debugShowAll = value; if (IsInsideTree()) Refresh(); }
    }

    bool EditorOpen => editor != null && editor.IsOpen;

    /// <summary>The heads built now (0 while no label can show).</summary>
    public int HeadCount => entries.Count;

    /// <summary>The live harness's line: each head's cell, colour, label shown and on screen, and its movie's visibility.</summary>
    internal string Describe()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(entries.Count).Append(editor != null && editor.IsOpen ? " (editor open)" : " (editor closed)");
        for (int i = 0; i < entries.Count; i++)
        {
            var h = entries[i].Head;
            sb.Append($" [0x{h.CellKey:x} {h.IdText} #{h.FontColor:x6} shown {h.Shown} visible {h.Visible} movie {entries[i].Movie.Visible}]");
        }
        return sb.ToString();
    }

    public CubeUgcHeadLayer(UiAssets assets)
    {
        this.assets = assets;
        tables = GameTables.Shared(assets.Packs, GameOptions.StringLanguage);
        Name = "CubeUgcHeads";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.NameTag);
        MovieLayerHost.Bind(this, CommonDepth.NameTag);   // UICubeUGCHead ctor (uicubeugchead.cpp:37-40): m_2c = 2; LoadSwf(2, 1, 0)
        project = TryProject;
    }

    public CubeUgcHeadLayer() { project = TryProject; }

    /// <summary>The editor opened or closed (or the debug switch changed): builds the heads while a label can show, frees them
    /// otherwise; processing follows.</summary>
    void Refresh()
    {
        bool show = EditorOpen || debugShowAll;
        if (!show) Unbind();
        else Bind(Viewer != null && IsInstanceValid(Viewer) ? Viewer.Cubes?.Cells : null);
        SetProcess(show);
    }

    void Bind(CubeCellMap c)
    {
        if (c == cells && heads != null) return;
        Unbind();
        if (c == null) return;
        cells = c;
        heads = new CubeUgcHeads(c, tables.ItemName, tables.ObjectDataOf)
        {
            Added = (_, h) => Open(h),
            Removed = (_, h) => Drop(h),
        };
        for (int i = 0; i < heads.All.Count; i++) Open(heads.All[i]);
    }

    void Unbind()
    {
        if (heads == null) return;
        heads.Dispose();
        for (int i = 0; i < entries.Count; i++) entries[i].Movie.QueueFree();
        entries.Clear();
        heads = null;
        cells = null;
        camera = null;
    }

    void Open(CubeUgcHead h)
    {
        for (int i = 0; i < entries.Count; i++)
            if (ReferenceEquals(entries[i].Head, h)) return;
        try
        {
            var c = new CubeUgcHeadController(h);
            var m = new MovieDialog(assets, c, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720)) { Visible = false };
            AddChild(m);
            m.Relayout(size);
            entries.Add(new Entry { Head = h, Controller = c, Movie = m });
        }
        catch (Exception e) { GD.PushWarning("cube ugc head movie: " + e.Message); }
    }

    void Drop(CubeUgcHead h)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (!ReferenceEquals(entries[i].Head, h)) continue;
            entries[i].Movie.QueueFree();
            entries.RemoveAt(i);
            return;
        }
    }

    public override void _EnterTree()
    {
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        UiScale.Changed += Relayout;
        Relayout();
        if (editor != null) editor.Changed += Refresh;
    }

    // after Godot's ready turns processing on for an overridden _Process
    public override void _Ready() => Refresh();

    public override void _ExitTree()
    {
        if (sizeSource != null) { sizeSource.SizeChanged -= Relayout; sizeSource = null; }
        UiScale.Changed -= Relayout;
        if (editor != null) editor.Changed -= Refresh;
        Unbind();
        SetProcess(false);
    }

    void Relayout()
    {
        size = GetViewport().GetVisibleRect().Size;
        float u = UiScale.For(size);
        invScale = u > 0f ? 1f / u : 1f;
        for (int i = 0; i < entries.Count; i++) entries[i].Movie.Relayout(size);
    }

    /// <summary>Runs only while a label can show (<see cref="Refresh"/>).</summary>
    public override void _Process(double delta)
    {
        var grid = Viewer != null && IsInstanceValid(Viewer) ? Viewer.Cubes?.Cells : null;
        if (grid != cells) { if (grid == null) Unbind(); else Bind(grid); }
        if (entries.Count == 0) return;
        if (camera == null || !IsInstanceValid(camera)) camera = GetViewport().GetCamera3D();
        bool editorOpen = EditorOpen;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            e.Controller.SyncFrame(editorOpen, debugShowAll, project, invScale);
            if (e.Movie.Visible != e.Head.Visible) e.Movie.Visible = e.Head.Visible;
        }
    }

    /// <summary>CameraMgr::FUN_140af0700: projects MS2 world point to screen pixels; false behind camera.</summary>
    bool TryProject(System.Numerics.Vector3 at, out float sx, out float sy)
    {
        if (camera == null) { sx = 0; sy = 0; return false; }
        var g = new Vector3(at.X, at.Z, -at.Y);
        if (camera.IsPositionBehind(g)) { sx = 0; sy = 0; return false; }
        var s = camera.UnprojectPosition(g);
        sx = s.X;
        sy = s.Y;
        return true;
    }
}
