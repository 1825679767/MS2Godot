using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.World;

/// <summary>
/// Renders <c>UIDebugTooltip</c> (<c>CubeUGCHead</c>, UI 0x4e71, layer 2, uidebugtooltip.cpp:29-222) countdown labels over
/// timed field portals (quest type 6, event type 3, type 10, UGC OX type 0x10; CPortal::CreateTooltip / UpdateTooltip,
/// portal.cpp:178-319).
/// <para>Processing stays off while no timed portal is registered on the field; while active, per-frame placement uses a
/// flat list and a cached projection delegate with 0 B/frame allocation.</para>
/// </summary>
public sealed partial class PortalTooltipLayer : CanvasLayer
{
    readonly UiAssets assets;
    readonly GameTables tables;
    readonly LiveSession session;
    readonly List<Entry> entries = new();
    readonly CubeUgcHeadProject project;
    readonly Func<string> massiveFormat;
    readonly Func<int, string> mapName;

    PortalTooltips tooltips;
    LivePortals boundPortals;
    Camera3D camera;
    Viewport sizeSource;
    Vector2 size = new(1280, 720);
    float invScale = 1f;

    struct Entry
    {
        public PortalTooltip Tooltip;
        public PortalTooltipController Controller;
        public MovieDialog Movie;
    }

    /// <summary>Active portal countdown movies on the field now.</summary>
    public int TooltipCount => entries.Count;

    /// <summary>Debug/live summary of active portal countdown tooltips.</summary>
    internal string Describe()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var t = entries[i].Tooltip;
            sb.Append($" [portal {t.Portal.Id} type {t.Portal.Type} '{t.Text}' shown {t.Shown} visible {t.Visible} movie {entries[i].Movie.Visible}]");
        }
        return sb.ToString();
    }

    public PortalTooltipLayer(UiAssets assets, LiveSession session = null)
    {
        this.assets = assets;
        this.session = session;
        tables = GameTables.Shared(assets.Packs, GameOptions.StringLanguage);
        massiveFormat = () => tables.Common(PortalTooltip.MassiveTooltipKey) ?? "";
        mapName = id => tables.MapName(id) ?? "";
        Name = "PortalTooltips";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.NameTag);
        MovieLayerHost.Bind(this, CommonDepth.NameTag);   // UIDebugTooltip ctor (uidebugtooltip.cpp:32): m_2c = 2
        project = TryProject;
    }

    public PortalTooltipLayer() { project = TryProject; }

    void Bind(LivePortals p)
    {
        if (ReferenceEquals(p, boundPortals) && tooltips != null) return;
        Unbind();
        if (p == null) return;
        boundPortals = p;
        tooltips = new PortalTooltips(p, massiveFormat, mapName, StreamerView.ShownName)
        {
            Added = Open,
            Removed = Drop,
        };
        var all = tooltips.All;
        for (int i = 0; i < all.Count; i++) Open(all[i]);
    }

    void Unbind()
    {
        if (tooltips == null) return;
        tooltips.Dispose();
        for (int i = 0; i < entries.Count; i++) entries[i].Movie.QueueFree();
        entries.Clear();
        tooltips = null;
        boundPortals = null;
        camera = null;
        SetProcess(false);
    }

    void Open(PortalTooltip t)
    {
        for (int i = 0; i < entries.Count; i++)
            if (ReferenceEquals(entries[i].Tooltip, t)) return;
        try
        {
            var c = new PortalTooltipController(t);
            var m = new MovieDialog(assets, c, StreamerView.Model(new UiModel(tables)), new Vector2(1280, 720)) { Visible = false };
            AddChild(m);
            m.Relayout(size);
            entries.Add(new Entry { Tooltip = t, Controller = c, Movie = m });
            SetProcess(true);
        }
        catch (Exception e) { GD.PushWarning("portal tooltip movie: " + e.Message); }
    }

    void Drop(PortalTooltip t)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (!ReferenceEquals(entries[i].Tooltip, t)) continue;
            entries[i].Movie.QueueFree();
            entries.RemoveAt(i);
            SetProcess(entries.Count > 0);
            return;
        }
    }

    public override void _EnterTree()
    {
        sizeSource = GetViewport();
        sizeSource.SizeChanged += Relayout;
        UiScale.Changed += Relayout;
        Relayout();
    }

    public override void _Ready()
    {
        SetProcess(false);
        Bind((session ?? LiveSession.Instance)?.Portals);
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
        float u = UiScale.For(size);
        invScale = u > 0f ? 1f / u : 1f;
        for (int i = 0; i < entries.Count; i++) entries[i].Movie.Relayout(size);
    }

    /// <summary>Runs only while at least one timed portal is registered on the field.</summary>
    public override void _Process(double delta)
    {
        if (entries.Count == 0) { SetProcess(false); return; }
        if (camera == null || !IsInstanceValid(camera)) camera = GetViewport().GetCamera3D();
        uint now = unchecked((uint)((session ?? LiveSession.Instance)?.ServerTick ?? 0));
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            e.Controller.SyncFrame(now, project, invScale);
            if (e.Movie.Visible != e.Tooltip.Visible) e.Movie.Visible = e.Tooltip.Visible;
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
